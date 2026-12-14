using System.Text.Json;
using Sidekick;
using Xunit;

public sealed class ProfileTests : IDisposable
{
    private const string Id = "builtin-infernalist";
    private readonly string root = Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string State => Path.Combine(root, "state.json");
    private string Backup => Path.Combine(root, "state.v1.backup.json");
    private string Profile => Path.Combine(root, "builds", Id + ".json");
    private Campaign Open() => new(root, root);
    public ProfileTests()
    {
        Directory.CreateDirectory(Path.Combine(root, "builds"));
        var data = Path.Combine(AppContext.BaseDirectory, "data");
        File.Copy(Path.Combine(data, "route.json"), Path.Combine(root, "route.json"));
        File.Copy(Path.Combine(data, "builds", Id + ".json"), Profile);
    }
    public void Dispose() => Directory.Delete(root, true);
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value, Store.Json);
    private static Dictionary<string, string> Items(Campaign c) => Json(c.Plan()).GetProperty("sections").EnumerateArray()
        .SelectMany(s => s.GetProperty("items").EnumerateArray()).ToDictionary(i => i.GetProperty("id").GetString()!, i => i.GetProperty("kind").GetString()!);

    [Fact]
    public void TownKeepsFieldAcrossRestart()
    {
        var c = Open();
        c.SetBuild(Id);
        c.SetLevel(12);
        var log = Path.Combine(root, "Client.txt");
        var tracker = new ZoneTracker(log, _ => { });
        tracker.Visited += zones => Array.ForEach(zones, c.Visit);
        File.WriteAllText(log, "[SCENE] Set Source [The Azak Bog]\n");
        Assert.True(tracker.Tick());
        Assert.Equal("The Azak Bog", c.LastFieldZone);
        File.AppendAllText(log, "[SCENE] Set Source [Clearfell Encampment]\n");
        Assert.True(tracker.Tick());
        var payload = Json(c.Payload(tracker.Current));
        Assert.Equal("Clearfell Encampment", payload.GetProperty("zone").GetString());
        Assert.Equal("The Azak Bog", payload.GetProperty("lastFieldZone").GetString());
        var steps = payload.GetProperty("nowSteps").EnumerateArray().ToArray();
        Assert.NotEmpty(steps);
        Assert.All(steps, s => Assert.Equal(3, s.GetProperty("act").GetInt32()));
        c.FlushVisits();
        var reopened = Open();
        Assert.Equal(12, reopened.Level);
        Assert.Equal(c.LastFieldZone, reopened.LastFieldZone);
        Assert.NotEmpty(reopened.NowSteps(tracker.Current));
        Console.WriteLine(File.ReadAllText(State));
        Console.WriteLine($"{tracker.Current.Zone}: {string.Join(", ", reopened.NowSteps(tracker.Current).Select(s => s.Id))}");
    }

    [Fact]
    public void FirstActAtLevelOneOffersFiveSteps()
    {
        var c = Open();
        c.SetBuild(Id);
        Assert.Equal(1, c.Level);
        var steps = c.NowSteps(new("Clearfell"));
        Assert.Equal(5, steps.Length);
        Assert.All(steps, s => Assert.StartsWith("a1.", s.Id));
        Assert.Equal(["Skeletal Sniper", "Volcano"], steps.Single(s => s.Id == "a1.sniper").Gems);
        Assert.Equal(["Multishot I"], steps.Single(s => s.Id == "a1.multishot").Supports);
    }

    [Fact]
    public void CheckedStepLeavesNowSteps()
    {
        var c = Open();
        c.SetBuild(Id);
        c.Check("a1.sniper", true);
        Assert.DoesNotContain(c.NowSteps(new("Clearfell")), s => s.Id == "a1.sniper");
    }

    [Fact]
    public void LevelGateIsInclusiveAndClamped()
    {
        var profile = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Profile))!;
        profile["steps"]![0]!["level"] = 12;
        File.WriteAllText(Profile, profile.ToJsonString());
        var c = Open();
        c.SetBuild(Id);
        var revision = c.Revision;
        c.SetLevel(9);
        Assert.DoesNotContain(c.NowSteps(new("Clearfell")), s => s.Id == "a1.sniper");
        c.SetLevel(12);
        Assert.Contains(c.NowSteps(new("Clearfell")), s => s.Id == "a1.sniper");
        c.SetLevel(200);
        Assert.Equal(100, Open().Level);
        c.SetLevel(-1);
        Assert.Equal(1, Open().Level);
        Assert.Equal(revision, c.Revision);
    }

    [Fact]
    public void LegacyStepsSupplyEmptyArrays()
    {
        var profile = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Profile))!;
        foreach (var step in profile["steps"]!.AsArray())
        {
            step!.AsObject().Remove("gems");
            step.AsObject().Remove("supports");
        }
        File.WriteAllText(Profile, profile.ToJsonString());
        var c = Open();
        c.SetBuild(Id);
        var first = c.NowSteps(new("Clearfell")).First();
        Assert.Empty(first.Gems);
        Assert.Empty(first.Supports);
    }

    [Fact]
    public void MigratesAll43IncludingFalseAndUnknown()
    {
        // v0.4.0 (71c8bfe): App/data/route.json rewards and builds/builtin-infernalist.json steps.
        string[] rewards =
        [
            "rw.king", "rw.ignagduk", "rw.crowbell", "rw.silverfist", "rw.una", "rw.candlemass",
            "rw.altar", "rw.garukhan", "rw.blackjaw", "rw.beira", "rw.deshar", "rw.heart"
        ];
        string[] steps =
        [
            "a1.sniper", "a1.multishot", "a1.frostbomb", "a1.contagion", "a1.spirits", "a1.lastgasp",
            "a2.supports", "a2.ew", "a2.arsonists", "a2.golden", "a2.jeweller",
            "a34.jeweller2", "a34.spectres", "a34.clerics",
            "tree.plan", "tree.attrs", "tree.key", "asc.1", "asc.2", "asc.3",
            "gear.minion", "gear.speed", "gear.spirit", "gear.flasks", "gear.runes", "gear.dawn", "gear.mantle",
            "def.res30", "def.res75", "def.charms", "def.vendor"
        ];
        var old = rewards.Concat(steps).ToDictionary(k => k, k => k is not ("rw.king" or "asc.2"));
        Assert.Equal(43, old.Count);
        old["rw.future"] = true;
        old["A1.sniper"] = false;
        string v1 = JsonSerializer.Serialize(new { @checked = old });
        File.WriteAllText(State, v1);
        var c = Open();
        Assert.Equal(v1, File.ReadAllText(Backup));
        Assert.Equal(Id, c.ActiveBuild);
        var v2 = Progress.Open(State);
        Assert.Equal(12, v2.RouteChecked.Count);
        Assert.Equal(31, v2.BuildChecked[Id].Count);
        Assert.Equal(2, v2.LegacyUnknown.Count);
        Assert.True(v2.LegacyUnknown["rw.future"]);
        Assert.False(v2.LegacyUnknown["A1.sniper"]);
        var kinds = Items(c);
        foreach (var r in rewards) { Assert.Equal("route", kinds[r]); Assert.Equal(old[r], v2.RouteChecked[r]); }
        foreach (var s in steps) { Assert.Equal("build", kinds[s]); Assert.Equal(old[s], v2.BuildChecked[Id][s]); }
        var checks = c.Checks;
        Assert.Equal(43, checks.Count);
        foreach (var id in rewards.Concat(steps)) Assert.Equal(old[id], checks[id]);
        foreach (var id in kinds.Keys.Except(rewards).Except(steps)) Assert.DoesNotContain(id, checks.Keys);
        c.Reset();
        Assert.Empty(Open().Checks);
        Assert.Equal(2, Progress.Open(State).LegacyUnknown.Count);
    }

    [Fact]
    public void SwitchPersistsAndScopesSharedIds()
    {
        string other = "builtin-second";
        File.WriteAllText(Path.Combine(root, "builds", other + ".json"), File.ReadAllText(Profile).Replace(Id, other));
        var c = Open();
        Assert.Null(c.ActiveBuild);
        c.SetBuild(Id);
        c.Check("a1.sniper", true);
        c.Check("rw.king", true);
        c.SetBuild(other);
        Assert.True(c.Checks["rw.king"]);
        Assert.False(c.Checks.ContainsKey("a1.sniper"));
        c.SetBuild(null);
        c = Open();
        Assert.Null(c.ActiveBuild);
        Assert.Equal(12, Items(c).Count);
        Assert.Throws<ArgumentException>(() => c.Check("a1.sniper", false));
        Assert.Throws<ArgumentException>(() => c.SetBuild("missing"));
        c.SetBuild(Id);
        c = Open();
        Assert.Equal(Id, c.ActiveBuild);
        Assert.True(c.Checks["a1.sniper"]);
        c.Check("a1.sniper", false);
        Assert.False(Open().Checks.ContainsKey("a1.sniper"));
    }

    [Fact]
    public void DisabledProfileIsNeutralInEveryZone()
    {
        var c = Open();
        c.SetBuild(Id);
        var tip = Json(c.Payload(new("Freythorn"))).GetProperty("buildTips")[0].GetString();
        Assert.Contains("Raging Spirits", tip);
        c.Check("a1.spirits", true);
        Assert.NotEqual(tip, Json(c.Payload(new("Freythorn"))).GetProperty("buildTips")[0].GetString());
        c.SetBuild(null);
        var route = JsonSerializer.Deserialize<Route>(File.ReadAllText(Path.Combine(root, "route.json")), Store.Strict)!;
        foreach (var zone in route.Zones.Keys.Append("Unknown"))
        {
            var payload = Json(c.Payload(new(zone, null, 11)));
            Assert.Empty(payload.GetProperty("buildTips").EnumerateArray());
            Assert.Empty(payload.GetProperty("buildTipsEn").EnumerateArray());
            Assert.DoesNotMatch("Skeletal|Sniper|Hellhound|Raging Spirits|Minion Skills|Altered Flesh|Bind Spectre", payload.ToString());
        }
    }

    [Fact]
    public void BrokenProfileIsLoggedAndCanReturn()
    {
        var original = File.ReadAllText(Profile);
        File.WriteAllText(Profile, "{");
        File.WriteAllText(State, """{"checked":{"a1.sniper":true,"rw.king":true}}""");
        var c = Open();
        Assert.Null(c.ActiveBuild);
        Assert.Empty(c.Builds);
        Assert.Contains(Id, File.ReadAllText(Path.Combine(root, "profiles.log")));
        Assert.True(c.Checks["rw.king"]);
        File.WriteAllText(Profile, original);
        Assert.True(Open().Checks["a1.sniper"]);
    }

    [Fact]
    public void RejectsDuplicateKeysIdsAndInvalidZoneLinks()
    {
        var valid = File.ReadAllText(Profile);
        foreach (var bad in new[] { valid.Replace("a1.sniper", "a1.spirits"), valid.Replace("Freythorn", "Utzaal"),
            valid.Replace("Freythorn", "Unknown"), valid.Insert(1, "\"revision\":1,"), valid.Replace("a1.sniper", "rw.king"),
            valid.Insert(1, "\"tree\":{\"version\":\"1\",\"nodes\":[1],\"order\":[2]},") })
        {
            File.WriteAllText(Profile, bad);
            Assert.Empty(Open().Builds);
        }
    }

    [Fact]
    public void InterruptedMigrationRetriesAtBothRenames()
    {
        File.WriteAllText(State, """{"checked":{"rw.king":true}}""");
        using (File.Open(State, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => Open());
        Assert.False(File.Exists(Backup));
        File.Move(State, Backup);
        Assert.True(Open().Checks["rw.king"]);
        Assert.True(Open().Checks["rw.king"]);
    }

    [Fact]
    public void FailedReplacementKeepsMemoryAndDisk()
    {
        var c = Open();
        c.Check("rw.king", true);
        using (File.Open(State, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.True(Record.Exception(() => c.Check("rw.king", false)) is IOException or UnauthorizedAccessException);
        Assert.True(c.Checks["rw.king"]);
        Assert.True(Open().Checks["rw.king"]);
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));
    }

    [Fact]
    public void EmptyLegacySelectsBuiltinAndCorruptionNeverReimports()
    {
        File.WriteAllText(State, """{"checked":{}}""");
        Assert.Equal(Id, Open().ActiveBuild);
        foreach (var broken in new[] { "{", "{}", "{\"checked\":null}", "{\"schemaVersion\":3}", "{\"checked\":{\"x\":true,\"x\":false}}" })
        {
            File.WriteAllText(State, broken);
            Assert.ThrowsAny<JsonException>(() => Open());
            Assert.Equal(broken, File.ReadAllText(State));
        }
    }
}
