using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace Isola.App;

public enum LogLevel { Debug, Info, Warn, Error }

/// <summary>
/// Verbose log in the data folder (isola.log, see Paths): today's lines, each earlier day in its own file
/// (isola.log.2026-12-20), kept three days. It used to be four files of 1 MB, which verbose logging filled in
/// anything from hours to days, so how far back a log went was luck. A day's file past 8 MB, or all of them past
/// 64 MB, gives up its oldest lines first, so a chatty day can't fill a disk.
/// Writes go through a queue to a background thread so a slow disk can never
/// stall a frame, and each write is pushed through Windows' cache to the disk
/// itself: a PC switched off by its power button, or a driver taking Windows
/// down, loses whatever was still in that cache, which is the part that says
/// what happened. Error lines and crash reports are written on the spot, and
/// <see cref="First"/> puts a line on disk before something risky starts.
/// </summary>
public static class Log
{
    static readonly ConcurrentQueue<string> queue = new();
    static readonly AutoResetEvent waiting = new(false);
    const int MostWaiting = 4096;
    static string path;
    static Thread writer;
    public static LogLevel MinLevel = LogLevel.Debug;
    public static bool Echo;              // also write to stdout (tests, --console)
    public static Action<string> Sink;    // tests capture lines here
    internal static long MaxBytes = 8 << 20, MaxTotal = 64 << 20;
    internal static TimeSpan KeepFor = TimeSpan.FromDays(3);
    /// <summary>Tests move the day.</summary>
    internal static Func<DateTime> Now = () => DateTime.Now;
    static readonly object fileLock = new();

    public static string FilePath => path;
    /// <summary>Tests: write to another file for a while; gives back the one it was.</summary>
    internal static string UseFileForTest(string file) { lock (fileLock) { Flush(); var was = path; path = file; return was; } }

    // ---- keeping private things out ------------------------------------------------------------------------
    // The log is what gets attached to a bug report, so it holds how Isola behaved, not what's yours: the Windows
    // account and computer names, the Home Assistant address and the Spotify account are replaced wherever they'd
    // appear, a phone's owner is taken off its Bluetooth name, and song titles and searches are written as
    // fingerprints (the same title, the same fingerprint, so a log can still be followed).

    static readonly ConcurrentDictionary<string, string> hidden = new(StringComparer.OrdinalIgnoreCase);
    static readonly System.Text.RegularExpressions.Regex owner = new(
        @"\b[\p{L}\p{N}][\p{L}\p{N} .\-]{0,30}['’]s (?=(iPhone|iPad|Mac|MacBook|iMac|Watch|AirPods|Galaxy|Pixel|Phone|Buds|PC|Laptop|Desktop|Surface|Tablet|Headphones|Speaker)\b)",
        System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>A value never to be written as it is (an address, an account): <paramref name="placeholder"/> instead.</summary>
    public static void Hide(string value, string placeholder)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length < 3) return;
        hidden[value.Trim()] = placeholder;
    }

    /// <summary>A private text (a song title, a search) as a fingerprint: its length and a short hash, never the words.</summary>
    public static string Private(string s)
    {
        if (string.IsNullOrEmpty(s)) return "\"\"";
        var h = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(s));
        return $"<{s.Length} chars #{Convert.ToHexString(h, 0, 3).ToLowerInvariant()}>";
    }

    /// <summary>The line with everything registered with <see cref="Hide"/> replaced, and owners taken off device names.</summary>
    public static string Scrub(string msg)
    {
        if (string.IsNullOrEmpty(msg)) return msg;
        // longest first: an address before the host inside it
        foreach (var kv in hidden.OrderByDescending(k => k.Key.Length))
            if (msg.Contains(kv.Key, StringComparison.OrdinalIgnoreCase)) msg = msg.Replace(kv.Key, kv.Value, StringComparison.OrdinalIgnoreCase);
        if (msg.Contains("s ", StringComparison.Ordinal)) msg = owner.Replace(msg, "<owner>'s ");
        return msg;
    }

    public static void Init(string file)
    {
        path = file;
        Hide(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%USERPROFILE%");
        Hide(Environment.MachineName, "<pc>");
        writer = new Thread(Pump) { IsBackground = true, Name = "log", Priority = ThreadPriority.BelowNormal };
        writer.Start();
        ThreadPool.QueueUserWorkItem(_ => { lock (fileLock) Prune(); });
    }

    public static void D(string area, string msg) => Write(LogLevel.Debug, area, msg);
    public static void I(string area, string msg) => Write(LogLevel.Info, area, msg);
    public static void W(string area, string msg) => Write(LogLevel.Warn, area, msg);
    public static void E(string area, string msg, Exception ex = null) => Write(LogLevel.Error, area, ex == null ? msg : $"{msg}: {Describe(ex)}");

    public static string Describe(Exception ex)
    {
        var sb = new StringBuilder();
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (sb.Length > 0) sb.Append(" <- ");
            sb.Append(e.GetType().Name).Append(" 0x").Append(e.HResult.ToString("X8")).Append(": ").Append(e.Message.Trim());
        }
        if (ex.StackTrace != null) sb.Append('\n').Append(ex.StackTrace);
        return sb.ToString();
    }

    public static void Write(LogLevel level, string area, string msg)
    {
        if (level < MinLevel) return;
        string tag = level switch { LogLevel.Debug => "DBG", LogLevel.Info => "INF", LogLevel.Warn => "WRN", _ => "ERR" };
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {tag} [{area,-10}] {Scrub(msg)}";
        Sink?.Invoke(line);
        if (Echo) Console.WriteLine(line);
        if (path == null) return;
        if (level == LogLevel.Error) { Flush(); AppendNow(line); return; }
        if (queue.Count < MostWaiting) queue.Enqueue(line);
        waiting.Set();
    }

    /// <summary>
    /// For the line that comes before something a driver might not survive: back once it's on disk, or after
    /// <paramref name="patience"/> ms, as a disk that's asleep mustn't hold up what the line is about.
    /// </summary>
    public static void First(string area, string msg, int patience = 50)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} DBG [{area,-10}] {Scrub(msg)}";
        Sink?.Invoke(line);
        if (Echo) Console.WriteLine(line);
        if (path == null) return;
        var there = new ManualResetEventSlim(false);
        ThreadPool.UnsafeQueueUserWorkItem(_ => { Flush(); AppendNow(line); there.Set(); }, null);
        there.Wait(patience);
    }

    /// <summary>Synchronous write for crash handlers, where the writer thread may never run again.</summary>
    public static void Crash(string what, Exception ex)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} ERR [crash     ] {Scrub($"{what}: {(ex == null ? "(no exception)" : Describe(ex))}")}";
        Sink?.Invoke(line);
        if (Echo) Console.WriteLine(line);
        if (path != null) { Flush(); AppendNow(line); }
    }

    public static void Flush()
    {
        // under the lock from taking the lines to writing them, or a line taken a moment earlier elsewhere lands after these
        lock (fileLock)
        {
            var sb = new StringBuilder();
            while (queue.TryDequeue(out var l)) sb.Append(l).Append('\n');
            if (sb.Length > 0) AppendRaw(sb.ToString());
        }
    }

    static void Pump()
    {
        while (true)
        {
            waiting.WaitOne();
            Thread.Sleep(40);   // lines come in bursts: one trip to the disk for each burst
            if (path != null) Flush();
        }
    }

    static void AppendNow(string line) => AppendRaw(line + "\n");

    /// <summary>What has been written and pushed to the disk itself, for tests.</summary>
    internal static int ToDisk;
    /// <summary>Tests only: a disk that takes this long to answer.</summary>
    internal static int SlowDisk;

    static void AppendRaw(string text)
    {
        lock (fileLock)
        {
            if (SlowDisk > 0) Thread.Sleep(SlowDisk);
            try
            {
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 0 && (fi.LastWriteTime.Date < Now().Date || fi.Length > MaxBytes)) Rotate(fi.LastWriteTime.Date);
                using var f = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 1);
                f.Write(Encoding.UTF8.GetBytes(text));
                f.Flush(flushToDisk: true);
                ToDisk++;
            }
            catch (Exception ex) { Debug.WriteLine("log write failed: " + ex.Message); }
        }
    }

    /// <summary>The day's file set aside under its date (a second one that day: .2, .3), then the old ones pruned.</summary>
    static void Rotate(DateTime day)
    {
        try
        {
            string to = $"{path}.{day:yyyy-MM-dd}";
            for (int n = 2; File.Exists(to); n++) to = $"{path}.{day:yyyy-MM-dd}.{n}";
            try { File.Move(path, to); }
            catch { File.Copy(path, to, true); File.WriteAllText(path, ""); }   // something has it open without sharing a delete
        }
        catch { }
        Prune();
    }

    /// <summary>The earlier days' files, oldest first.</summary>
    internal static List<FileInfo> Older()
    {
        try
        {
            var dir = new DirectoryInfo(Path.GetDirectoryName(path)!);
            return dir.GetFiles(Path.GetFileName(path) + ".*").OrderBy(f => f.LastWriteTime).ToList();
        }
        catch { return new(); }
    }

    /// <summary>Gone: what's older than <see cref="KeepFor"/>, then the oldest while they all come to more than <see cref="MaxTotal"/>.</summary>
    static void Prune()
    {
        if (path == null) return;
        var old = Older();
        foreach (var f in old.ToList())
            if (Now() - f.LastWriteTime > KeepFor) { try { f.Delete(); old.Remove(f); } catch { } }
        long total = old.Sum(f => f.Length) + (File.Exists(path) ? new FileInfo(path).Length : 0);
        foreach (var f in old)
        {
            if (total <= MaxTotal) break;
            try { total -= f.Length; f.Delete(); } catch { }
        }
    }

    /// <summary>
    /// The log's last <paramref name="chars"/> characters, for a report: from the day before too when today's file is
    /// still short (a problem just before midnight, reported just after).
    /// </summary>
    public static string Tail(int chars)
    {
        Flush();
        var parts = new List<string>();
        int left = chars;
        lock (fileLock)
        {
            foreach (var f in new[] { path }.Concat(Older().AsEnumerable().Reverse().Select(o => o.FullName)))
            {
                if (left <= 0) break;
                string text = ReadEnd(f, left);
                if (text.Length == 0) continue;
                parts.Insert(0, text);
                left -= text.Length;
            }
        }
        return string.Concat(parts);
    }

    static string ReadEnd(string file, int chars)
    {
        try
        {
            using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long bytes = Math.Min(f.Length, (long)chars * 4);   // UTF-8: a character is at most 4 bytes
            f.Seek(-bytes, SeekOrigin.End);
            using var r = new StreamReader(f, Encoding.UTF8);
            string s = r.ReadToEnd();
            if (bytes < f.Length) { int nl = s.IndexOf('\n'); if (nl >= 0) s = s[(nl + 1)..]; }   // from a whole line
            if (s.Length > chars) { s = s[^chars..]; int nl = s.IndexOf('\n'); if (nl >= 0 && nl < s.Length - 1) s = s[(nl + 1)..]; }
            return s;
        }
        catch { return ""; }
    }
}
