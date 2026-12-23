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

    /// <summary>
    /// How good a recording looks against how big its file is (Settings -> Capture): one choice that sets each
    /// encoder's quality, and for a GIF its frame rate and width. Balanced is what recordings were before the choice.
    /// </summary>
    public enum Quality { Smaller, Balanced, Best }
    public static Quality ParseQuality(string s) => s?.ToLowerInvariant() switch { "smaller" => Quality.Smaller, "best" => Quality.Best, _ => Quality.Balanced };
    /// <summary>The constant-quality level for a choice (lower is better), as x264, NVENC and Quick Sync count it.</summary>
    public static int Level(Quality q) => q switch { Quality.Smaller => 28, Quality.Best => 19, _ => 23 };
    public static (int fps, int widest) GifSize(Quality q) => q switch { Quality.Smaller => (12, 720), Quality.Best => (20, 1280), _ => (GifFps, GifWidest) };

    /// <summary>The recording's quality and frame rate (30 or 60), set before it starts.</summary>
    public Quality Look = Quality.Balanced;
    public int FrameRate = Fps;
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
    /// <summary>Recording, paused or not: paused, the pieces so far wait for Resume or Stop.</summary>
    public bool Recording => proc != null || Paused;
    public bool Paused { get; private set; }
    /// <summary>How long has been recorded: the pieces before a pause, and the one going now. A pause doesn't count.</summary>
    public TimeSpan Elapsed => Paused ? before : proc != null ? before + (DateTime.Now - Started) : TimeSpan.Zero;
    /// <summary>A pause took hold, or recording went on again (the controls redraw).</summary>
    public event Action PauseChanged;

    // FFmpeg can't pause: a pause finishes the piece being written, Resume starts a new one, and the pieces are
    // joined (copied, not encoded again) when the recording stops
    readonly List<string> pieces = new();
    TimeSpan before;
    bool pausing;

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
    public static string EncoderArgs(string encoder, int w, int h, Quality q = Quality.Balanced, int fps = Fps)
    {
        int lv = Level(q);
        // a bit rate for the encoders that want one: a tenth of a bit per pixel per frame for Balanced, within reason
        double bpp = q switch { Quality.Smaller => 0.06, Quality.Best => 0.18, _ => 0.1 };
        long rate = Math.Clamp((long)(w * (double)h * fps * bpp), 2_000_000, 80_000_000);
        return encoder switch
        {
            "h264_nvenc" => $"-c:v h264_nvenc -preset p4 -rc vbr -cq {lv} -b:v 0 -pix_fmt nv12",
            "h264_amf" => $"-c:v h264_amf -quality balanced -rc cqp -qp_i {lv - 1} -qp_p {lv + 1} -pix_fmt nv12",
            "h264_qsv" => $"-c:v h264_qsv -preset veryfast -global_quality {lv} -pix_fmt nv12",
            "h264_mf" => $"-c:v h264_mf -hw_encoding 1 -b:v {rate} -pix_fmt nv12",
            _ => $"-c:v libx264 -preset veryfast -crf {lv} -pix_fmt yuv420p",
        };
    }

    /// <summary>
    /// FFmpeg's arguments to record <paramref name="area"/> (desktop pixels) of the screen <paramref name="mon"/>
    /// (its handle and bounds) into <paramref name="file"/>.
    /// </summary>
    public static string RecordArgs(Plan p, nint mon, RECT monRect, RECT area, bool pointer, string file,
                                    Quality q = Quality.Balanced, int fps = Fps, int seconds = 0, string firstFrame = null)
    {
        if (seconds <= 0) seconds = (int)Longest.TotalSeconds;
        bool wgc = p.Source == Source.WindowsCapture;
        // with sound, the first frames' moments are written down (the picture's own times start at 0 on its first
        // frame), so the sound, recorded on its own, can be placed against it afterwards; a path FFmpeg's filter text
        // can't hold safely goes without
        string first = FirstFrameFilter(firstFrame);
        string input = wgc
            // the screen by its handle, cropped to the area (counted from the screen's own edges), frames made steady
            // (Windows sends one only when something changes), then off the graphics chip for the encoder
            ? $"-filter_complex \"gfxcapture=hmonitor={(ulong)mon}:capture_cursor={(pointer ? 1 : 0)}:display_border=0:max_framerate={fps}" +
              $":crop_left={area.Left - monRect.Left}:crop_top={area.Top - monRect.Top}:crop_right={monRect.Right - area.Right}:crop_bottom={monRect.Bottom - area.Bottom}" +
              (first != null
                // the first frames' moments taken as they come off the graphics chip, before the frame rate is
                // evened out (that holds frames back while the encoder starts)
                ? $",hwdownload,format=bgra,split[a][t];{first};[a]fps={fps}[v]\" -map \"[v]\""
                : $",hwdownload,format=bgra,fps={fps}\"")
            : $"-f gdigrab -framerate {fps} -draw_mouse {(pointer ? 1 : 0)} -offset_x {area.Left} -offset_y {area.Top} -video_size {area.Width}x{area.Height} -i desktop" +
              (first != null ? $" -filter_complex \"[0:v]split[a][t];{first};[a]null[v]\" -map \"[v]\"" : "");
        return $"-hide_banner -loglevel error -y {input} -t {seconds} {EncoderArgs(p.Encoder, area.Width, area.Height, q, fps)} -cluster_time_limit 1000 -flush_packets 1 \"{file}\"";   // to the file every second: FFmpeg held ten seconds back, lost in a power cut
    }

    /// <summary>
    /// The branch of the filter that writes, for each of the first 30 frames, the moment it arrived less its own
    /// time in the recording (seconds since 1970) to <paramref name="file"/>, then ends. The smallest is when the
    /// first frame was taken: a frame or two can arrive late while an encoder starts. Null if there's no file or its
    /// path has a character the filter text can't hold safely.
    /// </summary>
    public static string FirstFrameFilter(string file)
    {
        if (string.IsNullOrEmpty(file) || file.IndexOfAny(new[] { '\'', '"', '[', ']', ';', ',', '%' }) >= 0) return null;
        string path = file.Replace('\\', '/').Replace(":", "\\:");
        return $"[t]trim=end_frame=30,settb=AVTB,setpts=RTCTIME-PTS,metadata=mode=add:key=isola:value=1,metadata=mode=print:file='{path}':direct=1,nullsink";
    }

    /// <summary>The first-frame notes of pieces that won't be lined up after all, deleted.</summary>
    void ForgetSync()
    {
        foreach (var sync in pieceSync.Values) sync.Delete();
        pieceSync.Clear();
    }

    // ---- a recording that Isola, or the PC, didn't live to finish ------------------------------------------

    /// <summary>
    /// Where notes on the recording being made are kept (null: nowhere): its pieces, its sound, what it was to become.
    /// The pieces are in the temporary folder until the recording is finished; when Isola crashed or the PC lost power,
    /// they stayed there and nobody ever knew. The next start finishes what it finds noted (<see cref="FinishLeft"/>).
    /// </summary>
    public string NotesFolder;
    /// <summary>Where a recording goes when it can't be saved in its folder.</summary>
    public string Spare;
    string noted;
    Task noting = Task.CompletedTask;

    void Note()
    {
        if (NotesFolder == null) return;
        noted ??= Path.Combine(NotesFolder, Guid.NewGuid().ToString("N") + ".json");
        var all = pieces.Contains(temp) || temp == null ? pieces.ToList() : pieces.Append(temp).ToList();
        var list = new System.Text.Json.Nodes.JsonArray();
        foreach (var p in all)
        {
            var o = new System.Text.Json.Nodes.JsonObject { ["file"] = p };
            if (pieceSync.TryGetValue(p, out var s)) { o["wav"] = s.Wav; o["first"] = s.First; o["source"] = (int)s.Source; o["at"] = s.StartedAt; }
            list.Add((System.Text.Json.Nodes.JsonNode)o);
        }
        string text = new System.Text.Json.Nodes.JsonObject { ["output"] = Output, ["gif"] = Kind == Format.Gif, ["sound"] = withSound, ["look"] = (int)Look, ["pieces"] = list }.ToJsonString();
        string file = noted;
        noting = noting.ContinueWith(_ => { try { Directory.CreateDirectory(Path.GetDirectoryName(file)!); Isola.Shared.Vault.WriteText(file, text); } catch (Exception ex) { Log.W("record", "couldn't note the recording: " + ex.Message); } }, TaskScheduler.Default);
    }

    /// <summary>The recording is finished or thrown away: its notes go.</summary>
    static void Forget(string file) { if (file != null) try { File.Delete(file); } catch { } }

    /// <summary>Every few seconds, what's been recorded so far goes to the disk itself.</summary>
    void KeepSafe(Process p, string piece, string wav)
    {
        Ui.After(SafeEvery, () =>
        {
            if (p != proc) return;
            Task.Run(() => { Isola.Shared.SafeFile.ToDisk(piece); if (wav != null) Isola.Shared.SafeFile.ToDisk(wav); }).ContinueWith(_ => Ui.Post(() => { if (p == proc) KeepSafe(p, piece, wav); }));
        });
    }
    const double SafeEvery = 3;

    /// <summary>The notes of recordings an earlier run left unfinished.</summary>
    public static List<string> Left(string folder)
    {
        try { return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.json").OrderBy(File.GetLastWriteTimeUtc).ToList() : new(); }
        catch { return new(); }
    }

    /// <summary>
    /// Finishes a recording from an earlier run's notes, as Stop would have: the file, or null when nothing of it was
    /// left. Its pieces and notes stay when it can't be made just now (a full disk), for the next start; after three
    /// tries the pieces are left where they are and the notes go. It's saved in <paramref name="folder"/> (else where it
    /// was to go), or in <paramref name="spare"/> when nothing can be written there.
    /// </summary>
    public static string FinishLeft(string notes, string exe, string folder = null, string spare = null)
    {
        try
        {
            if (Isola.Shared.Vault.ReadText(notes) is not { } text || System.Text.Json.Nodes.JsonNode.Parse(text) is not System.Text.Json.Nodes.JsonObject o) { Forget(notes); return null; }
            var parts = new List<string>(); var syncs = new Dictionary<string, Sync>();
            foreach (var n in o["pieces"]?.AsArray() ?? new())
            {
                string f = n["file"]?.ToString() ?? "", wav = n["wav"]?.ToString();
                Sync s = wav == null ? null : new Sync(null, wav, n["first"]?.ToString(), (Source)(int)n["source"], (double)n["at"]);
                if (File.Exists(f) && new FileInfo(f).Length >= 1024) { parts.Add(f); if (s != null) { AudioTap.Mend(wav); syncs[f] = s; } }
                else { s?.Delete(); try { File.Delete(f); } catch { } }
            }
            if (parts.Count == 0) { Forget(notes); return null; }
            int tries = (int?)o["tries"] ?? 0;
            if (tries >= 3) { Log.W("record", $"an unfinished recording couldn't be finished in three tries: left in {Path.GetDirectoryName(parts[0])}"); Forget(notes); return null; }
            o["tries"] = tries + 1; Isola.Shared.Vault.WriteText(notes, o.ToJsonString());
            Log.I("record", $"finishing a recording Isola didn't get to finish ({parts.Count} piece(s))");
            string output = o["output"]!.ToString();
            folder = CaptureFiles.Usable(folder ?? Path.GetDirectoryName(output)!, spare);
            Directory.CreateDirectory(folder);
            output = Path.Combine(folder, Path.GetFileName(output));
            var (file, _) = Make(exe, parts, syncs, output, spare, (bool)o["gif"], (bool)o["sound"], (Quality)(int)o["look"]);
            if (file != null) Forget(notes);
            return file;
        }
        catch (Exception ex) { Log.W("record", "finishing an earlier recording failed: " + ex.Message); return null; }
    }

    /// <summary>The first frame's moment from the file <see cref="FirstFrameFilter"/> wrote, or 0.</summary>
    public static double FirstFrameAt(string file)
    {
        try
        {
            var times = System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), @"pts_time:([\d.]+)")
                .Select(m => double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
            return times.Count > 0 ? times.Min() : 0;
        }
        catch { return 0; }
    }

    /// <summary>
    /// FFmpeg's arguments to join a paused recording's pieces, listed in <paramref name="list"/>, into one file as
    /// they are (no re-encoding): each piece starts where the one before it ended, so the pause leaves no gap.
    /// </summary>
    public static string JoinArgs(string list, string joined) => $"-hide_banner -loglevel error -y -f concat -safe 0 -i \"{list}\" -c copy \"{joined}\"";
    /// <summary>The list FFmpeg's concat reads: one line per piece, paths with forward slashes and quotes escaped.</summary>
    public static string JoinList(IEnumerable<string> pieces) =>
        string.Concat(pieces.Select(p => "file '" + p.Replace('\\', '/').Replace("'", "'\\''") + "'\n"));

    /// <summary>The recording copied into an MP4 as it is (no re-encoding), made to start playing before it's all loaded.</summary>
    public static string RemuxArgs(string src, string mp4) => $"-hide_banner -loglevel error -y -i \"{src}\" -c copy -movflags +faststart \"{mp4}\"";

    /// <summary>FFmpeg's arguments to turn a recording into a GIF: fewer frames, at most 960 wide, its own palette.</summary>
    public static string GifArgs(string video, string gif, Quality q = Quality.Balanced)
    {
        var (fps, widest) = GifSize(q);
        return $"-hide_banner -loglevel error -y -i \"{video}\" -vf \"fps={fps},scale='min({widest},iw)':-2:flags=lanczos," +
            "split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle\" " +
            $"\"{gif}\"";
    }

    /// <summary>A still from the recording for the notice.</summary>
    public static string StillArgs(string video, string png) =>
        $"-hide_banner -loglevel error -y -i \"{video}\" -frames:v 1 -vf \"scale='min(480,iw)':-2\" \"{png}\"";

    /// <summary>Where the next recording goes, named by the time.</summary>
    public static string NameFor(string folder, Format f, DateTime when)
    {
        string stem = Path.Combine(folder, $"Recording {when:yyyy-MM-dd HH-mm-ss}"), ext = f == Format.Gif ? ".gif" : ".mp4";
        return Free(stem + ext);
    }

    /// <summary>The path, or one numbered beside it when it's taken.</summary>
    internal static string Free(string path)
    {
        string p = path, ext = Path.GetExtension(path);
        for (int n = 2; File.Exists(p); n++) p = $"{path[..^ext.Length]} ({n}){ext}";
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
    /// <summary>For tests: the program that's recording.</summary>
    internal Process Going => proc;

    /// <summary>Whether a video records the computer's sound too (a GIF never has any).</summary>
    public bool Sound;
    /// <summary>The process whose sound is left out, with every process it started: Isola's own, normally.</summary>
    public uint LeaveOut = (uint)Environment.ProcessId;
    AudioTap tap;
    bool withSound;
    // each piece's sound, joined to it once the recording is finished
    readonly Dictionary<string, Sync> pieceSync = new();
    /// <summary>The sound of the piece being recorded, for tests; null without sound.</summary>
    internal AudioTap Tap => tap;

    /// <summary>For tests: as if these encoders had been tried and worked.</summary>
    internal static void AssumeEncoders(List<string> enc) { lock (probeLock) { working = enc; probing = null; } }

    /// <summary>How FFmpeg is started, with the paths it can open (see OutsidePackage.Outside).</summary>
    internal static ProcessStartInfo Info(string exe, string args) => new(OutsidePackage.Outside(exe), OutsidePackage.OutsideIn(args))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };

    static int Run(string exe, string args, int ms, string stdinOrNull = null)
    {
        try
        {
            using var p = Process.Start(Info(exe, args));
            if (p == null) return -1;
            Native.ChildJob.Add(p);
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
            monitor = mon; monitorRect = monRect; pointer = withPointer; folder = CaptureFiles.Usable(toFolder, Spare);
            Area = Even(area, monRect);
            Kind = f;
            Directory.CreateDirectory(folder);
            plans = Only ?? PlansFor(enc, Environment.OSVersion.Version.Build >= 19041 && mon != 0);
            planAt = 0;
            cancelled = stopping = pausing = false;
            Paused = false;
            pieces.Clear();
            ForgetSync();
            before = TimeSpan.Zero;
            noted = null;
            Output = NameFor(folder, f, DateTime.Now);
            temp = NewPiece();
            return Launch();
        }
        finally { starting = false; }
    }
    bool starting;
    public bool Starting => starting;

    static string NewPiece() => Path.Combine(Path.GetTempPath(), $"isola-recording-{Guid.NewGuid():N}.mkv");

    /// <summary>Pauses: the piece being written is finished (it ends a moment later). False if there's nothing to pause.</summary>
    public bool Pause()
    {
        if (proc == null || stopping || pausing || Paused) return false;
        pausing = true;
        var p = proc;
        try { p.StandardInput.Write('q'); p.StandardInput.Flush(); }
        catch (Exception ex) { Log.W("record", "couldn't ask FFmpeg to pause: " + ex.Message); }
        Ui.After(6, () => { try { if (!p.HasExited) p.Kill(); } catch { } });
        return true;
    }

    /// <summary>Goes on recording after a pause, into a new piece, the same way as before.</summary>
    public bool Resume()
    {
        if (!Paused || proc != null) return false;
        Paused = false;
        temp = NewPiece();
        if (Launch()) { Log.I("record", "resumed"); PauseChanged?.Invoke(); return true; }
        // it couldn't go on: what was recorded is kept
        Log.W("record", "couldn't resume: finishing with what was recorded");
        Finish(cancel: false, code: -1, err: "");
        return false;
    }

    bool Launch()
    {
        while (planAt < plans.Count)
        {
            var plan = plans[planAt];
            try
            {
                // after a pause, the time limit counts what's already recorded
                int left = Math.Max(1, (int)(Longest - before).TotalSeconds);
                // the sound, when wanted and Windows allows it: each piece its own (a new pipe each time FFmpeg starts)
                tap?.Dispose(); tap = null;
                string first = null;
                if (Sound && Kind == Format.Video)
                {
                    tap = AudioTap.Start(LeaveOut, temp + ".wav");
                    if (tap != null) { first = temp + ".first.txt"; pieceSync[temp] = new Sync(tap, tap.Path, first, plan.Source, tap.StartedAt); }
                }
                if (pieces.Count == 0) withSound = tap != null;
                Note();
                var psi = Info(ffmpeg(), RecordArgs(plan, monitor, monitorRect, Area, pointer, temp, Look, FrameRate, left, first));
                psi.RedirectStandardInput = true; psi.RedirectStandardOutput = false;
                Log.First("record", $"starting {plan.Source} with {plan.Encoder}");
                var p = Process.Start(psi);
                if (p == null) { planAt++; continue; }
                Native.ChildJob.Add(p);   // ends with Isola: on its own, FFmpeg went on recording the screen after a crash
                proc = p;
                Started = DateTime.Now;
                KeepSafe(p, temp, tap?.Path);
                var err = new System.Text.StringBuilder();
                p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (err) if (err.Length < 4000) err.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                // the handler before the event is switched on: an FFmpeg that fails at once (an encoder the driver
                // refuses) can be gone in a fifth of a second, and its exit was raised to nobody, so the recording
                // looked as if it were going while nothing was
                int ended = 0;
                void Gone() { if (Interlocked.Exchange(ref ended, 1) == 0) { string said; lock (err) said = err.ToString(); Ui.Post(() => Ended(p, said)); } }
                p.Exited += (_, _) => Gone();
                p.EnableRaisingEvents = true;
                if (p.HasExited) Gone();
                if (pieces.Count == 0) Log.I("record", $"{Kind} of {Area.Width}x{Area.Height} at ({Area.Left},{Area.Top}): {plan.Source}, {plan.Encoder}, {Look}, {FrameRate} fps{(tap != null ? ", with sound" : "")}");
                Began?.Invoke();
                return true;
            }
            catch (Exception ex) { Log.W("record", $"{plan.Source}/{plan.Encoder} couldn't start: {ex.Message}"); planAt++; }
        }
        tap?.Dispose(); tap = null;
        if (pieces.Count == 0) { string f = noted; noting = noting.ContinueWith(_ => Forget(f), TaskScheduler.Default); }
        Log.W("record", "no way of recording worked");
        return false;
    }

    /// <summary>Asks FFmpeg to finish the file (the same as pressing q in its window); it ends a moment later.</summary>
    public void Stop(bool cancel = false)
    {
        // paused: nothing is running, the pieces are finished at once
        if (Paused && proc == null) { Paused = false; Finish(cancel, 0, ""); return; }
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
    /// FFmpeg is never left running on its own. The next start makes the MP4 or GIF of it, with its sound, which there's
    /// no time for here (<see cref="FinishLeft"/>); without notes to do that from, the sound is let go.
    /// </summary>
    public void StopForExit()
    {
        var p = proc;
        if (p == null && !Paused) return;
        proc = null; Paused = false;
        if (p != null)
        {
            try { p.StandardInput.Write('q'); p.StandardInput.Flush(); } catch { }
            try { if (!p.WaitForExit(4000)) p.Kill(); p.WaitForExit(1000); } catch { }
            KeepPiece(temp);
        }
        tap?.Dispose(); tap = null;
        try
        {
            // each piece kept as it is (joining them takes FFmpeg longer than quitting should)
            for (int i = 0; i < pieces.Count; i++)
            {
                string keep = Path.ChangeExtension(Output, pieces.Count > 1 ? $".part{i + 1}.mkv" : ".mkv");
                Isola.Shared.SafeFile.Move(pieces[i], keep);
                if (pieceSync.Remove(pieces[i], out var sync)) pieceSync[keep] = sync;
                pieces[i] = keep;
                Log.I("record", $"Isola quit mid-recording: kept {Path.GetFileName(keep)}");
            }
        }
        catch (Exception ex) { Log.W("record", "keeping the recording on quit failed: " + ex.Message); }
        temp = null;
        Note();
        try { noting.Wait(2000); } catch { }
        pieces.Clear();
        if (noted == null) ForgetSync(); else pieceSync.Clear();
    }

    void Ended(Process p, string err)
    {
        if (p != proc) return;
        int code = -1;
        try { code = p.ExitCode; } catch { }
        tap?.Dispose(); tap = null;
        double ran = (DateTime.Now - Started).TotalSeconds;
        p.Dispose();
        proc = null;
        // it failed as it started, and nobody stopped it: the next way of recording
        if (!stopping && !pausing && code != 0 && ran < StartupGrace + 2 && planAt + 1 < plans.Count)
        {
            Log.W("record", $"{plans[planAt].Source}/{plans[planAt].Encoder} failed ({code}): {err.Trim().Split('\n').FirstOrDefault()}; trying the next way");
            try { File.Delete(temp); } catch { }
            planAt++;
            if (Launch()) return;
        }
        KeepPiece(temp);
        if (pausing && !stopping)
        {
            // paused: this piece is done, the next one starts on Resume
            pausing = false;
            before += DateTime.Now - Started;
            Paused = true;
            Log.I("record", $"paused at {before.TotalSeconds:0.0} s ({pieces.Count} piece(s))");
            PauseChanged?.Invoke();
            return;
        }
        pausing = false;
        if (pieces.Count == 0 && !cancelled) Log.W("record", $"FFmpeg ended ({code}) with no recording: {err.Trim()}");
        Finish(cancelled, code, err);
    }

    /// <summary>A piece written: kept for the recording if FFmpeg wrote anything into it, else thrown away.</summary>
    void KeepPiece(string f)
    {
        try
        {
            if (f != null && File.Exists(f) && new FileInfo(f).Length >= 1024) { if (!pieces.Contains(f)) pieces.Add(f); }
            else if (f != null) File.Delete(f);
        }
        catch { }
    }

    /// <summary>The recording is over: its pieces joined, then made into the MP4 or GIF, or thrown away if cancelled.</summary>
    void Finish(bool cancel, int code, string err)
    {
        stopping = cancelled = pausing = false;
        Paused = false;
        var parts = pieces.ToList(); pieces.Clear();
        var syncOf = new Dictionary<string, Sync>(pieceSync); pieceSync.Clear();
        string output = Output, exe = ffmpeg(), notes = noted, spare = Spare;
        noted = null;
        bool gif = Kind == Format.Gif;
        bool sound = withSound && !gif;
        var q = Look;
        void Done() => noting = noting.ContinueWith(_ => Forget(notes), TaskScheduler.Default);
        if (cancel)
        {
            Done();
            foreach (var f in parts) try { File.Delete(f); } catch { }
            foreach (var sync in syncOf.Values) sync.Delete();
            Log.I("record", "cancelled");
            Finished?.Invoke(null, null);
            return;
        }
        if (parts.Count == 0)
        {
            Done();
            foreach (var sync in syncOf.Values) sync.Delete();
            Finished?.Invoke(null, "The recording couldn't be saved");
            return;
        }
        long bytes = parts.Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } });
        Log.I("record", $"recorded {(parts.Count > 1 ? $"{parts.Count} pieces, " : "")}{bytes / 1024} KB, exit {code}");
        // the MP4 or GIF is made off the UI thread: a long GIF takes a few seconds
        Task.Run(() =>
        {
            var (made, why) = Make(exe, parts, syncOf, output, spare, gif, sound, q);
            // not made (a full disk): what was recorded is still there, and the next start tries again
            if (made != null) Done();
            Ui.Post(() => Finished?.Invoke(made, why));
        });
    }

    /// <summary>
    /// The recording from its pieces: each one's sound joined to it, the pieces joined, then the MP4 or GIF. It's made
    /// in the temporary folder and put in place whole, and the pieces go only after that, so whatever happens on the
    /// way there's either the finished recording or everything it's made from. The file, or why there's none.
    /// </summary>
    static (string file, string why) Make(string exe, List<string> parts, Dictionary<string, Sync> syncOf, string output, string spare, bool gif, bool sound, Quality q)
    {
        string src = parts[0], list = null, joined = null;
        string made = Path.Combine(Path.GetTempPath(), $"isola-made-{Guid.NewGuid():N}{(gif ? ".gif" : ".mp4")}");
        try
        {
            // each piece's sound joined to its picture before the pieces are joined
            foreach (var piece in parts)
                if (syncOf.TryGetValue(piece, out var sync))
                {
                    if (sound) JoinSound(exe, piece, sync, q);
                    sync.Delete();
                }
            // pieces that failed to start had a sound file too
            foreach (var (piece, sync) in syncOf) if (!parts.Contains(piece)) sync.Delete();
            if (parts.Count > 1)
            {
                // the pieces joined into one, in order; if they won't join, the first is kept rather than nothing
                list = Path.Combine(Path.GetTempPath(), $"isola-pieces-{Guid.NewGuid():N}.txt");
                joined = NewPiece();
                File.WriteAllText(list, JoinList(parts));
                if (Run(exe, JoinArgs(list, joined), 120_000) == 0 && File.Exists(joined) && new FileInfo(joined).Length >= 1024) src = joined;
                else
                {
                    // each kept beside the first, as it is: only the first was, and the rest of the recording was deleted
                    int kept = KeepBeside(parts, output, spare);
                    Log.W("record", $"joining the pieces failed: the first is the recording, {kept} more kept beside it");
                }
            }
            int r = Run(exe, gif ? GifArgs(src, made, q) : RemuxArgs(src, made), gif ? 600_000 : 120_000);
            if (r == 0 && File.Exists(made) && new FileInfo(made).Length > 0)
                output = CaptureFiles.Put(made, output, spare);
            else
            {
                Log.W("record", $"making the {(gif ? "GIF" : "MP4")} failed ({r}): the recording is kept as it is");
                // the recording itself is kept rather than lost, a GIF's too
                output = CaptureFiles.Put(src, Path.ChangeExtension(output, ".mkv"), spare);
            }
            foreach (var f in parts) try { File.Delete(f); } catch { }
            return (output, null);
        }
        // whatever goes wrong here (a full disk), it's said: the island waited for a finish that never came
        catch (Exception ex) { Log.E("record", "finishing the recording failed", ex); return (null, gif ? "The GIF couldn't be made" : "The recording couldn't be saved"); }
        finally { foreach (var f in new[] { made, list, joined }) if (f != null) try { File.Delete(f); } catch { } }
    }

    /// <summary>The pieces after the first, moved next to the recording ("Recording ... .part2.mkv"); the ones moved leave the list. How many. It throws if one can't be, so none of them is thrown away.</summary>
    internal static int KeepBeside(List<string> parts, string output, string spare = null)
    {
        int kept = 0;
        for (int i = parts.Count - 1; i > 0; i--)
        {
            CaptureFiles.Put(parts[i], Path.ChangeExtension(output, $".part{i + 1}.mkv"), spare);
            parts.RemoveAt(i); kept++;
        }
        return kept;
    }

    /// <summary>Where a stream of a recording ends (its last timestamp, seconds), read without decoding it; -1 if it has none.</summary>
    static double EndOf(string exe, string file, char stream)
    {
        var (code, err) = RunErr(exe, $"-hide_banner -nostdin -i \"{file}\" -map 0:{stream} -c copy -f null -", 60_000);
        if (code != 0) return -1;
        var m = System.Text.RegularExpressions.Regex.Matches(err, @"time=(\d+):(\d+):([\d.]+)");
        if (m.Count == 0) return -1;
        var g = m[^1].Groups;
        return int.Parse(g[1].Value) * 3600 + int.Parse(g[2].Value) * 60 + double.Parse(g[3].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Where the sound goes against the picture, in seconds of the picture's own time: its file began at
    /// <paramref name="soundStarted"/>, the picture's first frame was stamped at <paramref name="pictureStamped"/>
    /// (seconds since 1970). The stamp comes a little after the frame was taken (measured: about 30 ms through Windows
    /// Graphics Capture, 35 ms through GDI, which grabs on a 30 fps beat), and that's taken off. Positive: the sound
    /// starts that much into the picture; negative: its start is cut. Missing times or odd ones (over 5 s) leave it
    /// at 0.
    /// </summary>
    public static double SoundAt(double soundStarted, double pictureStamped, Source source)
    {
        if (soundStarted <= 0 || pictureStamped <= 0) return 0;
        double d = soundStarted - (pictureStamped - StampDelay(source));
        return Math.Abs(d) > 5 ? 0 : d;
    }

    /// <summary>How long after a frame is taken its stamp is written (see <see cref="SoundAt"/>).</summary>
    public static double StampDelay(Source source) => source == Source.WindowsCapture ? 0.030 : 0.035;

    /// <summary>
    /// FFmpeg's arguments to join a piece's picture (as it is) and its sound (encoded), the sound starting
    /// <paramref name="at"/> seconds into the picture (cut when negative), the whole as long as the picture.
    /// </summary>
    public static string JoinSoundArgs(string piece, string wav, string dst, double at, double length, Quality q)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        string place = at >= 0 ? $"-itsoffset {at.ToString("0.000", c)}" : $"-ss {(-at).ToString("0.000", c)}";
        string len = length > 0 ? $"-t {length.ToString("0.000", c)} " : "";
        return $"-hide_banner -loglevel error -y -i \"{piece}\" {place} -i \"{wav}\" -map 0:v -map 1:a {len}-c:v copy {AudioTap.EncoderArgs(q)} \"{dst}\"";
    }

    /// <summary>
    /// A piece's sound joined to its picture. The piece is replaced by the joined copy, or kept as it was (without
    /// sound) if anything fails.
    /// </summary>
    static void JoinSound(string exe, string piece, Sync sync, Quality q)
    {
        sync.Tap?.Dispose();
        double at = SoundAt(sync.StartedAt, FirstFrameAt(sync.First), sync.Source);
        Log.D("record", $"first frame stamped {(FirstFrameAt(sync.First) - sync.StartedAt) * 1000:+0;-0} ms after the sound began: the sound starts {at * 1000:+0;-0} ms into the picture");
        string joined = NewPiece();
        if (File.Exists(sync.Wav) && Run(exe, JoinSoundArgs(piece, sync.Wav, joined, at, EndOf(exe, piece, 'v'), q), 120_000) == 0
            && File.Exists(joined) && new FileInfo(joined).Length >= 1024)
            try { Isola.Shared.SafeFile.ToDisk(joined); File.Move(joined, piece, true); return; } catch { }
        try { File.Delete(joined); } catch { }
        Log.W("record", "joining the sound failed: kept without it");
    }

    /// <summary>A piece's sound: its tap (none when an earlier run recorded it), its file, when it began, and where its first frames' moments were written.</summary>
    sealed record Sync(AudioTap Tap, string Wav, string First, Source Source, double StartedAt)
    {
        public void Delete() { Tap?.Dispose(); try { File.Delete(Wav); } catch { } try { File.Delete(First); } catch { } }
    }

    static (int code, string err) RunErr(string exe, string args, int ms)
    {
        try
        {
            using var p = Process.Start(Info(exe, args));
            if (p == null) return (-1, "");
            Native.ChildJob.Add(p);
            var err = new System.Text.StringBuilder();
            p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
            p.OutputDataReceived += (_, _) => { };
            p.BeginErrorReadLine(); p.BeginOutputReadLine();
            if (!p.WaitForExit(ms)) { try { p.Kill(); } catch { } return (-2, ""); }
            p.WaitForExit();
            lock (err) return (p.ExitCode, err.ToString());
        }
        catch { return (-1, ""); }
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
