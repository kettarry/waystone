using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Sidekick;

public sealed record PobBuild(string RootName, int? Level, string? ClassName, string? AscendClassName,
    string? TargetVersion, int ActiveSpec, IReadOnlyList<PobSpec> Specs, IReadOnlyList<PobGem> Gems, int ItemCount)
{
    // PoB numbers specifications starting at one.
    public PobSpec SelectedSpec => Specs[ActiveSpec - 1];
}

public sealed record PobSpec(string? Title, string TreeVersion, IReadOnlySet<int> Nodes,
    string? ClassInternalId, string? AscendancyInternalId, int? ClassId, int? AscendClassId,
    IReadOnlyList<PobWeaponSet> WeaponSets, IReadOnlyList<PobVariantOverride> Overrides,
    IReadOnlyList<PobSocket> Sockets)
{
    internal bool Unsupported { get; init; }
}
public sealed record PobWeaponSet(int Number, IReadOnlySet<int> Nodes);
public sealed record PobVariantOverride(int NodeId, string EffectId);
public sealed record PobSocket(int NodeId, int? ItemId);
public sealed record PobGem(string? GemId, string? SkillId, string? NameSpec, int? Level, int? Quality, bool? Enabled);

public static class PobImport
{
    private const int MaxInput = 1024 * 1024;
    private const int MaxXml = 8 * MaxInput;

    /// <exception cref="FormatException">Invalid or unsupported PoB share code.</exception>
    public static PobBuild Decode(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) throw new FormatException("Пустой код PoB.");
        if (code.Length > MaxInput) throw new FormatException("Код PoB превышает 1 МиБ.");
        var compact = new StringBuilder(code.Length);
        foreach (char c in code)
        {
            if (char.IsWhiteSpace(c)) continue;
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '='))
                throw new FormatException("Неверный Base64URL в коде PoB.");
            compact.Append(c switch { '-' => '+', '_' => '/', _ => c });
        }
        compact.Append('=', (4 - compact.Length % 4) % 4);
        byte[] packed;
        try { packed = Convert.FromBase64String(compact.ToString()); }
        catch (FormatException) { throw new FormatException("Неверный Base64URL в коде PoB."); }

        var root = ReadXml(Inflate(packed));
        if (root.Name != "PathOfBuilding2" && root.Name != "PathOfBuilding")
            throw new FormatException("Ожидался корень PathOfBuilding2 или PathOfBuilding.");
        var build = root.Element("Build");
        var tree = root.Element("Tree");
        var specs = tree?.Elements("Spec").Select(ParseSpec).ToArray() ?? [];
        if (specs.Length == 0) throw new FormatException("В дереве нет Spec.");
        int active = Number(tree, "activeSpec") ?? 1;
        if (active < 1 || active > specs.Length) throw new FormatException("Неверный индекс activeSpec.");
        if (root.Elements("Build").Skip(1).Any() || root.Elements("Tree").Count() != 1 || tree!.Elements().Any(e => e.Name != "Spec") ||
            tree.Attributes().Any(a => a.Name != "activeSpec"))
            specs[active - 1] = specs[active - 1] with { Unsupported = true };
        var gems = root.Elements("Skills").Elements("SkillSet").Elements("Skill").Elements("Gem")
            .Select(g => new PobGem((string?)g.Attribute("gemId"), (string?)g.Attribute("skillId"),
                (string?)g.Attribute("nameSpec"), Number(g, "level"), Number(g, "quality"),
                (string?)g.Attribute("enabled") switch
                {
                    null => null, "true" or "1" => true, "false" or "0" => false,
                    _ => throw new FormatException("Неверный флаг Gem.enabled.")
                })).ToArray();
        return new(root.Name.LocalName, Number(build, "level"), (string?)build?.Attribute("className"),
            (string?)build?.Attribute("ascendClassName"), (string?)build?.Attribute("targetVersion"),
            active, specs, gems, root.Elements("Items").Elements("Item").Count());
    }

    // ZLibStream may report ordinary EOF when the input ends before the checksum.
    private sealed class PackedStream(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        // Hold back the final byte so read-ahead cannot hide trailing data.
        private int Limit(int count) => (Length - Position) switch
        {
            0 when count > 0 => throw new InvalidDataException(),
            1 => Math.Min(count, 1),
            var remaining => Math.Min(count, Math.Max(0, (int)remaining - 1))
        };
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Limit(count));
        public override int Read(Span<byte> buffer) => base.Read(buffer[..Limit(buffer.Length)]);
    }

    private static string Inflate(byte[] packed)
    {
        using var source = new PackedStream(packed);
        using var output = new MemoryStream();
        try
        {
            using var zlib = new ZLibStream(source, CompressionMode.Decompress);
            byte[] buffer = new byte[16384];
            int n;
            while ((n = zlib.Read(buffer)) != 0)
            {
                if (output.Length + n > MaxXml) throw new FormatException("XML PoB превышает 8 МиБ.");
                output.Write(buffer, 0, n);
            }
            if (source.Position != source.Length) throw new InvalidDataException();
            return new UTF8Encoding(false, true).GetString(output.GetBuffer(), 0, (int)output.Length);
        }
        catch (InvalidDataException) { throw new FormatException("Повреждён или обрезан поток zlib."); }
        catch (DecoderFallbackException) { throw new FormatException("XML PoB не в UTF-8."); }
    }

    private static XElement ReadXml(string xml)
    {
        if (xml.StartsWith('\uFEFF')) xml = xml[1..];
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        try
        {
            // Enforce depth before allocating a LINQ to XML tree.
            using (var check = XmlReader.Create(new StringReader(xml), settings))
                while (check.Read())
                    if (check.NodeType == XmlNodeType.Element && check.Depth >= 32)
                        throw new FormatException("Глубина XML PoB превышает 32.");
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            return XElement.Load(reader);
        }
        catch (XmlException) { throw new FormatException("Некорректный XML PoB или запрещённый DTD."); }
    }

    private static PobSpec ParseSpec(XElement spec)
    {
        string? version = (string?)spec.Attribute("treeVersion");
        if (version is not ("1_0" or "0_5")) throw new FormatException("Неизвестная версия дерева treeVersion.");
        var sets = spec.Elements().Where(e => e.Name.Namespace == XNamespace.None &&
            e.Name.LocalName.StartsWith("WeaponSet", StringComparison.Ordinal))
            .Select(e => new PobWeaponSet(ParseId(e.Name.LocalName[9..], "WeaponSet"),
                string.IsNullOrEmpty((string?)e.Attribute("nodes")) ? new HashSet<int>() : Nodes(e))).ToArray();
        var overrides = spec.Elements("Overrides").Elements("VariantOverride")
            .Select(e => new PobVariantOverride(ParseId((string?)e.Attribute("nodeId"), "nodeId"),
                (string?)e.Attribute("effectId") ?? throw new FormatException("Нет effectId в VariantOverride."))).ToArray();
        var sockets = spec.Elements("Sockets").Elements("Socket")
            .Select(e => new PobSocket(ParseId((string?)e.Attribute("nodeId"), "nodeId"), Number(e, "itemId"))).ToArray();
        return new((string?)spec.Attribute("title"), version, Nodes(spec), (string?)spec.Attribute("classInternalId"),
            (string?)spec.Attribute("ascendancyInternalId"), Number(spec, "classId"), Number(spec, "ascendClassId"),
            sets, overrides, sockets) { Unsupported = !PlainSpec(spec) };
    }

    // Whitelist before discarding XML. URL is redundant and never followed.
    private static bool PlainSpec(XElement spec)
    {
        if (spec.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value))) return false;
        if (spec.Attributes().Any(a => a.Name.Namespace != XNamespace.None || a.Name.LocalName switch
        {
            "title" or "treeVersion" or "nodes" or "classId" or "classInternalId" or "ascendClassId" or "ascendancyInternalId" => false,
            "masteryEffects" => a.Value != "",
            "secondaryAscendClassId" => a.Value is not ("nil" or ""),
            _ => true
        })) return false;
        foreach (var e in spec.Elements())
        {
            if (e.Name == "URL" && !e.HasElements && !e.HasAttributes) continue;
            if (!string.IsNullOrWhiteSpace(e.Value)) return false;
            if (e.Name == "Overrides" && !e.HasAttributes && e.Elements().All(x =>
                x.Name == "AttributeOverride" && !x.HasElements && x.Attributes().All(a =>
                    (a.Name == "strNodes" || a.Name == "dexNodes" || a.Name == "intNodes") && a.Value == ""))) continue;
            if (e.Name == "Sockets" && !e.HasAttributes && e.Elements().All(x => x.Name == "Socket" &&
                !x.HasElements && x.Attributes().All(a => a.Name == "nodeId"))) continue;
            if (e.Name.Namespace == XNamespace.None && e.Name.LocalName.StartsWith("WeaponSet", StringComparison.Ordinal) &&
                !e.HasElements && e.Attributes().All(a => a.Name == "nodes" && a.Value == "")) continue;
            return false;
        }
        return true;
    }

    private static IReadOnlySet<int> Nodes(XElement element)
    {
        string? csv = ((string?)element.Attribute("nodes"))?.Trim(',');
        if (string.IsNullOrEmpty(csv)) throw new FormatException("Отсутствуют ID в nodes.");
        var nodes = new HashSet<int>();
        foreach (var value in csv.Split(','))
            if (!nodes.Add(ParseId(value.Trim(), "nodes"))) throw new FormatException("Повтор ID в nodes.");
        return nodes;
    }

    private static int? Number(XElement? element, string name) =>
        element?.Attribute(name) is { } value ? ParseId(value.Value, name) : null;

    private static int ParseId(string? value, string name) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int id)
            ? id : throw new FormatException($"Ожидалось десятичное число в {name}.");
}
