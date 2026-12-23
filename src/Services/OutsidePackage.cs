using System.Diagnostics;
using System.Runtime.InteropServices;
using Isola.App;

namespace Isola.Services;

/// <summary>
/// The Store version's way to change Windows' own notification settings. A packaged app's registry writes land in a
/// private copy of the registry that Windows itself never reads, and the capability that turns that off
/// (unvirtualizedResources) was refused for Isola. A program that isn't part of the package writes to the real
/// registry, and a copy of Isola outside the package folder is such a program (measured on Windows 11: the packaged
/// exe started by its path still wrote into the private copy; the copy wrote to the real one). The same copy runs the
/// watcher, which outlives the package being closed or uninstalled, so the banners always come back.
///
/// Reading needs no help: the package sees the real registry wherever it hasn't written itself, and it never writes
/// these keys.
/// </summary>
public static unsafe partial class OutsidePackage
{
    /// <summary>The copy's folder (inside the data folder; for a Store-only install, Windows keeps that in the package's own storage).</summary>
    public static string Dir => Path.Combine(Paths.Home, "helper");

    /// <summary>
    /// Isola's copy outside the package, made or refreshed when the package's exe changed (an update); null if it
    /// can't be made. Outside the package (the GitHub version), Isola itself.
    /// </summary>
    public static string Helper()
    {
        // by its real path: started by its usual path, the copy takes that as its own, which doesn't exist outside the
        // package, and the watcher it starts in turn never started (measured)
        string h = Copy();
        return h == null || !Packaging.IsPackaged ? h : RealPath(h);
    }

    static string Copy()
    {
        string self = Environment.ProcessPath;
        if (self == null) return null;
        if (!Packaging.IsPackaged) return self;
        try
        {
            string copy = Path.Combine(Dir, "Isola.exe"), stamp = Path.Combine(Dir, "version.txt");
            var src = new FileInfo(self);
            string want = $"{src.Length} {src.LastWriteTimeUtc.Ticks}";
            if (File.Exists(copy) && File.Exists(stamp) && File.ReadAllText(stamp).Trim() == want) return copy;
            Directory.CreateDirectory(Dir);
            try { File.Delete(stamp); } catch { }
            Isola.Shared.SafeFile.Copy(self, copy, true);
            Isola.Shared.SafeFile.Write(stamp, System.Text.Encoding.UTF8.GetBytes(want), true);
            Log.I("banners", "helper copy made outside the package");
            return copy;
        }
        catch (Exception ex)
        {
            // in use: an older copy's watcher is still running; it does the same work, so it's kept
            string copy = Path.Combine(Dir, "Isola.exe");
            Log.W("banners", "couldn't refresh the helper copy: " + ex.Message);
            return File.Exists(copy) ? copy : null;
        }
    }

    /// <summary>
    /// Runs the helper with a verb and lines on its standard input, waiting for it (30 s at most). True when it says
    /// it did everything (exit code 0).
    /// </summary>
    public static bool Run(string verb, IEnumerable<string> input, string exe = null)
    {
        exe ??= Helper();
        if (exe == null) return false;
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true };
            psi.ArgumentList.Add(verb);
            using var p = Process.Start(psi);
            if (p == null) return false;
            foreach (var line in input) p.StandardInput.WriteLine(line);
            p.StandardInput.Close();
            if (!p.WaitForExit(30_000)) { try { p.Kill(); } catch { } Log.W("banners", "the helper didn't finish"); return false; }
            if (p.ExitCode != 0) Log.W("banners", $"the helper failed ({p.ExitCode})");
            return p.ExitCode == 0;
        }
        catch (Exception ex) { Log.W("banners", "couldn't run the helper: " + ex.Message); return false; }
    }

    /// <summary>
    /// The path to give another program (Explorer, yt-dlp, FFmpeg, whatever pastes or takes a dropped file) for a file
    /// Isola knows as <paramref name="path"/>. In the Store version Isola's data folder is really in the package's own
    /// storage, and only Isola sees it at the usual path: yt-dlp couldn't open its own exe there, so every download
    /// failed, FFmpeg couldn't save a recording, and Explorer and Notepad found no such folder or log. Asked per file,
    /// not once for the folder: a PC that had the GitHub version has a real folder there too, and Isola sees the two
    /// as one. A file that's still to be made goes by the folder it will be in.
    /// </summary>
    public static string Outside(string path)
    {
        if (Real == null || string.IsNullOrEmpty(path) || !Redirected.Any(r => path.StartsWith(r, StringComparison.OrdinalIgnoreCase))) return path;
        string at = Path.TrimEndingDirectorySeparator(path), rest = "";
        while (at != null && !Path.Exists(at)) { rest = Path.Combine(Path.GetFileName(at), rest); at = Path.GetDirectoryName(at); }
        return at == null ? path : rest.Length == 0 ? Real(at) : Path.Combine(Real(at), rest);
    }

    /// <summary>The same for a program's arguments: one that is a path or ends in one ("quickjs:C:\..."), or the paths in quotes in a whole command line.</summary>
    public static string OutsideIn(string args)
    {
        if (Real == null || string.IsNullOrEmpty(args)) return args;
        if (args.Contains('"')) return System.Text.RegularExpressions.Regex.Replace(args, "\"([^\"]+)\"", m => "\"" + Outside(m.Groups[1].Value) + "\"");
        int i = Redirected.Select(r => args.IndexOf(r, StringComparison.OrdinalIgnoreCase)).Where(n => n >= 0).DefaultIfEmpty(-1).Min();
        return i < 0 ? args : args[..i] + Outside(args[i..]);
    }

    /// <summary>What finds the real path; null outside the package, where every path is real. Tests set their own.</summary>
    internal static Func<string, string> Real = Packaging.IsPackaged ? RealPath : null;
    /// <summary>The folders Windows redirects for a package.</summary>
    internal static string[] Redirected = new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData }
        .Select(Environment.GetFolderPath).Where(f => f.Length > 0).Select(f => f + "\\").ToArray();

    /// <summary>
    /// Where a file or folder really is. Inside the package, a folder Isola makes under AppData lives in the package's
    /// own storage while Isola sees it at the usual path; the helper, outside the package, needs the real one.
    /// </summary>
    public static string RealPath(string path)
    {
        try
        {
            using var h = CreateFileW(path, 0, 7 /*share all*/, 0, 3 /*OPEN_EXISTING*/, 0x02000000 /*BACKUP_SEMANTICS: folders too*/, 0);
            if (h.IsInvalid) return path;
            var buf = new char[1024];
            uint n;
            fixed (char* b = buf) n = GetFinalPathNameByHandleW(h.DangerousGetHandle(), b, (uint)buf.Length, 0);
            if (n == 0 || n >= buf.Length) return path;
            string real = new(buf, 0, (int)n);
            if (real.StartsWith(@"\\?\UNC\")) return @"\\" + real[8..];
            return real.StartsWith(@"\\?\") ? real[4..] : real;
        }
        catch { return path; }
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [LibraryImport("kernel32.dll")] private static partial uint GetFinalPathNameByHandleW(nint h, char* buf, uint len, uint flags);
}
