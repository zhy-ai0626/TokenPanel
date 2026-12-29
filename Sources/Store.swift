import SwiftUI

@MainActor
final class Store: ObservableObject {
    @Published var snap: Snapshot?
    @Published var quotas: [Agent: Quota] = [:]
    @Published var problems: [Agent: QuotaProblem] = [:]
    /// Tools on this Mac; new ones show until they are switched off.
    @Published var agents: [Agent] = []
    @Published var asking: Set<Agent> = []
    @Published var hidden: Set<Agent> { didSet { UserDefaults.standard.set(hidden.map(\.rawValue).sorted(), forKey: "hiddenQuotas"); askQuotas() } }
    @Published var error: String?
    @Published var note: String?
    @Published var busy = false
    @Published var now = Date()
    @Published var only: Tool?
    @Published var span: Span { didSet { UserDefaults.standard.set(span.rawValue, forKey: "span") } }
    @Published var byCost: Bool { didSet { UserDefaults.standard.set(byCost, forKey: "byCost") } }
    /// The shares by tool and model as pies instead of bars; the panel is then shorter.
    @Published var pie: Bool { didSet { UserDefaults.standard.set(pie, forKey: "pie"); resized?() } }
    /// What stands beside the menu bar icon: "tokens", "cost" or "none".
    @Published var dock: Bool { didSet { UserDefaults.standard.set(dock, forKey: "dock"); docked?() } }
    var docked: (() -> Void)?
    @Published var menuBar: String { didSet { UserDefaults.standard.set(menuBar, forKey: "menuBar"); changed?() } }

    var changed: (() -> Void)?
    /// Limits are asked for only while someone can see them.
    var onScreen: (() -> Bool)?
    let asker = Asker()
    let workbuddy = WorkBuddy()
    @Published var signingIn = false
    private var asked: [Agent: Date] = [:]
    var resized: (() -> Void)?
    /// Height that shows everything without scrolling.
    var fullHeight: CGFloat = 0 { didSet { if abs(fullHeight - oldValue) > 1 { resized?() } } }
    private(set) var zone = TimeZone.current
    private let engine: Engine?
    private var timer: Timer?

    init(engine: Engine?) {
        self.engine = engine
        let d = UserDefaults.standard
        span = Span(rawValue: d.string(forKey: "span") ?? "") ?? .today
        byCost = d.bool(forKey: "byCost")
        pie = d.bool(forKey: "pie")
        dock = d.object(forKey: "dock") as? Bool ?? true
        menuBar = d.string(forKey: "menuBar") ?? "tokens"
        hidden = Set((d.stringArray(forKey: "hiddenQuotas") ?? []).compactMap(Agent.init))
    }

    func start() {
        refresh()
        timer = Timer.scheduledTimer(withTimeInterval: 60, repeats: true) { [weak self] _ in
            Task { @MainActor in
                guard let self else { return }
                self.now = Date()
                self.changed?()   // After midnight the menu bar must not keep yesterday's figure.
                let newDay = self.snap.map { !wallClock.isDate(self.wall($0.updated), inSameDayAs: self.wall(self.now)) } ?? false
                if self.onScreen?() == true { self.askQuotas(after: 15 * 60) }
                if self.age > 15 * 60 || (newDay && self.age > 60) { self.refresh() }
            }
        }
    }

    private var tried = Date.distantPast
    private var age: TimeInterval { Date().timeIntervalSince(tried) }

    /// Called when the panel opens.
    func refreshIfOld() { askQuotas(); now = Date(); if age > (error == nil ? 120 : 10) { refresh() } }

    private func wall(_ d: Date) -> Date { wallTime(d, in: zone) }

    func refresh(prices: Bool = false) {
        guard !busy else { return }
        guard let engine else { error = "App 里缺少统计程序，请重新打包。"; return }
        busy = true; note = nil; tried = Date()
        Task {
            let result = await Task.detached(priority: .utility) { () -> Result<(Snapshot, TimeZone, String?), Error> in
                Result {
                    // One price list can fail while the others arrive, so the figures are worked out again either way.
                    var problem: String?
                    if prices { do { try engine.refreshPrices() } catch { problem = error.localizedDescription } }
                    return (try engine.load(), engine.zone, problem)
                }
            }.value
            switch result {
            case .success(let (s, z, problem)):
                zone = z; snap = s
                error = problem.map { "价格表没有全部更新，已用现有的价格重新计算。" + $0 }
                if prices && problem == nil { note = "价格表已更新" }
            case .failure(let e):
                error = e.localizedDescription   // The last good figures stay on screen.
            }
            now = Date(); busy = false; changed?()
        }
    }

    var shownAgents: [Agent] { agents.filter { !hidden.contains($0) } }

    /// Asks every shown tool whose answer is older than `after` seconds; each answer appears as it arrives.
    func askQuotas(after: Double = 300) {
        guard engine != nil else { return }
        agents = asker.found()
        for a in shownAgents where !asking.contains(a) && !(a == .workbuddy && (signingIn || (!workbuddy.signedIn && problems[a] != nil))) && Date().timeIntervalSince(asked[a] ?? .distantPast) >= after {
            asked[a] = Date(); asking.insert(a)
            Task {
                let r: Result<Quota, QuotaProblem>?
                if a == .workbuddy { r = await workbuddy.read() } else {
                    let asker = asker
                    r = await withCheckedContinuation { c in DispatchQueue.global(qos: .utility).async { c.resume(returning: asker.ask(a)) } }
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
        let today = makeReport(snap, span: .today, only: nil, now: wall(now)).total
        return menuBar == "cost" ? costText(of: today) : tokenText(today.total)
    }
}
