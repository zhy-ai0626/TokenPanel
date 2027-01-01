using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using static TokenPanel.Tests.Program;

namespace TokenPanel.Tests;

/// Running other programs. This program plays them all itself: `Tests play <part> ...`.
static class Programs
{
    static readonly string me = Environment.ProcessPath!;
    static readonly string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    static string Graph(string date) => $$"""{"contributions":[{"date":"{{date}}","clients":[{"client":"claude","modelId":"m","tokens":{"input":5,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0},"cost":1,"messages":1}]}]}""";

    /// The parts. `args[0]` is the part, `args[1]` a folder for notes, the rest what the app has passed.
    public static int Play(string[] args)
    {
        var box = args[1]; var rest = args[2..];
        string conf = Environment.GetEnvironmentVariable("TOKSCALE_CONFIG_DIR") ?? "";
        switch (args[0])
        {
            case "good":
                if (rest[0] == "graph") File.WriteAllText(rest[4], Graph(today));
                else Console.Write($$"""{"entries":[{"hour":"{{today}} 00:00","input":5,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0,"messageCount":1,"cost":1}]}""");
                return 0;
            case "dayfails":
                return rest.Contains("--until") ? 1 : Play(["good", .. args[1..]]);
            case "day":
                File.WriteAllLines(Path.Combine(box, "seen"), [File.ReadAllText(Path.Combine(conf, "settings.json")),
                    File.ReadAllText(Path.Combine(conf, "cache", "prices")) + File.ReadAllText(Path.Combine(conf, "custom-pricing.json")) + " " + string.Join(' ', rest[5..])]);
                File.WriteAllText(Path.Combine(conf, "cache", "written"), "by the engine");
                File.WriteAllText(rest[4], Graph("2026-12-30"));
                return 0;
            case "noisy": Console.Error.Write(new string('x', 3_000_000) + "\nTHE END\n"); return 3;
            case "empty": return 0;
            case "proxies":
                Console.Error.WriteLine(string.Join(' ', new[] { "HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY", "NO_PROXY" }.Select(k => Environment.GetEnvironmentVariable(k) ?? "-")));
                try { using var h = new HttpClient { Timeout = TimeSpan.FromSeconds(5) }; h.GetStringAsync(File.ReadAllText(Path.Combine(box, "site"))).Wait(); Console.Error.WriteLine("CONNECTED"); }
                catch (AggregateException) { Console.Error.WriteLine("blocked"); }
                return 9;
            case "stuck": Note(box); Thread.Sleep(60_000); return 0;
            case "family":   // Answers, then goes on, like a program that waits for more. Its helper does too.
                using (var helper = Process.Start(new ProcessStartInfo(me, ["play", "stuck", box]) { UseShellExecute = false })!)
                {
                    Console.ReadLine();
                    if (Console.ReadLine()?.Contains("get_usage") != true) return 1;
                    while (!File.Exists(Path.Combine(box, "pid"))) Thread.Sleep(20);
                    Console.Write(Fixtures.ClaudeStart + "\n" + Fixtures.ClaudeUsage + "\n"); Console.Out.Flush();
                    Thread.Sleep(60_000);
                }
                return 0;
            case "arguments": File.WriteAllLines(Path.Combine(box, "arguments"), rest.Append(Directory.GetCurrentDirectory())); return 0;
            case "nobody": Console.Error.WriteLine("Error: Please sign in to view account usage"); return 1;
            default: return 99;
        }
    }
    static void Note(string box) { File.WriteAllText(Path.Combine(box, "pid.new"), Environment.ProcessId.ToString(CultureInfo.InvariantCulture)); File.Move(Path.Combine(box, "pid.new"), Path.Combine(box, "pid"), true); }

    static string box = "";
    static string New(string name) { var d = Path.Combine(box, Guid.NewGuid().ToString("N"), name); Directory.CreateDirectory(d); return d; }
    static Engine Fake(string part, string? config = null) => new(me, config ?? New("conf"), ["play", part, box]);
    static string Failure(Engine e, double limit = 20) { try { e.Load(limit: limit); return ""; } catch (SpokenException x) { return x.Message; } }
    static bool Alive(string file)
    {
        var id = int.Parse(File.ReadAllText(Path.Combine(box, file)), CultureInfo.InvariantCulture);
        for (var i = 0; i < 20; i++) { try { using var p = Process.GetProcessById(id); if (p.HasExited) return false; } catch (ArgumentException) { return false; } Thread.Sleep(50); }
        return true;
    }
    static HashSet<string> Leftovers() => [.. Directory.GetDirectories(Path.GetTempPath(), "TokenPanel-*")];

    /// A tool as npm installs it: a small script that starts the real program. The folder name has a space and an ampersand on purpose.
    static string Install(string name, string part)
    {
        var folder = New("my tools & more");
        if (OperatingSystem.IsWindows()) File.WriteAllText(Path.Combine(folder, name + ".cmd"), $"@ECHO off\r\n\"{me}\" play {part} \"{box}\" %*\r\n", new UTF8Encoding(false));
        else
        {
            var f = Path.Combine(folder, name);
            File.WriteAllText(f, $"#!/bin/sh\n\"{me}\" play {part} \"{box}\" \"$@\"\n");
            File.SetUnixFileMode(f, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        return folder;
    }
    static Asker Tool(string name, string part) => new(new Finder { Home = box, Folders = [Install(name, part)] }, 4);

    public static void Run()
    {
        box = Directory.CreateTempSubdirectory("tp-tests").FullName;
        var before = Leftovers();
        Engines(); Askers(); Finding();
        Check(Leftovers().SetEquals(before), "no temporary folders are left: " + string.Join(" ", Leftovers().Except(before)));
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"TokenPanel-{Environment.ProcessId}-x")); Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "TokenPanel-999999998-x"));
        using var other = Process.Start(new ProcessStartInfo(me, ["play", "stuck", box]) { UseShellExecute = false })!;
        var theirs = Path.Combine(Path.GetTempPath(), $"TokenPanel-{other.Id}-x"); Directory.CreateDirectory(theirs);
        Scratch.CleanUp();
        Check(Leftovers().Except(before).SequenceEqual([theirs]), "what an ended app left is removed, what a running one uses is not");
        other.Kill(); other.WaitForExit(); Directory.Delete(theirs);
        Directory.Delete(box, true);
    }

    static void Engines()
    {
        var loaded = Fake("good").Load();
        Check(loaded.Days.Count == 1 && loaded.Hours.Count == 1 && loaded.Hours[0].Tool == TokenPanel.Tool.Claude, "a normal run");
        Check(loaded.Last == null, "the last 24 hours are counted only on request");

        var conf = New("my conf");
        Directory.CreateDirectory(Path.Combine(conf, "cache"));
        File.WriteAllText(Path.Combine(conf, "cache", "prices"), "prices");
        File.WriteAllText(Path.Combine(conf, "custom-pricing.json"), "mine");
        const string own = """{"scanner":{"bucketTimezone":"Asia/Kuala_Lumpur","extraScanPaths":{"claude":["/x"]}},"modelAliases":{"a":"b"}}""";
        File.WriteAllText(Path.Combine(conf, "settings.json"), own);
        Check(Fake("good", conf).Zone.Id.Length > 0 && Fake("good", conf).ZoneName == "Asia/Kuala_Lumpur" && Fake("good", conf).Zone.BaseUtcOffset == TimeSpan.FromHours(8), "tokscale's time zone counts");
        Check(Fake("good").Zone == TimeZoneInfo.Local && Fake("good").ZoneName.Length > 0, "without one, this PC's");
        var day = Fake("day", conf).LastDay(new DateTimeOffset(2026, 12, 31, 8, 20, 0, TimeSpan.Zero))!;
        Check(day.End == new DateTime(2026, 12, 31, 17, 0, 0) && day.Entries.Single() is { Model: "m" } e && e.Start == new DateTime(2026, 12, 30, 17, 0, 0), "the last 24 hours are read");
        var told = File.ReadAllLines(Path.Combine(box, "seen"));
        var set = JsonNode.Parse(told[0])!;
        Check((string?)set["scanner"]!["bucketTimezone"] == "Etc/GMT+9" && set["scanner"]!["extraScanPaths"] != null && set["modelAliases"] != null, "the other settings stay");
        Check(told[1] == "pricesmine --since 2026-12-30 --until 2026-12-30", "with the user's prices, for that day only: " + told[1]);
        Check(File.ReadAllText(Path.Combine(conf, "settings.json")) == own, "the user's settings are not touched");
        Check(File.Exists(Path.Combine(conf, "cache", "prices")) && File.ReadAllText(Path.Combine(conf, "custom-pricing.json")) == "mine", "nor is the cache removed with the temporary folder");
        Check(File.Exists(Path.Combine(conf, "cache", "written")), "what the engine caches there is kept");
        File.Delete(Path.Combine(conf, "settings.json"));
        Check(Fake("good", conf).Load(last: () => true).Last?.Entries.Count == 1, "a report brings them along, even without settings");
        Check(Fake("good", Path.Combine(box, "not there")).Load(last: () => true).Last?.Entries.Count == 1, "or without the folder");
        Check(Fake("dayfails").Load(last: () => true) is { Days.Count: 1, Last: null }, "a failure there does not spoil the rest");
        Check(Failure(Fake("noisy")).EndsWith("THE END"), "a long error is cut to its end");
        Check(Failure(Fake("empty")) != "", "a run without a result is an error, not zero usage");
        var ownConfig = Environment.GetEnvironmentVariable("TOKSCALE_CONFIG_DIR");
        try
        {
            Environment.SetEnvironmentVariable("TOKSCALE_CONFIG_DIR", box);
            Check(new Engine("x").SettingsPlace == Path.Combine(box, "settings.json"), "tokscale's own folder setting is followed");
            Environment.SetEnvironmentVariable("TOKSCALE_CONFIG_DIR", "relative");
            Check(Path.IsPathFullyQualified(new Engine("x").SettingsPlace) || new Engine("x").SettingsPlace.StartsWith("%APPDATA%"), "but not a relative one");
        }
        finally { Environment.SetEnvironmentVariable("TOKSCALE_CONFIG_DIR", ownConfig); }
        var woke = Awake.Now; Thread.Sleep(60); Check((Awake.Now - woke).TotalMilliseconds is > 30 and < 5000, "the clock runs");
        Check(Failure(new Engine(Path.Combine(box, "no such.exe"), box)).Contains("无法启动"), "an engine that is missing says so");

        using var port = new TcpListener(IPAddress.Loopback, 0);
        port.Start();
        var calls = 0;
        _ = Task.Run(async () => { while (true) { using var c = await port.AcceptTcpClientAsync(); calls++; await c.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nhi"u8.ToArray()); } });
        // A name that only the proxy would look up. Without the block the request would fail as well, so the variables are checked too.
        File.WriteAllText(Path.Combine(box, "site"), $"http://tokenpanel.invalid:{((IPEndPoint)port.LocalEndpoint).Port}/");
        var said = Failure(Fake("proxies"));
        Check(said.Contains("http://127.0.0.1:9 http://127.0.0.1:9 http://127.0.0.1:9 -") && said.EndsWith("blocked") && calls == 0, "reports are sent to a closed door, should they try the network: " + said);

        var clock = Stopwatch.StartNew();
        Check(Failure(Fake("stuck"), 1.5).Contains("已停止"), "a stuck run ends");
        Check(clock.Elapsed.TotalSeconds < 8 && !Alive("pid"), "and its process is gone");
        File.Delete(Path.Combine(box, "pid"));

        var quitting = Task.Run(() => Failure(Fake("stuck"), 30));
        while (!File.Exists(Path.Combine(box, "pid"))) Thread.Sleep(20);
        Child.StopAll();
        Check(quitting.Wait(5000) && !Alive("pid"), "quitting ends what is running");
        Check(Failure(Fake("good")).Contains("正在退出"), "and nothing starts any more");
        Child.Reopen();
        File.Delete(Path.Combine(box, "pid"));
    }

    static void Askers()
    {
        var clock = Stopwatch.StartNew();
        var a = Tool("claude", "family").Ask(Agent.Claude);
        Check(a.Quota?.Limits[0].Used == 0.53 && clock.Elapsed.TotalSeconds < 4, $"a program that keeps running is stopped once it has answered: {a} {clock.Elapsed}");
        Check(File.Exists(Path.Combine(box, "pid")) && !Alive("pid"), "and so is what it started");
        Tool("claude", "arguments").Ask(Agent.Claude);
        var got = File.ReadAllLines(Path.Combine(box, "arguments"));
        Check(got[..^1].SequenceEqual(["--print", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--safe-mode", "--no-session-persistence", "--tools", ""]), "the arguments arrive whole, the empty one too: " + string.Join("|", got));
        Check(Path.GetFileName(got[^1]).StartsWith("TokenPanel-"), "it works in an empty folder, not in a project");
        Check(Tool("codex", "empty").Ask(Agent.Codex).Problem == Problem.Failed, "a program that quits at once");
        Check(Tool("agy", "stuck").Ask(Agent.Antigravity).Problem == Problem.Failed, "a silent program is given up");
        Check(Tool("agy", "nobody").Ask(Agent.Antigravity).Problem == Problem.SignedOut, "a tool that says in words that nobody is signed in");
        Check(Tool("agy", "empty").Ask(Agent.ZCode).Problem == Problem.NoRecord, "no ZCode log");
        Check(Tool("agy", "empty").Ask(Agent.Claude).Problem == Problem.Failed, "a tool that is not here");
        var logs = Path.Combine(box, ".zcode", "v2", "logs"); Directory.CreateDirectory(logs);
        File.WriteAllText(Path.Combine(logs, "2026-12-29.log"), "old\n" + Fixtures.ZCodeLine + "\n"); File.WriteAllText(Path.Combine(logs, "2026-12-30.log"), "nothing yet\n");
        Check(Tool("agy", "empty").Ask(Agent.ZCode).Quota?.Plan == "Start Plan", "ZCode's balance from yesterday's log");
        var sessions = Path.Combine(box, ".codex", "sessions", "2026"); Directory.CreateDirectory(sessions);
        File.WriteAllText(Path.Combine(sessions, "a.jsonl"), Fixtures.CodexLine);
        Check(Tool("codex", "empty").Ask(Agent.Codex).Quota?.Limits[0].Used == 0.72, "Codex's own record helps when it gives no answer");
    }

    static void Finding()
    {
        var house = New("house");
        Finding Look(Agent a, string[]? folders = null, Dictionary<string, string>? apps = null, Dictionary<string, string>? packages = null) =>
            new Finder { Home = house, Folders = folders ?? [], Apps = apps ?? [], Packages = packages ?? [] }.Look(Kit.Of(a));
        Dictionary<string, string> App(string name) => new() { [name] = @"C:\X" };
        Check(!Look(Agent.ZCode).Installed && !Look(Agent.ZCode).Leftover, "nothing there, nothing found");
        Directory.CreateDirectory(Path.Combine(house, ".zcode"));
        Check(!Look(Agent.ZCode).Leftover, "a bare folder proves nothing");
        Directory.CreateDirectory(Path.Combine(house, ".zcode", "v2", "logs"));
        Check(Look(Agent.ZCode).Leftover && !Look(Agent.ZCode).HasLimits, "a removed tool leaves its records");
        Check(Look(Agent.ZCode, apps: App("ZCode 3.1.0")).HasLimits, "ZCode's app is enough: its log has the balance");
        Check(Look(Agent.Claude, apps: App("Claude")) is { NeedsProgram: true, HasLimits: false }, "Claude's app alone cannot be asked");
        Check(!Look(Agent.Claude, apps: App("Claude Code Helper")).Installed && !Look(Agent.Claude, apps: App("Claudette")).Installed && Look(Agent.Claude, apps: App("Claude (User)")).Installed, "another app with a similar name is not it");
        Check(Look(Agent.WorkBuddy, apps: App("WorkBuddy AI 5.6.1")).Installed && Look(Agent.ZCode, apps: App("268CE9E6-A30B-5890-AD18-D4B3EBBA5377")).Installed, "by the installer's key as well");
        Check(Look(Agent.Claude, packages: App("Claude_1.2.3.0_x64__pzs8sxrjxfjjc")).Installed, "an app from a package");
        Check(Look(Agent.Claude, folders: [Install("claude", "empty")]).Proofs.Select(p => p.Name).SequenceEqual(["命令行"]), "what it was found by");
        Check(new Finder { Home = house, Folders = [Path.GetDirectoryName(house)!] }.Program("house") == null, "a folder is no program");
        Check(Kit.All.Select(k => k.Tool).Distinct().Count() == Kit.All.Length && Kit.All.Where(k => k.Agent != null).Select(k => k.Agent!.Value).Order().SequenceEqual(Agents.All), "every tool is listed once, and every limit has its tool");
        string abs = Path.Combine(house, "bin");
        var usual = Finder.UsualFolders(house, house, house, house, [abs + Path.PathSeparator + "relative" + Path.PathSeparator + "\"" + abs + Path.DirectorySeparatorChar + "\"", null, abs.ToUpperInvariant(), Path.Combine(house, "WindowsApps")]);
        Check(usual[0] == abs && usual.Count(f => f.Equals(abs, StringComparison.OrdinalIgnoreCase)) == 1 && !usual.Contains("relative") && !usual.Any(f => f.EndsWith("WindowsApps")), "PATH first, each folder once, none that is relative");
        if (!OperatingSystem.IsWindows()) return;
        var folder = New("bin"); File.WriteAllText(Path.Combine(folder, "codex"), "#!/bin/sh"); File.WriteAllText(Path.Combine(folder, "codex.ps1"), "");
        Check(new Finder { Folders = [folder] }.Program("codex") == null, "the scripts for other shells do not count");
        File.WriteAllText(Path.Combine(folder, "codex.cmd"), ""); Check(new Finder { Folders = [folder] }.Program("codex")!.EndsWith("codex.cmd"), "npm's batch file does");
        File.WriteAllText(Path.Combine(folder, "codex.exe"), "echo not installed"); Check(new Finder { Folders = [folder] }.Program("codex")!.EndsWith("codex.cmd"), "a text file named .exe is no program");
        File.WriteAllText(Path.Combine(folder, "codex.exe"), "MZ"); Check(new Finder { Folders = [folder] }.Program("codex")!.EndsWith("codex.exe"), "a real program comes first");
        Check(Finder.WindowsProgram(Path.Combine(house, "<version>"), "claude") == null, "a folder that cannot be opened holds no program");
        Check(Finder.Here() is { Folders.Count: > 5, Apps.Count: > 0 }, "this PC can be searched");
    }

    /// Works on the Mac too, as it only looks at files.
    public static void InsideNpm()
    {
        var npm = Directory.CreateTempSubdirectory("tp-npm").FullName;
        string Put(string path, string text) { var f = Path.Combine([npm, .. path.Split('/')]); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, text); return f; }
        Check(Finder.WindowsProgram(npm, "claude") == null, "nothing there");
        var cmd = Put("claude.cmd", "");
        Put("node_modules/@anthropic-ai/claude-code/bin/claude.exe", "#!/bin/sh");
        Check(Finder.WindowsProgram(npm, "claude") == cmd, "only the batch file works");
        var real = Put("node_modules/@anthropic-ai/claude-code/node_modules/@anthropic-ai/claude-code-win32-x64/claude.exe", "MZ");
        Check(Finder.WindowsProgram(npm, "claude") == real, "the real program inside the package");
        var codex = Put("node_modules/@openai/codex/node_modules/@openai/codex-win32-x64/vendor/x86_64-pc-windows-msvc/bin/codex.exe", "MZ"); Put("codex.cmd", "");
        Check(Finder.WindowsProgram(npm, "codex") == codex, "the same for Codex");
        Directory.Delete(npm, true);
    }

}

/// The real tokscale on made-up records, when the variable TOKENPANEL_ENGINE names it.
static class RealEngine
{
    public static void Run()
    {
        if (Environment.GetEnvironmentVariable("TOKENPANEL_ENGINE") is not { Length: > 0 } binary) return;
        Check(File.Exists(binary), "the engine is there");
        var home = Directory.CreateTempSubdirectory("tp-real").FullName;
        string conf = Path.Combine(home, "conf"), project = Path.Combine(home, ".claude", "projects", "p"), sessions = Path.Combine(home, ".codex", "sessions", "2026", "01", "01");
        Directory.CreateDirectory(Path.Combine(conf, "cache")); Directory.CreateDirectory(project); Directory.CreateDirectory(sessions);
        File.WriteAllText(Path.Combine(conf, "settings.json"), """{"scanner":{"bucketTimezone":"Asia/Kuala_Lumpur"}}""");
        var now = DateTimeOffset.UtcNow;
        string Said(DateTimeOffset at, string id, string model, int input) => $$$"""{"type":"assistant","timestamp":"{{{at.UtcDateTime:yyyy-MM-ddTHH:mm:ss.fffZ}}}","sessionId":"s","requestId":"r{{{id}}}","cwd":"/p","message":{"id":"m{{{id}}}","type":"message","role":"assistant","model":"{{{model}}}","usage":{"input_tokens":{{{input}}},"output_tokens":10,"cache_read_input_tokens":100,"cache_creation_input_tokens":0} } }""".Replace("} }", "}}");
        File.WriteAllLines(Path.Combine(project, "s.jsonl"), [Said(now.AddDays(-3), "1", "claude-opus-5-6", 1000), Said(now.AddHours(-20), "2", "claude-opus-5-6", 200), Said(now.AddMinutes(-1), "3", "claude-sonnet-5-6", 30)]);
        try
        {
            var e = new Engine(binary, conf, home: home);
            for (var round = 1; round <= 2; round++)   // The second one finds a warm cache.
            {
                var s = e.Load(last: () => true);
                var wall = Clock.Wall(now, e.Zone);
                Report R(Span x) => Report.Make(s, x, null, wall);
                Check(R(Span.Week).Total is { Total: 1230 + 330, Requests: 3 }, $"round {round}: seven days: {R(Span.Week).Total}");
                Check(R(Span.Last24h).Total is { Total: 230 + 220, Requests: 2 } && R(Span.Last24h).Models?.Count == 2, $"round {round}: 24 hours by model: {R(Span.Last24h).Total} {R(Span.Last24h).Models?.Count}");
                foreach (var x in Spans.All) Check(R(x).Buckets.Sum(b => b.Parts.Values.Sum(u => u.Total)) == R(x).Total.Total, $"round {round}: {x}: the columns add up");
                Check(Directory.EnumerateFileSystemEntries(Path.Combine(conf, "cache")).Any(), $"round {round}: the cache is kept");
            }
            Check(e.Zone.BaseUtcOffset == TimeSpan.FromHours(8) && e.ZoneName == "Asia/Kuala_Lumpur", "the time zone is still the user's");
            var quiet = System.Diagnostics.Stopwatch.StartNew();
            Check(e.Load(pace: new Pace(quiet: true)).Days.Count > 0, "a quiet report"); Console.WriteLine($"quiet report: {quiet.Elapsed.TotalSeconds:F1} s");
        }
        finally { Directory.Delete(home, true); }
    }
}
