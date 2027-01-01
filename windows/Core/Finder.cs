using System.Runtime.Versioning;
using Microsoft.Win32;

namespace TokenPanel;

// Which tools are on this PC. A folder in the home directory alone proves little: it stays after a tool is removed, and
// other programs create some of them. So a tool counts as installed when its program or its app is here, and only files
// that the tool itself writes count as its records.

/// One tool as it is installed, with everything that can show it. `Apps` are names or keys in Windows' list of installed
/// apps, `Packages` the beginnings of Store package names, `Records` are below the home folder. `Agent` tells where its
/// limits come from; null when it has none that can be read.
public sealed record Kit(Tool Tool, string? Command, string[] Apps, string[] Packages, string[] Records, Agent? Agent)
{
    public static readonly Kit[] All =
    [
        new(Tool.Claude, "claude", ["Claude", "AnthropicClaude"], ["Claude_", "AnthropicPBC.Claude_"], [@".claude\projects", @".claude\history.jsonl"], TokenPanel.Agent.Claude),
        // The ChatGPT app is the package OpenAI.Codex, and brings Codex along.
        new(Tool.Codex, "codex", ["Codex"], ["OpenAI.Codex_"], [@".codex\sessions", @".codex\history.jsonl"], TokenPanel.Agent.Codex),
        new(Tool.Antigravity, "agy", ["Antigravity", "Antigravity IDE"], [], [@".gemini\antigravity-cli\conversations", @".gemini\antigravity\conversations", @".gemini\antigravity-ide\conversations"], TokenPanel.Agent.Antigravity),
        new(Tool.Copilot, "copilot", [], [], [@".copilot\session-state"], TokenPanel.Agent.Copilot),
        new(Tool.ZCode, "zcode", ["ZCode", "Z Code", "268ce9e6-a30b-5890-ad18-d4b3ebba5377"], [], [@".zcode\v2\logs", @".zcode\cli\db\db.sqlite", @".zcode\projects"], TokenPanel.Agent.ZCode),
        new(Tool.WorkBuddy, null, ["WorkBuddy AI", "WorkBuddy", "C02C88CB-5DAE-4330-AEC1-572CFD048A59", "BFD312E9-1019-4F57-9F44-F86246833B50"], [], [@".workbuddy-ai\projects", @".workbuddy-ai\app", @".workbuddy\projects"], TokenPanel.Agent.WorkBuddy),
        new(Tool.CodeBuddy, "codebuddy", [], [], [@".codebuddy\projects", @".codebuddy\history.jsonl"], null),
        new(Tool.OpenCode, "opencode", ["OpenCode", "ai.opencode.desktop"], [], [@".local\share\opencode\opencode.db", @".local\share\opencode\storage\message"], null),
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
            Home = home, Folders = [.. UsualFolders(home, local, roaming, programs, paths).Where(Directory.Exists)],   // One question for a network folder that is away, not one for each tool.
            Apps = OperatingSystem.IsWindows() ? InstalledApps() : new Dictionary<string, string>(),
            Packages = OperatingSystem.IsWindows() ? StorePackages() : new Dictionary<string, string>()
        };
    }

    /// PATH first, then where the installers and package managers put programs.
    public static List<string> UsualFolders(string home, string local, string roaming, string programs, IEnumerable<string?> paths)
    {
        static string? Set(string name, string folder) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? Path.Combine(v, folder) : null;
        IEnumerable<string?> all =
        [
            .. paths.SelectMany(p => (p ?? "").Split(Path.PathSeparator)).Select(p => Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'))),
            Path.Combine(home, ".local", "bin"), Path.Combine(local, "Programs", "OpenAI", "Codex", "bin"), Path.Combine(local, "agy", "bin"), Path.Combine(local, "codebuddy", "bin"),
            Path.Combine(roaming, "npm"), Path.Combine(programs, "nodejs"), Path.Combine(local, "Microsoft", "WinGet", "Links"), Path.Combine(programs, "WinGet", "Links"),
            Set("SCOOP", "shims"), Path.Combine(home, "scoop", "shims"), Set("ChocolateyInstall", "bin"),
            Path.Combine(home, ".bun", "bin"), Path.Combine(home, ".opencode", "bin"), Path.Combine(local, "pnpm"), Path.Combine(local, "Volta", "bin"), Path.Combine(home, ".volta", "bin"),
            // Where winget may not make links, the program stays in its package's folder.
            .. Below(Path.Combine(local, "Microsoft", "WinGet", "Packages")), .. Below(Path.Combine(programs, "WinGet", "Packages")),
            // The ChatGPT app keeps a copy of Codex here, one folder for each version.
            .. Below(Path.Combine(local, "OpenAI", "Codex", "bin"))
        ];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        // A relative folder would depend on where this app runs. What lies in WindowsApps opens desktop apps.
        return [.. all.OfType<string>().Where(Path.IsPathFullyQualified).Select(Path.TrimEndingDirectorySeparator)
            .Where(f => !Path.GetFileName(f).Equals("WindowsApps", StringComparison.OrdinalIgnoreCase)).Where(seen.Add)];
    }

    /// The folders in `folder`, newest first.
    private static IEnumerable<string> Below(string folder)
    {
        try { return new DirectoryInfo(folder).GetDirectories().Where(d => !d.Name.StartsWith('.')).OrderByDescending(d => d.LastWriteTimeUtc).Select(d => d.FullName).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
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
                        if (k?.GetValue("DisplayName") is not string title) return;   // Updates and parts have no name.
                        var folder = (k.GetValue("InstallLocation") as string)?.Trim().Trim('"');
                        if (string.IsNullOrEmpty(folder) && k.GetValue("DisplayIcon") is string icon) folder = Path.GetDirectoryName(icon.Split(',')[0].Trim('"'));
                        // An entry may outlive its app.
                        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
                        found.TryAdd(title, folder); found.TryAdd(name.Trim('{', '}'), folder);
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
    public string? Program(string name) => OperatingSystem.IsWindows()
        ? Folders.Select(f => WindowsProgram(f, name)).FirstOrDefault(p => p != null)
        : Folders.Select(f => Path.Combine(f, name)).FirstOrDefault(File.Exists);

    internal static string? WindowsProgram(string folder, string name)
    {
        if (Path.Combine(folder, name + ".exe") is var exe && Runs(exe)) return exe;
        if (Path.Combine(folder, name + ".cmd") is var cmd && !File.Exists(cmd)) return null;
        // npm's batch file starts Node, which starts the real program. Starting that one directly saves both, and cmd.exe's own rules for arguments.
        string modules = Path.Combine(folder, "node_modules");
        string[] inside = name switch
        {
            "claude" => ["@anthropic-ai/claude-code/bin/claude.exe", "@anthropic-ai/claude-code/node_modules/@anthropic-ai/claude-code-win32-x64/claude.exe", "@anthropic-ai/claude-code-win32-x64/claude.exe"],
            "codex" => [.. new[] { "@openai/codex/node_modules/@openai/codex-win32-x64", "@openai/codex-win32-x64", "@openai/codex" }.Select(p => p + "/vendor/x86_64-pc-windows-msvc/bin/codex.exe")],
            "copilot" => ["@github/copilot/node_modules/@github/copilot-win32-x64/copilot.exe", "@github/copilot-win32-x64/copilot.exe"],
            _ => []
        };
        return inside.Select(p => Path.Combine(modules, p.Replace('/', Path.DirectorySeparatorChar))).FirstOrDefault(Runs) ?? cmd;
    }

    /// Some npm packages put a text file named .exe in place until their set-up step has run, which npm may skip.
    private static bool Runs(string file)
    {
        try { using var f = File.OpenRead(file); return f.ReadByte() == 'M' && f.ReadByte() == 'Z'; }
        // A link of the Store cannot be opened, but it can be started.
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return File.Exists(file); }
    }

    /// "Claude" also matches "Claude 1.2.3" and "Claude (User)", but not "Claude Code Helper".
    private static bool Named(string title, string name) =>
        title.StartsWith(name, StringComparison.OrdinalIgnoreCase) && (title.Length == name.Length || (title[name.Length] == ' ' && title.Length > name.Length + 1 && (char.IsDigit(title[name.Length + 1]) || title[name.Length + 1] == '(')));

    public Finding Look(Kit k) => new(k, k.Command == null ? null : Program(k.Command),
        Apps.Where(a => k.Apps.Any(n => Named(a.Key, n))).Select(a => a.Value).Concat(Packages.Where(p => k.Packages.Any(n => p.Key.StartsWith(n, StringComparison.OrdinalIgnoreCase))).Select(p => p.Value)).FirstOrDefault(),
        k.Records.Select(r => Path.Combine(Home, r.Replace('\\', Path.DirectorySeparatorChar))).FirstOrDefault(Path.Exists));
    public IReadOnlyList<Finding> Look() => [.. Kit.All.Select(Look)];
}
