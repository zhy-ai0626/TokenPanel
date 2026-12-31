import AppKit

// Which tools are on this Mac. A folder in the home directory alone proves little: it stays after a tool is removed, and
// other programs create some of them. So a tool counts as installed when its program or its app is here, and only files
// that the tool itself writes count as its records.

/// One tool as it is installed, with everything that can show it.
struct Kit {
    /// Its name and colour in the charts.
    var tool: Tool
    var command: String?
    var app: String?          // bundle identifier
    var records: [String]     // below the home folder
    /// Where its limits come from; nil when it has none that can be read.
    var agent: Agent?

    static let all = [
        Kit(tool: .claude, command: "claude", app: "com.anthropic.claudefordesktop", records: [".claude/projects", ".claude/history.jsonl"], agent: .claude),
        Kit(tool: .codex, command: "codex", app: "com.openai.codex", records: [".codex/sessions", ".codex/history.jsonl"], agent: .codex),
        Kit(tool: .antigravity, command: "agy", app: "com.google.antigravity", records: [".gemini/antigravity-cli/conversations", ".gemini/antigravity/conversations"], agent: .antigravity),
        Kit(tool: .copilot, command: "copilot", app: nil, records: [".copilot/session-state"], agent: .copilot),
        Kit(tool: .zcode, command: "zcode", app: "dev.zcode.app", records: [".zcode/v2/logs", ".zcode/v2/tasks-index.sqlite"], agent: .zcode),
        Kit(tool: .workbuddy, command: nil, app: "com.workbuddy.workbuddy-ai", records: [".workbuddy-ai/app", ".workbuddy-ai/artifact-index"], agent: .workbuddy),
        Kit(tool: .codebuddy, command: "codebuddy", app: nil, records: [".codebuddy/projects", ".codebuddy/history.jsonl"], agent: nil),
        Kit(tool: .opencode, command: "opencode", app: "ai.opencode.desktop", records: [".local/share/opencode/opencode.db"], agent: nil),
        Kit(tool: .dsh, command: nil, app: "com.deepseek.dsh", records: [".dsh/sessions", ".dsh/profiles"], agent: nil)
    ]
    static func of(_ a: Agent) -> Kit { all.first { $0.agent == a }! }
}

/// What was found of one tool.
struct Finding: Identifiable {
    var kit: Kit
    var program: URL?
    var app: URL?
    var records: URL?
    var id: Tool { kit.tool }

    var installed: Bool { program != nil || app != nil }
    /// Gone, but its records are still here and still count as usage.
    var leftover: Bool { !installed && records != nil }
    /// The limits of these tools are asked for through their command line program.
    var needsProgram: Bool { kit.agent?.asksProgram == true && installed && program == nil }
    var hasLimits: Bool { kit.agent != nil && installed && !needsProgram }

    var proofs: [(name: String, place: URL)] {
        [(L("命令行", "Command line"), program), (L("桌面版", "App"), app), (L("本机记录", "Records"), records)].compactMap { n, u in u.map { (n, $0) } }
    }
}

struct Finder {
    var home = FileManager.default.homeDirectoryForCurrentUser
    var folders = Finder.usualFolders()
    var app: (String) -> URL? = { NSWorkspace.shared.urlForApplication(withBundleIdentifier: $0) }

    /// An app started from the Dock does not get the terminal's PATH, so the usual places are listed here: the system's
    /// own list, the package managers, and the folders the tools' installers use.
    static func usualFolders(home h: String = NSHomeDirectory(), system: String = "/etc") -> [String] {
        let files = FileManager.default
        func lines(_ f: String) -> [String] {
            ((try? String(contentsOfFile: f, encoding: .utf8)) ?? "").split(separator: "\n").map { $0.trimmingCharacters(in: .whitespaces) }.filter { $0.hasPrefix("/") }
        }
        let more = ((try? files.contentsOfDirectory(atPath: system + "/paths.d")) ?? []).sorted().flatMap { lines(system + "/paths.d/" + $0) }
        let nodes = ((try? files.contentsOfDirectory(atPath: h + "/.nvm/versions/node")) ?? [])
            .sorted { $0.compare($1, options: .numeric) == .orderedDescending }.map { "\(h)/.nvm/versions/node/\($0)/bin" }
        let all = ["\(h)/.local/bin", "/opt/homebrew/bin", "/usr/local/bin", "\(h)/.claude/local", "\(h)/.opencode/bin", "\(h)/.npm-global/bin", "\(h)/.bun/bin",
                   "\(h)/.volta/bin", "\(h)/.asdf/shims", "\(h)/.local/share/mise/shims", "\(h)/Library/pnpm", "\(h)/.cargo/bin", "/opt/local/bin"]
            + nodes + lines(system + "/paths") + more
            // The ChatGPT app brings Codex along.
            + ["/Applications/ChatGPT.app/Contents/Resources/codex-cli/CodexCLI.app/Contents/MacOS", "/Applications/Codex.app/Contents/Resources"]
        var seen: Set<String> = []
        return all.filter { seen.insert($0).inserted }
    }

    func program(_ name: String) -> URL? {
        folders.lazy.map { URL(fileURLWithPath: $0).appendingPathComponent(name) }.first {
            var folder: ObjCBool = false
            return FileManager.default.fileExists(atPath: $0.path, isDirectory: &folder) && !folder.boolValue && FileManager.default.isExecutableFile(atPath: $0.path)
        }
    }

    func look(for k: Kit) -> Finding {
        Finding(kit: k, program: k.command.flatMap(program), app: k.app.flatMap(app),
                records: k.records.lazy.map(home.appendingPathComponent).first { FileManager.default.fileExists(atPath: $0.path) })
    }
    func look() -> [Finding] { Kit.all.map(look) }
}
