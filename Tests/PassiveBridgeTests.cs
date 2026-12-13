using System.Net;
using System.Text.Json;
using Sidekick;
using Xunit;

public sealed class PassiveBridgeTests(Xunit.Abstractions.ITestOutputHelper output) : IDisposable
{
    private readonly string root = Directory.CreateDirectory(Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ??
        Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
    public void Dispose() => Directory.Delete(root, true);
    private sealed class Handler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(PassiveGraph.Source, request.RequestUri!.AbsoluteUri);
            Assert.Equal(HttpMethod.Get, request.Method);
            Calls++;
            return Task.FromResult(respond());
        }
    }
    private static Task<JsonElement> Call(PassiveBridge bridge, string command, object input, PassivePlan? plan = null,
        string click = "test", CancellationToken token = default) => bridge.RequestAsync(JsonSerializer.SerializeToElement(new
        { method = "passives", args = new object[] { "passives:1", command, input, click } }), 100, plan, token);
    private static string? Error(JsonElement reply) => reply.GetProperty("error").GetString();
    private static JsonElement Value(JsonElement reply) => reply.GetProperty("value");
    private static string? Reason(JsonElement reply) => Value(reply).GetProperty("snapshot").GetProperty("reason").GetString();

    [Fact]
    public async Task DeniesUntrustedOrMalformedInputWithoutNetwork()
    {
        var handler = new Handler(() => new(HttpStatusCode.Redirect));
        var bridge = new PassiveBridge(root, "test", handler);
        foreach (var command in new[] { "passiveDownload", "passiveSelectSlot", "passiveSetTaken" })
            Assert.Equal("clickRequired", Error(await Call(bridge, command, new { }, click: "")));
        Assert.Equal("invalidRequest", Error(await Call(bridge, "passiveDownload", new { url = "bad" })));
        Assert.Equal("invalidRequest", Error(await Call(bridge, "passiveSelectSlot", new { slot = 0 })));
        Assert.Equal("invalidRequest", Error(await Call(bridge, "passiveSnapshot", new { path = root })));
        Assert.Equal("Reimport", Reason(await Call(bridge, "passiveSnapshot", new { })));
        Assert.Equal(0, handler.Calls);
        Assert.Equal("network", Error(await Call(bridge, "passiveDownload", new { })));
        Assert.Equal(1, handler.Calls);
        Assert.Empty(Directory.GetFileSystemEntries(root));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task RejectsWrongLengthEvenWithoutHeader(int delta)
    {
        var handler = new Handler(() => new(HttpStatusCode.OK)
        {
            Content = new StreamContent(new MemoryStream(new byte[PassiveGraph.Size + delta])) { Headers = { ContentLength = null } }
        });
        var bridge = new PassiveBridge(root, "test", handler);
        Assert.Equal("integrity", Error(await Call(bridge, "passiveDownload", new { })));
        Assert.Empty(Directory.GetFileSystemEntries(root));
    }

    private sealed class Pending : HttpMessageHandler
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException();
        }
    }

    [Fact]
    public async Task ProfileCancellationDoesNotPublishOrQueueCommands()
    {
        using var pending = new Pending();
        var bridge = new PassiveBridge(root, "test", pending);
        using var lifetime = new CancellationTokenSource();
        var download = Call(bridge, "passiveDownload", new { }, token: lifetime.Token);
        await pending.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("busy", Error(await Call(bridge, "passiveSelectSlot", new { slot = 1 })));
        lifetime.Cancel();
        Assert.Equal("cancelled", Error(await download));
        Assert.Empty(Directory.GetFileSystemEntries(root));
    }

    private sealed class OfficialAttribute : FactAttribute
    {
        public OfficialAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYSTONE_TEST_GRAPH"))) Skip = "Set WAYSTONE_TEST_GRAPH";
        }
    }

    [Official]
    public async Task OfficialBytesOfflineConfirmationIsolationAndFailedReplacement()
    {
        var bytes = File.ReadAllBytes(Environment.GetEnvironmentVariable("WAYSTONE_TEST_GRAPH")!);
        var handler = new Handler(() => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        var c = new Campaign(root, Path.Combine(AppContext.BaseDirectory, "data"));
        c.SetBuild(c.ImportBuild(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "2715.txt"))).Id);
        var plan = c.PassivePlan!;
        var bridge = new PassiveBridge(root, "test", handler);
        Task<JsonElement> Read() => Call(bridge, "passiveSnapshot", new { offset = 0 }, plan);
        Task<JsonElement> Select(int slot) => Call(bridge, "passiveSelectSlot", new { slot }, plan);
        Assert.Equal("SelectSlot", Reason(await Read()));
        Assert.Equal("MissingGraph", Reason(await Select(1)));
        var first = await Call(bridge, "passiveDownload", new { }, plan);
        Assert.DoesNotContain("Waystone", first.ToString());
        var snap = Value(first).GetProperty("snapshot");
        void CheckOption(JsonElement reply, int revision, int skill, int anchor, bool manual, double dx, double dy)
        {
            Assert.True(reply.GetProperty("ok").GetBoolean());
            Assert.True(Value(reply).GetProperty("confirmed").GetBoolean());
            Assert.Null(Reason(reply));
            var view = Value(reply).GetProperty("snapshot");
            Assert.Equal("Ready", view.GetProperty("status").GetString());
            Assert.Equal(snap.GetProperty("key").GetString(), view.GetProperty("key").GetString());
            Assert.Equal(revision, view.GetProperty("revision").GetInt32());
            var row = Assert.Single(view.GetProperty("options").EnumerateArray());
            output.WriteLine(row.GetRawText());
            Assert.Equal(7, row.GetPropertyCount());
            Assert.Equal(skill, row.GetProperty("skill").GetInt32());
            Assert.Equal(anchor, row.GetProperty("anchorSkill").GetInt32());
            Assert.Equal(1, row.GetProperty("cost").GetInt32());
            Assert.Equal(manual, row.GetProperty("manualChoice").GetBoolean());
            Assert.Equal(JsonValueKind.String, row.GetProperty("name").ValueKind);
            Assert.Equal(JsonValueKind.String, row.GetProperty("stat").ValueKind);
            var step = row.GetProperty("step");
            Assert.Equal(2, step.GetPropertyCount());
            Assert.Equal(dx, step.GetProperty("dx").GetDouble(), 1e-6);
            Assert.Equal(dy, step.GetProperty("dy").GetDouble(), 1e-6);
        }
        CheckOption(first, 0, 59779, 50986, false, -135.1, 220.59);
        var mark = new { key = snap.GetProperty("key").GetString(), revision = 0, skill = 59779, desiredState = true };
        Assert.Equal("invalidRequest", Error(await Call(bridge, "passiveSetTaken",
            new { mark.key, mark.revision, mark.skill, mark.desiredState, step = new { dx = 1, dy = 0 } }, plan)));
        CheckOption(await Call(bridge, "passiveSetTaken", mark, plan), 1, 42350, 59779, true, -483.647, 705.64);
        Assert.Equal("Stale", Reason(await Call(bridge, "passiveSetTaken", mark, plan)));
        bytes[0] ^= 1;
        Assert.Equal("integrity", Error(await Call(bridge, "passiveDownload", new { }, plan)));
        bridge = new PassiveBridge(root, "test", handler);
        var restored = await Read();
        Assert.Equal(1, Value(restored).GetProperty("slot").GetInt32());
        Assert.Equal("SelectSlot", Reason(restored));
        Assert.Equal(1, Value(await Select(1)).GetProperty("snapshot").GetProperty("revision").GetInt32());
        Assert.Equal(0, Value(await Select(2)).GetProperty("snapshot").GetProperty("revision").GetInt32());
        Assert.Equal("Stale", Reason(await Call(bridge, "passiveSetTaken", mark, plan)));
        var other = plan with { Context = plan.Context with { ImportId = Guid.NewGuid() } };
        Assert.Equal("SelectSlot", Reason(await Call(bridge, "passiveSnapshot", new { }, other)));
        Assert.Equal(0, Value(await Call(bridge, "passiveSelectSlot", new { slot = 1 }, other)).GetProperty("snapshot").GetProperty("revision").GetInt32());
        var file = Directory.GetFiles(root, "*.graph", SearchOption.AllDirectories).Single();
        var original = File.ReadAllBytes(file);
        File.WriteAllBytes(file, bytes);
        Assert.Equal("InvalidGraph", Reason(await Select(1)));
        Assert.Equal("InvalidGraph", Reason(await Call(bridge, "passiveSetTaken", mark, plan)));
        File.WriteAllBytes(file, original);
        Assert.Equal(1, Value(await Read()).GetProperty("snapshot").GetProperty("revision").GetInt32());
        CheckOption(await Call(bridge, "passiveSetTaken", mark with { revision = 1, desiredState = false }, plan),
            2, 59779, 50986, false, -135.1, 220.59);
        Assert.Equal(2, handler.Calls);
    }
}
