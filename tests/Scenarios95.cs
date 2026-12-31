using System.Numerics;
using Isola.Arrange;
using Isola.Native;
using Isola.Render;

namespace Isola.Tests;

public static partial class Scenarios
{
    static readonly RECT Desk = new(0, 0, 1920, 1040);
    static RECT Win(int x, int y, int w, int h) => new(x, y, x + w, y + h);

    // ---- sticking ----------------------------------------------------------------------------------------------

    [Scenario("a window dragged near another sticks beside it with the gap between them, level with its top, and lets go again further away")]
    public static void MagnetSticks()
    {
        var there = Win(200, 100, 600, 500);
        var m = new Magnet([(1, there)], [Desk], 8);
        var p = m.Snap(Win(820, 110, 500, 400), 25);   // its left edge 20 from the other's right
        Eq(new Pull(-12, -10, true, true, 1, 0), p, "beside it and level with it");
        Eq(false, m.Snap(Win(840, 110, 500, 400), 25).X, "40 away it doesn't");
        Eq(false, m.Snap(Win(820, 700, 500, 300), 25).X, "nor where they aren't beside each other");
        var under = m.Snap(Win(230, 590, 500, 300), 25);
        True(under.Y && under.OfY == 1 && under.Dy == 18, "under it, though it was over its edge a little");
        var wall = m.Snap(Win(12, 500, 150, 300), 25);
        True(wall.X && wall.Dx == -12 && wall.OfX == 0, "a screen's edge, right up to it");
        // the same edges of two windows aren't for sticking: only ones that face each other
        Eq(false, m.Snap(Win(205, 700, 500, 200), 25).X, "left to left does nothing");
        Eq(default, m.Snap(Win(820, 110, 500, 400), 0), "with no reach nothing pulls");
    }

    [Scenario("an edge that lies under another window isn't there to stick to, the part of it that shows is")]
    public static void MagnetCovered()
    {
        var low = Win(200, 100, 600, 800); var high = Win(700, 80, 400, 400);   // covers the upper half of low's right side
        var m = new Magnet([(2, high), (1, low)], [Desk], 0);
        Eq(false, m.Snap(Win(810, 100, 300, 300), 20) is { X: true, OfX: 1 }, "covered there");
        True(m.Snap(Win(810, 560, 300, 300), 20) is { X: true, OfX: 1, Dx: -10 }, "to be seen there");
        var other = new Magnet([(1, low), (2, high)], [Desk], 0);
        True(other.Snap(Win(810, 100, 300, 300), 20) is { X: true, OfX: 1 }, "with the order turned around it shows all along");
    }

    [Scenario("a window never sticks where its title bar would be over the top of the screen")]
    public static void MagnetKeepsTheTitle()
    {
        var low = Win(300, 200, 800, 500);
        var m = new Magnet([(1, low)], [Desk], 0);
        // 390 high, its bottom 10 from the other's top: up there its title bar would be at -190
        Eq(false, m.Snap(Win(400, -195, 500, 390), 25).Y && m.Snap(Win(400, -195, 500, 390), 25).OfY == 1, "left where it is");
        True(m.Snap(Win(400, 5, 500, 190), 25) is { Y: true }, "one that fits there sticks");
    }

    [Scenario("which windows are near enough for the glass, on which side and how far")]
    public static void MagnetNear()
    {
        var m = new Magnet([(1, Win(100, 100, 400, 600)), (2, Win(900, 100, 400, 600))], [Desk], 8);
        var near = m.Near(Win(530, 150, 340, 400), 44, 40);
        Eq("1 Left 30, 2 Right 30", string.Join(", ", near.OrderBy(n => n.Of).Select(n => $"{n.Of} {n.Side} {n.Apart}")), "one on each side");
        Eq(0, m.Near(Win(530, 690, 340, 300), 44, 40).Count, "10 pixels beside each other aren't enough");
        Eq(0, m.Near(Win(560, 150, 300, 400), 30, 40).Count, "too far");
    }

    // ---- throwing ----------------------------------------------------------------------------------------------

    [Scenario("a window let go of in motion slides as far as with the Windhawk mod, at any refresh rate, and one held still first stays")]
    public static void ThrowSlides()
    {
        var t = new Throw();
        for (int i = 0; i <= 20; i++) t.Add(i * 0.008, i * 0.008 * 1500, 100);
        var (vx, vy) = t.Speed(0.160);
        True(Math.Abs(vx - 1500) < 40 && Math.Abs(vy) < 1, $"1500 a second: {vx:0}");
        True(Math.Abs(t.Speed(0.300).x) < 1, "held still for a moment, it was put down");
        // the mod's own steps
        double mod = 0; for (double v = 1500; v > 1; v *= 0.85) mod += v * 0.0156;
        foreach (int hz in new[] { 60, 120, 240 })
        {
            double x = 0, v = 1500; for (int i = 0; i < 2 * hz; i++) { var (by, left) = Throw.Step(v, 1.0 / hz); x += by; v = left; }
            True(Math.Abs(x - mod) < 4, $"at {hz} Hz {x:0} pixels, the mod's {mod:0}");
        }
        var works = new[] { new RECT(0, 0, 1000, 700), new RECT(1000, 100, 2000, 800) };
        Eq((999.0, 40.0, true, false), Throw.Within(1010, 40, 990, 40, works), "a wall where the next screen isn't");
        Eq((1010.0, 300.0, false, false), Throw.Within(1010, 300, 990, 300, works), "and a way through where it is");
        Eq((500.0, 699.0, false, true), Throw.Within(500, 900, 495, 690, works), "nor under the taskbar");
    }

    // ---- places ------------------------------------------------------------------------------------------------

    [Scenario("the places of every layout fill the screen: none overlap, and the gap between them is the same everywhere, with none at the screen's edges")]
    public static void LayoutsFill()
    {
        foreach (var work in new[] { Desk, new RECT(1920, -200, 3000, 1720), new RECT(-2560, 0, 0, 1399) })
            foreach (int gap in new[] { 0, 8, 13 })
                foreach (var l in Layouts.For(work))
                {
                    Eq(144, l.Sum(c => (c.R - c.L) * (c.B - c.T)), "all of the screen");
                    var r = l.Select(c => c.On(work, gap)).ToArray();
                    Eq(work.Left, r.Min(x => x.Left), "from its left"); Eq(work.Right, r.Max(x => x.Right), "to its right");
                    Eq(work.Top, r.Min(x => x.Top), "from its top"); Eq(work.Bottom, r.Max(x => x.Bottom), "to its bottom");
                    for (int i = 0; i < l.Length; i++) for (int j = 0; j < l.Length; j++)
                    {
                        if (i == j) continue;
                        True(!r[i].Intersects(r[j]), "none over another");
                        if (l[i].R == l[j].L && l[i].Meets(l[j] with { L = 0, R = 12 })) Eq(gap, r[j].Left - r[i].Right, "the gap between two");
                        if (l[i].B == l[j].T && l[i].Meets(l[j] with { T = 0, B = 12 })) Eq(gap, r[j].Top - r[i].Bottom, "and one over the other");
                    }
                    True(Seams.Groups(Enumerable.Range(0, l.Length).ToDictionary(i => (nint)(i + 1), i => r[i]), gap).Single().Count == l.Length, "all of them stand together");
                }
        True(Layouts.For(new RECT(0, 0, 1080, 1880)).All(l => l.All(c => c.R - c.L >= 4)) && Layouts.For(new RECT(0, 0, 1080, 1880))[0][0] == new Cell(0, 0, 12, 6), "an upright screen is shared from top to bottom");
    }

    [Scenario("dragged to a side it's a half, to a corner a quarter, to the top all of the screen, and through a side shared with another screen it goes over")]
    public static void EdgesOfTheScreen()
    {
        var s = new RECT(0, 0, 1920, 1080);
        Cell? At(int x, int y, params Side[] open) => Layouts.AtEdge(new POINT(x, y), s, 12, d => open.Contains(d));
        Eq(new Cell(0, 0, 6, 12), At(0, 500), "left"); Eq(new Cell(6, 0, 12, 12), At(1919, 500), "right");
        Eq(new Cell(0, 0, 6, 6), At(3, 60), "a corner, along the side"); Eq(new Cell(0, 0, 6, 6), At(60, 3), "and along the top");
        Eq(new Cell(6, 6, 12, 12), At(1915, 1070), "the lower right"); Eq(new Cell(0, 0, 12, 12), At(960, 0), "the top");
        Eq(null, At(960, 500), "nothing in the middle"); Eq(null, At(960, 1079), "nor at the bottom, where the taskbar is");
        Eq(null, At(1919, 500, Side.Right), "the way over to the next screen");
        Eq(new Cell(0, 6, 12, 12), Layouts.AtEdge(new POINT(500, 1915), new RECT(0, 0, 1080, 1920), 12, _ => false), "an upright screen has an upper and a lower half");
        Eq(new Cell(8, 0, 12, 12), Layouts.Rest(new(6, 0, 12, 12), [new(0, 0, 8, 12)]), "beside two thirds, the third that's left");
        Eq(new Cell(8, 0, 12, 6), Layouts.Rest(new(6, 0, 12, 6), [new(0, 0, 8, 12)]), "and a quarter in it");
        Eq(new Cell(6, 0, 12, 12), Layouts.Rest(new(6, 0, 12, 12), [new(6, 0, 12, 12)]), "one on the same side changes nothing");
    }

    [Scenario("the Windows key and the arrows do what they do in Windows, and the same arrow again goes to the next screen or through a half, a third and two thirds")]
    public static void ArrowsStep()
    {
        Cell l = new(0, 0, 6, 12), r = new(6, 0, 12, 12);
        Step On(ArrangeKey k, Cell? c, bool max = false, bool next = false) => Layouts.On(k, c, max, next);
        Eq(new Step(StepDoes.Cell, l), On(ArrangeKey.Left, null), "to the left half"); Eq(new Step(StepDoes.Cell, r), On(ArrangeKey.Right, null, true), "from all of the screen too");
        Eq(new Step(StepDoes.Cell, new(0, 0, 4, 12)), On(ArrangeKey.Left, l), "again: a third"); Eq(new Step(StepDoes.Cell, new(0, 0, 8, 12)), On(ArrangeKey.Left, new(0, 0, 4, 12)), "two thirds");
        Eq(new Step(StepDoes.Cell, l), On(ArrangeKey.Left, new(0, 0, 8, 12)), "and the half again");
        Eq(new Step(StepDoes.Cell, r, true), On(ArrangeKey.Left, l, false, true), "with a screen there, its near half");
        Eq(StepDoes.Restore, On(ArrangeKey.Right, l).Does, "the other arrow gives its own size back");
        Eq(new Step(StepDoes.Cell, new(6, 0, 12, 6)), On(ArrangeKey.Right, new(0, 0, 6, 6)), "a quarter goes across");
        Eq(new Step(StepDoes.Cell, new(0, 0, 6, 6)), On(ArrangeKey.Up, l), "Up: the upper quarter"); Eq(StepDoes.Maximize, On(ArrangeKey.Up, new(0, 0, 6, 6)).Does, "then all of it");
        Eq(StepDoes.Maximize, On(ArrangeKey.Up, null).Does, "from its own size at once"); Eq(StepDoes.Nothing, On(ArrangeKey.Up, null, true).Does, "and no further");
        Eq(new Step(StepDoes.Cell, new(0, 6, 6, 12)), On(ArrangeKey.Down, l), "Down: the lower quarter"); Eq(StepDoes.Minimize, On(ArrangeKey.Down, new(0, 6, 6, 12)).Does, "then the taskbar");
        Eq(new Step(StepDoes.Cell, l), On(ArrangeKey.Up, new(0, 6, 6, 12)), "and back up"); Eq(new Step(StepDoes.Cell, l), On(ArrangeKey.Down, new(0, 0, 6, 6)), "or down from over it");
        Eq(StepDoes.Restore, On(ArrangeKey.Down, null, true).Does, "from all of the screen its own size"); Eq(StepDoes.Minimize, On(ArrangeKey.Down, null).Does, "and from that the taskbar");
        Eq(new Step(StepDoes.Cell, new(4, 0, 12, 12)), On(ArrangeKey.Right, new(2, 0, 10, 12)), "one in the middle goes to the side as it is");
        // no key ever leaves a place that isn't one
        foreach (var layout in Layouts.For(Desk).Concat(Layouts.For(new RECT(0, 0, 1000, 2000)))) foreach (var c in layout) foreach (var k in Enum.GetValues<ArrangeKey>()) foreach (bool n in new[] { false, true })
            if (On(k, c, false, n) is { Does: StepDoes.Cell, Cell: var to }) True(to is { L: >= 0, T: >= 0, R: <= 12, B: <= 12 } && to.R > to.L && to.B > to.T && !to.All, $"{c} {k}: {to}");
    }

    [Scenario("the places left for other windows: the rest of the layout it came from, or the other side of the screen")]
    public static void PlacesLeft()
    {
        string Left(Cell c, Cell[] taken = null, Cell[] layout = null) => string.Join(" ", Layouts.Left(c, taken ?? [], layout).Select(o => $"{o.L},{o.T}-{o.R},{o.B}"));
        Eq("6,0-12,12", Left(new(0, 0, 6, 12)), "beside a half"); Eq("0,0-8,12", Left(new(8, 0, 12, 12)), "beside a third");
        Eq("6,6-12,12 0,0-6,12", Left(new(6, 0, 12, 6)), "a quarter: under it, then the other side");
        Eq("6,0-12,6", Left(new(6, 6, 12, 12), [new(0, 0, 6, 12)]), "one side is taken"); Eq("0,6-6,12 6,6-12,12", Left(new(0, 0, 6, 6), [new(6, 0, 12, 6)]), "or a quarter of it");
        Eq("6,0-12,6 6,6-12,12", Left(new(0, 0, 6, 12), null, Layouts.For(Desk)[3]), "from a layout, the rest of it"); Eq("", Left(new(0, 0, 12, 12)), "nothing beside all of it");
    }

    // ---- standing together -------------------------------------------------------------------------------------

    [Scenario("windows beside each other are one group, and pulling the line between them moves every edge on it, but none under its least size")]
    public static void SeamsMoveTogether()
    {
        var four = Layouts.For(Desk)[4].Select((c, i) => ((nint)(i + 1), c.On(Desk, 8))).ToDictionary(x => x.Item1, x => x.Item2);
        Eq("1 Right, 2 Left", string.Join(", ", Seams.Along(four, 1, Side.Right, 8).OrderBy(m => m.h).Select(m => $"{m.h} {m.side}")), "of a grid, each row has its own line");
        var to = Seams.Pull(four, 1, Side.Right, 1200, 8, 200);
        Eq((1200, 1208), (to[1].Right, to[2].Left), "both along it"); Eq(four[2].Right, to[2].Right, "their other sides stay");
        var uneven = new Dictionary<nint, RECT>(four) { [1] = to[1], [2] = to[2] };
        Eq("1 Bottom, 2 Bottom, 3 Top, 4 Top", string.Join(", ", Seams.Along(uneven, 1, Side.Bottom, 8).OrderBy(m => m.h).Select(m => $"{m.h} {m.side}")), "and then the line across is one for all four");
        var far = Seams.Pull(four, 1, Side.Right, 1900, 8, 200); Eq(four[2].Right - 200, far[2].Left, "it stops at the least the others can be");
        // one over two: the line between the two isn't the upper one's
        var three = new Dictionary<nint, RECT> { [1] = Win(0, 0, 808, 400), [2] = Win(0, 408, 400, 400), [3] = Win(408, 408, 400, 400) };
        Eq("2 Right, 3 Left", string.Join(", ", Seams.Along(three, 2, Side.Right, 8).OrderBy(m => m.h).Select(m => $"{m.h} {m.side}")), "only the two");
        Eq("1 Bottom, 2 Top, 3 Top", string.Join(", ", Seams.Along(three, 2, Side.Top, 8).OrderBy(m => m.h).Select(m => $"{m.h} {m.side}")), "and all three at the line across");
        // two that happen to end at the same line with nothing between them
        var apart = new Dictionary<nint, RECT> { [1] = Win(0, 0, 400, 300), [2] = Win(0, 600, 400, 300) };
        Eq(1, Seams.Along(apart, 1, Side.Right, 8).Count, "they have nothing to do with each other"); Eq(0, Seams.Groups(apart, 8).Count, "and aren't a group");
        three[4] = Win(1000, 0, 300, 300); Eq(3, Seams.Groups(three, 8).Single().Count, "one apart isn't in it");
    }

    // ---- the glass ---------------------------------------------------------------------------------------------

    static List<Vector2[]> GooOf(float apart, float reach, float rim = 6)
    {
        var g = new Goo(); g.Set([new(100, 100, 700, 600, 8, rim, 0), new(700 + apart, 200, 1300, 500, 8, rim, reach)]); return g.Lines();
    }

    [Scenario("the glass around two windows is a rim around each while they're apart, reaches out as they come near, is one piece when it touches, and runs around both once they stand together")]
    public static void GooReachesOut()
    {
        const float k = 60;
        var apart = GooOf(200, k); Eq(2, apart.Count, "two rims");
        True(Math.Abs(apart.Max(l => l.Min(p => p.X)) - 894) < 0.6f && Math.Abs(apart.Min(l => l.Max(p => p.X)) - 706) < 0.6f, "each as far out as it is anywhere");
        var near = GooOf(48, k); Eq(2, near.Count, "still two");
        float right = near.Min(l => l.Max(p => p.X)), left = near.Max(l => l.Min(p => p.X));
        True(right > 709 && left < 739, $"both reach for the other: {right:0.0} and {left:0.0}");
        var one = near.First(l => l.Min(p => p.X) < 200);
        True(one.Where(p => p.X > 709).All(p => p.Y is > 190 and < 510) && one.Any(p => p.X > 709 && Math.Abs(p.Y - 350) < 160), "only along the length where they face each other");
        True(Goo.Bridges(6, k) is > 41 and < 43, "42 apart it touches"); Eq(1, GooOf(38, k).Count, "and is one piece");
        var joined = GooOf(8, 14); Eq(1, joined.Count, "beside each other, one line around both"); True(joined[0].Min(p => p.X) < 95 && joined[0].Max(p => p.X) > 1305, "both of them");
        Eq(2, GooOf(38, 0).Count, "without the reach it stays apart");
        Eq(0, new Goo().Lines().Count, "nothing around nothing");
        var hole = new Goo(); hole.Set([new(0, 0, 800, 100, 0, 6, 0), new(0, 108, 100, 500, 0, 6, 10), new(700, 108, 800, 500, 0, 6, 10), new(108, 400, 692, 500, 0, 6, 10)]);
        Eq(2, hole.Lines().Count, "around a hole there's a line inside too");
    }

    [Scenario("the glass's outline is closed, never jumps, and is quick to find on a screen full of windows")]
    public static void GooIsQuick()
    {
        var rnd = new Random(7);
        for (int n = 0; n < 60; n++)
        {
            var g = new Goo(); var l = new List<Goo.Drop>();
            for (int i = 0; i < 4; i++) { float x = rnd.Next(1500), y = rnd.Next(800); l.Add(new(x, y, x + rnd.Next(100, 900), y + rnd.Next(100, 700), 8, 6, rnd.Next(80))); }
            g.Set(l);
            foreach (var line in g.Lines()) foreach (var p in line) True(Math.Abs(g.Away(p.X, p.Y)) < 0.8f, "every point is on the outline");
        }
        var wide = new Goo(); wide.Set(Layouts.For(Desk)[4].Select(c => new Goo.Drop(c.On(new RECT(0, 0, 3840, 2100), 12), 12, 9, 60)));
        wide.Lines(); var t = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < 20; i++) wide.Lines();
        double ms = t.Elapsed.TotalMilliseconds / 20; Console.WriteLine($"    {ms:0.00} ms on a 4K screen, {wide.Lines().Sum(x => x.Length)} points"); True(ms < 12, $"{ms:0.0} ms a frame");
    }
}
