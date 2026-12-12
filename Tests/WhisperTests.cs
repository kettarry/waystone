using Sidekick;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

public sealed class WhisperTests(ITestOutputHelper output) : IDisposable
{
    private const string Prefix = "2026/12/05 11:42:14 4298421 3ef23348 [INFO Client 18484] ";
    private readonly string root = Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string Log => Path.Combine(root, "Client.txt");
    private string State => Path.Combine(root, "state.json");
    private Campaign Open() => new(root, Path.Combine(AppContext.BaseDirectory, "data"));
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
    private ZoneTracker Track(Campaign c)
    {
        var tracker = new ZoneTracker(Log, _ => { });
        tracker.Players += c.ApplyPlayers;
        tracker.Whispers += c.ApplyWhispers;
        Assert.True(tracker.Tick());
        return tracker;
    }

    [Fact]
    public void IncomingPreservesNameUnicodeAndCommands()
    {
        var c = Open();
        File.WriteAllText(Log, Prefix + "@From Alice 42: Привет: <offer> 5?\r\n");
        Track(c);
        var saved = JsonDocument.Parse(File.ReadAllText(State));
        using (saved)
        {
            var rows = saved.RootElement.GetProperty("whispers");
            output.WriteLine(rows.GetRawText());
            Assert.Equal(5, rows[0].EnumerateObject().Count());
        }
        var item = Assert.Single(Progress.Open(State).Whispers!);
        Assert.Equal("Alice 42", item.Name);
        Assert.Equal("Привет: <offer> 5?", item.Text);
        Assert.Equal("in", item.Direction);
        Assert.False(item.Read);
        Assert.Equal(1, c.WhisperUnread);
        var payload = JsonSerializer.SerializeToElement(new { c.Whispers, c.WhisperUnread }, Store.Json);
        var row = payload.GetProperty("whispers")[0];
        Assert.Equal("/invite Alice 42", row.GetProperty("inviteCommand").GetString());
        Assert.Equal("@Alice 42 ", row.GetProperty("replyPrefix").GetString());
        Assert.Equal(1, payload.GetProperty("whisperUnread").GetInt32());
    }

    [Fact]
    public void OutgoingIsReadAndDoesNotTriggerPlayerOrZone()
    {
        var c = Open();
        File.WriteAllText(Log, Prefix + "@To Bob: Me (Witch) is now level 42\n" + Prefix + "@To Bob: [SCENE] Set Source [Freythorn]\n");
        var tracker = Track(c);
        Assert.Null(c.Character);
        Assert.Null(tracker.Current.Zone);
        Assert.Equal(0, c.WhisperUnread);
        var rows = Progress.Open(State).Whispers!;
        Assert.Equal(2, rows.Length);
        Assert.All(rows, w => { Assert.True(w.Read); Assert.Equal("out", w.Direction); });
    }

    [Fact]
    public void RejectsChannelsSystemAndEmptyFields()
    {
        foreach (var text in new[] { "#Me: @From Bob: hi", "$Me: [INFO Client 1] @From Bob: hi", ": @From Bob: hi", "@From Bob:  \t", "@From  : hello", "@From Bob:" })
            Assert.Null(Whisper.Parse(Prefix + text));
    }

    [Fact]
    public void RejectedChatOnlyIncrementsBoundedSessionCounter()
    {
        var c = Open();
        File.WriteAllText(Log, string.Concat(Enumerable.Repeat(Prefix + "@Unknown subject: [SCENE] Set Source [Freythorn]\n", 200)));
        var tracker = Track(c);
        Assert.Equal(100, tracker.UnparsedWhispers);
        Assert.Null(tracker.Current.Zone);
        Assert.Empty(c.Whispers);
        Assert.DoesNotContain("subject", File.ReadAllText(State));
        var next = new ZoneTracker(Log, _ => { });
        Assert.True(next.Tick());
        Assert.Equal(0, next.UnparsedWhispers);
    }

    [Fact]
    public void FiftyFirstEvictsOldest()
    {
        var c = Open();
        File.WriteAllText(Log, string.Concat(Enumerable.Range(1, 50).Select(n => Prefix + $"@From A: msg{n}\n")));
        var tracker = Track(c);
        File.AppendAllText(Log, Prefix + "@From A: msg51\n");
        Assert.True(tracker.Tick());
        var rows = Progress.Open(State).Whispers!;
        Assert.Equal(50, rows.Length);
        Assert.Equal("msg2", rows[0].Text);
        Assert.Equal("msg51", rows[^1].Text);
        Assert.Equal(50, c.WhisperUnread);
        Assert.DoesNotContain("msg1", File.ReadAllText(State + ".bak"));
    }

    [Fact]
    public void MarkAndClearSurviveRestartAndLogReplay()
    {
        var c = Open();
        File.WriteAllText(Log, Prefix + "@From A: one\n");
        Track(c);
        c.MarkWhisperRead(0);
        File.AppendAllText(Log, Prefix + "@From B: two\n");
        var reopened = Open();
        Track(reopened);
        Assert.Equal(1, reopened.WhisperUnread);
        Assert.Collection(Progress.Open(State).Whispers!, a => Assert.True(a.Read), b => Assert.False(b.Read));
        reopened.ClearWhispers();
        var cleared = Open();
        var tracker = Track(cleared);
        Assert.Empty(cleared.Whispers);
        Assert.Equal(0, cleared.WhisperUnread);
        Assert.DoesNotContain("two", File.ReadAllText(State + ".bak"));
        File.AppendAllText(Log, Prefix + "@From C: three\n");
        Assert.True(tracker.Tick());
        Assert.Equal("three", Assert.Single(Progress.Open(State).Whispers!).Text);
        Assert.Equal(c.Revision, cleared.Revision);
    }
}
