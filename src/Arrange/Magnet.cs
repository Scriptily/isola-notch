using Isola.Native;

namespace Isola.Arrange;

/// <summary>What a moving window sticks to: how far it's pulled, and to which window (0: a screen's edge) on each axis.</summary>
public readonly record struct Pull(int Dx, int Dy, bool X, bool Y, nint OfX, nint OfY);

/// <summary>A window beside the moving one, and on which of its sides.</summary>
/// <param name="Side">of the moving window: the one that faces the other</param>
/// <param name="Apart">pixels between the two</param>
public readonly record struct Beside(nint Of, Side Side, int Apart);

public enum Side { Left, Top, Right, Bottom }

/// <summary>
/// The edges a window sticks to while it's moved: those of the other windows, as far as they can be seen, and of every
/// screen. What sticks to what follows m417z's "Slick Window Arrangement" for Windhawk (GPL-3.0): only edges that face
/// each other, the nearest one within reach, and only where the two overlap along the edge. Added here: a gap between
/// them, once beside a window, lining up with its top or bottom, and over one, lining up with the sides of it that are
/// seen: two windows can be put exactly one over the other.
///
/// Built once as the drag begins and never changed, so any thread may ask.
/// </summary>
public sealed class Magnet
{
    /// <param name="Line">where the edge is</param>
    /// <param name="At">where the moving window's edge goes: the gap away from it</param>
    readonly record struct Edge(int Line, int At, int From, int To, nint Of);

    // by which edge of the moving window sticks there
    readonly List<Edge>[] edges = { new(), new(), new(), new() };
    readonly Dictionary<nint, RECT> windows = new();
    readonly RECT[] works;
    readonly int gap;

    /// <param name="topFirst">the other windows, the topmost first</param>
    /// <param name="works">every screen without its taskbar</param>
    public Magnet(IEnumerable<(nint h, RECT r)> topFirst, IReadOnlyList<RECT> works, int gap)
    {
        this.works = works.ToArray(); this.gap = gap;
        foreach (var (h, r) in topFirst.Reverse())
        {
            if (r.Width <= 0 || r.Height <= 0) continue;
            for (int s = 0; s < 4; s++) Cover(edges[s], s is 0 or 2, r);
            windows[h] = r;
            edges[(int)Side.Right].Add(new(r.Left, r.Left - gap, r.Top, r.Bottom, h));
            edges[(int)Side.Left].Add(new(r.Right, r.Right + gap, r.Top, r.Bottom, h));
            edges[(int)Side.Bottom].Add(new(r.Top, r.Top - gap, r.Left, r.Right, h));
            edges[(int)Side.Top].Add(new(r.Bottom, r.Bottom + gap, r.Left, r.Right, h));
        }
        foreach (var w in works)
        {
            edges[(int)Side.Left].Add(new(w.Left, w.Left, w.Top, w.Bottom, 0));
            edges[(int)Side.Right].Add(new(w.Right, w.Right, w.Top, w.Bottom, 0));
            edges[(int)Side.Top].Add(new(w.Top, w.Top, w.Left, w.Right, 0));
            edges[(int)Side.Bottom].Add(new(w.Bottom, w.Bottom, w.Left, w.Right, 0));
        }
    }

    /// <summary>Shorter than this and what's left of an edge isn't one anybody would aim for.</summary>
    const int Least = 12;

    /// <summary>A window over the others hides the parts of their edges under it.</summary>
    static void Cover(List<Edge> l, bool upright, RECT r)
    {
        int a = upright ? r.Left : r.Top, b = upright ? r.Right : r.Bottom, from = upright ? r.Top : r.Left, to = upright ? r.Bottom : r.Right;
        for (int i = l.Count - 1; i >= 0; i--)
        {
            var e = l[i];
            if (e.Line <= a || e.Line >= b || e.To <= from || e.From >= to) continue;
            l.RemoveAt(i);
            if (to < e.To && e.To - to >= Least) l.Insert(i, e with { From = to });
            if (from > e.From && from - e.From >= Least) l.Insert(i, e with { To = from });
        }
    }

    static int Of(RECT r, Side s) => s switch { Side.Left => r.Left, Side.Top => r.Top, Side.Right => r.Right, _ => r.Bottom };
    static (int from, int to) Along(RECT r, Side s) => s is Side.Left or Side.Right ? (r.Top, r.Bottom) : (r.Left, r.Right);

    (int by, bool any, nint of) Nearest(RECT w, Side a, Side b, int reach)
    {
        int best = int.MaxValue; nint of = 0;
        foreach (var s in new[] { a, b })
        {
            var (from, to) = Along(w, s); int at = Of(w, s);
            foreach (var e in edges[(int)s])
            {
                int by = e.At - at;
                if (Math.Abs(by) > reach || Math.Abs(by) >= Math.Abs((long)best) || e.From >= to || e.To <= from) continue;
                best = by; of = e.Of;
            }
        }
        return best == int.MaxValue ? default : (best, true, of);
    }

    /// <summary>How far a window there is pulled, with edges reaching <paramref name="reach"/> pixels.</summary>
    /// <param name="over">also to the sides of windows it lies over; one that slides on by itself would be caught by every one on its way</param>
    public Pull Snap(RECT w, int reach, bool over = false)
    {
        if (reach <= 0) return default;
        var (dx, x, ofX) = Nearest(w, Side.Left, Side.Right, reach);
        var (dy, y, ofY) = Nearest(w, Side.Top, Side.Bottom, reach);
        // beside a window: level with it at the top or at the bottom, whichever is nearer
        if (x && !y && ofX != 0) (dy, y) = Level(w.Top, w.Bottom, windows[ofX].Top, windows[ofX].Bottom, reach);
        if (y && !x && ofY != 0) (dx, x) = Level(w.Left, w.Right, windows[ofY].Left, windows[ofY].Right, reach);
        if (over && !x) (dx, x) = Over(w, Side.Left, Side.Right, reach);
        if (over && !y) (dy, y) = Over(w, Side.Top, Side.Bottom, reach);
        // never where its title bar can't be reached any more
        if (y && !Reachable(Moved(w, x ? dx : 0, dy))) (dy, y, ofY) = (0, false, 0);
        return new Pull(dx, dy, x, y, ofX, ofY);
    }

    /// <summary>To the same side of a window under it. They don't stand together for it.</summary>
    (int by, bool any) Over(RECT w, Side a, Side b, int reach)
    {
        int best = int.MaxValue;
        // what's left to see of a window's left side is what a right one sticks to, and so on
        foreach (var (mine, list) in new[] { (a, edges[(int)b]), (b, edges[(int)a]) })
            foreach (var e in list)
            {
                if (e.Of == 0 || windows[e.Of] is var r && (r.Left >= w.Right || r.Right <= w.Left || r.Top >= w.Bottom || r.Bottom <= w.Top)) continue;
                int by = e.Line - Of(w, mine);
                if (Math.Abs(by) <= reach && Math.Abs((long)by) < Math.Abs((long)best)) best = by;
            }
        return best == int.MaxValue ? default : (best, true);
    }

    static (int by, bool any) Level(int a, int b, int to, int until, int reach)
    {
        int first = to - a, last = until - b, by = Math.Abs(first) <= Math.Abs(last) ? first : last;
        return Math.Abs(by) <= reach ? (by, true) : default;
    }

    internal static RECT Moved(RECT r, int dx, int dy) => new(r.Left + dx, r.Top + dy, r.Right + dx, r.Bottom + dy);

    /// <summary>Its title bar is on a screen (one just over the top edge counts while it's dragged there).</summary>
    bool Reachable(RECT w) => works.Any(s => w.Top >= s.Top && w.Top < s.Bottom - 24 && w.Right > s.Left + 40 && w.Left < s.Right - 40);

    /// <summary>The windows whose edge faces one of <paramref name="w"/>'s, no more than <paramref name="reach"/> away, the nearest first.</summary>
    /// <param name="along">how much of the two edges has to be beside each other</param>
    public List<Beside> Near(RECT w, int reach, int along)
    {
        var found = new List<Beside>();
        foreach (Side s in Enum.GetValues<Side>())
        {
            var (from, to) = Along(w, s); int at = Of(w, s);
            foreach (var e in edges[(int)s])
            {
                if (e.Of == 0) continue;
                int apart = s is Side.Left or Side.Top ? at - e.Line : e.Line - at;
                // (a little over it counts: it's what the magnet or the hand does on the way there)
                if (apart > reach || apart < -reach / 3 || Math.Min(e.To, to) - Math.Max(e.From, from) < Math.Min(along, Math.Min(e.To - e.From, to - from))) continue;
                if (!found.Any(f => f.Of == e.Of && f.Side == s)) found.Add(new(e.Of, s, apart));
            }
        }
        return found.OrderBy(f => Math.Abs(f.Apart)).ToList();
    }

    public RECT? Window(nint h) => windows.TryGetValue(h, out var r) ? r : null;
    public IReadOnlyDictionary<nint, RECT> Windows => windows;
}
