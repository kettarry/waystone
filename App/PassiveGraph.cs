using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace Sidekick;

internal sealed record PassiveContext(string Root, bool Unsupported, Guid ImportId, int? ClassId = null,
    string? ClassInternalId = null, int? AscendClassId = null, string? AscendancyInternalId = null,
    string? ClassName = null, string? AscendClassName = null);
internal sealed record PassivePlan(PassiveContext Context, int SpecIndex, string? Title, string Version, int[] Nodes);
internal sealed partial class Campaign
{
    internal PassivePlan? PassivePlan => Active?.PassivePlan;
}

internal sealed record PassiveLabel(string Name, string Stat, bool Unsupported);
internal sealed record PassiveNode(int Skill, PassiveLabel Label, int[] Starts, string? Ascendancy,
    bool ManualChoice, HashSet<int> Links, (double X, double Y)? Position);
internal sealed record PassiveClass(string Name, (string Id, string? Name)[] Ascendancies, Dictionary<int, int> Overrides);

internal sealed class PassiveGraph
{
    // External data © Grinding Gear Games. Same pin for download and every offline open.
    internal const string Tag = "1.0.0";
    internal const string Commit = "73854d1d3484e99dac5a4f82f3b6e0ab9ee45c18";
    internal const string Source = "https://raw.githubusercontent.com/grindinggear/poe2-skilltree-export/" + Commit + "/data.json";
    internal const string Digest = "765bcfa6f95d7361d8f0dbd820a38b32fe0a02ecf616bfbac75eba4b8e0f5966";
    internal const int AdapterRevision = 1;
    internal const int Size = 5_332_408;
    internal string Sha { get; }
    internal Dictionary<int, PassiveNode> Nodes { get; } = [];
    internal Dictionary<int, PassiveLabel> Overrides { get; } = [];
    internal PassiveClass[] Classes { get; }

    internal static PassiveGraph Load(string file)
    {
        using var stream = File.OpenRead(file);
        if (stream.Length != Size) throw new InvalidDataException();
        byte[] bytes = new byte[Size];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new InvalidDataException();
        Verify(bytes);
        return new(bytes, Digest);
    }

    internal static void Verify(byte[] bytes)
    {
        if (bytes.Length != Size || Convert.ToHexStringLower(SHA256.HashData(bytes)) != Digest)
            throw new InvalidDataException();
    }

    // In-memory adapter seam for synthetic tests. Never used by the file loader.
    internal static PassiveGraph Parse(byte[] bytes) => new(bytes, Convert.ToHexStringLower(SHA256.HashData(bytes)));

    private PassiveGraph(byte[] bytes, string sha)
    {
        Sha = sha;
        using var doc = JsonDocument.Parse(bytes, new() { AllowDuplicateProperties = false });
        var root = doc.RootElement;
        if (root.GetProperty("tree").GetString() != "Default") throw new InvalidDataException();
        Classes = root.GetProperty("classes").EnumerateArray().Select(ReadClass).ToArray();
        foreach (var item in root.GetProperty("skillOverrides").EnumerateObject())
        {
            int id = item.Value.GetProperty("skill").GetInt32();
            if (Id(item.Name) != id || !Overrides.TryAdd(id, Label(item.Value))) throw new InvalidDataException();
        }
        foreach (var item in root.GetProperty("nodes").EnumerateObject())
        {
            if (item.Name == "root") continue;
            var n = item.Value;
            int id = n.GetProperty("skill").GetInt32();
            HashSet<int> links = [];
            foreach (var field in new[] { "in", "out" })
                foreach (var link in n.GetProperty(field).EnumerateArray()) links.Add(Id(link.GetString()));
            int[] starts = n.TryGetProperty("classStartIndex", out var start) ? start.EnumerateArray().Select(x => x.GetInt32()).ToArray() : [];
            string? asc = n.TryGetProperty("ascendancyId", out var a) ? a.GetString() : null;
            if (asc == null && n.TryGetProperty("isAscendancyStart", out _)) throw new InvalidDataException();
            bool manual = n.TryGetProperty("isGenericAttribute", out var attr) && attr.GetBoolean();
            if (Id(item.Name) != id || !Nodes.TryAdd(id, new(id, Label(n), starts, asc, manual, links, Position(n))))
                throw new InvalidDataException();
        }
        foreach (var node in Nodes.Values)
            foreach (int id in node.Links)
            {
                if (!Nodes.TryGetValue(id, out var other)) throw new InvalidDataException();
                other.Links.Add(node.Skill);
            }
    }

    private static (double X, double Y)? Position(JsonElement node)
    {
        double? Coordinate(string field) => node.TryGetProperty(field, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double d) && double.IsFinite(d) ? d : null;
        return Coordinate("x") is double x && Coordinate("y") is double y ? (x, y) : null;
    }

    private static int Id(string? text) => int.Parse(text!, NumberStyles.None, CultureInfo.InvariantCulture);

    private static PassiveClass ReadClass(JsonElement c)
    {
        Dictionary<int, int> pairs = [];
        if (c.TryGetProperty("overridePairs", out var p))
        {
            if (p.ValueKind == JsonValueKind.Object)
            {
                foreach (var pair in p.EnumerateObject()) pairs.Add(Id(pair.Name), pair.Value.GetInt32());
            }
            else if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != 0) throw new InvalidDataException();
        }
        static string Text(JsonElement item, string field) => item.GetProperty(field).GetString() ?? throw new InvalidDataException();
        // Keep unnamed slots in place: removing Ranger2 would renumber Ranger3.
        (string, string?)[] asc = c.TryGetProperty("ascendancies", out var list)
            ? list.EnumerateArray().Select(x => (Text(x, "id"), x.GetProperty("name").GetString())).ToArray() : [];
        return new(Text(c, "name"), asc, pairs);
    }

    private static PassiveLabel Label(JsonElement n)
    {
        // Unknown fields are not safe transit nodes, even when another route exists.
        bool unsupported = n.EnumerateObject().Any(p => p.Name is not ("id" or "skill" or "name" or "icon" or "stats"
            or "group" or "orbit" or "orbitIndex" or "x" or "y" or "in" or "out" or "connections" or "classStartIndex"
            or "isNotable" or "isKeystone" or "isGenericAttribute" or "keystonesInRadius" or "recipe" or "flavourText"
            or "grantedStrength" or "grantedDexterity" or "grantedIntelligence"));
        return new(n.GetProperty("name").GetString() ?? throw new InvalidDataException(),
            string.Join("\n", n.GetProperty("stats").EnumerateArray().Select(x => x.GetString())), unsupported);
    }
}
