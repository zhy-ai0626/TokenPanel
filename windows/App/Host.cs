using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace TokenPanel;

/// The windows, the tray icon, and what Windows tells the app.
public sealed class Host
{
    public Store Store { get; }
    public Window? Window { get; private set; }
    public Window? Corner { get; private set; }
    public Window? Settings { get; private set; }
    public Tray Tray { get; }
    private PanelPage? windowPage, cornerPage;
    private SettingsPage? settingsPage;
    private DateTime cornerClosed;
    private bool locked, dark, quitting, wasPie, pressedOpen;
    private readonly IDisposable display;
    private readonly Application app;
    private readonly Action leave;

    /// `leave` ends the app; the self-check goes on instead.
    public Host(Application app, Store store, Action? leave = null)
    {
        this.app = app; Store = store; this.leave = leave ?? app.Shutdown;
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Dress();
        Tray = new(Press, Click, OpenCorner, ShowWindow, ShowSettings, Quit);
        store.OnScreen = () => !locked && !dark && (Desktop.Visible(Window) || Desktop.Visible(Corner));
        store.Open = () => !locked && !dark && (Window is { IsVisible: true, WindowState: not WindowState.Minimized } || Corner?.IsVisible == true);
        store.LowPower = () => Desktop.EnergySaver;
        store.Figure += () => { if (!quitting) Tray.Update(Store.Today, Store.Tray); };
        store.Spoke += () => { Tray.Speak(); if (Settings != null) Settings.Title = L("TokenPanel 设置", "TokenPanel Settings"); foreach (var w in new[] { Window, Corner, Settings }) Speak(w); };
        store.Changed += () => { if (Store.Pie != wasPie) Resize(); };
        display = Desktop.WatchDisplay(on => { if (dark != on) return; dark = !on; Later(Store.VisibilityChanged); });
        // These come on a thread of their own.
        SystemEvents.PowerModeChanged += Power; SystemEvents.TimeChanged += Time; SystemEvents.SessionSwitch += Session; SystemEvents.UserPreferenceChanged += Preference; SystemEvents.DisplaySettingsChanged += Time;
    }

    private void Later(Action a) { if (!quitting) app.Dispatcher.BeginInvoke(() => { if (!quitting) a(); }); }
    /// Timers stand still while the PC sleeps, so after waking the next one would come too late.
    private void Power(object s, PowerModeChangedEventArgs e) { if (e.Mode != PowerModes.Suspend) Later(Store.Tick); }
    private void Time(object? s, EventArgs e) { TimeZoneInfo.ClearCachedData(); Later(Store.Tick); }
    private void Session(object s, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect) Later(() => { locked = true; Store.VisibilityChanged(); });
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect) Later(() => { locked = false; Store.VisibilityChanged(); });
    }
    private void Preference(object s, UserPreferenceChangedEventArgs e) { if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle) Later(() => { if (Paint.Dark != Desktop.DarkApps) { Dress(); Store.Raise(); } Tray.Update(Store.Today, Store.Tray); }); }

    private void Dress()
    {
        var night = Desktop.DarkApps;
        Paint.Use(night);
        app.ThemeMode = night ? ThemeMode.Dark : ThemeMode.Light;
        foreach (var w in new[] { Window, Corner, Settings }) if (w != null) { w.Background = Paint.Back; w.BorderBrush = Paint.Edge; }
    }

    public void Start()
    {
        Tray.Update(null, Store.Tray);
        ShowWindow();
        Store.Tick();
    }

    private static void Speak(Window? w) { if (w != null) w.Language = XmlLanguage.GetLanguage(English ? "en-US" : "zh-CN"); }

    private Window Make(string title, double width, double height)
    {
        var w = new Window { Title = title, Width = width, Height = height, Background = Paint.Back, FontFamily = Ui.Font, WindowStartupLocation = WindowStartupLocation.CenterScreen, UseLayoutRounding = true, Icon = BitmapFrame.Create(new Uri("pack://application:,,,/TokenPanel;component/TokenPanel.ico")) };
        Speak(w);
        // When a window comes, goes, or moves to the front, what can be seen has changed.
        w.IsVisibleChanged += (_, _) => Later(Store.VisibilityChanged); w.StateChanged += (_, _) => Later(Store.VisibilityChanged);
        w.Activated += (_, _) => Later(Store.VisibilityChanged); w.Deactivated += (_, _) => Later(Store.VisibilityChanged);
        return w;
    }

    private PanelPage Page()
    {
        var p = new PanelPage(Store);
        p.OpenSettings += ShowSettings; p.Quit += Quit; p.Resized += () => { if (Store.Pie) Later(Resize); };
        return p;
    }

    private bool shownBefore;

    /// Starting the app again shows its window: the tray may hide the icon.
    public void ShowWindow()
    {
        Corner?.Hide();
        if (Window == null)
        {
            Window = Make("TokenPanel", 556, 800);
            Window.MinWidth = 536; Window.MinHeight = 420;
            Window.Content = windowPage = Page();
            Window.MaxHeight = double.PositiveInfinity;
            Window.Height = Math.Min(800, SystemParameters.WorkArea.Height - 20);
            Window.Closing += (_, e) =>
            {
                if (quitting) return;
                e.Cancel = true; Window.Hide();
                if (!Store.Options.TrayHint) { Store.Options.TrayHint = true; Store.Options.Save(); Tray.Hint(); }
            };
        }
        if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
        var first = !shownBefore; shownBefore = true;
        Window.Show(); Window.Activate();
        if (first) Desktop.Fit(Window, Window.ActualHeight);   // The height was chosen for the main screen, and it may be on another.
        Store.RefreshIfOld();
        if (Store.Pie) Later(Resize);
    }

    /// The press takes the focus from an open panel, which closes it before the icon hears of the press.
    internal void Press() => pressedOpen = Corner?.IsVisible == true || DateTime.UtcNow - cornerClosed < TimeSpan.FromMilliseconds(300);
    internal void Click() { if (pressedOpen) Corner?.Hide(); else OpenCorner(); }
    public void Toggle() { Press(); Click(); }

    private void OpenCorner()
    {
        if (Corner == null)
        {
            Corner = Make("TokenPanel", 540, 680);
            Corner.WindowStartupLocation = WindowStartupLocation.Manual;
            Corner.WindowStyle = WindowStyle.None; Corner.ResizeMode = ResizeMode.NoResize; Corner.ShowInTaskbar = false; Corner.Topmost = true;
            Corner.BorderThickness = new(1); Corner.BorderBrush = Paint.Edge;
            Corner.Content = cornerPage = Page();
            Corner.Deactivated += (_, _) => { cornerClosed = DateTime.UtcNow; Corner.Hide(); };
            Corner.Closing += (_, e) => { if (!quitting) { e.Cancel = true; Corner.Hide(); } };
            Corner.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Corner.Hide(); };
            Desktop.Round(Corner);
        }
        Store.Now = DateTimeOffset.UtcNow;
        Place();
        Corner.Show(); Corner.Activate();
        Store.RefreshIfOld();
        if (Store.Pie) Later(Resize);
    }
    private void Place() => Desktop.ToCorner(Corner!, 540, room => Store.Pie && cornerPage!.FullHeight > 100 ? cornerPage.FullHeight + 3 : Math.Min(680, room));

    /// With pies the panel shrinks to its contents; with bars it has its usual height and scrolls.
    private void Resize()
    {
        if (Corner?.IsVisible == true) Place();
        if (Window is { IsVisible: true, WindowState: WindowState.Normal } && (Store.Pie || wasPie))
        {
            var frame = Window.ActualHeight - windowPage!.ActualHeight;
            Desktop.Fit(Window, Store.Pie ? windowPage.FullHeight + frame : 800);
        }
        wasPie = Store.Pie;
    }

    public void ShowSettings()
    {
        Corner?.Hide();
        if (Settings == null)
        {
            Settings = Make("", 540, 600);
            Settings.ResizeMode = ResizeMode.CanMinimize;
            Settings.Content = settingsPage = new SettingsPage(Store);
            // A closed settings window goes away, so that it is not drawn for nothing.
            Settings.Closed += (_, _) => { settingsPage?.Gone(); settingsPage = null; Settings = null; };
        }
        Settings.Title = L("TokenPanel 设置", "TokenPanel Settings");
        if (Settings.WindowState == WindowState.Minimized) Settings.WindowState = WindowState.Normal;
        Settings.Show(); Settings.Activate();
        Store.LookAgain();
    }

    public void Quit()
    {
        if (quitting) return;
        quitting = true;
        SystemEvents.PowerModeChanged -= Power; SystemEvents.TimeChanged -= Time; SystemEvents.SessionSwitch -= Session; SystemEvents.UserPreferenceChanged -= Preference; SystemEvents.DisplaySettingsChanged -= Time;
        Tray.Dispose(); display.Dispose();
        Child.StopAll(); Scratch.CleanUp();
        leave();
    }
}
