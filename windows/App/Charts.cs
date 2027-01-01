using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using static TokenPanel.Ui;

namespace TokenPanel;

/// The stacked columns. The column under the pointer stands out, and a small window tells its figures.
public sealed class TrendChart : FrameworkElement
{
    private readonly Report report;
    private readonly bool cost;
    private readonly List<Tool> used;
    private readonly Popup tip;
    private int? hover;
    private double left, bottom;

    public TrendChart(Report report, bool cost, List<Tool> used, double height)
    {
        this.report = report; this.cost = cost; this.used = used; Height = height; ClipToBounds = false;
        tip = new() { PlacementTarget = this, Placement = PlacementMode.Relative, AllowsTransparency = true, IsHitTestVisible = false };
        Unloaded += (_, _) => tip.IsOpen = false;
        this.Named(report.Trend + L("，具体数字见下面的列表", "; the lists below give the figures"));
    }

    private double Amount(Usage u) => cost ? u.Cost : u.Total;
    private string Say(Usage u) => cost ? Format.Cost(u) : Format.Tokens(u.Total);

    /// Round steps for about `wanted` lines.
    public static double StepFor(double most, int wanted)
    {
        if (most <= 0) return 1;
        var raw = most / wanted; var ten = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        return ten * (raw / ten) switch { <= 1 => 1, <= 2 => 2, <= 2.5 => 2.5, <= 5 => 5, _ => 10 };
    }

    private FormattedText Write(string s) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new(Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 10, Paint.Soft, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private double ColumnWidth => (ActualWidth - left) / report.Buckets.Count;
    private double Middle(int i) => left + (i + 0.5) * ColumnWidth;

    protected override void OnRender(DrawingContext d)
    {
        var all = report.Buckets; int n = all.Count;
        var most = all.Max(b => used.Sum(t => Amount(b.Parts.GetValueOrDefault(t))));
        var step = StepFor(most, Height < 100 ? 2 : 4);
        var top = Math.Max(step, Math.Ceiling(most / step - 1e-9) * step);
        var lines = Enumerable.Range(0, (int)Math.Round(top / step) + 1).Select(i => (Value: i * step, Text: Write(Format.Axis(i * step, cost)))).ToList();
        left = lines.Max(l => l.Text.Width) + 8; bottom = Height - 18;
        d.DrawRectangle(Brushes.Transparent, null, new(0, 0, ActualWidth, Height));   // So that the pointer is noticed between the columns.
        double Y(double v) => bottom - (bottom - 6) * v / top;
        var pen = new Pen(Paint.Edge, 1);
        foreach (var (v, text) in lines)
        {
            var y = Math.Round(Y(v)) + 0.5;
            d.DrawLine(pen, new(left, y), new(ActualWidth, y));
            d.DrawText(text, new(left - 8 - text.Width, y - text.Height / 2));
        }

        var w = ColumnWidth * 0.72; var round = n > 40 ? 1 : 2;
        for (var i = 0; i < n; i++)
        {
            var here = used.Where(t => Amount(all[i].Parts.GetValueOrDefault(t)) > 0).ToList();
            d.PushOpacity(hover == null || hover == i ? 1 : 0.45);
            double at = 0;
            foreach (var t in here)
            {
                var v = Amount(all[i].Parts[t]); double y0 = Y(at), y1 = Y(at += v); var isTop = t == here[^1];
                // A hairline gap between two tools.
                var h = y0 - y1 - (isTop || y0 - y1 < 3 ? 0 : 1);
                var r = new Rect(Middle(i) - w / 2, y0 - h, w, h);
                if (isTop && h > round) { d.DrawRoundedRectangle(Paint.Of(t), null, r, round, round); d.DrawRectangle(Paint.Of(t), null, new(r.X, r.Y + round, r.Width, r.Height - round)); }
                else d.DrawRectangle(Paint.Of(t), null, r);
            }
            d.Pop();
        }

        var every = Math.Max(1, (int)Math.Ceiling(n / 7.0));
        for (var i = n > 24 ? every / 2 : 0; i < n; i += every)
        {
            var text = Write(all[i].Label);
            d.DrawText(text, new(Math.Min(ActualWidth - text.Width, Math.Max(0, Middle(i) - text.Width / 2)), bottom + 4));
        }
    }

    public void Point(int? i)
    {
        if (i == hover) return;
        hover = i;
        InvalidateVisual();
        if (i is not { } at) { tip.IsOpen = false; return; }
        tip.Child = Tell(report.Buckets[at]);
        var x = Middle(at); var onLeft = x > ActualWidth / 2;
        tip.HorizontalOffset = onLeft ? x - 224 : x + 12;
        tip.VerticalOffset = 0;
        tip.IsOpen = true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        var x = e.GetPosition(this).X;
        var i = (int)Math.Floor((x - left) / ColumnWidth);
        Point(x >= left && i < report.Buckets.Count ? i : null);
    }
    protected override void OnMouseLeave(MouseEventArgs e) => Point(null);

    public Border Tell(Bucket b)
    {
        var rows = b.Parts.Where(p => p.Value.Total > 0).OrderByDescending(p => Amount(p.Value)).ToList();
        var v = V(4, T(b.Title, 11, Paint.Soft), T(Say(Usage.Sum(b.Parts.Values)), 13, bold: true));
        foreach (var (t, u) in rows.Take(6)) v.Add(Row(5, (Dot(Paint.Of(t)), 0), (T(t.Name(), 11), -1), (T(Say(u), 11), 0)), 4);
        if (rows.Count > 6) v.Add(Row(5, (T(L($"其余 {rows.Count - 6} 个", $"{rows.Count - 6} more"), 11), -1), (T(Say(Usage.Sum(rows.Skip(6).Select(r => r.Value))), 11), 0)), 4);
        return new() { Child = v, Width = 212, Padding = new(8), Background = Paint.Card, BorderBrush = Paint.Edge, BorderThickness = new(1), CornerRadius = new(6) };
    }
}

public sealed record Share(string Name, Usage Usage, Brush Color, Tool? Tool)
{
    /// What "Other" is made of.
    public IReadOnlyList<Share> Parts { get; init; } = [];
    public bool Holds(Tool t) => Tool == t || Parts.Any(p => p.Tool == t);
}

/// A ring with the total inside and the figures listed under it, after Vibe Usage's distribution cards.
public sealed class RingCard : ContentControl
{
    private readonly string id, title, icon;
    private readonly List<Share> all;
    private readonly Tool? only;
    private readonly Action<Tool>? pick;
    /// The list stands beside the ring instead of under it.
    private readonly bool wide;
    private readonly Action<bool> setCost;
    private bool byCost;
    private string? hover;
    private readonly List<(Share Share, UIElement Slice, UIElement Line)> shown = [];
    private TextBlock small = null!, big = null!;

    public RingCard(string id, string title, string icon, List<Share> all, Tool? only, Action<Tool>? pick, bool wide, bool byCost, Action<bool> setCost)
    {
        (this.id, this.title, this.icon, this.all, this.only, this.pick, this.wide, this.byCost, this.setCost) = (id, title, icon, all, only, pick, wide, byCost, setCost);
        Focusable = false; HorizontalContentAlignment = HorizontalAlignment.Stretch; VerticalContentAlignment = VerticalAlignment.Stretch;
        Draw();
    }

    private double Amount(Usage u) => byCost ? u.Cost : u.Total;
    private string Say(Usage u) => byCost ? Format.Cost(u) : Format.Tokens(u.Total);
    private bool Faded(Share s) => hover != null ? hover != s.Name : only is { } t && !s.Holds(t);

    /// The six largest, and the others as one.
    private List<Share> Largest()
    {
        var sorted = all.OrderByDescending(s => Amount(s.Usage)).ToList();
        if (sorted.Count <= 7) return sorted;
        var rest = sorted[6..];
        return [.. sorted[..6], new(L("其他", "Other"), Usage.Sum(rest.Select(r => r.Usage)), Paint.Faded(Paint.Soft, 0.55), null) { Parts = rest }];
    }

    private void Draw()
    {
        var whole = Usage.Sum(all.Select(s => s.Usage));
        shown.Clear();
        var head = Row(5, (Icon(icon, 12, Paint.Soft), 14), (T(title, 13, bold: true), -1),
            (Choice(id + ".by", [(false, L("Token", "Tokens")), (true, L("费用", "Cost"))], byCost, v => { byCost = v; setCost(v); hover = null; Draw(); }), 0));
        UIElement body;
        if (Amount(whole) == 0) body = new Border { MinHeight = 90, Child = T(PanelPage.NoCost(whole), 12, Paint.Soft, wrap: true).At(HorizontalAlignment.Center) };
        else
        {
            var shares = Largest();
            var ring = Ring(shares, whole, out var slices);
            var list = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            for (var i = 0; i < shares.Count; i++)
            {
                var s = shares[i];
                UIElement line = new Border { Background = Brushes.Transparent, Padding = new(0, 1, 0, 1), Child = Row(6, (Dot(s.Color, 7, 3.5), 0), (T(s.Name, 11), -1), (T(Say(s.Usage), 11), 0),
                    (T(Format.Share(Amount(s.Usage), Amount(whole)), 11, Paint.Soft).At(HorizontalAlignment.Right), 40)) };
                if (s.Tool is { } t && pick != null) line = Tap(line, $"{id}.{t}", $"{s.Name} {Say(s.Usage)}", () => pick(t));
                ((FrameworkElement)line).Tip(Details(s, whole));
                Watch(line, s); Watch(slices[i], s);
                list.Children.Add(line);
                shown.Add((s, slices[i], line));
            }
            body = wide ? Row(28, (ring, 0), (list, -1)) : V(8, ring, list);
        }
        Replace(this, Card(V(8, head, body), true));
        if (shown.Count > 0) Paint_(whole);
    }

    private void Watch(UIElement x, Share s)
    {
        x.MouseEnter += (_, _) => { hover = s.Name; Paint_(Usage.Sum(all.Select(a => a.Usage))); };
        x.MouseLeave += (_, _) => { if (hover == s.Name) { hover = null; Paint_(Usage.Sum(all.Select(a => a.Usage))); } };
    }

    /// Shows which part is meant, without drawing anew.
    private void Paint_(Usage whole)
    {
        foreach (var (s, slice, line) in shown) { slice.Opacity = Faded(s) ? 0.3 : 1; line.Opacity = Faded(s) ? 0.45 : 1; }
        var one = shown.Select(x => x.Share).FirstOrDefault(s => s.Name == hover) ?? shown.Select(x => x.Share).FirstOrDefault(s => only != null && s.Tool == only);
        small.Text = one != null ? Format.Share(Amount(one.Usage), Amount(whole)) : byCost ? L("费用", "Cost") : L("Token", "Tokens");
        big.Text = Say(one?.Usage ?? whole);
    }

    private Grid Ring(List<Share> shares, Usage whole, out List<Path> slices)
    {
        const double size = 88, c = size / 2, outer = 39, inner = outer * 0.74;
        var canvas = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        canvas.Children.Add(new Ellipse { Stroke = Paint.Track, StrokeThickness = 4 });
        slices = [];
        double at = 0;
        foreach (var s in shares)
        {
            double from = at, to = at += Amount(s.Usage) / Amount(whole);
            Geometry g;
            if (to - from > 0.9999) g = new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(new(c, c), outer, outer), new EllipseGeometry(new(c, c), inner, inner));
            else
            {
                Point P(double share, double r) => new(c + r * Math.Sin(share * 2 * Math.PI), c - r * Math.Cos(share * 2 * Math.PI));
                var big = to - from > 0.5;
                g = new PathGeometry([new PathFigure(P(from, outer), [new ArcSegment(P(to, outer), new(outer, outer), 0, big, SweepDirection.Clockwise, true), new LineSegment(P(to, inner), true),
                    new ArcSegment(P(from, inner), new(inner, inner), 0, big, SweepDirection.Counterclockwise, true)], true)]);
            }
            var p = new Path { Data = g, Fill = s.Color, Stroke = Paint.Card, StrokeThickness = shares.Count > 1 ? 0.8 : 0 };
            if (s.Tool is { } t && pick != null) { p.Cursor = Cursors.Hand; p.MouseLeftButtonUp += (_, _) => pick(t); }
            p.Tip(Details(s, whole));
            slices.Add(p);
            canvas.Children.Add(p);
        }
        small = T("", 9, Paint.Soft).At(HorizontalAlignment.Center); big = T("", 12, bold: true).At(HorizontalAlignment.Center);
        canvas.Children.Add(new Viewbox { Child = V(1, small, big), MaxWidth = 54, StretchDirection = StretchDirection.DownOnly, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center });
        return canvas;
    }

    private string Details(Share s, Usage whole)
    {
        var more = string.Concat(s.Parts.Take(12).Select(p => $"\n· {p.Name}  {Say(p.Usage)}")) + (s.Parts.Count > 12 ? L($"\n· 还有 {s.Parts.Count - 12} 个", $"\n· {s.Parts.Count - 12} more") : "");
        return $"{s.Name} {Format.Share(Amount(s.Usage), Amount(whole))}\n{Format.Tokens(s.Usage.Total)} {L("Token", "tokens")} · {Format.Cost(s.Usage)} · {L($"请求 {s.Usage.Requests}", $"{s.Usage.Requests} requests")}{more}";
    }
}
