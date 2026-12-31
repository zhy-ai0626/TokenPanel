import Charts
import SwiftUI

private func adaptive(_ light: UInt32, _ dark: UInt32) -> Color {
    func c(_ v: UInt32) -> NSColor {
        NSColor(srgbRed: CGFloat(v >> 16 & 255) / 255, green: CGFloat(v >> 8 & 255) / 255, blue: CGFloat(v & 255) / 255, alpha: 1)
    }
    return Color(nsColor: NSColor(name: nil) { $0.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua ? c(dark) : c(light) })
}

enum Paint {
    static let back = adaptive(0xf4f4f5, 0x101011)
    static let card = adaptive(0xffffff, 0x191919)
    static let edge = adaptive(0xe2e2e5, 0x2c2c2e)
    static let track = adaptive(0xe9e9ec, 0x2c2c2e)
    static let text = adaptive(0x191919, 0xefefef)
    static let soft = adaptive(0x666666, 0x9c9c9c)
    static let warn = adaptive(0xb45309, 0xe9a23b)
}

extension Tool {
    var color: Color {
        switch self {
        case .codex: adaptive(0x257de0, 0x338ced)
        case .claude: adaptive(0xf47230, 0xe76624)
        case .antigravity: adaptive(0x00b894, 0x00a888)
        case .opencode: adaptive(0xf2a600, 0xd28e05)
        case .codebuddy: adaptive(0xee7fac, 0xe24d8b)
        case .copilot: adaptive(0x008a17, 0x0aac23)
        case .zcode: adaptive(0x6a4ce2, 0x9887ef)
        case .workbuddy: adaptive(0xec4647, 0xeb6263)
        case .dsh: adaptive(0x8e8e93, 0x8e8e93)
        case .other: adaptive(0x5c5c61, 0x5c5c61)
        }
    }
}

private struct TightKey: EnvironmentKey { static let defaultValue = false }
private extension EnvironmentValues {
    /// Lower cards, for the page with rings.
    var tight: Bool { get { self[TightKey.self] } set { self[TightKey.self] = newValue } }
}

private struct Card<Content: View>: View {
    @Environment(\.tight) private var tight
    @ViewBuilder var content: Content
    var body: some View {
        content.padding(.horizontal, 12).padding(.vertical, tight ? 9 : 12).frame(maxWidth: .infinity, alignment: .leading)
            .background(Paint.card, in: RoundedRectangle(cornerRadius: 8))
            .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(Paint.edge))
    }
}

private struct Choice<T: Hashable>: View {
    var items: [(T, String)]
    @Binding var pick: T
    var body: some View {
        HStack(spacing: 2) {
            ForEach(items, id: \.0) { value, name in
                Button { pick = value } label: {
                    Text(name).font(.system(size: 12, weight: pick == value ? .semibold : .regular))
                        .foregroundStyle(pick == value ? Paint.text : Paint.soft)
                        .padding(.horizontal, 10).padding(.vertical, 4)
                        .background(pick == value ? Paint.edge : .clear, in: RoundedRectangle(cornerRadius: 7))
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityAddTraits(pick == value ? .isSelected : [])
            }
        }
        .padding(2).background(Paint.card, in: RoundedRectangle(cornerRadius: 9))
        .overlay(RoundedRectangle(cornerRadius: 9).strokeBorder(Paint.edge))
    }
}

struct PanelView: View {
    @ObservedObject var store: Store
    /// Off only for picture tests, where a scroll view draws nothing.
    var scrolls = true

    var body: some View {
        VStack(spacing: 0) {
            header
            Divider()
            if scrolls {
                ScrollView {
                    main.background(GeometryReader { g in
                        Color.clear.onAppear { store.fullHeight = g.size.height + 78 }
                            .onChange(of: g.size.height) { _, h in store.fullHeight = h + 78 }   // 78: header and footer
                    })
                }
            } else { main }
            Divider()
            footer
        }
        .foregroundStyle(Paint.text)
        .background(Paint.back)
    }

    private var header: some View {
        HStack(spacing: 10) {
            Text("Token 用量").font(.system(size: 15, weight: .bold))
            Spacer()
            if store.busy { ProgressView().controlSize(.small) }
            Button { store.refresh(); store.askQuotas(after: 20) } label: { Image(systemName: "arrow.clockwise") }
                .buttonStyle(.plain).disabled(store.busy && !store.quietly).help("重新统计").accessibilityLabel("重新统计")
            Menu {
                Picker("菜单栏显示", selection: $store.menuBar) {
                    Text("今天的 Token").tag("tokens"); Text("今天的估算费用").tag("cost"); Text("只显示图标").tag("none")
                }
                Toggle("在程序坞显示", isOn: $store.dock)
                Menu("显示哪些额度") {
                    ForEach(store.agents, id: \.self) { a in
                        Toggle(a.name, isOn: Binding(get: { !store.hidden.contains(a) },
                                                     set: { if $0 { store.hidden.remove(a) } else { store.hidden.insert(a) } }))
                    }
                }
                if store.workbuddy.signedIn { Button("退出 WorkBuddy 登录") { store.signOutWorkBuddy() } }
                Button("更新价格表（需要联网）") { store.refresh(prices: true) }.disabled(store.busy)
                Divider()
                Button("退出 TokenPanel") { NSApp.terminate(nil) }
            } label: { Image(systemName: "gearshape") }
                .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize().help("设置").accessibilityLabel("设置")
        }
        .padding(.horizontal, 16).padding(.vertical, 11)
    }

    private var main: some View {
        VStack(alignment: .leading, spacing: store.pie ? 8 : 12) {
            if let e = store.error {
                Label(e, systemImage: "exclamationmark.triangle.fill").font(.system(size: 12)).foregroundStyle(Paint.warn)
                    .textSelection(.enabled)
            }
            if !store.shownAgents.isEmpty { QuotaCard(store: store) }
            if let r = store.report {
                HStack {
                    Choice(items: Span.allCases.map { ($0, $0.rawValue) }, pick: $store.span)
                    Spacer()
                    Choice(items: [(false, "条形图"), (true, "饼图")], pick: $store.pie)
                }
                Cards(total: r.total, compact: store.pie)
                Trend(report: r, byCost: $store.byCost, only: $store.only, compact: store.pie)
                Shares(report: r, store: store)
                Text(notes(r)).font(.system(size: store.pie ? 10 : 11)).foregroundStyle(Paint.soft).fixedSize(horizontal: false, vertical: true)
            } else if store.error == nil {
                HStack { Spacer(); ProgressView("正在读取本机记录…"); Spacer() }.padding(.vertical, 120)
            }
        }
        .environment(\.tight, store.pie)
        .padding(.horizontal, 16).padding(.vertical, store.pie ? 10 : 16)
    }

    private func notes(_ r: Report) -> String {
        var s = "费用按公开价格估算，不是账单。隔离派活的记录删掉后不会算进来。"
        if store.pie && r.total.unpriced > 0 {
            s = "费用是估算，不是账单；带 + 的还缺 \(tokenText(r.total.unpriced)) 没有价格的 Token。隔离派活删掉的记录不算在内。"
        } else {
        if r.total.unpriced > 0 { s += "有 \(tokenText(r.total.unpriced)) Token 找不到价格，没有计入费用。" }
        if r.total.unpriced > 0 || r.total.partlyPriced { s += "带 + 的金额还缺这一部分。" }
        }
        if store.zone.secondsFromGMT(for: store.now) != TimeZone.current.secondsFromGMT(for: store.now) {
            s += "日期按 \(store.zone.identifier) 时间划分，和这台 Mac 现在的时区不同，改法见 README。"
        }
        return s
    }

    private var footer: some View {
        HStack {
            Image(systemName: "lock.fill")
            Text("用量只读本机记录，不上传").help("额度由各工具用自己的登录去查，会联网；这个 App 不读取它们的密码或登录凭证。WorkBuddy 例外：在浏览器登录后，凭证存在这台 Mac 的钥匙串里，只发给 www.workbuddy.ai 查积分。")
            Spacer()
            if let n = store.note { Text(n) }
            if let s = store.snap { Text("更新于 " + agoText(s.updated, now: store.now)) }
        }
        .font(.system(size: 11)).foregroundStyle(Paint.soft).padding(.horizontal, 16).padding(.vertical, 8)
    }
}

/// One line for each tool: its limits side by side, or why there are none.
private struct QuotaCard: View {
    @ObservedObject var store: Store
    @Environment(\.tight) private var tight

    var body: some View {
        Card {
            VStack(alignment: .leading, spacing: tight ? 6 : 10) {
                HStack {
                    Text("额度").font(.system(size: 13, weight: .semibold))
                    Text("已用比例").font(.system(size: 11)).foregroundStyle(Paint.soft)
                    Spacer()
                    if tight { Text("停在上面看重置时间").font(.system(size: 11)).foregroundStyle(Paint.soft) }
                }
                ForEach(store.shownAgents, id: \.self) { a in
                    HStack(alignment: .top, spacing: 12) {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(a.name).font(.system(size: 12, weight: .medium)).lineLimit(1)
                            if let t = tight ? age(a) : under(a) { Text(t).font(.system(size: 10)).foregroundStyle(Paint.soft).lineLimit(1) }
                        }
                        .frame(width: 88, alignment: .leading)
                        .help(under(a) ?? a.name)
                        row(a)
                    }
                }
            }
        }
    }

    /// Plan, and the age of figures that are not fresh.
    private func under(_ a: Agent) -> String? {
        guard let q = store.quotas[a] else { return nil }
        return age(a) ?? q.plan
    }

    private func age(_ a: Agent) -> String? {
        guard let q = store.quotas[a], store.now.timeIntervalSince(q.seen) > 20 * 60 else { return nil }
        return agoText(q.seen, now: store.now) + "的记录"
    }

    @ViewBuilder private func row(_ a: Agent) -> some View {
        if let q = store.quotas[a] {
            let pairs = stride(from: 0, to: q.limits.count, by: 2).map { Array(q.limits[$0..<min($0 + 2, q.limits.count)]) }
            VStack(spacing: tight ? 5 : 8) {
                ForEach(Array(pairs.enumerated()), id: \.offset) { _, pair in
                    HStack(alignment: .top, spacing: 16) {
                        ForEach(Array(pair.enumerated()), id: \.offset) { _, l in cell(l) }
                        if pair.count == 1 && q.limits.count > 1 { Color.clear.frame(height: 1).frame(maxWidth: .infinity) }
                    }
                }
            }
        } else {
            HStack(spacing: 8) {
                if a == .workbuddy && store.signingIn {
                    Text("请在浏览器里完成登录…").foregroundStyle(Paint.soft)
                    Button("取消") { store.cancelSignIn() }.controlSize(.mini)
                } else {
                    let said = store.problems[a]?.text(a) ?? "正在读取…"
                    Text(said).foregroundStyle(Paint.soft).help(said)
                    if a == .workbuddy && store.problems[a] != nil {
                        Button(store.workbuddy.signedIn ? "重新登录" : "用浏览器登录") { store.signInWorkBuddy() }.controlSize(.mini)
                            .help("登录凭证存在这台 Mac 的钥匙串里，只发给 www.workbuddy.ai 查积分。")
                    } else if store.problems[a] == .signedOut, let c = a.signIn {
                        Text("在终端运行 \(c)").foregroundStyle(Paint.soft).textSelection(.enabled)
                    }
                }
                Spacer(minLength: 0)
            }
            .font(.system(size: 11)).lineLimit(1)
        }
    }

    private func cell(_ l: Limit) -> some View {
        let over = l.resets.map { $0 <= store.now } ?? false   // The figure belongs to a period that has ended.
        let name = [l.group, l.label].compactMap { $0 }.joined(separator: " ")
        let value = over ? "—" : l.left.map { "剩 " + tokenText(Int($0)) } ?? percentText(l.used)
        let when = l.resets.map { untilText($0, now: store.now) }
        let hot = !over && l.used >= 0.8
        return VStack(spacing: 4) {
            HStack(spacing: 6) {
                Text(name).foregroundStyle(Paint.soft).lineLimit(1).layoutPriority(1)
                if tight { Meter(part: over ? 0 : l.used, color: hot ? Paint.warn : Paint.text).frame(minWidth: 24) } else { Spacer(minLength: 4) }
                Text(value).fontWeight(.semibold).foregroundStyle(hot ? Paint.warn : Paint.text).fixedSize()
            }
            if !tight {
                Meter(part: over ? 0 : l.used, color: hot ? Paint.warn : Paint.text)
                if let when { Text(when).font(.system(size: 10)).foregroundStyle(Paint.soft).frame(maxWidth: .infinity, alignment: .leading) }
            }
        }
        .font(.system(size: 11).monospacedDigit()).frame(maxWidth: .infinity)
        .contentShape(Rectangle())
        .help([name, over ? nil : "已用 " + percentText(l.used), when].compactMap { $0 }.joined(separator: "，"))
        .accessibilityElement(children: .combine)
    }
}

private struct Meter: View {
    var part: Double
    var color: Color
    var body: some View {
        GeometryReader { g in
            ZStack(alignment: .leading) {
                Capsule().fill(Paint.track)
                Capsule().fill(color).frame(width: part > 0 ? max(3, g.size.width * min(1, part)) : 0)
            }
        }
        .frame(height: 6).accessibilityHidden(true)
    }
}

private struct Cards: View {
    var total: Usage
    /// The small line moves into the hover text.
    var compact: Bool
    var body: some View {
        HStack(spacing: 8) {
            card("估算费用", costText(of: total), "按公开价格")
            card("总 Token", tokenText(total.total), "含缓存")
            card("不含缓存读取", tokenText(total.withoutCacheRead), total.total > 0
                 ? "缓存占 \(String(format: "%.0f", Double(total.cacheRead) / Double(total.total) * 100))%" : "—")
            card("请求数", total.requests.formatted(), "模型回复次数")
        }
    }
    private func card(_ name: String, _ value: String, _ small: String) -> some View {
        Card {
            VStack(alignment: .leading, spacing: 4) {
                Text(name).font(.system(size: 11)).foregroundStyle(Paint.soft)
                Text(value).font(.system(size: 18, weight: .bold).monospacedDigit()).lineLimit(1).minimumScaleFactor(0.6)
                if !compact { Text(small).font(.system(size: 10)).foregroundStyle(Paint.soft) }
            }
        }
        .help(small)
        .accessibilityElement(children: .combine)
    }
}

private struct Trend: View {
    var report: Report
    @Binding var byCost: Bool
    @Binding var only: Tool?
    /// Lower, and without the legend, which the pie below repeats.
    var compact: Bool
    @State private var hover: Int?

    private var height: CGFloat { compact ? 70 : 170 }
    private func amount(_ u: Usage) -> Double { byCost ? u.cost : Double(u.total) }
    private func text(_ u: Usage) -> String { byCost ? costText(of: u) : tokenText(u.total) }

    var body: some View {
        let used = Tool.allCases.filter { t in report.buckets.contains { ($0.parts[t]?.total ?? 0) > 0 } }
        Card {
            VStack(alignment: .leading, spacing: 10) {
                HStack {
                    Text(report.unit + "趋势").font(.system(size: 13, weight: .semibold))
                    if let t = only {
                        Button("只看 \(t.name)  ✕") { only = nil }.buttonStyle(.plain).font(.system(size: 12)).foregroundStyle(Paint.soft).lineLimit(1)
                    }
                    Spacer()
                    Choice(items: [(false, "Token"), (true, "费用")], pick: $byCost)
                }
                if used.isEmpty {
                    Text("这段时间没有用量").font(.system(size: 12)).foregroundStyle(Paint.soft)
                        .frame(maxWidth: .infinity, minHeight: height)
                } else if byCost && report.total.cost == 0 {
                    Text(report.total.unpriced > 0 || report.total.partlyPriced ? "这段时间的用量找不到价格" : "这段时间的用量没有产生费用")
                        .font(.system(size: 12)).foregroundStyle(Paint.soft).frame(maxWidth: .infinity, minHeight: height)
                } else {
                    chart(used).frame(height: height)
                    if !compact { legend(used) }
                }
            }
        }
    }

    private struct Piece: Identifiable {
        var column: Int, tool: Tool, from: Double, to: Double, top: Bool
        var id: Int { column * 100 + Tool.allCases.firstIndex(of: tool)! }
    }

    /// The stacked pieces of every column, with a hairline gap between two tools.
    private func pieces(_ used: [Tool]) -> [Piece] {
        let sums = report.buckets.map { b in used.reduce(0.0) { $0 + amount(b.parts[$1] ?? Usage()) } }
        let gap = (sums.max() ?? 0) / 170
        return report.buckets.enumerated().flatMap { i, b -> [Piece] in
            let here = used.filter { amount(b.parts[$0] ?? Usage()) > 0 }
            var y = 0.0
            return here.map { t in
                let v = amount(b.parts[t]!), last = t == here.last
                defer { y += v }
                return Piece(column: i, tool: t, from: y, to: y + (last || v < 3 * gap ? v : v - gap), top: last)
            }
        }
    }

    private func axis(_ v: Double) -> String {
        if v == 0 { return "0" }
        if byCost { return "$" + v.formatted(.number.precision(v < 0.1 ? .significantDigits(1...2) : .fractionLength(0...2))) }
        for (size, unit) in [(1e9, "B"), (1e6, "M"), (1e3, "K")] where v >= size {
            return (v / size).formatted(.number.grouping(.never).precision(.fractionLength(0...2))) + unit
        }
        return Int(v).formatted()
    }

    private func chart(_ used: [Tool]) -> some View {
        let n = report.buckets.count
        let every = max(1, Int((Double(n) / 7).rounded(.up)))
        return Chart(pieces(used)) { p in
            RectangleMark(xStart: .value("时间", Double(p.column) - 0.36), xEnd: .value("时间", Double(p.column) + 0.36),
                          yStart: .value("用量", p.from), yEnd: .value("用量", p.to))
                .foregroundStyle(p.tool.color)
                .cornerRadius(p.top ? (report.buckets.count > 40 ? 1 : 2) : 0)
                .opacity(hover == nil || hover == p.column ? 1 : 0.45)
        }
        .chartXScale(domain: -0.6...(Double(n) - 0.4))
        .chartXAxis {
            AxisMarks(values: stride(from: n > 24 ? every / 2 : 0, to: n, by: every).map(Double.init)) { v in
                AxisValueLabel(anchor: .top) { if let i = v.as(Double.self) { Text(report.buckets[Int(i)].label).fixedSize().foregroundStyle(Paint.soft) } }
            }
        }
        .chartYAxis {
            AxisMarks(position: .leading, values: .automatic(desiredCount: compact ? 3 : 4)) { v in
                AxisGridLine().foregroundStyle(Paint.edge)
                AxisValueLabel { if let y = v.as(Double.self) { Text(axis(y)).foregroundStyle(Paint.soft) } }
            }
        }
        .chartOverlay { proxy in
            GeometryReader { g in
                let plot = proxy.plotFrame.map { g[$0] } ?? .zero
                Rectangle().fill(.clear).contentShape(Rectangle())
                    .onContinuousHover { phase in
                        if case .active(let p) = phase, let x = proxy.value(atX: p.x - plot.minX, as: Double.self) {
                            let i = Int(x.rounded())
                            hover = report.buckets.indices.contains(i) ? i : nil
                        } else { hover = nil }
                    }
                if let i = hover, report.buckets.indices.contains(i) {
                    let x = plot.minX + (proxy.position(forX: Double(i)) ?? 0)
                    let left = x > g.size.width / 2
                    tip(report.buckets[i]).frame(width: 200)
                        .offset(x: left ? x - 212 : x + 12, y: 0)
                        .allowsHitTesting(false)
                }
            }
        }
        .accessibilityLabel(report.unit + "用量趋势，具体数字见下面的列表")
    }

    private func tip(_ b: Bucket) -> some View {
        var sum = Usage()
        b.parts.values.forEach { sum += $0 }
        let rows = b.parts.filter { $0.value.total > 0 }.sorted { amount($0.value) > amount($1.value) }
        var rest = Usage()
        rows.dropFirst(6).forEach { rest += $0.value }
        return VStack(alignment: .leading, spacing: 4) {
            Text(b.title).font(.system(size: 11)).foregroundStyle(Paint.soft)
            Text(text(sum)).font(.system(size: 13, weight: .bold))
            ForEach(Array(rows.prefix(6)), id: \.key) { t, u in
                HStack(spacing: 5) {
                    RoundedRectangle(cornerRadius: 2).fill(t.color).frame(width: 8, height: 8)
                    Text(t.name); Spacer(); Text(text(u))
                }
                .font(.system(size: 11).monospacedDigit())
            }
            if rows.count > 6 {
                HStack { Text("其余 \(rows.count - 6) 个"); Spacer(); Text(text(rest)) }.font(.system(size: 11).monospacedDigit())
            }
        }
        .padding(8).background(Paint.card, in: RoundedRectangle(cornerRadius: 6))
        .overlay(RoundedRectangle(cornerRadius: 6).strokeBorder(Paint.edge)).shadow(color: .black.opacity(0.2), radius: 5, y: 2)
    }

    @ViewBuilder private func legend(_ used: [Tool]) -> some View {
        if used.count > 1 {
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 108), alignment: .leading)], alignment: .leading, spacing: 4) {
                ForEach(used) { t in
                    HStack(spacing: 5) {
                        RoundedRectangle(cornerRadius: 2).fill(t.color).frame(width: 8, height: 8)
                        Text(t.name).lineLimit(1)
                    }
                }
            }
            .font(.system(size: 11)).foregroundStyle(Paint.soft)
        }
    }
}

private struct Row: View {
    var name: String
    var color: Color
    var usage: Usage
    var most: Int
    var body: some View {
        HStack(spacing: 10) {
            Text(name).lineLimit(1).truncationMode(.middle).frame(width: 128, alignment: .leading)
            Meter(part: most > 0 ? Double(usage.total) / Double(most) : 0, color: color)
            Text(tokenText(usage.total)).fontWeight(.semibold).frame(width: 62, alignment: .trailing)
            Text(costText(of: usage)).foregroundStyle(Paint.soft).frame(width: 62, alignment: .trailing)
        }
        .font(.system(size: 12).monospacedDigit())
        .help("新输入 \(tokenText(usage.input)) · 输出 \(tokenText(usage.output)) · 推理 \(tokenText(usage.reasoning))\n缓存读取 \(tokenText(usage.cacheRead)) · 缓存写入 \(tokenText(usage.cacheWrite)) · 请求 \(usage.requests)")
        .accessibilityElement(children: .combine)
    }
}

private struct Share: Identifiable {
    var name: String, usage: Usage, color: Color, tool: Tool?
    /// What "其他" is made of.
    var parts: [Share] = []
    var id: String { name }
    func holds(_ t: Tool) -> Bool { tool == t || parts.contains { $0.tool == t } }
}

private struct Shares: View {
    var report: Report
    @ObservedObject var store: Store
    @State private var open = false

    private func pick(_ t: Tool) { store.only = store.only == t ? nil : t }

    var body: some View {
        if !report.tools.isEmpty {
            let tools = report.tools.map { Share(name: $0.tool.name, usage: $0.usage, color: $0.tool.color, tool: $0.tool) }
            if store.pie {
                HStack(alignment: .top, spacing: 8) {
                    RingCard(title: "工具分布", icon: "terminal", all: tools, only: store.only, pick: pick, wide: models.isEmpty)
                    if !models.isEmpty { RingCard(title: "模型分布", icon: "cpu", all: modelShares, only: nil, pick: nil, wide: false) }
                }
                .fixedSize(horizontal: false, vertical: true)
            } else {
                Card {
                    VStack(alignment: .leading, spacing: 4) {
                        HStack {
                            Text("按工具").font(.system(size: 13, weight: .semibold))
                            Spacer()
                            Text("点一行只看这个工具").font(.system(size: 11)).foregroundStyle(Paint.soft)
                        }
                        .padding(.bottom, 2)
                        ForEach(tools) { s in
                            Button { pick(s.tool!) } label: {
                                Row(name: s.name, color: s.color, usage: s.usage, most: tools[0].usage.total)
                                    .padding(.vertical, 3).contentShape(Rectangle())
                                    .opacity(store.only == nil || store.only == s.tool ? 1 : 0.4)
                            }
                            .buttonStyle(.plain).accessibilityAddTraits(store.only == s.tool ? .isSelected : [])
                        }
                    }
                }
                if !models.isEmpty { modelBars }
            }
            if report.models == nil {
                Text("“24 小时”只能按工具统计；想看各个模型，请选“今天”或更长的时间。").font(.system(size: 11)).foregroundStyle(Paint.soft)
            }
        }
    }

    private var models: [(name: String, usage: Usage, tool: Tool)] { report.models ?? [] }

    /// Every model in a shade of its tool's colour.
    private var modelShares: [Share] {
        let shades = [1, 0.72, 0.5, 0.34, 0.24, 0.17]
        var seen: [Tool: Int] = [:]
        return models.map { m in
            let n = seen[m.tool, default: 0]
            seen[m.tool] = n + 1
            return Share(name: m.name, usage: m.usage, color: m.tool.color.opacity(shades[min(n, shades.count - 1)]), tool: nil)
        }
    }

    private var modelBars: some View {
        Card {
            VStack(alignment: .leading, spacing: 10) {
                Text("按模型").font(.system(size: 13, weight: .semibold))
                ForEach(open ? models : Array(models.prefix(6)), id: \.name) { m in
                    Row(name: m.name, color: Paint.soft, usage: m.usage, most: models[0].usage.total).help(m.name)
                }
                if models.count > 6 {
                    Button(open ? "收起" : "展开全部 \(models.count) 个") { open.toggle() }
                        .buttonStyle(.plain).font(.system(size: 11)).foregroundStyle(Paint.soft)
                }
            }
        }
    }
}

private struct Slice: Shape {
    var from: Double, to: Double   // shares of the whole circle, clockwise from the top
    func path(in r: CGRect) -> Path {
        let c = CGPoint(x: r.midX, y: r.midY), outer = min(r.width, r.height) / 2
        var p = Path()
        p.addArc(center: c, radius: outer, startAngle: .degrees(from * 360 - 90), endAngle: .degrees(to * 360 - 90), clockwise: false)
        p.addArc(center: c, radius: outer * 0.74, startAngle: .degrees(to * 360 - 90), endAngle: .degrees(from * 360 - 90), clockwise: true)
        p.closeSubpath()
        return p
    }
}

/// A ring with the total inside and the figures listed under it, after Vibe Usage's distribution cards.
private struct RingCard: View {
    var title: String, icon: String
    var all: [Share]
    var only: Tool?
    var pick: ((Tool) -> Void)?
    /// The list stands beside the ring instead of under it.
    var wide: Bool
    @State private var byCost = false
    @State private var hover: String?

    private func amount(_ u: Usage) -> Double { byCost ? u.cost : Double(u.total) }
    private func value(_ u: Usage) -> String { byCost ? costText(of: u) : tokenText(u.total) }
    private func faded(_ s: Share) -> Bool { hover.map { $0 != s.name } ?? only.map { !s.holds($0) } ?? false }
    private var sum: Usage { all.reduce(into: Usage()) { $0 += $1.usage } }

    /// The six largest, and the others as one.
    private var shares: [Share] {
        let sorted = all.enumerated().sorted { (amount($1.element.usage), $0.offset) < (amount($0.element.usage), $1.offset) }.map(\.element)
        guard sorted.count > 7 else { return sorted }
        let rest = Array(sorted.dropFirst(6))
        return sorted.prefix(6) + [Share(name: "其他", usage: rest.reduce(into: Usage()) { $0 += $1.usage }, color: Paint.soft.opacity(0.55), tool: nil, parts: rest)]
    }

    var body: some View {
        let shares = shares, whole = sum
        Card {
            VStack(alignment: .leading, spacing: 8) {
                HStack(spacing: 5) {
                    Image(systemName: icon).font(.system(size: 11)).foregroundStyle(Paint.soft).frame(width: 14)
                    Text(title).font(.system(size: 13, weight: .semibold))
                    Spacer()
                    Choice(items: [(false, "Token"), (true, "费用")], pick: $byCost)
                }
                if amount(whole) == 0 {
                    Text(whole.unpriced > 0 || whole.partlyPriced ? "这段时间的用量找不到价格" : "这段时间的用量没有产生费用")
                        .font(.system(size: 12)).foregroundStyle(Paint.soft).frame(maxWidth: .infinity, minHeight: 90)
                } else if wide {
                    HStack(spacing: 28) { ring(shares, whole); list(shares, whole) }
                } else {
                    VStack(spacing: 8) { ring(shares, whole); list(shares, whole) }
                }
            }
            .frame(maxHeight: .infinity, alignment: .top)
        }
    }

    private func ring(_ shares: [Share], _ whole: Usage) -> some View {
        var at = 0.0
        let parts = shares.map { s -> (Share, Double, Double) in
            let from = at
            at += amount(s.usage) / amount(whole)
            return (s, from, at)
        }
        let shown = shares.first { $0.name == hover } ?? shares.first { only != nil && $0.tool == only }
        return ZStack {
            Circle().strokeBorder(Paint.track, lineWidth: 4)
            ZStack {
                ForEach(parts, id: \.0.id) { s, from, to in
                    let slice = Slice(from: from, to: to).fill(s.color)
                        .overlay(Slice(from: from, to: to).stroke(Paint.card, lineWidth: shares.count > 1 ? 0.8 : 0))
                        .opacity(faded(s) ? 0.3 : 1)
                        .contentShape(Slice(from: from, to: to))
                    Group {
                        if let t = s.tool, let pick { Button { pick(t) } label: { slice }.buttonStyle(.plain) } else { slice }
                    }
                    .contentShape(Slice(from: from, to: to))
                    .onHover { inside in if inside { hover = s.name } else if hover == s.name { hover = nil } }
                    .help(details(s, whole))
                }
            }
            .padding(5)
            VStack(spacing: 1) {
                Text(shown.map { shareText(amount($0.usage), of: amount(whole)) } ?? (byCost ? "费用" : "Token")).font(.system(size: 9)).foregroundStyle(Paint.soft)
                Text(value(shown?.usage ?? whole)).font(.system(size: 12, weight: .bold).monospacedDigit()).lineLimit(1).minimumScaleFactor(0.7)
            }
            .frame(width: 54).allowsHitTesting(false)
        }
        .frame(width: 88, height: 88)
        .accessibilityHidden(true)   // The list says the same.
    }

    private func details(_ s: Share, _ whole: Usage) -> String {
        let more = s.parts.prefix(12).map { "\n· \($0.name)  \(value($0.usage))" }.joined() + (s.parts.count > 12 ? "\n· 还有 \(s.parts.count - 12) 个" : "")
        return "\(s.name) \(shareText(amount(s.usage), of: amount(whole)))\n\(tokenText(s.usage.total)) Token · \(costText(of: s.usage)) · 请求 \(s.usage.requests)" + more
    }

    private func list(_ shares: [Share], _ whole: Usage) -> some View {
        VStack(spacing: 0) { ForEach(shares) { line($0, whole) } }
    }

    @ViewBuilder private func line(_ s: Share, _ whole: Usage) -> some View {
        let row = HStack(spacing: 6) {
            Circle().fill(s.color).frame(width: 7, height: 7)
            Text(s.name).lineLimit(1).truncationMode(.middle).frame(maxWidth: .infinity, alignment: .leading)
            Text(value(s.usage)).lineLimit(1).fixedSize()
            Text(shareText(amount(s.usage), of: amount(whole))).foregroundStyle(Paint.soft).lineLimit(1).fixedSize().frame(width: 38, alignment: .trailing)
        }
        .font(.system(size: 11).monospacedDigit()).padding(.vertical, 1).contentShape(Rectangle())
        .opacity(faded(s) ? 0.45 : 1)
        .onHover { inside in if inside { hover = s.name } else if hover == s.name { hover = nil } }
        .help(details(s, whole))
        .accessibilityElement(children: .combine)
        if let t = s.tool, let pick {
            Button { pick(t) } label: { row }.buttonStyle(.plain).accessibilityAddTraits(only == t ? .isSelected : [])
        } else { row }
    }
}
