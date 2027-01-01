using System.ComponentModel;
using System.Text;

namespace TokenPanel;

/// Asks a tool's own command line program what its plan still allows. No prompt is sent, so this uses no tokens.
public sealed class Asker(Finder finder, double seconds = 45)
{
    public string? Program(Agent a) => a.AsksProgram() && Kit.Of(a).Command is { } c ? finder.Program(c) : null;

    private static byte[] Lines(params string[] all) => Encoding.UTF8.GetBytes(string.Join('\n', all) + "\n");

    /// Blocks until the tool has answered; call it off the main thread. WorkBuddy is asked by WorkBuddy.cs.
    public Answer Ask(Agent a, Pace? pace = null)
    {
        pace ??= new();
        var now = DateTimeOffset.UtcNow;
        switch (a)
        {
            case Agent.Claude:
                // Safe mode and no tools: no hooks, plugins or project files.
                return Talk(a, ["--print", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--safe-mode", "--no-session-persistence", "--tools", ""],
                    Lines("""{"type":"control_request","request_id":"start","request":{"subtype":"initialize"}}""", """{"type":"control_request","request_id":"usage","request":{"subtype":"get_usage"}}"""),
                    pace, d => QuotaReading.Claude(d, now));
            case Agent.Antigravity:
                return Talk(a, ["usage", "--json"], null, pace, d => QuotaReading.Antigravity(d, now));
            case Agent.Codex:
                var live = Talk(a, ["app-server"], Lines("""{"id":1,"method":"initialize","params":{"clientInfo":{"name":"tokenpanel","title":"TokenPanel","version":"1"}}}""",
                    """{"method":"initialized"}""", """{"id":2,"method":"account/rateLimits/read"}"""), pace, d => QuotaReading.Codex(d, now));
                // Codex also writes its limits to its session files, which helps without a network.
                return live.Problem == Problem.Failed && QuotaReading.LatestCodexRecord(Path.Combine(finder.Home, ".codex", "sessions")) is { } old ? old : live;
            case Agent.Copilot:
                const string m = """{"jsonrpc":"2.0","id":1,"method":"account.getQuota","params":{}}""";
                return Talk(a, ["--headless", "--no-auto-update", "--log-level", "error", "--stdio"], Encoding.UTF8.GetBytes($"Content-Length: {m.Length}\r\n\r\n{m}"), pace, d => QuotaReading.Copilot(d, now));
            case Agent.ZCode:
                return QuotaReading.LatestZCode(Path.Combine(finder.Home, ".zcode", "v2", "logs")) is { } q ? q : Problem.NoRecord;
            default:
                return Problem.SignedOut;
        }
    }

    /// Starts the program, says one thing, and stops it once `read` has an answer.
    private Answer Talk(Agent a, string[] args, byte[]? say, Pace pace, Func<ReadOnlyMemory<byte>, Answer?> read)
    {
        if (Program(a) is not { } binary) return Problem.Failed;
        try
        {
            using var folder = new Scratch();
            using var c = new Child(binary, args, folder.Path, Variables(binary), pace);
            var said = new MemoryStream(); var errors = new MemoryStream();
            var answer = Task.Run(() =>
            {
                var part = new byte[65536];
                while (c.Output.Read(part) is var n and > 0 && said.Length < 4_000_000)
                {
                    lock (said) said.Write(part, 0, n);
                    if (read(said.GetBuffer().AsMemory(0, (int)said.Length)) is { } r) return r;
                }
                return (Answer?)null;
            });
            var complaints = Task.Run(() =>
            {
                var part = new byte[8192];
                while (c.Errors.Read(part) is var n and > 0) lock (errors) if (errors.Length < 20_000) errors.Write(part, 0, n);
            });
            try { if (say != null) { c.Input.Write(say); c.Input.Flush(); } else c.Input.Dispose(); } catch (IOException) { }   // It quit early.
            try { if (!answer.Wait(TimeSpan.FromSeconds(pace.Quiet ? 120 : seconds))) return Problem.Failed; }
            catch (AggregateException) { return Problem.Failed; }
            if (answer.Result is { } found && found.Problem != Problem.Failed) return found;
            try { complaints.Wait(500); } catch (AggregateException) { }
            // Some tools say in plain words that nobody is signed in.
            string words;
            lock (said) lock (errors) words = (Encoding.UTF8.GetString(said.GetBuffer(), 0, (int)Math.Min(said.Length, 20_000)) + Encoding.UTF8.GetString(errors.ToArray())).ToLowerInvariant();
            return new[] { "please sign in", "not signed in", "not logged in", "please log in" }.Any(words.Contains) ? Problem.SignedOut : Problem.Failed;
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException or SpokenException or ArgumentException) { return Problem.Failed; }
    }

    private Dictionary<string, string?> Variables(string binary)
    {
        Dictionary<string, string?> v = new()
        {
            ["PATH"] = string.Join(Path.PathSeparator, new[] { Path.GetDirectoryName(binary)! }.Concat(finder.Folders).Concat(OperatingSystem.IsWindows() ? [] : ["/usr/bin", "/bin"])),
            ["NO_COLOR"] = "1", ["DISABLE_AUTOUPDATER"] = "1", ["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true",
            ["CLAUDECODE"] = null   // Set when this app was started from Claude Code, which then refuses to start a second one.
        };
        // These programs do not look at the system's proxy settings, so they are told.
        var site = new Uri("https://example.com");
        if (Environment.GetEnvironmentVariable("HTTPS_PROXY") == null)
            try
            {
                if (HttpClient.DefaultProxy is { } p && !p.IsBypassed(site) && p.GetProxy(site) is { } proxy && proxy != site && proxy.Scheme == "http")
                {
                    v["HTTPS_PROXY"] = v["HTTP_PROXY"] = $"http://{proxy.Authority}";
                    v["NO_PROXY"] = "localhost,127.0.0.1,::1";
                }
            }
            catch (Exception e) when (e is InvalidOperationException or NotSupportedException or UriFormatException) { }
        return v;
    }
}
