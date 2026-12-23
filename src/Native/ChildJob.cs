using System.Diagnostics;
using System.Runtime.InteropServices;
using Isola.App;

namespace Isola.Native;

/// <summary>
/// The programs Isola starts for a job (yt-dlp, FFmpeg, and what they start) end when Isola does, however it ends.
/// Left running after Isola was closed or crashed, one kept writing the parts of a download that the next Isola was
/// already going on with. Windows does it: they're in a job object that ends them once nobody holds it.
/// </summary>
public static unsafe partial class ChildJob
{
    static readonly nint job = Make();

    static nint Make()
    {
        try
        {
            nint h = CreateJobObjectW(0, 0);
            var info = new Limits { Flags = 0x2000 /* KILL_ON_JOB_CLOSE */ };
            if (h == 0 || !SetInformationJobObject(h, 9 /* extended limits */, &info, (uint)sizeof(Limits))) { Log.W("jobs", "no job object: error " + Marshal.GetLastPInvokeError()); return 0; }
            return h;   // never closed: Windows closes it as Isola ends
        }
        catch (Exception ex) { Log.W("jobs", ex.Message); return 0; }
    }

    public static void Add(Process p)
    {
        try { if (job != 0 && !AssignProcessToJobObject(job, p.Handle)) Log.D("jobs", "couldn't tie a program to Isola: error " + Marshal.GetLastPInvokeError()); }
        catch (Exception ex) { Log.D("jobs", ex.Message); }   // already over
    }

    /// <summary>For tests: whether a program ends with Isola.</summary>
    internal static bool Holds(Process p) => job != 0 && IsProcessInJob(p.Handle, job, out bool held) && held;

    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    [StructLayout(LayoutKind.Sequential)]
    struct Limits
    {
        public long ProcessTime, JobTime; public uint Flags; public nuint MinSet, MaxSet; public uint ActiveLimit; public nuint Affinity; public uint Priority, Scheduling;
        public fixed ulong Io[6];
        public nuint ProcessMemory, JobMemory, PeakProcess, PeakJob;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsProcessInJob(nint process, nint job, [MarshalAs(UnmanagedType.Bool)] out bool held);
    [LibraryImport("kernel32.dll", SetLastError = true)] private static partial nint CreateJobObjectW(nint security, nint name);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetInformationJobObject(nint job, int kind, void* info, uint size);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool AssignProcessToJobObject(nint job, nint process);
}
