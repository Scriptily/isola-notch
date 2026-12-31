using Isola.Native;

namespace Isola.Arrange;

/// <summary>A place on a screen, in twelfths of it (halves, thirds and quarters all come out whole).</summary>
public readonly record struct Cell(int L, int T, int R, int B)
{
    public const int Full = 12;
    public bool Tall => T == 0 && B == Full;
    public bool Wide => L == 0 && R == Full;
    public bool All => Tall && Wide;
    /// <summary>The same with across and down exchanged: for a screen that stands upright.</summary>
    public Cell Turned() => new(T, L, B, R);
    public override string ToString() => $"{L},{T}-{R},{B}";
    public bool Meets(Cell o) => L < o.R && R > o.L && T < o.B && B > o.T;

    /// <summary>
    /// Where that is on a screen, in pixels. Two cells that share a line are the gap apart. At the screen's edges there's
    /// none: a window sent to a corner goes into it, or it looks as if it had missed.
    /// </summary>
    public RECT On(RECT work, int gap)
    {
        int w = work.Width + gap, h = work.Height + gap;   // each cell with the gap after it
        int X(int c) => work.Left + (int)Math.Round(w * (double)c / Full);
        int Y(int c) => work.Top + (int)Math.Round(h * (double)c / Full);
        return new RECT(X(L), Y(T), X(R) - gap, Y(B) - gap);
    }
}

public enum ArrangeKey { Left, Up, Right, Down }

/// <summary>What a press of the Windows key and an arrow does to a window.</summary>
public enum StepDoes { Nothing, Cell, Maximize, Restore, Minimize }
/// <param name="Next">on the neighboring screen that way</param>
public readonly record struct Step(StepDoes Does, Cell Cell = default, bool Next = false);

/// <summary>The ready-made layouts, what the edges of a screen stand for, and how the arrows go through them.</summary>
public static class Layouts
{
    static readonly Cell[][] flat =
    {
        [new(0, 0, 6, 12), new(6, 0, 12, 12)],
        [new(0, 0, 8, 12), new(8, 0, 12, 12)],
        [new(0, 0, 4, 12), new(4, 0, 8, 12), new(8, 0, 12, 12)],
        [new(0, 0, 6, 12), new(6, 0, 12, 6), new(6, 6, 12, 12)],
        [new(0, 0, 6, 6), new(6, 0, 12, 6), new(0, 6, 6, 12), new(6, 6, 12, 12)],
        [new(0, 0, 3, 12), new(3, 0, 9, 12), new(9, 0, 12, 12)],
    };
    // side by side, columns of a screen this narrow are too thin for a window
    static readonly Cell[][] upright = flat.Select(l => l.Select(c => c.Turned()).OrderBy(c => c.T).ThenBy(c => c.L).ToArray()).ToArray();

    /// <summary>
    /// A screen shared out between up to six windows: two halves, a half and two quarters, four quarters, and from five
    /// on thirds. A tall screen is shared from top to bottom.
    /// </summary>
    public static Cell[] Shared(RECT work, int n)
    {
        // by columns along the longer side, each with its number of windows; the first ones get the bigger share
        int cols = n <= 3 ? Math.Min(n, 2) : (int)Math.Ceiling(Math.Sqrt(n));
        var cells = new List<Cell>();
        for (int c = 0; c < cols; c++)
            for (int r = 0, rows = n / cols + (c >= cols - n % cols ? 1 : 0); r < rows; r++)
                cells.Add(new(Cell.Full * c / cols, Cell.Full * r / rows, Cell.Full * (c + 1) / cols, Cell.Full * (r + 1) / rows));
        return cells.Select(c => work.Height > work.Width ? c.Turned() : c).ToArray();
    }

    /// <summary>The layouts offered on a screen: six, each made of two to four places.</summary>
    public static IReadOnlyList<Cell[]> For(RECT work) => work.Height > work.Width ? upright : flat;

    /// <summary>
    /// What letting go of a window there does: a side is half the screen, a corner a quarter, the top all of it (null:
    /// nothing, it stays where it's dropped). A side shared with another screen has none: that's the way over.
    /// </summary>
    /// <param name="screen">all of the screen the pointer is on</param>
    /// <param name="edge">how near the edge the pointer has to be, in pixels</param>
    /// <param name="open">whether another screen goes on past that side at the pointer</param>
    public static Cell? AtEdge(POINT p, RECT screen, int edge, Func<Side, bool> open)
    {
        bool l = p.X < screen.Left + edge && !open(Side.Left), r = p.X >= screen.Right - edge && !open(Side.Right);
        bool t = p.Y < screen.Top + edge && !open(Side.Top), b = p.Y >= screen.Bottom - edge && !open(Side.Bottom);
        // a corner reaches further along the sides than into the screen: it's aimed at by sliding along one of them
        int along = Math.Max(edge, Math.Min(screen.Width, screen.Height) / 7);
        bool high = p.Y < screen.Top + along, low = p.Y >= screen.Bottom - along, left = p.X < screen.Left + along, right = p.X >= screen.Right - along;
        bool upright = screen.Height > screen.Width;
        if (l || r) return new Cell(l ? 0 : 6, low ? 6 : 0, l ? 6 : 12, high ? 6 : 12);
        if (t && (left || right)) return new Cell(left ? 0 : 6, 0, left ? 6 : 12, 6);
        if (t) return new Cell(0, 0, 12, 12);
        if (b && (left || right)) return new Cell(left ? 0 : 6, 6, left ? 6 : 12, 12);
        // the bottom is where the taskbar is, and a window let go there was only put low; upright, it's half the screen
        return b && upright ? new Cell(0, 6, 12, 12) : null;
    }

    /// <summary>
    /// A half (or a half of it) beside a window that already has its own share of the screen takes what that one left:
    /// next to one of two thirds, a third.
    /// </summary>
    /// <param name="there">the places taken on that screen</param>
    public static Cell Rest(Cell c, IEnumerable<Cell> there)
    {
        if (c.All || c.Tall == c.Wide && (c.R - c.L != 6 || c.B - c.T != 6)) return c;
        foreach (var o in there)
        {
            if (o.Tall && !o.Wide && c.L == 0 && c.R == 6 && o.R == 12 && o.L is >= 3 and <= 9) return c with { R = o.L };
            if (o.Tall && !o.Wide && c.R == 12 && c.L == 6 && o.L == 0 && o.R is >= 3 and <= 9) return c with { L = o.R };
            if (o.Wide && !o.Tall && c.T == 0 && c.B == 6 && o.B == 12 && o.T is >= 3 and <= 9) return c with { B = o.T };
            if (o.Wide && !o.Tall && c.B == 12 && c.T == 6 && o.T == 0 && o.B is >= 3 and <= 9) return c with { T = o.B };
        }
        return c;
    }

    /// <summary>
    /// What's left of the layout a window went into, for other windows: the layout's other places when it came from one,
    /// or the other side of the screen (and, beside a quarter, the other quarter under or over it first).
    /// </summary>
    public static List<Cell> Left(Cell c, IEnumerable<Cell> taken, IReadOnlyList<Cell> layout = null)
    {
        var free = new List<Cell>();
        if (c.All) return free;
        var used = taken.Append(c).ToList();
        void Offer(Cell o) { if (o.R > o.L && o.B > o.T && !used.Any(o.Meets) && !free.Any(o.Meets)) free.Add(o); }
        if (layout != null) { foreach (var o in layout) if (o != c) Offer(o); return free; }
        if (c.Tall) { Offer(new(c.R, 0, 12, 12)); Offer(new(0, 0, c.L, 12)); }
        else if (c.Wide) { Offer(new(0, c.B, 12, 12)); Offer(new(0, 0, 12, c.T)); }
        else
        {
            Offer(c.T == 0 ? new(c.L, c.B, c.R, 12) : new(c.L, 0, c.R, c.T));
            var side = c.L == 0 ? new Cell(c.R, 0, 12, 12) : new Cell(0, 0, c.L, 12);
            Offer(side);
            // that side has one window in it already: what's beside it there
            if (!free.Contains(side)) { Offer(side with { B = c.T == 0 ? c.B : c.T }); Offer(side with { T = c.T == 0 ? c.B : c.T }); }
        }
        return free;
    }

    static readonly int[] shares = { 6, 4, 8 };   // a half, then a third, then two thirds

    /// <summary>
    /// The Windows key and an arrow, as in Windows: to a side, from there up and down to its quarters, Up to all of the
    /// screen, Down back to its own size and then to the taskbar. What's new is the same arrow again: on to the next
    /// screen that way, or with none there, through a half, a third and two thirds.
    /// </summary>
    /// <param name="now">the place it's in; null when it's in none</param>
    /// <param name="next">whether there's a screen that way</param>
    public static Step On(ArrangeKey key, Cell? now, bool maximized, bool next)
    {
        if (key is ArrangeKey.Left or ArrangeKey.Right)
        {
            bool left = key == ArrangeKey.Left;
            var half = left ? new Cell(0, 0, 6, 12) : new Cell(6, 0, 12, 12);
            if (now is not { } c || maximized || c.Wide) return new(StepDoes.Cell, now is { Wide: true, Tall: false } w && !maximized ? half with { T = w.T, B = w.B } : half);
            int width = c.R - c.L;
            bool there = left ? c.L == 0 : c.R == 12, across = left ? c.R == 12 : c.L == 0;
            if (there)
            {
                if (next) return new(StepDoes.Cell, left ? c with { L = 12 - width, R = 12 } : c with { L = 0, R = width }, true);
                int share = shares[(Array.IndexOf(shares, width) + 1) % 3];
                return new(StepDoes.Cell, left ? c with { R = share } : c with { L = 12 - share });
            }
            if (across && c.Tall) return new(StepDoes.Restore);
            return new(StepDoes.Cell, left ? c with { L = 0, R = width } : c with { L = 12 - width, R = 12 });
        }
        if (key == ArrangeKey.Up)
        {
            if (maximized) return default;
            if (now is not { } c || c.Wide && c.T == 0) return new(StepDoes.Maximize);
            if (c.Tall) return new(StepDoes.Cell, c with { B = 6 });
            return c.T == 0 || c.Wide ? new(StepDoes.Maximize) : new(StepDoes.Cell, c with { T = 0 });
        }
        if (maximized) return new(StepDoes.Restore);
        if (now is not { } d) return new(StepDoes.Minimize);
        if (d.Tall && !d.Wide) return new(StepDoes.Cell, d with { T = 6 });
        if (d.All) return new(StepDoes.Restore);
        if (d.T > 0) return new(StepDoes.Minimize);
        return new(StepDoes.Cell, d.Wide ? new Cell(0, 6, 12, 12) : d with { B = 12 });
    }
}
