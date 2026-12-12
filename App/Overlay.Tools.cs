using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Sidekick;

internal sealed partial class Overlay
{
    private int documentId;
    private readonly ToolsBridge tools = new(new Watchlist(), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        uri => Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose(),
        path => Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
            { ArgumentList = { path } })?.Dispose(), LootCatalog.ExportAsync);

    private async void ReceiveTools(JsonElement message, int length)
    {
        var generation = documentId;
        var token = lifetime.Token;
        try
        {
            var args = message.GetProperty("args");
            if (args.ValueKind != JsonValueKind.Array || args.GetArrayLength() == 0 || args[0].ValueKind != JsonValueKind.String) return;
            var reply = args[0].GetString()!;
            if (reply.Length > 22 || !Regex.IsMatch(reply, @"\Atools:[1-9][0-9]*\z")) return;
            var result = await tools.RequestAsync(message, length, token);
            if (!token.IsCancellationRequested && generation == documentId) Send(reply, result);
        }
        catch (Exception ex) { Trace.TraceError("Tools transport: {0}", ex.GetType().Name); }
    }
}

internal sealed class ToolsBridge(Watchlist watch, string local, Action<Uri> browse, Action<string> explore,
    Func<string, CancellationToken, Task<string>> export)
{
    private sealed record Empty();
    private sealed record Card(Guid Id);
    private sealed record Add(WatchQuery Query, string? SearchUrl = null);
    private sealed record Bind(Guid Id, string SearchUrl);
    private sealed record Pause(Guid Id, bool Paused);
    private sealed record SetTarget(Guid Id, decimal Target, bool Enabled);
    private sealed record Mark(Guid Id, decimal[] Prices);
    private sealed record Filter(string Id);
    private readonly SemaphoreSlim gate = new(1, 1);
    private int pending;
    internal string ClickKey { get; } = Guid.NewGuid().ToString("N");
    private static readonly JsonSerializerOptions Strict = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, MaxDepth = 16
    };
    private static JsonElement Error(string error) => JsonSerializer.SerializeToElement(new { ok = false, error });
    private static JsonElement Done() => JsonSerializer.SerializeToElement(new { ok = true });
    private static JsonElement Value(object value) => JsonSerializer.SerializeToElement(new { ok = true, value }, Strict);

    internal Task<JsonElement> RequestAsync(JsonElement message, int length, CancellationToken token)
    {
        var args = message.GetProperty("args");
        if (length > 32768 || message.GetPropertyCount() != 2 || args.GetArrayLength() != 4 ||
            args[1].ValueKind != JsonValueKind.String || args[3].ValueKind != JsonValueKind.String)
            return Task.FromResult(Error("invalidRequest"));
        string command = args[1].GetString()!;
        if (command is "tradeOpen" or "watchOpen" or "lootFollow" or "lootExport" or "lootOpenFolder" or "lootProfile" or "lootRelease"
            && args[3].GetString() != ClickKey) return Task.FromResult(Error("clickRequired"));
        return RunAsync(command, args[2].Clone(), token);
    }

    internal async Task<JsonElement> RunAsync(string command, JsonElement input, CancellationToken token)
    {
        if (Store.Demo && command is not ("watchList" or "watchBackup" or "watchAdd" or "watchBind" or "watchUnbind"
            or "watchRemove" or "watchMark" or "watchSummary" or "watchPause" or "watchTarget" or "watchAck" or "watchRearm" or "lootInfo"))
            return Error("demoDisabled");
        try
        {
            if (Interlocked.Increment(ref pending) > 16) return Error("busy");
            await gate.WaitAsync(token).ConfigureAwait(false);
            try { return await Task.Run(() => ExecuteAsync(command, input, token), token).ConfigureAwait(false); }
            finally { gate.Release(); }
        }
        catch (Exception ex)
        {
            string code = ex switch
            {
                JsonException or FormatException => "invalidRequest",
                KeyNotFoundException => "notFound",
                InvalidDataException => command == "lootExport" ? "integrity" : "invalidData",
                InvalidOperationException when command == "watchOpen" => "notBound",
                InvalidOperationException when command is "watchAck" or "watchRearm" => "noTarget",
                ArgumentException => "unknownFilter",
                Win32Exception => "openFailed",
                IOException or UnauthorizedAccessException => "storage",
                HttpRequestException => "network",
                OperationCanceledException => "cancelled",
                _ => "internal"
            };
            if (code == "internal") Trace.TraceError("Tools: {0}", ex.GetType().Name);
            return Error(code);
        }
        finally { Interlocked.Decrement(ref pending); }
    }

    private static void RejectNulls(JsonElement input)
    {
        if (input.ValueKind == JsonValueKind.Null) throw new JsonException();
        if (input.ValueKind == JsonValueKind.Array) foreach (var x in input.EnumerateArray()) RejectNulls(x);
        if (input.ValueKind == JsonValueKind.Object) foreach (var x in input.EnumerateObject()) RejectNulls(x.Value);
    }

    private async Task<JsonElement> ExecuteAsync(string command, JsonElement input, CancellationToken token)
    {
        RejectNulls(input);
        T Read<T>() where T : class => input.Deserialize<T>(Strict) ?? throw new JsonException();
        Guid Id() => Read<Card>().Id;
        JsonElement Open(Uri uri) { token.ThrowIfCancellationRequested(); browse(uri); return Done(); }
        switch (command)
        {
            case "tradeOpen": Read<Empty>(); return Open(new Uri("https://www.pathofexile.com/trade2"));
            case "watchList": Read<Empty>(); return Value(watch.Read());
            case "watchBackup": Read<Empty>(); return Value(watch.ReadBackup());
            case "watchAdd":
                var add = Read<Add>();
                return Value(watch.AddBound(add.Query, add.SearchUrl));
            case "watchBind":
                var bind = Read<Bind>();
                return Value(watch.Bind(bind.Id, bind.SearchUrl));
            case "watchUnbind": return Value(watch.Bind(Id(), null));
            case "watchRemove": watch.Remove(Id()); return Done();
            case "watchOpen": return Open(watch.Search(Id()));
            case "watchMark":
                var mark = Read<Mark>();
                return Value(watch.Mark(mark.Id, mark.Prices));
            case "watchSummary":
                var summary = watch.Summary(Id());
                return Value(JsonSerializer.SerializeToElement(summary, JsonSerializerOptions.Web));
            case "watchPause":
                var pause = Read<Pause>();
                return Value(watch.Pause(pause.Id, pause.Paused));
            case "watchTarget":
                var target = Read<SetTarget>();
                return Value(watch.Target(target.Id, target.Target, target.Enabled));
            case "watchAck": return Value(watch.Acknowledge(Id()));
            case "watchRearm": return Value(watch.Rearm(Id()));
            case "lootInfo":
                Read<Empty>();
                object Variant(string id, string name) => new { id, name, exported = Folder(id) != null };
                return Value(new { version = LootCatalog.Version, author = "NeverSink#3349",
                    filters = new[] { Variant("ns2-regular", "Regular"), Variant("ns2-semi", "Semi-Strict") } });
            case "lootProfile": Read<Empty>(); return Open(LootCatalog.Profile);
            case "lootRelease": Read<Empty>(); return Open(LootCatalog.Release);
            case "lootFollow": return Open(LootCatalog.Follow(Read<Filter>().Id));
            case "lootExport":
            case "lootOpenFolder":
                var id = Read<Filter>().Id;
                _ = LootCatalog.Follow(id); // Validate before any path combination or download.
                var folder = Folder(id);
                if (command == "lootExport")
                {
                    if (folder != null) return Error("alreadyExported");
                    var saved = await export(id, token).ConfigureAwait(false);
                    return saved == Folder(id) ? Done() : Error("storage");
                }
                if (folder == null) return Error("notExported");
                token.ThrowIfCancellationRequested();
                explore(folder);
                return Done();
            default: return Error("unknownCommand");
        }
    }

    // Re-discover the pinned bundle across restarts. Never accept a path from the renderer.
    private string? Folder(string id)
    {
        if (!Path.IsPathFullyQualified(local)) throw new IOException();
        var path = local;
        foreach (var part in new[] { Store.AppName, "Exports", id, "478915313" })
        {
            path = Path.Combine(path, part);
            if (!Directory.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return null;
        }
        var filter = id == "ns2-regular" ? "Waystone-NS2-Regular.filter" : "Waystone-NS2-Semi.filter";
        return File.Exists(Path.Combine(path, filter)) && File.Exists(Path.Combine(path, "LICENSE")) &&
            File.Exists(Path.Combine(path, "SHA256SUMS")) ? path : null;
    }
}
