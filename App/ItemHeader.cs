namespace Sidekick;

internal sealed record ItemHeader(string Rarity, string Name, string TypeLine)
{
    internal static ItemHeader Parse(string text)
    {
        using var reader = new StringReader(text);
        string Field()
        {
            var value = reader.ReadLine()?.Trim();
            if (value is not { Length: > 0 and <= 160 } || value.Any(char.IsControl) || value.StartsWith("--------", StringComparison.Ordinal))
                throw new FormatException();
            return value;
        }

        var rarity = Field();
        if (rarity.StartsWith("Item Class:", StringComparison.Ordinal)) rarity = Field();
        if (!rarity.StartsWith("Rarity:", StringComparison.Ordinal) || rarity.Length == 7) throw new FormatException();
        var name = Field();
        var type = reader.Peek() is -1 or '-' ? name : Field();
        return new(rarity[7..].Trim(), name, type);
    }
}
