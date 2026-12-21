using System.IO.Enumeration;
using Isola.App;

namespace Isola.Services;

/// <summary>
/// Search for apps and files: Everything when it is running (and wanted), otherwise the
/// island's own index. Without Everything, search used to say so and find
/// nothing at all - not even apps, which also came from Everything. Everything is an
/// optional third-party app: Isola works the same without it, and only mentions it to
/// someone who has it and asked for it.
/// </summary>
public sealed class FileSearch
{
    public readonly EverythingSearch Everything;
    public readonly LocalIndex Local;
    readonly Func<bool> everythingUp;

    public FileSearch(EverythingSearch everything, LocalIndex local = null, Func<bool> everythingUp = null)
    {
        Everything = everything;
        Local = local ?? new LocalIndex();
        this.everythingUp = everythingUp ?? (() => Everything?.Available == true);
    }

    /// <summary>Settings: files at all (off: apps only), and Everything for them.</summary>
    public Func<bool> Files = () => true, WantEverything = () => true;
    /// <summary>Whether Everything is installed (it reads the registry: asked at most twice a minute).</summary>
    public Func<bool> EverythingInstalled = () => false;
    bool installed; double installedAt = double.NegativeInfinity;
    bool Installed()
    {
        double now = Environment.TickCount64 / 1000.0;
        if (now - installedAt > 30) { installedAt = now; try { installed = EverythingInstalled(); } catch { installed = false; } }
        return installed;
    }

    public bool UsingEverything => Files() && WantEverything() && everythingUp();
    public bool Available => true;

    /// <summary>Recordings (development only) leave the line out: they run without Everything so no real file shows.</summary>
    public bool HideNote { get; init; }

    /// <summary>
    /// A line for the search page, or null: while Isola's index is still being built, or when Everything is
    /// installed and turned on but not running. Without Everything installed there's nothing to say: the index
    /// is simply how search works.
    /// </summary>
    public string Note
    {
        get
        {
            if (UsingEverything || HideNote) return null;
            bool idle = Files() && WantEverything() && Installed();
            if (Local.Building) return idle ? "Everything isn't running: searching your apps and folders (still indexing)" : "Indexing your apps and folders";
            return idle ? "Everything isn't running: searching your apps and folders" : null;
        }
    }

    /// <summary>The last search's time, from typing to results, by where it was answered (milliseconds; 0 not yet).</summary>
    public double LastIndexMs { get; private set; }
    public double LastEverythingMs { get; private set; }
    /// <summary>Tests: Everything's answers without Everything.</summary>
    internal Action<string, int, Action<List<SearchResult>>> AskEverything;

    public void Query(string text, int max, Action<List<SearchResult>> done)
    {
        bool ev = UsingEverything;
        // with Everything the folders needn't be walked; its files and Isola's apps are merged
        Local.IncludeFiles = Files() && !ev;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (!ev) { Local.Query(text, max, r => { LastIndexMs = sw.Elapsed.TotalMilliseconds; done(r); }, appsOnly: !Files()); return; }
        (AskEverything ?? Everything.Query)(text, max, r =>
        {
            // Everything can close between the check and the query: Isola's index then
            if (r == null) { Local.IncludeFiles = Files(); Local.Query(text, max, done); return; }
            Local.Query(text, max, apps =>
            {
                LastEverythingMs = sw.Elapsed.TotalMilliseconds;
                done(apps.Concat(r).OrderByDescending(x => x.Score).Take(max).ToList());
            }, appsOnly: true);
        });
    }

    /// <summary>
    /// Times Isola's own index against Everything on this PC, for Settings: a fresh index built (and let go after),
    /// then the same searches through each. So whether Everything is worth having is a measurement, not a guess.
    /// </summary>
    public void Compare(Action<SearchSpeed> done)
    {
        Task.Run(() =>
        {
            var idx = new LocalIndex { Roots = Local.Roots };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            idx.BuildNow();
            double build = sw.Elapsed.TotalMilliseconds;
            var (a, f) = idx.Snapshot();
            LocalIndex.Match(a, f, "x", 12);   // the first search pays for warming up; it isn't the one that's timed
            sw.Restart();
            const int rounds = 3;
            for (int r = 0; r < rounds; r++) foreach (var w in SpeedWords) LocalIndex.Match(a, f, w, 12);
            double per = sw.Elapsed.TotalMilliseconds / (rounds * SpeedWords.Length);
            int items = a.Count + f.Count;
            Ui.Post(() =>
            {
                if (Everything?.Available != true) { done(new SearchSpeed(items, build, per, false, 0)); return; }
                // one after another: Everything answers one search at a time
                double total = 0; int k = 0;
                void Next()
                {
                    if (k == SpeedWords.Length) { done(new SearchSpeed(items, build, per, true, total / SpeedWords.Length)); return; }
                    var t = System.Diagnostics.Stopwatch.StartNew();
                    Everything.Query(SpeedWords[k++], 12, r =>
                    {
                        total += t.Elapsed.TotalMilliseconds;
                        if (r == null) { done(new SearchSpeed(items, build, per, false, 0)); return; }
                        Next();
                    });
                }
                Next();
            });
        });
    }

    internal static readonly string[] SpeedWords = { "set", "doc", "png", "read", "log" };

    /// <summary>Starts the built-in index ahead of the first search: the apps always, the folders when Everything won't be searching them.</summary>
    public void Warm() { Local.IncludeFiles = Files() && !UsingEverything; Local.EnsureFresh(); }

    public unsafe void OnCopyData(Native.COPYDATASTRUCT* cds, nint sender) => Everything?.OnCopyData(cds, sender);
}

/// <summary>Isola's index (its size, how long it took to build, a search's time) against Everything's search time, in ms.</summary>
public sealed record SearchSpeed(int Items, double BuildMs, double IndexMs, bool Everything, double EverythingMs)
{
    static string Ms(double ms) => ms < 1 ? "under 1 ms" : ms < 10 ? $"{ms:0.#} ms" : $"{ms:0} ms";

    /// <summary>What Settings says after comparing: both measured, and which is worth it.</summary>
    public string Describe()
    {
        string isola = $"Isola: {Items:N0} items in your folders, {Ms(IndexMs)} a search";
        if (!Everything) return $"{isola}, ready {(BuildMs < 1000 ? "in under a second" : $"{BuildMs / 1000:0} s")} after starting. Everything isn't running to compare";
        string verdict = EverythingMs < 100 && IndexMs < 100 ? "Both feel instant; Everything only adds files outside those folders"
            : EverythingMs < IndexMs ? "Everything is faster here, and finds files outside those folders"
            : "Isola is faster here; Everything only adds files outside those folders";
        return $"{isola}. Everything: every drive, {Ms(EverythingMs)}. {verdict}";
    }
}

/// <summary>
/// The island's own index, for when Everything isn't running: installed apps
/// (Start menu shortcuts and Store apps) and the files in your own folders
/// (Desktop, Documents, Downloads, Pictures, Music, Videos, OneDrive). Not a
/// whole-disk index like Everything's, which needs its service to read the
/// drive's file table: a walk of those folders in the background, apps first
/// so they are searchable within a second, refreshed every ten minutes.
/// </summary>
public sealed class LocalIndex
{
    readonly object gate = new();
    List<SearchResult> apps = new(), files = new();
    Task building;
    DateTime builtAt = DateTime.MinValue;
    public TimeSpan RefreshAfter = TimeSpan.FromMinutes(10);
    public int MaxFiles = 250_000;
    public IReadOnlyList<string> Roots = DefaultRoots();
    public bool IncludeApps = true;
    bool includeFiles = true;
    /// <summary>Off (apps only, in Settings): the folders aren't walked, and what was found is let go.</summary>
    public bool IncludeFiles
    {
        get => includeFiles;
        set
        {
            if (value == includeFiles) return;
            includeFiles = value;
            if (value) builtAt = DateTime.MinValue;   // walk them at the next search
            else lock (gate) files = new();
        }
    }
    public bool Building => building is { IsCompleted: false };
    public int Count { get { lock (gate) return apps.Count + files.Count; } }

    static readonly string[] StartMenuDirs =
    {
        Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
    };

    public static IReadOnlyList<string> DefaultRoots()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var all = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(home, "Downloads"), Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetEnvironmentVariable("OneDrive") ?? "",
        }.Where(d => d.Length > 0 && Directory.Exists(d)).Select(d => Path.GetFullPath(d).TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // Documents inside OneDrive (folder backup) would be walked twice
        return all.Where(d => !all.Any(o => o != d && d.StartsWith(o + "\\", StringComparison.OrdinalIgnoreCase))).ToList();
    }

    public void EnsureFresh()
    {
        if (Building) return;
        if (DateTime.Now - builtAt < RefreshAfter) return;
        building = Task.Run(Build);
    }

    /// <summary>Builds the index on this thread (tests; the app builds in the background).</summary>
    internal void BuildNow() => Build();
    internal (List<SearchResult>, List<SearchResult>) Snapshot() { lock (gate) return (apps, files); }
    /// <summary>Tests: these apps and files, as if just built.</summary>
    internal void SetForTest(List<SearchResult> a, List<SearchResult> f) { lock (gate) { apps = a; files = f; } builtAt = DateTime.Now; }

    void Build()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (IncludeApps)
            {
                var a = new List<SearchResult>();
                var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var dir in StartMenuDirs.Where(Directory.Exists))
                    foreach (var lnk in SafeFiles(dir, "*.lnk"))
                    {
                        var r = new SearchResult { Name = Path.GetFileName(lnk), Folder = Path.GetDirectoryName(lnk) ?? "", IsApp = true, Modified = DateTime.MinValue };
                        if (titles.Add(r.Display)) a.Add(r);
                    }
                foreach (var (title, aumid) in StoreApps())
                    if (titles.Add(title)) a.Add(new SearchResult { Name = aumid, Title = title, Folder = "shell:AppsFolder", IsApp = true, Modified = DateTime.MinValue });
                lock (gate) apps = a;
            }
            var f = new List<SearchResult>();
            foreach (var root in includeFiles ? Roots : Array.Empty<string>())
            {
                foreach (var r in Walk(root))
                {
                    f.Add(r);
                    if (f.Count >= MaxFiles) break;
                    if (f.Count % 5000 == 0) lock (gate) files = new List<SearchResult>(f);   // searchable while it grows
                }
                if (f.Count >= MaxFiles) break;
            }
            lock (gate) files = includeFiles ? f : new();
            builtAt = DateTime.Now;
            Log.I("search", $"built-in index: {apps.Count} app(s), {f.Count} file(s) in {sw.ElapsedMilliseconds} ms");
        }
        catch (Exception ex) { Log.E("search", "built-in index failed", ex); builtAt = DateTime.Now; }
    }

    static IEnumerable<string> SafeFiles(string dir, string pattern)
    {
        try { return Directory.EnumerateFiles(dir, pattern, new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).ToList(); }
        catch { return Array.Empty<string>(); }
    }

    // folders that are all noise to a person searching for their own files
    static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase) { "node_modules", "__pycache__", "$RECYCLE.BIN", "obj", "packages", "venv", ".venv" };

    internal static IEnumerable<SearchResult> Walk(string root)
    {
        var opts = new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
        };
        var en = new FileSystemEnumerable<SearchResult>(root, (ref FileSystemEntry e) => new SearchResult
        {
            Name = e.FileName.ToString(), Folder = e.Directory.ToString(), IsFolder = e.IsDirectory,
            Size = e.IsDirectory ? -1 : e.Length, Modified = e.LastWriteTimeUtc.LocalDateTime,
        }, opts)
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) => e.FileName.Length > 0 && e.FileName[0] != '.',
            ShouldRecursePredicate = (ref FileSystemEntry e) => e.FileName.Length > 0 && e.FileName[0] != '.' && !SkipDirs.Contains(e.FileName.ToString()),
        };
        using var it = en.GetEnumerator();
        while (true)
        {
            SearchResult cur;
            try { if (!it.MoveNext()) yield break; cur = it.Current; }
            catch { yield break; }
            yield return cur;
        }
    }

    /// <summary>Store apps (Spotify from the Store, Settings, Calculator): what shell:AppsFolder lists, launchable by their app id.</summary>
    static List<(string title, string aumid)> StoreApps()
    {
        var list = new List<(string, string)>();
        try
        {
            var pm = new Windows.Management.Deployment.PackageManager();
            foreach (var p in pm.FindPackagesForUser(string.Empty))
            {
                try
                {
                    if (p.IsFramework || p.IsResourcePackage) continue;
                    foreach (var e in p.GetAppListEntriesAsync().AsTask().GetAwaiter().GetResult())
                    {
                        string t = e.DisplayInfo?.DisplayName;
                        if (!string.IsNullOrWhiteSpace(t) && !string.IsNullOrEmpty(e.AppUserModelId)) list.Add((t, e.AppUserModelId));
                    }
                }
                catch { }
            }
        }
        catch (Exception ex) { Log.D("search", "Store apps unavailable: " + ex.Message); }
        return list;
    }

    public void Query(string text, int max, Action<List<SearchResult>> done, bool appsOnly = false)
    {
        EnsureFresh();
        string q = text.Trim();
        if (q.Length == 0) { done(new()); return; }
        List<SearchResult> a, f;
        lock (gate) { a = apps; f = appsOnly ? new() : files; }
        Task.Run(() => Match(a, f, q, max)).ContinueWith(t => Ui.Post(() => done(t.IsCompletedSuccessfully ? t.Result : new())));
    }

    /// <summary>
    /// Files: every word of the query in the name, in any order. Apps also by their words' first letters ("tm") and
    /// shortened words ("vs code"), which found nothing before. Ranked as Everything's results are.
    /// </summary>
    internal static List<SearchResult> Match(IEnumerable<SearchResult> apps, IEnumerable<SearchResult> files, string q, int max)
    {
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Hit(SearchResult r) { string n = r.Display; foreach (var w in words) if (n.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) return false; return true; }
        var hits = new List<SearchResult>();
        foreach (var r in apps) if (Hit(r) || EverythingSearch.NameMatch(r.Display, q, true) > 0) hits.Add(r);
        foreach (var r in files) if (Hit(r)) hits.Add(r);
        foreach (var r in hits) r.Score = EverythingSearch.Rank(r, q);
        // the letters somewhere inside a long name, and nothing better: not a result for one or two letters
        hits.RemoveAll(r => r.Match == 0 && q.Trim().Length < 3);
        return hits.OrderByDescending(r => r.Score).Take(max).ToList();
    }
}
