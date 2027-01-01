using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using Forms = System.Windows.Forms;

namespace TokenPanel;

/// The icon at the right end of the taskbar. Windows shows no text beside such an icon, so today's figure is drawn into it.
public sealed class Tray : IDisposable
{
    private readonly Forms.NotifyIcon icon = new();
    private readonly Forms.ContextMenuStrip menu = new();
    private nint handle;
    private (string, bool, int) shown;

    private readonly Action window, settings, quit;

    /// `press` comes when the button goes down on the icon, `click` when it goes up again. The second click of two brings only `twice`.
    public Tray(Action press, Action click, Action twice, Action window, Action settings, Action quit)
    {
        (this.window, this.settings, this.quit) = (window, settings, quit);
        icon.MouseDown += (_, e) => { if (e.Button == Forms.MouseButtons.Left) press(); };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) click(); };
        icon.MouseDoubleClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) twice(); };
        icon.ContextMenuStrip = menu;
        Speak();
    }

    /// The menu in the current language. Made before it opens: an empty menu would be placed for its empty size.
    public void Speak()
    {
        menu.Items.Clear();
        menu.Items.Add(L("打开窗口", "Open the window"), null, (_, _) => window());
        menu.Items.Add(L("设置…", "Settings…"), null, (_, _) => settings());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(L("退出 TokenPanel", "Quit TokenPanel"), null, (_, _) => quit());
    }

    /// At most four characters: "72M", "1.5B", "$54"; three where the icon is `small`.
    public static string Short(Usage u, TrayFigure what, bool small = false)
    {
        string Few(double v, string before)
        {
            foreach (var (size, unit) in new[] { (1e9, "B"), (1e6, "M"), (1e3, "K") })
                if (v >= size * 0.9995) { var x = v / size; return before + (x < 9.95 && before == "" && !small ? x.ToString("0.#", CultureInfo.InvariantCulture) : Math.Round(x).ToString(CultureInfo.InvariantCulture)) + unit; }
            return before + Math.Round(v).ToString(CultureInfo.InvariantCulture);
        }
        if (what == TrayFigure.Cost && u.Cost == 0 && (u.Unpriced > 0 || u.PartlyPriced)) return "$?";
        var said = what switch { TrayFigure.Tokens => Few(u.Total, ""), TrayFigure.Cost => Few(u.Cost, "$"), _ => "" };
        return what == TrayFigure.Cost && (u.Unpriced > 0 || u.PartlyPriced) && said.Length < 4 && !small ? said + "+" : said;
    }

    public static string Hover(Usage? u) => u is not { } t ? L("TokenPanel：还没有统计", "TokenPanel: nothing counted yet")
        : "TokenPanel\n" + L($"今天 {Format.Tokens(t.Total)} Token · {Format.Cost(t)}", $"Today {Format.Tokens(t.Total)} tokens · {Format.Cost(t)}");

    public void Update(Usage? today, TrayFigure what)
    {
        var size = Forms.SystemInformation.SmallIconSize.Width;
        var text = today is { } u ? Short(u, what, size < 24) : "";
        icon.Text = what == TrayFigure.None ? "TokenPanel" : Hover(today);   // Without a figure nothing is counted in the background, so it would be old. At most 127 characters.
        var now = (text, Desktop.DarkTaskbar, size);
        if (now != shown || handle == 0)
        {
            using var b = Draw(text, now.Item2 ? Color.White : Color.Black, now.Item3);
            var old = handle;
            handle = b.GetHicon();
            icon.Icon = Icon.FromHandle(handle);
            if (old != 0) Desktop.DestroyIcon(old);
            shown = now;
        }
        icon.Visible = true;
    }

    public static Bitmap Draw(string text, Color color, int size)
    {
        var b = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(b);
        using var brush = new SolidBrush(color);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (text == "")
        {
            // Three columns on a line, like the app's chart.
            float s = size / 16f;
            foreach (var (x, top) in new[] { (2f, 8f), (6.5f, 3f), (11f, 6f) }) g.FillRectangle(brush, x * s, top * s, 3 * s, (12 - top) * s);
            g.FillRectangle(brush, 1 * s, 13 * s, 14 * s, 1.2f * s);
            return b;
        }
        // The letters' own outline, stretched to the full width, so that it is as large as it can be.
        using var path = new GraphicsPath();
        using var family = new FontFamily("Segoe UI");
        path.AddString(text, family, (int)FontStyle.Bold, 100, PointF.Empty, StringFormat.GenericTypographic);
        var r = path.GetBounds();
        float wide = (size - 0.5f) / r.Width, high = Math.Min(size * 0.72f / r.Height, wide * 1.5f);
        wide = Math.Min(wide, high * 1.1f);
        using var m = new Matrix(wide, 0, 0, high, (size - r.Width * wide) / 2 - r.X * wide, (size - r.Height * high) / 2 - r.Y * high);
        path.Transform(m);
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.FillPath(brush, path);
        return b;
    }

    /// Once, after the window was closed for the first time.
    public void Hint() => icon.ShowBalloonTip(8000, L("TokenPanel 还在运行", "TokenPanel is still running"), L("它留在任务栏右下角的托盘里，点图标就能打开。", "It stays at the right end of the taskbar. Click the icon to open it."), Forms.ToolTipIcon.None);

    public void Dispose() { icon.Visible = false; icon.Dispose(); menu.Dispose(); if (handle != 0) Desktop.DestroyIcon(handle); handle = 0; }
}
