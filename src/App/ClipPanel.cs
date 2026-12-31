using System.Numerics;
using System.Runtime.InteropServices;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Vortice.Mathematics;
using Box = Isola.Render.Box;

namespace Isola.App;

/// <summary>What the panel needs to know of the moment it's opened in.</summary>
/// <param name="Alone">whether the game in front has its screen to itself</param>
/// <param name="Drawn">it's a fullscreen OpenGL game, which draws past every other window (see <see cref="OverFullscreen"/>)</param>
/// <param name="Game">a game, or anything fullscreen: the keyboard is never taken from it</param>
/// <param name="Guarded">an anti-cheat is running with it: nothing is typed into it</param>
/// <param name="Raised">it runs as administrator: Windows keeps its keys from Isola, and Isola's from it</param>
public readonly record struct PanelMoment(ExclusiveScreen.Answer Alone, bool Drawn, bool Game, bool Guarded, bool Raised);

/// <summary>
/// The clipboard's history and the emoji in a small window at the pointer (or the text cursor), over whatever is there:
/// opened by its shortcuts, worked with the keyboard, gone once something is chosen. What it lists and what its keys do is
/// <see cref="ClipView"/>; this is where it goes, when it may, and the paste.
///
/// It never takes the keyboard from the window you're in (see <see cref="PanelKeys"/>), with three exceptions: that
/// window runs as administrator (Windows keeps its keys from Isola), the language is typed through Windows' own input
/// window (Chinese, Japanese, Korean), or the search field is clicked. Never over a game.
/// </summary>
public sealed unsafe partial class ClipPanel : ITouchTarget, IMoving, IDisposable
{
    readonly ClipboardHistory history; readonly ClipPins pins;
    readonly Func<Config> cfg;
    readonly IClock clock;
    public readonly ClipView View;
    public readonly PanelKeys Keys = new();
    /// <summary>What's going on in the window in front as the panel is asked for.</summary>
    public Func<nint, PanelMoment> Moment = _ => default;
    /// <summary>A game has the screen to itself now (asked again and again while the panel is over one).</summary>
    public Func<bool> ScreenTaken = () => false;
    /// <summary>The panel's window came or went (the fullscreen check leaves Isola's own out).</summary>
    public Action<nint, bool> Window = (_, _) => { };
    public Func<Color4> Accent = () => Col.Hex(0x7aa2ff);

    nint hwnd, target;
    Surface surface; SeaGlass glass; bool glassFailed;
    readonly Canvas canvas = new();
    readonly EmojiTiles tiles;
    /// <summary>Drawing the emoji not seen yet waits (a game is in front).</summary>
    public Func<bool> Hold { set => tiles.Hold = value; }
    readonly TouchInput touch; uint touchId;
    float k = 1; Box panel;             // the panel inside its window, in DIPs
    Vector2 from;                       // the corner it comes out of
    bool open, focused, game, solid;
    /// <summary>Whether a window is a game's (one in front, or known).</summary>
    public Func<nint, bool> IsGame = _ => false;
    bool changed; bool dirty { get => changed; set { if (value && !changed && open) frames.Asked(clock.Now); changed = value; } }
    double lastFrame, lastStep; long poll, leave;
    POINT lastPointer; int coverChecks;

    public bool Open => open;
    public bool Alive => hwnd != 0;
    public nint Hwnd => hwnd;
    /// <summary>The window it was opened from, which gets the paste.</summary>
    public nint Target => target;
    /// <summary>
    /// A window of Isola's that closes when the keyboard leaves it (the switcher, the open island). The keys picked out for the panel
    /// do there, also after a click in its search field: taking the keyboard closed what the paste was for.
    /// </summary>
    public Func<nint, bool> KeepsKeyboard = _ => false;
    /// <summary>A click beside it closed it: the window that was under the pointer.</summary>
    public Action<nint> Beside = _ => { };
    /// <summary>The capture's window, which sees to a click beside the panel itself; 0 when none is open.</summary>
    public Func<nint> Under = () => 0;
    /// <summary>The window it opens over: the one in front.</summary>
    public Func<nint> Front = Win32.GetForegroundWindow;
    /// <summary>Whether this window, the island's, has given the keyboard back to the one it had it from.</summary>
    public Func<nint, bool> HandedBack = _ => false;
    /// <summary>Where the pointer was when it opened.</summary>
    public POINT OpenedFrom { get; private set; }
    readonly ButtonWatch buttons = new();

    public ClipPanel(ClipboardHistory history, ClipPins pins, RecentGlyphs recent, Func<Config> cfg, IClock clock)
    {
        canvas.TextPicsKept = 200;   // symbols are drawn as emoji are, a screenful of them at once
        tiles = new EmojiTiles(Path.Combine(Paths.Home, "cache")) { Ready = () => Ui.Post(() => dirty = true) };
        this.history = history; this.pins = pins; this.cfg = cfg; this.clock = clock;
        touch = new(this);
        View = new ClipView(clock)
        {
            History = history, Pins = pins, Accent = () => Accent(), Hour24 = () => cfg().Use24Hour, Redraw = () => dirty = true,
            Covers = () => cfg().BlurSensitive, Recent = recent, Tiles = tiles, Tone = () => cfg().EmojiTone, SetTone = t => SetTone(t), Insert = Insert,
            Closed = () => Close("Esc"), Chosen = Choose, ChosenText = ChooseText, ReadPicture = Read, WantsKeyboard = TakeKeyboard,
            WindowsSettings = () => { Close("settings"); Services.Shell.Open("ms-settings:clipboard"); },
        };
        Keys.Pressed = key => { if (open) View.Key(key); };
        Keys.Control = on => { if (open) View.ControlHeld(on); };
        Keys.ShiftKey = on => { if (open) View.ShiftHeld(on); };
        history.Changed += () => dirty = true;
    }

    // ---- where it goes -----------------------------------------------------------------------------------------

    /// <summary>Room around the panel for its shadow, in DIPs.</summary>
    internal const float Margin = 22;

    /// <summary>
    /// The panel's box in screen pixels: under and to the right of <paramref name="at"/> as a menu opens, above it or to
    /// its left where there's no room, beside it where there's room neither above nor below (so it never covers what it
    /// was opened at), and always wholly on that screen, smaller if the screen is.
    /// </summary>
    /// <param name="work">the free area of the screen it opens on</param>
    /// <param name="at">what it opens at: the pointer (a point) or the text cursor (a line), in pixels</param>
    /// <param name="k">that screen's scale</param>
    internal static RECT Place(RECT work, RECT at, float k, float width, float height)
    {
        int gap = (int)MathF.Round(8 * k);
        int w = Math.Min((int)MathF.Round(width * k), work.Width - 2 * gap), h = Math.Min((int)MathF.Round(height * k), work.Height - 2 * gap);
        int x = at.Left + w + gap <= work.Right ? at.Left : at.Right - w;
        int below = at.Bottom + gap, above = at.Top - gap - h;
        int y;
        if (below + h + gap <= work.Bottom) y = below;
        else if (above >= work.Top + gap) y = above;
        else
        {
            y = at.Top - h / 3;
            int right = at.Right + gap, left = at.Left - gap - w;
            x = right + w + gap <= work.Right ? right : left >= work.Left + gap ? left : work.Right - at.Right > at.Left - work.Left ? work.Right - gap - w : work.Left + gap;
        }
        x = Math.Clamp(x, work.Left + gap, work.Right - gap - w);
        y = Math.Clamp(y, work.Top + gap, work.Bottom - gap - h);
        return new RECT(x, y, x + w, y + h);
    }

    /// <summary>
    /// Why it stays closed now, or null. A game with the screen to itself (Direct3D's exclusive fullscreen) freezes and
    /// drops to the desktop when any window goes over it, and one that can't be drawn over would have its keys taken by
    /// a panel nobody can see.
    /// </summary>
    internal static string Refuses(in PanelMoment m) =>
        m.Alone == ExclusiveScreen.Answer.Yes ? "a game has the screen to itself"
        : m.Alone == ExclusiveScreen.Answer.Unsure ? "a game may have the screen to itself"
        : m.Drawn ? "the game in front draws past everything else" : null;

    /// <summary>
    /// The keys that open it; none at all with the panel turned off, so Win+V and Win+. stay Windows'. Each half has one:
    /// its own shortcut, or Windows' in place of it.
    /// </summary>
    /// <param name="refused">Windows doesn't let Win+V be picked out: the shortcuts work then, or nothing would open it</param>
    internal static (string Clip, string Emoji, bool WinV, bool WinDot) KeysFor(Config c, bool refused = false) =>
        !c.ClipboardPanel ? ("", "", false, false)
        : (!c.ClipboardWinV || refused ? c.ClipboardHotkey : "", !c.EmojiWinDot || refused ? c.EmojiHotkey : "", c.ClipboardWinV, c.EmojiWinDot);

    /// <summary>
    /// What it opens at: the text cursor on whichever screen that is; where there's none, the bottom right corner of the
    /// pointer's screen, where Windows' own opens; or the pointer, if that was chosen.
    /// </summary>
    /// <param name="work">the free area of the pointer's screen</param>
    internal static RECT OpensAt(string choice, RECT? caret, POINT pointer, RECT work) =>
        choice == "pointer" ? new RECT(pointer.X, pointer.Y, pointer.X, pointer.Y)
        : caret ?? new RECT(work.Right, work.Bottom, work.Right, work.Bottom);

    public Action<int> SetTone = _ => { };

    /// <summary>A shortcut: opens it on its tab, or closes it when it's open there.</summary>
    public void Toggle(string tab)
    {
        if (open && View.Tab != tab) { View.Show(tab); return; }
        if (open) { Close("the shortcut again"); return; }
        Win32.EndMenu();   // Isola's own, whose keys would be the panel's now
        nint front = Front();
        var m = Moment(front);
        if (Refuses(m) is { } why) { Log.I("clip", "the panel stays closed: " + why); return; }
        Win32.GetCursorPos(out var p);
        lastPointer = OpenedFrom = p;
        nint mon = Win32.MonitorFromPoint(p, Win32.MONITOR_DEFAULTTONEAREST);
        // a game has no text cursor Windows knows of, and is left in peace
        RECT? caret = cfg().ClipboardAt == "pointer" || m.Game ? null : TextCursor.Find(front);
        var at = OpensAt(cfg().ClipboardAt, caret, p, Win32.MonitorRect(mon, work: true));
        // (a pixel to its left: one at the very end of a line that fills its screen is the next screen's first)
        if (caret != null) mon = Win32.MonitorFromPoint(new POINT(at.Left - 1, at.Top), Win32.MONITOR_DEFAULTTONEAREST);
        Log.D("clip", "opens at the " + (cfg().ClipboardAt == "pointer" ? "pointer" : caret != null ? "text cursor" : "corner: no text cursor"));
        ShowAt(tab, front, m, at, Win32.MonitorRect(mon, work: true), Win32.GetDpiForMonitor(mon, 0, out uint dpi, out _) == 0 ? dpi : 96);
    }

    void ShowAt(string tab, nint front, PanelMoment m, RECT at, RECT work, uint dpi)
    {
        if (hwnd != 0) Destroy();
        target = front; game = m.Game; solid = Solid(cfg(), IsGame(front), Win32.MonitorFromWindow(front, Win32.MONITOR_DEFAULTTONEAREST), Win32.MonitorFromRect(work, Win32.MONITOR_DEFAULTTONEAREST)); k = Math.Max(0.5f, dpi / 96f);
        View.CopyOnly = m.Guarded || m.Raised;
        View.Open(tab);
        var r = Place(work, at, k, ClipView.Width, ClipView.Height);
        int edge = (int)MathF.Round(Margin * k);
        Make();
        if (hwnd == 0) return;
        panel = new Box(edge / k, edge / k, r.Width / k, r.Height / k);
        from = new Vector2(Math.Clamp((at.Left - r.Left + edge) / k, panel.X, panel.Right), Math.Clamp((at.Top - r.Top + edge) / k, panel.Y, panel.Bottom));
        Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, r.Left - edge, r.Top - edge, r.Width + 2 * edge, r.Height + 2 * edge, Win32.SWP_NOACTIVATE);
        // never the island's device: with a song playing the island draws all along, and of two windows on one device the
        // second waits out most of a refresh, so scrolling here got every other one (see Gfx)
        surface = new Surface(hwnd, r.Width + 2 * edge, r.Height + 2 * edge) { Dpi = 96 * k, Lane = Device, Queue = SettingsWindow.FrameQueue };
        period = RefreshOf(hwnd);
        open = true; focused = false; leaving = false; coverChecks = 0;
        View.Ux.Forget("panel:");
        lastStep = clock.Now;
        Window(hwnd, true);
        Draw();   // drawn before it shows, so nothing empty flashes
        Win32.ShowWindow(hwnd, 4 /*SW_SHOWNOACTIVATE*/);
        buttons.Start();
        Keys.Open = true;
        if (!game && (m.Raised || Keys.Refused || Composes(front))) TakeKeyboard();
        Log.D("clip", $"{tab} panel over {Win32.ClassName(front)} at {dpi} dpi" + (View.CopyOnly ? ", copying only" : "") + (focused ? ", with the keyboard" : ""));
        Watch();
    }

    void Make()
    {
        nint inst = Win32.GetModuleHandleW(null);
        if (!registered)
            fixed (char* name = "Isola.Clipboard")
            {
                var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &Proc, hInstance = inst, lpszClassName = name, hCursor = Win32.LoadCursorW(0, Win32.IDC_ARROW) };
                Win32.RegisterClassExW(&wc);
                registered = true;
            }
        current = this;
        hwnd = Win32.CreateWindowExW(Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_TOPMOST | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE,
            "Isola.Clipboard", "Isola clipboard and emoji", Win32.WS_POPUP, 0, 0, 10, 10, 0, 0, inst, 0);
        if (hwnd == 0) { Log.W("clip", "the clipboard panel's window couldn't be made"); return; }
        // what's copied is private: like the island, it's left out of shared screens and recordings where that's chosen
        if (cfg().HideFromSharing) Win32.SetWindowDisplayAffinity(hwnd, RecordingControls.WDA_EXCLUDEFROMCAPTURE);
    }
    static bool registered; static ClipPanel current;

    /// <summary>The front window's keyboard is one that composes: Chinese, Japanese or Korean.</summary>
    static bool Composes(nint front) => ((long)Win32.GetKeyboardLayout(Win32.GetWindowThreadProcessId(front, out _)) & 0x3FF) is 0x04 or 0x11 or 0x12;

    void TakeKeyboard()
    {
        if (!open || focused || game || KeepsKeyboard(target) && !Keys.Refused) return;
        Win32.SetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE, Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE) & ~(nint)Win32.WS_EX_NOACTIVATE);
        Win32.SetForegroundWindow(hwnd);
        Win32.SetFocus(hwnd);
        if (Win32.GetForegroundWindow() != hwnd) { Log.D("clip", "Windows kept the keyboard"); return; }
        focused = true; Keys.Open = false;
    }

    // ---- while it's open ---------------------------------------------------------------------------------------

    /// <summary>The graphics device it draws on.</summary>
    internal static Gfx.Lane Device => Gfx.LaneFor(Gfx.Beside);

    const double Every = 0.03;

    /// <summary>
    /// Whether the window in front is still the one it's open over. The island may close under it and give the keyboard
    /// back to your window (a drag out of its shelf does that): the panel goes on there, and types there.
    /// </summary>
    internal static bool StillOver(nint fg, nint own, bool focused, ref nint target, Func<nint, bool> handedBack)
    {
        if (focused) return fg == own;
        if (fg == 0 || fg == own || fg == target) return true;
        if (!handedBack(target)) return false;
        target = fg;
        return true;
    }

    /// <summary>
    /// Closes it when you've moved on: a click beside it, another window in front. Windows tells a window that never has
    /// the focus of neither, so it's looked at, only while the panel is open.
    /// </summary>
    void Watch()
    {
        Ui.Cancel(ref poll);
        if (!open) return;
        poll = Ui.After(Every, () =>
        {
            poll = 0;
            if (!open) return;
            nint fg = Win32.GetForegroundWindow();
            if (!StillOver(fg, hwnd, focused, ref target, HandedBack)) { Close("another window came forward"); return; }
            if (buttons.Pressed())
            {
                Win32.GetCursorPos(out var p);
                // (an open capture closes it itself with the press it gets, and does nothing else with that one)
                if (Win32.WindowFromPoint(p) is var at && at != hwnd && at != Under()) { Close("a click beside it"); Beside(at); return; }
            }
            if (game && ScreenTaken()) { Close("the game took the screen"); return; }
            // a game or another always-on-top window put itself over it
            if (++coverChecks % 4 == 0 && Covered(hwnd)) Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
            Watch();
        });
    }

    /// <summary>A window over the panel that can be seen (Isola's own and Windows' click-through overlays aside).</summary>
    static bool Covered(nint h)
    {
        if (!Win32.GetWindowRect(h, out var me)) return false;
        int guard = 0;
        for (nint w = Win32.GetWindow(h, 3 /*GW_HWNDPREV*/); w != 0 && guard++ < 200; w = Win32.GetWindow(w, 3))
        {
            if (!Win32.IsWindowVisible(w) || Win32.IsCloaked(w) || (Win32.GetWindowLongPtr(w, Win32.GWL_EXSTYLE) & Win32.WS_EX_TRANSPARENT) != 0) continue;
            Win32.GetWindowThreadProcessId(w, out uint pid);
            if (pid == Environment.ProcessId || !Win32.GetWindowRect(w, out var r)) continue;
            if (r.Left < me.Right && r.Right > me.Left && r.Top < me.Bottom && r.Bottom > me.Top) return true;
        }
        return false;
    }

    public void Dispose() { Close("Isola is closing", now: true); Keys.Dispose(); tiles.Dispose(); }

    /// <summary>The screens changed, or the island is closing.</summary>
    public void Close(string why, bool now = false)
    {
        if (open)
        {
            Log.D("clip", "panel closed: " + why);
            open = false; Keys.Open = false; leaving = true;
            Ui.Cancel(ref poll);
            if (focused) { focused = false; if (Win32.GetForegroundWindow() == hwnd && Win32.IsWindow(target)) Win32.SetForegroundWindow(target); }
            View.Settle();
            dirty = true;
        }
        if (hwnd != 0 && (now || !Animated)) Destroy();
        else if (hwnd != 0) { Ui.Cancel(ref leave); leave = Ui.After(0.4, () => { leave = 0; if (!open) Destroy(); }); }   // whatever holds up its last frames
    }
    bool leaving;
    bool Animated => !cfg().ReduceMotion && !(game && !cfg().AnimateOverGames);

    void Destroy()
    {
        Ui.Cancel(ref leave); Ui.Cancel(ref poll);
        nint h = hwnd; hwnd = 0; leaving = false;
        // someone who opens the emoji will again: the ones not seen yet are drawn meanwhile, for this screen's scale
        if (h != 0) { tiles.Rest(); if (View.EmojiSeen) tiles.Fill(k, View.EveryEmoji()); }
        glass?.Dispose(); glass = null;
        frames.Say();
        surface?.Dispose(); surface = null;
        if (h != 0) { Window(h, false); Win32.DestroyWindow(h); }
    }

    // ---- choosing ----------------------------------------------------------------------------------------------

    /// <summary>Puts what was chosen on the clipboard, and pastes it; <paramref name="stay"/>: the panel stays for the next one.</summary>
    void Choose(ClipItem item, PinnedClip pin, ClipUse how, bool stay) =>
        Next(then => { if (how == ClipUse.Plain && item.Kind == "text") then(history.CopyPlain(item.Text)); else history.Copy(item, pin, then); },
            item.Kind is "text" or "image" ? "Couldn't copy it. Try again" : "Windows can't put this one back", how, stay);

    /// <summary>The words in a picture, off the island's thread; from the whole of it when only a small copy is kept here.</summary>
    static void Read(ClipItem i, Action<string> done) => ClipForms.WordsIn(i).ContinueWith(t => Ui.Post(() => done(t.Result)));

    /// <summary>Several clips together, or one in another form: words nobody copied, so neither history keeps them.</summary>
    void ChooseText(string text, ClipUse how) => Next(then => then(history.CopyPlain(text)), "Couldn't copy it. Try again", how, false);

    readonly PasteLine line = new((s, then) => Ui.After(s, then));
    void Next(Action<Action<bool>> copy, string not, ClipUse how, bool stay)
    {
        if (open) line.Ask(done => { if (open) Give(copy, not, how, stay, done); else done(); });
    }

    void Give(Action<Action<bool>> copy, string not, ClipUse how, bool stay, Action done)
    {
        // a huge picture takes a moment to open: said, so a click isn't taken for lost
        long slow = Ui.After(0.25, () => { if (open) View.Say("Opening the picture", 10); });
        copy(ok =>
        {
            Ui.Cancel(ref slow);
            if (open) Given(ok, not, how, stay, done); else done();   // closed meanwhile: it isn't pasted into whatever is there now
        });
    }

    void Given(bool copied, string not, ClipUse how, bool stay, Action done)
    {
        if (!copied) { View.Say(not, 3); done(); return; }
        if (how == ClipUse.Copy || View.CopyOnly)
        {
            // its keys are everyone's again at once: Ctrl+V right after is the paste, not the panel's
            View.Say(View.CopyOnly ? "Copied. Press Ctrl+V to paste it" : "Copied");
            Keys.Open = false;
            Ui.After(View.CopyOnly ? 1.1 : 0.5, () => Close("copied"));
            done();
            return;
        }
        nint to = target; bool wasFocused = focused;
        if (!stay) { Close("pasting"); Paste(to, clock.Now, wasFocused, false, done); return; }
        if (wasFocused) LendKeyboard();
        Paste(to, clock.Now, false, true, () => { if (wasFocused) Ui.After(PasteLine.Between, TakeKeyboard); done(); });
    }

    /// <summary>The panel that has the keyboard gives it back for a paste, and stays.</summary>
    void LendKeyboard()
    {
        focused = false; Keys.Open = true;
        Win32.SetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE, Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE) | (nint)Win32.WS_EX_NOACTIVATE);
        Win32.SetForegroundWindow(target);
    }

    /// <summary>
    /// An emoji or symbol: typed where you were, so the clipboard keeps what it has. Staying open needs the keyboard to
    /// have stayed there; the panel that had to take it gives it back first, and closes.
    /// </summary>
    void Insert(string text, ClipUse how, bool stay)
    {
        if (!open) return;
        if (how == ClipUse.Copy || View.CopyOnly)
        {
            if (!history.CopyText(text)) { View.Say("Couldn't copy it. Try again", 3); return; }
            View.Say(View.CopyOnly ? "Copied. Press Ctrl+V to paste it" : "Copied");
            Keys.Open = false;
            Ui.After(View.CopyOnly ? 1.1 : 0.5, () => Close("copied"));
            return;
        }
        if (stay && !focused)
        {
            if (Win32.GetForegroundWindow() == target) PanelKeys.SendText(text, again: true, target);
            return;
        }
        nint to = target; bool wasFocused = focused;
        Close("inserting");
        Type(to, text, clock.Now, wasFocused);
    }

    void Type(nint to, string text, double since, bool waitForEnter)
    {
        if (Win32.GetForegroundWindow() == to && !(waitForEnter && Win32.GetAsyncKeyState(0x0D) < 0)) { PanelKeys.SendText(text, again: false, to); return; }
        if (clock.Now - since > 1) { Log.I("clip", "not inserted: another window came forward"); return; }
        Ui.After(0.01, () => Type(to, text, since, waitForEnter));
    }

    /// <summary>Pastes into the window it was opened from, once that's in front. Never into another window.</summary>
    void Paste(nint to, double since, bool waitForEnter, bool stay, Action done) =>
        PasteWhen(() => Win32.GetForegroundWindow() == to, () => waitForEnter && Win32.GetAsyncKeyState(0x0D) < 0, () => clock.Now - since, (s, then) => Ui.After(s, then), waited =>
        {
            var keys = PasteKeys.For(PasteKeys.ShiftInsert(Win32.ClassName(to)), vk => Win32.GetAsyncKeyState(vk) < 0, again: stay);
            PanelKeys.Send(CollectionsMarshal.AsSpan(keys));
            Log.D("clip", $"pasted into {Win32.ClassName(to)} after {waited * 1000:0} ms{(stay ? ", and stays" : "")}");
            done();
        }, why => { Log.I("clip", "not pasted: " + why); done(); });

    /// <summary>
    /// The paste goes out once the window it's for is in front (with the panel's own Enter let go, when the panel had the
    /// keyboard: the window would get the rest of that press). The clipboard is ready by then: each way of filling it has
    /// filled it when it returns, Windows' history too. (Waiting to see it change held up every paste of what was on it
    /// already, which changes nothing, for a quarter of a second.)
    /// </summary>
    internal static void PasteWhen(Func<bool> there, Func<bool> enterHeld, Func<double> waited, Action<double, Action> after, Action<double> send, Action<string> not)
    {
        double w = waited(); bool front = there();
        if (front && !enterHeld()) send(w);
        else if (w > 1) not(front ? "Enter is still held" : "another window came forward");
        else after(0.01, () => PasteWhen(there, enterHeld, waited, after, send, not));
    }

    // ---- frames ------------------------------------------------------------------------------------------------

    bool Moving => hwnd != 0 && (dirty || leaving || View.Ux.Step(0));
    /// <summary>Its vsync signal while something in it moves, for the main loop to wait on; 0 when it's still.</summary>
    public nint FrameWait => Moving && surface != null ? surface.FrameWaitHandle : 0;
    readonly ScreenPace pace = new();
    public void VsyncTaken() => pace.Ready();
    public bool PresentWaits => surface?.PresentWaits == true;
    public bool WaitForScreenRefresh() { if (surface?.WaitForScreenRefresh() != true) return false; pace.Refreshed(clock.Now); return true; }
    /// <summary>One refresh of a window's screen, in seconds (0: not known).</summary>
    public Func<nint, double> RefreshOf = _ => 0;
    double period; readonly FrameLog frames = new("clipboard panel");

    /// <summary>When the main loop must wake for it: the caret's blink (never over a game, where every frame drawn can flicker a G-Sync screen), a skeleton, something said going away.</summary>
    public double NextWake()
    {
        if (hwnd == 0 || !open) return leaving ? 0.002 : double.PositiveInfinity;
        if (Moving) return 0.002;
        double now = clock.Now, w = View.SaidUntil - now;
        if (canvas.LoaderDrawn) w = Math.Min(w, lastFrame + 1 / 30.0 - now);
        if (!game) w = Math.Min(w, lastFrame + 0.5 - now);
        return Math.Max(0, w);
    }

    public void Tick()
    {
        if (hwnd == 0) return;
        double now = clock.Now;
        bool due = open && (!game && now - lastFrame >= 0.5 || now >= View.SaidUntil || canvas.LoaderDrawn && now - lastFrame >= 1 / 30.0);
        if (!Moving && !due) { lastStep = now; frames.Still(now); return; }
        if (!pace.May(now, () => surface.Ready)) return;   // not this refresh yet
        View.Ux.Step(Math.Clamp(now - lastStep, 0, 0.05));
        lastStep = now;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        Draw();
        frames.Drew(now, period, System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        if (leaving && View.Ux.AnimValue("panel:in") < 0.02f) Destroy();
    }

    void Draw()
    {
        lastFrame = clock.Now; dirty = false;
        var ctx = surface.Begin();
        canvas.Begin(ctx);
        canvas.Mono = cfg().Theme == "ink";
        try { Render(canvas, panel); }
        catch (Exception ex) { Log.E("clip", "drawing the panel failed", ex); }
        finally { surface.End(); }
    }

    /// <summary>
    /// No frosted glass, for this panel and the window switcher: a game is under it, on the same screen, and that wasn't
    /// turned on (<see cref="Config.GlassOverGames"/>). On another screen Windows has no more to do for the game.
    /// </summary>
    internal static bool Solid(Config c, bool game, nint gameOn, nint on) => game && !c.GlassOverGames && gameOn == on;

    /// <summary>Out quicker than in, and both quick: it's opened many times a day.</summary>
    internal static readonly SpringSpec In = new(0.17, 1), Out = new(0.11, 1);

    internal void Render(Canvas c, Box b)
    {
        bool anim = Animated;
        float a = Math.Clamp(View.Ux.AnimFrom("panel:in", anim ? 0 : 1, leaving ? 0 : 1, leaving ? Out : In), 0, 1);
        if (!anim) a = leaving ? 0 : 1;
        // see-through whatever the island's theme is, as Settings is
        bool see = !solid && SeaGlass.Effects() && !glassFailed && hwnd != 0;
        if (see && glass == null) { glass = SeaGlass.For(hwnd); glassFailed = glass == null; see = glass != null; }
        float s = 0.97f + 0.03f * a;
        var was = c.Transform;
        c.Transform = Matrix3x2.CreateScale(s, s, from) * was;
        if (!see) c.DropShadow(10, Col.Black.A(0.5f * a), 5, () => c.Fill(b, Col.Black, ClipView.Radius));
        c.Push(null, a);
        View.Draw(c, b, see, anim);
        c.Pop();
        c.Transform = was;
        // the glass is scaled with it: under a still pane, the panel's edges showed the blur past them as it came in
        if (glass != null)
        {
            var tl = Vector2.Transform(new Vector2(b.X, b.Y), Matrix3x2.CreateScale(s, s, from));
            glass.Place(tl.X * k + 0.5f, tl.Y * k + 0.5f, b.W * s * k - 1, b.H * s * k - 1, ClipView.Radius * s * k - 0.5f, see ? a : 0);
        }
    }

    // ---- its window --------------------------------------------------------------------------------------------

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
        // the rim the shadow falls on is the panel's window but not the panel
        if (!panel.Contains(x, y)) { Close("a click beside it"); return; }
        View.Ux.Down(x, y); dirty = true;
    }

    nint? Handle(uint m, nint w, nint l)
    {
        float X() => Win32.LoWord(l) / k;
        float Y() => Win32.HiWord(l) / k;
        switch (m)
        {
            case Win32.WM_MOUSEACTIVATE: return focused ? null : 3 /*MA_NOACTIVATE*/;
            case Win32.WM_DPICHANGED: return 0;   // sized for its screen already; it never leaves it
            case Win32.WM_ERASEBKGND: return 1;
            case Win32.WM_SETCURSOR: return 1;
            case Win32.WM_MOUSEMOVE:
            {
                var tme = new TRACKMOUSEEVENT { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = Win32.TME_LEAVE, hwndTrack = hwnd };
                Win32.TrackMouseEvent(ref tme);
                Win32.SetCursor(Win32.LoadCursorW(0, View.Ux.CursorAt(X(), Y()) switch { CursorKind.Hand => Win32.IDC_HAND, CursorKind.IBeam => Win32.IDC_IBEAM, _ => Win32.IDC_ARROW }));
                // a window appearing under a still pointer is told of a move too: that one selects nothing
                Win32.GetCursorPos(out var p);
                if (p.X == lastPointer.X && p.Y == lastPointer.Y) return 0;
                lastPointer = p; View.Ux.TouchMode = false;
                View.PointerMoved(X(), Y());
                return 0;
            }
            case Win32.WM_MOUSELEAVE: View.Ux.Leave(); dirty = true; return 0;
            case Win32.WM_LBUTTONDOWN: Win32.SetCapture(hwnd); Down(X(), Y()); return 0;
            case Win32.WM_LBUTTONUP: Win32.ReleaseCapture(); View.Ux.Up(X(), Y()); dirty = true; return 0;
            case Win32.WM_MOUSEWHEEL:
            {
                POINT p = new(Win32.LoWord(l), Win32.HiWord(l)); Win32.ScreenToClient(hwnd, ref p);
                View.Ux.WheelAt(p.X / k, p.Y / k, Win32.HiWord(w), false, clock.Now); dirty = true;
                return 0;
            }
            case Win32.WM_POINTERDOWN or Win32.WM_POINTERUPDATE or Win32.WM_POINTERUP:
            {
                uint id = (uint)(w & 0xFFFF);
                if (!Win32.GetPointerInfo(id, out var pi) || pi.pointerType == Win32.PT_MOUSE) return null;
                var p = pi.ptPixelLocation; Win32.ScreenToClient(hwnd, ref p);
                float x = p.X / k, y = p.Y / k;
                if (m == Win32.WM_POINTERDOWN) { touchId = id; touch.Down(x, y, clock.Now); }
                else if (id == touchId && m == Win32.WM_POINTERUPDATE) touch.Move(x, y, clock.Now);
                else if (id == touchId) touch.Up(x, y, clock.Now);
                dirty = true;
                return 0;
            }
            case Win32.WM_KEYDOWN when focused:
                if (w == 0x11) { View.ControlHeld(true); return 0; }
                if (w == 0x10) { View.ShiftHeld(true); return 0; }
                View.Key(new PanelKey((int)w, Win32.CtrlHeld(), Win32.GetKeyState(0x10) < 0, null));
                if (!open) Keys.Spent = (int)w;
                return 0;
            case Win32.WM_KEYUP when focused: if (w == 0x11) View.ControlHeld(false); if (w == 0x10) View.ShiftHeld(false); return 0;
            case Win32.WM_CHAR when focused: if (w >= 32 && w != 0x7f && !Win32.CtrlHeld()) View.Key(new PanelKey(0, false, false, ((char)w).ToString())); return 0;
        }
        return null;
    }

    [UnmanagedCallersOnly]
    static nint Proc(nint h, uint m, nint w, nint l)
    {
        try { if (current is { } o && o.hwnd == h && o.Handle(m, w, l) is nint r) return r; }
        catch (Exception ex) { Log.E("clip", $"panel message 0x{m:X}", ex); }
        return Win32.DefWindowProcW(h, m, w, l);
    }
}

/// <summary>Where the text cursor is on screen, for the panel to open at it. Null when nothing is being typed in.</summary>
public static unsafe partial class TextCursor
{
    [StructLayout(LayoutKind.Sequential)]
    struct GUITHREADINFO { public int cbSize; public uint flags; public nint active, focus, capture, menuOwner, moveSize, caret; public RECT rcCaret; }

    /// <summary>
    /// The caret Windows itself keeps, or the one the app describes to screen readers (browsers and Office draw their
    /// own), or failing both, what UI Automation says. Null where none does. An app that doesn't answer isn't waited for.
    /// </summary>
    /// <param name="deep">ask UI Automation too: fine once, but an app asked again and again does more work for it</param>
    public static RECT? Find(nint front, bool deep = true)
    {
        try
        {
            uint thread = Win32.GetWindowThreadProcessId(front, out uint pid);
            var g = new GUITHREADINFO { cbSize = sizeof(GUITHREADINFO) };
            if (!GetGUIThreadInfo(thread, &g)) return null;
            if (g.caret != 0 && g.rcCaret.Bottom > g.rcCaret.Top)
            {
                POINT a = new(g.rcCaret.Left, g.rcCaret.Top), b = new(g.rcCaret.Right, g.rcCaret.Bottom);
                Win32.ClientToScreen(g.caret, ref a); Win32.ClientToScreen(g.caret, ref b);
                // an app that doesn't know about this screen's scale answers in its own pixels
                LogicalToPhysicalPointForPerMonitorDPI(g.caret, ref a); LogicalToPhysicalPointForPerMonitorDPI(g.caret, ref b);
                return Seen(new RECT(a.X, a.Y, b.X, b.Y), g.caret);
            }
            // Isola's own draw theirs too (its folder window doesn't); asked as the others are, they'd have to answer on this thread, which waits
            if (pid == Environment.ProcessId) return Own(front);
            nint focus = g.focus != 0 ? g.focus : front;
            string kind = Win32.ClassName(front);
            RECT? got = null;
            var t = new Thread(() =>
            {
                CoInitializeEx(0, 0);
                try { got = Described(focus, shownOnly: !deep) is { } d && Seen(d, focus) != null ? d : deep && CaretReader.Asks(kind) ? CaretReader.Read() : null; }
                catch (Exception ex) { Log.D("clip", "no text cursor: " + ex.Message); }
                finally { CoUninitialize(); }
            }) { IsBackground = true, Name = "text cursor" };
            t.Start();
            return t.Join(250) && got is { } r ? Seen(r, front) : null;
        }
        catch (Exception ex) { Log.D("clip", "no text cursor: " + ex.Message); return null; }
    }

    /// <summary>The text cursor in one of Isola's own windows, null where there's none.</summary>
    public static Func<nint, RECT?> Own = _ => null;

    /// <summary>A place in a window's own drawing, on the screen.</summary>
    /// <param name="b">in DIPs, from the window's top left</param>
    public static RECT OnScreen(nint window, Box b, float scale)
    {
        POINT o = default; Win32.ClientToScreen(window, ref o);
        int x = o.X + (int)MathF.Round(b.X * scale), y = o.Y + (int)MathF.Round(b.Y * scale);
        return new RECT(x, y, x + 1, y + Math.Max(1, (int)MathF.Round(b.H * scale)));
    }

    /// <summary>Only one that can be seen: on a screen, and in its window (scrolled out of sight, it's still told of, above or below).</summary>
    static RECT? Seen(RECT r, nint window) =>
        Win32.GetWindowRect(Win32.GetAncestor(window, 2 /*GA_ROOT*/), out var w) && Sensible(r, w) && MonitorFromPointNull(new POINT(r.Left, r.Top)) != 0 ? r : null;
    internal static bool Sensible(RECT caret, RECT window) =>
        caret.Height is > 0 and < 400 && caret.Left >= window.Left && caret.Left <= window.Right && caret.Bottom > window.Top && caret.Top < window.Bottom;
    static nint MonitorFromPointNull(POINT p) => Win32.MonitorFromPoint(p, 0);

    [StructLayout(LayoutKind.Sequential)] struct Variant { public ushort Type, R1, R2, R3; public nint Value, Rest; }

    /// <param name="shownOnly">not one that's hidden: a browser goes on telling where the cursor was after its box was left</param>
    static RECT? Described(nint window, bool shownOnly = false)
    {
        nint acc = 0;
        try
        {
            if (AccessibleObjectFromWindow(window, 0xFFFFFFF8 /*OBJID_CARET*/, new Guid("618736E0-3C3D-11CF-810C-00AA00389B71"), out acc) != 0 || acc == 0) return null;
            int x, y, w, h; Variant self = new() { Type = 3 /*VT_I4: itself*/ };
            if (shownOnly)
            {
                Variant state = default;   // IAccessible::get_accState
                if (((delegate* unmanaged<nint, Variant*, Variant*, int>)(*(void***)acc)[14])(acc, &self, &state) == 0 && state.Type == 3 && ((long)state.Value & 0x8000 /*invisible*/) != 0) return null;
            }
            // IAccessible::accLocation
            if (((delegate* unmanaged<nint, int*, int*, int*, int*, Variant*, int>)(*(void***)acc)[22])(acc, &x, &y, &w, &h, &self) != 0 || h <= 0) return null;
            return new RECT(x, y, x + Math.Max(1, w), y + h);
        }
        finally { if (acc != 0) Marshal.Release(acc); }
    }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetGUIThreadInfo(uint thread, GUITHREADINFO* info);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool LogicalToPhysicalPointForPerMonitorDPI(nint h, ref POINT p);
    [LibraryImport("oleacc.dll")] private static partial int AccessibleObjectFromWindow(nint h, uint id, in Guid iid, out nint obj);
    [LibraryImport("ole32.dll")] private static partial int CoInitializeEx(nint reserved, uint how);
    [LibraryImport("ole32.dll")] private static partial void CoUninitialize();
}

/// <summary>
/// One paste at a time, in the order asked: a window reads the clipboard a moment after it's told to paste, so what the
/// next one puts there has to wait for it, or a quick second click would be pasted twice and the first not at all.
/// </summary>
/// <param name="after">runs something after this many seconds</param>
internal sealed class PasteLine(Action<double, Action> after)
{
    /// <summary>Between two pastes: enough for the slow to read it, and still eight a second.</summary>
    internal const double Between = 0.12;
    /// <summary>More waiting than this and clicks are let go: they'd go on being pasted long after the last one.</summary>
    internal const int Most = 5;
    readonly Queue<Action<Action>> line = new();
    bool busy;

    /// <summary>Its turn comes with something to call when it's done.</summary>
    public void Ask(Action<Action> paste) { if (line.Count >= Most) return; line.Enqueue(paste); Go(); }

    void Go()
    {
        if (busy || !line.TryDequeue(out var paste)) return;
        busy = true;
        paste(() => after(Between, () => { busy = false; Go(); }));
    }
}
