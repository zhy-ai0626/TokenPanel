import AppKit
import Security

/// WorkBuddy's credits. It has no command that tells them, so the user signs in in the browser, by the same steps the
/// WorkBuddy app uses: the site hands out a link, and answers with a pass once the user has signed in there. The pass
/// stays in the keychain of this Mac and is sent to www.workbuddy.ai only.
@MainActor
final class WorkBuddy: NSObject, URLSessionTaskDelegate {
    struct Pass: Codable, Equatable {
        var accessToken: String
        var refreshToken: String?
        var expiresAt: Double?      // Seconds since 1970.
        var domain: String?
        var user: String?
    }
    struct Drawer { var load: () -> Data?; var save: (Data?) -> Bool }

    static let site = URL(string: "https://www.workbuddy.ai")!
    private let drawer: Drawer, setup: URLSessionConfiguration, open: (URL) -> Void, pause: Double
    private lazy var web = URLSession(configuration: setup, delegate: self, delegateQueue: nil)
    /// Goes up with every sign-in and sign-out, so that late answers can be told apart.
    private var turn = 0
    private var pass: Pass?

    init(drawer: Drawer = .keychain, setup: URLSessionConfiguration = .ephemeral, pause: Double = 2, open: @escaping (URL) -> Void = { NSWorkspace.shared.open($0) }) {
        self.drawer = drawer; self.setup = setup; self.pause = pause; self.open = open
        setup.timeoutIntervalForRequest = 20
        setup.httpCookieStorage = nil; setup.urlCache = nil
        super.init()
        pass = drawer.load().flatMap { try? JSONDecoder().decode(Pass.self, from: $0) }
    }

    var signedIn: Bool { pass != nil }

    // MARK: Signing in

    /// Opens the browser and waits up to five minutes. nil: another attempt or a sign-out took its place.
    func signIn() async -> Result<Quota, QuotaProblem>? {
        turn += 1
        let mine = turn, until = Date().addingTimeInterval(300)
        let first = await call("POST", "/v2/plugin/auth/state?platform=workbuddy")
        guard turn == mine else { return nil }
        guard let d = first.data, let state = d["state"] as? String, let link = (d["authUrl"] as? String).flatMap(URL.init), Self.ours(link),
              let code = state.addingPercentEncoding(withAllowedCharacters: .alphanumerics) else { return .failure(.said(Words("网站没有给出登录链接", "The site gave no sign-in link") + first.why)) }
        open(link)
        while Date() < until {
            try? await Task.sleep(nanoseconds: UInt64(pause * 1e9))
            guard turn == mine else { return nil }
            let a = await call("GET", "/v2/plugin/auth/token?state=\(code)")
            guard turn == mine else { return nil }
            if var p = Self.pass(from: a.data, old: nil) {
                p.user = await number(of: p)
                guard turn == mine else { return nil }
                pass = p; keep()
                return await read()
            }
            // 11217: not signed in yet. Without an answer, or with trouble at the site, the next try may work.
            if a.status != 0 && a.status != 429 && a.status < 500 && a.code != 11217 { return .failure(.said(Words("登录没有完成", "The sign-in did not finish") + a.why)) }
        }
        return .failure(.said(Words("等了 5 分钟，没有完成登录", "No sign-in within 5 minutes")))
    }

    /// Stops waiting for the browser. An earlier sign-in stays.
    func cancel() { turn += 1 }

    /// The site files credits under the account's number.
    private func number(of p: Pass) async -> String? {
        let all = await call("GET", "/v2/plugin/accounts", as: p).data?["accounts"] as? [[String: Any]] ?? []
        let id = (all.first { $0["lastLogin"] as? Bool == true } ?? all.first)?["uid"]
        return id as? String ?? (id as? NSNumber)?.stringValue
    }

    func signOut() { turn += 1; pass = nil; keep() }

    // MARK: Credits

    /// nil: a sign-in or sign-out in the meantime made this answer worthless.
    func read() async -> Result<Quota, QuotaProblem>? {
        guard let p = pass else { return .failure(.signedOut) }
        let mine = turn
        if let e = p.expiresAt, e < Date().timeIntervalSince1970 + 300, let problem = await renew() { return turn == mine ? .failure(problem) : nil }
        guard turn == mine else { return nil }
        if let p = pass, p.user == nil {   // It could not be read at the sign-in.
            let id = await number(of: p)
            guard turn == mine else { return nil }
            if id != nil { pass?.user = id; keep() }
        }
        var a = await call("POST", "/billing/meter/get-user-resource-summary", as: pass)
        guard turn == mine else { return nil }
        if a.refused {
            if let problem = await renew() { return turn == mine ? .failure(problem) : nil }
            a = await call("POST", "/billing/meter/get-user-resource-summary", as: pass)
            guard turn == mine else { return nil }
            if a.refused { pass = nil; keep(); return .failure(.signedOut) }
        }
        if a.status == 0 { return .failure(.failed) }
        let r = readWorkBuddy(status: a.status, body: a.body, now: Date())
        return r == .failure(.failed) ? .failure(.said(Words("没有读到积分", "The credits could not be read") + a.why)) : r
    }

    /// nil: there is a new pass. Only a plain refusal by the site throws the old one away.
    private func renew() async -> QuotaProblem? {
        guard let p = pass, let ticket = p.refreshToken else { pass = nil; keep(); return .signedOut }
        let mine = turn
        let a = await call("POST", "/v2/plugin/auth/token/refresh", as: p, more: ["X-Refresh-Token": ticket, "X-Auth-Refresh-Source": "plugin"])
        guard turn == mine else { return .failed }
        if let new = Self.pass(from: a.data, old: p) { pass = new; keep(); return nil }
        if a.refused || (a.status != 429 && a.status < 500 && a.code ?? 0 != 0) { pass = nil; keep(); return .signedOut }
        return a.status == 0 ? .failed : .said(Words("没有读到积分", "The credits could not be read") + a.why)
    }

    private func keep() { _ = drawer.save(pass.flatMap { try? JSONEncoder().encode($0) }) }

    private static func pass(from d: [String: Any]?, old: Pass?) -> Pass? {
        guard let d, let t = d["accessToken"] as? String, !t.isEmpty else { return nil }
        var ends = (d["expiresAt"] as? NSNumber)?.doubleValue
        if let e = ends, e > 1e11 { ends = e / 1000 }   // Milliseconds.
        if ends == nil, let s = (d["expiresIn"] as? NSNumber)?.doubleValue, s > 0 { ends = Date().timeIntervalSince1970 + s }
        return Pass(accessToken: t, refreshToken: d["refreshToken"] as? String ?? old?.refreshToken, expiresAt: ends, domain: d["domain"] as? String ?? old?.domain, user: old?.user)
    }

    // MARK: Requests

    private struct Answer {
        var status = 0, body = Data()
        var json: [String: Any]? { (try? JSONSerialization.jsonObject(with: body)) as? [String: Any] }
        var data: [String: Any]? { json?["data"] as? [String: Any] }
        var code: Int? { json?["code"] as? Int }
        var refused: Bool { status == 401 || code == 401 }
        var why: Words {
            status == 0 ? Words("，请检查网络", "; check the network")
                : Words("（\(status)\(code.map { "，代码 \($0)" } ?? "")）", " (\(status)\(code.map { ", code \($0)" } ?? ""))")
        }
    }

    nonisolated static func ours(_ u: URL) -> Bool { u.scheme == "https" && u.host == site.host && u.user == nil && (u.port ?? 443) == 443 }

    private func call(_ method: String, _ path: String, as p: Pass? = nil, more: [String: String] = [:]) async -> Answer {
        guard let u = URL(string: Self.site.absoluteString + path), Self.ours(u) else { return Answer() }
        var r = URLRequest(url: u); r.httpMethod = method
        if method == "POST" { r.httpBody = Data("{}".utf8); r.setValue("application/json", forHTTPHeaderField: "Content-Type") }
        if let p {
            r.setValue("Bearer " + p.accessToken, forHTTPHeaderField: "Authorization")
            r.setValue(p.domain ?? Self.site.host, forHTTPHeaderField: "X-Domain")
            if let id = p.user { r.setValue(id, forHTTPHeaderField: "X-User-Id") }
        }
        more.forEach { r.setValue($1, forHTTPHeaderField: $0) }
        guard let (body, answer) = try? await web.data(for: r), let h = answer as? HTTPURLResponse else { return Answer() }
        return Answer(status: h.statusCode, body: body)
    }

    /// The pass must not follow a redirect to another site.
    nonisolated func urlSession(_: URLSession, task _: URLSessionTask, willPerformHTTPRedirection _: HTTPURLResponse, newRequest r: URLRequest) async -> URLRequest? {
        r.url.map(Self.ours) == true ? r : nil
    }
}

extension WorkBuddy.Drawer {
    static let keychain = WorkBuddy.Drawer(load: {
        var q = item; q[kSecReturnData] = true
        var out: CFTypeRef?
        return quietly { SecItemCopyMatching(q as CFDictionary, &out) } == errSecSuccess ? out as? Data : nil
    }, save: { data in
        quietly {
            var gone = SecItemDelete(item as CFDictionary)
            if gone != errSecSuccess && gone != errSecItemNotFound {
                // Stored by an earlier build, which this one may not touch. Apple's own tool may.
                let p = Process()
                p.executableURL = URL(fileURLWithPath: "/usr/bin/security")
                p.arguments = ["delete-generic-password", "-s", item[kSecAttrService] as! String, "-a", item[kSecAttrAccount] as! String]
                p.standardOutput = FileHandle.nullDevice; p.standardError = FileHandle.nullDevice
                if (try? p.run()) != nil { p.waitUntilExit(); gone = p.terminationStatus }
            }
            guard let data else { return gone == errSecItemNotFound ? errSecSuccess : gone }
            var q = item; q[kSecValueData] = data; q[kSecAttrLabel] = "TokenPanel: WorkBuddy"
            return SecItemAdd(q as CFDictionary, nil)
        } == errSecSuccess
    })
    private static var item: [CFString: Any] { [kSecClass: kSecClassGenericPassword, kSecAttrService: "local.tokenpanel", kSecAttrAccount: "workbuddy"] }

    /// A rebuilt copy of this app may not read what the old one stored. macOS would then ask for the Mac's password;
    /// signing in to WorkBuddy again is the better question.
    private static func quietly(_ work: () -> OSStatus) -> OSStatus {
        var before = DarwinBoolean(true)
        SecKeychainGetUserInteractionAllowed(&before); SecKeychainSetUserInteractionAllowed(false)
        defer { SecKeychainSetUserInteractionAllowed(before.boolValue) }
        return work()
    }
}
