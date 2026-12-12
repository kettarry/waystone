using System.Text.Json;
using Sidekick;
using Xunit;

public sealed class PlayerLogTests : IDisposable
{
    private readonly string root = Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string Log => Path.Combine(root, "Client.txt");
    private string State => Path.Combine(root, "state.json");
    private Campaign Open() => new(root, Path.Combine(AppContext.BaseDirectory, "data"));
    public void Dispose() => Directory.Delete(root, true);
    private static string Level(string name, int n) => $"2026/12/12 19:54:03 35310203 3ef23181 [INFO Client 56636] : {name} (Witch) is now level {n}\r\n";
    private static string Death(string name) => $"[INFO Client 56636] : {name} has been slain.\r\n";
    private ZoneTracker Track(Campaign c, string? path = null)
    {
        var tracker = new ZoneTracker(path ?? Log, _ => { });
        tracker.Players += c.ApplyPlayers;
        Assert.True(tracker.Tick());
        return tracker;
    }

    [Fact]
    public void LatestLevelUpWinsAcrossChunksAndSurvivesRestart()
    {
        var c = Open();
        File.WriteAllText(Log, Level("Party", 2) + Level("Я", 3) + new string('x', 530000) + "\n" + Level("Я", 4));
        var tracker = Track(c);
        Assert.Equal(new Character("Я", "Witch", 4), c.Character);
        // Switching to another character must follow the newest level-up, not the oldest name.
        File.AppendAllText(Log, Level("Party", 3) + Level("Party", 4));
        Assert.True(tracker.Tick());
        Assert.Equal(new Character("Party", "Witch", 4), c.Character);
        var reopened = Open();
        Track(reopened);
        Assert.Equal(new Character("Party", "Witch", 4), reopened.Character);
        Assert.Equal(4, reopened.Level);
    }

    [Fact]
    public void TieUsesFirstAndOnlyOwnDeathsSurviveReplay()
    {
        var c = Open();
        File.WriteAllText(Log, "[SCENE] Set Source [Freythorn]\n" + Death("Me") + Level("Me", 2) + Level("Other", 3) + Death("Other"));
        Track(c);
        var reopened = Open();
        var tracker = Track(reopened);
        File.AppendAllText(Log, "[SCENE] Set Source [The Azak Bog]\n" + Death("Me"));
        Assert.True(tracker.Tick());
        var counts = Progress.Open(State).Deaths;
        Assert.Equal(2, counts.Total);
        Assert.Equal(1, counts.ByAct[1]);
        Assert.Equal(1, counts.ByAct[3]);
        Assert.Equal(1, counts.ByZone["Freythorn"]);
        Assert.Equal(1, counts.ByZone["The Azak Bog"]);
        var payload = JsonSerializer.SerializeToElement(reopened.Payload(tracker.Current), Store.Json);
        Assert.Equal(1, payload.GetProperty("deaths").GetProperty("act").GetInt32());
        Assert.Equal(2, payload.GetProperty("deaths").GetProperty("total").GetInt32());
        Assert.Equal("Me", payload.GetProperty("character").GetProperty("name").GetString());
    }

    [Fact]
    public void ManualOverrideKeepsLatestLogLevelUntilCleared()
    {
        var c = Open();
        File.WriteAllText(Log, Level("Me", 4));
        var tracker = Track(c);
        c.SetLevel(4);
        File.AppendAllText(Log, Level("Me", 5));
        Assert.True(tracker.Tick());
        c = Open();
        Assert.True(c.LevelManual);
        Assert.Equal(4, c.Level);
        Assert.Equal(5, c.Character?.Level);
        c.ClearLevelOverride();
        Assert.False(Open().LevelManual);
        Assert.Equal(5, Open().Level);
    }

    [Fact]
    public void EmptyAndUnchangedLogPreserveManualState()
    {
        var c = Open();
        c.SetLevel(11);
        var before = File.ReadAllText(State);
        File.WriteAllText(Log, "");
        var tracker = Track(c);
        File.AppendAllText(Log, Death("Party") + "[INFO Client 1] : unrelated\n");
        Assert.True(tracker.Tick());
        Assert.True(tracker.Tick());
        Assert.Null(c.Character);
        Assert.Equal(before, File.ReadAllText(State));
    }

    [Fact]
    public void SocketTargetOrExplicitNullInNowSteps()
    {
        var c = Open();
        c.SetBuild(Progress.Builtin);
        var steps = JsonSerializer.SerializeToElement(c.NowSteps(new("Clearfell")), Store.Json);
        Assert.Equal(JsonValueKind.Null, steps[0].GetProperty("socketInto").ValueKind);
        Assert.Equal("Skeletal Sniper", steps[1].GetProperty("socketInto").GetString());
        c.Check("a1.sniper", true);
        Assert.Equal("Raging Spirits", c.NowSteps(new("Clearfell")).Single(s => s.Id == "a1.lastgasp").SocketInto);
    }
}
