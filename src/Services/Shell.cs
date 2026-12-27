using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Isola.App;
using Isola.Native;

namespace Isola.Services;

[StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }

[GeneratedComInterface, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
public partial interface IShellItem
{
    [PreserveSig] int BindToHandler(nint pbc, in Guid bhid, in Guid riid, out nint ppv);
}

[GeneratedComInterface, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
public partial interface IShellItemImageFactory
{
    [PreserveSig] int GetImage(SIZE size, int flags, out nint hbitmap);
}

[GeneratedComInterface, Guid("000214e4-0000-0000-c000-000000000046")]
public partial interface IContextMenu
{
    [PreserveSig] int QueryContextMenu(nint hmenu, uint index, uint first, uint last, uint flags);
    [PreserveSig] int InvokeCommand(nint info);
    [PreserveSig] int GetCommandString(nuint cmd, uint type, nint reserved, nint name, uint cch);
}

/// <summary>Explorer things: reveal, verbs, the real context menu, icons.</summary>
public static unsafe partial class Shell
{
    /// <summary>To the Recycle Bin, without asking or showing anything. A file it can't take there stays.</summary>
    public static void Recycle(string path)
    {
        if (!File.Exists(path)) return;
        const uint FO_DELETE = 3; const ushort Quietly = 0x40 /*ALLOWUNDO*/ | 0x10 /*NOCONFIRMATION*/ | 0x4 /*SILENT*/ | 0x400 /*NOERRORUI*/;
        fixed (char* from = Path.GetFullPath(path) + "\0\0")
        {
            var op = new Win32.SHFILEOPSTRUCTW { wFunc = FO_DELETE, pFrom = from, fFlags = Quietly };
            int hr = Win32.SHFileOperationW(&op);
            if (hr != 0) Log.W("shelf", $"the Recycle Bin didn't take a file (0x{hr:X})");
        }
    }

    static readonly StrategyBasedComWrappers cw = new();
    static readonly Guid BHID_SFUIObject = new("3981e225-f559-11d3-8e3a-00c04f6837d5");

    /// <summary>
    /// Opens a file, app, folder or link as double-clicking it would, without waiting for it. Windows can take its time
    /// (over a second for the first one, which loads Explorer's extensions; the app's own start, an antivirus scan), and
    /// asked from the UI thread that held the launcher open on screen until it answered.
    /// </summary>
    public static void Open(string file, string args = null, string verb = null, string dir = null, int show = Win32.SW_SHOWNORMAL)
    {
        Win32.AllowSetForegroundWindow(-1);   // let what opens come to the front; only while the key or click is still ours
        Away(() => { if (!Opener(OutsidePackage.Outside(file), args, verb, OutsidePackage.Outside(dir), show)) Log.W("shell", "Windows couldn't open " + file); });
    }

    /// <summary>
    /// Opens an app by its id, as the Start menu does. Some apps that send notifications aren't in that list (a script,
    /// a tray program): asked for one of those, Windows put up an error box over whatever you were doing.
    /// </summary>
    public static void OpenApp(string aumid)
    {
        if (string.IsNullOrEmpty(aumid)) return;
        Win32.AllowSetForegroundWindow(-1);
        Away(() =>
        {
            string app = @"shell:AppsFolder\" + aumid;
            if (Win32.SHParseDisplayName(app, 0, out nint pidl, 0, out _) != 0 || pidl == 0) { Log.I("shell", "that app isn't one Windows can open: " + aumid); return; }
            Win32.CoTaskMemFree(pidl);
            if (!Opener(app, null, null, null, Win32.SW_SHOWNORMAL)) Log.W("shell", "Windows couldn't open " + app);
        });
    }

    /// <summary>What really opens it; tests swap it.</summary>
    internal static Func<string, string, string, string, int, bool> Opener = (file, args, verb, dir, show) => Win32.ShellExecute(file, args, verb, dir, show);

    static void Away(Action a)
    {
        var t = new Thread(() =>
        {
            long t0 = Environment.TickCount64;
            try { a(); } catch (Exception ex) { Log.W("shell", "open failed: " + ex.Message); }
            Log.D("shell", $"Windows took {Environment.TickCount64 - t0} ms to open it");
        }) { IsBackground = true, Name = "open" };
        t.SetApartmentState(ApartmentState.STA);   // the shell's extensions want one
        t.Start();
    }

    public static void RevealInExplorer(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        Win32.AllowSetForegroundWindow(-1);
        Away(() => Reveal(path));
    }

    static void Reveal(string path)
    {
        path = OutsidePackage.Outside(path);
        if (Win32.SHParseDisplayName(path, 0, out nint pidl, 0, out _) == 0 && pidl != 0)
        {
            try { Win32.SHOpenFolderAndSelectItems(pidl, 0, null, 0); } finally { Win32.CoTaskMemFree(pidl); }
        }
        else Win32.ShellExecute("explorer.exe", $"/select,\"{path}\"");
    }

    static T Item<T>(string path) where T : class
    {
        if (Win32.SHCreateItemFromParsingName(path, 0, typeof(T).GUID, out nint p) != 0 || p == 0) return null;
        var o = (T)cw.GetOrCreateObjectForComInstance(p, CreateObjectFlags.None);
        Marshal.Release(p);
        return o;
    }

    static IContextMenu Menu(string path)
    {
        var item = Item<IShellItem>(OutsidePackage.Outside(path));   // what it runs (Open with, Share) is another program
        if (item == null) return null;
        if (item.BindToHandler(0, BHID_SFUIObject, typeof(IContextMenu).GUID, out nint p) != 0 || p == 0) return null;
        var m = (IContextMenu)cw.GetOrCreateObjectForComInstance(p, CreateObjectFlags.None);
        Marshal.Release(p);
        return m;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CMINVOKECOMMANDINFO { public int cbSize; public uint fMask; public nint hwnd; public nint lpVerb; public nint lpParameters; public nint lpDirectory; public int nShow; public uint dwHotKey; public nint hIcon; }

    /// <summary>Invoke a canonical verb ("properties", "runas", "pintohome", "taskbarpin", "uninstall") through the item's own menu, as Explorer does.</summary>
    public static bool Verb(string path, string verb, nint hwnd)
    {
        try
        {
            var m = Menu(path);
            if (m == null) return false;
            nint hm = Win32.CreatePopupMenu();
            try
            {
                m.QueryContextMenu(hm, 0, 1, 0x7FFF, 0x100 /*CMF_EXTENDEDVERBS*/);
                nint v = Marshal.StringToHGlobalAnsi(verb);
                try
                {
                    var ci = new CMINVOKECOMMANDINFO { cbSize = sizeof(CMINVOKECOMMANDINFO), hwnd = hwnd, lpVerb = v, nShow = 1, fMask = 0x400 /*CMIC_MASK_FLAG_NO_UI*/ };
                    nint how = (nint)(&ci); int hr = App.Ui.Modal(() => m.InvokeCommand(how));
                    Log.I("shell", $"verb '{verb}' on {Log.Private(path)} -> 0x{hr:X8}");
                    return hr >= 0;
                }
                finally { Marshal.FreeHGlobal(v); }
            }
            finally { Win32.DestroyMenu(hm); }
        }
        catch (Exception ex) { Log.W("shell", $"verb '{verb}' failed: {ex.Message}"); return false; }
    }

    /// <summary>Show the item's full Explorer context menu at a screen point.</summary>
    public static void ContextMenu(string path, nint hwnd, int x, int y)
    {
        try
        {
            var m = Menu(path);
            if (m == null) return;
            nint hm = Win32.CreatePopupMenu();
            try
            {
                m.QueryContextMenu(hm, 0, 1, 0x7FFF, 0x100 | 0x0 /*CMF_NORMAL|EXTENDEDVERBS*/);
                Win32.SetForegroundWindow(hwnd);
                int cmd = App.Ui.Modal(() => Win32.TrackPopupMenuEx(hm, 0x100 /*TPM_RETURNCMD*/ | 0x2 /*TPM_RIGHTBUTTON*/, x, y, hwnd, 0));
                if (cmd > 0)
                {
                    var ci = new CMINVOKECOMMANDINFO { cbSize = sizeof(CMINVOKECOMMANDINFO), hwnd = hwnd, lpVerb = cmd - 1, nShow = 1 };
                    nint how = (nint)(&ci); int hr = App.Ui.Modal(() => m.InvokeCommand(how));
                    Log.I("shell", $"context command {cmd} on {Log.Private(path)} -> 0x{hr:X8}");
                }
            }
            finally { Win32.DestroyMenu(hm); }
        }
        catch (Exception ex) { Log.W("shell", "context menu failed: " + ex.Message); }
    }

    /// <summary>
    /// Windows hands most icons over with their soft edge pixels at full color, not faded by their alpha. Drawn as if
    /// they were faded, the edge came out solid, and a round icon looked cut into steps. A color brighter than its
    /// alpha can't have been faded, which tells them from the few that already are.
    /// </summary>
    internal static void Premultiply(byte[] px)
    {
        bool straight = false;
        for (int i = 0; i < px.Length && !straight; i += 4) straight = Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])) > px[i + 3] + 2;   // 2: rounding
        if (!straight) return;
        for (int i = 0; i < px.Length; i += 4)
        {
            int a = px[i + 3];
            if (a != 255) for (int k = 0; k < 3; k++) px[i + k] = (byte)((px[i + k] * a + 127) / 255);
        }
    }

    /// <summary>The item's icon as premultiplied BGRA pixels (size x size), or null.</summary>
    public static (byte[] px, int w, int h)? Icon(string path, int size)
    {
        try
        {
            var f = Item<IShellItemImageFactory>(path);
            if (f == null) return null;
            if (f.GetImage(new SIZE { cx = size, cy = size }, 0x1 /*SIIGBF_BIGGERSIZEOK*/ | 0x4 /*ICONONLY*/, out nint hbm) != 0 || hbm == 0) return null;
            try
            {
                BITMAP bm;
                Win32.GetObjectW(hbm, sizeof(BITMAP), &bm);
                int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
                var px = new byte[w * h * 4];
                var bi = new BITMAPINFOHEADER { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
                nint dc = Win32.CreateCompatibleDC(0);
                fixed (byte* p = px) Win32.GetDIBits(dc, hbm, 0, (uint)h, p, &bi, 0);
                Win32.DeleteDC(dc);
                bool anyAlpha = false;
                for (int i = 3; i < px.Length; i += 4) if (px[i] != 0) { anyAlpha = true; break; }
                if (!anyAlpha) for (int i = 3; i < px.Length; i += 4) px[i] = 255;
                Premultiply(px);
                return (px, w, h);
            }
            finally { Win32.DeleteObject(hbm); }
        }
        catch { return null; }
    }
}
