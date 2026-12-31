import Foundation

/// Token counts of one group of requests. `total` counts every kind, cache included.
struct Usage: Equatable {
    var input = 0, output = 0, cacheRead = 0, cacheWrite = 0, reasoning = 0
    var requests = 0
    var cost = 0.0
    /// Tokens whose model has no known price, so `cost` leaves them out.
    var unpriced = 0
    /// Some tokens have no known price, but how many is not known (hourly figures only).
    var partlyPriced = false

    var total: Int { input + output + cacheRead + cacheWrite + reasoning }
    var withoutCacheRead: Int { total - cacheRead }

    static func += (a: inout Usage, b: Usage) {
        a.input += b.input; a.output += b.output; a.cacheRead += b.cacheRead
        a.cacheWrite += b.cacheWrite; a.reasoning += b.reasoning
        a.requests += b.requests; a.cost += b.cost; a.unpriced += b.unpriced
        a.partlyPriced = a.partlyPriced || b.partlyPriced
    }
}

/// The tools in a fixed order. The order also fixes each tool's colour, so a filter never repaints one.
enum Tool: String, CaseIterable, Identifiable {
    case codex, claude, antigravity, opencode, codebuddy, copilot, zcode, workbuddy, dsh, other
    var id: String { rawValue }

    init(client: String) {
        switch client {
        case "antigravity", "antigravity-cli", "antigravity-extension": self = .antigravity
        default: self = Tool(rawValue: client) ?? .other
        }
    }

    var name: String {
        switch self {
        case .codex: "Codex"
        case .claude: "Claude Code"
        case .antigravity: "Antigravity"
        case .opencode: "OpenCode"
        case .codebuddy: L("WorkBuddy 命令行", "WorkBuddy CLI")
        case .copilot: "Copilot"
        case .zcode: "ZCode"
        case .workbuddy: L("WorkBuddy 桌面版", "WorkBuddy app")
        case .dsh: "DeepSeek Harness"
        case .other: L("其他", "Other")
        }
    }
}

/// Days and hours are kept as wall-clock times: "2026-12-30 09:00" is stored as 09:00 in this calendar, which has
/// no daylight saving. So every day has 24 columns, and an hour that a clock change repeats is one column.
let wallClock: Calendar = {
    var c = Calendar(identifier: .gregorian)
    c.timeZone = TimeZone(secondsFromGMT: 0)!
    c.firstWeekday = 2
    return c
}()

func wallTime(_ d: Date, in zone: TimeZone) -> Date { d.addingTimeInterval(Double(zone.secondsFromGMT(for: d))) }

/// One tool's (and, for whole days, one model's) usage in one hour or day.
struct Entry {
    var start: Date
    var tool: Tool
    var model: String?
    var usage: Usage
}

/// The 24 hours up to the end of the current one, by model. The engine's hourly report names the models of an hour but
/// not what each used, so its daily report is asked in a time zone where a day begins just when these hours do.
struct LastDay {
    var end: Date   // wall-clock time
    var entries: [Entry]

    struct Window: Equatable {
        var end: Date
        /// The other time zone, and the date these hours have there.
        var zone: String, date: String
    }
    /// nil where no zone fits: the hours do not begin on the hour elsewhere (India), or the clocks change within them.
    static func window(_ now: Date, in zone: TimeZone) -> Window? {
        let end = wallClock.dateInterval(of: .hour, for: wallTime(now, in: zone))!.end
        let offset = zone.secondsFromGMT(for: now)
        let last = end.addingTimeInterval(-Double(offset)), first = last.addingTimeInterval(-86400)
        guard zone.secondsFromGMT(for: first) == offset, zone.secondsFromGMT(for: last.addingTimeInterval(-1)) == offset,
              Int(first.timeIntervalSince1970) % 3600 == 0 else { return nil }
        let hour = Int(first.timeIntervalSince1970) / 3600 % 24
        let ahead = hour <= 12 ? -hour : 24 - hour   // Hours ahead of UTC; the names of these zones count the other way.
        let name = ahead == 0 ? "Etc/GMT" : ahead < 0 ? "Etc/GMT+\(-ahead)" : "Etc/GMT-\(ahead)"
        return Window(end: end, zone: name, date: parser("yyyy-MM-dd").string(from: first.addingTimeInterval(Double(ahead) * 3600)))
    }
}

struct Snapshot {
    var days: [Entry] = []
    var hours: [Entry] = []
    /// Only counted while someone looks at the 24 hours.
    var last: LastDay?
    var updated = Date.distantPast
}

enum Span: String, CaseIterable, Identifiable {
    // The raw values are what earlier versions stored as the user's choice.
    case today = "今天", last24h = "24 小时", week = "7 天", month = "30 天", quarter = "90 天", all = "全部"
    var id: String { rawValue }
    var name: String {
        switch self {
        case .today: L("今天", "Today")
        case .last24h: L("24 小时", "24 hours")
        case .week: L("7 天", "7 days")
        case .month: L("30 天", "30 days")
        case .quarter: L("90 天", "90 days")
        case .all: L("全部", "All")
        }
    }
    var days: Int? {
        switch self { case .week: 7; case .month: 30; case .quarter: 90; default: nil }
    }
    var hourly: Bool { self == .today || self == .last24h }
}

struct Bucket: Identifiable {
    var start: Date
    var label: String
    var title: String
    var parts: [Tool: Usage] = [:]
    var id: Date { start }
}

struct Report {
    var total = Usage()
    var buckets: [Bucket] = []
    var tools: [(tool: Tool, usage: Usage)] = []
    /// nil when the span has no per-model figures: the last 24 hours without `Snapshot.last`.
    /// `tool` is the one that used the model most over the whole history, so a model keeps its colour.
    var models: [(name: String, usage: Usage, tool: Tool)]?
    var unit = Calendar.Component.hour
    var trend: String {
        switch unit {
        case .hour: L("每小时趋势", "Usage per hour")
        case .day: L("每天趋势", "Usage per day")
        default: L("每周趋势", "Usage per week")
        }
    }
}

/// `now` is a wall-clock time, from `wallTime`.
func makeReport(_ snap: Snapshot, span: Span, only: Tool?, now: Date) -> Report {
    var report = Report()
    let calendar = wallClock
    let today = calendar.startOfDay(for: now)
    let tomorrow = calendar.date(byAdding: .day, value: 1, to: today)!
    var thisHour = calendar.dateInterval(of: .hour, for: now)!.start
    // When a new hour begins, the 24 hours stay as they were counted until the next report, which follows at once.
    let last = span == .last24h ? snap.last.flatMap { (0...3600).contains(thisHour.addingTimeInterval(3600).timeIntervalSince($0.end)) ? $0 : nil } : nil
    if let last { thisHour = last.end.addingTimeInterval(-3600) }

    let from: Date
    switch span {
    case .today: from = today
    case .last24h: from = thisHour.addingTimeInterval(-23 * 3600)
    case .all: from = snap.days.map(\.start).min() ?? today
    default: from = calendar.date(byAdding: .day, value: 1 - span.days!, to: today)!
    }
    let end = span == .last24h ? thisHour.addingTimeInterval(3600) : tomorrow
    func inSpan(_ e: Entry) -> Bool { e.start >= from && e.start < end }

    // Totals: whole days come from the daily report, the rolling 24 hours from their own or else the hourly one.
    let counted = last?.entries ?? (span == .last24h ? snap.hours : snap.days).filter(inSpan)
    var byTool: [Tool: Usage] = [:], byModel: [String: Usage] = [:]
    for e in counted {
        byTool[e.tool, default: Usage()] += e.usage
        guard only == nil || e.tool == only else { continue }
        report.total += e.usage
        if let m = e.model { byModel[m, default: Usage()] += e.usage }
    }
    report.tools = byTool.filter { $0.value.total > 0 }.map { ($0.key, $0.value) }
        .sorted { ($0.usage.total, $1.tool.rawValue) > ($1.usage.total, $0.tool.rawValue) }
    if span != .last24h || last != nil {
        var users: [String: [Tool: Int]] = [:]
        for e in snap.days { if let m = e.model { users[m, default: [:]][e.tool, default: 0] += e.usage.total } }
        func mainTool(_ m: String) -> Tool {
            (users[m] ?? [:]).max { ($0.value, $1.key.rawValue) < ($1.value, $0.key.rawValue) }?.key ?? .other
        }
        report.models = byModel.filter { $0.value.total > 0 }.map { ($0.key, $0.value, mainTool($0.key)) }
            .sorted { ($0.usage.total, $1.name) > ($1.usage.total, $0.name) }
    }

    // Trend columns. Empty hours and days stay in, so gaps are visible.
    let step: Calendar.Component
    if span.hourly { step = .hour }
    else if calendar.dateComponents([.day], from: from, to: tomorrow).day! <= 92 { step = .day }
    else { step = .weekOfYear }
    report.unit = step

    let f = DateFormatter()
    f.locale = Speech.locale; f.calendar = calendar; f.timeZone = calendar.timeZone
    func text(_ d: Date, _ format: String) -> String { f.dateFormat = format; return f.string(from: d) }

    var at = step == .weekOfYear ? calendar.dateInterval(of: .weekOfYear, for: from)!.start : from
    while at < end {
        let title: String
        switch step {
        case .hour: title = text(at, L("M月d日 HH:00", "MMM d, HH:00"))
        case .day: title = text(at, L("M月d日 EEE", "EEE, MMM d"))
        default: title = L(text(at, "M月d日") + " 起的一周", "Week of " + text(at, "MMM d"))
        }
        report.buckets.append(Bucket(start: at, label: text(at, step == .hour ? "HH:00" : "M/d"), title: title))
        at = step == .hour ? at.addingTimeInterval(3600) : calendar.date(byAdding: step, value: 1, to: at)!
    }
    var index: [Date: Int] = [:]
    for (i, b) in report.buckets.enumerated() { index[b.start] = i }
    for e in (span.hourly ? snap.hours : snap.days) where inSpan(e) && (only == nil || e.tool == only) {
        let key = step == .weekOfYear ? calendar.dateInterval(of: .weekOfYear, for: e.start)!.start : e.start
        if let i = index[key] { report.buckets[i].parts[e.tool, default: Usage()] += e.usage }
    }
    return report
}

// MARK: - Reading the engine's JSON

private struct GraphFile: Decodable {
    struct Day: Decodable { var date: String; var clients: [Item] }
    struct Item: Decodable {
        struct Counts: Decodable { var input, output, cacheRead, cacheWrite, reasoning: Int }
        struct Origin: Decodable { var kind: String }
        var client: String, modelId: String, tokens: Counts, cost: Double, messages: Int
        var costProvenance: Origin?
    }
    var contributions: [Day]
}

private struct HourFile: Decodable {
    struct Row: Decodable {
        var hour: String
        var input, output, cacheRead, cacheWrite, reasoning, messageCount: Int
        var cost: Double
        var models: [String]?
    }
    var entries: [Row]
}

struct BadData: Spoken {
    var what: String
    var words: Words { Words("统计结果里有看不懂的内容：\(what)", "The report holds something unreadable: \(what)") }
}

private func parser(_ format: String) -> DateFormatter {
    let f = DateFormatter()
    f.locale = Locale(identifier: "en_US_POSIX"); f.timeZone = wallClock.timeZone; f.dateFormat = format
    return f
}

func readDays(_ data: Data) throws -> [Entry] {
    let f = parser("yyyy-MM-dd")
    return try JSONDecoder().decode(GraphFile.self, from: data).contributions.flatMap { day -> [Entry] in
        guard let start = f.date(from: day.date) else { throw BadData(what: day.date) }
        return day.clients.map { c in
            var u = Usage(input: c.tokens.input, output: c.tokens.output, cacheRead: c.tokens.cacheRead,
                          cacheWrite: c.tokens.cacheWrite, reasoning: c.tokens.reasoning,
                          requests: c.messages, cost: c.cost)
            if c.costProvenance?.kind == "unknown" { u.unpriced = u.total }
            return Entry(start: start, tool: Tool(client: c.client), model: c.modelId, usage: u)
        }
    }
}

func clientNames(_ data: Data) throws -> [(date: String, client: String)] {
    try JSONDecoder().decode(GraphFile.self, from: data).contributions.flatMap { d in d.clients.map { (d.date, $0.client) } }
}

/// Models that had no known price, as "date|client|model". The hourly report does not say so itself.
func modelsWithoutPrice(_ data: Data) throws -> Set<String> {
    Set(try JSONDecoder().decode(GraphFile.self, from: data).contributions.flatMap { d in
        d.clients.filter { $0.costProvenance?.kind == "unknown" }.map { "\(d.date)|\($0.client)|\($0.modelId)" }
    })
}

func readHours(_ data: Data, client: String, withoutPrice: Set<String> = []) throws -> [Entry] {
    let f = parser("yyyy-MM-dd HH:mm")
    return try JSONDecoder().decode(HourFile.self, from: data).entries.map { r in
        guard let start = f.date(from: r.hour) else { throw BadData(what: r.hour) }
        var u = Usage(input: r.input, output: r.output, cacheRead: r.cacheRead, cacheWrite: r.cacheWrite,
                      reasoning: r.reasoning, requests: r.messageCount, cost: r.cost)
        let models = r.models ?? []
        let missing = models.filter { withoutPrice.contains("\(r.hour.prefix(10))|\(client)|\($0)") }.count
        if missing > 0 { if missing == models.count { u.unpriced = u.total } else { u.partlyPriced = true } }
        return Entry(start: start, tool: Tool(client: client), model: nil, usage: u)
    }
}

// MARK: - Codex limits, from the last record Codex wrote on this Mac

func readCodexRecord(line: Data) -> Quota? {
    struct Line: Decodable {
        struct Payload: Decodable { var rate_limits: Limits? }
        struct Limits: Decodable { var limit_id: String?; var plan_type: String?; var primary: Win?; var secondary: Win? }
        struct Win: Decodable { var used_percent: Double; var window_minutes: Int; var resets_at: Double }
        var timestamp: String
        var payload: Payload
    }
    guard let l = try? JSONDecoder().decode(Line.self, from: line), let r = l.payload.rate_limits,
          r.limit_id == nil || r.limit_id == "codex" else { return nil }
    let iso = ISO8601DateFormatter(); iso.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
    let windows = [r.primary, r.secondary].compactMap { $0 }.map {
        Limit(kind: .window, used: min(1, max(0, $0.used_percent / 100)), resets: Date(timeIntervalSince1970: $0.resets_at), length: Double($0.window_minutes) * 60)
    }
    guard let seen = iso.date(from: l.timestamp), !windows.isEmpty else { return nil }
    return Quota(limits: windows, plan: r.plan_type?.capitalized, seen: seen)
}

func latestCodexRecord(in folder: URL, files limit: Int = 8, tail: Int = 1_000_000) -> Quota? {
    guard let walk = FileManager.default.enumerator(at: folder, includingPropertiesForKeys: [.contentModificationDateKey]) else { return nil }
    let recent = walk.compactMap { $0 as? URL }.filter { $0.pathExtension == "jsonl" }
        .map { ($0, (try? $0.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) ?? .distantPast) }
        .sorted { $0.1 > $1.1 }.prefix(limit)
    var best: Quota?
    for (url, _) in recent {
        guard let h = try? FileHandle(forReadingFrom: url) else { continue }
        defer { try? h.close() }
        let size = (try? h.seekToEnd()) ?? 0
        try? h.seek(toOffset: size > UInt64(tail) ? size - UInt64(tail) : 0)
        guard let data = try? h.readToEnd() else { continue }
        let mark = Data("\"rate_limits\"".utf8)
        for line in data.split(separator: 10).reversed() where line.range(of: mark) != nil {
            guard let a = readCodexRecord(line: Data(line)) else { continue }
            if best == nil || a.seen > best!.seen { best = a }
            break
        }
    }
    return best
}

// MARK: - Text

func tokenText(_ n: Int) -> String {
    let v = Double(n)
    if n < 1000 { return "\(n)" }
    // Each step starts where the smaller unit would round up to 1000.
    if v < 999_950 { return String(format: "%.1fK", v / 1e3) }
    if v < 999_950_000 { return String(format: "%.1fM", v / 1e6) }
    return String(format: "%.2fB", v / 1e9)
}

func shareText(_ part: Double, of whole: Double) -> String {
    guard part > 0, whole > 0 else { return "0%" }
    let p = part / whole * 100
    return p < 0.1 ? "<0.1%" : p >= 99.95 && part < whole ? ">99.9%" : p > 99.95 ? "100%" : String(format: "%.1f%%", p)
}

func costText(_ c: Double) -> String {
    if c > 0 && c < 0.01 { return "<$0.01" }
    return "$" + c.formatted(.number.precision(.fractionLength(c < 1000 ? 2 : 0)))
}

/// The cost of `u`; "+" means that some of its tokens have no known price and are missing from the sum.
func costText(of u: Usage) -> String {
    if u.unpriced > 0 && u.unpriced >= u.total { return L("无价格", "No price") }
    return costText(u.cost) + (u.unpriced > 0 || u.partlyPriced ? "+" : "")
}

func agoText(_ d: Date, now: Date) -> String {
    let s = max(0, now.timeIntervalSince(d))
    if s < 60 { return L("刚刚", "just now") }
    if s < 3600 { return L("\(Int(s / 60)) 分钟前", "\(Int(s / 60)) min ago") }
    if s < 86400 { return L("\(Int(s / 3600)) 小时前", "\(Int(s / 3600)) h ago") }
    let days = Int(s / 86400)
    return L("\(days) 天前", days == 1 ? "1 day ago" : "\(days) days ago")
}

func untilText(_ d: Date, now: Date) -> String {
    if d <= now { return L("已重置", "Already reset") }
    let m = Int(d.timeIntervalSince(now) / 60)
    if m < 1 { return L("不到 1 分钟后重置", "Resets in under 1 min") }
    if m < 60 { return L("\(m) 分钟后重置", "Resets in \(m) min") }
    if m < 1440 { return L("\(m / 60) 小时 \(m % 60) 分后重置", "Resets in \(m / 60) h \(m % 60) min") }
    let days = m / 1440
    return L("\(days) 天 \(m % 1440 / 60) 小时后重置", "Resets in \(days) \(days == 1 ? "day" : "days") \(m % 1440 / 60) h")
}

/// When a limit starts afresh, by the clock on the wall: "20:00", "明天 06:00" (English: "Fri 06:00", which is shorter), a weekday or a date.
func resetText(_ d: Date, now: Date, zone: TimeZone = .current) -> String {
    if d <= now { return L("已重置", "Already reset") }
    // Some tools say 19:59:59 for 20:00.
    let at = Date(timeIntervalSince1970: (d.timeIntervalSince1970 / 60).rounded() * 60)
    var c = Calendar(identifier: .gregorian); c.timeZone = zone
    let f = DateFormatter(); f.locale = Speech.locale; f.calendar = c; f.timeZone = zone
    func text(_ format: String) -> String { f.dateFormat = format; return f.string(from: at) }
    // Up to the middle of that day: where the clocks change at midnight, a day starts at 01:00.
    let days = c.dateComponents([.day], from: c.startOfDay(for: now), to: c.startOfDay(for: at).addingTimeInterval(12 * 3600)).day ?? 0
    let time = text("HH:mm")
    let when = switch days {
    case ...0: time
    case 1 where !Speech.english: "明天 " + time
    case 1...6: text("EEE") + " " + time
    default: text(L("M月d日", "MMM d")) + " " + time
    }
    return L(when + " 重置", "Resets " + when)
}
