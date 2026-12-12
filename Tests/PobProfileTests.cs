using System.Text.Json;
using Sidekick;
using Xunit;

public sealed class PobProfileTests : IDisposable
{
    private readonly string root = Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private const string Id = "pob-e02847cf";
    private string Imports => Path.Combine(root, "builds");
    private string Profile => Path.Combine(Imports, Id + ".json");
    private Campaign Open() => new(root, Path.Combine(AppContext.BaseDirectory, "data"));
    private static string Code(int number = 2715) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", number + ".txt")).Trim();
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    [Theory]
    [InlineData(2715, 3, false)]
    [InlineData(2666, 7, true)]
    public void SavesActiveContextWithoutShareCode(int fixture, int index, bool blocked)
    {
        var code = Code(fixture);
        var info = Open().ImportBuild(code);
        var text = File.ReadAllText(Path.Combine(Imports, info.Id + ".json"));
        Assert.DoesNotContain(code, text);
        Assert.DoesNotContain("passive-skill-tree/", text);
        using var doc = JsonDocument.Parse(text);
        var context = doc.RootElement.GetProperty("pob").GetProperty("context");
        Assert.Equal("PathOfBuilding2", context.GetProperty("root").GetString());
        Assert.Equal(index, context.GetProperty("classId").GetInt32());
        Assert.Equal(blocked, context.GetProperty("unsupported").GetBoolean());
    }

    [Fact]
    public void ImportsTreeWithoutActsAndReopens()
    {
        var c = Open();
        var info = c.ImportBuild(Code());
        Assert.Equal(Id, info.Id);
        Assert.Equal("PoB: Duelist · Master at Arms", info.Name.Ru);
        Assert.Equal("1_0", info.VerifiedFor);
        Assert.Equal(5, info.Source!.NodeCount);
        using var doc = JsonDocument.Parse(File.ReadAllText(Profile));
        var step = Assert.Single(doc.RootElement.GetProperty("steps").EnumerateArray());
        Assert.Empty(step.GetProperty("acts").EnumerateArray());
        Assert.Equal("Цель дерева: 5 узлов: 42350, 42459, 50986, 59779, 62386", step.GetProperty("text").GetProperty("ru").GetString());
        Assert.Equal(info, Open().Builds.Last());
    }

    [Fact]
    public void ReimportReplacesAndSortsByTimestamp()
    {
        var c = Open();
        c.ImportBuild(Code());
        var second = c.ImportBuild(Code(2666));
        Assert.Equal(30, second.Source!.NodeCount);
        c.SetBuild(second.Id);
        Assert.Contains("Gems from PoB: Fragmentation Rounds", JsonSerializer.Serialize(c.Plan(), Store.Json));
        File.WriteAllText(Profile, "broken");
        c.ImportBuild(Code());
        Assert.Equal(2, Directory.GetFiles(Imports).Length);
        Assert.Equal(new[] { Progress.Builtin, Id, second.Id }, Open().Builds.Select(b => b.Id));
        Assert.Equal(second.Id, Open().ActiveBuild);
    }

    [Fact]
    public void RejectsBadImportsWithoutChangingCampaign()
    {
        var c = Open();
        foreach (var (bad, message) in new[] { ("", "Пустой"), ("!", "Неверный Base64URL"), ("AAAA", "поток zlib"),
            (PobImportTests.Encode("not xml"), "Некорректный XML"), (PobImportTests.Encode("<a/>"), "Ожидался корень"),
            (PobImportTests.Encode("<PathOfBuilding/>"), "нет Spec") })
            Assert.Contains(message, Assert.Throws<FormatException>(() => c.ImportBuild(bad)).Message);
        Assert.Single(c.Builds);
        Assert.False(Directory.Exists(Imports));
        Assert.Equal(Id, c.ImportBuild(Code()).Id);
    }

    [Fact]
    public void DeleteActiveFallsBackAndProtectsBuiltin()
    {
        var c = Open();
        c.SetBuild(c.ImportBuild(Code()).Id);
        c.Check("rw.king", true);
        c.Check("pob.tree.1", true);
        c = Open();
        Assert.Equal(Id, c.ActiveBuild);
        Assert.Throws<ArgumentException>(() => c.DeleteBuild(Progress.Builtin));
        Assert.Throws<ArgumentException>(() => c.DeleteBuild("../state"));
        c.DeleteBuild(Id);
        Assert.False(File.Exists(Profile));
        Assert.Equal(Progress.Builtin, Open().ActiveBuild);
        Assert.True(c.Checks["rw.king"]);
        Assert.False(c.Checks.ContainsKey("pob.tree.1"));
        Assert.Single(c.Builds);
    }

    [Fact]
    public void FailedSwitchRestoresImportedFile()
    {
        var c = Open();
        c.SetBuild(c.ImportBuild(Code()).Id);
        using var locked = File.Open(Path.Combine(root, "state.json"), FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.True(Record.Exception(() => c.DeleteBuild(Id)) is IOException or UnauthorizedAccessException);
        Assert.Equal(Id, Open().ActiveBuild);
        Assert.True(File.Exists(Profile));
    }

    [Fact]
    public void CorruptImportsAreLoggedWithoutMaskingOtherProfiles()
    {
        Open().ImportBuild(Code());
        File.WriteAllText(Path.Combine(Imports, "bad.json"), "{");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "data", "builds", Progress.Builtin + ".json"), Path.Combine(Imports, Progress.Builtin + ".json"));
        Assert.Equal(new[] { Progress.Builtin, Id }, Open().Builds.Select(b => b.Id));
        var log = File.ReadAllText(Path.Combine(root, "profiles.log"));
        Assert.Contains("bad.json", log);
        Assert.Contains(Progress.Builtin, log);
    }
}
