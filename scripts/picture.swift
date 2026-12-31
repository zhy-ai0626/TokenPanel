import SwiftUI
// Draws the panel to PNG files: picture.swift is built with Sources (without main.swift) by scripts/picture.sh.
@main struct Picture {
    @MainActor static func main() throws {
        let folder = URL(fileURLWithPath: CommandLine.arguments[1])
        let app = NSApplication.shared; app.setActivationPolicy(.prohibited)
        guard let engine = Engine.bundled() else { fatalError("set TOKENPANEL_ENGINE") }
        let snap = try engine.load(last: { true }), asker = Asker(), agents = asker.found()
        var answers: [Agent: Result<Quota, QuotaProblem>] = [:]
        for a in agents { answers[a] = asker.ask(a) }
        for (name, span, cost, look, only, pie) in [("today-dark", Span.today, false, NSAppearance.Name.darkAqua, Tool?.none, false), ("week-light", .week, false, .aqua, nil, false), ("pie-light", .month, false, .aqua, nil, true), ("pie-filter-dark", .month, false, .darkAqua, .claude, true), ("pie-day", .last24h, false, .aqua, nil, true),
                                               ("quarter-dark", .quarter, true, .darkAqua, nil, false), ("all-light", .all, false, .aqua, .claude, false), ("day-dark", .last24h, false, .darkAqua, nil, false), ("month-en", .month, false, .aqua, nil, false), ("pie-dark-en", .month, false, .darkAqua, nil, true), ("day-en", .last24h, false, .aqua, nil, false)] {
            let keep = (UserDefaults.standard.string(forKey: "span"), UserDefaults.standard.bool(forKey: "byCost"), UserDefaults.standard.bool(forKey: "pie"))
            let s = Store(engine: nil); s.snap = snap; s.agents = agents; answers.forEach { s.take($1, from: $0) }; s.span = span; s.byCost = cost; s.only = only; s.pie = pie
            UserDefaults.standard.set(keep.0, forKey: "span"); UserDefaults.standard.set(keep.1, forKey: "byCost"); UserDefaults.standard.set(keep.2, forKey: "pie")
            s.language = name.hasSuffix("-en") ? .en : .zh
            let v = NSHostingView(rootView: PanelView(store: s, scrolls: false).frame(width: 540).fixedSize(horizontal: false, vertical: true))
            let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 540, height: 900), styleMask: .borderless, backing: .buffered, defer: false)
            w.appearance = NSAppearance(named: look); w.contentView = v
            v.frame = NSRect(origin: .zero, size: v.fittingSize); v.layoutSubtreeIfNeeded()
            RunLoop.main.run(until: Date().addingTimeInterval(0.6))
            let rep = v.bitmapImageRepForCachingDisplay(in: v.bounds)!; v.cacheDisplay(in: v.bounds, to: rep)
            try rep.representation(using: .png, properties: [:])!.write(to: folder.appendingPathComponent(name + ".png"))
        }
        // Late in the evening, with a tool that is not signed in and a failed sign-in.
        for (name, language) in [("evening", Language.zh), ("evening-en", .en)] {
            let s = Store(engine: nil); s.language = language; s.look(); s.agents = [.claude, .codex, .workbuddy]
            let c = Calendar.current, late = c.date(bySettingHour: 23, minute: 36, second: 0, of: Date())!
            s.now = late
            s.quotas = [.claude: Quota(limits: [Limit(kind: .window, used: 0.4, resets: late.addingTimeInterval(36 * 60), length: 18000), Limit(kind: .window, used: 0.9, resets: late.addingTimeInterval(30 * 3600), length: 604800)], plan: "Pro", seen: late)]
            s.problems = [.codex: .signedOut, .workbuddy: .said(Words("网站没有给出登录链接，请检查网络", "The site gave no sign-in link; check the network"))]
            for (n, v, h) in [(name, AnyView(PanelView(store: s, scrolls: false)), 330.0), (name + "-settings", AnyView(SettingsView(store: s, page: .tools)), 560)] {
                let v = NSHostingView(rootView: v), w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: h > 400 ? 500 : 540, height: h), styleMask: .borderless, backing: .buffered, defer: false)
                w.appearance = NSAppearance(named: .aqua); w.contentView = v; v.layoutSubtreeIfNeeded(); RunLoop.main.run(until: Date().addingTimeInterval(0.4))
                let rep = v.bitmapImageRepForCachingDisplay(in: v.bounds)!; v.cacheDisplay(in: v.bounds, to: rep)
                try rep.representation(using: .png, properties: [:])!.write(to: folder.appendingPathComponent(n + ".png"))
            }
        }
        for (name, page, language, look) in [("settings-general", SettingsView.Page.general, Language.zh, NSAppearance.Name.aqua), ("settings-tools", .tools, .zh, .aqua), ("settings-data", .data, .zh, .darkAqua),
                                             ("settings-general-en", .general, .en, .darkAqua), ("settings-tools-en", .tools, .en, .darkAqua), ("settings-data-en", .data, .en, .aqua)] {
            let s = Store(engine: nil); s.look(); answers.forEach { s.take($1, from: $0) }; s.language = language
            let v = NSHostingView(rootView: SettingsView(store: s, page: page))
            let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 500, height: 560), styleMask: .borderless, backing: .buffered, defer: false)
            w.appearance = NSAppearance(named: look); w.contentView = v; v.layoutSubtreeIfNeeded()
            RunLoop.main.run(until: Date().addingTimeInterval(0.5))
            let rep = v.bitmapImageRepForCachingDisplay(in: v.bounds)!; v.cacheDisplay(in: v.bounds, to: rep)
            try rep.representation(using: .png, properties: [:])!.write(to: folder.appendingPathComponent(name + ".png"))
        }
        UserDefaults.standard.removeObject(forKey: "language")
    }
}
