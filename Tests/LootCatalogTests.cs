using Sidekick;
using Xunit;

public sealed class LootCatalogTests
{
    private sealed class LiveAttribute : FactAttribute
    {
        public LiveAttribute()
        {
            if (Environment.GetEnvironmentVariable("WAYSTONE_VERIFY_NS2") != "1") Skip = "Explicit GitHub smoke only";
        }
    }

    [Live]
    public async Task PinnedBundlesAndNoOverwrite()
    {
        string root = Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            foreach (string id in new[] { "ns2-regular", "ns2-semi" })
            {
                var dir = await LootCatalog.ExportPinnedAsync(id, root, default);
                Assert.Equal(Path.Combine(root, "Waystone", "Exports", id, "478915313"), dir);
                Assert.Single(Directory.GetFiles(dir, "*.filter"));
                Assert.Contains("MIT License", File.ReadAllText(Path.Combine(dir, "LICENSE")));
                Assert.Equal(2, File.ReadAllLines(Path.Combine(dir, "SHA256SUMS")).Length);
                await Assert.ThrowsAsync<IOException>(() => LootCatalog.ExportCoreAsync(id, root, (_, _) => throw new Exception(), default));
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("ns2-regular", "2gQ1Mofj")]
    [InlineData("ns2-semi", "ER174xSj")]
    public void OnlyKnownPages(string id, string slug)
    {
        Assert.Equal("https://www.pathofexile.com/item-filter/" + slug, LootCatalog.Follow(id).AbsoluteUri);
        Assert.Throws<ArgumentException>(() => LootCatalog.Follow(id + "/.."));
    }

    [Fact]
    public async Task CorruptDownloadNeverPublished()
    {
        var root = Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => LootCatalog.ExportCoreAsync("ns2-regular", root, (_, _) => Task.FromResult(new byte[289592]), default));
            Assert.False(Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any());
            await Assert.ThrowsAsync<ArgumentException>(() => LootCatalog.ExportCoreAsync("../other", root, (_, _) => throw new Exception(), default));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
