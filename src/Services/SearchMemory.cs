using Isola.App;

namespace Isola.Services;

/// <summary>
/// What the launcher has learned from what you open: how often and how lately each app, file or folder was opened
/// from it, and which one you chose for what you typed. The next search ranks those higher: the one you picked for
/// the same words first, then picks for words that start the same way, then what you open often. Old habits fade
/// (half the weight after two weeks) and run out after about eight weeks unused, so a project you've moved on from
/// stops crowding the list.
///
/// It only reorders what already matches what you typed; it never adds a result. Kept on this PC in a file
/// encrypted to your Windows account (paths and searches are personal), capped in size, and never logged.
/// </summary>
public sealed class SearchMemory
{
    sealed class Use { public double Count; public double Last; }

    public const double HalfLifeDays = 14;
    public const int MaxItems = 600, MaxPicks = 1500;

    readonly object gate = new();
    readonly string file;
    readonly Dictionary<string, Use> items = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(string q, string key), Use> picks = new();

    /// <summary>Seconds since 1970, UTC. Tests set the clock.</summary>
    public Func<double> Now = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
    /// <summary>Writes the file. Tests leave it off; null saves nothing.</summary>
    public Action<string, IEnumerable<string>> Write = Isola.Shared.Vault.WriteLines;

    public SearchMemory(string path = null)
    {
        file = path;
        if (path == null) return;
        try { Load(Isola.Shared.Vault.ReadLines(path)); }
        catch (Exception ex) { Log.W("search", "search memory unreadable, starting empty: " + ex.Message); }
    }

    /// <summary>How many apps, files and folders it knows.</summary>
    public int Count { get { lock (gate) return items.Count; } }

    public static string KeyOf(SearchResult r) => r.FullPath;
    static string Clean(string q) => string.Join(' ', (q ?? "").Trim().ToLowerInvariant().Split(' ', '\t', '\n', '\r').Where(w => w.Length > 0));

    /// <summary>The result opened for what was typed (empty for a pinned app: counted, tied to no search).</summary>
    public void Opened(string query, SearchResult r)
    {
        string key = KeyOf(r), q = Clean(query);
        if (string.IsNullOrEmpty(key)) return;
        double now = Now();
        lock (gate)
        {
            Bump(items, key, now);
            if (q.Length > 0) Bump(picks, (q, key), now);
            Trim(items, MaxItems, now);
            Trim(picks, MaxPicks, now);
        }
        Save();
    }

    static void Bump<TK>(Dictionary<TK, Use> d, TK k, double now)
    {
        if (!d.TryGetValue(k, out var u)) d[k] = u = new Use();
        // the old count fades as it would have by now, then this open is added: a count that means "lately"
        u.Count = u.Count * Fade(now - u.Last) + 1;
        u.Last = now;
    }

    static double Fade(double seconds) => seconds <= 0 ? 1 : Math.Pow(0.5, seconds / 86400 / HalfLifeDays);
    /// <summary>Unused this long (four half-lives, about eight weeks), a habit counts for nothing and is dropped.</summary>
    static bool Gone(Use u, double now) => Fade(now - u.Last) < 1.0 / 16;

    static void Trim<TK>(Dictionary<TK, Use> d, int max, double now)
    {
        foreach (var k in d.Where(kv => Gone(kv.Value, now)).Select(kv => kv.Key).ToList()) d.Remove(k);
        if (d.Count <= max) return;
        foreach (var k in d.OrderBy(kv => kv.Value.Last).Take(d.Count - max).Select(kv => kv.Key).ToList()) d.Remove(k);
    }

    /// <summary>
    /// The extra score for a result of this search. The pick for the same words is worth enough to lead the list
    /// (an app's name matching well is worth 165 on the page); a pick for words starting the same way, half; how
    /// often it's opened at all, up to 40.
    /// </summary>
    public double Boost(string query, SearchResult r)
    {
        string key = KeyOf(r), q = Clean(query);
        double now = Now(), best = 0, often = 0;
        lock (gate)
        {
            if (items.Count == 0) return 0;
            if (items.TryGetValue(key, out var u) && !Gone(u, now)) often = Math.Min(40, 12 * Math.Log2(1 + u.Count * Fade(now - u.Last)));
            if (q.Length > 0)
                foreach (var ((pq, pk), p) in picks)
                {
                    if (!string.Equals(pk, key, StringComparison.OrdinalIgnoreCase) || Gone(p, now)) continue;
                    bool same = pq == q, near = !same && (pq.StartsWith(q, StringComparison.Ordinal) || q.StartsWith(pq, StringComparison.Ordinal));
                    if (!same && !near) continue;
                    double w = (200 + 20 * Math.Log2(p.Count)) * Fade(now - p.Last) * (same ? 1 : 0.5);
                    best = Math.Max(best, w);
                }
        }
        return best + often;
    }

    public void Forget()
    {
        lock (gate) { items.Clear(); picks.Clear(); }
        // a save still on its way would bring the file back
        lock (saving)
        {
            pending = null;
            try { if (file != null && File.Exists(file)) File.Delete(file); } catch (Exception ex) { Log.W("search", "couldn't delete the search memory: " + ex.Message); }
        }
    }

    // one line each, tab-separated: "i  count  last  path" and "q  count  last  search  path"
    void Load(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            var p = line.Split('\t');
            if (p.Length < 4 || !double.TryParse(p[1], System.Globalization.CultureInfo.InvariantCulture, out var c)
                || !double.TryParse(p[2], System.Globalization.CultureInfo.InvariantCulture, out var t)) continue;
            if (p[0] == "i") items[p[3]] = new Use { Count = c, Last = t };
            else if (p[0] == "q" && p.Length >= 5) picks[(p[3], p[4])] = new Use { Count = c, Last = t };
        }
    }

    internal List<string> Lines()
    {
        static string N(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        lock (gate)
            return items.Select(kv => $"i\t{N(kv.Value.Count)}\t{N(kv.Value.Last)}\t{kv.Key}")
                .Concat(picks.Select(kv => $"q\t{N(kv.Value.Count)}\t{N(kv.Value.Last)}\t{kv.Key.q}\t{kv.Key.key}")).ToList();
    }

    readonly object saving = new();
    List<string> pending;

    void Save()
    {
        if (file == null || Write == null) return;
        Volatile.Write(ref pending, Lines());
        // off the island's thread: the disk can be slow, and nothing waits for this. Each write takes the newest
        // lines, so two opens in quick succession can't land in the wrong order.
        Task.Run(() =>
        {
            lock (saving)
            {
                var lines = Interlocked.Exchange(ref pending, null);
                if (lines == null) return;
                try { Write(file, lines); } catch (Exception ex) { Log.W("search", "couldn't save the search memory: " + ex.Message); }
            }
        });
    }

    /// <summary>Tests: waits for a save on its way.</summary>
    internal void Flush() { SpinWait.SpinUntil(() => Volatile.Read(ref pending) == null, 3000); lock (saving) { } }
}
