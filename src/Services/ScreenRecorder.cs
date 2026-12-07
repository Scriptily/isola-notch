using System.Diagnostics;
using Isola.App;
using Isola.Native;

namespace Isola.Services;

/// <summary>
/// Records part of one screen to an MP4 or a GIF, with Isola's own copy of FFmpeg (never one found elsewhere on the
/// PC: it's started by its full path, so Windows doesn't look anywhere else for it).
/// <para>
/// Built to work on any PC, whatever its graphics: the screen is read with Windows Graphics Capture (what OBS and
/// the Xbox Game Bar use: it costs a game almost nothing and reaches every screen, whichever graphics chip drives
/// it), falling back to GDI where that isn't there. It's encoded on the graphics chip when it has an encoder
/// (NVIDIA, AMD, Intel, or Windows' own Media Foundation, which is how Snapdragon's is reached), each tried for real
/// on a test frame first, and in software (x264) when none works. If the chosen way fails as recording starts (an old
/// driver; a screen wider than the hardware encoder takes), the next one is tried a moment later.
/// </para>
/// <para>
/// It records into a Matroska file, which stays playable even if FFmpeg is stopped hard, then turns that into the
/// MP4 (copied as it is, no re-encoding) or the GIF (with a palette made from the recording, so the colors hold).
/// Isola's own windows (the island, its frame and controls) are left out of the picture by Windows itself.
/// </para>
/// </summary>
public sealed class ScreenRecorder
{
    public enum Format { Video, Gif }
    public enum Source { WindowsCapture, Gdi }

    /// <summary>One way to record: where the picture comes from and what encodes it.</summary>
    public sealed record Plan(Source Source, string Encoder);

    /// <summary>The software encoder: always there, the last resort.</summary>
    public const string Software = "libx264";

    /// <summary>The graphics chips' encoders, in the order they're tried, then Windows' own (Snapdragon, others).</summary>
    public static readonly string[] HardwareEncoders = { "h264_nvenc", "h264_amf", "h264_qsv", "h264_mf" };

    public const int Fps = 30, GifFps = 15, GifWidest = 960;
    /// <summary>A recording stops on its own after this long, so a forgotten one can't fill the disk.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(60);
    /// <summary>How long FFmpeg must keep running for a way of recording to count as working.</summary>
    public const double StartupGrace = 2.5;

    /// <summary>Isola's FFmpeg, by full path.</summary>
    readonly Func<string> ffmpeg;
    public ScreenRecorder(Func<string> ffmpegPath) { ffmpeg = ffmpegPath; }

    Process proc;
    string temp;
    List<Plan> plans = new();
    int planAt;
    bool cancelled, stopping;
    nint monitor;
    RECT monitorRect;
    bool pointer;
    string folder;

    public Format Kind { get; private set; }
    public RECT Area { get; private set; }
    public string Output { get; private set; }
    public DateTime Started { get; private set; }
    public Plan Using => proc != null && planAt < plans.Count ? plans[planAt] : null;
    public bool Recording => proc != null;
    public TimeSpan Elapsed => Recording ? DateTime.Now - Started : TimeSpan.Zero;

    /// <summary>Once the file is finished: its path, or null and why (null and null when cancelled).</summary>
    public event Action<string, string> Finished;
    /// <summary>When recording really began (after any fallback), for the controls' timer.</summary>
    public event Action Began;

    // ---- the pieces, each testable on its own ---------------------------------------------------------------

    /// <summary>
    /// The area an encoder can take: H.264 in 4:2:0 needs even sizes, so an odd edge loses its last pixel; nothing
    /// smaller than 16 x 16; and never past the screen.
    /// </summary>
    public static RECT Even(RECT r, RECT screen)
    {
        int l = Math.Clamp(r.Left, screen.Left, screen.Right - 16), t = Math.Clamp(r.Top, screen.Top, screen.Bottom - 16);
        int w = Math.Clamp(r.Right, l + 16, screen.Right) - l, h = Math.Clamp(r.Bottom, t + 16, screen.Bottom) - t;
        return new RECT(l, t, l + (w & ~1), t + (h & ~1));
    }

    /// <summary>The encoder's settings: about the same quality from each, in the pixel layout each takes.</summary>
    public static string EncoderArgs(string encoder, int w, int h)
    {
        // a bit rate for the encoders that want one: about a tenth of a bit per pixel per frame, within reason
        long rate = Math.Clamp((long)w * h * Fps / 10, 2_000_000, 60_000_000);
        return encoder switch
        {
            "h264_nvenc" => "-c:v h264_nvenc -preset p4 -rc vbr -cq 23 -b:v 0 -pix_fmt nv12",
            "h264_amf" => "-c:v h264_amf -quality balanced -rc cqp -qp_i 22 -qp_p 24 -pix_fmt nv12",
            "h264_qsv" => "-c:v h264_qsv -preset veryfast -global_quality 23 -pix_fmt nv12",
            "h264_mf" => $"-c:v h264_mf -hw_encoding 1 -b:v {rate} -pix_fmt nv12",
            _ => "-c:v libx264 -preset veryfast -crf 23 -pix_fmt yuv420p",
        };
    }

    /// <summary>
    /// FFmpeg's arguments to record <paramref name="area"/> (desktop pixels) of the screen <paramref name="mon"/>
    /// (its handle and bounds) into <paramref name="file"/>.
    /// </summary>
    public static string RecordArgs(Plan p, nint mon, RECT monRect, RECT area, bool pointer, string file)
    {
        string input = p.Source == Source.WindowsCapture
            // the screen by its handle, cropped to the area (counted from the screen's own edges), frames made steady
            // (Windows sends one only when something changes), then off the graphics chip for the encoder
            ? $"-filter_complex \"gfxcapture=hmonitor={(ulong)mon}:capture_cursor={(pointer ? 1 : 0)}:display_border=0:max_framerate={Fps}" +
              $":crop_left={area.Left - monRect.Left}:crop_top={area.Top - monRect.Top}:crop_right={monRect.Right - area.Right}:crop_bottom={monRect.Bottom - area.Bottom}" +
              $",hwdownload,format=bgra,fps={Fps}\""
            : $"-f gdigrab -framerate {Fps} -draw_mouse {(pointer ? 1 : 0)} -offset_x {area.Left} -offset_y {area.Top} -video_size {area.Width}x{area.Height} -i desktop";
        return $"-hide_banner -loglevel error -y {input} -t {(int)Longest.TotalSeconds} {EncoderArgs(p.Encoder, area.Width, area.Height)} \"{file}\"";
    }

    /// <summary>The recording copied into an MP4 as it is (no re-encoding), made to start playing before it's all loaded.</summary>
    public static string RemuxArgs(string src, string mp4) => $"-hide_banner -loglevel error -y -i \"{src}\" -c copy -movflags +faststart \"{mp4}\"";

    /// <summary>FFmpeg's arguments to turn a recording into a GIF: fewer frames, at most 960 wide, its own palette.</summary>
    public static string GifArgs(string video, string gif) =>
        $"-hide_banner -loglevel error -y -i \"{video}\" -vf \"fps={GifFps},scale='min({GifWidest},iw)':-2:flags=lanczos," +
        "split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle\" " +
        $"\"{gif}\"";

    /// <summary>A still from the recording for the notice.</summary>
    public static string StillArgs(string video, string png) =>
        $"-hide_banner -loglevel error -y -i \"{video}\" -frames:v 1 -vf \"scale='min(480,iw)':-2\" \"{png}\"";

    /// <summary>Where the next recording goes, named by the time.</summary>
    public static string NameFor(string folder, Format f, DateTime when)
    {
        string stem = Path.Combine(folder, $"Recording {when:yyyy-MM-dd HH-mm-ss}"), ext = f == Format.Gif ? ".gif" : ".mp4";
        string p = stem + ext;
        for (int n = 2; File.Exists(p); n++) p = $"{stem} ({n}){ext}";
        return p;
    }

    /// <summary>The ways to record, best first: each encoder that works with Windows Graphics Capture, then with GDI.</summary>
    public static List<Plan> PlansFor(IReadOnlyList<string> workingEncoders, bool windowsCapture)
    {
        var enc = workingEncoders.Concat(new[] { Software }).Distinct().ToList();
        var list = new List<Plan>();
        if (windowsCapture) list.AddRange(enc.Select(e => new Plan(Source.WindowsCapture, e)));
        list.AddRange(enc.Select(e => new Plan(Source.Gdi, e)));
        // GDI with software encoding works anywhere: always last
        return list;
    }

    // ---- which hardware encoders work, tried once per run ---------------------------------------------------

    static List<string> working;
    static Task<List<string>> probing;
    static readonly object probeLock = new();

    /// <summary>Tries each hardware encoder on a few small frames (in the background); the ones that worked.</summary>
    public static Task<List<string>> ProbeAsync(string ffmpeg)
    {
        lock (probeLock)
        {
            if (working != null) return Task.FromResult(working);
            return probing ??= Task.Run(() =>
            {
                var ok = new List<string>();
                foreach (var e in HardwareEncoders)
                {
                    var sw = Stopwatch.StartNew();
                    bool works = Run(ffmpeg, $"-hide_banner -loglevel error -f lavfi -i color=c=black:s=320x240:r={Fps} -frames:v 5 {EncoderArgs(e, 320, 240)} -f null -", 8000) == 0;
                    Log.I("record", $"{e}: {(works ? "works" : "not here")} ({sw.ElapsedMilliseconds} ms)");
                    if (works) ok.Add(e);
                }
                lock (probeLock) { working = ok; probing = null; }
                return ok;
            });
        }
    }

    /// <summary>For tests: only these ways of recording, in this order.</summary>
    internal List<Plan> Only;

    /// <summary>For tests: as if these encoders had been tried and worked.</summary>
    internal static void AssumeEncoders(List<string> enc) { lock (probeLock) { working = enc; probing = null; } }

    static int Run(string exe, string args, int ms, string stdinOrNull = null)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true });
            if (p == null) return -1;
            p.ErrorDataReceived += (_, _) => { }; p.OutputDataReceived += (_, _) => { };
            p.BeginErrorReadLine(); p.BeginOutputReadLine();
            if (!p.WaitForExit(ms)) { try { p.Kill(); } catch { } return -2; }
            return p.ExitCode;
        }
        catch { return -1; }
    }

    // ---- recording --------------------------------------------------------------------------------------------

    /// <summary>
    /// Starts recording <paramref name="area"/> of the screen <paramref name="mon"/>. Returns false if FFmpeg can't
    /// be started at all; if it starts but fails, <see cref="Finished"/> says so.
    /// </summary>
    public async Task<bool> StartAsync(nint mon, RECT monRect, RECT area, Format f, bool withPointer, string toFolder)
    {
        if (proc != null || starting) return false;
        string exe = ffmpeg();
        if (exe == null || !File.Exists(exe)) { Log.W("record", "Isola's FFmpeg isn't there"); return false; }
        starting = true;
        try
        {
            var enc = await ProbeAsync(exe);
            monitor = mon; monitorRect = monRect; pointer = withPointer; folder = toFolder;
            Area = Even(area, monRect);
            Kind = f;
            Directory.CreateDirectory(folder);
            plans = Only ?? PlansFor(enc, Environment.OSVersion.Version.Build >= 19041 && mon != 0);
            planAt = 0;
            cancelled = stopping = false;
            Output = NameFor(folder, f, DateTime.Now);
            temp = Path.Combine(Path.GetTempPath(), $"isola-recording-{Guid.NewGuid():N}.mkv");
            return Launch();
        }
        finally { starting = false; }
    }
    bool starting;
    public bool Starting => starting;

    bool Launch()
    {
        while (planAt < plans.Count)
        {
            var plan = plans[planAt];
            try
            {
                var psi = new ProcessStartInfo(ffmpeg(), RecordArgs(plan, monitor, monitorRect, Area, pointer, temp))
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true,
                };
                var p = Process.Start(psi);
                if (p == null) { planAt++; continue; }
                proc = p;
                Started = DateTime.Now;
                var err = new System.Text.StringBuilder();
                p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (err) if (err.Length < 4000) err.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                // the handler before the event is switched on: an FFmpeg that fails at once (an encoder the driver
                // refuses) can be gone in a fifth of a second, and its exit was raised to nobody, so the recording
                // looked as if it were going while nothing was
                int ended = 0;
                void Gone() { if (Interlocked.Exchange(ref ended, 1) == 0) Ui.Post(() => Ended(p, err.ToString())); }
                p.Exited += (_, _) => Gone();
                p.EnableRaisingEvents = true;
                if (p.HasExited) Gone();
                Log.I("record", $"{Kind} of {Area.Width}x{Area.Height} at ({Area.Left},{Area.Top}): {plan.Source}, {plan.Encoder}");
                Began?.Invoke();
                return true;
            }
            catch (Exception ex) { Log.W("record", $"{plan.Source}/{plan.Encoder} couldn't start: {ex.Message}"); planAt++; }
        }
        Log.W("record", "no way of recording worked");
        return false;
    }

    /// <summary>Asks FFmpeg to finish the file (the same as pressing q in its window); it ends a moment later.</summary>
    public void Stop(bool cancel = false)
    {
        if (proc == null || stopping) return;
        stopping = true;
        cancelled = cancel;
        var p = proc;
        try { p.StandardInput.Write('q'); p.StandardInput.Flush(); }
        catch (Exception ex) { Log.W("record", "couldn't ask FFmpeg to stop: " + ex.Message); }
        // one that doesn't finish within a few seconds is stopped outright (the Matroska file is still playable)
        Ui.After(6, () => { try { if (!p.HasExited) { Log.W("record", "FFmpeg didn't finish: stopped"); p.Kill(); } } catch { } });
    }

    /// <summary>
    /// Isola is quitting mid-recording: FFmpeg is asked to finish and waited for briefly (stopped outright if it
    /// doesn't), and what was recorded is kept, as the Matroska file it was written as, in the recording's folder.
    /// FFmpeg is never left running on its own.
    /// </summary>
    public void StopForExit()
    {
        var p = proc;
        if (p == null) return;
        proc = null;
        try { p.StandardInput.Write('q'); p.StandardInput.Flush(); } catch { }
        try { if (!p.WaitForExit(4000)) p.Kill(); p.WaitForExit(1000); } catch { }
        try
        {
            if (File.Exists(temp) && new FileInfo(temp).Length >= 1024)
            {
                string keep = Path.ChangeExtension(Output, ".mkv");
                File.Move(temp, keep);
                Log.I("record", $"Isola quit mid-recording: kept {Path.GetFileName(keep)}");
            }
            else File.Delete(temp);
        }
        catch (Exception ex) { Log.W("record", "keeping the recording on quit failed: " + ex.Message); }
    }

    void Ended(Process p, string err)
    {
        if (p != proc) return;
        int code = -1;
        try { code = p.ExitCode; } catch { }
        double ran = (DateTime.Now - Started).TotalSeconds;
        p.Dispose();
        proc = null;
        // it failed as it started, and nobody stopped it: the next way of recording
        if (!stopping && code != 0 && ran < StartupGrace + 2 && planAt + 1 < plans.Count)
        {
            Log.W("record", $"{plans[planAt].Source}/{plans[planAt].Encoder} failed ({code}): {err.Trim().Split('\n').FirstOrDefault()}; trying the next way");
            try { File.Delete(temp); } catch { }
            planAt++;
            if (Launch()) return;
        }
        bool cancel = cancelled;
        stopping = cancelled = false;
        string src = temp, output = Output, exe = ffmpeg();
        bool gif = Kind == Format.Gif;
        if (cancel)
        {
            try { File.Delete(src); } catch { }
            Log.I("record", "cancelled");
            Finished?.Invoke(null, null);
            return;
        }
        if (!File.Exists(src) || new FileInfo(src).Length < 1024)
        {
            Log.W("record", $"FFmpeg ended ({code}) with no recording: {err.Trim()}");
            try { File.Delete(src); } catch { }
            Finished?.Invoke(null, "The recording couldn't be saved");
            return;
        }
        Log.I("record", $"recorded {ran:0.0} s ({new FileInfo(src).Length / 1024} KB), exit {code}");
        // the MP4 or GIF is made off the UI thread: a long GIF takes a few seconds
        Task.Run(() =>
        {
            string why = null;
            int r = Run(exe, gif ? GifArgs(src, output) : RemuxArgs(src, output), gif ? 600_000 : 120_000);
            if (r != 0 || !File.Exists(output) || new FileInfo(output).Length == 0)
            {
                why = gif ? "The GIF couldn't be made" : "The recording couldn't be saved";
                Log.W("record", $"making the {(gif ? "GIF" : "MP4")} failed ({r})");
                // the recording itself is kept rather than lost
                if (!gif) try { File.Move(src, Path.ChangeExtension(output, ".mkv")); src = null; output = Path.ChangeExtension(output, ".mkv"); why = null; } catch { }
            }
            if (src != null) try { File.Delete(src); } catch { }
            Ui.Post(() => Finished?.Invoke(why == null ? output : null, why));
        });
    }

    /// <summary>A small picture from a finished recording (PNG bytes), or null.</summary>
    public byte[] Still(string video)
    {
        string png = Path.Combine(Path.GetTempPath(), $"isola-still-{Guid.NewGuid():N}.png");
        try { return Run(ffmpeg(), StillArgs(video, png), 15_000) == 0 && File.Exists(png) ? File.ReadAllBytes(png) : null; }
        catch { return null; }
        finally { try { File.Delete(png); } catch { } }
    }
}
