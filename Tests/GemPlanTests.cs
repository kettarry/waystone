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

    [Fact]
    public void OnlyNearestIntervalAndNoOrderWithinNextFromOrAcrossActs()
    {
        var c = Open();
        Assert.Equal("a34.clerics", Assert.Single(c.GemsFor(new("Jungle Ruins")).Next).Id);
        var plan = c.GemsFor(new("Chimeral Wetlands"));
        Assert.Contains(plan.Untimed, s => s.Id == "a34.clerics");
        Assert.Equal("a34.spectres", Assert.Single(plan.Next).Id);
        Assert.Equal("a34.clerics", Assert.Single(c.GemsFor(new("Infested Barrens")).Now).Id);
        var fourth = c.GemsFor(new("Journey's End"));
        Assert.Equal("noTimedSteps", fourth.Status);
        Assert.Contains(fourth.Untimed, s => s.Id == "a34.clerics" && s.Zone == null);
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
        var c = ModifiedData((_, steps) => steps.AsArray().Single(s => s!["id"]!.GetValue<string>() == "a34.spectres")!["zones"]![0] = "Chimeral Wetlands");
        var plan = c.GemsFor(new("Jungle Ruins"));
        Assert.Empty(plan.Next);
        Assert.Contains(plan.Untimed, s => s.Id == "a34.clerics");
        Assert.Contains(plan.Untimed, s => s.Id == "a34.spectres");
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
