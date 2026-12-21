using Isola.Shared;

namespace Isola.App;

/// <summary>
/// Lists Isola keeps on disk (downloads, the shelf, notes), written from a thread of their own. A save waits for the
/// disk itself (<see cref="Vault.WriteText"/>), up to a quarter of a second on a slow one: on the island's thread, once
/// per file, dropping forty files to convert froze it for seconds. Saves that come while one is being written are
/// folded into the newest; <see cref="Read"/> gives what was last saved, written yet or not.
/// </summary>
public static class LaterFile
{
    static readonly object gate = new();
    static readonly Dictionary<string, string> waiting = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, string> writing = new(StringComparer.OrdinalIgnoreCase);
    static Task worker = Task.CompletedTask;

    public static void Write(string path, string text)
    {
        lock (gate)
        {
            waiting[path] = text;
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
            try { Vault.WriteText(path, text); }
            catch (Exception ex) { Log.W("save", $"{Path.GetFileName(path)}: {ex.Message}"); }
            finally { lock (gate) writing.Remove(path); }
        }
    }

    /// <summary>The file's text as last saved: what's still on its way to the disk, else the file's. Null if there's none.</summary>
    public static string Read(string path)
    {
        lock (gate)
        {
            if (waiting.TryGetValue(path, out var w)) return w;
            if (writing.TryGetValue(path, out w)) return w;
        }
        return Vault.ReadText(path);
    }

    /// <summary>Waits for everything saved to be written (closing, signing out), for as long as it's worth waiting.</summary>
    public static bool Flush(int milliseconds = 3000)
    {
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
