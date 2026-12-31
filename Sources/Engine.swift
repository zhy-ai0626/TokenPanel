import Foundation

struct EngineError: Spoken { var words: Words }

/// How hard a piece of work may push. Quiet work stays on the efficiency cores, which takes about three times as long
/// and an eighth of the energy; it can be told to hurry once somebody waits for it.
final class Pace: @unchecked Sendable {
    private let lock = NSLock()
    private var slow: Bool
    private var programs: Set<pid_t> = []
    init(quiet: Bool = false) { slow = quiet }

    var quiet: Bool { lock.lock(); defer { lock.unlock() }; return slow }

    func started(_ p: Process) {
        lock.lock(); defer { lock.unlock() }
        guard slow else { return }
        programs.insert(p.processIdentifier)
        // Not Process.qualityOfService, which cannot be raised again later. What the program starts inherits this.
        setpriority(PRIO_DARWIN_PROCESS, id_t(p.processIdentifier), PRIO_DARWIN_BG)
    }
    func ended(_ p: Process) { lock.lock(); programs.remove(p.processIdentifier); lock.unlock() }

    func hurry() {
        lock.lock(); defer { lock.unlock() }
        slow = false
        for group in programs {
            var all = [pid_t](repeating: 0, count: 256)
            let n = proc_listpgrppids(group, &all, Int32(all.count * MemoryLayout<pid_t>.size))
            for p in all.prefix(max(0, Int(n))) + [group] where p > 0 { setpriority(PRIO_DARWIN_PROCESS, id_t(p), 0) }
        }
        programs = []
    }
}

/// Runs the bundled tokscale. Reports run with every network call blocked by macOS, so nothing can be uploaded.
struct Engine {
    var binary: URL
    var home = FileManager.default.homeDirectoryForCurrentUser

    static func bundled() -> Engine? {
        // The variable is only for the check programs in scripts/, which have no engine inside.
        let inside = Bundle.main.resourceURL?.appendingPathComponent("engine/tokscale")
        let given = ProcessInfo.processInfo.environment["TOKENPANEL_ENGINE"].map { URL(fileURLWithPath: $0) }
        return [inside, given].compactMap { $0 }.first { FileManager.default.isExecutableFile(atPath: $0.path) }.map { Engine(binary: $0) }
    }

    /// tokscale files usage under the time zone in its settings, so "today" follows that zone.
    var zone: TimeZone {
        struct Settings: Decodable { struct Scanner: Decodable { var bucketTimezone: String? }; var scanner: Scanner? }
        let file = home.appendingPathComponent(".config/tokscale/settings.json")
        if let d = try? Data(contentsOf: file), let s = try? JSONDecoder().decode(Settings.self, from: d),
           let name = s.scanner?.bucketTimezone, let zone = TimeZone(identifier: name) { return zone }
        return .current
    }

    /// No network, and no asking other programs to do it: no Apple events, no opening of links or apps.
    static let offlineRules = "(version 1)(allow default)(deny network*)(deny appleevent-send)(deny lsopen)"

    private static let lock = NSLock()
    private static var running: Set<Process> = []
    private static var quitting = false

    static func scratchName() -> String { "TokenPanel-\(getpid())-\(UUID().uuidString)" }

    /// Removes what a report left behind when the app quit in the middle of it: this process's files and those of
    /// processes that are gone. Another copy that is still counting keeps its own.
    static func cleanUp() {
        let folder = FileManager.default.temporaryDirectory
        for name in (try? FileManager.default.contentsOfDirectory(atPath: folder.path)) ?? [] where name.hasPrefix("TokenPanel-") {
            let owner = Int32(name.split(separator: "-").dropFirst().first ?? "") ?? 0
            if owner > 0 && owner != getpid() && kill(owner, 0) == 0 { continue }
            try? FileManager.default.removeItem(at: folder.appendingPathComponent(name))
        }
    }

    /// Called when the app quits, so that nothing keeps running without it.
    static func stopAll() {
        lock.lock(); defer { lock.unlock() }
        quitting = true
        for p in running where p.isRunning { signal(p, SIGKILL) }
    }

    /// Every program starts here, so that none can slip in while the app is quitting.
    static func launch(_ p: Process, _ pace: Pace) throws {
        lock.lock(); defer { lock.unlock() }
        if quitting { throw EngineError(words: Words("App 正在退出。", "The app is quitting.")) }
        try p.run()
        running.insert(p); pace.started(p)
    }

    /// Only for tests, which go on after trying `stopAll`.
    static func reopen() { lock.lock(); quitting = false; lock.unlock() }

    /// Ends a program and those it started: Process gives each one a group of its own.
    static func stop(_ p: Process) {
        signal(p, SIGTERM)
        let until = Date().addingTimeInterval(2)
        while p.isRunning && Date() < until { Thread.sleep(forTimeInterval: 0.05) }
        signal(p, SIGKILL)
        lock.lock(); running.remove(p); lock.unlock()
    }

    private static func signal(_ p: Process, _ s: Int32) {
        // The group can outlive the program itself.
        if kill(-p.processIdentifier, s) != 0 && p.isRunning { kill(p.processIdentifier, s) }
    }

    @discardableResult
    private func run(_ args: [String], online: Bool = false, seconds: Double = 90, pace: Pace = Pace(), settings: URL? = nil) throws -> Data {
        let p = Process()
        if let settings { p.environment = ProcessInfo.processInfo.environment.merging(["TOKSCALE_CONFIG_DIR": settings.path]) { $1 } }
        if online {
            p.executableURL = binary
            p.arguments = args
        } else {
            p.executableURL = URL(fileURLWithPath: "/usr/bin/sandbox-exec")
            p.arguments = ["-p", Engine.offlineRules, binary.path] + args
        }
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(Engine.scratchName())
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        // Output goes to files: a full pipe would block the engine.
        let outFile = folder.appendingPathComponent("out"), errFile = folder.appendingPathComponent("err")
        for f in [outFile, errFile] { FileManager.default.createFile(atPath: f.path, contents: nil) }
        let out = try FileHandle(forWritingTo: outFile), err = try FileHandle(forWritingTo: errFile)
        defer { try? out.close(); try? err.close() }
        p.standardOutput = out; p.standardError = err; p.standardInput = FileHandle.nullDevice
        p.currentDirectoryURL = folder
        let done = DispatchSemaphore(value: 0)
        p.terminationHandler = { _ in done.signal() }
        try Engine.launch(p, pace)
        defer { pace.ended(p); Engine.lock.lock(); Engine.running.remove(p); Engine.lock.unlock() }
        if done.wait(timeout: .now() + max(1, seconds)) == .timedOut {
            p.terminate()
            if done.wait(timeout: .now() + 2) == .timedOut { kill(p.processIdentifier, SIGKILL); done.wait() }
            throw EngineError(words: Words("统计超过 \(Int(max(1, seconds))) 秒没有完成，已停止。", "The report was stopped: it took more than \(Int(max(1, seconds))) seconds."))
        }
        guard p.terminationStatus == 0 else {
            let h = try? FileHandle(forReadingFrom: errFile)
            let size = (try? h?.seekToEnd()) ?? 0
            try? h?.seek(toOffset: size > 600 ? size - 600 : 0)
            let text = String(decoding: (try? h?.readToEnd()) ?? Data(), as: UTF8.self)
            let said = text.trimmingCharacters(in: .whitespacesAndNewlines)
            throw EngineError(words: Words("统计程序出错（\(p.terminationStatus)）：" + said, "The counting program failed (\(p.terminationStatus)): " + said))
        }
        return try Data(contentsOf: outFile)
    }

    /// Reads all usage. Blocks for a few seconds; call it off the main thread.
    func load(now: Date = Date(), limit: Double = 120, pace: Pace = Pace(), last: () -> Bool = { false }) throws -> Snapshot {
        // This clock stops while the Mac sleeps, like the waiting for each program.
        let deadline = ProcessInfo.processInfo.systemUptime + (pace.quiet ? 300 : limit)
        func left() -> Double { deadline - ProcessInfo.processInfo.systemUptime }
        let graph = FileManager.default.temporaryDirectory.appendingPathComponent(Engine.scratchName() + ".json")
        defer { try? FileManager.default.removeItem(at: graph) }
        try run(["graph", "--offline", "--no-spinner", "--output", graph.path], seconds: left(), pace: pace)
        let data = try Data(contentsOf: graph)
        var snap = Snapshot(days: try readDays(data), updated: now)

        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX"); f.timeZone = wallClock.timeZone; f.dateFormat = "yyyy-MM-dd"
        let since = f.string(from: wallTime(now, in: zone).addingTimeInterval(-86400))
        let withoutPrice = try modelsWithoutPrice(data)
        let recent = Set(try clientNames(data).filter { $0.date >= since }.map(\.client)).sorted()
        for client in recent {
            let hours = try run(["hourly", "--json", "--offline", "--no-spinner", "--since", since, "-c", client], seconds: left(), pace: pace)
            snap.hours += try readHours(hours, client: client, withoutPrice: withoutPrice)
        }
        if last() { snap.last = try? lastDay(now: now, limit: left(), pace: pace) }   // The rest is good without it.
        return snap
    }

    /// The last 24 hours by model; nil where they cannot be had.
    func lastDay(now: Date = Date(), limit: Double = 60, pace: Pace = Pace()) throws -> LastDay? {
        guard let w = LastDay.window(now, in: zone) else { return nil }
        // The user's settings with the other time zone, in a folder of our own. Everything else there (prices, caches, other tools' data) is linked.
        let files = FileManager.default, own = home.appendingPathComponent(".config/tokscale")
        let folder = files.temporaryDirectory.appendingPathComponent(Engine.scratchName())
        try files.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? files.removeItem(at: folder) }
        var settings = (try? Data(contentsOf: own.appendingPathComponent("settings.json"))).flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: Any] } ?? [:]
        settings["scanner"] = (settings["scanner"] as? [String: Any] ?? [:]).merging(["bucketTimezone": w.zone]) { $1 }
        try JSONSerialization.data(withJSONObject: settings).write(to: folder.appendingPathComponent("settings.json"))
        for name in (try? files.contentsOfDirectory(atPath: own.path)) ?? [] where !["settings.json", ".settings.lock"].contains(name) {
            try files.createSymbolicLink(at: folder.appendingPathComponent(name), withDestinationURL: own.appendingPathComponent(name))
        }

        let graph = folder.appendingPathComponent("graph.json")
        try run(["graph", "--offline", "--no-spinner", "--output", graph.path, "--since", w.date, "--until", w.date], seconds: limit, pace: pace, settings: folder)
        return LastDay(end: w.end, entries: try readDays(Data(contentsOf: graph)).map { var e = $0; e.start = w.end.addingTimeInterval(-86400); return e })
    }

    /// The only step that goes online: downloads public price lists.
    func refreshPrices() throws { try run(["pricing", "refresh", "--no-spinner"], online: true) }
}
