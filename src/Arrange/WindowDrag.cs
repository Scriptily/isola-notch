using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Isola.App;
using Isola.Native;
using Isola.Services;
using Isola.Shell;

namespace Isola.Arrange;

/// <summary>The windows that stand beside each other, as they last lay still.</summary>
public sealed record Standing(IReadOnlyDictionary<nint, RECT> At);

/// <summary>
/// Windows being dragged, followed and moved on a thread of its own: a busy moment in the island never holds a window up.
///
/// Windows itself says when a window's drag begins and ends (an event, out of context: nothing is loaded into any other
/// program). A mouse hook is there only while the button is down on a title bar, and only looks: nothing is ever kept
/// from another program or sent in its place. What a drag then does is <see cref="DragRun"/>.
/// </summary>
public sealed unsafe partial class WindowDrag : IDisposable, IMovable
{
    public readonly DragRun Run;
    readonly IClock clock;
    volatile DragSettings set;
    /// <summary>How to arrange, or null while that's off: then there's no thread and no hook.</summary>
    public DragSettings Set { get => set; set { if (Equals(set, value)) return; set = value; Sync(); } }

    /// <summary>The size each arranged window had before, for when it's taken away.</summary>
    public readonly ConcurrentDictionary<nint, RECT> Before = new();
    /// <summary>The groups of windows standing together, from the UI thread.</summary>
    public volatile IReadOnlyList<Standing> Groups = [];
    /// <summary>Whether a window may be moved from here at all. On the drag's thread.</summary>
    public Func<nint, bool> May = _ => true;

    /// <summary>All of these on the UI thread. A window's drag begins; the glass and the layouts may be needed.</summary>
    public Action<DragNow> Taken = _ => { };
    public Action<DragNow, bool> Dropped = (_, _) => { };
    public Action<nint> Over = _ => { };
    public Action<nint, RECT, Pull> Rested = (_, _, _) => { };
    public Action<nint, RECT> Arrived = (_, _) => { };
    /// <summary>One of a group was made bigger or smaller at an edge, and the others with it: where they all are now.</summary>
    public Action<IReadOnlyDictionary<nint, RECT>> Resized = _ => { };
    /// <summary>A window was moved or sized by its own means: whatever place it had is over.</summary>
    public Action<nint> MovedItself = _ => { };
    /// <summary>A window standing with others is being sized by hand: they and the glass follow. Any thread may read it.</summary>
    public volatile bool Sizes;
    public Action SizingBegan = () => { };

    static List<Pane> Panes() => new RealDisplays().Monitors().Select(m => new Pane(Win32.MonitorRect(m.Handle), ScaleOf(m.Handle))).ToList();

    public WindowDrag(IClock clock)
    {
        this.clock = clock;
        Run = new DragRun(this, new DragSettings(0, 0x11, false, false, 0))
        {
            Taken = n => Ui.Post(() => Taken(n)), Sized = NotADrag,
            Dropped = (n, on) => Ui.Post(() => Dropped(n, on)),
            Over = h => Ui.Post(() => Over(h)),
            Rested = (h, r, p) => Ui.Post(() => Rested(h, r, p)),
            Arrived = (h, r) => Ui.Post(() => Arrived(h, r)),
            Slid = s => Log.D("arrange", "slid: " + s),
        };
    }

    public DragNow Now => Run.Now;

    /// <summary>Sends windows to their places. The first is the one it's about.</summary>
    public void Send(IReadOnlyList<(nint h, RECT to)> places, RECT? within = null) => Do(() =>
    {
        foreach (var (h, to) in places)
        {
            // Windows gives a maximized or put-away window its size back by itself, and moves it there in one go
            if (Win32.IsIconic(OpenWindows.Shown(h)) || Win32.IsZoomed(OpenWindows.Shown(h))) settling.Add((h, to, 0, 0));
            else Run.Glide(h, to, clock.Now, within);
        }
    });
    public void Leave(nint h) => Do(() => { Run.Stop(h); settling.RemoveAll(s => s.h == h); });
    /// <summary>A window came forward, went away or was maximized: whether there's a maximized one to be pulled out of it is looked at again.</summary>
    /// <param name="quiet">a game is in front: nothing of the mouse is listened to</param>
    public void Look(bool quiet) => Do(() => Listen(!quiet && NativeSnap.Here.Ours && AnyMaximized()));
    /// <summary>Esc while a window is held.</summary>
    public void GiveUp() => Do(() => Run.GiveUp(clock.Now));

    // ---- its thread --------------------------------------------------------------------------------------------

    static WindowDrag current;
    readonly object gate = new(); readonly ConcurrentQueue<Action> todo = new();
    Thread thread; volatile uint threadId; volatile bool leaving;
    nint begins, mouse;

    void Do(Action a) { lock (gate) { if (thread == null) return; todo.Enqueue(a); PostThreadMessageW(threadId, Win32.WM_APP + 1, 0, 0); } }

    void Sync()
    {
        lock (gate)
        {
            if (set != null && thread == null)
            {
                current = this; leaving = false;
                using var ready = new ManualResetEventSlim();
                thread = new Thread(() => Loop(ready)) { IsBackground = true, Name = "window drag", Priority = ThreadPriority.AboveNormal };
                thread.Start(); ready.Wait(500);
            }
            else if (thread != null)
            {
                if (set == null) leaving = true;
                PostThreadMessageW(threadId, Win32.WM_APP + 1, 0, 0);
            }
        }
    }

    void Loop(ManualResetEventSlim ready)
    {
        threadId = Win32.GetCurrentThreadId();
        Win32.PeekMessageW(out _, 0, 0, 0, 0);   // makes its message queue
        begins = Win32.SetWinEventHook(EVENT_SYSTEM_CAPTURESTART, Win32.EVENT_SYSTEM_MOVESIZEEND, 0, &Event, 0, 0, Win32.WINEVENT_OUTOFCONTEXT);   // (Isola's own Settings window is arranged like any other)
        if (begins == 0) Log.W("arrange", "Windows doesn't say when windows are dragged");
        try { ready.Set(); } catch { }
        while (true)
        {
            bool still = Run.Dragging, busy = Run.Busy || sizing != null || settled != null || settling.Count > 0;
            // held: at once when the mouse says so. On its way by itself: with the screen
            if (!busy) Win32.MsgWaitForMultipleObjectsEx(0, null, finger.Wait(clock.Now) is var w && double.IsPositiveInfinity(w) ? Win32.INFINITE : (uint)(w * 1000) + 1, Win32.QS_ALLINPUT, Win32.MWMO_INPUTAVAILABLE);
            else if (still || sizing != null) Win32.MsgWaitForMultipleObjectsEx(0, null, 4, Win32.QS_ALLINPUT, Win32.MWMO_INPUTAVAILABLE);
            else { long t0 = Stopwatch.GetTimestamp(); if (Win32.DwmFlush() != 0 || Stopwatch.GetElapsedTime(t0).TotalMilliseconds < 0.5) Thread.Sleep(4); }
            while (Win32.PeekMessageW(out var m, 0, 0, 0, Win32.PM_REMOVE)) { if (m.message == Win32.WM_INPUT) { try { Raw(m.lParam); } catch (Exception ex) { Log.E("arrange", "reading the mouse failed", ex); press.Drop(); } } Win32.DispatchMessageW(m); }
            if (leaving) break;
            try
            {
                if (set is { } s) Run.Set = s;
                while (todo.TryDequeue(out var a)) a();
                Turn();
                if (!Run.Dragging && finger.Due(clock.Now, Touchable)) NativeSnap.Here.Finger(true);
            }
            catch (Exception ex) { Log.E("arrange", "a drag failed", ex); EndLooking(); sizing = null; settled = null; Sizes = false; settling.Clear(); Run.Begin(new DragStart(0, default, default, null, 1, new Dictionary<nint, RECT>(), None, None, [])); Run.Release(default, clock.Now); }
        }
        EndLooking(); sizing = null; settled = null; Sizes = false; settling.Clear();
        Listen(false);
        if (begins != 0) Win32.UnhookWinEvent(begins);
        begins = 0;
        lock (gate) { thread = null; todo.Clear(); if (set != null) { leaving = false; Ui.Post(Sync); } }
    }
    static readonly Magnet None = new([], [], 0);

    void Turn()
    {
        double t = clock.Now;
        if (up is { } let) { up = null; bool none = Run.Dragging && Run.Now == null; Run.Release(let, t); if (none && !Run.Busy) Log.D("arrange", "let go at once"); }
        // or the hook missed it (Windows drops one that once answered late)
        else if (Run.Dragging && !ButtonDown()) { Win32.GetCursorPos(out var p); Run.Release(p, t); }
        // the pointer put somewhere (a remote desktop, a tablet) passes no hook, and Windows drops one for good that once answered late
        else if (Run.Dragging && t - heard > 0.03) { Win32.GetCursorPos(out var p); if (p.X != seen.X || p.Y != seen.Y) { seen = p; Run.Move(p, t); } }
        if (over > t && Run.Dragging && t > lifted + 0.05) { lifted = t; if (Run.Now is { } now && Covered(now.Start.Hwnd)) Raise(now.Start.Hwnd); }
        Run.Step(t);
        if (!Run.Dragging && mouse != 0) EndLooking();
        if (sizing != null) Size();
        if (settled is { } s)
        {
            var now = new Dictionary<nint, RECT>();
            foreach (var k in s.Who) if (Frame(k) is { } f) now[k] = f;
            // (the glass goes on following them until then, and nobody asks whether they're still where they were)
            if (sizing != null || Run.Dragging || s.Still(now, t)) { settled = null; Ui.Post(() => { Resized(now); if (sizing?.Moved != true) Sizes = false; }); }
        }
        for (int i = settling.Count - 1; i >= 0; i--)
        {
            var (h, to, n, at) = settling[i];
            if (t < at) continue;
            if (n < 8 && OpenWindows.Settle(h, to)) { settling[i] = (h, to, n + 1, t + 0.06); continue; }
            settling.RemoveAt(i);
            if (Frame(h) is { } f) Ui.Post(() => Arrived(h, f));
        }
    }
    readonly List<(nint h, RECT to, int tries, double at)> settling = new();

    const int SM_SWAPBUTTON = 23;
    static bool ButtonDown() => Win32.GetAsyncKeyState(Win32.GetSystemMetrics(SM_SWAPBUTTON) != 0 ? 2 : 1) < 0;

    const uint EVENT_SYSTEM_CAPTURESTART = 8, EVENT_SYSTEM_CAPTUREEND = 9, EVENT_SYSTEM_MOVESIZESTART = 0xA;
    [UnmanagedCallersOnly]
    static void Event(nint hook, uint ev, nint hwnd, int obj, int child, uint thread, uint time)
    {
        if (current is not { } me || hwnd == 0 || obj != Win32.OBJID_WINDOW) return;
        try
        {
            if (ev == EVENT_SYSTEM_CAPTURESTART) me.Captured(hwnd, time);
            else if (ev == EVENT_SYSTEM_CAPTUREEND) me.grip.Let(ButtonDown());
            else if (ev == EVENT_SYSTEM_MOVESIZESTART) me.Began(hwnd, time);
            else me.Ended(hwnd);
        }
        catch (Exception ex) { Log.E("arrange", "following a window failed", ex); }
    }

    readonly Grip grip = new();

    /// <summary>A window took the mouse, as a browser does when one of its tabs is pressed. Only what's in the strip at a
    /// window's top is asked about, and only when it's the window's own: Explorer's title bar is a window inside it, says
    /// what a tab says until it moves, and its tabs never move the window.</summary>
    void Captured(nint h, uint time)
    {
        if (set == null || Run.Dragging || !ButtonDown()) return;
        const long Caption = 0x00C00000;   // (a game over the whole screen has none, and isn't asked anything)
        if (Win32.GetAncestor(h, 2 /*GA_ROOT*/) != h || (Win32.GetWindowLongPtr(h, Win32.GWL_STYLE) & Caption) != Caption || Frame(h) is not { } f) return;
        Win32.GetCursorPos(out var p); if (Then(p, time) is { } then) p = then;
        if (p.Y >= f.Top && p.Y < f.Top + 64 * ScaleOf(Win32.MonitorFromPoint(p, Win32.MONITOR_DEFAULTTONEAREST))) grip.Taken(Hit(h, p, 300));   // (a busy browser gets the time: nothing's moving yet, and later it says something else)
    }

    // ---- a drag begins -----------------------------------------------------------------------------------------

    void Began(nint h, uint time)
    {
        if (set is not { } s) return;
        press.Drop();   // Windows does it after all
        if (Run.Dragging) { Log.D("arrange", $"{Win32.ClassName(h)} moves while another is held"); return; }
        sizing = null;
        Win32.GetCursorPos(out var p);
        // the word of it comes a moment late, and a quick hand is somewhere else by then: over the window's edge, or off it
        var here = p; if (Then(p, time) is { } then) p = then;
        // with the keyboard, a finger or a pen, it's left as it is
        if (!ButtonDown()) { Log.D("arrange", $"{Win32.ClassName(h)} is moved without the mouse: left alone"); return; }
        bool large = Win32.IsZoomed(h);
        if (!Win32.IsWindow(h) || Frame(h) is not { } f) return;
        // (maximized it has no edges to pull at: it's moved. A finger that's past its thin title bar by now says otherwise)
        int hit = large ? 2 : grip.Tab ? 1 : Holds(Hit(h, p), () => Hit(h, here));
        if (hit == 0) { hit = Edge(f, p, (int)(12 * ScaleOf(Win32.MonitorFromPoint(p, Win32.MONITOR_DEFAULTTONEAREST)))); Log.D("arrange", $"{Win32.ClassName(h)} doesn't say what it's held by at {p.X - f.Left},{p.Y - f.Top} (now {here.X - f.Left},{here.Y - f.Top}) of {f.Width}x{f.Height}: {hit}"); }
        if (hit is >= 10 and <= 17) { BeginSize(h, f, hit, p); return; }
        if (Slick.On) { Log.D("arrange", "left to the Slick Window Arrangement mod"); Ui.Post(() => MovedItself(h)); return; }
        if (!May(h)) { Log.D("arrange", $"{Win32.ClassName(h)} is a game's or an administrator's: left alone"); Ui.Post(() => MovedItself(h)); return; }
        // Held by something else than its title bar: a browser's tab, which may be the window's only one, or on its way to
        // another window. Only its program can put it in there, so it goes on moving the window, and everything but the
        // sticking works all the same: the layouts, the sides, the throw.
        // Only what was seen at the press is sure: a quick hand is off the title bar before anybody hears of the drag.
        if (grip.Tab) Log.D("arrange", $"{Win32.ClassName(h)} is held by a tab: its program moves it");
        BeginDrag(h, f, p, s, large: large, theirs: hit != 2, unsure: hit != 2 && !grip.Tab);
    }

    void BeginDrag(nint h, RECT f, POINT p, DragSettings s, (double x, int y)? grab = null, bool large = false, bool theirs = false, bool unsure = false)
    {
        long t0 = Stopwatch.GetTimestamp(); up = null; heard = 0; seen = p;
        nint monitor = Win32.MonitorFromPoint(p, Win32.MONITOR_DEFAULTTONEAREST);
        float scale = ScaleOf(monitor);
        int gap = (int)MathF.Round(s.Gap * scale);
        var works = Works();
        var others = Others(h);
        var with = new Dictionary<nint, RECT>();
        foreach (var o in Along(Groups, h, May)) if (Frame(o) is { } r) with[o] = r;
        var panes = Panes(); RECT? before = Before.TryGetValue(h, out var b) ? Fits(b, f) : null;
        Run.Begin(new DragStart(h, p, f, before, scale, with,
            new Magnet(others, works, gap), with.Count == 0 ? null : new Magnet(others.Where(o => !with.ContainsKey(o.h)), works, gap), works, grab, large, panes, theirs, unsure), came);
        if (mouse == 0) mouse = SetWindowsHookExW(14 /*WH_MOUSE_LL*/, &Mouse, Win32.GetModuleHandleW(null), 0);
        Log.D("arrange", $"{Win32.ClassName(h)} dragged: {others.Count} others, {with.Count} with it, looked at in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0.0} ms" + (mouse == 0 ? "; no mouse hook" : ""));
    }

    /// <summary>The size it had, for the scale of the screen it's on now: it may have been given its place from another one.</summary>
    static RECT Fits(RECT had, RECT now)
    {
        nint a = Win32.MonitorFromRect(in had, Win32.MONITOR_DEFAULTTONEAREST), b = Win32.MonitorFromRect(in now, Win32.MONITOR_DEFAULTTONEAREST);
        return a == b ? had : Arranged.Scaled(Magnet.Moved(had, now.Left - had.Left, now.Top - had.Top), ScaleOf(a), ScaleOf(b));
    }

    // ---- out of being maximized --------------------------------------------------------------------------------

    readonly BigPress press = new(); nint ear;   // the window the mouse's own reports come to, while they do

    static bool AnyMaximized()
    {
        int guard = 0;
        for (nint h = Win32.GetTopWindow(0); h != 0 && guard++ < 3000; h = Win32.GetWindow(h, 2 /*GW_HWNDNEXT*/)) if (Win32.IsZoomed(h) && Counts(h)) return true;
        return false;
    }

    /// <summary>
    /// Raw input, not a hook: it's a copy of what the mouse says, and can't hold it up. Only while there's a maximized
    /// window in sight and no game in front.
    /// </summary>
    void Listen(bool on)
    {
        if (on == (ear != 0)) return;
        if (on && (ear = Win32.CreateWindowExW(0, "Static", "Isola.Ear", 0, 0, 0, 0, 0, Win32.HWND_MESSAGE, 0, 0, 0)) == 0) return;
        var dev = new RAWINPUTDEVICE { usUsagePage = 1, usUsage = 2 /*mouse*/, dwFlags = on ? Win32.RIDEV_INPUTSINK : Win32.RIDEV_REMOVE, hwndTarget = on ? ear : 0 };
        bool ok = Win32.RegisterRawInputDevices(&dev, 1, (uint)sizeof(RAWINPUTDEVICE));
        if (on ? ok : finger.On) { if (on) finger.Begin(clock.Now); else if (finger.End()) NativeSnap.Here.Finger(false); }
        if (!ok) Log.W("arrange", "Windows doesn't tell of the mouse: a maximized window can't be dragged out of it");
        if (on && ok) return;
        Win32.DestroyWindow(ear); ear = 0; press.Drop();
    }

    readonly FingerReady finger = new();
    /// <summary>A touchscreen, or a pen's, that's there now.</summary>
    static bool Touchable() => Win32.GetSystemMetrics(94 /*SM_DIGITIZER*/) is var d && (d & 0x80) != 0 && (d & 0xF) != 0 || Win32.GetSystemMetrics(95 /*SM_MAXIMUMTOUCHES*/) > 0;

    /// <summary>Windows 11 signs these with its MI_WP_SIGNATURE; Windows 10 sets a flag no mouse has (0x10) and says which finger it is.</summary>
    internal static bool OfTouch(ushort flags, uint extra) => (extra & 0xFFFFFF00) == 0xFF515700 || (flags & 0x10) != 0 && extra != 0;

    void Raw(nint l)
    {
        uint size = 0, head = (uint)sizeof(RAWINPUTHEADER);
        Win32.GetRawInputData(l, Win32.RID_INPUT, null, ref size, head);
        if (size < head + sizeof(RAWMOUSE) || size > 256) return;
        byte* buf = stackalloc byte[(int)size];
        if (Win32.GetRawInputData(l, Win32.RID_INPUT, buf, ref size, head) != size || ((RAWINPUTHEADER*)buf)->dwType != Win32.RIM_TYPEMOUSE) return;
        Came(BigPress.Main(((RAWMOUSE*)(buf + head))->Buttons, Win32.GetSystemMetrics(SM_SWAPBUTTON) != 0));
        if (OfTouch(((RAWMOUSE*)(buf + head))->Flags, ((RAWMOUSE*)(buf + head))->Extra)) return;   // a finger or a pen, which Windows passes on as a mouse too
        if (finger.Mouse(clock.Now)) NativeSnap.Here.Finger(false);
        // this says which button it was itself: Windows' own word of what's down comes after it as often as before
        switch (BigPress.Main(((RAWMOUSE*)(buf + head))->Buttons, Win32.GetSystemMetrics(SM_SWAPBUTTON) != 0))
        {
            case true: press.Drop(); Pressed(); break;
            case false: press.Drop(); break;
            default: if (press.Held) Pulled(); break;
        }
    }

    /// <summary>The hand since the button went down, or null while it's up. Nothing more than a look at the pointer, at most 250 times a second.</summary>
    Throw came; readonly Throw trail = new(); double came1;
    void Came(bool? button)
    {
        if (button == false || button == null && came == null) { came = null; return; }
        double t = clock.Now;
        if (button == true) { came = trail; trail.Clear(); } else if (Run.Dragging || t - came1 < 0.004) return;
        Win32.GetCursorPos(out var p); trail.Add(came1 = t, p.X, p.Y);
    }

    void Pressed()
    {
        if (set == null || Run.Dragging || sizing != null) return;
        Win32.GetCursorPos(out var p);
        nint at = Win32.WindowFromPoint(p), h = at == 0 ? 0 : Win32.GetAncestor(at, 2 /*GA_ROOT*/);
        if (h == 0 || !Win32.IsZoomed(h) || !Counts(h) || Hit(h, p) != 2 /*HTCAPTION*/) return;
        if (Slick.On || new NativeSnap().Windows || !May(h) || Frame(h) is not { } f) return;
        press.Down(h, p, f, Math.Max(4, Win32.GetSystemMetrics(68 /*SM_CXDRAG*/)) * 2);
    }

    void Pulled()
    {
        Win32.GetCursorPos(out var p);
        if (press.Moved(p) is not { } m || set is not { } s) return;
        if (!Win32.IsZoomed(m.h) || OpenWindows.Own(m.h) is not { } own) return;   // (its program did something with it itself)
        var work = Win32.MonitorRect(Win32.MonitorFromPoint(p, Win32.MONITOR_DEFAULTTONEAREST), work: true);
        var grab = BigPress.Grab(m.at, m.frame);
        BeginDrag(m.h, m.frame, m.at, s, grab);   // before it changes: that it was maximized is part of it
        if (OpenWindows.Unmaximize(m.h, BigPress.Under(p, grab, Math.Min(own.Width, work.Width), Math.Min(own.Height, work.Height)))) return;
        Log.W("arrange", $"{Win32.ClassName(m.h)} can't be taken out of being maximized"); Run.Release(p, clock.Now);
    }

    [StructLayout(LayoutKind.Sequential)] struct MOUSEMOVEPOINT { public int x, y; public uint time; public nuint extra; }
    /// <summary>Where the pointer was at that moment: Windows remembers its last 64 places.</summary>
    static POINT? Then(POINT now, uint time)
    {
        var at = new MOUSEMOVEPOINT { x = now.X & 0xFFFF, y = now.Y & 0xFFFF }; var l = stackalloc MOUSEMOVEPOINT[64];
        int n = GetMouseMovePointsEx((uint)sizeof(MOUSEMOVEPOINT), &at, l, 64, 1 /*GMMP_USE_DISPLAY_POINTS*/);
        // the newest first; places left of and over the main screen come without their sign
        for (int i = 0; i < n; i++) if ((int)(time - l[i].time) >= 0) return (int)(time - l[i].time) > 1000 ? null : new POINT((short)l[i].x, (short)l[i].y);
        return null;
    }

    /// <summary>What was taken for a drag changes the window's size.</summary>
    void NotADrag(DragStart s)
    {
        if (Frame(s.Hwnd) is not { } f) return;
        var a = s.Frame; bool l = a.Left != f.Left, t = a.Top != f.Top, r = a.Right != f.Right, b = a.Bottom != f.Bottom;
        BeginSize(s.Hwnd, a, t ? l ? 13 : r ? 14 : 12 : b ? l ? 16 : r ? 17 : 15 : l ? 10 : 11, s.Cursor);
    }

    void Ended(nint h)
    {
        // its program gave up a drag it does itself (Esc): the button is still down. (One that was taken over ends here too, right after)
        if (Run.Theirs == h && h != 0 && up == null && ButtonDown()) { Log.D("arrange", "its program ended the drag"); Run.GiveUp(clock.Now); return; }
        if (sizing?.Who != h) return;
        Size();
        var z = sizing; sizing = null;
        if (z == null || !z.Moved) Sizes = false;
        if (z == null) return;
        if (z.Alone) { Ui.Post(() => MovedItself(h)); return; }
        if (!z.Moved) return;
        settled = new Coming(z.At.Keys.ToList(), clock.Now);   // the others may still be on their way there
    }
    Coming settled;

    static List<RECT> Works() => new RealDisplays().Monitors().Select(m => Win32.MonitorRect(m.Handle, work: true)).ToList();

    /// <summary>
    /// Another window came forward while one is held (Alt+Tab with the button down): what there is to stick to is
    /// something else now, and the held one stays over all of it, or it would be gone from under the pointer.
    /// </summary>
    public void CameForward() => Do(() =>
    {
        if (!Run.Dragging || Run.Now is not { } n) return;
        nint h = n.Start.Hwnd; int gap = (int)MathF.Round(set.Gap * n.Start.Scale);
        var works = Works(); var others = Others(h);
        Run.Renew(new Magnet(others, works, gap), new Magnet(others.Where(o => !n.Start.With.ContainsKey(o.h)), works, gap), works);
        over = clock.Now + 0.6; Raise(h);
    });

    /// <summary>
    /// Over every other window, without taking the keyboard from the one in front. Windows lets nobody but the program in
    /// front do that in one step; to be on top of all for an instant and then not is allowed, and ends in the same place.
    /// </summary>
    internal static void Raise(nint h)
    {
        const uint only = Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | 0x4000 /*SWP_ASYNCWINDOWPOS*/ | 0x200 /*SWP_NOOWNERZORDER*/;
        if ((Win32.GetWindowLongPtr(h, Win32.GWL_EXSTYLE) & Win32.WS_EX_TOPMOST) != 0) return;
        Win32.SetWindowPos(h, -1 /*HWND_TOPMOST*/, 0, 0, 0, 0, only);
        Win32.SetWindowPos(h, -2 /*HWND_NOTOPMOST*/, 0, 0, 0, 0, only);
    }

    /// <summary>Whether another program's ordinary window lies over it.</summary>
    static bool Covered(nint h)
    {
        int guard = 0;
        for (nint o = Win32.GetTopWindow(0); o != 0 && o != h && guard++ < 3000; o = Win32.GetWindow(o, 2 /*GW_HWNDNEXT*/))
            if ((Win32.GetWindowLongPtr(o, Win32.GWL_EXSTYLE) & Win32.WS_EX_TOPMOST) == 0 && Counts(o)) return true;
        return false;
    }
    double lifted;
    double over;   // until when the held window is kept over what came forward: Windows may only be done bringing that up a moment later

    void EndLooking() { if (mouse != 0) UnhookWindowsHookEx(mouse); mouse = 0; }

    [StructLayout(LayoutKind.Sequential)] struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public nint extra; }

    [UnmanagedCallersOnly]
    static nint Mouse(int code, nint w, nint l)
    {
        if (code >= 0 && current is { } me)
        {
            try
            {
                var p = ((MSLLHOOKSTRUCT*)l)->pt;
                if (w == Win32.WM_MOUSEMOVE) { me.heard = me.clock.Now; me.seen = p; me.Run.Move(p, me.heard); }
                else if (w == Win32.WM_LBUTTONUP && Win32.GetSystemMetrics(SM_SWAPBUTTON) == 0) me.up = p;   // (with the buttons swapped, Turn sees it)
            }
            catch { }
        }
        return CallNextHookEx(0, code, w, l);
    }
    /// <summary>Where the button came up, until the loop gets to it: letting go decides a lot, and a hook has to answer at once.</summary>
    POINT? up;
    double heard; POINT seen;   // the last the hook told, and where the pointer was

    /// <summary>
    /// What a window is held by, from what's under the pointer as the drag began and, asked only when that says little,
    /// under it now. A window coming out of maximized moves at that very moment, and Windows 10's title bars are thin: it
    /// may say the menu, right under one. No drag starts there, so that's the title bar too.
    /// </summary>
    internal static int Holds(int then, Func<int> now)
    {
        if (then is 2 or >= 10 and <= 17) return then;
        return then == 5 /*HTMENU*/ || now() is 2 or 5 ? 2 : then;
    }

    /// <summary>
    /// The edge or corner at that place, for a window that didn't say (under a finger some don't answer): the strip
    /// around it that Windows takes hold of. 0 is none.
    /// </summary>
    internal static int Edge(RECT f, POINT p, int reach)
    {
        if (p.X < f.Left - reach || p.X > f.Right + reach || p.Y < f.Top - reach || p.Y > f.Bottom + reach) return 0;
        const int In = 3;
        int x = p.X < f.Left + In ? 1 : p.X >= f.Right - In ? 2 : 0, y = p.Y < f.Top + In ? 1 : p.Y >= f.Bottom - In ? 2 : 0;
        return (x, y) switch { (1, 0) => 10, (2, 0) => 11, (0, 1) => 12, (1, 1) => 13, (2, 1) => 14, (0, 2) => 15, (1, 2) => 16, (2, 2) => 17, _ => 0 };
    }

    static int Hit(nint h, POINT p, uint wait = 40)
    {
        nint l = (nint)((p.Y << 16) | (p.X & 0xFFFF));
        int Ask(nint w) => Win32.SendMessageTimeoutW(w, 0x84 /*WM_NCHITTEST*/, 0, l, 2 /*SMTO_ABORTIFHUNG*/, wait, out nint r) == 0 ? 0 : (int)r;
        int hit = Ask(h);
        if (hit is 2 or >= 10 and <= 17) return hit;
        // Explorer and Store apps have their title bar in a window of its own, over the rest
        nint at = Win32.WindowFromPoint(p);
        return at != 0 && at != h && Win32.GetAncestor(at, 2 /*GA_ROOT*/) == h ? Ask(at) : hit;
    }

    static float ScaleOf(nint monitor) => (Win32.GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 && dpi > 0 ? dpi : 96) / 96f;

    /// <summary>The other windows there are to stick to, the topmost first.</summary>
    internal static List<(nint h, RECT r)> Others(nint but)
    {
        var l = new List<(nint, RECT)>(); int guard = 0;
        for (nint h = Win32.GetTopWindow(0); h != 0 && guard++ < 3000; h = Win32.GetWindow(h, 2 /*GW_HWNDNEXT*/))
            if (h != but && Counts(h) && FrameOf(h) is { } r && r.Width > 40 && r.Height > 40) l.Add((h, r));
        return l;
    }

    static readonly string[] shell = { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow" };
    /// <summary>A window somebody has open, and can see.</summary>
    internal static bool Counts(nint h) => !Win32.IsIconic(h) && Lists(h);
    internal static bool Lists(nint h)
    {
        if (!Win32.IsWindowVisible(h)) return false;
        long ex = Win32.GetWindowLongPtr(h, Win32.GWL_EXSTYLE);
        if ((ex & (Win32.WS_EX_TRANSPARENT | Win32.WS_EX_NOACTIVATE)) != 0 || (ex & Win32.WS_EX_TOOLWINDOW) != 0 && (ex & Win32.WS_EX_APPWINDOW) == 0) return false;
        if (Win32.IsCloaked(h)) return false;
        string c = Win32.ClassName(h);
        return !shell.Contains(c) && c is not ("Isola.Input" or "Isola.Switcher");
    }

    // ---- one of a group made bigger or smaller -----------------------------------------------------------------

    /// <summary>
    /// The windows that move and change size along with this one. A game that something was put beside stays as it is: it
    /// would set up its picture anew for every step of the pull, and stand still meanwhile.
    /// </summary>
    internal static List<nint> Along(IReadOnlyList<Standing> groups, nint h, Func<nint, bool> may) =>
        groups.Where(g => g.At.ContainsKey(h)).SelectMany(g => g.At.Keys).Where(o => o != h && may(o)).Distinct().ToList();

    sealed class Sizing { public nint Who; public RECT First, Last; public Dictionary<nint, RECT> At; public int Gap, Least; public POINT Press; public bool Moved, Alone; public List<Side> Sides; public Dictionary<nint, RECT> Now; }
    Sizing sizing;

    void BeginSize(nint h, RECT f, int hit, POINT press)
    {
        var at = new Dictionary<nint, RECT> { [h] = f };
        foreach (var o in Along(Groups, h, May)) if (Frame(o) is { } r) at[o] = r;
        float scale = ScaleOf(Win32.MonitorFromWindow(h, Win32.MONITOR_DEFAULTTONEAREST));
        var sides = new List<Side>();
        if (hit is 10 or 13 or 16) sides.Add(Side.Left); if (hit is 11 or 14 or 17) sides.Add(Side.Right);
        if (hit is 12 or 13 or 14) sides.Add(Side.Top); if (hit is 15 or 16 or 17) sides.Add(Side.Bottom);
        sizing = new Sizing { Who = h, Press = press, First = f, Last = f, At = at, Now = new(at), Gap = (int)MathF.Round(set.Gap * scale), Least = (int)(220 * scale), Alone = at.Count == 1, Sides = sides };
    }

    /// <summary>The others go where the edge leaves them. Its own program moves the one that's pulled at.</summary>
    void Size()
    {
        var z = sizing;
        if (Frame(z.Who) is not { } f) { sizing = null; Sizes = false; return; }
        if (f.Equals(z.Last)) return;
        // moved, not sized: it was a drag after all
        if (!z.Moved && f.Width == z.First.Width && f.Height == z.First.Height) { sizing = null; if (set is { } s0 && ButtonDown() && May(z.Who)) BeginDrag(z.Who, z.First, z.Press, s0); return; }
        if (z.Alone) return;
        z.Last = f; if (!z.Moved) { z.Moved = Sizes = true; Ui.Post(() => SizingBegan()); }
        var at = new Dictionary<nint, RECT>(z.At);
        foreach (var s in z.Sides)
        {
            int to = s switch { Side.Left => f.Left, Side.Top => f.Top, Side.Right => f.Right, _ => f.Bottom };
            foreach (var (h, r) in Seams.Pull(at, z.Who, s, to, z.Gap, z.Least)) at[h] = r;
        }
        foreach (var (h, r) in at) if (h != z.Who && !r.Equals(z.Now[h])) { Put(h, r, true); z.Now[h] = r; }
    }

    // ---- the windows themselves --------------------------------------------------------------------------------

    /// <summary>
    /// What's seen of a window and what Windows moves differ by a border nobody sees. The two are asked for one after the
    /// other, and a window in motion is somewhere else by then: the border is taken only when it stood still between.
    /// </summary>
    readonly Dictionary<nint, (int w, int h, int l, int t, int r, int b)> borders = new();

    static RECT? FrameOf(nint h)
    {
        RECT f;
        return Win32.DwmGetWindowAttribute(h, Win32.DWMWA_EXTENDED_FRAME_BOUNDS, &f, (uint)sizeof(RECT)) == 0 ? f : Win32.GetWindowRect(h, out f) ? f : null;
    }

    bool Edges(nint h, RECT whole, out (int w, int h, int l, int t, int r, int b) e) { lock (borders) return Find(h, whole, out e); }   // both threads ask
    bool Find(nint h, RECT whole, out (int w, int h, int l, int t, int r, int b) e)
    {
        if (borders.TryGetValue(h, out e) && e.w == whole.Width && e.h == whole.Height) return true;
        for (int i = 0; i < 4; i++)
        {
            if (FrameOf(h) is not { } f || !Win32.GetWindowRect(h, out var again)) return false;
            again = OldScale.Even(h, again);
            if (again.Equals(whole))
            {
                if (borders.Count > 200) borders.Clear();
                borders[h] = e = (whole.Width, whole.Height, f.Left - whole.Left, f.Top - whole.Top, whole.Right - f.Right, whole.Bottom - f.Bottom);
                return true;
            }
            whole = again;
        }
        return false;
    }

    public RECT? Frame(nint h)
    {
        h = OpenWindows.Shown(h);
        if (!Win32.IsWindowVisible(h) || Win32.IsIconic(h) || !Win32.GetWindowRect(h, out var w)) return null;
        w = OldScale.Even(h, w);
        return Edges(h, w, out var e) && e.w == w.Width && e.h == w.Height ? new RECT(w.Left + e.l, w.Top + e.t, w.Right - e.r, w.Bottom - e.b) : FrameOf(h);
    }

    public void Put(nint h, RECT f, bool sized)
    {
        h = OpenWindows.Shown(h);
        if (!Win32.GetWindowRect(h, out var w) || !Edges(h, w = OldScale.Even(h, w), out var e)) return;
        uint flags = Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | 0x4000 /*SWP_ASYNCWINDOWPOS*/ | 0x200 /*SWP_NOOWNERZORDER*/;
        if (sized && (Win32.GetWindowLongPtr(h, Win32.GWL_STYLE) & 0x40000 /*WS_THICKFRAME*/) == 0) sized = false;
        if (!sized) flags |= Win32.SWP_NOSIZE;
        if (OldScale.Put(h, f, w, (e.l, e.t, e.r, e.b), flags)) return;
        Win32.SetWindowPos(h, 0, f.Left - e.l, f.Top - e.t, f.Width + e.l + e.r, f.Height + e.t + e.b, flags);
    }

    /// <summary>
    /// The place told with it is on the screen, not in the window as for any other such message: Windows' drag takes it
    /// for that, and one over a window's contents (a title bar is) would be past the screen's upper edge, where letting
    /// go maximizes. Kept off the edges too, they're Isola's.
    /// </summary>
    internal static POINT Off(POINT p, RECT screen) => new(Math.Clamp(p.X, screen.Left + 8, screen.Right - 9), Math.Clamp(p.Y, screen.Top + 8, screen.Bottom - 9));

    /// <summary>The program that moves it is told the button came up, and its drag is over; the button is still down.</summary>
    public void Take(nint h)
    {
        var g = new GUITHREADINFO { cbSize = (uint)sizeof(GUITHREADINFO) };
        uint thread = Win32.GetWindowThreadProcessId(h, out _);
        nint to = GetGUIThreadInfo(thread, ref g) && g.hwndMoveSize != 0 ? g.hwndMoveSize : h;
        Win32.GetCursorPos(out var p); p = Off(p, Win32.MonitorRect(Win32.MonitorFromPoint(p, Win32.MONITOR_DEFAULTTONEAREST)));
        Win32.PostMessageW(to, Win32.WM_LBUTTONUP, 0, (nint)((p.Y << 16) | (p.X & 0xFFFF)));
    }

    public bool? Titled(nint h, POINT p)
    {
        int hit = Hit(h, p);
        Log.D("arrange", $"{Win32.ClassName(h)} is held at {hit switch { 2 or 5 => "its title bar", 0 => "a place it doesn't tell", _ => $"something else ({hit}): its program moves it" }}");
        return hit switch { 2 or 5 /*HTMENU*/ => true, 0 => null, _ => false };
    }
    public bool Maximized(nint h) => Win32.IsZoomed(h);
    public bool Held(int vk) => vk != 0 && Win32.GetAsyncKeyState(vk) < 0;

    public void Dispose() { Set = null; }

    [StructLayout(LayoutKind.Sequential)]
    struct GUITHREADINFO { public uint cbSize, flags; public nint hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret; public RECT rcCaret; }
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO i);
    [LibraryImport("user32.dll", SetLastError = true)] private static partial nint SetWindowsHookExW(int id, delegate* unmanaged<int, nint, nint, nint> proc, nint mod, uint thread);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool UnhookWindowsHookEx(nint h);
    [LibraryImport("user32.dll")] private static partial int GetMouseMovePointsEx(uint size, MOUSEMOVEPOINT* at, MOUSEMOVEPOINT* into, int count, uint how);
    [LibraryImport("user32.dll")] private static partial nint CallNextHookEx(nint h, int code, nint w, nint l);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostThreadMessageW(uint thread, uint msg, nint w, nint l);
}
