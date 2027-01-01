using System.Globalization;
using System.Text;
using System.Text.Json;

namespace TokenPanel;

// What each tool's plan still allows. Wherever a tool can be asked, its own program does the asking with its own
// sign-in: this app never reads a token, a cookie or the stored credentials of another program.

public enum Agent { Claude, Codex, Antigravity, Copilot, ZCode, WorkBuddy }

public static class Agents
{
    public static readonly Agent[] All = Enum.GetValues<Agent>();
    public static string Name(this Agent a) => a == Agent.Claude ? "Claude Code" : a.ToString();
    /// Its command line program answers for it. The others leave a record or have a website.
    public static bool AsksProgram(this Agent a) => a is not (Agent.ZCode or Agent.WorkBuddy);
    public static string? SignIn(this Agent a) => a switch
    {
        Agent.Claude => "claude auth login",
        Agent.Codex => "codex login",
        Agent.Antigravity => "agy login",
        Agent.Copilot => "copilot login",
        _ => null
    };
}

public enum LimitKind { Window, Credits, MonthlyCredits, MonthlyRequests, Model }

/// `Used` is a share, 0 to 1. `Left` is the amount left, for tools that count credits or tokens. `Length` is the time
/// from one reset to the next, where it is known. `Group` names the models that share this limit, where a tool has several sets.
public sealed record Limit(LimitKind Kind, double Used, string? Group = null, string? Model = null, double? Left = null, DateTimeOffset? Resets = null, TimeSpan? Length = null)
{
    public string Label => Kind switch
    {
        LimitKind.Window => Format.Window((int)Math.Round((Length ?? default).TotalMinutes)),
        LimitKind.Credits => L("积分", "Credits"),
        LimitKind.MonthlyCredits => L("本月积分", "Credits this month"),
        LimitKind.MonthlyRequests => L("本月请求", "Requests this month"),
        _ => Model ?? ""
    };

    /// Share of the period that is over, 0 to 1. null when the period is unknown, has ended or has not begun.
    public double? Passed(DateTimeOffset now)
    {
        if (Resets is not { } end || Length is not { } length || length <= TimeSpan.Zero || end <= now) return null;
        var left = (end - now) / length;
        return left > 1.02 ? null : Math.Max(0, 1 - left);   // A little over: two clocks never agree exactly.
    }

    /// Where in its period this limit is: "23 分钟 / 5 小时", or "第 7 天（共 7 天）" for long ones.
    public string? Place(DateTimeOffset now)
    {
        if (Passed(now) is not { } part || Length is not { } length) return null;
        var days = (int)Math.Round(length.TotalDays, MidpointRounding.AwayFromZero);
        if (days > 1)
        {
            var day = Math.Min(days, (int)(part * length.TotalDays) + 1);
            return L($"第 {day} 天（共 {days} 天）", $"Day {day} of {days}");
        }
        var m = (int)(part * length.TotalMinutes + 1e-9);
        var gone = m < 60 ? L($"{m} 分钟", $"{m} min") : m % 60 == 0 ? L($"{m / 60} 小时", $"{m / 60} h") : L($"{m / 60} 小时 {m % 60} 分", $"{m / 60} h {m % 60} min");
        var whole = (int)Math.Round(length.TotalMinutes, MidpointRounding.AwayFromZero);   // ZCode's day ends at 23:59:59.
        return gone + " / " + (English && whole % 60 == 0 && whole < 1440 ? $"{whole / 60} h" : Format.Window(whole));
    }
}

public sealed record Quota(IReadOnlyList<Limit> Limits, string? Plan, DateTimeOffset Seen);

public enum ProblemKind { SignedOut, NoRecord, Failed, NoLimits, Said }

public sealed record Problem(ProblemKind Kind, Words? Words = null)
{
    public static readonly Problem SignedOut = new(ProblemKind.SignedOut), NoRecord = new(ProblemKind.NoRecord), Failed = new(ProblemKind.Failed), NoLimits = new(ProblemKind.NoLimits);
    public static Problem Said(Words w) => new(ProblemKind.Said, w);

    public string Text(Agent a) => Kind switch
    {
        ProblemKind.SignedOut => a == Agent.WorkBuddy ? L("登录后显示剩余积分", "Sign in to see the credits left") : L("命令行版没有登录", "Command line not signed in"),
        ProblemKind.NoRecord => L("在 ZCode 里打开一次用量，才有数字", "Open the usage page in ZCode once to get figures"),
        ProblemKind.Failed => L("这次没有读到", "Could not be read this time"),
        ProblemKind.NoLimits => L("当前登录方式没有额度限制", "This kind of sign-in has no limits"),
        _ => Words!.Text
    };
}

/// Either figures or the reason why there are none.
public readonly record struct Answer(Quota? Quota, Problem? Problem)
{
    public static implicit operator Answer(Quota q) => new(q, null);
    public static implicit operator Answer(Problem p) => new(null, p);
}

/// Reads what the tools say. Each reader returns null until its answer has arrived in full.
public static class QuotaReading
{
    private static JsonElement? Get(this JsonElement? e, string key) =>
        e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(key, out var v) && v.ValueKind != JsonValueKind.Null ? v : null;
    private static JsonElement? Object(this JsonElement? e, string key) => e.Get(key) is { ValueKind: JsonValueKind.Object } v ? v : null;
    private static string? Text(this JsonElement? e, string key) => e.Get(key) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
    private static bool? Flag(this JsonElement? e, string key) => e.Get(key)?.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };
    private static IEnumerable<JsonElement?> List(this JsonElement? e, string key) => e.Get(key) is { ValueKind: JsonValueKind.Array } v ? v.EnumerateArray().Select(x => (JsonElement?)x) : [];

    private static double? Number(this JsonElement? e, string key) => e.Get(key) switch
    {
        { ValueKind: JsonValueKind.Number } n when n.TryGetDouble(out var d) && double.IsFinite(d) => d,
        { ValueKind: JsonValueKind.String } s when double.TryParse(s.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) => d,
        _ => null
    };

    private static DateTimeOffset? Date(this JsonElement? e, string key)
    {
        if (e.Get(key) is not { } v) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.TryGetDouble(out var s) && s is > 0 and < 2e11 ? DateTimeOffset.UnixEpoch.AddSeconds(s) : null;
        return v.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) && d > DateTimeOffset.UnixEpoch ? d : null;
    }

    public static JsonElement? Parse(ReadOnlySpan<byte> bytes)
    {
        try
        {
            var e = JsonSerializer.Deserialize<JsonElement>(bytes);
            return e.ValueKind == JsonValueKind.Object ? e : null;
        }
        catch (JsonException) { return null; }
    }

    private static IEnumerable<JsonElement?> Lines(ReadOnlyMemory<byte> all)
    {
        while (!all.IsEmpty)
        {
            var n = all.Span.IndexOf((byte)'\n');
            var line = n < 0 ? all : all[..n];
            all = n < 0 ? default : all[(n + 1)..];
            if (Parse(line.Span) is { } j) yield return j;
        }
    }

    private static double Share(double v) => Math.Clamp(v, 0, 1);
    private static readonly TimeSpan FiveHours = TimeSpan.FromHours(5), SevenDays = TimeSpan.FromDays(7);
    private static string? Capital(string? s) => string.IsNullOrEmpty(s) ? null : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.ToLowerInvariant());

    /// Claude Code's reply to `get_usage`.
    public static Answer? Claude(ReadOnlyMemory<byte> said, DateTimeOffset now)
    {
        string? plan = null;
        var signedOut = false;
        foreach (var line in Lines(said))
        {
            var r = line.Object("response");
            var body = r.Object("response");
            if (r.Text("request_id") == "start" && body.Object("account") is { } account)
            {
                JsonElement? a = account;
                plan = a.Text("subscriptionType")?.Replace("Claude ", "");
                signedOut = a.Text("tokenSource") == "none" && a.Get("apiKeySource") == null;
            }
            if (r.Text("request_id") != "usage") continue;
            if (body == null) return Problem.Failed;
            if (body.Flag("rate_limits_available") == false) return signedOut ? Problem.SignedOut : Problem.NoLimits;
            if (body.Object("rate_limits") is not { } found) return Problem.Failed;
            JsonElement? all = found;
            List<Limit> limits = [];
            foreach (var (key, length) in new[] { ("five_hour", FiveHours), ("seven_day", SevenDays) })
                if (all.Object(key) is { } w && ((JsonElement?)w).Number("utilization") is { } used)
                    limits.Add(new(LimitKind.Window, Share(used / 100), Resets: ((JsonElement?)w).Date("resets_at"), Length: length));
            // Weekly limits of single models.
            foreach (var l in all.List("limits"))
                if (l.Text("group") == "weekly" && l.Object("scope").Object("model").Text("display_name") is { } name && l.Number("percent") is { } used)
                    limits.Add(new(LimitKind.Window, Share(used / 100), Group: name, Resets: l.Date("resets_at"), Length: SevenDays));
            return limits.Count == 0 ? Problem.Failed : new Quota(limits, plan, now);
        }
        return null;
    }

    /// `agy usage --json`.
    public static Answer? Antigravity(ReadOnlyMemory<byte> said, DateTimeOffset now)
    {
        if (Parse(said.Span) is not { } whole) return null;
        JsonElement? j = whole, data = j.Object("command").Object("data") ?? j;
        if (data.Get("groups")?.ValueKind != JsonValueKind.Array) return Problem.Failed;
        List<Limit> limits = [];
        foreach (var g in data.List("groups"))
        {
            var name = (g.Text("name") ?? "").Replace(" models", "", StringComparison.OrdinalIgnoreCase).Replace(" and ", "/");
            List<Limit> windows = [];
            foreach (var b in g.List("buckets"))
            {
                if (b.Number("remaining_fraction") is not { } left || b.Flag("disabled") == true) continue;
                var w = b.Text("window") ?? "";
                TimeSpan? length = w switch { "5h" => FiveHours, "weekly" => SevenDays, _ => null };
                windows.Add(new(length == null ? LimitKind.Model : LimitKind.Window, Share(1 - left), name, length == null ? w : null, Resets: b.Date("reset_time"), Length: length));
            }
            limits.AddRange(windows.OrderBy(w => w.Length == FiveHours ? 0 : 1));
        }
        return limits.Count == 0 ? Problem.Failed : new Quota(limits, null, now);
    }

    /// Codex's `account/rateLimits/read`, one JSON message per line.
    public static Answer? Codex(ReadOnlyMemory<byte> said, DateTimeOffset now)
    {
        foreach (var j in Lines(said))
        {
            if (j.Number("id") != 2) continue;
            if (j.Object("result").Object("rateLimits") is not { } found)
            {
                var why = (j.Object("error").Text("message") ?? "").ToLowerInvariant();
                if (why.Contains("chatgpt auth")) return Problem.NoLimits;   // Signed in with an API key.
                return why.Contains("auth") || why.Contains("log in") || why.Contains("login") ? Problem.SignedOut : Problem.Failed;
            }
            JsonElement? r = found;
            List<Limit> limits = [];
            foreach (var key in new[] { "primary", "secondary" })
            {
                var w = r.Object(key);
                if (w.Number("usedPercent") is { } used && w.Number("windowDurationMins") is { } m)
                    limits.Add(new(LimitKind.Window, Share(used / 100), Resets: w.Date("resetsAt"), Length: TimeSpan.FromMinutes(m)));
            }
            return limits.Count == 0 ? Problem.NoLimits : new Quota(limits, Capital(r.Text("planType")), now);
        }
        return null;
    }

    /// Copilot's `account.getQuota`, one message behind a Content-Length header.
    public static Answer? Copilot(ReadOnlyMemory<byte> said, DateTimeOffset now)
    {
        while (said.Span.IndexOf("\r\n\r\n"u8) is var head and >= 0)
        {
            var field = Encoding.UTF8.GetString(said.Span[..head]).ToLowerInvariant().Split("\r\n").FirstOrDefault(f => f.StartsWith("content-length:"));
            if (field == null || !int.TryParse(field[15..].Trim(), out var n) || n < 0 || said.Length - head - 4 < n) return null;
            var j = Parse(said.Span.Slice(head + 4, n));
            said = said[(head + 4 + n)..];
            if (j.Number("id") != 1) continue;
            if (j.Object("result").Object("quotaSnapshots") is not { } found)
            {
                var why = (j.Object("error").Text("message") ?? "").ToLowerInvariant();
                return why.Contains("auth") || why.Contains("log") ? Problem.SignedOut : Problem.Failed;
            }
            JsonElement? all = found;
            // Completions are the editor's typing help, which has a separate allowance.
            foreach (var key in new[] { "premium_interactions", "chat" })
            {
                // `hasQuota` is false once everything is used, so it says nothing about whether there is a limit.
                var q = all.Object(key);
                if (q.Flag("isUnlimitedEntitlement") == true || q.Number("entitlementRequests") is not (> 0 and var total) || q.Number("usedRequests") is not { } used) continue;
                var part = q.Number("remainingPercentage") is { } rest ? 1 - rest / 100 : used / total;
                var resets = q.Date("resetDate");
                if (resets is { } r && Math.Abs((r - now).TotalMinutes) < 10) resets = null;   // Some versions give the time of the question.
                return new Quota([new(q.Flag("tokenBasedBilling") == true ? LimitKind.MonthlyCredits : LimitKind.MonthlyRequests, Share(part), Left: Math.Max(0, total - used),
                    Resets: resets, Length: resets is { } d ? d - d.ToUniversalTime().AddMonths(-1) : null)], null, now);
            }
            return Problem.NoLimits;
        }
        return null;
    }

    /// The last balance ZCode wrote to its log.
    public static Quota? ZCode(string line)
    {
        var brace = line.IndexOf('{');
        if (brace < 0 || !line.Contains("billing/balance")) return null;
        var data = Parse(Encoding.UTF8.GetBytes(line[brace..])).Object("payload").Object("data");
        if (data.Date("server_time") is not { } seen) return null;
        List<Limit> limits = [];
        Dictionary<string, (double Sum, double Left)> totals = [];
        foreach (var b in data.List("balances"))
        {
            if (b.Text("show_name") is not { } name || b.Number("total_units") is not (> 0 and var total) || b.Number("remaining_units") is not { } left) continue;
            var had = totals.GetValueOrDefault(name);
            double sum = had.Sum + total, rest = had.Left + Math.Max(0, left);
            totals[name] = (sum, rest);
            DateTimeOffset? from = b.Date("period_start"), to = b.Date("period_end");
            var l = new Limit(LimitKind.Model, Share(1 - rest / sum), Model: name, Left: rest, Resets: to, Length: to - from);
            var i = limits.FindIndex(x => x.Model == name);
            if (i >= 0) limits[i] = l; else limits.Add(l);
        }
        var plan = data.List("plans").FirstOrDefault().Text("name")?.Replace("ZCode ", "");
        return limits.Count == 0 ? null : new(limits, plan, seen);
    }

    public static Quota? LatestZCode(string folder)
    {
        foreach (var f in Files.In(folder, "*.log").OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Take(14))
            foreach (var line in Files.LinesFromEnd(f, "billing/balance"u8.ToArray(), long.MaxValue))
                if (ZCode(line) is { } q) return q;
        return null;
    }

    /// WorkBuddy's credit summary.
    public static Answer WorkBuddy(int status, byte[] body, DateTimeOffset now)
    {
        if (status == 401) return Problem.SignedOut;
        var data = Parse(body).Object("data");
        var packages = data.List("Packages").ToList();
        if (status != 200 || packages.Count == 0) return Problem.Failed;
        double total = packages.Sum(p => Math.Max(0, p.Number("CycleTotalCapacity") ?? 0)), left = packages.Sum(p => Math.Max(0, p.Number("CycleRemainCapacity") ?? 0));
        var name = data.Text("SubscriptionPackageName");
        return new Quota([new(LimitKind.Credits, total > 0 ? Share(1 - left / total) : 1, Left: left)], string.IsNullOrEmpty(name) ? null : name, now);
    }

    /// A line of Codex's session files, which also name its limits.
    public static Quota? CodexRecord(string line)
    {
        var j = Parse(Encoding.UTF8.GetBytes(line));
        var r = j.Object("payload").Object("rate_limits");
        if (r == null || r.Text("limit_id") is not (null or "codex") || j.Date("timestamp") is not { } seen) return null;
        List<Limit> limits = [];
        foreach (var key in new[] { "primary", "secondary" })
        {
            var w = r.Object(key);
            if (w.Number("used_percent") is { } used && w.Number("window_minutes") is { } m && w.Date("resets_at") is { } resets)
                limits.Add(new(LimitKind.Window, Share(used / 100), Resets: resets, Length: TimeSpan.FromMinutes(m)));
        }
        return limits.Count == 0 ? null : new(limits, Capital(r.Text("plan_type")), seen);
    }

    public static Quota? LatestCodexRecord(string folder)
    {
        Quota? best = null;
        foreach (var f in Files.In(folder, "*.jsonl", deep: true).Select(f => (f, Files.Changed(f))).OrderByDescending(x => x.Item2).Take(8).Select(x => x.f))
            if (Files.LinesFromEnd(f, "\"rate_limits\""u8.ToArray(), 1_000_000).Select(CodexRecord).FirstOrDefault(q => q != null) is { } q && (best == null || q.Seen > best.Seen)) best = q;
        return best;
    }
}

/// Files that other programs may be writing, moving or deleting at the same moment.
public static class Files
{
    public static string[] In(string folder, string pattern, bool deep = false)
    {
        try { return Directory.GetFiles(folder, pattern, new EnumerationOptions { RecurseSubdirectories = deep, IgnoreInaccessible = true }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public static DateTime Changed(string file) { try { return File.GetLastWriteTimeUtc(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return default; } }

    public static byte[]? End(string file, long most)
    {
        try
        {
            using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (s.Length > most) s.Seek(-most, SeekOrigin.End);
            using var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// Lines that hold `mark`, last one first.
    public static IEnumerable<string> LinesFromEnd(string file, byte[] mark, long most)
    {
        if (End(file, most) is not { } all) yield break;
        for (var end = all.Length; end > 0;)
        {
            var start = all.AsSpan(0, end).LastIndexOf((byte)'\n') + 1;
            if (all.AsSpan(start, end - start).IndexOf(mark) >= 0) yield return Encoding.UTF8.GetString(all, start, end - start);
            end = start - 1;
        }
    }
}
