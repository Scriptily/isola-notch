using Isola.App;

namespace Isola.Services;

/// <summary>
/// What's known of a file while it's on screen: whether it's there, its size, how many files a folder holds. A list
/// is drawn many times a second and asked the disk every time, for every row; with a file on a network drive that had
/// gone away, each of those questions took Windows seconds, and the island stood still. Files on this PC's own drives
/// are looked at once a second. Anything slower (a network or USB drive, counting a folder) is looked at on a thread
/// of its own, and until it answers, the file is taken to be there.
/// </summary>
public static class FileFacts
{
    /// <summary><c>Size</c> and <c>Count</c> are -1 until they're known.</summary>
    public readonly record struct Fact(bool Exists, bool Folder, long Size, int Count, DateTime Written);

    sealed class Entry { public Fact Fact; public double At = double.NegativeInfinity, CountedAt = double.NegativeInfinity; public bool Asking, Counting, Known; }
    static readonly Dictionary<string, Entry> seen = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, bool> own = new(StringComparer.OrdinalIgnoreCase);
    internal const double Fresh = 1, SlowFresh = 4, CountFresh = 15;
    /// <summary>A folder with more than this isn't counted to the end.</summary>
    public const int MaxCount = 1000;
    /// <summary>Something looked at in the background has changed: draw again (on the UI thread).</summary>
    public static Action Changed;
    /// <summary>Whether a drive is this PC's own and answers at once (tests stand in for one that doesn't).</summary>
    internal static Func<string, bool> OwnDrive = root => { try { return new DriveInfo(root).DriveType is DriveType.Fixed or DriveType.Ram; } catch { return false; } };
    internal static Func<string, Fact> Look = Read;

    public static Fact Of(string path)
    {
        if (string.IsNullOrEmpty(path)) return default;
        double now = Ui.Clock.Now;
        Entry e;
        bool slow;
        lock (seen)
        {
            if (!seen.TryGetValue(path, out e)) { if (seen.Count > 600) seen.Clear(); seen[path] = e = new Entry { Fact = new(true, false, -1, -1, default) }; }
            string root = Path.GetPathRoot(path) ?? "";
            if (!own.TryGetValue(root, out bool mine)) own[root] = mine = !root.StartsWith(@"\\") && OwnDrive(root);
            slow = !mine;
            if (now < e.At) e.At = e.CountedAt = double.NegativeInfinity;   // a test's clock started over
            if (now - e.At >= (slow ? SlowFresh : Fresh))
            {
                if (!slow) { var was = e.Fact; e.Fact = Look(path) with { Count = was.Count }; e.At = now; e.Known = true; }
                else if (!e.Asking) { e.Asking = true; Task.Run(() => Later(path, e)); }
            }
            if (e.Known && e.Fact.Folder && !e.Counting && now - e.CountedAt >= CountFresh) { e.Counting = true; Task.Run(() => Count(path, e)); }
            return e.Fact;
        }
    }

    /// <summary>Forget what's known of a file Isola just changed.</summary>
    public static void Forget(string path) { lock (seen) if (path != null) seen.Remove(path); }
    internal static void Reset() { lock (seen) { seen.Clear(); own.Clear(); } }

    static void Later(string path, Entry e)
    {
        var f = Look(path);
        bool news;
        lock (seen) { news = !e.Known || e.Fact.Exists != f.Exists || e.Fact.Size != f.Size; e.Fact = f with { Count = e.Fact.Count }; e.At = Ui.Clock.Now; e.Known = true; e.Asking = false; }
        if (news) Ui.Post(() => Changed?.Invoke());
    }

    static void Count(string path, Entry e)
    {
        int n = -1;
        try { n = Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Take(MaxCount).Count(); } catch { }
        bool news;
        lock (seen) { news = e.Fact.Count != n; e.Fact = e.Fact with { Count = n }; e.CountedAt = Ui.Clock.Now; e.Counting = false; }
        if (news) Ui.Post(() => Changed?.Invoke());
    }

    static Fact Read(string path)
    {
        try
        {
            var f = new FileInfo(path);
            if (f.Exists) return new(true, false, f.Length, -1, f.LastWriteTimeUtc);
            var d = new DirectoryInfo(path);
            return d.Exists ? new(true, true, -1, -1, d.LastWriteTimeUtc) : default;
        }
        catch { return default; }
    }
}
