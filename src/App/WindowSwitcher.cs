using System.Diagnostics;
using System.Runtime.InteropServices;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Vortice.Mathematics;
using Box = Isola.Render.Box;

namespace Isola.App;

/// <summary>
/// Isola's Alt+Tab: every open window as a live picture, on the screen the pointer is on, and the desktops. What it shows
/// and what its keys do is <see cref="SwitchView"/>; which presses are its own is <see cref="SwitchKeys"/>; this is when it
/// shows, its windows, and going to the one chosen.
///
/// A small window nobody sees takes the keyboard as Alt+Tab is pressed (as Windows' own switcher does): typing reaches the
/// switcher, and Windows lets whoever has the keyboard bring another window forward. Two layers show it, for Windows draws
/// the live pictures over everything in the window they're in: the cards in the lower one, the titles in the upper.
///
/// Everything that goes wrong ends the same way: it closes, and you're in the window you were in.
/// </summary>
public sealed unsafe partial class WindowSwitcher : ITouchTarget, IMoving, IDisposable
{
    readonly PanelKeys keys; SwitchKeys Alt => keys.Switch;
    readonly Func<Config> cfg;
    readonly IClock clock;
    public readonly OpenWindows Windows = new();
    public readonly SwitchView View;
    readonly WindowIcons icons = new();
    /// <summary>A game has the screen to itself now.</summary>
    public Func<bool> ScreenTaken = () => false;
    /// <summary>One of its windows came or went (the fullscreen check leaves Isola's own out).</summary>
    public Action<nint, bool> Window = (_, _) => { };
    public Func<IReadOnlyList<Shell.Monitor>> Monitors = () => [];

    // ---- which presses are its own (the hook's side is SwitchKeys) ---------------------------------------------

    sealed record Verdict(nint Front, bool Theirs, string Why);
    volatile Verdict judged = new(0, false, null);
    /// <summary>What Windows says has the screen: 3 is a Direct3D game with it to itself.</summary>
    public Func<int> ScreenState = () => 0;

    /// <summary>
    /// What was found out about the window in front, for the hook, which has no time to: whether Alt+Tab there is Windows'
    /// (<paramref name="why"/>), or Isola's (null).
    /// </summary>
    public void Judge(nint front, string why)
    {
        var was = judged;
        if (was.Front == front && was.Why == why) return;
        judged = new(front, why != null, why);
        if (Alt.On && why != null && was.Why != why) Log.D("switch", "Alt+Tab is Windows' here: " + why);
    }

    /// <summary>
    /// Why Alt+Tab is Windows' own over a game, or null. One with the screen to itself would be thrown out by Isola's
    /// window over it, one that draws past everything would hide it, and nothing is sent to the keyboard beside an
    /// anti-cheat (taking Alt+Tab needs one key sent, see <see cref="PanelKeys"/>).
    /// </summary>
    internal static string TheirsWhy(in PanelMoment m) => ClipPanel.Refuses(m) ?? (m.Guarded ? "a game with an anti-cheat is in front" : null);

    /// <summary>On the hook's thread, in well under a millisecond. A window covering its screen that nobody has looked at yet may be a game: Windows'.</summary>
    internal static bool Theirs(int screenState, nint front, nint judgedFront, bool judgedTheirs, Func<bool> covers) =>
        screenState == 3 || (front == judgedFront ? judgedTheirs : front != 0 && covers());

    internal bool IsTheirs()
    {
        nint fg = Win32.GetForegroundWindow(); var v = judged;
        return Theirs(ScreenState(), fg, v.Front, v.Theirs, () =>
        {
            var s = Win32.MonitorRect(Win32.MonitorFromWindow(fg, Win32.MONITOR_DEFAULTTONEAREST));
            return Win32.GetWindowRect(fg, out var r) && r.Left <= s.Left && r.Top <= s.Top && r.Right >= s.Right && r.Bottom >= s.Bottom;
        });
    }

    long hookedAgain = -100000;
    /// <summary>
    /// Windows' own switcher came though Alt+Tab is Isola's: Windows had dropped the keyboard's hook, as it does without
    /// a word when one answers late once. It's put in anew, for the next time. Not while an administrator's window was in
    /// front (its keys never come), and not over and over.
    /// </summary>
    public void WindowsCame()
    {
        long now = Environment.TickCount64;
        if (!Alt.On || open || now - Alt.LeftAt < 2000 || now - hookedAgain < 30000 || Win32.GetAsyncKeyState(0x12) >= 0 || Win32.GetAsyncKeyState(0x5B) < 0) return;
        Win32.GetWindowThreadProcessId(judged.Front, out uint pid);
        if (pid != 0 && Isola.Shared.AsYourself.Outranks(pid)) return;
        hookedAgain = now;
        Log.W("switch", "Windows' switcher came in Isola's place: listening to the keyboard anew");
        keys.Again();
    }

    /// <summary>
    /// How long it takes to go once Alt is let go, in seconds. It shows with the press, however short, as Windows' own
    /// does, and it's this that makes a quick one seen. Always the same: it used to stay for what was left of a fifth of a
    /// second and then go, 80 ms after one press and 240 after the next, and that felt uneven.
    /// </summary>
    internal const double Going = 0.16;
    /// <summary>How much of it is left that long after: slow to start, so that it's seen, and to rest.</summary>
    internal static float Left(double t) { float x = (float)Math.Clamp(t / Going, 0, 1); return 1 - x * x * (3 - 2 * x); }

    nint stage;                          // has the keyboard while it's open
    nint under, over;                    // the two layers
    Surface low, high; readonly Canvas lowCanvas = new(), highCanvas = new();
    SeaGlass glass; bool glassFailed, overGame, solid;
    /// <summary>Whether a window is a game's, asked while it's still in front.</summary>
    public Func<nint, bool> GameWindow = _ => false;
    /// <summary>A live picture, and what Windows was last told of it and said of its window.</summary>
    sealed class Live { public nint Id, Of; public THUMBNAIL Set; public SIZE Size; public double Asked = double.NegativeInfinity; }
    readonly Dictionary<string, Live> live = new();
    /// <summary>How often a window that stays where it is in the switcher is asked for its size again: it can be resized meanwhile.</summary>
    const double SizeEvery = 0.25;
    /// <summary>One refresh of a window's screen, in seconds (0: not known).</summary>
    public Func<nint, double> RefreshOf = _ => 0;
    double period; readonly FrameLog frames = new("switcher");
    readonly TouchInput touch; uint touchId;
    float k = 1; Box panel, rest; RECT screen; nint monitor;
    bool changed; bool dirty { get => changed; set { if (value && !changed && shown) frames.Asked(clock.Now); changed = value; } }
    bool open, shown, again, stays, focused, ctrlOpened; int round;
    nint from;                           // the window you were in
    nint found;                          // what had the keyboard: that window, or something of Isola's over it
    double began, lastStep, lastLook; long poll, making, leave; string underKey;
    POINT lastPointer; int lastVk;
    List<DesktopInfo> desktops = new();

    /// <summary>
    /// It failed several times in a row (a Windows update may have changed something it's built on): Alt+Tab is Windows'
    /// again, until the setting is turned on anew. A key this important can't be left with something that doesn't work.
    /// </summary>
    public bool Broken { get; private set; }
    public Action GaveUp = () => { };
    internal const int Enough = 3;
    int failures; bool failed;

    /// <summary>The setting was turned off: turned on again, it gets another try.</summary>
    public void Mended() { Broken = failed = false; failures = 0; }

    internal void Failed(string what, Exception ex = null)
    {
        if (ex != null) Log.E("switch", what + " failed", ex); else Log.W("switch", what + " failed");
        if (!failed) { failed = true; failures++; }
        if (failures < Enough || Broken) return;
        Broken = true;
        Log.W("switch", $"failed {failures} times in a row: Alt+Tab is Windows' again");
        GaveUp();
    }
    void Try(string what, Action a)
    {
        try { a(); }
        catch (Exception ex) { Failed(what, ex); try { Close("failed", now: true); } catch (Exception again) { Log.E("switch", "closing failed", again); open = false; Alt.Up = false; Alt.Ended(round); } }
    }

    public Func<Color4> Accent = () => Col.Hex(0x7aa2ff);
    public bool Open => open;
    public bool Alive => over != 0;
    public nint Hwnd => over;
    /// <summary>What has the keyboard while it's open, and the window it was opened from.</summary>
    public nint Stage => stage;
    public nint From => from;

    /// <summary>
    /// The clipboard panel is open over it (left open, it's a window like any other to it). The keys and clicks are the
    /// panel's then: both of them answered, so Ctrl numbered the rows of the one and the windows of the other, and a
    /// click in the panel was a click beside the switcher.
    /// </summary>
    public Func<bool> Covered = () => false;
    /// <summary>The keys are being picked out for that panel (not any more while it says "Copied").</summary>
    public Func<bool> KeysTaken = () => false;
    /// <summary>Closes that panel, wherever it's open.</summary>
    public Action<string, bool> Uncover = (_, _) => { };
    bool covered;   // at the last look

    /// <summary>A click beside the panel that's over it: beside the switcher too?</summary>
    public void ClickedAt(nint at) { if (open && at != over && at != under) Close("a click beside it"); }

    public WindowSwitcher(PanelKeys keys, Func<Config> cfg, IClock clock)
    {
        this.keys = keys; this.cfg = cfg; this.clock = clock;
        touch = new(this);
        View = new SwitchView(clock)
        {
            Redraw = () => dirty = true, Icon = (c, w, _) => icons.Of(c, w), Wallpaper = (c, path) => Paint.Small(c, path ?? Desktops.Wallpaper()),
            Chosen = w => GoTo(w), CloseIt = w => { Log.D("switch", "asked a window to close"); OpenWindows.Close(w.Hwnd); },
            GoTo = GoTo, NewDesktop = NewDesktop, Cancelled = () => Close("cancelled"), Move = MoveIt, Screens = () => Monitors().Count,
            AppOf = w => apps.TryGetValue(w.Hwnd, out var id) ? id : apps[w.Hwnd] = OpenWindows.AppOf(w), Together = Together, Pictured = pictured.Contains, Accent = () => Accent(), ShiftHeld = () => Win32.GetKeyState(0x10) < 0,
            KeepOnTop = w => { OpenWindows.KeepOnTop(w.Hwnd, !w.OnTop, under); return !w.OnTop; },
            PutAway = w => { OpenWindows.PutAway(w.Hwnd, !w.Minimized); return !w.Minimized; },
        };
        icons.Came = View.PictureCame;
        Alt.Theirs = IsTheirs;
        Alt.Began = ask => { if (!failed) failures = 0; failed = false; Try("opening the switcher", () => Begin(ask)); if (!open) { Alt.Up = false; Alt.Ended(ask.Round); } };
        Alt.Left = waited => Log.D("switch", "a press left to Windows" + (waited > SwitchKeys.Answers ? $": Isola hadn't answered for {waited} ms" : ""));
        Alt.Stepped = (back, repeats) => Try("a step", () => { if (open) { Uncover("Alt+Tab", false); View.Step(back); } });
        Alt.Released = () => Try("switching", () => { if (open && !stays) View.Go(); });
        Alt.Cancelled = () => Try("Esc", () => { if (!open) return; if (Covered()) Uncover("Esc", false); else View.Back(); });
        Alt.Spaced = held => Try("marking", () => { if (open) { Uncover("Alt+Space", false); View.Space(held); if (!held) Log.D("switch", $"Space: {View.Marked.Count} marked"); } });
        Alt.Apped = (back, held) => Try("one app's windows", () => { if (open) { Uncover("Alt and the key over Tab", false); View.OneApp(back, held); } });
        // with a composing keyboard on, Alt+` is how Japanese is turned on and off
        Alt.AppKeyTaken = () => ((long)Win32.GetKeyboardLayout(Win32.GetWindowThreadProcessId(Win32.GetForegroundWindow(), out _)) & 0x3FF) == 0x11;
    }

    // ---- opening -----------------------------------------------------------------------------------------------

    void Begin(SwitchAsk ask)
    {
        again = shown;   // one press after another: it goes on, and doesn't come in anew
        if (open) Close("asked for again", now: true); else if (over != 0) Destroy();
        double t0 = clock.Now, late = Late(ask.At, Environment.TickCount64);
        Uncover("Alt+Tab", false);   // it's for the window you're leaving
        found = Win32.GetForegroundWindow();
        nint front = OpenWindows.Real(Overlays.Behind(found));
        if (front != stage) { from = front; overGame = GameWindow(front); }   // (asked before the keyboard is taken from it)
        ctrlOpened = Win32.GetAsyncKeyState(0x11) < 0; fromUp = !Win32.IsIconic(from); gaveWay = false;
        round = ask.Round; stays = ask.Stays; began = t0 - late; open = true; lastVk = 0; asked = 0;
        Win32.GetCursorPos(out lastPointer);
        Win32.EndMenu();   // Isola's own: another app's is gone with the Alt
        monitor = ScreenFor(cfg().AltTabScreen, lastPointer);
        solid = ClipPanel.Solid(cfg(), overGame, Win32.MonitorFromWindow(from, Win32.MONITOR_DEFAULTTONEAREST), monitor);
        TakeKeyboard();
        if (Win32.IsWindow(from)) Windows.Came(from);
        var windows = Windows.List();
        desktops = Desktops.List();
        icons.Refresh(windows); apps.Clear();
        // the pointer's screen's, wherever the switcher itself opens. Decided once: a window sent to another screen from
        // here, or a screen that goes away, takes nothing out of the list
        nint pointers = Win32.MonitorFromPoint(lastPointer, Win32.MONITOR_DEFAULTTONEAREST);
        bool one = OneScreen(cfg().AltTabWindows, ask.Other, ask.App, Monitors().Count);
        var there = one ? windows.Where(w => Win32.MonitorFromRect(w.Rect, Win32.MONITOR_DEFAULTTONEAREST) == pointers).Select(w => w.Hwnd).ToHashSet() : null;
        View.CtrlDoes = cfg().AltTabStays ? "Goes when you let go" : "Stays open, nothing held";
        View.WinShows = cfg().AltTabWindows == "screen" ? "Windows on every screen" : "Only the pointer's screen";
        View.Open(windows, desktops, Here(found, from), stays, ask.Back, one ? w => there.Contains(w.Hwnd) : null, ask.App, pointers == monitor ? "This screen" : "Pointer's screen", began);
        Alt.Up = stays;
        Log.D("switch", $"{windows.Count} windows on {desktops.Count} desktops, ready in {(clock.Now - t0) * 1000:0} ms, {late * 1000:0} ms after the press" + (focused ? "" : "; Windows kept the keyboard"));
        buttons.Start();
        if (stays) Show();
        // not right here: an Alt already let go is seen to first
        else making = Ui.After(0, () => { making = 0; Try("showing the switcher", () => { if (open && over == 0) Show(); }); });
        Watch();
    }

    /// <summary>A place on the screen that's free, and what happens with the window that's picked for it.</summary>
    sealed record Free(RECT In, Action<OpenWindow> Picked, Func<bool> Stands);
    Free offer;

    /// <summary>A third of a small screen at a large scale has no room for a panel with windows to pick from.</summary>
    internal static bool Roomy(int width, uint dpi) => width * 96f / dpi >= 320;

    /// <summary>
    /// The same pictures of windows, for a free place beside one that was just arranged: it opens there, with nothing
    /// held, and the window picked goes to that place. Anything else (Esc, a click beside it, another window) closes it.
    /// </summary>
    /// <param name="beside">the window that was arranged: it has the keyboard back after</param>
    /// <param name="stands">whether that one still has its place: the offer closes once it hasn't</param>
    /// <param name="which">the windows that are offered</param>
    public bool Offer(nint on, RECT place, nint beside, Func<bool> stands, Func<OpenWindow, bool> which, Action<OpenWindow> picked)
    {
        if (open || Broken || Win32.GetForegroundWindow() != beside) return false;
        if (!Roomy(place.Width, Win32.GetDpiForMonitor(on, 0, out uint d, out _) == 0 ? d : 96)) return false;
        var windows = Windows.List().Where(w => w.Desktop == Guid.Empty && which(w)).ToList();
        if (windows.Count == 0) return false;
        Try("offering windows", () =>
        {
            if (over != 0) Destroy();
            again = false; found = from = beside; overGame = false; ctrlOpened = false; fromUp = true; gaveWay = false; stays = true; lastVk = 0; asked = 0;
            round = -1; began = clock.Now; open = true; offer = new(place, picked, stands); monitor = on;
            Win32.GetCursorPos(out lastPointer);
            solid = ClipPanel.Solid(cfg(), GameWindow(beside), on, on);
            TakeKeyboard();
            icons.Refresh(windows); apps.Clear();
            View.Open(windows, [], 0, true, false); View.One = true;
            Alt.Up = true;
            Log.D("switch", $"{windows.Count} windows offered for a free place");
            buttons.Start(); Show(); Watch();
        });
        return open;
    }

    /// <summary>
    /// The window the list starts from. From the open island it's none of them: the first is the one under the island,
    /// and that's where Alt+Tab goes.
    /// </summary>
    static nint Here(nint found, nint from) => Win32.ClassName(found) == "Isola.Input" ? 0 : OpenWindows.Root(from);

    /// <summary>
    /// How long ago the key went down, in seconds. Isola may only get to it a while later (its memory is given back while
    /// it rests, and the first press after that waits for it), and what the log says of how long it took counts from the key.
    /// </summary>
    internal static double Late(long at, long now) => at == 0 ? 0 : Math.Clamp((now - at) / 1000.0, 0, 1);

    /// <summary>Whether it lists only the pointer's screen: as chosen for Alt+Tab, and the other way around with Win. One app's windows are all of them.</summary>
    internal static bool OneScreen(string choice, bool win, bool app, int screens) => !app && screens > 1 && choice == "screen" != win;

    /// <summary>The screen it opens on, with or without Win: the pointer's or the main one.</summary>
    internal static nint ScreenFor(string choice, POINT pointer) => choice == "main"
        ? Win32.MonitorFromPoint(default, 1 /*the main one: it has the point 0,0*/)
        : Win32.MonitorFromPoint(pointer, Win32.MONITOR_DEFAULTTONEAREST);

    /// <summary>Where its window goes, in pixels: centered in the room a screen has beside its taskbar. <paramref name="w"/> and <paramref name="h"/> are the panel's, in DIPs.</summary>
    internal static RECT Place(RECT work, float k, float w, float h)
    {
        int edge = (int)MathF.Round(Margin * k), pw = (int)MathF.Round(w * k) + 2 * edge, ph = (int)MathF.Round(h * k) + 2 * edge;
        int x = work.Left + (work.Width - pw) / 2, y = work.Top + (work.Height - ph) / 2;
        return new RECT(x, y, x + pw, y + ph);
    }

    /// <summary>The window that has the keyboard while it's open. It's never shown, and stays for the next time.</summary>
    void TakeKeyboard()
    {
        if (stage == 0 || !Win32.IsWindow(stage))
        {
            stage = Make("Isola window switcher", Win32.WS_EX_TOOLWINDOW, 0);
            if (stage == 0) { focused = false; return; }
            ImmAssociateContext(stage, 0);   // looking for a window needs letters, not a composing window that has nowhere to show
            Window(stage, true);
        }
        Ask();
    }

    /// <summary>
    /// Windows gives the keyboard only to the program behind the last key or click. That's Isola right after Alt+Tab (it
    /// sent a key that does nothing), but not once the keys are let go, and on a busy computer that can come first. So,
    /// refused, it sends that key again and asks again. Without the keyboard, what's typed would land in the window behind.
    /// </summary>
    void Ask()
    {
        for (int i = 0; ; i++)
        {
            focused = Win32.SetForegroundWindow(stage) && Win32.GetForegroundWindow() == stage;
            if (focused) { Win32.SetFocus(stage); return; }
            if (i == 2) return;
            keys.Mask();
        }
    }
    int asked;
    readonly ButtonWatch buttons = new();
    /// <summary>The capture's window, which sees to a click beside the switcher itself; 0 when none is open.</summary>
    public Func<nint> Beneath = () => 0;

    /// <summary>The graphics devices its two layers draw on.</summary>
    internal static Gfx.Lane LowDevice => Gfx.LaneFor(Gfx.Beside);
    internal static Gfx.Lane HighDevice => Gfx.LaneFor(Class);

    static bool registered; static WindowSwitcher current;
    const string Class = "Isola.Switcher";
    nint Make(string title, uint ex, nint owner)
    {
        nint inst = Win32.GetModuleHandleW(null);
        if (!registered)
            fixed (char* name = Class)
            {
                var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &Proc, hInstance = inst, lpszClassName = name, hCursor = Win32.LoadCursorW(0, Win32.IDC_ARROW) };
                Win32.RegisterClassExW(&wc);
                registered = true;
            }
        current = this;
        nint h = Win32.CreateWindowExW(ex, Class, title, Win32.WS_POPUP, 0, 0, 1, 1, owner, 0, inst, 0);
        if (h == 0) Log.W("switch", $"a window of the switcher couldn't be made ({Marshal.GetLastPInvokeError()})");
        return h;
    }

    /// <summary>Room around the panel for its shadow, in DIPs.</summary>
    internal const float Margin = 26;

    void Show() { Prepare(); if (open && over != 0) Reveal(); }

    /// <summary>Makes its windows and draws them, without showing them yet.</summary>
    void Prepare()
    {
        if (over != 0) Destroy();
        screen = Win32.MonitorRect(monitor);
        var work = offer?.In ?? Win32.MonitorRect(monitor, work: true);
        if (work.Width <= 0) { Close("no screen to show on"); return; }
        k = Math.Max(0.5f, (Win32.GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi : 96) / 96f);
        var (w, h) = View.Size(work.Width / k, work.Height / k);
        // as big as its largest page, so that one can slide in; around the panel there's nothing to see
        var (allW, allH) = View.KeysSize(w, h);
        var at = Place(work, k, allW, allH);
        int x = at.Left, y = at.Top, pw = at.Width, ph = at.Height, edge = (int)MathF.Round(Margin * k);
        const uint ex = Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_TOPMOST | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE;
        under = Make("Isola window switcher", ex, 0);
        over = under == 0 ? 0 : Make("Isola window switcher", ex, under);
        if (over == 0) { Failed("making the switcher's window"); Destroy(); return; }   // the keys still work: Tab and Alt go on without a picture
        // window titles are private: like the island, it's left out of shared screens and recordings where that's chosen
        if (cfg().HideFromSharing) foreach (nint l in new[] { under, over }) Win32.SetWindowDisplayAffinity(l, RecordingControls.WDA_EXCLUDEFROMCAPTURE);
        Window(under, true); Window(over, true);
        foreach (nint l in new[] { under, over }) Win32.SetWindowPos(l, Win32.HWND_TOPMOST, x, y, pw, ph, Win32.SWP_NOACTIVATE);
        panel = rest = new Box((edge + MathF.Round((allW - w) / 2 * k)) / k, (edge + MathF.Round((allH - h) / 2 * k)) / k, w, h);   // on whole pixels, or its edges and text are soft
        // a device each, and neither the island's: scrolling draws both in one refresh, and of two on one device the second waits (see Gfx)
        low = new Surface(under, pw, ph) { Dpi = 96 * k, Lane = LowDevice, Queue = SettingsWindow.FrameQueue };
        high = new Surface(over, pw, ph) { Dpi = 96 * k, Lane = HighDevice, Queue = SettingsWindow.FrameQueue }; period = RefreshOf(over);
        View.Ux.Forget("in"); underKey = null; lastStep = clock.Now;
        Draw();   // drawn before it shows, so nothing empty flashes
        Log.D("switch", $"made {(clock.Now - began) * 1000:0} ms after the press, {pw}x{ph} at {x},{y}, {dpi} dpi, on {screen.Width}x{screen.Height}");
    }

    bool rehearsed;
    /// <summary>
    /// Made once out of sight in a quiet moment, and thrown away: the very first one loads fonts, effects and icons, and
    /// took half as long again to show.
    /// </summary>
    public void Rehearse()
    {
        if (rehearsed || !Alt.On || open || over != 0 || judged.Theirs) return;
        rehearsed = true;
        try
        {
            began = clock.Now;
            Win32.GetCursorPos(out var p); monitor = ScreenFor(cfg().AltTabScreen, p);
            var windows = Windows.List(); icons.Refresh(windows); desktops = Desktops.List();
            View.Open(windows, desktops, 0, false, false);
            Prepare();
        }
        catch (Exception ex) { Log.W("switch", "the rehearsal failed: " + ex.Message); }
        finally { Destroy(); }
    }

    void Reveal()
    {
        if (dirty) Draw();   // Tab again meanwhile
        shown = true; lastStep = shownAt = clock.Now;
        Ui.Cancel(ref settles); settles = Ui.After(Settled + 0.02, () => { settles = 0; if (open) dirty = true; });
        Win32.ShowWindow(under, 4 /*SW_SHOWNOACTIVATE*/); Win32.ShowWindow(over, 4);
        Log.D("switch", $"shown {(clock.Now - began) * 1000:0} ms after the press, {live.Count} live pictures");
    }

    // ---- while it's open ---------------------------------------------------------------------------------------

    void Watch()
    {
        Ui.Cancel(ref poll);
        if (!open) return;
        poll = Ui.After(0.03, () =>
        {
            poll = 0;
            if (!open) return;
            if (ScreenTaken()) { Close("a game took the screen", now: true); return; }
            if (shown && Win32.MonitorRect(monitor) is var now && (now.Left != screen.Left || now.Top != screen.Top || now.Width != screen.Width || now.Height != screen.Height))
            {
                if (offer != null) { Close("the screen it offered a place on changed", now: true); return; }
                // unplugged, or another resolution or place: shown anew where it belongs now
                Log.D("switch", $"the screen it's on went or changed ({now.Width}x{now.Height})");
                monitor = ScreenFor(cfg().AltTabScreen, lastPointer);
                Show();
                if (!open) return;
            }
            nint fg = Win32.GetForegroundWindow();
            // (0: Windows is between two windows)
            if (fg != stage && fg != 0 && (focused || fg != from && fg != found))
            {
                if (!GaveWay(fromUp, Win32.IsIconic(from), gaveWay, clock.Now - began)) { Close("another window came forward", back: false); return; }
                // it goes on over the window Windows brought instead, with the game's card saying where it is now
                gaveWay = true; found = fg; focused = false; asked = 0; Ask();
                View.NowAway(from); dirty = true;
                Log.D("switch", "the game put itself away as it lost the keyboard: still open" + (focused ? "" : "; Windows kept the keyboard"));
            }
            if (!focused && stage != 0)
            {
                if (asked < 10) { asked++; Ask(); if (focused) Log.D("switch", $"has the keyboard after {asked} more tries"); }
                else if (stays) { Close("Windows kept the keyboard"); return; }   // open and deaf, with the keys going to the window behind
            }
            // let go where the hook couldn't see it
            if (!stays && !Alt.Up && clock.Now - began > 0.06 && Win32.GetAsyncKeyState(0x12) >= 0) { Log.D("switch", "Alt was let go unseen"); View.Go(); return; }
            // the panel over it looks for clicks itself, and says when one was beside both (Windows tells of a quick click
            // only once, to the first of them that asks). The one that chose something there isn't beside anything
            bool above = Covered(), justGone = covered && !above; covered = above;
            if (!above && buttons.Pressed() && shown && !justGone)
            {
                Win32.GetCursorPos(out var p);
                nint at = Win32.WindowFromPoint(p);
                // (an open capture closes it itself with the press it gets, and does nothing else with that one)
                if (at != over && at != under && at != Beneath()) { Close("a click beside it"); return; }
            }
            if (clock.Now - lastLook > 0.15)
            {
                lastLook = clock.Now;
                if (!LookAgain()) return;
                // Windows can have a window's picture a moment later (one just coming back up): looked at again, not left out
                if (without && shown && clock.Now - shownAt < Later) dirty = true;
            }
            Watch();
        });
    }

    /// <summary>Windows that closed or changed meanwhile. An offer of windows for a free place closes with the last of them (it had nothing left to offer and stayed there saying so), and with the window it's beside: there's no half left to fill.</summary>
    /// <returns>whether it's still open</returns>
    internal bool LookAgain()
    {
        bool turned = false;
        bool any = View.Refresh(w =>
        {
            // its program stopped answering, or answers again
            if (OpenWindows.Shown(w.Hwnd) != w.Hwnd != w.Hung) { w.Hung = !w.Hung; turned = true; }
            return Win32.IsWindow(w.Hwnd) && Win32.IsWindowVisible(w.Hwnd);
        });
        if (!any && offer != null) { Close("no window left to offer"); return false; }
        if (offer != null && (!Win32.IsWindow(from) || !Win32.IsWindowVisible(from) || Win32.IsIconic(from))) { Close("the window it was beside is gone"); return false; }
        if (offer != null && !offer.Stands()) { Close("the window it was beside has left its place"); return false; }
        if (turned) View.Reshaped();
        return true;
    }

    bool fromUp, gaveWay, without; const double Later = 4;
    /// <summary>
    /// Whether another window came forward only because the one you were in put itself away: an OpenGL game in fullscreen
    /// (Minecraft's F11) minimizes the moment it loses the keyboard, and Windows brings the next window up. That closed the
    /// switcher as soon as it had opened, and Alt+Tab had to be pressed again. Once, and only right after opening.
    /// </summary>
    internal static bool GaveWay(bool wasUp, bool minimized, bool already, double since) => wasUp && minimized && !already && since < 2;

    /// <summary>Closes it, back to the window you were in (unless another one came forward by itself).</summary>
    public void Close(string why, bool now = false, bool back = true)
    {
        if (open)
        {
            Log.D("switch", "closed: " + why);
            if (over != 0 && back && TakesTheScreen(from)) now = true;
            End(now);
            if (now) Destroy();   // before the window comes back, not after
            if (back && focused && Win32.GetForegroundWindow() == stage && Win32.IsWindow(from)) { if (gaveWay) Bring(from); else Win32.SetForegroundWindow(OpenWindows.Shown(from)); }
        }
        Leave(now);
    }

    void End(bool now)
    {
        Uncover("the switcher closed", now);
        open = false; covered = false; offer = null; Alt.Up = false; Alt.Ended(round);
        Ui.Cancel(ref poll); Ui.Cancel(ref making);
        View.Ux.CancelPress();
    }

    /// <summary>It goes: at once, or faded away.</summary>
    void Leave(bool now)
    {
        if (over == 0) { if (under != 0) Destroy(); return; }
        if (now || !shown || !Animated) { Destroy(); return; }
        // clicks go through what's left of it at once
        foreach (nint h in new[] { under, over })
        {
            Win32.SetWindowLongPtr(h, Win32.GWL_EXSTYLE, Win32.GetWindowLongPtr(h, Win32.GWL_EXSTYLE) | (nint)(Win32.WS_EX_TRANSPARENT | Win32.WS_EX_LAYERED));
            SetLayeredWindowAttributes(h, 0, 255, 2 /*LWA_ALPHA*/);
        }
        Ui.Cancel(ref leave);
        leave = Ui.After(Going + 0.15, () => { leave = 0; if (!open) Destroy(); });   // whatever holds up its last frames
        Fade(under, over, ++fade);
    }

    /// <summary>
    /// On a thread of its own, both windows as one picture. Another window has just come forward and Isola looks at what
    /// it is; drawn anew for every frame between all that, on a 4K screen, some fades dragged and others skipped.
    /// </summary>
    void Fade(nint low, nint high, int which)
    {
        new Thread(() =>
        {
            long start = Stopwatch.GetTimestamp(); double last = 0, longest = 0; int frames = 0;
            while (Volatile.Read(ref fade) == which)
            {
                double t = Stopwatch.GetElapsedTime(start).TotalSeconds;
                longest = Math.Max(longest, t - last); last = t;
                byte a = (byte)MathF.Round(255 * Left(t));
                SetLayeredWindowAttributes(low, 0, a, 2); SetLayeredWindowAttributes(high, 0, a, 2);
                if (t >= Going) break;
                frames++;
                // (a screen that's off has no next picture to wait for)
                if (Win32.DwmFlush() != 0 || Stopwatch.GetElapsedTime(start).TotalSeconds - t < 0.001) Thread.Sleep(5);
            }
            Ui.Post(() =>
            {
                if (fade != which || open) return;
                Destroy();
                Log.D("switch", $"faded in {last * 1000:0} ms, {frames} frames, the longest {longest * 1000:0} ms");
            });
        }) { IsBackground = true, Name = "switcher fade", Priority = ThreadPriority.AboveNormal }.Start();
    }
    int fade;
    bool Animated => !cfg().ReduceMotion;

    void Destroy()
    {
        Ui.Cancel(ref leave);
        fade++; shown = false;
        foreach (var t in live.Values) if (t.Id != 0) DwmUnregisterThumbnail(t.Id);
        live.Clear();
        glass?.Dispose(); glass = null;
        frames.Say();
        high?.Dispose(); low?.Dispose(); high = low = null;
        foreach (nint h in new[] { over, under }) if (h != 0) { Window(h, false); Win32.DestroyWindow(h); }
        over = under = 0;
    }

    public void Dispose()
    {
        Alt.On = false;
        Close("Isola is closing", now: true);
        if (stage != 0) { Window(stage, false); Win32.DestroyWindow(stage); stage = 0; }
    }

    // ---- going there -------------------------------------------------------------------------------------------

    void GoTo(OpenWindow w)
    {
        if (!open) return;
        double t = clock.Now;
        if (offer is { } o)
        {
            End(false); Leave(false);
            o.Picked(w); Bring(w.Hwnd); Windows.Came(w.Hwnd);
            return;
        }
        bool alone = TakesTheScreen(w.Hwnd), made = over != 0;
        End(alone);
        if (alone) Destroy(); else if (shown) Leave(false);   // first: how long Windows takes to bring a window isn't seen
        Bring(w.Hwnd);
        Windows.Went(w.Hwnd, View.Before);
        Log.D("switch", $"to {Win32.ClassName(w.Hwnd)} (pid {w.Pid}) {(t - began) * 1000:0} ms after the press: {View.Why(w)}");
        if (ShowsGoing(alone, made, Animated)) Try("showing the switcher", () => { Prepare(); if (over != 0) { Reveal(); Leave(false); } });   // let go before it was made (the first after a rest): the window first, then this
    }

    /// <summary>Alt let go before there was anything to see: it's shown fading out, unless it may not be over that window. With Reduce motion there's no fade, and it would only flash.</summary>
    internal static bool ShowsGoing(bool alone, bool made, bool animated) => !alone && !made && animated;

    /// <summary>
    /// A window that fills its screen may be a game about to have it to itself, and one put away may come back as that:
    /// a window of Isola's still fading out over it would throw the game out again (as the strip once did to Siege). So
    /// the switcher is gone before such a window comes forward. A browser with a video over the whole screen is no such window.
    /// </summary>
    bool TakesTheScreen(nint h)
    {
        var s = Win32.MonitorRect(Win32.MonitorFromWindow(h, Win32.MONITOR_DEFAULTTONEAREST));
        const long framed = 0x00C00000 | 0x00040000;   // WS_CAPTION | WS_THICKFRAME
        Win32.GetWindowThreadProcessId(h, out uint pid);
        return MayTake(Win32.IsIconic(h), Win32.GetWindowRect(h, out var r) && Fills(r, s), Win32.IsZoomed(h), ((long)Win32.GetWindowLongPtr(h, Win32.GWL_STYLE) & framed) == framed, IsGame(pid), IsBrowser(Win32.ProcessPath(pid)));
    }
    internal static bool IsBrowser(string path) => ExclusiveScreen.Browser(path);
    /// <summary>One Isola has seen to be a game, by its process.</summary>
    public Func<uint, bool> IsGame = _ => false;
    /// <summary>
    /// Whether it may be a game about to have the screen. A window with a title bar and edges to pull isn't, put away or
    /// maximized over a taskbar that hides: the switcher was gone from over those the moment Alt was let go. A known game
    /// may well have both while it's put away.
    /// </summary>
    internal static bool MayTake(bool minimized, bool fills, bool maximized, bool framed, bool game, bool browser = false) => (minimized || fills) && (game || !browser && ( !framed || !minimized && !maximized));
    internal static bool Fills(RECT r, RECT screen) => r.Left <= screen.Left && r.Top <= screen.Top && r.Right >= screen.Right && r.Bottom >= screen.Bottom;

    /// <summary>
    /// Forward, and looked at again: Windows may still have said no, and then nothing would have the keyboard. An app
    /// that doesn't answer comes forward too, as with Windows' own.
    /// </summary>
    void Bring(nint h)
    {
        OpenWindows.GoTo(h);
        int tries = 0;
        void Check()
        {
            if (open || Win32.GetForegroundWindow() != stage) return;
            if (++tries > 6) { Log.W("switch", $"{Win32.ClassName(h)} never came forward"); if (Win32.IsWindow(from)) Win32.SetForegroundWindow(OpenWindows.Shown(from)); return; }
            if (tries is 2 or 4) Win32.SetForegroundWindow(OpenWindows.Shown(h));
            Ui.After(0.05, Check);
        }
        Ui.After(0.05, Check);
    }

    /// <summary>To a desktop: its last window, and with it Windows goes there. One with nothing open is gone to by a window of Isola's own.</summary>
    void GoTo(DesktopInfo d)
    {
        if (!open) return;
        var there = View.On(d).FirstOrDefault(w => !w.Minimized);
        if (there != null) { GoTo(there); return; }
        End(false);
        nint h = Make("Isola", Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_LAYERED, 0);
        if (h != 0)
        {
            Window(h, true);
            // Windows moves only a window that shows (tried), so it's shown, and can't be seen
            SetLayeredWindowAttributes(h, 0, 0, 2 /*LWA_ALPHA*/);
            Win32.ShowWindow(h, 4);
            bool sent = Desktops.Send(h, d.Id);
            if (sent) Win32.SetForegroundWindow(h);
            // gone once Windows is there; what it leaves in front is that desktop
            Ui.After(sent ? 0.25 : 0, () => { Window(h, false); Win32.DestroyWindow(h); });
            if (!sent && Win32.IsWindow(from)) Win32.SetForegroundWindow(OpenWindows.Shown(from));
            Log.D("switch", sent ? "to an empty desktop" : "couldn't go to the desktop");
        }
        Leave(false);
    }

    /// <summary>A new desktop, by Windows' own shortcut for it: there's no other way that's documented.</summary>
    void NewDesktop()
    {
        Close("a new desktop");
        Ui.After(0.05, () => PanelKeys.Send([(0x5B, false), (0x11, false), (0x44, false), (0x44, true), (0x11, true), (0x5B, true)]));
    }

    readonly Dictionary<nint, string> apps = new();   // which app each window is of, as asked

    /// <summary>Isola's arranging, when it's on, places windows chosen together: with its gap, joined, and each with its own size kept. False: it's off.</summary>
    public Func<nint, List<nint>, bool> Share = (_, _) => false;

    /// <summary>The windows share the screen it's on, all of them in sight, with <paramref name="mine"/> in front and with the keyboard.</summary>
    void Together(List<OpenWindow> l, OpenWindow mine)
    {
        if (!open) return;
        if (mine == null || !l.Contains(mine)) mine = l[^1];
        nint on = monitor;
        End(false);
        Destroy();   // at once: the windows move under where it was
        if (!Share(on, l.Select(w => w.Hwnd).ToList()))
        {
            var cells = OpenWindows.Shared(Win32.MonitorRect(on, work: true), l.Count);
            for (int i = 0; i < l.Count; i++) Settle(l[i].Hwnd, cells[i], 0);
        }
        // all of them over the rest, this one last
        foreach (var w in l) if (w != mine) { Windows.Came(w.Hwnd); if (!w.OnTop) OpenWindows.ToFront(w.Hwnd); }
        Bring(mine.Hwnd);
        Windows.Came(mine.Hwnd);
        Log.D("switch", $"{l.Count} windows side by side {(clock.Now - began) * 1000:0} ms after the press");
    }

    internal static void Settle(nint h, RECT cell, int tries = 0)
    {
        if (OpenWindows.Settle(h, cell) && tries < 5) Ui.After(0.06, () => Settle(h, cell, tries + 1));
    }

    readonly Dictionary<nint, (nint to, int move)> moving = new(); int moves;
    /// <summary>The window goes to the next screen that way, and stays selected.</summary>
    void MoveIt(OpenWindow w, int by)
    {
        var m = Monitors().OrderBy(x => x.Bounds.Left).ThenBy(x => x.Bounds.Top).ToList();
        // on its way to one already: the next press goes on from there, not from where it still is
        nint now = moving.TryGetValue(w.Hwnd, out var way) ? way.to : Win32.MonitorFromRect(w.Rect, Win32.MONITOR_DEFAULTTONEAREST);
        int at = m.FindIndex(x => x.Handle == now), to = at + by;
        if (at < 0 || to < 0 || to >= m.Count) return;
        if (!OpenWindows.MoveTo(w.Hwnd, m[to].Handle)) { Log.I("switch", "Windows didn't let a window be moved"); return; }
        w.Minimized = false;
        nint there = m[to].Handle; int move = ++moves; moving[w.Hwnd] = (there, move);
        void Landed(int tries)
        {
            if (tries == 0) { if (!moving.TryGetValue(w.Hwnd, out var last) || last.move != move) return; moving.Remove(w.Hwnd); }   // sent further meanwhile
            else if (moving.ContainsKey(w.Hwnd)) return;
            if (!Win32.IsWindow(w.Hwnd)) return;
            if (OpenWindows.Fit(w.Hwnd, there) && tries < 3) Ui.After(0.08, () => Landed(tries + 1));
            if (open) { w.Rect = OpenWindows.Placed(w.Hwnd); View.Reshaped(); }
        }
        Ui.After(0.12, () => Landed(0));
    }

    // ---- frames ------------------------------------------------------------------------------------------------

    bool Moving => shown && (dirty || View.Ux.Step(0));
    public nint FrameWait => Moving && high != null ? high.FrameWaitHandle : 0;
    readonly ScreenPace pace = new();
    public void VsyncTaken() => pace.Ready();
    public bool PresentWaits => high?.PresentWaits == true;
    public bool WaitForScreenRefresh() { if (high?.WaitForScreenRefresh() != true) return false; low.PacedToo(); pace.Refreshed(clock.Now); return true; }
    public double NextWake() => !shown ? double.PositiveInfinity : Moving ? 0.002 : double.PositiveInfinity;

    public void Tick()
    {
        if (!shown) return;
        double now = clock.Now;
        if (!Moving) { lastStep = now; frames.Still(now); return; }
        if (!pace.May(now, () => high.Ready)) return;   // not this refresh yet
        View.Ux.Step(Math.Clamp(now - lastStep, 0, 0.05));
        lastStep = now;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        Draw();
        frames.Drew(now, period, System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
    }

    /// <summary>Hardly there: it's opened hundreds of times a day.</summary>
    static readonly SpringSpec In = new(0.07, 1);

    /// <summary>By now every picture there's going to be is there, in seconds after it shows.</summary>
    const double Settled = 0.6;
    double shownAt; long settles;
    readonly HashSet<nint> pictured = new();   // the windows Windows gave a picture of

    void Draw()
    {
        dirty = false;
        bool anim = Animated;
        float a = anim ? Math.Clamp(View.Ux.AnimFrom("in", again ? 1 : 0.5f, 1, In), 0, 1) : 1;
        bool see = !solid && SeaGlass.Effects() && !glassFailed;   // whatever the island's theme is, as in the clipboard panel
        if (see && glass == null) { glass = SeaGlass.For(under); glassFailed = glass == null; see = glass != null; }
        panel = View.Panel(rest, anim);
        Place(View.Previews(panel, screen, a));   // first: it says which cards have a picture
        View.IconsUnder = shown && a > 0.999f && clock.Now - shownAt >= Settled;
        string key = View.UnderKey(panel, see, a);
        if (key != underKey)
        {
            Layer(low, lowCanvas, c =>
            {
                if (!see) c.DropShadow(12, Col.Black.A(0.55f * a), 6, () => c.Fill(panel, Col.Black, SwitchView.Radius));
                c.Push(null, a); View.DrawUnder(c, panel, see); c.Pop();
            });
            underKey = key;
        }
        Layer(high, highCanvas, c => { c.Push(null, a); View.DrawOver(c, panel, anim); c.Pop(); });
        glass?.Place(panel.X * k + 0.5f, panel.Y * k + 0.5f, panel.W * k - 1, panel.H * k - 1, SwitchView.Radius * k - 0.5f, see ? a : 0);
    }

    void Layer(Surface s, Canvas c, Action<Canvas> draw)
    {
        c.Begin(s.Begin());
        c.Mono = cfg().Theme == "ink";
        try { draw(c); }
        catch (Exception ex) { Failed("drawing the switcher", ex); }
        finally { s.End(); }
    }

    /// <summary>Hands Windows the live pictures it draws, and where.</summary>
    void Place(List<Preview> wanted)
    {
        var had = live.Keys.ToHashSet();
        pictured.Clear(); without = false;
        foreach (var p in wanted)
        {
            had.Remove(p.Key);
            bool there = live.TryGetValue(p.Key, out var t);
            // Windows' stand-in for a program that doesn't answer has come over it, or gone
            if (there && clock.Now - t.Asked >= SizeEvery && OpenWindows.Shown(p.Of.Hwnd) != t.Of) { if (t.Id != 0) DwmUnregisterThumbnail(t.Id); there = false; }
            if (!there)
            {
                nint of = OpenWindows.Shown(p.Of.Hwnd);
                if (DwmRegisterThumbnail(under, of, out nint made) != 0) made = 0;   // closed meanwhile
                live[p.Key] = t = new Live { Id = made, Of = of };
            }
            if (t.Id == 0) continue;
            // with dozens of windows on several desktops, asking after each and placing it again took most of every frame,
            // for pictures that hadn't moved (Windows keeps what's in them up to date by itself)
            if (clock.Now - t.Asked >= SizeEvery)
            {
                if (DwmQueryThumbnailSourceSize(t.Id, out SIZE now) != 0) continue;
                t.Size = now; t.Asked = clock.Now;
            }
            var size = t.Size;
            if (size.cx <= 0 || size.cy <= 0) { t.Asked = double.NegativeInfinity; without = true; continue; }
            var (dest, source) = Cut(p.At, p.Clip, size.cx, size.cy, k, p.Of.BorderX, p.Of.BorderY);
            bool real = !Blank(p.Of.Minimized, size.cx, size.cy, p.Of.Rect);
            if (!real) without = true; else if (p.Key[0] == 'w') pictured.Add(p.Of.Hwnd);
            var set = new THUMBNAIL
            {
                flags = 1 | 2 | 4 | 8, dest = dest, source = source, opacity = (byte)Math.Clamp(MathF.Round(p.Alpha * 255), 0, 255),
                visible = dest.Width > 0 && dest.Height > 0 && real ? 1 : 0,
            };
            if (set.Equals(t.Set)) continue;
            if (DwmUpdateThumbnailProperties(t.Id, &set) == 0) t.Set = set;
        }
        foreach (var gone in had) { if (live[gone].Id != 0) DwmUnregisterThumbnail(live[gone].Id); live.Remove(gone); }
    }

    /// <summary>
    /// Whether what Windows has of a window is no picture of it. A window put away keeps its last one, unless Windows has
    /// let go of it (a game taking the screen does that): then it's a small white card with an icon, of one size for all
    /// of them. The window's own icon on its card says as much, and doesn't glare.
    /// </summary>
    internal static bool Blank(bool minimized, int width, int height, RECT window)
        => minimized && (Math.Abs(width - window.Width) > window.Width / 4 || Math.Abs(height - window.Height) > window.Height / 4);

    /// <summary>
    /// The part of a picture that shows, where it goes in the window's pixels and which part of the window that is.
    /// Windows gives the size of what's seen of a window, but counts the part from its invisible outer edge.
    /// </summary>
    internal static (RECT dest, RECT source) Cut(Box at, Box clip, int width, int height, float k, int borderX = 0, int borderY = 0)
    {
        float l = Math.Max(at.X, clip.X), t = Math.Max(at.Y, clip.Y), r = Math.Min(at.Right, clip.Right), b = Math.Min(at.Bottom, clip.Bottom);
        if (r <= l || b <= t || at.W <= 0 || at.H <= 0) return default;
        int P(float v) => (int)MathF.Round(v * k);
        int S(float v, float start, float size, int full) => Math.Clamp((int)MathF.Round((v - start) / size * full), 0, full);
        return (new RECT(P(l), P(t), P(r), P(b)), new RECT(S(l, at.X, at.W, width) + borderX, S(t, at.Y, at.H, height) + borderY, S(r, at.X, at.W, width) + borderX, S(b, at.Y, at.H, height) + borderY));
    }

    // ---- its windows -------------------------------------------------------------------------------------------

    Ux ITouchTarget.TouchUx => View.Ux;
    void ITouchTarget.MouseMove(float x, float y) => View.Ux.Move(x, y);
    void ITouchTarget.MouseDown(float x, float y) => Down(x, y);
    void ITouchTarget.MouseUp(float x, float y) { View.Ux.Up(x, y); dirty = true; }
    void ITouchTarget.DragTo(float dx, float dy) { }
    void ITouchTarget.DragEnd(float dx, float dy, float v) => View.Ux.CancelPress();
    void ITouchTarget.Swipe(float dx, float dy) { }
    void ITouchTarget.TouchLifted() { View.Ux.Leave(); dirty = true; }

    void Down(float x, float y)
    {
        if (!panel.Contains(x, y)) { Close("a click beside it"); return; }
        View.Ux.Down(x, y); dirty = true;
    }

    /// <summary>Ctrl is held for something in the switcher: not when it's still down from the Ctrl+Alt+Tab that opened it, or a click would mark a window and an arrow change the desktop.</summary>
    bool Ctrl()
    {
        if (ctrlOpened && Win32.GetAsyncKeyState(0x11) >= 0) ctrlOpened = false;
        return !ctrlOpened && Win32.GetKeyState(0x11) < 0;
    }

    bool sent;   // the last key down was one of Isola's own

    /// <summary>The keyboard's: typing, the arrows, and Alt held or not (then the same keys come as Windows' "system" ones).</summary>
    internal nint? Typed(uint m, nint w, nint l, nint extra = 0)
    {
        // with the panel over it, all that's typed here is what the panel puts in (an emoji, a paste): the rest that
        // comes by, Alt and a letter or the Ctrl of Ctrl+1, was the panel's
        if (m is Win32.WM_KEYDOWN or 0x104) sent = extra == Win32.OwnButton;
        if (m is Win32.WM_KEYDOWN or 0x104 or Win32.WM_CHAR or 0x106 && !sent && KeysTaken()) return 0;
        switch (m)
        {
            case Win32.WM_KEYDOWN or 0x104 /*WM_SYSKEYDOWN*/:
                lastVk = (int)w;
                if (!open) return 0;
                if (w == 0x20 && ((long)l & 0x40000000) != 0) return 0;   // held: one mark, not a flicker of them
                if (w == 0x11) { if (((long)l & 0x40000000) == 0) { ctrlOpened = false; if (!sent) View.ControlHeld(true); } return 0; }
                if (w is 0x09 && !stays || w == 0x73 || w is 0x12 or 0x10 or 0x5B or 0x5C) return 0;   // Tab comes from the hook while Alt is held; Alt+F4 isn't for this
                View.Key(new PanelKey((int)w, Ctrl(), Win32.GetKeyState(0x10) < 0, null));
                if (!open) keys.Spent = (int)w;
                return 0;
            case Win32.WM_KEYUP or 0x105 /*WM_SYSKEYUP*/: if (w == 0x11) View.ControlHeld(false); return 0;
            case Win32.WM_CHAR or 0x106 /*WM_SYSCHAR*/:
                if (open && w >= 32 && w != 0x7f && !Win32.CtrlHeld()) View.Key(new PanelKey(lastVk, false, false, ((char)w).ToString()));
                return 0;
            case 0x112 /*WM_SYSCOMMAND*/: return 0;   // Alt's menu, and closing it
        }
        return null;
    }

    nint? Handle(nint h, uint m, nint w, nint l)
    {
        if (h == stage) return Typed(m, w, l, m is Win32.WM_KEYDOWN or 0x104 ? Win32.GetMessageExtraInfo() : 0);
        if (h != over && h != under) return null;
        float X() => Win32.LoWord(l) / k;
        float Y() => Win32.HiWord(l) / k;
        switch (m)
        {
            case Win32.WM_MOUSEACTIVATE: return 3 /*MA_NOACTIVATE*/;
            case Win32.WM_DPICHANGED: return 0;   // sized for its screen already; it never leaves it
            case Win32.WM_ERASEBKGND: return 1;
            case Win32.WM_SETCURSOR: return 1;
            case Win32.WM_MOUSEMOVE:
            {
                var tme = new TRACKMOUSEEVENT { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = Win32.TME_LEAVE, hwndTrack = h };
                Win32.TrackMouseEvent(ref tme);
                Win32.SetCursor(Win32.LoadCursorW(0, View.Ux.CursorAt(X(), Y()) switch { CursorKind.Hand => Win32.IDC_HAND, CursorKind.IBeam => Win32.IDC_IBEAM, _ => Win32.IDC_ARROW }));
                // a window appearing under a still pointer is told of a move too: that one points at nothing
                Win32.GetCursorPos(out var p);
                if (p.X == lastPointer.X && p.Y == lastPointer.Y) return 0;
                lastPointer = p; View.Ux.TouchMode = false;
                View.Ux.Move(X(), Y()); dirty = true;
                return 0;
            }
            case Win32.WM_MOUSELEAVE: View.Ux.Leave(); dirty = true; return 0;
            case Win32.WM_LBUTTONDOWN: Win32.SetCapture(h); Down(X(), Y()); return 0;
            case Win32.WM_LBUTTONUP: Win32.ReleaseCapture(); View.Ux.Up(X(), Y()); dirty = true; return 0;
            case 0x207 /*WM_MBUTTONDOWN*/: View.MiddleClick(panel, X(), Y()); return 0;
            case Win32.WM_MOUSEWHEEL:
            {
                POINT p = new(Win32.LoWord(l), Win32.HiWord(l)); Win32.ScreenToClient(h, ref p);
                View.Ux.WheelAt(p.X / k, p.Y / k, Win32.HiWord(w), false, clock.Now); dirty = true;
                return 0;
            }
            case Win32.WM_POINTERDOWN or Win32.WM_POINTERUPDATE or Win32.WM_POINTERUP:
            {
                uint id = (uint)(w & 0xFFFF);
                if (!Win32.GetPointerInfo(id, out var pi) || pi.pointerType == Win32.PT_MOUSE) return null;
                var p = pi.ptPixelLocation; Win32.ScreenToClient(h, ref p);
                float x = p.X / k, y = p.Y / k;
                if (m == Win32.WM_POINTERDOWN) { touchId = id; touch.Down(x, y, clock.Now); }
                else if (id == touchId && m == Win32.WM_POINTERUPDATE) touch.Move(x, y, clock.Now);
                else if (id == touchId) touch.Up(x, y, clock.Now);
                dirty = true;
                return 0;
            }
        }
        return null;
    }

    [UnmanagedCallersOnly]
    static nint Proc(nint h, uint m, nint w, nint l)
    {
        try { if (current is { } o && o.Handle(h, m, w, l) is nint r) return r; }
        catch (Exception ex) { Log.E("switch", $"switcher message 0x{m:X}", ex); }
        return Win32.DefWindowProcW(h, m, w, l);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)] record struct THUMBNAIL { public uint flags; public RECT dest, source; public byte opacity; public int visible, clientOnly; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [LibraryImport("dwmapi.dll")] private static partial int DwmRegisterThumbnail(nint dest, nint source, out nint thumb);
    [LibraryImport("dwmapi.dll")] private static partial int DwmUnregisterThumbnail(nint thumb);
    [LibraryImport("dwmapi.dll")] private static partial int DwmQueryThumbnailSourceSize(nint thumb, out SIZE size);
    [LibraryImport("dwmapi.dll")] private static partial int DwmUpdateThumbnailProperties(nint thumb, THUMBNAIL* p);
    [LibraryImport("imm32.dll")] private static partial nint ImmAssociateContext(nint h, nint context);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);
}
