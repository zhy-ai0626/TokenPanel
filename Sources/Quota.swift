import Foundation

// What each tool's plan still allows. Wherever a tool can be asked, its own program does the asking with its own
// sign-in: this app never reads a token, a cookie or the keychain of another program.

enum Agent: String, CaseIterable {
    case claude, codex, antigravity, copilot, zcode, workbuddy

    var name: String {
        switch self {
        case .claude: "Claude Code"
        case .codex: "Codex"
        case .antigravity: "Antigravity"
        case .copilot: "Copilot"
        case .zcode: "ZCode"
        case .workbuddy: "WorkBuddy"
        }
    }
    /// Its command line program answers for it. The others leave a record or have a website.
    var asksProgram: Bool { self != .zcode && self != .workbuddy }
    var signIn: String? {
        switch self {
        case .claude: "claude auth login"
        case .codex: "codex login"
        case .antigravity: "agy login"
        case .copilot: "copilot login"
        case .zcode, .workbuddy: nil
        }
    }
}

struct Limit: Equatable {
    enum Kind: Equatable {
        case window, credits, monthlyCredits, monthlyRequests
        case model(String)
    }
    var kind: Kind
    /// Models that share this limit, where a tool has several sets.
    var group: String?
    /// Share used, 0 to 1.
    var used: Double
    /// Amount left, for tools that count credits or tokens.
    var left: Double?
    var resets: Date?
    /// Seconds from one reset to the next, where it is known.
    var length: Double?

    var label: String {
        switch kind {
        case .window: windowName(minutes: Int(((length ?? 0) / 60).rounded()))
        case .credits: L("积分", "Credits")
        case .monthlyCredits: L("本月积分", "Credits this month")
        case .monthlyRequests: L("本月请求", "Requests this month")
        case .model(let name): name
        }
    }
    /// Share of the period that is over, 0 to 1. nil when the period is unknown, has ended or has not begun.
    func passed(_ now: Date) -> Double? {
        guard let resets, let length, length > 0, resets > now else { return nil }
        let left = resets.timeIntervalSince(now) / length
        return left > 1.02 ? nil : max(0, 1 - left)   // A little over: two clocks never agree exactly.
    }
    /// Where in its period this limit is: "23 分钟 / 5 小时", or "第 7 天（共 7 天）" for long ones.
    func place(_ now: Date) -> String? {
        guard let part = passed(now), let length else { return nil }
        let days = Int((length / 86400).rounded())
        if days > 1 {
            let day = min(days, Int(part * length / 86400) + 1)
            return L("第 \(day) 天（共 \(days) 天）", "Day \(day) of \(days)")
        }
        let m = Int(part * length / 60)
        let gone = m < 60 ? L("\(m) 分钟", "\(m) min") : m % 60 == 0 ? L("\(m / 60) 小时", "\(m / 60) h") : L("\(m / 60) 小时 \(m % 60) 分", "\(m / 60) h \(m % 60) min")
        let whole = Int((length / 60).rounded())   // ZCode's day ends at 23:59:59.
        return gone + " / " + (Speech.english && whole % 60 == 0 && whole < 1440 ? "\(whole / 60) h" : windowName(minutes: whole))
    }
}

struct Quota: Equatable {
    var limits: [Limit]
    var plan: String?
    var seen: Date
}

enum QuotaProblem: Error, Equatable {
    case signedOut, noRecord, failed, noLimits
    case said(Words)

    func text(_ a: Agent) -> String {
        switch self {
        case .signedOut: a == .workbuddy ? L("登录后显示剩余积分", "Sign in to see the credits left") : L("命令行版没有登录", "Command line not signed in")
        case .noRecord: L("在 ZCode 里打开一次用量，才有数字", "Open the usage page in ZCode once to get figures")
        case .failed: L("这次没有读到", "Could not be read this time")
        case .noLimits: L("当前登录方式没有额度限制", "This kind of sign-in has no limits")
        case .said(let s): s.text
        }
    }
}

// MARK: - Reading the answers

private func number(_ v: Any?) -> Double? {
    if let n = v as? NSNumber { return n.doubleValue.isFinite ? n.doubleValue : nil }
    return (v as? String).flatMap(Double.init).flatMap { $0.isFinite ? $0 : nil }
}

private func date(_ v: Any?) -> Date? {
    if let n = v as? NSNumber { return n.doubleValue > 0 ? Date(timeIntervalSince1970: n.doubleValue) : nil }
    guard let s = v as? String else { return nil }
    let f = ISO8601DateFormatter(); f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
    guard let d = f.date(from: s) ?? ISO8601DateFormatter().date(from: s), d.timeIntervalSince1970 > 0 else { return nil }
    return d
}

private func object(_ d: some DataProtocol) -> [String: Any]? { (try? JSONSerialization.jsonObject(with: Data(d))) as? [String: Any] }

private func share(_ v: Double) -> Double { min(1, max(0, v)) }

/// 100% only when nothing is left, 0% only when nothing is used.
func percentText(_ used: Double) -> String {
    used >= 1 ? "100%" : used <= 0 ? "0%" : used < 0.005 ? "<1%" : "\(min(99, Int((used * 100).rounded())))%"
}

func windowName(minutes m: Int) -> String {
    m % 1440 == 0 && m > 1440 ? L("\(m / 1440) 天", "\(m / 1440) days") : m == 1440 ? L("1 天", "1 day")
        : m % 60 == 0 ? L("\(m / 60) 小时", m == 60 ? "1 hour" : "\(m / 60) hours") : L("\(m) 分钟", "\(m) min")
}

/// Claude Code's reply to `get_usage`; nil until it has arrived.
func readClaude(_ out: Data, now: Date) -> Result<Quota, QuotaProblem>? {
    var plan: String?, signedOut = false
    for line in out.split(separator: 10) {
        guard let r = object(line)?["response"] as? [String: Any] else { continue }
        let body = r["response"] as? [String: Any]
        if r["request_id"] as? String == "start", let a = body?["account"] as? [String: Any] {
            plan = (a["subscriptionType"] as? String)?.replacingOccurrences(of: "Claude ", with: "")
            signedOut = a["tokenSource"] as? String == "none" && a["apiKeySource"] == nil
        }
        guard r["request_id"] as? String == "usage" else { continue }
        guard let body else { return .failure(.failed) }
        if body["rate_limits_available"] as? Bool == false { return .failure(signedOut ? .signedOut : .noLimits) }
        guard let all = body["rate_limits"] as? [String: Any] else { return .failure(.failed) }
        var limits: [Limit] = []
        for (key, length) in [("five_hour", 5 * 3600.0), ("seven_day", 7 * 86400.0)] {
            guard let w = all[key] as? [String: Any], let used = number(w["utilization"]) else { continue }
            limits.append(Limit(kind: .window, used: share(used / 100), resets: date(w["resets_at"]), length: length))
        }
        // Weekly limits of single models.
        for l in all["limits"] as? [[String: Any]] ?? [] where l["group"] as? String == "weekly" {
            guard let m = (l["scope"] as? [String: Any])?["model"] as? [String: Any], let name = m["display_name"] as? String,
                  let used = number(l["percent"]) else { continue }
            limits.append(Limit(kind: .window, group: name, used: share(used / 100), resets: date(l["resets_at"]), length: 7 * 86400))
        }
        return limits.isEmpty ? .failure(.failed) : .success(Quota(limits: limits, plan: plan, seen: now))
    }
    return nil
}

/// `agy usage --json`.
func readAntigravity(_ out: Data, now: Date) -> Result<Quota, QuotaProblem>? {
    guard let j = object(out) else { return nil }
    let data = (j["command"] as? [String: Any])?["data"] as? [String: Any]
    guard let groups = (data ?? j)["groups"] as? [[String: Any]] else { return .failure(.failed) }
    var limits: [Limit] = []
    for g in groups {
        let name = (g["name"] as? String ?? "").replacingOccurrences(of: " models", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: " and ", with: "/")
        let windows = (g["buckets"] as? [[String: Any]] ?? []).compactMap { b -> Limit? in
            guard let left = number(b["remaining_fraction"]), b["disabled"] as? Bool != true else { return nil }
            let w = b["window"] as? String ?? "", length = ["5h": 5 * 3600.0, "weekly": 7 * 86400.0][w]
            return Limit(kind: length == nil ? .model(w) : .window, group: name, used: share(1 - left), resets: date(b["reset_time"]), length: length)
        }
        limits += windows.filter { $0.length == 5 * 3600 } + windows.filter { $0.length != 5 * 3600 }
    }
    return limits.isEmpty ? .failure(.failed) : .success(Quota(limits: limits, plan: nil, seen: now))
}

/// Codex's `account/rateLimits/read`, one JSON message per line.
func readCodex(_ out: Data, now: Date) -> Result<Quota, QuotaProblem>? {
    for line in out.split(separator: 10) {
        guard let j = object(line), j["id"] as? Int == 2 else { continue }
        guard let r = (j["result"] as? [String: Any])?["rateLimits"] as? [String: Any] else {
            let said = ((j["error"] as? [String: Any])?["message"] as? String ?? "").lowercased()
            if said.contains("chatgpt auth") { return .failure(.noLimits) }   // Signed in with an API key.
            return .failure(said.contains("auth") || said.contains("log in") || said.contains("login") ? .signedOut : .failed)
        }
        let limits = ["primary", "secondary"].compactMap { r[$0] as? [String: Any] }.compactMap { w -> Limit? in
            guard let used = number(w["usedPercent"]), let m = number(w["windowDurationMins"]) else { return nil }
            return Limit(kind: .window, used: share(used / 100), resets: date(w["resetsAt"]), length: m * 60)
        }
        return limits.isEmpty ? .failure(.noLimits) : .success(Quota(limits: limits, plan: (r["planType"] as? String)?.capitalized, seen: now))
    }
    return nil
}

/// Copilot's `account.getQuota`, one message behind a Content-Length header.
func readCopilot(_ out: Data, now: Date) -> Result<Quota, QuotaProblem>? {
    var rest = out[...]
    while let head = rest.range(of: Data("\r\n\r\n".utf8)) {
        let fields = String(decoding: rest[rest.startIndex..<head.lowerBound], as: UTF8.self).lowercased().components(separatedBy: "\r\n")
        guard let n = fields.first(where: { $0.hasPrefix("content-length:") }).flatMap({ Int($0.dropFirst(15).trimmingCharacters(in: .whitespaces)) }),
              n >= 0, rest.distance(from: head.upperBound, to: rest.endIndex) >= n else { return nil }
        let end = rest.index(head.upperBound, offsetBy: n), j = object(rest[head.upperBound..<end])
        rest = rest[end...]
        guard let j, j["id"] as? Int == 1 else { continue }
        guard let all = (j["result"] as? [String: Any])?["quotaSnapshots"] as? [String: [String: Any]] else {
            let said = ((j["error"] as? [String: Any])?["message"] as? String ?? "").lowercased()
            return .failure(said.contains("auth") || said.contains("log") ? .signedOut : .failed)
        }
        // Completions are the editor's typing help, which has a separate allowance.
        let limits = ["premium_interactions", "chat"].compactMap { key -> Limit? in
            // `hasQuota` is false once everything is used, so it says nothing about whether there is a limit.
            guard let q = all[key], q["isUnlimitedEntitlement"] as? Bool != true,
                  let total = number(q["entitlementRequests"]), total > 0, let used = number(q["usedRequests"]) else { return nil }
            let part = number(q["remainingPercentage"]).map { 1 - $0 / 100 } ?? used / total
            let resets = date(q["resetDate"])
            return Limit(kind: q["tokenBasedBilling"] as? Bool == true ? .monthlyCredits : .monthlyRequests, used: share(part), left: max(0, total - used), resets: resets,
                         length: resets.flatMap { d in wallClock.date(byAdding: .month, value: -1, to: d).map { d.timeIntervalSince($0) } })
        }
        return limits.isEmpty ? .failure(.noLimits) : .success(Quota(limits: Array(limits.prefix(1)), plan: nil, seen: now))
    }
    return nil
}

/// The last balance ZCode wrote to its log.
func readZCode(line: String) -> Quota? {
    guard line.contains("billing/balance"), let brace = line.firstIndex(of: "{"),
          let j = object(Data(line[brace...].utf8)), let data = (j["payload"] as? [String: Any])?["data"] as? [String: Any],
          let seen = date(data["server_time"]) else { return nil }
    var limits: [Limit] = [], totals: [String: (Double, Double)] = [:]
    for b in data["balances"] as? [[String: Any]] ?? [] {
        guard let name = b["show_name"] as? String, let total = number(b["total_units"]), total > 0, let left = number(b["remaining_units"]) else { continue }
        let sum = (totals[name]?.0 ?? 0) + total, rest = (totals[name]?.1 ?? 0) + max(0, left)
        totals[name] = (sum, rest)
        let from = date(b["period_start"]), to = date(b["period_end"])
        let l = Limit(kind: .model(name), used: share(1 - rest / sum), left: rest, resets: to, length: from.flatMap { a in to.map { $0.timeIntervalSince(a) } })
        if let i = limits.firstIndex(where: { $0.kind == .model(name) }) { limits[i] = l } else { limits.append(l) }
    }
    let plan = ((data["plans"] as? [[String: Any]])?.first?["name"] as? String)?.replacingOccurrences(of: "ZCode ", with: "")
    return limits.isEmpty ? nil : Quota(limits: limits, plan: plan, seen: seen)
}

func latestZCode(in folder: URL) -> Quota? {
    let files = ((try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)) ?? [])
        .filter { $0.pathExtension == "log" }.sorted { $0.lastPathComponent > $1.lastPathComponent }.prefix(14)
    let mark = Data("billing/balance".utf8)
    for f in files {
        guard let d = try? Data(contentsOf: f, options: .mappedIfSafe) else { continue }
        for line in d.split(separator: 10).reversed() where line.range(of: mark) != nil {
            if let q = readZCode(line: String(decoding: line, as: UTF8.self)) { return q }
        }
    }
    return nil
}

/// WorkBuddy's credit summary.
func readWorkBuddy(status: Int, body: Data, now: Date) -> Result<Quota, QuotaProblem> {
    if status == 401 { return .failure(.signedOut) }
    guard status == 200, let j = object(body), let data = j["data"] as? [String: Any], let packages = data["Packages"] as? [[String: Any]], !packages.isEmpty else { return .failure(.failed) }
    var total = 0.0, left = 0.0
    for p in packages {
        total += max(0, number(p["CycleTotalCapacity"]) ?? 0); left += max(0, number(p["CycleRemainCapacity"]) ?? 0)
    }
    let name = data["SubscriptionPackageName"] as? String
    return .success(Quota(limits: [Limit(kind: .credits, used: total > 0 ? share(1 - left / total) : 1, left: left)], plan: name?.isEmpty == false ? name : nil, seen: now))
}

// MARK: - Asking

struct Asker {
    var finder = Finder()
    var seconds = 45.0
    private var home: URL { finder.home }
    private var folders: [String] { finder.folders }

    func program(_ a: Agent) -> URL? { a.asksProgram ? Kit.of(a).command.flatMap(finder.program) : nil }

    /// Tools on this Mac whose limits can be shown.
    func found() -> [Agent] { finder.look().filter(\.hasLimits).compactMap(\.kit.agent) }

    /// Blocks until the tool has answered; call it off the main thread. WorkBuddy is asked by WorkBuddy.swift.
    func ask(_ a: Agent, pace: Pace = Pace()) -> Result<Quota, QuotaProblem> {
        func lines(_ all: [String]) -> Data { Data((all.joined(separator: "\n") + "\n").utf8) }
        let now = Date()
        switch a {
        case .claude:
            // No prompt is sent, so this uses no tokens. Safe mode and no tools: no hooks, plugins or project files.
            return talk(a, ["--print", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--safe-mode", "--no-session-persistence", "--tools", ""],
                        say: lines([#"{"type":"control_request","request_id":"start","request":{"subtype":"initialize"}}"#,
                                    #"{"type":"control_request","request_id":"usage","request":{"subtype":"get_usage"}}"#]), pace: pace) { readClaude($0, now: now) }
        case .antigravity:
            return talk(a, ["usage", "--json"], say: nil, pace: pace) { readAntigravity($0, now: now) }
        case .codex:
            let live = talk(a, ["app-server"], say: lines([
                #"{"id":1,"method":"initialize","params":{"clientInfo":{"name":"tokenpanel","title":"TokenPanel","version":"1"}}}"#,
                #"{"method":"initialized"}"#, #"{"id":2,"method":"account/rateLimits/read"}"#]), pace: pace) { readCodex($0, now: now) }
            // Codex also writes its limits to its session files, which helps without a network.
            if case .failure(.failed) = live, let old = latestCodexRecord(in: home.appendingPathComponent(".codex/sessions")) { return .success(old) }
            return live
        case .copilot:
            let m = #"{"jsonrpc":"2.0","id":1,"method":"account.getQuota","params":{}}"#
            return talk(a, ["--headless", "--no-auto-update", "--log-level", "error", "--stdio"], say: Data("Content-Length: \(m.utf8.count)\r\n\r\n\(m)".utf8), pace: pace) { readCopilot($0, now: now) }
        case .zcode:
            return latestZCode(in: home.appendingPathComponent(".zcode/v2/logs")).map { .success($0) } ?? .failure(.noRecord)
        case .workbuddy:
            return .failure(.signedOut)
        }
    }

    /// Starts the program, says one thing, and stops it once `read` has an answer.
    private func talk(_ a: Agent, _ args: [String], say: Data?, pace: Pace, read: @escaping (Data) -> Result<Quota, QuotaProblem>?) -> Result<Quota, QuotaProblem> {
        guard let binary = program(a) else { return .failure(.failed) }
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(Engine.scratchName())
        guard (try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)) != nil else { return .failure(.failed) }
        defer { try? FileManager.default.removeItem(at: folder) }
        let p = Process(), out = Pipe(), input = Pipe()
        // A tool that wants a sign-in must not open the browser by itself.
        p.executableURL = URL(fileURLWithPath: "/usr/bin/sandbox-exec")
        p.arguments = ["-p", "(version 1)(allow default)(deny appleevent-send)(deny lsopen)", binary.path] + args
        p.currentDirectoryURL = folder
        p.environment = environment(binary)
        p.standardOutput = out
        let errFile = folder.appendingPathComponent("err")
        FileManager.default.createFile(atPath: errFile.path, contents: nil)
        let err = try? FileHandle(forWritingTo: errFile)
        defer { try? err?.close() }
        p.standardError = err ?? FileHandle.nullDevice
        if say == nil { p.standardInput = FileHandle.nullDevice } else { p.standardInput = input }
        guard (try? Engine.launch(p, pace)) != nil else { return .failure(.failed) }
        defer { pace.ended(p); Engine.stop(p) }

        final class Box: @unchecked Sendable { var answer: Result<Quota, QuotaProblem>?; var all = Data() }
        let box = Box(), done = DispatchSemaphore(value: 0), reader = out.fileHandleForReading
        Thread.detachNewThread {
            defer { try? reader.close() }
            var all = Data()
            while true {
                let part = reader.availableData   // Empty at the end of the output.
                all.append(part)
                if let r = read(all) { box.answer = r; break }
                if part.isEmpty || all.count > 4_000_000 { break }
            }
            box.all = all
            done.signal()
        }
        if let say {
            let h = input.fileHandleForWriting
            _ = fcntl(h.fileDescriptor, F_SETNOSIGPIPE, 1)   // A program that quits early must not take this app with it.
            try? h.write(contentsOf: say)
        }
        guard done.wait(timeout: .now() + (pace.quiet ? 120 : seconds)) == .success else { return .failure(.failed) }
        try? input.fileHandleForWriting.close()
        if let r = box.answer, r != .failure(.failed) { return r }
        // Some tools say in plain words that nobody is signed in.
        let said = String(decoding: box.all.prefix(20_000) + ((try? Data(contentsOf: errFile)) ?? Data()).prefix(20_000), as: UTF8.self).lowercased()
        return .failure(["please sign in", "not signed in", "not logged in", "please log in"].contains { said.contains($0) } ? .signedOut : .failed)
    }

    private func environment(_ binary: URL) -> [String: String] {
        let mine = ProcessInfo.processInfo.environment
        var e = ["HOME": home.path, "PATH": ([binary.deletingLastPathComponent().path] + folders + ["/usr/bin", "/bin", "/usr/sbin", "/sbin"]).joined(separator: ":"),
                 "LANG": "en_US.UTF-8", "NO_COLOR": "1", "DISABLE_AUTOUPDATER": "1", "AGY_CLI_DISABLE_AUTO_UPDATE": "true"]
        for k in ["USER", "LOGNAME", "TMPDIR"] { e[k] = mine[k] }
        // These programs do not look at the system's proxy settings, so they are told.
        if let s = CFNetworkCopySystemProxySettings()?.takeRetainedValue() as? [String: Any], s["HTTPSEnable"] as? Int == 1,
           let host = s["HTTPSProxy"] as? String, let port = s["HTTPSPort"] as? Int {
            for k in ["HTTPS_PROXY", "https_proxy", "HTTP_PROXY", "http_proxy"] { e[k] = "http://\(host):\(port)" }
            e["NO_PROXY"] = "localhost,127.0.0.1,::1"
        }
        return e
    }
}
