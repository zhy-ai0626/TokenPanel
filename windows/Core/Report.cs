using System.Globalization;
using System.Text.Json;

namespace TokenPanel;

/// Token counts of one group of requests. `Total` counts every kind, cache included.
public record struct Usage
{
    public long Input, Output, CacheRead, CacheWrite, Reasoning, Requests;
    public double Cost;
    /// Tokens whose model has no known price, so `Cost` leaves them out.
    public long Unpriced;
    /// Some tokens have no known price, but how many is not known (hourly figures only).
    public bool PartlyPriced;

    public readonly long Total => Input + Output + CacheRead + CacheWrite + Reasoning;
    public readonly long WithoutCacheRead => Total - CacheRead;

    public static Usage operator +(Usage a, Usage b) => new()
    {
        Input = a.Input + b.Input, Output = a.Output + b.Output, CacheRead = a.CacheRead + b.CacheRead,
        CacheWrite = a.CacheWrite + b.CacheWrite, Reasoning = a.Reasoning + b.Reasoning, Requests = a.Requests + b.Requests,
        Cost = a.Cost + b.Cost, Unpriced = a.Unpriced + b.Unpriced, PartlyPriced = a.PartlyPriced || b.PartlyPriced
    };
    public static Usage Sum(IEnumerable<Usage> all) => all.Aggregate(new Usage(), (a, b) => a + b);
}

/// The tools in a fixed order. The order also fixes each tool's colour, so a filter never repaints one.
public enum Tool { Codex, Claude, Antigravity, OpenCode, CodeBuddy, Copilot, ZCode, WorkBuddy, Dsh, Other }

public static class Tools
{
    public static readonly Tool[] All = Enum.GetValues<Tool>();

    /// The engine's name for it, which also settles the order of equals.
    public static string Key(this Tool t) => t.ToString().ToLowerInvariant();

    public static Tool From(string client) => client is "antigravity" or "antigravity-cli" or "antigravity-extension"
        ? Tool.Antigravity : All.Cast<Tool?>().FirstOrDefault(t => t!.Value.Key() == client) ?? Tool.Other;

    public static string Name(this Tool t) => t switch
    {
        Tool.Codex => "Codex",
        Tool.Claude => "Claude Code",
        Tool.Antigravity => "Antigravity",
        Tool.OpenCode => "OpenCode",
        Tool.CodeBuddy => L("WorkBuddy 命令行", "WorkBuddy CLI"),
        Tool.Copilot => "Copilot",
        Tool.ZCode => "ZCode",
        Tool.WorkBuddy => L("WorkBuddy 桌面版", "WorkBuddy app"),
        Tool.Dsh => "DeepSeek Harness",
        _ => L("其他", "Other")
    };
}

/// Days and hours are kept as wall-clock times without a zone: "2026-12-30 09:00" is that DateTime. So every day has
/// 24 columns, and an hour that a clock change repeats is one column.
public static class Clock
{
    public static DateTime Wall(DateTimeOffset d, TimeZoneInfo zone) => DateTime.SpecifyKind(d.UtcDateTime + zone.GetUtcOffset(d), DateTimeKind.Unspecified);
    public static DateTime Hour(DateTime d) => d.Date.AddHours(d.Hour);
    public static DateTime Monday(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    public static DateTime Parse(string s, string format) =>
        DateTime.TryParseExact(s, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : throw new BadData(s);
}

/// One tool's (and, for whole days, one model's) usage in one hour or day.
public sealed record Entry(DateTime Start, Tool Tool, string? Model, Usage Usage);

/// The 24 hours up to the end of the current one, by model. The engine's hourly report names the models of an hour but
/// not what each used, so its daily report is asked in a time zone where a day begins just when these hours do.
public sealed record LastDay(DateTime End, IReadOnlyList<Entry> Entries)
{
    /// The other time zone, and the date these hours have there.
    public sealed record Window(DateTime End, string Zone, string Date);

    /// null where no zone fits: the hours do not begin on the hour elsewhere (India), or the clocks change within them.
    public static Window? For(DateTimeOffset now, TimeZoneInfo zone)
    {
        var end = Clock.Hour(Clock.Wall(now, zone)).AddHours(1);
        var offset = zone.GetUtcOffset(now);
        var last = new DateTimeOffset(DateTime.SpecifyKind(end - offset, DateTimeKind.Utc));
        var first = last.AddHours(-24);
        if (zone.GetUtcOffset(first) != offset || zone.GetUtcOffset(last.AddSeconds(-1)) != offset || first.Minute != 0 || first.Second != 0) return null;
        var ahead = first.Hour <= 12 ? -first.Hour : 24 - first.Hour;   // Hours ahead of UTC; the names of these zones count the other way.
        var name = ahead == 0 ? "Etc/GMT" : ahead < 0 ? $"Etc/GMT+{-ahead}" : $"Etc/GMT-{ahead}";
        return new(end, name, first.UtcDateTime.AddHours(ahead).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }
}

public sealed record Snapshot(IReadOnlyList<Entry> Days, IReadOnlyList<Entry> Hours, DateTimeOffset Updated, LastDay? Last = null);

public enum Span { Today, Last24h, Week, Month, Quarter, All }

public static class Spans
{
    public static readonly Span[] All = Enum.GetValues<Span>();
    public static string Name(this Span s) => s switch
    {
        Span.Today => L("今天", "Today"),
        Span.Last24h => L("24 小时", "24 hours"),
        Span.Week => L("7 天", "7 days"),
        Span.Month => L("30 天", "30 days"),
        Span.Quarter => L("90 天", "90 days"),
        _ => L("全部", "All")
    };
    public static int Days(this Span s) => s switch { Span.Week => 7, Span.Month => 30, Span.Quarter => 90, _ => 0 };
    public static bool Hourly(this Span s) => s is Span.Today or Span.Last24h;
}

public enum Step { Hour, Day, Week }

public sealed record Bucket(DateTime Start, string Label, string Title)
{
    public Dictionary<Tool, Usage> Parts { get; } = [];
}

public sealed class Report
{
    public Usage Total;
    public List<Bucket> Buckets { get; } = [];
    public List<(Tool Tool, Usage Usage)> Tools { get; private set; } = [];
    /// null when the span has no per-model figures: the last 24 hours without `Snapshot.Last`.
    /// `Tool` is the one that used the model most over the whole history, so a model keeps its colour.
    public List<(string Name, Usage Usage, Tool Tool)>? Models { get; private set; }
    public Step Step { get; private set; }

    public string Trend => Step switch
    {
        Step.Hour => L("每小时趋势", "Usage per hour"),
        Step.Day => L("每天趋势", "Usage per day"),
        _ => L("每周趋势", "Usage per week")
    };

    /// `now` is a wall-clock time, from `Clock.Wall`.
    public static Report Make(Snapshot snap, Span span, Tool? only, DateTime now)
    {
        var report = new Report();
        DateTime today = now.Date, tomorrow = today.AddDays(1), thisHour = Clock.Hour(now);
        // When a new hour begins, the 24 hours stay as they were counted until the next report, which follows at once.
        var last = span == Span.Last24h && snap.Last is { } l && (thisHour.AddHours(1) - l.End).TotalSeconds is >= 0 and <= 3600 ? l : null;
        if (last != null) thisHour = last.End.AddHours(-1);

        var from = span switch
        {
            Span.Today => today,
            Span.Last24h => thisHour.AddHours(-23),
            Span.All => snap.Days.Count > 0 ? snap.Days.Min(e => e.Start) : today,
            _ => today.AddDays(1 - span.Days())
        };
        var end = span == Span.Last24h ? thisHour.AddHours(1) : tomorrow;
        bool InSpan(Entry e) => e.Start >= from && e.Start < end;

        // Totals: whole days come from the daily report, the rolling 24 hours from their own or else the hourly one.
        var counted = last?.Entries ?? (span == Span.Last24h ? snap.Hours : snap.Days).Where(InSpan);
        Dictionary<Tool, Usage> byTool = [];
        Dictionary<string, Usage> byModel = new(StringComparer.Ordinal);
        foreach (var e in counted)
        {
            byTool[e.Tool] = byTool.GetValueOrDefault(e.Tool) + e.Usage;
            if (only != null && e.Tool != only) continue;
            report.Total += e.Usage;
            if (e.Model is { } m) byModel[m] = byModel.GetValueOrDefault(m) + e.Usage;
        }
        report.Tools = [.. byTool.Where(p => p.Value.Total > 0).OrderByDescending(p => p.Value.Total).ThenBy(p => p.Key.Key(), StringComparer.Ordinal).Select(p => (p.Key, p.Value))];
        if (span != Span.Last24h || last != null)
        {
            var main = snap.Days.Where(e => e.Model != null).GroupBy(e => e.Model!, StringComparer.Ordinal).ToDictionary(g => g.Key,
                g => g.GroupBy(e => e.Tool).OrderByDescending(t => t.Sum(e => e.Usage.Total)).ThenBy(t => t.Key.Key(), StringComparer.Ordinal).First().Key, StringComparer.Ordinal);
            report.Models = [.. byModel.Where(p => p.Value.Total > 0).OrderByDescending(p => p.Value.Total).ThenBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => (p.Key, p.Value, main.GetValueOrDefault(p.Key, Tool.Other)))];
        }

        // Trend columns. Empty hours and days stay in, so gaps are visible.
        var step = report.Step = span.Hourly() ? Step.Hour : (tomorrow - from).TotalDays <= 92 ? Step.Day : Step.Week;
        static string Text(DateTime d, string format) => d.ToString(format, Culture);
        DateTime Key(DateTime d) => step == Step.Week ? Clock.Monday(d) : d;
        Dictionary<DateTime, Bucket> index = [];
        for (var at = Key(from); at < end; at = step switch { Step.Hour => at.AddHours(1), Step.Day => at.AddDays(1), _ => at.AddDays(7) })
        {
            var title = step switch
            {
                Step.Hour => Text(at, L(@"M月d日 HH\:00", @"MMM d, HH\:00")),
                Step.Day => Text(at, L("M月d日 ddd", "ddd, MMM d")),
                _ => L(Text(at, "M月d日") + " 起的一周", "Week of " + Text(at, "MMM d"))
            };
            var b = new Bucket(at, Text(at, step == Step.Hour ? @"HH\:00" : @"M\/d"), title);
            report.Buckets.Add(b);
            index[at] = b;
        }
        foreach (var e in (span.Hourly() ? snap.Hours : snap.Days).Where(e => InSpan(e) && (only == null || e.Tool == only)))
            if (index.TryGetValue(Key(e.Start), out var b)) b.Parts[e.Tool] = b.Parts.GetValueOrDefault(e.Tool) + e.Usage;
        return report;
    }
}

// Reading the engine's JSON

public sealed class BadData(string what) : SpokenException(new($"统计结果里有看不懂的内容：{what}", $"The report holds something unreadable: {what}"));

/// The engine's daily report, read once.
public sealed class Graph
{
    private readonly List<(string Date, string Client, string Model, bool Unpriced)> names = [];
    public List<Entry> Days { get; } = [];

    public Graph(ReadOnlyMemory<byte> json) => Reading.Guard(json, root =>
    {
        foreach (var day in root.GetProperty("contributions").EnumerateArray())
        {
            var date = day.GetProperty("date").GetString()!;
            var start = Clock.Parse(date, "yyyy-MM-dd");
            foreach (var c in day.GetProperty("clients").EnumerateArray())
            {
                string client = c.GetProperty("client").GetString()!, model = c.GetProperty("modelId").GetString()!;
                var unpriced = c.TryGetProperty("costProvenance", out var p) && p.ValueKind == JsonValueKind.Object && p.GetProperty("kind").GetString() == "unknown";
                var u = Reading.Counts(c.GetProperty("tokens")) with { Requests = c.GetProperty("messages").GetInt64(), Cost = c.GetProperty("cost").GetDouble() };
                if (unpriced) u.Unpriced = u.Total;
                Days.Add(new(start, Tools.From(client), model, u));
                names.Add((date, client, model, unpriced));
            }
        }
    });

    /// Clients with usage on or after that date, by the engine's own names.
    public IEnumerable<string> ClientsSince(string date) => names.Where(n => string.CompareOrdinal(n.Date, date) >= 0).Select(n => n.Client).Distinct().Order(StringComparer.Ordinal);

    /// Models that had no known price, as "date|client|model". The hourly report does not say so itself.
    public HashSet<string> WithoutPrice => [.. names.Where(n => n.Unpriced).Select(n => $"{n.Date}|{n.Client}|{n.Model}")];
}

public static class Reading
{
    internal static void Guard(ReadOnlyMemory<byte> json, Action<JsonElement> read)
    {
        try { using var d = JsonDocument.Parse(json); read(d.RootElement); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { throw new BadData(e.Message); }
    }

    internal static Usage Counts(JsonElement t) => new()
    {
        Input = t.GetProperty("input").GetInt64(), Output = t.GetProperty("output").GetInt64(), CacheRead = t.GetProperty("cacheRead").GetInt64(),
        CacheWrite = t.GetProperty("cacheWrite").GetInt64(), Reasoning = t.GetProperty("reasoning").GetInt64()
    };

    public static List<Entry> Hours(ReadOnlyMemory<byte> json, string client, IReadOnlySet<string>? withoutPrice = null)
    {
        List<Entry> all = [];
        Guard(json, root =>
        {
            foreach (var r in root.GetProperty("entries").EnumerateArray())
            {
                var hour = r.GetProperty("hour").GetString()!;
                var start = Clock.Parse(hour, "yyyy-MM-dd HH:mm");
                var u = Counts(r) with { Requests = r.GetProperty("messageCount").GetInt64(), Cost = r.GetProperty("cost").GetDouble() };
                var models = r.TryGetProperty("models", out var m) && m.ValueKind == JsonValueKind.Array ? m.EnumerateArray().Select(x => x.GetString()).ToList() : [];
                var missing = models.Count(x => withoutPrice?.Contains($"{hour[..10]}|{client}|{x}") == true);
                if (missing > 0) { if (missing == models.Count) u.Unpriced = u.Total; else u.PartlyPriced = true; }
                all.Add(new(start, Tools.From(client), null, u));
            }
        });
        return all;
    }
}
