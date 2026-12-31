import SwiftUI
// Opens the real window and menu bar panel, clicks and hovers like a person, and saves what they show.
@main struct SelfCheck {
    @MainActor static func main() {
        let folder = URL(fileURLWithPath: CommandLine.arguments[1])
        let app = NSApplication.shared, d = AppDelegate()
        app.delegate = d; app.setActivationPolicy(.accessory)
        func wait(_ s: Double) async { try? await Task.sleep(nanoseconds: UInt64(s * 1e9)) }
        func save(_ v: NSView, _ name: String) {
            let rep = v.bitmapImageRepForCachingDisplay(in: v.bounds)!; v.cacheDisplay(in: v.bounds, to: rep)
            try! rep.representation(using: .png, properties: [:])!.write(to: folder.appendingPathComponent(name + ".png"))
        }
        func say(_ ok: Bool, _ what: String) { print(ok ? "ok  " : "FAIL", what) }
        Task { @MainActor in
            await wait(1)
            for _ in 0..<60 where d.store.busy { await wait(0.5) }
            for _ in 0..<60 where !d.store.asking.isEmpty { await wait(0.5) }
            let w = d.window!, v = w.contentView!
            say(!d.store.shownAgents.isEmpty && d.store.shownAgents.allSatisfy { d.store.quotas[$0] != nil || d.store.problems[$0] != nil }, "every tool answered: \(d.store.quotas.keys.map(\.name).sorted())")
            save(v, "live-0-quotas")
            d.store.pie = true; await wait(0.8); save(v, "live-0-quotas-pie"); say(abs(v.bounds.height - d.store.fullHeight) < 2, "pies with all limits need no scrolling: \(v.bounds.height)")
            d.store.pie = false; await wait(0.8)
            if let q = d.store.quotas[.codex] {
                var old = q; old.seen = q.seen.addingTimeInterval(-9000); old.limits[0].used = 0.01
                d.store.take(.success(old), from: .codex); say(d.store.quotas[.codex] == q, "an older record does not replace a newer answer")
                d.store.take(.failure(.failed), from: .codex); say(d.store.quotas[.codex] == q, "a passing failure keeps the last figures")
            }
            say(d.store.quotas.values.contains { $0.limits.contains { $0.passed(Date()) != nil } }, "some limits have a time line")
            let had = d.store.language
            d.showSettings(); await wait(0.8); let sw = d.settings!
            say(sw.isVisible && sw.isKeyWindow && !d.store.findings.isEmpty, "settings open: \(d.store.findings.filter(\.installed).map(\.kit.tool.name))")
            d.store.language = .en; await wait(0.6); save(v, "live-en"); save(sw.contentView!, "live-settings-en")
            say(sw.title == "TokenPanel Settings" && NSApp.mainMenu?.item(at: 1)?.submenu?.title == "Edit" && Store(engine: nil).language == .en, "English everywhere, and remembered")
            d.store.language = .zh; await wait(0.6); save(sw.contentView!, "live-settings")
            say(sw.title == "TokenPanel 设置" && NSApp.mainMenu?.item(at: 1)?.submenu?.title == "编辑", "and Chinese again")
            for (i, x) in [195.0, 235, 305].enumerated() {
                let p = NSPoint(x: x, y: 560 - 26)
                for t in [NSEvent.EventType.leftMouseDown, .leftMouseUp] { sw.sendEvent(NSEvent.mouseEvent(with: t, location: p, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: sw.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!); await wait(0.1) }
                await wait(0.4); save(sw.contentView!, "live-settings-\(i)")
            }
            sw.performClose(nil); await wait(0.4); say(d.settings == nil && w.isVisible, "closing the settings leaves the panel"); w.makeKeyAndOrderFront(nil)
            d.store.language = had
            let one = d.store.shownAgents[0]; d.store.hidden = [one]; await wait(0.3); say(!d.store.shownAgents.contains(one) && Store(engine: nil).hidden == [one], "a tool switched off stays off")
            // Without the card the rest of the page is always at the same place.
            d.store.hidden = Set(Agent.allCases); await wait(0.6)
            func click(_ x: Double, _ y: Double) async {   // from the top left
                let p = NSPoint(x: x, y: v.bounds.height - y)
                for t in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
                    w.sendEvent(NSEvent.mouseEvent(with: t, location: p, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: w.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!)
                    await wait(0.1)
                }
                await wait(0.5)
            }
            say(NSApp.activationPolicy() == .regular, "in the Dock")
            d.store.dock = false; await wait(0.8); say(NSApp.activationPolicy() == .accessory && w.isVisible, "out of the Dock, window still there")
            d.store.dock = true; await wait(0.8); say(NSApp.activationPolicy() == .regular && w.isVisible, "and back")
            say(d.store.error == nil && d.store.snap != nil, "figures loaded")
            say(w.isVisible, "window shows when the app opens")
            save(v, "live-1-open")
            await click(138, 72); say(d.store.span == .week, "7 天"); save(v, "live-2-week")
            await click(490, 215); say(d.store.byCost, "费用"); save(v, "live-3-cost")
            await click(100, 522); say(d.store.only != nil, "a tool row filters: \(d.store.only?.name ?? "-")"); save(v, "live-4-filter")
            d.store.only = nil; d.store.span = .month; await wait(0.6)
            let tall = v.bounds.height, area = { v.subviews.first.map { _ in d.store.fullHeight } ?? 0 }
            await click(500, 72); say(d.store.pie, "the switch shows pies"); await wait(0.6); save(v, "live-6-pie")
            say(v.bounds.height < tall, "pies make the window smaller: \(tall) -> \(v.bounds.height)")
            say(abs(v.bounds.height - area()) < 2, "and nothing needs scrolling: contents \(area())")
            let most = d.store.report?.tools.first?.tool
            let ringY = v.bounds.height - 239
            await click(175, ringY); say(most != nil && d.store.only == most, "the largest slice filters: \(d.store.only?.name ?? "-")"); save(v, "live-6b-pie-filter")
            await click(175, ringY); say(d.store.only == nil, "a second click shows everything again"); d.store.only = nil
            await click(230, ringY - 65); await click(488, ringY - 65); save(v, "live-6c-ring-cost")
            say(d.store.snap?.last == nil, "the 24 hours are not counted by model before they are looked at")
            d.store.span = .last24h; let began = Date()
            while d.store.snap?.last == nil && Date().timeIntervalSince(began) < 20 { await wait(0.1) }
            let r = d.store.report!, sum = (r.models ?? []).reduce(0) { $0 + $1.usage.total }
            say(sum > 0 && sum == r.total.total, "the 24 hours by model after \(String(format: "%.1f", Date().timeIntervalSince(began))) s: \((r.models ?? []).map(\.name))")
            // From here on the models must never vanish: the window is hidden and shown again, with a report on opening.
            var gone = 0, watch = true
            let watcher = Task { while watch { if d.store.snap?.last == nil { gone += 1 }; await wait(0.02) } }
            let first = d.store.snap!.updated
            w.orderOut(nil); await wait(0.4); d.store.refresh(); w.makeKeyAndOrderFront(nil)
            while d.store.snap!.updated == first && Date().timeIntervalSince(began) < 40 { await wait(0.05) }
            await wait(0.3); watch = false; await watcher.value
            say(d.store.snap!.updated > first && gone == 0, "a report that begins while the panel opens brings the models along (\(gone))")
            d.store.span = .month; await wait(0.2); d.store.dayTried = nil; d.store.snap!.last = nil; d.store.snap!.updated = Date().addingTimeInterval(-600); let old = d.store.snap!.updated
            d.store.span = .last24h; await wait(0.3); say(d.store.busy, "with an older report everything is counted again")
            while d.store.snap!.updated == old && Date().timeIntervalSince(began) < 60 { await wait(0.05) }
            let again = d.store.report!; say((again.models ?? []).reduce(0) { $0 + $1.usage.total } == again.total.total && again.models != nil, "and the models come with it")
            await wait(0.8); save(v, "live-7-pie-day"); say(abs(v.bounds.height - area()) < 2, "the window follows its contents: \(v.bounds.height)")
            d.store.span = .month; await wait(0.6)
            d.item.button!.performClick(nil); await wait(1); let pv = d.popover.contentViewController!.view; save(pv, "live-8-popover-pie")
            say(abs(pv.bounds.height - area()) < 2 && pv.bounds.height <= 680, "menu bar panel with pies: \(pv.bounds.height)"); d.item.button!.performClick(nil); await wait(0.6)
            d.store.pie = false; await wait(1); say(abs(v.bounds.height - tall) < 2, "bars bring the old size back: \(v.bounds.height)"); save(v, "live-9-bars")
            let b = d.item.button!
            say(b.window != nil && b.title.count > 1, "menu bar icon with text\(b.title), at \(b.window?.frame ?? .zero)")
            b.performClick(nil); await wait(1)
            say(d.popover.isShown, "clicking the icon opens the panel")
            save(d.popover.contentViewController!.view, "live-5-popover")
            b.performClick(nil); await wait(0.6); say(!d.popover.isShown, "clicking again closes it")
            w.performClose(nil); await wait(0.3); say(!w.isVisible, "the window closes and the app keeps running")
            _ = d.applicationShouldHandleReopen(app, hasVisibleWindows: false); await wait(0.3); say(w.isVisible, "opening the app again brings it back")
            w.miniaturize(nil); await wait(1.5); say(!d.store.onScreen!(), "minimised counts as hidden")
            w.deminiaturize(nil); await wait(1.5); say(d.store.onScreen!(), "and back")
            app.hide(nil); await wait(1); say(!d.store.onScreen!(), "a hidden app counts as hidden")
            app.unhide(nil); app.activate(ignoringOtherApps: true); await wait(1); say(d.store.onScreen!(), "and back")
            w.performClose(nil); await wait(0.8); say(!d.store.onScreen!(), "closed counts as hidden")
            let then = d.store.now; await wait(3); say(d.store.now == then, "nothing is redrawn while hidden")
            for _ in 0..<2 { b.performClick(nil); await wait(1); say(d.store.onScreen!(), "the menu bar panel alone counts as seen"); b.performClick(nil); await wait(0.8); say(!d.store.onScreen!(), "until it closes") }
            d.store.refresh(quiet: true); await wait(0.2); say(d.store.busy && d.store.quietly, "an automatic report is a slow one")
            let t = Date(); d.store.refresh(); while d.store.busy { await wait(0.05) }; say(!d.store.quietly && d.store.error == nil, String(format: "refresh speeds it up: %.1f s", Date().timeIntervalSince(t)))
            d.store.hidden = Set(Agent.allCases).subtracting([.codex]); while !d.store.asking.isEmpty { await wait(0.1) }
            d.store.quotas[.codex]?.seen = .distantPast; d.store.snap?.updated = .distantPast
            d.store.refresh(quiet: true); d.store.refreshIfOld(); say(d.store.busy && !d.store.quietly, "opening the panel hurries a slow report when the figures are old")
            exit(0)
        }
        withExtendedLifetime(d) { app.run() }
    }
}
