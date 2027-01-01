using Isola.App;
using Isola.Native;

namespace Isola.Arrange;

/// <summary>A screen, as windows are arranged on it.</summary>
public sealed record Screen(nint Handle, RECT Bounds, RECT Work, float Scale)
{
    public int Px(double dips) => (int)Math.Round(dips * Scale);
}

/// <summary>The windows and screens there are, and what can be done to them.</summary>
public interface IDesk
{
    IReadOnlyList<Screen> Screens();
    /// <summary>What's seen of a window; null when it's gone, put away or can't be seen.</summary>
    RECT? Frame(nint h);
    bool Exists(nint h);
    bool Maximized(nint h);
    bool Minimized(nint h);
    /// <summary>It can be made bigger and smaller.</summary>
    bool Sizes(nint h);
    /// <summary>The size and place it has when it's neither maximized nor put away.</summary>
    RECT? Normal(nint h);
    /// <summary>On its way to a place already, it's not where it will be.</summary>
    void Send(IReadOnlyList<(nint h, RECT to)> places, RECT? within);
    /// <summary>All of the screen, with the size it's given back to later.</summary>
    void Maximize(nint h, RECT normal, Screen on);
    void Minimize(nint h);
    /// <summary>One that was put away comes back, to the front.</summary>
    void Return(nint h);
}

/// <summary>What a window that's held would do if it were let go now.</summary>
/// <param name="Layout">the ready-made layout the place is in, when it's one of those</param>
public sealed record Aim(Screen Screen, Cell Cell, RECT At, Cell[] Layout = null);

/// <summary>
/// Which windows have a place, what size each had before it, and which stand together. All on the UI thread; what's
/// written down here is checked against where the windows really are each time it matters, since anyone may move them.
/// </summary>
public sealed class Arranged
{
    /// <param name="Cell">its place on the screen; null for one that only stands beside another</param>
    /// <param name="At">where it lay when it got there</param>
    sealed record Place(nint Screen, Cell? Cell, RECT At);

    readonly IDesk desk;
    readonly Dictionary<nint, Place> places = new();
    readonly HashSet<nint> going = new();   // on their way
    /// <summary>The size each had before, shared with the drag: it gives it back.</summary>
    public readonly IDictionary<nint, RECT> Before;
    /// <summary>The window that's in the hand, off its place: it's in no group meanwhile, and its place is kept for when the drag is given up.</summary>
    public nint Held { get => held; set { if (held == value) return; held = value; Regroup(); } }
    nint held;
    /// <summary>Maximized from here; the size each had is kept until it isn't any more.</summary>
    readonly HashSet<nint> filled = new();
    /// <summary>Pixels between windows, at 100%.</summary>
    public int Gap = 8;
    /// <summary>Windows that are joined get the same height, or width.</summary>
    public bool Match = true;
    /// <summary>The groups aren't what they were.</summary>
    public Action Changed = () => { };
    /// <summary>There's room left beside a window that got a place.</summary>
    public Action<nint, Screen, List<Cell>, Cell[]> Room = (_, _, _, _) => { };

    public Arranged(IDesk desk, IDictionary<nint, RECT> before) { this.desk = desk; Before = before; }

    public IReadOnlyList<Standing> Groups { get; private set; } = [];

    // ---- where things are --------------------------------------------------------------------------------------

    static bool Same(RECT a, RECT b, int by) => Math.Abs(a.Left - b.Left) <= by && Math.Abs(a.Top - b.Top) <= by && Math.Abs(a.Right - b.Right) <= by && Math.Abs(a.Bottom - b.Bottom) <= by;

    public Screen ScreenAt(int x, int y)
    {
        Screen near = null; long best = long.MaxValue;
        foreach (var s in desk.Screens())
        {
            long dx = Math.Max(Math.Max(s.Bounds.Left - x, x - s.Bounds.Right + 1), 0), dy = Math.Max(Math.Max(s.Bounds.Top - y, y - s.Bounds.Bottom + 1), 0), d = dx * dx + dy * dy;
            if (d < best) { best = d; near = s; }
        }
        return near;
    }
    public Screen On(nint monitor) => desk.Screens().FirstOrDefault(s => s.Handle == monitor);
    Screen ScreenOf(RECT r) => ScreenAt((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);

    /// <summary>The place a window is in now; null when it's in none, or was moved out of it.</summary>
    public Cell? CellOf(nint h) => places.TryGetValue(h, out var p) && (going.Contains(h) || desk.Frame(h) is { } f && Same(f, p.At, 2)) ? p.Cell : null;

    /// <summary>The place it was last given, wherever it is by now; null when it was taken out of it.</summary>
    public Cell? PlaceOf(nint h) => places.TryGetValue(h, out var p) ? p.Cell : null;

    /// <summary>It has that place on that screen, and lies there or is on its way. A program that made its window a little smaller or bigger there hasn't left it.</summary>
    public bool Stands(nint h, Screen s, Cell c) => places.TryGetValue(h, out var p) && p.Screen == s.Handle && p.Cell == c && !desk.Minimized(h) && !desk.Maximized(h)
        && (going.Contains(h) || desk.Frame(h) is { } f && Same(f, p.At, s.Px(40)));

    /// <summary>The places taken on a screen by other windows that can be seen there.</summary>
    IEnumerable<Cell> Taken(Screen s, nint but) => places.Where(p => p.Key != but && p.Value.Screen == s.Handle && CellOf(p.Key) != null && !desk.Minimized(p.Key)).Select(p => p.Value.Cell.Value).ToList();

    /// <summary>Looks at where the windows really are: one moved by hand or by its own program has lost its place, one put away or closed leaves its group.</summary>
    public void Look()
    {
        foreach (var h in places.Keys.ToList())
        {
            if (!desk.Exists(h)) { places.Remove(h); Before.Remove(h); going.Remove(h); continue; }
            if (h == held || going.Contains(h) || desk.Minimized(h)) continue;   // put away it comes back to the same place
            if (desk.Maximized(h)) { places.Remove(h); continue; }   // what it had before stays: it's given back to it
            if (desk.Frame(h) is { } f && !Same(f, places[h].At, 2)) Forget(h);
        }
        foreach (var h in Before.Keys.ToList())
        {
            if (!desk.Exists(h)) { Before.Remove(h); filled.Remove(h); continue; }
            if (places.ContainsKey(h) || h == held || desk.Minimized(h) || going.Contains(h)) continue;
            // given its size back by its own button: that's its size now (a moment passes until Windows says it's maximized)
            if (desk.Maximized(h)) filled.Remove(h); else if (!filled.Contains(h)) Before.Remove(h);
        }
        Regroup();
    }

    /// <summary>It was moved or sized by its own means.</summary>
    public void Forget(nint h) { places.Remove(h); Before.Remove(h); going.Remove(h); filled.Remove(h); }

    /// <summary>Arranging was turned off: windows stay where they are, and nothing is known of them.</summary>
    public void Reset() { places.Clear(); Before.Clear(); going.Clear(); filled.Clear(); held = 0; Regroup(); }

    void Regroup()
    {
        var at = new Dictionary<nint, RECT>();
        foreach (var h in places.Keys) if (h != held && !going.Contains(h) && !desk.Minimized(h) && desk.Frame(h) is { } f) at[h] = f;
        var groups = new List<Standing>();
        foreach (var on in at.Keys.GroupBy(h => ScreenOf(at[h])))
        {
            int gap = on.Key?.Px(Gap) ?? Gap;
            foreach (var g in Seams.Groups(on.ToDictionary(h => h, h => at[h]), gap, 3)) groups.Add(new Standing(g.ToDictionary(h => h, h => at[h])));
        }
        bool same = groups.Count == Groups.Count && groups.Zip(Groups).All(x => x.First.At.Count == x.Second.At.Count && x.First.At.All(a => x.Second.At.TryGetValue(a.Key, out var r) && r.Equals(a.Value)));
        if (same) return;
        Groups = groups; Changed();
    }

    // ---- getting a place ---------------------------------------------------------------------------------------

    /// <summary>What it goes back to: the size it had, unless it had a place already.</summary>
    void Remember(nint h, RECT? was = null)
    {
        if (Before.ContainsKey(h)) return;
        if ((desk.Maximized(h) || desk.Minimized(h) ? desk.Normal(h) : was ?? desk.Frame(h)) is { } r) Before[h] = r;
    }

    /// <summary>Into a place on a screen. <paramref name="was"/>: where it lay before the hand took it.</summary>
    public void Put(nint h, Screen s, Cell c, Cell[] layout = null, RECT? was = null, bool offer = true)
    {
        if (c.All) { Maximize(h, was, s); return; }
        if (layout == null) c = Layouts.Rest(c, Taken(s, h));
        Remember(h, was);
        var to = c.On(s.Work, s.Px(Gap));
        places[h] = new Place(s.Handle, c, to); going.Add(h);
        desk.Send([(h, to)], s.Work);
        Regroup();
        if (offer) Room(h, s, Layouts.Left(c, Taken(s, h), layout), layout);
    }

    /// <summary>A screen shared between windows, chosen together in the switcher.</summary>
    /// <param name="mine">whether this one may be arranged; one that mayn't leaves its part to whoever asked</param>
    /// <returns>each one's part: where it's going, or for one that mayn't, where it would</returns>
    public (nint h, RECT at, bool sent)[] Share(Screen s, IReadOnlyList<nint> windows, Func<nint, bool> mine)
    {
        var cells = Layouts.Shared(s.Work, windows.Count);
        return windows.Select((h, i) =>
        {
            bool m = mine(h); if (m) Put(h, s, cells[i], cells, offer: false);
            return (h, cells[i].On(s.Work, s.Px(Gap)), m);
        }).ToArray();
    }

    /// <param name="on">the screen; null: the one it's on</param>
    void Maximize(nint h, RECT? was = null, Screen on = null)
    {
        Remember(h, was);
        places.Remove(h); going.Remove(h); filled.Add(h);
        desk.Maximize(h, Before.TryGetValue(h, out var b) ? b : was ?? desk.Frame(h) ?? default, on);
        Regroup();
    }

    void Restore(nint h)
    {
        places.Remove(h); filled.Remove(h);
        RECT? own = Before.Remove(h, out var had) ? had : desk.Normal(h);
        if (own is { } b)
        {
            // it comes back on the screen it's on now, all of it in sight
            var s = desk.Frame(h) is { } f ? ScreenOf(f) : ScreenOf(b);
            if (s != null) b = ScreenOf(b)?.Handle == s.Handle ? Into(b, s.Work) : Into(Magnet.Moved(b = Scaled(b, ScreenOf(b)?.Scale ?? s.Scale, s.Scale), s.Work.Left + (s.Work.Width - b.Width) / 2 - b.Left, s.Work.Top + (s.Work.Height - b.Height) / 2 - b.Top), s.Work);
            going.Remove(h); desk.Send([(h, b)], null);
        }
        Regroup();
    }
    /// <summary>A size it had on a screen with one scale, as it is with another.</summary>
    internal static RECT Scaled(RECT r, float from, float to) => from == to || from <= 0 ? r : new(r.Left, r.Top, r.Left + (int)MathF.Round(r.Width * to / from), r.Top + (int)MathF.Round(r.Height * to / from));
    static RECT Into(RECT r, RECT work) => Magnet.Moved(r, Math.Max(work.Left - r.Left, Math.Min(0, work.Right - r.Right)), Math.Max(work.Top - r.Top, Math.Min(0, work.Bottom - r.Bottom)));

    /// <summary>It got where it was sent, or as near as it would go.</summary>
    public void Arrived(nint h, RECT at)
    {
        going.Remove(h);
        if (places.TryGetValue(h, out var p)) places[h] = p with { At = at };
        Regroup();
    }

    /// <summary>The drag was given up, and it goes back to where it was.</summary>
    public void GivenUp(nint h) { if (places.ContainsKey(h)) going.Add(h); Held = 0; }

    /// <summary>The window the arrows put away last, for a moment.</summary>
    public nint Away;

    /// <summary>The Windows key and an arrow.</summary>
    public void Key(ArrangeKey k, nint h)
    {
        if (desk.Minimized(h)) return;
        bool max = desk.Maximized(h);
        if ((max ? desk.Normal(h) : desk.Frame(h)) is null) return;
        var s = ScreenOf(desk.Frame(h) ?? desk.Normal(h).Value);
        if (s == null || !desk.Sizes(h) && k is not ArrangeKey.Down) return;
        var next = k is ArrangeKey.Left or ArrangeKey.Right ? Next(s, k == ArrangeKey.Left) : null;
        var step = Layouts.On(k, max ? null : CellOf(h), max, next != null);
        switch (step.Does)
        {
            case StepDoes.Cell: PutKey(h, step.Next ? next : s, step.Cell); break;
            case StepDoes.Maximize: Maximize(h); break;
            case StepDoes.Restore: Restore(h); break;
            case StepDoes.Minimize: desk.Minimize(h); Away = h; break;
        }
    }

    /// <summary>
    /// The first press beside a window that has its share takes what's left; pressing on goes through the sizes, and the
    /// window beside it gives way.
    /// </summary>
    void PutKey(nint h, Screen s, Cell c)
    {
        if (CellOf(h) is not { } n || places[h].Screen != s.Handle || n.Tall != c.Tall || n.T != c.T || (n.L == c.L) == (n.R == c.R)) { Put(h, s, c); return; }
        // the ones across the line it had give or take the difference
        var sends = new List<(nint, RECT)>(); int from = n.L == c.L ? n.R : n.L, to = n.L == c.L ? c.R : c.L; bool right = n.L == c.L;
        foreach (var (o, p) in places.ToList())
        {
            if (o == h || p.Screen != s.Handle || CellOf(o) is not { } d || desk.Minimized(o) || !d.Meets(new Cell(0, n.T, 12, n.B))) continue;
            if ((right ? d.L : d.R) != from) continue;
            var e = right ? d with { L = to } : d with { R = to };
            if (e.R - e.L < 3) continue;
            var r = e.On(s.Work, s.Px(Gap)); places[o] = p with { Cell = e, At = r }; going.Add(o); sends.Add((o, r));
        }
        var mine = c.On(s.Work, s.Px(Gap)); places[h] = places[h] with { Cell = c, At = mine }; going.Add(h); sends.Insert(0, (h, mine));
        desk.Send(sends, s.Work); Regroup();
        if (sends.Count == 1) Room(h, s, Layouts.Left(c, Taken(s, h)), null);
    }

    /// <summary>The nearest screen that way that's level with this one.</summary>
    Screen Next(Screen s, bool left) => desk.Screens()
        .Where(o => o.Handle != s.Handle && (left ? o.Bounds.Right <= s.Bounds.Left + 8 : o.Bounds.Left >= s.Bounds.Right - 8) && o.Bounds.Top < s.Bounds.Bottom && o.Bounds.Bottom > s.Bounds.Top)
        .OrderBy(o => left ? s.Bounds.Left - o.Bounds.Right : o.Bounds.Left - s.Bounds.Right).FirstOrDefault();

    /// <summary>What the edge of the screen the pointer is at stands for.</summary>
    /// <param name="rests">it stays there: an edge with another screen past it counts as well then, and a bit further in, as nothing stops the pointer at it</param>
    public Aim AtEdge(POINT p, nint h, bool rests = false)
    {
        var s = ScreenAt(p.X, p.Y); if (s == null) return null;
        bool Open(Side side)
        {
            if (rests) return false;
            var (x, y) = side switch { Side.Left => (s.Bounds.Left - 2, p.Y), Side.Right => (s.Bounds.Right + 1, p.Y), Side.Top => (p.X, s.Bounds.Top - 2), _ => (p.X, s.Bounds.Bottom + 1) };
            return desk.Screens().Any(o => o.Handle != s.Handle && x >= o.Bounds.Left && x < o.Bounds.Right && y >= o.Bounds.Top && y < o.Bounds.Bottom);
        }
        if (Layouts.AtEdge(p, s.Bounds, s.Px(rests ? 16 : 10), Open) is not { } c) return null;
        return For(s, Layouts.Rest(c, Taken(s, h)));
    }
    public Aim For(Screen s, Cell c, Cell[] layout = null) => new(s, c, c.All ? s.Work : c.On(s.Work, s.Px(Gap)), layout);

    // ---- standing beside another -------------------------------------------------------------------------------

    /// <summary>It lies still. Beside another window it stands with it from now on.</summary>
    public void Rested(nint h, RECT at, Pull pull, IReadOnlyDictionary<nint, RECT> with = null)
    {
        if (with != null) foreach (var o in with.Keys) if (places.TryGetValue(o, out var p) && desk.Frame(o) is { } f) places[o] = p with { Cell = null, At = f };
        if (places.TryGetValue(h, out var mine) && Same(mine.At, at, 2)) { Regroup(); return; }   // put back where it was
        bool beside = pull.OfX != 0 || pull.OfY != 0 || with is { Count: > 0 };
        if (!beside) { Forget(h); Regroup(); return; }
        places[h] = new Place(ScreenOf(at)?.Handle ?? 0, null, at);
        foreach (nint o in new[] { pull.OfX, pull.OfY }) if (o != 0 && !places.ContainsKey(o) && desk.Frame(o) is { } f && !desk.Maximized(o)) places[o] = new Place(ScreenOf(f)?.Handle ?? 0, null, f);
        Regroup();
    }

    /// <summary>
    /// Where a window goes that's let go of with the glass joined to another: up to the gap beside it, and as tall (or as
    /// wide) as what it stands beside there. Null when there's no room for it.
    /// </summary>
    public RECT? Joined(nint h, RECT f, Beside b, IReadOnlyDictionary<nint, RECT> all)
    {
        if (!all.TryGetValue(b.Of, out var o) || ScreenOf(o) is not { } s) return null;
        int gap = s.Px(Gap), least = s.Px(280);
        bool upright = b.Side is Side.Left or Side.Right;
        // the others of its group at the same edge that this one reaches: two small ones are as tall as the two together
        var edge = o;
        if (Groups.FirstOrDefault(g => g.At.ContainsKey(b.Of)) is { } group)
            foreach (var (k, r) in group.At)
            {
                if (k == h || k == b.Of) continue;
                bool level = b.Side switch { Side.Left => Math.Abs(r.Right - o.Right) <= 3, Side.Right => Math.Abs(r.Left - o.Left) <= 3, Side.Top => Math.Abs(r.Bottom - o.Bottom) <= 3, _ => Math.Abs(r.Top - o.Top) <= 3 };
                int along = upright ? Math.Min(f.Bottom, r.Bottom) - Math.Max(f.Top, r.Top) : Math.Min(f.Right, r.Right) - Math.Max(f.Left, r.Left);
                if (level && along > (upright ? r.Height : r.Width) / 3) edge = DragRun.Union(edge, r);
            }
        bool sizes = Match && desk.Sizes(h);
        int w = f.Width, t = f.Height;
        if (upright)
        {
            int room = b.Side == Side.Left ? s.Work.Right - (o.Right + gap) : o.Left - gap - s.Work.Left;
            if (sizes) { if (room < Math.Min(least, w)) return null; w = Math.Min(w, room); t = edge.Height; } else if (room < w) return null;
            int x = b.Side == Side.Left ? o.Right + gap : o.Left - gap - w;
            return new RECT(x, sizes ? edge.Top : f.Top, x + w, (sizes ? edge.Top : f.Top) + t);
        }
        int high = b.Side == Side.Top ? s.Work.Bottom - (o.Bottom + gap) : o.Top - gap - s.Work.Top;
        int leastHigh = s.Px(160);
        if (sizes) { if (high < Math.Min(leastHigh, t)) return null; t = Math.Min(t, high); w = edge.Width; } else if (high < t) return null;
        int y = b.Side == Side.Top ? o.Bottom + gap : o.Top - gap - t;
        return new RECT(sizes ? edge.Left : f.Left, y, (sizes ? edge.Left : f.Left) + w, y + t);
    }

    /// <summary>
    /// Sends it there, standing with that one from now on. The size it gets there is its own: it was put there by hand,
    /// and moved on a little, it would jump back to one that may not even fit there.
    /// </summary>
    public void Join(nint h, RECT to, nint with)
    {
        Before.Remove(h);   // it has come off whatever place it had
        places[h] = new Place(ScreenOf(to)?.Handle ?? 0, null, to); going.Add(h);
        // one its own program has moved since isn't where it was known to be: left at that, it would be out of the group at the next look
        if (desk.Frame(with) is { } now && !going.Contains(with) && places.TryGetValue(with, out var had) && !Same(now, had.At, 2)) Forget(with);
        if (!places.ContainsKey(with) && desk.Frame(with) is { } f) places[with] = new Place(ScreenOf(f)?.Handle ?? 0, null, f);
        desk.Send([(h, to)], null);
        Regroup();
    }

    /// <summary>One of a group was sized at an edge and the others went along.</summary>
    public void Resized(IReadOnlyDictionary<nint, RECT> at)
    {
        foreach (var (h, r) in at)
            if (places.TryGetValue(h, out var p))
                places[h] = p with { At = r, Cell = p.Cell is { } c && desk.Screens().FirstOrDefault(s => s.Handle == p.Screen) is { } on ? Nearest(c, r, on) : null };
        Regroup();
    }
    /// <summary>The place nearest to where a sized window ends up, if it's near one at all: a half pulled to two thirds is that.</summary>
    Cell? Nearest(Cell c, RECT r, Screen s)
    {
        int At(int v, int start, int size) => (int)Math.Round(12.0 * (v - start) / Math.Max(1, size));
        var n = new Cell(At(r.Left, s.Work.Left, s.Work.Width), At(r.Top, s.Work.Top, s.Work.Height), At(r.Right, s.Work.Left, s.Work.Width), At(r.Bottom, s.Work.Top, s.Work.Height));
        return n.L >= 0 && n.T >= 0 && n.R <= 12 && n.B <= 12 && n.R > n.L && n.B > n.T ? n : null;
    }
}
