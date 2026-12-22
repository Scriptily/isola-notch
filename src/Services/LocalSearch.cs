using System.IO.Enumeration;
using Isola.App;

namespace Isola.Services;

/// <summary>
/// Search for apps and files through Isola's own index: the apps in the Start menu and the files in the person's
/// main folders. It used to hand files to Everything (voidtools) when that was running; that was dropped, as the
/// launcher is for quick jumps to what people use, and a whole-disk index mostly added noise to it.
/// </summary>
public sealed class FileSearch
{
    public readonly LocalIndex Local;

    public FileSearch(LocalIndex local = null) { Local = local ?? new LocalIndex(); }

    /// <summary>Settings: files at all (off: apps only), and learning from what's opened.</summary>
    public Func<bool> Files = () => true, Learn = () => true;
    /// <summary>What's been opened from the launcher, to rank it higher next time (null: nothing is learned).</summary>
    public SearchMemory Memory;
    public bool Available => true;

    /// <summary>Recordings (development only) leave the line out.</summary>
    public bool HideNote { get; init; }

    /// <summary>A line for the search page while Isola's index is still being built, otherwise null.</summary>
    public string Note => HideNote || !Local.Building || Local.Built ? null : "Indexing your apps and folders";

    /// <summary>The last search's time, from typing to results (milliseconds; 0 not yet).</summary>
    public double LastIndexMs { get; private set; }

    public void Query(string text, int max, Action<List<SearchResult>> done)
    {
        Local.IncludeFiles = Files();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var mem = Learn() ? Memory : null;
        Local.Query(text, max, r => { LastIndexMs = sw.Elapsed.TotalMilliseconds; done(r); }, appsOnly: !Files(),
            boost: mem == null ? null : r => mem.Boost(text, r));
    }

    /// <summary>A result was opened from the launcher for what was typed: learned, while learning is on.</summary>
    public void Opened(string query, SearchResult r) { if (Learn()) Memory?.Opened(query, r); }

    /// <summary>Starts the index ahead of the first search: the apps always, the folders when files are searched.</summary>
    public void Warm() { Local.IncludeFiles = Files(); Local.EnsureFresh(); }

    /// <summary>
    /// The launcher opened: a file saved a moment ago should be in it. An index that's quick to build is built again
    /// when it's a minute old; a slow one no more than a fiftieth of the time.
    /// </summary>
    public void LauncherOpened()
    {
        Local.IncludeFiles = Files();
        Local.EnsureFresh(TimeSpan.FromSeconds(Math.Max(60, Local.BuildTime.TotalSeconds * 50)));
    }
}

/// <summary>
/// The island's own index: installed apps (Start menu shortcuts and Store
/// apps) and the files in your own folders (Desktop, Documents, Downloads,
/// Pictures, Music, Videos, OneDrive). Not a whole-disk index, on purpose: the
/// launcher is for what people use, and system and program files only crowded
/// it. A walk of those folders in the background, apps first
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
    /// <summary>Built once already: a refresh goes on behind the one in use.</summary>
    public bool Built => builtAt != DateTime.MinValue;
    /// <summary>How long the last build took.</summary>
    public TimeSpan BuildTime { get; private set; }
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

    public void EnsureFresh(TimeSpan? olderThan = null)
    {
        if (Building) return;
        var after = olderThan is { } o && o < RefreshAfter ? o : RefreshAfter;
        if (DateTime.Now - builtAt < after) return;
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
            bool first; lock (gate) first = files.Count == 0;
            foreach (var root in includeFiles ? Roots : Array.Empty<string>())
            {
                foreach (var r in Walk(root))
                {
                    f.Add(r);
                    if (f.Count >= MaxFiles) break;
                    // the first time, searchable while it grows. A refresh keeps the full list until the new one is
                    // whole: swapped for its first 5,000, files went missing for seconds every ten minutes
                    if (first && f.Count % 5000 == 0) lock (gate) files = new List<SearchResult>(f);
                }
                if (f.Count >= MaxFiles) break;
            }
            lock (gate) files = includeFiles ? f : new();
            builtAt = DateTime.Now; BuildTime = sw.Elapsed;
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

    public void Query(string text, int max, Action<List<SearchResult>> done, bool appsOnly = false, Func<SearchResult, double> boost = null)
    {
        EnsureFresh();
        string q = text.Trim();
        if (q.Length == 0) { done(new()); return; }
        List<SearchResult> a, f;
        lock (gate) { a = apps; f = appsOnly ? new() : files; }
        Task.Run(() => Match(a, f, q, max, boost)).ContinueWith(t => Ui.Post(() => done(t.IsCompletedSuccessfully ? t.Result : new())));
    }

    /// <summary>
    /// Files: every word of the query in the name, in any order. Apps also by their words' first letters ("tm") and
    /// shortened words ("vs code"), which found nothing before. Ranked by <see cref="SearchRank.Rank"/>, plus what's
    /// been learned (<paramref name="boost"/>) before the list is cut to <paramref name="max"/>: added after, a habit
    /// could only reorder results that had already made the cut.
    /// </summary>
    internal static List<SearchResult> Match(IEnumerable<SearchResult> apps, IEnumerable<SearchResult> files, string q, int max, Func<SearchResult, double> boost = null)
    {
        var words = Letters.Bare(q).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Hit(SearchResult r) { string n = Letters.Bare(r.Display); foreach (var w in words) if (n.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) return false; return true; }
        var hits = new List<SearchResult>();
        foreach (var r in apps) if (Hit(r) || SearchRank.NameMatch(r.Display, q, true) > 0) hits.Add(r);
        foreach (var r in files) if (Hit(r)) hits.Add(r);
        // scored on copies: the index's own are shared, and two searches running at once (typing fast) wrote their
        // scores over each other's
        for (int i = 0; i < hits.Count; i++) { hits[i] = hits[i].Copy(); hits[i].Score = SearchRank.Rank(hits[i], q); }
        // the letters somewhere inside a long name, and nothing better: not a result for one or two letters
        hits.RemoveAll(r => r.Match == 0 && q.Trim().Length < 3);
        // a guess at a mistyped name, only when nothing has the letters as typed
        if (hits.Any(r => r.Match != SearchRank.Typo)) hits.RemoveAll(r => r.Match == SearchRank.Typo);
        if (boost != null) foreach (var r in hits) r.Score += boost(r);
        return hits.OrderByDescending(r => r.Score).Take(max).ToList();
    }
}
