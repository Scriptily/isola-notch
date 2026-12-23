using System.Diagnostics;
using System.Runtime.InteropServices;
using Isola.App;
using Isola.Native;

namespace Isola.Services;

/// <summary>
/// A game's frames a second with nothing to allow or set up: the graphics kernel keeps, for every program, how many
/// frames it handed to the desktop or flipped onto the screen, and lets any program of the same account read it (as
/// Task Manager's GPU columns do). Read twice, the difference is the frames in between. Checked against the exact count of a test program:
/// the same in Direct3D 9, 11 and 12, OpenGL and Vulkan, on AMD and NVIDIA, with hardware GPU scheduling on and off.
///
/// What Windows keeps to itself (a game running as administrator, or guarded by some anti-cheats) can't be read this
/// way; that's what <see cref="FrameCounter"/>'s permission is left for.
/// </summary>
public sealed unsafe partial class FrameStats
{
    /// <summary>A program's counters now, always in the same order; null when Windows refuses. The tests have their own.</summary>
    internal Func<uint, uint[]> Read;
    internal Func<double> Now = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    sealed class Seen { public readonly List<(double at, uint[] counts)> Samples = new(); public nint Handle; public bool Refused; public double Asked; }
    readonly Dictionary<uint, Seen> seen = new();

    public FrameStats() { Read = Counters; }

    /// <summary>
    /// The program's frames a second over about the last second (its busiest counter: a frame can show in more than one).
    /// NaN until there's a stretch to measure, before it has drawn at all, and when it can't be read.
    /// </summary>
    public double Rate(uint pid)
    {
        lock (seen)
        {
            double now = Now();
            foreach (var old in seen.Where(s => now - s.Value.Asked > 10).Select(s => s.Key).ToList()) Forget(old);
            if (!seen.TryGetValue(pid, out var p)) seen[pid] = p = new();
            p.Asked = now;
            var list = p.Samples;
            if (list.Count == 0 || now - list[^1].at >= 0.1)
            {
                var counts = Read(pid);
                p.Refused = counts == null;
                if (counts == null) { list.Clear(); return double.NaN; }
                // a graphics chip came or went (or its driver restarted): the counters begin again
                if (list.Count > 0 && list[^1].counts.Length != counts.Length) list.Clear();
                list.Add((now, counts));
                while (list.Count > 2 && now - list[1].at >= 1) list.RemoveAt(0);
            }
            var (first, last) = (list[0], list[^1]);
            if (last.at - first.at < 0.4 || last.counts.All(c => c == 0)) return double.NaN;
            uint most = 0;
            for (int i = 0; i < last.counts.Length; i++) if (unchecked(last.counts[i] - first.counts[i]) is var n && n > most && n < 1u << 24) most = n;
            return most / (last.at - first.at);
        }
    }

    /// <summary>Windows keeps this program's counters from Isola.</summary>
    public bool Refused(uint pid) { lock (seen) return seen.TryGetValue(pid, out var p) && p.Refused; }

    public void Clear() { lock (seen) foreach (var pid in seen.Keys.ToList()) Forget(pid); }

    void Forget(uint pid) { if (seen.Remove(pid, out var p) && p.Handle != 0) Win32.CloseHandle(p.Handle); }

    // ---- the kernel's counters ---------------------------------------------------------------------------------

    const int Bytes = 0x328, Result = 24, Index = 0x320, ProcessNode = 6;
    /// <summary>
    /// Where a node's packets of a kind were counted, in the answer: frames flipped onto the screen, and frames handed to
    /// the desktop to put together. The first number of each pair is how many were submitted.
    /// </summary>
    const int Flips = 25 * 4, Handed = 33 * 4;

    static (uint low, int high)[] adapters; static double adaptersAt = double.NegativeInfinity;

    uint[] Counters(uint pid)
    {
        var p = seen[pid];
        if (p.Handle == 0) p.Handle = Win32.OpenProcess(0x400 /*PROCESS_QUERY_INFORMATION*/, false, pid);
        if (p.Handle == 0) return null;
        double now = Now();
        if (adapters == null || now - adaptersAt > 30) { adapters = Adapters(); adaptersAt = now; }
        var counts = new List<uint>();
        byte* q = stackalloc byte[Bytes];
        foreach (var (low, high) in adapters)
            for (uint node = 0; node < 64; node++)
            {
                new Span<byte>(q, Bytes).Clear();
                *(int*)q = ProcessNode; *(uint*)(q + 4) = low; *(int*)(q + 8) = high; *(nint*)(q + 16) = p.Handle; *(uint*)(q + Index) = node;
                if (D3DKMTQueryStatistics(q) != 0) break;   // no more nodes on this one
                counts.Add(*(uint*)(q + Result + Flips)); counts.Add(*(uint*)(q + Result + Handed));
            }
        return counts.Count == 0 ? null : counts.ToArray();
    }

    static (uint, int)[] Adapters()
    {
        const int Max = 16, One = 20;
        byte* e = stackalloc byte[4 + Max * One];
        new Span<byte>(e, 4 + Max * One).Clear();
        if (D3DKMTEnumAdapters(e) != 0) return Array.Empty<(uint, int)>();
        var list = new List<(uint, int)>();
        for (int i = 0; i < Math.Min(Max, *(int*)e); i++)
        {
            byte* a = e + 4 + i * One;
            list.Add((*(uint*)(a + 4), *(int*)(a + 8)));
            uint h = *(uint*)a; D3DKMTCloseAdapter(&h);   // it comes opened
        }
        return list.ToArray();
    }

    [LibraryImport("gdi32.dll")] private static partial int D3DKMTQueryStatistics(byte* q);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTEnumAdapters(byte* e);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTCloseAdapter(uint* h);
}
