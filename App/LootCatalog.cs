using System.Security.Cryptography;
using System.Text;

namespace Sidekick;

internal static class LootCatalog
{
    public const string Version = "1.0.0a";
    private const string ReleaseId = "478915313";
    private const string Repo = "NeverSinkDev/NeverSink-Filter-for-PoE2";
    private const string Commit = "a7d16509a938a7d9148b947eedf3ddcef2a0061a";
    public static readonly Uri Release = new($"https://github.com/{Repo}/releases/tag/{Version}");
    public static readonly Uri Profile = new("https://www.pathofexile.com/account/view-profile/NeverSink-3349/item-filters");
    private sealed record Asset(string Name, int Size, string Blob, string Sha256);
    private sealed record Variant(string Page, string Output, Asset Filter);
    private static readonly Asset License = new("LICENSE", 1066, "0d1f39fb4144b755f5d297418740ed1127a891b3",
        "57bbdd9f445bd351c40ee608e627e22c0ddf8bdcb2a969582d8e420463201ba0");
    private static Variant Lookup(string id) => id switch
    {
        "ns2-regular" => new("2gQ1Mofj", "Waystone-NS2-Regular.filter", new("NeverSink's filter 2 - 1-REGULAR.filter", 289592,
            "e02b2308b3e831f20eae90ccb6222507492c5a4c", "b666242be9beaac9859278cb02b7a169d045495a7c7f274302b837f81dad7538")),
        "ns2-semi" => new("ER174xSj", "Waystone-NS2-Semi.filter", new("NeverSink's filter 2 - 2-SEMI-STRICT.filter", 289635,
            "d5b61bee490c5a30ab969f6fa23a9083ae4df375", "70b523e3dca48d537aaff7c76155aa2ee5c622b49f92fd6269b67920ba34a168")),
        _ => throw new ArgumentException("Unknown filter.", nameof(id))
    };
    public static Uri Follow(string id) => new("https://www.pathofexile.com/item-filter/" + Lookup(id).Page);

    public static Task<string> ExportAsync(string id, CancellationToken token)
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!Path.IsPathFullyQualified(root)) throw new IOException("LocalApplicationData unavailable.");
        return ExportPinnedAsync(id, root, token);
    }

    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 2 * 1024 * 1024,
        DefaultRequestHeaders = { { "User-Agent", "Waystone" } }
    };
    internal static Task<string> ExportPinnedAsync(string id, string root, CancellationToken token) =>
        ExportCoreAsync(id, root, Client.GetByteArrayAsync, token);

    // Only the reviewed snapshot is supported. Never interpret remote filenames or resolve mutable tags.
    private static async Task<byte[]> Fetch(Asset asset, Func<Uri, CancellationToken, Task<byte[]>> get, CancellationToken token)
    {
        var url = new Uri($"https://raw.githubusercontent.com/{Repo}/{Commit}/{Uri.EscapeDataString(asset.Name)}");
        var bytes = await get(url, token).ConfigureAwait(false);
        if (bytes.Length != asset.Size || Convert.ToHexStringLower(SHA256.HashData(bytes)) != asset.Sha256)
            throw new InvalidDataException("Unexpected NeverSink content.");
        using var git = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        git.AppendData(Encoding.ASCII.GetBytes(FormattableString.Invariant($"blob {bytes.Length}\0")));
        git.AppendData(bytes);
        if (Convert.ToHexStringLower(git.GetHashAndReset()) != asset.Blob) throw new InvalidDataException("Git blob mismatch.");
        return bytes;
    }

    internal static async Task<string> ExportCoreAsync(string id, string localAppData, Func<Uri, CancellationToken, Task<byte[]>> get, CancellationToken token)
    {
        var variant = Lookup(id);
        string parent = Path.Combine(localAppData, "Waystone", "Exports", id);
        string destination = Path.Combine(parent, ReleaseId);
        if (Directory.Exists(destination)) throw new IOException("Export already exists.");
        var filter = await Fetch(variant.Filter, get, token).ConfigureAwait(false);
        var license = await Fetch(License, get, token).ConfigureAwait(false);
        string current = localAppData;
        foreach (string part in new[] { "Waystone", "Exports", id })
        {
            current = Path.Combine(current, part);
            if ((Directory.CreateDirectory(current).Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Unsafe export directory.");
        }
        string stage = Path.Combine(parent, $".{Guid.NewGuid():N}.tmp");
        Directory.CreateDirectory(stage);
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(stage, variant.Output), filter, token).ConfigureAwait(false);
            await File.WriteAllBytesAsync(Path.Combine(stage, License.Name), license, token).ConfigureAwait(false);
            string sums = $"{variant.Filter.Sha256}  {variant.Output}\n{License.Sha256}  LICENSE\n";
            await File.WriteAllTextAsync(Path.Combine(stage, "SHA256SUMS"), sums, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            Directory.Move(stage, destination);
            return destination;
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }
}
