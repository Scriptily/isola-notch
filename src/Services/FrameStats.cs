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
    /// The program's frames a second over about the last second (its busiest pair of counters: a frame can show in more than one).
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
            for (int i = 0; i + 1 < last.counts.Length; i += 2)
            {
                uint flips = Gone(first, last, i), handed = Gone(first, last, i + 1);
                // going in or out of fullscreen, the frames move from one counter to the other: the two together. The
                // busiest alone read 70 for the second it took Minecraft, at a steady 120. A game whose every frame is in
                // both isn't counted twice
                int both = 0, moved = 0;
                for (int s = 1; s < list.Count; s++)
                {
                    bool f = Gone(list[s - 1], list[s], i) > 0, h = Gone(list[s - 1], list[s], i + 1) > 0;
                    if (f && h) both++; if (f || h) moved++;
                }
                most = Math.Max(most, both <= 1 && moved >= 3 ? flips + handed : Math.Max(flips, handed));
            }
            return most / (last.at - first.at);
        }
    }

    static uint Gone((double at, uint[] counts) from, (double at, uint[] counts) to, int i) =>
        unchecked(to.counts[i] - from.counts[i]) is var n && n < 1u << 24 ? n : 0;

    /// <summary>Its frames go straight to the screen, past the desktop: none handed to it in the last quarter second or more.</summary>
    public bool Direct(uint pid)
    {
        lock (seen)
        {
            if (!seen.TryGetValue(pid, out var p) || p.Samples.Count < 2) return false;
            var last = p.Samples[^1]; int k = p.Samples.Count - 2;
            while (k > 0 && last.at - p.Samples[k].at < 0.25) k--;
            var first = p.Samples[k]; uint flips = 0, handed = 0;
            if (last.at - first.at < 0.25) return false;
            for (int i = 0; i + 1 < last.counts.Length; i += 2) { flips += Gone(first, last, i); handed += Gone(first, last, i + 1); }
            return flips >= 3 && handed == 0;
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
