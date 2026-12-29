import SwiftUI
// Draws the panel to PNG files: picture.swift is built with Sources (without main.swift) by scripts/picture.sh.
@main struct Picture {
    @MainActor static func main() throws {
        let folder = URL(fileURLWithPath: CommandLine.arguments[1])
        let app = NSApplication.shared; app.setActivationPolicy(.prohibited)
        guard let engine = Engine.bundled() else { fatalError("set TOKENPANEL_ENGINE") }
        let snap = try engine.load(), asker = Asker(), agents = asker.found()
        var answers: [Agent: Result<Quota, QuotaProblem>] = [:]
        for a in agents { answers[a] = asker.ask(a) }
        for (name, span, cost, look, only, pie) in [("today-dark", Span.today, false, NSAppearance.Name.darkAqua, Tool?.none, false), ("week-light", .week, false, .aqua, nil, false), ("pie-light", .month, false, .aqua, nil, true), ("pie-filter-dark", .month, false, .darkAqua, .claude, true), ("pie-day", .last24h, false, .aqua, nil, true),
                                               ("quarter-dark", .quarter, true, .darkAqua, nil, false), ("all-light", .all, false, .aqua, .claude, false), ("day-dark", .last24h, false, .darkAqua, nil, false)] {
            let keep = (UserDefaults.standard.string(forKey: "span"), UserDefaults.standard.bool(forKey: "byCost"), UserDefaults.standard.bool(forKey: "pie"))
            let s = Store(engine: nil); s.snap = snap; s.agents = agents; answers.forEach { s.take($1, from: $0) }; s.span = span; s.byCost = cost; s.only = only; s.pie = pie
            UserDefaults.standard.set(keep.0, forKey: "span"); UserDefaults.standard.set(keep.1, forKey: "byCost"); UserDefaults.standard.set(keep.2, forKey: "pie")
            let v = NSHostingView(rootView: PanelView(store: s, scrolls: false).frame(width: 540).fixedSize(horizontal: false, vertical: true))
            let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 540, height: 900), styleMask: .borderless, backing: .buffered, defer: false)
            w.appearance = NSAppearance(named: look); w.contentView = v
            v.frame = NSRect(origin: .zero, size: v.fittingSize); v.layoutSubtreeIfNeeded()
            RunLoop.main.run(until: Date().addingTimeInterval(0.6))
            let rep = v.bitmapImageRepForCachingDisplay(in: v.bounds)!; v.cacheDisplay(in: v.bounds, to: rep)
            try rep.representation(using: .png, properties: [:])!.write(to: folder.appendingPathComponent(name + ".png"))
        }
    }
}
