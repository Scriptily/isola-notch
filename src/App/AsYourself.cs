using System.Runtime.InteropServices;

namespace Isola.Shared;

/// <summary>
/// Isola never runs as administrator. Nothing it does needs that, and with it Windows keeps Explorer from dropping files
/// on the island, everything opened from the launcher runs as administrator too, and a setup started normally may not
/// be able to close it. "Run as administrator" can't be refused, so Isola started that way has Explorer, which runs as
/// the plain user, start it again and ends. Shared by the island and the installer.
///
/// Explorer is asked through its desktop window, the way Microsoft documents
/// (devblogs.microsoft.com/oldnewthing/20131118-00/?p=2643). Where there's nothing to step down to (UAC off, the
/// built-in Administrator, no Explorer), it carries on as it is: an island as administrator is still an island.
/// </summary>
public static unsafe partial class AsYourself
{
    /// <summary>Tests stand in for the two questions and the start.</summary>
    internal static Func<bool> Raised = () => ElevationOf(GetCurrentProcess()) == Full;
    internal static Func<bool> ShellIsPlain = ShellPlain;
    internal static Func<string, string, bool> Start = FromExplorer;

    /// <summary>True when a plain copy of this program was started in this one's place: end now.</summary>
    public static bool Handed(string file, IEnumerable<string> args, Action<string> log)
    {
        try
        {
            if (!Raised()) return false;
            if (!ShellIsPlain()) { log("running as administrator: nothing here runs without, so it stays"); return false; }
            bool ok = Start(file, string.Join(' ', args.Select(Quoted)));
            log(ok ? "started as administrator: started again without" : "started as administrator, and Explorer wouldn't start it without");
            return ok;
        }
        catch (Exception ex) { log("started as administrator: " + ex.Message); return false; }
    }

    internal static string Quoted(string a) => a.Length > 0 && !a.Contains(' ') && !a.Contains('"') ? a : "\"" + a.Replace("\"", "\\\"") + "\"";

    // TOKEN_ELEVATION_TYPE: 1 = there is only one token (UAC off, a standard user), 2 = raised, with a plain one beside it, 3 = the plain one
    const int Full = 2;

    static int ElevationOf(nint process)
    {
        if (OpenProcessToken(process, 0x8 /*TOKEN_QUERY*/, out nint t) == 0) return 0;
        try { int type = 0; return GetTokenInformation(t, 18 /*TokenElevationType*/, &type, 4, out _) != 0 ? type : 0; }
        finally { CloseHandle(t); }
    }

    /// <summary>Whether a program runs as administrator (or as someone Isola may not ask about) while Isola doesn't.</summary>
    public static bool Outranks(uint pid)
    {
        nint p = OpenProcess(0x1000 /*PROCESS_QUERY_LIMITED_INFORMATION*/, 0, pid); if (p == 0) return true;
        try { return ElevationOf(p) is 0 or Full && ElevationOf(GetCurrentProcess()) != Full; } finally { CloseHandle(p); }
    }

    static bool ShellPlain()
    {
        nint w = GetShellWindow(); if (w == 0) return false;
        GetWindowThreadProcessId(w, out uint pid);
        nint p = OpenProcess(0x1000 /*PROCESS_QUERY_LIMITED_INFORMATION*/, 0, pid); if (p == 0) return false;
        try { return ElevationOf(p) is 1 or 3; } finally { CloseHandle(p); }
    }

    [StructLayout(LayoutKind.Sequential)] struct Variant { public ushort Type, R1, R2, R3; public nint Value, Rest; }

    static bool FromExplorer(string file, string args)
    {
        CoInitializeEx(0, 2);
        nint windows = 0, desktop = 0, services = 0, browser = 0, view = 0, background = 0, folder = 0, app = 0, shell = 0;
        nint bFile = 0, bArgs = 0, bDir = 0;
        try
        {
            // the desktop's window among Explorer's, then its view, then the shell object that lives in Explorer
            if (CoCreateInstance(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"), 0, 4 /*LOCAL_SERVER*/, new Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), out windows) < 0) return false;
            Variant desk = new() { Type = 3 /*VT_I4: CSIDL_DESKTOP*/ }, none = default; int hwnd;
            if (((delegate* unmanaged<nint, Variant*, Variant*, int, int*, int, nint*, int>)Slot(windows, 15))(windows, &desk, &none, 8 /*SWC_DESKTOP*/, &hwnd, 1 /*SWFO_NEEDDISPATCH*/, &desktop) != 0 || desktop == 0) return false;
            if (!As(desktop, "6D5140C1-7436-11CE-8034-00AA006009FA", out services)) return false;
            Guid top = new("4C96BE40-915C-11CF-99D3-00AA004AE837"), ib = new("000214E2-0000-0000-C000-000000000046"), disp = new("00020400-0000-0000-C000-000000000046");
            if (((delegate* unmanaged<nint, Guid*, Guid*, nint*, int>)Slot(services, 3))(services, &top, &ib, &browser) < 0) return false;
            if (((delegate* unmanaged<nint, nint*, int>)Slot(browser, 15))(browser, &view) < 0) return false;
            if (((delegate* unmanaged<nint, uint, Guid*, nint*, int>)Slot(view, 15))(view, 0 /*SVGIO_BACKGROUND*/, &disp, &background) < 0) return false;
            if (!As(background, "E7A1AF80-4D96-11CF-960C-0080C7F4EE85", out folder)) return false;
            if (((delegate* unmanaged<nint, nint*, int>)Slot(folder, 7))(folder, &app) < 0) return false;
            if (!As(app, "A4C6892C-3BA9-11D2-9DEA-00C04FB16162", out shell)) return false;

            AllowSetForegroundWindow(-1);   // the click was on this one: the setup it starts opens in front, not behind
            bFile = Marshal.StringToBSTR(file); bArgs = Marshal.StringToBSTR(args); bDir = Marshal.StringToBSTR(File.Exists(file) ? Path.GetDirectoryName(file) : "");
            Variant a = new() { Type = 8, Value = bArgs }, d = new() { Type = 8, Value = bDir }, verb = default, show = new() { Type = 3, Value = 1 };
            return ((delegate* unmanaged<nint, nint, Variant, Variant, Variant, Variant, int>)Slot(shell, 31))(shell, bFile, a, d, verb, show) == 0;
        }
        finally
        {
            foreach (nint b in new[] { bFile, bArgs, bDir }) if (b != 0) Marshal.FreeBSTR(b);
            foreach (nint o in new[] { shell, app, folder, background, view, browser, services, desktop, windows }) if (o != 0) Marshal.Release(o);
        }
    }

    static void* Slot(nint o, int n) => (*(void***)o)[n];
    static bool As(nint o, string iid, out nint to) => Marshal.QueryInterface(o, new Guid(iid), out to) >= 0 && to != 0;

    [LibraryImport("kernel32.dll")] private static partial nint GetCurrentProcess();
    [LibraryImport("kernel32.dll")] private static partial nint OpenProcess(uint access, int inherit, uint pid);
    [LibraryImport("kernel32.dll")] private static partial int CloseHandle(nint h);
    [LibraryImport("advapi32.dll")] private static partial int OpenProcessToken(nint process, uint access, out nint token);
    [LibraryImport("advapi32.dll")] private static partial int GetTokenInformation(nint token, int what, void* info, int size, out int needed);
    [LibraryImport("user32.dll")] private static partial nint GetShellWindow();
    [LibraryImport("user32.dll")] private static partial int AllowSetForegroundWindow(int pid);
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint h, out uint pid);
    [LibraryImport("ole32.dll")] private static partial int CoInitializeEx(nint reserved, uint kind);
    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(in Guid clsid, nint outer, int ctx, in Guid iid, out nint obj);
}
