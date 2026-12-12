using System.Text;
using Sidekick;
using Xunit;

public sealed class PortTests : IDisposable
{
    private readonly string file;
    private readonly ZoneTracker tracker;
    private readonly List<string?> events = [];
    public PortTests()
    {
        var root = Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath();
        file = Path.Combine(root, Guid.NewGuid().ToString("N") + ".txt");
        tracker = new ZoneTracker(file, a => events.Add(a.Zone));
    }
    public void Dispose() { File.Delete(file); File.Delete(file + ".new"); }
    private static string Scene(string name) => $"[SCENE] Set Source [{name}]\r\n";
    private void Append(string data) { File.AppendAllText(file, data); Assert.True(tracker.Tick()); }

    [Fact]
    public void OrderedZones()
    {
        Append(Scene("Clearfell"));
        Append("Generating level 11 area \"G1_9\"\n" + Scene("Freythorn"));
        Append("Generating level 40 area \"G3_8\"\n" + Scene("The Azak Bog"));
        Assert.Equal(["Clearfell", "Freythorn", "The Azak Bog"], events);
        Assert.Equal(new Area("The Azak Bog", "G3_8", 40), tracker.Current);
        Assert.Equal(3, tracker.Current.Act);
        Append("[LOADING SCREEN] (Town) Duration = 1\n");
        Assert.Equal("Town", tracker.Current.Zone);
    }

    [Fact]
    public void IgnorePlaceholders()
    {
        Append(Scene("Clearfell"));
        Append(Scene("(null)"));
        Append(Scene("(unknown)"));
        Append("[LOADING SCREEN] (unknown) Duration = 1\n");
        Assert.Equal(["Clearfell"], events);
    }

    [Fact]
    public void ReplaceAndRewrite()
    {
        Append(Scene("one"));
        File.WriteAllText(file + ".new", Scene("two"));
        File.SetLastWriteTimeUtc(file + ".new", File.GetLastWriteTimeUtc(file));
        File.Move(file + ".new", file, true);
        tracker.Tick();
        File.WriteAllText(file, Scene("six"));
        File.SetLastWriteTimeUtc(file, DateTime.UnixEpoch);
        tracker.Tick();
        Assert.Equal(["one", "two", "six"], events);
    }

    [Fact]
    public async Task MissingThenCreated()
    {
        var ready = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource(3000);
        var worker = new ZoneTracker(file, a => { if (a.Zone != null) ready.TrySetResult(a.Zone); });
        var poll = worker.WatchAsync(cts.Token, 20);
        File.WriteAllText(file, Scene("Clearfell"));
        Assert.Equal("Clearfell", await ready.Task.WaitAsync(cts.Token));
        await cts.CancelAsync();
        try { await poll; } catch (OperationCanceledException) { }
    }

    [Fact]
    public void ReadFailureClearsAndRetries()
    {
        Append(Scene("old"));
        File.AppendAllText(file, Scene("new"));
        using (var locked = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            locked.Lock(0, locked.Length);
            Assert.False(tracker.Tick());
            Assert.Equal(new Area(), tracker.Current);
            locked.Unlock(0, locked.Length);
        }
        Assert.True(tracker.Tick());
        Assert.Equal(["old", null, "new"], events);
    }

    [Fact]
    public void SplitUtf8()
    {
        var bytes = Encoding.UTF8.GetBytes(Scene("Зона"));
        int cut = Array.IndexOf(bytes, (byte)0xD0) + 1;
        File.WriteAllBytes(file, bytes[..cut]);
        tracker.Tick();
        using (var stream = File.OpenWrite(file)) { stream.Position = cut; stream.Write(bytes[cut..]); }
        tracker.Tick();
        Assert.Equal("Зона", tracker.Current.Zone);
    }

    [Fact]
    public void ParsesOnlyItemHeader()
    {
        var item = ItemHeader.Parse("Item Class: Rings\r\nRarity: Rare\r\nStorm Band\r\nGold Ring\r\n--------\r\nItem Level: 80");
        Assert.Equal(new ItemHeader("Rare", "Storm Band", "Gold Ring"), item);
        Assert.Equal("Orb", ItemHeader.Parse("Rarity: Currency\nOrb\n--------\nStack").TypeLine);
        Assert.Throws<FormatException>(() => ItemHeader.Parse("not an item"));
        Assert.Throws<FormatException>(() => ItemHeader.Parse("Rarity: Rare\n--------\nsecret"));
        Assert.Throws<FormatException>(() => ItemHeader.Parse("Rarity: Rare\nA\0B"));
        Assert.Throws<FormatException>(() => ItemHeader.Parse("Rarity: Rare\n" + new string('x', 161)));
    }
}
