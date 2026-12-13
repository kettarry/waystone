using System.Text.Json;
using Sidekick;
using Xunit;

public sealed class InfernalistCampaignTests : IDisposable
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

    private static JsonElement Visit(Campaign c, string zone)
    {
        c.Visit(zone);
        return JsonSerializer.SerializeToElement(c.Payload(new(zone)), Store.Json).GetProperty("gemPlan");
    }

    // Match the single card: first available now, otherwise first available next.
    private static JsonElement Card(JsonElement plan, string id, string zone)
    {
        Assert.Equal("ready", plan.GetProperty("status").GetString());
        var step = plan.GetProperty("now").EnumerateArray().Concat(plan.GetProperty("next").EnumerateArray())
            .First(s => !s.TryGetProperty("waitingFor", out _));
        Assert.Equal(id, step.GetProperty("id").GetString());
        Assert.Equal(zone, step.GetProperty("zone").GetString());
        Assert.False(step.TryGetProperty("minLevel", out _));
        foreach (var lang in new[] { "ru", "en" })
            Assert.False(string.IsNullOrWhiteSpace(step.GetProperty("text").GetProperty(lang).GetString()));
        return step;
    }

    [Fact]
    public void ChecksAdvanceToNearestStationAndMissedStepsStayEarlier()
    {
        var c = Open();
        Card(Visit(c, "Clearfell"), "a1.spirits", "Freythorn");
        var gear = Card(Visit(c, "Vastiri Outskirts"), "a2.sceptre", "Vastiri Outskirts");
        Assert.Empty(gear.GetProperty("gems").EnumerateArray());
        Assert.Empty(gear.GetProperty("supports").EnumerateArray());
        c.Check("a2.sceptre", true);
        Card(Visit(c, "Traitor's Passage"), "a2.supports", "Keth");
        var support = Card(Visit(c, "Keth"), "a2.supports", "Keth");
        Assert.Equal("Raging Spirits", support.GetProperty("socketInto").GetString());
        Assert.Equal("Minion Splash I", support.GetProperty("supports")[0].GetString());
        c.Check("a2.supports", true);
        Card(Visit(c, "Keth"), "a2.golden", "The Lost City");
        var upgrade = Card(Visit(c, "The Lost City"), "a2.golden", "The Lost City");
        Assert.Contains("if", upgrade.GetProperty("text").GetProperty("en").GetString()!, StringComparison.OrdinalIgnoreCase);
        var field = Visit(c, "Deshar");
        Assert.Contains(field.GetProperty("earlier").EnumerateArray(), s => s.GetProperty("id").GetString() == "a2.golden");
        var curse = Card(field, "a2.ew", "Deshar");
        Assert.Equal("Elemental Weakness", curse.GetProperty("gems")[0].GetString());
        Assert.Equal(field.GetRawText(), Visit(c, "The Ardura Caravan").GetRawText());
        c.Check("a2.ew", true);
        Card(Visit(c, "The Ardura Caravan"), "a2.lightning", "The Spires of Deshar");
    }

    [Fact]
    public void OnlyPositiveReadinessUnlocksSwapAndSkippingDoesNotBlockDeshar()
    {
        const string valley = "Valley of the Titans";
        var c = Open();
        c.SetLevel(100);
        var before = Visit(c, valley);
        Card(before, "a2.armycheck", valley);
        var swap = before.GetProperty("now")[1];
        Assert.Equal("a2.arsonists", swap.GetProperty("id").GetString());
        Assert.Equal("a2.armycheck", swap.GetProperty("waitingFor").GetString());
        Assert.Empty(c.Checks);
        c.Check("a2.armycheck", true);
        var unlocked = Card(Visit(c, valley), "a2.arsonists", valley);
        Assert.Equal("Skeletal Arsonist", unlocked.GetProperty("gems")[0].GetString());
        c.Check("a2.armycheck", false);
        Assert.Equal(before.GetRawText(), Visit(c, valley).GetRawText());
        Card(Visit(c, "The Titan Grotto"), "a2.ew", "Deshar");
        Assert.Empty(c.Checks);
    }

    [Theory]
    [InlineData("Freythorn", "a1.spirits", "gem")]
    [InlineData("Sandswept Marsh", "a34.jeweller2", "gem")]
    [InlineData("The Azak Bog", "a3.gemrot", "gear")]
    [InlineData("Journey's End", "a4.resists", "defence")]
    [InlineData("Heart of the Tribe", "a34.clerics", "gem")]
    [InlineData("Oriath Harbour", "a5.sceptre", "gear")]
    [InlineData("Domain of the Beast", "a6.reserve", "gear")]
    [InlineData("Nexus of Nightmare", "a6.final", "defence")]
    public void FirstCardAtStation(string zone, string id, string kind)
    {
        var step = Card(Visit(Open(), zone), id, zone);
        Assert.Equal(kind, step.GetProperty("kind").GetString());
    }

    [Fact]
    public void VisitingOrSkippingOptionalCryptNeverConfirmsTheSkull()
    {
        var c = Open();
        c.SetLevel(100);
        Card(Visit(c, "Oriath Harbour"), "a5.sceptre", "Oriath Harbour");
        Card(Visit(c, "The Corrupted Expanse"), "a6.reserve", "Domain of the Beast");
        var skull = Card(Visit(c, "Blighted Crypt"), "a5.gemcrust", "Blighted Crypt");
        var text = skull.GetProperty("text").GetProperty("en").GetString()!;
        Assert.Contains("optional", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Gemcrust Skull", text);
        Card(Visit(c, "Domain of the Beast"), "a6.reserve", "Domain of the Beast");
        Assert.Empty(c.Checks);
    }

    [Fact]
    public void LegacyMarksSurviveWithoutGrantingNewReadiness()
    {
        Directory.CreateDirectory(root);
        string[] ids = ["a2.supports", "a2.arsonists", "a34.jeweller2", "a34.clerics", "gear.dawn", "asc.1", "def.res75", "rw.king"];
        File.WriteAllText(Path.Combine(root, "state.json"), JsonSerializer.Serialize(new { @checked = ids.ToDictionary(id => id, _ => true) }));
        var c = Open();
        Assert.Equal(ids.Order(), c.Checks.Where(pair => pair.Value).Select(pair => pair.Key).Order());
        Card(Visit(c, "Keth"), "a2.golden", "The Lost City");
        Card(Visit(c, "Sandswept Marsh"), "a3.gemrot", "The Azak Bog");
        Assert.Empty(Visit(c, "Heart of the Tribe").GetProperty("now").EnumerateArray());
    }
}
