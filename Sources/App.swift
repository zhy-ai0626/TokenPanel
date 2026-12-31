import SwiftUI

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSPopoverDelegate, NSWindowDelegate {
    let store = Store(engine: Engine.bundled())
    private(set) var item: NSStatusItem!
    let popover = NSPopover()
    private(set) var window: NSWindow?
    private(set) var settings: NSWindow?

    func applicationDidFinishLaunching(_: Notification) {
        NSApp.mainMenu = menus()
        store.spoke = { [weak self] in self?.speak() }
        store.openSettings = { [weak self] in self?.showSettings() }
        store.docked = { [weak self] in self?.dock() }
        dock()
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        let image = NSImage(systemSymbolName: "chart.bar.xaxis", accessibilityDescription: L("Token 用量", "Token usage"))
        image?.isTemplate = true
        item.button?.image = image
        item.button?.imagePosition = .imageLeading
        item.button?.font = .monospacedDigitSystemFont(ofSize: 12, weight: .regular)
        item.button?.target = self
        item.button?.action = #selector(toggle)
        popover.behavior = .transient
        popover.contentSize = NSSize(width: 540, height: 680)
        popover.contentViewController = NSHostingController(rootView: PanelView(store: store).frame(width: 540))
        Engine.cleanUp()
        store.resized = { [weak self] in DispatchQueue.main.async { self?.resize() } }
        store.onScreen = { [weak self] in
            guard let self else { return false }
            func seen(_ w: NSWindow?) -> Bool { w?.isVisible == true && w?.occlusionState.contains(.visible) == true }
            return seen(window) || (popover.isShown && seen(popover.contentViewController?.view.window))
        }
        // Comes when a window opens, closes, is minimised or covered, and when the display sleeps.
        NotificationCenter.default.addObserver(forName: NSWindow.didChangeOcclusionStateNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.store.visibilityChanged() }
        }
        store.changed = { [weak self] in self?.label() }
        store.start()
        showWindow()
    }

    /// Without the edit menu, Cmd+C and the like do nothing.
    private func menus() -> NSMenu {
        func menu(_ title: String, _ items: [(String, String, String)?]) -> NSMenuItem {
            let m = NSMenu(title: title), i = NSMenuItem(title: title, action: nil, keyEquivalent: "")
            for x in items { if let (n, a, k) = x { m.addItem(withTitle: n, action: Selector(a), keyEquivalent: k) } else { m.addItem(.separator()) } }
            i.submenu = m
            return i
        }
        let bar = NSMenu()
        bar.addItem(menu("TokenPanel", [(L("关于 TokenPanel", "About TokenPanel"), "showAbout", ""), nil, (L("设置…", "Settings…"), "showSettings", ","), nil,
                                       (L("隐藏 TokenPanel", "Hide TokenPanel"), "hide:", "h"), nil, (L("退出 TokenPanel", "Quit TokenPanel"), "terminate:", "q")]))
        bar.addItem(menu(L("编辑", "Edit"), [(L("拷贝", "Copy"), "copy:", "c"), (L("全选", "Select All"), "selectAll:", "a")]))
        bar.addItem(menu(L("窗口", "Window"), [(L("最小化", "Minimize"), "performMiniaturize:", "m"), (L("关闭窗口", "Close Window"), "performClose:", "w")]))
        return bar
    }

    private func speak() {
        NSApp.mainMenu = menus()
        item.button?.image?.accessibilityDescription = L("Token 用量", "Token usage")
        settings?.title = L("TokenPanel 设置", "TokenPanel Settings")
        label()
    }

    /// The system's own About window would ignore the language chosen here.
    @objc func showAbout() {
        showSettings()
        settings?.contentView = NSHostingView(rootView: SettingsView(store: store, page: .data))
    }

    @objc func showSettings() {
        store.look()
        if settings == nil {
            let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 500, height: 560), styleMask: [.titled, .closable], backing: .buffered, defer: false)
            w.isReleasedWhenClosed = false
            w.delegate = self
            w.contentView = NSHostingView(rootView: SettingsView(store: store))
            w.center()
            settings = w
        }
        settings?.title = L("TokenPanel 设置", "TokenPanel Settings")
        if popover.isShown { popover.performClose(nil) }
        NSApp.activate(ignoringOtherApps: true)
        settings?.makeKeyAndOrderFront(nil)
    }
    /// A closed settings window goes away, so that it is not redrawn for nothing.
    func windowWillClose(_ n: Notification) {
        guard n.object as? NSWindow === settings else { return }
        DispatchQueue.main.async { self.settings = nil }
    }

    private func dock() {
        NSApp.setActivationPolicy(store.dock ? .regular : .accessory)
        // Leaving the Dock puts the app in the background; the window in use should stay in front.
        if let w = [settings, window].compactMap({ $0 }).first(where: \.isVisible) { DispatchQueue.main.async { NSApp.activate(ignoringOtherApps: true); w.makeKeyAndOrderFront(nil) } }
    }

    private func label() {
        let t = store.menuBarText
        item.button?.title = t.isEmpty ? "" : " " + t
    }

    /// With pies the panel shrinks to its contents; with bars it has its usual height and scrolls.
    private func resize() {
        let room = (NSScreen.main?.visibleFrame.height ?? 900) - 40
        let wanted = store.pie && store.fullHeight > 0 ? min(store.fullHeight, room) : nil
        popover.contentSize = NSSize(width: 540, height: wanted ?? min(680, room))
        guard let w = window, wanted != nil || wasPie else { return }
        wasPie = store.pie
        var f = w.frame
        let h = w.frameRect(forContentRect: NSRect(x: 0, y: 0, width: 540, height: wanted ?? min(760, room))).height
        f.origin.y = max(f.maxY - h, w.screen?.visibleFrame.minY ?? 0)
        f.size.height = h
        w.setFrame(f, display: true, animate: false)
    }
    private var wasPie = false

    @objc func toggle() {
        if popover.isShown { popover.performClose(nil); return }
        guard let b = item.button else { return }
        store.now = Date()
        popover.show(relativeTo: b.bounds, of: b, preferredEdge: .minY)
        popover.contentViewController?.view.window?.makeKey()
        store.refreshIfOld()
    }

    /// Opening the app from Finder or Spotlight shows a normal window: a full menu bar can hide the icon.
    private func showWindow() {
        if window == nil {
            let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 540, height: 760),
                             styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
            w.title = "TokenPanel"
            w.isReleasedWhenClosed = false
            w.contentView = NSHostingView(rootView: PanelView(store: store).frame(minWidth: 520, minHeight: 420))
            w.center()
            window = w
        }
        store.now = Date()
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
        store.refreshIfOld()
    }

    func applicationWillTerminate(_: Notification) { Engine.stopAll(); Engine.cleanUp() }
    func applicationShouldHandleReopen(_: NSApplication, hasVisibleWindows _: Bool) -> Bool { showWindow(); return false }
    func applicationShouldTerminateAfterLastWindowClosed(_: NSApplication) -> Bool { false }
}
