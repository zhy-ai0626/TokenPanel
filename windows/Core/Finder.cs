using System.Runtime.Versioning;
using Microsoft.Win32;

namespace TokenPanel;

// Which tools are on this PC. A folder in the home directory alone proves little: it stays after a tool is removed, and
// other programs create some of them. So a tool counts as installed when its program or its app is here, and only files
// that the tool itself writes count as its records.

/// One tool as it is installed, with everything that can show it. `Apps` are names in Windows' list of installed apps,
/// `Packages` the beginnings of Store package names, `Records` are below the home folder. `Agent` tells where its limits
/// come from; null when it has none that can be read.
public sealed record Kit(Tool Tool, string? Command, string[] Apps, string[] Packages, string[] Records, Agent? Agent)
{
    public static readonly Kit[] All =
    [
        new(Tool.Claude, "claude", ["Claude"], ["Claude_"], [@".claude\projects", @".claude\history.jsonl"], TokenPanel.Agent.Claude),
        new(Tool.Codex, "codex", ["Codex"], ["OpenAI.Codex_"], [@".codex\sessions", @".codex\history.jsonl"], TokenPanel.Agent.Codex),
        new(Tool.Antigravity, "agy", ["Antigravity"], [], [@".gemini\antigravity-cli\conversations", @".gemini\antigravity\conversations"], TokenPanel.Agent.Antigravity),
        new(Tool.Copilot, "copilot", [], [], [@".copilot\session-state"], TokenPanel.Agent.Copilot),
        new(Tool.ZCode, "zcode", ["ZCode"], [], [@".zcode\v2\logs", @".zcode\v2\tasks-index.sqlite"], TokenPanel.Agent.ZCode),
        new(Tool.WorkBuddy, null, ["WorkBuddy"], [], [@".workbuddy-ai\app", @".workbuddy-ai\artifact-index", @".workbuddy\app"], TokenPanel.Agent.WorkBuddy),
        new(Tool.CodeBuddy, "codebuddy", [], [], [@".codebuddy\projects", @".codebuddy\history.jsonl"], null),
        new(Tool.OpenCode, "opencode", ["OpenCode"], [], [@".local\share\opencode\opencode.db"], null),
        new(Tool.Dsh, null, ["DeepSeek Harness"], [], [@".dsh\sessions", @".dsh\profiles"], null)
    ];
    public static Kit Of(Agent a) => All.First(k => k.Agent == a);
}

/// What was found of one tool.
public sealed record Finding(Kit Kit, string? Program, string? App, string? Records)
{
    public bool Installed => Program != null || App != null;
    /// Gone, but its records are still here and still count as usage.
    public bool Leftover => !Installed && Records != null;
    /// The limits of these tools are asked for through their command line program.
    public bool NeedsProgram => Kit.Agent?.AsksProgram() == true && Installed && Program == null;
    public bool HasLimits => Kit.Agent != null && Installed && !NeedsProgram;

    public IEnumerable<(string Name, string Place)> Proofs
    {
        get
        {
            if (Program != null) yield return (L("命令行", "Command line"), Program);
            if (App != null) yield return (L("桌面版", "App"), App);
            if (Records != null) yield return (L("本机记录", "Records"), Records);
        }
    }
}

public sealed class Finder
{
    public string Home { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public IReadOnlyList<string> Folders { get; init; } = [];
    /// Installed apps by name, and where they are.
    public IReadOnlyDictionary<string, string> Apps { get; init; } = new Dictionary<string, string>();
    /// Store packages and where they are.
    public IReadOnlyDictionary<string, string> Packages { get; init; } = new Dictionary<string, string>();

    /// Looks at this PC. A tool may have been installed since the app started, so PATH is read from the registry too.
    public static Finder Here()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var paths = new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine }.Select(t => Environment.GetEnvironmentVariable("PATH", t));
        return new()
        {
            Home = home, Folders = UsualFolders(home, local, roaming, programs, paths),
            Apps = OperatingSystem.IsWindows() ? InstalledApps() : new Dictionary<string, string>(),
            Packages = OperatingSystem.IsWindows() ? StorePackages() : new Dictionary<string, string>()
        };
    }

    public static List<string> UsualFolders(string home, string local, string roaming, string programs, IEnumerable<string?> paths)
    {
        IEnumerable<string> all =
        [
            .. paths.SelectMany(p => (p ?? "").Split(Path.PathSeparator)).Select(p => Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'))),
            Path.Combine(home, ".local", "bin"), Path.Combine(roaming, "npm"), Path.Combine(local, "Microsoft", "WinGet", "Links"), Path.Combine(programs, "nodejs"),
            Path.Combine(home, "scoop", "shims"), Path.Combine(home, ".bun", "bin"), Path.Combine(home, ".opencode", "bin"), Path.Combine(local, "pnpm"),
            Path.Combine(local, "Volta", "bin"), Path.Combine(home, ".volta", "bin")
        ];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        // A relative folder would depend on where this app runs.
        return [.. all.Where(Path.IsPathFullyQualified).Select(Path.TrimEndingDirectorySeparator).Where(seen.Add)];
    }

    [SupportedOSPlatform("windows")]
    private static Dictionary<string, string> InstalledApps()
    {
        Dictionary<string, string> found = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (hive, view) in new[] { (RegistryHive.CurrentUser, RegistryView.Default), (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32) })
            Registry(() =>
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var all = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                foreach (var name in all?.GetSubKeyNames() ?? [])
                    Registry(() =>
                    {
                        using var k = all!.OpenSubKey(name);
                        if (k?.GetValue("DisplayName") is not string title) return;
                        var folder = (k.GetValue("InstallLocation") as string)?.Trim().Trim('"');
                        if (string.IsNullOrEmpty(folder) && k.GetValue("DisplayIcon") is string icon) folder = Path.GetDirectoryName(icon.Split(',')[0].Trim('"'));
                        // An entry may outlive its app.
                        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder)) found.TryAdd(title, folder);
                    });
            });
        return found;
    }

    [SupportedOSPlatform("windows")]
    private static Dictionary<string, string> StorePackages()
    {
        Dictionary<string, string> found = new(StringComparer.OrdinalIgnoreCase);
        Registry(() =>
        {
            using var all = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
            foreach (var name in all?.GetSubKeyNames() ?? [])
                Registry(() => { using var k = all!.OpenSubKey(name); if (k?.GetValue("PackageRootFolder") is string folder) found.TryAdd(name, folder); });
        });
        return found;
    }

    private static void Registry(Action read) { try { read(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { } }

    /// The program of that name as Windows would start it. Only kinds that can be started directly count.
    public string? Program(string name)
    {
        string[] kinds = OperatingSystem.IsWindows() ? [".exe", ".cmd", ".bat"] : [""];
        foreach (var folder in Folders)
            foreach (var kind in kinds)
                if (Path.Combine(folder, name + kind) is var f && File.Exists(f)) return f;
        return null;
    }

    /// "Claude" also matches "Claude 1.2.3" and "Claude (User)", but not "Claude Code Helper".
    private static bool Named(string title, string name) =>
        title.StartsWith(name, StringComparison.OrdinalIgnoreCase) && (title.Length == name.Length || (title[name.Length] == ' ' && title.Length > name.Length + 1 && (char.IsDigit(title[name.Length + 1]) || title[name.Length + 1] == '(')));

    public Finding Look(Kit k) => new(k, k.Command == null ? null : Program(k.Command),
        Apps.Where(a => k.Apps.Any(n => Named(a.Key, n))).Select(a => a.Value).Concat(Packages.Where(p => k.Packages.Any(n => p.Key.StartsWith(n, StringComparison.OrdinalIgnoreCase))).Select(p => p.Value)).FirstOrDefault(),
        k.Records.Select(r => Path.Combine(Home, r.Replace('\\', Path.DirectorySeparatorChar))).FirstOrDefault(Path.Exists));
    public IReadOnlyList<Finding> Look() => [.. Kit.All.Select(Look)];
}
