using System.Text.Json;
using System.Text.Json.Nodes;
using Sidekick;
using Xunit;

public sealed class GemPlanTests : IDisposable
{
    private readonly string root = Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private static readonly string Data = Path.Combine(AppContext.BaseDirectory, "data");
    public void Dispose() => Directory.Delete(root, true);
    private Campaign Open()
    {
        var c = new Campaign(root, Data);
        c.SetBuild(Progress.Builtin);
        return c;
    }
    private static JsonElement Payload(Campaign c, Area area) => JsonSerializer.SerializeToElement(c.Payload(area), Store.Json);
    private static string[] Ids(JsonElement group) => group.EnumerateArray().Select(s => s.GetProperty("id").GetString()!).ToArray();

    [Fact]
    public void ClearfellAtTenWithoutChecksShowsFreythornInsteadOfRiverbank()
    {
        var c = Open();
        c.SetLevel(10);
        Assert.Empty(c.Checks);
        var payload = Payload(c, new("Clearfell"));
        var legacy = payload.GetProperty("nowSteps");
        bool grouped = payload.TryGetProperty("gemPlan", out var plan);
        var now = grouped ? plan.GetProperty("now") : legacy;
        var next = grouped ? plan.GetProperty("next") : legacy;
        Assert.DoesNotContain("a1.sniper", Ids(now).Concat(Ids(next)));
        Assert.Empty(Ids(now));
        Assert.Equal(["a1.spirits", "a1.lastgasp"], Ids(next));
        Assert.Equal("Raging Spirits", next[0].GetProperty("gems")[0].GetString());
        Assert.Equal(["Last Gasp", "Fire Attunement"], next[1].GetProperty("supports").Deserialize<string[]>()!);
        Assert.Equal(["a1.sniper"], Ids(plan.GetProperty("earlier")));
        Assert.Equal(["a1.multishot", "a1.frostbomb", "a1.contagion"], Ids(plan.GetProperty("untimed")));
        Assert.Equal("ready", plan.GetProperty("status").GetString());
        Assert.Equal(["status", "now", "next", "earlier", "untimed"], plan.EnumerateObject().Select(p => p.Name));
        string[] fields = ["id", "kind", "text", "gems", "supports", "act", "socketInto", "zone"];
        Assert.Equal(fields, next[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal([.. fields, "waitingFor"], next[1].EnumerateObject().Select(p => p.Name));
        Assert.All(next.EnumerateArray(), s => Assert.Equal("Freythorn", s.GetProperty("zone").GetString()));
        Assert.Equal("Raging Spirits", next[1].GetProperty("socketInto").GetString());
        Assert.Equal(5, legacy.GetArrayLength());
        Assert.Empty(c.Checks);
    }

    [Fact]
    public void FreythornZonePayloadUnlocksSupportOnlyUntilParentCheckIsUndone()
    {
        var c = Open();
        Area area = new("Freythorn");
        JsonElement Now()
        {
            var payload = Payload(c, area);
            Assert.All(payload.GetProperty("nowSteps").EnumerateArray(), s => Assert.False(s.TryGetProperty("waitingFor", out _)));
            return payload.GetProperty("gemPlan").GetProperty("now");
        }

        var before = Now();
        Assert.Equal(["a1.spirits", "a1.lastgasp"], Ids(before));
        Assert.False(before[0].TryGetProperty("waitingFor", out _));
        var support = JsonNode.Parse(before[1].GetRawText())!.AsObject();
        Assert.Equal("a1.spirits", support["waitingFor"]?.GetValue<string>());
        support.Remove("waitingFor");

        c.Check("a1.spirits", true);
        var after = Now();
        Assert.Equal(["a1.lastgasp"], Ids(after));
        Assert.Equal(support.ToJsonString(Store.Json), after[0].GetRawText());

        c.Check("a1.spirits", false);
        Assert.Equal(before.GetRawText(), Now().GetRawText());
    }

    [Fact]
    public void StartThenTownThenFreythornAndBack()
    {
        var c = Open();
        Area town = new("Clearfell Encampment");
        Assert.Equal("unknownPosition", c.GemsFor(town).Status);
        c.Visit("The Riverbank");
        Assert.Equal("a1.sniper", Assert.Single(c.GemsFor(new("The Riverbank")).Now).Id);
        c.Visit("The Hunting Grounds");
        c.Visit(town.Zone!);
        Assert.Equal("Hunting Grounds", c.LastFieldZone);
        Assert.Equal("a1.spirits", c.GemsFor(town).Next.First().Id);
        c.Visit("Freythorn");
        c.Visit(town.Zone!);
        c.FlushVisits();
        c = Open();
        Assert.Equal(["a1.spirits", "a1.lastgasp"], c.GemsFor(town).Now.Select(s => s.Id));
        c.Check("a1.spirits", true);
        Assert.Equal(["a1.lastgasp"], Ids(Payload(c, town).GetProperty("gemPlan").GetProperty("now")));
        c.Visit("Ogham Farmlands");
        Assert.Equal(["a1.sniper", "a1.lastgasp"], c.GemsFor(town).Earlier.Select(s => s.Id));
        c.Visit("The Grelwood");
        Assert.Equal("a1.lastgasp", Assert.Single(c.GemsFor(town).Next).Id);
        c.Check("a1.spirits", false);
        Assert.Equal(["a1.spirits", "a1.lastgasp"], c.GemsFor(town).Next.Select(s => s.Id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Unmapped")]
    [InlineData("Isle of Kin")]
    public void UnknownDoesNotUseAreaLevelCodeOrPreviousField(string? name)
    {
        var c = Open();
        c.Visit("Freythorn");
        var plan = c.GemsFor(new(name, "Freythorn", 10));
        Assert.Equal("unknownPosition", plan.Status);
        Assert.Empty(plan.Now);
        Assert.Empty(plan.Next);
        Assert.Empty(plan.Earlier);
        if (name == "Isle of Kin") Assert.All(plan.Untimed, s => Assert.Equal(4, s.Act));
        else Assert.Empty(plan.Untimed);
    }

    [Fact]
    public void NoBuildOrPobDoesNotInventTiming()
    {
        var c = new Campaign(root, Data);
        void CheckEmpty()
        {
            var plan = c.GemsFor(new("Clearfell"));
            Assert.Equal("noTimedSteps", plan.Status);
            Assert.Empty(plan.Now.Concat(plan.Next).Concat(plan.Earlier).Concat(plan.Untimed));
        }
        CheckEmpty();
        var code = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "2666.txt")).Trim();
        c.SetBuild(c.ImportBuild(code).Id);
        CheckEmpty();
    }

    private Campaign IntervalPlan(string otherZone)
    {
        var barrens = Step("barrens", "gem", "Infested Barrens");
        barrens["acts"] = new JsonArray(3, 4);
        var other = Step("other", "gem", otherZone);
        other["acts"] = new JsonArray(3);
        return Synthetic(other, barrens); // Put the potentially farther target first.
    }

    [Fact]
    public void OnlyNearestIntervalAndNoOrderWithinNextFromOrAcrossActs()
    {
        var c = IntervalPlan("Utzaal");
        Assert.Equal("barrens", Assert.Single(c.GemsFor(new("Jungle Ruins")).Next).Id);
        var plan = c.GemsFor(new("Chimeral Wetlands"));
        Assert.Equal("barrens", Assert.Single(plan.Untimed).Id);
        Assert.Empty(plan.Now.Concat(plan.Earlier));
        Assert.Equal("other", Assert.Single(plan.Next).Id);
        Assert.Equal("barrens", Assert.Single(c.GemsFor(new("Infested Barrens")).Now).Id);
        var fourth = c.GemsFor(new("Journey's End"));
        Assert.Equal("noTimedSteps", fourth.Status);
        Assert.Empty(fourth.Now.Concat(fourth.Next).Concat(fourth.Earlier));
        var untimed = Assert.Single(fourth.Untimed);
        Assert.Equal("barrens", untimed.Id);
        Assert.Null(untimed.Zone);
    }

    private Campaign ModifiedData(Action<JsonNode, JsonNode> edit)
    {
        var profile = Path.Combine("builds", Progress.Builtin + ".json");
        var route = JsonNode.Parse(File.ReadAllText(Path.Combine(Data, "route.json")))!;
        var build = JsonNode.Parse(File.ReadAllText(Path.Combine(Data, profile)))!;
        edit(route["stations"]!, build["steps"]!);
        Directory.CreateDirectory(Path.Combine(root, "builds"));
        File.WriteAllText(Path.Combine(root, "route.json"), route.ToJsonString());
        File.WriteAllText(Path.Combine(root, profile), build.ToJsonString());
        var c = new Campaign(Path.Combine(root, "state"), root);
        c.SetBuild(Progress.Builtin);
        return c;
    }

    [Fact]
    public void ProfileWithoutStartOrDependencyMetadataKeepsUntimedSteps()
    {
        var c = ModifiedData((_, steps) =>
        {
            foreach (var step in steps.AsArray())
            {
                step!.AsObject().Remove("actStart");
                step.AsObject().Remove("afterStep");
            }
        });
        var plan = c.GemsFor(new("Clearfell"));
        Assert.Equal("a1.spirits", Assert.Single(plan.Next).Id);
        Assert.Contains(plan.Untimed, s => s.Id == "a1.sniper");
        Assert.Contains(plan.Untimed, s => s.Id == "a1.lastgasp" && s.WaitingFor == null);
    }

    private static JsonObject Step(string id, string kind, string? zone = null, string? parent = null)
    {
        JsonObject step = new()
        {
            ["id"] = id, ["kind"] = kind, ["acts"] = new JsonArray(2),
            ["text"] = new JsonObject { ["ru"] = "Проверка", ["en"] = "Check" }
        };
        if (zone != null) step["zones"] = new JsonArray(zone);
        if (parent != null) step["afterStep"] = parent;
        return step;
    }

    private Campaign Synthetic(params JsonObject[] items) => ModifiedData((_, steps) =>
    {
        steps.AsArray().Clear();
        foreach (var item in items) steps.AsArray().Add(item);
    });

    [Theory]
    [InlineData("gear")]
    [InlineData("defence")]
    public void OnlySingleFieldCheckpointsJoinTheRoute(string kind)
    {
        var multi = Step("multi", kind, "Keth");
        multi["zones"]!.AsArray().Add("Deshar");
        var c = Synthetic(Step("general", kind), multi, Step("town", kind, "The Ardura Caravan"),
            Step("done", kind, "Vastiri Outskirts"), Step("check", kind, "Keth"), Step("later", kind, "Deshar"));
        c.Check("done", true);
        var plan = c.GemsFor(new("Traitor's Passage"));
        Assert.Equal("ready", plan.Status);
        Assert.Empty(plan.Now.Concat(plan.Earlier).Concat(plan.Untimed));
        var next = Assert.Single(plan.Next);
        Assert.Equal("check", next.Id);
        Assert.Equal(kind, next.Kind);
        Assert.Empty(next.Gems.Concat(next.Supports));
        c.Check("general", true);
        Assert.True(c.Checks["general"]);
    }

    [Theory]
    [InlineData("gear")]
    [InlineData("defence")]
    public void SwapWaitsForExplicitCheckpointEvenInTownAndAfterUndo(string kind)
    {
        var c = Synthetic(Step("keep", kind, "Keth"), Step("swap", "gem", parent: "keep"));
        c.SetLevel(100);
        var preview = c.GemsFor(new("Traitor's Passage")).Next;
        Assert.Equal("keep", Assert.Single(preview, s => s.WaitingFor == null).Id);
        Assert.Equal("keep", Assert.Single(preview, s => s.Id == "swap").WaitingFor);
        c.Visit("Keth");
        JsonElement Plan(string zone) => Payload(c, new(zone)).GetProperty("gemPlan");
        var before = Plan("Keth");
        var now = before.GetProperty("now");
        Assert.Equal(["keep", "swap"], Ids(now));
        Assert.Equal("keep", now[1].GetProperty("waitingFor").GetString());
        const string town = "The Ardura Caravan";
        c.Visit(town);
        c.FlushVisits();
        Assert.Equal(before.GetRawText(), Plan(town).GetRawText());
        Assert.Empty(c.Checks);
        c.Check("keep", true);
        c = new Campaign(Path.Combine(root, "state"), root);
        var unlocked = Plan(town).GetProperty("now");
        Assert.Equal(["swap"], Ids(unlocked));
        Assert.False(unlocked[0].TryGetProperty("waitingFor", out _));
        Assert.Equal("Keth", unlocked[0].GetProperty("zone").GetString());
        c.Check("keep", false);
        Assert.Equal(before.GetRawText(), Plan(town).GetRawText());
        Assert.Empty(c.Checks);
    }

    [Theory]
    [InlineData("rw.invalid", "Keth", "rw.invalid")]
    [InlineData("keep", "Keth", "missing")]
    [InlineData("keep", "Unmapped", "keep")]
    [InlineData("keep", "Clearfell", "keep")]
    [InlineData("keep", "The Ardura Caravan", "keep")]
    [InlineData("keep", null, "keep")]
    public void InvalidCheckpointCannotActivateProfile(string id, string? zone, string parent)
    {
        Assert.Throws<ArgumentException>(() => Synthetic(Step(id, "gear", zone), Step("swap", "gem", parent: parent)));
        Assert.Empty(new Campaign(Path.Combine(root, "state"), root).Builds);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AmbiguousStationHasNoPosition(int act)
    {
        var c = ModifiedData((stations, _) =>
        {
            var repeated = stations[0]!.DeepClone();
            repeated["act"] = act;
            stations.AsArray().Add(repeated);
        });
        var plan = c.GemsFor(new("Clearfell"));
        Assert.Equal("unknownPosition", plan.Status);
        Assert.Empty(plan.Now.Concat(plan.Next).Concat(plan.Earlier));
        Assert.Equal(6, plan.Untimed.Length);
    }

    [Fact]
    public void DifferentTargetsInSameIntervalAreNotOneConfirmedStage()
    {
        var c = IntervalPlan("Chimeral Wetlands");
        var plan = c.GemsFor(new("Jungle Ruins"));
        Assert.Equal("noTimedSteps", plan.Status);
        Assert.Empty(plan.Next);
        Assert.Contains(plan.Untimed, s => s.Id == "barrens" && s.Zone == "Infested Barrens");
        Assert.Contains(plan.Untimed, s => s.Id == "other" && s.Zone == "Chimeral Wetlands");
        c.Check("other", true);
        Assert.Equal("barrens", Assert.Single(c.GemsFor(new("Jungle Ruins")).Next).Id);
    }

    [Fact]
    public void ExplicitGateIncludesThresholdAndAppliesToFollowUp()
    {
        var c = ModifiedData((_, steps) => steps.AsArray().Single(s => s!["id"]!.GetValue<string>() == "a1.spirits")!["level"] = 12);
        Area area = new("Clearfell", Level: 35);
        c.SetLevel(11);
        Assert.Empty(c.GemsFor(area).Next);
        c.SetLevel(12);
        var next = Payload(c, area).GetProperty("gemPlan").GetProperty("next");
        Assert.Equal(["a1.spirits", "a1.lastgasp"], Ids(next));
        Assert.All(next.EnumerateArray(), step => Assert.Equal(12, step.GetProperty("minLevel").GetInt32()));
    }
}
