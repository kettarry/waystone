using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sidekick;

internal sealed partial record Build
{
    internal PassivePlan? PassivePlan { get; init; }
    private static readonly JsonSerializerOptions ProfileJson = new(Store.Strict)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All),
        WriteIndented = true
    };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static BuildProfile ConvertProfile(string code)
    {
        var b = PobImport.Decode(code);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim()));
        var id = "pob-" + Convert.ToHexStringLower(hash.AsSpan(0, 4));
        var spec = b.SelectedSpec;
        var nodes = spec.Nodes.Order().ToArray();
        var cls = Clean(b.ClassName) ?? Clean(spec.ClassInternalId) ?? "?";
        var asc = Clean(b.AscendClassName) ?? Clean(spec.AscendancyInternalId);
        var name = "PoB: " + cls + (asc == null ? "" : " · " + asc);
        var gems = b.Gems.Select(g => new Gem(Clean(g.GemId), Clean(g.SkillId), Clean(g.NameSpec),
            g.Level, g.Quality, g.Enabled)).Where(g => g.NameSpec != null || g.SkillId != null || g.GemId != null).ToArray();
        Require(nodes.Length <= 8192 && gems.Length <= 1000, "tree/gems");
        List<Step> steps = [];
        AddList(steps, "tree", $"Цель дерева: {nodes.Length} узлов", $"Tree goal: {nodes.Length} nodes", nodes.Select(n => n.ToString()));
        if (gems.Length > 0)
            AddList(steps, "gem", "Гемы из PoB", "Gems from PoB", gems.Select(g => g.NameSpec ?? g.SkillId ?? g.GemId!));
        return new(1, 1, id, new(name, name), cls, asc, "pob", steps.ToArray(), VerifiedFor: spec.TreeVersion,
            Tree: new(spec.TreeVersion, nodes, SpecTitle: Clean(spec.Title)), Gems: gems,
            Pob: new(b.ActiveSpec, b.ItemCount, Clean(b.TargetVersion), b.Level,
                new(b.RootName, spec.Unsupported, Guid.NewGuid(), spec.ClassId, spec.ClassInternalId,
                    spec.AscendClassId, spec.AscendancyInternalId, Clean(b.ClassName), Clean(b.AscendClassName))),
            Source: new("pob", DateTimeOffset.UtcNow, spec.TreeVersion, nodes.Length));
    }

    // Keep complete entries together when the list exceeds the v1 text limit.
    private static void AddList(List<Step> steps, string kind, string ru, string en, IEnumerable<string> values)
    {
        var line = new StringBuilder();
        int part = 0;
        void Flush()
        {
            steps.Add(new($"pob.{kind}.{++part}", [], kind, new($"{ru}: {line}", $"{en}: {line}")));
            line.Clear();
        }
        foreach (var value in values)
        {
            if (line.Length > 0 && line.Length + value.Length + 4 + Math.Max(ru.Length, en.Length) > 512) Flush();
            if (line.Length > 0) line.Append(", ");
            line.Append(value);
        }
        if (line.Length > 0) Flush();
    }

    internal static Build Import(string code, string directory, Route route)
    {
        var profile = ConvertProfile(code);
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, profile.Id + ".json");
        var temp = file + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(profile, ProfileJson));
            var build = Read(temp, route, profile.Id);
            File.Move(temp, file, overwrite: true);
            return build;
        }
        finally { File.Delete(temp); }
    }
}
