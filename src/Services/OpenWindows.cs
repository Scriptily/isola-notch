using System.Runtime.InteropServices;
using Isola.App;
using Isola.Native;

namespace Isola.Services;

/// <summary>A window you can switch to.</summary>
public sealed class OpenWindow
{
    public nint Hwnd;
    public uint Pid;
    public string Title = "", App = "";      // the app's name, for searching and for a window with no title
    public string Exe;                       // null when Windows won't say (it runs as administrator)
    public RECT Rect;                        // where it is when it isn't minimized
    public bool Minimized;
    public bool OnTop;                       // kept over the others
    /// <summary>The border around it nobody sees, to its left and over it, in pixels: Windows counts a picture of the window from its outside.</summary>
    public int BorderX, BorderY;
    public Guid Desktop;                     // empty: the one you're on
    /// <summary>The window's shape, as its picture will have it.</summary>
    public float Aspect => Rect.Width > 0 && Rect.Height > 0 ? (float)Rect.Width / Rect.Height : 1.6f;
    /// <summary>Its program doesn't answer, and Windows' stand-in is over it.</summary>
    public bool Hung;
    public string Name => (Title.Length > 0 ? Title : App) + (Hung ? " (Not Responding)" : "");
}

/// <summary>What Windows says of a window, as much as deciding whether it's one to switch to needs.</summary>
public readonly record struct WindowFacts(nint Hwnd, bool Visible, uint Ex, int Cloaked, string Class, bool OwnerIsIt, bool Ours)
{
    /// <summary>Cloaked by the shell: it's on another desktop. By its app (1) or with its frame (4): a Store app kept ready, not open.</summary>
    public const int ByShell = 2;
}

/// <summary>
/// The windows Alt+Tab goes through, in the order they were last in front, minimized ones too, as Windows has them (tried
/// on Windows 11: a window minimized just now is the first one back).
/// </summary>
public sealed unsafe partial class OpenWindows
{
    /// <summary>Windows by when they were last in front, newest first.</summary>
    readonly List<nint> recent = new();
    internal IReadOnlyList<nint> RecentForTest => recent;

    // ---- a program that doesn't answer -------------------------------------------------------------------------
    // Some seconds into that, Windows puts a window of its own over the program's (its class is "Ghost"), with the last
    // picture of it and an X that works. Both are there to be seen, so a modded Minecraft had two cards while it loaded.
    // The program's window is the one that's listed, pinned and remembered, as it's the one that stays; what's shown, gone
    // to, moved and closed is the stand-in while there is one, or the program would only hear of it once it answers again.

    /// <summary>Windows' own way of telling the two, there since Vista though not in its documentation: without it, both are listed.</summary>
    static nint Asked(string name) => NativeLibrary.TryLoad("user32.dll", out nint u) && NativeLibrary.TryGetExport(u, name, out nint f) ? f : 0;
    static readonly nint ghostOf = Asked("GhostWindowFromHungWindow"), hungOf = Asked("HungWindowFromGhostWindow");
    internal static Func<nint, nint> GhostOf = h => ghostOf == 0 ? 0 : ((delegate* unmanaged<nint, nint>)ghostOf)(h), HungOf = h => hungOf == 0 ? 0 : ((delegate* unmanaged<nint, nint>)hungOf)(h);

    /// <summary>The program's own window, when this is the stand-in for it.</summary>
    internal static nint Real(nint h) => h != 0 && HungOf(h) is var r && r != 0 ? r : h;
    /// <summary>What's on the screen for a window: Windows' stand-in while its program doesn't answer, or itself.</summary>
    internal static nint Shown(nint h) => h != 0 && GhostOf(h) is var g && g != 0 && Win32.IsWindowVisible(g) ? g : h;

    /// <summary>A window came to the front.</summary>
    public void Came(nint h)
    {
        if (h == 0) return;
        h = Root(h);
        recent.Remove(h); recent.Insert(0, h);
        if (recent.Count > 400) recent.RemoveAll(w => !Win32.IsWindow(w));
        if (recent.Count > 400) recent.RemoveRange(300, recent.Count - 300);
    }

    /// <summary>The switcher went to a window: it's the last one used now, and the others are as they were <paramref name="before"/> it went through any.</summary>
    public void Went(nint h, IReadOnlyList<nint> before)
    {
        foreach (nint b in before.Reverse()) { recent.Remove(b); recent.Insert(0, b); }
        Came(h);
    }

    /// <summary>The window a dialog belongs to: that's the one listed.</summary>
    internal static nint Root(nint h) { h = Real(h); return Win32.GetAncestor(h, 3 /*GA_ROOTOWNER*/) is var r && r != 0 && Win32.IsWindowVisible(r) ? r : h; }

    /// <summary>
    /// Windows' own rule: a visible window that isn't owned by another listed one, isn't a tool window (unless it asks for
    /// a taskbar button), and is really open.
    /// </summary>
    internal static bool Listed(in WindowFacts w)
    {
        if (!w.Visible || !w.OwnerIsIt) return false;
        bool app = (w.Ex & Win32.WS_EX_APPWINDOW) != 0;
        if ((w.Ex & Win32.WS_EX_TOOLWINDOW) != 0 && !app) return false;
        if ((w.Ex & Win32.WS_EX_NOACTIVATE) != 0 && !app) return false;
        if (w.Cloaked is not (0 or WindowFacts.ByShell)) return false;
        return w.Class is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow" or "Isola.Switcher");
    }

    /// <summary>In the order they were last in front; ones not seen there yet follow in the order they lie on the screen, minimized ones last.</summary>
    internal static List<T> InOrder<T>(IEnumerable<T> zorder, IReadOnlyList<nint> recent, Func<T, nint> of, Func<T, bool> minimized)
    {
        var at = new Dictionary<nint, int>();
        for (int i = 0; i < recent.Count; i++) at.TryAdd(recent[i], i);
        return zorder.Select((w, z) => (w, key: at.TryGetValue(of(w), out int r) ? (0, r) : (minimized(w) ? 2 : 1, z))).OrderBy(x => x.key).Select(x => x.w).ToList();
    }

    /// <summary>Every window there is to switch to, on every desktop.</summary>
    public List<OpenWindow> List()
    {
        var all = new List<nint>();
        var pin = GCHandle.Alloc(all);
        try { EnumWindows(&Collect, GCHandle.ToIntPtr(pin)); } finally { pin.Free(); }
        var found = new List<OpenWindow>();
        foreach (var h in all)
        {
            if (!Win32.IsWindowVisible(h) || Real(h) != h) continue;   // the window it stands in for comes by itself
            int cloaked = 0; Win32.DwmGetWindowAttribute(h, Win32.DWMWA_CLOAKED, &cloaked, 4);
            uint pid; Win32.GetWindowThreadProcessId(h, out pid);
            nint owner = Win32.GetAncestor(h, 3);
            // an owner that can't be seen (Delphi's and old Office's hidden one) doesn't stand for it
            bool own = owner == h || owner == 0 || !Win32.IsWindowVisible(owner);
            var facts = new WindowFacts(h, true, (uint)Win32.GetWindowLongPtr(h, Win32.GWL_EXSTYLE), cloaked, Win32.ClassName(h), own, pid == (uint)Environment.ProcessId);
            if (!Listed(facts)) continue;
            string title = Win32.WindowText(h).Replace('\r', ' ').Replace('\n', ' ').Trim();
            string exe = Win32.ProcessPath(pid);
            var w = new OpenWindow { Hwnd = h, Pid = pid, Title = title, Exe = exe, App = exe == null ? "" : Path.GetFileNameWithoutExtension(exe), Minimized = Win32.IsIconic(Shown(h)), Rect = Placed(h), OnTop = (facts.Ex & Win32.WS_EX_TOPMOST) != 0 };
            (w.BorderX, w.BorderY) = Border(Shown(h)); w.Hung = Shown(h) != h;
            if (cloaked == WindowFacts.ByShell)
            {
                w.Desktop = Desktops.Of(h);
                if (w.Desktop == Guid.Empty) continue;   // not on a desktop at all: a Store app put away
            }
            if (title.Length == 0 && w.App.Length == 0) continue;
            found.Add(w);
        }
        return InOrder(found, recent, w => w.Hwnd, w => w.Minimized);
    }

    static (int x, int y) Border(nint h)
    {
        RECT f;
        if (!Win32.GetWindowRect(h, out var r) || Win32.DwmGetWindowAttribute(h, Win32.DWMWA_EXTENDED_FRAME_BOUNDS, &f, (uint)sizeof(RECT)) != 0) return default;
        return (Math.Clamp(f.Left - r.Left, 0, 64), Math.Clamp(f.Top - r.Top, 0, 64));
    }

    /// <summary>Where a window is, without the borders nobody sees; a minimized one, where it comes back to.</summary>
    internal static RECT Placed(nint h)
    {
        h = Shown(h);
        RECT r = default;
        if (!Win32.IsIconic(h))
        {
            if (Win32.DwmGetWindowAttribute(h, Win32.DWMWA_EXTENDED_FRAME_BOUNDS, &r, (uint)sizeof(RECT)) != 0) Win32.GetWindowRect(h, out r);
            return r;
        }
        var p = new WINDOWPLACEMENT { length = (uint)sizeof(WINDOWPLACEMENT) };
        if (!GetWindowPlacement(h, ref p)) return r;
        if ((p.flags & 2 /*WPF_RESTORETOMAXIMIZED*/) != 0)
            return Win32.MonitorRect(Win32.MonitorFromRect(ref p.rcNormalPosition, Win32.MONITOR_DEFAULTTONEAREST), work: true);
        r = p.rcNormalPosition;
        int b = Border(h).x;   // the same at its sides and under it, none at its top
        return new RECT(r.Left + b, r.Top, r.Right - b, r.Bottom - b);
    }

    [UnmanagedCallersOnly]
    static int Collect(nint h, nint list) { ((List<nint>)GCHandle.FromIntPtr(list).Target!).Add(h); return 1; }

    // ---- going to one, closing, moving -------------------------------------------------------------------------

    /// <summary>
    /// Brings a window forward, back from the taskbar if it's there, going to its desktop if it's on another: what
    /// Windows' own switcher calls. A dialog open in it comes forward in its place.
    /// </summary>
    public static void GoTo(nint h)
    {
        h = Shown(h);
        nint popup = GetLastActivePopup(h);
        SwitchToThisWindow(popup != 0 && Win32.IsWindowVisible(popup) ? popup : h, true);
    }

    /// <summary>Asks it to close, as its own X does: it may still ask whether to save.</summary>
    public static bool Close(nint h) => Win32.PostMessageW(Shown(h), 0x112 /*WM_SYSCOMMAND*/, 0xF060 /*SC_CLOSE*/, 0);

    /// <summary>Where a window lands on another screen: as far along and as big on it as it was on its own, all of it in sight.</summary>
    internal static RECT Moved(RECT w, RECT from, RECT to, float scale)
    {
        int width = Math.Min((int)MathF.Round(w.Width * scale), to.Width), height = Math.Min((int)MathF.Round(w.Height * scale), to.Height);
        float Along(int at, int start, int room) => room <= 0 ? 0 : Math.Clamp((float)(at - start) / room, 0, 1);
        int x = to.Left + (int)MathF.Round(Along(w.Left, from.Left, from.Width - w.Width) * (to.Width - width));
        int y = to.Top + (int)MathF.Round(Along(w.Top, from.Top, from.Height - w.Height) * (to.Height - height));
        return new RECT(x, y, x + width, y + height);
    }

    /// <summary>
    /// Moves a window to another screen, maximized there if it was, minimized no more. False when Windows refuses (it runs
    /// as administrator).
    /// </summary>
    public static bool MoveTo(nint h, nint monitor)
    {
        h = Shown(h);
        var p = new WINDOWPLACEMENT { length = (uint)sizeof(WINDOWPLACEMENT) };
        if (!GetWindowPlacement(h, ref p)) return false;
        nint was = Win32.IsIconic(h) ? Win32.MonitorFromRect(ref p.rcNormalPosition, Win32.MONITOR_DEFAULTTONEAREST) : Win32.MonitorFromWindow(h, Win32.MONITOR_DEFAULTTONEAREST);
        bool max = p.showCmd == 3 || p.showCmd == 2 && (p.flags & 2) != 0;
        RECT from = Win32.MonitorRect(was, work: true), to = Win32.MonitorRect(monitor, work: true);
        // an app that sizes itself for its screen's scale is told of the new one as it lands, and does the rest itself
        var r = Moved(p.rcNormalPosition, from, to, 1);
        bool ok;
        if (max)
        {
            // Windows maximizes a window on the screen its normal place is on
            p.rcNormalPosition = r; p.showCmd = 9; p.flags = 4 /*WPF_ASYNCWINDOWPLACEMENT*/;
            ok = SetWindowPlacement(h, ref p) && ShowWindowAsync(h, 3);
        }
        else
        {
            if (Win32.IsIconic(h)) ShowWindowAsync(h, 9);
            ok = Win32.SetWindowPos(h, 0, r.Left, r.Top, r.Width, r.Height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | 0x4000 /*SWP_ASYNCWINDOWPOS*/);
        }
        return ok;
    }

    /// <summary>
    /// Makes a window that just landed on a screen fit there. Windows itself resizes one that knows nothing of a screen's
    /// scale, after it was put in its place, and going to a smaller screen it hung off the bottom.
    /// </summary>
    public static bool Fit(nint h, nint monitor)
    {
        h = Shown(h);
        if (Win32.IsIconic(h) || Win32.IsZoomed(h)) return false;
        if (Fitting(Placed(h), Win32.MonitorRect(monitor, work: true)) is not { } r || !Win32.GetWindowRect(h, out var whole)) return false;
        var seen = Placed(h);   // what's seen of it is smaller than what Windows moves: an invisible edge all around
        return Win32.SetWindowPos(h, 0, r.Left - (seen.Left - whole.Left), r.Top - (seen.Top - whole.Top), r.Width + whole.Width - seen.Width, r.Height + whole.Height - seen.Height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | 0x4000 /*SWP_ASYNCWINDOWPOS*/);
    }
    /// <summary>Where a window has to go to be wholly on a screen, or null when it is.</summary>
    internal static RECT? Fitting(RECT w, RECT work)
    {
        if (w.Left >= work.Left && w.Top >= work.Top && w.Right <= work.Right && w.Bottom <= work.Bottom) return null;
        int cx = Math.Min(w.Width, work.Width), cy = Math.Min(w.Height, work.Height);
        int x = Math.Clamp(w.Left, work.Left, work.Right - cx), y = Math.Clamp(w.Top, work.Top, work.Bottom - cy);
        return new RECT(x, y, x + cx, y + cy);
    }

    /// <summary>
    /// The same for every window of one app: the name a Store app or a web app in Chrome goes by, or else its program.
    /// Null when Windows won't say.
    /// </summary>
    public static string AppOf(OpenWindow w)
    {
        string id = null; try { id = WindowIcons.AppId(w.Hwnd); } catch { }
        return id is { Length: > 0 } ? id : w.Exe?.ToLowerInvariant();
    }

    /// <summary>Over every other window, or no more. <paramref name="under"/>: one of Isola's it stays below meanwhile.</summary>
    public static bool KeepOnTop(nint h, bool on, nint under) =>
        Win32.SetWindowPos(Shown(h), on ? under != 0 ? under : Win32.HWND_TOPMOST : Win32.HWND_NOTOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Async);

    /// <summary>To the taskbar, or back from it, without the keyboard going anywhere.</summary>
    public static void PutAway(nint h, bool away) => ShowWindowAsync(Shown(h), away ? 7 /*SW_SHOWMINNOACTIVE*/ : 4 /*SW_SHOWNOACTIVATE*/);

    /// <summary>A screen shared out between windows, with nothing between them.</summary>
    internal static RECT[] Shared(RECT work, int n) => Isola.Arrange.Layouts.Shared(work, n).Select(c => c.On(work, 0)).ToArray();

    /// <summary>
    /// One step of putting a window where <paramref name="cell"/> is: false when there's nothing left to do. A maximized or
    /// put-away one has to come back first, and one going to a screen with another scale sizes itself once it lands, so
    /// it's called again until the window is there.
    /// </summary>
    public static bool Settle(nint h, RECT cell)
    {
        h = Shown(h);
        if (!Win32.IsWindow(h)) return false;
        var p = new WINDOWPLACEMENT { length = (uint)sizeof(WINDOWPLACEMENT) };
        if (!GetWindowPlacement(h, ref p)) return false;
        if (p.showCmd is 2 or 3 || Win32.IsIconic(h))
        {
            p.showCmd = 4; p.flags = 4 /*WPF_ASYNCWINDOWPLACEMENT*/; p.rcNormalPosition = cell;
            return SetWindowPlacement(h, ref p);
        }
        var at = Placed(h);
        bool sizes = ((long)Win32.GetWindowLongPtr(h, -16) & 0x40000 /*WS_THICKFRAME*/) != 0;
        if (!sizes)
        {
            // it has the size it has: in the middle of its share, and one that fills its screen (a game) stays as it is
            if (at.Width >= cell.Width && at.Height >= cell.Height) return false;
            cell = new RECT(cell.Left + (cell.Width - at.Width) / 2, cell.Top + (cell.Height - at.Height) / 2, cell.Left + (cell.Width + at.Width) / 2, cell.Top + (cell.Height + at.Height) / 2);
        }
        if (Math.Abs(at.Left - cell.Left) <= 1 && Math.Abs(at.Top - cell.Top) <= 1 && Math.Abs(at.Right - cell.Right) <= 1 && Math.Abs(at.Bottom - cell.Bottom) <= 1) return false;
        // the borders nobody sees go over the edge, so what's seen meets in the middle
        if (!Win32.GetWindowRect(h, out var r)) return false;
        if (Isola.Native.OldScale.Put(h, cell, r, (at.Left - r.Left, at.Top - r.Top, r.Right - at.Right, r.Bottom - at.Bottom), Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Async)) return true;
        int x = cell.Left - (at.Left - r.Left), y = cell.Top - (at.Top - r.Top), right = cell.Right + (r.Right - at.Right), bottom = cell.Bottom + (r.Bottom - at.Bottom);
        return Win32.SetWindowPos(h, 0, x, y, right - x, bottom - y, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Async);
    }

    /// <summary>A program's question over a window of its own that can be seen: it goes with that one, not beside it.</summary>
    public static bool Dialog(nint h) => Win32.GetWindow(h, 4 /*GW_OWNER*/) is var o && o != 0 && Win32.IsWindowVisible(o) && !Win32.IsIconic(o) && Win32.GetWindowRect(o, out var r) && r.Width > 0 && r.Height > 0;

    /// <summary>A window with a title bar that's really there: not the desktop, the taskbar or a menu.</summary>
    public static bool Arrangeable(nint h) => h != 0 && Win32.IsWindow(h) && Isola.Arrange.WindowDrag.Lists(h) && ((long)Win32.GetWindowLongPtr(h, -16) & 0xC00000 /*WS_CAPTION*/) != 0;

    /// <summary>The size and place it has when it's neither maximized nor put away, as seen; null when Windows won't say.</summary>
    public static RECT? Own(nint h)
    {
        h = Shown(h);
        var p = new WINDOWPLACEMENT { length = (uint)sizeof(WINDOWPLACEMENT) };
        if (!GetWindowPlacement(h, ref p)) return null;
        if (p.showCmd is not (2 or 3)) return Placed(h);
        // Windows counts from the corner beside the taskbar, not the screen's
        var screen = Win32.MonitorFromRect(ref p.rcNormalPosition, Win32.MONITOR_DEFAULTTONEAREST); RECT all = Win32.MonitorRect(screen), work = Win32.MonitorRect(screen, work: true);
        var r = p.rcNormalPosition; int dx = work.Left - all.Left, dy = work.Top - all.Top, b = ((long)Win32.GetWindowLongPtr(h, -16) & 0x40000) != 0 ? Hidden(h) : 0;
        return new RECT(r.Left + dx + b, r.Top + dy, r.Right + dx - b, r.Bottom + dy - b);
    }
    /// <summary>The border nobody sees at a window's sides and under it, by its screen's scale: a maximized one has none to measure.</summary>
    static int Hidden(nint h) { uint dpi = Win32.GetDpiForWindow(h); return dpi == 0 ? 7 : (GetSystemMetricsForDpi(32 /*SM_CXSIZEFRAME*/, dpi) + GetSystemMetricsForDpi(92 /*SM_CXPADDEDBORDER*/, dpi)) - 1; }

    /// <summary>Out of being maximized, straight to there, as seen. The program does it when it gets to it.</summary>
    public static bool Unmaximize(nint h, RECT to)
    {
        h = Shown(h);
        var p = new WINDOWPLACEMENT { length = (uint)sizeof(WINDOWPLACEMENT) };
        if (!GetWindowPlacement(h, ref p)) return false;
        nint on = Win32.MonitorFromRect(in to, Win32.MONITOR_DEFAULTTONEAREST);
        RECT all = Win32.MonitorRect(on), work = Win32.MonitorRect(on, work: true); int dx = work.Left - all.Left, dy = work.Top - all.Top, b = Hidden(h);
        p.rcNormalPosition = new RECT(to.Left - dx - b, to.Top - dy, to.Right - dx + b, to.Bottom - dy + b);
        p.showCmd = 4 /*SW_SHOWNOACTIVATE*/; p.flags = 4 /*WPF_ASYNCWINDOWPLACEMENT*/;
        return SetWindowPlacement(h, ref p);
    }

    /// <summary>All of a screen (0: the one it's on), with <paramref name="own"/> as the size its own button gives it back.</summary>
    public static bool Maximize(nint h, RECT own, nint on = 0)
    {
        h = Shown(h);
        if (on == 0) on = Win32.MonitorFromWindow(h, Win32.MONITOR_DEFAULTTONEAREST);
        // Windows maximizes a window on the screen its own place is on
        if (Win32.MonitorFromRect(in own, Win32.MONITOR_DEFAULTTONEAREST) is var had && had != on) own = Moved(own, Win32.MonitorRect(had, work: true), Win32.MonitorRect(on, work: true), Win32.GetDpiForMonitor(had, 0, out uint a, out _) == 0 && Win32.GetDpiForMonitor(on, 0, out uint c, out _) == 0 && a > 0 ? (float)c / a : 1);
        var p = new WINDOWPLACEMENT { length = (uint)sizeof(WINDOWPLACEMENT) };
        if (!GetWindowPlacement(h, ref p)) return false;
        RECT all = Win32.MonitorRect(on), work = Win32.MonitorRect(on, work: true); int dx = work.Left - all.Left, dy = work.Top - all.Top, b = Hidden(h);
        p.rcNormalPosition = new RECT(own.Left - dx - b, own.Top - dy, own.Right - dx + b, own.Bottom - dy + b);
        p.showCmd = 3; p.flags = 4 /*WPF_ASYNCWINDOWPLACEMENT*/;
        return SetWindowPlacement(h, ref p);
    }
    [LibraryImport("user32.dll")] private static partial int GetSystemMetricsForDpi(int index, uint dpi);

    /// <summary>Over the other windows, without the keyboard. Only the program in front may.</summary>
    public static void ToFront(nint h) => Win32.SetWindowPos(Shown(h), 0 /*HWND_TOP*/, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Async);
    const uint Async = 0x4000;   // SWP_ASYNCWINDOWPOS: one that doesn't answer isn't waited for

    [StructLayout(LayoutKind.Sequential)]
    internal struct WINDOWPLACEMENT { public uint length, flags, showCmd; public POINT ptMin, ptMax; public RECT rcNormalPosition; }

    [LibraryImport("user32.dll")] private static partial int EnumWindows(delegate* unmanaged<nint, nint, int> f, nint l);
    [LibraryImport("user32.dll")] private static partial nint GetLastActivePopup(nint h);
    [LibraryImport("user32.dll")] private static partial void SwitchToThisWindow(nint h, [MarshalAs(UnmanagedType.Bool)] bool altTab);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowPlacement(nint h, ref WINDOWPLACEMENT p);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPlacement(nint h, ref WINDOWPLACEMENT p);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindowAsync(nint h, int cmd);
}
