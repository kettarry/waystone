using Sidekick;
using Xunit;
using System.Text.Json;

public sealed class RewardTests : IDisposable
{
    private readonly string root = Directory.CreateDirectory(Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
    private Campaign Open() => new(root, Path.Combine(AppContext.BaseDirectory, "data"));
    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public void OnlyVisitedUncheckedRewardsSurviveReload()
    {
        var c = Open();
        Assert.Empty(c.MissedRewards);
        c.Visit("Hunting Grounds");
        var item = Assert.Single(c.MissedRewards);
        Assert.Equal("rw.crowbell", item.Id);
        Assert.NotEmpty(item.Text.En);
        Assert.NotEmpty(item.Text.Ru);
        var revision = c.Revision;
        c.FlushVisits();
        Assert.Equal(revision, c.Revision);
        Assert.Equal(item, Assert.Single(Open().MissedRewards));
        c.Check(item.Id, true);
        Assert.Empty(Open().MissedRewards);
        c.Check(item.Id, false);
        Assert.Equal(item, Assert.Single(c.MissedRewards));
    }

    [Fact]
    public void LogBatchOrdersByActThenStation()
    {
        var c = Open();
        var log = Path.Combine(root, "Client.txt");
        File.WriteAllText(log, "[SCENE] Set Source [The Azak Bog]\n[SCENE] Set Source [Freythorn]\n[LOADING SCREEN] (Clearfell) Duration = 0\n");
        var tracker = new ZoneTracker(log, _ => { });
        tracker.Visited += zones => Array.ForEach(zones, c.Visit);
        Assert.True(tracker.Tick());
        Assert.Equal(["rw.beira", "rw.king", "rw.ignagduk"], c.MissedRewards.Select(r => r.Id));
        Assert.Empty(Open().MissedRewards);
        c.Check("rw.king", true);
        c.FlushVisits();
        Assert.Equal([1, 3], Open().MissedRewards.Select(r => r.Act));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(501)]
    public void EmptyRouteAndBoundedRevisitedHistory(int count)
    {
        var zones = Enumerable.Range(0, count).ToDictionary(i => i.ToString(), _ => new ZoneInfo(1, null, null, [], [], [], Town: false));
        var route = new Route(1, "test", JsonSerializer.SerializeToElement(Array.Empty<int>()), zones, []);
        File.WriteAllText(Path.Combine(root, "route.json"), JsonSerializer.Serialize(route, Store.Strict));
        var c = new Campaign(root, root);
        foreach (var zone in zones.Keys.Take(500)) c.Visit(zone);
        c.Visit("0");
        c.Visit("500");
        c.FlushVisits();
        Assert.Empty(c.MissedRewards);
        var history = Progress.Open(Path.Combine(root, "state.json")).VisitedZones;
        Assert.Equal(Math.Min(count, 500), history.Length);
        Assert.DoesNotContain(history, v => v.Id == "1");
        if (count > 0) Assert.Equal("0", history[^2].Id);
    }

    [Fact]
    public void SettingsPersistMergeAndClampOnLoadAndPatch()
    {
        Assert.Equal(new WindowSettings(), WindowSettings.Load(root));
        var value = new WindowSettings(.7, 1.2, true);
        value.Save(root);
        Assert.Equal(value, WindowSettings.Load(root));
        Assert.Equal(new WindowSettings(1, .8, true), value.Apply(new(5, -1)));
        new WindowSettings(-1, 5).Save(root);
        Assert.Equal(new WindowSettings(.6, 1.3), WindowSettings.Load(root));
    }
}
