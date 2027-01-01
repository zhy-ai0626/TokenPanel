using System.Diagnostics;
using System.Runtime.Versioning;
using static TokenPanel.Tests.Program;

namespace TokenPanel.Tests;

/// What only Windows can show.
[SupportedOSPlatform("windows")]
static class OnWindows
{
    public static void Run()
    {
        var box = Directory.CreateTempSubdirectory("tp-win").FullName;
        // Junctions: read and write through them, then delete the link and keep the files.
        string real = Path.Combine(box, "real folder 中文"), link = Path.Combine(box, "temp", "cache");
        Directory.CreateDirectory(Path.Combine(real, "sub")); Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        File.WriteAllText(Path.Combine(real, "sub", "a"), "1");
        Native.Junction(link, real);
        Check(File.ReadAllText(Path.Combine(link, "sub", "a")) == "1" && new DirectoryInfo(link).LinkTarget?.TrimEnd('\\') == real, "a junction leads to the folder: " + new DirectoryInfo(link).LinkTarget);
        File.WriteAllText(Path.Combine(link, "b"), "2");
        var clock = Stopwatch.StartNew();
        Scratch.Remove(Path.GetDirectoryName(link)!);
        Check(clock.ElapsedMilliseconds < 100, "the folder goes at the first try");
        Check(File.ReadAllText(Path.Combine(real, "b")) == "2" && File.Exists(Path.Combine(real, "sub", "a")), "deleting the link keeps the files");
        Check(!Directory.Exists(link), "and the link is gone");
        Check(Native.HardLink(Path.Combine(box, "c"), Path.Combine(real, "b")) && File.ReadAllText(Path.Combine(box, "c")) == "2", "hard links");

        // Quiet work runs slowly, and hurries when told to. What a program starts later is slow as well.
        var pace = new Pace(quiet: true);
        var folder = Path.Combine(box, "slow"); Directory.CreateDirectory(folder);
        using (var c = new Child(Environment.ProcessPath!, ["play", "stuck", folder], folder, [], pace))
        {
            using var p = Process.GetProcessById(c.Id);
            Check(Native.IsSlow(p) && p.PriorityClass == ProcessPriorityClass.Idle, "quiet work runs on the efficient cores, at the lowest priority");
            pace.Hurry(); p.Refresh();
            Check(!Native.IsSlow(p) && p.PriorityClass == ProcessPriorityClass.Normal, "until somebody waits for it");
        }
        using (var c = new Child(Environment.ProcessPath!, ["play", "stuck", folder], folder, [], new Pace()))
        {
            using var p = Process.GetProcessById(c.Id);
            using var me = Process.GetCurrentProcess();   // GitHub's PC itself may run at a lower priority, which is passed on.
            Check(!Native.IsSlow(p) && p.PriorityClass == (me.PriorityClass is ProcessPriorityClass.Idle or ProcessPriorityClass.BelowNormal ? me.PriorityClass : ProcessPriorityClass.Normal), $"other work runs at full speed: {p.PriorityClass}, this is {me.PriorityClass}, slow {Native.IsSlow(p)}");
        }
        Directory.Delete(box, true);
    }
}
