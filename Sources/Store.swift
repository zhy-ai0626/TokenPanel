import SwiftUI

@MainActor
final class Store: ObservableObject {
    @Published var snap: Snapshot?
    @Published var quotas: [Agent: Quota] = [:]
    @Published var problems: [Agent: QuotaProblem] = [:]
    /// Tools on this Mac whose limits can be shown; new ones show until they are switched off.
    @Published var agents: [Agent] = []
    /// Everything that was looked for, found or not.
    @Published private(set) var findings: [Finding] = []
    @Published var language: Language { didSet { UserDefaults.standard.set(language.rawValue, forKey: "language"); Speech.english = language.isEnglish(); spoke?() } }
    /// The language has changed: menus and window titles need their new texts.
    var spoke: (() -> Void)?
    var openSettings: (() -> Void)?
    @Published var asking: Set<Agent> = []
    @Published var hidden: Set<Agent> { didSet { UserDefaults.standard.set(hidden.map(\.rawValue).sorted(), forKey: "hiddenQuotas"); if onScreen?() == true { askQuotas() } } }
    @Published var error: Words?
    @Published var note: Words?
    @Published var busy = false
    @Published var now = Date()
    @Published var only: Tool?
    @Published var span: Span { didSet { UserDefaults.standard.set(span.rawValue, forKey: "span"); countLastDay() } }
    @Published var byCost: Bool { didSet { UserDefaults.standard.set(byCost, forKey: "byCost") } }
    /// The shares by tool and model as pies instead of bars; the panel is then shorter.
    @Published var pie: Bool { didSet { UserDefaults.standard.set(pie, forKey: "pie"); resized?() } }
    /// What stands beside the menu bar icon: "tokens", "cost" or "none".
    @Published var dock: Bool { didSet { UserDefaults.standard.set(dock, forKey: "dock"); docked?() } }
    var docked: (() -> Void)?
    @Published var menuBar: String { didSet { UserDefaults.standard.set(menuBar, forKey: "menuBar"); changed?(); reschedule() } }

    var changed: (() -> Void)?
    /// Limits are asked for only while someone can see them.
    var onScreen: (() -> Bool)?
    private(set) var asker = Asker()
    let workbuddy = WorkBuddy()
    @Published var signingIn = false
    private var asked: [Agent: Date] = [:]
    var resized: (() -> Void)?
    /// Height that shows everything without scrolling.
    var fullHeight: CGFloat = 0 { didSet { if abs(fullHeight - oldValue) > 1 { resized?() } } }
    private(set) var zone = TimeZone.current
    private let engine: Engine?
    private var timer: Timer?
    private var wasVisible = false
    /// The report and the questions under way.
    private var pace = Pace(), paces: [Agent: Pace] = [:]
    /// The running report is a slow one, which the refresh button can speed up.
    @Published private(set) var quietly = false
    /// The last 24 hours are being counted by model.
    @Published private(set) var countingDay = false
    var dayTried: Date?
    /// In some time zones, and when the clocks change, the 24 hours cannot be counted by model.
    var dayPossible: Bool { LastDay.window(Date(), in: zone) != nil }
    private var wantsDay: Bool { span == .last24h && onScreen?() == true }

    init(engine: Engine?) {
        self.engine = engine
        let d = UserDefaults.standard
        span = Span(rawValue: d.string(forKey: "span") ?? "") ?? .today
        byCost = d.bool(forKey: "byCost")
        pie = d.bool(forKey: "pie")
        dock = d.object(forKey: "dock") as? Bool ?? true
        menuBar = d.string(forKey: "menuBar") ?? "tokens"
        language = Language(rawValue: d.string(forKey: "language") ?? "") ?? .system
        hidden = Set((d.stringArray(forKey: "hiddenQuotas") ?? []).compactMap(Agent.init))
        Speech.english = language.isEnglish()
    }

    func start() {
        // Timers stand still while the Mac sleeps, so after waking the next one would come too late.
        for (center, name) in [(NSWorkspace.shared.notificationCenter, NSWorkspace.didWakeNotification),
                               (NotificationCenter.default, .NSSystemClockDidChange), (NotificationCenter.default, .NSProcessInfoPowerStateDidChange)] {
            center.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in MainActor.assumeIsolated { self?.tick() } }
        }
        refresh()
    }

    private var tried: Date?
    /// A time in the future means that the clock was set back; such an answer counts as old.
    private func age(_ d: Date?) -> TimeInterval? { d.map { let a = Date().timeIntervalSince($0); return a < 0 ? .infinity : a } }
    private var lowPower: Bool { ProcessInfo.processInfo.isLowPowerModeEnabled }

    /// Called when the panel opens.
    func refreshIfOld() {
        now = Date()
        // Slow work under way hurries if what shows meanwhile is old.
        func old(_ d: Date?) -> Bool { (age(d) ?? .infinity) > Schedule.quietAge }
        for a in asking where old(quotas[a]?.seen) { paces[a]?.hurry() }
        if quietly && old(snap?.updated) { refresh() }
        askQuotas(Schedule.openQuota)
        switch Schedule.openUsage(age: age(tried), failed: error != nil) {
        case .skip: break
        case .quiet: refresh(quiet: true)
        case .full: refresh()
        }
    }

    /// Called when the panel or window appears, disappears, or gets covered.
    func visibilityChanged() {
        let shown = onScreen?() == true
        guard shown != wasVisible else { return }
        wasVisible = shown
        if shown { tick() } else { reschedule() }
    }

    /// One timer, set anew each time: while nothing shows there is no reason to wake every minute.
    private func reschedule() {
        timer?.invalidate(); timer = nil
        let now = Date(), shown = onScreen?() == true
        guard let next = Schedule.nextWake(visible: shown, menuBar: menuBar, lowPower: lowPower, lastAttempt: busy ? now : tried ?? now, now: now, zone: zone) else { return }
        let t = Timer(fire: next, interval: 0, repeats: false) { [weak self] _ in MainActor.assumeIsolated { self?.tick() } }
        t.tolerance = Schedule.tolerance(visible: shown, next: next, now: now, zone: zone)
        RunLoop.main.add(t, forMode: .common)
        timer = t
    }

    private func tick() {
        let shown = onScreen?() == true
        if shown { now = Date() }   // A change redraws the panel, even a hidden one.
        changed?()   // After midnight the menu bar must not keep yesterday's figure.
        if let every = Schedule.autoInterval(visible: shown, menuBar: menuBar, lowPower: lowPower) {
            if shown { askQuotas { ($0 ?? .infinity) >= every ? .quiet : .skip } }
            let early = snap.map { Schedule.early(updated: wall($0.updated), tried: wall(tried ?? .distantPast), hoursEnd: wantsDay ? $0.last?.end : nil, now: wall(Date())) } ?? false
            if early || (age(tried) ?? .infinity) >= every { refresh(quiet: true) }
        }
        countLastDay()
        reschedule()
    }

    private func wall(_ d: Date) -> Date { wallTime(d, in: zone) }

    func refresh(prices: Bool = false, quiet: Bool = false) {
        if busy { if !quiet { pace.hurry(); quietly = false }; return }
        tried = Date()
        defer { reschedule() }
        guard let engine else { error = Words("App 里缺少统计程序，请重新打包。", "The counting program is missing from the app. Please build it again."); return }
        busy = true; quietly = quiet; note = nil
        let pace = Pace(quiet: quiet); self.pace = pace
        Task {
            let result = await Task.detached(priority: .utility) { () -> Result<(Snapshot, TimeZone, Words?), Error> in
                Result {
                    // One price list can fail while the others arrive, so the figures are worked out again either way.
                    var problem: Words?
                    if prices { do { try engine.refreshPrices() } catch { problem = Words(error) } }
                    // Asked only when the report gets there: a panel that is just opening is not on screen yet.
                    let day = { DispatchQueue.main.sync { MainActor.assumeIsolated { self.wantsDay } } }
                    return (try engine.load(pace: pace, last: day), engine.zone, problem)
                }
            }.value
            switch result {
            case .success(let (s, z, problem)):
                zone = z; snap = s
                error = problem.map { Words("价格表没有全部更新，已用现有的价格重新计算。", "Not all prices were updated; the costs use the prices at hand. ") + $0 }
                if prices && problem == nil { note = Words("价格表已更新", "Prices updated") }
            case .failure(let e):
                error = Words(e)   // The last good figures stay on screen.
            }
            now = Date(); busy = false; quietly = false; changed?(); reschedule()
            countLastDay()
        }
    }

    /// Counts the last 24 hours by model, which costs one more run: only when someone looks at them and the report has not brought them.
    private func countLastDay() {
        guard wantsDay, dayPossible, !busy, !countingDay, let engine, let s = snap, s.last == nil else { return }
        if let t = dayTried, t > s.updated, age(t)! < Schedule.visibleReport { return }   // It has just failed.
        dayTried = Date()
        // With an older report the total would hold usage that the columns lack, so everything is counted again.
        if age(s.updated)! > 60 { refresh(); return }
        countingDay = true
        Task {
            let last = await Task.detached(priority: .utility) { try? engine.lastDay() }.value
            countingDay = false
            // A report that began meanwhile brings figures of its own.
            if let last, snap?.updated == s.updated { now = Date(); snap?.last = last }
        }
    }

    var shownAgents: [Agent] { agents.filter { !hidden.contains($0) } }

    /// Looks again for the tools on this Mac.
    func look() {
        asker.finder.folders = Finder.usualFolders()   // A new Node version brings a new folder.
        findings = asker.finder.look()
        agents = findings.filter(\.hasLimits).compactMap(\.kit.agent)
    }

    /// Asks every shown tool whose answer is older than `after` seconds; each answer appears as it arrives.
    func askQuotas(after: Double = 300) {
        for a in asking { paces[a]?.hurry() }
        askQuotas { ($0 ?? .infinity) >= after ? .full : .skip }
    }

    private func askQuotas(_ speed: (TimeInterval?) -> Schedule.Speed) {
        guard engine != nil else { return }
        look()
        for a in shownAgents where !asking.contains(a) && !(a == .workbuddy && (signingIn || (!workbuddy.signedIn && problems[a] != nil))) {
            let s = speed(age(asked[a])), quiet = s == .quiet
            if s == .skip { continue }
            let pace = Pace(quiet: quiet); paces[a] = pace
            asked[a] = Date(); asking.insert(a)
            Task {
                let r: Result<Quota, QuotaProblem>?
                if a == .workbuddy { r = await workbuddy.read() } else {
                    let asker = asker   // At normal priority: the thread only waits, and a slow one would hold back a hurried question.
                    r = await withCheckedContinuation { c in DispatchQueue.global(qos: .utility).async { c.resume(returning: asker.ask(a, pace: pace)) } }
                }
                asking.remove(a); now = Date()
                if let r { take(r, from: a) }   // nil: a sign-in brings its own answer.
            }
        }
    }

    func take(_ r: Result<Quota, QuotaProblem>, from a: Agent) {
        switch r {
        case .success(let q):
            // Codex's own record can be older than the last live answer.
            if let had = quotas[a], had.seen > q.seen { problems[a] = .failed; return }
            quotas[a] = q; problems[a] = nil
        case .failure(let p):
            problems[a] = p
            if case .said = p { return }
            if p != .failed { quotas[a] = nil }   // After a passing failure the last figures stay, with their age.
        }
    }

    func signInWorkBuddy() {
        signingIn = true
        Task {
            guard let r = await workbuddy.signIn() else { return }
            signingIn = false; now = Date(); asked[.workbuddy] = now; take(r, from: .workbuddy)
        }
    }
    func cancelSignIn() { workbuddy.cancel(); signingIn = false; if workbuddy.signedIn { asked[.workbuddy] = nil; askQuotas() } }
    func signOutWorkBuddy() { workbuddy.signOut(); signingIn = false; take(.failure(.signedOut), from: .workbuddy) }

    var report: Report? {
        snap.map { makeReport($0, span: span, only: only, now: wall(now)) }
    }

    var menuBarText: String {
        guard menuBar != "none", let snap else { return "" }
        let today = makeReport(snap, span: .today, only: nil, now: wall(Date())).total
        return menuBar == "cost" ? costText(of: today) : tokenText(today.total)
    }
}
