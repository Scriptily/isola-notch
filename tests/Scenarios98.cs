using Isola.Services;
using Isola.Render;
using Isola.App;
using Isola.Arrange;
using Isola.Native;
using Isola.Shell;

namespace Isola.Tests;

public static partial class Scenarios
{
    /// <summary>A hand, windows and screens, with what's drawn written down.</summary>
    internal sealed class ArrangeRig
    {
        internal sealed class Sheet : IGlass { public List<Goo.Drop> Drops = new(); public ZonePane? Zone; public nint Below; public bool Shown, Gone; public int Holes; public bool Still; public void Show(IReadOnlyList<Goo.Drop> d, IEnumerable<RECT> h, float r, float s, float o, ZonePane? z, bool still) { Still = still; Drops = d.ToList(); Holes = h.Count(); Zone = z; Shown = true; } public void Under(nint h) => Below = h; public void Hide() => Shown = false; public void Dispose() { Shown = false; Gone = true; } }
        internal sealed class Panel : IPicker { public PickerShape Shape; public (int, int)? Over; public void Show(PickerShape s, (int layout, int cell)? o) { Shape = s; Over = o; } public bool Step(double dt) => false; public void Dispose() { Shape = null; } }
        public readonly FakeScreens D; public readonly FakeDesk Desk = new(); public readonly DragRun Run; public readonly Arranger A; public readonly Config C = new() { Arrange = true }; public readonly FakeClock Clock = new();
        public readonly List<Sheet> Sheets = new(); public Panel Picker; public POINT P; public string Rooms = ""; public bool Theirs;
        public double T => Clock.Now;
        public ArrangeRig(params (nint h, RECT r)[] windows)
        {
            D = new FakeScreens(windows); A = new Arranger(D, D.Before, () => C, Clock); D.A = A.Places;
            Run = new DragRun(Desk, new DragSettings(25, 0x11, true, true, 8)) { Taken = n => A.Taken(n), Dropped = (n, on) => A.Dropped(n, on), Rested = (h, r, p) => { Sync(); A.Rested(h, r, p); }, Arrived = (h, r) => { Sync(); D.On.Remove(h); A.Arrived(h, r); }, Over = h => A.Over(h) };
            A.Now = () => Run.Now; A.Aimed = on => Run.Aimed = on; A.MakeGlass = () => { var s = new Sheet(); Sheets.Add(s); return s; }; A.MakePicker = () => Picker = new Panel(); A.Places.Room = (h, s, l, _) => Rooms = string.Join(" ", l);
            foreach (var (h, r) in windows) Desk.At[h] = r;
        }
        void Sync() { foreach (var (h, r) in Desk.At) if (!D.Max.Contains(h)) D.At[h] = r; }
        public void Tick() { Clock.Advance(0.004); Desk.Tick(); Run.Step(T); foreach (var (h, r) in D.On.ToList()) { Run.Glide(h, r, T); D.On.Remove(h); } Sync(); if (((int)(T * 250)) % 2 == 0) A.Tick(); }
        public void Press(nint h, int x, int y)
        {
            P = new(x, y); Desk.Press(h, P); var with = new Dictionary<nint, RECT>(); foreach (var g in A.Places.Groups) if (g.At.ContainsKey(h)) foreach (var o in g.At.Keys) if (o != h) with[o] = Desk.At[o];
            var works = D.All.Select(s => s.Work).ToList(); Magnet M(Func<nint, bool> also) => new(Desk.At.Where(w => w.Key != h && !D.Min.Contains(w.Key) && also(w.Key)).Select(w => (w.Key, w.Value)), works, 8);
            Run.Begin(new DragStart(h, P, Desk.At[h], D.Before.TryGetValue(h, out var b) ? b : null, 1, with, M(_ => true), M(o => !with.ContainsKey(o)), works, Theirs: Theirs));
        }
        public void To(int x, int y, double s) { int n = Math.Max(1, (int)(s / 0.004)); var a = P; for (int i = 1; i <= n; i++) { P = new(a.X + (x - a.X) * i / n, a.Y + (y - a.Y) * i / n); Desk.Pointer(P); Run.Move(P, T); Tick(); } }
        public void Wait(double s) { for (double e = T + s; T < e;) Tick(); }
        public void Up() { Run.Release(P, T); }
        public Sheet Shown => Sheets.LastOrDefault(s => s.Shown && s.Drops.Count > 0);
    }

    [Scenario("brought near another slowly the glass comes out of both and joins; let go, the window goes up to it at its height and they share an outline that stays")]
    public static void GlassJoins()
    {
        var r = new ArrangeRig((1, Win(100, 150, 500, 400)), (2, Win(900, 100, 600, 700)));
        r.Press(1, 200, 160); r.To(330, 160, 0.3); Eq(null, r.Shown, "170 away there's none"); True(r.Run.Now.Off, "it's in the hand");
        r.To(440, 160, 0.6); r.Wait(0.3); var s = r.Shown; True(s != null && s.Drops.Count == 2 && s.Holes == 1, "60 away both have a rim"); Eq((nint)1, s.Below, "right under the held one");
        var goo = new Goo(); goo.Set(s.Drops); Eq(2, goo.Lines().Count, "each its own"); r.To(462, 160, 0.3); r.Wait(0.3); goo.Set(r.Shown.Drops); Eq(1, goo.Lines().Count, "38 away it's one"); Eq(362, r.Desk.At[1].Left, "before it sticks");
        r.Desk.Late = 25; r.Up(); for (int i = 0; i < 200; i++) { r.Wait(0.008); if (r.Shown is not { } q) { True(false, $"no glass {i * 8} ms after"); break; } goo.Set(q.Drops); Eq(1, goo.Lines().Count, $"in one piece {i * 8} ms after, {r.Desk.At[1].Right}"); } r.Wait(0.5); r.Desk.Late = 0; Eq(Win(392, 100, 500, 700), r.Desk.At[1], "beside it, as tall"); Eq("1+2", r.D.Groups, "together"); True(r.Shown is { Drops.Count: 2 } && r.Sheets.Count(x => x.Shown) == 1, "and the glass stays, once");
        int moves = r.Desk.Puts; r.Wait(1); True(!r.A.Moving && r.Desk.Puts == moves, "with nothing left to do");
        // pulled off again
        r.Press(1, 500, 110); r.To(506, 112, 0.1); Eq(Win(392, 100, 500, 700), r.Desk.At[1], "it takes a pull"); r.To(500, 300, 0.4); Eq((500, 700), (r.Desk.At[1].Width, r.Desk.At[1].Height), "then it comes along, in the size it was given there"); r.To(300, 420, 0.4); r.Wait(0.4); r.Up(); r.Wait(1);
        Eq(("", null), (r.D.Groups, r.Shown), "apart, and no glass"); True(!r.A.Moving, "still");
    }

    [Scenario("past another window quickly there's no glass, with Ctrl there's none either, nor with it turned off, and put down it's no taller than it was")]
    public static void GlassOnlyWhenMeant()
    {
        var r = new ArrangeRig((1, Win(100, 750, 300, 200)), (2, Win(700, 100, 500, 600))); int seen = 0;
        r.Press(1, 200, 760); r.To(260, 740, 0.05); for (int i = 0; i < 30; i++) { r.To(r.P.X + 40, 740, 0.012); if (r.Shown != null) seen++; } True(seen < 6, $"on its way past: {seen}"); r.Wait(0.3); r.Up(); r.Wait(1.5);
        foreach (var how in new[] { "ctrl", "off" })
        {
            var q = new ArrangeRig((1, Win(100, 150, 500, 400)), (2, Win(900, 100, 600, 700))); if (how == "off") q.C.ArrangeGlass = false;
            q.Press(1, 200, 160); if (how == "ctrl") q.Desk.Keys.Add(0x11); q.To(480, 160, 0.8); q.Wait(0.5); Eq(null, q.Shown, how); q.Up(); q.Wait(1.2); Eq(400, q.Desk.At[1].Height, $"{how}: only put down"); True(!q.A.Moving, how);
        }
    }

    [Scenario("at a side the place shows and letting go there takes it, with the size kept for later; the layouts come out at the top middle and a place in them works the same")]
    public static void DroppedInPlaces()
    {
        var r = new ArrangeRig((1, Win(300, 300, 500, 400)), (2, Win(900, 200, 600, 700)));
        r.Press(1, 400, 310); r.To(3, 500, 0.4); r.Wait(0.4); var z = r.Sheets.Last(x => x.Shown).Zone; True(z is { Opacity: > 0.95f, L: > -1 and < 1, R: > 950 and < 960 }, $"half of the screen: {z}"); True(r.Run.Aimed, "nothing pulls meanwhile");
        r.Up(); r.Wait(1); Eq(r.D.Cell(0, 0, 6, 12), r.Desk.At[1], "there"); Eq("6,0-12,12", r.Rooms, "with room offered"); Eq(Win(300, 300, 500, 400), r.D.Before[1], "and its size kept"); True(!r.Run.Aimed && !r.A.Moving && r.Sheets.All(x => !x.Shown || x.Zone == null), "nothing left over");
        // to the layouts
        r.Press(2, 1000, 210); r.To(960, 8, 0.4); True(r.Picker?.Shape == null, "not for one passing by"); r.Wait(0.15); True(r.Picker?.Shape != null, "they're there"); var pick = r.Picker.Shape; var cell = pick.Place(3, 2); var at = new POINT(pick.On.Left + (int)cell.CX, pick.On.Top + (int)cell.CY);
        r.To(at.X, at.Y, 0.2); r.Wait(0.3); Eq(((int, int)?)(3, 2), r.Picker.Over, "the lower right one of the fourth"); r.Up(); r.Wait(1); Eq(r.D.Cell(6, 6, 12, 12), r.Desk.At[2], "there"); Eq("6,0-12,6", r.Rooms, "the place left in that layout: the left half is taken");
        // away again before letting go: nothing
        var q = new ArrangeRig((1, Win(300, 300, 500, 400))); q.Press(1, 400, 310); q.To(3, 500, 0.4); q.To(700, 500, 0.4); q.Wait(0.5); True(q.Sheets.All(x => !x.Shown), "the pane is gone"); q.Up(); q.Wait(0.5); Eq(500, q.Desk.At[1].Width, "as it was"); True(!q.Run.Aimed, "and it sticks again");
        q.D.Fixed.Add(1); q.Press(1, 700, 410); q.To(3, 500, 0.4); q.Wait(0.2); True(!q.Run.Aimed, "one that can't be sized is offered no half"); q.Run.GiveUp(q.T); q.Wait(1); True(!q.A.Moving && q.A.Places.Held == 0, "and given up it's all over");
    }

    [Scenario("a window closed, or given up with Esc, in the middle of a drag leaves nothing on the screen, and one of a group goes back to it")]
    public static void DragEndsAnyhow()
    {
        var r = new ArrangeRig((1, Win(300, 100, 500, 700)), (2, Win(808, 100, 600, 700))); r.A.Places.Rested(1, r.Desk.At[1], new Pull(0, 0, true, true, 2, 0)); Eq("1+2", r.D.Groups, "together"); r.Wait(0.2);
        r.Press(1, 400, 110); r.To(300, 300, 0.4); r.Wait(0.2); Eq("", r.D.Groups, "in the hand it's out"); r.Run.GiveUp(r.T); r.Wait(1); Eq(("1+2", Win(300, 100, 500, 700)), (r.D.Groups, r.Desk.At[1]), "Esc: back in it"); True(r.Shown != null && !r.A.Moving, "with its glass");
        r.Press(1, 400, 110); r.To(300, 300, 0.4); r.Desk.At.Remove(1); r.D.At.Remove(1); r.Wait(1); True(!r.A.Moving && r.Shown == null && r.A.Places.Held == 0 && r.D.Groups == "", "closed: nothing left");
        var q = new ArrangeRig((1, Win(300, 300, 500, 400))); q.Press(1, 400, 310); q.To(3, 500, 0.4); q.A.Clear(); q.Wait(0.3); q.Up(); q.Wait(1); True(!q.A.Moving && q.Sheets.All(x => !x.Shown), "turned off in the middle");
    }

    [Scenario("the Windows key and the arrows are Isola's when it's on, once per press, and everybody else's otherwise")]
    public static void ArrowKeysTaken()
    {
        var k = new ArrangeKeys(); var taken = new HashSet<int>(); string got = ""; int masks = 0; bool theirs = false; k.Pressed = a => got += a + " "; k.GivenUp = () => got += "esc "; k.Theirs = () => theirs;
        bool Key(int vk, bool down, bool win = true, bool ctrl = false, bool shift = false, bool alt = false, long late = 0) => k.OnKey(vk, down, ctrl, shift, alt, win, taken, late, a => a(), () => masks++);
        True(!Key(0x25, true), "off"); k.On = true; True(Key(0x25, true) && Key(0x25, true) && Key(0x25, false), "kept, with its repeats and its release"); Eq(("Left ", 1), (got, masks), "one step");
        got = ""; True(!Key(0x25, true, win: false) && !Key(0x27, true, shift: true) && !Key(0x27, true, ctrl: true) && !Key(0x26, true, alt: true) && !Key('A', true), "an arrow alone, or with more held, is something else");
        True(Key(0x26, true) && Key(0x26, false, win: false), "the Windows key let go first"); Eq("Up ", got, ""); got = "";
        theirs = true; True(!Key(0x28, true), "over a game"); theirs = false; True(!Key(0x28, true), "and so are its repeats"); True(!Key(0x28, false) && Key(0x28, true) && Key(0x28, false), "the next is Isola's"); Eq("Down ", got, ""); got = "";
        True(!Key(0x27, true, late: 900) && !Key(0x27, false), "Isola isn't answering: Windows'"); True(!Key(0x1B, true, win: false), "Esc is the window's"); k.Held = true; True(Key(0x1B, true, win: false) && Key(0x1B, false, win: false), "but for one in the hand"); Eq("esc ", got, "");
    }

    [Scenario("the layouts fit every screen, each place can be hit, and the panel doesn't come for a window that's nowhere near")]
    public static void PickerFits()
    {
        foreach (var (w, t, k) in new[] { (1920, 1080, 1f), (3840, 2160, 1.5f), (1024, 768, 1f), (1080, 1920, 1f), (2880, 1800, 2f), (1280, 720, 1.5f) })
        {
            var s = new Screen(1, new RECT(100, 50, 100 + w, 50 + t), new RECT(100, 50, 100 + w, 10 + t), k); var p = new PickerShape(s, 44); True(p.On.Left >= s.Bounds.Left && p.On.Right <= s.Bounds.Right, $"{w}x{t} at {k}");
            for (int i = 0; i < p.All.Count; i++) for (int c = 0; c < p.All[i].Length; c++) { var b = p.Place(i, c); True(b.W > 4 && b.H > 4 && p.Tile(i).Contains(b.X, b.Y) && p.Tile(i).Contains(b.Right - 0.1f, b.Bottom - 0.1f), $"{w}: {i},{c} {b}"); Eq(((int, int)?)(i, c), p.At(new POINT(p.On.Left + (int)(b.CX * k), p.On.Top + (int)(b.CY * k))), "it's hit"); }
            int cx = s.Bounds.Left + w / 2; True(p.Wanted(new POINT(cx, 55), false) && p.Wanted(new POINT(cx, p.On.Bottom - 2), true) && !p.Wanted(new POINT(cx, p.On.Bottom - 2), false) && !p.Wanted(new POINT(s.Bounds.Left + 5, 55), false) && !p.Wanted(new POINT(cx, 50 + t / 2), true), "comes at the top, stays while used");
        }
    }

    [Scenario("a window put away with the arrows comes back with Up while it's fresh, whatever is in front by then; later Up is the front window's")]
    public static void ArrowsBringBack()
    {
        var r = new ArrangeRig((1, Win(300, 300, 500, 400)), (2, Win(900, 200, 600, 700))); r.A.Key(ArrangeKey.Down, 1); True(r.D.Min.Contains(1), "away"); r.Wait(0.5); r.A.Key(ArrangeKey.Up, 2); True(!r.D.Min.Contains(1) && !r.D.Max.Contains(2), "back"); 
        r.A.Key(ArrangeKey.Down, 1); r.A.Key(ArrangeKey.Up, 0); True(!r.D.Min.Contains(1), "with nothing in front too");
        r.A.Key(ArrangeKey.Up, 2); True(r.D.Max.Contains(2), "once"); r.A.Key(ArrangeKey.Down, 1); r.Wait(5); r.A.Key(ArrangeKey.Down, 2); r.A.Key(ArrangeKey.Up, 2); True(r.D.Min.Contains(1), "not after a while");
    }

    [Scenario("the glass is around the windows and never over one, not where two of them overlap either")]
    public static void GlassGoesAround()
    {
        Gfx.Init(true); RECT a = Win(100, 100, 400, 300), b = Win(300, 200, 400, 300); var goo = new Goo(); goo.Set([new(a, 8, 6, 60), new(b, 8, 6, 60)]);
        using var all = GlassSheet.Path(goo.Lines(), new(50, 50)); using var g = GlassSheet.Cut(all, [a, b], new(50, 50), 8);
        bool In(int x, int y) => g.FillContainsPoint(new System.Numerics.Vector2(x - 50, y - 50));
        True(!In(400, 300), "in both"); True(!In(150, 150) && !In(650, 450), "in one"); True(In(97, 250) && In(703, 350), "the rims"); True(!In(80, 250) && !In(720, 350), "outside");
    }

    [Scenario("pulled away from the only one it stood with, the glass of the one left behind goes; two left behind keep theirs")]
    public static void LeftAloneNoGlass()
    {
        RECT a = Win(100, 100, 400, 400), b = Win(510, 100, 400, 400), c = Win(920, 100, 400, 400), far = Win(100, 700, 400, 300);
        var m = new GlassModel(); m.Begin(1, a, [(2, b)]); m.Step(0.01, a, 0, [(2, b)], false, true); Eq(1, m.Others.Count(), "there while it's beside it");
        for (int i = 0; i < 150; i++) m.Step(0.01, far, 0, [], false, true); Eq(0, m.Others.Count(), "gone with it"); True(!m.Any, "none at all");
        m = new GlassModel(); m.Begin(1, a, [(2, b), (3, c)]); for (int i = 0; i < 150; i++) m.Step(0.01, far, 0, [], false, true); Eq(2, m.Others.Count(), "two still stand together");
    }

    [Scenario("the layouts come out under a notification the island shows by then, still only at the screen's edge, with no gap between two of them")]
    public static void PickerUnderNotice()
    {
        var r = new ArrangeRig((1, Win(300, 400, 500, 400))); float island = 30; r.A.IslandOn = _ => island;
        r.Press(1, 400, 410); r.To(900, 500, 0.3); island = 160; r.To(960, 160, 0.3); r.Wait(0.3); True(r.Picker?.Shape == null, "not yet at the notification's lower edge");
        r.To(960, 60, 0.2); r.Wait(0.3); Eq(170f, r.Picker?.Shape?.Top ?? 0, "under it"); r.To(960, 200, 0.2); True(r.Picker.Over != null, "a place under the pointer"); for (int x = 700; x <= 1220; x += 4) { r.To(x, 210, 0.01); True(r.Picker.Over != null, $"nothing at {x}"); } r.Up();
    }

    [Scenario("windows that are moved together with Shift take their glass along, in one piece")]
    public static void GlassGoesAlong()
    {
        var r = new ArrangeRig((1, Win(300, 100, 500, 700)), (2, Win(1100, 100, 600, 700))); r.Press(1, 500, 110); r.To(760, 112, 0.5); r.Wait(0.3); r.Up(); r.Wait(1.2); True(r.D.Groups != "", "together");
        r.Desk.Keys.Add(0x10); r.Press(1, r.Desk.At[1].Left + 100, 110); var goo = new Goo();
        for (int i = 1; i <= 40; i++) { r.To(r.P.X - 5, r.P.Y + 3, 0.016); var s = r.Shown; if (i < 4) continue; True(s != null, $"glass at step {i}"); goo.Set(s.Drops); Eq(1, goo.Lines().Count, $"one piece at step {i}"); foreach (var h in new nint[] { 1, 2 }) True(s.Drops.Any(d => Math.Abs(d.L - r.Desk.At[h].Left) < 12 && Math.Abs(d.T - r.Desk.At[h].Top) < 12), $"around {h} at step {i}"); }
        r.Up(); for (int i = 0; i < 100; i++) { r.Wait(0.012); True(r.Shown != null, $"on its way by itself, {i * 12} ms after"); goo.Set(r.Shown.Drops); Eq(1, goo.Lines().Count, $"one piece {i * 12} ms after"); } True(r.D.Groups != "", "and still together after");
    }

    [Scenario("Windows' own drag is ended where the pointer is on the screen, never at an edge of it (it would maximize the window), and a thin title bar is still one when the window has moved on")]
    public static void TakenOverCleanly()
    {
        var s = new RECT(-1920, 0, 0, 1080);
        Eq((-900, 244), (WindowDrag.Off(new(-900, 244), s).X, WindowDrag.Off(new(-900, 244), s).Y), "where it is"); Eq((-1912, 8), (WindowDrag.Off(new(-1920, 0), s).X, WindowDrag.Off(new(-1920, 0), s).Y), "a corner"); Eq((-9, 1071), (WindowDrag.Off(new(-1, 1079), s).X, WindowDrag.Off(new(-1, 1079), s).Y), "the other");
        int asked = 0; int Now(int hit) { asked++; return hit; }
        Eq(2, WindowDrag.Holds(2, () => Now(1)), "its title bar"); Eq(13, WindowDrag.Holds(13, () => Now(2)), "its corner"); Eq(2, WindowDrag.Holds(5, () => Now(1)), "the menu under it"); Eq(0, asked, "not asked twice");
        Eq(2, WindowDrag.Holds(1, () => Now(2)), "it came under the pointer"); Eq(1, WindowDrag.Holds(1, () => Now(1)), "a browser's tab"); Eq(1, WindowDrag.Holds(1, () => Now(12)), "not its edge by chance");
    }

    sealed class FakeSnap : ISnapSwitch { bool on; public int Sets; public FakeSnap(bool chosen) { on = Chosen = chosen; } public bool On { get => on; set { on = value; Sets++; } } public bool Chosen { get; set; } public bool Docking { get; set; } = true; public bool DockingChosen { get; set; } = true; public void Quietly(bool v) => on = v; }

    [Scenario("Windows' own snapping is off while Isola arranges, and after it's as the user had it: on, off, or changed meanwhile, also when Isola never got to put it back")]
    public static void WindowsSnapStandsAside()
    {
        var w = new FakeSnap(true); var s = new NativeSnap(w); s.Sync(false); Eq(0, w.Sets, "not touched"); s.Sync(true); True(!w.On && w.Chosen, "off, and still saved as on"); s.Sync(true); Eq(1, w.Sets, "once"); s.Sync(false); True(w.On, "back"); Eq(2, w.Sets, "and once");
        w = new FakeSnap(false); s = new NativeSnap(w); s.Sync(true); s.Sync(false); Eq((false, 0), (w.On, w.Sets), "off before, off after");
        w = new FakeSnap(true); s = new NativeSnap(w); s.Sync(true); w.Chosen = false; s.Sync(false); True(!w.On, "turned off by the user meanwhile");
        w = new FakeSnap(true); new NativeSnap(w).Sync(true); new NativeSnap(w).Sync(false); True(w.On, "after a crash, from another process");
        w = new FakeSnap(true); s = new NativeSnap(w); s.Sync(true); w.On = true; s.Sync(true); True(!w.On, "turned on by hand: aside again"); s.Sync(false); True(w.On, "and theirs after");
    }

    [Scenario("a pane of glass has a shape from the moment it's made: one without brings Windows 10's compositor down")]
    public static void GlassAlwaysShaped()
    {
        Gfx.Init(true); nint h = Win32.CreateWindowExW(Win32.WS_EX_TOOLWINDOW, "Static", "t", Win32.WS_POPUP, 0, 0, 40, 40, 0, 0, 0, 0);
        try { using var g = SeaGlass.For(h); True(g != null, "there's glass"); True(g.AddSlab().Shaped, "with a shape"); } finally { Win32.DestroyWindow(h); }
    }

    [Scenario("a new Isola has the clipboard panel, the window switcher and arranging on; what someone turned off stays off")]
    public static void WindowFeaturesOnAtFirst()
    {
        var c = new Config(); True(c.ClipboardPanel && c.ClipboardWinV && c.AltTab && c.Arrange, "on at first");
        c.AltTab = c.Arrange = c.ClipboardPanel = false;
        var back = System.Text.Json.JsonSerializer.Deserialize(System.Text.Json.JsonSerializer.Serialize(c, ConfigJson.Default.Config), ConfigJson.Default.Config); True(!back.AltTab && !back.Arrange && !back.ClipboardPanel, "off stays off");
    }

    [Scenario("windows marked in the switcher go to their places as dragged ones do: with the gap, standing together, each with its own size kept; a game's gets its part and isn't one of them")]
    public static void SwitcherSharesByPlaces()
    {
        var a = Win(100, 100, 700, 500); var d = new FakeScreens((1, a), (2, Win(900, 200, 700, 500)), (3, Win(300, 300, 640, 480)), (4, Win(0, 0, 800, 600))); d.Max.Add(2); d.Min.Add(3);
        var got = d.A.Share(d.All[0], [1, 2, 3], _ => true); d.Land(); True(got.All(g => g.sent) && got.All(g => d.At[g.h].Equals(g.at)), "each in its part");
        Eq((d.Cell(0, 0, 6, 12), d.Cell(6, 0, 12, 6), d.Cell(6, 6, 12, 12)), (d.At[1], d.At[2], d.At[3]), "a half and two quarters, maximized or put away before or not"); Eq("1+2+3", d.Groups, "they stand together"); Eq("", d.Rooms, "nothing more is offered");
        Eq((a, Win(900, 200, 700, 500), Win(300, 300, 640, 480)), (d.Before[1], d.Before[2], d.Before[3]), "and the size each had is kept");
        d = new FakeScreens((1, a), (4, Win(0, 0, 800, 600))); got = d.A.Share(d.All[0], [1, 4], h => h != 4); d.Land(); Eq((d.Cell(6, 0, 12, 12), false), (got[1].at, got[1].sent), "a game's: its part is said"); Eq(Win(0, 0, 800, 600), d.At[4], "and it's left to whoever asked"); Eq(d.Cell(0, 0, 6, 12), d.At[1], "beside it");
        True(d.A.On(1) != null && d.A.On(77) == null, "on the switcher's screen");
    }

    [Scenario("a maximized window is pulled out of that by its title bar with Windows' snapping aside: not by a click or a shaking hand, with its own size and held where it was held, and then it sticks like any other")]
    public static void PulledOutOfMaximized()
    {
        var full = new RECT(0, 0, 1920, 1040); var b = new BigPress(); b.Down(1, new(1440, 12), full, 8);
        True(b.Moved(new(1443, 14)) == null && b.Held, "a hand that shakes"); b.Drop(); True(b.Moved(new(1500, 90)) == null, "a click is over when the button comes up");
        Eq((true, false, null, null), (BigPress.Main(1, false), BigPress.Main(2, false), BigPress.Main(0, false), BigPress.Main(4 | 8, false)), "the left button"); Eq((true, false, null), (BigPress.Main(4, true), BigPress.Main(8, true), BigPress.Main(1 | 2, true)), "swapped, the right one");
        b.Down(1, new(1440, 12), full, 8); Eq(((nint)1, 1440, 0), b.Moved(new(1440, 30)) is { } m ? (m.h, m.at.X, m.frame.Left) : default, "pulled"); True(!b.Held, "once");
        var g = BigPress.Grab(new(1440, 12), full); Eq((0.75, 12), g, "three quarters along"); Eq(Win(1065, 18, 500, 400), BigPress.Under(new(1440, 30), g, 500, 400), "its own size under the pointer");
        // the pointer goes on before the program has got to it
        var h = new Hand(); h.Desk.At[1] = full; h.Desk.Max.Add(1); h.Desk.At[2] = Win(100, 100, 500, 400); h.P = new(1440, 30);
        h.Run.Begin(new DragStart(1, new(1440, 12), full, null, 1, new Dictionary<nint, RECT>(), h.Edges(1), h.Edges(1), [h.Work], g));
        h.To(1440, 80, 0.05); Eq("", h.Log, "it waits for it"); h.Desk.Max.Remove(1); h.Desk.At[1] = Win(1065, 18, 500, 400);
        h.To(1400, 200, 0.2); Eq("taken ", h.Log, "then it's in the hand"); True(!h.Desk.Took, "its program isn't told of a button it never heard of"); Eq(Win(1025, 188, 500, 400), h.Desk.At[1], "held where it was held");
        h.To(990, 112, 0.4); Eq(Win(608, 100, 500, 400), h.Desk.At[1], "and it sticks beside the other");
    }

    [Scenario("the glass's window takes no more than the glass needs at rest, and only the screens it's on while it moves: it never lies over a game on the other one")]
    public static void GlassKeepsToItself()
    {
        RECT one = new(0, 0, 1920, 1080), two = new(1920, 0, 4480, 1440); RECT[] all = [one, two]; var g = Win(2100, 100, 900, 600);
        Eq(g, GlassArea.Of(g, null, true, all), "at rest"); Eq(new RECT(1920, 0, 4480, 1439), GlassArea.Of(g, null, false, all), "in motion: its screen, but for a line");
        var a = GlassArea.Of(g, null, false, all); Eq(a, GlassArea.Of(Win(3000, 300, 900, 600), a, false, all), "it stays as it goes about there"); Eq(a, GlassArea.Of(g, a, true, all), "and as it comes to rest");
        Eq(new RECT(0, 0, 4480, 1439), GlassArea.Of(Win(1800, 300, 900, 600), a, false, all), "over to the other: both"); Eq(new RECT(1920, 0, 2820, 600), GlassArea.Of(new RECT(1920, -8, 2820, 600), null, true, all), "nothing off the screen");
        Eq(new RECT(0, 0, 1920, 1079), GlassArea.Of(new RECT(-4, -4, 1924, 1084), null, true, [one]), "a group that fills a screen isn't fullscreen"); var off = Win(9000, 9000, 50, 50); Eq(off, GlassArea.Of(off, null, true, all), "on no screen at all");
        var r = new ArrangeRig((1, Win(300, 100, 500, 700)), (2, Win(1100, 100, 600, 700))); r.Press(1, 500, 110); r.To(760, 112, 0.5); r.Wait(0.3); True(r.Sheets.Any(s => s.Shown && !s.Still), "in motion"); r.Up(); r.Wait(1.2); True(r.Sheets.Any(s => s.Shown && s.Still), "then at rest");
    }

    [Scenario("the glass is solid where a game is in sight, though the window in the hand is the one in front; on another screen, over a browser or with no game it isn't")]
    public static void GlassSolidOverGames()
    {
        RECT here = Win(0, 0, 1920, 1080), there = Win(1920, 0, 1920, 1080), small = Win(200, 200, 800, 600); int asked = 0;
        (uint, RECT, Func<bool>) W(uint pid, RECT r, bool full = false) => (pid, r, () => { asked++; return full; });
        True(GlassArea.Game([W(5, small), W(7, here)], [7], true, small), "under it"); True(GlassArea.Game([W(7, small)], [7], true, here), "in a window"); True(!GlassArea.Game([W(7, there)], [7], true, small), "on the other screen");
        True(!GlassArea.Game([W(5, here, true)], [], true, small), "no game is known"); True(!GlassArea.Game([W(5, here, true)], [7], true, small), "something else"); Eq(0, asked, "nothing more is asked while games are looked for");
        True(GlassArea.Game([W(5, small), W(6, here, true)], [], false, small), "with the strip off, what fills its screen is taken for one"); True(!GlassArea.Game([W(5, small), W(6, here)], [], false, small), "and nothing else is");
    }

    [Scenario("Windows' clipboard history has room for about 4 MB: what a new screenshot throws out of it stays in Isola's, whole; what's deleted or cleared in Win+V still goes")]
    public static void ClipThrownOutStays()
    {
        var was = Ui.Clock; Ui.Clock = new FakeClock();
        try
        {
            var day = new DateTime(2031, 4, 12, 9, 0, 0); var now = day; var h = new ClipboardHistory { WindowsHistory = true, Today = () => now, Copier = () => null, PictureThere = () => false, List = () => throw new Exception("not the real one") }; uint seq = 1; h.Sequence = () => seq;
            ClipItem Win(string id, string kind, byte seed = 0)
            {
                var i = new ClipItem { Id = id, Kind = kind, Text = kind == "image" ? "Image" : id, At = now, WindowsHad = true };
                if (kind == "image") { var b = Screenshot(900, 500, seed); ClipboardHistory.Slim(i, b, () => { var r = b; b = null; return Task.FromResult(r); }); }
                return i;
            }
            string J() => string.Join(",", h.Items.Select(i => i.Id));
            void Copied(double later) { now = now.AddSeconds(later); seq++; h.OnUpdate(); }
            Copied(1); var words = Win("words", "text"); h.Take([words], [words], false);
            Copied(120); var one = Win("one", "image", 10); h.Take([one, words], [one], false); Until(() => one.Held != null, "held whole"); True(one.Held.Length < 900 * 500 * 4 / 4, "and packed");
            Copied(180); var two = Win("two", "image", 90); h.Take([two], [two], false); Until(() => two.Held != null, "the next one too"); Eq("two,one,words", J(), "the first picture and the text are only out of Windows' list");
            True(!one.WindowsHad && one.Source == null, "Isola's own now"); var whole = one.Whole().Result; Eq((900, 500), Size(whole), "the picture in its full size");
            h.Take([two], [], false); Eq("two,one,words", J(), "and stay when the list is read again");
            // Windows may say it in two steps
            Copied(60); var three = Win("three", "image", 170); now = now.AddSeconds(0.2); h.Take([three, two], [three], false); now = now.AddSeconds(0.5); h.Take([three], [], false); Eq("three,two,one,words", J(), "thrown out a moment after");
            // deleted there, with nothing copied
            now = now.AddSeconds(20); var four = Win("four", "text"); Copied(0); h.Take([four, three], [four], false); now = now.AddSeconds(20); h.Take([four], [], false); Eq("four,two,one,words", J(), "deleted in Win+V: gone here");
            Copied(5); var five = Win("five", "text"); h.Take([five, four], [five], false); now = now.AddSeconds(1); h.Take([four], [], false); Eq("four,two,one,words", J(), "deleted right after it was copied: gone too");
            now = now.AddSeconds(30); h.Take([], [], false); Eq("two,one,words", J(), "cleared there: what it still had goes");
            // no more of them than fit in the memory they may take
            h.MaxHeld = two.Held.Length + 10; Copied(9); var six = Win("six", "text"); h.Take([six], [six], false); Eq("six,two,words", J(), "the oldest picture goes, whole or not at all");
        }
        finally { Ui.Clock = was; }
    }
    static (int, int) Size(byte[] b) { using var wic = new Vortice.WIC.IWICImagingFactory(); using var ms = new MemoryStream(b); using var d = wic.CreateDecoderFromStream(ms, Vortice.WIC.DecodeOptions.CacheOnDemand); using var f = d.GetFrame(0); return (f.Size.Width, f.Size.Height); }

    [Scenario("a copied picture too big for Windows' clipboard history is in Isola's all the same, once; one Windows took is left to it, and one marked private isn't touched")]
    public static void ClipTurnedAwayRead()
    {
        var was = Ui.Clock; Ui.Clock = new FakeClock(); string dir = Path.Combine(Path.GetTempPath(), "isola-kept-" + Guid.NewGuid().ToString("N"));
        try
        {
            byte[] Png(byte seed) => ClipPins.Packed(Screenshot(1200, 800, seed)); var paint = new ClipFrom("Paint", null);
            byte[] there = Png(10); int reads = 0; uint seq = 1; bool picture = true;
            var h = new ClipboardHistory { WindowsHistory = true, Copier = () => paint, List = () => throw new Exception("not the real one") }; h.Sequence = () => seq; h.PictureThere = () => picture; h.PictureReader = () => { reads++; return there; };
            void Copy(byte[] b) { there = b; seq++; h.OnUpdate(); }
            h.Refresh(); Pass(0.4); Copy(there); Pass(0.4); Eq(0, reads, "Windows gets its time"); Pass(0.9); Eq(1, h.Items.Count, "read by Isola"); Eq(paint, h.Items[0].From, "and from where"); Eq((1200, 800), Size(h.Items[0].Whole?.Invoke().Result ?? h.Items[0].Image), "whole");
            // Windows took this one
            Copy(Png(90)); var took = new ClipItem { Id = "w", Kind = "image", Text = "Image", At = DateTime.Now, WindowsHad = true }; ClipboardHistory.Slim(took, Screenshot(1200, 800, 90), () => Task.FromResult(Screenshot(1200, 800, 90)));
            h.Take([took], [took], false); Pass(1.3); Eq(1, reads, "not read twice"); Eq(2, h.Items.Count, "both");
            // the first again: it moves up
            Pass(2.2); string first = h.Items[1].Id; Copy(Png(10)); Pass(1.3); Eq(2, h.Items.Count, "still once"); Eq(first, h.Items[0].Id, "first in the list again");
            // Windows only got round to it after Isola had read it
            Pass(2.2); Copy(Png(170)); Pass(1.3); Eq(3, h.Items.Count, "read"); var late = new ClipItem { Id = "late", Kind = "image", Text = "Image", At = h.Items[0].At.AddSeconds(0.1), WindowsHad = true }; ClipboardHistory.Slim(late, Screenshot(1200, 800, 170), () => Task.FromResult<byte[]>(null));
            h.Take([late, took], [late], false); Eq(3, h.Items.Count, "once"); Eq("late", h.Items[0].Id, "Windows' own");
            Pass(2.2); int n = reads; Copy(null); Pass(1.3); Eq(n + 1, reads, "one marked private is asked for"); Eq(3, h.Items.Count, "and not kept"); picture = false; Copy(Png(200)); Pass(1.3); Eq(n + 1, reads, "text beside it: not a picture");
            // through a restart of Isola in the same sign-in, they're not taken for deleted
            h.Keep(new ClipKept(dir)); Pass(0.6); True(h.FlushKept(8000), "written"); Pass(0.1); var back = new ClipKept(dir).Read(); Eq(3, back.Count, "all three saved"); Eq(1, back.Count(i => !i.WindowsHad), "one is Isola's own");
            True(h.Items.All(i => i.Held == null), "nothing in memory twice"); var m = new ClipboardHistory(); Eq(1, m.Merge([], back, false).Count, "Windows' list empty: that one stays");
        }
        finally { Ui.Clock = was; try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("a huge picture doesn't hold Isola still: put back on the clipboard, pasted onto the shelf and kept from the temporary folder off its thread; past the limits it isn't pinned, held, or given a preview")]
    public static void HugePicturesSafe()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-huge-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir); var (was, passing, heavy) = (Ui.Clock, Services.ShelfStore.Passing, Services.ShelfStore.Heavy); Ui.Clock = new FakeClock();
        try
        {
            // back on the clipboard: the call is over before the picture is even read
            var bmp = Screenshot(1200, 900, 10); var gate = new TaskCompletionSource<byte[]>(); int thread = 0, me = Environment.CurrentManagedThreadId; (int, int) size = default;
            var h = new ClipboardHistory { Sequence = () => 1, ImageAgain = (s, _) => { thread = Environment.CurrentManagedThreadId; size = (s.W, s.H); return true; } };
            ClipItem Pic(string id, Func<Task<byte[]>> read) { var i = new ClipItem { Id = id, Kind = "image", Text = "Image", At = DateTime.Now }; ClipboardHistory.Slim(i, bmp, read); return i; }
            var big = Pic("big", () => gate.Task); var other = new ClipItem { Id = "t", Kind = "text", Text = "Gate 4", At = DateTime.Now }; h.Items.AddRange([other, big]);
            bool? ok = null; h.Copy(big, null, x => ok = x); Eq(null, ok, "not there yet, and nothing waited"); gate.SetResult(bmp); Until(() => ok != null, "opened"); True(ok == true, "copied"); Eq((1200, 900), size, "whole"); True(thread != me, "off the island's thread"); Eq("big", h.Items[0].Id, "and first in the list");
            var lost = Pic("lost", () => Task.FromResult<byte[]>(null)); size = default; ok = null; h.Copy(lost, null, x => ok = x); Until(() => ok != null, "an answer"); True(ok == false && size == default, "gone from everywhere: it says so rather than paste a stamp");
            // pins
            big.Size = ClipPins.MaxImageBytes + 1; False(ClipPins.CanPin(big), "too big to pin"); big.Size = 9_000_000; True(ClipPins.CanPin(big), "this one isn't");
            var pins = new ClipPins(Path.Combine(dir, "pins.json")); for (int i = 0; i < 10; i++) pins.Items.Add(new PinnedClip { Kind = "image", Image = new byte[11_500_000] }); False(pins.Toggle(big), "no room for more"); True(pins.Toggle(other), "a text always fits"); LaterFile.Flush();
            // the shelf
            Services.ShelfStore.Heavy = 1000; string temp = Path.Combine(dir, "temp"), home = Path.Combine(dir, "home"); Directory.CreateDirectory(temp); Directory.CreateDirectory(home); Services.ShelfStore.Passing = p => p.StartsWith(temp);
            var shelf = new ShelfStore(Path.Combine(home, "shelf.json")); True(shelf.AddImage(ClipPins.Packed(bmp)), "taken"); Eq(0, shelf.Items.Count, "still being written"); Until(() => shelf.Items.Count == 1, "then it's there"); Eq((1200, 900), Size(File.ReadAllBytes(shelf.Items[0].Path)), "whole");
            string film = Path.Combine(temp, "film.mp4"); File.WriteAllBytes(film, new byte[50_000]); shelf.Add([film]); Eq(film, shelf.Items[0].Path, "on the shelf at once"); Until(() => shelf.Items[0].Path != film, "its own copy a moment later"); Eq(50_000L, new FileInfo(shelf.Items[0].Path).Length, "all of it");
            string gone = Path.Combine(temp, "gone.mp4"); File.WriteAllBytes(gone, new byte[50_000]); shelf.Add([gone]); shelf.Items.RemoveAt(0); string own = Path.Combine(home, "shelf", "files"); Until(() => { Thread.Sleep(30); return Directory.GetFiles(own).Length == 1; }, "taken off meanwhile: no copy is left");
            // a preview: by what its header says, before anything is opened
            var head = ClipPins.Packed(Screenshot(60, 40, 1)); void Dots(int w, int hh) { System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(16), w); System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(20), hh); uint c = Crc32(head.AsSpan(12, 17)); System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(29), c); }
            using var wic = new Vortice.WIC.IWICImagingFactory(); Dots(30000, 20000); string why = null; try { PictureLoader.Small(wic, null, head); } catch (Exception ex) { why = ex.Message; } True(why?.Contains("too big") == true, "600 million dots: " + why);
            Dots(60, 40); Eq(60, PictureLoader.Small(wic, null, head).w, "the same one with its real size");
        }
        finally { Ui.Clock = was; Services.ShelfStore.Passing = passing; Services.ShelfStore.Heavy = heavy; LaterFile.Flush(); try { Directory.Delete(dir, true); } catch { } }
    }
    static uint Crc32(ReadOnlySpan<byte> b) { uint c = ~0u; foreach (byte x in b) { c ^= x; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; } return ~c; }

    [Scenario("an app's sound taken away as it's read (a browser going on to its next video) is an ended measurement, not the end of Isola")]
    public static void SoundTakenAway()
    {
        float[] f = null; nint page = VirtualAlloc(0, 8192, 0x3000, 4);
        try
        {
            unsafe { for (int i = 0; i < 2048; i++) ((float*)page)[i] = i; }
            True(ProcessCapture.Samples(page, 480, ref f), "there: read"); Eq(959f, f[959], "all of it");
            True(VirtualFree(page + 4096, 4096, 0x4000), "half of it taken back"); False(ProcessCapture.Samples(page + 2048, 480, ref f), "the end of it is gone"); True(ProcessCapture.Samples(page, 480, ref f), "the start isn't");
        }
        finally { VirtualFree(page, 0, 0x8000); }
        False(ProcessCapture.Samples(page, 480, ref f), "all of it gone"); False(ProcessCapture.Samples(0, 480, ref f), "nothing handed over"); False(ProcessCapture.Samples(page, 0, ref f), "no sound in it"); False(ProcessCapture.Samples(page, uint.MaxValue, ref f), "a length that can't be");
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern nint VirtualAlloc(nint at, nuint size, uint type, uint protect);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool VirtualFree(nint at, nuint size, uint type);

    [Scenario("the edge between two joined windows pulled, and one of them slow to follow: they're where they belong once both lie still, not after a fixed moment, and they stay together")]
    public static void SlowNeighborStays()
    {
        var c = new Coming([1, 2], 10); var fast = Win(0, 0, 700, 800);
        Dictionary<nint, RECT> At(double t) => new() { [1] = fast, [2] = Win(700 + Math.Max(0, (int)(200 - (t - 10) * 500)), 0, 900, 800) };   // 0.4 s until it's there
        double t = 10; while (!c.Still(At(t), t) && t < 14) t += 0.008;
        True(t is > 10.5 and < 10.62, $"a moment after the last of them: {t - 10:0.00} s"); Eq(700, At(t)[2].Left, "where it belongs");
        var never = new Coming([1], 10); int n = 0; t = 10; while (!never.Still(new() { [1] = Win(n++, 0, 500, 500) }, t)) t += 0.008; True(t is > 11.9 and < 12.1, $"one that never rests isn't waited for: {t - 10:0.00} s");
        var there = new Coming([1], 10); t = 10; while (!there.Still(new() { [1] = fast }, t)) t += 0.008; True(t < 10.2, "there already: no wait to speak of");
    }

    [Scenario("a window put beside a game: pulling the edge between them, or moving the two with Shift, never sizes or moves the game")]
    public static void GameBesideStays()
    {
        var r = Win(0, 0, 100, 100); Standing G(params nint[] w) => new(w.ToDictionary(h => h, _ => r));
        Eq("3", string.Join(",", WindowDrag.Along([G(1, 2, 3), G(4, 5)], 1, h => h != 2)), "the other window comes along, the game doesn't");
        Eq("", string.Join(",", WindowDrag.Along([G(1, 2)], 1, h => h != 2)), "beside the game alone, it goes by itself");
        Eq("5", string.Join(",", WindowDrag.Along([G(1, 2, 3), G(4, 5)], 4, _ => true)), "others as ever");
    }

    [Scenario("a finger pulls a maximized window out: Windows' part of it is ready while the mouse lies still, gone at its next move, and never left behind")]
    public static void FingerPullsMaximized()
    {
        var w = new FakeSnap(true); var s = new NativeSnap(w); var f = new FingerReady(); double t = 10; bool there = true; bool Due(double at) => f.Due(at, () => there);
        True(!Due(t) && double.IsPositiveInfinity(f.Wait(t)), "no maximized window or no touchscreen: nothing"); s.Finger(true); True(w.On && w.Docking, "not while Windows snaps by itself");
        s.Sync(true); int told = w.Sets; f.Begin(t); True(!Due(t + 0.5) && f.Wait(t + 0.5) is > 0.6 and < 0.8, "the mouse was just there"); True(Due(t + 1.3) && !Due(t + 1.4), "once");
        s.Finger(true); True(w.On && !w.Docking && s.Ours, "Windows lets it go, and snaps nothing at the edges"); s.Sync(true); True(w.On && !w.Docking, "and that isn't undone for being on"); 
        True(f.Mouse(t + 2), "the mouse moved"); s.Finger(false); True(!w.On && w.Docking, "all of it aside again"); Eq(told, w.Sets, "without a word to every program"); True(!f.Mouse(t + 2.1) && !Due(t + 3) && Due(t + 3.4), "and ready again after");
        f.Mouse(t + 4); there = false; True(!Due(t + 6) && double.IsPositiveInfinity(f.Wait(t + 6)), "no touchscreen: nothing to wait for"); there = true; True(!Due(t + 7), "until"); f.Mouse(t + 7); True(Due(t + 9), "one was plugged in");
        s.Finger(true); s.Sync(false); True(w.On && w.Docking && !s.Ours, "turned off: as the user had it"); True(f.End() && !f.End(), "no maximized one left"); s.Finger(false); True(w.On && w.Docking, "nothing after that");
        w = new FakeSnap(false); s = new NativeSnap(w); s.Sync(true); s.Finger(true); True(w.On, "ready too with Windows' snapping off by choice"); s.Sync(false); True(!w.On && w.Docking, "and off again after");
        w = new FakeSnap(false); s = new NativeSnap(w); s.Sync(true); s.Finger(true); new NativeSnap(w).Sync(false); True(!w.On && w.Docking, "Isola was ended meanwhile: put back by who looks after it");
    }

    [Scenario("the layouts under the island slide with it as it grows and shrinks, and what a still hand is on stays chosen meanwhile")]
    public static void PickerSlidesWithIsland()
    {
        var r = new ArrangeRig((1, Win(300, 300, 500, 400))); float island = 34; r.A.IslandOn = _ => island;
        r.Press(1, 400, 310); r.To(960, 3, 0.4); r.Wait(0.3); True(r.A.PickingForTest, "there"); Eq(44f, r.A.ShapeForTest.Top, "under it");
        var b = r.A.ShapeForTest.On; var place = r.A.ShapeForTest.Place(1, 0); int x = b.Left + (int)(place.X + place.W / 2), y = b.Top + (int)place.Y + 6; r.To(x, y, 0.3); r.Wait(0.1); Eq((1, 0), r.Picker.Over, "on the second one's left part"); var aim = r.A.AimForTest;
        float last = r.Picker.Shape.Top; for (int i = 0; i < 60; i++) { island = 34 + 96 * Math.Min(1, i / 40f); r.Wait(0.008); float at = r.Picker.Shape.Top; Near(island + 10, at, 3, "in step with it"); True(at >= last, "no jump back"); last = at; Eq((1, 0), r.Picker.Over, $"still chosen, {at:0} down"); }
        Eq(aim, r.A.AimForTest, "and that's where it would go"); r.To(x + 40, y + 100, 0.2); r.Wait(0.05); True(r.Picker.Over is { } o && o != (1, 0) || r.Picker.Over == null, "the hand moves on: what's under it");
        for (int i = 0; i < 50; i++) { island = Math.Max(34, island - 4); r.Wait(0.008); } Eq(44f, r.Picker.Shape.Top, "and up again");
        var p = r.Picker.Shape; Eq((0, 0), p.At(new POINT(p.On.Left + 2, p.On.Top + 2)), "the panel's corner is its nearest place"); Eq(null, p.At(new POINT(p.On.Left + 2, p.On.Bottom + 6)), "beside it is nothing");
    }

    [Scenario("the other windows offered beside one that took two thirds: the panel fits a narrow place, and doesn't come where it couldn't be read")]
    public static void OfferFitsNarrow()
    {
        foreach (var (w, h) in new[] { (427f, 672f), (340f, 500f), (629f, 672f) })
        {
            var v = new Isola.Island.SwitchView(new FakeClock()); v.Open(Enumerable.Range(0, 3).Select(i => SwitchRig.Win(i)).ToList(), [], 0, true, false); (float pw, float ph) = v.Size(w, h); True(pw > 200 && pw <= w && ph <= h, $"{pw}x{ph} in {w}x{h}");
        }
        True(WindowSwitcher.Roomy(640, 144) && !WindowSwitcher.Roomy(420, 144) && WindowSwitcher.Roomy(420, 96), "a third of a 1280 screen at 150% is too narrow");
    }

    [Scenario("a window that doesn't say what it's held by is held by the edge the hand is at")]
    public static void EdgeByPlace()
    {
        var f = new RECT(1284, 12, 1908, 996); foreach (var (x, y, hit) in new[] { (1276, 600, 10), (1285, 600, 10), (1300, 600, 0), (1600, 40, 0), (1915, 500, 11), (1600, 1000, 15), (1600, 5, 12), (1280, 5, 13), (1912, 1002, 17), (1910, 8, 14), (1280, 1000, 16), (1200, 600, 0) })
            Eq(hit, WindowDrag.Edge(f, new POINT(x, y), 18), $"at {x},{y}");
    }

    [Scenario("a window whose title bar is at the top already doesn't bring the layouts on its way down, only when it's brought up again")]
    public static void PickerNotOnTheWayDown()
    {
        var r = new ArrangeRig((1, Win(400, 0, 1100, 700))); r.A.IslandOn = _ => 34; r.Press(1, 960, 14); r.To(960, 80, 0.35); True(!r.A.PickingForTest, "slowly down"); r.To(960, 180, 0.3); r.Wait(0.2); True(!r.A.PickingForTest && r.Picker?.Shape == null, "and further");
        r.To(960, 20, 0.3); r.Wait(0.3); True(r.A.PickingForTest, "up again"); r.To(960, 500, 0.2); r.Up(); r.Wait(1);
        r = new ArrangeRig((1, Win(400, 0, 1100, 700))); r.Press(1, 960, 14); r.To(970, 1, 0.1); r.Wait(0.3); True(r.A.PickingForTest, "to the very edge from there");
        True(WindowDrag.OfTouch(3, 0xFF51578F) && WindowDrag.OfTouch(3, 0xFF515702) && WindowDrag.OfTouch(0x13, 0x9C86) && WindowDrag.OfTouch(0x13, 0x86) && !WindowDrag.OfTouch(0, 0) && !WindowDrag.OfTouch(1, 0) && !WindowDrag.OfTouch(1, 0xFFC3D449), "a finger that's told of as a mouse isn't one");
    }

    [Scenario("in the switcher the selection is in the island's accent color, whatever that is, and the pointer is the plain one over windows and desktops, a hand over their buttons")]
    public static void SwitcherAccentAndPointer()
    {
        foreach (uint hex in new[] { 0x30d158u, 0xff6b9du })
        {
            using var r = new SwitchRig(5, SwitchRig.Three(), stays: true); var accent = Col.Legible(Col.Hex(hex)); r.View.Accent = () => accent; r.Step(0.3);
            var on = r.View.Selected; var b = r.View.Ux.Find("win:" + on.Hwnd).Box; float k = 1.5f; var (pr, pg, pb) = r.Off.Pixel((int)((b.X + 1.2f) * k), (int)(b.CY * k));
            True(Math.Abs(pr - accent.R * 255) < 25 && Math.Abs(pg - accent.G * 255) < 25 && Math.Abs(pb - accent.B * 255) < 25, $"its outline is {pr},{pg},{pb}, not {accent.R * 255:0},{accent.G * 255:0},{accent.B * 255:0}");
            Eq(Isola.Island.CursorKind.Arrow, r.View.Ux.CursorAt(b.CX, b.CY), "over a window"); var d = r.View.Ux.Find("desk:1").Box; Eq(Isola.Island.CursorKind.Arrow, r.View.Ux.CursorAt(d.CX, d.CY), "over a desktop");
            r.View.Ux.Move(b.CX, b.CY); r.Step(0.4); var pin = r.View.Ux.Find("win:" + on.Hwnd + ":pin").Box; Eq(Isola.Island.CursorKind.Hand, r.View.Ux.CursorAt(pin.CX, pin.CY), "over its pin");
            r.Shot("accent-" + hex.ToString("x"));
        }
    }

    const string PhoneLinkApp = Services.PhoneLink.Package + "!App";
    static Services.NotificationItem From(string app, string id = null, string bundle = null, uint n = 1, int daysAgo = 0, params string[] lines)
    {
        var it = new Services.NotificationItem { Id = n, App = app, AppId = id ?? (bundle != null ? PhoneLinkApp : app + ".id"), At = DateTime.Now.AddDays(-daysAgo) };
        Services.NotificationFeed.Shape(it, lines.Length > 0 ? lines.ToList() : bundle != null ? new() { app, "Sam", "hi" } : new() { "Sam", "hi" }, bundle);
        return it;
    }

    [Scenario("the apps that notify join a list by themselves: a phone's app apart from the PC's of the same name, texts as Messages, calls not at all; a second id of the same name is the same app")]
    public static void AppsJoinTheList()
    {
        var c = new Config(); var pc = From("WhatsApp", "5319.WhatsApp!App"); var phone = From("WhatsApp", bundle: "net.whatsapp.WhatsApp"); var text = From("Phone Link", PhoneLinkApp); var call = From("Phone Link", PhoneLinkApp, null, 1, 0, "Sam", "Incoming call"); call.IsCall = true;
        True(NotificationApps.Learn(c, [pc, phone, text, call]), "to be saved"); Eq("WhatsApp:False, WhatsApp:True, Messages:True", string.Join(", ", c.NotificationApps.Select(a => $"{a.Name}:{a.Phone}")), "the list");
        False(NotificationApps.Learn(c, [pc, phone, text]), "known: nothing to save each time"); NotificationApps.Learn(c, [From("Chrome", "Chrome"), From("Chrome", "Chrome.Profile1")]); Eq(4, c.NotificationApps.Count, "one Chrome");
        var on = c.NotificationApps.First(a => a.Phone && a.Name == "WhatsApp"); on.Show = false; True(!NotificationApps.Shows(c, phone) && NotificationApps.Shows(c, pc) && NotificationApps.Shows(c, text), "the phone's off, the PC's and texts on");
        c.NotificationApps.First(a => a.Name == "Chrome").Show = false; False(NotificationApps.Shows(c, From("Chrome", "Chrome.Profile2")), "off by its name with another id"); True(NotificationApps.Shows(c, From("Chrome Remote Desktop", "crd")), "not one that only starts like it");
        True(NotificationApps.Learn(c, [From("WhatsApp Beta", "5319.WhatsApp!App")]) && c.NotificationApps[0].Name == "WhatsApp Beta" && c.NotificationApps.Count == 4, "a new name, the same app");
        var old = new Config(); NotificationApps.Learn(old, [From("Mail", daysAgo: 3)]); True(NotificationApps.Learn(old, [From("Mail")]), "its first today"); Eq(DateTime.Now.Date, old.NotificationApps[0].Last, "when");
        NotificationApps.Learn(old, [From("Zed"), From("Old", daysAgo: 9), From("Ann")]); Eq("Ann Mail Zed Old", string.Join(" ", NotificationApps.Sorted(old).Select(a => a.Name)), "today's first, by name"); Eq("WhatsApp Messages", string.Join(" ", NotificationApps.Sorted(c, "phone").Select(a => a.Name).Reverse()), "found by where they come through");
        NotificationApps.Learn(old, Enumerable.Range(0, 900).Select(i => From("App " + i, "id" + i))); Eq(NotificationApps.Most, old.NotificationApps.Count, "a program with a new id each time doesn't fill the settings");
        c.NewAppsShow = c.NewAppsAnnounce = false; var fresh = From("Fresh"); False(NotificationApps.Shows(c, fresh) || NotificationApps.Announces(c, fresh), "off before it's in the list"); NotificationApps.Learn(c, [fresh]); True(c.NotificationApps[^1] is { Show: false, Announce: false }, "and in it");
        string file = Path.Combine(Path.GetTempPath(), "isola-apps-" + Guid.NewGuid().ToString("N") + ".json");
        try { c.Save(file); var back = Config.Load(file); True(Config.Same(c, back) && back.NotificationApps.Count == 5 && !back.NotificationApps.First(a => a.Phone && a.Name == "WhatsApp").Show, "saved and read"); } finally { File.Delete(file); }
        var reset = Config.Reset(c); True(reset.NotificationApps.Count == 5 && reset.NotificationApps.All(a => a.Show && a.Announce) && reset.NewAppsShow, "a reset keeps the apps, all on");
    }

    [Scenario("names typed to be left out before the list still count: found apps start turned off, and the rest are listed to be turned back on")]
    public static void TypedNamesCarryOver()
    {
        var c = new Config { NotificationMutedApps = { "Discord", "phone link", "Teams" } }; var pc = From("Discord"); var phone = From("Instagram", bundle: "com.burbn.instagram");
        False(NotificationApps.Shows(c, pc) || NotificationApps.Shows(c, phone), "off as before"); True(NotificationApps.Shows(c, From("Mail")), "others on"); NotificationApps.Learn(c, [pc, phone, From("Mail")]);
        Eq("False False True", string.Join(" ", c.NotificationApps.Select(a => a.Show)), "off in the list too"); Eq("phone link, Teams", string.Join(", ", NotificationApps.TypedOnly(c)), "still by name");
        NotificationApps.SetShow(c, c.NotificationApps[1], true); True(NotificationApps.Shows(c, phone) && !NotificationApps.Shows(c, From("TikTok", bundle: "com.zhiliaoapp.musically")), "one on, new ones still off");
        NotificationApps.SetShow(c, c.NotificationApps[0], true); True(NotificationApps.Shows(c, pc) && NotificationApps.Shows(c, From("Discord", "another.id")), "on, and its typed name gone"); Eq(2, c.NotificationMutedApps.Count, "that one only");
    }

    [Scenario("an app turned off pops up nowhere: not in Windows either while the island steps aside and Windows shows the others'; a phone app by itself, and everything's put back on the way out")]
    public static void OffIsOffInWindowsToo()
    {
        string wa = Services.PhoneLink.Package + "!YourPhoneNotifications_net.whatsapp.WhatsApp", ig = Services.PhoneLink.Package + "!YourPhoneNotifications_com.burbn.instagram", msgs = Services.PhoneLink.Package + "!YourPhoneMessages_1f";
        var j = TempJournal(); var s = new FakeBanners { Journal = j }; var clock = new FakeClock(); Ui.Reset(); Ui.Clock = clock; foreach (var k in new[] { wa, ig, msgs, PhoneLinkApp, "Mail.id", "Git.id" }) s.Values[k] = null;
        var c = new Config(); NotificationApps.Learn(c, [From("WhatsApp", bundle: "net.whatsapp.WhatsApp"), From("Phone Link", PhoneLinkApp), From("Mail"), From("Git")]); bool Off(string k) => NotificationApps.IsOff(c, k);
        var b = new WindowsBanners(s, j) { Exempt = a => a == "Git.id" && !Off(a) };
        void Wait() { for (int i = 0; i < 60; i++) { Thread.Sleep(5); clock.Now += 0.02; Ui.Drain(); Ui.RunTimers(); } }
        string On() => string.Join(" ", s.Values.Where(v => v.Value != 0).Select(v => v.Key == wa ? "wa" : v.Key == ig ? "ig" : v.Key == msgs ? "texts" : v.Key == PhoneLinkApp ? "link" : v.Key).Order());
        b.Suppress(); Eq("Git.id", On(), "the island shows them, but the one only its app can act on"); c.NotificationApps[0].Show = c.NotificationApps[3].Show = false; b.OffChanged(Off); b.Suppress(); Eq("", On(), "that one off as well");
        b.RestoreSoon("fullscreen", Off); Wait(); Eq("Mail.id ig link texts", On(), "the island steps aside: Windows shows all but the two"); False(b.Active, "stood aside"); True(File.Exists(j), "what's still off can be put back");
        c.NotificationApps[1].Show = false; b.SuppressSoon(() => true, () => false, Off); Wait(); Eq("Mail.id ig link", On(), "texts turned off meanwhile"); False(b.Active, "still aside");
        c.NotificationApps[0].Show = true; b.OffChanged(Off); Eq("Mail.id ig link wa", On(), "WhatsApp turned on again: Windows shows it"); b.SuppressSoon(() => true, () => false); Wait(); Eq("", On(), "the island's back"); True(b.Active, "at it");
        c.NotificationApps[3].Show = true; b.OffChanged(Off); Eq("Git.id", On(), "on again, left to its app"); b.RestoreSoon("fullscreen", Off); Wait(); Eq("Git.id Mail.id ig link wa", On(), "texts still off");
        Eq(1, WindowsBanners.RestoreJournal(new FakeBanners { Journal = j, Values = { [msgs] = 0 } }, j), "a crash now: the watcher puts that one back"); b.Restore("quitting"); Eq(6, s.Values.Count(v => v.Value != 0), "quitting: all as they were");
        // a game comes up while they're being turned off: the one that's to stay off is off
        c.NotificationApps[2].Show = false; b.SuppressSoon(() => true, () => false); for (int i = 0; i < 100 && !b.Busy; i++) { Thread.Sleep(2); Ui.Drain(); Ui.RunTimers(); } b.RestoreSoon("a game", Off); Wait(); Eq("Git.id ig link wa", On(), "cut short: Mail and texts off, the rest back");
    }

    [Scenario("the list hears of every notification before the island does, and of those there before Isola started")]
    public static void ListedBeforeShown()
    {
        var clock = new FakeClock(); Ui.Reset(); Ui.Clock = clock; var f = new Services.NotificationFeed(clock); var log = new List<string>();
        f.Listed += l => log.Add("list " + string.Join("+", l.Select(i => i.App))); f.Arrived += i => log.Add("show " + i.App); var a = From("Mail", n: 1); var b = From("Teams", n: 2); var d = From("Slack", n: 3);
        f.Apply([a, b]); f.Apply([a, b]); f.Apply([a, b, d]); Eq("list Mail+Teams | list Slack | show Slack", string.Join(" | ", log), "in order"); Eq(3, f.Known.Count, "all known");
    }

    [Scenario("announcing one app and not another: one turned off shows without a voice, a call of its own too, and isn't counted out loud among \"more notifications\"")]
    public static void AnnounceByApp()
    {
        var c = new Config(); var mail = From("Mail", n: 1); var sam = From("Discord", n: 2); NotificationApps.Learn(c, [mail, sam]); c.NotificationApps[0].Announce = false;
        Alert Of(Services.NotificationItem n) { var a = SoundRig.Message("notif:" + n.Id); a.Subtitle = n.App; a.Seconds = 6; App.App.Aloud(c, n, a); return a; }
        var v = new VoiceRig(c); v.R.Isl.Alert(Of(mail)); v.Go(2); Eq(0, v.Said.Count, "shown, not said"); Eq(1, v.R.Played.Count, "with its chime"); v.Go(8); v.R.Isl.Alert(Of(sam)); v.Go(2); Eq(1, v.Said.Count, "the other one is");
        var ring = From("Mail", n: 3, lines: ["Sam", "Incoming call"]); var r = Of(ring); True(r.Says == null && r.Spoken == null && r.Unsaid, "its call neither"); c.NotificationApps[0].Announce = true; True(Of(ring).Says != null, "with it on, it is"); c.NotificationApps[0].Announce = false;
        var sum = new Alert { Key = "notif:summary", Sound = Services.Sounds.Notification, Folded = 3 }; False(v.A.Takes(sum), "three that aren't to be said"); sum.FoldedAloud.AddRange(["Discord", "Discord"]); True(v.A.Takes(sum), "two that are");
        var m = new VoiceRig(c); for (uint i = 10; i < 20; i++) m.R.Isl.Alert(Of(From(i % 2 == 0 ? "Mail" : "Discord", n: i))); m.Go(40); True(m.S.Made.Any(t => t.Contains("Discord")) && !m.S.Made.Any(t => t.Contains("Mail")), "never Mail: " + string.Join(" | ", m.S.Made));
        False(m.S.Made.Any(t => t.Contains("6 ") || t.Contains("7 ") || t.Contains("8 ")), "Mail's aren't in the count: " + string.Join(" | ", m.S.Made));
        var (isl, _, clk) = NewIsland(); for (uint i = 10; i < 30; i++) { isl.Alert(Of(From(i % 2 == 0 ? "Mail" : "Discord", n: i))); clk.Advance(0.03, isl); } var many = isl.QueuedAlerts.First(q => q.Key == "notif:summary"); True(many.FoldedFrom.Contains("Mail") && many.FoldedAloud.Count > 0 && many.FoldedAloud.All(x => x == "Discord"), "shown in the summary, not said");
    }

    [Scenario("the voice has a volume of its own: half and half again as loud as it's heard, on top of the sounds' volume, and never past full scale")]
    public static void VoiceVolume()
    {
        float Vol(double level, double sounds = 1) { var v = new VoiceRig(new Config { AnnounceLevel = level, SoundLevel = sounds }); v.Send(); v.Go(2); return v.Said[0].vol; }
        double Db(double a) => 20 * Math.Log10(Vol(a) / Vol(1)); True(Math.Abs(Db(1.5) - 5.85) < 0.1, $"150% is {Db(1.5):0.0} dB up"); True(Math.Abs(Db(0.5) + 10) < 0.1, $"50% is {Db(0.5):0.0} dB down");
        True(Near(Vol(1, 0.5), Vol(1) / 2, 0.01f), "with the sounds' volume"); True(Vol(1.5, 1.5) * 8000 / 32768 <= 0.985f, "the loudest is still whole"); var c = new Config { AnnounceLevel = 9 }; c.Normalize(); Eq(1.5, c.AnnounceLevel, "at most"); c.AnnounceLevel = double.NaN; c.Normalize(); Eq(1.0, c.AnnounceLevel, "or as it was");
        var h = new VoiceRig(new Config { AnnounceLevel = 0.5 }); h.A.Hear("serena"); var h2 = new VoiceRig(); h2.A.Hear("serena"); True(h.Said[0].vol < h2.Said[0].vol / 2, "a voice tried in Settings too");
    }

    [Scenario("Settings lists the apps with a switch each for showing and announcing: the first few, all of them, or the ones searched for; icons come in as they're seen")]
    public static void AppsInSettings()
    {
        var c = new Config { Announce = true, NotificationMutedApps = { "Teams" } }; string[] pcs = ["Discord", "Mail", "Calendar", "Slack", "Steam", "Obsidian"]; string[] phones = ["WhatsApp", "Instagram", "Home Assistant", "Discord"];
        byte[] Dot(string n) { var px = new byte[16 * 16 * 4]; uint h = (uint)n.Aggregate(7, (a, ch) => a * 31 + ch); for (int i = 0; i < px.Length; i += 4) { px[i] = (byte)(h >> 3 | 64); px[i + 1] = (byte)(h >> 9 | 32); px[i + 2] = (byte)(h >> 15 | 64); px[i + 3] = 255; } return Services.Png.Encode(px, 16, 16); }
        void Tap(SettingsRig g, string id) { var z = g.W.UxForTest.Find(id); True(z?.Click != null, id + " can be pressed"); z.Click(); g.Frames(3); }
        NotificationApps.Learn(c, pcs.Select(n => From(n)).Concat(phones.Select(n => From(n, bundle: "com." + n.Replace(" ", "")))).Append(From("Phone Link", PhoneLinkApp)));
        using var r = new SettingsRig(new Hub(), c); int asked = 0; r.W.AppIconOf = a => { Interlocked.Increment(ref asked); return a.Name == "Slack" ? null : Dot(a.Name); }; r.W.GoTo("Notifications");
        r.Frames(60); for (int i = 0; i < 100 && asked < 7; i++) { Thread.Sleep(10); r.Frame(); } r.Frames(40); r.ScrollShot(230, "apps-first"); Eq(SettingsWindow.AppsShown, InView(r), "ten of them, and the rest a scroll away");
        Tap(r, "app:show:phone:com.Discord"); True(r.Cfg.NotificationApps.Count(a => !a.Show) == 1 && r.Cfg.NotificationApps.First(a => !a.Show) is { Phone: true, Name: "Discord" }, "the phone's Discord off, the PC's on");
        Tap(r, "app:say:Calendar.id"); False(r.Cfg.NotificationApps.First(a => a.Name == "Calendar").Announce, "not read out"); r.Frames(30); var held = r.W.UxForTest.Find("app:say:phone:com.Discord"); True(held?.Click == null, "one that isn't shown can't be read out");
        r.ScrollShot(330, "apps-all"); Tap(r, "app:typed:Teams"); Eq(0, r.Cfg.NotificationMutedApps.Count, "the typed one on again"); r.Frames(5); False(r.Has("app:typed:Teams"), "and gone");
        Tap(r, "apps:announce"); True(!r.Cfg.NewAppsAnnounce && r.Cfg.NotificationApps.All(a => !a.Announce), "none read out"); r.Frames(40); Tap(r, "app:say:Mail.id"); True(r.Cfg.NotificationApps.Single(a => a.Announce).Name == "Mail", "but one"); Tap(r, "apps:announce"); True(!r.Cfg.NotificationApps.Any(a => a.Announce), "all off again"); Tap(r, "apps:announce"); True(r.Cfg.NewAppsAnnounce && r.Cfg.NotificationApps.All(a => a.Announce), "all on");
        Tap(r, "app:show:new"); False(r.Cfg.NewAppsShow, "new apps start off"); r.W.SetFieldForTest("appsearch", "phone"); r.Frames(90); Eq(5, r.W.UxForTest.LiveForTest.Count(z => z.Id.StartsWith("app:show:")), "what comes through the phone"); r.ScrollShot(330, "apps-search");
        // no voice: one column. An app that comes while Settings is open joins the list there
        r.W.SetFieldForTest("appsearch", ""); r.W.WorkForTest.Announce = false; r.W.ChangedForTest(); r.Frames(90); False(r.W.UxForTest.LiveForTest.Any(z => z.Id.StartsWith("app:say:")), "nothing to announce"); r.ScrollShot(230, "apps-quiet");
        r.W.ChangedElsewhere(r.Cfg); var now = r.Cfg.Clone(); NotificationApps.Learn(now, [From("Aardvark")]); r.Cfg = now; r.W.ChangedElsewhere(now); r.Frames(60); True(r.Has("app:show:Aardvark.id"), "there at once");
        using var e = new SettingsRig(new Hub(), new Config()); e.W.GoTo("Notifications"); e.Frames(30); e.ScrollShot(230, "apps-none"); True(e.Has("app:show:new") && !e.Has("apps:list") && !e.Has("f:appsearch"), "none yet");
        e.W.GoTo("Notifications"); e.W.WorkForTest.Announce = true; e.W.ChangedForTest(); e.Frames(40); var sl = e.W.UxForTest.Find("s:annvol"); e.ScrollShot(560, "apps-volume"); True(sl?.Adjust != null, "the voice's volume"); sl.Adjust(1); e.Frames(3); Eq(1.05, e.Cfg.AnnounceLevel, "a step up");
    }

    static int InView(SettingsRig r) => r.W.UxForTest.LiveForTest.Count(z => z.Id.StartsWith("app:show:") && z.Id != "app:show:new" && r.W.AppsViewForTest.Contains(z.Box.CX, z.Box.CY));
    static SettingsRig ManyApps(int n)
    {
        var c = new Config { Announce = true }; NotificationApps.Learn(c, Enumerable.Range(1, n).Select(i => From($"App {i:000}")));
        var r = new SettingsRig(new Hub(), c); r.W.AppIconOf = _ => null; r.W.GoTo("Notifications"); r.Frames(60);
        if (r.W.UxForTest.Find("app:show:App 001.id") is { } z) { r.W.ScrollForTest(z.Box.Y - 130); r.Frames(60); }
        return r;
    }

    [Scenario("the apps' list: ten show in full, more scroll in the room of ten; the wheel moves the list and then, after a pause, the page; a page being scrolled isn't stopped by the list coming under the pointer; only the rows that show are drawn and pressed")]
    public static void AppsScrollInside()
    {
        using (var ten = ManyApps(10)) { False(ten.Has("apps:list"), "ten: nothing to scroll"); Eq(10, ten.W.UxForTest.LiveForTest.Count(z => z.Id.StartsWith("app:show:App")), "all there"); }
        using var r = ManyApps(60); var w = r.W; var ux = w.UxForTest; Box V() => w.AppsViewForTest; float Page() => ux.Find("app:show:new").Box.Y;
        Eq(10, InView(r), "ten in view"); Near(10 * 51 - 3, V().H, 0.6, "in the room of ten"); True(ux.LiveForTest.Count(z => z.Id.StartsWith("app:show:App")) <= 13, "and no more drawn"); r.Shot("apps-inside-top");
        void Wheel(int d, float dy = 0) { w.WheelPage(V().CX, V().CY + dy, d); r.Frames(4); }
        float page = Page(); Wheel(-120); r.Frames(60); Near(102, w.AppsScrollForTest, 0.5, "two rows on"); Near(page, Page(), 0.1, "the page stays"); r.Shot("apps-inside-mid");
        // a row half scrolled out isn't pressed past the list's edge, and one in view is the right one
        w.WheelPage(V().CX, V().CY, -30); r.Frames(60); var top = V(); foreach (var z in ux.LiveForTest.Where(z => z.Id.StartsWith("app:s") && z.Box.Y < top.Y && z.Box.Bottom > top.Y - 30)) True(ux.HitTest(z.Box.CX, top.Y - 2)?.Id.StartsWith("app:s") != true, "nothing of the list above it");
        var sw = ux.Find("app:show:App 007.id"); Eq(sw.Id, ux.HitTest(sw.Box.CX, sw.Box.CY)?.Id, "found where it's drawn"); sw.Click(); r.Frames(3); Eq("App 007", r.Cfg.NotificationApps.Single(a => !a.Show).Name, "that one"); Near(127.5, w.AppsScrollForTest, 0.5, "and the list stays where it was");
        // to its end in one go: the rest of the same scroll doesn't throw the page
        for (int i = 0; i < 40; i++) Wheel(-120); Near(50 * 51, w.AppsScrollForTest, 1, "at its end"); Near(page, Page(), 0.1, "with the page still there"); Eq(10, InView(r), "the last ten"); r.Shot("apps-inside-end");
        r.Frames(40); Wheel(-120); r.Frames(60); True(Page() < page - 20, "after a pause, the page goes on");
        // the page is on its way: the list under the pointer lets it pass, until a pause
        w.GoTo("About"); r.Frames(5); w.GoTo("Notifications"); r.Frames(60); const float at = 120; True(V().Y > at, "the list is further down"); for (int i = 0; i < 12 && !V().Contains(V().CX, at); i++) { w.WheelPage(V().CX, at, -120); r.Frames(6); }
        True(V().Contains(V().CX, at), "the list came under the pointer"); float before = Page(); w.WheelPage(V().CX, at, -120); r.Frames(12); True(Page() < before - 50, "still the page's"); Near(0, w.AppsScrollForTest, 0.5, "the list didn't move");
        r.Frames(40); before = Page(); w.WheelPage(V().CX, at, -120); r.Frames(60); Near(102, w.AppsScrollForTest, 0.5, "a new scroll there is the list's"); Near(before, Page(), 0.5, "not the page's");
        // looked for: from the top, and as tall as what's found
        w.SetFieldForTest("appsearch", "App 00"); r.Frames(90); Near(0, w.AppsScrollForTest, 0.01, "from the top"); False(r.Has("apps:list"), "nine found: no scrolling"); w.SetFieldForTest("appsearch", ""); r.Frames(90); Eq(10, InView(r), "all again");
        w.WheelPage(V().CX, V().CY, -240); r.Frames(60); w.GoTo("About"); r.Frames(5); True(V() == default, "no list elsewhere"); w.GoTo("Notifications"); r.Frames(30); Near(0, w.AppsScrollForTest, 0.01, "and from its top when come back to");
    }

    /// <summary>What a frame of Settings costs with 400 apps in the list: still, the list scrolled, the page scrolled, both a flick (--apps-perf [warp]).</summary>
    public static int AppsPerf(bool warp)
    {
        Gfx.Init(warp); byte[] Dot(string n) { var px = new byte[64 * 64 * 4]; for (int i = 0; i < px.Length; i += 4) { px[i] = (byte)(n.GetHashCode() + i / 64); px[i + 1] = (byte)(i >> 6); px[i + 2] = 90; px[i + 3] = 255; } return Services.Png.Encode(px, 64, 64); }
        foreach (int n in new[] { 10, 400 })
        {
            using var r = ManyApps(n); var w = r.W; w.AppIconOf = a => Dot(a.Name); r.Frames(60); var times = new List<double>(); float x = 500, y = w.AppsViewForTest is { H: > 0 } v ? v.CY : 300;
            void Run(string what, Action<int> each) { times.Clear(); GC.Collect(); long mem = GC.GetAllocatedBytesForCurrentThread(); for (int i = 0; i < 360; i++) { each(i); long t = System.Diagnostics.Stopwatch.GetTimestamp(); r.Frame(1 / 120.0); times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds); Thread.Sleep(2); } mem = GC.GetAllocatedBytesForCurrentThread() - mem; times.Sort(); Console.WriteLine($"{n,4} apps  {what,-22} median {times[180]:0.00}  95% {times[342]:0.00}  worst {times[^1]:0.00} ms  {mem / 360 / 1024} KB a frame"); }
            Run("still", _ => w.Invalidate()); Run("the page scrolled", i => { if (i % 6 == 0) w.WheelPage(x, y + (n > 10 ? 1e4f : 0), i < 180 ? -120 : 120); });
            if (n > 10) { r.Frames(90); Run("the list scrolled", i => { if (i % 6 == 0) w.WheelPage(x, y, i < 180 ? -120 : 120); }); r.Frames(90); Run("the list flung", i => { if (i % 3 == 0) w.WheelPage(x, y, i < 180 ? -960 : 960); }); }
        }
        return 0;
    }

    [Scenario("the apps' list by finger and by keyboard: it follows the finger and coasts, at its end the finger moves the page; the arrows go through every app, the list and the page following, and on past it")]
    public static void AppsTouchAndKeys()
    {
        using var r = ManyApps(40); var w = r.W; var ux = w.UxForTest; Box V() => w.AppsViewForTest; float Page() => ux.Find("app:show:new").Box.Y;
        void Swipe(float from, float to, int frames = 12, int hold = 12) { float x = V().X + 200; w.Touched(Win32.WM_POINTERDOWN, 7, x, from, r.Clock.Now); r.Frame(); for (int i = 1; i <= frames; i++) { w.Touched(Win32.WM_POINTERUPDATE, 7, x, from + (to - from) * i / frames, r.Clock.Now); r.Frame(); } r.Frames(hold); w.Touched(Win32.WM_POINTERUP, 7, x, to, r.Clock.Now); r.Frames(90); }
        float page = Page(), y = V().CY; Swipe(y, y - 150); Near(150, w.AppsScrollForTest, 8, "as far as the finger"); Near(page, Page(), 0.1, "not the page"); True(r.Cfg.NotificationApps.All(a => a.Show), "and nothing pressed");
        float was = w.AppsScrollForTest; Swipe(y, y - 150, 5, 0); True(w.AppsScrollForTest > was + 200, "thrown, it coasts on");
        w.WheelPage(V().CX, y, 120 * 60); r.Frames(90); Near(0, w.AppsScrollForTest, 0.5, "at the top"); Swipe(y, y + 120); Near(0, w.AppsScrollForTest, 0.5, "pulled down there, it stays"); True(Page() > page + 60, "and the page comes down");
        // by keyboard from the first switch to the last, and out of the list
        var ids = new List<string>(); ux.FocusOn("app:show:App 001.id"); r.Frames(30);
        for (int i = 0; i < 41; i++)
        {
            ids.Add(ux.Focused); var z = ux.Find(ux.Focused); True(z.Box.CY > 0 && z.Box.CY < SetH, ux.Focused + " is in the window");
            if (z.Id != "app:show:new") True(V().Contains(z.Box.CX, z.Box.CY), z.Id + " is in the list's box"); w.KeyForTest(0x28); r.Frames(24);
        }
        Eq(string.Join(" ", Enumerable.Range(1, 40).Select(i => $"app:show:App {i:000}.id").Append("app:show:new")), string.Join(" ", ids), "one by one, then the row after the list");
        ux.FocusOn("app:show:new"); r.Frames(40); w.KeyForTest(0x26); r.Frames(40); Eq("app:show:App 040.id", ux.Focused, "and back up into it"); w.KeyForTest(0x20); r.Frames(3); Eq("App 040", r.Cfg.NotificationApps.Single(a => !a.Show).Name, "Space turns it off");
        // the page's own controls aren't taken for the list's
        ux.FocusOn("app:show:new"); r.Frames(30); float sc = w.AppsScrollForTest; w.KeyForTest(0x28); r.Frames(30); True(ux.Focused != "app:show:new", "on down the page"); Near(sc, w.AppsScrollForTest, 0.5, "the list stays"); True(sc > 1000, "at its end"); ux.FocusOn("f:appsearch"); r.Frames(60); Near(sc, w.AppsScrollForTest, 0.5, "nor for the search box above it"); True(ux.Find("f:appsearch").Box.Y > 0, "which the page shows");
    }

    [Scenario("a still list on a page that glides: its text glides with the page, and so does what comes after it; the page is the scrolling part again when the list ends")]
    public static void ListInAPage()
    {
        using var off = new Offscreen(400, 400); Box page = new(0, 0, 400, 400), list = new(20, 100, 300, 200);
        off.Draw(c =>
        {
            c.MovingText = true; c.FadeScroll(page, 40, 400); True(c.MovingText, "the page glides"); Eq(page, c.Scrolling, "in the page");
            c.FadeScroll(list, 10, 100); c.MovingText = false; True(c.MovingText, "with the still list on it"); Eq(list, c.Scrolling, "in the list");
            c.Unfade(); True(c.MovingText, "and what comes after it"); Eq(page, c.Scrolling, "back in the page"); c.Unfade(); False(c.MovingText, "until the page ends"); Eq(null, c.Scrolling, "in nothing");
            c.FadeScroll(page, 40, 400); c.FadeScroll(list, 10, 100); c.MovingText = true; True(c.MovingText, "the list alone glides"); c.Unfade(); False(c.MovingText, "not the page"); c.Unfade();
        });
    }

    [Scenario("the selected item in the clipboard panel is outlined in the island's accent color, whatever that is")]
    public static void ClipPanelAccent()
    {
        foreach (uint hex in new[] { 0xe08a6cu, 0x30d158u })
        {
            using var r = new ClipRig(); var accent = Col.Legible(Col.Hex(hex)); r.View.Accent = () => accent; r.Key(0x28); r.Step(0.4); var b = r.View.Ux.Find("row:1").Box;
            var (pr, pg, pb) = r.Off.Pixel((int)((b.X + 0.75f) * 2), (int)(b.CY * 2)); r.Shot("accent-" + hex.ToString("x"));
            True(Math.Abs(pr - accent.R * 255) < 25 && Math.Abs(pg - accent.G * 255) < 25 && Math.Abs(pb - accent.B * 255) < 25, $"its outline is {pr},{pg},{pb}, not {accent.R * 255:0},{accent.G * 255:0},{accent.B * 255:0}");
            r.Open(Services.Glyphs.Emoji); r.Shot("accent-emoji-" + hex.ToString("x"));
        }
    }
}
