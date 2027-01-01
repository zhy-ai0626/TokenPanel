using System.Text;
using System.Windows;

namespace TokenPanel;

public static class Start
{
    private static readonly string Kept = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TokenPanel", "settings.json");
    private static readonly string Local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TokenPanel");

    [STAThread]
    public static int Main(string[] args)
    {
        Native.NoErrorBoxes();
        if (args is ["--check", var report]) return Checkup.Write(report);
        if (args is ["--selfcheck", var folder]) return SelfCheck.Run(folder);

        // A second start only shows the window of the first.
        EventWaitHandle show; bool first;
        try { show = new(false, EventResetMode.AutoReset, @"Local\TokenPanel.Show", out first); }
        catch (UnauthorizedAccessException)
        {
            English = Options.Load(Kept).Language.IsEnglish(Store.SystemLanguage);
            MessageBox.Show(L("TokenPanel 已经以管理员身份在运行，请点任务栏右下角的图标打开它。想正常启动，请先从图标的右键菜单退出。",
                "TokenPanel is already running as administrator. Open it with its icon at the right end of the taskbar. To start it normally, quit it first from the icon's menu."), "TokenPanel");
            return 1;
        }
        using var keep = show;
        if (!first) { Desktop.LetOthersCome(); show.Set(); return 0; }

        var app = new Application();
        app.DispatcherUnhandledException += (_, e) => { Log(e.Exception); e.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject as Exception);
        Scratch.CleanUp();
        var store = new Store(Engine.Bundled(), Options.Load(Kept), new WorkBuddy(new Drawer(Path.Combine(Local, "workbuddy.bin")), PanelPage.Open));
        var host = new Host(app, store);
        app.SessionEnding += (_, _) => host.Quit();
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => app.Dispatcher.BeginInvoke(host.ShowWindow), null, Timeout.Infinite, false);
        app.Startup += (_, _) => host.Start();
        return app.Run();
    }

    /// What went wrong, for a report. The newest 200 KB stay.
    private static void Log(Exception? e)
    {
        try
        {
            Directory.CreateDirectory(Local);
            var f = Path.Combine(Local, "errors.log");
            if (File.Exists(f) && new FileInfo(f).Length > 200_000) File.Delete(f);
            File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {e}\n\n");
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }
}

/// `TokenPanel.exe --check report.txt`: counts once, asks every tool once, and writes down the figures, to compare them
/// with the tools' own. No names, prompts or passes are in it.
public static class Checkup
{
    public static int Write(string file)
    {
        English = false;
        var s = new StringBuilder();
        void Line(string x) => s.AppendLine(x);
        var ok = true;
        Line($"TokenPanel {typeof(Checkup).Assembly.GetName().Version?.ToString(3)}，{System.Runtime.InteropServices.RuntimeInformation.OSDescription} {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}");
        if (Engine.Bundled() is not { } engine) { Line("缺少统计程序 engine\\tokscale.exe"); ok = false; }
        else
            try
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var snap = engine.Load(last: () => true);
                var now = Clock.Wall(snap.Updated, engine.Zone);
                Line($"统计用时 {clock.Elapsed.TotalSeconds:F1} 秒，时区 {engine.ZoneName}\n");
                foreach (var span in Spans.All)
                {
                    var r = Report.Make(snap, span, null, now);
                    Line($"{span.Name()}：{r.Total.Total:N0} Token，{Format.Cost(r.Total)}，{r.Total.Requests:N0} 次请求；柱状图合计 {r.Buckets.Sum(b => b.Parts.Values.Sum(u => u.Total)):N0}");
                    foreach (var (t, u) in r.Tools) Line($"    {t.Name()}：{u.Total:N0}");
                }
            }
            catch (Exception e) { Line("统计失败：" + Words.Of(e).Zh); ok = false; }
        Line("\n工具和额度");
        var finder = Finder.Here(); var asker = new Asker(finder);
        foreach (var f in finder.Look())
        {
            Line($"{f.Kit.Tool.Name()}：{(f.Installed ? "已安装" : f.Leftover ? "只剩记录" : "没有找到")}{string.Concat(f.Proofs.Select(p => $"\n    {p.Name} {p.Place.Replace(finder.Home, "~", StringComparison.OrdinalIgnoreCase)}"))}");
            if (!f.HasLimits || f.Kit.Agent is not { } a || a == Agent.WorkBuddy) continue;
            var answer = asker.Ask(a);
            Line(answer.Quota is { } q ? "    额度 " + string.Join("；", q.Limits.Select(l => $"{l.Group} {l.Label} 已用 {Format.Percent(l.Used)}{(l.Resets is { } at ? "，" + Format.Reset(at, DateTimeOffset.UtcNow) : "")}".Trim())) : "    额度 " + answer.Problem!.Text(a));
        }
        File.WriteAllText(file, s.ToString(), new UTF8Encoding(true));
        return ok ? 0 : 1;
    }
}
