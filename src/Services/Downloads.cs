using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Isola.App;

namespace Isola.Services;

/// <summary>One download or conversion, from the moment it's asked for to its file (or its error).</summary>
/// <summary>
/// A reading that jumps around (a download's speed, its time left) as people should see it: the average of the last
/// few seconds, changed at most once a second. Shown as it came, the speed changed every frame and swung with each burst.
/// </summary>
public sealed class Steady
{
    readonly object gate = new();
    readonly Queue<(double t, double v)> samples = new();
    double shown, shownAt = double.NegativeInfinity;
    public double Window = 4, Every = 1;

    public void Add(double v, double now) { lock (gate) { samples.Enqueue((now, v)); Trim(now); } }
    void Trim(double now) { while (samples.Count > 0 && now - samples.Peek().t > Window) samples.Dequeue(); }

    public double Value(double now)
    {
        lock (gate)
        {
            if (now - shownAt < Every) return shown;
            Trim(now);
            shown = samples.Count == 0 ? 0 : samples.Average(s => s.v);
            shownAt = now;
            return shown;
        }
    }
}

public sealed class DownloadJob
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    /// <summary>video, audio or convert.</summary>
    public string Kind { get; set; } = "video";
    /// <summary>The link, or the file being converted.</summary>
    public string Source { get; set; } = "";
    /// <summary>What it becomes: mp4, mp3, m4a, gif, wav, webm, or small (a smaller MP4).</summary>
    public string Format { get; set; } = "mp4";
    public string Title { get; set; } = "";
    /// <summary>queued, starting, running, done, failed, cancelled (the state's name as saved; "Canceled" on screen).</summary>
    public string State { get; set; } = "queued";
    /// <summary>What it's doing, in words: "Downloading video", "Merging", "Converting to MP3".</summary>
    public string Stage { get; set; } = "Waiting";
    public double Progress { get; set; }
    double speed, eta = -1;
    /// <summary>Bytes a second, while downloading, as last reported (<see cref="ShownSpeed"/> is what to show).</summary>
    public double Speed { get => speed; set { speed = value; speedSteady.Add(value, Ui.Clock.Now); } }
    /// <summary>Seconds left, or -1 (<see cref="ShownEta"/> is what to show).</summary>
    public double Eta { get => eta; set { eta = value; if (value > 0) etaSteady.Add(value, Ui.Clock.Now); } }
    readonly Steady speedSteady = new(), etaSteady = new() { Window = 3 };
    [JsonIgnore] public double ShownSpeed => speedSteady.Value(Ui.Clock.Now);
    [JsonIgnore] public double ShownEta => eta <= 0 ? -1 : etaSteady.Value(Ui.Clock.Now);
    /// <summary>A browser's download: how much has come so far (its whole size isn't known).</summary>
    [JsonIgnore] public long Bytes { get; set; }
    /// <summary>The picked video's height (1080), once yt-dlp has chosen; 0 before, or for sound alone.</summary>
    public int Height { get; set; }
    public string Output { get; set; } = "";
    public string Error { get; set; } = "";
    public DateTime Started { get; set; } = DateTime.Now;
    public DateTime? Finished { get; set; }
    /// <summary>Kept on the shelf when done.</summary>
    public bool ToShelf { get; set; }
    /// <summary>A ZIP's files (a conversion's one file is <see cref="Source"/>).</summary>
    public List<string> Sources { get; set; } = new();
    /// <summary>How big the file was before a conversion, to say how much smaller it came out.</summary>
    public long SourceBytes { get; set; }
    /// <summary>The finished file's size, kept for when the file has been moved, renamed or deleted since.</summary>
    public long OutputBytes { get; set; }

    [JsonIgnore] public bool Active => State is "queued" or "starting" or "running";
    [JsonIgnore] public string Label => Title.Length > 0 ? Title : Kind == "convert" ? Path.GetFileName(Source) : Source;
    /// <summary>A conversion (or ZIP) rather than a download.</summary>
    [JsonIgnore] public bool IsConversion => Kind == "convert";
}

/// <summary>A program run for a job: its output a line at a time, its end, and a way to stop it (tests stand in their own).</summary>
public interface IJobProcess
{
    event Action<string> Line;
    Task<int> Exit { get; }
    void Kill();
}

/// <summary>
/// Downloads (yt-dlp) and conversions (FFmpeg), two at a time, each with its
/// progress, and a history of the last hundred. Finished files go to the
/// Downloads folder, a folder of your choice, or the shelf (Settings ->
/// Downloads). Nothing here ever runs a program but the three in
/// DownloadTools, and every argument is passed as its own argument, never
/// through a shell, so a link or a file name can't become a command.
/// </summary>
public sealed class Downloads
{
    public const int MaxRunning = 2, MaxHistory = 100;
    readonly string file;
    readonly DownloadTools tools;
    public List<DownloadJob> Jobs { get; private set; } = new();
    public Func<Config> Cfg = () => new Config();
    public ShelfStore Shelf;
    /// <summary>Where a job's output goes before it's finished (yt-dlp's parts, FFmpeg's file in progress).</summary>
    public string TempDir;
    public string ShelfDir;
    /// <summary>Starts a tool (tests replace it).</summary>
    public Func<string, IReadOnlyList<string>, IJobProcess> Run = RealProcess.Start;
    public event Action Changed;
    public event Action<DownloadJob> Finished;
    readonly Dictionary<string, IJobProcess> running = new();
    readonly object gate = new();

    public Downloads(string historyFile, DownloadTools tools)
    {
        file = historyFile; this.tools = tools;
        string home = Path.GetDirectoryName(historyFile)!;
        TempDir = Path.Combine(home, "download-temp");
        ShelfDir = Path.Combine(home, "shelf", "downloads");
        try { if (Isola.Shared.Vault.ReadText(file) is { } text) Jobs = JsonSerializer.Deserialize(text, DownloadsJson.Default.ListDownloadJob) ?? new(); }
        catch (Exception ex) { Log.W("downloads", "history unreadable: " + ex.Message); }
        // anything that was running when Isola last closed didn't finish
        foreach (var j in Jobs.Where(j => j.Active)) { j.State = "failed"; j.Error = "Isola closed before it finished"; j.Finished ??= DateTime.Now; }
        tools.InUse = () => Jobs.Any(j => j.State is "running" && j.Kind != "browser");
    }

    public int ActiveCount { get { lock (gate) return Jobs.Count(j => j.Active); } }
    public DownloadJob Current { get { lock (gate) return Jobs.FirstOrDefault(j => j.State == "running") ?? Jobs.FirstOrDefault(j => j.Active); } }
    /// <summary>The overall progress of everything running, 0..1.</summary>
    public double Overall { get { lock (gate) { var a = Jobs.Where(j => j.Active && j.Kind != "browser").ToList(); return a.Count == 0 ? 1 : a.Average(j => j.Progress); } } }

    // ---- asking ---------------------------------------------------------------------------------------

    static readonly Regex Http = new(@"^https?://[^\s/$.?#][^\s]*$", RegexOptions.IgnoreCase);
    /// <summary>Whether yt-dlp should be given this: an http(s) link, nothing else (no file:, no options).</summary>
    public static bool IsLink(string s) => s != null && s.Length < 4000 && Http.IsMatch(s.Trim()) && Uri.TryCreate(s.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https";

    public DownloadJob Download(string url, bool audio)
    {
        url = url?.Trim() ?? "";
        if (!IsLink(url)) throw new ArgumentException("That isn't a link Isola can download from.");
        var cfg = Cfg();
        var job = new DownloadJob { Kind = audio ? "audio" : "video", Source = url, Format = audio ? cfg.DownloadAudioFormat : cfg.DownloadContainer, ToShelf = cfg.DownloadTo == "shelf" };
        return Add(job);
    }

    public static readonly string[] ConvertFormats = { "mp4", "mp3", "gif", "m4a", "wav", "webm", "small" };
    public static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".mp4", ".mkv", ".webm", ".mov", ".avi", ".wmv", ".flv", ".m4v", ".mpg", ".mpeg", ".ts", ".3gp", ".mp3", ".m4a", ".aac", ".wav", ".flac", ".ogg", ".opus", ".wma", ".aiff", ".gif" };
    public static bool IsMedia(string path) => !string.IsNullOrEmpty(path) && MediaExtensions.Contains(Path.GetExtension(path));
    public static bool IsAudioOnly(string path) => Path.GetExtension(path).ToLowerInvariant() is ".mp3" or ".m4a" or ".aac" or ".wav" or ".flac" or ".ogg" or ".opus" or ".wma" or ".aiff";
    /// <summary>The formats a file can become (<see cref="Convertible.Options"/>), a ZIP aside: audio can't become a
    /// video or a GIF, nothing becomes its own format.</summary>
    public static IEnumerable<string> FormatsFor(string path) => Convertible.Options(Convertible.KindOf(path), Path.GetExtension(path)).Select(o => o.Id).Where(f => f != "zip");
    public static string FormatName(string f) => f switch { "small" => "a smaller file", "webm" => "WebM", "webp" => "WebP", "opus" => "Opus", "zip" => "a ZIP", _ => f.ToUpperInvariant() };
    /// <summary>How much smaller a finished conversion came out ("62% smaller"), when it did by a tenth or more;
    /// null otherwise.</summary>
    public static string Saved(DownloadJob j)
    {
        if (!j.IsConversion || j.State != "done" || j.SourceBytes <= 0 || !File.Exists(j.Output)) return null;
        double r = 1 - (double)new FileInfo(j.Output).Length / j.SourceBytes;
        return r >= 0.1 ? $"{r * 100:0}% smaller" : null;
    }
    /// <summary>What a conversion job is doing, as its row says it: "Converting to MP3", "Compressing", "Zipping".</summary>
    public static string Doing(string format) => format switch { "small" => "Compressing", "zip" => "Zipping", _ => "Converting to " + FormatName(format) };

    public DownloadJob Convert(string path, string format)
    {
        if (format == "zip") return Zip(new[] { path });
        if (!File.Exists(path)) throw new ArgumentException("That file isn't there any more.");
        if (Convertible.KindOf(path) == "other") throw new ArgumentException("Only videos, audio, GIFs and pictures can be converted. Any file can go in a ZIP.");
        if (!FormatsFor(path).Contains(format)) throw new ArgumentException($"{Path.GetFileName(path)} can't become {FormatName(format)}.");
        var job = new DownloadJob { Kind = "convert", Source = Path.GetFullPath(path), Format = format, Title = Path.GetFileNameWithoutExtension(path), ToShelf = Cfg().DownloadTo == "shelf", SourceBytes = new FileInfo(path).Length };
        return Add(job);
    }

    /// <summary>Files and folders into one ZIP, named after the only one or the first ("Photos and 3 more").</summary>
    public DownloadJob Zip(IReadOnlyList<string> paths)
    {
        var there = paths.Where(p => File.Exists(p) || Directory.Exists(p)).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (there.Count == 0) throw new ArgumentException("Those files aren't there any more.");
        string first = Path.GetFileNameWithoutExtension(Path.TrimEndingDirectorySeparator(there[0]));
        var job = new DownloadJob
        {
            Kind = "convert", Format = "zip", Source = there[0], Sources = there,
            Title = there.Count == 1 ? first : $"{first} and {there.Count - 1} more",
            ToShelf = Cfg().DownloadTo == "shelf",
            SourceBytes = there.Sum(p => File.Exists(p) ? new FileInfo(p).Length : 0),
        };
        return Add(job);
    }

    DownloadJob Add(DownloadJob job)
    {
        lock (gate)
        {
            Jobs.Insert(0, job);
            while (Jobs.Count > MaxHistory) { int last = Jobs.FindLastIndex(j => !j.Active); if (last < 0) break; Jobs.RemoveAt(last); }
        }
        Log.I("downloads", $"{job.Kind} {job.Format} queued");
        Save(); Pump();
        return job;
    }

    public void Cancel(DownloadJob job)
    {
        IJobProcess p;
        lock (gate)
        {
            if (!job.Active) return;
            running.TryGetValue(job.Id, out p);
            job.State = "cancelled"; job.Stage = "Canceled"; job.Finished = DateTime.Now;
        }
        try { p?.Kill(); } catch { }
        Save(); Pump();
    }

    public DownloadJob Retry(DownloadJob job) => job.Kind != "convert" ? Download(job.Source, job.Kind == "audio")
        : job.Format == "zip" ? Zip(job.Sources.Count > 0 ? job.Sources : new List<string> { job.Source }) : Convert(job.Source, job.Format);

    public void Remove(DownloadJob job) { if (job.Active) Cancel(job); lock (gate) Jobs.Remove(job); Save(); }
    /// <summary>Forgets finished jobs: all, or only downloads ("download") or only conversions ("convert"), as each
    /// tab clears its own list.</summary>
    public void ClearHistory(string kind = null)
    {
        lock (gate) Jobs.RemoveAll(j => !j.Active && (kind == null || (kind == "convert") == j.IsConversion));
        Save();
    }

    // ---- running ------------------------------------------------------------------------------------

    // a browser's downloads aren't the tools': they don't take a slot
    internal int FreeSlots => MaxRunning - Jobs.Count(j => j.State is "starting" or "running" && j.Kind != "browser");

    void Pump()
    {
        List<DownloadJob> start;
        lock (gate)
        {
            int free = FreeSlots;
            start = Jobs.Where(j => j.State == "queued").Reverse().Take(Math.Max(0, free)).ToList();
            foreach (var j in start) { j.State = "starting"; j.Stage = "Starting"; }
        }
        foreach (var j in start) _ = RunAsync(j);
    }

    async Task RunAsync(DownloadJob job)
    {
        try
        {
            // pictures and ZIPs are done here, with nothing to fetch
            bool needsTools = !(job.Kind == "convert" && Convertible.InProcess(job.Format, Convertible.KindOf(job.Source)));
            if (needsTools && !tools.Ready)
            {
                job.Stage = "Getting the download tools (once, about 130 MB)"; Changed0();
                if (!await tools.CheckAsync(true).ConfigureAwait(false)) throw new JobFailed(tools.Status);
            }
            if (job.State == "cancelled") return;
            string dest = Destination(job);
            Directory.CreateDirectory(dest);
            Directory.CreateDirectory(TempDir);
            job.State = "running"; Changed0();
            var began = DateTime.Now.AddSeconds(-2);
            string output = job.Kind != "convert" ? await DownloadAsync(job, dest).ConfigureAwait(false)
                : needsTools ? await ConvertAsync(job, dest).ConfigureAwait(false) : await Task.Run(() => HereAsync(job, dest)).ConfigureAwait(false);
            if (job.State == "cancelled") return;
            // the name came back garbled after all: the file it means is the one just written with that name, its
            // unreadable characters aside
            if (!string.IsNullOrEmpty(output) && !File.Exists(output) && Written(output, began) is { } found) { Log.I("downloads", "found the file by its name's readable part"); output = found; }
            if (string.IsNullOrEmpty(output) || !File.Exists(output)) throw new JobFailed("It finished, but no file came out.");
            job.Output = output; job.OutputBytes = new FileInfo(output).Length; job.Progress = 1; job.State = "done"; job.Stage = "Done"; job.Finished = DateTime.Now;
            if (job.ToShelf && Shelf != null) Ui.Post(() => Shelf.Add(new[] { output }));
            Log.I("downloads", $"{job.Kind} done ({new FileInfo(output).Length / 1024} KB)");
        }
        catch (Exception ex) when (job.State != "cancelled")
        {
            job.State = "failed"; job.Finished = DateTime.Now;
            job.Error = ex is JobFailed ? ex.Message : "Something went wrong: " + ex.Message;
            job.Stage = "Failed";
            Log.W("downloads", $"{job.Kind} failed: {job.Error}");
        }
        catch { }
        finally
        {
            lock (gate) running.Remove(job.Id);
            Save();
            if (job.State is "done" or "failed") Ui.Post(() => Finished?.Invoke(job));
            Pump();
        }
    }

    sealed class JobFailed(string m) : Exception(m);

    string Destination(DownloadJob job)
    {
        if (job.ToShelf) return ShelfDir;
        var cfg = Cfg();
        if (cfg.DownloadTo == "folder" && !string.IsNullOrWhiteSpace(cfg.DownloadFolder) && Path.IsPathFullyQualified(cfg.DownloadFolder)) return cfg.DownloadFolder;
        return KnownFolders.Downloads;
    }

    /// <summary>yt-dlp's arguments for a job: each its own argument (never a command line a link could break out of).</summary>
    public List<string> YtDlpArgs(DownloadJob job, string dest)
    {
        var cfg = Cfg();
        var a = new List<string>
        {
            // --no-quiet: --print makes yt-dlp quiet, and its quiet hid the seconds it spends opening the page and
            // reading the formats (the island only said "Downloading"); its lines say each step, on every site
            "--ignore-config", "--no-playlist", "--newline", "--progress", "--no-colors", "--windows-filenames", "--no-mtime", "--no-quiet",
            // its lines in UTF-8: yt-dlp writes them in the PC's old codepage otherwise (PYTHONIOENCODING doesn't
            // reach its own output), and a title ending in "…" came back as "?", so the file it named wasn't there
            "--encoding", "utf-8",
            "--ffmpeg-location", tools.PathOf("ffmpeg"),
            // YouTube's player needs a JavaScript engine: Node when it's installed (it solves
            // YouTube's challenge in about half the time), else the QuickJS Isola keeps
            "--js-runtimes", "node", "--js-runtimes", "quickjs:" + tools.PathOf("quickjs"),
            "-P", dest, "-P", "temp:" + TempDir,
            "-o", "%(title).150B.%(ext)s",
            "--progress-template", "download:ISOLA|dl|%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s|%(info.vcodec)s|%(info.acodec)s",
            "--progress-template", "postprocess:ISOLA|pp|%(progress.status)s|%(progress.postprocessor)s",
            "--print", "video:ISOLA|fmt|%(height)s",
            "--print", "before_dl:ISOLA|title|%(title)s",
            "--print", "after_move:ISOLA|file|%(filepath)s",
        };
        a.AddRange(job.Kind == "audio" ? AudioArgs(cfg, job.Format) : VideoArgs(cfg, job.Format));
        // recordings only (README, trailer): a real download, slowed so its progress can be seen
        if (Environment.GetEnvironmentVariable("ISOLA_DOWNLOAD_RATE") is { Length: > 0 } rate && System.Text.RegularExpressions.Regex.IsMatch(rate, @"^\d+[KM]?$")) a.AddRange(new[] { "--limit-rate", rate });
        a.Add("--");   // whatever comes next is the link, never an option
        a.Add(job.Source);
        return a;
    }

    /// <summary>
    /// What yt-dlp is asked for a video. Each choice is a preference (-S sorts by it), not a requirement: a video
    /// that only comes in other codecs or sizes still downloads, in the nearest there is. A codec this PC can't
    /// play falls back to H.264, so a download always plays.
    /// </summary>
    internal static List<string> VideoArgs(Config cfg, string container)
    {
        string codec = Codecs.CanPlay(cfg.DownloadCodec) ? cfg.DownloadCodec : "h264";
        if (container == "webm" && codec is not ("vp9" or "av1")) container = "mp4";
        var sort = new List<string>();
        if (codec != "any") sort.Add("vcodec:" + (codec == "av1" ? "av01" : codec));
        // the size is always sorted on, right after the codec: with "Best there is" it was left out, and among formats
        // of the preferred codec yt-dlp then ranked by language, which only YouTube's old all-in-one 360p file has
        sort.Add(cfg.DownloadQuality == "best" ? "res" : "res:" + cfg.DownloadQuality);
        if (cfg.DownloadFps == "30") sort.Add("fps:30");
        sort.Add(container == "mp4" ? "acodec:m4a" : "acodec:opus");   // AAC in MP4 plays everywhere; Opus suits the others
        var a = new List<string> { "-f", "bv*+ba/b", "-S", string.Join(",", sort), "--merge-output-format", container, "--embed-metadata" };
        if (cfg.DownloadSubtitles) a.AddRange(new[] { "--embed-subs", "--sub-langs", "en.*,-live_chat" });
        return a;
    }

    /// <summary>What yt-dlp is asked for the sound alone: the format, its bitrate (the lossless ones have none), the cover.</summary>
    internal static List<string> AudioArgs(Config cfg, string format)
    {
        bool lossless = format is "flac" or "wav";
        var a = new List<string> { "-f", "ba/b", "-x", "--audio-format", format, "--audio-quality", lossless || cfg.DownloadAudioQuality == "best" ? "0" : cfg.DownloadAudioQuality + "K", "--embed-metadata" };
        if (format != "wav") a.Add("--embed-thumbnail");   // WAV can't hold a cover
        return a;
    }

    async Task<string> DownloadAsync(DownloadJob job, string dest)
    {
        string output = null, last = null;
        var errors = new List<string>();
        job.Stage = "Finding the " + (job.Kind == "audio" ? "audio" : "video");
        int phase = 0; double lastFrac = 0;
        var p = Start(job, tools.PathOf("yt-dlp"), YtDlpArgs(job, dest));
        p.Line += line =>
        {
            if (line.StartsWith("ISOLA|"))
            {
                var f = line.Split('|');
                switch (f[1])
                {
                    case "title" when f.Length > 2: job.Title = string.Join("|", f.Skip(2)).Trim(); break;
                    case "fmt" when f.Length > 2:
                        job.Height = job.Kind == "audio" ? 0 : (int)Math.Max(0, Num(f[2]));
                        job.Stage = job.Height > 0 ? $"Starting {job.Height}p" : "Starting";
                        break;
                    case "file" when f.Length > 2: output = string.Join("|", f.Skip(2)).Trim(); break;
                    case "dl" when f.Length >= 9:
                    {
                        double done = Num(f[2]), total = Num(f[3]) is var t && t > 0 ? t : Num(f[4]);
                        double frac = total > 0 ? Math.Clamp(done / total, 0, 1) : 0;
                        if (frac + 0.2 < lastFrac) phase++;   // a second stream started (video, then audio)
                        lastFrac = frac;
                        bool videoOnly = f[7] != "none" && f[7] != "NA" && f[8] == "none", audioOnly = f[7] == "none";
                        job.Stage = job.Kind == "audio" ? "Downloading audio" : videoOnly ? "Downloading video" : audioOnly ? "Downloading audio" : "Downloading";
                        // the video is most of it: 85% of the bar, the audio the rest
                        job.Progress = job.Kind == "video" ? (phase == 0 ? frac * 0.85 : 0.85 + frac * 0.1) : frac * 0.9;
                        job.Speed = Num(f[5]); job.Eta = Num(f[6]) is var e && e >= 0 ? e : -1;
                        break;
                    }
                    case "pp" when f.Length >= 4 && f[2] == "started":
                        job.Stage = f[3] switch { "Merger" => "Merging", "ExtractAudio" => "Converting to " + FormatName(job.Format), "EmbedThumbnail" => "Adding the cover", "Metadata" => "Adding details", _ => "Finishing" };
                        job.Progress = Math.Max(job.Progress, 0.95); job.Speed = 0; job.Eta = -1;
                        break;
                }
                Changed0();
            }
            else if (line.StartsWith("ERROR:")) errors.Add(line);
            else if (line.StartsWith("["))
            {
                // a step before the download starts (later ones, "[download] Destination", "[Merger]", don't change it)
                if (job.Progress <= 0.001 && job.Height == 0 && StepOf(line) is { } step && step != job.Stage) { job.Stage = step; Changed0(); }
            }
            else if (line.Length > 0) last = line;   // a status line is never the reason it failed
        };
        int code = await p.Exit.ConfigureAwait(false);
        if (job.State == "cancelled") { CleanTemp(); return null; }
        if (code != 0) throw new JobFailed(Explain(errors.LastOrDefault() ?? last ?? $"yt-dlp stopped (code {code})"));
        return output;
    }

    /// <summary>
    /// One of yt-dlp's status lines ("[tiktok] 7350: Downloading webpage") as the step it's on, in words ("Opening
    /// TikTok"); null for lines that aren't a step. Every site's extractor reports the same way, so this isn't YouTube's.
    /// </summary>
    internal static string StepOf(string line)
    {
        var m = System.Text.RegularExpressions.Regex.Match(line, @"^\[([^\]]+)\]\s*(.*)$");
        if (!m.Success) return null;
        string key = m.Groups[1].Value, rest = m.Groups[2].Value;
        if (key is "download" or "info" or "debug") return null;
        string site = SiteName(key);
        if (rest.Contains("Solving", StringComparison.OrdinalIgnoreCase) || rest.StartsWith("[jsc", StringComparison.Ordinal)) return site != null ? $"Solving {site}'s check" : "Solving the site's check";
        if (rest.StartsWith("Extracting URL", StringComparison.Ordinal) || rest.Contains("webpage", StringComparison.OrdinalIgnoreCase)) return site != null ? $"Opening {site}" : "Opening the page";
        if (rest.Contains("token", StringComparison.OrdinalIgnoreCase) || rest.Contains("Logging in", StringComparison.OrdinalIgnoreCase)) return "Getting access";
        if (rest.Contains("Downloading", StringComparison.Ordinal)) return "Reading the formats";
        return null;
    }

    static readonly Dictionary<string, string> Sites = new(StringComparer.OrdinalIgnoreCase)
    {
        ["youtube"] = "YouTube", ["tiktok"] = "TikTok", ["instagram"] = "Instagram", ["twitter"] = "X", ["x"] = "X",
        ["reddit"] = "Reddit", ["facebook"] = "Facebook", ["vimeo"] = "Vimeo", ["twitch"] = "Twitch", ["soundcloud"] = "SoundCloud",
        ["dailymotion"] = "Dailymotion", ["bilibili"] = "Bilibili", ["threads"] = "Threads", ["pinterest"] = "Pinterest",
        ["bluesky"] = "Bluesky", ["kick"] = "Kick", ["streamable"] = "Streamable", ["imgur"] = "Imgur", ["tumblr"] = "Tumblr",
        ["snapchat"] = "Snapchat", ["linkedin"] = "LinkedIn", ["rumble"] = "Rumble", ["bandcamp"] = "Bandcamp", ["vk"] = "VK",
    };

    /// <summary>A site's name from yt-dlp's extractor key ("youtube:tab" is YouTube); null for its generic reader.</summary>
    static string SiteName(string key)
    {
        string k = key.Split(':')[0].Trim();
        if (k.Length == 0 || k.Equals("generic", StringComparison.OrdinalIgnoreCase) || k.Contains(' ')) return null;
        if (Sites.TryGetValue(k, out var name)) return name;
        return char.IsLower(k[0]) ? char.ToUpperInvariant(k[0]) + k[1..] : k;
    }

    /// <summary>
    /// The file in <paramref name="reported"/>'s folder written since <paramref name="since"/> whose name matches it
    /// once both are cut down to plain ASCII (what's left of a name whose other characters were garbled); null
    /// if there's none, or more than one.
    /// </summary>
    internal static string Written(string reported, DateTime since)
    {
        try
        {
            string dir = Path.GetDirectoryName(reported);
            if (dir == null || !Directory.Exists(dir)) return null;
            static string Plain(string n) => new string(n.Where(ch => ch is >= ' ' and < (char)127 && ch != '?').ToArray());
            string want = Plain(Path.GetFileName(reported));
            var hits = new DirectoryInfo(dir).GetFiles().Where(f => f.LastWriteTime >= since && Plain(f.Name) == want).ToList();
            return hits.Count == 1 ? hits[0].FullName : null;
        }
        catch { return null; }
    }

    /// <summary>yt-dlp's errors, as a person would say them.</summary>
    public static string Explain(string err)
    {
        string e = Regex.Replace(err, @"^ERROR:\s*(\[[^\]]+\]\s*)?([\w-]+:\s*)?", "").Trim();
        // the site answered, so it isn't the connection: say what it said
        if (e.Contains("HTTP Error 404", StringComparison.OrdinalIgnoreCase)) return "There's nothing at that link (the page wasn't found).";
        if (e.Contains("HTTP Error 403", StringComparison.OrdinalIgnoreCase) || e.Contains("HTTP Error 401", StringComparison.OrdinalIgnoreCase)) return "The site refused the download.";
        if (e.Contains("HTTP Error 429", StringComparison.OrdinalIgnoreCase)) return "The site asked to slow down. Try again in a few minutes.";
        if (e.Contains("Unsupported URL", StringComparison.OrdinalIgnoreCase)) return "That site isn't supported.";
        if (e.Contains("Sign in to confirm", StringComparison.OrdinalIgnoreCase) || e.Contains("not a bot", StringComparison.OrdinalIgnoreCase)) return "The site wants a signed-in browser for this one. Try again later.";
        if (e.Contains("Private video", StringComparison.OrdinalIgnoreCase)) return "That video is private.";
        if (e.Contains("Video unavailable", StringComparison.OrdinalIgnoreCase) || e.Contains("not available", StringComparison.OrdinalIgnoreCase)) return "That video isn't available.";
        if (e.Contains("Unable to download", StringComparison.OrdinalIgnoreCase) || e.Contains("getaddrinfo", StringComparison.OrdinalIgnoreCase) || e.Contains("timed out", StringComparison.OrdinalIgnoreCase)) return "Couldn't reach the site. Check your connection.";
        if (e.Contains("No space left", StringComparison.OrdinalIgnoreCase)) return "The disk is full.";
        return e.Length > 160 ? e[..160] + "…" : e;
    }

    static double Num(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : -1;

    /// <summary>FFmpeg's arguments for a conversion (each its own argument). Compress ("small") is per kind: a smaller
    /// MP4 for a video, a 96 kbps MP3 for audio, fewer colors and frames for a GIF.</summary>
    public static List<string> FfmpegArgs(string input, string output, string format, string kind = null)
    {
        kind ??= Convertible.KindOf(input);
        var a = new List<string> { "-hide_banner", "-nostdin", "-y", "-progress", "pipe:1", "-nostats", "-i", input };
        if (format == "small" && kind == "audio") format = "mp3-96";
        if (format == "small" && kind == "gif") format = "gif-small";
        a.AddRange(format switch
        {
            "mp3" => new[] { "-vn", "-c:a", "libmp3lame", "-q:a", "2" },
            "mp3-96" => new[] { "-vn", "-c:a", "libmp3lame", "-b:a", "96k" },
            "flac" => new[] { "-vn", "-c:a", "flac" },
            "webp" => new[] { "-frames:v", "1", "-c:v", "libwebp", "-quality", "82" },
            // 64 colors, a lighter dither and only the changed part of each frame: a quarter smaller than 128 colors
            "gif-small" => new[] { "-vf", "fps=10,scale='min(480,iw)':-2:flags=lanczos,split[a][b];[a]palettegen=max_colors=64:stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=5:diff_mode=rectangle", "-loop", "0" },
            "m4a" => new[] { "-vn", "-c:a", "aac", "-b:a", "192k" },
            "wav" => new[] { "-vn", "-c:a", "pcm_s16le" },
            // a GIF's frames are BGRA, which VP9 won't take: 4:2:0 like any video
            "webm" => new[] { "-c:v", "libvpx-vp9", "-crf", "32", "-b:v", "0", "-row-mt", "1", "-pix_fmt", "yuv420p", "-c:a", "libopus", "-b:a", "128k" },
            // full colors in a GIF: a palette made for this clip, dithered, so gradients don't band
            "gif" => new[] { "-vf", "fps=15,scale='min(640,iw)':-2:flags=lanczos,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=sierra2_4a", "-loop", "0" },
            "small" => new[] { "-c:v", "libx264", "-preset", "medium", "-crf", "28", "-vf", "scale='min(1280,iw)':-2", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "96k", "-movflags", "+faststart" },
            // even sides (H.264 needs them; a GIF often has odd ones)
            _ => new[] { "-c:v", "libx264", "-preset", "medium", "-crf", "20", "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "160k", "-movflags", "+faststart" },
        });
        a.Add(output);
        return a;
    }

    public static string Extension(string format, string source = null) => Convertible.Extension(format, Convertible.KindOf(source ?? ".mp4"));

    /// <summary>A name in the folder that isn't taken: "clip.mp3", then "clip (2).mp3".</summary>
    public static string Unique(string dir, string stem, string ext)
    {
        string p = Path.Combine(dir, stem + ext);
        for (int i = 2; File.Exists(p); i++) p = Path.Combine(dir, $"{stem} ({i}){ext}");
        return p;
    }

    async Task<string> ConvertAsync(DownloadJob job, string dest)
    {
        string stem = Path.GetFileNameWithoutExtension(job.Source) + (job.Format == "small" ? " (compressed)" : "");
        string ext = Extension(job.Format, job.Source);
        string final = Unique(dest, stem, ext);
        string work = Path.Combine(TempDir, job.Id + ext);
        double duration = 0;
        string last = null;
        job.Stage = Doing(job.Format);
        var p = Start(job, tools.PathOf("ffmpeg"), FfmpegArgs(job.Source, work, job.Format));
        p.Line += line =>
        {
            var m = Regex.Match(line, @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
            if (m.Success && duration == 0) duration = int.Parse(m.Groups[1].Value) * 3600 + int.Parse(m.Groups[2].Value) * 60 + double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            else if (line.StartsWith("out_time_us=") && duration > 0 && long.TryParse(line[12..], out long us)) { job.Progress = Math.Clamp(us / 1e6 / duration, 0, 0.99); Changed0(); }
            else if (line.StartsWith("speed=") && Num(line[6..].TrimEnd('x')) is var sp && sp > 0 && duration > 0) job.Eta = Math.Max(0, (1 - job.Progress) * duration / sp);
            else if (!line.Contains('=') && line.Trim().Length > 0) last = line.Trim();
        };
        int code = await p.Exit.ConfigureAwait(false);
        if (job.State == "cancelled") { try { File.Delete(work); } catch { } return null; }
        if (code != 0) { try { File.Delete(work); } catch { } throw new JobFailed(last != null && last.Length < 200 ? "FFmpeg: " + last : $"FFmpeg stopped (code {code})."); }
        NotBigger(job, work);
        File.Move(work, final);
        return final;
    }

    /// <summary>A picture or a ZIP, done in this process: written to the work folder, then moved into place, so a
    /// canceled or failed one leaves nothing half-written where you'd look.</summary>
    string HereAsync(DownloadJob job, string dest)
    {
        job.Stage = Doing(job.Format); Changed0();
        string ext = job.Format == "zip" ? ".zip" : Extension(job.Format, job.Source);
        string stem = job.Format == "zip" ? (job.Sources.Count > 1 ? Path.GetFileNameWithoutExtension(Path.TrimEndingDirectorySeparator(job.Sources[0])) + " and more" : Path.GetFileNameWithoutExtension(Path.TrimEndingDirectorySeparator(job.Source)))
            : Path.GetFileNameWithoutExtension(job.Source) + (job.Format == "small" ? " (compressed)" : "");
        string work = Path.Combine(TempDir, job.Id + ext);
        try
        {
            if (job.Format == "zip") Convertible.Zip(job.Sources.Count > 0 ? job.Sources : new List<string> { job.Source }, work, f => { job.Progress = Math.Min(0.99, f); Changed0(); }, () => job.State == "cancelled");
            else
            {
                if (!File.Exists(job.Source)) throw new JobFailed("That file isn't there any more.");
                Convertible.ConvertPicture(job.Source, work, job.Format);
            }
        }
        catch (JobFailed) { try { File.Delete(work); } catch { } throw; }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            try { File.Delete(work); } catch { }
            throw new JobFailed(ex is InvalidOperationException ? ex.Message : "Couldn't write it: " + ex.Message);
        }
        if (job.State == "cancelled") { try { File.Delete(work); } catch { } return null; }
        NotBigger(job, work);
        string final = Unique(dest, stem, ext);
        File.Move(work, final);
        return final;
    }

    /// <summary>
    /// Compress that came out no smaller (a flat screenshot as a JPG, a GIF that was already lean) isn't kept: a
    /// "compressed" file bigger than its original would only mislead. It fails saying so.
    /// </summary>
    static void NotBigger(DownloadJob job, string work)
    {
        if (job.Format != "small" || job.SourceBytes <= 0 || !File.Exists(work) || new FileInfo(work).Length < job.SourceBytes) return;
        try { File.Delete(work); } catch { }
        throw new JobFailed("It's already as small as it gets: compressed, it came out no smaller.");
    }

    IJobProcess Start(DownloadJob job, string exe, IReadOnlyList<string> args)
    {
        var p = Run(exe, args);
        lock (gate)
        {
            running[job.Id] = p;
            if (job.State == "cancelled") { try { p.Kill(); } catch { } }
        }
        return p;
    }

    void CleanTemp()
    {
        try { foreach (var f in Directory.EnumerateFiles(TempDir)) if (DateTime.Now - File.GetLastWriteTime(f) > TimeSpan.FromSeconds(2)) File.Delete(f); } catch { }
    }

    // ---- a browser's downloads (BrowserDownloads), shown alongside -----------------------------------

    public DownloadJob AddBrowser(string partial, string title)
    {
        var j = new DownloadJob { Kind = "browser", Source = partial, Title = title, State = "running", Stage = "Downloading", Format = "" };
        lock (gate) Jobs.Insert(0, j);
        Ui.Post(() => Changed?.Invoke());
        return j;
    }

    public void UpdateBrowser(DownloadJob j, string title, long bytes)
    {
        j.Title = title; j.Bytes = bytes;
        j.Stage = bytes > 0 ? Isola.Island.DashboardPage.Size(bytes) + " so far" : "Downloading";
        Changed0();
    }

    public void FinishBrowser(DownloadJob j, string file)
    {
        lock (gate) { j.State = "done"; j.Stage = "Done"; j.Progress = 1; j.Output = file; j.Title = Path.GetFileName(file); j.Finished = DateTime.Now; while (Jobs.Count > MaxHistory) { int last = Jobs.FindLastIndex(x => !x.Active); if (last < 0) break; Jobs.RemoveAt(last); } }
        Save();
        Ui.Post(() => { Changed?.Invoke(); Finished?.Invoke(j); });
    }

    /// <summary>Canceled, stalled, or the setting turned off: off the list, with no notice and no history.</summary>
    public void DropBrowser(DownloadJob j)
    {
        lock (gate) Jobs.Remove(j);
        Ui.Post(() => Changed?.Invoke());
    }

    long lastChanged;
    void Changed0()
    {
        // the island redraws a progress bar at most every 50 ms, however chatty the tool
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref lastChanged) < 50) return;
        Interlocked.Exchange(ref lastChanged, now);
        Ui.Post(() => Changed?.Invoke());
    }

    void Save()
    {
        try
        {
            string json;
            lock (gate) json = JsonSerializer.Serialize(Jobs, DownloadsJson.Default.ListDownloadJob);
            Isola.Shared.Vault.WriteText(file, json);
        }
        catch (Exception ex) { Log.W("downloads", "history save failed: " + ex.Message); }
        Ui.Post(() => Changed?.Invoke());
    }
}

/// <summary>A real program, its output and errors read a line at a time, ended with everything it started.</summary>
sealed class RealProcess : IJobProcess
{
    readonly Process p;
    public event Action<string> Line;
    public Task<int> Exit { get; }
    RealProcess(Process p, Task<int> exit) { this.p = p; Exit = exit; }

    public static IJobProcess Start(string exe, IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (var a in args) psi.ArgumentList.Add(a);
        // yt-dlp speaks UTF-8 when asked, so titles in any language come through whole
        psi.Environment["PYTHONIOENCODING"] = "utf-8"; psi.Environment["PYTHONUTF8"] = "1";
        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        RealProcess rp = null;
        proc.OutputDataReceived += (_, e) => { if (e.Data != null) rp?.Line?.Invoke(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) rp?.Line?.Invoke(e.Data); };
        proc.Start();
        try { proc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }   // the computer stays responsive while FFmpeg works
        // Waited for apart from the output callbacks: WaitForExit inside one waits
        // for the reader that's calling it, and the job hung at "Finishing" with
        // its file already saved. WaitForExitAsync also waits for the last line.
        var exit = Task.Run(async () => { await proc.WaitForExitAsync().ConfigureAwait(false); return proc.ExitCode; });
        rp = new RealProcess(proc, exit);
        proc.BeginOutputReadLine(); proc.BeginErrorReadLine();
        return rp;
    }

    public void Kill() { try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { } }
}

/// <summary>The user's known folders.</summary>
public static partial class KnownFolders
{
    [System.Runtime.InteropServices.LibraryImport("shell32.dll")]
    private static partial int SHGetKnownFolderPath(in Guid id, uint flags, nint token, out nint path);
    static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>The Downloads folder, wherever it's been moved to (falls back to the one in the user's folder).</summary>
    public static string Downloads
    {
        get
        {
            try
            {
                if (SHGetKnownFolderPath(DownloadsId, 0, 0, out nint p) == 0)
                {
                    string s = System.Runtime.InteropServices.Marshal.PtrToStringUni(p);
                    System.Runtime.InteropServices.Marshal.FreeCoTaskMem(p);
                    if (!string.IsNullOrEmpty(s)) return s;
                }
            }
            catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }
}

[JsonSerializable(typeof(List<DownloadJob>))]
internal partial class DownloadsJson : JsonSerializerContext { }
