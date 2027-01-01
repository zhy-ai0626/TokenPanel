using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace TokenPanel;

/// The few calls into Windows that .NET has no name for.
[SupportedOSPlatform("windows")]
internal static partial class Native
{
    // A job holds a program and everything it starts. Closing the job ends them all, also when this app crashes.

    [LibraryImport("kernel32.dll", SetLastError = true)] private static partial SafeFileHandle CreateJobObjectW(nint security, nint name);
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetInformationJobObject(SafeFileHandle job, int kind, void* info, int size);
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryInformationJobObject(SafeFileHandle job, int kind, void* info, int size, int* got);
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateJobObject(SafeFileHandle job, uint code);

    [StructLayout(LayoutKind.Sequential)]
    private struct Limits   // JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint SmallestSet, LargestSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
        public ulong R0, R1, R2, R3, R4, R5;   // IO_COUNTERS
        public nuint ProcessMemory, JobMemory, PeakProcess, PeakJob;
    }

    public static unsafe SafeFileHandle NewJob()
    {
        var job = CreateJobObjectW(0, 0);
        if (job.IsInvalid) throw new Win32Exception();
        var l = new Limits { Flags = 0x2000 };   // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        if (!SetInformationJobObject(job, 9, &l, sizeof(Limits))) { var e = new Win32Exception(); job.Dispose(); throw e; }
        return job;
    }

    public static bool Put(SafeProcessHandle process, SafeFileHandle job) => AssignProcessToJobObject(job, process);
    public static void End(SafeFileHandle job) => TerminateJobObject(job, 1);

    public static unsafe int[] Members(SafeFileHandle job)
    {
        const int most = 512;
        var b = stackalloc byte[8 + most * sizeof(nuint)];   // Two counts, then the process numbers.
        if (!QueryInformationJobObject(job, 3, b, 8 + most * sizeof(nuint), null) && Marshal.GetLastPInvokeError() != 234) return [];
        var n = Math.Min(((int*)b)[1], most);
        var all = new int[n];
        for (var i = 0; i < n; i++) all[i] = (int)((nuint*)(b + 8))[i];
        return all;
    }

    [LibraryImport("kernel32.dll")] private static partial uint SetErrorMode(uint mode);
    /// A program that cannot start must not put a message box on the screen; the programs started here take this over.
    public static void NoErrorBoxes() => SetErrorMode(0x8003);

    // Energy. EcoQoS keeps a program on the efficient cores and at low clock rates.

    [StructLayout(LayoutKind.Sequential)] private struct Throttling { public uint Version, Mask, State; }
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetProcessInformation(SafeProcessHandle process, int kind, void* info, int size);
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetProcessInformation(SafeProcessHandle process, int kind, void* info, int size);

    [LibraryImport("kernel32.dll")] private static partial void QueryUnbiasedInterruptTime(out ulong time);
    /// Time since the start of Windows, without the time it slept.
    public static TimeSpan AwakeTime() { QueryUnbiasedInterruptTime(out var t); return TimeSpan.FromTicks((long)t); }

    public static unsafe void Slow(Process p, bool slow)
    {
        try
        {
            p.PriorityClass = slow ? ProcessPriorityClass.Idle : ProcessPriorityClass.Normal;
            var t = new Throttling { Version = 1, Mask = slow ? 1u : 0, State = slow ? 1u : 0 };   // Without a mask Windows decides again.
            SetProcessInformation(p.SafeHandle, 4, &t, sizeof(Throttling));
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }   // It has just ended.
    }

    public static unsafe bool IsSlow(Process p)
    {
        var t = new Throttling { Version = 1 };
        return GetProcessInformation(p.SafeHandle, 4, &t, sizeof(Throttling)) && (t.State & 1) == 1;
    }

    // A junction is a link to a folder that needs no special rights, unlike a symbolic link.

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint how, uint flags, nint template);
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool DeviceIoControl(SafeFileHandle h, uint code, void* input, int inputSize, void* output, int outputSize, int* got, nint overlapped);
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLinkW(string link, string file, nint security);

    public static unsafe void Junction(string link, string folder)
    {
        folder = Path.GetFullPath(folder).TrimEnd('\\');
        Directory.CreateDirectory(link);
        string real = @"\??\" + folder;
        int a = real.Length * 2, b = folder.Length * 2, size = 16 + a + 2 + b + 2;
        var data = new byte[size];
        fixed (byte* p = data)
        {
            *(uint*)p = 0xA0000003;                     // IO_REPARSE_TAG_MOUNT_POINT
            *(ushort*)(p + 4) = (ushort)(size - 8);
            *(ushort*)(p + 10) = (ushort)a;             // The real name: from 0, this long.
            *(ushort*)(p + 12) = (ushort)(a + 2);       // The name to show: behind it.
            *(ushort*)(p + 14) = (ushort)b;
            MemoryMarshal.AsBytes(real.AsSpan()).CopyTo(data.AsSpan(16));
            MemoryMarshal.AsBytes(folder.AsSpan()).CopyTo(data.AsSpan(16 + a + 2));
            using var h = CreateFileW(link, 0x40000000, 7, 0, 3, 0x02200000, 0);   // Open the folder itself, not what it points to.
            if (h.IsInvalid || !DeviceIoControl(h, 0x000900A4, p, size, null, 0, null, 0)) throw new Win32Exception();
        }
    }

    public static bool HardLink(string link, string file) => CreateHardLinkW(link, file, 0);
}
