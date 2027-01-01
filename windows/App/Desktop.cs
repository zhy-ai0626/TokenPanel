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

    /// Puts the window into the corner where the taskbar's icons are, on the screen with the pointer. One that is open stays on its screen.
    public static void ToCorner(Window w, double width, Func<double, double> height)
    {
        var h = new WindowInteropHelper(w).EnsureHandle();
        var s = w.IsVisible ? System.Windows.Forms.Screen.FromHandle(h) : System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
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

    /// Gives a window that is showing this height, or as much as its screen has room for, and keeps its lower edge on the screen.
    public static void Fit(Window w, double height)
    {
        var h = new WindowInteropHelper(w).Handle;
        if (!GetWindowRect(h, out var r)) return;
        var a = System.Windows.Forms.Screen.FromHandle(h).WorkingArea;
        var scale = System.Windows.Media.VisualTreeHelper.GetDpi(w).DpiScaleY;
        var ph = (int)Math.Min(Math.Ceiling(height * scale), a.Height - 20 * scale);   // A little room stays above and below.
        SetWindowPos(h, 0, r.L, Math.Max(a.Top, Math.Min(r.T, a.Bottom - ph)), r.Right - r.L, ph, 0x14);
    }

    // Whether the display is on. Windows says so at once and whenever it changes.
    [LibraryImport("user32.dll", SetLastError = true)] private static partial nint RegisterPowerSettingNotification(nint h, in Guid what, int flags);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool UnregisterPowerSettingNotification(nint handle);
    public static IDisposable WatchDisplay(Action<bool> on)
    {
        var what = new Guid("2B84C20E-AD23-4ddf-93DB-05FFBD7EFCA5");   // GUID_SESSION_DISPLAY_STATUS
        var source = new HwndSource(new HwndSourceParameters("TokenPanel display") { WindowStyle = 0, Width = 0, Height = 0 });
        source.AddHook((nint h, int message, nint w, nint l, ref bool handled) =>
        {
            // WM_POWERBROADCAST, PBT_POWERSETTINGCHANGE: the setting's id, the size of its value, and the value: 0 off, 1 on, 2 dimmed.
            if (message == 0x218 && w == 0x8013 && Marshal.PtrToStructure<Guid>(l) == what) on(Marshal.ReadInt32(l, 20) != 0);
            return 0;
        });
        var n = RegisterPowerSettingNotification(source.Handle, what, 0);
        return new Watch(() => { if (n != 0) UnregisterPowerSettingNotification(n); source.Dispose(); });
    }
    private sealed class Watch(Action end) : IDisposable { public void Dispose() => end(); }

    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool AllowSetForegroundWindow(int process);
    /// The copy that is running already may come to the front; only a program the user has just started can allow that.
    public static void LetOthersCome() => AllowSetForegroundWindow(-1);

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
