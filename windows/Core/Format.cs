using System.Globalization;

namespace TokenPanel;

public static class Format
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    /// Like C's "%.1f" and "%.2f", so that the Mac version shows the same: a number exactly in the middle goes to the even digit.
    private static string Fixed(double v, int digits)
    {
        double parts = digits == 1 ? 4 : 8, scale = digits == 1 ? 10 : 100, x = v * parts;
        if (x == Math.Floor(x) && x % 2 == 1) v = Math.Round(v * scale, MidpointRounding.ToEven) / scale;
        return v.ToString(digits == 1 ? "F1" : "F2", Plain);
    }

    public static string Tokens(long n) => n switch
    {
        < 1000 => n.ToString(Plain),
        // Each step starts where the smaller unit would round up to 1000.
        < 999_950 => Fixed(n / 1e3, 1) + "K",
        < 999_950_000 => Fixed(n / 1e6, 1) + "M",
        _ => Fixed(n / 1e9, 2) + "B"
    };

    public static string Share(double part, double whole)
    {
        if (!(part > 0 && whole > 0)) return "0%";
        var p = part / whole * 100;
        return p < 0.1 ? "<0.1%" : p >= 99.95 && part < whole ? ">99.9%" : p > 99.95 ? "100%" : Fixed(p, 1) + "%";
    }

    public static string Cost(double c)
    {
        if (c is > 0 and < 0.01) return "<$0.01";
        return "$" + (c < 7e27 ? Math.Round((decimal)c, c < 1000 ? 2 : 0, MidpointRounding.ToEven).ToString(c < 1000 ? "N2" : "N0", Plain) : c.ToString("N0", Plain));
    }

    /// The cost of `u`; "+" means that some of its tokens have no known price and are missing from the sum.
    public static string Cost(Usage u)
    {
        if (u.Unpriced > 0 && u.Unpriced >= u.Total) return L("无价格", "No price");
        return Cost(u.Cost) + (u.Unpriced > 0 || u.PartlyPriced ? "+" : "");
    }

    public static string Count(long n) => n.ToString("N0", Plain);

    /// 100% only when nothing is left, 0% only when nothing is used.
    public static string Percent(double used) =>
        used >= 1 ? "100%" : used <= 0 ? "0%" : used < 0.005 ? "<1%" : Math.Min(99, (int)Math.Round(used * 100, MidpointRounding.AwayFromZero)) + "%";

    public static string Axis(double v, bool cost)
    {
        if (v == 0) return "0";
        if (cost) return "$" + (v < 0.1 ? double.Parse(v.ToString("G2", Plain), Plain).ToString("0.######", Plain) : v.ToString("#,0.##", Plain));
        foreach (var (size, unit) in new[] { (1e9, "B"), (1e6, "M"), (1e3, "K") }) if (v >= size) return (v / size).ToString("0.##", Plain) + unit;
        return v.ToString("#,0.##", Plain);
    }

    public static string Window(int m) =>
        m % 1440 == 0 && m > 1440 ? L($"{m / 1440} 天", $"{m / 1440} days") : m == 1440 ? L("1 天", "1 day")
        : m % 60 == 0 ? L($"{m / 60} 小时", m == 60 ? "1 hour" : $"{m / 60} hours") : L($"{m} 分钟", $"{m} min");

    public static string Ago(DateTimeOffset d, DateTimeOffset now)
    {
        var s = Math.Max(0, (now - d).TotalSeconds);
        if (s < 60) return L("刚刚", "just now");
        if (s < 3600) return L($"{(int)(s / 60)} 分钟前", $"{(int)(s / 60)} min ago");
        if (s < 86400) return L($"{(int)(s / 3600)} 小时前", $"{(int)(s / 3600)} h ago");
        var days = (int)(s / 86400);
        return L($"{days} 天前", days == 1 ? "1 day ago" : $"{days} days ago");
    }

    public static string Until(DateTimeOffset d, DateTimeOffset now)
    {
        if (d <= now) return L("已重置", "Already reset");
        var m = (int)((d - now).TotalSeconds / 60);
        if (m < 1) return L("不到 1 分钟后重置", "Resets in under 1 min");
        if (m < 60) return L($"{m} 分钟后重置", $"Resets in {m} min");
        if (m < 1440) return L($"{m / 60} 小时 {m % 60} 分后重置", $"Resets in {m / 60} h {m % 60} min");
        var days = m / 1440;
        return L($"{days} 天 {m % 1440 / 60} 小时后重置", $"Resets in {days} {(days == 1 ? "day" : "days")} {m % 1440 / 60} h");
    }

    /// When a limit starts afresh, by the clock on the wall: "20:00", "明天 06:00" (English: "Fri 06:00", which is shorter), a weekday or a date.
    public static string Reset(DateTimeOffset d, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        if (d <= now) return L("已重置", "Already reset");
        zone ??= TimeZoneInfo.Local;
        // Some tools say 19:59:59 for 20:00.
        var at = Clock.Wall(DateTimeOffset.FromUnixTimeSeconds((long)Math.Round(d.ToUnixTimeMilliseconds() / 60000.0, MidpointRounding.AwayFromZero) * 60), zone);
        string Text(string format) => at.ToString(format, Culture);
        var days = (at.Date - Clock.Wall(now, zone).Date).Days;
        var time = Text(@"HH\:mm");
        var when = days <= 0 ? time : days == 1 && !English ? "明天 " + time : days <= 6 ? Text("ddd") + " " + time : Text(L("M月d日", "MMM d")) + " " + time;
        return L(when + " 重置", "Resets " + when);
    }
}
