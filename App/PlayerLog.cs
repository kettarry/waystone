using System.Text.RegularExpressions;

namespace Sidekick;

internal sealed record Character(string Name, string Class, int Level);
internal sealed record DeathCounts(int Total, Dictionary<int, int> ByAct, Dictionary<string, int> ByZone);
internal sealed record Death(string Name, Area Area, string Key);

internal sealed partial class PlayerBatch(bool replay)
{
    [GeneratedRegex(@": (?<name>.+?) \((?<class>[A-Za-z ]+)\) is now level (?<level>\d+)\s*$")]
    private static partial Regex LevelUp();
    [GeneratedRegex(@"\[INFO Client \d+\] : (?<name>.+?) has been slain\.\s*$")]
    private static partial Regex Slain();

    public bool Replay => replay;
    public List<Character> Levels { get; } = [];
    public List<Death> Deaths { get; } = [];
    public bool HasEvents => Levels.Count != 0 || Deaths.Count != 0;

    public bool Parse(string line, Area area, ref int deathIndex)
    {
        if (line.Contains(" is now level ", StringComparison.Ordinal))
        {
            var m = LevelUp().Match(line);
            if (m.Success && int.TryParse(m.Groups["level"].Value, out int level) && level is >= 1 and <= 100)
            {
                Levels.Add(new(m.Groups["name"].Value, m.Groups["class"].Value, level));
                return true;
            }
        }
        if (!line.Contains(" has been slain.", StringComparison.Ordinal)) return false;
        var death = Slain().Match(line);
        if (!death.Success) return false;
        // The ordinal disambiguates even repeated identical lines during replay.
        Deaths.Add(new(death.Groups["name"].Value, area, $"{++deathIndex}:{line.TrimEnd()}"));
        return true;
    }
}

internal sealed partial class Campaign
{
    private readonly List<Death> unassigned = [];

    // Names with a single level-up are usually other players; among the remaining,
    // the one whose latest level-up is closest to the end of the batch is the active one.
    private static string? LatestCharacter(IReadOnlyList<Character> levels)
    {
        if (levels.Count == 0) return null;
        var counts = new Dictionary<string, int>();
        var latest = new Dictionary<string, int>();
        for (int i = 0; i < levels.Count; i++)
        {
            counts[levels[i].Name] = counts.GetValueOrDefault(levels[i].Name) + 1;
            latest[levels[i].Name] = i;
        }
        var repeated = counts.Where(p => p.Value >= 2).Select(p => p.Key).ToList();
        return repeated.Count == 0 ? null : repeated.MaxBy(n => latest[n]);
    }
    private int? ActFor(Area area) => area.Zone != null && route.Zones.TryGetValue(area.Zone, out var zone)
        ? zone.Act : area.Act;
    public object DeathsFor(Area area) => new { state.Deaths.Total,
        act = ActFor(area) is int act ? state.Deaths.ByAct.GetValueOrDefault(act) : 0 };

    internal void ApplyPlayers(PlayerBatch batch)
    {
        if (batch.Replay) unassigned.Clear();
        // The character you actually play is the one with the newest level-up, not the
        // most frequent one: an older character with more levels must not win.
        var name = LatestCharacter(batch.Levels) ?? Character?.Name ?? batch.Levels.FirstOrDefault()?.Name;
        if (name == null)
        {
            unassigned.AddRange(batch.Deaths);
            return;
        }
        var player = batch.Levels.LastOrDefault(c => c.Name == name) ?? Character!;
        var next = state with { Character = player, Level = LevelManual ? Level : player.Level };
        var own = unassigned.Concat(batch.Deaths).Where(d => d.Name == name).ToList();
        int start = own.FindLastIndex(d => d.Key == state.LastDeathKey) + 1;
        if (start < own.Count)
        {
            var previous = state.Deaths;
            var counts = new DeathCounts(previous.Total + own.Count - start, new(previous.ByAct), new(previous.ByZone));
            foreach (var death in own.Skip(start))
            {
                if (death.Area.Zone is string zone) counts.ByZone[zone] = counts.ByZone.GetValueOrDefault(zone) + 1;
                if (ActFor(death.Area) is int act) counts.ByAct[act] = counts.ByAct.GetValueOrDefault(act) + 1;
            }
            next = next with { Deaths = counts, LastDeathKey = own[^1].Key };
        }
        SaveStats(next);
        unassigned.Clear();
    }
}
