using Isola.App;

namespace Isola.Services;

/// <summary>
/// Downloads in a browser, seen from the Downloads folder: Chrome, Edge, Brave and Opera write "name.crdownload"
/// (first "Unconfirmed 123456.crdownload" until the name is known), Firefox "name.part", and each renames or
/// replaces it with the file when it's done. Nothing is read from the browser itself, so the size so far and the
/// speed are known but not the whole size. A partial file counts once it grows, so one a browser left behind long
/// ago doesn't show; one that stops growing (paused, or stalled) leaves the pill until it grows again, and one that
/// disappears without its file (canceled) goes without a word. A finished one goes into the download history with
/// the usual "Downloaded" notice.
/// </summary>
public sealed class BrowserDownloads : IDisposable
{
    public static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(20);
    readonly Downloads downloads;
    readonly string dir;
    readonly Func<bool> on;
    FileSystemWatcher watcher;
    long poll, soon;

    sealed class Tracked { public DownloadJob Job; public long Bytes; public double At, GrewAt, Speed; }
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
            || ext.Equals(".partial", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The file it becomes, or null while the browser hasn't named it ("Unconfirmed 123456.crdownload").</summary>
    public static string FinalPath(string partial)
    {
        string final = partial[..^Path.GetExtension(partial).Length];
        return Path.GetFileName(final).StartsWith("Unconfirmed ", StringComparison.OrdinalIgnoreCase) ? null : final;
    }

    public void Start()
    {
        if (!Directory.Exists(dir)) { Log.W("browser-dl", "no Downloads folder"); return; }
        foreach (var (path, size) in Partials()) baseline[path] = size;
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
            long n;
            try { n = new FileInfo(f).Length; } catch { continue; }
            yield return (f, n);
        }
    }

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

        foreach (var (path, t) in tracked.ToList())
        {
            if (parts.TryGetValue(path, out long size))
            {
                double dt = now - t.At;
                if (size != t.Bytes && dt > 0) { t.Speed = t.Speed <= 0 ? (size - t.Bytes) / dt : t.Speed * 0.6 + 0.4 * (size - t.Bytes) / dt; t.GrewAt = now; }
                else if (dt >= 2) t.Speed *= 0.5;
                t.Bytes = size; t.At = now;
                if (now - t.GrewAt > StalledAfter.TotalSeconds)
                {
                    Log.I("browser-dl", "stalled: out of the pill");
                    stalled[path] = size; tracked.Remove(path); downloads.DropBrowser(t.Job);
                    continue;
                }
                downloads.UpdateBrowser(t.Job, Title(path), t.Bytes, t.Speed);
                continue;
            }
            tracked.Remove(path);
            // renamed from "Unconfirmed 123456.crdownload" to its name: the same download, under a new file
            var renamed = fresh.FirstOrDefault(f => parts[f] >= t.Bytes && !baseline.ContainsKey(f) && !stalled.ContainsKey(f));
            if (renamed != null && FinalPath(path) == null)
            {
                fresh.Remove(renamed);
                tracked[renamed] = t; t.Bytes = parts[renamed]; t.At = now; t.GrewAt = now;
                downloads.UpdateBrowser(t.Job, Title(renamed), t.Bytes, t.Speed);
                continue;
            }
            string final = FinalPath(path);
            if (final != null && File.Exists(final) && new FileInfo(final).Length > 0) { Log.I("browser-dl", "finished"); downloads.FinishBrowser(t.Job, final); }
            else { Log.I("browser-dl", "gone without its file (canceled)"); downloads.DropBrowser(t.Job); }
        }

        foreach (var path in fresh)
        {
            long size = parts[path];
            // there before Isola looked, or stalled: only once it grows
            if (baseline.TryGetValue(path, out long was)) { if (size == was) continue; baseline.Remove(path); }
            if (stalled.TryGetValue(path, out long st)) { if (size == st) continue; stalled.Remove(path); }
            var job = downloads.AddBrowser(path, Title(path));
            tracked[path] = new Tracked { Job = job, Bytes = size, At = now, GrewAt = now };
            Log.I("browser-dl", "started");
        }
        foreach (var gone in baseline.Keys.Where(k => !parts.ContainsKey(k)).ToList()) baseline.Remove(gone);
        foreach (var gone in stalled.Keys.Where(k => !parts.ContainsKey(k)).ToList()) stalled.Remove(gone);

        // a look every second while something downloads (sizes and speed); events alone are enough when idle
        Ui.Cancel(ref poll);
        if (tracked.Count > 0) poll = Ui.After(1, () => { poll = 0; Scan(); });
    }

    static string Title(string partial) => FinalPath(partial) is { } f ? Path.GetFileName(f) : "Download";

    public void Dispose() { watcher?.Dispose(); Ui.Cancel(ref poll); Ui.Cancel(ref soon); }
}
