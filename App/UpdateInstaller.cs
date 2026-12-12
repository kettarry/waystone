using System.Diagnostics;

namespace Sidekick;

internal static class UpdateInstaller
{
    private const string Exe = "Waystone.exe";
    private static string Stage => Path.Combine(Updater.Work, Updater.VersionText);
    private static string Signal(int pid) => $@"Local\Waystone.Update.{pid}";

    internal static void ValidateTarget(string target, string work)
    {
        // Cleanup recursively removes work after restart, never install beneath it.
        string relative = Path.GetRelativePath(work, target);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("Перенеси Waystone из временной папки обновления в отдельную папку.");
    }

    public static void Validate(string folder, string version)
    {
        string[] required = [Exe, "Waystone.dll", "Waystone.runtimeconfig.json", "coreclr.dll", "Bridge.js",
            "Waystone.deps.json", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll",
            "renderer/index.html", "data/route.json", "data/builds/builtin-infernalist.json", "data/zones.json", "assets/icon.ico"];
        if (required.Any(f => !File.Exists(Path.Combine(folder, f))) ||
            FileVersionInfo.GetVersionInfo(Path.Combine(folder, Exe)).ProductVersion != version)
            throw new InvalidDataException("Архив неполный или версия Waystone не совпадает с релизом.");
    }

    // Run the staged copy: the installed apphost and CLR must both be unlocked during replacement.
    public static async Task StartAsync(string stage, CancellationToken token)
    {
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, Signal(Environment.ProcessId));
        using var child = Process.Start(new ProcessStartInfo(Path.Combine(stage, Exe))
        {
            UseShellExecute = false, WorkingDirectory = Updater.Work,
            ArgumentList = { "--apply-update", stage, Environment.ProcessId.ToString() }
        }) ?? throw new IOException();
        var timer = Stopwatch.StartNew();
        while (!signal.WaitOne(0))
        {
            if (child.HasExited || timer.Elapsed > TimeSpan.FromSeconds(15))
                throw new TimeoutException("Не удалось запустить установщик. Waystone останется открыт.");
            await Task.Delay(50, token);
        }
    }

    public static void Apply(string[] args)
    {
        try
        {
            if (args.Length != 3 || !int.TryParse(args[2], out int pid) ||
                !Path.GetFullPath(args[1]).Equals(Stage, StringComparison.OrdinalIgnoreCase) ||
                !Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory).Equals(Stage, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Неверная папка обновления.");
            using var parent = Process.GetProcessById(pid);
            string previous = parent.MainModule!.FileName;
            if (!Path.GetFileName(previous).Equals(Exe, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Не найден запущенный Waystone.");
            string target = Path.GetDirectoryName(previous)!;
            ValidateTarget(target, Updater.Work);
            Validate(Stage, Updater.VersionText);
            using (var signal = EventWaitHandle.OpenExisting(Signal(pid))) signal.Set();
            if (!parent.WaitForExit(30000)) throw new TimeoutException("Waystone не закрылся за 30 секунд. Установка отменена.");
            using (var guard = new Mutex(true, @"Local\Waystone.Native", out bool exclusive))
            {
                if (!exclusive) throw new InvalidDataException("Открыта другая копия Waystone. Установка отменена.");
                try { ReplaceFiles(target); }
                finally { guard.ReleaseMutex(); }
            }
            using var restarted = Process.Start(new ProcessStartInfo(previous)
            {
                WorkingDirectory = target, UseShellExecute = false,
                ArgumentList = { "--updated", Environment.ProcessId.ToString() }
            }) ?? throw new IOException();
        }
        catch (Exception ex)
        {
            MessageBox.Show(Updater.Log(ex), "Waystone", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void ReplaceFiles(string target)
    {
        var changed = new Stack<(string Path, string? Backup)>();
        string rollback = Directory.CreateDirectory(Path.Combine(Updater.Work, $"backup-{Guid.NewGuid():N}")).FullName;
        try
        {
            foreach (var source in Directory.EnumerateFiles(Stage, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(Stage, source);
                string dest = Path.Combine(target, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                string? backup = null;
                if (File.Exists(dest))
                {
                    backup = Path.Combine(rollback, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    File.Copy(dest, backup);
                }
                string tmp = dest + $".{Environment.ProcessId}.new";
                try
                {
                    File.Copy(source, tmp);
                    File.Move(tmp, dest, true);
                    changed.Push((dest, backup));
                }
                finally { File.Delete(tmp); }
            }
        }
        catch
        {
            foreach (var entry in changed)
            {
                try
                {
                    if (entry.Backup == null) File.Delete(entry.Path);
                    else File.Copy(entry.Backup, entry.Path, true);
                }
                catch (Exception e) { Updater.Log(e); }
            }
            throw;
        }
    }

    // The running helper cannot remove its own mapped files. Finish after its exit.
    public static void Cleanup(string[] args)
    {
        if (args is not ["--updated", var id] || !int.TryParse(id, out int pid)) return;
        try
        {
            try
            {
                using var helper = Process.GetProcessById(pid);
                if (!helper.WaitForExit(30000)) return;
            }
            catch (ArgumentException) { /* already exited */ }
            ValidateTarget(Store.Root, Updater.Work);
            if (Directory.Exists(Updater.Work)) Directory.Delete(Updater.Work, true);
        }
        catch (Exception ex) { MessageBox.Show(Updater.Log(ex), "Waystone"); }
    }
}
