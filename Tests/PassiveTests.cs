using System.Text.Json;
using Sidekick;
using Xunit;

public sealed class PassiveTests : IDisposable
{
    private readonly string root = Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private Campaign Open() => new(root, Path.Combine(AppContext.BaseDirectory, "data"));
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    private PassivePlan Import(string ids = "1,2,3,4,5", string extra = "", string cls = "0", string internalId = "0",
        string tag = "PathOfBuilding2", string version = "1_0")
    {
        var c = Open();
        var code = PobImportTests.Encode($"<{tag}><Tree><Spec classId='{cls}' classInternalId='{internalId}' nodes='{ids}' treeVersion='{version}'>{extra}</Spec></Tree></{tag}>");
        c.SetBuild(c.ImportBuild(code).Id);
        return Open().PassivePlan!;
    }

    private const string Data = """
        {"tree":"Default","classes":[{"name":"A","overridePairs":{"2":22}},{"name":"B","overridePairs":[]}],
         "skillOverrides":{"22":{"skill":22,"name":"Changed","stats":["stat"]}},"nodes":{
         "1":{"skill":1,"classStartIndex":[0,1],"name":"Start","stats":[],"in":["2","3"],"out":["6","7","8","9","10"]},
         "2":{"skill":2,"name":"Base","stats":[],"in":[],"out":["4","1"]},
         "3":{"skill":3,"name":"Other","stats":[],"in":[],"out":["4"]},
         "4":{"skill":4,"name":"Attribute","isGenericAttribute":true,"stats":[],"in":[],"out":["5"]},
         "5":{"skill":5,"name":"End","stats":[],"in":[],"out":[]},
         "6":{"skill":6,"name":"6","stats":[],"in":[],"out":[]},
         "7":{"skill":7,"name":"7","stats":[],"in":[],"out":[]},
         "8":{"skill":8,"name":"8","stats":[],"in":[],"out":[]},
         "9":{"skill":9,"name":"9","stats":[],"in":[],"out":[]},
         "10":{"skill":10,"name":"10","stats":[],"in":[],"out":[]},
         "11":{"skill":11,"classStartIndex":[2],"name":"Foreign","stats":[],"in":[],"out":[]},
         "12":{"skill":12,"ascendancyId":"B1","name":"Asc","stats":[],"in":["1"],"out":["5"]}}}
        """;
    private PassiveSession Session(PassivePlan? plan, string data = Data, string character = "one") =>
        new(plan, PassiveGraph.Parse(System.Text.Encoding.UTF8.GetBytes(data)), character, root);

    [Fact]
    public void PreMapLedger()
    {
        var plan = new PassivePlan(new("PathOfBuilding2", false, Guid.Parse("56137890-1234-4321-8765-123456789012"), 0, "0"),
            1, null, "1_0", [1, 2, 3, 4]);
        // SHA-256 of the ledger identity captured on 048c0bf with the original synthetic graph.
        const string legacyLedgerDigest = "bb2bf994db3cef8b6defeb1030beb48dc181be1e79200d605957c19426c0af40";
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "passives")).FullName, legacyLedgerDigest + ".json");
        var ledger = JsonSerializer.Serialize(new { key = legacyLedgerDigest, revision = 3, taken = new[] { 2 } });
        File.WriteAllText(file, ledger);
        var view = Session(plan, Data.ReplaceLineEndings("\n")).Snapshot();
        Assert.Equal(legacyLedgerDigest, view.Key);
        Assert.Equal(3, view.Revision);
        Assert.Equal(new[] { 2 }, view.Taken);
        Assert.Equal(ledger, File.ReadAllText(file));
    }

    private static string Positioned(string data, int skill, string fields) =>
        data.Replace($"\"skill\":{skill},", $"\"skill\":{skill},{fields},");

    [Theory]
    [InlineData(null)]
    [InlineData("\"x\":1")]
    [InlineData("\"x\":null,\"y\":1")]
    [InlineData("\"x\":1,\"y\":\"2\"")]
    [InlineData("\"x\":1e999,\"y\":1")]
    [InlineData("\"x\":-1e308,\"y\":1")]
    [InlineData("\"x\":1e308,\"y\":0")]
    public void UnusableGeometryDoesNotChangeAllocation(string? fields)
    {
        var data = Positioned(Data, 1, "\"x\":1e308,\"y\":0");
        var s = Session(Import("1,2"), fields == null ? data : Positioned(data, 2, fields));
        var view = s.Snapshot();
        var row = JsonSerializer.SerializeToElement(Assert.Single(view.Options), Store.Json);
        Assert.False(row.TryGetProperty("step", out _));
        Assert.Equal(6, row.GetPropertyCount());
        Assert.Equal("Changed", row.GetProperty("name").GetString());
        Assert.Equal("Complete", s.SetTaken(view.Key, 0, 2, true).Status);
    }

    [Fact]
    public void MissingMinimumAnchorDoesNotRedirectStep()
    {
        var data = Positioned(Data, 3, "\"x\":0,\"y\":0");
        var s = Session(Import(), Positioned(data, 4, "\"x\":0,\"y\":-5"));
        var key = s.Snapshot().Key;
        s.SetTaken(key, 0, 3, true);
        var both = Assert.Single(s.SetTaken(key, 1, 2, true).Options);
        Assert.Equal(2, both.AnchorSkill);
        Assert.False(JsonSerializer.SerializeToElement(both, Store.Json).TryGetProperty("step", out _));
        var remaining = s.SetTaken(key, 2, 2, false).Options.Single(x => x.Skill == 4);
        AssertStep(remaining, 3, 0, -5);
    }

    private static void AssertStep(PassiveOption option, int anchor, double dx, double dy)
    {
        Assert.Equal(anchor, option.AnchorSkill);
        var step = JsonSerializer.SerializeToElement(option, Store.Json).GetProperty("step");
        Assert.Equal(dx, step.GetProperty("dx").GetDouble(), 1e-6);
        Assert.Equal(dy, step.GetProperty("dy").GetDouble(), 1e-6);
    }

    [Fact]
    public void DiamondAndRevision()
    {
        var plan = Import();
        var s = Session(plan);
        var a = s.Snapshot();
        Assert.Equal(new[] { 2, 3 }, a.Options.Select(x => x.Skill));
        Assert.Equal("Changed", a.Options[0].Name);
        Assert.Equal("stat", a.Options[0].Stat);
        Assert.Equal("IllegalSkill", s.SetTaken(a.Key, 0, 4, true).Reason);
        Assert.Equal(1, s.SetTaken(a.Key, 0, 2, true).Revision);
        Assert.Equal(1, s.SetTaken(a.Key, 0, 2, true).Revision);
        Assert.Equal("Stale", Session(plan).SetTaken(a.Key, 0, 3, true).Reason);
        Assert.True(s.SetTaken(a.Key, 1, 3, true).Options.Single().ManualChoice);
        Assert.Equal(2, s.Snapshot().Options.Single().AnchorSkill);
        s.SetTaken(a.Key, 2, 4, true);
        Assert.Equal(4, s.SetTaken(a.Key, 3, 2, false).Revision);
        Assert.Equal(new[] { 4 }, s.SetTaken(a.Key, 4, 3, false).OffendingIds);
        Assert.Equal(2, Session(plan).Snapshot().Taken.Length);
        Assert.Empty(Session(plan, character: "two").Snapshot().Taken);
        Assert.NotEqual(a.Key, Session(plan with { SpecIndex = 2 }).Snapshot().Key);
        Assert.NotEqual(a.Key, Session(plan with { Context = plan.Context with { ClassId = 1, ClassInternalId = "1" } }).Snapshot().Key);
    }

    [Fact]
    public void AlternativesAndEmptyPlan()
    {
        var plan = Import("1,2,3,6,7,8,9,10");
        var data = Positioned(Data, 1, "\"x\":0,\"y\":0");
        foreach (int id in plan.Nodes.Where(i => i != 1))
            data = Positioned(data, id, $"\"x\":{id},\"y\":0");
        var s = Session(plan, data);
        foreach (int offset in new[] { 0, 5, 7 })
        {
            var page = s.Snapshot(offset);
            Assert.Equal(7, page.Available);
            Assert.Equal(offset == 5 ? 2 : 5, page.Options.Length);
            Assert.All(page.Options, row => AssertStep(row, 1, row.Skill, 0));
        }
        Assert.Equal(new[] { 2, 3, 6, 7, 8 }, s.Snapshot().Options.Select(x => x.Skill));
        Assert.Equal(new[] { 9, 10 }, s.Snapshot(5).Options.Select(x => x.Skill));
        Assert.Equal("NoOrdinaryTargets", Session(Import("1")).Snapshot().Status);
        Assert.Equal("Reimport", Session(null).Snapshot().Reason);
    }

    [Theory]
    [InlineData("1,2,5", "Disconnected")]
    [InlineData("1,2,99", "UnknownSkill")]
    [InlineData("1,11", "ClassConflict")]
    [InlineData("11", "ClassConflict")]
    [InlineData("2,3", "ClassConflict")]
    [InlineData("1,12,5", "AscendancyConflict")]
    public void RejectsEntirePlan(string ids, string reason) => Assert.Equal(reason, Session(Import(ids)).Snapshot().Reason);

    [Theory]
    [InlineData("<WeaponSet1 nodes='2'/>")]
    [InlineData("<Sockets><Socket nodeId='2' itemId='4'/></Sockets>")]
    [InlineData("<Overrides><AttributeOverride strNodes='3'/></Overrides>")]
    [InlineData("<Overrides><VariantOverride nodeId='2' effectId='x'/></Overrides>")]
    [InlineData("<Unknown/>")]
    public void SpecialXml(string extra) => Assert.Equal("Unsupported", Session(Import(extra: extra)).Snapshot().Reason);

    [Fact]
    public void ExcludedAscendancyCannotBridgeOrFinish()
    {
        var data = Data.Replace("\"name\":\"A\"", "\"name\":\"A\",\"ascendancies\":[{\"id\":\"A1\",\"name\":\"First\"}]").Replace("B1", "A1");
        var p = Import("1,12,5");
        var plan = p with { Context = p.Context with { AscendClassId = 1, AscendancyInternalId = "A1" } };
        Assert.Equal("Disconnected", Session(plan, data).Snapshot().Reason);
        Assert.Equal("NoOrdinaryTargets", Session(plan with { Nodes = [1, 12] }, data).Snapshot().Status);
        Assert.Equal("AscendancyConflict", Session(plan, Data).Snapshot().Reason);
        Assert.Equal("AscendancyConflict", Session(plan, data.Replace("\"First\"", "null")).Snapshot().Reason);
    }

    [Fact]
    public void RejectsConflictingBuildAndAmbiguousTree()
    {
        var c = Open();
        foreach (var (prefix, reason) in new[] { ("<Build className='B'/>", "ClassConflict"), ("<Build/><Build/>", "Unsupported") })
        {
            var code = PobImportTests.Encode($"<PathOfBuilding2>{prefix}<Tree><Spec treeVersion='1_0' nodes='1,2' classId='0' classInternalId='0'/></Tree></PathOfBuilding2>");
            c.SetBuild(c.ImportBuild(code).Id);
            Assert.Equal(reason, Session(Open().PassivePlan).Snapshot().Reason);
        }
    }

    [Fact]
    public void PersistenceAndRollback()
    {
        var plan = Import();
        var s = Session(plan);
        var key = s.Snapshot().Key;
        Assert.Equal("Stale", s.SetTaken("other", 0, 2, true).Reason);
        Assert.Equal(1, s.SetTaken(key, 0, 2, true).Revision);
        Assert.Equal(1, s.SetTaken(key, 1, 2, true).Revision);
        var file = Path.Combine(root, "passives", key + ".json");
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal("WriteFailed", s.SetTaken(key, 1, 3, true).Reason);
        Assert.Equal(new[] { 2 }, Session(Open().PassivePlan).Snapshot().Taken);
        foreach (var taken in new[] { new[] { 1 }, new[] { 5 }, new[] { 77 }, new[] { 2, 2 } })
        {
            File.WriteAllText(file, JsonSerializer.Serialize(new { key, revision = 4, taken }));
            Assert.Equal("InvalidMarks", s.Snapshot().Reason);
            Assert.Empty(s.SetTaken(key, 4, 3, true).Options);
        }
    }

    [Fact]
    public void LegacyAndNewImportAreNotImplicitlyMigrated()
    {
        var old = Session(Import());
        var key = old.Snapshot().Key;
        old.SetTaken(key, 0, 2, true);
        var c = Open();
        c.Check("rw.king", true);
        var path = Path.Combine(root, "builds", c.ActiveBuild + ".json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        json["pob"]!.AsObject().Remove("context");
        File.WriteAllText(path, json.ToJsonString());
        Assert.Equal(c.ActiveBuild, Open().ActiveBuild);
        Assert.Null(Open().PassivePlan);
        c.DeleteBuild(c.ActiveBuild!);
        var current = Session(Import()).Snapshot();
        Assert.NotEqual(key, current.Key);
        Assert.Empty(current.Taken);
        Assert.True(Open().Checks["rw.king"]);
    }

    private sealed class LocalGraphAttribute : FactAttribute
    {
        public LocalGraphAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYSTONE_TEST_GRAPH")))
                Skip = "Optional local integration: set WAYSTONE_TEST_GRAPH to the pinned GGG file";
        }
    }

    [LocalGraph]
    public void OfficialGraph()
    {
        var path = Environment.GetEnvironmentVariable("WAYSTONE_TEST_GRAPH")!;
        var graph = PassiveGraph.Load(path);
        Assert.Equal(5592, graph.Nodes.Count);
        var c = Open();
        PassivePlan Fixture(int id)
        {
            var code = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", id + ".txt"));
            c.SetBuild(c.ImportBuild(code).Id);
            return Open().PassivePlan!;
        }
        Assert.Equal("Version", PassiveSession.Open(Fixture(2666), "player", root, path).Snapshot().Reason);
        var plan = Fixture(2715);
        PassiveSession Reopen() => PassiveSession.Open(Open().PassivePlan, "player", root, path);
        var s = Reopen();
        var first = s.Snapshot();
        Assert.Equal("Ready", first.Status);
        Assert.Equal(2, first.Total);
        Assert.Equal(2, first.Excluded);
        var option = Assert.Single(first.Options);
        Assert.Equal(59779, option.Skill);
        Assert.Empty(first.Taken);
        AssertStep(option, 50986, -135.1, 220.59);
        Assert.Equal(57676, graph.Classes[3].Overrides[59779]);
        foreach (int id in new[] { 42350, 62386, 42459, 50986 })
            Assert.Equal("IllegalSkill", s.SetTaken(first.Key, 0, id, true).Reason);
        var next = Assert.Single(s.SetTaken(first.Key, 0, 59779, true).Options);
        Assert.Equal(42350, next.Skill);
        Assert.True(next.ManualChoice);
        AssertStep(next, 59779, -483.647, 705.64);
        var complete = Reopen().SetTaken(first.Key, 1, 42350, true);
        Assert.Equal("Complete", complete.Status);
        Assert.Empty(complete.Options);
        Assert.Equal(new[] { 42350 }, s.SetTaken(first.Key, 2, 59779, false).OffendingIds);
        var bytes = File.ReadAllBytes(path);
        bytes[^1] ^= 1;
        var fake = Path.Combine(root, "fake.json");
        File.WriteAllBytes(fake, bytes);
        Assert.Equal("InvalidGraph", PassiveSession.Open(plan, "player", root, fake).Snapshot().Reason);
        Assert.Equal(2, Reopen().Snapshot().Taken.Length);
        PassiveSession With(params int[] ids) => new(plan with { Nodes = ids }, graph, "player", root);
        Assert.Equal("Disconnected", With(50986, 42350).Snapshot().Reason);
        Assert.Equal("Unsupported", With(50986, 58058).Snapshot().Reason);
        var branch = With(50986, 59779, 42350, 97, 11311);
        Assert.Equal(new[] { 97, 11311, 42350 }, branch.SetTaken(branch.Snapshot().Key, 0, 59779, true).Options.Select(x => x.Skill));
        foreach (var (index, expected) in new[] { ("1", "Spell and Minion Damage"), ("7", "Spell Damage") })
        {
            var alt = Import("54447,4739,44871", cls: index, internalId: index);
            var view = new PassiveSession(alt, graph, "player", root).Snapshot();
            Assert.Equal(new[] { expected, "Energy Shield" }, view.Options.Select(x => x.Name));
        }
    }

    [LocalGraph]
    public void OfficialSiblingsAndAnchorOrder()
    {
        var graph = PassiveGraph.Load(Environment.GetEnvironmentVariable("WAYSTONE_TEST_GRAPH")!);
        var plan = Import("50986,59915,59779,97,14254,52442", cls: "3", internalId: "3");
        foreach (var (first, second) in new[] { (59915, 59779), (59779, 59915) })
        {
            var s = new PassiveSession(plan, graph, $"order-{first}", root);
            var key = s.Snapshot().Key;
            Assert.Equal(1, s.SetTaken(key, 0, first, true).Revision);
            var middle = Assert.Single(s.SetTaken(key, 1, second, true).Options);
            Assert.Equal(97, middle.Skill);
            AssertStep(middle, 59779, 135.1, 563.95);
            var siblings = s.SetTaken(key, 2, 97, true).Options;
            Assert.Equal(new[] { 14254, 52442 }, siblings.Select(x => x.Skill));
            Assert.All(siblings, row => Assert.Equal("Attack Speed", row.Name));
            AssertStep(siblings[0], 97, 142.028, 82);
            AssertStep(siblings[1], 97, -142.028, 82);
        }
    }

    [Fact]
    public void Guardrails()
    {
        Assert.Equal("Root", Session(Import(tag: "PathOfBuilding")).Snapshot().Reason);
        Assert.Equal("Version", Session(Import(version: "0_5")).Snapshot().Reason);
        Assert.Equal("ClassConflict", Session(Import(internalId: "1")).Snapshot().Reason);
        var plan = Import(extra: "<Overrides><AttributeOverride dexNodes=''/></Overrides><WeaponSet1 nodes=''/><Sockets/>");
        Assert.Equal("Ready", Session(plan).Snapshot().Status);
        Assert.Equal("Override", Session(plan, Data.Replace("\"2\":22", "\"2\":23")).Snapshot().Reason);
        foreach (var field in new[] { "unlockConstraint", "isFree", "isMastery", "isBlighted", "hideConnection", "isMultipleChoice", "unknown" })
            Assert.Equal("Unsupported", Session(plan, Data.Replace("\"skill\":4", $"\"skill\":4,\"{field}\":true")).Snapshot().Reason);
        Assert.Equal("MissingGraph", PassiveSession.Open(plan, "one", root, null).Snapshot().Reason);
        var file = Path.Combine(root, "graph.json");
        File.WriteAllText(file, Data);
        Assert.Equal("InvalidGraph", PassiveSession.Open(plan, "one", root, file).Snapshot().Reason);
    }
}
