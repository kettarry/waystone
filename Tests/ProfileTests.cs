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
    public void MigratesAll43IncludingFalseAndUnknown()
    {
        var data = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "route.json"))).RootElement;
        var rewards = data.GetProperty("rewards").EnumerateObject().Select(p => p.Name).ToArray();
        var steps = JsonDocument.Parse(File.ReadAllText(Profile)).RootElement.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("id").GetString()!).ToArray();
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
        Assert.Equal(43, kinds.Count);
        foreach (var r in rewards) { Assert.Equal("route", kinds[r]); Assert.Equal(old[r], v2.RouteChecked[r]); }
        foreach (var s in steps) { Assert.Equal("build", kinds[s]); Assert.Equal(old[s], v2.BuildChecked[Id][s]); }
        Assert.Equal(43, c.Checks.Count);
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
