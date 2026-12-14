using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sidekick;

internal sealed record PassiveStep(double Dx, double Dy);
internal sealed record PassiveOption(int Skill, int AnchorSkill, string Name, string Stat, int Cost, bool ManualChoice,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PassiveStep? Step);
internal sealed record PassiveSnapshot(string Status, string Key, long Revision, int[] Taken, int Total,
    int Excluded, PassiveOption[] Options, int Available, string? Reason, int[] OffendingIds);

// One session per active import and character. Commands re-read the isolated ledger under the same lock.
internal sealed class PassiveSession
{
    private static readonly Lock Gate = new();
    private sealed record Ledger(string Key, long Revision, int[] Taken);
    private readonly Dictionary<int, PassiveNode> ordinary = [];
    private readonly int start, excluded;
    private readonly string key = "", file = "";
    private readonly PassiveSnapshot? failure;

    private static PassiveSnapshot Block(string reason, params int[] ids) =>
        new("Unavailable", "", 0, [], 0, 0, [], 0, reason, ids);
    private PassiveSession(string reason) => failure = Block(reason);

    internal static PassiveSession Open(PassivePlan? plan, string character, string directory, string? graphFile)
    {
        if (plan == null) return new("Reimport");
        if (plan.Version != "1_0") return new("Version");
        if (string.IsNullOrWhiteSpace(graphFile)) return new("MissingGraph");
        try { return new(plan, PassiveGraph.Load(graphFile), character, directory); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new("MissingGraph"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
            or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException or OverflowException)
        { return new("InvalidGraph"); }
    }

    internal PassiveSession(PassivePlan? plan, PassiveGraph graph, string character, string directory)
    {
        if (plan == null) { failure = Block("Reimport"); return; }
        var c = plan.Context;
        if (plan.Version != "1_0") { failure = Block("Version"); return; }
        if (c.Root != "PathOfBuilding2") { failure = Block("Root"); return; }
        if (c.Unsupported) { failure = Block("Unsupported"); return; }
        if (string.IsNullOrWhiteSpace(character) || c.ImportId == Guid.Empty) { failure = Block("Profile"); return; }
        var unknown = plan.Nodes.Where(i => !graph.Nodes.ContainsKey(i)).ToArray();
        if (unknown.Length != 0) { failure = Block("UnknownSkill", unknown); return; }
        var nodes = plan.Nodes.Select(i => graph.Nodes[i]).ToArray();
        var starts = nodes.Where(n => n.Starts.Length != 0).ToArray();
        if (c.ClassId is not int index || index < 0 || index >= graph.Classes.Length ||
            c.ClassInternalId != index.ToString(CultureInfo.InvariantCulture) || starts.Length != 1 ||
            !starts[0].Starts.Contains(index) || starts[0].Ascendancy != null)
        { failure = Block("ClassConflict", starts.Select(n => n.Skill).ToArray()); return; }
        start = starts[0].Skill;
        var cls = graph.Classes[index];
        if (c.ClassName != null && c.ClassName != cls.Name) { failure = Block("ClassConflict"); return; }
        int asc = c.AscendClassId ?? 0;
        if (asc is < 0 or > 3 || asc > cls.Ascendancies.Length || (asc == 0
            ? c.AscendancyInternalId != null || c.AscendClassName != null
            : cls.Ascendancies[asc - 1].Name == null || cls.Ascendancies[asc - 1].Id != c.AscendancyInternalId ||
              c.AscendClassName != null && c.AscendClassName != cls.Ascendancies[asc - 1].Name))
        { failure = Block("AscendancyConflict"); return; }
        foreach (var node in nodes)
        {
            var id = node.Skill;
            if (node.Ascendancy != null)
            {
                if (node.Ascendancy != c.AscendancyInternalId) { failure = Block("AscendancyConflict", id); return; }
                excluded++;
                continue;
            }
            var label = node.Label;
            if (cls.Overrides.TryGetValue(id, out int replacement) && !graph.Overrides.TryGetValue(replacement, out label))
            { failure = Block("Override", id); return; }
            if (node.Label.Unsupported || label.Unsupported)
            { failure = Block("Unsupported", id); return; }
            ordinary.Add(id, node with { Label = label });
        }
        var missing = Disconnected(ordinary.Keys);
        if (missing.Length != 0) { failure = Block("Disconnected", missing); return; }
        var canonical = new { plan.SpecIndex, plan.Title, plan.Version, Context = c with { ImportId = Guid.Empty }, Nodes = plan.Nodes.Order().ToArray() };
        key = Hash(new { character, c.ImportId, graph.Sha, PassiveGraph.AdapterRevision, Plan = Hash(canonical) });
        file = Path.Combine(directory, "passives", key + ".json");
    }

    private static string Hash<T>(T value) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    private int[] Disconnected(IEnumerable<int> ids)
    {
        var remaining = ids.ToHashSet();
        remaining.Remove(start);
        Queue<int> queue = new();
        queue.Enqueue(start);
        while (queue.TryDequeue(out int id))
            foreach (int next in ordinary[id].Links)
                if (remaining.Remove(next)) queue.Enqueue(next);
        return remaining.Order().ToArray();
    }

    internal PassiveSnapshot Snapshot(int offset = 0)
    {
        lock (Gate) return Read(offset);
    }

    private PassiveSnapshot Read(int offset)
    {
        if (failure != null) return failure;
        Ledger ledger;
        try
        {
            using var input = File.OpenRead(file);
            if (input.Length > 128 * 1024) return Block("InvalidMarks");
            ledger = JsonSerializer.Deserialize<Ledger>(input, Store.Strict) ?? throw new JsonException();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { ledger = new(key, 0, []); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return Block("InvalidMarks"); }
        var ids = ledger.Taken;
        if (ledger.Key != key || ledger.Revision < ids.Length || ledger.Revision == long.MaxValue || ids.Distinct().Count() != ids.Length)
            return Block("InvalidMarks");
        var invalid = ids.Where(i => i == start || !ordinary.ContainsKey(i)).ToArray();
        if (invalid.Length == 0) invalid = Disconnected(ids);
        return invalid.Length == 0 ? View(ledger, offset) : Block("InvalidMarks", invalid);
    }

    private static PassiveStep? Step(PassiveNode anchor, PassiveNode target)
    {
        if (anchor.Position is not { } a || target.Position is not { } b) return null;
        double dx = b.X - a.X, dy = b.Y - a.Y;
        return double.IsFinite(dx) && double.IsFinite(dy) && (dx != 0 || dy != 0) ? new(dx, dy) : null;
    }

    private PassiveSnapshot View(Ledger ledger, int offset)
    {
        var taken = ledger.Taken.ToHashSet();
        taken.Add(start);
        var choices = ordinary.Values.Where(n => !taken.Contains(n.Skill) && n.Links.Overlaps(taken)).OrderBy(n => n.Skill).ToArray();
        string status = ordinary.Count == 1 ? "NoOrdinaryTargets" : ordinary.Count == taken.Count ? "Complete" : "Ready";
        if (status == "Ready" && choices.Length == 0) return Block("Disconnected");
        var options = choices.Skip(offset >= choices.Length ? 0 : Math.Max(0, offset)).Take(5)
            .Select(n =>
            {
                int anchor = n.Links.Where(taken.Contains).Min();
                return new PassiveOption(n.Skill, anchor, n.Label.Name, n.Label.Stat, 1, n.ManualChoice, Step(ordinary[anchor], n));
            }).ToArray();
        return new(status, key, ledger.Revision, ledger.Taken, ordinary.Count - 1, excluded, options, choices.Length, null, []);
    }

    internal PassiveSnapshot SetTaken(string key, long expectedRevision, int skill, bool desiredState)
    {
        lock (Gate)
        {
            var current = Read(0);
            if (current.Status == "Unavailable") return current;
            if (key != this.key || current.Revision != expectedRevision) return current with { Reason = "Stale" };
            var taken = current.Taken.ToHashSet();
            if (skill == start || !ordinary.TryGetValue(skill, out var node) ||
                desiredState && !node.Links.Contains(start) && !node.Links.Overlaps(taken))
                return current with { Reason = "IllegalSkill", OffendingIds = [skill] };
            if (taken.Contains(skill) == desiredState) return current;
            if (desiredState) taken.Add(skill);
            else taken.Remove(skill);
            var lost = Disconnected(taken);
            if (lost.Length != 0) return current with { Reason = "Dependent", OffendingIds = lost };
            var next = new Ledger(key, current.Revision + 1, taken.Order().ToArray());
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                var temp = file + $".{Guid.NewGuid():N}.tmp";
                try
                {
                    File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(next, Store.Strict));
                    File.Move(temp, file, overwrite: true);
                }
                finally { File.Delete(temp); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return current with { Reason = "WriteFailed" }; }
            return View(next, 0);
        }
    }
}
