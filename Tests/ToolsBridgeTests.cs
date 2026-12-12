using System.Text.Json;
using Sidekick;
using Xunit;

public sealed class ToolsBridgeTests : IDisposable
{
    private readonly string root = Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly List<Uri> urls = [];
    private readonly List<string> folders = [];
    private readonly ToolsBridge bridge;
    private const string Url = "https://www.pathofexile.com/trade2/search/poe2/Standard/abc";
    private readonly object query = new { league = "Standard", currency = "ex", stats = new[] { new { id = "a", min = 1 } }, name = "Ring" };
    public ToolsBridgeTests()
    {
        bridge = new(new Watchlist(root, TimeProvider.System), root, urls.Add, folders.Add, (id, _) =>
        {
            if (id == "ns2-semi") throw new HttpRequestException("private secret " + root);
            var dir = Directory.CreateDirectory(Path.Combine(root, "Waystone", "Exports", id, "478915313"));
            foreach (var name in new[] { "LICENSE", "SHA256SUMS", "Waystone-NS2-Regular.filter" }) File.WriteAllText(Path.Combine(dir.FullName, name), "test");
            return Task.FromResult(dir.FullName);
        });
    }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
    private Task<JsonElement> Call(string method, object input) => bridge.RunAsync(method, JsonSerializer.SerializeToElement(input), default);
    private async Task<JsonElement> Ok(string method, object input)
    {
        var r = await Call(method, input);
        Assert.True(r.GetProperty("ok").GetBoolean(), r.ToString());
        return r.TryGetProperty("value", out var v) ? v : default;
    }
    private async Task Error(string method, object input, string code)
    {
        var r = await Call(method, input);
        Assert.Equal(JsonSerializer.Serialize(new { ok = false, error = code }), r.GetRawText());
    }
    [Fact]
    public async Task AtomicBoundCardAndManualLifecycle()
    {
        await Error("watchAdd", new { query, searchUrl = Url + "?secret" }, "invalidData");
        Assert.False(File.Exists(Path.Combine(root, "watchlist.json")));
        var card = await Ok("watchAdd", new { query, searchUrl = Url });
        var id = card.GetProperty("id").GetGuid();
        Assert.False(card.TryGetProperty("alert", out _));
        Assert.Equal(Url, card.GetProperty("searchUrl").GetString());
        await Error("watchBind", new { id, searchUrl = "file:///x" }, "invalidData");
        await Ok("watchOpen", new { id });
        Assert.Equal(Url, Assert.Single(urls).AbsoluteUri);
        await Ok("watchUnbind", new { id });
        await Error("watchOpen", new { id }, "notBound");
        await Ok("watchBind", new { id, searchUrl = Url + "2" });
        await Error("watchAck", new { id }, "noTarget");
        await Ok("watchTarget", new { id, target = 3, enabled = true });
        await Ok("watchPause", new { id, paused = false });
        var point = await Ok("watchMark", new { id, prices = new[] { 4, 2, 1 } });
        Assert.True(point.GetProperty("alert").GetProperty("unread").GetBoolean());
        var summary = await Ok("watchSummary", new { id });
        Assert.Equal(2, summary.GetProperty("current").GetProperty("price").GetDecimal());
        Assert.Equal(JsonValueKind.Null, summary.GetProperty("deltaPercent").ValueKind);
        await Ok("watchAck", new { id }); await Ok("watchRearm", new { id });
        await Ok("watchRemove", new { id });
        Assert.Equal(0, (await Ok("watchList", new { })).GetArrayLength());
        await Error("watchSummary", new { id }, "notFound");
    }
    [Theory]
    [InlineData("lootProfile")]
    [InlineData("tradeOpen")]
    public async Task EnvelopeLimitsAndClickProof(string command)
    {
        Task<JsonElement> Request(string key, int length) => bridge.RequestAsync(JsonSerializer.SerializeToElement(new
        {
            method = "tools", args = new object[] { "tools:1", command, new { }, key }
        }), length, default);
        Assert.Equal("clickRequired", (await Request("", 80)).GetProperty("error").GetString());
        Assert.Equal("invalidRequest", (await Request(bridge.ClickKey, 32769)).GetProperty("error").GetString());
        Assert.Empty(urls);
        Assert.True((await Request(bridge.ClickKey, 120)).GetProperty("ok").GetBoolean());
        Assert.Equal(command == "tradeOpen" ? "https://www.pathofexile.com/trade2" : LootCatalog.Profile.AbsoluteUri, Assert.Single(urls).AbsoluteUri);
    }

    [Fact]
    public async Task InvalidInputNeverWritesAndBackupSurvivesCorruption()
    {
        var id = (await Ok("watchAdd", new { query })).GetProperty("id").GetGuid();
        await Error("watchMark", new { id, prices = new[] { 1, 2, 3, 4, 5, 6 } }, "invalidData");
        await Error("watchBind", new { id, searchUrl = (string?)null }, "invalidRequest");
        await Error("watchPause", new { id }, "invalidRequest");
        await Error("watchAdd", new { query = new { league = "A", currency = "x", stats = Array.Empty<int>(), name = "R", path = root } }, "invalidRequest");
        await Error("watchAdd", new { query, searchUrl = Url }, "invalidData");
        var file = Path.Combine(root, "watchlist.json");
        Assert.False(File.Exists(file + ".bak"));
        await Ok("watchPause", new { id, paused = true });
        File.WriteAllText(file, "private secret");
        await Error("watchList", new { }, "invalidData");
        Assert.Equal(id, (await Ok("watchBackup", new { }))[0].GetProperty("id").GetGuid());
        Assert.Equal("private secret", File.ReadAllText(file));
    }

    [Fact]
    public async Task StrictInputsAndPinnedDestinations()
    {
        var id = "ns2-regular";
        await Error("open", new { id }, "unknownCommand");
        await Error("tradeOpen", new { url = "https://example.org/" }, "invalidRequest");
        await Error("tradeOpen", new { query }, "invalidRequest");
        await Error("lootFollow", new { id, url = Url }, "invalidRequest");
        await Error("lootExport", new { id = "../" }, "unknownFilter");
        await Error("lootOpenFolder", new { id, path = root }, "invalidRequest");
        await Error("lootOpenFolder", new { id }, "notExported");
        await Error("watchAdd", new { query, SearchUrl = Url }, "invalidRequest");
        await Error("watchTarget", new { id = Guid.NewGuid(), target = "1", enabled = true }, "invalidRequest");
        Assert.Empty(urls); Assert.Empty(folders);
        await Ok("lootFollow", new { id }); await Ok("lootRelease", new { }); await Ok("lootProfile", new { });
        Assert.Equal(new[] { LootCatalog.Follow(id), LootCatalog.Release, LootCatalog.Profile }, urls);
        await Error("lootExport", new { id = "ns2-semi" }, "network");
        Assert.Equal("{\"ok\":true}", (await Call("lootExport", new { id })).GetRawText());
        Assert.Empty(folders);
        await Error("lootExport", new { id }, "alreadyExported");
        var restarted = new ToolsBridge(new Watchlist(root, TimeProvider.System), root, urls.Add, folders.Add, (_, _) => throw new Exception());
        Assert.True((await restarted.RunAsync("lootOpenFolder", JsonSerializer.SerializeToElement(new { id }), default)).GetProperty("ok").GetBoolean());
        Assert.Equal(Path.Combine(root, "Waystone", "Exports", id, "478915313"), Assert.Single(folders));
        var info = await Ok("lootInfo", new { });
        Assert.True(info.GetProperty("filters")[0].GetProperty("exported").GetBoolean());
        File.Delete(Path.Combine(folders[0], "LICENSE"));
        await Error("lootOpenFolder", new { id }, "notExported");
        Assert.Single(folders);
    }
}