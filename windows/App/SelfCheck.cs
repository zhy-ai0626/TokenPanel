using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static TokenPanel.Ui;

namespace TokenPanel;

/// `TokenPanel.exe --selfcheck folder`: draws the pages and opens the real windows, with made-up figures only, and
/// writes pictures and selfcheck.txt. Touches neither the user's settings nor their records.
public static partial class SelfCheck
{
    private static readonly StringBuilder log = new();
    private static int passed, failed;
    private static void Check(bool ok, string what) { if (ok) passed++; else failed++; log.AppendLine((ok ? "ok    " : "FAIL  ") + what); }

    public static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        folder = Path.GetFullPath(folder);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => { Check(false, "an error: " + e.Exception); e.Handled = true; };
        app.Startup += async (_, _) =>
        {
            try { await Pictures(app, folder); await Steady(); await Live(app, folder); }
            catch (Exception e) { Check(false, "stopped: " + e); }
            log.AppendLine($"{passed} passed, {failed} failed");
            File.WriteAllText(Path.Combine(folder, "selfcheck.txt"), log.ToString());
            app.Shutdown(failed == 0 ? 0 : 1);
        };
        return app.Run();
    }

    // Made-up figures

    private static readonly DateTime wall = new(2026, 12, 30, 15, 24, 0);

    private static Snapshot Made()
    {
        List<Entry> days = [], hours = [];
        (Tool Tool, string Model, double Share, double Price)[] all =
        [
            (Tool.Claude, "claude-opus-5-6", 52, 0.9), (Tool.Claude, "claude-sonnet-5-6", 11, 0.4), (Tool.Claude, "claude-haiku-5-5", 4, 0.1), (Tool.Codex, "gpt-6.3-astra", 31, 0.7), (Tool.Codex, "gpt-6.2-sol", 9, 0.5),
            (Tool.Antigravity, "gemini-4-neon", 12, 0.3), (Tool.CodeBuddy, "glm-5.3", 6, 0), (Tool.Copilot, "gpt-6.2-sol", 3, 0.5), (Tool.OpenCode, "deepseek-v4", 2, 0.05), (Tool.ZCode, "glm-5.3-flash", 5, 0.02), (Tool.WorkBuddy, "hunyuan-t2", 1.5, 0)
        ];
        static Usage Use(double tokens, double price) => new()
        {
            Input = (long)(tokens * 0.03), Output = (long)(tokens * 0.01), CacheRead = (long)(tokens * 0.9), CacheWrite = (long)(tokens * 0.05), Reasoning = (long)(tokens * 0.01),
            Requests = (long)(tokens / 180_000) + 1, Cost = tokens / 1e6 * price, Unpriced = price == 0 ? (long)tokens : 0
        };
        var random = new Random(7);
        for (var d = 0; d < 130; d++)
            foreach (var x in all)
                if (random.NextDouble() < 0.75) days.Add(new(wall.Date.AddDays(-d), x.Tool, x.Model, Use(x.Share * 1e6 * (0.2 + random.NextDouble()) * (d == 0 ? 0.6 : 1), x.Price)));
        // Today's hours add up to today's days.
        foreach (var g in days.Where(e => e.Start == wall.Date).GroupBy(e => e.Tool))
            for (var h = 9; h < 15; h++) { var u = Usage.Sum(g.Select(e => e.Usage)); hours.Add(new(wall.Date.AddHours(h), g.Key, null, Use(u.Total / 6.0, u.Total > 0 ? u.Cost / u.Total * 1e6 : 0))); }
        for (var h = 1; h < 9; h++) hours.Add(new(wall.Date.AddHours(-h), h % 2 == 0 ? Tool.Codex : Tool.Claude, null, Use(3e6 * h, 0.6)));
        return new(days, hours, Moment(wall), new(wall.Date.AddHours(16), [.. hours.Select(e => e with { Model = e.Tool == Tool.Codex ? "gpt-6.3-astra" : "claude-opus-5-6" })]));
    }
    private static DateTimeOffset Moment(DateTime d) => new(d, TimeZoneInfo.Local.GetUtcOffset(d));

    private sealed class Pocket : WorkBuddy.IDrawer { private byte[]? kept; public byte[]? Load() => kept; public void Save(byte[]? d) => kept = d; }

    private static Finder Someone()
    {
        static string P(string s) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), s);
        return new() { Home = Path.Combine(Path.GetTempPath(), "TokenPanel-nobody"), Apps = new Dictionary<string, string> { ["Claude"] = P(@"AppData\Local\AnthropicClaude"), ["ZCode 4.2.4"] = P(@"AppData\Local\Programs\ZCode"), ["WorkBuddy AI 5.6.1"] = P(@"AppData\Local\Programs\WorkBuddyAI"), ["Antigravity"] = P(@"AppData\Local\Programs\Antigravity") } };
    }

    private static Store Demo(Language language, bool evening = false)
    {
        var now = evening ? wall.Date.AddHours(23).AddMinutes(36) : wall;
        var s = new Store(null, new Options { Language = language }, new WorkBuddy(new Pocket(), _ => { })) { Snap = Made(), Now = Moment(now) };
        var at = s.Now;
        s.Findings = [.. Someone().Look().Select(f => f.Kit.Tool switch { Tool.Codex or Tool.Claude or Tool.Copilot or Tool.Antigravity => f with { Program = Path.Combine(@"C:\Program Files", f.Kit.Command! + ".exe") }, Tool.OpenCode => f with { Records = @"C:\x\opencode.db" }, _ => f })];
        s.Agents = evening ? [Agent.Claude, Agent.Codex, Agent.WorkBuddy] : [.. Agents.All];
        s.Quotas[Agent.Claude] = new([new(LimitKind.Window, 0.42, Resets: at.AddMinutes(evening ? 36 : 190), Length: TimeSpan.FromHours(5)), new(LimitKind.Window, 0.86, Resets: at.AddHours(30), Length: TimeSpan.FromDays(7))], "Pro", at);
        if (evening) { s.Problems[Agent.Codex] = Problem.SignedOut; s.Problems[Agent.WorkBuddy] = Problem.Said(new("网站没有给出登录链接，请检查网络", "The site gave no sign-in link; check the network")); return s; }
        s.Quotas[Agent.Codex] = new([new(LimitKind.Window, 0.18, Resets: at.AddHours(2), Length: TimeSpan.FromHours(5)), new(LimitKind.Window, 0.55, Resets: at.AddDays(3), Length: TimeSpan.FromDays(7))], "Plus", at.AddHours(-2));
        s.Quotas[Agent.Antigravity] = new([new(LimitKind.Window, 0.1, "Gemini", Resets: at.AddHours(1), Length: TimeSpan.FromHours(5)), new(LimitKind.Window, 0.3, "Gemini", Resets: at.AddDays(5), Length: TimeSpan.FromDays(7)), new(LimitKind.Window, 0, "Claude / GPT", Resets: at.AddHours(1), Length: TimeSpan.FromHours(5)), new(LimitKind.Window, 1, "Claude / GPT", Resets: at.AddHours(-1), Length: TimeSpan.FromDays(7))], null, at);
        s.Quotas[Agent.Copilot] = new([new(LimitKind.MonthlyRequests, 0.07, Resets: at.AddDays(2))], "Student", at);
        s.Problems[Agent.ZCode] = Problem.NoRecord; s.Problems[Agent.WorkBuddy] = Problem.SignedOut;
        return s;
    }

    // Pictures

    private static async Task Pause(double ms) => await Task.Delay(TimeSpan.FromMilliseconds(ms));
    /// Until `done`, at most `seconds`.
    private static async Task<bool> Until(Func<bool> done, double seconds) { for (var i = 0; i < seconds * 20; i++) { if (done()) return true; await Pause(50); } return done(); }

    private static void Keep(FrameworkElement x, string file)
    {
        const double scale = 1.5;
        var b = new RenderTargetBitmap((int)(x.ActualWidth * scale), (int)(x.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        b.Render(x);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(b));
        using var f = File.Create(file); png.Save(f);
    }

    /// Text that does not fit and has no tooltip to read it in would be lost.
    private static IEnumerable<string> Cut(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is TextBlock { Text.Length: > 0, TextWrapping: TextWrapping.NoWrap } t && t.ActualWidth > 0)
            {
                var full = new FormattedText(t.Text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, Brushes.Black, 1).WidthIncludingTrailingWhitespace;
                if (full > t.ActualWidth + 1.5) { var p = (DependencyObject)t; var told = false; while (p != null) { if (p is FrameworkElement { ToolTip: not null }) told = true; p = VisualTreeHelper.GetParent(p); } yield return (told ? "(tooltip) " : "") + t.Text; }
            }
            foreach (var deeper in Cut(c)) yield return deeper;
        }
    }

    private static async Task Pictures(Application app, string folder)
    {
        void Dress(bool dark) { Paint.Use(dark); app.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light; }
        async Task Take(string name, ContentControl page, double width, double height, Func<double>? full = null, Action? then = null)
        {
            var w = new Window { Width = width, Height = height, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Left = -6000, Top = 0, ShowInTaskbar = false, ShowActivated = false, Background = Paint.Back };
            // A window cannot be higher than the screen, but what is on a canvas can.
            page.Width = width; page.Height = height;
            w.Content = new Canvas { Children = { page } };
            w.Show(); await Pause(120);
            if (full != null) { page.Height = full(); await Pause(80); }
            then?.Invoke(); await Pause(60);
            Keep(page, Path.Combine(folder, name + ".png"));
            foreach (var t in Cut(page).Distinct()) Check(t.StartsWith("(tooltip)"), $"{name}: text is cut: {t}");
            w.Close();
        }
        foreach (var (name, span, cost, dark, only, pie, en) in new (string, Span, bool, bool, Tool?, bool, bool)[]
        {
            ("today-dark", Span.Today, false, true, null, false, false), ("week-light", Span.Week, false, false, null, false, false), ("quarter-cost-dark", Span.Quarter, true, true, null, false, false), ("all-claude-light", Span.All, false, false, Tool.Claude, false, false),
            ("day-en", Span.Last24h, false, false, null, false, true), ("month-en-dark", Span.Month, false, true, null, false, true), ("pie-light", Span.Month, false, false, null, true, false), ("pie-claude-dark", Span.Month, false, true, Tool.Claude, true, false), ("pie-en-dark", Span.Last24h, false, true, null, true, true)
        })
        {
            Dress(dark);
            var s = Demo(en ? Language.En : Language.Zh);
            s.Options.Span = span; s.Options.ByCost = cost; s.Options.Pie = pie; s.Only = only;
            var p = new PanelPage(s);
            await Take(name, p, 540, 1900, () => p.FullHeight);
            Check(p.ActualHeight > (pie ? 300 : 600) && p.ActualHeight < (pie ? 900 : 1500), $"{name}: {p.ActualHeight:F0} high");
        }
        foreach (var en in new[] { false, true })
        {
            Dress(en);
            var s = Demo(en ? Language.En : Language.Zh, evening: true); var p = new PanelPage(s);
            await Take("evening" + (en ? "-en" : ""), p, 540, 330);
            foreach (var part in Enum.GetValues<SettingsPage.Part>())
            {
                Dress(en);
                var d = Demo(en ? Language.En : Language.Zh); var page = new SettingsPage(d, part);
                await Take($"settings-{part.ToString().ToLowerInvariant()}{(en ? "-en" : "")}", page, 524, 560);
            }
        }
        // The small window over a column, which is a window of its own.
        Dress(false);
        var chart = Demo(Language.Zh); chart.Options.Span = Span.Month;
        var r = chart.Report!; var c = new TrendChart(r, false, [.. Tools.All], 176);
        var tell = c.Tell(r.Buckets[20]); tell.Measure(new(400, 600)); tell.Arrange(new(tell.DesiredSize)); tell.UpdateLayout(); Keep(tell, Path.Combine(folder, "column.png"));
        Check(tell.ActualWidth == 212 && tell.ActualHeight > 60, $"the small window over a column: {tell.ActualWidth}x{tell.ActualHeight}");

        // The tray's icon, large, on both kinds of taskbar.
        using var sheet = new System.Drawing.Bitmap(8 * 40, 4 * 40);
        using (var g = System.Drawing.Graphics.FromImage(sheet))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.FillRectangle(System.Drawing.Brushes.Black, 0, 0, 320, 80); g.FillRectangle(System.Drawing.Brushes.WhiteSmoke, 0, 80, 320, 80);
            string[] texts = ["", "0", "950", "72K", "4.7M", "123M", "1.5B", "$54"];   // As the taskbar shows them at 100 % and 200 %.
            for (var row = 0; row < 4; row++)
                for (var i = 0; i < 8; i++)
                {
                    var size = row % 2 == 0 ? 16 : 32;
                    using var b = Tray.Draw(texts[i], row < 2 ? System.Drawing.Color.White : System.Drawing.Color.Black, size);
                    g.DrawImage(b, i * 40 + 4, row * 40 + 4, 32, 32);
                    var ink = 0; for (var x = 0; x < size; x++) for (var y = 0; y < size; y++) if (b.GetPixel(x, y).A > 128) ink++;
                    if (row < 2) Check(ink > size * size / 20, $"icon '{texts[i]}' at {size}: {ink} dots");
                }
        }
        sheet.Save(Path.Combine(folder, "tray.png"));
        Check(Tray.Short(new() { Input = 72_008_109 }, TrayFigure.Tokens) == "72M" && Tray.Short(new() { Input = 999_960 }, TrayFigure.Tokens) == "1M" && Tray.Short(new() { Input = 1_540_000_000 }, TrayFigure.Tokens) == "1.5B" && Tray.Short(new() { Cost = 54.52 }, TrayFigure.Cost) == "$55" && Tray.Short(new(), TrayFigure.Tokens) == "0" && Tray.Short(new() { Cost = 1234 }, TrayFigure.Cost) == "$1K" && Tray.Short(new() { Input = 4_700_000 }, TrayFigure.Tokens, true) == "5M", "the tray's short figures");
        Check(Tray.Short(new() { Input = 5_000_000, Unpriced = 5_000_000 }, TrayFigure.Cost) == "$?" && Tray.Short(new() { Cost = 12.3, Unpriced = 5 }, TrayFigure.Cost) == "$12+" && Tray.Short(new(), TrayFigure.Cost) == "$0", "the tray says when a price is missing");
        foreach (var en in new[] { false, true }) { English = en; Check(Tray.Hover(new() { Input = 999_999_999_999, Cost = 9_999_999.99, Unpriced = 5 }).Length <= 127, "the tray's text is short enough"); }
    }

    // What the user is doing survives a redraw

    private static IEnumerable<T> Under<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var deeper in Under<T>(c)) yield return deeper;
        }
    }

    private static async Task Steady()
    {
        static Window Show(ContentControl page) { var w = new Window { Width = 540, Height = 420, Left = 20, Top = 20, Content = page, ShowInTaskbar = false }; w.Show(); w.Activate(); return w; }
        foreach (var (name, make, id) in new (string, Func<Store, ContentControl>, string)[] { ("the panel", s => new PanelPage(s), "span.Week"), ("the settings", s => new SettingsPage(s, SettingsPage.Part.Tools), "look") })
        {
            var s = Demo(Language.Zh); var w = Show(make(s)); await Pause(400);
            var scroll = Under<ScrollViewer>(w).First(v => v.ScrollableHeight > 50);
            var button = Find(w, id); Check(button?.Focus() == true && button.IsKeyboardFocused, $"{name}: a button has the focus");
            scroll.ScrollToVerticalOffset(scroll.ScrollableHeight); await Pause(150); var at = scroll.VerticalOffset;
            s.Raise(); await Pause(250);
            var now = Under<ScrollViewer>(w).First(v => v.ScrollableHeight > 50);
            Check(at > 50 && Math.Abs(now.VerticalOffset - at) < 1, $"{name}: a redraw leaves the place: {at:F0} to {now.VerticalOffset:F0}");
            Check(Find(w, id) is { IsKeyboardFocused: true } b && b != button, $"{name}: and the focus");
            w.Close();
        }
        {
            var s = Demo(Language.Zh); var w = Show(new SettingsPage(s)); await Pause(400);
            var list = (ComboBox)Find(w, "language")!; list.IsDropDownOpen = true; await Pause(300);
            s.Raise(); await Pause(250);
            Check(list.IsDropDownOpen && Find(w, "language") == list, "a redraw leaves an open list open");
            list.IsDropDownOpen = false; await Pause(400);
            Check(Find(w, "language") is { } later && later != list, "and is made up for when it closes");
            w.Close();
        }
        bool? lit = null; using var d = Desktop.WatchDisplay(x => lit = x);
        Check(await Until(() => lit != null, 5) && lit == true, "Windows says whether the display is on");
    }

    // The real thing

    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint h);

    private static async Task Live(Application app, string folder)
    {
        var box = Directory.CreateTempSubdirectory("TokenPanel-live").FullName;
        string home = Path.Combine(box, "home"), conf = Path.Combine(box, "conf"), project = Path.Combine(home, ".claude", "projects", "p"), kept = Path.Combine(box, "settings.json");
        Directory.CreateDirectory(project); Directory.CreateDirectory(conf);
        var now = DateTimeOffset.UtcNow;
        string Said(DateTimeOffset at, int id) => $"{{\"type\":\"assistant\",\"timestamp\":\"{at.UtcDateTime:yyyy-MM-ddTHH:mm:ss.fffZ}\",\"sessionId\":\"s\",\"requestId\":\"r{id}\",\"cwd\":\"/p\",\"message\":{{\"id\":\"m{id}\",\"type\":\"message\",\"role\":\"assistant\",\"model\":\"claude-opus-5-6\",\"usage\":{{\"input_tokens\":{id * 1000},\"output_tokens\":500,\"cache_read_input_tokens\":90000,\"cache_creation_input_tokens\":0}}}}}}";
        File.WriteAllLines(Path.Combine(project, "s.jsonl"), Enumerable.Range(1, 40).Select(i => Said(now.AddHours(-i * 0.5), i)));
        try
        {
            var shipped = Path.Combine(AppContext.BaseDirectory, "engine", "tokscale.exe");
            Check(Engine.Bundled() != null, "the counting program is where the app looks for it");
            if (!File.Exists(shipped)) shipped = Environment.GetEnvironmentVariable("TOKENPANEL_ENGINE") ?? shipped;
            var options = Options.Load(kept); options.Language = Language.Zh; options.Save();
            var drawer = new Drawer(Path.Combine(box, "pass.bin"));
            drawer.Save("secret"u8.ToArray());
            Check(drawer.Load()?.AsSpan().SequenceEqual("secret"u8) == true && !File.ReadAllText(Path.Combine(box, "pass.bin")).Contains("secret"), "the pass is kept, and encrypted");
            drawer.Save(null); Check(drawer.Load() == null, "and removed");

            var store = new Store(new Engine(shipped, conf, home: home), options, new WorkBuddy(new Pocket(), _ => { }), () => new Finder { Home = home });
            var draws = 0; store.Changed += () => draws++;
            var left = false; var host = new Host(app, store, () => left = true);
            host.Start();
            await Until(() => store.Snap != null || store.Error != null, 60);
            Check(store.Error == null && store.Snap != null, "a report arrives: " + store.Error?.Text);
            Check(store.Report?.Total.Requests > 0, $"with figures: {store.Report?.Total.Total}");
            Check(store.OnScreen(), "the window counts as seen");
            await Pause(700); Desk(folder, "desktop-window");

            store.Span = Span.Last24h;
            Check(await Until(() => store.Snap?.Last != null, 60) && store.Report!.Models?.Count == 1 && store.Report.Total.Requests == 40, "24 hours by model");
            // The one step of counting that goes online. Without a network this is only noted.
            Check(store.NeedsPrices, "a new PC has no prices"); store.Refresh(prices: true);
            await Until(() => !store.Busy, 100);
            if (store.Error is { } e) log.AppendLine("note  no prices: " + e.Text); else Check(!store.NeedsPrices && store.Report!.Total.Cost > 0 && store.Note != null, $"prices arrive: {store.Report!.Total.Cost:F2}");
            await Until(() => store.Snap?.Last != null, 60);
            store.Language = Language.En; Check(host.Window!.Content is PanelPage && English, "English"); await Pause(200);
            var high = host.Window.ActualHeight; store.Pie = true;
            Check(await Until(() => host.Window.ActualHeight < high - 80, 5), $"with pies the window shrinks: {high:F0} to {host.Window.ActualHeight:F0}"); await Pause(300); Desk(folder, "desktop-pies-en");
            store.Pie = false; Check(await Until(() => Math.Abs(host.Window.ActualHeight - high) < 3, 5), $"and grows again: {host.Window.ActualHeight:F0}");

            host.Window.Close(); await Pause(300);
            Check(!host.Window.IsVisible && !store.OnScreen() && options.TrayHint, "closed, but still running");
            draws = 0; store.Tick(); await Pause(300); var hidden = draws;
            Check(hidden == 0, $"nothing is drawn while hidden: {hidden}");

            host.Toggle(); await Pause(700);
            var a = SystemParameters.WorkArea;
            var c = host.Corner!;
            Check(c.IsVisible && store.OnScreen(), "a click on the tray icon opens the panel");
            Check(c.Left + c.ActualWidth <= a.Right + 1 && c.Top + c.ActualHeight <= a.Bottom + 1 && c.Left > a.Width / 2 - 200 && c.Top >= a.Top - 1, $"in the corner: {c.Left:F0},{c.Top:F0} {c.ActualWidth:F0}x{c.ActualHeight:F0} in {a}");
            Desk(folder, "desktop-corner");
            host.Toggle(); await Pause(200); Check(!c.IsVisible, "another click closes it");
            await Pause(300); host.Toggle(); await Pause(300); Check(c.IsVisible, "and opens it again");

            host.Press(); c.Hide(); await Pause(700); host.Click(); Check(!c.IsVisible, "a slow click closes it too");

            host.ShowSettings(); await Pause(600);
            Check(host.Settings is { IsVisible: true } && !c.IsVisible, "the settings open, the panel goes");
            Desk(folder, "desktop-settings");
            host.Settings!.Close(); await Pause(200); Check(host.Settings == null, "the settings close");
            host.ShowSettings(); await Pause(200); Check(host.Settings is { IsVisible: true }, "and open again");
            host.Settings!.WindowState = WindowState.Minimized; await Pause(300); host.ShowSettings(); await Pause(300); Check(host.Settings.WindowState == WindowState.Normal, "and come back when minimized"); host.Settings!.Close();

            host.ShowWindow(); await Pause(400);
            Check(host.Window.IsVisible && store.OnScreen(), "the window comes back");
            Check(Options.Load(kept) is { Language: Language.En, Span: Span.Last24h, TrayHint: true }, "the choices are kept");
            store.Refresh(); await Pause(150); host.Quit();
            await Pause(1500);
            Check(left, "quitting ends the app");
            Check(!System.Diagnostics.Process.GetProcessesByName("tokscale").Any(), "quitting stops the counting program");
        }
        finally { Child.StopAll(); }
        try { Directory.Delete(box, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.AppendLine("note  a test folder stays: " + box); }
    }

    /// The whole screen as it is, taskbar included.
    private static void Desk(string folder, string name)
    {
        var s = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        using var b = new System.Drawing.Bitmap(s.Width, s.Height);
        try { using var g = System.Drawing.Graphics.FromImage(b); g.CopyFromScreen(s.Location, System.Drawing.Point.Empty, s.Size); b.Save(Path.Combine(folder, name + ".png")); }
        catch (System.ComponentModel.Win32Exception e) { log.AppendLine("note  no picture of the screen: " + e.Message); }
    }
}
