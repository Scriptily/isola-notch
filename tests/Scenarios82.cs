using System.Reflection;
using Isola.App;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using Box = Isola.Render.Box;

namespace Isola.Tests;

/// <summary>The window switcher: which Alt+Tabs are its own, the list and its order, its keys, where things go.</summary>
public static partial class Scenarios
{
    /// <summary>The keyboard's hook with keys pressed by hand: what's kept from everyone else, and what the switcher is told.</summary>
    sealed class AltTabRig
    {
        public readonly PanelKeys Keys = new();
        public readonly List<string> Told = new();
        public readonly HashSet<int> Down = new();
        public int Masks; public long Now = 1000; public bool Late;
        readonly List<Action> waiting = new();
        public SwitchAsk Asked;
        public AltTabRig(bool on = true)
        {
            Keys.IsDown = vk => Down.Contains(vk) || vk == 0x10 && Down.Contains(0xA0) || vk == 0x11 && Down.Contains(0xA2) || vk == 0x12 && Down.Contains(0xA4);
            Keys.TextOf = (_, _, _, _, _) => "x"; Keys.Mask = () => Masks++;
            Keys.Post = a => { if (Late) waiting.Add(a); else a(); };
            // (without a real hook: the field, not the setting)
            typeof(SwitchKeys).GetField("on", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(Keys.Switch, on);
            Keys.Switch.Began = a => { Asked = a; Told.Add("began" + (a.Back ? " back" : "") + (a.Other ? " other" : "") + (a.Stays ? " stays" : "") + (a.App ? " app" : "")); };
            Keys.Switch.Spaced = again => Told.Add("space" + (again ? " held" : "")); Keys.Switch.Apped = (b, again) => Told.Add("app" + (b ? " back" : "") + (again ? " held" : ""));
            Keys.Switch.Stepped = (b, again) => Told.Add("step" + (b ? " back" : "") + (again ? " held" : ""));
            Keys.Switch.Released = () => Told.Add("released"); Keys.Switch.Cancelled = () => Told.Add("esc");
        }
        /// <summary>True when the key was kept.</summary>
        public bool Press(int vk, int scan = 0) { Now += 5; bool k = Keys.OnKey(vk, scan, true, 0, Now); if (!k || vk is 0xA4 or 0xA0 or 0xA2 or 0x5B) Down.Add(vk); return k; }
        public bool Release(int vk) { Now += 5; bool k = Keys.OnKey(vk, 0, false, 0, Now); Down.Remove(vk); return k; }
        public void Answer() { foreach (var a in waiting.ToList()) a(); waiting.Clear(); }
        public string Take() { string s = string.Join(", ", Told); Told.Clear(); return s; }
        public void SetUp(bool up) => typeof(SwitchKeys).GetField("up", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(Keys.Switch, up);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(nint h, out uint key, out byte alpha, out uint flags);
    const int kAlt = 0xA4, kTab = 0x09, kShift = 0xA0, kCtrl = 0xA2, kWin = 0x5B, kEsc = 0x1B;

    [Scenario("Alt+Tab for the window switcher: Tab is kept and its release with it, Alt never is, Shift goes back, a held Tab says so, Esc cancels, and Win and Ctrl ask for the other list and for one that stays")]
    public static void SwitchKeysTaken()
    {
        var r = new AltTabRig();
        False(r.Press(kTab), "Tab alone is anyone's"); r.Release(kTab); Eq("", r.Take(), "and the switcher hears nothing");
        False(r.Press(kAlt), "Alt goes on"); True(r.Press(kTab), "Tab is kept"); Eq(1, r.Masks, "with a key that does nothing sent, so Alt opens no menu");
        Eq("began", r.Take(), "opened");
        True(r.Press(kTab), "held down"); Eq("step held", r.Take(), "it goes on, as a held key");
        True(r.Release(kTab), "its release is kept too: no app sees half a key");
        True(r.Press(kTab), "again"); Eq("step", r.Take(), "a step"); r.Release(kTab);
        False(r.Press(kShift), "Shift goes on"); r.Press(kTab); Eq("step back", r.Take(), "back with Shift"); r.Release(kTab); r.Release(kShift);
        Eq(2, r.Masks, "and Windows sees a key between Alt+Shift, which alone changes the keyboard's language");
        False(r.Release(kAlt), "Alt's release is never kept: it would stay down for everyone"); Eq("released", r.Take(), "goes there");
        False(r.Press(kTab), "and Tab is anyone's again"); r.Release(kTab); Eq("", r.Take(), "nothing more");

        r.Press(kAlt); r.Press(kTab); r.Take(); True(r.Press(kEsc), "Esc is kept: Alt+Esc is Windows' too"); True(r.Release(kEsc), "and its release"); Eq("esc", r.Take(), "told");
        r.Keys.Switch.Ended(r.Asked.Round); r.Release(kTab); False(r.Release(kAlt), "Alt goes on"); Eq("", r.Take(), "with nowhere to go");
        False(r.Press(kEsc), "and Esc is anyone's"); r.Release(kEsc);

        r.Press(kShift); r.Press(kAlt); r.Press(kTab); Eq("began back", r.Take(), "Alt+Shift+Tab starts from the end"); r.Release(kTab); r.Release(kAlt); r.Release(kShift); r.Take();
        r.Press(kWin); r.Press(kAlt); r.Press(kTab); Eq("began other", r.Take(), "Win+Alt+Tab"); r.Release(kTab); r.Release(kAlt); r.Release(kWin); r.Take();
        r.Press(kCtrl); r.Press(kAlt); r.Press(kTab); r.Press(kTab); Eq("began stays, step held", r.Take(), "Ctrl+Alt+Tab, once however long it's held"); r.SetUp(true);
        r.Release(kTab); r.Release(kAlt); r.Release(kCtrl); Eq("", r.Take(), "letting go goes nowhere");
        False(r.Press(kTab), "open with nothing held, its keys come to its own window"); r.Release(kTab);
        True(r.Press(kEsc), "but not Esc: it closes it, and the rest of the press would end a fullscreen video behind"); Eq("esc", r.Take(), "told"); r.SetUp(false); True(r.Press(kEsc), "held on after it closed: nobody's"); Eq("", r.Take(), "and not a second one"); True(r.Release(kEsc), "nor its release"); False(r.Press(kEsc), "the next is anyone's"); r.Release(kEsc);
        r.SetUp(true); var panel = typeof(PanelKeys).GetField("open", BindingFlags.NonPublic | BindingFlags.Instance); int to = 0; r.Keys.Pressed = k => to = k.Vk; panel.SetValue(r.Keys, true); True(r.Press(kEsc), "with the clipboard panel over it"); r.Release(kEsc); Eq("", r.Take(), "it isn't the switcher's"); Eq(kEsc, to, "but the panel's"); panel.SetValue(r.Keys, false);
        r.SetUp(true); r.Press(kCtrl); False(r.Press(kEsc), "Ctrl+Esc is Start's"); r.Release(kEsc); r.Release(kCtrl); r.Take();
        r.SetUp(false); r.Press(kAlt); r.Press(kTab); r.Release(kTab); r.Take(); r.Press(0x20); Eq("space", r.Take(), "Space marks"); r.Press(0x20); Eq("space held", r.Take(), "held"); r.Release(kAlt); r.Down.Remove(0x20);
        r.Press(kAlt); r.Press(kTab); r.Release(kTab); r.Take(); r.Press(0x20); Eq("space", r.Take(), "its release never came: the next is a new one all the same"); r.Release(0x20); r.Release(kAlt); r.SetUp(true); r.Take();
        False(r.Press('3'), "a number comes to its window"); r.SetUp(false); r.Keys.Spent = '3'; True(r.Press('3'), "which it closed: held, it isn't typed into the next"); False(r.Release('3'), "its release goes on, Windows saw it go down"); False(r.Press('3'), "and it's a number again"); r.Release('3'); r.SetUp(true); r.Take();
        r.Press(kAlt); True(r.Press(kTab), "Alt+Tab over it"); Eq("step", r.Take(), "steps"); r.Release(kTab); r.Release(kAlt); Eq("", r.Take(), "and it still stays");
    }

    [Scenario("Ctrl pressed once the window switcher is open by Alt+Tab doesn't make it stay: letting go of Alt goes there, whatever Ctrl does; only Ctrl held as it opens does")]
    public static void SwitchKeysCtrlLater()
    {
        var r = new AltTabRig { Late = true };
        void Open() { r.Press(kAlt); r.Press(kTab); r.Release(kTab); r.Answer(); Eq("began", r.Take(), "Alt+Tab"); }
        void Closed() { r.SetUp(false); r.Keys.Switch.Ended(r.Asked.Round); r.Answer(); r.Take(); }
        Open(); False(r.Press(kCtrl), "Ctrl goes on"); r.Press(kCtrl); False(r.Release(kAlt), "and so does Alt let go"); r.Answer(); Eq("released", r.Take(), "Ctrl still down: it goes there"); False(r.Keys.Switch.Holding, "and it's over"); r.Release(kCtrl); r.Answer(); Eq("", r.Take(), "letting go of Ctrl is nothing"); Closed();
        Open(); r.Press(kCtrl); r.Press(kTab); r.Release(kTab); r.Release(kCtrl); r.Answer(); Eq("step", r.Take(), "Ctrl+Tab in it is a step"); r.Release(kAlt); r.Answer(); Eq("released", r.Take(), "and then it goes there"); Closed();
        r.Press(kCtrl); r.Press(kAlt); r.Press(kTab); r.Release(kTab); r.Release(kAlt); r.Release(kCtrl); r.Answer(); Eq("began stays", r.Take(), "Ctrl+Alt+Tab stays"); Closed();
        Open(); r.Press(kCtrl); r.Press(0x27); r.Release(0x27); r.Release(kAlt); r.Answer(); Eq("released", r.Take(), "Ctrl and an arrow was another desktop: letting go goes there"); r.Release(kCtrl); Closed();
        Open(); r.Press(kCtrl); r.Release(kCtrl); r.Release(kAlt); r.Answer(); Eq("released", r.Take(), "Ctrl let go before Alt"); Closed();
        r.Press(kAlt); r.Press(kTab); r.Answer(); Eq("began", r.Take(), "and the next one is a new one");
    }

    [Scenario("the window switcher with Alt+Tab staying open: letting go goes nowhere and Tab goes on in the same one, Ctrl+Alt+Tab is the one held, Alt+` is held either way, and swapped back it's all as before")]
    public static void SwitchKeysSwapped()
    {
        var r = new AltTabRig { Late = true }; r.Keys.Switch.Stay = true; r.Keys.Switch.AppKey = true;
        void Closed() { r.SetUp(false); r.Keys.Switch.Ended(r.Asked.Round); r.Answer(); r.Take(); }
        r.Press(kAlt); True(r.Press(kTab), "Alt+Tab"); r.Release(kTab); True(r.Press(kTab), "another before Isola got to it"); r.Release(kTab);
        True(r.Press(0x20), "Space with Alt still held marks: it isn't the launcher's"); r.Release(0x20); True(r.Press(0xC0, 0x29), "and ` is one app's windows"); r.Release(0xC0);
        False(r.Release(kAlt), "Alt goes on"); r.Answer(); Eq("began stays, step, space, app", r.Take(), "all in the one that opened, and letting go goes nowhere");
        False(r.Press(0x20), "with nothing held its keys come to its own window"); r.Release(0x20); Closed();
        foreach (int first in new[] { kCtrl, kAlt })
        {
            r.Press(kCtrl); r.Press(kAlt); r.Press(kTab); r.Release(kTab); r.Press(kTab); r.Release(kTab); r.Release(first); r.Release(first == kCtrl ? kAlt : kCtrl); r.Answer();
            Eq("began, step, released", r.Take(), "Ctrl+Alt+Tab goes through them and there, whichever is let go first"); Closed();
        }
        r.Press(kCtrl); r.Press(kAlt); r.Press(kTab); r.Release(kTab); r.Release(kCtrl); r.Press(kCtrl); r.Release(kAlt); r.Release(kCtrl); r.Answer(); Eq("began, released", r.Take(), "Ctrl pressed anew in it doesn't keep it"); Closed();
        r.Press(kWin); r.Press(kAlt); r.Press(kTab); r.Release(kTab); r.Release(kAlt); r.Release(kWin); r.Answer(); Eq("began other stays", r.Take(), "Win+Alt+Tab as Alt+Tab"); Closed();
        r.Press(kAlt); r.Press(0xC0, 0x29); r.Release(0xC0); r.Release(kAlt); r.Answer(); Eq("began app, released", r.Take(), "Alt+` is held"); Closed();
        r.Keys.Switch.Stay = false; r.Press(kAlt); r.Press(kTab); r.Release(kTab); r.Release(kAlt); r.Answer(); Eq("began, released", r.Take(), "off: as in Windows");
    }

    [Scenario("a window's name in the switcher stays where it is and as wide when it's selected or pointed at, also one too long for its place")]
    public static void SwitchNamesStill()
    {
        // where its letters begin and end, in pixels
        static (int from, int to) Letters(SwitchRig r, int i, float k)
        {
            var p = r.View.PictureOf(r.Panel, r.Windows[i]); int w = (int)(((int)r.W + 48) * k), top = (int)((p.Y - 21) * k), bottom = (int)((p.Y - 5) * k); var px = r.Off.Pixels(bottom);
            float x0 = Math.Min(p.X, p.CX - 64);   // (a narrow window's picture is narrower than its tile)
            var lit = Enumerable.Range((int)((x0 + 25) * k), (int)((2 * (p.CX - x0) - 47) * k)).Select(x => (x, v: Enumerable.Range(top, bottom - top).Max(y => px[(y * w + x) * 4]))).ToList();
            int half = lit.Min(l => l.v) + (lit.Max(l => l.v) - lit.Min(l => l.v)) * 3 / 10; var on = lit.Where(l => l.v > half).ToList();
            return (on[0].x, on[^1].x);
        }
        foreach (float k in new[] { 1f, 1.5f })
        {
            var list = Enumerable.Range(0, 7).Select(i => SwitchRig.Win(i)).ToList(); list[4].Title = "A song with quite a long name, live from somewhere far away";
            using var r = new SwitchRig(7, scale: k, windows: list);
            foreach (int i in new[] { 0, 1, 2, 3, 4 })
            {
                void To(int n) { for (int g = 0; r.View.Selected != r.Windows[n] && g < 20; g++) r.View.Step(false); r.Step(0.5); }
                To(6); var plain = Letters(r, i, k); To(i); var chosen = Letters(r, i, k);
                True(plain.to - plain.from > 20, $"{r.Windows[i].Title} is there: {plain}"); True(Math.Abs(chosen.from - plain.from) <= 1 && Math.Abs(chosen.to - plain.to) <= 1, $"{r.Windows[i].Title} at {k}: {plain}, and {chosen} selected");
            }
        }
    }

    [Scenario("a quick Alt+Tab shows the switcher too, as Windows' own does: it goes the same way and as fast after every press, whatever else Isola is at, and at once gone only from over what may be a game")]
    public static void QuickSwitchIsSeen()
    {
        Eq(1f, WindowSwitcher.Left(0), "all there as Alt is let go"); Near(0.5, WindowSwitcher.Left(WindowSwitcher.Going / 2), 0.001, "half way"); Eq(0f, WindowSwitcher.Left(WindowSwitcher.Going), "gone"); Eq(0f, WindowSwitcher.Left(9), "and stays so");
        True(WindowSwitcher.Left(0.05) > 0.75, "long enough to be seen after the quickest press"); True(WindowSwitcher.Going < 0.2, "and never in the way");
        for (double t = 0; t < 0.2; t += 0.004) True(WindowSwitcher.Left(t) >= WindowSwitcher.Left(t + 0.004), "always less of it");
        bool May(bool min, bool fills, bool max, bool framed, bool game = false) => WindowSwitcher.MayTake(min, fills, max, framed, game);
        False(May(false, false, false, true), "a window like any other"); False(May(false, true, true, true), "maximized where the taskbar hides"); False(May(true, false, false, true), "put away"); False(May(false, false, true, true), "maximized");
        True(May(false, true, false, false), "borderless and over the whole screen"); True(May(false, true, false, true), "nor is one that size by itself maximized"); True(May(true, false, false, false), "put away, with no frame");
        True(May(true, false, false, true, true), "a game put away, whatever its frame"); True(May(false, true, true, true, true), "a maximized game"); False(May(false, false, false, true, true), "a game in a window");
        False(WindowSwitcher.MayTake(false, true, false, false, false, true), "a browser with a video over the whole screen"); True(WindowSwitcher.MayTake(false, true, false, false, true, true), "unless it was seen to be a game");
        True(WindowSwitcher.IsBrowser(@"C:\Apps\Chrome.exe"), "by its program"); False(WindowSwitcher.IsBrowser(@"C:\Games\Maple.exe"), "not this"); False(WindowSwitcher.IsBrowser(null), "nor one Windows doesn't name");

        // Isola's own thread is busy with the window that came forward: the fade goes on all the same
        using var s = new WindowSwitcher(new PanelKeys(), () => new Config(), new FakeClock()); nint[] w = [.. Enumerable.Range(0, 2).Select(_ => Win32.CreateWindowExW(Win32.WS_EX_LAYERED | Win32.WS_EX_TOOLWINDOW, "Static", "", Win32.WS_POPUP, -9000, -9000, 9, 9, 0, 0, 0, 0))];
        try
        {
            byte At(nint h) { GetLayeredWindowAttributes(h, out _, out byte a, out _); return a; }
            typeof(WindowSwitcher).GetMethod("Fade", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(s, [w[0], w[1], 0]);
            var seen = new List<byte>(); var watch = System.Diagnostics.Stopwatch.StartNew(); while (watch.ElapsedMilliseconds < 400 && (seen.Count == 0 || seen[^1] > 0)) { Thread.Sleep(2); seen.Add(At(w[0])); }
            Eq((byte)0, At(w[0]), "gone without this thread doing a thing"); Thread.Sleep(20); Eq((byte)0, At(w[1]), "both of them"); True(seen.Distinct().Count() > 4, "in steps: " + string.Join(",", seen.Distinct()));
        }
        finally { foreach (nint h in w) Win32.DestroyWindow(h); }
    }

    [Scenario("how long after the key the switcher came counts from the key, not from when Isola got to it, so that a slow first one after a rest is seen in the log")]
    public static void SwitchCountsFromKey()
    {
        var r = new AltTabRig(); r.Keys.Switch.At = 4321; r.Press(kAlt); r.Press(kTab); Eq(4321L, r.Asked.At, "it's told when the key went down"); r.Release(kTab); r.Release(kAlt);
        Eq(0.08, WindowSwitcher.Late(1000, 1080), "80 ms on the way"); Eq(0.0, WindowSwitcher.Late(1080, 1080), "none"); Eq(0.0, WindowSwitcher.Late(0, 99999), "not known");
        Eq(1.0, WindowSwitcher.Late(1000, 99999), "never more than a second"); Eq(0.0, WindowSwitcher.Late(1090, 1080), "nor less than nothing");
        long left = -1; var g = new AltTabRig(); g.Keys.Switch.Theirs = () => true; g.Keys.Switch.Left = ms => left = ms; g.Press(kAlt); g.Press(kTab); Eq(0L, left, "one left to Windows is said, for the log");
    }

    [Scenario("Alt+Tab is left to Windows when it should be: turned off, a game with the screen to itself or one nobody has looked at, an anti-cheat, an Isola that doesn't answer; and a press isn't lost when Alt was let go unseen")]
    public static void SwitchKeysLeft()
    {
        var off = new AltTabRig(false); off.Press(kAlt); False(off.Press(kTab), "off: Windows'"); Eq("", off.Take(), "all of it"); Eq(0, off.Masks, "nothing sent");

        var g = new AltTabRig(); g.Keys.Switch.Theirs = () => true;
        g.Press(kAlt); False(g.Press(kTab), "a game: Windows'"); False(g.Release(kTab), "its release too"); False(g.Release(kAlt), "and Alt"); Eq("", g.Take(), "nothing told"); Eq(0, g.Masks, "nothing sent into the game");
        True(Environment.TickCount64 - g.Keys.Switch.LeftAt < 5000, "remembered as left on purpose");

        // Isola's own thread is stuck: the first press waits, the next ones are Windows'
        var s = new AltTabRig { Late = true }; s.Press(kAlt); True(s.Press(kTab), "the first is taken"); s.Release(kTab); s.Release(kAlt);
        s.Now += SwitchKeys.Answers + 100; s.Press(kAlt); False(s.Press(kTab), "unanswered: Windows'"); s.Release(kTab); s.Release(kAlt);
        s.Answer(); s.Now += 10; s.Late = false; s.Take(); s.Press(kAlt); True(s.Press(kTab), "answered: Isola's again"); Eq("began", s.Take(), "a new one"); s.Release(kTab); s.Release(kAlt); s.Take();

        // Alt let go where the hook couldn't see it (the lock screen): the switcher closes by itself and says so
        var u = new AltTabRig(); u.Press(kAlt); u.Press(kTab); u.Release(kTab); u.Down.Remove(kAlt); u.Take(); int first = u.Asked.Round;
        u.Keys.Switch.Ended(first); u.Press(kAlt); u.Press(kTab); Eq("began", u.Take(), "the next press opens it, not a step of the last");
        u.Keys.Switch.Ended(first); u.Release(kTab); u.Release(kAlt); Eq("released", u.Take(), "and a late word about the last one doesn't end this one");

        True(WindowSwitcher.Theirs(3, 5, 5, false, () => false), "a Direct3D game has the screen"); True(WindowSwitcher.Theirs(5, 5, 5, true, () => false), "judged Windows'");
        False(WindowSwitcher.Theirs(5, 5, 5, false, () => true), "judged fine, fullscreen or not"); True(WindowSwitcher.Theirs(5, 6, 5, false, () => true), "covers its screen and nobody has looked at it");
        False(WindowSwitcher.Theirs(5, 6, 5, false, () => false), "a window, new in front"); False(WindowSwitcher.Theirs(5, 0, 5, false, () => true), "nothing in front");
        Eq(null, WindowSwitcher.TheirsWhy(new PanelMoment(ExclusiveScreen.Answer.No, false, true, false, false)), "a borderless game is fine");
        foreach (var m in new[] { new PanelMoment(ExclusiveScreen.Answer.Yes, false, true, false, false), new(ExclusiveScreen.Answer.Unsure, false, true, false, false), new(ExclusiveScreen.Answer.No, true, true, false, false), new(ExclusiveScreen.Answer.No, false, true, true, false) })
            True(WindowSwitcher.TheirsWhy(m) != null, $"Windows' own: {m}");
    }

    [Scenario("the windows Alt+Tab goes through are the ones Windows lists: no tool windows, owned dialogs or apps kept hidden, and in the order they were last in front, minimized or not")]
    public static void SwitchWindowsListed()
    {
        WindowFacts F(uint ex = 0, int cloaked = 0, string cls = "App", bool visible = true, bool own = true) => new(1, visible, ex, cloaked, cls, own, false);
        True(OpenWindows.Listed(F()), "a window"); False(OpenWindows.Listed(F(visible: false)), "a hidden one"); False(OpenWindows.Listed(F(own: false)), "a dialog of one listed already");
        False(OpenWindows.Listed(F(Win32.WS_EX_TOOLWINDOW)), "a tool window"); True(OpenWindows.Listed(F(Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_APPWINDOW)), "one that wants a taskbar button");
        False(OpenWindows.Listed(F(Win32.WS_EX_NOACTIVATE)), "one that can't be in front (the island)"); False(OpenWindows.Listed(F(cloaked: 1)), "a Store app kept ready"); False(OpenWindows.Listed(F(cloaked: 4)), "a frame's");
        True(OpenWindows.Listed(F(cloaked: 2)), "one on another desktop"); False(OpenWindows.Listed(F(cls: "Progman")), "the desktop itself"); False(OpenWindows.Listed(F(cls: "Isola.Switcher")), "the switcher");

        var z = new (nint h, bool min)[] { (1, false), (2, true), (3, false), (4, false), (5, true) };
        string Order(params nint[] recent) => string.Join("", OpenWindows.InOrder(z, recent, w => w.h, w => w.min).Select(w => w.h));
        Eq("13425", Order(), "never seen in front: as they lie on the screen, the minimized last"); Eq("23145", Order(2, 3), "last in front first, minimized ones too");
        Eq("51342", Order(5, 1), "and the rest after"); Eq("13425", Order(9, 8), "ones that are gone count for nothing");
        // the real ones, on this computer
        var real = new OpenWindows().List(); True(real.All(w => w.Name.Length > 0 && Win32.IsWindowVisible(w.Hwnd)), "every one has a name and is there");
    }

    internal sealed class SwitchRig : IDisposable
    {
        public readonly FakeClock Clock = new();
        public readonly SwitchView View;
        public readonly List<string> Did = new();
        public List<OpenWindow> Windows; public List<DesktopInfo> Desks;
        public Offscreen Off; public Box Panel; public float W, H;
        public int Screens = 1; public bool Glass, Real = true; public Box Rest;
        readonly float scale;
        public static readonly Guid A = new("11111111-1111-1111-1111-111111111111"), B = new("22222222-2222-2222-2222-222222222222"), C = new("33333333-3333-3333-3333-333333333333");
        static readonly (string app, string title, int w, int h)[] Names =
        {
            ("Notes", "Shopping list", 1200, 800), ("Browser", "Example Domain - a page about nothing", 1600, 1000), ("Files", "Downloads", 1100, 700), ("Editor", "Program.cs - sample - Editor", 1920, 1040),
            ("Player", "Track 7", 420, 760), ("Mail", "Inbox", 1400, 900), ("Chat", "Team", 900, 900), ("Terminal", "Terminal", 1000, 560), ("Calendar", "December", 1300, 860),
            ("Photos", "beach.jpg", 1500, 1000), ("Paint", "Untitled", 1000, 800), ("Maps", "Maps", 1700, 700),
        };
        public static OpenWindow Win(int i, Guid desk = default, bool min = false)
        {
            var n = Names[i % Names.Length];
            return new OpenWindow { Hwnd = 100 + i, App = n.app, Title = n.title, Rect = new RECT(40 + i * 10, 30, 40 + i * 10 + n.w, 30 + n.h), Desktop = desk, Minimized = min };
        }
        public static List<DesktopInfo> One() => new() { new(A, "Desktop 1", null, true) };
        public static List<DesktopInfo> Three() => new() { new(A, "Desktop 1", null, true), new(B, "Work", null, false), new(C, "Desktop 3", null, false) };

        readonly Dictionary<(string, int), ID2D1Bitmap1> icons = new();
        public SwitchRig(int count, List<DesktopInfo> desks = null, bool stays = false, bool back = false, nint? front = null, float scale = 1.5f, float roomW = 1280, float roomH = 760, Func<OpenWindow, bool> only = null, IEnumerable<OpenWindow> windows = null, string screen = "This screen")
        {
            this.scale = scale; Windows = windows?.ToList() ?? Enumerable.Range(0, count).Select(i => Win(i)).ToList(); Desks = desks ?? One();
            View = new SwitchView(Clock)
            {
                Chosen = w => Did.Add("go " + w.App), CloseIt = w => Did.Add("close " + w.App), GoTo = d => Did.Add("desk " + d.Name), NewDesktop = () => Did.Add("new desk"), Cancelled = () => Did.Add("cancel"),
                Move = (w, by) => Did.Add($"move {w.App} {by}"), Together = (l, mine) => Did.Add($"together {string.Join('+', l.Select(w => w.App))} on {mine?.App}"),
                KeepOnTop = w => { Did.Add((w.OnTop ? "let go of " : "top ") + w.App); return !w.OnTop; }, PutAway = w => { Did.Add((w.Minimized ? "back " : "away ") + w.App); return !w.Minimized; },
                Pictured = h => Real, Screens = () => Screens, Icon = Icon,
            };
            View.Open(Windows, Desks, front ?? (Windows.Count > 0 ? Windows[0].Hwnd : 0), stays, back, only, screen: screen);
            (W, H) = View.Size(roomW, roomH);
            var (kw, kh) = View.KeysSize(W, H); Rest = Panel = new Box(24 + (kw - W) / 2, 24 + (kh - H) / 2, W, H); Off = new Offscreen((int)kw + 48, (int)kh + 48, scale);
            Step(0.4);
        }
        ID2D1Bitmap1 Icon(Canvas c, OpenWindow w, float dips)
        {
            if (icons.TryGetValue((w.App, 0), out var b)) return b;
            var px = new byte[64 * 64 * 4]; uint col = new uint[] { 0x4aa3df, 0xe8a33d, 0x6fbf73, 0xc678dd, 0xe06c75, 0x56b6c2 }[Math.Abs(w.App.Sum(x => x)) % 6];
            for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++) if (Math.Max(Math.Abs(x - 31.5), Math.Abs(y - 31.5)) < 27) { int i = (y * 64 + x) * 4; px[i] = (byte)col; px[i + 1] = (byte)(col >> 8); px[i + 2] = (byte)(col >> 16); px[i + 3] = 255; }
            return icons[(w.App, 0)] = Canvas.FromBgra(c.C, px, 64, 64);
        }
        /// <summary>Both layers, with plain boxes in between where Windows puts the live pictures.</summary>
        public void Step(double t)
        {
            for (double d = 0; d < t; d += 1 / 60.0)
            {
                Clock.Advance(1 / 60.0); View.Ux.Step(1 / 60.0);
                Panel = View.Panel(Rest, true); (W, H) = (Panel.W, Panel.H);
                Off.Draw(c =>
                {
                    c.Fill(new Box(0, 0, 4000, 4000), Col.Hex(0x3a4250), 0); View.DrawUnder(c, Panel, Glass);
                    foreach (var p in View.Previews(Panel, new RECT(0, 0, 1920, 1080), 1))
                    {
                        c.ClipRect(p.Clip); c.Fill(p.At, Col.Hex(p.Key[0] == 'd' ? 0xdfe5ec : 0xf3f3f1u, p.Alpha), 0); c.Fill(new Box(p.At.X, p.At.Y, p.At.W, Math.Min(12, p.At.H * 0.12f)), Col.Hex(0x9fb4cc, p.Alpha), 0); c.Unclip();
                    }
                    View.DrawOver(c, Panel, true);
                });
            }
        }
        public void Key(int vk, bool ctrl = false, bool shift = false, string text = null) { View.Key(new PanelKey(vk, ctrl, shift, text)); Step(0.02); }
        public void Type(string s) { foreach (char ch in s) Key(char.ToUpperInvariant(ch), text: ch.ToString()); }
        public string Sel => View.Selected?.App;
        public string Last { get { string s = Did.LastOrDefault(); Did.Clear(); return s; } }
        public void Shot(string name) { if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } s) { Step(0.3); Off.SavePng(Path.Combine(s, "switch-" + name + ".png")); } }
        public void Dispose() => Off.Dispose();
    }

    [Scenario("while Alt is held Space and the key over Tab are the switcher's, before any shortcut of theirs (Alt+Space opens the launcher); that key opens it on one app, unless it's turned off, or it turns Japanese on and off, or nobody holds Alt")]
    public static void SwitchKeysMore()
    {
        const int space = 0x20, tick = 0xC0, over = 0x29;
        var r = new AltTabRig(); r.Press(kAlt); False(r.Press(space), "Alt+Space by itself is its shortcut's"); r.Release(space);
        r.Press(kTab); r.Release(kTab); r.Take(); True(r.Press(space), "with the switcher open it's kept"); Eq("space", r.Take(), "a mark"); True(r.Press(space), "held"); Eq("space held", r.Take(), "says so"); True(r.Release(space), "its release too");
        False(r.Press(tick, over), "the key over Tab isn't taken while that's off"); r.Release(tick); r.Take();
        r.Keys.Switch.AppKey = true; True(r.Press(tick, over), "on: one app's windows"); Eq("app", r.Take(), "in the open switcher"); True(r.Release(tick), "and its release"); False(r.Press(space + 1), "other keys go to its window"); r.Release(space + 1);
        r.Release(kAlt); r.Take(); False(r.Press(space), "closed: Space is anyone's"); r.Release(space); False(r.Press(tick, over), "and so is the key over Tab"); r.Release(tick); Eq("", r.Take(), "nothing heard");
        int masks = r.Masks; r.Press(kAlt); True(r.Press(tick, over), "Alt and it"); Eq("began app", r.Take(), "opens on one app"); Eq(masks + 1, r.Masks, "no menu opens"); r.Release(tick); True(r.Press(tick, over), "again"); Eq("app", r.Take(), "goes on"); r.Release(tick);
        r.Press(kShift); r.Press(tick, over); Eq("app back", r.Take(), "back with Shift"); Eq(masks + 2, r.Masks, "without changing the keyboard's language"); r.Release(tick); r.Release(kShift); r.Release(kAlt); Eq("released", r.Take(), "and goes");
        r.Press(kAlt); True(r.Press(0xDC, over), "whatever it types there (a German keyboard's ^)"); r.Release(0xDC); r.Release(kAlt); r.Take();
        r.Press(kAlt); False(r.Press(0xF3, over), "not a Japanese keyboard's own key there"); r.Release(0xF3); False(r.Press(tick, 0x2B), "nor a ` in another place"); r.Release(tick);
        r.Press(kCtrl); False(r.Press(tick, over), "nor with Ctrl"); r.Release(tick); r.Release(kCtrl);
        r.Keys.Switch.AppKeyTaken = () => true; False(r.Press(tick, over), "nor where it turns Japanese on"); r.Release(tick); r.Release(kAlt); Eq("", r.Take(), "nothing opened");
        r.Keys.Switch.AppKeyTaken = () => false; r.Keys.Switch.Theirs = () => true; r.Press(kAlt); False(r.Press(tick, over), "nor over a game with the screen to itself"); r.Release(tick); r.Release(kAlt);
    }

    [Scenario("windows side by side from the switcher: Space marks, letting go shares the screen between them and the one you're on, one mark goes beside the window you were in, Esc takes the marks off, and what a key does it does to all of them")]
    public static void SwitchViewTogether()
    {
        using var r = new SwitchRig(6); void Space() { r.View.Space(false); r.Step(0.02); }
        Space(); Eq("Notes,Browser", string.Join(",", r.View.Group().Select(w => w.App)), "Alt+Tab, Space: beside the one you're in"); r.Shot("together"); r.View.Go(); Eq("together Notes+Browser on Browser", r.Last, "let go");
        r.View.Space(true); Eq(1, r.View.Marked.Count, "held, it doesn't flicker"); r.View.One = true; r.View.Space(false); Eq(1, r.View.Marked.Count, "offered for one place, nothing is marked or unmarked"); r.View.One = false; Space(); Eq(0, r.View.Marked.Count, "pressed again: taken off"); r.View.Go(); Eq("go Browser", r.Last, "and one window is a switch");
        Space(); r.View.Step(false); r.View.Go(); Eq("together Browser+Files on Files", r.Last, "one marked and another one: those two");
        r.View.Step(false); Space(); r.Shot("together-three"); r.View.Go(); Eq("together Browser+Editor on Editor", r.Last, "in the order they were marked"); r.View.Step(false); r.View.Go(); Eq("together Browser+Editor+Player on Player", r.Last, "three");
        r.Key(0x26, shift: true); Eq("top Browser|top Editor", string.Join("|", r.Did), "kept on top, the marked ones"); r.Did.Clear(); r.Shot("on-top"); r.Key(0x26, shift: true); Eq("let go of Browser|let go of Editor", string.Join("|", r.Did), "and no more"); r.Did.Clear();
        r.Key(0x28, shift: true); Eq("away Browser|away Editor", string.Join("|", r.Did), "put away"); r.Did.Clear(); r.Key(0x28, shift: true); Eq("back Browser|back Editor", string.Join("|", r.Did), "and back"); r.Did.Clear();
        r.Key(0x1B); Eq(0, r.View.Marked.Count, "Esc takes the marks off"); Eq(null, r.Last, "and stays"); r.Key(0x24); r.Key(0x27);
        r.Key(0x28, shift: true); Eq("away Browser", r.Last, "one put away"); Eq("Files", r.Sel, "and the next is the one you'd go to"); r.Key(0x25); r.Key(0x28, shift: true); Eq("back Browser", r.Last, "back again"); Eq("Browser", r.Sel, "and stays on it");
        Space(); r.Key(0x27); Space(); r.Key(0x2E); Eq("close Browser|close Files", string.Join("|", r.Did), "Delete closes the marked ones"); r.Did.Clear();
        r.Windows.RemoveAll(w => w.App is "Browser" or "Files"); r.View.Refresh(w => r.Windows.Contains(w)); Eq(0, r.View.Marked.Count, "and their marks go with them");
        r.Type("no"); r.View.Space(false); Eq("no ", r.View.Typed, "in a name it's a space"); r.Key(0x1B);
        r.Key('3'); Eq("go Player", r.Last, "3 goes to the third"); r.Key('9'); Eq(null, r.Last, "there's no ninth"); r.Key('9', text: "9"); Eq("9", r.View.Typed, "so it's typed"); r.Key(0x1B); r.Type("p3"); Eq("p3", r.View.Typed, "and in a name a number is a number");
        // not across desktops: Windows lets no app put another's window on a different one
        var w2 = Enumerable.Range(0, 4).Select(i => SwitchRig.Win(i, i == 2 ? SwitchRig.B : default)).ToList(); using var d = new SwitchRig(0, SwitchRig.Three(), windows: w2);
        d.View.Space(false); d.Type("files"); Eq("Files", d.Sel, "one on another desktop, found by its name"); d.View.Go(); Eq("together Notes+Browser on Files", d.Last ?? "", "stays there");
        using var many = new SwitchRig(12); for (int i = 0; i < 9; i++) { many.View.Space(false); many.View.Step(false); } Eq(SwitchView.Most, many.View.Marked.Count, "no more than can be read"); many.Shot("together-six");
    }

    [Scenario("one app's windows in the switcher, and its page of keys, which makes the panel as big as it needs and gives the size back")]
    public static void SwitchViewApp()
    {
        var w = Enumerable.Range(0, 8).Select(i => SwitchRig.Win(i % 3)).Select((x, i) => { x.Hwnd = 500 + i; x.Title += " " + i; return x; }).ToList();
        using var r = new SwitchRig(0, windows: w); int all = r.View.Shown.Count; r.View.OneApp(false, false); r.Step(0.02); True(r.View.Shown.All(x => x.App == "Browser") && r.View.Shown.Count == 3, "the key over Tab: the windows of the one you're on"); Eq("Browser", r.Sel, "still on it"); r.Shot("one-app");
        nint at = r.View.Selected.Hwnd; r.View.OneApp(false, false); True(r.View.Selected.Hwnd != at, "again: the next of them"); r.View.OneApp(true, false); Eq(at, r.View.Selected.Hwnd, "back with Shift"); Eq(8, all, "of eight");
        r.View.Open(w, SwitchRig.One(), w[0].Hwnd, false, false, null); r.Key(0x23); r.Key(0x25); nint third = r.View.Selected.Hwnd; Eq(w[6].Hwnd, third, "on the last of an app's three"); r.View.OneApp(false, false); Eq(third, r.View.Selected.Hwnd, "narrowed to them, it stays on it");
        r.View.Open(w, SwitchRig.One(), w[0].Hwnd, false, false, null, true); Eq(3, r.View.Shown.Count, "opened with it: the app you're in"); True(r.View.Shown.All(x => x.App == "Notes"), "only it"); Eq(w[3].Hwnd, r.View.Selected.Hwnd, "on the one before");
        r.View.Open(w, SwitchRig.One(), 0, false, false, null, true); Eq("Notes", r.Sel, "on the desktop: the app you were in last");
        using var h = new SwitchRig(1); float was = h.H; h.Key(0x70); h.Step(0.5); True(h.View.Helping && h.W > 600 && h.H > was, "F1: the keys, with room for them"); Eq(0, h.View.Previews(h.Panel, new RECT(0, 0, 1920, 1080), 1).Count, "and no picture over them"); h.Shot("keys"); h.Key(0x1B); h.Step(0.6); True(!h.View.Helping && Math.Abs(h.H - was) < 0.5f, "Esc: back as it was"); Eq(null, h.Last, "and still open");
    }

    [Scenario("a window switcher that keeps failing hands Alt+Tab back to Windows after a few tries in a row, and never leaves its keys held; one that fails now and then goes on")]
    public static void SwitchGivesUp()
    {
        var keys = new PanelKeys(); keys.Switch.On = true; bool bad = true; int gave = 0;
        using var s = new WindowSwitcher(keys, () => bad ? throw new InvalidOperationException("as if Windows changed") : new Config(), new FakeClock()) { GaveUp = () => { gave++; keys.Switch.On = false; } };
        void Press() { keys.Switch.Began(new SwitchAsk(false, false, false, 1)); }
        Press(); False(s.Open, "a failed one isn't left open, holding the keyboard's keys"); Press(); Eq(0, gave, "twice may be chance");
        Press(); Eq(1, gave, "three times isn't"); True(s.Broken && !keys.Switch.On, "Windows' own answers"); Press(); Eq(1, gave, "said once");
        s.Mended(); False(s.Broken, "turned off and on again, it's tried anew"); Press(); Press(); Eq(1, gave, "from the start");
        for (int i = 0; i < 6; i++) { s.Mended(); Press(); Press(); s.Failed("drawing"); s.Failed("drawing again"); } Eq(1, gave, "every frame of one opening counts once");
        Eq("Alt+Tab is Windows' again", Alerts.SwitcherOff().Title, "and it says so");
    }

    [Scenario("a screen shared between windows: every part of it used once, the first window with the biggest part, and a tall screen shared from top to bottom")]
    public static void SwitchShares()
    {
        RECT wide = new(-2560, 200, 0, 1592), tall = new(1920, -400, 3000, 1472);
        foreach (var work in new[] { wide, tall })
            for (int n = 1; n <= SwitchView.Most; n++)
            {
                var c = OpenWindows.Shared(work, n); Eq(n, c.Length, "one each"); Eq((long)work.Width * work.Height, c.Sum(x => (long)x.Width * x.Height), $"{n}: all of it used");
                True(c.All(x => x.Left >= work.Left && x.Top >= work.Top && x.Right <= work.Right && x.Bottom <= work.Bottom), "on the screen"); True(Enumerable.Range(0, n).All(i => Enumerable.Range(0, i).All(j => !c[i].Intersects(c[j]))), "none over another");
                True(c.All(x => (long)c[0].Width * c[0].Height >= (long)x.Width * x.Height - work.Width - work.Height), "the first has the most");
            }
        var two = OpenWindows.Shared(wide, 2); Eq(new RECT(-2560, 200, -1280, 1592), two[0], "the left half"); Eq(new RECT(-1280, 200, 0, 1592), two[1], "the right half");
        Eq(new RECT(1920, -400, 3000, 536), OpenWindows.Shared(tall, 2)[0], "the top half of a tall one"); Eq(new RECT(-1280, 896, 0, 1592), OpenWindows.Shared(wide, 3)[2], "three: a half and two quarters");
    }

    [Scenario("the window switcher by keyboard: it opens on the window before this one, Tab and the arrows move, around the ends too, Enter and Alt let go go there, Delete closes, numbers choose, Esc clears the search first")]
    public static void SwitchViewKeys()
    {
        using var r = new SwitchRig(8);
        r.Shot("open");
        Eq("Browser", r.Sel, "the one before"); r.View.Go(); Eq("go Browser", r.Last, "a quick Alt+Tab");
        r.View.Step(false); Eq("Files", r.Sel, "Tab"); r.View.Step(true); r.View.Step(true); Eq("Notes", r.Sel, "Shift+Tab back to this one");
        r.View.Step(true); Eq("Terminal", r.Sel, "round the start, however it is pressed");
        r.View.Step(false); Eq("Notes", r.Sel, "and round the end");
        r.Key(0x27); Eq("Browser", r.Sel, "right"); r.Key(0x25); Eq("Notes", r.Sel, "left"); r.Key(0x23); Eq("Terminal", r.Sel, "End"); r.Key(0x24); Eq("Notes", r.Sel, "Home");
        r.Key(0x28); True(r.Sel != "Notes", "down to the next row"); string below = r.Sel; r.Key(0x26); True(r.View.Shown.ToList().FindIndex(w => w.App == r.Sel) < r.View.Shown.ToList().FindIndex(w => w.App == below), "and up again");
        r.Key(0x0D); Eq("go " + r.Sel, r.Last, "Enter");
        r.Key(0x24); r.Key(0x27); r.Key(0x2E); Eq("close Browser", r.Last, "Delete closes it"); r.Key(0x2E); Eq(null, r.Last, "once, however often it's pressed");
        r.Shot("closing");
        r.Windows.RemoveAll(w => w.App == "Browser"); True(r.View.Refresh(w => r.Windows.Contains(w)), "it's gone"); Eq("Files", r.Sel, "the next takes its place");
        r.Key('3', ctrl: true); Eq("go Editor", r.Last, "Ctrl+3"); r.Key('9', ctrl: true); Eq(null, r.Last, "there's no ninth");
        r.View.ControlHeld(true); r.Shot("numbers"); r.View.ControlHeld(false);
        r.Type("ma"); Eq("Mail", r.Sel, "typing finds"); Eq(1, r.View.Shown.Count, "alone"); r.Shot("typed"); r.View.Go(); Eq("go Mail", r.Last, "and letting go goes there");
        r.Key(0x1B); Eq("", r.View.Typed, "Esc clears it"); Eq(null, r.Last, "and stays"); Eq("Files", r.Sel, "back on the one before this one"); r.Key(0x1B); Eq("cancel", r.Last, "and then closes");
        r.Type("zzz"); Eq(null, r.Sel, "nothing by that name"); r.Shot("nothing"); r.Key(0x28); r.Key(0x26); r.Key(0x2E); r.Key(0x23); r.View.Step(false); Eq(null, r.Last, "its keys do nothing"); r.View.Go(); Eq("cancel", r.Last, "and letting go stays where you are");
        using var end = new SwitchRig(4, back: true); Eq("Editor", end.Sel, "Shift: from the last");
        using var desk = new SwitchRig(4, front: 999); Eq("Notes", desk.Sel, "from the desktop: the last window used");
        using var one = new SwitchRig(1); Eq("Notes", one.Sel, "one window"); one.Shot("one"); one.View.Step(false); Eq("Notes", one.Sel, "stays on it");
        using var none = new SwitchRig(0); Eq(null, none.Sel, "none at all"); none.Shot("none"); none.View.Step(false); none.Key(0x28); none.View.Go(); Eq("cancel", none.Last, "nothing happens");
        False(none.View.Refresh(_ => true), "and nothing is left");
    }

    [Scenario("the window switcher finds by app, title, any word and any keyboard: the ones that start with it first, without case or accents")]
    public static void SwitchViewFinds()
    {
        int S(string app, string title, string q, string keys = "") => SwitchView.Score(new OpenWindow { App = app, Title = title }, q, keys);
        Eq(2, S("chrome", "Example", "chr"), "the app"); Eq(2, S("chrome", "Example Domain", "dom"), "a word of the title"); Eq(1, S("chrome", "Example", "xamp"), "inside a word"); Eq(0, S("chrome", "Example", "zz"), "not there");
        Eq(2, S("notes", "Caf\u00e9 list", "cafe li"), "every word of what's typed, without accents"); Eq(0, S("notes", "list", "list milk"), "all of them");
        Eq(2, S("chrome", "x", "\u05d1\u05d9\u05e8", "CHR"), "typed with another alphabet on: the same keys"); Eq(0, S("notes", "x", " "), "a space alone finds nothing" ) ;
        using var r = new SwitchRig(12); r.Type("t"); var names = r.View.Shown.Select(w => w.App).ToList();
        True(names[0] is "Player" or "Chat" or "Terminal", "words starting with t first: " + string.Join(",", names)); Eq("Player", names[0], "in the order they were used");
    }

    [Scenario("the desktops in the window switcher: a row of them only when there's more than one, Up reaches it, Ctrl and an arrow looks at the next one's windows, and going to one or making one")]
    public static void SwitchViewDesktops()
    {
        var w = Enumerable.Range(0, 7).Select(i => SwitchRig.Win(i, i is 2 or 4 ? SwitchRig.B : default)).ToList();
        using var r = new SwitchRig(0, SwitchRig.Three(), windows: w);
        r.Shot("desktops");
        Eq(5, r.View.Shown.Count, "this desktop's windows"); r.Key(0x26); True(r.View.OnDesktops, "Up from the first row"); r.Shot("desktops-row");
        r.Key(0x27); Eq("Work", r.View.Desktop.Name, "right"); Eq("Files,Player", string.Join(",", r.View.Shown.Select(x => x.App)), "its windows, before going there"); r.Shot("desktops-work");
        r.View.Go(); Eq("desk Work", r.Last, "goes to it");
        r.Key(0x28); False(r.View.OnDesktops, "down to its windows"); Eq("Files", r.Sel, "the last used there"); r.View.Go(); Eq("go Files", r.Last, "and to one of them");
        r.Key(0x27, ctrl: true); Eq("Desktop 3", r.View.Desktop.Name, "Ctrl+Right"); Eq(0, r.View.Shown.Count, "with nothing open"); r.Shot("desktops-empty"); r.View.Go(); Eq("desk Desktop 3", r.Last, "still somewhere to go");
        r.Key(0x27, ctrl: true); Eq("Desktop 3", r.View.Desktop.Name, "the last"); r.Key(0x25, ctrl: true); r.Key(0x25, ctrl: true); Eq("Browser", r.Sel, "and back here, on the one before this one");
        r.Type("fil"); Eq("Files", r.Sel, "typing looks on every desktop"); r.Key(0x26); False(r.View.OnDesktops, "with no way up meanwhile"); r.Key(0x1B);
        r.Key(0x26); r.View.Go(); Eq("cancel", r.Last, "the one you're on: stays");
        using var one = new SwitchRig(5); one.Key(0x26); one.Key(0x26); False(one.View.OnDesktops, "one desktop: no row of them"); True(one.H < r.H, "and no room for it");
        using var stays = new SwitchRig(5, SwitchRig.Three(), stays: true); stays.Shot("stays"); stays.Key(0x26); stays.Key(0x26); True(stays.View.OnDesktops, "one that stays open has it"); stays.Key(0x27); stays.Key(0x27); stays.Key(0x27); Eq(null, stays.View.Desktop, "after the last, for a new desktop"); stays.Shot("stays-new"); stays.View.Go(); Eq("new desk", stays.Last, "made"); stays.Key(0x28); Eq("Desktop 3", stays.View.Desktop.Name, "and down from it, back to the last");
        using var brief = new SwitchRig(5); using var lone = new SwitchRig(5, stays: true); Eq(brief.H, lone.H, "with one desktop it isn't any taller for staying open"); lone.Shot("stays-one"); lone.Key(0x26); lone.Key(0x26); False(lone.View.OnDesktops, "there's no row to go up to"); lone.View.Go(); Eq("go Browser", lone.Last, "so it stays on the windows");
        r.Screens = 2; r.Key(0x24); r.Key(0x27); string sel = r.Sel; r.Key(0x27, shift: true); Eq($"move {sel} 1", r.Last, "Shift+Right sends a window to the next screen"); Eq(sel, r.Sel, "and stays on it");
        r.Screens = 1; r.Key(0x27, shift: true); Eq(null, r.Last, "with one screen, it only moves");
    }

    [Scenario("the window switcher fits any number of windows on any screen: as big as they can be, all in sight until they'd be too small, then scrolled with the selected one kept in sight")]
    public static void SwitchViewFits()
    {
        foreach (var (rw, rh) in new[] { (1280f, 760f), (1920f, 1040f), (2560f, 1400f), (800f, 560f), (1097f, 640f), (600f, 900f) })
            foreach (int n in new[] { 1, 2, 5, 9, 16, 30, 70 })
            {
                using var r = new SwitchRig(n, scale: 0.5f, roomW: rw, roomH: rh);
                string at = $"{n} on {rw}x{rh}";
                True(r.W <= rw && r.H <= rh, $"{at}: inside the screen ({r.W}x{r.H})");
                var f = r.View.FitForTest; Eq(n, f.Tiles.Count, at);
                True(f.H <= r.H - 2 * SwitchView.Pad - SwitchView.Bar + 1 || f.Pic < SwitchView.Least + 4, $"{at}: all of them in sight at once, unless they're already as small as can be read ({f.H} of {r.H}, pictures {f.Pic})");
                for (int i = 0; i < n; i++) { var t = f.Tiles[i]; True(t.X >= -0.01f && t.Right <= f.W + 0.01f, $"{at}: card {i} inside"); if (i > 0) True(t.Y > f.Tiles[i - 1].Y || t.X >= f.Tiles[i - 1].Right, $"{at}: no two over each other"); }
                for (int i = 0; i < n; i++)
                {
                    var sel = r.View.Selected; var pic = r.View.PictureOf(r.Panel, sel);
                    True(pic.H > 20 && pic.Y >= r.Panel.Y && pic.Bottom <= r.Panel.Bottom - SwitchView.Pad + 0.6f, $"{at}: {sel.App} in sight ({pic})");
                    r.View.Step(false);
                }
            }
        using var many = new SwitchRig(40); many.Shot("many"); many.Key(0x23); many.Shot("many-end");
        using var few = new SwitchRig(3); few.Shot("few");
        // a scrolled list's pictures are cut where it ends, and show that much of the window, not all of it squeezed
        var (d, s) = WindowSwitcher.Cut(new Box(10, 100, 200, 100), new Box(0, 150, 400, 300), 1000, 500, 2); Eq(new RECT(20, 300, 420, 400), d, "half of it shows"); Eq(new RECT(0, 250, 1000, 500), s, "its lower half");
        Eq(default, WindowSwitcher.Cut(new Box(0, 0, 10, 10), new Box(0, 50, 100, 100), 100, 100, 1).dest, "none of it");
    }

    [Scenario("the window switcher with the mouse: a click goes to a window, its X and the middle button close it, the wheel scrolls, pointing at one doesn't select it, and a desktop is a click away")]
    public static void SwitchViewMouse()
    {
        var w = Enumerable.Range(0, 7).Select(i => SwitchRig.Win(i, i == 6 ? SwitchRig.B : default)).ToList();
        using var r = new SwitchRig(0, SwitchRig.Three(), windows: w);
        void Click(string id) { var z = r.View.Ux.Find(id).Box; r.View.Ux.Move(z.CX, z.CY); r.Step(0.1); r.View.Ux.Down(z.CX, z.CY); r.View.Ux.Up(z.CX, z.CY); r.Step(0.05); }
        var p = r.View.PictureOf(r.Panel, w[3]); r.View.Ux.Move(p.CX, p.CY); r.Step(0.3); Eq("Browser", r.Sel, "pointing selects nothing: letting go of Alt goes where Tab went"); r.Shot("hover");
        True(r.View.Ux.Find("win:103:x") != null, "but shows its X"); Click("win:103:x"); Eq("close Editor", r.Last, "which closes it");
        r.View.MiddleClick(r.Panel, r.View.PictureOf(r.Panel, w[5]).CX, r.View.PictureOf(r.Panel, w[5]).CY); Eq("close Mail", r.Last, "the middle button too");
        Click("win:102"); Eq("go Files", r.Last, "a click goes there"); Click("desk:1"); Eq("desk Work", r.Last, "and to a desktop"); Click("desk:0"); Eq(null, r.Last, "this one's: nowhere to go");
        using var many = new SwitchRig(40); var b = many.Panel; float y0 = many.View.PictureOf(b, many.View.Shown[0]).Y; many.View.Ux.WheelAt(b.CX, b.CY, -120, false, many.Clock.Now); many.Step(0.3);
        True(many.View.PictureOf(b, many.View.Shown[0]).H == 0 || many.View.PictureOf(b, many.View.Shown[0]).Y < y0 - 20, "the wheel scrolls");
        many.View.Ux.WheelAt(b.CX, b.CY, 12000, false, many.Clock.Now); many.Step(0.3); Near(y0, many.View.PictureOf(b, many.View.Shown[0]).Y, 0.5, "and stops at the top");
    }

    [Scenario("what Alt+Tab and Win+Alt+Tab list: all windows and the pointer's screen's, or swapped; one app's windows are always all of them, and with one screen there's nothing to leave out")]
    public static void SwitchLists()
    {
        foreach (int screens in new[] { 2, 3 })
        {
            False(WindowSwitcher.OneScreen("all", false, false, screens), "Alt+Tab: all of them"); True(WindowSwitcher.OneScreen("all", true, false, screens), "Win+Alt+Tab: the pointer's screen's");
            True(WindowSwitcher.OneScreen("screen", false, false, screens), "swapped: the pointer's screen's"); False(WindowSwitcher.OneScreen("screen", true, false, screens), "and Win+Alt+Tab all of them");
            False(WindowSwitcher.OneScreen("screen", false, true, screens), "Alt+` is about the app, wherever its windows are");
        }
        foreach (var choice in new[] { "all", "screen" }) foreach (bool win in new[] { false, true }) False(WindowSwitcher.OneScreen(choice, win, false, 1), "one screen: all of them");
        // the window you're in is on another screen: the last one used on this one is next, not the one before it
        using var r = new SwitchRig(6, only: w => w.App is "Files" or "Mail" or "Player"); Eq("Files", r.Sel, "the last one used there");
        r.Shot("onescreen"); r.View.Go(); Eq("go Files", r.Last, "a quick press goes to it"); r.View.Step(true); Eq("Mail", r.Sel, "round the ends of those only");
        r.Windows.RemoveAll(w => w.App == "Mail"); r.View.Refresh(w => r.Windows.Contains(w)); Eq("Files,Player", string.Join(",", r.View.Shown.Select(w => w.App).Order()), "one that closes leaves the others");
        r.Key(0x70); r.Shot("onescreen-keys"); r.Key(0x70);
        using var small = new SwitchRig(5, only: w => w.App == "Player", screen: "Pointer's screen"); small.Shot("onescreen-small");
        using var none = new SwitchRig(4, only: _ => false, screen: "Pointer's screen"); none.Shot("onescreen-none"); none.View.Go(); Eq("cancel", none.Last, "nothing there: nothing happens");
    }

    [Scenario("a window sent to another screen keeps its place and size there, whole and in sight, on a smaller or a bigger one")]
    public static void SwitchMoves()
    {
        RECT laptop = new(0, 0, 1920, 1140), tv = new(1920, -200, 1920 + 3840, 1900), small = new(-1280, 0, 0, 680);
        Eq(new RECT(1920, -200, 1920 + 800, 400), OpenWindows.Moved(new RECT(0, 0, 800, 600), laptop, tv, 1), "from corner to corner"); Eq(new RECT(5760 - 800, 1300, 5760, 1900), OpenWindows.Moved(new RECT(1120, 540, 1920, 1140), laptop, tv, 1), "the other corner");
        var s = OpenWindows.Moved(new RECT(100, 50, 1800, 1100), laptop, small, 1); True(s.Left >= small.Left && s.Right <= small.Right && s.Top >= small.Top && s.Bottom <= small.Bottom, $"too big for it: made to fit ({s})");
        Eq(null, OpenWindows.Fitting(new RECT(small.Left, small.Top, small.Right, small.Bottom), small), "one that fits stays as it landed"); Eq(new RECT(small.Left + 7, small.Top, small.Left + 507, small.Bottom), OpenWindows.Fitting(new RECT(small.Left + 7, small.Top, small.Left + 507, small.Bottom + 258), small), "one that Windows made taller than the screen isn't left hanging off it");
        var half = OpenWindows.Moved(new RECT(-300, -50, 500, 550), laptop, small, 1); True(half.Left >= small.Left && half.Top >= small.Top, $"half off its screen: whole on the next ({half})");
        // the screen it opens on
        nint main = Win32.MonitorFromPoint(default, 1);
        foreach (var at in Win32.GetCursorPos(out var p) ? new[] { p, default, new POINT(-30000, -30000), new POINT(30000, 30000) } : new[] { default(POINT) })
        {
            nint there = Win32.MonitorFromPoint(at, Win32.MONITOR_DEFAULTTONEAREST);
            Eq(there, WindowSwitcher.ScreenFor("pointer", at), "the pointer's"); Eq(main, WindowSwitcher.ScreenFor("main", at), "the main one");
        }
        // whole and centered on any screen, whatever its size, scale and place
        foreach (var work in new[] { laptop, tv, small, new RECT(-1080, -400, 0, 1470), new RECT(5760, 0, 5760 + 5120, 1392), new RECT(-1366, 1080, 0, 1808) })
            foreach (float k in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f, 2.25f, 3f })
                foreach (int n in new[] { 1, 7, 40 })
                {
                    if (work.Width / k < 640 || work.Height / k < 400) continue;   // Windows offers no such scale there
                    var view = new SwitchView(new FakeClock());
                    view.Open(Enumerable.Range(0, n).Select(i => SwitchRig.Win(i)).ToList(), n == 7 ? SwitchRig.Three() : SwitchRig.One(), 100, false, false, null);
                    var (w, h) = view.Size(work.Width / k, work.Height / k);
                    var at = WindowSwitcher.Place(work, k, w, h); string what = $"{n} windows on {work.Width}x{work.Height} at {k:0.##}x: {at}";
                    True(at.Left >= work.Left && at.Right <= work.Right && at.Top >= work.Top && at.Bottom <= work.Bottom, "whole: " + what);
                    Near(work.Left + work.Right, at.Left + at.Right, 2, "centered across: " + what); Near(work.Top + work.Bottom, at.Top + at.Bottom, 2, "and down: " + what);
                }
        // Windows' own list of its desktops
        var ids = Desktops.Ids(SwitchRig.A.ToByteArray().Concat(SwitchRig.B.ToByteArray()).Concat(new byte[] { 1, 2 }).ToArray()); Eq(2, ids.Count, "two desktops"); Eq(SwitchRig.B, ids[1], "in order"); Eq(0, Desktops.Ids(null).Count, "none said");
        Eq("Desktop 2", Desktops.NameOf(null, 1), "without a name"); Eq("Work", Desktops.NameOf(" Work ", 1), "with one"); True(Desktops.List().Count >= 1 && Desktops.List().Any(d => d.Current), "and on this computer there's always one you're on");
    }

    [Scenario("Caps Lock and the language keys reach their notices from the keyboard's hook, which is there instead of raw input: with both, Windows doesn't call the hook while a window of Isola's is in front")]
    public static void SwitchKeysSeen()
    {
        var r = new AltTabRig(); var seen = new List<string>(); r.Keys.Seen = (vk, up) => seen.Add($"{vk:X}{(up ? " up" : "")}");
        False(r.Press(0x14), "Caps Lock goes on to everyone"); r.Release(0x14); Eq("14", string.Join(",", seen), "and is seen once, as it goes down"); seen.Clear();
        r.Press(kAlt); r.Press(kShift); r.Release(kShift); r.Release(kAlt); Eq("A0 up,A4 up", string.Join(",", seen), "Alt+Shift as it's let go"); seen.Clear();
        r.Press('A'); r.Release('A'); r.Press(kTab); r.Release(kTab); Eq("", string.Join(",", seen), "nothing of what's typed");
        r.Keys.OnKey(0x14, 0, true, Win32.OwnButton, r.Now); Eq("", string.Join(",", seen), "nor a key Isola sends itself");
        r.Press(kAlt); r.Press(kTab); r.Release(kTab); r.Release(kAlt); Eq("A4 up", string.Join(",", seen), "a switch in between changes nothing"); Eq("began, released", r.Take(), "and it still switches");
    }

    [Scenario("a window's picture is all of it and nothing beside it: its invisible border left out, the same size put away as open")]
    public static unsafe void SwitchPictures()
    {
        // the picture's part of the window, counted from the border
        var (dest, source) = WindowSwitcher.Cut(new Box(10, 20, 200, 100), new Box(0, 0, 1000, 1000), 800, 400, 1.5f, 11, 0);
        Eq(new RECT(15, 30, 315, 180), dest, "where it goes, in pixels"); Eq(new RECT(11, 0, 811, 400), source, "all of it, from inside its border");
        (dest, source) = WindowSwitcher.Cut(new Box(10, 20, 200, 100), new Box(0, 70, 1000, 1000), 800, 400, 1, 11, 2);
        Eq(new RECT(10, 70, 210, 120), dest, "its lower half in a scrolled list"); Eq(new RECT(11, 202, 811, 402), source, "is the window's lower half");
        // a real one, open and put away
        nint was = Win32.SetThreadDpiAwarenessContext(-4);   // real pixels, as Isola itself runs
        nint h = Win32.CreateWindowExW(Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE, "Static", "picture", 0x00CF0000, 60, 60, 640, 420, 0, 0, 0, 0);
        try
        {
            int hidden = 1; Eq(0, Win32.DwmSetWindowAttribute(h, 13 /*DWMWA_CLOAK*/, &hidden, sizeof(int)), "never drawn: it flashed in the corner of the screen on every run");
            Win32.ShowWindow(h, 4 /*as it is, without the keyboard*/);
            RECT seen; if (Win32.DwmGetWindowAttribute(h, Win32.DWMWA_EXTENDED_FRAME_BOUNDS, &seen, (uint)sizeof(RECT)) != 0) return;
            var open = OpenWindows.Placed(h); Eq(seen, open, "open: what's seen of it");
            Win32.ShowWindow(h, 7 /*put away, without the keyboard*/); True(Win32.IsIconic(h), "put away");
            var away = OpenWindows.Placed(h); Near(open.Width, away.Width, 2, "as wide put away"); Near(open.Height, away.Height, 2, "and as tall");
        }
        finally { Win32.DestroyWindow(h); Win32.SetThreadDpiAwarenessContext(was); }
        // put away, and Windows has let go of its picture (as after a game had the screen): its icon, not Windows' white card
        True(WindowSwitcher.Blank(true, 300, 181, new RECT(0, 0, 386, 293)), "a small window's"); True(WindowSwitcher.Blank(true, 300, 181, new RECT(0, 0, 2880, 1740)), "a maximized one's");
        False(WindowSwitcher.Blank(true, 386, 293, new RECT(0, 0, 386, 293)), "its own picture"); False(WindowSwitcher.Blank(true, 2880, 1740, new RECT(-7, 0, 2887, 1747)), "give or take a border"); False(WindowSwitcher.Blank(false, 300, 181, new RECT(0, 0, 900, 700)), "one that shows is always live");
        // the switcher is gone at once, with no fade, before one that fills its screen comes forward
        RECT screen = new(1920, 0, 3840, 1080);
        True(WindowSwitcher.Fills(new RECT(1920, 0, 3840, 1080), screen), "a borderless game"); True(WindowSwitcher.Fills(new RECT(1912, -8, 3848, 1088), screen), "a bit over it");
        False(WindowSwitcher.Fills(new RECT(1912, -8, 3848, 1040), screen), "a maximized window leaves the taskbar"); False(WindowSwitcher.Fills(new RECT(0, 0, 1920, 1080), screen), "one on another screen");
    }
}
