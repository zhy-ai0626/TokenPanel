using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static TokenPanel.Ui;

namespace TokenPanel;

public sealed class SettingsPage : ContentControl
{
    public enum Part { General, Tools, Data }
    private readonly Store store;
    private Part part;
    private bool stale = true, listOpen;
    private readonly DockPanel all = new();
    private readonly ContentControl top = new() { Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch }, body = new() { Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly ScrollViewer scroll;

    public SettingsPage(Store store, Part part = Part.General)
    {
        this.store = store; this.part = part;
        Focusable = false; HorizontalContentAlignment = HorizontalAlignment.Stretch; VerticalContentAlignment = VerticalAlignment.Stretch; FontFamily = Ui.Font;
        scroll = new() { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        DockPanel.SetDock(top, Dock.Top); all.Children.Add(top); all.Children.Add(scroll);
        Content = all;
        IsVisibleChanged += (_, _) => { if (IsVisible && stale) Draw(); };
        Action changed = () => { stale = true; if (IsVisible) Draw(); };
        store.Changed += changed;
        Gone = () => store.Changed -= changed;
    }
    /// The window is closed: this page is not drawn any more.
    public Action Gone { get; }

    public void Draw()
    {
        if (listOpen) { stale = true; return; }   // It would close before the user has chosen.
        stale = false;
        var choice = Choice("page", [(Part.General, L("通用", "General")), (Part.Tools, L("AI 工具", "AI tools")), (Part.Data, L("数据与关于", "Data and about"))], part, p => { part = p; Draw(); scroll.ScrollToTop(); });
        choice.Margin = new(16, 12, 16, 12);
        var page = part switch { Part.General => General(), Part.Tools => ToolList(), _ => Data() };
        page.Margin = new(16);
        all.Background = Paint.Back;
        Replace(top, V(0, choice, Line())); Replace(body, page);
    }

    private static TextBlock Small(string s, Brush? color = null) => T(s, 11, color ?? Paint.Soft, wrap: true);
    private static UIElement Setting(string name, string? more, params UIElement?[] control)
    {
        var text = V(3, T(name, 12, bold: true), more == null ? null : Small(more));
        text.VerticalAlignment = VerticalAlignment.Center;
        return Row(16, (text, -1), (H(8, control), 0));
    }

    private ComboBox Pick<T>(string id, string name, (T Value, string Name)[] items, T now, Action<T> set)
    {
        var c = new ComboBox { Uid = id, FontSize = 12, MinWidth = 130, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (_, n) in items) c.Items.Add(n);
        c.SelectedIndex = Array.FindIndex(items, i => EqualityComparer<T>.Default.Equals(i.Value, now));
        c.DropDownOpened += (_, _) => listOpen = true;
        c.DropDownClosed += (_, _) => { listOpen = false; c.Dispatcher.BeginInvoke(() => { if (stale && IsVisible) Draw(); }); };
        // Later: the list must be closed before the page is drawn anew.
        c.SelectionChanged += (_, _) => { var i = c.SelectedIndex; if (i >= 0) c.Dispatcher.BeginInvoke(() => set(items[i].Value)); };
        return c.Named(name);
    }

    private StackPanel General() => V(12, Card(V(12,
        Setting(L("语言", "Language"), null, Pick("language", L("语言", "Language"), [.. Enum.GetValues<Language>().Select(l => (l, l.Name()))], store.Language, l => store.Language = l)),
        Line(),
        Setting(L("托盘图标显示", "Tray icon shows"), L("数字画在任务栏右下角的图标里，完整的数字停在图标上看。只显示图标时，关上面板后不再自动统计，最省电。",
            "The figure is drawn in the icon at the right end of the taskbar; hover over it for the full one. With the icon only, nothing is counted while the panel is closed, which saves the most energy."),
            Pick("tray", L("托盘图标显示", "Tray icon shows"), [(TrayFigure.Tokens, L("今天的 Token", "Today's tokens")), (TrayFigure.Cost, L("今天的估算费用", "Today's estimated cost")), (TrayFigure.None, L("只显示图标", "Icon only"))], store.Tray, t => store.Tray = t)),
        Line(),
        Small(L("看不到托盘图标？它可能收在任务栏的 ^ 里，把它拖到任务栏上就会一直显示。关闭窗口后 TokenPanel 留在托盘，要退出请用齿轮菜单或右键点图标。",
            "No tray icon? It may be behind the ^ on the taskbar; drag it out to keep it in view. TokenPanel stays in the tray when its window is closed. To quit, use the gear menu or right-click the icon.")))));

    // Tools

    /// WorkBuddy's pass is still here; it can be removed even when the app is gone.
    private bool HoldsPass(Finding f) => f.Kit.Agent == Agent.WorkBuddy && store.WorkBuddy.SignedIn;

    private StackPanel ToolList()
    {
        var here = store.Findings.Where(f => f.Installed).ToList();
        var old = store.Findings.Where(f => f.Leftover || (!f.Installed && HoldsPass(f))).ToList();
        var none = store.Findings.Except(here).Except(old).ToList();
        var page = V(12, Row(12, (Small(L("按命令行程序和桌面 App 识别。开关决定面板里显不显示它的额度，用量统计不受影响。",
            "Found by their command line programs and apps. The switches show or hide the limits in the panel; the usage is counted either way.")), -1),
            (Push(L("重新检测", "Look again"), "look", store.LookAgain), 0)));
        if (here.Count > 0) page.Add(List(L("已安装", "Installed"), here), 12);
        if (old.Count > 0) page.Add(List(L("只剩记录", "Records only"), old), 12);
        if (none.Count > 0) page.Add(Small(L("没有找到：", "Not found: ") + string.Join(L("、", ", "), none.Select(f => f.Kit.Tool.Name()))), 12);
        return page;
    }

    private UIElement List(string title, List<Finding> all)
    {
        var v = V(0, T(title, 13, bold: true));
        foreach (var f in all) { if (f != all[0]) v.Add(Line(), 10); v.Add(One(f), 10); }
        return Card(v);
    }

    private UIElement One(Finding f)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var found = f.Proofs.ToList();
        var trouble = f.Kit.Agent == Agent.WorkBuddy && !store.SigningIn && store.Problems.GetValueOrDefault(Agent.WorkBuddy) is { } p && p != Problem.SignedOut ? p.Text(Agent.WorkBuddy) : null;
        var name = V(3, T(f.Kit.Tool.Name(), 12, bold: true),
            Small(string.Join(" · ", found.Select(x => x.Name))).Tip(string.Join('\n', found.Select(x => $"{x.Name}: {(x.Place.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "~" + x.Place[home.Length..] : x.Place)}"))),
            trouble == null ? null : Small(trouble, Paint.Warn));
        name.VerticalAlignment = VerticalAlignment.Center;
        List<(UIElement?, double)> row = [(Dot(Paint.Of(f.Kit.Tool)), 0), (name, -1)];
        var signOut = Push(L("退出登录", "Sign out"), "wb.out", store.SignOutWorkBuddy);
        if (f.HasLimits && f.Kit.Agent is { } a)
        {
            if (a == Agent.WorkBuddy)
            {
                if (store.SigningIn) { row.Add((Small(L("请在浏览器里完成登录…", "Please sign in in the browser…")), 0)); row.Add((Push(L("取消", "Cancel"), "wb.cancel", store.CancelSignIn), 0)); }
                else row.Add((store.WorkBuddy.SignedIn ? signOut : Push(L("用浏览器登录", "Sign in with the browser"), "wb.in", store.SignInWorkBuddy), 0));
            }
            else if (store.Problems.GetValueOrDefault(a) == Problem.SignedOut && a.SignIn() is { } c) row.Add((Copyable(L($"没有登录，在终端运行 {c}", $"Not signed in; run {c} in a terminal"), 11, Paint.Soft), -1.4));
            var show = new CheckBox { Content = T(L("显示额度", "Show limits"), 12, Paint.Soft), IsChecked = !store.Options.Hidden.Contains(a), Uid = "show." + a, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 }.Named(L($"显示 {a.Name()} 的额度", $"Show the limits of {a.Name()}"));
            show.Click += (_, _) => store.Show(a, show.IsChecked == true);
            row.Add((show, 0));
        }
        else
        {
            if (HoldsPass(f)) row.Add((signOut, 0));
            row.Add((Small(f.Leftover ? L("程序不在了，旧用量仍会统计", "The program is gone; its past usage still counts")
                : f.NeedsProgram ? L("没有命令行程序，查不到额度", "Its limits need the command line program")
                : L("只统计用量，没有可查的额度", "Usage only; it has no limits to read")), -1.4));
        }
        return Row(10, [.. row]);
    }

    // Data and about

    private StackPanel Data()
    {
        var update = Push(L("更新", "Update"), "prices", () => store.Refresh(prices: true)); update.IsEnabled = !store.Busy;
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3);
        return V(12,
            Card(V(12,
                Setting(L("价格表", "Price list"), L("费用按公开价格估算，不是账单。更新需要联网。", "Costs are estimates from public prices, not a bill. Updating goes online."), store.Busy ? Spinner() : null, update),
                store.Error is { } e ? Copyable(e.Text, 11, Paint.Warn) : store.Note is { } n ? Small(n.Text) : null,
                Line(),
                Setting(L("日期按哪个时区划分", "Time zone of the days"), L($"想换时区，改 {store.SettingsPlace} 里的 scanner.bucketTimezone，比如 Europe/London。",
                    $"To change it, edit scanner.bucketTimezone in {store.SettingsPlace}, for example to Europe/London."), T(store.ZoneName, 12, Paint.Soft)))),
            Card(V(6, T(L("隐私", "Privacy"), 12, bold: true),
                Small(L("用量只读本机记录，不上传。统计程序以离线模式运行，代理也指向一个不通的地址。", "The usage comes from records on this PC and is not uploaded. The counting program runs in its offline mode, with its proxy set to an address that leads nowhere.")),
                Small(PanelPage.Privacy()))),
            Card(Setting("TokenPanel " + version, L("统计程序是 tokscale（MIT）。", "The counting is done by tokscale (MIT)."), Push(L("在 GitHub 看源码", "Source on GitHub"), "source", () => PanelPage.Open(new("https://github.com/zhy-ai0626/TokenPanel"))))));
    }
}
