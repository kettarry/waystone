using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Sidekick;

internal sealed record SettingsPatch(double? Opacity = null, double? Scale = null, bool? ClickThrough = null);
internal sealed record WindowSettings(double Opacity = 1, double Scale = 1, bool ClickThrough = false)
{
    public WindowSettings Apply(SettingsPatch patch) => new(
        Math.Clamp(patch.Opacity ?? Opacity, .6, 1),
        Math.Clamp(patch.Scale ?? Scale, .8, 1.3),
        patch.ClickThrough ?? ClickThrough);

    public static WindowSettings Load(string folder) => new WindowSettings().Apply(
        Store.Load<SettingsPatch>(Path.Combine(folder, "settings.json")) ?? new());
    public void Save(string folder) => Store.Save(Path.Combine(folder, "settings.json"), this);
}

internal static partial class Native
{
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static partial int GetWindowLong(nint hwnd, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static partial int SetWindowLong(nint hwnd, int index, int value);
    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);

    public static void SetClickThrough(nint hwnd, WindowSettings value)
    {
        const int ExStyle = -20, Transparent = 0x20, Layered = 0x80000;
        int style = GetWindowLong(hwnd, ExStyle);
        if (style == 0 && Marshal.GetLastWin32Error() != 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        // WinForms removes WS_EX_LAYERED at full opacity; cross-process hit testing needs both flags.
        int next = style & ~(Transparent | Layered);
        if (value.ClickThrough) next |= Transparent | Layered;
        if (value.Opacity < 1) next |= Layered;
        if (next != style && SetWindowLong(hwnd, ExStyle, next) == 0 && Marshal.GetLastWin32Error() != 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if ((next & Layered) != 0 && SetLayeredWindowAttributes(hwnd, 0, (byte)Math.Round(value.Opacity * 255), 2) == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }
}