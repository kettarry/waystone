using Sidekick;
using Xunit;

public sealed class UpdaterTests
{
    [Theory]
    [InlineData("  Waystone-win-x64.zip\n", true)]
    [InlineData(" *Waystone-win-x64.zip\r\n", true)]
    [InlineData("  unrelated.zip", false)]
    [InlineData("  Waystone-win-x64.zip\nextra", false)]
    [InlineData("", false)]
    public void ChecksumBindsExactlyOneReleaseArchive(string suffix, bool valid)
    {
        string hash = new('a', 64);
        if (valid) Assert.Equal(hash, Updater.ParseChecksum(hash + suffix));
        else Assert.Throws<InvalidDataException>(() => Updater.ParseChecksum(hash + suffix));
        Assert.Throws<InvalidDataException>(() => Updater.ParseChecksum(new string('g', 64) + suffix));
    }

    [Fact]
    public void CleanupCannotDeleteTheInstallation()
    {
        string work = Path.Combine(AppContext.BaseDirectory, "update");
        UpdateInstaller.ValidateTarget(work + "-sibling", work);
        foreach (var target in new[] { work, Path.Combine(work, "other"), Path.Combine(work, "..", "UPDATE", "sub") })
            Assert.Throws<InvalidDataException>(() => UpdateInstaller.ValidateTarget(target, work));
    }
}
