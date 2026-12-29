using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Isola.App;
using Isola.Island;
using Isola.Native;
using Isola.Render;

namespace Isola.Shell;

/// <summary>
/// The two windows that make the island, on the laptop panel only.
///
/// * The visual window draws everything through DirectComposition. It is
///   layered + transparent, so it never takes a click: the desktop under the
///   glow and shadow stays usable.
/// * The input window has no pixels at all; its window region is set every
///   frame to the island's current shape, so exactly the island - and nothing
///   around it - takes the mouse, touch, keyboard and dropped files.
///
/// (A window region would also clip what DirectComposition draws, which is why
/// these are two windows and not one. Probed on this machine before writing it.)
/// </summary>
public sealed unsafe partial class Host : IIslandHost
{
    public nint Visual { get; private set; }
    public nint Input { get; private set; }
    public Surface Surface { get; private set; }
    public Island.Island Island;
    public Monitor Monitor { get; private set; }
    public float Scale { get; private set; } = 1;
    /// <summary>The windows' top-left on screen, in pixels.</summary>
    public int Left { get; private set; }
    public int Top { get; private set; }
    // DIPs, before the user's island scale. Wide enough for the performance strip with every reading on (it was 900,
    // and cut the strip's ends off); never wider than the screen it's on
    public const float WinW = 1080, WinH = 560;
    // The user's island size is folded into the DPI, so text and shapes scale
    // together and the island's own coordinate space never changes.
    public float WindowWidth { get; private set; } = WinW;
    public float WindowHeight => WinH;
    bool shown;
    RECT lastRgn;
    bool frameRequested = true;
    public bool FrameRequested { get => frameRequested; set => frameRequested = value; }
    readonly DropTarget drop = new();
    readonly StrategyBasedComWrappers cw = new();
    nint dropPtr;
    public Action<uint, nint, nint> SystemMessage;    // everything the input window gets that is not input
    public Action<string> OpenSettingsRequested;
    public Action<int, int> ContextMenuRequested;
    nint arrow, hand, ibeam;
    bool tracking;
    bool keyboard;
    /// <summary>The island has the keyboard: it was opened by a key, or something is typed in it.</summary>
    public bool HasKeyboard => keyboard;
    long origEx;
    // touch / pen
    uint pointerId; TouchInput touch; Island.Island touchFor; nint lastMoveL;
    POINT mouseDown; bool mouseDownBg;

    static readonly Dictionary<nint, Host> byHwnd = new();

    public void Create()
    {
        nint inst = Win32.GetModuleHandleW(null);
        arrow = Win32.LoadCursorW(0, Win32.IDC_ARROW); hand = Win32.LoadCursorW(0, Win32.IDC_HAND); ibeam = Win32.LoadCursorW(0, Win32.IDC_IBEAM);
        Register("Isola.Visual", inst);
        Register("Isola.Input", inst);
        Visual = Win32.CreateWindowExW(Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_TOPMOST | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE,
            "Isola.Visual", "Isola", Win32.WS_POPUP, 0, 0, 100, 100, 0, 0, inst, 0);
        Input = Win32.CreateWindowExW(Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_TOPMOST | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE,
            "Isola.Input", "Isola input", Win32.WS_POPUP, 0, 0, 100, 100, 0, 0, inst, 0);
        if (Visual == 0 || Input == 0) throw new InvalidOperationException($"CreateWindowEx failed ({Marshal.GetLastPInvokeError()})");
        byHwnd[Visual] = this; byHwnd[Input] = this;
        SetLayeredWindowAttributes(Visual, 0, 255, 2);
        origEx = Win32.GetWindowLongPtr(Input, Win32.GWL_EXSTYLE);
        // The other windows each get a device of their own (see Gfx). Room for one more frame, as they have (Surface.Queue): beside
        // a screen at another rate Windows often takes a frame only after the next refresh, and that one was then missed
        Surface = new Surface(Visual, 100, 100) { Lane = Isola.Render.Gfx.Main, Queue = App.SettingsWindow.FrameQueue };

        drop.Enter = files => Island?.DragEnter(files);
        drop.Over = () => Island?.DragOver();
        drop.Leave = () => Island?.DragLeave();
        drop.Dropped = files => Island?.Drop(files);
        nint unk = cw.GetOrCreateComInterfaceForObject(drop, CreateComInterfaceFlags.None);
        Marshal.QueryInterface(unk, typeof(IDropTarget).GUID, out dropPtr);
        Marshal.Release(unk);
        drop.Window = DragOut.Window = Input;
        int hr = Win32.RegisterDragDrop(Input, dropPtr);
        if (hr < 0) Log.W("host", $"RegisterDragDrop failed 0x{hr:X8}: the shelf won't take drops");
        Log.I("host", $"windows created: visual 0x{Visual:X} input 0x{Input:X}");
    }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);

    static void Register(string cls, nint inst)
    {
        fixed (char* name = cls)
        {
            var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &Proc, hInstance = inst, lpszClassName = name, hCursor = Win32.LoadCursorW(0, Win32.IDC_ARROW) };
            Win32.RegisterClassExW(&wc);
        }
    }

    /// <summary>Put the windows at the top center of the laptop panel.</summary>
    public void Place(Monitor m, double islandScale)
    {
        Monitor = m;
        if (m == null) { SetShown(false); return; }
        Scale = m.Dpi / 96f * (float)islandScale;
        WindowWidth = Math.Min(WinW, (float)Math.Floor(m.Bounds.Width / Scale));
        int w = (int)Math.Ceiling(WindowWidth * Scale), h = (int)Math.Ceiling(WindowHeight * Scale);
        int x = m.Bounds.Left + (m.Bounds.Width - w) / 2, y = m.Bounds.Top;
        Left = x; Top = y;
        placing = true;
        Win32.SetWindowPos(Visual, Win32.HWND_TOPMOST, x, y, w, h, Win32.SWP_NOACTIVATE);
        Win32.SetWindowPos(Input, Win32.HWND_TOPMOST, x, y, w, h, Win32.SWP_NOACTIVATE);
        placing = false;
        Surface.Dpi = 96f * Scale;
        Surface.Resize(w, h);
        lastRgn = default;
        Log.I("host", $"placed on {m.GdiName} at ({x},{y}) {w}x{h}px, scale {Scale:0.##}");
        RequestFrame();
    }

    /// <summary>
    /// Over a game the island takes no input: its input window steps out, so every click (a strategy game scrolling
    /// at the top edge) reaches the game. Its own window stays the size it always is: cutting it down to the strip
    /// (to let Windows send the game straight to the screen) switched the game between that and being composed each
    /// time the strip came and went, and with G-Sync the screen flashed black at each switch.
    /// </summary>
    public bool PassThrough { get; private set; }

    public void SetPassThrough(bool on)
    {
        if (PassThrough == on) return;
        PassThrough = on;
        // the input window stays where it is: clicks pass through its empty region (the island sets it so over a
        // game). Hiding and showing it at each look in and out of the game changed a window over the game, and with
        // G-Sync the screen flashed black each time.
        if (on) { Win32.SetWindowRgn(Input, Win32.CreateRectRgn(0, 0, 0, 0), false); lastRgn = default; lastRadius = -1; }
        Log.D("host", on ? "takes no input (a game is in front)" : "takes input again");
    }

    /// <summary>
    /// Leaves the island out of screen captures (Windows' own exclusion: screenshots, OBS's display capture, Medal and
    /// other recorders that capture the screen); a game captured on its own never had it. A capture card records the
    /// screen's signal, which nothing can leave out.
    /// </summary>
    public void ExcludeFromCapture(bool on)
    {
        if (on == excluded) return;
        excluded = on;
        Win32.SetWindowDisplayAffinity(Visual, on ? 0x11u /*WDA_EXCLUDEFROMCAPTURE*/ : 0u);
        Log.D("host", on ? "left out of screen captures" : "in screen captures again");
    }
    bool excluded;

    /// <summary>
    /// Bring both windows back to the top of the topmost band, if <paramref name="cover"/> (a window that just came
    /// forward) went above them where they are. They were put back on top every time any window came forward:
    /// re-placing a window over a game made Windows recompose it, and with G-Sync each click into or out of the game
    /// flashed the screen black.
    /// </summary>
    public void Reassert(nint cover = 0)
    {
        if (!shown) return;
        // Windows' own passing overlays (Alt+Tab's switcher, Task View) cover the island for a moment and go: being
        // put back above them did nothing but move the island's windows over a game again
        if (cover != 0 && Win32.ClassName(cover) is "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "TaskSwitcherWnd" or "ForegroundStaging" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return;
        if (cover != 0 && !CoveredBy(cover)) return;
        if (cover != 0)
        {
            // a game that takes the top back on every click would fill the log: once every few seconds, with a count
            coverCount++;
            double t = Environment.TickCount64 / 1000.0;
            if (t - coverLogged > 5) { Log.D("host", $"back above {Win32.ClassName(cover)}, which came forward over the island" + (coverCount > 1 ? $" ({coverCount}x)" : "")); coverLogged = t; coverCount = 0; }
        }
        Pin(Visual, Input, toggle: false);
    }

    /// <summary>
    /// Puts the windows at the top of the always-on-top band, in order (the last one ends up highest). Without
    /// SWP_NOOWNERZORDER: the input window owns the hidden window Windows' text input makes for it, and with that flag
    /// Windows answered the move with success and left the window where it was (seen 2026-12-07, the island stuck
    /// under Discord). <paramref name="toggle"/> takes them out of the band first, for a window Windows thinks is
    /// already on top while it isn't.
    /// </summary>
    internal static void Pin(nint first, nint second, bool toggle)
    {
        const uint f = Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE;
        foreach (var h in new[] { first, second })
        {
            if (h == 0) continue;
            if (toggle) Win32.SetWindowPos(h, Win32.HWND_NOTOPMOST, 0, 0, 0, 0, f);
            Win32.SetWindowPos(h, Win32.HWND_TOPMOST, 0, 0, 0, 0, f);
        }
    }

    /// <summary>
    /// A visible ordinary window (not always-on-top) above <paramref name="h"/> and over it, or 0. Above an
    /// always-on-top window there should never be one; when there is, the island has sunk, and it shows behind the
    /// apps. One that doesn't overlap the island (a window on the other screen) hides nothing, and the island is left
    /// alone: each re-pin is a change to the window order while someone is switching windows.
    /// </summary>
    internal static nint SunkUnder(nint h, nint partner = 0)
    {
        Win32.GetWindowRect(h, out var me);
        for (nint w = Win32.GetWindow(h, 3 /*GW_HWNDPREV*/); w != 0; w = Win32.GetWindow(w, 3))
        {
            // the island's other window isn't an app over it
            if (w == partner || !Win32.IsWindowVisible(w) || (Win32.GetWindowLongPtr(w, Win32.GWL_EXSTYLE) & Win32.WS_EX_TOPMOST) != 0 || Win32.IsCloaked(w)) continue;
            if (!Win32.GetWindowRect(w, out var r) || r.Left >= me.Right || r.Right <= me.Left || r.Top >= me.Bottom || r.Bottom <= me.Top) continue;
            return w;
        }
        return 0;
    }

    /// <summary>When the island last put itself back on top (Ui time), to tell whether a window that comes forward
    /// right after had anything to do with it.</summary>
    public double LastRepinned = double.NegativeInfinity;

    /// <summary>
    /// Brings the island back on top if it sank under an ordinary window, whatever "Stay on top of other
    /// always-on-top windows" says: that setting is about other always-on-top windows, and an app's window covering
    /// the island is never wanted. On 2026-12-07 a recording opened from the shelf left both windows under Discord
    /// and Chrome while still marked always-on-top, and the island stayed behind every app. Checked when another
    /// window comes forward and every two seconds; costs a walk over the few windows above the island.
    /// True when it had sunk.
    /// </summary>
    public bool Resurface()
    {
        if (!shown) return false;
        return Resurface(Visual, Input, (under, fixedIt) =>
        {
            LastRepinned = Ui.Clock.Now;
            var fg = Win32.GetForegroundWindow();
            Log.I("host", $"the island had sunk under {Win32.ClassName(under)}; " + (fixedIt ? "back on top" : "couldn't get it back on top") +
                $" (in front: {Win32.ClassName(fg)})");
        });
    }

    internal static bool Resurface(nint visual, nint input, Action<nint, bool> report)
    {
        nint under = SunkUnder(visual, input);
        if (under == 0) under = SunkUnder(input, visual);
        if (under == 0) return false;
        Pin(visual, input, toggle: false);
        if (SunkUnder(visual, input) != 0 || SunkUnder(input, visual) != 0) Pin(visual, input, toggle: true);
        report?.Invoke(under, SunkUnder(visual, input) == 0 && SunkUnder(input, visual) == 0);
        return true;
    }

    int coverCount; double coverLogged = double.NegativeInfinity;

    /// <summary>Whether <paramref name="h"/> is above the island in the topmost band and overlaps its window.</summary>
    bool CoveredBy(nint h)
    {
        bool above = false;
        for (nint w = Win32.GetWindow(Visual, 3 /*GW_HWNDPREV: the window above*/); w != 0; w = Win32.GetWindow(w, 3))
            if (w == h) { above = true; break; }
        if (!above) return false;
        if (!Win32.GetWindowRect(h, out var r) || !Win32.GetWindowRect(Visual, out var me)) return true;
        return r.Left < me.Right && me.Left < r.Right && r.Top < me.Bottom && me.Top < r.Bottom;
    }

    // ---- IIslandHost ---------------------------------------------------------
    public void RequestFrame() { frameRequested = true; if (TraceRequests) Tally(); }

    /// <summary>Counts who asks for frames (the verbose log, when the island won't rest).</summary>
    public bool TraceRequests;
    readonly Dictionary<string, int> requesters = new();
    void Tally()
    {
        try
        {
            var lines = new System.Diagnostics.StackTrace(2, false).ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            string who = string.Join(" < ", lines.Take(2).Select(l => l.Trim().Replace("at ", "")));
            requesters[who] = requesters.GetValueOrDefault(who) + 1;
        }
        catch { }
    }
    /// <summary>The most frequent askers since the last call, and the count starts again.</summary>
    public string TopRequesters()
    {
        string s = string.Join("; ", requesters.OrderByDescending(x => x.Value).Take(4).Select(x => $"{x.Value}x {x.Key}"));
        requesters.Clear();
        return s;
    }

    public void SetShown(bool on)
    {
        off.Want(on);
        Show(off.Visible);
    }
    void Show(bool on)
    {
        if (on == shown) return;
        if (on && Monitor == null) return;
        shown = on;
        Win32.ShowWindow(Visual, on ? Win32.SW_SHOWNA : Win32.SW_HIDE);
        Win32.ShowWindow(Input, on ? Win32.SW_SHOWNA : Win32.SW_HIDE);
        if (on) Reassert();
        Log.D("host", on ? "shown" : "hidden (no composition work while off)");
        RequestFrame();
    }
    public bool Shown => shown;

    /// <summary>
    /// A game has this screen to itself (see <see cref="ExclusiveScreen"/>): both windows are hidden at once, whatever the
    /// island would show, and none of what puts them back on top runs. Off, they're as the island wants them.
    /// </summary>
    public void KeepOff(bool on)
    {
        if (off.Kept == on) return;
        off.Keep(on);
        Show(off.Visible);
        Log.I("host", on ? "a game has the screen to itself: Isola's windows are off it" : "the screen is shared again");
    }
    OffScreen off;
    /// <summary>What the island asks for, and whether a game keeps it from showing.</summary>
    internal struct OffScreen
    {
        bool wanted;
        public bool Kept { get; private set; }
        public void Want(bool on) => wanted = on;
        public void Keep(bool on) => Kept = on;
        public readonly bool Visible => wanted && !Kept;
    }
    public void BackOnTop() { if (Win32.GetForegroundWindow() is var fg && fg != 0) Reassert(fg); }

    /// <summary>Whether the pointer is over the island's input area (in screen pixels, with a small margin).</summary>
    public bool PointerOverIsland(int margin = 8)
    {
        if (lastRgn.Width <= 0 || !Win32.GetCursorPos(out var p)) return false;
        int x = p.X - Left, y = p.Y - Top;
        bool In(RECT q) => q.Width > 0 && x >= q.Left - margin && x <= q.Right + margin && y >= q.Top - margin && y <= q.Bottom + margin;
        return In(lastRgn) || In(lastExtra);
    }
    RECT lastExtra;

    public void SetHitArea(Box b, float radius, Box extra = default)
    {
        RECT r = b.W <= 0 ? default : new RECT((int)Math.Floor(b.X * Scale), (int)Math.Floor(b.Y * Scale), (int)Math.Ceiling(b.Right * Scale), (int)Math.Ceiling(b.Bottom * Scale));
        int rad = (int)(radius * 2 * Scale);
        RECT ex = extra.W <= 0 ? default : new RECT((int)Math.Floor(extra.X * Scale), (int)Math.Floor(extra.Y * Scale), (int)Math.Ceiling(extra.Right * Scale), (int)Math.Ceiling(extra.Bottom * Scale));
        if (r.Equals(lastRgn) && lastRadius == rad && ex.Equals(lastExtra)) return;
        lastRgn = r; lastRadius = rad; lastExtra = ex;
        nint rgn = r.Width <= 0 ? Win32.CreateRectRgn(0, 0, 0, 0) : Win32.CreateRoundRectRgn(r.Left, r.Top, r.Right + 1, r.Bottom + 1, rad, rad);
        if (ex.Width > 0) { nint more = Win32.CreateRectRgn(ex.Left, ex.Top, ex.Right + 1, ex.Bottom + 1); Win32.CombineRgn(rgn, rgn, more, 2 /*RGN_OR*/); Win32.DeleteObject(more); }
        Win32.SetWindowRgn(Input, rgn, false);   // the system owns rgn now
    }
    int lastRadius;

    public void TouchTyping(bool on) => TouchKeyboard.Want(Input, on);

    public void TakeKeyboard(bool on)
    {
        keyboard = on;
        if (on)
        {
            focusReturn.Cancel();   // taken again before the last keys were let go: nothing goes back
            // drop NOACTIVATE so the window can hold the keyboard, then take it
            var fg = Overlays.Behind(Win32.GetForegroundWindow());
            if (fg != Input) prevForeground = fg;
            Win32.SetWindowLongPtr(Input, Win32.GWL_EXSTYLE, (nint)(origEx & ~(long)Win32.WS_EX_NOACTIVATE));
            Win32.AllowSetForegroundWindow(-1);
            bool ok = Win32.SetForegroundWindow(Input);
            Win32.SetFocus(Input);
            if (!ok) ForceForeground();
            ok = Win32.GetForegroundWindow() == Input;
            Log.D("host", ok ? "keyboard taken" : "Windows kept the keyboard");
            if (!ok) ClickForKeyboard(5);
            // an open capture covers its screen, the island too: opened by a key, it had the keyboard and couldn't be seen
            if (App.CaptureOverlay.Window != 0) Reassert();
        }
        else
        {
            UnderCapture();
            Win32.SetWindowLongPtr(Input, Win32.GWL_EXSTYLE, (nint)origEx);
            // give focus back to whatever had it, so typing carries on where it was: once Escape and Enter are let
            // go, or the window behind gets the rest of the press that closed the island (FocusReturn)
            focusReturn.When(() =>
            {
                if (Win32.GetForegroundWindow() == Input && prevForeground != 0 && Win32.IsWindow(prevForeground)) Win32.SetForegroundWindow(prevForeground);
                prevForeground = 0;
            });
        }
    }
    /// <summary>Back under a capture that's open, once the island has closed.</summary>
    void UnderCapture()
    {
        if (App.CaptureOverlay.Window != 0) Ui.After(0.35, () => { if (!keyboard) App.CaptureOverlay.BackOver(Input, Visual); });
    }
    /// <summary>After a menu, which needs the input window in front: the keyboard back where it was, unless something else has it by now.</summary>
    public void ReturnKeyboard() { if (!keyboard) focusReturn.When(() => { if (!keyboard) Front(); }); }

    /// <summary>The window in front; with a menu of the island's open, the one behind it, in front again.</summary>
    public nint Front()
    {
        nint fg = Win32.GetForegroundWindow();
        if (fg != Input || keyboard || prevForeground == 0 || !Win32.IsWindow(prevForeground)) return fg;
        fg = prevForeground; prevForeground = 0;
        Win32.SetForegroundWindow(fg);
        return Win32.GetForegroundWindow();
    }
    readonly FocusReturn focusReturn = new(() => Win32.GetAsyncKeyState(0x1B) < 0 || Win32.GetAsyncKeyState(0x0D) < 0);
    public nint prevForeground;

    /// <summary>
    /// Windows only lets the process that received the last input take the
    /// foreground. A hotkey counts, a click on the island counts; if neither
    /// does, a zero-length synthetic Alt tap makes us the last input source -
    /// the documented-behavior workaround every launcher uses.
    /// </summary>
    void ForceForeground()
    {
        Win32.keybd_event(0x12, 0, 0, 0); Win32.keybd_event(0x12, 0, 2, 0);
        Win32.SetForegroundWindow(Input);
        Win32.SetFocus(Input);
    }

    /// <summary>
    /// With one of Windows' own notifications holding the keyboard (one that waits for an answer, and no other window
    /// open to take it), Windows refuses every program that asks for it: search opened, and nothing typed arrived. A
    /// click always gets it, so the island clicks itself, where nothing covers it, and ignores the click.
    /// </summary>
    void ClickForKeyboard(int tries)
    {
        if (!keyboard || Win32.GetForegroundWindow() == Input || tries == 0) return;
        // (hidden a moment ago, it has no shape yet; a button held is the user's own)
        var p = new POINT(Left + (lastRgn.Left + lastRgn.Right) / 2, Top + lastRgn.Top + Math.Min(lastRgn.Height / 2, (int)(12 * Scale)));
        if (shown && lastRgn.Width > 0 && Win32.GetAsyncKeyState(1) >= 0 && Win32.GetAsyncKeyState(2) >= 0 && Win32.WindowFromPoint(p) == Input)
        {
            Log.D("host", "clicking for the keyboard");
            Win32.ClickAt(p);
        }
        Ui.After(0.08, () => ClickForKeyboard(tries - 1));
    }

    public void SetCursor(CursorKind k) => Win32.SetCursor(k switch { CursorKind.Hand => hand, CursorKind.IBeam => ibeam, _ => arrow });

    public (float x, float y, bool onScreen) Cursor()
    {
        if (Monitor == null) return (-1e4f, -1e4f, false);
        Win32.GetCursorPos(out var p);
        bool on = p.X >= Monitor.Bounds.Left && p.X < Monitor.Bounds.Right && p.Y >= Monitor.Bounds.Top && p.Y < Monitor.Bounds.Bottom;
        Win32.GetWindowRect(Visual, out var wr);
        return ((p.X - wr.Left) / Scale, (p.Y - wr.Top) / Scale, on);
    }

    /// <summary>A place on the screen in the island's own window (DIPs), as <see cref="Cursor"/> gives the pointer.</summary>
    public Box ToDip(RECT r)
    {
        Win32.GetWindowRect(Visual, out var wr);
        return new Box((r.Left - wr.Left) / Scale, (r.Top - wr.Top) / Scale, r.Width / Scale, r.Height / Scale);
    }

    /// <summary>The pointer shows as it does over text, in whatever app it's over.</summary>
    public bool PointerOverText()
    {
        var ci = new CURSORINFO { cbSize = (uint)sizeof(CURSORINFO) };
        return Win32.GetCursorInfo(ref ci) && ci.hCursor == ibeam;
    }

    public void OpenSettings(string section = null) => OpenSettingsRequested?.Invoke(section);
    public nint Foreground() => Win32.GetForegroundWindow();
    public nint Window => Input;

    public void ShowContextMenu(float x, float y)
    {
        Win32.GetCursorPos(out var p);
        ContextMenuRequested?.Invoke(p.X, p.Y);
    }

    public void StartFileDrag(IReadOnlyList<string> paths) => Ui.Post(() => DragAway(() => DragOut.Files(paths)));
    public void StartTextDrag(string text) => Ui.Post(() => DragAway(() => DragOut.Text(text)));

    /// <summary>A drag out of the island. Windows' own drags only follow a held mouse button: with a finger, the button is
    /// held for it and the pointer brought along until it lifts (as browsers do), or the drag ended where it began.</summary>
    void DragAway(Action drag)
    {
        if (Island?.Ux.FingerDown != true) { drag(); return; }
        fingerDrag = true;
        // where the finger came down, which is on the island: a press further along could land in another window. The
        // drag starts once the press has arrived as a message, as until then Windows takes the button for up
        whenHeld = () =>
        {
            try { drag(); }
            finally
            {
                if (fingerDrag) { fingerDrag = false; Win32.LeftButton(false); }
                touch?.Cancel(); pointerId = 0;
            }
        };
        Win32.SetCursorPos(fingerFrom.X, fingerFrom.Y); Win32.LeftButton(true);
    }
    bool fingerDrag; POINT finger, fingerFrom; Action whenHeld;

    // ---- window procedure ------------------------------------------------------
    [UnmanagedCallersOnly]
    static nint Proc(nint h, uint m, nint w, nint l)
    {
        try
        {
            if (byHwnd.TryGetValue(h, out var host)) { var r = host.Handle(h, m, w, l); if (r.HasValue) return r.Value; }
        }
        catch (Exception ex) { Log.E("host", $"message 0x{m:X} failed", ex); }
        return Win32.DefWindowProcW(h, m, w, l);
    }

    (float, float) Dip(nint l) => (Win32.LoWord(l) / Scale, Win32.HiWord(l) / Scale);

    bool placing;

    /// <summary>
    /// The island is pinned: nothing but <see cref="Place"/> may move or resize
    /// it (not Win+arrows, not a window manager, not a stray SetWindowPos), and
    /// it cannot be minimized or maximized. Showing, hiding and Z order still pass.
    /// </summary>
    nint? Pinned(uint m, nint w, nint l)
    {
        if (m == Win32.WM_WINDOWPOSCHANGING && !placing)
        {
            uint* flags = (uint*)(l + 32);   // WINDOWPOS.flags
            *flags |= Win32.SWP_NOMOVE | Win32.SWP_NOSIZE;
            return 0;
        }
        if (m == Win32.WM_SYSCOMMAND)
        {
            uint sc = (uint)w & 0xFFF0;
            if (sc is 0xF010 /*MOVE*/ or 0xF000 /*SIZE*/ or 0xF020 /*MINIMIZE*/ or 0xF030 /*MAXIMIZE*/ or 0xF120 /*RESTORE*/) return 0;
        }
        if (m == Win32.WM_NCLBUTTONDOWN) return 0;   // no caption to drag, and none emulated
        return null;
    }

    nint? Handle(nint h, uint m, nint w, nint l)
    {
        if (Pinned(m, w, l) is nint pinned) return pinned;
        if (h == Visual)
        {
            if (m == Win32.WM_NCHITTEST) return Win32.HTTRANSPARENT;
            return null;
        }
        var isl = Island;
        switch (m)
        {
            case Win32.WM_MOUSEACTIVATE:
                return keyboard ? null : Win32.MA_NOACTIVATE;
            case Win32.WM_SETCURSOR:
                return null;
            case Win32.WM_MOUSEMOVE when fingerDrag || Win32.GetMessageExtraInfo() == Win32.OwnButton: return 0;
            case Win32.WM_LBUTTONDOWN or Win32.WM_LBUTTONUP when Win32.GetMessageExtraInfo() == Win32.OwnButton:   // held for a finger: not a click
                if (m == Win32.WM_LBUTTONDOWN && whenHeld is { } start) { whenHeld = null; Ui.Post(start); }
                return 0;
            case Win32.WM_MOUSEMOVE:
            {
                // the mouse is back once it really moves (Windows also sends a move when a window changes shape under a still cursor)
                if (l != lastMoveL) { lastMoveL = l; if (Island != null) Island.Ux.TouchMode = false; }
                if (!tracking)
                {
                    var tme = new TRACKMOUSEEVENT { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = Win32.TME_LEAVE, hwndTrack = Input };
                    Win32.TrackMouseEvent(ref tme); tracking = true;
                }
                var (x, y) = Dip(l);
                isl?.MouseMove(x, y);
                if (mouseDownBg)
                {
                    // press-and-drag on the island's body: up and down it follows the pointer (released far
                    // enough down it opens search, up it hides); sideways it's a swipe, judged on release
                    var (sx, sy) = ScreenDip();
                    if (drag.Move(sx, sy, Ui.Clock.Now)) { isl?.Ux.CancelPress(); Log.D("host", $"drag started on the island body ({(drag.Sideways ? "sideways" : "up/down")})"); }
                    if (drag.Dragging && !drag.Sideways) { var (ddx, ddy) = drag.Offset(sx, sy); isl?.DragTo(ddx, ddy); }
                }
                return 0;
            }
            case Win32.WM_MOUSELEAVE:
                tracking = false;
                isl?.MouseLeave();
                return 0;
            case Win32.WM_LBUTTONDOWN:
            {
                var (x, y) = Dip(l);
                Win32.SetCapture(Input);
                mouseDown = new POINT(Win32.LoWord(l), Win32.HiWord(l));
                var (dsx, dsy) = ScreenDip();
                drag.Down(dsx, dsy, Ui.Clock.Now);
                mouseDownBg = isl != null && isl.DragsFrom(x, y);
                swallowUp = false;
                isl?.MouseDown(x, y);
                return 0;
            }
            case Win32.WM_LBUTTONUP:
            {
                Win32.ReleaseCapture();
                var (x, y) = Dip(l);
                mouseDownBg = false;
                if (drag.Dragging)
                {
                    var (usx, usy) = ScreenDip();
                    var (udx, udy, vy) = drag.Up(usx, usy, Ui.Clock.Now);
                    drag.Down(usx, usy, Ui.Clock.Now);   // done with this one
                    // dragged sideways it was never a click (it used to open the island); far enough, it's a swipe
                    if (drag.Sideways || Math.Abs(udx) > Math.Abs(udy)) { if (Math.Abs(udx) > MouseDrag.SideSwipe) isl?.Swipe(udx, 0); }
                    else isl?.DragEnd(udx, udy, vy);
                    return 0;
                }
                if (swallowUp) { swallowUp = false; isl?.Ux.Up(-1e4f, -1e4f); return 0; }
                isl?.MouseUp(x, y);
                return 0;
            }
            case Win32.WM_RBUTTONUP: { var (x, y) = Dip(l); isl?.RightClick(x, y); return 0; }
            case Win32.WM_MOUSEWHEEL:
            case Win32.WM_MOUSEHWHEEL:
            {
                POINT p = new(Win32.LoWord(l), Win32.HiWord(l)); Win32.ScreenToClient(Input, ref p);
                // Windows says whether a touchpad sent it (a precision touchpad's steps can be a notch's size)
                bool pad = Win32.GetCurrentInputMessageSource(out var src) && src.deviceType == Win32.IMDT_TOUCHPAD;
                isl?.Wheel(p.X / Scale, p.Y / Scale, Win32.HiWord(w), m == Win32.WM_MOUSEHWHEEL, pad, Win32.GetAsyncKeyState(0x10) < 0);
                return 0;
            }
            case Win32.WM_POINTERDOWN:
            case Win32.WM_POINTERUPDATE:
            case Win32.WM_POINTERUP:
            case WM_POINTERCAPTURECHANGED:
                return Pointer(m, w) ? 0 : null;
            case Win32.WM_KEYDOWN:
            case Win32.WM_SYSKEYDOWN:
            {
                bool ctrl = Win32.CtrlHeld(), shift = Win32.GetKeyState(0x10) < 0;
                if (isl != null && isl.KeyDown((int)w, ctrl, shift, (l >> 30 & 1) != 0)) return 0;
                return null;
            }
            case Win32.WM_CHAR:
                if (isl != null && isl.CharIn((char)w)) return 0;
                return null;
            case Win32.WM_ACTIVATE:
                if ((w & 0xFFFF) == 0 && keyboard) { keyboard = false; Win32.SetWindowLongPtr(Input, Win32.GWL_EXSTYLE, (nint)origEx); isl?.KeyboardLost(); UnderCapture(); }
                return null;
            case Win32.WM_CAPTURECHANGED:
                return null;
            case Win32.WM_CLOSE:
                return 0;   // only Quit ends the island; stray WM_CLOSEs (e.g. from window managers) are ignored
            case Ui.WM_WAKE:
            case Win32.WM_TIMER when w == Ui.ModalTimer:
                Ui.InModal();
                return 0;
        }
        if (SystemMessage != null && m != Win32.WM_NCHITTEST)
        {
            SystemMessage(m, w, l);
            if (m is App.App.WM_QUIT_ISLAND or Win32.WM_HOTKEY or Win32.WM_POWERBROADCAST or Win32.WM_DISPLAYCHANGE or Win32.WM_INPUT or Win32.WM_CLIPBOARDUPDATE or Win32.WM_DPICHANGED) return 0;
        }
        return null;
    }
    bool swallowUp;
    readonly MouseDrag drag = new();

    public bool MouseButtonDown => (Win32.GetAsyncKeyState(0x01) & 0x8000) != 0 || (Win32.GetAsyncKeyState(0x02) & 0x8000) != 0;
    (float x, float y) ScreenDip() { Win32.GetCursorPos(out POINT p); return (p.X / Scale, p.Y / Scale); }   // screen space: the region moves while dragging

    const uint WM_POINTERCAPTURECHANGED = 0x024C;
    bool Pointer(uint m, nint w)
    {
        uint id = (uint)(w & 0xFFFF);
        if (m == WM_POINTERCAPTURECHANGED) { if (id == pointerId && pointerId != 0 && !fingerDrag) { touch?.Cancel(); pointerId = 0; } return true; }
        if (!Win32.GetPointerInfo(id, out var pi) || pi.pointerType == Win32.PT_MOUSE) return false;
        finger = pi.ptPixelLocation;
        if (fingerDrag)
        {
            Win32.SetCursorPos(finger.X, finger.Y);
            if (m == Win32.WM_POINTERUP)
            {
                fingerDrag = false; Win32.LeftButton(false);
                if (whenHeld != null) { whenHeld = null; touch?.Cancel(); pointerId = 0; }   // lifted before it began
            }
            return true;
        }
        var p = pi.ptPixelLocation; Win32.ScreenToClient(Input, ref p);
        float x = p.X / Scale, y = p.Y / Scale;
        var isl = Island; if (isl == null) return true;
        if (touchFor != isl) { touch = new TouchInput(isl); touchFor = isl; }
        double now = Ui.Clock.Now;
        switch (m)
        {
            case Win32.WM_POINTERDOWN: pointerId = id; fingerFrom = finger; touch.Down(x, y, now); break;
            case Win32.WM_POINTERUPDATE: if (id == pointerId) touch.Move(x, y, now); break;
            case Win32.WM_POINTERUP: if (id == pointerId) { touch.Up(x, y, now); pointerId = 0; } break;
        }
        return true;
    }
}
