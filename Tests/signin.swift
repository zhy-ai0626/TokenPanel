import Foundation

/// Plays www.workbuddy.ai.
final class FakeSite: URLProtocol {
    static var answers: [String: [(Int, String)]] = [:]   // The last one repeats.
    static var seen: [URLRequest] = []
    static var delay = 0.0
    override class func canInit(with _: URLRequest) -> Bool { true }
    override class func canonicalRequest(for r: URLRequest) -> URLRequest { r }
    override func stopLoading() {}
    override func startLoading() {
        let path = request.url!.path
        FakeSite.seen.append(request)
        let list = FakeSite.answers[path] ?? []
        if list.count > 1 { FakeSite.answers[path]!.removeFirst() }
        Thread.sleep(forTimeInterval: FakeSite.delay)
        guard let (status, body) = list.first else { client?.urlProtocol(self, didFailWithError: URLError(.notConnectedToInternet)); return }
        client?.urlProtocol(self, didReceive: HTTPURLResponse(url: request.url!, statusCode: status, httpVersion: nil, headerFields: nil)!, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: Data(body.utf8)); client?.urlProtocolDidFinishLoading(self)
    }
}

@main struct SignInTest {
    @MainActor static func main() async {
        var passed = 0, failed = 0
        func check(_ ok: Bool, _ what: String) { if ok { passed += 1 } else { failed += 1; print("FAIL", what) } }
        let state = "/v2/plugin/auth/state", token = "/v2/plugin/auth/token", renew = "/v2/plugin/auth/token/refresh", accounts = "/v2/plugin/accounts", credits = "/billing/meter/get-user-resource-summary"
        let link = #"{"code":0,"data":{"state":"s-1","authUrl":"https://www.workbuddy.ai/login?platform=workbuddy&state=s-1"}}"#
        let wait = #"{"code":11217,"msg":"login ing..."}"#
        let summary = #"{"code":0,"data":{"SubscriptionPackageName":"Free","Packages":[{"CycleTotalCapacity":100,"CycleRemainCapacity":40}]}}"#
        func pass(_ t: String, _ seconds: Int) -> String { #"{"code":0,"data":{"accessToken":"\#(t)","refreshToken":"r-\#(t)","expiresIn":\#(seconds)}}"# }
        var stored: Data?, opened: [URL] = []
        func site(_ a: [String: [(Int, String)]]) { FakeSite.answers = a; FakeSite.seen = []; FakeSite.delay = 0; opened = [] }
        func fresh() -> WorkBuddy {
            let c = URLSessionConfiguration.ephemeral; c.protocolClasses = [FakeSite.self]
            return WorkBuddy(drawer: .init(load: { stored }, save: { stored = $0; return true }), setup: c, pause: 0.05) { opened.append($0) }
        }
        func left(_ r: Result<Quota, QuotaProblem>?) -> Double? { if case .success(let q)? = r { return q.limits[0].left }; return nil }
        func said(_ r: Result<Quota, QuotaProblem>?) -> Bool { if case .failure(.said)? = r { return true }; return false }
        func header(_ path: String, _ name: String) -> String? { FakeSite.seen.last { $0.url!.path == path }?.value(forHTTPHeaderField: name) }

        site([:]); check(await fresh().read() == .failure(.signedOut) && FakeSite.seen.isEmpty, "the site is not contacted before a sign-in")
        site([state: [(200, link)], token: [(200, wait), (502, "oops"), (429, ""), (200, pass("a", 86400))], accounts: [(200, #"{"code":0,"data":{"accounts":[{"uid":"1"},{"uid":"2","lastLogin":true}]}}"#)], credits: [(200, summary)]])
        var w = fresh()
        check(left(await w.signIn()) == 40 && w.signedIn, "signing in brings the credits")
        check(opened.map(\.host) == ["www.workbuddy.ai"], "the browser opens once")
        check(header(credits, "Authorization") == "Bearer a" && header(credits, "X-User-Id") == "2" && header(token, "Authorization") == nil, "the pass goes only where it is needed")
        w = fresh(); check(left(await w.read()) == 40, "the sign-in is still there after a restart")

        site([credits: [(401, "<html>"), (200, summary)], renew: [(200, pass("b", 86400))]])
        check(left(await w.read()) == 40 && header(credits, "Authorization") == "Bearer b" && header(renew, "X-Refresh-Token") == "r-a" && header(credits, "X-User-Id") == "2", "an expired pass is renewed")
        site([:]); check(await w.read() == .failure(.failed) && w.signedIn, "no network: still signed in")
        site([credits: [(500, "oops")]]); check(said(await w.read()) && w.signedIn, "trouble at the site: still signed in")
        site([credits: [(403, "no")]]); check(said(await w.read()) && w.signedIn, "403 is not called signed out")
        for (n, bad) in [("offline", []), ("502", [(502, "oops")]), ("a hotel's Wi-Fi page", [(200, "<html>")])] as [(String, [(Int, String)])] {
            site([credits: [(401, "<html>")], renew: bad]); _ = await w.read(); check(w.signedIn && stored != nil, "a renewal that fails in passing (\(n)) keeps the sign-in")
        }
        site([state: [(200, link)], token: [(200, wait)]])
        async let again = w.signIn(); try? await Task.sleep(nanoseconds: 200_000_000); w.cancel()
        check(await again == nil && w.signedIn && stored != nil, "cancelling a second sign-in keeps the first")
        site([state: [(200, link)], token: [(200, pass("c", 86400))], accounts: [(502, "")], credits: [(200, summary)]])
        FakeSite.delay = 0.3; async let old = w.read(); try? await Task.sleep(nanoseconds: 100_000_000)
        let new = await w.signIn(); check(left(new) == 40 && w.signedIn, "a second sign-in works"); check(await old == nil, "an answer from before it counts for nothing")
        site([accounts: [(200, #"{"code":0,"data":{"accounts":[{"uid":7}]}}"#)], credits: [(200, summary)]]); w = fresh()
        check(left(await w.read()) == 40 && header(credits, "X-User-Id") == "7", "a missing account number is asked for later")
        site([credits: [(200, summary)]]); FakeSite.delay = 0.4
        async let late = w.read(); try? await Task.sleep(nanoseconds: 100_000_000); w.signOut()
        check(await late == nil && stored == nil, "a late answer does not undo a sign-out")

        stored = Data(#"{"accessToken":"old","refreshToken":"r","expiresAt":1}"#.utf8)
        site([renew: [(401, "{}")], credits: [(200, summary)]]); w = fresh()
        check(await w.read() == .failure(.signedOut) && stored == nil && !w.signedIn, "a refused renewal means signing in again")
        check(!FakeSite.seen.contains { $0.url!.path == credits }, "and an expired pass is not used")

        stored = Data(#"{"accessToken":"old","refreshToken":"r","expiresAt":1}"#.utf8)
        site([renew: [(200, #"{"code":11211,"msg":"expired"}"#)]]); w = fresh()
        check(await w.read() == .failure(.signedOut) && stored == nil, "also when the refusal is only in the text")
        site([state: [(200, link.replacingOccurrences(of: "www.workbuddy.ai", with: "workbuddy.ai.example.com"))]])
        check(said(await fresh().signIn()) && opened.isEmpty, "a link to another site is not opened")
        site([state: [(200, link)], token: [(200, #"{"code":10081,"msg":"no"}"#)]]); check(said(await fresh().signIn()), "a refused sign-in says so")
        site([state: [(200, link)], token: [(200, wait)]]); w = fresh()
        async let given = w.signIn(); try? await Task.sleep(nanoseconds: 200_000_000); w.signOut()
        check(await given == nil && !w.signedIn, "a sign-in can be cancelled")
        for u in ["http://www.workbuddy.ai/", "https://www.workbuddy.ai.evil.com/", "https://a@www.workbuddy.ai/", "https://www.workbuddy.ai:8443/"] { check(!WorkBuddy.ours(URL(string: u)!), u) }
        print("sign-in: \(passed) passed, \(failed) failed"); exit(failed == 0 ? 0 : 1)
    }
}
