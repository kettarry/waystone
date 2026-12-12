using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Sidekick;

internal sealed record WatchStat(string Id, decimal? Min = null, decimal? Max = null);
internal sealed record WatchQuery(string League, string Currency, WatchStat[] Stats, string? Name = null, string? Base = null);
internal sealed record WatchPoint(DateTime At, decimal Price, int Sellers, string Source);
internal sealed record WatchSummary(WatchPoint? Last, WatchPoint? Current, decimal? DeltaPercent);
internal sealed record WatchAlert(bool Enabled, decimal Target, bool Toast, bool Fired, bool Unread, DateTime? LastSentAt = null);
internal sealed record WatchItem(Guid Id, WatchQuery Query, bool Paused, string State, WatchPoint[] History,
    string? SearchUrl = null, DateTime? CheckedAt = null, WatchAlert? Alert = null);

// One local writer. No HTTP, clipboard, browser or notification side effects.
internal sealed class Watchlist(string folder, TimeProvider clock)
{
    private sealed record Document(int SchemaVersion, List<WatchItem> Items);
    private static readonly Lock Gate = new();
    private readonly string path = Path.Combine(folder, "watchlist.json");
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public Watchlist() : this(Store.Folder, TimeProvider.System) { }

    public WatchItem[] Read() { lock (Gate) return [.. Load(path).Items]; }
    public WatchItem[] ReadBackup() { lock (Gate) return [.. Load(path + ".bak").Items]; }

    public WatchSummary Summary(Guid id)
    {
        var item = Find(Read(), id);
        var last = item.History.LastOrDefault();
        var now = clock.GetUtcNow().UtcDateTime;
        if (item.State != "ok" || last == null || last.At > now || now - last.At > TimeSpan.FromHours(1))
            return new(last, null, null);
        decimal? delta = null;
        if (item.History.Length >= 2)
        {
            try { delta = 100 * (last.Price / item.History[^2].Price - 1); }
            catch (OverflowException) { /* The percentage, unlike the prices, may not fit decimal. */ }
        }
        return new(last, last, delta);
    }

    public WatchItem Add(WatchQuery query) => AddBound(query, null);
    public WatchItem AddBound(WatchQuery query, string? searchUrl) => Write(items =>
    {
        var item = new WatchItem(Guid.NewGuid(), Normalize(query), false, "new", [], searchUrl);
        items.Add(item);
        return item;
    });

    public void Remove(Guid id) => Write(items => items.Remove(Find(items, id)));
    public Uri Search(Guid id)
    {
        var item = Find(Read(), id);
        return new Uri(item.SearchUrl ?? throw new InvalidOperationException("Bind a search first."));
    }

    public WatchItem Bind(Guid id, string? url) => Edit(id, x => x with { SearchUrl = url });
    public WatchItem Pause(Guid id, bool paused) => Edit(id, x => x with { Paused = paused });
    public WatchItem Acknowledge(Guid id) => Edit(id, x => x with { Alert = Alert(x) with { Unread = false } });
    public WatchItem Rearm(Guid id) => Edit(id, x => x with { Alert = Alert(x) with { Enabled = true, Fired = false, Unread = false } });
    public WatchItem Target(Guid id, decimal target, bool enabled = true, bool toast = false) => Edit(id, x => x with
    {
        Alert = x.Alert is { } a && a.Target == target ? a with { Enabled = enabled, Toast = toast }
            : new(enabled, target, toast, false, false, x.Alert?.LastSentAt)
    });

    // Input is one minimum per distinct seller, in Query.Currency. Never persist seller identities.
    public WatchItem Mark(Guid id, decimal[] prices) => Edit(id, x =>
    {
        Require(prices is { Length: <= 5 } && prices.All(p => p > 0));
        var now = clock.GetUtcNow().UtcDateTime;
        Require(x.CheckedAt is null || now >= x.CheckedAt);
        if (prices.Length < 3) return x with { CheckedAt = now, State = prices.Length == 0 ? "empty" : "thin" };
        var sorted = prices.Order().ToArray();
        var low = sorted[(sorted.Length - 1) / 2];
        var median = low + (sorted[sorted.Length / 2] - low) / 2;
        var point = new WatchPoint(now, median, prices.Length, "manual");
        bool replace = x.History.Length > 0 && now - x.History[^1].At < TimeSpan.FromMinutes(1);
        var history = replace ? x.History[..^1] : x.History;
        var alert = x.Alert;
        if (!replace && !x.Paused && alert is { Enabled: true, Fired: false } && median <= alert.Target &&
            (alert.LastSentAt is null || now - alert.LastSentAt >= TimeSpan.FromHours(6)))
            alert = alert with { Fired = true, Unread = true, LastSentAt = now };
        return x with { Alert = alert, CheckedAt = now, State = "ok", History = history.Append(point).TakeLast(96).ToArray() };
    });

    private static WatchAlert Alert(WatchItem x) => x.Alert ?? throw new InvalidOperationException("Set a target first.");
    private static WatchItem Find(IEnumerable<WatchItem> items, Guid id) => items.FirstOrDefault(x => x.Id == id) ?? throw new KeyNotFoundException();
    private WatchItem Edit(Guid id, Func<WatchItem, WatchItem> update) => Write(items =>
    {
        var old = Find(items, id);
        return items[items.IndexOf(old)] = update(old);
    });

    private T Write<T>(Func<List<WatchItem>, T> change)
    {
        lock (Gate)
        {
            var doc = Load(path);
            var result = change(doc.Items);
            Validate(doc);
            Directory.CreateDirectory(folder);
            string tmp = path + $".{Guid.NewGuid():N}.tmp";
            try
            {
                using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, doc, Json);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
                else File.Move(tmp, path);
            }
            finally { File.Delete(tmp); }
            return result;
        }
    }

    private Document Load(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            Require(stream.Length <= 4 * 1024 * 1024);
            using var raw = JsonDocument.Parse(stream, new() { AllowDuplicateProperties = false });
            RejectNulls(raw.RootElement);
            var doc = raw.Deserialize<Document>(Json) ?? throw new InvalidDataException();
            Validate(doc);
            return doc;
        }
        catch (IOException e) when (file == path && e is FileNotFoundException or DirectoryNotFoundException)
        {
            if (File.Exists(path + ".bak")) throw new InvalidDataException("Missing primary; check backup.", e);
            return new(1, []);
        }
        catch (JsonException e) { throw new InvalidDataException("Invalid watchlist.", e); }
    }

    private static void RejectNulls(JsonElement value)
    {
        Require(value.ValueKind != JsonValueKind.Null);
        if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) RejectNulls(item);
        if (value.ValueKind == JsonValueKind.Object) foreach (var field in value.EnumerateObject()) RejectNulls(field.Value);
    }

    private static void Require([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool valid)
    {
        if (!valid) throw new InvalidDataException("Invalid or duplicate watchlist data.");
    }

    private static string Text(string value)
    {
        var text = value?.Trim();
        Require(text is { Length: > 0 and <= 160 } && !text.Any(char.IsControl));
        return text;
    }

    private static WatchQuery Normalize(WatchQuery q)
    {
        Require(q is { Stats.Length: <= 12 } && (q.Name != null || q.Base != null));
        var stats = q.Stats.Select(s =>
        {
            Require(s != null && (s.Min != null || s.Max != null) && !(s.Min > s.Max));
            return s with { Id = Text(s.Id) };
        }).OrderBy(s => s.Id, StringComparer.Ordinal).ToArray();
        Require(stats.Select(s => s.Id).Distinct().Count() == stats.Length);
        return new(Text(q.League), Text(q.Currency), stats, q.Name == null ? null : Text(q.Name), q.Base == null ? null : Text(q.Base));
    }

    private static bool SameKey(WatchQuery a, WatchQuery b) => a.League == b.League && a.Currency == b.Currency
        && a.Base == b.Base && a.Name == b.Name && a.Stats.SequenceEqual(b.Stats);

    private static void Validate(Document doc)
    {
        if (doc.SchemaVersion != 1) throw new InvalidDataException("Unsupported watchlist version.");
        Require(doc.Items.Count <= 20);
        var ids = new HashSet<Guid>();
        var keys = new List<WatchQuery>();
        foreach (var x in doc.Items)
        {
            Require(x.Id != Guid.Empty && ids.Add(x.Id));
            var q = Normalize(x.Query);
            Require(SameKey(q, x.Query) && !keys.Any(k => SameKey(k, q)));
            keys.Add(q);
            if (x.SearchUrl != null) CheckUrl(x.SearchUrl, q.League);
            Require(x.State is "new" or "ok" or "empty" or "thin" && x.History.Length <= 96);
            Require(x.State == "new" ? x.CheckedAt == null && x.History.Length == 0 : x.CheckedAt?.Kind == DateTimeKind.Utc);
            DateTime? previous = null;
            foreach (var p in x.History)
            {
                Require(p.Source == "manual" && p.Price > 0 && p.Sellers is >= 3 and <= 5 && p.At.Kind == DateTimeKind.Utc);
                Require(p.At <= x.CheckedAt && (previous == null || p.At > previous));
                previous = p.At;
            }
            if (x.State == "ok") Require(previous == x.CheckedAt);
            if (x.Alert is { } a)
            {
                Require(a.Target > 0 && (!a.Unread || a.Fired) && (!a.Fired || a.LastSentAt != null));
                Require(a.LastSentAt == null || a.LastSentAt.Value.Kind == DateTimeKind.Utc && a.LastSentAt <= x.CheckedAt);
            }
        }
    }

    private static void CheckUrl(string url, string league)
    {
        // Match raw input before Uri can normalize ports, dots or slashes.
        Require(url.Length <= 2048);
        var match = Regex.Match(url, @"\Ahttps://www\.pathofexile\.com/trade2/search/poe2/((?:[A-Za-z0-9_-]|%[0-9A-Fa-f]{2})+)/[A-Za-z0-9_-]+\z");
        Require(match.Success && league.IndexOfAny(['/', '\\', '.', '?', '#', '%']) < 0);
        var segment = match.Groups[1].Value;
        var decoded = Uri.UnescapeDataString(segment);
        Require(decoded == league && !decoded.Contains('%'));
    }
}
