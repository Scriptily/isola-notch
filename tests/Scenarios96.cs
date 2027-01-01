using Isola.Arrange;
using Isola.Native;

namespace Isola.Tests;

public static partial class Scenarios
{
    /// <summary>Windows on a desk: their programs move them while they're dragged, until told the button came up, and take moves from outside a little later.</summary>
    internal sealed class FakeDesk : IMovable
    {
        public readonly Dictionary<nint, RECT> At = new(); public readonly HashSet<int> Keys = new(); public readonly HashSet<nint> Max = new();
        public readonly Dictionary<nint, (int w, int h)> Least = new(); public int Puts, Late; readonly List<(int due, nint h, RECT r)> waiting = new(); int tick;
        nint looping; POINT from; RECT was; public bool Took;
        /// <summary>A program that moves its own window again after it was told to stop would show here.</summary>
        public void Press(nint h, POINT p) { looping = h; from = p; was = At[h]; Took = false; }
        /// <summary>A busy program: its window comes along only every so many looks, and what it's asked in between has no answer.</summary>
        public int Busy; int looks; public bool Answers;   // busy moving its window, though it answers in between
        POINT late; public bool Asleep => Busy > 0 && looks % Busy != 0;
        public void Pointer(POINT p) { late = p; if (Asleep) return; if (looping != 0) { int dx = p.X - from.X, dy = p.Y - from.Y; if (Math.Max(Math.Abs(dx), Math.Abs(dy)) >= 3) At[looping] = Magnet.Moved(was, dx, dy); } }
        public void Tick() { tick++; if (Busy > 0) { looks++; if (!Asleep) Pointer(late); } foreach (var w in waiting.Where(w => w.due <= tick).ToList()) { waiting.Remove(w); At[w.h] = w.r; Rescale(w.h); } }
        /// <summary>Screens with their scales: a window gets the scale of the one most of it is on, and its program sizes it for that, from its corner.</summary>
        public Pane[] Panes = []; public readonly Dictionary<nint, float> Scale = new(); public int Rescaled; public bool Misses;   // a program that doesn't get to the second change
        void Rescale(nint h)
        {
            if (Panes.Length == 0) return; var r = At[h];
            long On(Pane p) => (long)Math.Max(0, Math.Min(r.Right, p.Bounds.Right) - Math.Max(r.Left, p.Bounds.Left)) * Math.Max(0, Math.Min(r.Bottom, p.Bounds.Bottom) - Math.Max(r.Top, p.Bounds.Top));
            float now = Panes.MaxBy(On).Scale; if (!Scale.TryGetValue(h, out float was)) { Scale[h] = now; return; }
            if (was == now) return; Scale[h] = now; Rescaled++; if (Misses && Rescaled == 2) return;
            At[h] = new RECT(r.Left, r.Top, r.Left + (int)Math.Round(r.Width * now / was), r.Top + (int)Math.Round(r.Height * now / was));
        }
        public RECT? Frame(nint h) => At.TryGetValue(h, out var r) ? r : null;
        public void Put(nint h, RECT f, bool sized)
        {
            Puts++; var now = At[h]; if (!sized) f = new RECT(f.Left, f.Top, f.Left + now.Width, f.Top + now.Height);
            if (Least.TryGetValue(h, out var l)) { f.Right = Math.Max(f.Right, f.Left + l.w); f.Bottom = Math.Max(f.Bottom, f.Top + l.h); }
            if (Late == 0) { At[h] = f; Rescale(h); } else waiting.Add((tick + Late, h, f));
        }
        /// <summary>The button came up, for a program that moves its window itself.</summary>
        public void Let() => looping = 0;
        public void Take(nint h) { if (looping == h) { looping = 0; Took = true; } }
        public Action Meanwhile;   // what the mouse does while an answer is waited for
        public bool? Title = true; public int Asked; public readonly List<POINT> AskedAt = new(); public bool? Titled(nint h, POINT p) { Asked++; AskedAt.Add(new(p.X - At[h].Left, p.Y - At[h].Top)); Meanwhile?.Invoke(); return Asleep && !Answers ? null : Title; }
        public bool Maximized(nint h) => Max.Contains(h); public bool Held(int vk) => Keys.Contains(vk);
    }

    /// <summary>A hand with a mouse: a thousand looks a second at the pointer, a step of the drag each four.</summary>
    internal sealed class Hand
    {
        public readonly FakeDesk Desk = new(); public readonly DragRun Run; public double T; public POINT P; public string Log = "";
        public RECT Work = new(0, 0, 1920, 1040); public int Gap = 8;
        public Hand(int reach = 25, bool slide = true) { Run = new DragRun(Desk, new DragSettings(reach, 0x11, slide, true, Gap)) { Taken = _ => Log += "taken ", Dropped = (_, on) => Log += on ? "thrown " : "dropped ", Rested = (h, r, p) => Log += $"rested{(p.OfX != 0 || p.OfY != 0 ? "-beside" : "")} ", Arrived = (h, r) => Log += "arrived " }; }
        public Magnet Edges(nint but, params nint[] also) => new(Desk.At.Where(x => x.Key != but && !also.Contains(x.Key)).Select(x => (x.Key, x.Value)), [Work], Gap);
        public void Press(nint h, int x, int y, RECT? before = null, params nint[] with)
        {
            P = new(x, y); Desk.Press(h, P);
            Run.Begin(new DragStart(h, P, Desk.At[h], before, 1, with.ToDictionary(w => w, w => Desk.At[w]), Edges(h), Edges(h, with), [Work]));
        }
        /// <summary>Pressed at a spot, and by the time Windows says a drag began, the hand is somewhere else.</summary>
        public void PressLate(nint h, int x, int y, int byX, int byY, bool unsure = true, Isola.Arrange.Throw came = null)
        {
            P = new(x, y); Desk.Press(h, P); var f = Desk.At[h]; P = new(x + byX, y + byY);
            Run.Begin(new DragStart(h, P, f, null, 1, new Dictionary<nint, RECT>(), Edges(h), Edges(h), [Work], Theirs: unsure, Unsure: unsure), came);
        }
        public void To(int x, int y, double seconds)
        {
            int n = Math.Max(1, (int)(seconds / 0.004)); var a = P;
            for (int i = 1; i <= n; i++) { P = new(a.X + (x - a.X) * i / n, a.Y + (y - a.Y) * i / n); T += 0.004; Run.Move(P, T); Desk.Pointer(P); Desk.Tick(); Run.Step(T); }   // (the hook tells of a move before the window follows it)
        }
        public void Wait(double s) { for (double e = T + s; T < e;) { T += 0.004; Desk.Tick(); Run.Step(T); } }
        public void Up() { T += 0.002; Run.Release(P, T); }
    }

    [Scenario("a dragged window is taken over as it begins to move, sticks to the one beside it while the pointer goes on, and comes off again with the pointer where it held it")]
    public static void DragSticks()
    {
        var h = new Hand(); h.Desk.At[1] = Win(100, 100, 500, 400); h.Desk.At[2] = Win(1000, 100, 500, 400);
        h.Press(1, 300, 110);
        h.To(302, 110, 0.05); Eq("", h.Log, "a hand that shakes moves nothing"); h.To(320, 110, 0.05); Eq("taken ", h.Log, "then it's taken over, once"); True(h.Desk.Took, "and its program lets go");
        h.To(700, 110, 0.5); Eq(Win(492, 100, 500, 400), h.Desk.At[1], "it sticks 8 from the other");
        h.To(715, 110, 0.1); Eq(492, h.Desk.At[1].Left, "and stays there while the pointer goes on"); Eq((nint)2, h.Run.Now.Pull.OfX, "to that one");
        h.To(760, 160, 0.2); Eq((560, 150), (h.Desk.At[1].Left, h.Desk.At[1].Top), "off it, it's under the pointer as it was held");
        h.Desk.Keys.Add(0x11); h.To(700, 112, 0.2); Eq(500, h.Desk.At[1].Left, "with Ctrl nothing pulls"); True(h.Run.Now.Free, "and nothing is offered");
        h.Desk.Keys.Clear(); h.To(701, 112, 0.02); h.Wait(0.3); h.Up(); Eq("taken dropped rested-beside ", h.Log, "put down beside it"); Eq(492, h.Desk.At[1].Left, "where it stuck"); True(!h.Run.Busy, "and that's all");
    }

    [Scenario("a click on a title bar, or a drag whose window is gone in the middle, does nothing at all")]
    public static void DragOfNothing()
    {
        var h = new Hand(); h.Desk.At[1] = Win(100, 100, 500, 400);
        h.Press(1, 300, 110); h.Wait(0.2); h.Up(); Eq(("", 0, false), (h.Log, h.Desk.Puts, h.Run.Busy), "a click");
        h.Press(1, 300, 110); h.To(400, 200, 0.1); h.Desk.At.Remove(1); h.To(450, 200, 0.1); True(!h.Run.Busy && h.Run.Now == null, "closed or put away while it's held: over"); h.Up();
        Eq("taken ", h.Log, "nothing more is said of it");
        h.Desk.At[3] = new RECT(0, 0, 1920, 1040); h.Desk.Max.Add(3); h.Press(3, 900, 10); h.To(900, 14, 0.05); Eq("taken ", h.Log, "a maximized one is left to Windows until it has its size back");
        h.Desk.Max.Clear(); h.Desk.At[3] = Win(600, 5, 800, 600); h.Desk.Press(3, h.P); h.To(900, 60, 0.1); True(h.Log == "taken taken " && h.Desk.At[3].Width == 800 && Math.Abs(h.Desk.At[3].Left - 600) < 3, "then it's taken from there");
    }

    [Scenario("thrown, a window slides on, slows down and is caught by an edge on its way; it never leaves the screen, and held still first it stays")]
    public static void DragThrows()
    {
        var h = new Hand(); h.Desk.At[1] = Win(100, 300, 400, 300); h.Desk.At[2] = Win(1400, 100, 400, 800);
        h.Press(1, 200, 310); h.To(900, 330, 0.35); h.Up(); int at = h.Desk.At[1].Left; True(h.Log.EndsWith("thrown "), h.Log);
        h.Wait(1); True(h.Log.EndsWith("rested-beside ") && h.Desk.At[1].Right == 1392 && at < 850, $"caught beside the other, from {at}");
        h.Log = ""; h.Press(1, 1000, 330); h.To(300, 200, 0.12); h.Up(); h.Wait(2); True(h.Desk.At[1].Left >= -200 && h.Desk.At[1].Top >= -20 && !h.Run.Busy, $"thrown hard it stays reachable: {h.Desk.At[1]}");
        h.Log = ""; var p = h.Desk.At[1]; h.Press(1, p.Left + 200, p.Top + 10); h.To(p.Left + 600, p.Top + 300, 0.2); h.Wait(0.2); h.Up(); True(h.Log == "taken dropped rested ", $"held still, it's put down: {h.Log}");
        var off = new Hand(slide: false); off.Desk.At[1] = Win(100, 300, 400, 300); off.Press(1, 200, 310); off.To(900, 330, 0.35); off.Up(); Eq("taken dropped rested ", off.Log, "with sliding off, too");
        // meant for a side of the screen or a layout: it's not a throw however fast
        var aim = new Hand(); aim.Desk.At[1] = Win(100, 300, 400, 300); aim.Press(1, 200, 310); aim.To(600, 330, 0.2); aim.Run.Aimed = true; aim.To(900, 330, 0.1); aim.Up(); Eq("taken dropped rested ", aim.Log, "aimed at something");
    }

    [Scenario("an arranged window only comes off its place once it's pulled a little, has its own size back then, still under the pointer, and goes back with Esc")]
    public static void DragGivesTheSizeBack()
    {
        var h = new Hand(); var half = new Cell(0, 0, 6, 12).On(h.Work, 8); h.Desk.At[1] = half; var before = Win(300, 200, 700, 500);
        h.Press(1, 850, 20, before); h.To(858, 26, 0.1); h.Wait(0.1); Eq(half, h.Desk.At[1], "pulled 8 it's held back"); h.Up(); h.Wait(0.4); Eq(half, h.Desk.At[1], "and let go, it's where it was");
        True(!h.Log.Contains("thrown"), h.Log);
        h.Press(1, 850, 20, before); h.To(900, 120, 0.2); var f = h.Desk.At[1]; Eq((700, 500), (f.Width, f.Height), "further, it's its own size");
        True(f.Left < 900 && f.Right > 900 + 140 && f.Top < 120 && f.Bottom > 120, $"held by its title bar, not by its buttons: {f}");
        h.Run.GiveUp(h.T); h.Wait(0.6); Eq(half, h.Desk.At[1], "Esc: all as it was"); True(!h.Run.Busy, "and over");
    }

    [Scenario("with Shift the windows standing beside it come along, and what sticks is all of them")]
    public static void DragTogether()
    {
        var h = new Hand(); h.Desk.At[1] = Win(100, 100, 400, 400); h.Desk.At[2] = Win(508, 100, 300, 400); h.Desk.At[3] = Win(1200, 50, 500, 500);
        h.Desk.Keys.Add(0x10); h.Press(1, 200, 110, null, 2); h.To(570, 140, 0.4); h.Wait(0.3);
        Eq((484, 892, 1192), (h.Desk.At[1].Left, h.Desk.At[2].Left, h.Desk.At[2].Right), "the outer one's far side sticks, and the two are as far apart as before");
        h.Run.GiveUp(h.T); h.Wait(0.6); Eq((100, 508), (h.Desk.At[1].Left, h.Desk.At[2].Left), "Esc puts both back");
    }

    [Scenario("a window sent to its place arrives exactly there, a slow one too, and one that won't get that small stays on the screen")]
    public static void GlidesArrive()
    {
        foreach (int late in new[] { 0, 1, 7, 20 })
        {
            var h = new Hand(); h.Desk.Late = late; h.Desk.At[1] = Win(300, 300, 900, 500); var to = new Cell(6, 0, 12, 12).On(h.Work, 8);
            h.Run.Glide(1, to, h.T, h.Work); h.Wait(1.2); Eq(to, h.Desk.At[1], $"there, {late} steps behind"); Eq("arrived ", h.Log, "and says so once"); True(!h.Run.Busy && h.Desk.Puts < 80, $"{h.Desk.Puts} moves");
        }
        var big = new Hand(); big.Desk.At[1] = Win(100, 100, 1200, 700); big.Desk.Least[1] = (1100, 400);
        big.Run.Glide(1, new Cell(8, 0, 12, 12).On(big.Work, 8), big.T, big.Work); big.Wait(1.2); Eq(1920, big.Desk.At[1].Right, "its far side is on the screen");
        var still = new Hand(); still.Run.Set = still.Run.Set with { Animated = false }; still.Desk.At[1] = Win(100, 100, 500, 400); still.Run.Glide(1, Win(700, 100, 500, 400), 0, null); still.Wait(0.012); Eq((700, 1), (still.Desk.At[1].Left, still.Desk.Puts), "with less motion it's there at once");
    }

    [Scenario("another window coming forward in the middle of a drag (Alt+Tab with the button down) leaves the window in the hand, and it sticks to the new one")]
    public static void DragThroughAltTab()
    {
        var h = new Hand(); h.Desk.At[1] = Win(100, 100, 400, 300); h.Press(1, 200, 110); h.To(500, 200, 0.3);
        h.Wait(0.5); var held = h.Desk.At[1]; h.Desk.At[2] = Win(1000, 50, 600, 700);   // the pointer rests while the switcher is up; a window comes out of the taskbar
        h.Run.Renew(h.Edges(1), h.Edges(1), [h.Work]); h.Wait(0.1); Eq(held, h.Desk.At[1], "it doesn't move by itself"); True(h.Run.Dragging, "still held");
        h.To(685, 200, 0.4); Eq(592, h.Desk.At[1].Left, "beside the one that came"); h.Wait(0.2); h.Up(); True(h.Log.EndsWith("dropped rested-beside "), h.Log);
    }

    [Scenario("a window that changes its size as it's pulled is being sized, not dragged: it's left to its program, and one that was maximized is still taken over")]
    public static void DragIsNotSizing()
    {
        var h = new Hand(); h.Desk.At[1] = Win(300, 300, 500, 400); int sized = 0; h.Run.Sized = s => sized += (int)s.Hwnd; h.Press(1, 400, 302); h.Desk.Take(1); h.Desk.Took = false;
        h.Desk.At[1] = new RECT(300, 280, 800, 700); h.Run.Move(new POINT(400, 282), 0.01); h.Run.Step(0.01); Eq((1, false, false), (sized, h.Run.Dragging, h.Desk.Took), "its top edge pulled");
        h.Desk.At[1] = Win(0, 0, 1920, 1040); h.Desk.Max.Add(1); h.Press(1, 900, 10); h.Desk.Max.Remove(1); h.Desk.At[1] = Win(700, 20, 500, 400); h.Run.Move(new POINT(900, 40), 0.02); h.P = new(900, 40); h.Wait(0.1); Eq((1, true, true), (sized, h.Run.Dragging, h.Desk.Took), "out of being maximized");
        h.Desk.At[1] = Win(700, 20, 500, 400); h.P = new(900, 30); h.Desk.Press(1, h.P); h.Run.Begin(new DragStart(1, h.P, Win(0, 0, 1920, 1040), null, 1, new Dictionary<nint, RECT>(), h.Edges(1), h.Edges(1), [h.Work], Large: true)); h.Run.Move(new POINT(900, 40), h.T += 0.03); h.P = new(900, 40); h.Wait(0.1); Eq((1, true, true), (sized, h.Run.Dragging, h.Desk.Took), "Windows had given it its size back before anybody looked");
    }
}
