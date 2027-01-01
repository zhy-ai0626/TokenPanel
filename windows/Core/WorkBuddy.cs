using System.Text;
using System.Text.Json;

namespace TokenPanel;

/// WorkBuddy's credits. It has no command that tells them, so the user signs in in the browser, by the same steps the
/// WorkBuddy app uses: the site hands out a link, and answers with a pass once the user has signed in there. The pass
/// is kept encrypted on this PC and is sent to www.workbuddy.ai only. Use it from one thread.
public sealed class WorkBuddy
{
    private sealed record Pass
    {
        public required string AccessToken { get; init; }
        public string? RefreshToken { get; init; }
        public double? ExpiresAt { get; init; }      // Seconds since 1970.
        public string? Domain { get; init; }
        public string? User { get; init; }
    }

    /// Where the pass is kept. `Save(null)` removes it.
    public interface IDrawer { byte[]? Load(); void Save(byte[]? data); }

    private const string Host = "www.workbuddy.ai", Site = "https://" + Host;
    private readonly IDrawer drawer;
    private readonly HttpClient web;
    private readonly Action<Uri> open;
    private readonly TimeSpan pause;
    /// Goes up with every sign-in and sign-out, so that late answers can be told apart.
    private int turn;
    private Pass? pass;

    /// A pass must not follow a redirect, so the default handler follows none.
    public static HttpMessageHandler Handler() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false };

    public WorkBuddy(IDrawer drawer, Action<Uri> open, HttpMessageHandler? handler = null, TimeSpan? pause = null)
    {
        this.drawer = drawer; this.open = open; this.pause = pause ?? TimeSpan.FromSeconds(2);
        web = new(handler ?? Handler()) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 4_000_000 };
        try { if (drawer.Load() is { } d) pass = JsonSerializer.Deserialize<Pass>(d); }
        catch (Exception e) when (e is JsonException or NotSupportedException) { }
    }

    public bool SignedIn => pass != null;

    /// Opens the browser and waits up to five minutes. null: another attempt or a sign-out took its place.
    public async Task<Answer?> SignIn()
    {
        int mine = ++turn;
        var until = DateTimeOffset.UtcNow.AddMinutes(5);
        var first = await Call(HttpMethod.Post, "/v2/plugin/auth/state?platform=workbuddy");
        if (turn != mine) return null;
        if (first.Text("state") is not { } state || !Uri.TryCreate(first.Text("authUrl"), UriKind.Absolute, out var link) || !Ours(link))
            return Problem.Said(new Words("网站没有给出登录链接", "The site gave no sign-in link") + first.Why);
        open(link);
        while (DateTimeOffset.UtcNow < until)
        {
            await Task.Delay(pause);
            if (turn != mine) return null;
            var a = await Call(HttpMethod.Get, "/v2/plugin/auth/token?state=" + Uri.EscapeDataString(state));
            if (turn != mine) return null;
            if (Read(a, null) is { } p)
            {
                p = p with { User = await Number(p) };
                if (turn != mine) return null;
                pass = p; Keep();
                return await Credits();
            }
            // 11217: not signed in yet. Without an answer, or with trouble at the site, the next try may work.
            if (a.Status is not (0 or 429) && a.Status < 500 && a.Code != 11217) return Problem.Said(new Words("登录没有完成", "The sign-in did not finish") + a.Why);
        }
        return Problem.Said(new("等了 5 分钟，没有完成登录", "No sign-in within 5 minutes"));
    }

    /// Stops waiting for the browser. An earlier sign-in stays.
    public void Cancel() => turn++;

    public void SignOut() { turn++; pass = null; Keep(); }

    /// The site files credits under the account's number.
    private async Task<string?> Number(Pass p)
    {
        var a = await Call(HttpMethod.Get, "/v2/plugin/accounts", p);
        if (a.Data is not { } d || !d.TryGetProperty("accounts", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        var all = list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).ToList();
        var one = all.FirstOrDefault(x => x.TryGetProperty("lastLogin", out var l) && l.ValueKind == JsonValueKind.True);
        if (one.ValueKind == JsonValueKind.Undefined) one = all.FirstOrDefault();
        return one.ValueKind == JsonValueKind.Object && one.TryGetProperty("uid", out var id) && id.ValueKind is JsonValueKind.String or JsonValueKind.Number ? id.ToString() : null;
    }

    /// null: a sign-in or sign-out in the meantime made this answer worthless.
    public async Task<Answer?> Credits()
    {
        if (pass == null) return Problem.SignedOut;
        const string path = "/billing/meter/get-user-resource-summary";
        var mine = turn;
        if (pass.ExpiresAt < Now + 300 && await Renew() is { } early) return turn == mine ? (Answer?)new Answer(null, early) : null;
        if (turn != mine) return null;
        if (pass is { User: null } p)   // It could not be read at the sign-in.
        {
            var id = await Number(p);
            if (turn != mine) return null;
            if (id != null) { pass = pass! with { User = id }; Keep(); }
        }
        var a = await Call(HttpMethod.Post, path, pass);
        if (turn != mine) return null;
        if (a.Refused)
        {
            if (await Renew() is { } problem) return turn == mine ? (Answer?)new Answer(null, problem) : null;
            if (turn != mine) return null;
            a = await Call(HttpMethod.Post, path, pass);
            if (turn != mine) return null;
            if (a.Refused) { pass = null; Keep(); return Problem.SignedOut; }
        }
        if (a.Status == 0) return Problem.Failed;
        var r = QuotaReading.WorkBuddy(a.Status, a.Body, DateTimeOffset.UtcNow);
        return r.Problem == Problem.Failed ? Problem.Said(new Words("没有读到积分", "The credits could not be read") + a.Why) : r;
    }

    /// null: there is a new pass. Only a plain refusal by the site throws the old one away.
    private async Task<Problem?> Renew()
    {
        if (pass is not { RefreshToken: { } ticket } p) { pass = null; Keep(); return Problem.SignedOut; }
        var mine = turn;
        var a = await Call(HttpMethod.Post, "/v2/plugin/auth/token/refresh", p, ("X-Refresh-Token", ticket), ("X-Auth-Refresh-Source", "plugin"));
        if (turn != mine) return Problem.Failed;
        if (Read(a, p) is { } fresh) { pass = fresh; Keep(); return null; }
        if (a.Refused || (a.Status != 0 && a.Status != 429 && a.Status < 500 && a.Code is not (null or 0))) { pass = null; Keep(); return Problem.SignedOut; }
        return a.Status == 0 ? Problem.Failed : Problem.Said(new Words("没有读到积分", "The credits could not be read") + a.Why);
    }

    private void Keep() => drawer.Save(pass == null ? null : JsonSerializer.SerializeToUtf8Bytes(pass));
    private static double Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    private static Pass? Read(Reply a, Pass? old)
    {
        if (a.Text("accessToken") is not { Length: > 0 } token) return null;
        var ends = a.Number("expiresAt");
        if (ends > 1e11) ends /= 1000;   // Milliseconds.
        if (ends == null && a.Number("expiresIn") is > 0 and var s) ends = Now + s;
        return new() { AccessToken = token, RefreshToken = a.Text("refreshToken") ?? old?.RefreshToken, ExpiresAt = ends, Domain = a.Text("domain") ?? old?.Domain, User = old?.User };
    }

    private sealed class Reply(int status, byte[] body)
    {
        private readonly JsonElement? json = QuotaReading.Parse(body);
        public int Status => status;
        public byte[] Body => body;
        public JsonElement? Data => json is { } j && j.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d : null;
        public int? Code => json is { } j && j.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n) ? n : null;
        public bool Refused => status == 401 || Code == 401;
        public string? Text(string key) => Data is { } d && d.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        public double? Number(string key) => Data is { } d && d.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
        public Words Why => status == 0 ? new("，请检查网络", "; check the network")
            : new($"（{status}{(Code is { } c ? $"，代码 {c}" : "")}）", $" ({status}{(Code is { } d ? $", code {d}" : "")})");
    }

    public static bool Ours(Uri u) => u.Scheme == Uri.UriSchemeHttps && u.Host == Host && u.UserInfo == "" && u.Port == 443;

    private async Task<Reply> Call(HttpMethod method, string path, Pass? p = null, params (string, string)[] more)
    {
        var u = new Uri(Site + path);
        if (!Ours(u)) return new(0, []);
        try
        {
            using var r = new HttpRequestMessage(method, u);
            if (method == HttpMethod.Post) r.Content = new StringContent("{}", Encoding.UTF8, "application/json");
            if (p != null)
            {
                r.Headers.TryAddWithoutValidation("Authorization", "Bearer " + p.AccessToken);
                r.Headers.TryAddWithoutValidation("X-Domain", p.Domain ?? Host);
                if (p.User != null) r.Headers.TryAddWithoutValidation("X-User-Id", p.User);
            }
            foreach (var (k, v) in more) r.Headers.TryAddWithoutValidation(k, v);
            using var a = await Task.Run(() => web.SendAsync(r));
            return new((int)a.StatusCode, await a.Content.ReadAsByteArrayAsync());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { return new(0, []); }
    }
}
