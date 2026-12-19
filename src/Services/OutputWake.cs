using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Isola.App;

namespace Isola.Services;

/// <summary>
/// Keeps the default output open with silence for a few seconds, so headphones and speakers that doze between sounds
/// are awake by the time one plays. An idle output takes a moment to start, and everything waiting on it is heard as
/// the island being late. Only ever for a few seconds at a time: an output kept open for good would hold AirPods on
/// this PC and run their battery down.
/// <para>On a thread of its own, as opening an output can take a tenth of a second. Failing is harmless: the sound
/// then starts with the silence it always had.</para>
/// </summary>
public static unsafe class OutputWake
{
    [StructLayout(LayoutKind.Sequential)] struct WaveFormat { public ushort Tag, Channels; public uint Rate, BytesPerSec; public ushort BlockAlign, Bits, Extra; }
    static readonly StrategyBasedComWrappers cw = new();
    static readonly object gate = new();
    static long until;
    static bool running;

    /// <summary>Open from now for <paramref name="seconds"/> (longer if it already was).</summary>
    public static void Hold(double seconds)
    {
        lock (gate)
        {
            until = Math.Max(until, Environment.TickCount64 + (long)(Math.Clamp(seconds, 0.5, 15) * 1000));
            if (running) return;
            running = true;
        }
        new Thread(Run) { IsBackground = true, Name = "output wake" }.Start();
    }

    static T Wrap<T>(nint p) { var o = (T)cw.GetOrCreateObjectForComInstance(p, CreateObjectFlags.None); Marshal.Release(p); return o; }

    static void Run()
    {
        try
        {
            if (AudioService.NewEnumerator(cw) is not { } en || en.GetDefaultAudioEndpoint(0, 1, out var dev) < 0) return;
            if (dev.Activate(typeof(IAudioClient).GUID, 23, 0, out nint pc) < 0) return;
            var client = Wrap<IAudioClient>(pc);
            var fmt = new WaveFormat { Tag = 1, Channels = 2, Rate = Sounds.Rate, Bits = 16, BlockAlign = 4, BytesPerSec = Sounds.Rate * 4 };
            if (client.Initialize(0, 0x80000000 | 0x08000000 /* any format, converted */, 2_000_000, 0, (nint)(&fmt), 0) < 0) return;
            if (client.GetBufferSize(out uint size) < 0 || client.GetService(typeof(IAudioRenderClient).GUID, out nint pr) < 0) return;
            var render = Wrap<IAudioRenderClient>(pr);
            bool Fill()
            {
                if (client.GetCurrentPadding(out uint pad) < 0) return false;   // the output went away
                uint n = size - pad;
                return n == 0 || render.GetBuffer(n, out _) >= 0 && render.ReleaseBuffer(n, 2 /* silent */) >= 0;
            }
            if (!Fill() || client.Start() < 0) return;
            while (Fill())
            {
                lock (gate) if (Environment.TickCount64 >= until) { running = false; break; }
                Thread.Sleep(60);
            }
            client.Stop();
        }
        catch (Exception ex) { Log.D("sound", "the output couldn't be woken early: " + ex.Message); }
        finally { lock (gate) { if (running) { running = false; until = 0; } } }
    }
}

[GeneratedComInterface, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2")]
public partial interface IAudioRenderClient
{
    [PreserveSig] int GetBuffer(uint n, out nint data);
    [PreserveSig] int ReleaseBuffer(uint n, uint flags);
}
