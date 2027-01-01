namespace TokenPanel;

/// When to report and when to wake. Pure functions: no clock, no UI.
public static class Schedule
{
    public enum Speed { Skip, Quiet, Full }

    private static readonly TimeSpan VisibleReport = TimeSpan.FromMinutes(15), HiddenReport = TimeSpan.FromMinutes(30), VisibleWake = TimeSpan.FromMinutes(1),
        FreshUsage = TimeSpan.FromMinutes(2), FreshError = TimeSpan.FromSeconds(10), FreshQuota = TimeSpan.FromMinutes(5), MinWake = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan QuietAge = TimeSpan.FromMinutes(15);
    /// After a failed count of the last 24 hours.
    public static readonly TimeSpan DayRetry = VisibleReport;

    /// Time between automatic reports; null when hidden and no figure stands beside the icon.
    public static TimeSpan? AutoInterval(bool visible, bool figure, bool lowPower = false)
    {
        if (!visible && !figure) return null;
        var every = visible ? VisibleReport : HiddenReport;
        return lowPower ? every * 2 : every;
    }

    /// Whether a report is due before its interval is over: the day has changed since the last one, or, while someone looks
    /// at the 24 hours, their last hour has ended. One attempt only; if it fails, the interval applies again. All times are wall-clock.
    public static bool Early(DateTime updated, DateTime tried, DateTime? hoursEnd, DateTime now) =>
        (updated < now.Date && tried < now.Date) || (hoursEnd is { } end && end <= now && tried < end);

    /// Whether opening the panel reports usage, and how.
    public static Speed OpenUsage(TimeSpan? age, bool failed) =>
        age is not { } a ? Speed.Full : a <= (failed ? FreshError : FreshUsage) ? Speed.Skip : a <= QuietAge ? Speed.Quiet : Speed.Full;

    /// Whether opening the panel asks for limits, and how.
    public static Speed OpenQuota(TimeSpan? age) => age is not { } a ? Speed.Full : a <= FreshQuota ? Speed.Skip : a <= QuietAge ? Speed.Quiet : Speed.Full;

    /// Start of the next day in the usage time zone.
    public static DateTimeOffset NextMidnight(DateTimeOffset now, TimeZoneInfo zone)
    {
        var at = Clock.Wall(now, zone).Date.AddDays(1);
        while (zone.IsInvalidTime(at)) at = at.AddMinutes(1);   // Some zones change their clocks at midnight.
        return new(at, zone.IsAmbiguousTime(at) ? zone.GetAmbiguousTimeOffsets(at).Max() : zone.GetUtcOffset(at));
    }

    /// When the single timer should fire next; null when hidden with only the icon.
    public static DateTimeOffset? NextWake(bool visible, bool figure, bool lowPower, DateTimeOffset lastAttempt, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (visible) return now + VisibleWake;
        if (AutoInterval(false, figure, lowPower) is not { } every) return null;
        DateTimeOffset due = lastAttempt + every, midnight = NextMidnight(now, zone), soonest = now + MinWake;
        var next = due < midnight ? due : midnight;
        return next > soonest ? next : soonest;
    }
}
