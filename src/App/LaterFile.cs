using Isola.Shared;

namespace Isola.App;

/// <summary>
/// Lists Isola keeps on disk (downloads, the shelf, notes), written from a thread of their own. A save waits for the
/// disk itself (<see cref="Vault.WriteText"/>), up to a quarter of a second on a slow one: on the island's thread, once
/// per file, dropping forty files to convert froze it for seconds. Saves that come while one is being written are
/// folded into the newest; <see cref="Read"/> gives what was last saved, written yet or not. One that can't be written
/// (a full disk, a file another program holds) is kept and tried again: dropped, a note stayed on the island until the
/// next restart and was never seen again.
/// </summary>
public static class LaterFile
{
    static readonly object gate = new();
    static readonly Dictionary<string, string> waiting = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, string> writing = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, string> failed = new(StringComparer.OrdinalIgnoreCase);
    static Task worker = Task.CompletedTask;
    static Timer again;
    /// <summary>Milliseconds until saves that failed are tried again (tests don't wait).</summary>
    internal static int RetryAfter = 15000;
    const int Patience = 20000;

    public static void Write(string path, string text)
    {
        lock (gate)
        {
            waiting[path] = text; failed.Remove(path);
            if (worker.IsCompleted) worker = Task.Run(Work);
        }
    }

    static void Work()
    {
        while (true)
        {
            string path, text;
            lock (gate)
            {
                if (waiting.Count == 0) { worker = Task.CompletedTask; return; }   // decided under the lock: a save right after starts a new one
                (path, text) = waiting.First();
                waiting.Remove(path);
                writing[path] = text;
            }
            try { Vault.WriteText(path, text, keep: true, Patience); }   // not the island's thread: a slow disk is waited for
            catch (Exception ex)
            {
                Log.W("save", $"{Path.GetFileName(path)}: {ex.Message}");
                lock (gate)
                    if (!waiting.ContainsKey(path))   // a newer one is on its way otherwise
                    {
                        failed[path] = text;
                        again ??= new Timer(_ => Retry());
                        again.Change(RetryAfter, Timeout.Infinite);
                    }
            }
            finally { lock (gate) writing.Remove(path); }
        }
    }

    static void Retry()
    {
        lock (gate)
        {
            foreach (var (path, text) in failed) waiting.TryAdd(path, text);
            failed.Clear();
            if (waiting.Count > 0 && worker.IsCompleted) worker = Task.Run(Work);
        }
    }

    /// <summary>The file's text as last saved: what's still on its way to the disk, else the file's. Null if there's none.</summary>
    public static string Read(string path)
    {
        lock (gate)
        {
            if (waiting.TryGetValue(path, out var w)) return w;
            if (writing.TryGetValue(path, out w)) return w;
            if (failed.TryGetValue(path, out w)) return w;
        }
        return Vault.ReadText(path);
    }

    /// <summary>Waits for everything saved to be written (closing, signing out), for as long as it's worth waiting.</summary>
    public static bool Flush(int milliseconds = 3000)
    {
        Retry();   // what couldn't be written gets its last chance
        long until = Environment.TickCount64 + milliseconds;
        while (true)
        {
            Task t;
            lock (gate) { if (waiting.Count == 0 && writing.Count == 0) return true; t = worker; }
            long left = until - Environment.TickCount64;
            if (left <= 0) return false;
            t.Wait((int)Math.Min(left, 50));
        }
    }
}

/// <summary>A new file, all of it or none: a disk that filled up left an empty picture in the folder, and a power cut one full of zeros.</summary>
public static class WholeFile
{
    public static void Write(string path, byte[] bytes) => SafeFile.Write(path, bytes);

    /// <summary>Why a file couldn't be written, for the person looking.</summary>
    public static string InWords(Exception ex) =>
        Services.Downloads.IsFull(ex) ? "the disk is full" : ex is UnauthorizedAccessException ? "Windows didn't allow it" : "the file couldn't be written";
}
