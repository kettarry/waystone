using System.Diagnostics;
using System.Text.Json;

namespace Sidekick;

// One instance per document/profile. Never retain a graph or a ledger across requests.
internal sealed class PassiveBridge(string root, string clickKey, HttpMessageHandler? transport = null)
{
    private sealed record Empty();
    private sealed record Page(int Offset = 0);
    private sealed record Select(int Slot);
    private sealed record Mark(string Key, long Revision, int Skill, bool DesiredState);
    private readonly PassiveCache cache = new(root, transport);
    private (Guid Import, int Slot)? confirmed;
    private int busy;

    internal static JsonElement Error(string error) => JsonSerializer.SerializeToElement(new { ok = false, error });

    internal async Task<JsonElement> RequestAsync(JsonElement message, int length, PassivePlan? plan, CancellationToken token)
    {
        if (Interlocked.Exchange(ref busy, 1) != 0) return Error("busy");
        try
        {
            if (length > 32768 || message.ValueKind != JsonValueKind.Object || message.GetPropertyCount() != 2 ||
                !message.TryGetProperty("args", out var args) || args.ValueKind != JsonValueKind.Array || args.GetArrayLength() != 4 ||
                args[1].ValueKind != JsonValueKind.String || args[2].ValueKind != JsonValueKind.Object || args[3].ValueKind != JsonValueKind.String)
                return Error("invalidRequest");
            string command = args[1].GetString()!;
            if (command != "passiveSnapshot" && args[3].GetString() != clickKey) return Error("clickRequired");
            var input = args[2].Clone();
            return await Task.Run(() => ExecuteAsync(command, input, plan, token), token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            var error = ex switch
            {
                JsonException => "invalidRequest",
                InvalidDataException => "integrity",
                HttpRequestException => "network",
                OperationCanceledException => "cancelled",
                IOException or UnauthorizedAccessException => "storage",
                _ => "internal"
            };
            if (error == "internal") Trace.TraceError("Passives: {0}", ex.GetType().Name);
            return Error(error);
        }
        finally { Volatile.Write(ref busy, 0); }
    }

    private async Task<JsonElement> ExecuteAsync(string command, JsonElement input, PassivePlan? plan, CancellationToken token)
    {
        T Read<T>() where T : class => input.Deserialize<T>(Store.Strict) ?? throw new JsonException();
        int offset = 0;
        Select? select = null;
        Mark? mark = null;
        switch (command)
        {
            case "passiveSnapshot":
                offset = Read<Page>().Offset;
                if (offset < 0) return Error("invalidRequest");
                break;
            case "passiveSelectSlot":
                select = Read<Select>();
                if (select.Slot is < 1 or > 16) return Error("invalidRequest");
                break;
            case "passiveSetTaken":
                mark = Read<Mark>();
                if (mark.Key.Length != 64 || !mark.Key.All(char.IsAsciiHexDigitLower) || mark.Revision is < 0 or > 9007199254740991)
                    return Error("invalidRequest");
                break;
            case "passiveDownload":
                Read<Empty>();
                if (Store.Demo) return Error("demoDisabled");
                break;
            default: return Error("unknownCommand");
        }

        cache.CheckPaths();
        var import = plan?.Context.ImportId ?? Guid.Empty;
        var slot = import == Guid.Empty ? null : cache.LastSlot(import);
        if (confirmed?.Import != import || confirmed?.Slot != slot) confirmed = null;
        if (command == "passiveDownload") await cache.DownloadAsync(token);
        PassiveSnapshot snapshot;
        if (plan == null || plan.Version != "1_0" || import == Guid.Empty)
            snapshot = Block(plan == null ? "Reimport" : plan.Version != "1_0" ? "Version" : "Profile");
        else if (select == null && confirmed == null) snapshot = Block("SelectSlot");
        else
        {
            int selected = select?.Slot ?? confirmed!.Value.Slot;
            var character = FormattableString.Invariant($"waystone-slot-v1:{selected}");
            var session = PassiveSession.Open(plan, character, root, cache.Graph);
            token.ThrowIfCancellationRequested();
            snapshot = mark == null ? session.Snapshot(offset) : session.SetTaken(mark.Key, mark.Revision, mark.Skill, mark.DesiredState);
            if (select != null)
            {
                if (slot != selected) cache.Remember(import, selected, token);
                slot = selected;
                confirmed = (import, selected);
            }
        }
        token.ThrowIfCancellationRequested();
        return JsonSerializer.SerializeToElement(new { ok = true, value = new { slot, confirmed = confirmed != null, snapshot } }, Store.Json);
    }

    private static PassiveSnapshot Block(string reason) => new("Unavailable", "", 0, [], 0, 0, [], 0, reason, []);
}
