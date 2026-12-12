using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Sidekick;

public sealed record Area(string? Zone = null, string? Code = null, int? Level = null)
{
    public int? Act => Level switch { null or <= 0 => null, <= 15 => 1, <= 32 => 2, <= 45 => 3, <= 53 => 4, <= 60 => 5, _ => 6 };
}

public sealed partial class ZoneTracker(string path, Action<Area> changed)
{
    // BY_HANDLE_FILE_INFORMATION: all members are DWORDs, including FILETIME pairs.
    [StructLayout(LayoutKind.Sequential)]
    private struct Info
    {
        public uint Attributes, CreatedLo, CreatedHi, AccessLo, AccessHi, WrittenLo, WrittenHi,
            Volume, SizeHi, SizeLo, Links, IndexHi, IndexLo;
        public readonly long Length => ((long)SizeHi << 32) | SizeLo;
        public readonly bool Replaced(Info old) => Volume != old.Volume || IndexHi != old.IndexHi ||
            IndexLo != old.IndexLo || Length < old.Length ||
            (Length == old.Length && (WrittenLo != old.WrittenLo || WrittenHi != old.WrittenHi));
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int GetFileInformationByHandle(SafeFileHandle file, out Info info);

    [GeneratedRegex(@"\[SCENE\] Set Source \[(.+?)\]\s*$")] private static partial Regex Scene();
    [GeneratedRegex("Generating level (\\d+) area \"([^\"]+)\"")] private static partial Regex Level();
    [GeneratedRegex(@"\[LOADING SCREEN\] \((.+?)\)(?: Duration|\s*$)")] private static partial Regex Loading();
    [GeneratedRegex(@"^\(?(null|unknown)\)?$", RegexOptions.IgnoreCase)] private static partial Regex Invalid();

    private const int Chunk = 512 * 1024;
    private readonly Decoder decoder = Encoding.UTF8.GetDecoder();
    private Info? previous;
    private long offset;
    private bool waiting;
    private string pending = "";
    public Area Current { get; private set; } = new();
    public event Action<string[]>? Visited;
    internal event Action<PlayerBatch>? Players;
    internal event Action<Whisper[], bool>? Whispers;
    private readonly Queue<Whisper> inbox = new();
    private int deathIndex;

    public async Task WatchAsync(CancellationToken token, int interval = 350)
    {
        int delay = interval;
        while (!token.IsCancellationRequested)
        {
            bool ok = Tick();
            if (ok) delay = interval;
            await Task.Delay(delay, token).ConfigureAwait(false);
            delay = Math.Min(5000, delay * 2);
        }
    }

    public bool Tick()
    {
        bool notify;
        try
        {
            notify = ReadChunk();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException or NotSupportedException)
        {
            previous = null;
            Current = new();
            if (!waiting) changed(Current);
            waiting = true;
            return false;
        }
        waiting = false;
        if (notify) changed(Current);
        return true;
    }

    private bool ReadChunk()
    {
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (GetFileInformationByHandle(handle, out var info) == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        bool reset = previous is not Info old || info.Replaced(old);
        if (reset)
        {
            offset = Players == null ? Math.Max(0, info.Length - Chunk) : 0;
            deathIndex = 0;
            pending = "";
            decoder.Reset();
            Current = new();
        }
        previous = info;
        var before = Current;
        var batch = new PlayerBatch(reset);
        inbox.Clear();
        List<string> visits = [];
        // Elect once across the entire initial log, not just its first or last chunk.
        while (offset < info.Length)
        {
            int size = (int)Math.Min(Chunk, info.Length - offset);
            ParseChunk(handle, size, batch, visits, reset ? info.Length - Chunk : 0);
            if (!reset) break;
        }
        if (batch.HasEvents || reset) Players?.Invoke(batch);
        if (inbox.Count > 0) Whispers?.Invoke(inbox.ToArray(), reset);
        if (visits.Count > 0) Visited?.Invoke([.. visits]);
        return reset || before != Current || visits.Count > 0 || batch.HasEvents;
    }

    private void ParseChunk(SafeFileHandle handle, int size, PlayerBatch batch, List<string> visits, long visitStart)
    {
        if (offset < visitStart) size = (int)Math.Min(size, visitStart - offset);
        bool collectVisits = offset >= visitStart;
        byte[] bytes = new byte[size];
        int n = RandomAccess.Read(handle, bytes, offset);
        if (n == 0) throw new EndOfStreamException();
        offset += n;
        char[] chars = new char[Encoding.UTF8.GetMaxCharCount(n)];
        int count = decoder.GetChars(bytes, 0, n, chars, 0, false);
        var lines = (pending + new string(chars, 0, count)).Split('\n');
        pending = lines[^1];
        for (int i = 0; i < lines.Length - 1; i++)
        {
            var line = lines[i];
            if (line.Contains("] @", StringComparison.Ordinal))
            {
                if (Whispers != null && Whisper.Parse(line) is { } message)
                {
                    if (inbox.Count == Whisper.Limit) inbox.Dequeue();
                    inbox.Enqueue(message);
                }
                else
                {
                    // The whisper format is only documented, not verified against this client:
                    // keep an unmatched sample so a wrong regex is diagnosable, not silent.
                    Whisper.NoteUnparsed(line);
                }
                continue; // Chat text must not trigger player or zone events.
            }
            if (Players != null && batch.Parse(line, Current, ref deathIndex)) continue;
            var m = Level().Match(line);
            if (m.Success && int.TryParse(m.Groups[1].Value, out var level))
            {
                Current = Current with { Code = m.Groups[2].Value, Level = level };
                continue;
            }
            m = Scene().Match(line);
            if (!m.Success) m = Loading().Match(line);
            if (!m.Success) continue;
            var name = m.Groups[1].Value.Trim();
            if (name.Length == 0 || Invalid().IsMatch(name)) continue;
            Current = Current with { Zone = name };
            if (collectVisits && Visited != null) visits.Add(name);
        }
    }
}
