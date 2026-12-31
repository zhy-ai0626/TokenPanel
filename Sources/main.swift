import AppKit

/// `TokenPanel --dump` prints the figures the panel would show, to compare them with other counts.
func dump() -> Never {
    do {
        guard let engine = Engine.bundled() else { throw EngineError(words: Words("no engine", "no engine")) }
        let snap = try engine.load(last: { true }), now = wallTime(Date(), in: engine.zone)
        var out: [String: Any] = [:]
        for s in Span.allCases {
            let r = makeReport(snap, span: s, only: nil, now: now)
            var bars = 0
            r.buckets.forEach { $0.parts.values.forEach { bars += $0.total } }
            out[s.rawValue] = ["total": r.total.total, "cost": r.total.cost, "requests": r.total.requests, "bars": bars, "columns": r.buckets.count,
                               "models": Dictionary((r.models ?? []).map { ($0.name, $0.usage.total) }) { $1 },
                               "tools": Dictionary(uniqueKeysWithValues: r.tools.map { ($0.tool.rawValue, $0.usage.total) })] as [String: Any]
        }
        print(String(decoding: try JSONSerialization.data(withJSONObject: out, options: [.prettyPrinted, .sortedKeys]), as: UTF8.self))
        let asker = Asker()
        for a in asker.found() where a != .workbuddy {
            let began = Date(), r = asker.ask(a)
            print(a.name, String(format: "%.1fs", Date().timeIntervalSince(began)), r)
        }
        exit(0)
    } catch { FileHandle.standardError.write(Data((error.localizedDescription + "\n").utf8)); exit(1) }
}

if CommandLine.arguments.contains("--dump") { dump() }
MainActor.assumeIsolated {
    let app = NSApplication.shared
    let delegate = AppDelegate()
    app.delegate = delegate
    withExtendedLifetime(delegate) { app.run() }
}
