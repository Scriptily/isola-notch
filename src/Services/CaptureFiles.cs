using Isola.App;
using Isola.Shared;

namespace Isola.Services;

/// <summary>
/// Where screenshots and recordings are kept: Pictures\Isola and Videos\Isola, or the folders picked in Settings. They
/// were in Isola's own data folder, which nobody finds, and which Windows deletes with everything in it when the Store
/// version is uninstalled.
/// A folder that can't be written to (its drive is unplugged, Windows' ransomware protection guards it) never costs a
/// capture: it goes to Isola's own folder instead, and moves over at a later start.
/// </summary>
public static class CaptureFiles
{
    public static string Screenshots(Config c) => c.ScreenshotFolder is { Length: > 0 } f ? f : DefaultFor(KnownFolders.Pictures);
    public static string Recordings(Config c) => c.RecordingFolder is { Length: > 0 } f ? f : DefaultFor(KnownFolders.Videos);
    /// <summary>A portable copy, or one with a data folder of its own, keeps its captures with the rest of it.</summary>
    public static string DefaultFor(string known) => Paths.Apart ? Paths.Captures : Path.Combine(known, "Isola");

    /// <summary>Whether a file can be made there (the folder is made if it isn't there).</summary>
    public static bool Writable(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            using var probe = new FileStream(Path.Combine(folder, Guid.NewGuid().ToString("N") + SafeFile.Part), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch { return false; }
    }

    /// <summary>The folder, or <paramref name="spare"/> when nothing can be saved there. A drive that doesn't answer isn't waited for.</summary>
    public static string Usable(string folder, string spare, int patience = 2000)
    {
        if (spare == null || Same(folder, spare)) return folder;
        var ask = Task.Run(() => Writable(folder));
        if (ask.Wait(patience) && ask.Result) return folder;
        Log.W("capture", "the folder for it can't be written to: saving in Isola's own instead");
        return spare;
    }

    /// <summary>A finished file put in its place, or in the spare folder if it can't go there. Where it went.</summary>
    public static string Put(string from, string to, string spare)
    {
        try { to = ScreenRecorder.Free(to); SafeFile.Move(from, to); return to; }
        catch (Exception ex) when (spare != null && File.Exists(from) && !Same(Path.GetDirectoryName(to), spare))
        {
            Log.W("capture", "couldn't save it in its folder, in Isola's own instead: " + WholeFile.InWords(ex));   // not the exception's words: they have the folder's path in them
            Directory.CreateDirectory(spare);
            to = ScreenRecorder.Free(Path.Combine(spare, Path.GetFileName(to)));
            SafeFile.Move(from, to);
            return to;
        }
    }

    /// <summary>A folder as a notice names it: its last two parts ("Pictures\Isola").</summary>
    public static string Short(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(folder);
        string up = Path.GetDirectoryName(folder);
        return up == null || Path.GetFileName(up).Length == 0 ? folder : Path.GetFileName(up) + "\\" + Path.GetFileName(folder);
    }

    /// <summary>Where a capture was saved, in words. <paramref name="wanted"/>: where it was to go.</summary>
    public static string SavedIn(string file, string wanted)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(file));
        return wanted == null || Same(dir, wanted) ? "saved in " + Short(dir) : $"kept in Isola's folder; can't save in {Short(wanted)}";
    }

    internal static bool Same(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>One this new may still be on the clipboard as a file, about to be pasted: it's moved at a later start.</summary>
    static readonly TimeSpan Settled = TimeSpan.FromHours(1);

    /// <summary>
    /// Moves what's in Isola's own Captures folder to where it belongs now: what versions up to 1.21 saved there, and
    /// what went there because its folder couldn't be written to. A file in use stays for the next start, and so does
    /// everything when the new folder can't be written to; a file is only ever gone from here once it's whole there.
    /// By name, where each one went.
    /// </summary>
    public static Dictionary<string, string> MoveOut(string from, string screenshots, string recordings, Func<string, bool> busy = null, DateTime? now = null)
    {
        var moved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(from)) return moved;
            var can = new Dictionary<string, bool>();
            foreach (var f in new DirectoryInfo(from).GetFiles())
            {
                string to = f.Extension.ToLowerInvariant() switch { ".png" => screenshots, ".mp4" or ".mkv" or ".gif" => recordings, _ => null };
                if (to == null || Same(to, from) || busy?.Invoke(f.FullName) == true) continue;
                if ((now ?? DateTime.UtcNow) - (f.CreationTimeUtc > f.LastWriteTimeUtc ? f.CreationTimeUtc : f.LastWriteTimeUtc) < Settled) continue;
                if (!can.TryGetValue(to, out bool ok)) can[to] = ok = Writable(to);
                if (!ok) continue;
                try
                {
                    string dst = Path.Combine(to, f.Name);
                    // already there: the PC lost power after it was copied to another drive and before it went from here
                    if (File.Exists(dst) && Alike(f.FullName, dst)) f.Delete();
                    else
                    {
                        dst = ScreenRecorder.Free(dst);
                        var made = f.CreationTimeUtc;
                        SafeFile.Move(f.FullName, dst);
                        try { File.SetCreationTimeUtc(dst, made); } catch { }
                    }
                    moved[f.Name] = dst;
                }
                catch (Exception ex) { Log.W("capture", "one couldn't be moved to its folder yet: " + WholeFile.InWords(ex)); }
            }
            if (!Directory.EnumerateFileSystemEntries(from).Any()) Directory.Delete(from);
            if (moved.Count > 0) Log.I("capture", $"moved {moved.Count} capture(s) from Isola's own folder");
        }
        catch (Exception ex) { Log.W("capture", "looking through Isola's own captures failed: " + ex.Message); }
        return moved;
    }

    static bool Alike(string a, string b)
    {
        using var x = File.OpenRead(a); using var y = File.OpenRead(b);
        if (x.Length != y.Length) return false;
        byte[] p = new byte[1 << 16], q = new byte[1 << 16];
        for (int n; (n = x.ReadAtLeast(p, p.Length, false)) > 0;)
            if (y.ReadAtLeast(q.AsSpan(0, n), n, false) != n || !p.AsSpan(0, n).SequenceEqual(q.AsSpan(0, n))) return false;
        return true;
    }
}
