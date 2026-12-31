import Foundation

Speech.english = false
var passed = 0, failed = 0
func check(_ ok: Bool, _ what: String, line: Int = #line) {
    if ok { passed += 1 } else { failed += 1; print("FAIL line \(line): \(what)") }
}
func at(_ s: String) -> Date { let f = DateFormatter(); f.timeZone = wallClock.timeZone; f.locale = Locale(identifier: "en_US_POSIX"); f.dateFormat = "yyyy-MM-dd HH:mm"; return f.date(from: s)! }

// Reading the engine's files
let graph = Data(#"""
{"contributions":[
 {"date":"2026-12-29","clients":[
  {"client":"claude","modelId":"opus","tokens":{"input":1,"output":2,"cacheRead":100,"cacheWrite":10,"reasoning":0},"cost":1.5,"messages":3,"costProvenance":{"kind":"estimated"}},
  {"client":"antigravity-cli","modelId":"g1","tokens":{"input":5,"output":5,"cacheRead":0,"cacheWrite":0,"reasoning":1},"cost":0,"messages":1,"costProvenance":{"kind":"unknown"}},
  {"client":"antigravity-extension","modelId":"g2","tokens":{"input":7,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0},"cost":0.5,"messages":1}]},
 {"date":"2026-12-30","clients":[
  {"client":"brand-new-tool","modelId":"x","tokens":{"input":9,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0},"cost":0,"messages":1}]},
 {"date":"2026-08-03","clients":[
  {"client":"codex","modelId":"gpt","tokens":{"input":1000,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0},"cost":2,"messages":4}]}]}
"""#.utf8)
let days = try readDays(graph)
let hours = try readHours(Data(#"{"entries":[{"hour":"2026-12-29 00:00","input":50,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0,"messageCount":1,"cost":0.1},{"hour":"2026-12-29 01:00","input":60,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0,"messageCount":1,"cost":0.1},{"hour":"2026-12-30 00:00","input":9,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0,"messageCount":1,"cost":0}]}"#.utf8), client: "claude")
let snap = Snapshot(days: days, hours: hours, updated: at("2026-12-30 00:55"))
let now = at("2026-12-30 00:56")
func report(_ s: Span, _ t: Tool? = nil) -> Report { makeReport(snap, span: s, only: t, now: now) }

check(days.count == 5, "five entries")
check(days[0].usage.total == 113 && days[0].usage.withoutCacheRead == 13, "all kinds are counted once")
check((try? readDays(Data("{}".utf8))) == nil, "a file without days is an error, not zero usage")
check((try? readDays(Data(#"{"contributions":[{"date":"soon","clients":[]}]}"#.utf8))) == nil, "a bad date is an error")

// Tools
check(report(.week).tools.map(\.tool) == [.claude, .antigravity, .other], "both Antigravity clients are one row; unknown tools are 其他")
check(report(.week).tools[1].usage.total == 18, "Antigravity sum")

// Spans
check(report(.today).total.total == 9, "today only")
check(report(.today).buckets.count == 24, "today has 24 hours")
check(report(.last24h).total.total == 69, "the rolling day starts at 01:00 yesterday, so 00:00 is out")
check(report(.last24h).buckets.count == 24 && report(.last24h).buckets.last!.start == at("2026-12-30 00:00"), "24 columns, ending with this hour")
check(report(.last24h).models == nil && report(.today).models != nil, "no per-model figures for 24 hours without their own count")

// The last 24 hours by model
var full = snap
full.last = LastDay(end: at("2026-12-30 01:00"), entries: [("opus", Tool.claude, 60), ("gpt", .codex, 7), ("haiku", .claude, 9)].map { Entry(start: at("2026-12-29 01:00"), tool: $1, model: $0, usage: Usage(input: $2, requests: 1, cost: 1)) })
func rolling(_ t: Tool?, _ time: String) -> Report { makeReport(full, span: .last24h, only: t, now: at(time)) }
check(rolling(nil, "2026-12-30 00:56").models?.map(\.name) == ["opus", "haiku", "gpt"] && rolling(nil, "2026-12-30 00:56").total.total == 76, "models of the last 24 hours, and a total that fits them")
check(rolling(.codex, "2026-12-30 00:56").models?.map(\.name) == ["gpt"] && rolling(.codex, "2026-12-30 00:56").tools.count == 2, "a filter works there too")
check(rolling(nil, "2026-12-30 01:03").buckets.last!.start == at("2026-12-30 00:00") && rolling(nil, "2026-12-30 01:03").models?.count == 3, "in a new hour the counted hours stay until the next report")
check(rolling(nil, "2026-12-30 02:03").models == nil && rolling(nil, "2026-12-30 02:03").buckets.last!.start == at("2026-12-30 02:00"), "but not longer")
check(makeReport(full, span: .today, only: nil, now: now).total.total == 9, "other spans do not use them")
func window(_ time: String, _ zone: String) -> LastDay.Window? { LastDay.window(at(time), in: TimeZone(identifier: zone)!) }   // `time` is UTC
check(window("2026-12-31 08:20", "Asia/Kuala_Lumpur") == .init(end: at("2026-12-31 17:00"), zone: "Etc/GMT+9", date: "2026-12-30"), "16:20 in Kuala Lumpur")
for zone in ["Asia/Shanghai", "UTC", "America/New_York", "Pacific/Kiritimati"] {
    for h in 0..<24 {
        let t = at("2026-12-30 00:30").addingTimeInterval(Double(h) * 3600), z = TimeZone(identifier: zone)!, w = LastDay.window(t, in: z)!
        let f = DateFormatter(); f.locale = Locale(identifier: "en_US_POSIX"); f.dateFormat = "yyyy-MM-dd HH:mm"; f.timeZone = TimeZone(identifier: w.zone)
        // That day must begin 24 hours before the end of the current hour.
        check(f.timeZone != nil && f.date(from: w.date + " 00:00") == t.addingTimeInterval(1800 - 86400) && w.end == wallTime(t, in: z).addingTimeInterval(1800), "\(zone), hour \(h): \(w)")
    }
}
check(window("2026-12-30 08:20", "Asia/Kolkata") == nil, "no zone fits half hours")
check(window("2026-03-08 12:20", "America/New_York") == nil && window("2026-03-10 12:20", "America/New_York") != nil, "nor a day of 23 hours")
check(report(.week).buckets.count == 7 && report(.week).buckets.first!.start == at("2026-12-24 00:00"), "seven days include today")
check(report(.month).buckets.count == 30 && report(.quarter).buckets.count == 90, "30 and 90 days")
check(report(.quarter).total.total == 113 + 18 + 9, "August is outside 90 days")
let all = report(.all)
check(all.trend == "每周趋势" && all.total.total == 1140, "a long history is shown by week")
for s in [Span.week, .month, .quarter, .all] {
    var sum = 0; report(s).buckets.forEach { $0.parts.values.forEach { sum += $0.total } }
    check(sum == report(s).total.total, "\(s.rawValue): columns add up to the total")
}

// Filter
let one = report(.week, .claude)
check(one.total.total == 113 && one.tools.count == 3, "a filter narrows the figures but keeps the tool list")
check(one.models!.map(\.name) == ["opus"], "and the model list")
check(report(.week, .zcode).total.total == 0 && report(.week, .zcode).buckets.count == 7, "an unused tool gives an empty chart")

// Price unknown
check(report(.week).total.unpriced == 11 && report(.week).total.cost == 2, "tokens without a price are reported")

// The hourly report names its models but not their prices; those come from the daily one.
let hourRow = #"{"entries":[{"hour":"2026-12-29 09:00","input":4,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0,"messageCount":1,"cost":0,"models":MODELS}]}"#
func hour(_ client: String, _ models: String) throws -> Usage {
    try readHours(Data(hourRow.replacingOccurrences(of: "MODELS", with: models).utf8), client: client, withoutPrice: modelsWithoutPrice(graph))[0].usage
}
check(costText(of: try hour("antigravity-cli", #"["g1"]"#)) == "无价格", "an hour of only unpriced models")
check(costText(of: try hour("antigravity-cli", #"["g1","g9"]"#)) == "$0.00+", "an hour with some unpriced models")
check(costText(of: try hour("claude", #"["g1"]"#)) == "$0.00", "another tool's model of the same name has its own price")
var both = Usage(input: 1, cost: 1); both += try hour("antigravity-cli", #"["g1","g9"]"#)
check(costText(of: both) == "$1.00+", "the mark survives adding up")

// No data at all
let empty = makeReport(Snapshot(), span: .all, only: nil, now: now)
check(empty.total.total == 0 && empty.buckets.count == 1, "no history")

// Clock changes. Santiago skips midnight on 6 September 2026; New York repeats 01:00 on 1 November and skips 02:00 on 8 March.
func real(_ s: String) -> Date { ISO8601DateFormatter().date(from: s)! }
func sums(_ r: Report) -> Int { var n = 0; r.buckets.forEach { $0.parts.values.forEach { n += $0.total } }; return n }
for (zone, date, moment) in [("America/Santiago", "2026-09-06", "2026-09-06T16:00:00Z"), ("America/New_York", "2026-11-01", "2026-11-01T05:30:00Z"),
                             ("America/New_York", "2026-11-01", "2026-11-01T06:30:00Z"), ("America/New_York", "2026-03-08", "2026-03-08T07:30:00Z"),
                             ("Europe/London", "2026-10-25", "2026-10-25T01:30:00Z"), ("Australia/Lord_Howe", "2026-10-04", "2026-10-03T20:00:00Z")] {
    let now = wallTime(real(moment), in: TimeZone(identifier: zone)!)
    var s = Snapshot()
    for d in -120...0 { s.days.append(Entry(start: wallClock.date(byAdding: .day, value: d, to: at(date + " 00:00"))!, tool: .codex, model: "m", usage: Usage(input: 1000 + d))) }
    for h in ["00", "01", "02", "03"] {
        s.hours += try readHours(Data(#"{"entries":[{"hour":"\#(date) \#(h):00","input":7,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0,"messageCount":1,"cost":0}]}"#.utf8), client: "codex")
    }
    for span in Span.allCases where span != .today {
        let r = makeReport(s, span: span, only: nil, now: now)
        check(sums(r) == r.total.total && r.total.total > 0, "\(zone) \(moment) \(span.rawValue): columns add up")
    }
    check(makeReport(s, span: .today, only: nil, now: now).total.total == 1000, "\(zone): today is only today")
}
let sharp = makeReport(snap, span: .last24h, only: nil, now: at("2026-12-30 00:00"))
check(sharp.buckets.count == 24 && sums(sharp) == sharp.total.total, "exactly on the hour")

// Codex's own records
let line = #"{"timestamp":"2026-12-29T16:52:11.168Z","payload":{"rate_limits":{"limit_id":"codex","primary":{"used_percent":72.0,"window_minutes":300,"resets_at":1798580341},"secondary":{"used_percent":43.0,"window_minutes":10080,"resets_at":1799128936},"plan_type":"plus"}}}"#
let a = readCodexRecord(line: Data(line.utf8))
check(a?.limits.map(\.used) == [0.72, 0.43] && a?.limits.map(\.label) == ["5 小时", "7 天"] && a?.plan == "Plus", "both windows")
check(readCodexRecord(line: Data(line.replacingOccurrences(of: #""codex""#, with: #""other_model""#).utf8)) == nil, "another allowance is not shown as Codex's")
check(readCodexRecord(line: Data("nonsense".utf8)) == nil, "a broken line is skipped")
let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
let older = line.replacingOccurrences(of: "16:52", with: "10:00").replacingOccurrences(of: "72.0", with: "5.0")
try (older + "\n" + line + "\n{\"cut off \"rate_limits\"").write(to: dir.appendingPathComponent("a.jsonl"), atomically: true, encoding: .utf8)
try older.write(to: dir.appendingPathComponent("b.jsonl"), atomically: true, encoding: .utf8)
check(latestCodexRecord(in: dir)?.limits.first?.used == 0.72, "the newest record wins, whichever file it is in")
try FileManager.default.removeItem(at: dir)
check(latestCodexRecord(in: dir) == nil, "no Codex on this Mac")

// Text
let counts = [0, 999, 1000, 12_345, 999_949, 999_950, 65_482_000, 999_950_000, 1_460_949_355]
check(counts.map(tokenText) == ["0", "999", "1.0K", "12.3K", "999.9K", "1.0M", "65.5M", "1.00B", "1.46B"], "token text \(counts.map(tokenText))")

check([0, 0.5, 50, 995, 999.8, 1000].map { shareText($0, of: 1000) } == ["0%", "<0.1%", "5.0%", "99.5%", ">99.9%", "100%"] && shareText(0, of: 0) == "0%", "share text")
let shared = Snapshot(days: [Entry(start: at("2026-12-01 00:00"), tool: .codex, model: "m", usage: Usage(input: 9)), Entry(start: at("2026-12-30 00:00"), tool: .claude, model: "m", usage: Usage(input: 5))])
check(makeReport(shared, span: .today, only: nil, now: now).models!.map(\.tool) == [.codex], "a model keeps the colour of its main tool in every span")
check(costText(0) == "$0.00" && costText(0.004) == "<$0.01" && costText(838.1) == "$838.10", "cost text")
check(costText(of: Usage(input: 5, cost: 1)) == "$1.00" && costText(of: Usage(input: 5, cost: 1, unpriced: 2)) == "$1.00+" && costText(of: Usage(input: 5, unpriced: 5)) == "无价格" && costText(of: Usage()) == "$0.00", "missing prices show")
check(untilText(now.addingTimeInterval(30), now: now) == "不到 1 分钟后重置", "not reset yet")
check(untilText(at("2026-12-30 00:55"), now: now) == "已重置" && untilText(at("2026-12-30 03:00"), now: now) == "2 小时 4 分后重置", "reset text")

// What the tools answer about their limits
func d(_ s: String) -> Data { Data(s.utf8) }
func got(_ r: Result<Quota, QuotaProblem>?) -> Quota? { if case .success(let q)? = r { return q }; return nil }
func why(_ r: Result<Quota, QuotaProblem>?) -> QuotaProblem? { if case .failure(let p)? = r { return p }; return nil }
let start = #"{"type":"control_response","response":{"subtype":"success","request_id":"start","response":{"account":{"subscriptionType":"Claude Pro","apiProvider":"firstParty"}}}}"#
let usage = #"{"type":"control_response","response":{"subtype":"success","request_id":"usage","response":{"rate_limits_available":true,"rate_limits":{"five_hour":{"utilization":53,"resets_at":"2026-12-29T19:40:00+00:00"},"seven_day":{"utilization":65,"resets_at":"2026-12-31T22:00:00.420040+00:00"},"seven_day_opus":null,"limits":[{"group":"weekly","percent":65,"scope":null},{"group":"weekly","percent":12,"resets_at":"2026-12-31T22:00:00+00:00","scope":{"model":{"display_name":"Opus"}}}]}}}}"#
let cl = got(readClaude(d(start + "\n" + usage + "\n"), now: now))
check(cl?.plan == "Pro" && cl?.limits.map(\.used) == [0.53, 0.65, 0.12] && cl?.limits[2].group == "Opus" && cl?.limits.allSatisfy { $0.resets != nil } == true, "Claude Code's limits")
check(readClaude(d(start + "\n" + usage.prefix(200)), now: now) == nil, "half an answer is not an answer yet")
let none = #"{"response":{"request_id":"usage","response":{"rate_limits_available":false,"rate_limits":null}}}"#
check(why(readClaude(d(#"{"response":{"request_id":"start","response":{"account":{"tokenSource":"none"}}}}"# + "\n" + none), now: now)) == .signedOut, "Claude Code without a sign-in")
check(why(readClaude(d(start + "\n" + none), now: now)) == .noLimits, "Claude Code with an API key")

let ag = got(readAntigravity(d(#"{"status":"SUCCESS","command":{"name":"usage","data":{"groups":[{"name":"Gemini Models","buckets":[{"window":"weekly","remaining_fraction":0.94,"reset_time":"2027-01-04T12:00:00Z"},{"window":"5h","remaining_fraction":0.75}]},{"name":"Claude and GPT models","buckets":[{"window":"weekly","remaining_fraction":1}]}]}}}"#), now: now))
check(ag?.limits.map(\.label) == ["5 小时", "7 天", "7 天"] && ag?.limits.map(\.group) == ["Gemini", "Gemini", "Claude/GPT"] && ag?.limits[0].used == 0.25 && ag?.limits[0].resets == nil, "agy's limits, what is left turned into what is used")

let cx = #"{"id":1,"result":{}}"# + "\n" + #"{"id":2,"result":{"rateLimits":{"primary":{"usedPercent":100,"windowDurationMins":300,"resetsAt":1798580341},"secondary":null,"planType":"plus"}}}"#
check(got(readCodex(d(cx), now: now))?.limits == [Limit(kind: .window, used: 1, resets: Date(timeIntervalSince1970: 1798580341), length: 18000)], "Codex's limits")
check(why(readCodex(d(#"{"id":2,"error":{"message":"codex account authentication required"}}"#), now: now)) == .signedOut, "Codex without a sign-in")

func framed(_ s: String) -> String { "Content-Length: \(s.utf8.count)\r\n\r\n\(s)" }
let cp = framed(#"{"jsonrpc":"2.0","method":"note","params":{"text":"你好"}}"#) + framed(#"{"jsonrpc":"2.0","id":1,"result":{"quotaSnapshots":{"chat":{"entitlementRequests":200,"usedRequests":90,"remainingPercentage":55,"resetDate":"2027-01-01T00:00:00.000Z"},"premium_interactions":{"hasQuota":false,"entitlementRequests":0,"usedRequests":0}}}}"#)
let cop = got(readCopilot(d(cp), now: now))
check(cop?.limits.count == 1 && cop?.limits[0].left == 110 && abs((cop?.limits[0].used ?? 0) - 0.45) < 1e-9, "Copilot's allowance")
let usedUp = framed(#"{"id":1,"result":{"quotaSnapshots":{"chat":{"entitlementRequests":200,"usedRequests":200,"remainingPercentage":0,"hasQuota":false}}}}"#)
check(got(readCopilot(d(usedUp), now: now))?.limits.first?.used == 1, "a used-up allowance is not 'no limit'")
check([0, 0.001, 0.5, 0.996, 1].map(percentText) == ["0%", "<1%", "50%", "99%", "100%"], "percentages")
check(why(readCodex(d(#"{"id":2,"error":{"message":"chatgpt authentication required to read rate limits"}}"#), now: now)) == .noLimits, "Codex with an API key")
check(readCopilot(d(String(cp.dropLast(5))), now: now) == nil && readCopilot(d(""), now: now) == nil, "a cut message waits for the rest")

let zl = #"[2026-12-28 22:48:36.013] [info] [usage-stats] billing/balance 请求完成 {"payload":{"data":{"server_time":1798469316,"plans":[{"name":"ZCode Start Plan"}],"balances":[{"show_name":"GLM-5.4","total_units":3000000,"remaining_units":3000000,"period_end":1798473599},{"show_name":"GLM-5.3-Flash","total_units":5000000,"remaining_units":1000000,"period_start":1798387200,"period_end":1798473599}]}}}"#
let zc = readZCode(line: zl)
check(zc?.plan == "Start Plan" && zc?.limits.map(\.left) == [3e6, 1e6] && zc?.limits[1].used == 0.8 && zc?.seen == Date(timeIntervalSince1970: 1798469316), "ZCode's last balance")
check(readZCode(line: "[info] billing/balance 请求失败 {}") == nil, "a failed request is no balance")

let wb = #"{"code":0,"data":{"SubscriptionPackageName":"Free","Packages":[{"CycleTotalCapacity":"100","CycleRemainCapacity":"40"},{"CycleTotalCapacity":300,"CycleRemainCapacity":60}]}}"#
check({ if case .success(let q) = readWorkBuddy(status: 200, body: d(wb), now: now) { return q.limits[0].left == 100 && q.limits[0].used == 0.75 }; return false }(), "WorkBuddy's credits, as text or numbers")
check(readWorkBuddy(status: 401, body: d("{}"), now: now) == .failure(.signedOut) && readWorkBuddy(status: 200, body: d("<html>"), now: now) == .failure(.failed), "WorkBuddy without an answer")

// Where a limit stands in its period
func limit(_ hours: Double, left: Double) -> Limit { Limit(kind: .window, used: 0.5, resets: now.addingTimeInterval(left * 3600), length: hours * 3600) }
check(abs((limit(5, left: 5 - 23 / 60.0).passed(now) ?? 9) - 23 / 300.0) < 1e-9 && limit(5, left: 5 - 23 / 60.0).place(now) == "23 分钟 / 5 小时", "minutes of a short period")
check(limit(5, left: 2).place(now) == "3 小时 / 5 小时" && limit(5, left: 0.375).place(now) == "4 小时 37 分 / 5 小时", "hours of a short period")
check(limit(168, left: 6).place(now) == "第 7 天（共 7 天）" && limit(168, left: 168).place(now) == "第 1 天（共 7 天）" && limit(168, left: 0.001).place(now) == "第 7 天（共 7 天）", "days of a long period")
check(limit(24, left: 6).place(now) == "18 小时 / 1 天", "a period of one day counts hours")
check(limit(5, left: 0).passed(now) == nil && limit(5, left: -1).passed(now) == nil && limit(5, left: 5.05).passed(now) == 0 && limit(5, left: 9).passed(now) == nil, "no line for a period that has ended or fits no clock")
check(Limit(kind: .credits, used: 0.1).passed(now) == nil && Limit(kind: .window, used: 0, length: 18000).place(now) == nil, "nor without a reset time")
check(cl?.limits.map(\.length) == [18000, 604800, 604800] && ag?.limits.map(\.length) == [18000, 604800, 604800] && zc?.limits.map(\.length) == [nil, 86399], "the tools' periods")
check(cop?.limits[0].length == 31 * 86400 && cop?.limits[0].label == "本月请求", "Copilot's month is as long as the month before the reset")
check(Limit(kind: .model("GLM"), used: 0, resets: now.addingTimeInterval(3600), length: 86399).place(now) == "22 小时 59 分 / 1 天", "ZCode's day lacks a second")
for (zone, day, next) in [("Africa/Cairo", "2026-04-24 08:00", "2026-04-25 03:00"), ("America/Santiago", "2026-09-06 14:00", "2026-09-07 09:00")] {
    check(resetText(at(next), now: at(day), zone: TimeZone(identifier: zone)!) == "明天 06:00 重置", "tomorrow, where the clocks change at midnight: \(zone)")
}
let utc = TimeZone(secondsFromGMT: 0)!, east = TimeZone(identifier: "Asia/Shanghai")!
func reset(_ s: String, _ zone: TimeZone = utc) -> String { resetText(at(s), now: at("2026-12-30 14:56"), zone: zone) }
check(reset("2026-12-30 20:00") == "20:00 重置" && reset("2026-12-31 06:00") == "明天 06:00 重置" && reset("2027-01-01 06:00") == "周五 06:00 重置", "reset times of this week")
check(reset("2027-01-06 06:00") == "1月6日 06:00 重置" && reset("2026-12-30 14:00") == "已重置", "later and past resets")
check(reset("2026-12-30 20:00", east) == "明天 04:00 重置", "in the Mac's time zone")
check(resetText(at("2026-12-31 00:00").addingTimeInterval(-0.5), now: at("2026-12-30 14:56"), zone: utc) == "明天 00:00 重置", "23:59:59 is midnight")

// English
Speech.english = true
let english = [reset("2026-12-30 20:00"), reset("2026-12-31 06:00"), reset("2027-01-01 06:00"), reset("2027-01-06 06:00"), limit(5, left: 0.375).place(now)!, limit(168, left: 6).place(now)!, untilText(at("2026-12-30 03:00"), now: now), agoText(now.addingTimeInterval(-90000), now: now)]
check(english == ["Resets 20:00", "Resets Thu 06:00", "Resets Fri 06:00", "Resets Jan 6 06:00", "4 h 37 min / 5 h", "Day 7 of 7", "Resets in 2 h 4 min", "1 day ago"], "English times: \(english)")
let said = Span.allCases.flatMap { s -> [String] in let r = makeReport(snap, span: s, only: nil, now: now); return [s.name, r.trend] + r.buckets.flatMap { [$0.label, $0.title] } }
    + Tool.allCases.map(\.name) + (cl!.limits + ag!.limits + cop!.limits + zc!.limits + [Limit(kind: .credits, used: 0), Limit(kind: .monthlyCredits, used: 0)]).map(\.label)
    + [QuotaProblem.signedOut, .noRecord, .failed, .noLimits].flatMap { p in Agent.allCases.map { p.text($0) } } + [costText(of: Usage(input: 5, unpriced: 5)), Words(BadData(what: "x")).text]
check(said.allSatisfy { $0.range(of: "\\p{Han}", options: .regularExpression) == nil }, "no Chinese left in English: \(said.filter { $0.range(of: "\\p{Han}", options: .regularExpression) != nil }.prefix(5))")
Speech.english = false
check(Language.system.isEnglish(preferred: ["zh-Hans-US", "en-US"]) == false && Language.system.isEnglish(preferred: ["zh-Hant-TW"]) == false && Language.system.isEnglish(preferred: ["en-US", "zh-Hans"]) && Language.system.isEnglish(preferred: ["fr-FR"]), "the system's first language decides")
check(!Language.zh.isEnglish(preferred: ["en-US"]) && Language.en.isEnglish(preferred: ["zh-Hans"]), "a chosen language wins")

// The engine, played by small shell scripts
func leftovers() throws -> Set<String> { Set(try FileManager.default.contentsOfDirectory(atPath: FileManager.default.temporaryDirectory.path).filter { $0.hasPrefix("TokenPanel-") }) }
let before = try leftovers()
let box = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
try FileManager.default.createDirectory(at: box, withIntermediateDirectories: true)
func fake(_ script: String) throws -> Engine {
    let f = box.appendingPathComponent(UUID().uuidString)
    try ("#!/bin/bash\n" + script).write(to: f, atomically: true, encoding: .utf8)
    try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: f.path)
    return Engine(binary: f, home: box)
}
func failure(_ e: Engine, limit: Double = 20) -> String { do { _ = try e.load(limit: limit); return "" } catch { return error.localizedDescription } }

let today = { let f = DateFormatter(); f.locale = Locale(identifier: "en_US_POSIX"); f.dateFormat = "yyyy-MM-dd"; return f.string(from: Date()) }()
let good = try fake("""
if [ "$1" = graph ]; then cat > "$5" <<< '{"contributions":[{"date":"\(today)","clients":[{"client":"claude","modelId":"m","tokens":{"input":5,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0},"cost":1,"messages":1}]}]}'
else echo '{"entries":[{"hour":"\(today) 00:00","input":5,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0,"messageCount":1,"cost":1}]}'; fi
""")
let loaded = try good.load()
check(loaded.days.count == 1 && loaded.hours.count == 1 && loaded.hours[0].tool == .claude, "a normal run")
check(loaded.last == nil, "the last 24 hours are counted only on request")
let conf = box.appendingPathComponent(".config/tokscale"), seen = box.appendingPathComponent("seen")
try FileManager.default.createDirectory(at: conf.appendingPathComponent("cache"), withIntermediateDirectories: true)
try Data("prices".utf8).write(to: conf.appendingPathComponent("cache/prices"))
try Data("mine".utf8).write(to: conf.appendingPathComponent("custom-pricing.json"))
let own = #"{"scanner":{"bucketTimezone":"Asia/Kuala_Lumpur","extraScanPaths":{"claude":["/x"]}},"modelAliases":{"a":"b"}}"#
try Data(own.utf8).write(to: conf.appendingPathComponent("settings.json"))
let dayly = try fake("""
[ -n "$TOKSCALE_CONFIG_DIR" ] && { cat "$TOKSCALE_CONFIG_DIR/settings.json"; echo; cat "$TOKSCALE_CONFIG_DIR/cache/prices" "$TOKSCALE_CONFIG_DIR/custom-pricing.json"; echo " $6 $7 $8 $9"; } > '\(seen.path)'
cat > "$5" <<< '{"contributions":[{"date":"2026-12-30","clients":[{"client":"claude","modelId":"m","tokens":{"input":5,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0},"cost":1,"messages":1}]}]}'
""")
let ld = try dayly.lastDay(now: at("2026-12-31 08:20"))
check(ld?.end == at("2026-12-31 17:00") && ld?.entries.count == 1 && ld?.entries[0].model == "m" && ld?.entries[0].start == at("2026-12-30 17:00"), "the last 24 hours are read")
let told = try String(contentsOf: seen, encoding: .utf8).split(separator: "\n")
let set = try JSONSerialization.jsonObject(with: Data(told[0].utf8)) as! [String: Any], scan = set["scanner"] as! [String: Any]
check(scan["bucketTimezone"] as? String == "Etc/GMT+9" && scan["extraScanPaths"] != nil && set["modelAliases"] != nil, "the other settings stay")
check(told[1] == "pricesmine --since 2026-12-30 --until 2026-12-30", "with the user's prices, for that day only: \(told[1])")
check(try String(contentsOf: conf.appendingPathComponent("settings.json"), encoding: .utf8) == own, "the user's settings are not touched")
check(FileManager.default.fileExists(atPath: conf.appendingPathComponent("cache/prices").path), "nor is the cache removed with the temporary folder")
try FileManager.default.removeItem(at: conf.appendingPathComponent("settings.json"))
check(try good.load(last: { true }).last?.entries.count == 1, "a report brings them along, even without settings")
check(try fake("if [ -n \"$TOKSCALE_CONFIG_DIR\" ]; then exit 1; fi; exec '\(good.binary.path)' \"$@\"").load(last: { true }).days.count == 1, "a failure there does not spoil the rest")
check(failure(try fake("head -c 3000000 /dev/zero | tr '\\0' x >&2; echo THE END >&2; exit 3")).hasSuffix("THE END"), "a long error is cut to its end")
check(failure(try fake("exit 0")) != "", "a run without a result is an error, not zero usage")

let port = Process(); port.executableURL = URL(fileURLWithPath: "/usr/bin/nc"); port.arguments = ["-kl", "127.0.0.1", "47613"]; try port.run()
Thread.sleep(forTimeInterval: 0.3)
let dial = "/usr/bin/nc -z -w 2 127.0.0.1 47613"
let probe = Process(); probe.executableURL = URL(fileURLWithPath: "/bin/bash"); probe.arguments = ["-c", dial]; try probe.run(); probe.waitUntilExit()
check(probe.terminationStatus == 0, "the test port answers without the block")
check(failure(try fake("if \(dial); then echo CONNECTED >&2; else echo blocked >&2; fi; exit 9")).hasSuffix("blocked"), "reports cannot reach the network")
port.terminate()

let mark = box.appendingPathComponent("pid")
let began = Date()
check(failure(try fake("trap '' TERM; echo $$ > '\(mark.path)'; while :; do sleep 0.2; done"), limit: 1).contains("已停止"), "a stuck run ends")
let pid = Int32((try String(contentsOf: mark, encoding: .utf8)).trimmingCharacters(in: .whitespacesAndNewlines))!
check(Date().timeIntervalSince(began) < 8 && kill(pid, 0) != 0, "and its process is gone")


func tool(_ name: String, _ script: String) throws -> Asker {
    let folder = box.appendingPathComponent(UUID().uuidString)
    try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    let f = folder.appendingPathComponent(name)
    try ("#!/bin/bash\n" + script).write(to: f, atomically: true, encoding: .utf8)
    try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: f.path)
    return Asker(finder: Finder(home: box, folders: [folder.path], app: { _ in nil }), seconds: 3)
}
let child = box.appendingPathComponent("child")
let stays = try tool("claude", "read a; read b; [[ $b == *get_usage* ]] || exit 1\ncat <<'E'\n\(usage)\nE\nsleep 60 & echo $! > '\(child.path)'; wait")
check(stays.found() == [.claude], "only installed tools are found")
func finding(_ a: Agent, home: URL, folders: [String] = [], apps: [String] = []) -> Finding {
    Finder(home: home, folders: folders, app: { apps.contains($0) ? URL(fileURLWithPath: "/Applications/X.app") : nil }).look(for: Kit.of(a))
}
let house = box.appendingPathComponent("house")
check(!finding(.zcode, home: house).installed && !finding(.zcode, home: house).leftover, "nothing there, nothing found")
try FileManager.default.createDirectory(at: house.appendingPathComponent(".zcode"), withIntermediateDirectories: true)
check(!finding(.zcode, home: house).leftover, "a bare folder proves nothing")
try FileManager.default.createDirectory(at: house.appendingPathComponent(".zcode/v2/logs"), withIntermediateDirectories: true)
check(finding(.zcode, home: house).leftover && !finding(.zcode, home: house).hasLimits, "a removed tool leaves its records")
check(finding(.zcode, home: house, apps: ["dev.zcode.app"]).hasLimits, "ZCode's app is enough: its log has the balance")
check(finding(.claude, home: house, apps: ["com.anthropic.claudefordesktop"]).needsProgram && !finding(.claude, home: house, apps: ["com.anthropic.claudefordesktop"]).hasLimits, "Claude's app alone cannot be asked")
check(finding(.claude, home: house, folders: stays.finder.folders).proofs.map(\.name) == ["命令行"], "what it was found by")
check(Finder(home: house, folders: [box.path], app: { _ in nil }).program("house") == nil, "a folder is no program")
check(Set(Kit.all.map(\.tool)).count == Kit.all.count && Set(Kit.all.compactMap(\.agent)) == Set(Agent.allCases), "every tool is listed once, and every limit has its tool")
let etc = box.appendingPathComponent("etc")
try FileManager.default.createDirectory(at: etc.appendingPathComponent("paths.d"), withIntermediateDirectories: true)
try "/usr/bin\n/usr/local/bin\n".write(to: etc.appendingPathComponent("paths"), atomically: true, encoding: .utf8)
try "/opt/some/bin\nrelative\n".write(to: etc.appendingPathComponent("paths.d/x"), atomically: true, encoding: .utf8)
for v in ["v9.1.0", "v22.3.0"] { try FileManager.default.createDirectory(at: house.appendingPathComponent(".nvm/versions/node/\(v)/bin"), withIntermediateDirectories: true) }
let usual = Finder.usualFolders(home: house.path, system: etc.path)
check(usual.contains("/opt/some/bin") && !usual.contains("relative") && usual.filter { $0 == "/usr/local/bin" }.count == 1, "the system's own folders, each once")
check(usual.filter { $0.contains(".nvm") }.map { $0.contains("v22") } == [true, false], "the newest Node first")
let asked = Date()
check(got(stays.ask(.claude))?.limits.first?.used == 0.53 && Date().timeIntervalSince(asked) < 3, "a program that keeps running is stopped once it has answered")
Thread.sleep(forTimeInterval: 0.3)
if let c = Int32(((try? String(contentsOf: child, encoding: .utf8)) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)) { check(kill(c, 0) != 0, "and so is what it started") }
check(why(try tool("codex", "exit 0").ask(.codex)) == .failed, "a program that quits at once")
check(why(try tool("agy", "sleep 60").ask(.antigravity)) == .failed, "a silent program is given up")
check(why(stays.ask(.zcode)) == .noRecord, "no ZCode log")
check(why(try tool("agy", "echo 'Error: Please sign in to view account usage' >&2; exit 1").ask(.antigravity)) == .signedOut, "a tool that says in words that nobody is signed in")
func openFiles() -> Int { (0..<400).filter { fcntl(Int32($0), F_GETFD) != -1 }.count }
let quick = try tool("codex", "echo '{\"id\":2,\"result\":{\"rateLimits\":{\"primary\":{\"usedPercent\":1,\"windowDurationMins\":300}}}}'")
_ = quick.ask(.codex); Thread.sleep(forTimeInterval: 0.2)
let open1 = openFiles(); for _ in 0..<10 { check(got(quick.ask(.codex)) != nil, "quick answer") }
Thread.sleep(forTimeInterval: 0.3); check(openFiles() <= open1, "no open files pile up: \(open1) -> \(openFiles())")

try FileManager.default.removeItem(at: mark)
let slow = try fake("trap '' TERM; echo $$ > '\(mark.path)'; while :; do sleep 0.2; done")
let ended = DispatchSemaphore(value: 0)
DispatchQueue.global().async { _ = failure(slow); ended.signal() }
while (try? String(contentsOf: mark, encoding: .utf8))?.contains("\n") != true { Thread.sleep(forTimeInterval: 0.05) }
Engine.stopAll()
check(ended.wait(timeout: .now() + 5) == .success, "quitting stops a running report")
check(failure(slow, limit: 2).contains("正在退出"), "and nothing new starts afterwards")
Engine.reopen()
let until = Date().addingTimeInterval(8)   // The installed app may be in the middle of a report of its own.
while try !leftovers().subtracting(before).isEmpty && Date() < until { Thread.sleep(forTimeInterval: 0.2) }
check(try leftovers().subtracting(before).isEmpty, "no temporary files stay")
let tmp = FileManager.default.temporaryDirectory, gone = Process()
gone.executableURL = URL(fileURLWithPath: "/usr/bin/true"); try gone.run(); gone.waitUntilExit()
let other = Process(); other.executableURL = URL(fileURLWithPath: "/bin/sleep"); other.arguments = ["20"]; try other.run()
let names = [gone.processIdentifier, getpid(), other.processIdentifier].map { "TokenPanel-\($0)-test" }
for n in names { try Data().write(to: tmp.appendingPathComponent(n)) }
let dead = tmp.appendingPathComponent(names[0] + "-folder")
try FileManager.default.createDirectory(at: dead, withIntermediateDirectories: true)
try FileManager.default.createSymbolicLink(at: dead.appendingPathComponent("cache"), withDestinationURL: conf.appendingPathComponent("cache"))
Engine.cleanUp()
check(names.map { FileManager.default.fileExists(atPath: tmp.appendingPathComponent($0).path) } == [false, false, true], "clean-up leaves a running copy's files alone")
check(!FileManager.default.fileExists(atPath: dead.path) && FileManager.default.fileExists(atPath: conf.appendingPathComponent("cache/prices").path), "and removes only the link to the cache")
other.terminate(); try FileManager.default.removeItem(at: tmp.appendingPathComponent(names[2]))

// Schedule
func early(_ updated: String, _ tried: String, _ end: String?, _ now: String) -> Bool { Schedule.early(updated: at(updated), tried: at(tried), hoursEnd: end.map(at), now: at(now)) }
check(early("2026-12-30 10:50", "2026-12-30 10:50", "2026-12-30 11:00", "2026-12-30 11:00") && !early("2026-12-30 10:50", "2026-12-30 10:50", "2026-12-30 11:00", "2026-12-30 10:59"), "the 24 hours are counted anew when an hour ends")
check(!early("2026-12-30 10:50", "2026-12-30 11:00", "2026-12-30 11:00", "2026-12-30 11:02"), "once, even if that fails")
check(!early("2026-12-30 10:50", "2026-12-30 10:50", nil, "2026-12-30 11:02"), "and not while nobody looks at them")
check(early("2026-12-29 23:50", "2026-12-29 23:50", nil, "2026-12-30 00:00") && !early("2026-12-29 23:50", "2026-12-30 00:00", nil, "2026-12-30 00:02"), "a new day likewise")
check(Schedule.autoInterval(visible: true, menuBar: "tokens", lowPower: false) == 900, "visible: every 15 minutes")
check(Schedule.autoInterval(visible: true, menuBar: "none", lowPower: false) == 900, "visible: every 15 minutes with only the icon")
check(Schedule.autoInterval(visible: false, menuBar: "tokens", lowPower: false) == 1800, "hidden with a figure: every 30 minutes")
check(Schedule.autoInterval(visible: false, menuBar: "cost", lowPower: false) == 1800, "hidden with cost: every 30 minutes")
check(Schedule.autoInterval(visible: false, menuBar: "none", lowPower: false) == nil, "hidden with only the icon: no automatic report")
check(Schedule.autoInterval(visible: true, menuBar: "tokens", lowPower: true) == 1800 && Schedule.autoInterval(visible: false, menuBar: "tokens", lowPower: true) == 3600, "low power doubles the interval")
check(Schedule.autoInterval(visible: false, menuBar: "none", lowPower: true) == nil, "low power does not start reports with only the icon")

check(Schedule.openUsage(age: nil, failed: false) == .full, "no figures yet: full speed")
check(Schedule.openUsage(age: 0, failed: false) == .skip && Schedule.openUsage(age: 120, failed: false) == .skip, "within two minutes: no report")
check(Schedule.openUsage(age: 120.1, failed: false) == .quiet && Schedule.openUsage(age: 900, failed: false) == .quiet, "within fifteen minutes: quiet")
check(Schedule.openUsage(age: 900.1, failed: false) == .full, "older: full speed")
check(Schedule.openUsage(age: 10, failed: true) == .skip && Schedule.openUsage(age: 10.1, failed: true) == .quiet, "after an error: wait ten seconds, then quiet")
check(Schedule.openUsage(age: 900.1, failed: true) == .full, "after an error: older figures at full speed")
check(Schedule.openQuota(age: nil) == .full, "no quota answer yet: full speed")
check(Schedule.openQuota(age: 300) == .skip && Schedule.openQuota(age: 300.1) == .quiet, "quota: five minutes")
check(Schedule.openQuota(age: 900) == .quiet && Schedule.openQuota(age: 900.1) == .full, "quota: fifteen minutes")

let shanghai = TimeZone(identifier: "Asia/Shanghai")!
let newYork = TimeZone(identifier: "America/New_York")!
check(Schedule.nextMidnight(after: real("2026-12-30T04:00:00Z"), zone: shanghai) == real("2026-12-30T16:00:00Z"), "midnight in the usage time zone")
check(Schedule.nextMidnight(after: real("2026-12-30T15:59:59Z"), zone: shanghai) == real("2026-12-30T16:00:00Z"), "just before midnight")
check(Schedule.nextMidnight(after: real("2026-12-30T16:00:00Z"), zone: shanghai) == real("2026-12-31T16:00:00Z"), "exactly at midnight: the next day")
check(Schedule.nextMidnight(after: real("2026-03-07T17:00:00Z"), zone: newYork) == real("2026-03-08T05:00:00Z"), "midnight across the spring change")
check(Schedule.nextMidnight(after: real("2026-03-08T16:00:00Z"), zone: newYork) == real("2026-03-09T04:00:00Z"), "midnight after the spring change")
check(Schedule.nextMidnight(after: real("2026-11-01T17:00:00Z"), zone: newYork) == real("2026-11-02T05:00:00Z"), "midnight after the autumn change")
check(Schedule.nextMidnight(after: real("2026-09-05T16:00:00Z"), zone: TimeZone(identifier: "America/Santiago")!) == real("2026-09-06T04:00:00Z"), "midnight skipped by the clock change")

let sNow = real("2026-12-30T12:00:00Z"), sLast = real("2026-12-30T11:45:00Z")
check(Schedule.nextWake(visible: true, menuBar: "none", lowPower: false, lastAttempt: sLast, now: sNow, zone: shanghai) == sNow.addingTimeInterval(60), "visible: wake in 60 seconds")
check(Schedule.nextWake(visible: false, menuBar: "none", lowPower: false, lastAttempt: sLast, now: sNow, zone: shanghai) == nil, "hidden with only the icon: no wake")
check(Schedule.nextWake(visible: false, menuBar: "tokens", lowPower: false, lastAttempt: sLast, now: sNow, zone: shanghai) == sLast.addingTimeInterval(1800), "hidden: wake at the report time")
let sStale = real("2026-12-30T11:00:00Z")
check(Schedule.nextWake(visible: false, menuBar: "tokens", lowPower: false, lastAttempt: sStale, now: sNow, zone: shanghai) == sNow.addingTimeInterval(1), "a missed report: as soon as possible, not before one second")
let sLate = real("2026-12-30T15:50:00Z"), sLateLast = real("2026-12-30T15:40:00Z")
check(Schedule.nextWake(visible: false, menuBar: "tokens", lowPower: false, lastAttempt: sLateLast, now: sLate, zone: shanghai) == real("2026-12-30T16:00:00Z"), "hidden: midnight comes first")
let sNoon = real("2026-12-30T12:00:00Z"), sHalf = real("2026-12-30T12:30:00Z")
check(Schedule.nextWake(visible: false, menuBar: "tokens", lowPower: true, lastAttempt: sNoon, now: sHalf, zone: shanghai) == real("2026-12-30T13:00:00Z"), "low power doubles the wait")

func late(_ next: String, _ now: String) -> Double { Schedule.tolerance(visible: false, next: real(next), now: real(now), zone: shanghai) }
check(late("2026-12-30T12:30:00Z", "2026-12-30T12:00:00Z") == 180, "a report may come a little late")
check(late("2026-12-30T16:00:00Z", "2026-12-30T15:30:00Z") == 10 && late("2026-12-30T15:59:00Z", "2026-12-30T15:29:00Z") == 70, "but not long after midnight")

// Quiet child processes
func priority(_ pid: Int32) -> Int32? {
    var info = proc_taskinfo()
    let n = proc_pidinfo(pid, PROC_PIDTASKINFO, 0, &info, Int32(MemoryLayout<proc_taskinfo>.size))
    return n == Int32(MemoryLayout<proc_taskinfo>.size) ? info.pti_priority : nil
}
func runningPriority(_ mark: URL, _ start: @escaping () -> Void) -> Int32? {
    let done = DispatchSemaphore(value: 0)
    DispatchQueue.global().async { start(); done.signal() }
    let until = Date().addingTimeInterval(3)
    var text = ""
    while Date() < until {
        text = (try? String(contentsOf: mark, encoding: .utf8))?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        if !text.isEmpty { break }
        Thread.sleep(forTimeInterval: 0.02)
    }
    let p = text.isEmpty ? nil : Int32(text).flatMap(priority)
    _ = done.wait(timeout: .now() + 5)
    return p
}
func enginePriority(_ pace: Pace) throws -> Int32? {
    let mark = box.appendingPathComponent(UUID().uuidString)
    let e = try fake("""
    if [ "$1" = graph ]; then
      echo $$ > '\(mark.path)'; sleep 1
      cat > "$5" <<< '{"contributions":[{"date":"\(today)","clients":[{"client":"claude","modelId":"m","tokens":{"input":5,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0},"cost":1,"messages":1}]}]}'
    else echo '{"entries":[{"hour":"\(today) 00:00","input":5,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0,"messageCount":1,"cost":1}]}'; fi
    """)
    return runningPriority(mark) { _ = try? e.load(pace: pace) }
}
func askPriority(_ pace: Pace) throws -> Int32? {
    let mark = box.appendingPathComponent(UUID().uuidString)
    let a = try tool("codex", """
    echo $$ > '\(mark.path)'
    sleep 1
    echo '{"id":2,"result":{"rateLimits":{"primary":{"usedPercent":1,"windowDurationMins":300}}}}'
    sleep 60
    """)
    return runningPriority(mark) { _ = a.ask(.codex, pace: pace) }
}
let engineQuiet = try enginePriority(Pace(quiet: true)), engineFull = try enginePriority(Pace(quiet: false))
check(engineQuiet != nil && engineFull != nil && engineQuiet! < engineFull!, "a quiet report runs at background priority (\(String(describing: engineQuiet)) < \(String(describing: engineFull)))")
let askQuiet = try askPriority(Pace(quiet: true)), askFull = try askPriority(Pace(quiet: false))
check(askQuiet != nil && askFull != nil && askQuiet! < askFull!, "a quiet quota query runs at background priority (\(String(describing: askQuiet)) < \(String(describing: askFull)))")

// A slow program and the one it started speed up when somebody waits.
let hurryMark = box.appendingPathComponent("hurry"), slowOne = Pace(quiet: true)
let twoPrograms = try tool("codex", """
sh -c 'echo $$ > "\(hurryMark.path)"; sleep 2; :' &
wait
echo '{"id":2,"result":{"rateLimits":{"primary":{"usedPercent":1,"windowDurationMins":300}}}}'
sleep 60
""")
var slowly: Int32?, fast: Int32?
let waiting = DispatchSemaphore(value: 0)
DispatchQueue.global().async { _ = twoPrograms.ask(.codex, pace: slowOne); waiting.signal() }
for _ in 0..<100 where slowly == nil {
    Thread.sleep(forTimeInterval: 0.02)
    slowly = (try? String(contentsOf: hurryMark, encoding: .utf8)).flatMap { Int32($0.trimmingCharacters(in: .whitespacesAndNewlines)) }.flatMap(priority)
}
slowOne.hurry()
fast = (try? String(contentsOf: hurryMark, encoding: .utf8)).flatMap { Int32($0.trimmingCharacters(in: .whitespacesAndNewlines)) }.flatMap(priority)
waiting.wait()
check(slowly != nil && fast != nil && slowly! < fast!, "hurry reaches what the program started (\(String(describing: slowly)) -> \(String(describing: fast)))")
check(!slowOne.quiet, "and the programs that follow run at full speed")

try FileManager.default.removeItem(at: box)

print("\(passed) passed, \(failed) failed")
exit(failed == 0 ? 0 : 1)
