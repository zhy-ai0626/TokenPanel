using System.Windows.Threading;

namespace TokenPanel;

/// Everything the panel shows, and when it is fetched. Lives on the main thread.
public sealed class Store
{
    public Snapshot? Snap { get; set; }
    public Dictionary<Agent, Quota> Quotas { get; } = [];
    public Dictionary<Agent, Problem> Problems { get; } = [];
    /// Tools on this PC whose limits can be shown; new ones show until they are switched off.
    public IReadOnlyList<Agent> Agents { get; set; } = [];
    /// Everything that was looked for, found or not.
    public IReadOnlyList<Finding> Findings { get; set; } = [];
    public Words? Error { get; set; }
    /// The engine lacks Microsoft's C++ runtime.
    public bool NeedsRuntime { get; private set; }
    public Words? Note { get; private set; }
    public bool Busy { get; private set; }
    /// The running report is a slow one, which the refresh button can speed up.
    public bool Quietly { get; private set; }
    /// The last 24 hours are being counted by model.
    public bool CountingDay { get; private set; }
    public bool SigningIn { get; private set; }
    public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
    public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Local;
    public string ZoneName { get; private set; } = TimeZoneInfo.Local.Id;
    public string SettingsPlace => engine?.SettingsPlace ?? @"%APPDATA%\tokscale\settings.json";
    public Options Options { get; }
    public WorkBuddy WorkBuddy { get; }

    /// Something that is on show has changed.
    public event Action? Changed;
    /// The tray's figure may have changed, whether or not the panel shows.
    public event Action? Figure;
    /// Menus and window titles need their new texts.
    public event Action? Spoke;
    /// Whether someone can see the panel. Limits are asked for only then.
    public Func<bool> OnScreen = () => false;
    /// A panel is open but may be covered, so it is worth looking again in a minute.
    public Func<bool> Open = () => false;
    public Func<bool> LowPower = () => false;

    /// The language of Windows itself, not of its date and number formats.
    public static readonly string SystemLanguage = System.Globalization.CultureInfo.CurrentUICulture.Name;

    private readonly Engine? engine;
    private readonly Func<Finder> look;
    private Asker asker;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Normal);
    private readonly HashSet<Agent> asking = [];
    private readonly Dictionary<Agent, DateTimeOffset> asked = [];
    private readonly Dictionary<Agent, Pace> paces = [];
    private Pace pace = new();
    private DateTimeOffset? tried, dayTried;
    private bool wasVisible;

    public Store(Engine? engine, Options options, WorkBuddy workbuddy, Func<Finder>? look = null)
    {
        this.engine = engine; Options = options; WorkBuddy = workbuddy; this.look = look ?? Finder.Here;
        asker = new(new Finder());
        English = options.Language.IsEnglish(SystemLanguage);
        timer.Tick += (_, _) => Tick();
        if (engine != null) { Zone = engine.Zone; ZoneName = engine.ZoneName; }
    }

    // What the user can choose

    private Tool? only;
    public Tool? Only { get => only; set { only = value; Raise(); } }
    public Span Span { get => Options.Span; set { Options.Span = value; Options.Save(); Raise(); CountLastDay(); } }
    public bool ByCost { get => Options.ByCost; set { Options.ByCost = value; Options.Save(); Raise(); } }
    public bool Pie { get => Options.Pie; set { Options.Pie = value; Options.Save(); Raise(); } }
    public TrayFigure Tray { get => Options.Tray; set { Options.Tray = value; Options.Save(); Raise(); Figure?.Invoke(); Reschedule(); } }
    public Language Language
    {
        get => Options.Language;
        set { Options.Language = value; Options.Save(); English = value.IsEnglish(SystemLanguage); Spoke?.Invoke(); Figure?.Invoke(); Raise(); }
    }
    public void Show(Agent a, bool show)
    {
        if (show) Options.Hidden.Remove(a); else Options.Hidden.Add(a);
        Options.Save(); Raise();
        if (OnScreen()) AskQuotas();
    }
    public IEnumerable<Agent> ShownAgents => Agents.Where(a => !Options.Hidden.Contains(a));

    public void Raise() => Changed?.Invoke();

    // Time

    /// A time in the future means that the clock was set back; such an answer counts as old.
    private static TimeSpan? Age(DateTimeOffset? d) => d is not { } at ? null : DateTimeOffset.UtcNow - at is var a && a < TimeSpan.Zero ? TimeSpan.MaxValue : a;
    private DateTime Wall(DateTimeOffset d) => Clock.Wall(d, Zone);
    private bool Figured => Options.Tray != TrayFigure.None;

    /// Called when the panel opens.
    public void RefreshIfOld()
    {
        Now = DateTimeOffset.UtcNow;
        // Slow work under way hurries if what shows meanwhile is old.
        static bool Old(DateTimeOffset? d) => (Age(d) ?? TimeSpan.MaxValue) > Schedule.QuietAge;
        foreach (var a in asking) if (Old(Quotas.GetValueOrDefault(a)?.Seen)) paces[a].Hurry();
        if (Quietly && Old(Snap?.Updated)) Refresh();
        AskQuotas(Schedule.OpenQuota);
        switch (Schedule.OpenUsage(Age(tried), Error != null))
        {
            case Schedule.Speed.Quiet: Refresh(quiet: true); break;
            case Schedule.Speed.Full: Refresh(); break;
        }
        Raise();
    }

    /// Called when the panel or window appears, disappears or may have been covered.
    public void VisibilityChanged()
    {
        var shown = OnScreen();
        if (shown == wasVisible) { if (!timer.IsEnabled) Reschedule(); return; }
        wasVisible = shown;
        if (shown) Tick(); else Reschedule();
    }

    /// One timer, set anew each time: while nothing shows there is no reason to wake every minute.
    private void Reschedule()
    {
        timer.Stop();
        var now = DateTimeOffset.UtcNow;
        if (Schedule.NextWake(Open(), Figured, LowPower(), Busy ? now : tried ?? now, now, Zone) is not { } next) return;
        timer.Interval = next - now;
        timer.Start();
    }

    /// Also called after the PC has slept, when the clock was set, and when the power changes.
    public void Tick()
    {
        var shown = wasVisible = OnScreen();
        if (shown) { Now = DateTimeOffset.UtcNow; Raise(); }
        Figure?.Invoke();   // After midnight the tray must not keep yesterday's figure.
        if (Schedule.AutoInterval(shown, Figured, LowPower()) is { } every)
        {
            if (shown) AskQuotas(age => (age ?? TimeSpan.MaxValue) >= every ? Schedule.Speed.Quiet : Schedule.Speed.Skip);
            var early = Snap is { } s && Schedule.Early(Wall(s.Updated), tried is { } t ? Wall(t) : DateTime.MinValue, WantsDay ? s.Last?.End : null, Wall(DateTimeOffset.UtcNow));
            if (early || (Age(tried) ?? TimeSpan.MaxValue) >= every) Refresh(quiet: true);
        }
        CountLastDay();
        Reschedule();
    }

    // Usage

    public async void Refresh(bool prices = false, bool quiet = false)
    {
        if (Busy) { if (!quiet) { pace.Hurry(); Quietly = false; Raise(); } return; }
        tried = DateTimeOffset.UtcNow;
        if (engine == null) { Error = new("App 里缺少统计程序，请重新解压完整的文件夹。", "The counting program is missing from the app. Please unpack the whole folder again."); Raise(); return; }
        Busy = true; Quietly = quiet; Note = null;
        var mine = pace = new Pace(quiet);
        Reschedule(); Raise();
        // Asked only when the report gets there: a panel that is just opening is not on screen yet.
        var main = Dispatcher.CurrentDispatcher;
        bool Day() { try { return main.Invoke(() => WantsDay); } catch (TaskCanceledException) { return false; } }
        try
        {
            var (snap, zone, name, problem) = await Task.Run(() =>
            {
                // One price list can fail while the others arrive, so the figures are worked out again either way.
                Words? trouble = null;
                if (prices) try { engine.RefreshPrices(); } catch (Exception e) when (e is not MissingRuntime) { trouble = Words.Of(e); }
                return (engine.Load(pace: mine, last: Day), engine.Zone, engine.ZoneName, trouble);
            });
            Snap = snap; Zone = zone; ZoneName = name; NeedsRuntime = false;
            Error = problem == null ? null : new Words("价格表没有全部更新，已用现有的价格重新计算。", "Not all prices were updated; the costs use the prices at hand. ") + problem;
            if (prices && problem == null) Note = new("价格表已更新", "Prices updated");
        }
        catch (Exception e) { Error = Words.Of(e); NeedsRuntime = e is MissingRuntime; }   // The last good figures stay on screen.
        Now = DateTimeOffset.UtcNow; Busy = false; Quietly = false;
        Figure?.Invoke(); Reschedule(); CountLastDay(); Raise();
    }

    private bool WantsDay => Span == Span.Last24h && OnScreen();
    /// In some time zones, and when the clocks change, the 24 hours cannot be counted by model.
    public bool DayPossible => LastDay.For(DateTimeOffset.UtcNow, Zone) != null;

    /// Counts the last 24 hours by model, which costs one more run: only when someone looks at them and the report has not brought them.
    private async void CountLastDay()
    {
        if (!WantsDay || !DayPossible || Busy || CountingDay || engine == null || Snap is not { Last: null } s) return;
        if (dayTried is { } t && t > s.Updated && Age(t) < Schedule.DayRetry) return;   // It has just failed.
        dayTried = DateTimeOffset.UtcNow;
        // With an older report the total would hold usage that the columns lack, so everything is counted again.
        if (Age(s.Updated) > TimeSpan.FromMinutes(1)) { Refresh(); return; }
        CountingDay = true; Raise();
        var last = await Task.Run(() => { try { return engine.LastDay(); } catch (Exception) { return null; } });
        CountingDay = false;
        // A report that began meanwhile brings figures of its own.
        if (last != null && Snap?.Updated == s.Updated) { Now = DateTimeOffset.UtcNow; Snap = Snap with { Last = last }; }
        Raise();
    }

    public Report? Report => Snap is { } s ? TokenPanel.Report.Make(s, Span, Only, Wall(Now)) : null;
    /// Nothing at all has a price.
    public bool NeedsPrices => !Busy && Snap is { } s && s.Days.Any(e => e.Usage.Unpriced > 0) && s.Days.All(e => e.Usage.Cost == 0);
    public Usage? Today => Snap is { } s ? TokenPanel.Report.Make(s, Span.Today, null, Wall(DateTimeOffset.UtcNow)).Total : null;

    // Limits

    private Task? looking;
    /// Looks again for the tools on this PC. Not on the main thread: a folder in PATH may be on a network that does not answer.
    private Task Look() => looking is { IsCompleted: false } ? looking : looking = LookNow();
    private async Task LookNow()
    {
        try
        {
            var (f, found) = await Task.Run(() => { var f = look(); return (f, f.Look()); });
            asker = new(f);
            Findings = found;
            Agents = [.. found.Where(x => x.HasLimits).Select(x => x.Kit.Agent!.Value)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }   // What was found before stays.
    }
    public async void LookAgain() { await Look(); Raise(); }

    /// Asks every shown tool whose answer is older than `after`; each answer appears as it arrives.
    public void AskQuotas(double after = 300)
    {
        foreach (var a in asking) paces[a].Hurry();
        AskQuotas(age => (age ?? TimeSpan.MaxValue).TotalSeconds >= after ? Schedule.Speed.Full : Schedule.Speed.Skip, look: true);
    }

    /// A tick looks for new tools only when some limit is due anyway.
    private async void AskQuotas(Func<TimeSpan?, Schedule.Speed> speed, bool look = false)
    {
        if (engine == null) return;
        bool Waits(Agent a) => asking.Contains(a) || (a == Agent.WorkBuddy && (SigningIn || (!WorkBuddy.SignedIn && Problems.ContainsKey(a))));
        Schedule.Speed Due(Agent a) => Waits(a) ? Schedule.Speed.Skip : speed(asked.TryGetValue(a, out var at) ? Age(at) : null);
        if (!look && ShownAgents.All(a => Due(a) == Schedule.Speed.Skip)) return;
        await Look();
        Raise();
        foreach (var a in ShownAgents.ToList())
        {
            var s = Due(a);
            if (s != Schedule.Speed.Skip) Ask(a, new Pace(s == Schedule.Speed.Quiet));
        }
    }

    private async void Ask(Agent a, Pace p)
    {
        paces[a] = p; asked[a] = DateTimeOffset.UtcNow; asking.Add(a);
        Answer? r;
        try { var with = asker; r = a == Agent.WorkBuddy ? await WorkBuddy.Credits() : await Task.Run(() => with.Ask(a, p)); }
        catch (Exception) { r = Problem.Failed; }
        asking.Remove(a); Now = DateTimeOffset.UtcNow;
        if (r is { } answer) Take(answer, a);   // null: a sign-in brings its own answer.
        Raise();
    }

    public void Take(Answer r, Agent a)
    {
        if (r.Quota is { } q)
        {
            // Codex's own record can be older than the last live answer.
            if (Quotas.TryGetValue(a, out var had) && had.Seen > q.Seen) { Problems[a] = Problem.Failed; return; }
            Quotas[a] = q; Problems.Remove(a);
            return;
        }
        Problems[a] = r.Problem!;
        if (r.Problem!.Kind is not (ProblemKind.Said or ProblemKind.Failed)) Quotas.Remove(a);   // After a passing failure the last figures stay, with their age.
    }

    public async void SignInWorkBuddy()
    {
        SigningIn = true; Raise();
        Answer? r;
        try { r = await WorkBuddy.SignIn(); }
        catch (Exception e) { r = Problem.Said(Words.Of(e)); }   // No browser, for example.
        if (r is not { } answer) return;
        SigningIn = false; Now = DateTimeOffset.UtcNow; asked[Agent.WorkBuddy] = Now;
        Take(answer, Agent.WorkBuddy); Raise();
    }
    public void CancelSignIn()
    {
        WorkBuddy.Cancel(); SigningIn = false;
        if (WorkBuddy.SignedIn) { asked.Remove(Agent.WorkBuddy); AskQuotas(); }
        Raise();
    }
    public void SignOutWorkBuddy() { WorkBuddy.SignOut(); SigningIn = false; Take(Problem.SignedOut, Agent.WorkBuddy); Raise(); }
}
