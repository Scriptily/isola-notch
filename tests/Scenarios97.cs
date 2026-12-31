using Isola.Arrange;
using Isola.Native;

namespace Isola.Tests;

public static partial class Scenarios
{
    /// <summary>A desk with screens, where windows get to their places when told to (<see cref="Land"/>).</summary>
    internal sealed class FakeScreens : IDesk
    {
        public readonly List<Screen> All = [new(1, new RECT(0, 0, 1920, 1080), new RECT(0, 0, 1920, 1040), 1)];
        public readonly Dictionary<nint, RECT> At = new(), Normals = new(); public readonly HashSet<nint> Max = new(), Min = new(), Fixed = new(); public readonly Dictionary<nint, RECT> On = new();
        public string Log = ""; public Arranged A; public readonly Dictionary<nint, RECT> Before = new(); public string Rooms = "";
        public FakeScreens(params (nint h, RECT r)[] windows) { foreach (var (h, r) in windows) At[h] = r; A = new Arranged(this, Before) { Room = (h, s, l, _) => Rooms = string.Join(" ", l) }; }
        public IReadOnlyList<Screen> Screens() => All;
        public RECT? Frame(nint h) => !Min.Contains(h) && At.TryGetValue(h, out var r) ? Max.Contains(h) ? All.First(s => r.Left < s.Bounds.Right && r.Right > s.Bounds.Left).Work : r : null;
        public bool Exists(nint h) => At.ContainsKey(h); public bool Maximized(nint h) => Max.Contains(h); public bool Minimized(nint h) => Min.Contains(h); public bool Sizes(nint h) => !Fixed.Contains(h);
        public RECT? Normal(nint h) => At.TryGetValue(h, out var r) ? r : null;
        public void Send(IReadOnlyList<(nint h, RECT to)> p, RECT? within) { foreach (var (h, to) in p) On[h] = to; }
        public nint MaxOn; public void Maximize(nint h, RECT normal, Screen on) { MaxOn = on?.Handle ?? 0; Max.Add(h); At[h] = normal; Log += $"max{h} "; } public void Minimize(nint h) { Min.Add(h); Log += $"min{h} "; } public void Return(nint h) { Min.Remove(h); Log += $"back{h} "; }
        public void Land() { foreach (var (h, r) in On.ToList()) { Max.Remove(h); Min.Remove(h); At[h] = r; On.Remove(h); A.Arrived(h, r); } }
        public void Press(nint h, params ArrangeKey[] keys) { foreach (var k in keys) { A.Key(k, h); Land(); } }
        public string Groups => string.Join(" ", A.Groups.Select(g => string.Join("+", g.At.Keys.OrderBy(x => x))));
        public RECT Cell(int l, int t, int r, int b, int screen = 0) => new Cell(l, t, r, b).On(All[screen].Work, All[screen].Px(8));
    }

    [Scenario("the arrows give a window its places and its own size back, whatever it went through in between")]
    public static void KeysArrange()
    {
        var own = Win(300, 200, 800, 600); var d = new FakeScreens((1, own));
        d.Press(1, ArrangeKey.Left); Eq(d.Cell(0, 0, 6, 12), d.At[1], "the left half"); Eq("6,0-12,12", d.Rooms, "with the other half to give");
        d.Press(1, ArrangeKey.Left); Eq(d.Cell(0, 0, 4, 12), d.At[1], "a third"); d.Press(1, ArrangeKey.Up); Eq(d.Cell(0, 0, 4, 6), d.At[1], "its upper half");
        d.Press(1, ArrangeKey.Up); True(d.Max.Contains(1), "all of it"); d.Press(1, ArrangeKey.Down); Eq((own, false), (d.At[1], d.Max.Contains(1)), "and its own size at last");
        d.Press(1, ArrangeKey.Left, ArrangeKey.Right); Eq(own, d.At[1], "the other arrow does it too"); True(!d.Before.ContainsKey(1), "and nothing is kept");
        d.Press(1, ArrangeKey.Down); True(d.Min.Contains(1), "then the taskbar"); d.Press(1, ArrangeKey.Left); Eq(0, d.On.Count, "from there nothing");
        d = new FakeScreens((1, own)); d.Max.Add(1); d.Press(1, ArrangeKey.Right); Eq((d.Cell(6, 0, 12, 12), own), (d.At[1], d.Before[1]), "a maximized one goes there and remembers its own size, not the screen's");
        d = new FakeScreens((1, own)); d.Fixed.Add(1); d.Press(1, ArrangeKey.Left); Eq(own, d.At[1], "one that can't be sized stays as it is");
        d = new FakeScreens((1, own)); d.Press(1, ArrangeKey.Left); d.At[1] = Win(500, 300, 700, 500); d.Press(1, ArrangeKey.Left); Eq(d.Cell(0, 0, 6, 12), d.At[1], "moved away by hand it starts over"); 
    }

    [Scenario("the same arrow goes on to the next screen, in its own scale and size, and the last one goes through the sizes")]
    public static void KeysAcrossScreens()
    {
        var d = new FakeScreens((1, Win(300, 200, 800, 600))); d.All.Add(new(2, new RECT(1920, 0, 5760, 2160), new RECT(1920, 0, 5760, 2088), 2)); d.All.Add(new(3, new RECT(0, 1080, 1920, 2160), new RECT(0, 1080, 1920, 2120), 1));
        d.Press(1, ArrangeKey.Right, ArrangeKey.Right); Eq(d.Cell(0, 0, 6, 12, 1), d.At[1], "the near half of the next one"); Eq((1920, 16), (d.At[1].Left, d.Cell(6, 0, 12, 12, 1).Left - d.At[1].Right), "from its edge, with twice the gap after it");
        d.Press(1, ArrangeKey.Right, ArrangeKey.Right); True(d.At[1].Equals(d.Cell(6, 0, 12, 12, 1)) || d.At[1].Left > 1920, "on along it"); d.Press(1, ArrangeKey.Down, ArrangeKey.Up);
        d.Press(1, ArrangeKey.Down, ArrangeKey.Down); True(d.Min.Contains(1), "down to the taskbar");
    }

    [Scenario("beside a window with two thirds of the screen, a half is the third that's left; pressing on, the two share the screen and both move")]
    public static void KeysShare()
    {
        var d = new FakeScreens((1, Win(100, 100, 700, 500)), (2, Win(900, 200, 700, 500)));
        d.Press(1, ArrangeKey.Left, ArrangeKey.Left, ArrangeKey.Left); d.Press(2, ArrangeKey.Right); Eq(d.Cell(8, 0, 12, 12), d.At[2], "the third"); Eq("1+2", d.Groups, "they stand together"); Eq("", d.Rooms, "no room is left");
        d.Press(2, ArrangeKey.Right); Eq((d.Cell(0, 0, 4, 12), d.Cell(4, 0, 12, 12)), (d.At[1], d.At[2]), "two thirds for it, and the other gives way");
        d.Press(2, ArrangeKey.Right); Eq((d.Cell(0, 0, 6, 12), d.Cell(6, 0, 12, 12)), (d.At[1], d.At[2]), "halves");
        d.Min.Add(2); d.A.Look(); Eq("", d.Groups, "put away, it isn't beside the other any more"); d.Min.Remove(2); d.A.Look(); Eq("1+2", d.Groups, "back up, it is");
        d.At[2] = Win(500, 500, 700, 500); d.A.Look(); Eq("", d.Groups, "moved by its own program it has left"); True(!d.Before.ContainsKey(2), "and that's its size now");
        d.At.Remove(1); d.A.Look(); True(!d.Before.ContainsKey(1) && d.A.CellOf(1) == null, "closed, it's forgotten: Windows gives its number out again");
    }

    [Scenario("a window put down beside another stands with it, one put down alone doesn't, and one that slips back into its place keeps it")]
    public static void StandsBeside()
    {
        var d = new FakeScreens((1, Win(100, 100, 600, 500)), (2, Win(708, 100, 400, 300)), (3, Win(1300, 600, 300, 300)));
        d.A.Rested(2, d.At[2], new Pull(0, 0, true, true, 1, 0)); Eq("1+2", d.Groups, "beside it");
        d.A.Rested(3, d.At[3], default); Eq("1+2", d.Groups, "alone"); d.A.Rested(3, d.At[3], new Pull(0, 0, true, false, 0, 0)); Eq("1+2", d.Groups, "at the screen's edge is alone too");
        d.A.Put(3, d.All[0], new(6, 0, 12, 12), null, d.At[3]); d.Land(); var half = d.At[3]; d.A.Rested(3, half, default); Eq(new Cell(6, 0, 12, 12), d.A.CellOf(3), "a click that slipped");
        d.At[3] = Win(1000, 300, 300, 300); d.A.Rested(3, d.At[3], default); True(d.A.CellOf(3) == null && !d.Before.ContainsKey(3), "taken away it has none");
    }

    [Scenario("let go with the glass joined, a window goes up to the other and gets its height, or that of the two it reaches, and isn't squeezed in where there's no room")]
    public static void JoinsAsTall()
    {
        var a = Win(300, 100, 600, 700); var f = Win(930, 150, 500, 400); var d = new FakeScreens((1, a), (2, f)); var all = new Dictionary<nint, RECT> { [1] = a };
        Eq(Win(908, 100, 500, 700), d.A.Joined(2, f, new(1, Side.Left, 30), all), "as tall as it, the gap away");
        Eq(Win(300, 808, 600, 1040 - 808), d.A.Joined(2, Win(350, 830, 500, 400), new(1, Side.Top, 30), all), "under it as wide, and no further than the screen");
        Eq(null, d.A.Joined(2, Win(20, 150, 500, 400), new(1, Side.Right, 10), new Dictionary<nint, RECT> { [1] = Win(200, 100, 600, 700) }), "no room to its left");
        d.A.Match = false; Eq(Win(908, 150, 500, 400), d.A.Joined(2, f, new(1, Side.Left, 30), all), "its own size, if that's wanted"); d.A.Match = true;
        d.A.Join(2, Win(908, 100, 500, 700), 1); Eq("", d.Groups, "on its way"); d.Land(); Eq("1+2", d.Groups, "then they stand together"); True(!d.Before.ContainsKey(2), "and the size it got there is its own");
        // two over each other on the right side of a third
        var two = new FakeScreens((1, Win(900, 100, 500, 300)), (3, Win(900, 408, 500, 292)), (2, Win(300, 200, 560, 400))); two.A.Rested(3, two.At[3], new Pull(0, 0, true, true, 0, 1)); Eq("1+3", two.Groups, "one over the other");
        var both = two.A.Joined(2, two.At[2], new(1, Side.Right, 40), two.At); Eq(Win(332, 100, 560, 600), both, "as tall as both of them");
        var one = two.A.Joined(2, Win(300, 100, 560, 260), new(1, Side.Right, 40), two.At); Eq(300, one.Value.Height, "beside only the upper one, as tall as that");
        d.Fixed.Add(2); Eq(Win(908, 150, 500, 400), d.A.Joined(2, f, new(1, Side.Left, 30), all), "one that can't be sized only moves");
    }

    [Scenario("dragged to the top it's maximized and has the size back it had before the drag, and the place shown is the place it gets")]
    public static void EdgesArrange()
    {
        var was = Win(300, 200, 800, 600); var d = new FakeScreens((1, was), (2, Win(100, 100, 500, 500))); d.All.Add(new(2, new RECT(1920, 0, 3840, 1080), new RECT(1920, 0, 3840, 1080), 1));
        d.At[1] = Win(700, -10, 800, 600); d.A.Put(1, d.All[0], d.A.AtEdge(new POINT(960, 2), 1).Cell, null, was); True(d.Max.Contains(1) && d.At[1].Equals(was), "not where the hand had it, half over the top");
        Eq(null, d.A.AtEdge(new POINT(1919, 500), 1), "the way over to the next screen"); Eq(null, d.A.AtEdge(new POINT(1921, 500), 1), "from both sides");
        Eq(new Cell(6, 0, 12, 12), d.A.AtEdge(new POINT(3839, 500), 1).Cell, "its far side has a half");
        d.Press(2, ArrangeKey.Left, ArrangeKey.Down, ArrangeKey.Up); var aim = d.A.AtEdge(new POINT(3839, 500), 2); d.A.Put(2, aim.Screen, aim.Cell); d.Land(); Eq(aim.At, d.At[2], "as it was shown");
    }

    [Scenario("a group sized at the line between two keeps its places: a half pulled wider is two thirds, and the next arrow goes on from there")]
    public static void SizedTogether()
    {
        var d = new FakeScreens((1, Win(100, 100, 700, 500)), (2, Win(900, 200, 700, 500))); d.Press(1, ArrangeKey.Left); d.Press(2, ArrangeKey.Right);
        var to = Seams.Pull(d.At, 1, Side.Right, 1275, 8, 220); foreach (var (h, r) in to) d.At[h] = r; d.A.Resized(to); Eq("1+2", d.Groups, "still together");
        Eq((new Cell(0, 0, 8, 12), new Cell(8, 0, 12, 12)), (d.A.CellOf(1), d.A.CellOf(2)), "two thirds and one"); d.Press(1, ArrangeKey.Left); Eq((d.Cell(0, 0, 6, 12), d.Cell(6, 0, 12, 12)), (d.At[1], d.At[2]), "and the next size from there");
    }
}
