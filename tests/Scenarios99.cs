using System.Reflection;
using Isola.App;
using Isola.Arrange;
using Isola.Native;
using Isola.Island;
using Isola.Services;
using Isola.Shell;
using Launcher = Isola.Island.Launcher;

namespace Isola.Tests;

public static partial class Scenarios
{
    [Scenario("a window whose program is slow to move it slides on all the same after it's thrown, as far as with the mod, and the throw ends: nothing is left waiting for it")]
    public static void ThrowBusyWindow()
    {
        foreach (int late in new[] { 0, 1, 3, 8 })
        {
            var h = new Hand { T = 1000 }; h.Work = new(0, 0, 8000, 1040); h.Desk.At[1] = Win(300, 300, 400, 300); h.Desk.Late = late;
            h.Press(1, 400, 310); h.To(700, 330, 0.2); int at = h.Desk.At[1].Left; h.Up(); True(h.Log.EndsWith("thrown "), $"{late} late: {h.Log}");
            h.Wait(1.5); int went = h.Desk.At[1].Left - 600; True(went is > 130 and < 175, $"{late} late it slid {went}, the mod 156"); True(h.Log.EndsWith("thrown rested ") && !h.Run.Busy, $"{late} late, and lies still: {h.Log}");
        }
        // hardly anybody lets go at full speed
        var s = new Hand(); s.Work = new(0, 0, 8000, 1040); s.Desk.At[1] = Win(300, 300, 400, 300); s.Press(1, 400, 310); s.To(800, 310, 0.25); s.Wait(0.05); s.Up(); s.Wait(1.5); True(s.Desk.At[1].Left - 700 is > 120 and < 190, $"let go just after the hand stopped: {s.Desk.At[1].Left - 700}");
        s.Log = ""; s.Press(1, s.Desk.At[1].Left + 100, 310); s.To(s.P.X + 300, 310, 0.2); s.Wait(0.15); s.Up(); True(s.Log.EndsWith("dropped rested "), $"held still it's put down: {s.Log}");
        // its window goes, or is taken hold of again, on the way
        foreach (bool gone in new[] { true, false })
        {
            var g = new Hand(); string over = ""; g.Run.Over = w => over += w; g.Desk.At[1] = Win(300, 300, 400, 300); g.Press(1, 400, 310); g.To(800, 310, 0.2); g.Up(); g.Wait(0.04); if (gone) { g.Desk.At.Remove(1); g.Wait(0.1); } else g.Press(1, g.Desk.At[1].Left + 50, 310);
            Eq("1", over, $"said once (gone: {gone})");
            var r = new ArrangeRig((1, Win(300, 300, 400, 300))); r.Press(1, 400, 310); r.To(800, 310, 0.2); r.Up(); r.Wait(0.04); if (gone) { r.Desk.At.Remove(1); r.D.At.Remove(1); } else { r.Press(1, r.Desk.At[1].Left + 50, 310); r.Up(); }
            r.Wait(1); True(!r.A.Moving && r.A.Places.Held == 0, $"and nothing goes on being drawn for it (gone: {gone})");
        }
    }

    [Scenario("thrown hard, a window goes past the edges on its way and off the one it lies at; slowly, it's caught")]
    public static void ThrowPastEdges()
    {
        Hand Make() { var h = new Hand(); h.Work = new(0, 0, 8000, 1040); h.Desk.At[1] = Win(300, 300, 400, 300); h.Desk.At[2] = Win(1300, 100, 300, 800); return h; }
        var a = Make(); a.Press(1, 400, 310); a.To(1000, 310, 0.2); a.Up(); a.Wait(1.5); True(a.Desk.At[1].Left > 1100, $"3000 a second takes it past: {a.Desk.At[1]}");
        var b = Make(); b.Press(1, 400, 310); b.To(900, 310, 0.5); b.Up(); b.Wait(1.5); Eq(1292, b.Desk.At[1].Right, "1000 a second and it stays beside the other");
        // let go right where it sticks: the hand was fast, so it goes on
        var c = Make(); c.Press(1, 400, 310); c.To(995, 310, 0.2); c.Up(); c.Wait(1.5); True(c.Desk.At[1].Left > 1100, $"off the edge it was at for an instant: {c.Desk.At[1]}");
        var d = Make(); d.Press(1, 400, 310); d.To(995, 310, 0.7); d.Up(); d.Wait(1.5); Eq(1292, d.Desk.At[1].Right, "slowly it stays there");
    }

    [Scenario("between two screens with different scales a dragged window changes its size once, wherever it's held and however the hand shakes, and stays with the pointer; a thrown one too")]
    public static void CrossesOnce()
    {
        RECT left = new(0, 0, 2880, 1800), right = new(2880, -183, 6720, 1977);
        foreach (var (from, k1, to, k2) in new[] { (left, 1.5f, right, 2f), (right, 2f, left, 1.5f), (left, 2f, right, 1f) })
            foreach (double grab in new[] { 0.05, 0.3, 0.5, 0.7, 0.95 })
                foreach (int late in new[] { 0, 3 })
                {
                    string what = $"{k1} to {k2}, held at {grab}, {late} late"; bool way = to.Left > from.Left;
                    var h = new Hand(reach: 0); h.Desk.Panes = [new(from, k1), new(to, k2)]; h.Desk.Late = late;
                    int w = (int)(950 * k1 / 1.5), t = (int)(1000 * k1 / 1.5); int x = way ? from.Right - w - 700 : from.Left + 700; h.Desk.At[1] = Win(x, 100, w, t); h.Desk.Scale[1] = k1;
                    void Hold(int px, int py) { h.P = new(px, py); h.Desk.Press(1, h.P); var none = new Magnet([], [], 0); h.Run.Begin(new DragStart(1, h.P, h.Desk.At[1], null, k1, new Dictionary<nint, RECT>(), none, none, [from, to], Panes: h.Desk.Panes)); }
                    Hold(x + (int)(grab * w), 110); int step = way ? 6 : -6; var rnd = new Random(7); int seen = 0, settle = 0;
                    // a slow hand that shakes, all the way over the edge
                    for (int i = 0; i < 400; i++) { h.To(h.P.X + step + rnd.Next(-9, 10), 110 + rnd.Next(-3, 4), 0.008); var f = h.Desk.At[1]; if (h.Desk.Rescaled != seen) { seen = h.Desk.Rescaled; settle = 5; } if (settle-- > 0) continue;   // (it's put back under the pointer a moment after it has sized itself)
                        int off = Math.Max(f.Left - h.P.X, h.P.X - f.Right); True(off < (grab is 0.05 or 0.95 ? 0.45 * Math.Abs(w - w * k2 / k1) + 40 : 40), $"{what}: {off} away from the pointer"); }
                    Eq(1, h.Desk.Rescaled, what); h.Wait(0.3); h.Up(); int puts = h.Desk.Puts; h.Wait(1); Eq((1, puts), (h.Desk.Rescaled, h.Desk.Puts), $"{what}, and at rest"); True(Math.Abs(h.Desk.At[1].Width - w * k2 / k1) <= 1, $"{what}: {h.Desk.At[1].Width} wide");
                    // held right at the edge
                    int edge = way ? from.Right : from.Left; h.Desk.Rescaled = 0; var at = h.Desk.At[1]; Hold(at.Left + (int)(grab * at.Width), at.Top + 10); double middle(RECT r) => (r.Left + r.Right) / 2.0; for (int i = 0; i < 600 && Math.Abs(middle(h.Desk.At[1]) - edge) > 8; i++) h.To(h.P.X + Math.Sign(edge - middle(h.Desk.At[1])) * 6, h.P.Y, 0.008);
                    for (int i = 0; i < 250; i++) h.To(h.P.X + rnd.Next(-4, 5), h.P.Y, 0.004); True(h.Desk.Rescaled <= 2, $"{what}: held over the edge it changed {h.Desk.Rescaled} times"); h.Up(); h.Wait(1);
                    // thrown over it
                    h.Desk.Rescaled = 0; float k = h.Desk.Scale[1]; bool back = k == k2; int go = back == way ? -1 : 1; at = h.Desk.At[1]; Hold(at.Left + at.Width / 2, at.Top + 10); h.To(h.P.X + go * 60, h.P.Y, 0.1); h.To(h.P.X + go * 500, h.P.Y, 0.15); h.Up(); h.Wait(2); True(h.Desk.Rescaled <= 1 && !h.Run.Busy, $"{what}: thrown it changed {h.Desk.Rescaled} times");
                }
    }

    [Scenario("a window joined to another keeps the size it got there as it's moved on; one from a layout gets its own back, never scaled for a screen it only reaches over to")]
    public static void SizeBackAtTheEdge()
    {
        RECT left = new(0, 0, 2880, 1800), right = new(2880, -183, 6720, 1977);
        foreach (var (late, misses) in new[] { (0, false), (3, false), (0, true), (3, true) })
        {
            // a third of the left screen, at the edge to the other; its own size reaches far over it
            var h = new Hand(reach: 0); h.Desk.Panes = [new(left, 1.5f), new(right, 2f)]; h.Desk.Late = late; h.Desk.Misses = misses; h.Desk.At[1] = Win(2216, 263, 652, 1109); h.Desk.Scale[1] = 1.5f; h.P = new(2300, 280); h.Desk.Press(1, h.P); var none = new Magnet([], [], 0);
            h.Run.Begin(new DragStart(1, h.P, h.Desk.At[1], Win(371, 263, 1833, 1109), 1.5f, new Dictionary<nint, RECT>(), none, none, [left, right], Panes: h.Desk.Panes));
            h.To(2330, 300, 0.3); h.Wait(0.1); h.To(1500, 330, 0.8); h.Wait(0.2); h.Up(); h.Wait(1); var f = h.Desk.At[1]; True(Math.Abs(f.Width - 1833) <= 2 && Math.Abs(f.Height - 1109) <= 2, $"{late} late, misses one: {misses}: {f.Width}x{f.Height}, changed {h.Desk.Rescaled} times"); True(!h.Run.Busy && h.Desk.Rescaled == 2, "and that's all");
        }
    }

    [Scenario("a window dragged by a browser's tab is left to its program, and has the layouts, the sides and the throw all the same")]
    public static void DraggedByItsTab()
    {
        ArrangeRig Make() { var r = new ArrangeRig((1, Win(300, 300, 500, 400)), (2, Win(1200, 300, 500, 600))) { Theirs = true }; return r; }
        var a = Make(); a.Press(1, 400, 310); a.To(960, 8, 0.4); a.Wait(0.3); True(a.A.PickingForTest, "the layouts come"); True(!a.Desk.Took && a.Desk.Puts == 0, "nobody else moves it, or ends its drag");
        var p = a.Picker.Shape; var c = p.Place(1, 0); a.To(p.On.Left + (int)c.CX, p.On.Top + (int)c.CY, 0.2); a.Wait(0.1); var aim = a.A.AimForTest; a.Up(); a.Desk.Pointer(a.P); a.Desk.Let(); a.Wait(1); Eq(aim.At, a.Desk.At[1], "and one of them takes it"); True(!a.A.Moving, "all still");
        var b = Make(); b.Press(1, 400, 310); b.To(700, 510, 0.15); int at = b.Desk.At[1].Left; b.Up(); b.Desk.Let(); b.Wait(1.5); True(b.Desk.At[1].Left - at > 60 && !b.A.Moving, $"thrown it slides: {b.Desk.At[1].Left - at}");
        var e = Make(); e.C.ArrangeGlass = false; e.Press(1, 400, 310); e.To(780, 330, 0.8); e.Wait(0.2); e.Up(); e.Desk.Let(); e.Wait(1); Eq(1192, e.Desk.At[1].Right, "let go beside another it goes up to it");
        var g = Make(); g.Press(1, 400, 310); g.To(960, 8, 0.4); g.Wait(0.2); g.Run.GiveUp(g.T); g.Desk.Let(); int puts = g.Desk.Puts; g.Wait(1); True(!g.A.PickingForTest && !g.A.Moving && g.Desk.Puts == puts, "Esc is its program's: nothing is moved, nothing left on the screen");
        var d = Make(); d.Press(1, 400, 310); d.To(960, 8, 0.4); d.Wait(0.2); d.Desk.Let(); d.Desk.At.Remove(1); d.D.At.Remove(1); d.Wait(1); True(!d.Run.Busy && !d.A.PickingForTest && !d.A.Moving, "the tab went into another window");
    }

    [Scenario("a window's only tab is told from its title bar by what was pressed, whatever the browser says once it's dragged")]
    public static void HeldByTheTab()
    {
        var g = new Grip(); True(!g.Tab, "nothing pressed yet");
        g.Taken(1); True(g.Tab, "a tab"); g.Let(down: true); g.Taken(2); True(g.Tab, "the browser takes the mouse once more as its window moves, and says title bar by then");
        g.Let(down: false); True(!g.Tab, "let go"); g.Taken(2); True(!g.Tab, "the title bar the next time"); g.Taken(1); True(!g.Tab, "and it stays that for the whole press");
    }

    [Scenario("a quick hand is off the title bar before Windows says a drag began: the window is held where it was pressed all the same, sticks, and flies when it's flicked")]
    public static void QuickHand()
    {
        foreach (var (dx, dy) in new[] { (64, 30), (-90, -30), (3, 0) })
            foreach (bool unsure in new[] { true, false })
            {
                var h = new Hand(slide: false); h.Desk.At[1] = Win(500, 300, 400, 300); h.PressLate(1, 700, 310, dx, dy, unsure); h.To(900, 500, 0.2);
                Eq((700, 490), (h.Desk.At[1].Left, h.Desk.At[1].Top), $"under the hand where it was pressed ({dx},{dy})"); True(h.Desk.Took, "and moved from here");
                Eq(unsure ? 1 : 0, h.Desk.Asked, "asked once what that is, when it wasn't clear"); if (unsure) Eq(new POINT(200, 10), h.Desk.AskedAt[0], "at the spot that was pressed"); h.Up();
            }
        var tab = new Hand(); tab.Desk.At[1] = Win(500, 300, 400, 300); tab.Desk.Title = false; tab.PressLate(1, 700, 310, 40, 20); tab.To(900, 500, 0.2); True(!tab.Desk.Took && tab.Desk.Asked == 1, "not its title bar: its program goes on moving it"); Eq((nint)1, tab.Run.Theirs, "and it's watched");
        var mute = new Hand(); mute.Desk.At[1] = Win(500, 300, 400, 300); mute.Desk.Title = null; mute.PressLate(1, 700, 310, 40, 20); mute.To(900, 500, 0.2); True(!mute.Desk.Took && mute.Desk.Asked == 3, "one that doesn't answer is asked three times, and left to its program");
        var stop = new Hand(slide: false); stop.Desk.At[1] = Win(500, 300, 400, 300); stop.PressLate(1, 700, 310, 40, 20, false); stop.P = new(740, 330); stop.Desk.Pointer(stop.P); stop.Wait(0.02); True(!stop.Desk.Took, "not moved since"); stop.Run.Move(new(741, 330), stop.T); stop.P = new(741, 330); stop.Desk.Pointer(stop.P); stop.Wait(0.06); stop.To(841, 430, 0.2);
        Eq((641, 420), (stop.Desk.At[1].Left, stop.Desk.At[1].Top), "one that stopped for a moment too");
        var flick = new Hand(); flick.Work = new(0, 0, 8000, 1040); flick.Desk.At[1] = Win(500, 300, 400, 300); flick.T = 100; flick.PressLate(1, 700, 310, 30, 0);
        for (int i = 0; i < 6; i++) { flick.P = new(flick.P.X + 10, 310); flick.T += 0.004; flick.Run.Move(flick.P, flick.T); flick.Desk.Pointer(flick.P); }   // over before the drag's loop came round
        int at = flick.Desk.At[1].Left; flick.Desk.Let(); flick.Up(); flick.Wait(1); True(flick.Desk.At[1].Left > at + 60, $"a flick of 24 ms: {flick.Desk.At[1].Left - at} px on");
    }

    [Scenario("a busy program's window hangs behind the hand, and is held where it was pressed all the same")]
    public static void BusyHand()
    {
        foreach (int busy in new[] { 7, 20, 31, 45 })
            foreach (var (x, y) in new[] { (1200, 610), (300, 110) })
                foreach (double s in new[] { 0.06, 0.15, 0.3, 0.7 })
                    foreach (bool unsure in new[] { true, false })
                    {
                        var h = new Hand(reach: 0, slide: false); h.Desk.Busy = busy; h.Desk.At[1] = Win(500, 300, 400, 300); h.PressLate(1, 700, 310, 4, 3, unsure); h.To(x, y, s); h.Wait(1);
                        Eq((x - 200, y - 10), (h.Desk.At[1].Left, h.Desk.At[1].Top), $"one look in {busy}, {s} s, {(unsure ? "not clear" : "clear")}");
                        h.To(x + 90, y + 40, 0.3); h.Wait(0.5); Eq((x - 110, y + 30), (h.Desk.At[1].Left, h.Desk.At[1].Top), $"and on from there, one look in {busy}, {s} s");
                    }
        // one that answers while its window still hangs behind: that place says nothing about the hand
        foreach (int busy in new[] { 7, 20, 31 })
            foreach (double s in new[] { 0.15, 0.3, 0.7 })
            {
                var h = new Hand(reach: 0, slide: false); h.Desk.Busy = busy; h.Desk.Answers = true; h.Desk.At[1] = Win(500, 300, 400, 300); h.PressLate(1, 700, 310, 4, 3, true); h.To(1200, 610, s); h.Wait(1);
                Eq((1000, 600), (h.Desk.At[1].Left, h.Desk.At[1].Top), $"answers in between, one look in {busy}, {s} s");
            }
    }

    [Scenario("a flick that's half over as the drag begins is thrown as fast as the hand went")]
    public static void FlickCounts()
    {
        double Thrown(double seconds, bool seen, double rest = 0)
        {
            var h = new Hand(reach: 0); string slid = ""; h.Run.Slid = s => slid = s; h.Desk.At[1] = Win(300, 300, 400, 300);
            double late = Math.Min(0.04, seconds * 0.6); int by = (int)(500 * late / seconds); var came = new Isola.Arrange.Throw(); double t0 = h.T + rest; if (rest > 0) { came.Add(h.T, 400, 310); came.Add(t0, 400, 310); }
            for (double t = 0; t <= late + 1e-9; t += 0.004) came.Add(t0 + t, 400 + by * t / late, 310);
            h.T = t0 + late; h.PressLate(1, 400, 310, by, 0, false, seen ? came : null); h.To(900, 310, seconds - late); h.Up(); h.Wait(1.5);
            return slid == "" ? 0 : double.Parse(slid.Split(' ')[0]);
        }
        foreach (double s in new[] { 0.06, 0.07, 0.1, 0.2 }) { double v = Thrown(s, true); True(Math.Abs(v - 500 / s) < 500 / s * 0.2, $"500 px in {s * 1000:0} ms is {500 / s:0} px/s, thrown with {v:0}"); }
        // a pointer heard of only every 31 ms, with a small last step
        foreach (double last in new[] { 20, 45, 90 })
        {
            var slow = new Isola.Arrange.Throw(); double[] at = [0, 90, 180, 270, 360, 360 + last]; for (int i = 0; i < at.Length; i++) slow.Add(i * 0.031, at[i], 0);
            double v = slow.Thrown(at.Length * 0.031 - 0.01, 1).x, fair = at[^1] / (5 * 0.031); True(Math.Abs(v - fair) < fair * 0.1, $"31 ms apart, {last} px at the end: {v:0}, {fair:0} on the whole");
        }
        foreach (double rest in new[] { 0.06, 0.1, 0.5 }) { double v = Thrown(0.07, true, rest); True(Math.Abs(v - 7143) < 1430, $"held still for {rest * 1000:0} ms first: thrown with {v:0}"); }
        True(Thrown(0.06, false) < 6000, "(from the drag's own moves alone it would be less)");
    }

    [Scenario("with Reduce motion the glass is an outline that holds still: it doesn't reach, bend or go by the hand's speed, and windows and places come without a move")]
    public static void ReducedMotionArranges()
    {
        ArrangeRig Rig() { var q = new ArrangeRig((1, Win(100, 150, 500, 400)), (2, Win(900, 100, 600, 700))); q.C.ReduceMotion = true; q.Run.Set = q.Run.Set with { Animated = false }; return q; }
        var r = Rig(); r.Press(1, 200, 160); r.To(440, 160, 0.9); r.Wait(0.9);
        True(r.Shown is { Drops.Count: 2 }, "60 away both have an outline"); var was = r.Shown.Drops.Select(d => (d.Rim, d.Reach)).ToList(); int others = 0, parted = 0;
        for (int i = 0; i < 40; i++) { r.To(440 + i % 20, 160, 0.004 * (1 + i % 3)); if (!r.Shown.Drops.Select(d => (d.Rim, d.Reach)).SequenceEqual(was)) others++; var goo = new Goo(); goo.Set(r.Shown.Drops); if (goo.Lines().Count != 2) parted++; }
        Eq((0, 0), (others, parted), "the same wherever it goes and however fast, and each window's its own");
        r.To(478, 160, 0.3); r.Wait(0.3); var one = new Goo(); one.Set(r.Shown.Drops); Eq((392, 1), (r.Desk.At[1].Left, one.Lines().Count), "stuck to it, one outline runs around both");
        r.Up(); r.Wait(0.05); Eq(Win(392, 100, 500, 700), r.Desk.At[1], "let go, it's there at once"); r.Wait(0.6); Eq("1+2", r.D.Groups, "together"); True(r.Shown is { Drops.Count: 2 } && !r.A.Moving, "outlined, and still");
        // the place at the side of the screen
        r = Rig(); r.Press(1, 200, 160); r.To(3, 500, 0.4); var z = new List<ZonePane>(); for (int i = 0; i < 80; i++) { r.Tick(); if (r.Sheets.Last().Zone is { } p) z.Add(p); }
        True(z.Count > 10 && z.All(p => (p.L, p.T, p.R, p.B) == (z[0].L, z[0].T, z[0].R, z[0].B)) && z[^1].Opacity > 0.95f && z[0].Opacity < 0.9f, "it fades in where it is, without growing out of the window");
        z.Clear(); int n = (int)((400 - r.P.X) / 4); for (int i = 0; i < n; i++) { r.To(r.P.X + 4, 500, 0.004); if (r.Sheets.Last().Zone is { } p) z.Add(p); }
        True(z.Count > 0 && z.All(p => p.L == z[0].L && p.R == z[0].R), "and out the same way"); r.Up();
        // let go in motion
        r = Rig(); r.Press(1, 200, 160); r.To(300, 500, 0.2); r.To(700, 900, 0.1); r.Up(); var at = r.Desk.At[1]; r.Wait(0.8); Eq(at, r.Desk.At[1], "it doesn't slide on");
    }

    [Scenario("let go before it was made the switcher shows fading out, but not over what may be a game, nor with Reduce motion, and one that was there isn't shown a second time")]
    public static void SwitcherShowsGoing()
    {
        True(WindowSwitcher.ShowsGoing(alone: false, made: false, animated: true), "a quick tap"); False(WindowSwitcher.ShowsGoing(true, false, true), "to a game");
        False(WindowSwitcher.ShowsGoing(false, false, false), "Reduce motion: no flash"); False(WindowSwitcher.ShowsGoing(false, true, false), "it was there, and went at once");
    }

    [Scenario("Settings says what Reduce motion does to arranging: throwing is greyed out with the reason, the glass stays and is called an outline")]
    public static void ReduceMotionInWindows()
    {
        foreach (bool calm in new[] { false, true })
        {
            using var rig = new SettingsRig(new Hub(), new Config { Arrange = true, ReduceMotion = calm }); rig.W.GoTo("Windows"); rig.Frames(20); rig.Shot("windows-" + (calm ? "calm" : "usual"));
            Eq(!calm, rig.W.UxForTest.Find("t:arrslide")?.Click != null, "Throw windows can be set, Reduce motion " + calm); True(rig.W.UxForTest.Find("t:arrglass")?.Click != null, "the glass either way");
        }
    }

    [Scenario("a window joined to one that its own program had moved is one of a group with it, and stays that")]
    public static void JoinedToOneMoved()
    {
        var d = new FakeScreens((1, Win(100, 100, 400, 300)), (2, Win(508, 100, 400, 300)));
        d.A.Join(1, Win(100, 100, 400, 300), 2); d.Land(); Eq("1+2", d.Groups, "joined");
        d.At[2] = Win(1200, 500, 400, 300); d.A.Join(1, Win(792, 500, 400, 300), 2); d.Land(); Eq("1+2", d.Groups, "joined again somewhere else"); d.A.Look(); Eq("1+2", d.Groups, "and at the next look");
        // one with a place on the screen that was moved out of it has lost that place
        var e = new FakeScreens((1, Win(100, 100, 400, 300)), (2, Win(508, 100, 400, 300))); e.Press(2, ArrangeKey.Left); e.At[2] = Win(1200, 500, 400, 300);
        e.A.Join(1, Win(792, 500, 400, 300), 2); e.Land(); e.A.Look(); Eq("1+2", e.Groups, "one that had a half"); Eq(null, e.A.CellOf(2), "which it hasn't any more");
    }

    [Scenario("the mouse goes on while a program is asked what its window is held by: taken over meanwhile it's taken once, and one that turns out to be sized is left alone")]
    public static void MovedWhileAsked()
    {
        foreach (bool unsure in new[] { true, false })
        {
            var h = new Hand(slide: false); h.Desk.At[1] = Win(500, 300, 400, 300); h.PressLate(1, 700, 310, 4, 3, unsure); h.P = new(760, 340); h.Run.Move(h.P, h.T += 0.004); h.Desk.Pointer(h.P);
            h.Desk.Meanwhile = () => { h.Desk.Meanwhile = null; foreach (int x in new[] { 770, 780, 790 }) { h.P = new(x, 340); h.Run.Move(h.P, h.T += 0.002); h.Desk.Pointer(h.P); } };
            h.Wait(0.3); Eq((590, 330), (h.Desk.At[1].Left, h.Desk.At[1].Top), $"where the hand is, unsure {unsure}"); True(h.Desk.Took && h.Run.Dragging, "in the hand"); h.Up(); Eq("taken dropped rested ", h.Log.Contains("rested") ? h.Log : h.Log + "rested ", "once");
        }
        var s = new Hand(); int sized = 0; s.Run.Sized = _ => sized++; s.Desk.At[1] = Win(500, 300, 400, 300); s.PressLate(1, 700, 310, 4, 3, false); s.P = new(760, 340); s.Run.Move(s.P, s.T += 0.004); s.Desk.Pointer(s.P);
        s.Desk.Meanwhile = () => { s.Desk.Meanwhile = null; s.Desk.Let(); s.Desk.At[1] = Win(560, 330, 340, 270); s.Run.Move(new(761, 341), s.T); };
        s.Wait(0.3); Eq((1, false), (sized, s.Run.Dragging), "sized: no drag, and nothing fails");
    }

    [Scenario("a program's dialog isn't offered for the room beside its own window")]
    public static void DialogStaysOut()
    {
        nint Make(nint owner, bool shown, int size) => Win32.CreateWindowExW(Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE, "Static", "", Win32.WS_POPUP | (shown ? 0x10000000u /*WS_VISIBLE*/ : 0), -30000, -30000, size, size, owner, 0, Win32.GetModuleHandleW(null), 0);
        nint main = Make(0, true, 50), dialog = Make(main, true, 20), hidden = Make(0, false, 50), its = Make(hidden, true, 20), empty = Make(0, true, 0), whose = Make(empty, true, 20);
        try
        {
            True(main != 0 && dialog != 0 && its != 0 && whose != 0, "windows"); True(OpenWindows.Dialog(dialog), "a window's dialog"); True(!OpenWindows.Dialog(main), "not the window itself");
            True(!OpenWindows.Dialog(its) && !OpenWindows.Dialog(whose), "a program's main window may belong to one nobody sees: that's no dialog");
        }
        finally { foreach (var h in new[] { dialog, its, whose, main, hidden, empty }) Win32.DestroyWindow(h); }
    }

    [Scenario("a side shared with another screen is the way over, and half the screen only for a hand that stops at it")]
    public static void SharedSide()
    {
        ArrangeRig Make() { var r = new ArrangeRig((1, Win(300, 300, 400, 300))); r.D.All.Add(new(2, new RECT(1920, 0, 3840, 1080), new RECT(1920, 0, 3840, 1040), 1)); r.Press(1, 500, 310); r.To(1700, 500, 0.4); return r; }
        var a = Make(); a.To(1912, 500, 0.3); True(a.A.AimForTest == null, "just come there"); a.Wait(0.3); Eq(new Cell(6, 0, 12, 12), a.A.AimForTest?.Cell, "it stops: the right half"); a.Up(); a.Wait(1); Eq((1920, 0), (a.Desk.At[1].Right, a.Desk.At[1].Top), "and there it goes");
        var b = Make(); b.To(2300, 500, 0.6); True(b.A.AimForTest == null, $"over to the next one"); b.To(1930, 500, 0.4); b.Wait(0.3); Eq(new Cell(0, 0, 6, 12), b.A.AimForTest?.Cell, "from the other side its left half"); b.To(1800, 500, 0.2); True(b.A.AimForTest == null, "and none once it goes on");
        var c = Make(); for (int i = 0; i < 6; i++) { c.To(1980, 500, 0.12); c.To(1860, 500, 0.12); } True(c.A.AimForTest == null, "back and forth over it doesn't count");
    }

    [Scenario("a window that Windows scales itself is told its place in its own measure: right to the pixel beside a screen with another scale, whichever one it comes from")]
    public static void OldProgramsPlace()
    {
        RECT main = new(0, 0, 2880, 1800), tv = new(2880, -183, 6720, 1977);
        // one that knows the main screen's 150%, and one that knows no scale at all
        Eq(Win(2870, -183, 1454, 784), OldScale.Told(Win(2880, -183, 1912, 1032), (10, 0, 10, 10), 1, tv, Win(2880, -183, 2880, 1620)), "from the main screen into the other's corner");
        Eq(Win(2870, -183, 1454, 784), OldScale.Told(Win(2880, -183, 1912, 1032), (13, 0, 13, 13), 0.75, tv, Win(2880, -183, 2880, 1620)), "the same when it's there already, with the borders it has by then");
        Eq(Win(1920 - 7, -122, 969, 523), OldScale.Told(Win(2880, -183, 1912, 1032), (10, 0, 10, 10), 2 / 3.0, tv, Win(1920, -122, 1920, 1080)), "and by 100%");
        Eq(Win(1190, 0, 1454, 1750), OldScale.Told(Win(1200, 0, 1434, 1740), (13, 0, 13, 13), 0.75, main, main), "and back");
    }

    [Scenario("a window dragged over another lines up with its sides, up to lying exactly over it; one above the other they stick as they do side by side")]
    public static void LinesUpOverAnother()
    {
        var h = new Hand(); h.Desk.At[1] = Win(100, 60, 500, 400); h.Desk.At[2] = Win(800, 300, 500, 400);
        h.Press(1, 200, 70); h.To(915, 322, 0.6); Eq(h.Desk.At[2], h.Desk.At[1], "exactly over it"); h.To(915, 420, 0.4); Eq((800, 410), (h.Desk.At[1].Left, h.Desk.At[1].Top), "further down, still level at its side"); h.To(980, 420, 0.3); Eq(880, h.Desk.At[1].Left, "and off again"); h.Up(); h.Wait(1);
        // under one that covers that side there's nothing to line up with
        var m = new Magnet([(3, Win(700, 200, 300, 600)), (2, Win(800, 300, 500, 400))], [new(0, 0, 1920, 1040)], 8); Eq(false, m.Snap(Win(810, 340, 300, 200), 25, over: true).X, "a side nobody sees"); Eq((0, false), (m.Snap(Win(990, 310, 300, 200), 25).Dy, m.Snap(Win(990, 310, 300, 200), 25).Y), "not for one that slides on its own"); Eq(-10, m.Snap(Win(990, 310, 300, 200), 25, over: true).Dy, "for one in the hand");
        // one above the other
        var v = new Hand(); v.Desk.At[1] = Win(780, 60, 500, 300); v.Desk.At[2] = Win(800, 500, 500, 400); v.Press(1, 900, 70); v.To(900, 190, 0.5); v.Wait(0.2); Eq(Win(800, 192, 500, 300), v.Desk.At[1], "right over it, level at the side"); v.Up(); True(v.Log.EndsWith("rested-beside "), v.Log);
    }

    [Scenario("the layouts come for a window that's shaken or held at the top middle, also one whose title bar was up there already")]
    public static void PickerForAShake()
    {
        // in and out of the place where they come, 50 ms at a time
        var r = new ArrangeRig((1, Win(300, 300, 500, 400))); r.A.IslandOn = _ => 34; r.Press(1, 400, 310); r.To(960, 90, 0.4); bool came = false;
        for (int i = 0; i < 8; i++) { r.To(960 + i * 5, 50, 0.05); r.To(955, 85, 0.05); came |= r.A.PickingForTest; } True(came, "shaken up and down"); r.Up(); r.Wait(1);
        // from one of the layouts, its title bar beside the island already
        r = new ArrangeRig((1, Win(645, 8, 630, 1024))); r.A.IslandOn = _ => 34; r.Press(1, 960, 20); came = false; for (int i = 0; i < 4; i++) { r.To(900, 24, 0.08); r.To(1020, 22, 0.08); came |= r.A.PickingForTest; } True(came, "shaken sideways"); r.Up(); r.Wait(1);
        r = new ArrangeRig((1, Win(645, 8, 630, 1024))); r.A.IslandOn = _ => 34; r.Press(1, 960, 20); for (int i = 0; i < 20; i++) { r.To(960, 20 + i * 10, 0.012); True(!r.A.PickingForTest, "not on its way down"); } r.Up();
    }

    [Scenario("dropped to fill a screen it fills the one the pointer is on, and its own size comes back in the scale of the screen it's on")]
    public static void FillsThePointersScreen()
    {
        var own = Win(300, 200, 800, 600); var d = new FakeScreens((1, own)); d.All.Add(new(2, new RECT(1920, 0, 5760, 2160), new RECT(1920, 0, 5760, 2088), 2));
        d.A.Put(1, d.All[1], new Cell(0, 0, 12, 12)); Eq((nint)2, d.MaxOn, "the pointer's, not the one most of it is on"); d.Max.Clear();
        d.A.Put(1, d.All[1], new Cell(0, 0, 6, 12)); d.Land(); d.Press(1, ArrangeKey.Right); Eq((1600, 1200), (d.At[1].Width, d.At[1].Height), "at 200% its size is twice as many pixels");
    }

    [Scenario("a password the palette makes is copied without going into the clipboard histories or to other devices, and always has letters of both sizes, a digit and a sign")]
    public static void MadePasswords()
    {
        var was = Launcher.Copy; var copied = new List<(string Text, bool Remember)>();
        Launcher.Copy = (s, r) => { copied.Add((s, r)); return true; };
        try
        {
            foreach (var q in new[] { "password", "pw 32", "15% of 80" })
            {
                var it = Launcher.Answers(q, null).First(i => i.Answer); it.Run(); it.Actions.First(a => a.label == "Copy answer").run();
                Eq(2, copied.Count, q); foreach (var (text, remember) in copied) { Eq(q[0] == '1', remember, q); if (q[0] == 'p') Eq(it.Title, text, "the one shown"); } copied.Clear();
            }
        }
        finally { Launcher.Copy = was; }
        for (int i = 0; i < 2000; i++)
        {
            var p = Launcher.Password(i % 2 == 0 ? 8 : 20);
            True(p.Any(char.IsAsciiLetterUpper) && p.Any(char.IsAsciiLetterLower) && p.Any(char.IsAsciiDigit) && p.Any(c => !char.IsAsciiLetterOrDigit(c)), "every kind in it");
        }
    }

    [Scenario("windows offered for the space beside an arranged one: turned off, a drop and a key leave it at that; on, the offer goes when the last window in it closes (an empty panel stayed up)")]
    public static void OfferEndsWithItsWindows()
    {
        foreach (var on in new[] { true, false })
        {
            var r = new ArrangeRig((1, Win(300, 300, 500, 400)), (2, Win(1000, 300, 500, 400))); r.C.ArrangeAssist = on;
            r.Press(1, 400, 310); r.To(0, 500, 0.3); r.Up(); r.Wait(1); Eq(r.D.Cell(0, 0, 6, 12), r.Desk.At[1], "on its side either way"); Eq(on ? "6,0-12,12" : "", r.Rooms, "offered only when it's on");
        }

        using var s = new WindowSwitcher(new PanelKeys(), () => new Config(), new FakeClock());
        void Field(string name, object v) => typeof(WindowSwitcher).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(s, v);
        bool stands = true;
        var free = Activator.CreateInstance(typeof(WindowSwitcher).GetNestedType("Free", BindingFlags.NonPublic), new RECT(0, 0, 900, 900), (Action<OpenWindow>)(_ => { }), (Func<bool>)(() => stands));
        nint[] w = [.. Enumerable.Range(0, 4).Select(_ => Win32.CreateWindowExW(Win32.WS_EX_LAYERED | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE, "Static", "", Win32.WS_POPUP | 0x10000000 /*WS_VISIBLE*/, -9000, -9000, 9, 9, 0, 0, 0, 0))];
        try
        {
            foreach (var offered in new[] { true, false })
            {
                var l = w.Take(2).Select((h, i) => { var x = SwitchRig.Win(i); x.Hwnd = h; return x; }).ToList();
                s.View.Open(offered ? l : l.Take(1).ToList(), [], 0, true, false); Field("open", true); Field("stays", true); Field("offer", offered ? free : null); Field("from", w[2]);
                if (!offered) { True(s.LookAgain() && s.Open, "Alt+Tab's own list stays, and says there's nothing open"); Eq(0, s.View.Shown.Count, "with none in it"); break; }
                True(s.LookAgain() && s.Open, "both are there"); Win32.DestroyWindow(w[1]); True(s.LookAgain() && s.Open, "one is left"); Eq(1, s.View.Shown.Count, "and shown");
                Win32.DestroyWindow(w[0]); False(s.LookAgain(), "none"); False(s.Open, "the offer is over");
            }
            // the window that was just arranged closes, or is moved somewhere else: there's no half left to fill
            var one = SwitchRig.Win(0); one.Hwnd = w[3]; void Again() { s.View.Open([one], [], 0, true, false); Field("open", true); Field("stays", true); Field("offer", free); }
            Again(); True(s.LookAgain() && s.Open, "it stands there"); stands = false; False(s.LookAgain(), "it has left"); False(s.Open, "and the offer with it"); stands = true; Again();
            True(s.LookAgain() && s.Open, "both there"); Win32.DestroyWindow(w[2]); False(s.LookAgain(), "nothing to be beside"); False(s.Open, "the offer is over too");
        }
        finally { foreach (var h in w) Win32.DestroyWindow(h); }
    }

    [Scenario("Win and an arrow pressed quickly: windows are offered only beside where the window ends up, never beside a place it has left again")]
    public static void OfferAfterQuickKeys()
    {
        var clock = new FakeClock(); var was = Ui.Clock; Ui.Clock = clock;
        try
        {
            // a laptop with a TV to its right, the window on the TV's right half
            (FakeScreens d, Func<string> shown, Func<bool> stands) Desk(bool wanted = true)
            {
                var d = new FakeScreens((1, Win(2500, 200, 800, 600)), (2, Win(300, 200, 700, 500))); d.All.Add(new(2, new RECT(1920, 0, 5760, 2160), new RECT(1920, 0, 5760, 2088), 2));
                string log = ""; Func<bool> last = null; var o = new RoomOffer(d.A, (h, s, c, _, still) => { log += $"{s.Handle}:{c} "; last = still; }); d.A.Room = (h, s, free, l) => o.Room(h, s, free, l, wanted);
                return (d, () => { string x = log.Trim(); log = ""; return x; }, () => last());
            }
            void Pass(double s) { clock.Advance(s); Ui.RunTimers(); }

            var (d, shown, stands) = Desk();
            d.Press(1, ArrangeKey.Left); Pass(0.13); Eq("", shown(), "on its way"); Pass(0.2); Eq("2:6,0-12,12", shown(), "there, with the half beside it"); True(stands(), "it's there");
            d.Press(1, ArrangeKey.Left); Pass(0.14); d.A.Key(ArrangeKey.Left, 1); Eq(1, d.On.Count, "the third press gives it its own size back"); False(stands(), "the first offer is over as well");
            Pass(0.17); Eq("", shown(), "the half it had for a moment isn't offered beside nothing"); d.Land(); Pass(1); Eq("", shown(), "nor later");

            // on through a place: only the last one counts
            (d, shown, stands) = Desk(); d.Press(1, ArrangeKey.Left); Pass(0.1); d.Press(1, ArrangeKey.Left); Pass(0.25); Eq("", shown(), "the TV's isn't offered any more"); Pass(0.1); Eq("1:0,0-6,12", shown(), "the laptop's is"); True(stands(), "where it stopped");
            foreach (var (what, away) in new (string, Action)[] { ("maximized", () => d.Press(1, ArrangeKey.Up, ArrangeKey.Up)), ("put away", () => d.Min.Add(1)), ("moved by its own program", () => d.At[1] = Win(500, 300, 700, 500)), ("closed", () => d.At.Remove(1)) })
            {
                (d, shown, stands) = Desk(); d.Press(1, ArrangeKey.Left); Pass(0.1); away(); Pass(0.05); if (what == "maximized") True(d.Max.Contains(1), "filled"); Pass(0.5); Eq("", shown(), what + " before it came");
                (d, shown, stands) = Desk(); d.Press(1, ArrangeKey.Left); Pass(0.5); Eq("2:6,0-12,12", shown(), "offered"); away(); False(stands(), what + " while it's open");
            }
            (d, shown, stands) = Desk(); d.Press(1, ArrangeKey.Left); d.At[1] = new(d.At[1].Left, d.At[1].Top, d.At[1].Right - 9, d.At[1].Bottom - 14); Pass(0.5); Eq("2:6,0-12,12", shown(), "a terminal that fits itself to its letters is still there"); True(stands(), "and stays");
            (d, shown, stands) = Desk(false); d.Press(1, ArrangeKey.Left); Pass(1); Eq("", shown(), "turned off there's none");
        }
        finally { Ui.Clock = was; }
    }
}
