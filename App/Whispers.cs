using System.Threading;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Sidekick;

internal sealed partial record Whisper(string Name, string Text, string Direction, DateTimeOffset At, bool Read)
{
    internal const int Limit = 50;

    [GeneratedRegex(@"\A\uFEFF?(?:(?<at>\d{4}/\d\d/\d\d \d\d:\d\d:\d\d) +(?:\d+ +[A-Fa-f0-9]+ +)?)?\[INFO Client \d+\] +@(?<dir>From|To) (?<name>[^:\r\n]+): ?(?<text>[^\r\n]*)\r?\z")]
    private static partial Regex Pattern();

    internal static Whisper? Parse(string line)
    {
        var match = Pattern().Match(line);
        if (!match.Success) return null;
        var name = match.Groups["name"].Value.Trim();
        var text = match.Groups["text"].Value;
        if (name.Length == 0 || string.IsNullOrWhiteSpace(text)) return null;
        var at = DateTimeOffset.Now;
        if (match.Groups["at"].Success && !DateTimeOffset.TryParseExact(match.Groups["at"].Value,
            "yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out at)) return null;
        bool outgoing = match.Groups["dir"].Value == "To";
        return new(name, text, outgoing ? "out" : "in", at, outgoing);
    }

    // Whisper lines from this client are not yet confirmed in the wild: if the format
    // differs, keep one sample per session so the regex can be fixed from evidence.
    private static int noted;
    internal static void NoteUnparsed(string line)
    {
        if (Interlocked.Increment(ref noted) > 5) return;
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Waystone", "whisper-debug.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTimeOffset.Now:O} UNPARSED {line}{Environment.NewLine}");
        }
        catch (IOException) { /* diagnostics must never break tracking */ }
        catch (UnauthorizedAccessException) { }
    }
}

internal sealed partial class Campaign
{
    public IEnumerable<object> Whispers => (state.Whispers ?? []).Select(w => new
    {
        w.Name, w.Text, w.Direction, w.At, w.Read, inviteCommand = "/invite " + w.Name, replyPrefix = "@" + w.Name + " "
    });
    public int WhisperUnread => state.Whispers?.Count(w => w.Direction == "in" && !w.Read) ?? 0;

    internal void ApplyWhispers(Whisper[] messages, bool replay)
    {
        var existing = state.Whispers ?? [];
        if (replay && state.Whispers != null)
        {
            // A full scan must not resurrect cleared messages or reset read flags.
            if (existing.Length == 0) return;
            var last = existing[^1];
            int index = Array.FindLastIndex(messages, w => w.At == last.At && w.Direction == last.Direction &&
                w.Name == last.Name && w.Text == last.Text);
            messages = index >= 0 ? messages[(index + 1)..] : [.. messages.Where(w => w.At > last.At)];
        }
        if (messages.Length != 0)
            SaveStats(state with { Whispers = [.. existing.Concat(messages).TakeLast(Whisper.Limit)] });
    }

    internal void MarkWhisperRead(int index)
    {
        if (state.Whispers is not { } items || (uint)index >= (uint)items.Length || items[index].Read) return;
        var copy = items.ToArray();
        copy[index] = copy[index] with { Read = true };
        SaveStats(state with { Whispers = copy });
    }

    internal void ClearWhispers() => SaveStats(state with { Whispers = [] });
}
