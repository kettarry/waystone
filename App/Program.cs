using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Sidekick;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.FirstOrDefault() == "--apply-update") { UpdateInstaller.Apply(args); return; }
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Waystone.Native.Show");
        using var mutex = new Mutex(true, @"Local\Waystone.Native", out bool first);
        if (!first) { signal.Set(); return; }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Campaign campaign;
        while (true)
        {
            try
            {
                Store.ImportChecklist();
                campaign = new(Store.Folder, Path.Combine(Store.Root, "data"));
                break;
            }
            catch (Exception ex)
            {
                if (MessageBox.Show($"Не удалось загрузить маршрут или прогресс.\n{Store.Folder}\n{ex.Message}",
                    "Waystone", MessageBoxButtons.RetryCancel, MessageBoxIcon.Error) != DialogResult.Retry) return;
            }
        }
        UpdateInstaller.Cleanup(args);
        using var window = new Overlay(campaign);
        _ = window.Handle;
        var wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => window.Dispatch(window.Reveal), null, -1, false);
        try { Application.Run(window); }
        finally { wait.Unregister(null); mutex.ReleaseMutex(); }
    }
}

internal static partial class Native
{
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial int RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial int UnregisterHotKey(nint hwnd, int id);
    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    public static void Place(nint hwnd, bool pinned)
    {
        const uint NoMoveSizeActivate = 0x0002 | 0x0001 | 0x0010;
        if (SetWindowPos(hwnd, pinned ? -1 : -2, 0, 0, 0, 0, NoMoveSizeActivate) == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

}
