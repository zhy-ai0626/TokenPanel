import SwiftUI

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSPopoverDelegate {
    let store = Store(engine: Engine.bundled())
    private(set) var item: NSStatusItem!
    let popover = NSPopover()
    private(set) var window: NSWindow?

    func applicationDidFinishLaunching(_: Notification) {
        NSApp.mainMenu = menus()
        store.docked = { [weak self] in self?.dock() }
        dock()
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        let image = NSImage(systemSymbolName: "chart.bar.xaxis", accessibilityDescription: "Token 用量")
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
        bar.addItem(menu("TokenPanel", [("关于 TokenPanel", "orderFrontStandardAboutPanel:", ""), nil, ("隐藏 TokenPanel", "hide:", "h"), nil, ("退出 TokenPanel", "terminate:", "q")]))
        bar.addItem(menu("编辑", [("拷贝", "copy:", "c"), ("全选", "selectAll:", "a")]))
        bar.addItem(menu("窗口", [("最小化", "performMiniaturize:", "m"), ("关闭窗口", "performClose:", "w")]))
        return bar
    }

    private func dock() {
        NSApp.setActivationPolicy(store.dock ? .regular : .accessory)
        // Leaving the Dock puts the app in the background; its window should stay in front.
        if window?.isVisible == true { DispatchQueue.main.async { NSApp.activate(ignoringOtherApps: true); self.window?.makeKeyAndOrderFront(nil) } }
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
        store.refreshIfOld()
        popover.show(relativeTo: b.bounds, of: b, preferredEdge: .minY)
        popover.contentViewController?.view.window?.makeKey()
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
        store.refreshIfOld()
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }

    func applicationWillTerminate(_: Notification) { Engine.stopAll(); Engine.cleanUp() }
    func applicationShouldHandleReopen(_: NSApplication, hasVisibleWindows _: Bool) -> Bool { showWindow(); return false }
    func applicationShouldTerminateAfterLastWindowClosed(_: NSApplication) -> Bool { false }
}
