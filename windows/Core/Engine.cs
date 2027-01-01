using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TokenPanel;

/// tokscale.exe needs Microsoft's C++ runtime, which most PCs have, but not all.
public sealed class MissingRuntime() : SpokenException(new("这台电脑缺少微软的 VC++ 运行库，统计程序无法启动。安装后点刷新。", "The counting program needs Microsoft's Visual C++ runtime, which this PC lacks. Install it, then refresh."))
{
    public static readonly Uri Download = new("https://aka.ms/vc14/vc_redist.x64.exe");
}

/// Runs the bundled tokscale, always with `--offline`.
public sealed class Engine(string binary, string? config = null, IReadOnlyList<string>? before = null, string? home = null)
{
    /// Where tokscale keeps its settings, prices and cache.
    private readonly string config = config ?? (Environment.GetEnvironmentVariable("TOKSCALE_CONFIG_DIR") is { Length: > 0 } own && Path.IsPathFullyQualified(own) ? own : OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "tokscale")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "tokscale"));
    /// The same, as the user would look for it.
    public string SettingsPlace => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) is { Length: > 0 } a && OperatingSystem.IsWindows() && Settings.StartsWith(a, StringComparison.OrdinalIgnoreCase) ? "%APPDATA%" + Settings[a.Length..] : Settings;
    private string Settings => Path.Combine(config, "settings.json");

    public static Engine? Bundled()
    {
        var inside = Path.Combine(AppContext.BaseDirectory, "engine", "tokscale.exe");
        // The variable is only for checks.
        return new[] { inside, Environment.GetEnvironmentVariable("TOKENPANEL_ENGINE") }.FirstOrDefault(File.Exists) is { } f ? new(f) : null;
    }

    /// tokscale files usage under the time zone in its settings, so "today" follows that zone.
    public TimeZoneInfo Zone => ZoneSetting is { } name && TimeZoneInfo.TryFindSystemTimeZoneById(name, out var z) ? z : TimeZoneInfo.Local;
    public string ZoneName => ZoneSetting is { } name && TimeZoneInfo.TryFindSystemTimeZoneById(name, out _) ? name
        : TimeZoneInfo.Local.HasIanaId || !TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var iana) ? TimeZoneInfo.Local.Id : iana;

    private JsonObject ReadSettings()
    {
        try { return JsonNode.Parse(File.ReadAllBytes(Settings)) as JsonObject ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }
    private string? ZoneSetting => (ReadSettings()["scanner"] as JsonObject)?["bucketTimezone"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private byte[] Run(IEnumerable<string> args, TimeSpan time, Pace pace, bool online = false, string? settings = null)
    {
        using var folder = new Scratch();
        Dictionary<string, string?> variables = new() { ["TOKSCALE_CONFIG_DIR"] = settings ?? config };
        // tokscale looks for records where HOME points, but on Windows the tools write theirs to the user's folder, which it takes without HOME.
        if (home != null || OperatingSystem.IsWindows()) variables["HOME"] = home;
        // `--offline` already forbids it; should a request slip through, it ends at a closed door.
        if (!online) foreach (var k in new[] { "HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY" }) variables[k] = "http://127.0.0.1:9";
        if (!online) variables["NO_PROXY"] = null;
        Child c;
        try { c = new(binary, [.. before ?? [], .. args], folder.Path, variables, pace); }
        catch (Win32Exception e) { throw new SpokenException(new($"统计程序无法启动：{e.Message}", $"The counting program did not start: {e.Message}")); }
        using (c)
        {
            c.Input.Dispose();
            Task<byte[]> said = ReadAll(c.Output, int.MaxValue), errors = ReadAll(c.Errors, 4000);
            var seconds = Math.Max(1, time.TotalSeconds);
            var clock = Awake.Now;
            if (!c.WaitForExit(TimeSpan.FromSeconds(seconds)) || !Task.WaitAll([said, errors], TimeSpan.FromSeconds(Math.Max(2, seconds - (Awake.Now - clock).TotalSeconds))))
                throw new SpokenException(new($"统计超过 {(int)seconds} 秒没有完成，已停止。", $"The report was stopped: it took more than {(int)seconds} seconds."));
            if (c.ExitCode == 0) return said.Result;
            if (c.ExitCode == unchecked((int)0xC0000135)) throw new MissingRuntime();
            var text = Encoding.UTF8.GetString(errors.Result).Trim();
            if (text.Length > 600) text = text[^600..];
            throw new SpokenException(new($"统计程序出错（{c.ExitCode}）：{text}", $"The counting program failed ({c.ExitCode}): {text}"));
        }
    }

    /// Everything, or only the last `most` bytes of it. Reading never stops, because a full pipe would block the program.
    private static async Task<byte[]> ReadAll(Stream s, int most)
    {
        using var all = new MemoryStream();
        var part = new byte[32768];
        try
        {
            for (int n; (n = await s.ReadAsync(part).ConfigureAwait(false)) > 0;)
            {
                all.Write(part, 0, n);
                if (most == int.MaxValue || all.Length <= most * 2L) continue;
                var end = all.ToArray()[^most..];
                all.SetLength(0); all.Write(end);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { }   // It was stopped.
        return all.ToArray();
    }

    /// Reads all usage. Blocks for a few seconds; call it off the main thread.
    public Snapshot Load(DateTimeOffset? at = null, double limit = 120, Pace? pace = null, Func<bool>? last = null)
    {
        pace ??= new();
        var now = at ?? DateTimeOffset.UtcNow;
        var clock = Awake.Now;
        var all = TimeSpan.FromSeconds(pace.Quiet ? 300 : limit);
        TimeSpan Left() => all - (Awake.Now - clock);   // A PC that sleeps in between uses up nothing.

        // The first run writes the time zone into tokscale's settings, so the zone is read after it.
        var graph = Daily([], config, Left(), pace);
        var since = Clock.Wall(now, Zone).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        List<Entry> hours = [];
        foreach (var client in graph.ClientsSince(since))
            hours.AddRange(Reading.Hours(Run(["hourly", "--json", "--offline", "--no-spinner", "--since", since, "-c", client], Left(), pace), client, graph.WithoutPrice));
        LastDay? day = null;
        if (last?.Invoke() == true) try { day = LastDay(now, Left(), pace); } catch (Exception e) when (e is SpokenException or IOException or UnauthorizedAccessException or Win32Exception) { }   // The rest is good without it.
        return new(graph.Days, hours, now, day);
    }

    private Graph Daily(string[] more, string settings, TimeSpan time, Pace pace)
    {
        using var folder = new Scratch();
        var file = folder.File("graph.json");
        Run(["graph", "--offline", "--no-spinner", "--output", file, .. more], time, pace, settings: settings);
        if (!File.Exists(file)) throw new BadData("graph.json");
        return new(File.ReadAllBytes(file));
    }

    /// The last 24 hours by model; null where they cannot be had.
    public LastDay? LastDay(DateTimeOffset? at = null, TimeSpan? limit = null, Pace? pace = null)
    {
        if (TokenPanel.LastDay.For(at ?? DateTimeOffset.UtcNow, Zone) is not { } w) return null;
        // The user's settings with the other time zone, in a folder of our own. Everything else there (prices, caches, other tools' data) is linked.
        using var folder = new Scratch();
        var settings = ReadSettings();
        if (settings["scanner"] is not JsonObject) settings["scanner"] = new JsonObject();
        settings["scanner"]!["bucketTimezone"] = w.Zone;
        File.WriteAllText(folder.File("settings.json"), settings.ToJsonString());
        if (Directory.Exists(config))
        {
            foreach (var d in Directory.GetDirectories(config)) LinkFolder(folder.File(Path.GetFileName(d)), d);
            foreach (var f in Directory.GetFiles(config)) if (Path.GetFileName(f) is var n and not ("settings.json" or ".settings.lock")) LinkFile(folder.File(n), f);
        }
        var graph = Daily(["--since", w.Date, "--until", w.Date], folder.Path, limit ?? TimeSpan.FromSeconds(60), pace ?? new());
        return new(w.End, [.. graph.Days.Select(e => e with { Start = w.End.AddDays(-1) })]);
    }

    private static void LinkFolder(string link, string folder)
    {
        if (OperatingSystem.IsWindows()) Native.Junction(link, folder); else Directory.CreateSymbolicLink(link, folder);
    }
    private static void LinkFile(string link, string file)
    {
        if (!OperatingSystem.IsWindows()) File.CreateSymbolicLink(link, file);
        else if (!Native.HardLink(link, file)) File.Copy(file, link);   // On another drive.
    }

    /// The only step that goes online: downloads public price lists.
    public void RefreshPrices() => Run(["pricing", "refresh", "--no-spinner"], TimeSpan.FromSeconds(90), new(), online: true);
}
