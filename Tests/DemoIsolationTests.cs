using System.Text.Json;
using Sidekick;
using Xunit;

public sealed class DemoIsolationTests
{
    private sealed class NoNetwork : HttpMessageHandler
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            throw new HttpRequestException("Demo must not use the network.");
        }
    }

    // Run in a fresh testhost with POE2_SIDEKICK_DEMO=1 --filter DemoIsolationTests.
    [Fact]
    public async Task ProcessModeControlsStorageAndExternalActions()
    {
        bool demo = Environment.GetEnvironmentVariable("POE2_SIDEKICK_DEMO") == "1";
        string name = demo ? "Waystone-Demo" : "Waystone";
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), name), Store.Folder);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name), Updater.Local);
        if (!demo) return;
        Assert.Empty(Store.Log);
        List<object> events = [];
        var updater = new Updater(events.Add, default);
        Assert.False(updater.Auto);
        updater.SetAuto(true);
        Assert.False(updater.Auto);
        await updater.CheckAsync(true);
        await updater.InstallAsync(() => Assert.Fail("Unexpected close"));
        Assert.Equal(3, events.Count);
        Assert.All(events, e => Assert.Equal("error", JsonSerializer.SerializeToElement(e).GetProperty("state").GetString()));

        var tools = new ToolsBridge(new Watchlist(), Updater.Local, _ => Assert.Fail(), _ => Assert.Fail(), (_, _) => throw new Exception());
        foreach (var command in new[] { "tradeOpen", "watchOpen", "lootFollow", "lootExport", "lootOpenFolder", "lootProfile", "lootRelease" })
        {
            var result = await tools.RunAsync(command, JsonSerializer.SerializeToElement(new { }), default);
            Assert.False(result.GetProperty("ok").GetBoolean());
            Assert.Equal("demoDisabled", result.GetProperty("error").GetString());
        }
        using var offline = new NoNetwork();
        var passives = new PassiveBridge(Store.Folder, "test", offline);
        var request = JsonSerializer.SerializeToElement(new
        {
            method = "passives",
            args = new object[] { "passives:1", "passiveDownload", new { }, "test" }
        });
        var blocked = await passives.RequestAsync(request, request.GetRawText().Length, null, default);
        Assert.Equal(0, offline.Calls);
        Assert.Equal("demoDisabled", blocked.GetProperty("error").GetString());

        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(dir.FullName, "state.json");
            const string legacy = "{\"checked\":{}}";
            File.WriteAllText(path, legacy);
            Assert.Throws<InvalidDataException>(() => Progress.Open(path));
            Assert.Equal(legacy, File.ReadAllText(path));
        }
        finally { dir.Delete(true); }
    }
}
