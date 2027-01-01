using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace TokenPanel;

/// Colours, in light and dark. The same as on the Mac.
public static class Paint
{
    public static bool Dark { get; private set; }
    public static Brush Back = null!, Card = null!, Edge = null!, Track = null!, Text = null!, Soft = null!, Warn = null!, Full = null!, Calm = null!;
    private static readonly Dictionary<Tool, SolidColorBrush> tools = [];

    private static SolidColorBrush B(int rgb, double opacity = 1)
    {
        var b = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)) { Opacity = opacity };
        b.Freeze();
        return b;
    }

    public static void Use(bool dark)
    {
        Dark = dark;
        SolidColorBrush C(int light, int night) => B(dark ? night : light);
        Back = C(0xf4f4f5, 0x101011); Card = C(0xffffff, 0x191919); Edge = C(0xe2e2e5, 0x2c2c2e); Track = C(0xe9e9ec, 0x2c2c2e);
        Text = C(0x191919, 0xefefef); Soft = C(0x666666, 0x9c9c9c); Warn = C(0xb45309, 0xe9a23b); Full = C(0xe9a93a, 0xe0a030); Calm = C(0x3f78d8, 0x5b8fe6);
        foreach (var t in Tools.All)
            tools[t] = t switch
            {
                Tool.Codex => C(0x257de0, 0x338ced), Tool.Claude => C(0xf47230, 0xe76624), Tool.Antigravity => C(0x00b894, 0x00a888), Tool.OpenCode => C(0xf2a600, 0xd28e05),
                Tool.CodeBuddy => C(0xee7fac, 0xe24d8b), Tool.Copilot => C(0x008a17, 0x0aac23), Tool.ZCode => C(0x6a4ce2, 0x9887ef), Tool.WorkBuddy => C(0xec4647, 0xeb6263),
                Tool.Dsh => C(0x8e8e93, 0x8e8e93), _ => C(0x5c5c61, 0x5c5c61)
            };
    }

    public static Brush Of(Tool t, double opacity = 1) => opacity == 1 ? tools[t] : Faded(tools[t], opacity);
    public static Brush Faded(Brush b, double opacity) { var f = b.Clone(); f.Opacity = opacity; f.Freeze(); return f; }
}

/// Small helpers to put a page together. The page is made anew whenever something changes, which happens rarely.
public static class Ui
{
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static TextBlock T(string s, double size = 12, Brush? color = null, bool bold = false, bool wrap = false, TextTrimming trim = TextTrimming.CharacterEllipsis) => new()
    {
        Text = s, FontSize = size, Foreground = color ?? Paint.Text, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : trim, VerticalAlignment = VerticalAlignment.Center
    };

    public static TextBlock Icon(string glyph, double size = 14, Brush? color = null) => new() { Text = glyph, FontFamily = Icons, FontSize = size, Foreground = color ?? Paint.Text, VerticalAlignment = VerticalAlignment.Center };

    /// Text that can be selected and copied.
    public static TextBox Copyable(string s, double size = 12, Brush? color = null, bool wrap = true) => new()
    {
        Text = s, FontSize = size, Foreground = color ?? Paint.Text, IsReadOnly = true, BorderThickness = default, Background = Brushes.Transparent, Padding = default, Margin = new(-2, 0, 0, 0),
        MinHeight = 0, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center, Style = null, Template = (ControlTemplate)Parse("""
            <ControlTemplate TargetType="TextBox"><ScrollViewer x:Name="PART_ContentHost" Background="Transparent" Focusable="False" VerticalScrollBarVisibility="Disabled" HorizontalScrollBarVisibility="Disabled"/></ControlTemplate>
            """)
    };

    public static StackPanel V(double gap, params UIElement?[] all) => Stack(Orientation.Vertical, gap, all);
    public static StackPanel H(double gap, params UIElement?[] all) => Stack(Orientation.Horizontal, gap, all);
    private static StackPanel Stack(Orientation o, double gap, UIElement?[] all)
    {
        var p = new StackPanel { Orientation = o };
        foreach (var x in all) if (x != null) p.Add(x, gap);
        return p;
    }
    public static void Add(this StackPanel p, UIElement x, double gap)
    {
        if (p.Children.Count > 0 && x is FrameworkElement f)
            f.Margin = p.Orientation == Orientation.Vertical ? new(f.Margin.Left, f.Margin.Top + gap, f.Margin.Right, f.Margin.Bottom) : new(f.Margin.Left + gap, f.Margin.Top, f.Margin.Right, f.Margin.Bottom);
        p.Children.Add(x);
    }

    /// Columns side by side. A width of 0 means as wide as its content, a negative one a share of what is left.
    public static Grid Row(double gap, params (UIElement? Item, double Width)[] all)
    {
        var g = new Grid();
        foreach (var (item, width) in all)
        {
            if (item == null) continue;
            if (g.ColumnDefinitions.Count > 0) g.ColumnDefinitions.Add(new() { Width = new(gap) });
            g.ColumnDefinitions.Add(new() { Width = width > 0 ? new(width) : width == 0 ? GridLength.Auto : new(-width, GridUnitType.Star) });
            Grid.SetColumn(item, g.ColumnDefinitions.Count - 1);
            g.Children.Add(item);
        }
        return g;
    }
    public static UIElement Space() => new Border();

    public static Border Card(UIElement content, bool tight = false) => new()
    {
        Child = content, Background = Paint.Card, BorderBrush = Paint.Edge, BorderThickness = new(1), CornerRadius = new(8), Padding = new(12, tight ? 9 : 12, 12, tight ? 9 : 12)
    };
    public static Border Line() => new() { Height = 1, Background = Paint.Edge, SnapsToDevicePixels = true };
    public static Border Dot(Brush b, double size = 8, double round = 2) => new() { Width = size, Height = size, Background = b, CornerRadius = new(round), VerticalAlignment = VerticalAlignment.Center };

    public static T Tip<T>(this T x, string? text) where T : FrameworkElement
    {
        if (!string.IsNullOrEmpty(text)) { x.ToolTip = new ToolTip { Content = new TextBlock { Text = text, FontSize = 12, FontFamily = Font, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 } }; ToolTipService.SetInitialShowDelay(x, 400); ToolTipService.SetShowDuration(x, 60000); }
        return x;
    }
    public static T Named<T>(this T x, string name) where T : UIElement { AutomationProperties.SetName(x, name); return x; }
    public static T At<T>(this T x, HorizontalAlignment h) where T : FrameworkElement { x.HorizontalAlignment = h; return x; }

    private static object Parse(string xaml) => XamlReader.Parse(xaml.Trim().Insert(xaml.Trim().IndexOf(' '), " xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\""));
    private static readonly ControlTemplate bare = (ControlTemplate)Parse("""
        <ControlTemplate TargetType="Button"><Border Background="{TemplateBinding Background}" CornerRadius="6" Padding="{TemplateBinding Padding}"><ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="Center"/></Border></ControlTemplate>
        """);

    /// A part of the page that can be clicked, without the look of a button. `id` lets the keyboard focus find it after a redraw.
    public static Button Tap(UIElement content, string id, string name, Action click)
    {
        var b = new Button { Content = content, Uid = id, Style = null, Template = bare, Background = Brushes.Transparent, Padding = default, MinHeight = 0, MinWidth = 0, HorizontalContentAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.Hand };
        b.Click += (_, _) => click();
        return b.Named(name);
    }

    /// A normal button.
    public static Button Push(string text, string id, Action click)
    {
        var b = new Button { Content = text, Uid = id, FontSize = 12, Padding = new(10, 3, 10, 4), MinHeight = 0, VerticalAlignment = VerticalAlignment.Center };
        b.Click += (_, _) => click();
        return b;
    }

    /// A few choices side by side.
    public static Border Choice<TValue>(string id, IEnumerable<(TValue Value, string Name)> items, TValue pick, Action<TValue> set)
    {
        var row = H(2);
        foreach (var (value, name) in items)
        {
            var on = EqualityComparer<TValue>.Default.Equals(value, pick);
            var b = Tap(T(name, 12, on ? Paint.Text : Paint.Soft, on), $"{id}.{value}", name, () => set(value));
            b.Padding = new(10, 3, 10, 4);
            if (on) { b.Background = Paint.Edge; AutomationProperties.SetItemStatus(b, L("已选", "selected")); }
            row.Add(b, 2);
        }
        return new() { Child = row, Background = Paint.Card, BorderBrush = Paint.Edge, BorderThickness = new(1), CornerRadius = new(8), Padding = new(2), HorizontalAlignment = HorizontalAlignment.Left };
    }

    public static UIElement Spinner() => new ProgressBar { IsIndeterminate = true, Width = 48, VerticalAlignment = VerticalAlignment.Center }.Named(L("正在统计", "Counting"));

    /// Puts a new page in place of the old one; the keyboard focus stays where it was.
    public static void Replace(ContentControl place, UIElement page)
    {
        var focus = Keyboard.FocusedElement is UIElement { Uid.Length: > 0 } f && f.IsDescendantOf(place) ? f.Uid : null;
        place.Content = page;
        if (focus == null) return;
        place.UpdateLayout();
        // Focus would scroll to the button, away from where the user is reading.
        RequestBringIntoViewEventHandler stay = (_, e) => e.Handled = true;
        place.AddHandler(FrameworkElement.RequestBringIntoViewEvent, stay);
        Find(place, focus)?.Focus();
        place.RemoveHandler(FrameworkElement.RequestBringIntoViewEvent, stay);
    }
    public static UIElement? Find(DependencyObject root, string id)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is UIElement u && u.Uid == id) return u;
            if (Find(c, id) is { } deeper) return deeper;
        }
        return null;
    }
}

/// A bar with a share filled, and a line where the time stands.
public sealed class Meter(double part, Brush color, double? mark = null) : FrameworkElement
{
    protected override Size MeasureOverride(Size room) => new(0, 6);
    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = 6, y = (ActualHeight - h) / 2;
        d.DrawRoundedRectangle(Paint.Track, null, new(0, y, w, h), 3, 3);
        if (part > 0) { var full = Math.Min(w, Math.Max(3, w * Math.Min(1, part))); d.DrawRoundedRectangle(color, null, new(0, y, full, h), Math.Min(3, full / 2), 3); }
        if (mark is not { } m) return;
        var x = Math.Min(w - 3, Math.Max(-1, w * m - 2));
        d.DrawRoundedRectangle(Paint.Card, null, new(x, y - 4, 4, 14), 2, 2);   // A gap on both sides, so it shows on the bar too.
        d.DrawRoundedRectangle(Paint.Text, null, new(x + 1, y - 3, 2, 12), 1, 1);
    }
}
