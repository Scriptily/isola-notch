using Isola.Native;

namespace Isola.Arrange;

/// <summary>
/// Windows that stand beside each other with only the gap between them: which belong together, and what a pull at one of
/// their edges does to the rest.
/// </summary>
public static class Seams
{
    /// <summary>How far off the gap two windows may be and still count as beside each other: some apps round their size (a terminal, to whole letters).</summary>
    public const int Slack = 24;

    static int Shared(int a, int b, int c, int d) => Math.Min(b, d) - Math.Max(a, c);

    /// <summary>The side of <paramref name="a"/> that <paramref name="b"/> stands at, or null.</summary>
    public static Side? Touch(RECT a, RECT b, int gap, int slack = 2)
    {
        bool Near(int apart) => Math.Abs(apart - gap) <= slack;
        const int least = 24;
        if (Shared(a.Top, a.Bottom, b.Top, b.Bottom) >= least)
        {
            if (Near(b.Left - a.Right)) return Side.Right;
            if (Near(a.Left - b.Right)) return Side.Left;
        }
        if (Shared(a.Left, a.Right, b.Left, b.Right) >= least)
        {
            if (Near(b.Top - a.Bottom)) return Side.Bottom;
            if (Near(a.Top - b.Bottom)) return Side.Top;
        }
        return null;
    }

    /// <summary>The windows in groups of those that touch, one after another; one alone isn't a group.</summary>
    public static List<List<nint>> Groups(IReadOnlyDictionary<nint, RECT> at, int gap, int slack = 2)
    {
        var left = at.Keys.ToList(); var groups = new List<List<nint>>();
        while (left.Count > 0)
        {
            var g = new List<nint> { left[0] }; left.RemoveAt(0);
            for (int i = 0; i < g.Count; i++)
                for (int j = left.Count - 1; j >= 0; j--)
                    if (Touch(at[g[i]], at[left[j]], gap, slack) != null) { g.Add(left[j]); left.RemoveAt(j); }
            if (g.Count > 1) groups.Add(g);
        }
        return groups;
    }

    static int Get(RECT r, Side s) => s switch { Side.Left => r.Left, Side.Top => r.Top, Side.Right => r.Right, _ => r.Bottom };
    static RECT Set(RECT r, Side s, int v) { switch (s) { case Side.Left: r.Left = v; break; case Side.Top: r.Top = v; break; case Side.Right: r.Right = v; break; default: r.Bottom = v; break; } return r; }
    static Side Opposite(Side s) => (Side)(((int)s + 2) % 4);

    /// <summary>
    /// The edges that go along when one is pulled: every window standing at the same line, on either side of it, as far as
    /// they touch one after another. Of four in a grid, that's two: each row has a line of its own. Moved apart, they're not,
    /// and the line across is one for all four.
    /// </summary>
    public static List<(nint h, Side side)> Along(IReadOnlyDictionary<nint, RECT> at, nint who, Side side, int gap, int slack = 2)
    {
        var moves = new List<(nint h, Side side)> { (who, side) };
        bool upright = side is Side.Left or Side.Right;
        for (int i = 0; i < moves.Count; i++)
        {
            var (h, s) = moves[i]; var a = at[h];
            foreach (var (o, b) in at)
            {
                if (moves.Any(m => m.h == o)) continue;
                if (Touch(a, b, gap, slack) == s) { moves.Add((o, Opposite(s))); continue; }
                // the one next to it at the same line, across from the same window (two small ones beside a tall one)
                if (Math.Abs(Get(a, s) - Get(b, s)) <= slack && Touch(a, b, gap, slack) is { } t && upright != t is Side.Left or Side.Right
                    && at.Any(x => x.Key != h && x.Key != o && Touch(a, x.Value, gap, slack) == s && Touch(b, x.Value, gap, slack) == s)) moves.Add((o, s));
            }
        }
        return moves;
    }

    /// <summary>Where the others go when an edge of one of them is now at <paramref name="to"/>. None gets smaller than <paramref name="least"/>.</summary>
    public static Dictionary<nint, RECT> Pull(IReadOnlyDictionary<nint, RECT> at, nint who, Side side, int to, int gap, int least, int slack = 2)
    {
        var moves = Along(at, who, side, gap, slack); var result = new Dictionary<nint, RECT>();
        // the window it's pulled at ends up there whatever happens (its own program says so); the others stop at their least
        foreach (var (h, s) in moves)
        {
            var r = at[h]; bool same = s == side;
            int v = same ? to : side is Side.Right or Side.Bottom ? to + gap : to - gap;
            if (h != who)
            {
                int other = Get(r, Opposite(s));
                v = s is Side.Left or Side.Top ? Math.Min(v, other - least) : Math.Max(v, other + least);
            }
            result[h] = Set(r, s, v);
        }
        return result;
    }
}
