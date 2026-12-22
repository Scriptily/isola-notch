using System.Diagnostics;
using System.Runtime.InteropServices;

namespace IsolaSetup;

/// <summary>
/// What Windows' own buttons for Isola run (Settings -> Apps, Control Panel -> Programs and Features) and what setup
/// does when they do: Uninstall and Modify open the wizard on its Repair / Uninstall page, the way setup opens when
/// run by hand over an install, instead of Windows asking a bare "Uninstall Isola?". Apart from Setup so the tests
/// check it.
/// </summary>
public static unsafe partial class Maintenance
{
    /// <summary>
    /// The exit code when the island couldn't be closed: it runs as administrator, and setup doesn't. Setup went on
    /// regardless and said "Isola was removed" with the island still at the top of the screen.
    /// </summary>
    public const int StillRunning = 5;
    public const string StillRunningText = "Isola is running as administrator. Quit it from its tray icon, then try again";

    /// <summary>
    /// The programs with this name running from a folder. Their paths are asked for in the one way that works for a
    /// program running as administrator too (Process.MainModule is refused, and it was passed over).
    /// </summary>
    public static List<int> RunningFrom(string name, string dir)
    {
        var found = new List<int>();
        string under = Path.GetFullPath(dir).TrimEnd('\\', '/') + "\\";
        char* b = stackalloc char[1024];
        foreach (var p in Process.GetProcessesByName(name))
            using (p)
            {
                nint h = OpenProcess(0x1000 /*PROCESS_QUERY_LIMITED_INFORMATION*/, 0, p.Id);
                if (h == 0) continue;
                int n = 1024;
                if (QueryFullProcessImageNameW(h, 0, b, ref n) != 0 && new string(b, 0, n).StartsWith(under, StringComparison.OrdinalIgnoreCase)) found.Add(p.Id);
                CloseHandle(h);
            }
        return found;
    }

    [LibraryImport("kernel32.dll")] private static partial nint OpenProcess(uint access, int inherit, int pid);
    [LibraryImport("kernel32.dll")] private static partial int QueryFullProcessImageNameW(nint h, uint flags, char* name, ref int size);
    [LibraryImport("kernel32.dll")] private static partial int CloseHandle(nint h);

    /// <summary>
    /// "uninstall" (Windows' Uninstall) or "maintain" (its Modify, or Control Panel's Change) when one of them started
    /// setup, so the wizard opens on Repair / Uninstall with that chosen; null otherwise. A silent uninstall
    /// (QuietUninstallString, or the wizard's own Uninstall button) stays the plain one.
    /// </summary>
    public static string Mode(IReadOnlyCollection<string> args, bool silent) =>
        silent ? null : args.Contains("uninstall") ? "uninstall" : args.Contains("maintain") ? "maintain" : null;

    /// <summary>
    /// Setup started from the program folder can't be the copy that does the work: a repair moves that folder aside
    /// and an uninstall deletes it, neither of which Windows allows while a program in it is running. It hands over to
    /// a copy of itself in the temporary folder.
    /// </summary>
    public static bool MustRelaunch(string processPath, string programDir)
    {
        if (string.IsNullOrEmpty(processPath) || string.IsNullOrEmpty(programDir)) return false;
        string dir = Path.GetFullPath(programDir).TrimEnd('\\', '/') + "\\";
        return Path.GetFullPath(processPath).StartsWith(dir, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The Programs and Features entry (HKCU ... \Uninstall\Isola), without the size.</summary>
    public static IReadOnlyList<(string name, object value)> Entry(string dir, string version)
    {
        string setup = $"\"{Path.Combine(dir, "IsolaSetup.exe")}\"";
        return new (string, object)[]
        {
            ("DisplayName", "Isola"),
            ("DisplayVersion", version),
            ("Publisher", "Scriptily"),
            ("DisplayIcon", Path.Combine(dir, "Isola.exe") + ",0"),
            ("InstallLocation", dir),
            ("UninstallString", setup + " /uninstall"),
            ("QuietUninstallString", setup + " /uninstall /silent"),
            // Modify in Settings -> Apps (Change in Control Panel): the same page, with Repair or Update chosen
            ("ModifyPath", setup + " /maintain"),
            // the wizard's Repair is on that page: Control Panel's separate Repair button would only repeat it
            ("NoRepair", 1),
        };
    }

    /// <summary>Values earlier versions wrote that this one doesn't (NoModify hid Modify).</summary>
    public static readonly string[] Dropped = { "NoModify" };

    /// <summary>
    /// TaskDialog's pszIcon for setup's plain dialogs. The TD_*_ICON constants are MAKEINTRESOURCE(-1) and so on,
    /// which casts through a WORD: 0xFFFF, not a 64-bit -1. Windows 10 took -1 for a string pointer and crashed in
    /// ntdll, so every plain dialog closed setup without a word (1.20's Uninstall from Control Panel among them).
    /// No icon for a question: TaskDialog has none, and its -4 is the administrator shield.
    /// </summary>
    public static nint DialogIcon(string kind) => kind switch
    {
        "Warning" => 0xFFFF,    // TD_WARNING_ICON
        "Error" => 0xFFFE,      // TD_ERROR_ICON
        "Info" => 0xFFFD,       // TD_INFORMATION_ICON
        _ => 0,
    };
}
