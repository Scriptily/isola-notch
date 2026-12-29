using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Isola.App;
using Isola.Native;
using Isola.Render;
using Vortice.Direct2D1;

namespace Isola.Services;

/// <summary>
/// The icon each window shows on the taskbar: its own (a web app's in Chrome, a document's), or a Store app's, or its
/// program's. A window is asked for it on a thread of its own, and one that doesn't answer isn't waited for.
/// </summary>
public sealed unsafe partial class WindowIcons
{
    sealed class Entry { public uint Pid; public (byte[] px, int w, int h)? Px; public bool Asked; public int Hash;
        // one for each graphics device it's drawn on: the switcher's two layers have their own
        public readonly Dictionary<string, (ID2D1Bitmap1 bmp, int gen)> Bmps = new();
        public void Drop() { foreach (var b in Bmps.Values) b.bmp?.Dispose(); Bmps.Clear(); }
    }
    readonly Dictionary<nint, Entry> icons = new();   // the UI thread's
    readonly BlockingCollection<OpenWindow> queue = new();
    Thread worker;
    /// <summary>One came in, on the UI thread.</summary>
    public Action Came = () => { };

    /// <summary>Looks at every window's icon again (one can change, as a chat app's does), keeping the ones there are meanwhile.</summary>
    public void Refresh(IReadOnlyList<OpenWindow> windows)
    {
        var there = windows.Select(w => w.Hwnd).ToHashSet();
        foreach (var gone in icons.Where(k => !there.Contains(k.Key)).Select(k => k.Key).ToList()) { icons[gone].Drop(); icons.Remove(gone); }
        foreach (var w in windows)
        {
            if (icons.TryGetValue(w.Hwnd, out var e) && e.Pid != w.Pid) { e.Drop(); icons.Remove(w.Hwnd); e = null; }   // its number was given to another window
            if (e == null) icons[w.Hwnd] = e = new Entry { Pid = w.Pid };
            if (e.Asked) continue;
            e.Asked = true;
            if (worker == null)
            {
                worker = new Thread(Run) { IsBackground = true, Name = "window icons", Priority = ThreadPriority.BelowNormal };
                worker.SetApartmentState(ApartmentState.STA);   // the shell's icon handlers want an STA
                worker.Start();
            }
            queue.Add(w);
        }
    }

    public ID2D1Bitmap1 Of(Canvas c, OpenWindow w)
    {
        if (!icons.TryGetValue(w.Hwnd, out var e) || e.Px is not { } p) return null;
        string on = Gfx.On ?? "";
        if (e.Bmps.TryGetValue(on, out var b) && b.gen == Gfx.Generation) return b.bmp;
        b.bmp?.Dispose();
        b = (Canvas.FromBgra(c.C, p.px, p.w, p.h), Gfx.Generation); e.Bmps[on] = b;
        return b.bmp;
    }

    void Run()
    {
        foreach (var w in queue.GetConsumingEnumerable())
        {
            (byte[] px, int w, int h)? got = null;
            try { got = Read(w.Hwnd, w.Exe); } catch (Exception ex) { Log.D("icons", "a window's icon: " + ex.Message); }
            int hash = 0;
            if (got is { } g) { var h = new HashCode(); h.AddBytes(g.px); hash = h.ToHashCode(); }
            Ui.Post(() =>
            {
                if (!icons.TryGetValue(w.Hwnd, out var e) || e.Pid != w.Pid) return;
                e.Asked = false;
                if (got == null || e.Px != null && e.Hash == hash) return;
                e.Px = got; e.Hash = hash; e.Drop();
                Came();
            });
        }
    }

    const int Size = 64;
    static (byte[] px, int w, int h)? Read(nint h, string exe)
    {
        // a Store app's window belongs to Windows' frame for them, whose own icon says nothing
        if (Win32.ClassName(h) == "ApplicationFrameWindow" && AppId(h) is { Length: > 0 } id && Shell.Icon(@"shell:AppsFolder\" + id, Size) is { } store) return store;
        nint icon = 0;
        foreach (int which in new[] { 1 /*ICON_BIG*/, 2 /*ICON_SMALL2*/ })
        {
            if (icon != 0) break;
            if (Win32.SendMessageTimeoutW(h, 0x7F /*WM_GETICON*/, which, 0, 2 /*SMTO_ABORTIFHUNG*/, 80, out nint r) != 0) icon = r;
            if (icon == 0 && which == 1) icon = GetClassLongPtrW(h, -14 /*GCLP_HICON*/);
        }
        var own = icon != 0 ? Pixels(icon) : null;
        if (own is { w: >= 32 }) return own;
        return (exe != null ? Shell.Icon(exe, Size) : null) ?? own;
    }

    /// <summary>An icon's pixels, premultiplied. The icon stays its window's.</summary>
    internal static (byte[] px, int w, int h)? Pixels(nint icon)
    {
        if (!Win32.GetIconInfo(icon, out var ii)) return null;
        try
        {
            if (ii.hbmColor == 0) return null;
            BITMAP bm; Win32.GetObjectW(ii.hbmColor, sizeof(BITMAP), &bm);
            int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
            if (w <= 0 || h <= 0 || w > 512 || h > 512) return null;
            byte[] px = Bits(ii.hbmColor, w, h);
            // icons from before transparency say what shows in a mask of their own
            bool any = false; for (int i = 3; i < px.Length && !any; i += 4) any = px[i] != 0;
            if (!any) { var mask = Bits(ii.hbmMask, w, h); for (int i = 0; i < px.Length; i += 4) px[i + 3] = (byte)(mask[i] == 0 ? 255 : 0); }
            for (int i = 0; i < px.Length; i += 4) { int a = px[i + 3]; if (a != 255) for (int k = 0; k < 3; k++) px[i + k] = (byte)((px[i + k] * a + 127) / 255); }
            return (px, w, h);
        }
        finally { if (ii.hbmColor != 0) Win32.DeleteObject(ii.hbmColor); if (ii.hbmMask != 0) Win32.DeleteObject(ii.hbmMask); }
    }

    static byte[] Bits(nint bmp, int w, int h)
    {
        var px = new byte[w * h * 4];
        var bi = new BITMAPINFOHEADER { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        nint dc = Win32.CreateCompatibleDC(0);
        fixed (byte* p = px) Win32.GetDIBits(dc, bmp, 0, (uint)h, p, &bi, 0);
        Win32.DeleteDC(dc);
        return px;
    }

    static readonly StrategyBasedComWrappers wrappers = new();
    internal static string AppId(nint h) => MediaApps.WindowAppId(wrappers, h);

    [LibraryImport("user32.dll")] private static partial nint GetClassLongPtrW(nint h, int index);
}
