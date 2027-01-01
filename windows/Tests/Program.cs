global using static TokenPanel.Speech;
using System.Runtime.CompilerServices;

namespace TokenPanel.Tests;

static class Program
{
    static int passed, failed;
    public static void Check(bool ok, string what, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        if (ok) passed++; else { failed++; Console.WriteLine($"FAIL {Path.GetFileName(file)}:{line}: {what}"); }
    }

    static int Main(string[] args)
    {
        if (args is ["play", ..]) return Programs.Play(args[1..]);
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        foreach (var (name, part) in new (string, Action)[] { ("pure", Pure.Run), ("sign-in", SignIn.Run), ("programs", Programs.Run), ("npm", Programs.InsideNpm), ("real engine", RealEngine.Run), ("windows", () => { if (OperatingSystem.IsWindows()) OnWindows.Run(); }) })
        {
            int before = passed + failed; var clock = System.Diagnostics.Stopwatch.StartNew();
            try { part(); } catch (Exception e) { failed++; Console.WriteLine($"FAIL {name}: {e}"); }
            Console.WriteLine($"{name}: {passed + failed - before} checks, {clock.Elapsed.TotalSeconds:F1} s");
        }
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
