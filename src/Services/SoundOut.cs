using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Isola.App;

namespace Isola.Services;

/// <summary>
/// Where the island's sounds come out: a stream of its own to the default output, opened when a sound is near and
/// closed a few seconds after the last one. Windows' PlaySound, used before, cut the old sound dead when a new one
/// came, lost detail at a quiet volume (16-bit samples, scaled down), and couldn't tell when a Bluetooth link had
/// really opened. It starts no later and no sooner: about 65 ms with the output awake and 160 ms with it idle, on
/// either, is the driver's own (measured).
/// <para>Never left open for good: an open stream holds AirPods on this PC, runs their battery down and keeps the
/// computer from sleeping.</para>
/// </summary>
public static unsafe partial class SoundOut
{
    /// <summary>
    /// The sounds playing now, added up. Apart from the device, so the tests listen to exactly what it's sent.
    /// </summary>
    internal sealed class Mixer
    {
        sealed class Voice
        {
            public short[] Pcm; public float Gain; public bool Loop; public int At;   // At < 0: silence still to come
            public int Hold;                                                           // frames of silence before it goes on
            public int FadeLeft = -1, FadeLength;                                      // -1: not leaving
        }

        readonly List<Voice> voices = new();
        /// <summary>A stopped sound leaves over this long, and one a newer sound replaces over the second: never a click, never a pile-up.</summary>
        internal const double StopFade = 0.015, ReplaceFade = 0.09;

        public bool Busy => voices.Count > 0 || speech.Count > 0;

        // The announcing voice, on a track of its own: a chime fades what played before it, and mustn't take the voice
        // along. In pieces, as they're made: each goes on where the last one ended
        readonly Queue<short[]> speech = new();
        int spoken, speechWait, hushLeft = -1, hushLength; float speechGain;
        /// <summary>A dismissed notification's voice leaves over this long: gone at once, without being cut off.</summary>
        internal const double HushFade = 0.25;

        public bool Speaking => speech.Count > 0;

        // What rings on (a call, a timer) steps back while the voice speaks, as media does under a chime, and comes back
        // up after. A chime doesn't: it's over by then
        float under = 1;
        internal const double DipDown = 0.18, DipUp = 0.5;

        /// <summary>More to say (mono, at the mixer's rate): after what's being said, or after <paramref name="lead"/> frames of silence.</summary>
        public void Speak(short[] pcm, float gain, int lead)
        {
            if (hushLeft >= 0) { speech.Clear(); hushLeft = -1; }   // the last one was on its way out: this one is new
            if (speech.Count == 0) { spoken = 0; speechWait = lead; }
            speechGain = gain;
            if (pcm.Length > 0) speech.Enqueue(pcm);
        }

        public void Hush() { if (speech.Count > 0 && hushLeft < 0) hushLeft = hushLength = Math.Max(1, (int)(HushFade * Sounds.Rate)); }

        void FillSpeech(Span<float> o)
        {
            for (int i = 0; i + 1 < o.Length && speech.TryPeek(out var pcm); i += 2)
            {
                if (speechWait > 0) { speechWait--; continue; }
                float g = speechGain / 32768f;
                if (hushLeft >= 0)
                {
                    if (hushLeft == 0) { speech.Clear(); hushLeft = -1; break; }
                    float k = (float)hushLeft-- / hushLength; g *= k * k * (3 - 2 * k);
                }
                float v = pcm[spoken] * g;
                o[i] += v; o[i + 1] += v;
                if (++spoken >= pcm.Length) { speech.Dequeue(); spoken = 0; }
            }
        }

        /// <summary>Plays <paramref name="pcm"/> (interleaved stereo) after <paramref name="lead"/> frames; what was playing fades under it.</summary>
        public void Play(short[] pcm, float gain, int lead, bool loop)
        {
            Fade(ReplaceFade);
            if (pcm.Length >= 2) voices.Add(new Voice { Pcm = pcm, Gain = gain, Loop = loop, At = -Math.Max(0, lead) });
        }

        public void Stop() => Fade(StopFade);

        /// <summary>What's playing waits this many frames, then goes on from where it was: a new output is still waking.</summary>
        public void Wait(int frames) { voices.RemoveAll(v => v.FadeLeft >= 0); foreach (var v in voices) v.Hold = Math.Max(v.Hold, frames); if (hushLeft < 0) speechWait = Math.Max(speechWait, frames); }

        void Fade(double seconds)
        {
            int n = Math.Max(1, (int)(seconds * Sounds.Rate));
            voices.RemoveAll(v => v.At <= 0);   // not heard yet: nothing to fade
            foreach (var v in voices)
            {
                if (v.FadeLeft >= 0 && v.FadeLeft <= n) continue;   // already leaving sooner
                // one on its way out already goes on from the level it's at
                v.Gain *= v.FadeLeft < 0 ? 1 : Curve(v);
                v.FadeLeft = v.FadeLength = n;
            }
        }

        static float Curve(Voice v) { float k = (float)v.FadeLeft / v.FadeLength; return k * k * (3 - 2 * k); }

        /// <summary>Writes the next frames, stereo floats, over whatever <paramref name="o"/> held.</summary>
        public void Fill(Span<float> o)
        {
            o.Clear();
            bool talking = speech.Count > 0 && speechWait < o.Length / 2 && hushLeft < 0;
            FillSpeech(o);
            float from = under, step = talking ? -(1 - Ducker.Depth) / (float)(DipDown * Sounds.Rate) : (1 - Ducker.Depth) / (float)(DipUp * Sounds.Rate);
            under = Math.Clamp(from + step * (o.Length / 2), Ducker.Depth, 1);
            foreach (var v in voices)
            {
                int frames = v.Pcm.Length / 2, held = Math.Min(v.Hold, o.Length / 2);
                v.Hold -= held;
                for (int i = held * 2; i + 1 < o.Length; i += 2, v.At++)
                {
                    if (v.At < 0) continue;
                    if (v.At >= frames) { if (!v.Loop) break; v.At = 0; }
                    float g = v.Gain / 32768f;
                    if (v.Loop) g *= Math.Clamp(from + step * (i / 2), Ducker.Depth, 1);
                    if (v.FadeLeft >= 0)
                    {
                        if (v.FadeLeft == 0) break;
                        g *= Curve(v); v.FadeLeft--;
                    }
                    o[i] += v.Pcm[v.At * 2] * g; o[i + 1] += v.Pcm[v.At * 2 + 1] * g;
                }
            }
            voices.RemoveAll(v => v.FadeLeft == 0 || !v.Loop && v.At >= v.Pcm.Length / 2);
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct WaveFormat { public ushort Tag, Channels; public uint Rate, BytesPerSec; public ushort BlockAlign, Bits, Extra; }
    [LibraryImport("avrt.dll", EntryPoint = "AvSetMmThreadCharacteristicsW", StringMarshalling = StringMarshalling.Utf16)] private static partial nint AvSetMmThreadCharacteristics(string task, ref uint index);
    [LibraryImport("avrt.dll")] private static partial int AvRevertMmThreadCharacteristics(nint h);

    static readonly StrategyBasedComWrappers cw = new();
    static readonly object gate = new();
    static readonly AutoResetEvent wake = new(false);
    static readonly Mixer mixer = new();
    static long openUntil, sent;   // sent: frames this stream has been given, silence included
    static int movedWake;
    static bool running, reroute;
    static Action refused;

    /// <summary>Open from now for <paramref name="seconds"/> (longer if it already was), silent until something plays.</summary>
    public static void Hold(double seconds)
    {
        lock (gate) Open(seconds);
    }

    // holding the gate
    static void Open(double seconds)
    {
        openUntil = Math.Max(openUntil, Environment.TickCount64 + (long)(Math.Clamp(seconds, 0.5, 15) * 1000));
        if (running) return;
        running = true;
        new Thread(Run) { IsBackground = true, Name = "island sound", Priority = ThreadPriority.AboveNormal }.Start();
    }

    /// <summary>
    /// Plays samples (48 kHz stereo, 16-bit) at <paramref name="gain"/>, once the output has had <paramref name="waking"/>
    /// frames of silence to wake up on. Counted by what the output was really sent, not from when it was asked for: a
    /// Bluetooth link can take a while to open, and the start of the sound was then lost all the same. Returns at once. <paramref name="otherwise"/> runs if the output can't be opened, to play it another way.
    /// </summary>
    public static void Play(short[] pcm, float gain, int waking, bool loop, Action otherwise)
    {
        lock (gate)
        {
            mixer.Play(pcm, gain, (int)Math.Max(0, waking - sent), loop);
            refused = otherwise;
            Open(Sounds.StaysAwake);
        }
        wake.Set();
    }

    /// <summary>
    /// The announcing voice (48 kHz, mono): goes on after what it's already saying, or once the output has had <paramref name="waking"/> frames
    /// to wake. Without an output it's simply not heard: the notification is on screen.
    /// </summary>
    public static void Speak(short[] pcm, float gain, int waking)
    {
        lock (gate) { mixer.Speak(pcm, gain, (int)Math.Max(0, waking - sent)); Open(Sounds.StaysAwake); }
        wake.Set();
    }

    /// <summary>The voice fades out and what it still had to say is dropped.</summary>
    public static void Hush() { lock (gate) mixer.Hush(); wake.Set(); }

    public static void Stop()
    {
        lock (gate) { mixer.Stop(); refused = null; }
        wake.Set();
    }

    /// <summary>The default output changed: what's playing (a ringtone) goes on there, once the new one has had <paramref name="waking"/> frames to wake.</summary>
    public static void Moved(int waking)
    {
        lock (gate) { if (!running) return; reroute = true; movedWake = waking; }
        wake.Set();
    }

    static T Wrap<T>(nint p) { var o = (T)cw.GetOrCreateObjectForComInstance(p, CreateObjectFlags.UniqueInstance); Marshal.Release(p); return o; }
    static void Free(object o) { try { (o as ComObject)?.FinalRelease(); } catch { } }

    static void Run()
    {
        uint task = 0;
        nint mm = 0;
        try { mm = AvSetMmThreadCharacteristics("Audio", ref task); } catch { }
        try
        {
            // a device pulled out mid-sound: the next default takes over. Twice in a row without playing: there's none
            for (int failed = 0; failed < 2;)
            {
                bool played = Stream(out bool done);
                if (done) return;
                failed = played ? 0 : failed + 1;
                Thread.Sleep(played ? 10 : 60);
            }
            Action other;
            lock (gate) { other = mixer.Busy ? refused : null; refused = null; while (mixer.Busy) { mixer.Stop(); mixer.Hush(); mixer.Fill(new float[4096]); } running = false; openUntil = sent = 0; }
            Log.D("sound", "the output couldn't be opened" + (other != null ? "; trying Windows' own player" : ""));
            other?.Invoke();
        }
        catch (Exception ex) { Log.W("sound", "the island's output stopped: " + ex.Message); lock (gate) { running = false; openUntil = sent = 0; } }
        finally { if (mm != 0) AvRevertMmThreadCharacteristics(mm); }
    }

    /// <summary>One stream, from opening to closing. True if it ever ran; <paramref name="done"/> when nothing needs it any more.</summary>
    static bool Stream(out bool done)
    {
        done = false;
        IAudioClient client = null; IAudioRenderClient render = null;
        try
        {
            lock (gate) { reroute = false; sent = 0; if (movedWake > 0) mixer.Wait(movedWake); movedWake = 0; }
            if (AudioService.NewEnumerator(cw) is not { } en || en.GetDefaultAudioEndpoint(0, 1, out var dev) < 0) return false;
            if (dev.Activate(typeof(IAudioClient).GUID, 23, 0, out nint pc) < 0) return false;
            client = Wrap<IAudioClient>(pc);
            var fmt = new WaveFormat { Tag = 3 /* float */, Channels = 2, Rate = Sounds.Rate, Bits = 32, BlockAlign = 8, BytesPerSec = Sounds.Rate * 8 };
            const uint flags = 0x80000000 | 0x08000000 /* converted to the output's own format, well */ | 0x00040000 /* called when it wants more */;
            if (client.Initialize(0, flags, 1_000_000, 0, (nint)(&fmt), 0) < 0) return false;
            if (client.SetEventHandle(wake.SafeWaitHandle.DangerousGetHandle()) < 0 || client.GetBufferSize(out uint size) < 0) return false;
            if (client.GetService(typeof(IAudioRenderClient).GUID, out nint pr) < 0) return false;
            render = Wrap<IAudioRenderClient>(pr);
            // silent, it stays a moment ahead, so a sound that comes waits behind as little as possible;
            // playing, further ahead, so a busy computer doesn't make it stutter
            return Pour(client, render, size, out done);
        }
        finally { Free(render); Free(client); }
    }

    /// <summary>
    /// Keeps the open stream filled until nothing needs it or the output changes. The output is never asked anything with
    /// the gate held: headphones that are just waking can take seconds over an answer, and the island, which only wanted to
    /// add a sound, stood still for as long.
    /// </summary>
    static bool Pour(IAudioClient client, IAudioRenderClient render, uint size, out bool done)
    {
        done = false;
        uint idle = Math.Min(size, Sounds.Rate / 100), busy = Math.Min(size, Sounds.Rate * 7 / 100);
        bool ran = false;
        while (true)
        {
            bool moved = false; uint want;
            lock (gate)
            {
                if (reroute) moved = true;
                else if (mixer.Busy) openUntil = Math.Max(openUntil, Environment.TickCount64 + (long)(Sounds.StaysAwake * 1000));
                else if (Environment.TickCount64 >= openUntil) { running = false; sent = 0; done = true; }
                want = mixer.Busy ? busy : idle;
            }
            if (moved || done) { client.Stop(); return true; }
            if (client.GetCurrentPadding(out uint pad) < 0) return ran;   // the output went away
            if (want > pad)
            {
                uint n = want - pad;
                if (render.GetBuffer(n, out nint to) < 0) return ran;
                lock (gate) { mixer.Fill(new Span<float>((void*)to, (int)n * 2)); sent += n; }
                if (render.ReleaseBuffer(n, 0) < 0) return ran;
            }
            if (!ran) { if (client.Start() < 0) return false; ran = true; }
            wake.WaitOne(200);
        }
    }

    /// <summary>For tests: a stream to an output of their own, for as long as something holds it open.</summary>
    internal static Thread Pretend(IAudioClient client, IAudioRenderClient render, double seconds)
    {
        lock (gate) { running = true; reroute = false; sent = 0; openUntil = Environment.TickCount64 + (long)(seconds * 1000); }
        var t = new Thread(() => { Pour(client, render, Sounds.Rate / 10, out _); lock (gate) { running = reroute = false; openUntil = sent = 0; } }) { IsBackground = true };
        t.Start();
        return t;
    }
}

[GeneratedComInterface, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2")]
public partial interface IAudioRenderClient
{
    [PreserveSig] int GetBuffer(uint n, out nint data);
    [PreserveSig] int ReleaseBuffer(uint n, uint flags);
}
