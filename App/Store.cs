using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Diagnostics;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Tests")]

namespace Sidekick;

internal static class Store
{
    public static readonly string Root = AppContext.BaseDirectory;
    public static readonly bool Demo = Environment.GetEnvironmentVariable("POE2_SIDEKICK_DEMO") == "1";
    internal static readonly string AppName = Demo ? "Waystone-Demo" : "Waystone";
    internal static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);
    public static void ImportChecklist()
    {
        if (Demo) return;
        string old = Path.GetFullPath(Path.Combine(Folder, "..", "Poe2Sidekick", "state.json"));
        if (Directory.Exists(Folder) || !File.Exists(old)) return;
        // Publish the old folder import as a unit so a failed copy cannot mask the source on retry.
        var staging = Folder + $".{Guid.NewGuid():N}.tmp";
        Directory.CreateDirectory(staging);
        var copy = Path.Combine(staging, "state.json");
        try
        {
            File.Copy(old, copy);
            Directory.Move(staging, Folder);
        }
        catch
        {
            File.Delete(copy);
            Directory.Delete(staging);
            throw;
        }
    }
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static readonly string Log = Demo ? string.Empty : FindLog();
    internal static readonly JsonSerializerOptions Strict = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 32
    };

    public static T? Load<T>(string name) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(Folder, name)), Json); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static void Save(string name, object value)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, name);
        string temp = path + $".{Environment.ProcessId}.tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    private sealed record Config(string? LogPath);
    private static string FindLog()
    {
        if (Environment.GetEnvironmentVariable("POE2_LOG") is { Length: > 0 } env) return env;
        if (Load<Config>(Path.Combine(Root, "config.json"))?.LogPath is { Length: > 0 } log) return log;
        string[] paths = [
            @"D:\Games\Steam\steamapps\common\Path of Exile 2\logs\Client.txt",
            @"C:\Program Files (x86)\Steam\steamapps\common\Path of Exile 2\logs\Client.txt",
            @"C:\Program Files (x86)\Grinding Gear Games\Path of Exile 2\logs\Client.txt",
            @"C:\Program Files\Grinding Gear Games\Path of Exile 2\logs\Client.txt"
        ];
        return paths.FirstOrDefault(File.Exists) ?? paths[0];
    }

}

internal sealed record Localized(string Ru, string En);
internal sealed record ZoneVisit(string Id, DateTimeOffset At);
internal sealed record MissedReward(string Id, string Zone, int Act, Localized Text, DateTimeOffset ZoneVisitedAt);
internal sealed record ZoneInfo(int Act, int? Level, string? Boss, string[] Tips, string[] TipsEn,
    string[] RewardIds, JsonElement? Choice = null, bool? Town = null)
{
    public bool IsTown(string name) => Town ?? (string.IsNullOrWhiteSpace(Boss) && RewardIds.Length == 0 &&
        name is "Clearfell Encampment" or "The Ardura Caravan" or "Ziggurat Encampment" or "Kingsmarch" or "The Hideaway" or "All That Remains");
}
internal sealed record Route(int SchemaVersion, string League, JsonElement Stations,
    Dictionary<string, ZoneInfo> Zones, Dictionary<string, Localized> Rewards);
internal sealed record Step(string Id, int[] Acts, string Kind, Localized Text, string[]? Zones = null,
    string[]? Gems = null, string[]? Supports = null, int? Level = null, string? SocketInto = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ActStart = false, string? AfterStep = null)
{
    // General checklist entries do not opt into the route card.
    internal bool IsCheckpoint(Route route) => Kind is "gear" or "defence" && Acts is [_] &&
        Zones is [var zone] && !route.Zones[zone].IsTown(zone);
}
internal sealed record NowStep(string Id, string Kind, Localized Text, string[] Gems, string[] Supports, int Act, string? SocketInto,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Zone = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MinLevel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? WaitingFor = null);
internal sealed record BuildSource(string Kind, DateTimeOffset ImportedAt, string TreeVersion, int NodeCount);
internal sealed record BuildInfo(string Id, Localized Name, string ClassName, string? Ascendancy, string? VerifiedFor, BuildSource? Source);
internal sealed partial record Build(BuildInfo Info, Step[] Steps)
{
    private sealed record Tree(string Version, int[] Nodes, int[]? Order = null, string? SpecTitle = null);
    private sealed record Gem(string? GemId = null, string? SkillId = null, string? NameSpec = null,
        int? Level = null, int? Quality = null, bool? Enabled = null);
    private sealed record Pob(int SpecIndex, int ItemCount, string? TargetVersion = null, int? Level = null,
        PassiveContext? Context = null);
    private sealed record BuildProfile(int SchemaVersion, int Revision, string Id, Localized Name, string Class,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Ascendancy,
        string Origin, Step[] Steps, string? SourceUrl = null, string? VerifiedFor = null,
        Tree? Tree = null, Gem[]? Gems = null, Pob? Pob = null, BuildSource? Source = null);

    internal static bool ValidId(string id) => Regex.IsMatch(id, @"\A(builtin-[a-z0-9-]{1,48}|user-[a-f0-9]{32}|pob-[a-f0-9]{8})\z");
    private static bool Text(string? s) => !string.IsNullOrWhiteSpace(s) && s.EnumerateRunes().Count() <= 512;
    private static bool Pair(Localized t) => Text(t.Ru) && Text(t.En);
    private static bool Nodes(int[] ids) => ids.Length is > 0 and <= 8192 && ids.All(i => i >= 0) && ids.Distinct().Count() == ids.Length;
    private static void Require(bool valid, string field)
    {
        if (!valid) throw new InvalidDataException($"Некорректное поле профиля: {field}");
    }
    // Absent optional fields are allowed; explicit null is legal only for ascendancy.
    private static bool NoNulls(JsonElement value, bool root = false) => value.ValueKind switch
    {
        JsonValueKind.Null => false,
        JsonValueKind.Array => value.EnumerateArray().All(v => NoNulls(v)),
        JsonValueKind.Object => value.EnumerateObject().All(p => root && p.NameEquals("ascendancy") || NoNulls(p.Value)),
        _ => true
    };

    internal static Build Read(string file, Route route, string? expectedId = null)
    {
        using var stream = File.OpenRead(file);
        Require(stream.Length <= 2 * 1024 * 1024, "size");
        using var doc = JsonDocument.Parse(stream, new() { MaxDepth = 32, AllowDuplicateProperties = false });
        Require(NoNulls(doc.RootElement, true), "null");
        var p = doc.RootElement.Deserialize<BuildProfile>(Store.Strict) ?? throw new JsonException();
        Require(p.SchemaVersion == 1 && p.Revision >= 1 && ValidId(p.Id) && p.Id == (expectedId ?? Path.GetFileNameWithoutExtension(file)), "id/version");
        Require(Pair(p.Name) && Text(p.Class) && (p.Ascendancy == null || Text(p.Ascendancy)), "name/class");
        if (p.Id.StartsWith("pob-", StringComparison.Ordinal))
            Require(p.Origin == "pob" && p.Source is { Kind: "pob" } source && source.ImportedAt != default &&
                source.TreeVersion == p.Tree?.Version && source.TreeVersion == p.VerifiedFor &&
                source.NodeCount == p.Tree.Nodes.Length, "source");
        else Require(p.Source == null && (p.VerifiedFor == null || Regex.IsMatch(p.VerifiedFor, @"\A[0-9]+\.[0-9]+\z")), "verifiedFor");
        if (p.SourceUrl is { } url)
            Require(url.Length <= 2048 && url.StartsWith("https://", StringComparison.Ordinal) && Uri.TryCreate(url, UriKind.Absolute, out var u)
                && u.IsWellFormedOriginalString() && u.Host.Length > 0 && u.UserInfo.Length == 0, "sourceUrl");
        Require(p.Origin == "manual" ? p.Pob == null : p.Origin == "pob" && p.Pob != null && p.Tree != null && p.Gems != null, "origin");
        if (p.Pob is { } pob) Require(pob.SpecIndex > 0 && pob.ItemCount >= 0 && pob.Level is not < 0 && (pob.TargetVersion == null || Text(pob.TargetVersion)), "pob");
        if (p.Tree is { } tree)
            Require(Text(tree.Version) && (tree.SpecTitle == null || Text(tree.SpecTitle)) && Nodes(tree.Nodes) &&
                (tree.Order == null || Nodes(tree.Order) && !tree.Order.Except(tree.Nodes).Any()), "tree");
        if (p.Gems != null)
        {
            Require(p.Gems.Length <= 1000, "gems");
            foreach (var g in p.Gems)
            {
                var names = new[] { g.GemId, g.SkillId, g.NameSpec }.OfType<string>();
                Require(names.Any() && names.All(Text) && g.Level is not < 0 && g.Quality is not < 0, "gem");
            }
        }
        var acts = route.Zones.Values.Select(z => z.Act).ToHashSet();
        var ids = new HashSet<string>();
        Dictionary<string, Step> anchors = [];
        Require(p.Steps.Length <= 500, "steps");
        foreach (var s in p.Steps)
        {
            Require(ids.Add(s.Id) && Regex.IsMatch(s.Id, @"\A(?!rw\.)[a-z][a-z0-9._-]{0,63}\z") && Pair(s.Text), "step.id/text");
            Require(s.Kind is "gem" or "gear" or "tree" or "ascendancy" or "defence" or "note", "kind");
            Require(s.SocketInto == null || Text(s.SocketInto), "socketInto");
            Require(s.Acts.Distinct().Count() == s.Acts.Length && s.Acts.All(acts.Contains), "acts");
            Require(s.Level is null or (>= 1 and <= 100) && (s.Gems?.All(Text) ?? true) &&
                (s.Supports?.All(Text) ?? true), "step.level/gems/supports");
            if (s.Zones != null) Require(s.Zones.Distinct().Count() == s.Zones.Length && s.Zones.All(n => Text(n) &&
                route.Zones.TryGetValue(n, out var z) && (s.Acts.Length == 0 || s.Acts.Contains(z.Act))), "zones");
            if (s.ActStart) Require(s.Kind == "gem" && s.Zones is [var start] && !route.Zones[start].IsTown(start), "actStart");
            if (s.AfterStep != null)
                Require(s.Kind == "gem" && s.Zones == null && anchors.TryGetValue(s.AfterStep, out var anchor) &&
                    s.Acts.SequenceEqual(anchor.Acts), "afterStep");
            else if ((s.Kind == "gem" && s.Zones is [_]) || s.IsCheckpoint(route)) anchors.Add(s.Id, s);
        }
        return new(new(p.Id, p.Name, p.Class, p.Ascendancy, p.VerifiedFor, p.Source), p.Steps)
        {
            PassivePlan = p.Source != null && p.Pob?.Context is { } context && p.Tree is { } plan
                ? new(context, p.Pob.SpecIndex, plan.SpecTitle, plan.Version, plan.Nodes) : null
        };
    }
}

internal sealed record Progress(int SchemaVersion, long Revision, string? ActiveBuild,
    Dictionary<string, bool> RouteChecked, Dictionary<string, Dictionary<string, bool>> BuildChecked,
    Dictionary<string, bool> LegacyUnknown)
{
    internal const string Builtin = "builtin-infernalist";
    public ZoneVisit[] VisitedZones { get; init; } = [];
    public string? LastFieldZone { get; init; }
    public int Level { get; init; } = 1;
    public bool LevelManual { get; init; }
    public Character? Character { get; init; }
    public DeathCounts Deaths { get; init; } = new(0, [], []);
    public string? LastDeathKey { get; init; }
    // Missing in older saves; an explicit empty array means the inbox was cleared.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Whisper[]? Whispers { get; init; }
    // Frozen membership from 0.2.0, independent of updates and missing profiles.
    private static readonly HashSet<string> Rewards = ["rw.king", "rw.ignagduk", "rw.crowbell", "rw.silverfist", "rw.una",
        "rw.candlemass", "rw.altar", "rw.garukhan", "rw.blackjaw", "rw.beira", "rw.deshar", "rw.heart"];
    private static readonly HashSet<string> Personal = ["a1.sniper", "a1.multishot", "a1.frostbomb", "a1.contagion", "a1.spirits", "a1.lastgasp",
        "a2.supports", "a2.ew", "a2.arsonists", "a2.golden", "a2.jeweller", "a34.jeweller2", "a34.spectres", "a34.clerics",
        "tree.plan", "tree.attrs", "tree.key", "asc.1", "asc.2", "asc.3", "gear.minion", "gear.speed", "gear.spirit", "gear.flasks",
        "gear.runes", "gear.dawn", "gear.mantle", "def.res30", "def.res75", "def.charms", "def.vendor"];
    private sealed record Legacy(Dictionary<string, bool> Checked);
    private static Progress Parse(string text)
    {
        var p = JsonSerializer.Deserialize<Progress>(text, Store.Strict) ?? throw new JsonException();
        if (p.SchemaVersion != 2 || p.Revision < 1 || p.ActiveBuild != null && !Build.ValidId(p.ActiveBuild)
            || p.BuildChecked.Any(b => b.Value == null || !Build.ValidId(b.Key))) throw new InvalidDataException("Недопустимый формат прогресса");
        return p;
    }
    private static string? Read(string path)
    {
        try { return File.ReadAllText(path); }
        catch (FileNotFoundException) { return null; }
    }
    internal static Progress Open(string path)
    {
        var backup = Path.Combine(Path.GetDirectoryName(path)!, "state.v1.backup.json");
        var current = Read(path);
        if (current != null)
        {
            using var doc = JsonDocument.Parse(current);
            if (doc.RootElement.TryGetProperty("schemaVersion", out _)) return Parse(current);
        }
        // Retry after interruption between renames, never reimport over a damaged v2.
        if (current == null && File.Exists(path + ".bak")) throw new InvalidDataException("Отсутствует state.json, проверь .bak");
        var original = current ?? Read(backup);
        var next = new Progress(2, 1, original == null ? null : Builtin, [], [], []);
        if (original != null)
        {
            if (Store.Demo) throw new InvalidDataException("Миграция прогресса отключена в демо.");
            var old = JsonSerializer.Deserialize<Legacy>(original, Store.Strict) ?? throw new JsonException();
            Dictionary<string, bool> personal = next.BuildChecked[Builtin] = [];
            foreach (var (id, value) in old.Checked)
                (Rewards.Contains(id) ? next.RouteChecked : Personal.Contains(id) ? personal : next.LegacyUnknown).Add(id, value);
            var merged = next.RouteChecked.Concat(personal).Concat(next.LegacyUnknown).ToDictionary();
            if (merged.Count != old.Checked.Count || old.Checked.Except(merged).Any()) throw new InvalidDataException("Ошибка переноса отметок");
        }
        next.Publish(path, initial: true, renameTo: current == null ? null : backup);
        return next;
    }
    internal void Publish(string path, bool initial = false, string? renameTo = null, bool historyOnly = false)
    {
        var temp = path + $".{Guid.NewGuid():N}.tmp";
        var data = JsonSerializer.Serialize(this, Store.Strict);
        void Verify(string file)
        {
            if (JsonSerializer.Serialize(Parse(File.ReadAllText(file)), Store.Strict) != data) throw new IOException("Ошибка проверки state.json");
        }
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(System.Text.Encoding.UTF8.GetBytes(data));
                stream.Flush(true);
            }
            Verify(temp);
            if (renameTo != null) File.Move(path, renameTo);
            if (!initial)
            {
                var previous = Parse(File.ReadAllText(path));
                if (previous.Revision != (historyOnly ? Revision : Revision - 1)) throw new IOException("Прогресс изменён другим процессом");
                // Never retain evicted or cleared chat in the checklist backup.
                if (previous.Whispers is { Length: > 0 })
                    File.WriteAllText(path + ".bak", JsonSerializer.Serialize(previous with { Whispers = [] }, Store.Strict));
                else File.Copy(path, path + ".bak", true);
            }
            File.Move(temp, path, overwrite: !initial);
            Verify(path);
        }
        finally { File.Delete(temp); }
    }
}

// Program owns the single-instance mutex. All mutations run on the WebView UI thread.
internal sealed partial class Campaign
{
    private readonly string path;
    private readonly string imports;
    private readonly Route route;
    private readonly Dictionary<string, Build> builds = [];
    private Progress state;
    private readonly List<ZoneVisit> visits = [];
    public bool VisitsPending { get; private set; }
    public string? LastFieldZone { get; private set; }
    public int Level => state.Level;
    public bool LevelManual => state.LevelManual;
    public Character? Character => state.Character;
    public void SetLevel(int value) => SaveStats(state with { Level = Math.Clamp(value, 1, 100), LevelManual = true });
    public void ClearLevelOverride() => SaveStats(state with { Level = Character?.Level ?? Level, LevelManual = false });
    private void SaveStats(Progress next)
    {
        if (next == state) return;
        next.Publish(path, historyOnly: true);
        state = next;
    }
    public void Visit(string zone)
    {
        if (ZoneKey(zone) is not { } key) return;
        zone = key;
        var info = route.Zones[zone];
        if (!info.IsTown(zone)) LastFieldZone = zone;
        visits.RemoveAll(v => v.Id == zone);
        if (visits.Count == 500) visits.RemoveAt(0);
        visits.Add(new(zone, DateTimeOffset.UtcNow));
        VisitsPending = true;
    }
    public void FlushVisits()
    {
        if (!VisitsPending) return;
        // History never invalidates the renderer's optimistic checklist revision.
        var next = state with { VisitedZones = [.. visits], LastFieldZone = LastFieldZone };
        next.Publish(path, historyOnly: true);
        state = next;
        VisitsPending = false;
    }
    public IEnumerable<MissedReward> MissedRewards
    {
        get
        {
            if (route.Stations.ValueKind != JsonValueKind.Array) yield break;
            var seen = visits.ToDictionary(v => v.Id, v => v.At);
            foreach (var station in route.Stations.EnumerateArray().OrderBy(s => s.GetProperty("act").GetInt32()))
            {
                var name = station.GetProperty("zone").GetString()!;
                if (!seen.TryGetValue(name, out var at) || !route.Zones.TryGetValue(name, out var zone)) continue;
                foreach (var id in zone.RewardIds)
                    if (!state.RouteChecked.GetValueOrDefault(id) && route.Rewards.TryGetValue(id, out var text))
                        yield return new(id, name, zone.Act, text, at);
            }
        }
    }
    private Build? Active => state.ActiveBuild is { } id ? builds.GetValueOrDefault(id) : null;
    public string? ActiveBuild => Active?.Info.Id;
    public IEnumerable<BuildInfo> Builds => builds.Values.Select(b => b.Info)
        .OrderBy(b => b.Source != null).ThenByDescending(b => b.Source?.ImportedAt).ThenBy(b => b.Id, StringComparer.Ordinal);
    public long Revision => state.Revision;
    public Campaign(string folder, string data)
    {
        route = JsonSerializer.Deserialize<Route>(File.ReadAllText(Path.Combine(data, "route.json")), Store.Strict) ?? throw new JsonException();
        if (route.SchemaVersion != 1) throw new InvalidDataException("route.json");
        Directory.CreateDirectory(folder);
        path = Path.Combine(folder, "state.json");
        state = Progress.Open(path);
        visits.AddRange(state.VisitedZones.Reverse().OfType<ZoneVisit>().DistinctBy(v => v.Id).Take(500).Reverse());
        LastFieldZone = state.LastFieldZone ?? visits.LastOrDefault(v =>
            route.Zones.TryGetValue(v.Id, out var info) && !info.IsTown(v.Id))?.Id;
        imports = Path.Combine(folder, "builds");
        LoadProfiles(Path.Combine(data, "builds"), false);
        LoadProfiles(imports, true);
    }
    private void LoadProfiles(string directory, bool imported)
    {
        if (!Directory.Exists(directory)) return;
        string[] files;
        try { files = Directory.GetFiles(directory, "*.json"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LogProfile(directory, ex); return; }
        foreach (var file in files)
        {
            try
            {
                var build = Build.Read(file, route);
                if ((build.Info.Source != null) != imported) throw new InvalidDataException("Неверный каталог профиля");
                builds.Add(build.Info.Id, build);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException or InvalidOperationException)
            {
                LogProfile(file, ex);
            }
        }
    }
    private void LogProfile(string file, Exception ex)
    {
        var message = $"{file}: {ex.Message}";
        Trace.TraceWarning(message);
        try { File.AppendAllText(Path.Combine(Path.GetDirectoryName(path)!, "profiles.log"), message + Environment.NewLine); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.TraceWarning(e.Message); }
    }
    public BuildInfo ImportBuild(string code)
    {
        var build = Build.Import(code, imports, route);
        builds[build.Info.Id] = build;
        return build.Info;
    }
    public void DeleteBuild(string id)
    {
        if (id.StartsWith("builtin-", StringComparison.Ordinal)) throw new ArgumentException("Встроенный профиль нельзя удалить.");
        if (builds.GetValueOrDefault(id)?.Info.Source == null) throw new ArgumentException("Импортированный профиль не найден.");
        var file = Path.Combine(imports, id + ".json");
        if (ActiveBuild == id)
        {
            var pending = file + $".{Guid.NewGuid():N}.tmp";
            File.Move(file, pending);
            try { SetBuild(Progress.Builtin); }
            catch { File.Move(pending, file); throw; }
            try { File.Delete(pending); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LogProfile(pending, ex); }
        }
        else File.Delete(file);
        builds.Remove(id);
    }
    private IEnumerable<Step> Steps => Active?.Steps.Where(s => s.Kind != "note") ?? [];
    public Dictionary<string, bool> Checks
    {
        get
        {
            var result = state.RouteChecked.Where(kv => route.Rewards.ContainsKey(kv.Key)).ToDictionary();
            if (ActiveBuild is { } id && state.BuildChecked.TryGetValue(id, out var checks))
                foreach (var s in Steps) if (checks.TryGetValue(s.Id, out var value)) result.Add(s.Id, value);
            return result;
        }
    }
    private void Commit(Progress candidate)
    {
        var next = candidate with { Revision = checked(state.Revision + 1) };
        next.Publish(path);
        state = next;
    }
    public void SetBuild(string? id)
    {
        if (id != null && !builds.ContainsKey(id)) throw new ArgumentException("Неизвестный профиль");
        if (state.ActiveBuild != id) Commit(state with { ActiveBuild = id });
    }
    public void Check(string id, bool value)
    {
        bool reward = route.Rewards.ContainsKey(id);
        if (!reward && !Steps.Any(s => s.Id == id)) throw new ArgumentException("Неизвестная отметка");
        var next = state with { RouteChecked = new(state.RouteChecked), BuildChecked = new(state.BuildChecked) };
        var target = next.RouteChecked;
        if (!reward) target = next.BuildChecked[ActiveBuild!] = new(state.BuildChecked.GetValueOrDefault(ActiveBuild!) ?? []);
        if (value) target[id] = true; else target.Remove(id);
        Commit(next);
    }
    public void Reset()
    {
        var next = state with { RouteChecked = new(state.RouteChecked), BuildChecked = new(state.BuildChecked) };
        foreach (var key in route.Rewards.Keys) next.RouteChecked.Remove(key);
        if (ActiveBuild is { } id && state.BuildChecked.TryGetValue(id, out var checks))
        {
            next.BuildChecked[id] = new(checks);
            foreach (var s in Steps) next.BuildChecked[id].Remove(s.Id);
        }
        Commit(next);
    }
    private static (string Id, string Title, string TitleEn) Section(Step s) => s.Kind switch
    {
        "tree" => ("tree", "Дерево и атрибуты", "Tree and attributes"),
        "gear" => ("gear", "Шмот", "Gear"),
        "ascendancy" => ("asc", "Асценденси", "Ascendancy"),
        "defence" => ("def", "Защита", "Defence"),
        _ when s.Acts.Length == 0 => ("any", "В любое время", "Any time"),
        _ => ("a" + string.Concat(s.Acts), $"Акт {string.Join('–', s.Acts)} · гемы", $"Act {string.Join('–', s.Acts)} · gems")
    };
    public object Plan()
    {
        List<object> sections = [new { id = "rewards", title = "Постоянные бонусы", titleEn = "Permanent bonuses", kind = "route",
            items = route.Rewards.Select(r => new { id = r.Key, t = r.Value.Ru, tEn = r.Value.En, kind = "route" }) }];
        foreach (var group in Steps.GroupBy(Section))
            sections.Add(new { group.Key.Id, group.Key.Title, group.Key.TitleEn, kind = "build",
                items = group.Select(s => new { s.Id, t = s.Text.Ru, tEn = s.Text.En, kind = "build", s.Acts, s.Zones }) });
        return new { route.League, route.Stations, sections };
    }
    public NowStep[] NowSteps(Area area)
    {
        if (area.Zone == null) return [];
        var zone = route.Zones.GetValueOrDefault(area.Zone);
        var current = zone?.IsTown(area.Zone) == true
            ? LastFieldZone == null ? null : route.Zones.GetValueOrDefault(LastFieldZone)?.Act
            : zone?.Act ?? area.Act;
        if (current is not int act) return [];
        var checks = Checks;
        return Steps.Where(s => s.Acts.Contains(act) && (s.Level ?? 1) <= Level && !checks.GetValueOrDefault(s.Id))
            .Take(5).Select(s => new NowStep(s.Id, s.Kind, s.Text, s.Gems ?? [], s.Supports ?? [], act, s.SocketInto)).ToArray();
    }
    public object Payload(Area area)
    {
        var z = area.Zone == null ? null : route.Zones.GetValueOrDefault(area.Zone);
        var act = z?.Act ?? area.Act;
        var checks = Checks;
        var available = Active?.Steps.Where(s => !checks.GetValueOrDefault(s.Id)) ?? [];
        var tip = available.FirstOrDefault(s => area.Zone != null && s.Zones?.Contains(area.Zone) == true)
            ?? available.FirstOrDefault(s => s.Zones is not { Length: > 0 } && act is int a && s.Acts.Contains(a));
        return new { area.Zone, area.Code, level = area.Level ?? z?.Level, act, town = z?.IsTown(area.Zone!) ?? false, known = z != null,
            LastFieldZone, nowSteps = NowSteps(area), gemPlan = GemsFor(area), Character, LevelManual, playerLevel = Level, deaths = DeathsFor(area),
            boss = z?.Boss, choice = z?.Choice, rewardIds = z?.RewardIds ?? [], tips = z?.Tips ?? [], tipsEn = z?.TipsEn ?? [],
            buildTips = tip == null ? Array.Empty<string>() : [tip.Text.Ru], buildTipsEn = tip == null ? Array.Empty<string>() : [tip.Text.En],
            activeBuild = ActiveBuild, logFile = Store.Log, MissedRewards };
    }
}
