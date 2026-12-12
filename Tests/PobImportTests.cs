using System.IO.Compression;
using System.Text;
using Sidekick;
using Xunit;
using Xunit.Abstractions;

public sealed class PobImportTests(ITestOutputHelper output)
{
    // Raw codes from https://github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2/pull/{pr}
    private static string Code(int pr) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", $"{pr}.txt")).Trim();

    private PobBuild ReadFixture(int pr)
    {
        var b = PobImport.Decode(Code(pr));
        var spec = b.SelectedSpec;
        output.WriteLine($"PR {pr}: {b.RootName} {b.ClassName}/{b.AscendClassName} spec={b.ActiveSpec}/{b.Specs.Count} " +
            $"treeVersion={spec.TreeVersion} nodes={spec.Nodes.Count} first(sorted)={string.Join(',', spec.Nodes.Order().Take(5))} " +
            $"gems={b.Gems.Count} items={b.ItemCount}");
        Assert.Equal("PathOfBuilding2", b.RootName);
        Assert.Equal("0_1", b.TargetVersion);
        return b;
    }

    [Fact]
    public void Fixture2715()
    {
        var b = ReadFixture(2715);
        Assert.Equal(85, b.Level);
        Assert.Equal("Duelist", b.ClassName);
        Assert.Equal("Master at Arms", b.AscendClassName);
        var s = Assert.Single(b.Specs);
        Assert.Equal("1_0", s.TreeVersion);
        Assert.Equal("3", s.ClassInternalId);
        Assert.Equal("Duelist1", s.AscendancyInternalId);
        Assert.Equal(3, s.ClassId);
        Assert.Equal(1, s.AscendClassId);
        Assert.True(s.Nodes.SetEquals([42350, 42459, 50986, 59779, 62386]));
        Assert.Empty(b.Gems);
        Assert.Equal(3, b.ItemCount);
    }

    [Fact]
    public void Fixture2666()
    {
        var b = ReadFixture(2666);
        Assert.Equal(2, b.ActiveSpec);
        Assert.Equal(2, b.Specs.Count);
        Assert.Equal("Manual Config", b.Specs[0].Title);
        Assert.Equal("Requirements", b.SelectedSpec.Title);
        Assert.Equal("0_5", b.SelectedSpec.TreeVersion);
        Assert.Equal(30, b.SelectedSpec.Nodes.Count);
        Assert.Equal(4, b.Gems.Count);
        Assert.Equal(new PobGem("Metadata/Items/Gem/SkillGemFragmentationRounds", "FragmentationRoundsAmmoPlayer",
            "Fragmentation Rounds", 20, 0, true), b.Gems[0]);
        Assert.Equal(14, b.ItemCount);
    }

    [Fact]
    public void MissingPaddingAndWhitespace() =>
        Assert.Equal("Duelist", PobImport.Decode(Code(2715).TrimEnd('=').Insert(17, " \r\n\t")).ClassName);

    internal static string Encode(string xml)
    {
        using var buffer = new MemoryStream();
        using (var z = new ZLibStream(buffer, CompressionLevel.Fastest, true)) z.Write(Encoding.UTF8.GetBytes(xml));
        return Convert.ToBase64String(buffer.ToArray()).Replace('+', '-').Replace('/', '_');
    }

    [Fact]
    public void SeparateWeaponSetsAndOverrides()
    {
        var b = PobImport.Decode(Encode("""
            <PathOfBuilding><Tree><Spec nodes="3,2" treeVersion="1_0">
              <WeaponSet2 nodes="4,5"/><Overrides><VariantOverride nodeId="3" effectId="option"/></Overrides>
              <Sockets><Socket nodeId="2" itemId="17"/></Sockets>
            </Spec></Tree></PathOfBuilding>
            """));
        Assert.Equal(1, b.ActiveSpec);
        var s = b.SelectedSpec;
        Assert.True(s.Nodes.SetEquals([2, 3]));
        var set = Assert.Single(s.WeaponSets);
        Assert.Equal(2, set.Number);
        Assert.True(set.Nodes.SetEquals([4, 5]));
        Assert.Equal(new PobVariantOverride(3, "option"), Assert.Single(s.Overrides));
        Assert.Equal(new PobSocket(2, 17), Assert.Single(s.Sockets));
    }

    private static void Reject(string code, string reason) =>
        Assert.Contains(reason, Assert.Throws<FormatException>(() => PobImport.Decode(code)).Message);

    [Theory]
    [InlineData("", "Пустой")]
    [InlineData(" \n", "Пустой")]
    [InlineData("!garbage!", "Base64URL")]
    [InlineData("A", "Base64URL")]
    [InlineData("AAAA", "zlib")]
    public void BadCode(string code, string reason) => Reject(code, reason);

    [Fact]
    public void TruncatedChecksum() => Reject(Code(2715)[..^4], "zlib");

    [Fact]
    public void TrailingData() => Reject(Code(2715).TrimEnd('=') + "AA", "zlib");

    [Theory]
    [InlineData("not XML", "XML")]
    [InlineData("<!DOCTYPE PathOfBuilding2><PathOfBuilding2/>", "DTD")]
    [InlineData("<other/>", "PathOfBuilding")]
    [InlineData("<PathOfBuilding2><Tree/></PathOfBuilding2>", "Spec")]
    [InlineData("<PathOfBuilding2><Tree><Spec treeVersion='9_9' nodes='1'/></Tree></PathOfBuilding2>", "treeVersion")]
    [InlineData("<PathOfBuilding2><Tree activeSpec='2'><Spec treeVersion='1_0' nodes='1'/></Tree></PathOfBuilding2>", "activeSpec")]
    [InlineData("<PathOfBuilding2><Tree><Spec treeVersion='1_0' nodes='1,1'/></Tree></PathOfBuilding2>", "nodes")]
    [InlineData("<PathOfBuilding2><Tree><Spec treeVersion='1_0' nodes='0xFF'/></Tree></PathOfBuilding2>", "nodes")]
    public void BadDocument(string xml, string reason) => Reject(Encode(xml), reason);

    [Fact]
    public void SizeAndDepthLimits()
    {
        Reject(new string('A', 1024 * 1024 + 1), "1 МиБ");
        Reject(Encode(new string('x', 8 * 1024 * 1024 + 1)), "8 МиБ");
        Reject(Encode(string.Concat(Enumerable.Repeat("<a>", 33)) + string.Concat(Enumerable.Repeat("</a>", 33))), "32");
    }
}
