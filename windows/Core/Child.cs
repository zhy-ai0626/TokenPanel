using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32.SafeHandles;

namespace TokenPanel;

/// How hard a piece of work may push. Quiet work stays on the efficient cores; it can be told to hurry once somebody waits for it.
public sealed class Pace(bool quiet = false)
{
    private readonly Lock gate = new();
    private readonly HashSet<Child> programs = [];
    private bool slow = quiet;

    public bool Quiet { get { lock (gate) return slow; } }

    internal void Started(Child c) { lock (gate) if (slow && programs.Add(c)) c.Slow(true); }
    internal void Ended(Child c) { lock (gate) programs.Remove(c); }

    public void Hurry()
    {
        lock (gate)
        {
            slow = false;
            foreach (var c in programs) c.Slow(false);
            programs.Clear();
        }
    }
}

/// A program that was started here, together with everything it starts in turn.
public sealed class Child : IDisposable
{
    private static readonly Lock gate = new();
    private static readonly HashSet<Child> running = [];
    private static bool quitting;

    private readonly Process process;
    private readonly SafeFileHandle? job;
    private readonly Pace pace;

    public Stream Output => process.StandardOutput.BaseStream;
    public Stream Errors => process.StandardError.BaseStream;
    public Stream Input => process.StandardInput.BaseStream;
    public int Id => process.Id;
    public int ExitCode => process.ExitCode;
    public bool WaitForExit(TimeSpan time) => process.WaitForExit(time);

    /// Every program starts here, so that none can slip in while the app is quitting. A variable set to null is removed.
    public Child(string file, IEnumerable<string> args, string folder, IEnumerable<KeyValuePair<string, string?>> variables, Pace pace)
    {
        this.pace = pace;
        var s = new ProcessStartInfo { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (OperatingSystem.IsWindows() && Path.GetExtension(file).ToLowerInvariant() is ".cmd" or ".bat")
        {
            // What npm installs is a batch file, which only cmd.exe can run. All arguments come from this app, none from outside.
            s.FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            s.Arguments = $"/d /s /c \"\"{file}\" {string.Join(' ', args.Select(Quote))}\"";
        }
        else { s.FileName = file; foreach (var a in args) s.ArgumentList.Add(a); }
        foreach (var (k, v) in variables) if (v == null) s.Environment.Remove(k); else s.Environment[k] = v;

        lock (gate)
        {
            if (quitting) throw new SpokenException(new("App 正在退出。", "The app is quitting."));
            if (OperatingSystem.IsWindows()) job = Native.NewJob();
            try { process = Process.Start(s)!; }
            catch { job?.Dispose(); throw; }
            if (OperatingSystem.IsWindows()) Native.Put(process.SafeHandle, job!);
            running.Add(this);
        }
        pace.Started(this);
    }

    private static string Quote(string a) => a.Length > 0 && a.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') ? a
        : a.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ' ') ? $"\"{a}\"" : throw new ArgumentException("not for cmd.exe: " + a);

    internal void Slow(bool slow)
    {
        if (!OperatingSystem.IsWindows()) return;
        Native.Slow(process, slow);
        if (job == null) return;
        // What it has started already; later ones inherit the priority.
        foreach (var id in Native.Members(job))
            try { using var p = Process.GetProcessById(id); Native.Slow(p, slow); } catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { }
    }

    private void Kill()
    {
        try
        {
            if (OperatingSystem.IsWindows() && job is { IsClosed: false }) Native.End(job);
            process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException or ObjectDisposedException) { }   // Gone already.
    }

    /// Ends the program and all it started.
    public void Dispose()
    {
        pace.Ended(this);
        lock (gate) if (!running.Remove(this)) return;
        Kill();
        process.WaitForExit(2000);
        job?.Dispose();
        process.Dispose();
    }

    /// Called when the app quits, so that nothing keeps running without it.
    public static void StopAll() { lock (gate) { quitting = true; foreach (var c in running) c.Kill(); } }
    /// Only for tests, which go on after trying `StopAll`.
    public static void Reopen() { lock (gate) quitting = false; }
}

/// A folder of our own for one piece of work, gone afterwards.
public sealed class Scratch : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"TokenPanel-{Environment.ProcessId}-{Guid.NewGuid():N}");
    public Scratch() => Directory.CreateDirectory(Path);
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() => Remove(Path);

    /// Deletes links, never what they point to. A virus scanner may hold a new file for a moment.
    internal static void Remove(string folder)
    {
        for (var i = 0; i < 5; i++)
        {
            try
            {
                // The links go first, one by one: .NET takes a junction for a mounted drive and complains after removing it.
                foreach (var d in new DirectoryInfo(folder).GetDirectories()) if (d.Attributes.HasFlag(FileAttributes.ReparsePoint)) d.Delete(false);
                Directory.Delete(folder, true);
                return;
            }
            catch (DirectoryNotFoundException) { return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }

    /// Removes what a report left behind when the app ended in the middle of it: this process's folders and those of
    /// processes that are gone. Another copy that is still counting keeps its own.
    public static void CleanUp()
    {
        try
        {
            foreach (var f in Directory.GetDirectories(System.IO.Path.GetTempPath(), "TokenPanel-*"))
            {
                if (!int.TryParse(System.IO.Path.GetFileName(f).Split('-')[1], out var owner)) continue;
                if (owner != Environment.ProcessId && Runs(owner)) continue;
                Remove(f);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    private static bool Runs(int id) { try { using var p = Process.GetProcessById(id); return !p.HasExited; } catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return false; } }
}

/// A clock that stands still while the PC sleeps. Only differences count.
public static class Awake
{
    public static TimeSpan Now => OperatingSystem.IsWindows() ? Native.AwakeTime() : Stopwatch.GetElapsedTime(0);
}
