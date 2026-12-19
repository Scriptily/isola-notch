using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace Isola.App;

public enum LogLevel { Debug, Info, Warn, Error }

/// <summary>
/// Verbose, rotating log in the data folder (isola.log, 1 MB x 4; see Paths).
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
    const long MaxBytes = 1 << 20;
    const int Keep = 4;
    static readonly object fileLock = new();

    public static string FilePath => path;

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
                if (fi.Exists && fi.Length > MaxBytes) Rotate();
                using var f = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 1);
                f.Write(Encoding.UTF8.GetBytes(text));
                f.Flush(flushToDisk: true);
                ToDisk++;
            }
            catch (Exception ex) { Debug.WriteLine("log write failed: " + ex.Message); }
        }
    }

    static void Rotate()
    {
        try
        {
            for (int i = Keep - 1; i >= 1; i--)
            {
                string from = i == 1 ? path : $"{path}.{i - 1}", to = $"{path}.{i}";
                if (File.Exists(from)) { File.Copy(from, to, true); }
            }
            File.WriteAllText(path, "");
        }
        catch { }
    }
}
