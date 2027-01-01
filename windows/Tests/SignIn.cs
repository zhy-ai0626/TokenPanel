using System.Net;
using System.Text;
using static TokenPanel.Tests.Program;

namespace TokenPanel.Tests;

static class SignIn
{
    /// Plays www.workbuddy.ai.
    sealed class FakeSite : HttpMessageHandler
    {
        public Dictionary<string, List<(int, string)>> Answers = [];   // The last one repeats.
        public readonly List<HttpRequestMessage> Seen = [];
        public int Delay;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
        {
            var path = r.RequestUri!.AbsolutePath;
            lock (Seen) Seen.Add(r);
            var list = Answers.GetValueOrDefault(path) ?? [];
            (int, string)? a = list.Count > 0 ? list[0] : null;
            if (list.Count > 1) list.RemoveAt(0);
            await Task.Delay(Delay, c);
            return a is var (status, body) ? new((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8) } : throw new HttpRequestException("offline");
        }
    }

    sealed class Drawer : WorkBuddy.IDrawer { public byte[]? Data; public byte[]? Load() => Data; public void Save(byte[]? d) => Data = d; }

    /// The client is used from one thread, as in the app; this gives the tests one.
    sealed class OneThread : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback, object?)> work = [];
        public override void Post(SendOrPostCallback d, object? state) => work.Add((d, state));
        public static void Run(Func<Task> all)
        {
            var old = Current; var me = new OneThread(); SetSynchronizationContext(me);
            try { var t = all(); t.ContinueWith(_ => me.work.CompleteAdding(), TaskScheduler.Default); foreach (var (d, s) in me.work.GetConsumingEnumerable()) d(s); t.GetAwaiter().GetResult(); }
            finally { SetSynchronizationContext(old); }
        }
    }

    public static void Run() => OneThread.Run(All);

    static async Task All()
    {
        const string state = "/v2/plugin/auth/state", token = "/v2/plugin/auth/token", renew = "/v2/plugin/auth/token/refresh", accounts = "/v2/plugin/accounts", credits = "/billing/meter/get-user-resource-summary";
        const string link = """{"code":0,"data":{"state":"s-1","authUrl":"https://www.workbuddy.ai/login?platform=workbuddy&state=s-1"}}""";
        const string wait = """{"code":11217,"msg":"login ing..."}""";
        const string summary = """{"code":0,"data":{"SubscriptionPackageName":"Free","Packages":[{"CycleTotalCapacity":100,"CycleRemainCapacity":40}]}}""";
        static string Pass(string t, int seconds) => $$$"""{"code":0,"data":{"accessToken":"{{{t}}}","refreshToken":"r-{{{t}}}","expiresIn":{{{seconds}}}}}""";
        static byte[] B(string s) => Encoding.UTF8.GetBytes(s);
        var drawer = new Drawer(); List<Uri> opened = []; var web = new FakeSite();
        void Site(params (string Path, (int, string)[] Answers)[] a) { web.Answers = a.ToDictionary(x => x.Path, x => x.Answers.ToList()); web.Seen.Clear(); web.Delay = 0; opened.Clear(); }
        WorkBuddy Fresh() => new(drawer, opened.Add, web, TimeSpan.FromMilliseconds(50));
        static double? Left(Answer? a) => a?.Quota?.Limits[0].Left;
        static bool Said(Answer? a) => a?.Problem?.Kind == ProblemKind.Said;
        string? Header(string path, string name) => web.Seen.LastOrDefault(r => r.RequestUri!.AbsolutePath == path) is { } r && r.Headers.TryGetValues(name, out var v) ? v.First() : null;

        Site(); Check((await Fresh().Credits())?.Problem == Problem.SignedOut && web.Seen.Count == 0, "the site is not contacted before a sign-in");
        Site((state, [(200, link)]), (token, [(200, wait), (502, "oops"), (429, ""), (200, Pass("a", 86400))]), (accounts, [(200, """{"code":0,"data":{"accounts":[{"uid":"1"},{"uid":"2","lastLogin":true}]}}""")]), (credits, [(200, summary)]));
        var w = Fresh();
        Check(Left(await w.SignIn()) == 40 && w.SignedIn, "signing in brings the credits");
        Check(opened.Count == 1 && opened[0].Host == "www.workbuddy.ai" && drawer.Data != null, "the browser opens once, and the pass is kept");
        Check(Header(credits, "X-User-Id") == "2" && Header(credits, "Authorization") == "Bearer a", "the account used last is asked for");
        Site((credits, [(200, summary)])); w = Fresh(); Check(Left(await w.Credits()) == 40, "the sign-in is still there after a restart");

        Site((credits, [(401, "<html>"), (200, summary)]), (renew, [(200, Pass("b", 86400))]));
        Check(Left(await w.Credits()) == 40 && Header(credits, "Authorization") == "Bearer b" && Header(renew, "X-Refresh-Token") == "r-a" && Header(credits, "X-User-Id") == "2", "an expired pass is renewed");
        Site(); Check((await w.Credits())?.Problem == Problem.Failed && w.SignedIn, "no network: still signed in");
        Site((credits, [(500, "oops")])); Check(Said(await w.Credits()) && w.SignedIn, "trouble at the site: still signed in");
        Site((credits, [(403, "no")])); Check(Said(await w.Credits()) && w.SignedIn, "403 is not called signed out");
        foreach (var (name, bad) in new (string, (int, string)[])[] { ("offline", []), ("502", [(502, "oops")]), ("a hotel's Wi-Fi page", [(200, "<html>")]) })
        {
            Site((credits, [(401, "<html>")]), (renew, bad)); await w.Credits(); Check(w.SignedIn && drawer.Data != null, $"a renewal that fails in passing ({name}) keeps the sign-in");
        }
        Site((state, [(200, link)]), (token, [(200, wait)]));
        var again = w.SignIn(); await Task.Delay(200); w.Cancel();
        Check(await again == null && w.SignedIn && drawer.Data != null, "cancelling a second sign-in keeps the first");
        Site((state, [(200, link)]), (token, [(200, Pass("c", 86400))]), (accounts, [(502, "")]), (credits, [(200, summary)]));
        web.Delay = 100; var old = w.Credits(); await Task.Delay(20);
        var fresh = await w.SignIn(); Check(Left(fresh) == 40 && w.SignedIn, "a second sign-in works"); Check(await old == null, "an answer from before it counts for nothing");
        Site((accounts, [(200, """{"code":0,"data":{"accounts":[{"uid":7}]}}""")]), (credits, [(200, summary)])); w = Fresh();
        Check(Left(await w.Credits()) == 40 && Header(credits, "X-User-Id") == "7", "a missing account number is asked for later");
        Site((credits, [(200, summary)])); web.Delay = 300;
        var late = w.Credits(); await Task.Delay(50); w.SignOut();
        Check(await late == null && drawer.Data == null, "a late answer does not undo a sign-out");

        const string stale = """{"AccessToken":"old","RefreshToken":"r","ExpiresAt":1}""";
        drawer.Data = B(stale);
        Site((renew, [(401, "{}")]), (credits, [(200, summary)])); w = Fresh();
        Check((await w.Credits())?.Problem == Problem.SignedOut && drawer.Data == null && !w.SignedIn, "a refused renewal means signing in again");
        Check(!web.Seen.Any(r => r.RequestUri!.AbsolutePath == credits), "and an expired pass is not used");
        drawer.Data = B(stale);
        Site((renew, [(200, """{"code":11211,"msg":"expired"}""")])); w = Fresh();
        Check((await w.Credits())?.Problem == Problem.SignedOut && drawer.Data == null, "also when the refusal is only in the text");
        drawer.Data = B("not json"); Check(!Fresh().SignedIn, "a damaged pass is no pass"); drawer.Data = null;
        Site((state, [(200, link.Replace("www.workbuddy.ai", "workbuddy.ai.example.com"))]));
        Check(Said(await Fresh().SignIn()) && opened.Count == 0, "a link to another site is not opened");
        Site((state, [(200, link)]), (token, [(200, """{"code":10081,"msg":"no"}""")])); Check(Said(await Fresh().SignIn()), "a refused sign-in says so");
        Site((state, [(200, link)]), (token, [(200, wait)])); w = Fresh();
        var given = w.SignIn(); await Task.Delay(200); w.SignOut();
        Check(await given == null && !w.SignedIn, "a sign-in can be cancelled");
        foreach (var u in new[] { "http://www.workbuddy.ai/", "https://www.workbuddy.ai.evil.com/", "https://a@www.workbuddy.ai/", "https://www.workbuddy.ai:8443/" }) Check(!WorkBuddy.Ours(new(u)), u);
        Check(WorkBuddy.Handler() is SocketsHttpHandler { AllowAutoRedirect: false, UseCookies: false }, "redirects are not followed");
    }
}
