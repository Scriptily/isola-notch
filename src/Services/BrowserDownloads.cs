using System.Runtime.InteropServices;
using Isola.App;

namespace Isola.Services;

/// <summary>
/// Downloads in a browser, seen from the Downloads folder: Chrome, Edge and Brave write "name.crdownload" (first
/// "Unconfirmed 123456.crdownload" until the name is known), Opera "name.opdownload", Firefox "name.part" (or
/// "name.xK3f9QzA.zip.part", with an empty "name.zip" holding its place), and each renames or
/// replaces it with the file when it's done. Nothing is read from the browser itself, so the size so far and the
/// speed are known but not the whole size. A partial file counts once it grows, so one a browser left behind long
/// ago doesn't show; one that stops growing (paused, or stalled) leaves the pill until it grows again, and one that
/// disappears without its file (canceled) goes without a word. A finished one goes into the download history with
/// the usual "Downloaded" notice.
/// </summary>
public sealed partial class BrowserDownloads : IDisposable
{
    public static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(20);
    readonly Downloads downloads;
    readonly string dir;
    readonly Func<bool> on;
    FileSystemWatcher watcher;
    long poll, soon;

    sealed class Tracked { public DownloadJob Job; public long Bytes; public double At, GrewAt; public DateTime Seen; public string Browser; }
    // the folder's finished files at the last look: a file new since then may be where a download just went
    HashSet<string> lastFiles = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Tracked> tracked = new(StringComparer.OrdinalIgnoreCase);
    // partial files already there when watching started, with their sizes: shown only once they grow
    readonly Dictionary<string, long> baseline = new(StringComparer.OrdinalIgnoreCase);
    // partial files seen stalled: back once they grow past this
    readonly Dictionary<string, long> stalled = new(StringComparer.OrdinalIgnoreCase);

    public BrowserDownloads(Downloads d, string folder, Func<bool> enabled) { downloads = d; dir = folder; on = enabled; }

    public static bool IsPartial(string path)
    {
        string ext = Path.GetExtension(path);
        return ext.Equals(".crdownload", StringComparison.OrdinalIgnoreCase) || ext.Equals(".part", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".partial", StringComparison.OrdinalIgnoreCase) || ext.Equals(".opdownload", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The file it becomes, or null while the browser hasn't named it ("Unconfirmed 123456.crdownload").</summary>
    public static string FinalPath(string partial)
    {
        string final = partial[..^Path.GetExtension(partial).Length];
        // Firefox puts eight random letters before the extension; the file's real name is already there, empty. Without
        // that file it's a name that only looks like one ("report.20261222.pdf")
        if (partial.EndsWith(".part", StringComparison.OrdinalIgnoreCase) && Salted.Match(final) is { Success: true } m && File.Exists(m.Groups[1].Value + m.Groups[2].Value))
            final = m.Groups[1].Value + m.Groups[2].Value;
        return Path.GetFileName(final).StartsWith("Unconfirmed ", StringComparison.OrdinalIgnoreCase) ? null : final;
    }

    static readonly System.Text.RegularExpressions.Regex Salted = new(@"^(.+)\.[A-Za-z0-9_-]{8}(\.[^.\\]+)?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public void Start()
    {
        if (!Directory.Exists(dir)) { Log.W("browser-dl", "no Downloads folder"); return; }
        foreach (var (path, size) in Partials()) baseline[path] = size;
        lastFiles = Finished();
        try
        {
            watcher = new FileSystemWatcher(dir) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite };
            FileSystemEventHandler any = (_, _) => Ui.Post(Soon);
            watcher.Created += any; watcher.Changed += any; watcher.Deleted += any;
            watcher.Renamed += (_, _) => Ui.Post(Soon);
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Log.W("browser-dl", "can't watch the Downloads folder: " + ex.Message); }
        Log.I("browser-dl", $"watching ({baseline.Count} partial file(s) already there)");
    }

    void Soon() { if (soon == 0) soon = Ui.After(0.2, () => { soon = 0; Scan(); }); }

    IEnumerable<(string path, long size)> Partials()
    {
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(dir).Where(IsPartial).ToList(); } catch { yield break; }
        foreach (var f in files)
        {
            long n = SizeOf(f);
            if (n >= 0) yield return (f, n);
        }
    }

    HashSet<string> Finished()
    {
        try { return Directory.EnumerateFiles(dir).Where(f => !IsPartial(f)).ToHashSet(StringComparer.OrdinalIgnoreCase); }
        catch { return new(StringComparer.OrdinalIgnoreCase); }
    }

    internal static long SizeOf(string path) { try { return new FileInfo(path).Length; } catch { return -1; } }

    /// <summary>
    /// The browser writing the file ("Chrome", "Edge"), from Windows' Restart Manager, which knows who has a file
    /// open. Chrome keeps "Unconfirmed 123456.crdownload" until the end when you pick where to save, so until then
    /// this is the only name there is. Null when it can't tell.
    /// </summary>
    internal static string BrowserOf(string path) => HoldersOf(path).Select(BrowserName).FirstOrDefault(n => n != null);

    /// <summary>The programs (their exe names, "chrome") that have the file open.</summary>
    internal static unsafe List<string> HoldersOf(string path)
    {
        var names = new List<string>();
        try
        {
            char* key = stackalloc char[33];
            if (RmStartSession(out uint s, 0, key) != 0) return names;
            try
            {
                fixed (char* p = path)
                {
                    char* one = p;
                    if (RmRegisterResources(s, 1, &one, 0, 0, 0, 0) != 0) return names;
                }
                uint count = 4;
                var info = stackalloc RM_PROCESS_INFO[4];
                if (RmGetList(s, out _, ref count, info, out _) != 0) return names;
                for (int i = 0; i < count; i++)
                    if (Native.Win32.ProcessPath(info[i].Pid) is { } exe) names.Add(Path.GetFileNameWithoutExtension(exe));
                return names;
            }
            finally { RmEndSession(s); }
        }
        catch (Exception ex) { Log.D("browser-dl", "couldn't tell the browser: " + ex.Message); return names; }
    }

    internal static string BrowserName(string exe) => exe.ToLowerInvariant() switch
    {
        "chrome" => "Chrome", "msedge" => "Edge", "brave" => "Brave", "opera" or "launcher" => "Opera", "vivaldi" => "Vivaldi",
        "firefox" => "Firefox", "arc" => "Arc", "zen" => "Zen", "floorp" => "Floorp", "librewolf" => "LibreWolf", "thorium" => "Thorium",
        _ => null,
    };

    [StructLayout(LayoutKind.Sequential)]
    unsafe struct RM_PROCESS_INFO
    {
        public uint Pid; public uint StartLow, StartHigh;   // RM_UNIQUE_PROCESS (a FILETIME, 4-byte aligned)
        public fixed char AppName[256];
        public fixed char ServiceName[64];
        public int AppType; public uint AppStatus, Session; public int Restartable;
    }
    [LibraryImport("rstrtmgr.dll")] private static unsafe partial int RmStartSession(out uint session, uint flags, char* key);
    [LibraryImport("rstrtmgr.dll")] private static unsafe partial int RmRegisterResources(uint session, uint files, char** names, uint apps, nint appList, uint services, nint serviceNames);
    [LibraryImport("rstrtmgr.dll")] private static unsafe partial int RmGetList(uint session, out uint needed, ref uint count, RM_PROCESS_INFO* info, out uint reasons);
    [LibraryImport("rstrtmgr.dll")] private static partial int RmEndSession(uint session);

    /// <summary>Lines the folder up with what's shown: new downloads in, sizes and speeds, finished ones out.</summary>
    public void Scan()
    {
        double now = Ui.Clock.Now;
        if (!on())
        {
            foreach (var t in tracked.Values) downloads.DropBrowser(t.Job);
            tracked.Clear();
            return;
        }
        var parts = Partials().ToDictionary(p => p.path, p => p.size, StringComparer.OrdinalIgnoreCase);
        var fresh = parts.Keys.Where(p => !tracked.ContainsKey(p)).ToList();
        var files = Finished();
        var newFiles = files.Where(f => !lastFiles.Contains(f)).ToList();

        foreach (var (path, t) in tracked.ToList())
        {
            if (parts.TryGetValue(path, out long size))
            {
                double dt = now - t.At;
                // what came since the last look; the job averages it over a few seconds for the pill
                if (dt > 0.5) { t.Job.Speed = Math.Max(0, size - t.Bytes) / dt; t.Bytes = size; t.At = now; }
                if (size != t.Bytes || t.Job.Speed > 0) t.GrewAt = now;
                if (now - t.GrewAt > StalledAfter.TotalSeconds)
                {
                    Log.I("browser-dl", "stalled: out of the pill");
                    stalled[path] = size; tracked.Remove(path); downloads.DropBrowser(t.Job);
                    continue;
                }
                downloads.UpdateBrowser(t.Job, Title(path, t.Browser), size);
                continue;
            }
            tracked.Remove(path);
            // renamed from "Unconfirmed 123456.crdownload" to its name: the same download, under a new file
            var renamed = fresh.FirstOrDefault(f => parts[f] >= t.Bytes && !baseline.ContainsKey(f) && !stalled.ContainsKey(f));
            if (renamed != null && FinalPath(path) == null)
            {
                fresh.Remove(renamed);
                tracked[renamed] = t; t.Bytes = parts[renamed]; t.At = now; t.GrewAt = now;
                downloads.UpdateBrowser(t.Job, Title(renamed, t.Browser), t.Bytes);
                continue;
            }
            string final = FinalPath(path);
            // still "Unconfirmed" when it finished (a small file, done before the browser named it): it became a file
            // that wasn't in the folder at the last look, at least as big. It used to be taken for a canceled one.
            if (final == null)
            {
                final = newFiles.Where(f => SizeOf(f) >= t.Bytes && SafeCreated(f) >= t.Seen.AddSeconds(-10))
                    .OrderBy(f => Math.Abs(SizeOf(f) - t.Bytes)).FirstOrDefault();
                if (final != null) newFiles.Remove(final);
            }
            if (final != null && File.Exists(final) && SizeOf(final) > 0) { Log.I("browser-dl", "finished"); downloads.FinishBrowser(t.Job, final); }
            else { Log.I("browser-dl", "gone without its file (canceled, or saved somewhere else)"); downloads.DropBrowser(t.Job); }
        }

        foreach (var path in fresh)
        {
            long size = parts[path];
            // there before Isola looked, or stalled: only once it grows
            if (baseline.TryGetValue(path, out long was)) { if (size == was) continue; baseline.Remove(path); }
            if (stalled.TryGetValue(path, out long st)) { if (size == st) continue; stalled.Remove(path); }
            // named only at the end: which browser it is, to say more than "Download"
            string browser = FinalPath(path) == null ? WhoWrites(path) : null;
            var job = downloads.AddBrowser(path, Title(path, browser));
            tracked[path] = new Tracked { Job = job, Bytes = size, At = now, GrewAt = now, Seen = DateTime.Now, Browser = browser };
            Log.I("browser-dl", "started" + (browser != null ? " in " + browser : ""));
        }
        lastFiles = files;
        foreach (var gone in baseline.Keys.Where(k => !parts.ContainsKey(k)).ToList()) baseline.Remove(gone);
        foreach (var gone in stalled.Keys.Where(k => !parts.ContainsKey(k)).ToList()) stalled.Remove(gone);

        // a look every second while something downloads (sizes and speed); events alone are enough when idle
        Ui.Cancel(ref poll);
        if (tracked.Count > 0) poll = Ui.After(1, () => { poll = 0; Scan(); });
    }

    /// <summary>Tests stand in for Windows' Restart Manager.</summary>
    internal static Func<string, string> WhoWrites = BrowserOf;

    static DateTime SafeCreated(string f) { try { return File.GetCreationTime(f); } catch { return DateTime.MinValue; } }

    internal static string Title(string partial, string browser) => FinalPath(partial) is { } f ? Path.GetFileName(f) : browser != null ? browser + " download" : "Browser download";

    public void Dispose() { watcher?.Dispose(); Ui.Cancel(ref poll); Ui.Cancel(ref soon); }
}
