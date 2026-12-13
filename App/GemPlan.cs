using System.Text.Json;

namespace Sidekick;

internal sealed record GemPlan(string Status, NowStep[] Now, NowStep[] Next, NowStep[] Earlier, NowStep[] Untimed);

internal sealed partial class Campaign
{
    private string? ZoneKey(string? name)
    {
        if (name == null || route.Zones.ContainsKey(name)) return name;
        var alias = name.StartsWith("The ", StringComparison.Ordinal) ? name[4..] : "The " + name;
        return route.Zones.ContainsKey(alias) ? alias : null;
    }

    // nextFrom identifies the interval before a station, not an order within it.
    private Dictionary<string, int?> GemPositions(int act, IEnumerable<Step> steps)
    {
        Dictionary<string, int?> positions = [];
        void Add(string? name, int? rank)
        {
            if (ZoneKey(name) is not { } key || route.Zones[key].Act != act) return;
            if (!positions.TryAdd(key, rank)) positions[key] = null;
        }
        foreach (var start in steps.Where(s => s.ActStart).Select(s => s.Zones![0]).Distinct()) Add(start, 0);
        int rank = 1;
        if (route.Stations.ValueKind == JsonValueKind.Array)
            foreach (var station in route.Stations.EnumerateArray())
            {
                // A name reused by another act cannot identify a position by itself.
                bool sameAct = station.GetProperty("act").GetInt32() == act;
                if (station.TryGetProperty("nextFrom", out var from) && from.ValueKind == JsonValueKind.Array)
                    foreach (var zone in from.EnumerateArray()) Add(zone.GetString(), sameAct ? rank : null);
                Add(station.GetProperty("zone").GetString(), sameAct ? rank + 1 : null);
                rank += 2;
            }
        return positions;
    }

    internal GemPlan GemsFor(Area area)
    {
        var candidates = Steps.Where(s => (s.Kind == "gem" && s.Acts.Length > 0) || s.IsCheckpoint(route)).ToArray();
        if (candidates.Length == 0) return new("noTimedSteps", [], [], [], []);
        var field = ZoneKey(area.Zone);
        if (field != null && route.Zones[field].IsTown(field)) field = ZoneKey(LastFieldZone);
        if (field == null) return new("unknownPosition", [], [], [], []);

        int act = route.Zones[field].Act;
        var steps = candidates.Where(s => s.Acts.Contains(act)).ToDictionary(s => s.Id);
        var positions = GemPositions(act, steps.Values);
        var current = positions.GetValueOrDefault(field);
        var checks = Checks;
        List<NowStep> now = [], next = [], earlier = [], untimed = [];
        int nearest = int.MaxValue;
        foreach (var step in steps.Values)
        {
            if (checks.GetValueOrDefault(step.Id)) continue;
            // A follow-up previews with its parent and survives a manual check of that parent.
            var anchor = step.AfterStep == null ? step : steps[step.AfterStep];
            int? gate = step.Level;
            if (anchor.Level is int minimum && (gate == null || minimum > gate)) gate = minimum;
            if (gate > Level) continue;
            var zone = anchor.Zones is [var key] && route.Zones[key].Act == act ? key : null;
            var waitingFor = step.AfterStep is string parent && !checks.GetValueOrDefault(parent) ? parent : null;
            var item = new NowStep(step.Id, step.Kind, step.Text, step.Gems ?? [], step.Supports ?? [], act, step.SocketInto, zone, gate, waitingFor);
            if (current == null || zone == null || positions.GetValueOrDefault(zone) is not int rank ||
                (rank == current && zone != field)) untimed.Add(item);
            else if (zone == field) now.Add(item);
            else if (rank < current) earlier.Add(item);
            else if (rank <= nearest)
            {
                if (rank < nearest) next.Clear();
                nearest = rank;
                next.Add(item);
            }
        }
        if (next.Select(s => s.Zone).Distinct().Skip(1).Any())
        {
            untimed.AddRange(next);
            next.Clear();
        }
        var status = current == null ? "unknownPosition" : now.Count + next.Count + earlier.Count == 0 ? "noTimedSteps" : "ready";
        return new(status, [.. now], [.. next], [.. earlier], [.. untimed]);
    }
}
