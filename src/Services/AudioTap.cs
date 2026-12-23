using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Isola.App;

namespace Isola.Services;

/// <summary>
/// The computer's sound for a video recording, as it plays: every app's except Isola's own (its capture sounds, and
/// FFmpeg under it), written as it comes to a sound file of its own (48 kHz stereo floats), joined to the picture once
/// the recording is finished. Nothing is kept anywhere but in the recording.
/// <para>
/// The sound keeps time with the clock, not with what arrives: Windows sends nothing at all while nothing plays, so
/// the gaps are filled with silence as they happen, and a sound card running a hair fast is trimmed back. Without
/// that, a quiet stretch would pull every later sound earlier than its picture.
/// </para>
/// <para>
/// It isn't handed to FFmpeg live: FFmpeg, recording the screen and a live sound together, drops a varying part of
/// the sound's start (none to 300 ms, measured) when the picture starts after it. Its own file starts at a known
/// moment (<see cref="StartedAt"/>), and <see cref="ScreenRecorder"/> places it against the picture's first frame.
/// </para>
/// </summary>
public sealed unsafe partial class AudioTap : IDisposable
{
    public const int Rate = 48000, Channels = 2;
    const int Frame = Channels * sizeof(float);

    /// <summary>The sound file's path, or null when it's written somewhere else (a test listening).</summary>
    public readonly string Path;
    /// <summary>When the sound's first sample was taken, in seconds since 1970 (the clock FFmpeg's own times use).</summary>
    public double StartedAt { get; private set; }
    readonly Stream sink;
    readonly bool wav;
    readonly IAudioClient client;
    readonly IAudioCaptureClient capture;
    readonly Thread thread;
    readonly Stopwatch clock = new();
    volatile bool stop;
    int disposed;

    /// <summary>Frames written, and how many of those were silence filled in (for the log and tests).</summary>
    public long Written, Filled, Dropped;
    /// <summary>Whether anything has been written yet.</summary>
    public bool Reading { get; private set; }

    /// <summary>The sound's encoding in the recording: AAC, a little more for the better qualities.</summary>
    public static string EncoderArgs(ScreenRecorder.Quality q) =>
        $"-c:a aac -b:a {q switch { ScreenRecorder.Quality.Smaller => 128, ScreenRecorder.Quality.Best => 192, _ => 160 }}k";

    AudioTap(IAudioClient c, IAudioCaptureClient cap, Stream sink, string path)
    {
        client = c; capture = cap; this.sink = sink; Path = path; wav = path != null;
        if (wav) WriteHeader(0);
        clock.Start();
        StartedAt = (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
        thread = new Thread(Run) { IsBackground = true, Name = "recording sound", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    /// <summary>A WAV header for 32-bit float stereo; the sizes are filled in when the file is finished.</summary>
    void WriteHeader(long frames)
    {
        long data = frames * Frame;
        var h = new byte[44];
        void U32(int at, uint v) => BitConverter.TryWriteBytes(h.AsSpan(at), v);
        void U16(int at, ushort v) => BitConverter.TryWriteBytes(h.AsSpan(at), v);
        "RIFF"u8.CopyTo(h); U32(4, (uint)Math.Min(uint.MaxValue, 36 + data)); "WAVE"u8.CopyTo(h.AsSpan(8));
        "fmt "u8.CopyTo(h.AsSpan(12)); U32(16, 16); U16(20, 3 /* float */); U16(22, Channels); U32(24, Rate);
        U32(28, Rate * Frame); U16(32, Frame); U16(34, 32);
        "data"u8.CopyTo(h.AsSpan(36)); U32(40, (uint)Math.Min(uint.MaxValue, data));
        sink.Write(h);
    }

    /// <summary>Fills in the sizes of a file that was never finished (its header still says it's empty).</summary>
    internal static void Mend(string wav)
    {
        try
        {
            using var f = new FileStream(wav, FileMode.Open, FileAccess.Write, FileShare.Read);
            if (f.Length < 44) return;
            uint data = (uint)Math.Min(uint.MaxValue - 36, (f.Length - 44) / Frame * Frame);
            f.Position = 4; f.Write(BitConverter.GetBytes(data + 36));
            f.Position = 40; f.Write(BitConverter.GetBytes(data));
        }
        catch (Exception ex) { Log.D("record", "the sound file couldn't be mended: " + ex.Message); }
    }

    [StructLayout(LayoutKind.Sequential)] struct LoopbackParams { public uint ActivationType, TargetProcessId, ProcessLoopbackMode; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] struct BlobVariant { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public uint cbSize; [FieldOffset(16)] public nint pBlobData; }
    [StructLayout(LayoutKind.Sequential)] struct WaveFormat { public ushort Tag, Channels; public uint Rate, BytesPerSec; public ushort BlockAlign, Bits, Extra; }

    [LibraryImport("Mmdevapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int ActivateAudioInterfaceAsync(string path, in Guid iid, BlobVariant* parms, nint handler, out nint op);

    static readonly StrategyBasedComWrappers cw = new();

    /// <summary>
    /// Starts taking the computer's sound into the WAV file <paramref name="file"/>, leaving out
    /// <paramref name="leaveOut"/> and every process it started (Isola, normally). Null where Windows can't (before
    /// Windows 10 2004, no sound device): the recording then has no sound, rather than none at all.
    /// </summary>
    public static AudioTap Start(uint leaveOut, string file)
    {
        FileStream fs;
        try { fs = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite, 1 << 16); }   // shared: it goes to the disk itself as it grows (ScreenRecorder.KeepSafe)
        catch (Exception ex) { Log.W("record", $"the sound file couldn't be made ({ex.Message}); recording without sound"); return null; }
        var tap = Start(leaveOut, fs, file);
        if (tap == null) { fs.Dispose(); try { File.Delete(file); } catch { } }
        return tap;
    }

    /// <summary>The same, written as raw floats to <paramref name="sink"/> (a test listening along).</summary>
    public static AudioTap Start(uint leaveOut, Stream sink) => Start(leaveOut, sink, null);

    static AudioTap Start(uint leaveOut, Stream sink, string path)
    {
        nint pHandler = 0, op = 0;
        try
        {
            var lp = new LoopbackParams { ActivationType = 1 /* process loopback */, TargetProcessId = leaveOut, ProcessLoopbackMode = 1 /* all but its tree */ };
            var blob = new BlobVariant { vt = 65 /* VT_BLOB */, cbSize = (uint)sizeof(LoopbackParams), pBlobData = (nint)(&lp) };
            var handler = new ActivationHandler();
            nint unk = cw.GetOrCreateComInterfaceForObject(handler, CreateComInterfaceFlags.None);
            var hiid = typeof(IActivateAudioInterfaceCompletionHandler).GUID;
            int qhr = Marshal.QueryInterface(unk, in hiid, out pHandler);
            Marshal.Release(unk);
            if (qhr < 0) return null;
            int hr = ActivateAudioInterfaceAsync("VAD\\Process_Loopback", typeof(IAudioClient).GUID, &blob, pHandler, out op);
            if (hr < 0 || !handler.Done.Wait(3000) || handler.Hr < 0 || handler.Iface == 0)
            { Log.W("record", $"the computer's sound can't be recorded here (0x{(hr < 0 ? hr : handler.Hr):X8}); recording without it"); return null; }
            var client = (IAudioClient)cw.GetOrCreateObjectForComInstance(handler.Iface, CreateObjectFlags.None);
            Marshal.Release(handler.Iface);
            var fmt = new WaveFormat { Tag = 3 /* float */, Channels = Channels, Rate = Rate, Bits = 32, BlockAlign = Frame, BytesPerSec = Rate * Frame };
            hr = client.Initialize(0, 0x00020000 /* loopback */ | 0x80000000 /* convert */ | 0x08000000 /* good resampling */, 2_000_000, 0, (nint)(&fmt), 0);
            if (hr < 0) { Log.W("record", $"the computer's sound didn't start (0x{hr:X8}); recording without it"); return null; }
            if (client.GetService(typeof(IAudioCaptureClient).GUID, out nint pc) < 0) return null;
            var cap = (IAudioCaptureClient)cw.GetOrCreateObjectForComInstance(pc, CreateObjectFlags.None);
            Marshal.Release(pc);
            if (client.Start() < 0) return null;
            return new AudioTap(client, cap, sink, path);
        }
        catch (Exception ex) { Log.W("record", $"the computer's sound couldn't be recorded: {ex.Message}"); return null; }
        finally { if (pHandler != 0) Marshal.Release(pHandler); if (op != 0) Marshal.Release(op); }
    }

    // what's been taken from Windows and not yet handed over
    float[] backlog = new float[Rate * Channels];
    int backlogFrames;

    void Add(float* src, int frames)
    {
        Grow(frames);
        if (src == null) Array.Clear(backlog, backlogFrames * Channels, frames * Channels);
        else new ReadOnlySpan<float>(src, frames * Channels).CopyTo(backlog.AsSpan(backlogFrames * Channels));
        backlogFrames += frames;
    }

    void Grow(int more)
    {
        if ((backlogFrames + more) * Channels <= backlog.Length) return;
        Array.Resize(ref backlog, Math.Max(backlog.Length * 2, (backlogFrames + more) * Channels));
    }

    /// <summary>Drops the oldest frames, keeping the newest <paramref name="keep"/>.</summary>
    void KeepNewest(int keep)
    {
        if (backlogFrames <= keep) return;
        int drop = backlogFrames - keep;
        Array.Copy(backlog, drop * Channels, backlog, 0, keep * Channels);
        backlogFrames = keep;
        Dropped += drop;
    }

    void Drain()
    {
        while (capture.GetNextPacketSize(out uint n) >= 0 && n > 0)
        {
            if (capture.GetBuffer(out nint data, out uint frames, out uint flags, out _, out _) < 0) return;
            Add((flags & 2) != 0 ? null : (float*)data, (int)frames);   // flagged silent: zeros
            capture.ReleaseBuffer(frames);
        }
    }

    void Run()
    {
        const int Tenth = Rate / 100;
        var bytes = new byte[Rate * Frame];
        try
        {
            while (!stop)
            {
                Drain();
                long expected = (long)(clock.Elapsed.TotalSeconds * Rate);
                long ahead = Written + backlogFrames - expected;
                // nothing playing: Windows sends nothing, so the quiet is added as it passes (after 50 ms, in case
                // a packet is only late)
                if (ahead < -Rate / 20) { int fill = (int)(-ahead - Tenth); Add(null, fill); Filled += fill; }
                // the sound card's clock a little faster than this one: the oldest trimmed, a sliver at a time
                else if (ahead > Rate / 10) KeepNewest(Math.Max(0, backlogFrames - (int)(ahead - Tenth)));
                if (backlogFrames > 0)
                {
                    int n = backlogFrames;
                    if (bytes.Length < n * Frame) bytes = new byte[n * Frame];
                    MemoryMarshal.AsBytes(backlog.AsSpan(0, n * Channels)).CopyTo(bytes);
                    backlogFrames = 0;
                    sink.Write(bytes, 0, n * Frame);
                    Written += n;
                    Reading = true;
                }
                Thread.Sleep(10);
            }
        }
        catch (IOException ex) { Log.W("record", $"writing the sound stopped: {ex.Message}"); }
        catch (ObjectDisposedException) { }
        catch (Exception ex) { Log.W("record", $"recording sound stopped: {ex.Message}"); }
    }

    /// <summary>Stops taking the sound and finishes the file (its sizes filled in). Safe to call more than once.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop = true;
        try { thread.Join(1000); } catch { }
        try { client.Stop(); } catch { }
        try
        {
            if (wav) { sink.Flush(); sink.Position = 0; WriteHeader(Written); }
            sink.Dispose();
        }
        catch (Exception ex) { Log.W("record", $"finishing the sound file failed: {ex.Message}"); }
        if (Written > 0) Log.D("record", $"recording sound: {Written / (double)Rate:0.0} s, {Filled / (double)Rate:0.0} s of it quiet, {Dropped / (double)Rate:0.00} s left out");
    }
}
