using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace TokenPanel;

/// What this app asks Windows about the desktop, the theme and the power.
internal static partial class Desktop
{
    [StructLayout(LayoutKind.Sequential)] private struct P { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct R { public int L, T, Right, Bottom; }
    [LibraryImport("user32.dll")] private static partial nint WindowFromPoint(P p);
    [LibraryImport("user32.dll")] private static partial nint GetAncestor(nint h, uint kind);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowRect(nint h, out R r);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPos(nint h, nint after, int x, int y, int w, int height, uint flags);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] public static partial bool DestroyIcon(nint icon);
    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(nint h, int what, in int value, int size);
    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint h, int what, out int value, int size);

    /// Whether any part of the window can be seen: nine points of it are looked at.
    public static bool Visible(Window? w)
    {
        if (w is not { IsVisible: true } || w.WindowState == WindowState.Minimized) return false;
        var h = new WindowInteropHelper(w).Handle;
        if (DwmGetWindowAttribute(h, 14, out var cloaked, 4) == 0 && cloaked != 0) return false;   // On another virtual desktop.
        if (!GetWindowRect(h, out var r)) return true;
        foreach (var x in new[] { 0.1, 0.5, 0.9 })
            foreach (var y in new[] { 0.1, 0.5, 0.9 })
                if (GetAncestor(WindowFromPoint(new() { X = (int)(r.L + (r.Right - r.L) * x), Y = (int)(r.T + (r.Bottom - r.T) * y) }), 2) == h) return true;
        return false;
    }

    /// Puts the window into the corner where the taskbar's icons are, on the screen with the pointer.
    public static void ToCorner(Window w, double width, Func<double, double> height)
    {
        var h = new WindowInteropHelper(w).EnsureHandle();
        var s = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
        var a = s.WorkingArea;
        SetWindowPos(h, 0, a.Left + a.Width / 2, a.Top + a.Height / 2, 0, 0, 0x15);   // Onto that screen first, so that its scaling counts.
        var scale = System.Windows.Media.VisualTreeHelper.GetDpi(w).DpiScaleX;
        double gap = 12, room = a.Height / scale - 2 * gap;
        w.Width = width; w.Height = Math.Min(height(room), room);
        int pw = (int)(w.Width * scale), ph = (int)(w.Height * scale), g = (int)(gap * scale);
        var x = a.Left > s.Bounds.Left ? a.Left + g : a.Right - pw - g;
        var y = a.Top > s.Bounds.Top ? a.Top + g : a.Bottom - ph - g;
        SetWindowPos(h, 0, x, y, pw, ph, 0x14);
    }

    public static void Round(Window w) => DwmSetWindowAttribute(new WindowInteropHelper(w).EnsureHandle(), 33, 2, 4);

    private static bool Light(string what)
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); return k?.GetValue(what) is not 0; }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException) { return true; }
    }
    public static bool DarkApps => !Light("AppsUseLightTheme");
    public static bool DarkTaskbar => !Light("SystemUsesLightTheme");

    [StructLayout(LayoutKind.Sequential)] private struct Power { public byte Line, Flag, Percent, Saver; public int Life, FullLife; }
    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetSystemPowerStatus(out Power p);
    public static bool EnergySaver => GetSystemPowerStatus(out var p) && p.Saver == 1;
}
