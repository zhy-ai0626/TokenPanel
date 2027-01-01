using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using static TokenPanel.Ui;

namespace TokenPanel;

/// The page with the limits and the usage. The window and the one above the tray each have their own.
public sealed class PanelPage : ContentControl
{
    private readonly Store store;
    private readonly ContentControl header = Place(), main = Place(), footer = Place();
    private readonly Grid all = new();
    private bool stale = true, allModels, toolCost, modelCost, menuOpen;
    public event Action? OpenSettings, Quit;
    /// The height of the contents has changed.
    public event Action? Resized;

    private static ContentControl Place() => new() { Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch };

    public PanelPage(Store store)
    {
        this.store = store;
        Focusable = false; HorizontalContentAlignment = HorizontalAlignment.Stretch; VerticalContentAlignment = VerticalAlignment.Stretch;
        FontFamily = Ui.Font;
        var scroll = new ScrollViewer { Content = main, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        foreach (var (x, h) in new (UIElement, GridLength)[] { (header, GridLength.Auto), (scroll, new(1, GridUnitType.Star)), (footer, GridLength.Auto) })
        {
            all.RowDefinitions.Add(new() { Height = h });
            Grid.SetRow(x, all.RowDefinitions.Count - 1);
            all.Children.Add(x);
        }
        Content = all;
        main.VerticalAlignment = VerticalAlignment.Top;   // Its own height, not the window's.
        main.SizeChanged += (_, _) => Resized?.Invoke();
        IsVisibleChanged += (_, _) => { if (IsVisible && stale) Draw(); };
        store.Changed += () => { stale = true; if (IsVisible) Draw(); };
    }

    /// Height that shows everything without scrolling.
    public double FullHeight => header.ActualHeight + main.ActualHeight + footer.ActualHeight;

    public void Draw()
    {
        stale = false;
        all.Background = Paint.Back;
        if (!menuOpen) Replace(header, Header()); Replace(main, Main()); Replace(footer, Footer());
    }

    private Grid Under(UIElement x, bool below)
    {
        var line = Line(); line.VerticalAlignment = below ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        var g = new Grid(); g.Children.Add(x); g.Children.Add(line);
        return g;
    }

    private UIElement Header()
    {
        var refresh = Tap(Icon("\uE72C"), "refresh", L("重新统计", "Count again"), () => { store.Refresh(); store.AskQuotas(20); }).Tip(L("重新统计", "Count again"));
        refresh.Padding = new(6); refresh.IsEnabled = !store.Busy || store.Quietly; if (!refresh.IsEnabled) refresh.Opacity = 0.4;
        Button gear = null!;
        gear = Tap(Icon("\uE713"), "gear", L("设置", "Settings"), () =>
        {
            MenuItem Item(string name, Action click) { var i = new MenuItem { Header = name }; i.Click += (_, _) => click(); return i; }
            var m = new ContextMenu { PlacementTarget = gear, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            m.Items.Add(Item(L("设置…", "Settings…"), () => OpenSettings?.Invoke()));
            m.Items.Add(new Separator());
            m.Items.Add(Item(L("退出 TokenPanel", "Quit TokenPanel"), () => Quit?.Invoke()));
            m.Closed += (_, _) => { menuOpen = false; stale = true; if (IsVisible) Draw(); };
            m.IsOpen = menuOpen = true;
        }).Tip(L("设置", "Settings"));
        gear.Padding = new(6);
        var row = Row(6, (T(L("Token 用量", "Token usage"), 15, bold: true), -1), (store.Busy ? Spinner() : null, 0), (refresh, 0), (gear, 0));
        row.Margin = new(16, 8, 10, 8);
        return Under(row, true);
    }

    private UIElement Footer()
    {
        var left = H(5, Icon("\uE72E", 11, Paint.Soft), T(L("用量只读本机记录，不上传", "Reads local records only, uploads nothing"), 11, Paint.Soft)).Tip(Privacy());
        var right = H(12, store.Note is { } n ? T(n.Text, 11, Paint.Soft) : null, store.Snap is { } s ? T(L("更新于 ", "Updated ") + Format.Ago(s.Updated, store.Now), 11, Paint.Soft) : null);
        var row = Row(12, (left, -1), (right, 0));
        row.Margin = new(16, 8, 16, 9);
        return Under(row, false);
    }

    private UIElement Main()
    {
        var pie = store.Pie;
        var page = new StackPanel { Margin = new(16, pie ? 10 : 16, 16, pie ? 10 : 16) };
        double gap = pie ? 8 : 12;
        if (store.Error is { } e)
        {
            page.Add(Row(6, (Icon("\uE7BA", 13, Paint.Warn), 0), (Copyable(e.Text, 12, Paint.Warn), -1),
                (store.NeedsRuntime ? Push(L("下载", "Download"), "runtime", () => Open(MissingRuntime.Download)).Tip(MissingRuntime.Download.ToString()) : null, 0)), gap);
        }
        // A PC where tokscale never ran has no prices yet, and fetching them goes online, so the user decides.
        else if (store.NeedsPrices)
            page.Add(Row(8, (T(L("还没有价格表，所以算不出费用。", "There is no price list yet, so there are no costs."), 12, Paint.Soft, wrap: true), -1), (Push(L("下载价格表", "Download prices"), "prices", () => store.Refresh(prices: true)), 0)), gap);
        if (store.ShownAgents.Any()) page.Add(Limits(pie), gap);
        if (store.Report is { } r)
        {
            page.Add(Row(8, (Choice("span", Spans.All.Select(s => (s, s.Name())), store.Span, s => store.Span = s), -1),
                (Choice("pie", [(false, L("条形图", "Bars")), (true, L("饼图", "Pies"))], pie, p => store.Pie = p), 0)), gap);
            page.Add(Cards(r.Total, pie), gap);
            page.Add(Trend(r, pie), gap);
            Shares(page, r, gap);
            page.Add(T(Notes(r), pie ? 10 : 11, Paint.Soft, wrap: true), gap);
        }
        else if (store.Error == null)
            page.Add(new Border { Padding = new(0, 120, 0, 120), Child = V(10, Spinner(), T(L("正在读取本机记录…", "Reading the records on this PC…"), 12, Paint.Soft).At(HorizontalAlignment.Center)).At(HorizontalAlignment.Center) }, gap);
        return page;
    }

    private string Notes(Report r)
    {
        string s; var missing = Format.Tokens(r.Total.Unpriced);
        if (store.Pie && r.Total.Unpriced > 0)
            s = L($"费用是估算，不是账单；带 + 的还缺 {missing} 没有价格的 Token。已经删掉的记录不算在内。", $"Costs are estimates, not a bill; + means that {missing} tokens without a price are missing. Deleted records are not counted. ");
        else
        {
            s = L("费用按公开价格估算，不是账单。已经删掉的记录不会算进来。", "Costs are estimates from public prices, not a bill. Records that were deleted are not counted. ");
            if (r.Total.Unpriced > 0) s += L($"有 {missing} Token 找不到价格，没有计入费用。", $"{missing} tokens have no known price and are left out of the costs. ");
            if (r.Total.Unpriced > 0 || r.Total.PartlyPriced) s += L("带 + 的金额还缺这一部分。", "Amounts with + lack that part. ");
        }
        if (store.Zone.GetUtcOffset(store.Now) != TimeZoneInfo.Local.GetUtcOffset(store.Now))
            s += L($"日期按 {store.ZoneName} 时间划分，和这台电脑现在的时区不同，改法见设置。", $"Days follow {store.ZoneName} time, which differs from this PC's; see the settings. ");
        return s;
    }

    public static string Privacy() =>
        L("额度由各工具用自己的登录去查，会联网；这个 App 不读取它们的密码或登录凭证。WorkBuddy 例外：在浏览器登录后，凭证由 Windows 加密保存在这台电脑上，只发给 www.workbuddy.ai 查积分。",
          "Each tool asks for its limits online with its own sign-in; this app never reads their passwords or passes. WorkBuddy is the exception: after you sign in in the browser, the pass stays on this PC, encrypted by Windows, and goes to www.workbuddy.ai only, to read the credits.");

    public static void Open(Uri u) { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.ToString()) { UseShellExecute = true })?.Dispose(); } catch (System.ComponentModel.Win32Exception) { } }

    // Limits: one line for each tool, its limits side by side, or why there are none

    private UIElement Limits(bool tight)
    {
        var timed = store.ShownAgents.Any(a => store.Quotas.GetValueOrDefault(a)?.Limits.Any(l => l.Passed(store.Now) != null) == true);
        var all = V(0, Row(8, (T(L("额度", "Limits"), 13, bold: true), 0), (T(timed ? L("已用比例，竖线是时间进度", "Share used; the line marks the time") : L("已用比例", "Share used"), 11, Paint.Soft), -1),
            (tight ? T(L("停在上面看重置时间", "Hover to see the resets"), 11, Paint.Soft) : null, 0)));
        foreach (var a in store.ShownAgents)
        {
            var q = store.Quotas.GetValueOrDefault(a);
            // Figures that are not fresh say so; otherwise the plan stands there.
            var ago = q == null ? "" : Format.Ago(q.Seen, store.Now);
            var age = q != null && store.Now - q.Seen > TimeSpan.FromMinutes(20) ? L(ago + "的记录", "From " + ago) : null;
            var under = tight ? age : age ?? q?.Plan;
            var name = V(2, T(a.Name(), 12), under == null ? null : T(under, 10, Paint.Soft)).Tip(age ?? q?.Plan ?? a.Name());
            name.VerticalAlignment = q == null ? VerticalAlignment.Center : VerticalAlignment.Top;
            all.Add(Row(12, (name, 92), (q != null ? Cells(q, tight) : Without(a), -1)), tight ? 6 : 10);
        }
        return Card(all, tight);
    }

    private UIElement Cells(Quota q, bool tight)
    {
        var rows = new StackPanel();
        for (var i = 0; i < q.Limits.Count; i += 2)
            rows.Add(Row(16, (Cell(q.Limits[i], tight), -1), (i + 1 < q.Limits.Count ? Cell(q.Limits[i + 1], tight) : q.Limits.Count > 1 ? Space() : null, -1)), tight ? 5 : 8);
        return rows;
    }

    private UIElement Cell(Limit l, bool tight)
    {
        var over = l.Resets <= store.Now;   // The figure belongs to a period that has ended.
        var name = l.Group is { Length: > 0 } g ? g + " " + l.Label : l.Label;
        var value = over ? "—" : l.Left is { } left ? L("剩 ", "Left ") + Format.Tokens((long)left) : Format.Percent(l.Used);
        var hot = !over && l.Used >= 0.8;
        string? place = l.Place(store.Now), resets = l.Resets is { } at ? Format.Reset(at, store.Now) : null;
        var meter = new Meter(over ? 0 : l.Used, hot ? Paint.Full : Paint.Calm, l.Passed(store.Now));
        UIElement said = T(name, 11, Paint.Soft), figure = T(value, 11, hot ? Paint.Warn : Paint.Text, bold: true);
        List<string> tip = [name];
        if (!over) tip.Add(L($"额度已用 {Format.Percent(l.Used)}", $"{Format.Percent(l.Used)} of the limit used"));
        if (l.Passed(store.Now) is { } part && place != null) tip.Add(L($"时间已过 {Format.Percent(part)}：{place}", $"{Format.Percent(part)} of the time gone: {place}"));
        if (resets != null) tip.Add(resets);
        if (!over && l.Resets is { } end) tip.Add(Format.Until(end, store.Now));
        FrameworkElement cell;
        if (tight) cell = Row(6, (said, 0), (meter, -1), (figure, 0));
        else
        {
            meter.Margin = new(0, 1, 0, 1);
            cell = V(4, Row(6, (said, -1), (figure, 0)), meter,
                place == null && resets == null ? null : Row(6, (T(place ?? "", 10, Paint.Soft), -1), (T(resets ?? "", 10, Paint.Soft), 0)));
        }
        return new Border { Background = Brushes.Transparent, Child = cell }.Tip(string.Join('\n', tip)).Named(string.Join(", ", tip));
    }

    private UIElement Without(Agent a)
    {
        if (a == Agent.WorkBuddy && store.SigningIn)
            return H(8, T(L("请在浏览器里完成登录…", "Please sign in in the browser…"), 11, Paint.Soft), Push(L("取消", "Cancel"), "wb.cancel", store.CancelSignIn));
        var problem = store.Problems.GetValueOrDefault(a);
        var said = problem?.Text(a) ?? L("正在读取…", "Reading…");
        var text = T(said, 11, Paint.Soft, wrap: true).Tip(said);
        if (a == Agent.WorkBuddy && problem != null)
            return Row(8, (text, -1), (Push(store.WorkBuddy.SignedIn ? L("重新登录", "Sign in again") : L("用浏览器登录", "Sign in with the browser"), "wb.in", store.SignInWorkBuddy)
                .Tip(L("登录凭证由 Windows 加密保存在这台电脑上，只发给 www.workbuddy.ai 查积分。", "The pass stays on this PC, encrypted by Windows, and goes to www.workbuddy.ai only, to read the credits.")), 0));
        if (problem == Problem.SignedOut && a.SignIn() is { } c) return Row(8, (text, 0), (Copyable(L($"在终端运行 {c}", $"Run {c} in a terminal"), 11, Paint.Soft), -1));
        return text;
    }

    // Usage

    /// Why a period has no costs to show.
    public static string NoCost(Usage u) => u.Unpriced > 0 || u.PartlyPriced ? L("这段时间的用量找不到价格", "No known price for the usage in this period") : L("这段时间的用量没有产生费用", "The usage in this period cost nothing");

    private static UIElement Cards(Usage total, bool tight)
    {
        UIElement One(string name, string value, string more)
        {
            var big = new Viewbox { Child = T(value, 18, bold: true), StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, MaxHeight = 26 };
            return Card(V(3, T(name, 11, Paint.Soft), big, tight ? null : T(more, 10, Paint.Soft)), tight).Tip(more).Named($"{name} {value}, {more}");
        }
        var cached = total.Total > 0 ? (total.CacheRead / (double)total.Total * 100).ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + "%" : null;
        return Row(8, (One(L("估算费用", "Estimated cost"), Format.Cost(total), L("按公开价格", "At public prices")), -1),
            (One(L("总 Token", "Total tokens"), Format.Tokens(total.Total), L("含缓存", "Including cache")), -1),
            (One(L("不含缓存读取", "Not from cache"), Format.Tokens(total.WithoutCacheRead), cached == null ? "—" : L($"缓存占 {cached}", $"{cached} from cache")), -1),
            (One(L("请求数", "Requests"), Format.Count(total.Requests), L("模型回复次数", "Model replies")), -1));
    }

    private UIElement Trend(Report r, bool tight)
    {
        var used = Tools.All.Where(t => r.Buckets.Any(b => b.Parts.GetValueOrDefault(t).Total > 0)).ToList();
        double height = tight ? 76 : 176;
        var filter = store.Only is { } t0 ? Tap(T(L($"只看 {t0.Name()}  ✕", $"{t0.Name()} only  ✕"), 12, Paint.Soft), "only", L("取消筛选", "Remove the filter"), () => store.Only = null).At(HorizontalAlignment.Left) : null;
        var all = V(0, Row(8, (T(r.Trend, 13, bold: true), 0), (filter ?? Space(), -1),
            (Choice("cost", [(false, L("Token", "Tokens")), (true, L("费用", "Cost"))], store.ByCost, c => store.ByCost = c), 0)));
        if (used.Count == 0 || (store.ByCost && r.Total.Cost == 0))
            all.Add(new Border { Height = height, Child = T(used.Count == 0 ? L("这段时间没有用量", "No usage in this period") : NoCost(r.Total), 12, Paint.Soft).At(HorizontalAlignment.Center) }, 10);
        else
        {
            all.Add(new TrendChart(r, store.ByCost, used, height), 10);
            if (!tight && used.Count > 1)
            {
                var legend = new WrapPanel();
                foreach (var t in used) legend.Children.Add(new Border { Margin = new(0, 0, 16, 2), Child = H(5, Dot(Paint.Of(t)), T(t.Name(), 11, Paint.Soft)) });
                all.Add(legend, 8);
            }
        }
        return Card(all, tight);
    }

    private static Grid UsageRow(string name, Brush color, Usage u, long most)
    {
        var g = Row(10, (T(name), 132), (new Meter(most > 0 ? u.Total / (double)most : 0, color), -1), (T(Format.Tokens(u.Total), 12, bold: true).At(HorizontalAlignment.Right), 62), (T(Format.Cost(u), 12, Paint.Soft).At(HorizontalAlignment.Right), 66));
        g.Background = Brushes.Transparent;
        string F(long n) => Format.Tokens(n);
        return g.Tip(name + "\n" + L($"新输入 {F(u.Input)} · 输出 {F(u.Output)} · 推理 {F(u.Reasoning)}\n缓存读取 {F(u.CacheRead)} · 缓存写入 {F(u.CacheWrite)} · 请求 {u.Requests}",
            $"New input {F(u.Input)} · Output {F(u.Output)} · Reasoning {F(u.Reasoning)}\nCache reads {F(u.CacheRead)} · Cache writes {F(u.CacheWrite)} · Requests {u.Requests}"));
    }

    private void Shares(StackPanel page, Report r, double gap)
    {
        if (r.Tools.Count == 0) return;
        void Pick(Tool t) => store.Only = store.Only == t ? null : t;
        var models = r.Models ?? [];
        if (store.Pie)
        {
            var tools = new RingCard("tools", L("工具分布", "By tool"), "\uE756", [.. r.Tools.Select(t => new Share(t.Tool.Name(), t.Usage, Paint.Of(t.Tool), t.Tool))], store.Only, Pick, models.Count == 0, toolCost, c => toolCost = c);
            if (models.Count == 0) page.Add(tools, gap);
            else
            {
                // Every model in a shade of its tool's colour.
                double[] shades = [1, 0.72, 0.5, 0.34, 0.24, 0.17];
                Dictionary<Tool, int> seen = [];
                var all = models.Select(m => { var n = seen.GetValueOrDefault(m.Tool); seen[m.Tool] = n + 1; return new Share(m.Name, m.Usage, Paint.Of(m.Tool, shades[Math.Min(n, 5)]), null); }).ToList();
                page.Add(Row(8, (tools, -1), (new RingCard("models", L("模型分布", "By model"), "\uE950", all, null, null, false, modelCost, c => modelCost = c), -1)), gap);
            }
        }
        else
        {
            var tools = V(0, Row(8, (T(L("按工具", "By tool"), 13, bold: true), -1), (T(L("点一行只看这个工具", "Click a row to see only that tool"), 11, Paint.Soft), 0)));
            for (var i = 0; i < r.Tools.Count; i++)
            {
                var (t, u) = r.Tools[i];
                var b = Tap(UsageRow(t.Name(), Paint.Of(t), u, r.Tools[0].Usage.Total), "tool." + t, $"{t.Name()} {Format.Tokens(u.Total)} {Format.Cost(u)}", () => Pick(t));
                b.Padding = new(0, 3, 0, 3); b.Opacity = store.Only == null || store.Only == t ? 1 : 0.4;
                if (store.Only == t) AutomationProperties.SetItemStatus(b, L("已选", "selected"));
                tools.Add(b, i == 0 ? 6 : 2);
            }
            page.Add(Card(tools), gap);
            if (models.Count > 0)
            {
                var list = V(0, T(L("按模型", "By model"), 13, bold: true));
                foreach (var m in allModels ? models : models.Take(6)) list.Add(UsageRow(m.Name, Paint.Soft, m.Usage, models[0].Usage.Total), 9);
                if (models.Count > 6) list.Add(Tap(T(allModels ? L("收起", "Show fewer") : L($"展开全部 {models.Count} 个", $"Show all {models.Count}"), 11, Paint.Soft), "models.all", L("全部模型", "All models"), () => { allModels = !allModels; Draw(); }).At(HorizontalAlignment.Left), 10);
                page.Add(Card(list), gap);
            }
        }
        if (r.Models == null)
            page.Add(T(!store.DayPossible ? L("这个时区，或者刚切换夏令时的时候，“24 小时”分不到各个模型；想看模型，请选“今天”或更长的时间。", "In this time zone, or when the clocks have just changed, “24 hours” cannot be split by model. For the models, choose “Today” or a longer time.")
                : store.Busy || store.CountingDay ? L("正在统计各个模型的用量…", "Counting the usage of each model…")
                : L("这次没有统计到各个模型；想看模型，请选“今天”或更长的时间。", "The models could not be counted this time. To see them, choose “Today” or a longer time."), 11, Paint.Soft, wrap: true), gap);
    }
}
