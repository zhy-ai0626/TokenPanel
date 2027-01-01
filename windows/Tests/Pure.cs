using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using static TokenPanel.Tests.Program;

namespace TokenPanel.Tests;

/// Reading, reports, texts and the schedule: the same checks with the same expected values as on the Mac.
static class Pure
{
    static DateTime At(string s) => DateTime.ParseExact(s, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    static DateTimeOffset Utc(string s) => new(DateTime.SpecifyKind(At(s), DateTimeKind.Utc));
    static DateTimeOffset Real(string s) => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture);
    static byte[] B(string s) => Encoding.UTF8.GetBytes(s);
    static TimeZoneInfo Zone(string s) => TimeZoneInfo.FindSystemTimeZoneById(s);
    static long Columns(Report r) => r.Buckets.Sum(b => b.Parts.Values.Sum(u => u.Total));
    static bool Throws(Action a) { try { a(); return false; } catch (SpokenException) { return true; } }

    public static void Run()
    {
        English = false;
        Reports(); Limits(); Times(); Languages(); Wakes();
        English = false;
    }

    static readonly Graph graph = new(B(Fixtures.Graph));
    static readonly Snapshot snap = new(graph.Days, Reading.Hours(B(Fixtures.Hours), "claude"), Utc("2026-12-30 00:55"));
    static readonly DateTime now = At("2026-12-30 00:56");
    static readonly DateTimeOffset nowUtc = Utc("2026-12-30 00:56");

    static void Reports()
    {
        Report R(Span s, Tool? t = null) => Report.Make(snap, s, t, now);
        var days = graph.Days;
        Check(days.Count == 5, "five entries");
        Check(days[0].Usage.Total == 113 && days[0].Usage.WithoutCacheRead == 13, "all kinds are counted once");
        Check(Throws(() => new Graph(B("{}"))), "a file without days is an error, not zero usage");
        Check(Throws(() => new Graph(B("""{"contributions":[{"date":"soon","clients":[]}]}"""))) && Throws(() => new Graph(B("nonsense"))), "a bad date is an error");
        Check(R(Span.Week).Tools.Select(t => t.Tool).SequenceEqual([Tool.Claude, Tool.Antigravity, Tool.Other]), "both Antigravity clients are one row; unknown tools are 其他");
        Check(R(Span.Week).Tools[1].Usage.Total == 18, "Antigravity sum");
        Check(graph.ClientsSince("2026-12-29").SequenceEqual(["antigravity-cli", "antigravity-extension", "brand-new-tool", "claude"]), "recent clients by the engine's names");

        Check(R(Span.Today).Total.Total == 9, "today only");
        Check(R(Span.Today).Buckets.Count == 24, "today has 24 hours");
        Check(R(Span.Last24h).Total.Total == 69, $"the rolling day starts at 01:00 yesterday, so 00:00 is out: {R(Span.Last24h).Total.Total}");
        Check(R(Span.Last24h).Buckets.Count == 24 && R(Span.Last24h).Buckets[^1].Start == At("2026-12-30 00:00"), "24 columns, ending with this hour");
        Check(R(Span.Last24h).Models == null && R(Span.Today).Models != null, "no per-model figures for 24 hours without their own count");

        var full = snap with { Last = new(At("2026-12-30 01:00"), [.. new[] { ("opus", Tool.Claude, 60), ("gpt", Tool.Codex, 7), ("haiku", Tool.Claude, 9) }
            .Select(x => new Entry(At("2026-12-29 01:00"), x.Item2, x.Item1, new Usage { Input = x.Item3, Requests = 1, Cost = 1 }))]) };
        Report Rolling(Tool? t, string time) => Report.Make(full, Span.Last24h, t, At(time));
        Check(Rolling(null, "2026-12-30 00:56").Models!.Select(m => m.Name).SequenceEqual(["opus", "haiku", "gpt"]) && Rolling(null, "2026-12-30 00:56").Total.Total == 76, "models of the last 24 hours, and a total that fits them");
        Check(Rolling(Tool.Codex, "2026-12-30 00:56").Models!.Select(m => m.Name).SequenceEqual(["gpt"]) && Rolling(Tool.Codex, "2026-12-30 00:56").Tools.Count == 2, "a filter works there too");
        Check(Rolling(null, "2026-12-30 01:03").Buckets[^1].Start == At("2026-12-30 00:00") && Rolling(null, "2026-12-30 01:03").Models!.Count == 3, "in a new hour the counted hours stay until the next report");
        Check(Rolling(null, "2026-12-30 02:03").Models == null && Rolling(null, "2026-12-30 02:03").Buckets[^1].Start == At("2026-12-30 02:00"), "but not longer");
        Check(Report.Make(full, Span.Today, null, now).Total.Total == 9, "other spans do not use them");

        LastDay.Window? W(string time, string zone) => LastDay.For(Utc(time), Zone(zone));
        Check(W("2026-12-31 08:20", "Asia/Kuala_Lumpur") == new LastDay.Window(At("2026-12-31 17:00"), "Etc/GMT+9", "2026-12-30"), "16:20 in Kuala Lumpur");
        foreach (var name in new[] { "Asia/Shanghai", "UTC", "America/New_York", "Pacific/Kiritimati" })
            for (var h = 0; h < 24; h++)
            {
                DateTimeOffset t = Utc("2026-12-30 00:30").AddHours(h);
                var w = LastDay.For(t, Zone(name))!;
                // That day must begin 24 hours before the end of the current hour. The names count the other way.
                var ahead = w.Zone == "Etc/GMT" ? 0 : -int.Parse(w.Zone["Etc/GMT".Length..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
                var begins = new DateTimeOffset(At(w.Date + " 00:00"), TimeSpan.FromHours(ahead));
                Check(begins == t.AddMinutes(30).AddHours(-24) && w.End == Clock.Wall(t, Zone(name)).AddMinutes(30) && ahead is >= -12 and <= 14, $"{name}, hour {h}: {w}");
            }
        Check(W("2026-12-30 08:20", "Asia/Kolkata") == null, "no zone fits half hours");
        Check(W("2026-03-08 12:20", "America/New_York") == null && W("2026-03-10 12:20", "America/New_York") != null, "nor a day of 23 hours");

        Check(R(Span.Week).Buckets.Count == 7 && R(Span.Week).Buckets[0].Start == At("2026-12-24 00:00"), "seven days include today");
        Check(R(Span.Month).Buckets.Count == 30 && R(Span.Quarter).Buckets.Count == 90, "30 and 90 days");
        Check(R(Span.Quarter).Total.Total == 113 + 18 + 9, "August is outside 90 days");
        Check(R(Span.All).Trend == "每周趋势" && R(Span.All).Total.Total == 1140, "a long history is shown by week");
        foreach (var s in new[] { Span.Week, Span.Month, Span.Quarter, Span.All }) Check(Columns(R(s)) == R(s).Total.Total, $"{s}: columns add up to the total");

        var one = R(Span.Week, Tool.Claude);
        Check(one.Total.Total == 113 && one.Tools.Count == 3, "a filter narrows the figures but keeps the tool list");
        Check(one.Models!.Select(m => m.Name).SequenceEqual(["opus"]), "and the model list");
        Check(R(Span.Week, Tool.ZCode).Total.Total == 0 && R(Span.Week, Tool.ZCode).Buckets.Count == 7, "an unused tool gives an empty chart");
        Check(R(Span.Week).Total is { Unpriced: 11, Cost: 2 }, "tokens without a price are reported");

        Usage Hour(string client, string models) => Reading.Hours(B("""{"entries":[{"hour":"2026-12-29 09:00","input":4,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0,"messageCount":1,"cost":0,"models":MODELS}]}"""
            .Replace("MODELS", models)), client, graph.WithoutPrice)[0].Usage;
        Check(Format.Cost(Hour("antigravity-cli", """["g1"]""")) == "无价格", "an hour of only unpriced models");
        Check(Format.Cost(Hour("antigravity-cli", """["g1","g9"]""")) == "$0.00+", "an hour with some unpriced models");
        Check(Format.Cost(Hour("claude", """["g1"]""")) == "$0.00", "another tool's model of the same name has its own price");
        Check(Format.Cost(new Usage { Input = 1, Cost = 1 } + Hour("antigravity-cli", """["g1","g9"]""")) == "$1.00+", "the mark survives adding up");

        var empty = Report.Make(new([], [], nowUtc), Span.All, null, now);
        Check(empty.Total.Total == 0 && empty.Buckets.Count == 1, "no history");

        // Clock changes. Santiago skips midnight on 6 September 2026; New York repeats 01:00 on 1 November and skips 02:00 on 8 March.
        foreach (var (zone, date, moment) in new[] { ("America/Santiago", "2026-09-06", "2026-09-06T16:00:00Z"), ("America/New_York", "2026-11-01", "2026-11-01T05:30:00Z"),
            ("America/New_York", "2026-11-01", "2026-11-01T06:30:00Z"), ("America/New_York", "2026-03-08", "2026-03-08T07:30:00Z"),
            ("Europe/London", "2026-10-25", "2026-10-25T01:30:00Z"), ("Australia/Lord_Howe", "2026-10-04", "2026-10-03T20:00:00Z") })
        {
            var wall = Clock.Wall(Real(moment), Zone(zone));
            var s = new Snapshot([.. Enumerable.Range(-120, 121).Select(d => new Entry(At(date + " 00:00").AddDays(d), Tool.Codex, "m", new Usage { Input = 1000 + d }))],
                [.. new[] { "00", "01", "02", "03" }.SelectMany(h => Reading.Hours(B($$"""{"entries":[{"hour":"{{date}} {{h}}:00","input":7,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0,"messageCount":1,"cost":0}]}"""), "codex"))], nowUtc);
            foreach (var span in Spans.All.Where(x => x != Span.Today))
            {
                var r = Report.Make(s, span, null, wall);
                Check(Columns(r) == r.Total.Total && r.Total.Total > 0, $"{zone} {moment} {span}: columns add up");
            }
            Check(Report.Make(s, Span.Today, null, wall).Total.Total == 1000, $"{zone}: today is only today");
        }
        var sharp = Report.Make(snap, Span.Last24h, null, At("2026-12-30 00:00"));
        Check(sharp.Buckets.Count == 24 && Columns(sharp) == sharp.Total.Total, "exactly on the hour");

        var shared = new Snapshot([new(At("2026-12-01 00:00"), Tool.Codex, "m", new Usage { Input = 9 }), new(At("2026-12-30 00:00"), Tool.Claude, "m", new Usage { Input = 5 })], [], nowUtc);
        Check(Report.Make(shared, Span.Today, null, now).Models!.Single().Tool == Tool.Codex, "a model keeps the colour of its main tool in every span");

        long[] counts = [0, 999, 1000, 12_345, 999_949, 999_950, 65_482_000, 999_950_000, 1_460_949_355, 12_250, 12_750, 12_350];
        Check(counts.Select(Format.Tokens).SequenceEqual(["0", "999", "1.0K", "12.3K", "999.9K", "1.0M", "65.5M", "1.00B", "1.46B", "12.2K", "12.8K", "12.3K"]), "token text " + string.Join(" ", counts.Select(Format.Tokens)));
        Check(new[] { 0, 0.5, 50, 995, 999.8, 1000 }.Select(x => Format.Share(x, 1000)).SequenceEqual(["0%", "<0.1%", "5.0%", "99.5%", ">99.9%", "100%"]) && Format.Share(0, 0) == "0%", "share text");
        Check(Format.Cost(0) == "$0.00" && Format.Cost(0.004) == "<$0.01" && Format.Cost(838.1) == "$838.10" && Format.Cost(1234567.5) == "$1,234,568", "cost text");
        Check(Format.Cost(new Usage { Input = 5, Cost = 1 }) == "$1.00" && Format.Cost(new Usage { Input = 5, Cost = 1, Unpriced = 2 }) == "$1.00+" && Format.Cost(new Usage { Input = 5, Unpriced = 5 }) == "无价格" && Format.Cost(new Usage()) == "$0.00", "missing prices show");
        Check(Format.Axis(0.05, true) == "$0.05" && Format.Axis(1.5, true) == "$1.5" && Format.Axis(2_500_000, false) == "2.5M" && Format.Axis(200, false) == "200" && Format.Axis(0, true) == "0", "axis text");
    }

    static Quota claude = null!, agy = null!, copilot = null!, zcode = null!;

    static void Limits()
    {
        var a = QuotaReading.CodexRecord(Fixtures.CodexLine);
        Check(a!.Limits.Select(l => l.Used).SequenceEqual([0.72, 0.43]) && a.Limits.Select(l => l.Label).SequenceEqual(["5 小时", "7 天"]) && a.Plan == "Plus", "both windows");
        Check(QuotaReading.CodexRecord(Fixtures.CodexLine.Replace("\"codex\"", "\"other_model\"")) == null, "another allowance is not shown as Codex's");
        Check(QuotaReading.CodexRecord("nonsense") == null, "a broken line is skipped");
        var dir = Directory.CreateTempSubdirectory("tp-test").FullName;
        var older = Fixtures.CodexLine.Replace("16:52", "10:00").Replace("72.0", "5.0");
        File.WriteAllText(Path.Combine(dir, "a.jsonl"), older + "\n" + Fixtures.CodexLine + "\n{\"cut off \"rate_limits\"");
        Directory.CreateDirectory(Path.Combine(dir, "2026", "12"));
        // Codex may have the file open.
        using (var open = new FileStream(Path.Combine(dir, "2026", "12", "b.jsonl"), FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            open.Write(B(older)); open.Flush();
            Check(QuotaReading.LatestCodexRecord(dir)?.Limits[0].Used == 0.72, "the newest record wins, whichever file it is in");
        }
        Directory.Delete(dir, true);
        Check(QuotaReading.LatestCodexRecord(dir) == null, "no Codex on this PC");

        var usage = Fixtures.ClaudeStart + "\n" + Fixtures.ClaudeUsage + "\n";
        claude = QuotaReading.Claude(B(usage.Replace("\n", "\r\n")), nowUtc)!.Value.Quota!;
        Check(claude.Plan == "Pro" && claude.Limits.Select(l => l.Used).SequenceEqual([0.53, 0.65, 0.12]) && claude.Limits[2].Group == "Opus" && claude.Limits.All(l => l.Resets != null), "Claude Code's limits");
        Check(QuotaReading.Claude(B(usage[..(Fixtures.ClaudeStart.Length + 200)]), nowUtc) == null, "half an answer is not an answer yet");
        const string none = """{"response":{"request_id":"usage","response":{"rate_limits_available":false,"rate_limits":null}}}""";
        Check(QuotaReading.Claude(B("""{"response":{"request_id":"start","response":{"account":{"tokenSource":"none"}}}}""" + "\n" + none), nowUtc)?.Problem == Problem.SignedOut, "Claude Code without a sign-in");
        Check(QuotaReading.Claude(B(Fixtures.ClaudeStart + "\n" + none), nowUtc)?.Problem == Problem.NoLimits, "Claude Code with an API key");

        agy = QuotaReading.Antigravity(B(Fixtures.Antigravity), nowUtc)!.Value.Quota!;
        Check(agy.Limits.Select(l => l.Label).SequenceEqual(["5 小时", "7 天", "7 天"]) && agy.Limits.Select(l => l.Group).SequenceEqual(["Gemini", "Gemini", "Claude/GPT"]) && agy.Limits[0].Used == 0.25 && agy.Limits[0].Resets == null, "agy's limits, what is left turned into what is used");
        Check(QuotaReading.Antigravity(B("{"), nowUtc) == null, "half of agy's answer");

        var cx = QuotaReading.Codex(B("""{"id":1,"result":{}}""" + "\n" + Fixtures.CodexLive), nowUtc)?.Quota!;
        Check(cx.Limits.Single() == new Limit(LimitKind.Window, 1, Resets: DateTimeOffset.FromUnixTimeSeconds(1798580341), Length: TimeSpan.FromHours(5)), "Codex's limits");
        Check(QuotaReading.Codex(B("""{"id":2,"error":{"message":"codex account authentication required"}}"""), nowUtc)?.Problem == Problem.SignedOut, "Codex without a sign-in");
        Check(QuotaReading.Codex(B("""{"id":2,"error":{"message":"chatgpt authentication required to read rate limits"}}"""), nowUtc)?.Problem == Problem.NoLimits, "Codex with an API key");

        static string Framed(string s) => $"Content-Length: {Encoding.UTF8.GetByteCount(s)}\r\n\r\n{s}";
        var cp = Framed(Fixtures.CopilotNote) + Framed(Fixtures.CopilotQuota);
        copilot = QuotaReading.Copilot(B(cp), nowUtc)!.Value.Quota!;
        Check(copilot.Limits.Count == 1 && copilot.Limits[0].Left == 110 && Math.Abs(copilot.Limits[0].Used - 0.45) < 1e-9, "Copilot's allowance");
        Check(QuotaReading.Copilot(B(Framed(Fixtures.CopilotUsedUp)), nowUtc)?.Quota?.Limits[0].Used == 1, "a used-up allowance is not 'no limit'");
        Check(QuotaReading.Copilot(B(cp), copilot.Limits[0].Resets!.Value.AddSeconds(-2))?.Quota?.Limits[0].Resets == null, "Copilot's reset 'now' is no reset");
        Check(QuotaReading.Copilot(B(cp[..^5]), nowUtc) == null && QuotaReading.Copilot(B(""), nowUtc) == null, "a cut message waits for the rest");
        Check(new[] { 0, 0.001, 0.5, 0.996, 1 }.Select(Format.Percent).SequenceEqual(["0%", "<1%", "50%", "99%", "100%"]), "percentages");

        zcode = QuotaReading.ZCode(Fixtures.ZCodeLine)!;
        Check(zcode.Plan == "Start Plan" && zcode.Limits.Select(l => l.Left).SequenceEqual([3e6, 1e6]) && zcode.Limits[1].Used == 0.8 && zcode.Seen == DateTimeOffset.FromUnixTimeSeconds(1798469316), "ZCode's last balance");
        Check(QuotaReading.ZCode("[info] billing/balance 请求失败 {}") == null, "a failed request is no balance");
        var wb = QuotaReading.WorkBuddy(200, B(Fixtures.WorkBuddy), nowUtc).Quota;
        Check(wb?.Limits[0].Left == 100 && wb.Limits[0].Used == 0.75, "WorkBuddy's credits, as text or numbers");
        Check(QuotaReading.WorkBuddy(401, B("{}"), nowUtc).Problem == Problem.SignedOut && QuotaReading.WorkBuddy(200, B("<html>"), nowUtc).Problem == Problem.Failed, "WorkBuddy without an answer");
    }

    static Limit Lim(double hours, double left) => new(LimitKind.Window, 0.5, Resets: nowUtc.AddHours(left), Length: TimeSpan.FromHours(hours));

    static void Times()
    {
        Check(Math.Abs((Lim(5, 5 - 23 / 60.0).Passed(nowUtc) ?? 9) - 23 / 300.0) < 1e-9 && Lim(5, 5 - 23 / 60.0).Place(nowUtc) == "23 分钟 / 5 小时", "minutes of a short period");
        Check(Lim(5, 2).Place(nowUtc) == "3 小时 / 5 小时" && Lim(5, 0.375).Place(nowUtc) == "4 小时 37 分 / 5 小时", "hours of a short period");
        Check(Lim(168, 6).Place(nowUtc) == "第 7 天（共 7 天）" && Lim(168, 168).Place(nowUtc) == "第 1 天（共 7 天）" && Lim(168, 0.001).Place(nowUtc) == "第 7 天（共 7 天）", "days of a long period");
        Check(Lim(24, 6).Place(nowUtc) == "18 小时 / 1 天", "a period of one day counts hours");
        Check(Lim(5, 0).Passed(nowUtc) == null && Lim(5, -1).Passed(nowUtc) == null && Lim(5, 5.05).Passed(nowUtc) == 0 && Lim(5, 9).Passed(nowUtc) == null, "no line for a period that has ended or fits no clock");
        Check(new Limit(LimitKind.Credits, 0.1).Passed(nowUtc) == null && new Limit(LimitKind.Window, 0, Length: TimeSpan.FromHours(5)).Place(nowUtc) == null, "nor without a reset time");
        static IEnumerable<double?> Lengths(Quota q) => q.Limits.Select(l => l.Length?.TotalSeconds);
        Check(Lengths(claude).SequenceEqual([18000, 604800, 604800]) && Lengths(agy).SequenceEqual([18000, 604800, 604800]) && Lengths(zcode).SequenceEqual([null, 86399]), "the tools' periods");
        Check(copilot.Limits[0].Length == TimeSpan.FromDays(31) && copilot.Limits[0].Label == "本月请求", "Copilot's month is as long as the month before the reset");
        Check(new Limit(LimitKind.Model, 0, Model: "GLM", Resets: nowUtc.AddHours(1), Length: TimeSpan.FromSeconds(86399)).Place(nowUtc) == "22 小时 59 分 / 1 天", "ZCode's day lacks a second");
        foreach (var (zone, day, next) in new[] { ("Africa/Cairo", "2026-04-24 08:00", "2026-04-25 03:00"), ("America/Santiago", "2026-09-06 14:00", "2026-09-07 09:00") })
            Check(Format.Reset(Utc(next), Utc(day), Zone(zone)) == "明天 06:00 重置", $"tomorrow, where the clocks change at midnight: {zone}: {Format.Reset(Utc(next), Utc(day), Zone(zone))}");
        Check(Reset("2026-12-30 20:00") == "20:00 重置" && Reset("2026-12-31 06:00") == "明天 06:00 重置" && Reset("2027-01-01 06:00") == "周五 06:00 重置", $"reset times of this week {Reset("2027-01-01 06:00")}");
        Check(Reset("2027-01-06 06:00") == "1月6日 06:00 重置" && Reset("2026-12-30 14:00") == "已重置", "later and past resets");
        Check(Reset("2026-12-30 20:00", "Asia/Shanghai") == "明天 04:00 重置", "in this PC's time zone");
        Check(Format.Reset(Utc("2026-12-31 00:00").AddSeconds(-0.5), Utc("2026-12-30 14:56"), TimeZoneInfo.Utc) == "明天 00:00 重置", "23:59:59 is midnight");
        Check(Format.Until(nowUtc.AddSeconds(30), nowUtc) == "不到 1 分钟后重置" && Format.Until(Utc("2026-12-30 00:55"), nowUtc) == "已重置" && Format.Until(Utc("2026-12-30 03:00"), nowUtc) == "2 小时 4 分后重置", "reset text");
    }
    static string Reset(string s, string zone = "UTC") => Format.Reset(Utc(s), Utc("2026-12-30 14:56"), Zone(zone));

    static void Languages()
    {
        Check(Report.Make(snap, Span.Week, null, now).Buckets[^1].Title == "12月30日 周三" && Report.Make(snap, Span.Today, null, now).Buckets[9].Title == "12月30日 09:00", "Chinese dates: " + Report.Make(snap, Span.Week, null, now).Buckets[^1].Title);
        English = true;
        string[] english = [Reset("2026-12-30 20:00"), Reset("2026-12-31 06:00"), Reset("2027-01-01 06:00"), Reset("2027-01-06 06:00"), Lim(5, 0.375).Place(nowUtc)!, Lim(168, 6).Place(nowUtc)!, Format.Until(Utc("2026-12-30 03:00"), nowUtc), Format.Ago(nowUtc.AddSeconds(-90000), nowUtc)];
        Check(english.SequenceEqual(["Resets 20:00", "Resets Thu 06:00", "Resets Fri 06:00", "Resets Jan 6 06:00", "4 h 37 min / 5 h", "Day 7 of 7", "Resets in 2 h 4 min", "1 day ago"]), "English times: " + string.Join(" | ", english));
        var said = Spans.All.SelectMany(s => { var r = Report.Make(snap, s, null, now); return r.Buckets.SelectMany(b => new[] { b.Label, b.Title }).Concat([s.Name(), r.Trend]); })
            .Concat(TokenPanel.Tools.All.Select(t => t.Name()))
            .Concat(new[] { claude, agy, copilot, zcode }.SelectMany(q => q.Limits).Concat([new(LimitKind.Credits, 0), new(LimitKind.MonthlyCredits, 0)]).Select(l => l.Label))
            .Concat(new[] { Problem.SignedOut, Problem.NoRecord, Problem.Failed, Problem.NoLimits }.SelectMany(p => Agents.All.Select(p.Text)))
            .Concat([Format.Cost(new Usage { Input = 5, Unpriced = 5 }), new BadData("x").Message]).ToList();
        Check(said.All(s => !Regex.IsMatch(s, @"\p{IsCJKUnifiedIdeographs}")), "no Chinese left in English: " + string.Join(" | ", said.Where(s => Regex.IsMatch(s, @"\p{IsCJKUnifiedIdeographs}")).Take(5)));
        English = false;
        Check(!Language.System.IsEnglish("zh-CN") && !Language.System.IsEnglish("zh-Hant-TW") && Language.System.IsEnglish("en-US") && Language.System.IsEnglish("fr-FR"), "the system's language decides");
        Check(!Language.Zh.IsEnglish("en-US") && Language.En.IsEnglish("zh-CN"), "a chosen language wins");
    }

    static void Wakes()
    {
        static bool Early(string updated, string tried, string? end, string at) => Schedule.Early(At(updated), At(tried), end == null ? null : At(end), At(at));
        static TimeSpan M(double m) => TimeSpan.FromMinutes(m);
        Check(Early("2026-12-30 10:50", "2026-12-30 10:50", "2026-12-30 11:00", "2026-12-30 11:00") && !Early("2026-12-30 10:50", "2026-12-30 10:50", "2026-12-30 11:00", "2026-12-30 10:59"), "the 24 hours are counted anew when an hour ends");
        Check(!Early("2026-12-30 10:50", "2026-12-30 11:00", "2026-12-30 11:00", "2026-12-30 11:02"), "once, even if that fails");
        Check(!Early("2026-12-30 10:50", "2026-12-30 10:50", null, "2026-12-30 11:02"), "and not while nobody looks at them");
        Check(Early("2026-12-29 23:50", "2026-12-29 23:50", null, "2026-12-30 00:00") && !Early("2026-12-29 23:50", "2026-12-30 00:00", null, "2026-12-30 00:02"), "a new day likewise");
        Check(Schedule.AutoInterval(true, true) == M(15) && Schedule.AutoInterval(true, false) == M(15), "visible: every 15 minutes");
        Check(Schedule.AutoInterval(false, true) == M(30) && Schedule.AutoInterval(false, false) == null, "hidden: every 30 minutes, or never with only the icon");
        Check(Schedule.AutoInterval(true, true, true) == M(30) && Schedule.AutoInterval(false, true, true) == M(60) && Schedule.AutoInterval(false, false, true) == null, "energy saver doubles the interval");
        Check(Schedule.OpenUsage(null, false) == Schedule.Speed.Full && Schedule.OpenUsage(M(2), false) == Schedule.Speed.Skip && Schedule.OpenUsage(M(2.1), false) == Schedule.Speed.Quiet
            && Schedule.OpenUsage(M(15), false) == Schedule.Speed.Quiet && Schedule.OpenUsage(M(15.1), false) == Schedule.Speed.Full, "opening the panel: the older, the faster");
        Check(Schedule.OpenUsage(TimeSpan.FromSeconds(10), true) == Schedule.Speed.Skip && Schedule.OpenUsage(TimeSpan.FromSeconds(11), true) == Schedule.Speed.Quiet, "after an error: wait ten seconds, then quiet");
        Check(Schedule.OpenQuota(null) == Schedule.Speed.Full && Schedule.OpenQuota(M(5)) == Schedule.Speed.Skip && Schedule.OpenQuota(M(5.1)) == Schedule.Speed.Quiet && Schedule.OpenQuota(M(16)) == Schedule.Speed.Full, "limits when opening");

        void Midnight(string from, string zone, string to) => Check(Schedule.NextMidnight(Real(from), Zone(zone)) == Real(to), $"midnight after {from} in {zone}: {Schedule.NextMidnight(Real(from), Zone(zone)).UtcDateTime:u}");
        Midnight("2026-12-30T04:00:00Z", "Asia/Shanghai", "2026-12-30T16:00:00Z");
        Midnight("2026-12-30T15:59:59Z", "Asia/Shanghai", "2026-12-30T16:00:00Z");
        Midnight("2026-12-30T16:00:00Z", "Asia/Shanghai", "2026-12-31T16:00:00Z");
        Midnight("2026-03-07T17:00:00Z", "America/New_York", "2026-03-08T05:00:00Z");
        Midnight("2026-03-08T16:00:00Z", "America/New_York", "2026-03-09T04:00:00Z");
        Midnight("2026-11-01T17:00:00Z", "America/New_York", "2026-11-02T05:00:00Z");
        Midnight("2026-09-05T16:00:00Z", "America/Santiago", "2026-09-06T04:00:00Z");

        DateTimeOffset? Wake(bool visible, bool figure, bool low, string last, string at) => Schedule.NextWake(visible, figure, low, Real(last), Real(at), Zone("Asia/Shanghai"));
        Check(Wake(true, false, false, "2026-12-30T11:45:00Z", "2026-12-30T12:00:00Z") == Real("2026-12-30T12:01:00Z"), "visible: wake in a minute");
        Check(Wake(false, false, false, "2026-12-30T11:45:00Z", "2026-12-30T12:00:00Z") == null, "hidden with only the icon: no wake");
        Check(Wake(false, true, false, "2026-12-30T11:45:00Z", "2026-12-30T12:00:00Z") == Real("2026-12-30T12:15:00Z"), "hidden: wake at the report time");
        Check(Wake(false, true, false, "2026-12-30T11:00:00Z", "2026-12-30T12:00:00Z") == Real("2026-12-30T12:00:01Z"), "a missed report: as soon as possible");
        Check(Wake(false, true, false, "2026-12-30T15:40:00Z", "2026-12-30T15:50:00Z") == Real("2026-12-30T16:00:00Z"), "hidden: midnight comes first");
        Check(Wake(false, true, true, "2026-12-30T12:00:00Z", "2026-12-30T12:30:00Z") == Real("2026-12-30T13:00:00Z"), "energy saver doubles the wait");
    }
}
