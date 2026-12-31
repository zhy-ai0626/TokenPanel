import SwiftUI

struct SettingsView: View {
    enum Page: CaseIterable { case general, tools, data }
    @ObservedObject var store: Store
    @State var page = Page.general

    private func title(_ p: Page) -> String {
        switch p {
        case .general: L("通用", "General")
        case .tools: L("AI 工具", "AI tools")
        case .data: L("数据与关于", "Data and about")
        }
    }

    var body: some View {
        VStack(spacing: 0) {
            Choice(items: Page.allCases.map { ($0, title($0)) }, pick: $page).padding(12)
            Divider()
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    switch page {
                    case .general: general
                    case .tools: tools
                    case .data: data
                    }
                }
                .padding(16)
            }
        }
        .frame(width: 500, height: 560)
        .font(.system(size: 12)).foregroundStyle(Paint.text).background(Paint.back)
        .id(store.language)
    }

    // MARK: General

    private var general: some View {
        Card {
            VStack(spacing: 12) {
                row(L("语言", "Language")) {
                    picker(L("语言", "Language"), $store.language, Language.allCases.map { ($0, $0.name) })
                }
                Divider()
                row(L("菜单栏显示", "Menu bar shows"), L("只显示图标时，关上面板后不再自动统计，最省电。", "With the icon only, nothing is counted while the panel is closed, which saves the most energy.")) {
                    picker(L("菜单栏显示", "Menu bar shows"), $store.menuBar,
                           [("tokens", L("今天的 Token", "Today's tokens")), ("cost", L("今天的估算费用", "Today's estimated cost")), ("none", L("只显示图标", "Icon only"))])
                }
                Divider()
                row(L("在程序坞显示", "Show in the Dock"), L("关掉后只留菜单栏图标。", "When off, only the menu bar icon stays.")) {
                    Toggle(L("在程序坞显示", "Show in the Dock"), isOn: $store.dock).labelsHidden().toggleStyle(.switch).controlSize(.small)
                }
            }
        }
    }

    private func picker<T: Hashable>(_ name: String, _ pick: Binding<T>, _ items: [(T, String)]) -> some View {
        Picker(name, selection: pick) { ForEach(items, id: \.0) { Text($0.1).tag($0.0) } }.labelsHidden().fixedSize()
    }

    private func row(_ name: String, _ more: String? = nil, @ViewBuilder _ control: () -> some View) -> some View {
        HStack(alignment: .center, spacing: 16) {
            VStack(alignment: .leading, spacing: 3) {
                Text(name).fontWeight(.medium)
                if let more { small(more) }
            }
            Spacer(minLength: 0)
            control()
        }
    }
    private func small(_ s: String, _ color: Color = Paint.soft) -> some View { Text(s).font(.system(size: 11)).foregroundStyle(color).fixedSize(horizontal: false, vertical: true) }

    // MARK: Tools

    @ViewBuilder private var tools: some View {
        let here = store.findings.filter(\.installed), old = store.findings.filter { $0.leftover || (!$0.installed && holdsPass($0)) }
        let none = store.findings.filter { f in !(here + old).contains { $0.id == f.id } }
        HStack(alignment: .top) {
            small(L("按命令行程序和桌面 App 识别。开关决定面板里显不显示它的额度，用量统计不受影响。",
                    "Found by their command line programs and apps. The switches show or hide the limits in the panel; the usage is counted either way."))
            Spacer(minLength: 12)
            Button(L("重新检测", "Look again")) { store.look() }.controlSize(.small)
        }
        if !here.isEmpty { list(L("已安装", "Installed"), here) }
        if !old.isEmpty { list(L("只剩记录", "Records only"), old) }
        if !none.isEmpty {
            small(L("没有找到：", "Not found: ") + none.map(\.kit.tool.name).joined(separator: L("、", ", ")))
        }
    }

    private func list(_ title: String, _ all: [Finding]) -> some View {
        Card {
            VStack(alignment: .leading, spacing: 10) {
                Text(title).font(.system(size: 13, weight: .semibold))
                ForEach(all) { f in
                    if f.id != all[0].id { Divider() }
                    line(f)
                }
            }
        }
    }

    /// WorkBuddy's pass is still in the keychain; it can be removed even when the app is gone.
    private func holdsPass(_ f: Finding) -> Bool { f.kit.agent == .workbuddy && store.workbuddy.signedIn }

    private func line(_ f: Finding) -> some View {
        HStack(alignment: .center, spacing: 10) {
            RoundedRectangle(cornerRadius: 2).fill(f.kit.tool.color).frame(width: 8, height: 8)
            VStack(alignment: .leading, spacing: 3) {
                Text(f.kit.tool.name).fontWeight(.medium)
                small(f.proofs.map(\.name).joined(separator: " · "))
                    .help(f.proofs.map { "\($0.name): " + ($0.place.path as NSString).abbreviatingWithTildeInPath }.joined(separator: "\n"))
                if f.kit.agent == .workbuddy, !store.signingIn, let p = store.problems[.workbuddy], p != .signedOut {
                    small(p.text(.workbuddy), Paint.warn)
                }
            }
            Spacer(minLength: 0)
            if holdsPass(f) && !f.hasLimits { Button(L("退出登录", "Sign out")) { store.signOutWorkBuddy() }.controlSize(.small) }
            if let a = f.kit.agent, f.hasLimits {
                if a == .workbuddy {
                    if store.signingIn {
                        small(L("请在浏览器里完成登录…", "Please sign in in the browser…"))
                        Button(L("取消", "Cancel")) { store.cancelSignIn() }.controlSize(.small)
                    } else if store.workbuddy.signedIn {
                        Button(L("退出登录", "Sign out")) { store.signOutWorkBuddy() }.controlSize(.small)
                    } else {
                        Button(L("用浏览器登录", "Sign in with the browser")) { store.signInWorkBuddy() }.controlSize(.small)
                    }
                } else if store.problems[a] == .signedOut, let c = a.signIn {
                    small(L("没有登录，在终端运行 \(c)", "Not signed in; run \(c) in Terminal")).textSelection(.enabled)
                }
                Text(L("额度", "Limits")).foregroundStyle(Paint.soft)
                Toggle(L("\(a.name) 的额度", "Limits of \(a.name)"), isOn: Binding(get: { !store.hidden.contains(a) }, set: { if $0 { store.hidden.remove(a) } else { store.hidden.insert(a) } }))
                    .labelsHidden().toggleStyle(.switch).controlSize(.small)
            } else if f.leftover {
                small(L("程序不在了，旧用量仍会统计", "The program is gone; its past usage still counts"))
            } else if f.needsProgram {
                small(L("没有命令行程序，查不到额度", "Its limits need the command line program"))
            } else {
                small(L("只统计用量，没有可查的额度", "Usage only; it has no limits to read"))
            }
        }
    }

    // MARK: Data and about

    @ViewBuilder private var data: some View {
        Card {
            VStack(spacing: 12) {
                row(L("价格表", "Price list"), L("费用按公开价格估算，不是账单。更新需要联网。", "Costs are estimates from public prices, not a bill. Updating goes online.")) {
                    if store.busy { ProgressView().controlSize(.small) }
                    Button(L("更新", "Update")) { store.refresh(prices: true) }.disabled(store.busy)
                }
                if let e = store.error { small(e.text, Paint.warn).frame(maxWidth: .infinity, alignment: .leading).textSelection(.enabled) }
                else if let n = store.note { small(n.text).frame(maxWidth: .infinity, alignment: .leading) }
                Divider()
                row(L("日期按哪个时区划分", "Time zone of the days"), L("想换时区，改 ~/.config/tokscale/settings.json 里的 scanner.bucketTimezone，比如 Europe/London。",
                                                          "To change it, edit scanner.bucketTimezone in ~/.config/tokscale/settings.json, for example to Europe/London.")) {
                    Text(store.zone.identifier).foregroundStyle(Paint.soft)
                }
            }
        }
        Card {
            VStack(alignment: .leading, spacing: 6) {
                Text(L("隐私", "Privacy")).fontWeight(.medium)
                small(L("用量只读本机记录，统计时由 macOS 禁止联网，不上传。", "The usage comes from records on this Mac. macOS blocks the network while they are counted, and nothing is uploaded."))
                small(privacyText())
            }
        }
        Card {
            row("TokenPanel " + (Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? ""), L("统计程序是 tokscale（MIT）。", "The counting is done by tokscale (MIT).")) {
                Button(L("在 GitHub 看源码", "Source on GitHub")) { NSWorkspace.shared.open(URL(string: "https://github.com/zhy-ai0626/TokenPanel")!) }
            }
        }
    }
}
