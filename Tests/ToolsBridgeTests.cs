using System.Text.Json;
using Sidekick;
using Xunit;

public sealed class ToolsBridgeTests : IDisposable
{
    private readonly string root = Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly List<Uri> urls = [];
    private readonly ToolsBridge bridge;
    private const string Url = "https://www.pathofexile.com/trade2/search/poe2/Standard/abc";
    private readonly object query = new { league = "Standard", currency = "ex", stats = new[] { new { id = "a", min = 1 } }, name = "Ring" };
    public ToolsBridgeTests()
    {
        bridge = new(new Watchlist(root, TimeProvider.System), urls.Add);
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
    public async Task RemovedCommandsHaveNoSideEffects()
    {
        foreach (var command in new[] { "lootInfo", "lootFollow", "lootExport", "lootOpenFolder", "lootProfile", "lootRelease" })
        {
            object input = command is "lootInfo" or "lootProfile" or "lootRelease" ? new { } : new { id = "ns2-regular" };
            foreach (var key in new[] { "", bridge.ClickKey })
            {
                var message = JsonSerializer.SerializeToElement(new { method = "tools", args = new object[] { "tools:1", command, input, key } });
                var result = await bridge.RequestAsync(message, message.GetRawText().Length, default);
                Assert.Equal("{\"ok\":false,\"error\":\"unknownCommand\"}", result.GetRawText());
            }
        }
        Assert.Empty(urls);
        Assert.False(Directory.Exists(root));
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
    [Fact]
    public async Task EnvelopeLimitsAndClickProof()
    {
        Task<JsonElement> Request(string key, int length) => bridge.RequestAsync(JsonSerializer.SerializeToElement(new
        {
            method = "tools", args = new object[] { "tools:1", "tradeOpen", new { }, key }
        }), length, default);
        Assert.Equal("clickRequired", (await Request("", 80)).GetProperty("error").GetString());
        Assert.Equal("invalidRequest", (await Request(bridge.ClickKey, 32769)).GetProperty("error").GetString());
        Assert.Empty(urls);
        Assert.True((await Request(bridge.ClickKey, 120)).GetProperty("ok").GetBoolean());
        Assert.Equal("https://www.pathofexile.com/trade2", Assert.Single(urls).AbsoluteUri);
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
    public async Task StrictTradeInputs()
    {
        await Error("open", new { id = Guid.NewGuid() }, "unknownCommand");
        await Error("tradeOpen", new { url = "https://example.org/" }, "invalidRequest");
        await Error("tradeOpen", new { query }, "invalidRequest");
        await Error("watchAdd", new { query, SearchUrl = Url }, "invalidRequest");
        await Error("watchTarget", new { id = Guid.NewGuid(), target = "1", enabled = true }, "invalidRequest");
        Assert.Empty(urls);
    }
}