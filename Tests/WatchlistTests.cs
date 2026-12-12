using Sidekick;
using Xunit;

public sealed class WatchlistTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTime Now = DateTime.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private readonly Clock clock = new();
    private readonly string root = Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private Watchlist List => new(root, clock);
    private string FileName => Path.Combine(root, "watchlist.json");
    private static readonly WatchQuery Query = new("Standard", "ex", [], Base: " Ring ");
    private const string Prefix = "https://www.pathofexile.com/trade2/search/poe2/";
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    [Fact]
    public void UniqueCanonicalQueriesAndLimit()
    {
        var q = Query with { Stats = [new("z", 0), new("a", Max: 2)] };
        Assert.Equal("Ring", List.Add(q).Query.Base);
        Assert.Throws<InvalidDataException>(() => List.Add(q with { Base = "Ring", Stats = q.Stats.Reverse().ToArray() }));
        Assert.Throws<InvalidDataException>(() => List.Add(Query with { Stats = [new("a", 3, 1)] }));
        Assert.Throws<InvalidDataException>(() => List.Add(Query with { Stats = [new("a", 1), new(" a", 2)] }));
        for (int i = 1; i < 20; i++) List.Add(Query with { Name = i.ToString() });
        Assert.Throws<InvalidDataException>(() => List.Add(Query));
        List.Remove(List.Read()[0].Id);
        List.Add(Query);
        Assert.Equal(20, List.Read().Length);
    }

    [Fact]
    public void OnlyExactApprovedResultForBoundLeague()
    {
        var id = List.Add(Query).Id;
        Assert.Throws<InvalidOperationException>(() => List.Search(id));
        const string url = Prefix + "Standard/abc_1-A";
        foreach (var bad in new[] { url + "\n", url + "?", url + "#x", url.Replace("https", "http"), url.Replace(".com", ".com:443"),
            url.Replace("www", "user@www"), url.Replace(".com", ".com.evil"), Prefix + "Other/id", Prefix + "x/../Standard/id" })
            Assert.Throws<InvalidDataException>(() => List.Bind(id, bad));
        List.Bind(id, url);
        Assert.Equal(url, List.Search(id).AbsoluteUri);
        var other = List.Add(Query with { League = "New Я" }).Id;
        List.Bind(other, Prefix + "New%20%D0%AF/x");
        foreach (var part in new[] { "%2F", "%5C", "%2E", "%252F", "%00", "%23", "%3F", "%FF" })
            Assert.Throws<InvalidDataException>(() => List.Bind(List.Add(Query with { League = "A" + Uri.UnescapeDataString(part) + "B" }).Id, Prefix + "A" + part + "B/id"));
    }

    [Fact]
    public void FreshnessAndDeltaAreNotMarketRanges()
    {
        var id = List.Add(Query).Id;
        List.Mark(id, [80,100,110]);
        Assert.Null(List.Summary(id).DeltaPercent);
        clock.Now = clock.Now.AddMinutes(1);
        List.Mark(id, [80,90,70]);
        Assert.Equal(-20, List.Summary(id).DeltaPercent);
        Assert.Equal(80, List.Summary(id).Current?.Price);
        clock.Now = clock.Now.AddMinutes(61);
        Assert.Null(List.Summary(id).Current);
        List.Mark(id, [1]);
        Assert.Null(List.Summary(id).DeltaPercent);
        Assert.Equal(80, List.Summary(id).Last?.Price);
    }

    [Fact]
    public void ConcurrentWritersDoNotLoseCards()
    {
        Parallel.For(0, 20, i => List.Add(Query with { Name = i.ToString() }));
        Assert.Equal(20, List.Read().Length);
    }

    [Fact]
    public void ManualOnlyMedianHistoryAndCooldown()
    {
        var id = List.Add(Query).Id;
        List.Target(id, 80);
        Assert.Equal("empty", List.Mark(id, []).State);
        Assert.Equal("thin", List.Mark(id, [2,3]).State);
        Assert.Throws<InvalidDataException>(() => List.Mark(id, [0,2,3]));
        Assert.Throws<InvalidDataException>(() => List.Mark(id, [1,2,3,4,5,6]));
        var first = List.Mark(id, [100, 70, 90, 2]);
        Assert.Equal(80, Assert.Single(first.History).Price);
        Assert.True(Assert.Single(List.Read()).Alert!.Unread);
        List.Acknowledge(id);
        Assert.False(List.Mark(id, [1,2,3]).Alert!.Unread);
        List.Rearm(id);
        clock.Now = clock.Now.AddHours(1);
        Assert.False(List.Mark(id, [2,3,4]).Alert!.Fired);
        clock.Now = clock.Now.AddHours(5);
        List.Pause(id, true);
        Assert.False(List.Mark(id, [2,3,4]).Alert!.Fired);
        List.Pause(id, false);
        Assert.False(List.Mark(id, [2,3,4]).Alert!.Fired);
        for (int i = 0; i < 96; i++) { clock.Now = clock.Now.AddMinutes(1); List.Mark(id, [1,2,3]); }
        var last = List.Mark(id, []);
        Assert.True(last.Alert!.Fired);
        Assert.Equal(96, last.History.Length);
        Assert.Equal("empty", last.State);
        Assert.Contains("Z\"", File.ReadAllText(FileName));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{\"schemaVersion\":2,\"items\":[]}")]
    [InlineData("{\"schemaVersion\":1,\"items\":[null]}")]
    [InlineData("{\"schemaVersion\":1,\"items\":[],\"extra\":true}")]
    public void InvalidDataSurvivesWriteAttempt(string bad)
    {
        var id = List.Add(Query).Id;
        var original = File.ReadAllBytes(FileName);
        List.Pause(id, true);
        Assert.Equal(original, File.ReadAllBytes(FileName + ".bak"));
        File.WriteAllText(FileName, bad);
        Assert.Throws<InvalidDataException>(() => List.Add(Query));
        Assert.Equal(bad, File.ReadAllText(FileName));
        Assert.Equal(id, Assert.Single(List.ReadBackup()).Id);
        Assert.Equal(original, File.ReadAllBytes(FileName + ".bak"));
    }
}
