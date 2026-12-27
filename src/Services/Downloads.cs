using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Isola.App;

namespace Isola.Services;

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
    /// <summary>What it was reading has stopped: 0 at once, not the last few seconds' average.</summary>
    public void Stop() { lock (gate) { samples.Clear(); shown = 0; } }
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

/// <summary>One download or conversion, from the moment it's asked for to its file (or its error).</summary>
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
    /// <summary>Nothing is coming in any more (its files are being joined, the connection went).</summary>
    public void StopSpeed() { speed = 0; eta = -1; speedSteady.Stop(); }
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

    /// <summary>How many more files the link held than the one named here (a playlist, a post with several videos).</summary>
    public int More { get; set; }
    /// <summary>Started together with others (many files converted at once): they're announced once, when the last is through.</summary>
    public string Batch { get; set; } = "";
    /// <summary>
    /// When the PC it's downloading on was started (minutes), while what has come down may not all be on the disk; 0 once it is.
    /// </summary>
    public long Boot { get; set; }
    /// <summary>And which of Windows' startups that was: a PC that keeps going down can come back within the same minutes.</summary>
    public int BootNo { get; set; }
    /// <summary>The PC went down on it: its parts can have the right size and nothing in them, so it starts over.</summary>
    [JsonIgnore] public bool Damaged;
    /// <summary>How many times Isola closed before it finished: it's picked up again, but not for ever.</summary>
    public int Restarts { get; set; }
    /// <summary>The connection went: it goes on by itself when there's one again.</summary>
    [JsonIgnore] public bool Offline { get; set; }
    [JsonIgnore] internal int Drops;

    [JsonIgnore] public bool Active => State is "queued" or "starting" or "running";
    [JsonIgnore] public string Label => Title.Length > 0 ? Title : Kind == "convert" ? Path.GetFileName(Source) : LinkName(Source);
    /// <summary>A link as a name, until the video's own is known: its file's name, or the address without its https://www.
    /// and its %20s.</summary>
    internal static string LinkName(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var u)) return link;
        string file = Uri.UnescapeDataString(u.Segments.Length > 0 ? u.Segments[^1] : "");
        if (Path.GetExtension(file).Length is > 2 and < 6) return file;
        string host = u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
        return host + Uri.UnescapeDataString(u.PathAndQuery).TrimEnd('/');
    }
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
/// Downloads (yt-dlp) and conversions (FFmpeg), each with its progress, and a
/// history of the last hundred. Downloads, conversions, pictures and ZIPs each
/// have their own turn (<see cref="Lane"/>), so a picture never waits behind a
/// long video. Every job works in a folder of its own and its file is moved
/// where it belongs at the end, under a name that's free: jobs can't take each
/// other's files, and one that was interrupted (Isola updated or closed, the
/// connection went) goes on from what it had. Finished files go to the
/// Downloads folder, a folder of your choice, or the shelf (Settings ->
/// Downloads). Nothing here ever runs a program but the three in
/// DownloadTools, and every argument is passed as its own argument, never
/// through a shell, so a link or a file name can't become a command.
/// </summary>
public sealed class Downloads
{
    /// <summary>How many downloads go at once; the rest wait their turn.</summary>
    public const int MaxRunning = 3;
    public const int MaxHistory = 100;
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
    /// <summary>The last of the files started together is through: all of them, for one notice.</summary>
    public event Action<IReadOnlyList<DownloadJob>> BatchFinished;
    /// <summary>What FFmpeg says about a file (its streams), asked before converting it. Tests answer for it.</summary>
    public Func<string, CancellationToken, Task<string>> Describe;
    /// <summary>Whether Windows has a way to the internet.</summary>
    public Func<bool> Online = HasInternet;

    /// <summary>A job being worked on: how to stop it, and the program doing it.</summary>
    sealed class Work { public readonly CancellationTokenSource Stop = new(); public IJobProcess Process; public readonly List<string> Placed = new(); }
    readonly Dictionary<string, Work> running = new();
    readonly Dictionary<string, List<DownloadJob>> batches = new();
    readonly object gate = new();
    bool held, closing;

    public Downloads(string historyFile, DownloadTools tools)
    {
        file = historyFile; this.tools = tools;
        string home = Path.GetDirectoryName(historyFile)!;
        TempDir = Path.Combine(home, "download-temp");
        ShelfDir = Path.Combine(home, "shelf", "downloads");
        Describe = DescribeAsync;
        try { if (LaterFile.Read(file) is { } text) Jobs = JsonSerializer.Deserialize(text, DownloadsJson.Default.ListDownloadJob) ?? new(); }
        catch (Exception ex) { Log.W("downloads", "history unreadable: " + ex.Message); }
        foreach (var j in Jobs) if (j.Boot != 0 && (Math.Abs(j.Boot - BootTime()) > 2 || j.BootNo != BootNo())) { j.Damaged = true; j.Boot = 0; }
        // a browser's downloads are the browser's: seen again if they're still going
        Jobs.RemoveAll(j => j.Kind == "browser" && j.Active);
        // anything that was going when Isola last closed (an update, a restart, a power cut) is picked up again once
        // Isola is up (Resume). One Isola keeps closing on isn't: it may be why
        foreach (var j in Jobs.Where(j => j.Active))
        {
            if (++j.Restarts > MaxRestarts) { j.State = "failed"; j.Stage = "Failed"; j.Error = "Isola closed before it finished"; j.Finished ??= DateTime.Now; continue; }
            j.State = "queued"; j.Stage = "Waiting"; j.Progress = 0; held = true;
        }
        foreach (var b in Jobs.Where(j => j.Batch.Length > 0).GroupBy(j => j.Batch).Where(b => b.Any(j => j.Active))) batches[b.Key] = b.ToList();
        tools.InUse = () => { lock (gate) return Jobs.Any(j => j.State is "running" && j.Kind != "browser" && Lane(j) is "download" or "media"); };
    }
    internal const int MaxRestarts = 3;
    internal static Func<long> BootTime = () => (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Environment.TickCount64) / 60000;
    /// <summary>How many times Windows has started: BootId in the page it shares with every program (KUSER_SHARED_DATA), since Windows 10 1607.</summary>
    internal static Func<int> BootNo = () => System.Runtime.InteropServices.Marshal.ReadInt32(0x7FFE0000 + 0x2C4);

    /// <summary>Isola is up: what it was doing when it last closed goes on, and work folders nothing needs any more go.</summary>
    public void Resume()
    {
        int n = ActiveCount;
        if (n > 0) Log.I("downloads", $"picking up {n} from last time");
        held = false;
        HashSet<string> keep;
        lock (gate) keep = Jobs.Where(j => j.Active || j.State == "failed" && DateTime.Now - (j.Finished ?? j.Started) < TimeSpan.FromDays(3)).Select(j => j.Id).ToHashSet();
        Task.Run(() =>
        {
            try
            {
                if (!Directory.Exists(TempDir)) return;
                foreach (var d in Directory.EnumerateDirectories(TempDir)) if (!keep.Contains(Path.GetFileName(d))) Clear(d);
                foreach (var f in Directory.EnumerateFiles(TempDir)) File.Delete(f);
            }
            catch (Exception ex) { Log.D("downloads", "work folder: " + ex.Message); }
        });
        Pump();
    }

    /// <summary>Isola is closing: the programs stop, and the jobs stay as they are to be picked up next time.</summary>
    public void Close()
    {
        List<Work> all;
        lock (gate) { if (closing) return; closing = true; all = running.Values.ToList(); }
        foreach (var w in all) { try { w.Stop.Cancel(); w.Process?.Kill(); } catch { } }
        // what came down is worth going on from only once it's on the disk itself; not in time, it starts over
        List<DownloadJob> part;
        lock (gate) part = Jobs.Where(j => j.Boot != 0).ToList();
        if (part.Count > 0 && Task.Run(() => part.All(j => Isola.Shared.SafeFile.FolderToDisk(WorkOf(j)))) is var t && t.Wait(2000) && t.Result) foreach (var j in part) j.Boot = 0;
        Save();
    }

    static bool HasInternet()
    {
        try { return Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile()?.GetNetworkConnectivityLevel() == Windows.Networking.Connectivity.NetworkConnectivityLevel.InternetAccess; }
        catch { return true; }
    }

    /// <summary>Whether something queued or going is made from this file.</summary>
    public bool Uses(string file) { lock (gate) return Jobs.Any(j => j.Active && (string.Equals(j.Source, file, StringComparison.OrdinalIgnoreCase) || j.Sources.Contains(file, StringComparer.OrdinalIgnoreCase))); }
    public int ActiveCount { get { lock (gate) return Jobs.Count(j => j.Active); } }
    /// <summary>The one the island speaks for: one that's coming down before one still being looked up, which said
    /// "Finding the video" while others were half done.</summary>
    public DownloadJob Current { get { lock (gate) return Jobs.FirstOrDefault(j => j.State == "running" && j.Progress > 0.001) ?? Jobs.FirstOrDefault(j => j.State == "running") ?? Jobs.FirstOrDefault(j => j.Active); } }
    /// <summary>Something of Isola's own is being downloaded or converted right now (the PC shouldn't go to sleep on it).</summary>
    public bool Working { get { lock (gate) return Jobs.Any(j => j.State is "starting" or "running" && j.Kind != "browser"); } }
    /// <summary>Everything going at once, in bytes a second.</summary>
    public double ShownSpeed { get { lock (gate) return Jobs.Where(j => j.State == "running").Sum(j => j.ShownSpeed); } }
    /// <summary>The overall progress of what's going, 0..1: files already through since it all began count too, or the
    /// ring jumped back each time one of many finished.</summary>
    public double Overall
    {
        get
        {
            lock (gate)
            {
                var a = Jobs.Where(j => j.Kind != "browser" && (j.Active || j.State == "done" && j.Finished >= busySince)).ToList();
                return a.Count == 0 ? 1 : a.Average(j => j.State == "done" ? 1 : j.Progress);
            }
        }
    }
    DateTime busySince = DateTime.Now;

    /// <summary>A tab's list, in the order people look: what's going, then what waits (the next one first), then what's
    /// finished, the latest first.</summary>
    public List<DownloadJob> Listed(bool conversions)
    {
        lock (gate)
            return Jobs.Select((j, i) => (j, i)).Where(x => x.j.IsConversion == conversions)
                .OrderBy(x => x.j.State is "starting" or "running" ? 0 : x.j.Active ? 1 : 2)
                .ThenBy(x => x.j.Active ? -x.i : 0)
                .ThenByDescending(x => x.j.Active ? DateTime.MinValue : x.j.Finished ?? x.j.Started)
                .Select(x => x.j).ToList();
    }

    // ---- asking ---------------------------------------------------------------------------------------

    static readonly Regex Http = new(@"^https?://[^\s/$.?#][^\s]*$", RegexOptions.IgnoreCase);
    /// <summary>Whether yt-dlp should be given this: an http(s) link, nothing else (no file:, no options).</summary>
    public static bool IsLink(string s) => s != null && s.Length < 4000 && Http.IsMatch(s.Trim()) && Uri.TryCreate(s.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https";

    static readonly Regex Bare = new(@"^(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,}(?::\d+)?/\S+$", RegexOptions.IgnoreCase);
    static readonly char[] Around = { '<', '>', '"', '\'', '(', ')', '[', ']', ',', ';', '\u201c', '\u201d' };

    /// <summary>
    /// The links in whatever was pasted: one, several (one a line, or with words around them, as copied from a chat),
    /// or one without its https:// ("youtube.com/watch?v=..."). Each once, in order.
    /// </summary>
    public static List<string> Links(string text)
    {
        var found = new List<string>();
        foreach (var raw in (text ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
        {
            string s = raw.Trim(Around);
            // a bracket or a quote stuck to the front ("(https://...")
            if (!IsLink(s)) { if (!Bare.IsMatch(s) || !IsLink("https://" + s)) continue; s = "https://" + s; }
            if (!found.Contains(s)) found.Add(s);
        }
        return found;
    }

    public DownloadJob Download(string url, bool audio) => Download(new[] { url }, audio)[0];

    /// <summary>One download a link. A link that's already downloading that way is that download, not a second one.</summary>
    public List<DownloadJob> Download(IReadOnlyList<string> urls, bool audio)
    {
        var links = urls.Select(u => u?.Trim() ?? "").ToList();
        if (links.Count == 0 || links.Any(u => !IsLink(u))) throw new ArgumentException("That isn't a link Isola can download from.");
        var cfg = Cfg();
        var all = new List<DownloadJob>(); var fresh = new List<DownloadJob>();
        foreach (var url in links)
        {
            string kind = audio ? "audio" : "video", format = audio ? cfg.DownloadAudioFormat : cfg.DownloadContainer;
            var job = Going(j => j.Kind == kind && j.Source == url && j.Format == format);
            if (job == null) fresh.Add(job = new DownloadJob { Kind = kind, Source = url, Format = format, ToShelf = cfg.DownloadTo == "shelf" });
            all.Add(job);
        }
        Add(fresh);
        return all;
    }

    DownloadJob Going(Func<DownloadJob, bool> same) { lock (gate) return Jobs.FirstOrDefault(j => j.Active && same(j)); }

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
        if (!j.IsConversion || j.State != "done" || j.SourceBytes <= 0 || FileFacts.Of(j.Output) is not { Exists: true, Size: > 0 } f) return null;
        double r = 1 - (double)f.Size / j.SourceBytes;
        return r >= 0.1 ? $"{r * 100:0}% smaller" : null;
    }
    /// <summary>What a conversion job is doing, as its row says it: "Converting to MP3", "Compressing", "Zipping".</summary>
    public static string Doing(string format) => format switch { "small" => "Compressing", "zip" => "Zipping", _ => "Converting to " + FormatName(format) };

    public DownloadJob Convert(string path, string format) => format == "zip" ? Zip(new[] { path }) : Convert(new[] { path }, format)[0];

    /// <summary>
    /// One conversion a file. All of them are looked at before any starts: a file that went missing used to stop the
    /// rest half way, with the first ones already going. Files that are gone are left out; if none is left, it throws.
    /// </summary>
    public List<DownloadJob> Convert(IReadOnlyList<string> paths, string format)
    {
        var there = paths.Where(File.Exists).ToList();
        if (there.Count == 0) throw new ArgumentException(paths.Count > 1 ? "Those files aren't there any more." : "That file isn't there any more.");
        foreach (var path in there)
        {
            if (Convertible.KindOf(path) == "other") throw new ArgumentException("Only videos, audio, GIFs and pictures can be converted. Any file can go in a ZIP.");
            if (!FormatsFor(path).Contains(format)) throw new ArgumentException($"{Path.GetFileName(path)} can't become {FormatName(format)}.");
        }
        var all = new List<DownloadJob>(); var fresh = new List<DownloadJob>();
        bool shelf = Cfg().DownloadTo == "shelf";
        foreach (var path in there.Select(Path.GetFullPath))
        {
            var job = Going(j => j.IsConversion && j.Format == format && string.Equals(j.Source, path, StringComparison.OrdinalIgnoreCase));
            if (job == null) fresh.Add(job = new DownloadJob { Kind = "convert", Source = path, Format = format, Title = Path.GetFileNameWithoutExtension(path), ToShelf = shelf, SourceBytes = new FileInfo(path).Length });
            all.Add(job);
        }
        Add(fresh);
        return all;
    }

    /// <summary>What a file or folder is called, its extension aside (a folder has none: "Trip v1.2" is all name).</summary>
    static string StemOf(string path) => Directory.Exists(path) ? Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) : Path.GetFileNameWithoutExtension(path);

    /// <summary>Files and folders into one ZIP, named after the only one or the first ("Photos and 3 more").</summary>
    public DownloadJob Zip(IReadOnlyList<string> paths)
    {
        var there = paths.Where(p => File.Exists(p) || Directory.Exists(p)).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (there.Count == 0) throw new ArgumentException("Those files aren't there any more.");
        string first = StemOf(there[0]);
        if (first.Length == 0) first = "Files";   // a whole drive has no name
        var job = new DownloadJob
        {
            Kind = "convert", Format = "zip", Source = there[0], Sources = there,
            Title = there.Count == 1 ? first : $"{first} and {there.Count - 1} more",
            ToShelf = Cfg().DownloadTo == "shelf",
            SourceBytes = there.Sum(p => File.Exists(p) ? new FileInfo(p).Length : 0),
        };
        Add(new[] { job });
        return job;
    }

    void Add(IReadOnlyList<DownloadJob> jobs)
    {
        if (jobs.Count == 0) return;
        lock (gate)
        {
            if (!Jobs.Any(j => j.Active)) busySince = DateTime.Now;
            if (jobs.Count > 1)
            {
                string batch = jobs[0].Id;
                foreach (var j in jobs) j.Batch = batch;
                batches[batch] = jobs.ToList();
            }
            foreach (var j in jobs) Jobs.Insert(0, j);
            Trim();
        }
        Log.I("downloads", jobs.Count == 1 ? $"{jobs[0].Kind} {jobs[0].Format} queued" : $"{jobs.Count} queued: {jobs[0].Kind} {jobs[0].Format}");
        held = false;
        Save(); Pump();
    }

    void Trim() { while (Jobs.Count > MaxHistory) { int last = Jobs.FindLastIndex(j => !j.Active); if (last < 0) break; Jobs.RemoveAt(last); } }

    public void Cancel(DownloadJob job)
    {
        if (!Stop(job)) return;
        Save(); Pump(); Settled(job);
    }

    bool Stop(DownloadJob job)
    {
        Work w;
        lock (gate)
        {
            if (!job.Active) return false;
            job.State = "cancelled"; job.Stage = "Canceled"; job.Finished = DateTime.Now; job.Offline = false;
            running.TryGetValue(job.Id, out w);
            w?.Stop.Cancel();
        }
        try { w?.Process?.Kill(); } catch { }
        // a download's parts stay a while, so Try again goes on from them; then they're only taking up room
        // (one that was being worked on is cleaned up as its program ends: RunAsync)
        if (job.IsConversion) { if (w == null) Task.Run(() => Clear(WorkOf(job))); }
        else Ui.Post(() => Ui.After(KeepPartsFor, () => { if (job.State == "cancelled") Task.Run(() => Clear(WorkOf(job))); }));
        return true;
    }
    internal const double KeepPartsFor = 600;

    /// <summary>Stops everything on one tab.</summary>
    public void CancelAll(bool conversions)
    {
        List<DownloadJob> all;
        lock (gate) all = Jobs.Where(j => j.Active && j.Kind != "browser" && j.IsConversion == conversions).ToList();
        foreach (var j in all) Stop(j);
        Save(); Pump();
        foreach (var j in all) Settled(j);
    }

    /// <summary>
    /// Again, in the same row: a download with what Settings says now, going on from the parts it had; a conversion
    /// from its files. If those are gone it says so and stays as it was.
    /// </summary>
    public DownloadJob Retry(DownloadJob job)
    {
        if (job.Active) return job;
        if (job.IsConversion && !(job.Sources.Count > 0 ? job.Sources : new List<string> { job.Source }).Any(p => File.Exists(p) || Directory.Exists(p)))
        {
            lock (gate) { job.State = "failed"; job.Stage = "Failed"; job.Error = job.Sources.Count > 1 ? "Those files aren't there any more." : "That file isn't there any more."; job.Finished = DateTime.Now; }
            Save();
            return job;
        }
        lock (gate)
        {
            var cfg = Cfg();
            if (!Jobs.Any(j => j.Active)) busySince = DateTime.Now;
            if (!job.IsConversion) job.Format = job.Kind == "audio" ? cfg.DownloadAudioFormat : cfg.DownloadContainer;
            job.ToShelf = cfg.DownloadTo == "shelf";
            job.State = "queued"; job.Stage = "Waiting"; job.Error = ""; job.Progress = 0; job.Finished = null; job.Started = DateTime.Now;
            job.Output = ""; job.OutputBytes = 0; job.More = 0; job.Height = 0; job.Batch = ""; job.Restarts = 0; job.Drops = 0;
            Jobs.Remove(job); Jobs.Insert(0, job);
        }
        Log.I("downloads", $"{job.Kind} {job.Format} again");
        held = false;
        Save(); Pump();
        return job;
    }

    public void Remove(DownloadJob job)
    {
        bool going = Stop(job);
        lock (gate) Jobs.Remove(job);
        Task.Run(() => Clear(WorkOf(job)));
        Save(); Pump();
        // the last one its group was waiting for; one that was through has had its notice (it came again, with its sound)
        if (going) Settled(job);
    }

    /// <summary>Forgets finished jobs: all, or only downloads ("download") or only conversions ("convert"), as each
    /// tab clears its own list.</summary>
    public void ClearHistory(string kind = null)
    {
        List<DownloadJob> gone;
        lock (gate)
        {
            gone = Jobs.Where(j => !j.Active && (kind == null || (kind == "convert") == j.IsConversion)).ToList();
            Jobs.RemoveAll(gone.Contains);
        }
        Task.Run(() => { foreach (var j in gone) if (j.State != "done") Clear(WorkOf(j)); });
        Save();
    }

    // ---- running ------------------------------------------------------------------------------------

    /// <summary>
    /// Whose turn a job waits for: downloads (the connection), conversions with FFmpeg (the processor), pictures and
    /// ZIPs. They used to share two places, so a picture that takes a second waited out two long videos.
    /// </summary>
    internal static string Lane(DownloadJob j) => j.Kind != "convert" ? "download" : j.Format == "zip" ? "zip"
        : Convertible.InProcess(j.Format, Convertible.KindOf(j.Source)) ? "picture" : "media";
    static int Room(string lane) => lane switch { "download" => MaxRunning, "zip" => 1, _ => 2 };

    // a browser's downloads aren't the tools': they don't take a place
    internal int FreeSlots { get { lock (gate) return Free("download"); } }
    int Free(string lane) => Room(lane) - Jobs.Count(j => j.State is "starting" or "running" && j.Kind != "browser" && Lane(j) == lane);

    void Pump()
    {
        var start = new List<(DownloadJob, Work)>();
        lock (gate)
        {
            if (held || closing) return;
            // one just canceled and asked for again waits for its old program to be gone: they'd share a folder
            foreach (var lane in Jobs.Where(j => j.State == "queued" && !j.Offline && !running.ContainsKey(j.Id)).Reverse().GroupBy(Lane).ToList())
                foreach (var j in lane.Take(Math.Max(0, Free(lane.Key))).ToList())
                {
                    j.State = "starting"; j.Stage = "Starting";
                    start.Add((j, running[j.Id] = new Work()));
                }
        }
        foreach (var (j, w) in start) _ = RunAsync(j, w);
    }

    async Task RunAsync(DownloadJob job, Work w)
    {
        var stop = w.Stop.Token;
        bool settled = false;
        try
        {
            string lane = Lane(job);
            // pictures and ZIPs are done here, with nothing to fetch; a conversion needs FFmpeg alone
            if (lane == "download" && !tools.Ready || lane == "media" && !tools.Has(Ffmpeg))
            {
                job.Stage = lane == "media" ? "Getting FFmpeg (once, about 100 MB)" : "Getting the download tools (once, about 130 MB)"; Changed0();
                if (!await (lane == "media" ? tools.EnsureAsync("ffmpeg") : tools.CheckAsync(true)).WaitAsync(stop).ConfigureAwait(false)) throw new JobFailed(tools.Status) { Connection = !Online() };
            }
            stop.ThrowIfCancellationRequested();
            string work = WorkOf(job);
            if (job.Damaged) { Log.I("downloads", "the PC went down on this one: starting it over"); Clear(work); job.Damaged = false; }
            Directory.CreateDirectory(work);
            lock (gate) { stop.ThrowIfCancellationRequested(); job.State = "running"; if (lane == "download") { job.Boot = BootTime(); job.BootNo = BootNo(); } }
            Save();
            string output = lane == "download" ? await DownloadAsync(job, w, work).ConfigureAwait(false)
                : lane == "media" ? await ConvertAsync(job, w, work).ConfigureAwait(false) : await Task.Run(() => Here(job, work, stop), stop).ConfigureAwait(false);
            long size = new FileInfo(output).Length;
            lock (gate)
            {
                // canceled as the last file was being put in place
                if (stop.IsCancellationRequested) { if (!closing) { try { File.Delete(output); } catch { } } stop.ThrowIfCancellationRequested(); }
                job.Output = output; job.OutputBytes = size; job.Progress = 1; job.State = "done"; job.Stage = "Done"; job.Finished = DateTime.Now;
            }
            settled = true;
            FileFacts.Forget(output);
            if (job.ToShelf && Shelf != null) { var kept = w.Placed.Count > 0 ? w.Placed.ToArray() : new[] { output }; Ui.Post(() => Shelf.Add(kept)); }
            Log.I("downloads", $"{job.Kind} done ({size / 1024} KB)");
        }
        catch (Exception ex)
        {
            lock (gate)
                if (!stop.IsCancellationRequested)
                {
                    if (ex is JobFailed { Connection: true } && WaitForConnection(job)) Log.I("downloads", $"{job.Kind} waits for the connection");
                    else
                    {
                        settled = true;
                        job.State = "failed"; job.Finished = DateTime.Now;
                        job.Error = ex is JobFailed ? ex.Message : InWords(ex);
                        job.Stage = "Failed";
                        Log.W("downloads", $"{job.Kind} failed: {(ex is JobFailed ? ex.Message : ex.GetType().Name + ": " + ex.Message)}");
                    }
                }
        }
        // nothing of a finished or canceled conversion is worth keeping; a download's parts are, to go on from
        if (job.State == "done" || job.IsConversion && job.State is "cancelled" or "failed") Clear(WorkOf(job));
        // its parts are for going on from later: on the disk first
        else if (!closing && job.Boot != 0) Isola.Shared.SafeFile.FolderToDisk(WorkOf(job));
        lock (gate) { running.Remove(job.Id); if (!closing) job.Boot = 0; }
        Save();
        if (settled) Settled(job);
        Pump();
    }

    static readonly DownloadTools.Tool Ffmpeg = DownloadTools.All.First(t => t.Id == "ffmpeg");

    /// <summary>One is through (done, failed or canceled): its notice, or its batch's once the last is.</summary>
    void Settled(DownloadJob job)
    {
        List<DownloadJob> batch = null;
        if (job.Batch.Length > 0)
            lock (gate)
            {
                if (!batches.TryGetValue(job.Batch, out batch)) return;
                if (batch.Any(j => j.Active)) return;
                batches.Remove(job.Batch);
            }
        if (batch != null) { if (batch.Any(j => j.State is "done" or "failed")) Ui.Post(() => BatchFinished?.Invoke(batch)); }
        else if (job.State is "done" or "failed") Ui.Post(() => Finished?.Invoke(job));
    }

    /// <summary>
    /// The connection went while it downloaded (or before it could start): it waits and goes on by itself. Only when
    /// Windows says there's no internet, or the download had been coming along: a site that isn't there is an error.
    /// </summary>
    bool WaitForConnection(DownloadJob job)
    {
        if (Online() && (job.Progress <= 0.001 || ++job.Drops > MaxDrops)) return false;
        job.State = "queued"; job.Stage = "Waiting for the connection"; job.Offline = true;
        lookSince = Ui.Clock.Now;
        Ui.Post(() => { if (look == 0) look = Ui.After(LookEvery, Look); });
        return true;
    }
    internal const int MaxDrops = 4;
    internal const double LookEvery = 5, TryAnyway = 60;
    long look; double lookSince;

    void Look()
    {
        look = 0;
        List<DownloadJob> all;
        lock (gate) all = Jobs.Where(j => j.Offline && j.State == "queued").ToList();
        if (all.Count == 0 || closing) return;
        // some networks work though Windows says they don't reach the internet: tried anyway now and then
        if (!Online() && Ui.Clock.Now - lookSince < TryAnyway) { look = Ui.After(LookEvery, Look); return; }
        lock (gate) foreach (var j in all) { j.Offline = false; j.Stage = "Waiting"; }
        Pump();
    }

    string WorkOf(DownloadJob job) => Path.Combine(TempDir, job.Id);

    /// <summary>A work folder gone, once whatever was writing in it lets go.</summary>
    static void Clear(string dir)
    {
        for (int i = 0; i < 20; i++)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }

    /// <summary>
    /// A finished file moved from its work folder to where it belongs, under a name that's free: taken at the moment
    /// of the move, since two jobs can come out with the same name (a.mp4 and a.mkv, both to MP3; two clips titled the
    /// same). A folder that isn't there any more (a USB drive unplugged) sends it to Downloads rather than losing it.
    /// </summary>
    string Place(DownloadJob job, string from, string stem, string ext)
    {
        string dest = Destination(job);
        for (int tries = 0; ; tries++)
        {
            string to = null;
            try
            {
                Directory.CreateDirectory(dest);
                to = Unique(dest, stem, ext);
                Isola.Shared.SafeFile.Move(from, to, Path.Combine(dest, job.Id + Isola.Shared.SafeFile.Part));
                return to;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && !IsFull(ex))
            {
                if (!File.Exists(from) || tries > 20) throw;
                if (to != null && File.Exists(to) && new FileInfo(to).Length > 0) continue;   // taken since: the next name
                // the folder can't be written to: Downloads, before giving up. Else something has the file for a moment
                if (tries >= 4 && !string.Equals(dest, KnownFolders.Downloads, StringComparison.OrdinalIgnoreCase)) { Log.W("downloads", "can't save there, to Downloads instead: " + ex.Message); dest = KnownFolders.Downloads; }
                Thread.Sleep(100);
            }
        }
    }

    internal static bool IsFull(Exception ex) => (ex.HResult & 0xFFFF) is 0x70 or 0x27;   // ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL

    static string InWords(Exception ex) => IsFull(ex) ? "The disk is full." : ex switch
    {
        FileNotFoundException or DirectoryNotFoundException => "That file isn't there any more.",
        UnauthorizedAccessException => "Windows doesn't let Isola read or write there.",
        IOException io when (io.HResult & 0xFFFF) is 32 or 33 => "Another program is using the file.",
        IOException => "Couldn't write it: " + ex.Message,
        InvalidOperationException => ex.Message,
        _ => "Something went wrong: " + ex.Message,
    };

    sealed class JobFailed(string m) : Exception(m) { public bool Connection; }

    string Destination(DownloadJob job)
    {
        if (job.ToShelf) return ShelfDir;
        var cfg = Cfg();
        if (cfg.DownloadTo == "folder" && !string.IsNullOrWhiteSpace(cfg.DownloadFolder) && Path.IsPathFullyQualified(cfg.DownloadFolder)) return cfg.DownloadFolder;
        return KnownFolders.Downloads;
    }

    /// <summary>yt-dlp's arguments for a job: each its own argument (never a command line a link could break out of).</summary>
    public List<string> YtDlpArgs(DownloadJob job, string work)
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
            // everything in the job's own folder; Isola moves the finished file out. Written straight into Downloads,
            // a video titled like one already there counted as downloaded, and the old file was opened as the new one.
            // A post with several videos gives them all one title: a folder each
            "-P", work,
            "-o", "%(playlist_index|0)s/%(title)." + TitleRoom(OutsidePackage.Outside(work)) + ".%(ext)s",
            // a playlist picked up again skips the videos it already has
            "--download-archive", Path.Combine(work, Done),
            // YouTube and others send a video in pieces: four at a time
            "-N", "4",
            // a connection that drops for a moment: tried again after 1, 2, 4... seconds, not ten times at once
            "--retry-sleep", "http:exp=1:20", "--retry-sleep", "fragment:exp=1:20",
            "--progress-template", "download:ISOLA|dl|%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s|%(info.vcodec)s|%(info.acodec)s",
            "--progress-template", "postprocess:ISOLA|pp|%(progress.status)s|%(progress.postprocessor)s",
            "--print", "video:ISOLA|fmt|%(height)s",
            "--print", "before_dl:ISOLA|item|%(playlist_index|0)s|%(n_entries|0)s",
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

    /// <summary>
    /// How much of the title the file is named by: 150 bytes, or as many characters as fit under Windows' 260-character
    /// limit for a path. yt-dlp can't write past it, and the Store version's folder is some 125 characters deep.
    /// </summary>
    internal static string TitleRoom(string work)
    {
        int room = 259 - work.Length - @"\100\".Length - ".f137.mp4.part-Frag1000.part".Length;
        return room >= 150 ? "150B" : Math.Max(room, 30) + "s";
    }

    /// <summary>What yt-dlp is asked for the sound alone: the format, its bitrate (the lossless ones have none), the cover.</summary>
    internal static List<string> AudioArgs(Config cfg, string format)
    {
        bool lossless = format is "flac" or "wav";
        var a = new List<string> { "-f", "ba/b", "-x", "--audio-format", format, "--audio-quality", lossless || cfg.DownloadAudioQuality == "best" ? "0" : cfg.DownloadAudioQuality + "K", "--embed-metadata" };
        if (format != "wav") a.Add("--embed-thumbnail");   // WAV can't hold a cover
        return a;
    }

    const string Done = "done.txt";

    async Task<string> DownloadAsync(DownloadJob job, Work w, string work)
    {
        string output = null, last = null, first = null;
        var errors = new List<string>();
        job.Stage = "Finding the " + (job.Kind == "audio" ? "audio" : "video");
        int phase = 0, item = 0, items = 0; double lastFrac = 0;
        // one of several is moved out as it lands, so a long playlist fills the folder as it goes
        string Out(string path) { string to = Place(job, path, Path.GetFileNameWithoutExtension(path), Path.GetExtension(path)); w.Placed.Add(to); return to; }
        double Whole(double p) => items > 1 ? (Math.Max(0, item - 1) + p) / items : p;
        string Which(string what) => items > 1 && item > 0 ? $"{what} {item} of {items}" : what;
        var p = Start(w, tools.PathOf("yt-dlp"), YtDlpArgs(job, work));
        p.Line += line =>
        {
            if (w.Stop.IsCancellationRequested) return;
            if (line.StartsWith("ISOLA|"))
            {
                var f = line.Split('|');
                switch (f[1])
                {
                    case "item" when f.Length > 3:
                        item = (int)Num(f[2]); items = (int)Num(f[3]);
                        phase = 0; lastFrac = 0;
                        break;
                    case "title" when f.Length > 2:
                    {
                        // a playlist goes by its first video's title
                        string title = string.Join("|", f.Skip(2)).Trim();
                        if (first == null || items <= 1) job.Title = first = title;
                        break;
                    }
                    case "fmt" when f.Length > 2:
                        job.Height = job.Kind == "audio" ? 0 : (int)Math.Max(0, Num(f[2]));
                        job.Stage = job.Height > 0 ? $"Starting {job.Height}p" : "Starting";
                        break;
                    case "file" when f.Length > 2:
                    {
                        string path = string.Join("|", f.Skip(2)).Trim();
                        if (items <= 1) { output = path; break; }
                        try { if (File.Exists(path)) Out(path); } catch (Exception ex) { errors.Add("ERROR: " + InWords(ex)); }
                        break;
                    }
                    case "dl" when f.Length >= 9:
                    {
                        double done = Num(f[2]), total = Num(f[3]) is var t && t > 0 ? t : Num(f[4]);
                        double frac = total > 0 ? Math.Clamp(done / total, 0, 1) : 0;
                        if (frac + 0.2 < lastFrac) phase++;   // a second stream started (video, then audio)
                        lastFrac = frac;
                        bool videoOnly = f[7] != "none" && f[7] != "NA" && f[8] == "none", audioOnly = f[7] == "none";
                        job.Stage = items > 1 ? Which("Downloading") : job.Kind == "audio" ? "Downloading audio" : videoOnly ? "Downloading video" : audioOnly ? "Downloading audio" : "Downloading";
                        // the video is most of it: 85% of the bar, the audio the rest
                        job.Progress = Whole(job.Kind == "video" ? (phase == 0 ? frac * 0.85 : 0.85 + frac * 0.1) : frac * 0.9);
                        job.Drops = 0;
                        job.Speed = Num(f[5]); job.Eta = items <= 1 && Num(f[6]) is var e && e >= 0 ? e : -1;
                        break;
                    }
                    case "pp" when f.Length >= 4 && f[2] == "started":
                        job.Stage = f[3] switch { "Merger" => "Merging", "ExtractAudio" => "Converting to " + FormatName(job.Format), "EmbedThumbnail" => "Adding the cover", "Metadata" => "Adding details", _ => "Finishing" };
                        job.Progress = Math.Max(job.Progress, Whole(0.95)); job.StopSpeed();
                        break;
                }
                Changed0();
            }
            else if (line.StartsWith("ERROR:")) errors.Add(line);
            // the connection dropped and yt-dlp tries again: said, or it looks stuck
            else if (line.Contains("Retrying", StringComparison.Ordinal)) { job.Stage = "Reconnecting"; job.StopSpeed(); Changed0(); }
            else if (IsStartError(line)) { Log.W("downloads", line); last = line; }
            else if (line.StartsWith("["))
            {
                // a step before the download starts (later ones, "[download] Destination", "[Merger]", don't change it)
                if (job.Progress <= 0.001 && job.Height == 0 && StepOf(line) is { } step && step != job.Stage) { job.Stage = step; Changed0(); }
            }
            else if (line.Length > 0) last = line;   // a status line is never the reason it failed
        };
        int code = await p.Exit.ConfigureAwait(false);
        w.Stop.Token.ThrowIfCancellationRequested();
        string error = errors.LastOrDefault();
        if (code == 0 || error?.Contains("Postprocessing", StringComparison.OrdinalIgnoreCase) == true)
        {
            // the file it named; or, its name garbled or unsaid, whatever finished file there is. Also when only a last
            // touch failed (a cover that couldn't be added): the video itself is there
            foreach (var path in items > 1 || !File.Exists(output) ? FilesIn(work, job, code == 0) : new List<string> { output }) Out(path);
        }
        if (w.Placed.Count > 0)
        {
            job.More = w.Placed.Count - 1;
            // some of a playlist missing isn't the playlist failed: what came is there
            if (code != 0) Log.W("downloads", $"{errors.Count} of the link's videos couldn't be downloaded");
            return w.Placed[0];
        }
        if (code == 0) throw new JobFailed("It finished, but no file came out.");
        error ??= last ?? $"yt-dlp stopped (code {code})";
        throw new JobFailed(Explain(error)) { Connection = IsConnection(error) };
    }

    /// <summary>The finished files in a work folder: not parts, nor the separate video and sound of one being put
    /// together. After an error, only a file in the format that was asked for.</summary>
    static List<string> FilesIn(string work, DownloadJob job, bool clean) => Directory.EnumerateFiles(work, "*", SearchOption.AllDirectories)
        .Where(f => Path.GetFileName(f) != Done && Path.GetExtension(f).ToLowerInvariant() is not (".part" or ".ytdl" or ".temp" or ".webp" or ".jpg" or ".png" or ".vtt" or ".srt"))
        .Where(f => !Regex.IsMatch(Path.GetFileName(f), @"\.(f[\w-]+|temp)\.\w+$|\.part(-Frag\d+)?$"))
        .Where(f => clean || Path.GetExtension(f).Equals("." + job.Format, StringComparison.OrdinalIgnoreCase))
        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();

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

    /// <summary>Whether it was the connection, not the site's answer.</summary>
    internal static bool IsConnection(string err) => !err.Contains("HTTP Error", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(err,
        @"getaddrinfo|Failed to resolve|timed out|urlopen error|Connection (?:aborted|reset|refused)|RemoteDisconnected|IncompleteRead|unreachable|WinError 100\d\d|Errno 1100\d|giving up after|Did not get any data blocks", RegexOptions.IgnoreCase);

    /// <summary>
    /// What yt-dlp's own starter says when it can't unpack or run itself. It begins like a status line, so it was
    /// thrown away, and all the island and the log said was "yt-dlp stopped (code -1)".
    /// </summary>
    internal static bool IsStartError(string line) => line.StartsWith("[PYI-", StringComparison.Ordinal) && line.Contains("ERROR]", StringComparison.Ordinal);

    /// <summary>yt-dlp's errors, as a person would say them.</summary>
    public static string Explain(string err)
    {
        if (IsStartError(err)) return "yt-dlp couldn't start. Isola's log says why.";
        string e = Regex.Replace(err, @"^ERROR:\s*(\[[^\]]+\]\s*)?([\w-]+:\s*)?", "").Trim();
        // the site answered, so it isn't the connection: say what it said
        if (e.Contains("HTTP Error 404", StringComparison.OrdinalIgnoreCase)) return "There's nothing at that link (the page wasn't found).";
        if (e.Contains("HTTP Error 403", StringComparison.OrdinalIgnoreCase) || e.Contains("HTTP Error 401", StringComparison.OrdinalIgnoreCase)) return "The site refused the download.";
        if (e.Contains("HTTP Error 429", StringComparison.OrdinalIgnoreCase)) return "The site asked to slow down. Try again in a few minutes.";
        if (e.Contains("Unsupported URL", StringComparison.OrdinalIgnoreCase)) return "That site isn't supported.";
        if (e.Contains("Sign in to confirm", StringComparison.OrdinalIgnoreCase) || e.Contains("not a bot", StringComparison.OrdinalIgnoreCase)) return "YouTube wants this connection to sign in first. It's common on a VPN, and usually passes in a few hours.";
        if (e.Contains("Private video", StringComparison.OrdinalIgnoreCase)) return "That video is private.";
        if (e.Contains("Video unavailable", StringComparison.OrdinalIgnoreCase) || e.Contains("not available", StringComparison.OrdinalIgnoreCase)) return "That video isn't available.";
        if (Regex.IsMatch(e, @"--cookies|logged-in|login required", RegexOptions.IgnoreCase)) return "The site only gives this one to people signed in to it.";
        if (e.Contains("Unable to download", StringComparison.OrdinalIgnoreCase) || e.Contains("getaddrinfo", StringComparison.OrdinalIgnoreCase) || e.Contains("timed out", StringComparison.OrdinalIgnoreCase) || IsConnection(err)) return "Couldn't reach the site. Check your connection.";
        if (e.Contains("No space left", StringComparison.OrdinalIgnoreCase)) return "The disk is full.";
        return Isola.App.Alerts.Cap(e, 160);
    }

    static double Num(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : -1;

    /// <summary>FFmpeg's arguments for a conversion (each its own argument). Compress ("small") is per kind: a smaller
    /// MP4 for a video, a 96 kbps MP3 for audio, fewer colors and frames for a GIF.</summary>
    public static List<string> FfmpegArgs(string input, string output, string format, string kind = null, Streams streams = null)
    {
        kind ??= Convertible.KindOf(input);
        if (streams != null && Copied(input, output, format, kind, streams) is { } copied) return copied;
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
            "webm" => new[] { "-c:v", "libvpx-vp9", "-crf", "32", "-b:v", "0", "-deadline", "good", "-cpu-used", "4", "-row-mt", "1", "-tile-columns", "2", "-pix_fmt", "yuv420p", "-c:a", "libopus", "-b:a", "128k" },
            // full colors in a GIF: a palette made for this clip, dithered, so gradients don't band
            "gif" => new[] { "-vf", "fps=15,scale='min(640,iw)':-2:flags=lanczos,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=sierra2_4a", "-loop", "0" },
            "small" => new[] { "-c:v", "libx264", "-preset", "medium", "-crf", "28", "-vf", "scale='min(1280,iw)':-2", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "96k", "-movflags", "+faststart" },
            // even sides (H.264 needs them; a GIF often has odd ones)
            _ => new[] { "-c:v", "libx264", "-preset", "medium", "-crf", "20", "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "160k", "-movflags", "+faststart" },
        });
        a.Add(output);
        return a;
    }

    /// <summary>What's in a file, as FFmpeg lists it: the video's codec and pixels, whether that's only a cover, the sound's codec.</summary>
    public sealed record Streams(string Video, string Pixels, string Cover, string Audio)
    {
        public static Streams Read(string said)
        {
            string video = null, pixels = null, cover = null, audio = null;
            foreach (Match m in Regex.Matches(said ?? "", @"^\s*Stream #\d+:\d+.*?: (Video|Audio): (\w+)(.*)$", RegexOptions.Multiline))
            {
                string codec = m.Groups[2].Value, rest = m.Groups[3].Value;
                if (m.Groups[1].Value == "Audio") audio ??= codec;
                else if (rest.Contains("(attached pic)")) cover ??= codec;
                else if (video == null) { video = codec; pixels = Regex.Match(rest, @", (yuvj?4\d\dp\w*|nv12|\w+)[(,]").Groups[1].Value; }
            }
            return video == null && cover == null && audio == null ? null : new(video, pixels, cover, audio);
        }
    }

    /// <summary>
    /// The arguments when some of the file can be kept as it is, null when all of it has to be made again. An MKV from
    /// OBS or a TS already holds an MP4's H.264: moved over in a second and without losing anything, instead of minutes
    /// of re-encoding. The sound of a video that's already AAC goes into an M4A the same way, and a song keeps its cover.
    /// </summary>
    static List<string> Copied(string input, string output, string format, string kind, Streams s)
    {
        var a = new List<string> { "-hide_banner", "-nostdin", "-y", "-progress", "pipe:1", "-nostats", "-i", input };
        if (format == "mp4" && kind == "video" && s.Video == "h264" && s.Pixels is "yuv420p" or "yuvj420p")
        {
            a.AddRange(new[] { "-map", "0:V:0", "-map", "0:a:0?", "-c:v", "copy" });
            a.AddRange(s.Audio is "aac" ? new[] { "-c:a", "copy" } : new[] { "-c:a", "aac", "-b:a", "192k" });
            a.AddRange(new[] { "-movflags", "+faststart", output });
            return a;
        }
        bool cover = kind == "audio" && s.Cover is "mjpeg" or "png" && format is "mp3" or "m4a" or "flac";
        bool aac = format == "m4a" && s.Audio == "aac", mp3 = format == "mp3" && s.Audio == "mp3";
        if (!cover && !aac && !mp3) return null;
        a.AddRange(new[] { "-map", "0:a:0" });
        if (cover) a.AddRange(new[] { "-map", "0:v:0", "-c:v", "copy", "-disposition:v:0", "attached_pic" }); else a.Add("-vn");
        a.AddRange(aac || mp3 ? new[] { "-c:a", "copy" } : format switch { "mp3" => new[] { "-c:a", "libmp3lame", "-q:a", "2" }, "flac" => new[] { "-c:a", "flac" }, _ => new[] { "-c:a", "aac", "-b:a", "192k" } });
        if (format == "mp3") a.AddRange(new[] { "-id3v2_version", "3" });
        a.Add(output);
        return a;
    }

    /// <summary>FFmpeg's description of a file: asked for no output, it lists the streams and stops.</summary>
    async Task<string> DescribeAsync(string path, CancellationToken stop)
    {
        var said = new StringBuilder();
        IJobProcess p;
        try { p = RealProcess.Start(tools.PathOf("ffmpeg"), new[] { "-hide_banner", "-nostdin", "-i", path }); }
        catch (Exception ex) { Log.D("downloads", "couldn't look into the file: " + ex.Message); return ""; }
        p.Line += l => { lock (said) if (said.Length < 100_000) said.AppendLine(l); };
        try { await p.Exit.WaitAsync(TimeSpan.FromSeconds(10), stop).ConfigureAwait(false); } catch { p.Kill(); stop.ThrowIfCancellationRequested(); }
        lock (said) return said.ToString();
    }

    public static string Extension(string format, string source = null) => Convertible.Extension(format, Convertible.KindOf(source ?? ".mp4"));

    /// <summary>A name in the folder that isn't taken: "clip.mp3", then "clip (2).mp3".</summary>
    public static string Unique(string dir, string stem, string ext)
    {
        if (stem.Length > 200) stem = stem[..200].TrimEnd(' ', '.');   // Windows' names end at 255, and " (2)" has to fit
        string p = Path.Combine(dir, stem + ext);
        for (int i = 2; File.Exists(p); i++) p = Path.Combine(dir, $"{stem} ({i}){ext}");
        return p;
    }

    static string NameOf(DownloadJob job) => job.Format == "zip" ? job.Title : Path.GetFileNameWithoutExtension(job.Source) + (job.Format == "small" ? " (compressed)" : "");

    async Task<string> ConvertAsync(DownloadJob job, Work w, string work)
    {
        var stop = w.Stop.Token;
        if (!File.Exists(job.Source)) throw new JobFailed("That file isn't there any more.");
        string ext = Extension(job.Format, job.Source), kind = Convertible.KindOf(job.Source), made = Path.Combine(work, "out" + ext), input = job.Source;
        job.Stage = Doing(job.Format); Changed0();
        // a picture is opened with Windows' imaging first, which reads what FFmpeg only half does (an iPhone's HEIC,
        // which way up a photo was taken)
        if (kind == "image")
        {
            string png = Path.Combine(work, "in.png");
            try { await Task.Run(() => Convertible.ConvertPicture(job.Source, png, "png"), stop).ConfigureAwait(false); input = png; }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.D("downloads", "FFmpeg reads the picture itself: " + ex.Message); }
        }
        Streams streams = null;
        if (kind is "video" or "audio")
        {
            streams = Streams.Read(await Describe(job.Source, stop).ConfigureAwait(false));
            if (streams != null && streams.Audio == null && job.Format is "mp3" or "m4a" or "wav" or "flac") throw new JobFailed("There's no sound in this file.");
        }
        var plain = FfmpegArgs(input, made, job.Format, kind);
        var args = FfmpegArgs(input, made, job.Format, kind, streams);
        while (true)
        {
            double duration = 0;
            string last = null;
            var p = Start(w, tools.PathOf("ffmpeg"), args);
            p.Line += line =>
            {
                var m = Regex.Match(line, @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
                if (m.Success && duration == 0) duration = int.Parse(m.Groups[1].Value) * 3600 + int.Parse(m.Groups[2].Value) * 60 + double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                else if (line.StartsWith("out_time_us=") && duration > 0 && long.TryParse(line[12..], out long us)) { job.Progress = Math.Clamp(us / 1e6 / duration, 0, 0.99); Changed0(); }
                else if (line.StartsWith("speed=") && Num(line[6..].TrimEnd('x')) is var sp && sp > 0 && duration > 0) job.Eta = Math.Max(0, (1 - job.Progress) * duration / sp);
                else if (!line.Contains('=') && line.Trim().Length > 0) last = line.Trim();
            };
            int code = await p.Exit.ConfigureAwait(false);
            stop.ThrowIfCancellationRequested();
            if (code == 0 && File.Exists(made) && new FileInfo(made).Length > 0) break;
            // what was kept as it is didn't fit after all: made anew, as any other file
            if (!args.SequenceEqual(plain)) { Log.I("downloads", "couldn't keep it as it is, converting it: " + last); args = plain; job.Progress = 0; continue; }
            throw new JobFailed(FfmpegError(last, code));
        }
        NotBigger(job, made);
        return Place(job, made, NameOf(job), ext);
    }

    /// <summary>FFmpeg's last line, as a person would say it.</summary>
    internal static string FfmpegError(string last, int code)
    {
        string l = last ?? "";
        bool Has(string s) => l.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (Has("No space left")) return "The disk is full.";
        if (Has("Invalid data found") || Has("moov atom not found") || Has("Error opening input")) return "The file is damaged, or isn't really that kind of file.";
        if (Has("does not contain any stream") || Has("matches no streams")) return "There's no sound in this file.";
        if (Has("Permission denied")) return "Windows doesn't let Isola read or write there.";
        return l.Length is > 0 and < 200 ? "FFmpeg: " + l : $"FFmpeg stopped (code {code}).";
    }

    /// <summary>A picture or a ZIP, done in this process: made in the work folder, then moved into place, so a canceled
    /// or failed one leaves nothing half-written where you'd look.</summary>
    string Here(DownloadJob job, string work, CancellationToken stop)
    {
        job.Stage = Doing(job.Format); Changed0();
        string ext = job.Format == "zip" ? ".zip" : Extension(job.Format, job.Source);
        string made = Path.Combine(work, "out" + ext);
        if (File.Exists(made)) File.Delete(made);
        if (job.Format == "zip") Convertible.Zip(job.Sources.Count > 0 ? job.Sources : new List<string> { job.Source }, made, f => { job.Progress = Math.Min(0.99, f); Changed0(); }, stop);
        else
        {
            if (!File.Exists(job.Source)) throw new JobFailed("That file isn't there any more.");
            Convertible.ConvertPicture(job.Source, made, job.Format);
        }
        stop.ThrowIfCancellationRequested();
        NotBigger(job, made);
        return Place(job, made, NameOf(job), ext);
    }

    /// <summary>
    /// Compress that came out no smaller (a flat screenshot as a JPG, a GIF that was already lean) isn't kept: a
    /// "compressed" file bigger than its original would only mislead. It fails saying so.
    /// </summary>
    static void NotBigger(DownloadJob job, string work)
    {
        if (job.Format != "small" || job.SourceBytes <= 0 || !File.Exists(work) || new FileInfo(work).Length < job.SourceBytes) return;
        throw new JobFailed("It's already as small as it gets: compressed, it came out no smaller.");
    }

    IJobProcess Start(Work w, string exe, IReadOnlyList<string> args)
    {
        var p = Run(exe, args);
        lock (gate) w.Process = p;
        if (w.Stop.IsCancellationRequested) p.Kill();   // canceled as it started
        return p;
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
        lock (gate) { j.State = "done"; j.Stage = "Done"; j.Progress = 1; j.Output = file; j.Title = Path.GetFileName(file); j.Finished = DateTime.Now; Trim(); }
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
            LaterFile.Write(file, json);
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

    /// <summary>How a tool is started, with the paths it can open (see OutsidePackage.Outside).</summary>
    internal static ProcessStartInfo Info(string exe, IReadOnlyList<string> args)
    {
        exe = OutsidePackage.Outside(exe);
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (var a in args) psi.ArgumentList.Add(OutsidePackage.OutsideIn(a));
        // yt-dlp speaks UTF-8 when asked, so titles in any language come through whole
        psi.Environment["PYTHONIOENCODING"] = "utf-8"; psi.Environment["PYTHONUTF8"] = "1";
        return psi;
    }

    public static IJobProcess Start(string exe, IReadOnlyList<string> args)
    {
        var psi = Info(exe, args);
        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        RealProcess rp = null;
        proc.OutputDataReceived += (_, e) => { if (e.Data != null) rp?.Line?.Invoke(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) rp?.Line?.Invoke(e.Data); };
        proc.Start();
        Native.ChildJob.Add(proc);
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
    static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B"), PicturesId = new("33E28130-4E1E-4676-835A-98395C3BC3BB"),
        VideosId = new("18989B1D-99B5-455B-841C-AB7C74E4DDFC");

    /// <summary>The Downloads folder, wherever it's been moved to (falls back to the one in the user's folder).</summary>
    public static string Downloads => Of(DownloadsId, "Downloads");
    /// <summary>The Pictures folder; with OneDrive backing it up, the one inside OneDrive.</summary>
    public static string Pictures => Of(PicturesId, "Pictures");
    public static string Videos => Of(VideosId, "Videos");

    static string Of(Guid id, string name)
    {
        try
        {
            if (SHGetKnownFolderPath(id, 0, 0, out nint p) == 0)
            {
                string s = System.Runtime.InteropServices.Marshal.PtrToStringUni(p);
                System.Runtime.InteropServices.Marshal.FreeCoTaskMem(p);
                if (!string.IsNullOrEmpty(s)) return s;
            }
        }
        catch { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), name);
    }
}

[JsonSerializable(typeof(List<DownloadJob>))]
internal partial class DownloadsJson : JsonSerializerContext { }
