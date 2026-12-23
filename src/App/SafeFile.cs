using Microsoft.Win32.SafeHandles;

namespace Isola.Shared;

/// <summary>
/// Files written so that a crash or a power cut leaves the old one, the new one or none, never something in between.
/// Windows remembers a file's name and size at once and writes its contents later, from memory: a file moved to where
/// it belongs just before the PC lost power came back with the right name and size, full of zeros. So the contents go
/// under another name first, are pushed to the disk itself, and only then does the file take its place.
/// </summary>
public static class SafeFile
{
    /// <summary>What a file on its way is called: its name and this.</summary>
    public const string Part = ".isola-part";

    /// <summary>Pushes an open file's contents to the disk itself, waiting <paramref name="patience"/> ms at most. False if it took longer or couldn't.</summary>
    internal static bool Push(SafeFileHandle handle, int patience)
    {
        var flush = Task.Run(() => { try { Vault.ToDisk(handle); return true; } catch { return false; } });
        return flush.Wait(patience) && flush.Result;
    }

    /// <summary>Pushes a closed file (or one another program is writing) to the disk itself. False if it can't be opened for that.</summary>
    public static bool ToDisk(string path, int patience = Timeout.Infinite)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 1);
            return Push(f.SafeFileHandle, patience);
        }
        catch { return false; }
    }

    /// <summary>Everything in a folder pushed to the disk. False if any of it couldn't be.</summary>
    public static bool FolderToDisk(string dir)
    {
        try
        {
            bool all = true;
            if (Directory.Exists(dir)) foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) all &= ToDisk(f);
            return all;
        }
        catch { return false; }
    }

    /// <summary>
    /// A file, all of it or none. A disk slower than <see cref="Vault.Patience"/> isn't waited for: some of these are
    /// written from the island's own thread.
    /// </summary>
    public static void Write(string path, byte[] bytes, bool overwrite = false)
    {
        string part = path + Part;
        try
        {
            using (var f = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.Read | FileShare.Delete, 1))
            {
                f.Write(bytes); f.Flush();
                Push(f.SafeFileHandle, Vault.Patience);
            }
            File.Move(part, path, overwrite);
        }
        catch { TryDelete(part); throw; }
    }

    /// <summary>A copy that has the name only once it's whole and on the disk. <paramref name="part"/>: its name until then.</summary>
    public static void Copy(string from, string to, bool overwrite = false, string part = null)
    {
        part ??= to + Part;
        try
        {
            File.Copy(from, part, true);
            ToDisk(part);
            File.Move(part, to, overwrite);
        }
        catch { TryDelete(part); throw; }
    }

    /// <summary>
    /// Moves a file: its contents on the disk first, then its new name. To another drive it's a copy under
    /// <paramref name="part"/>, and the original goes only once the copy is whole: Windows' own move writes straight to
    /// the final name, so a PC switched off in the middle left half a video that looked finished.
    /// </summary>
    public static void Move(string from, string to, string part = null)
    {
        if (string.Equals(Path.GetPathRoot(Path.GetFullPath(from)), Path.GetPathRoot(Path.GetFullPath(to)), StringComparison.OrdinalIgnoreCase))
        {
            ToDisk(from);
            File.Move(from, to);
            return;
        }
        Copy(from, to, false, part);
        TryDelete(from);
    }

    /// <summary>What a crash left half-written in a folder, once it's a day old. <paramref name="deep"/>: in the folders inside it too (only for Isola's own; one of yours could be a whole drive).</summary>
    public static void Sweep(string dir, bool deep = true)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.EnumerateFiles(dir, "*" + Part, deep ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly))
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > TimeSpan.FromDays(1)) TryDelete(f);
        }
        catch { }
    }

    static void TryDelete(string f) { try { File.Delete(f); } catch { } }
}
