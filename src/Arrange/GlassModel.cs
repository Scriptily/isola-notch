using Isola.Native;
using Isola.Render;

namespace Isola.Arrange;

/// <summary>
/// The glass around a held window and the ones it comes near to, as it moves: what's there, how far each rim is out, and
/// how much they reach for each other. Sizes are in DIPs, places in pixels.
///
/// Nothing shows while a window is only on its way past: the rims come out as it slows down beside another. Near it they
/// bulge toward each other, closer a neck joins them, and once they stand together one line runs around both.
/// </summary>
public sealed class GlassModel
{
    /// <summary>How wide the rim is.</summary>
    public const float Rim = 6;
    /// <summary>From how far away another window is reached for.</summary>
    public const float Near = 64;
    /// <summary>How far the glass reaches for another window, and how far it still does between ones that stand together: that rounds the corner where they meet.</summary>
    public const float Reach = 60, Resting = 14;
    /// <summary>Slower than the first the glass is all there, faster than the second there's none, in DIPs a second.</summary>
    public const double Slow = 250, Fast = 900;

    static readonly SpringSpec Out = new(0.30, 0.9), Away = new(0.20, 1), Reaching = new(0.34, 0.72), Settling = new(0.42, 0.5);

    sealed class Part { public nint H; public RECT At; public Spring Rim; public bool Joined; }
    readonly List<Part> others = new();
    Part held; readonly Spring reach = new(0, Reaching, 0.05);

    public nint Held => held?.H ?? 0;
    public bool Any => held != null && (held.Rim.Value > 0.01 || others.Any(o => o.Rim.Value > 0.01));
    public bool Has(nint h) => held?.H == h || others.Any(o => o.H == h);

    /// <param name="with">the windows it stands with already: their glass is there from the start</param>
    public void Begin(nint h, RECT at, IEnumerable<(nint h, RECT at)> with)
    {
        others.Clear();
        foreach (var (o, r) in with) others.Add(new Part { H = o, At = r, Rim = new Spring(1, Out), Joined = true });
        bool any = others.Count > 0;
        lit = false; held = new Part { H = h, At = at, Rim = new Spring(any ? 1 : 0, Out) }; reach.Snap(any ? Resting : 0); from = -1;
    }
    public void End() { held = null; others.Clear(); reach.Snap(0); }

    /// <summary>A group one of whose windows is near: its glass is one with this from now on.</summary>
    public void Adopt(IEnumerable<(nint h, RECT at)> group)
    {
        foreach (var (o, r) in group)
        {
            if (held?.H == o) continue;
            var p = others.Find(x => x.H == o);
            if (p == null) others.Add(p = new Part { H = o, Rim = new Spring(1, Out) });
            p.At = r; p.Joined = true; p.Rim.Snap(1);
        }
    }

    /// <param name="near">what it's beside now, and where that is</param>
    /// <param name="stands">it was let go beside them, and they stand together now</param>
    /// <param name="animated">false with Reduce motion: an outline that's there or isn't. It doesn't reach for the other window, bend toward it or go by how fast the hand is</param>
    /// <returns>whether anything still moves by itself</returns>
    public bool Step(double dt, RECT at, double speed, IReadOnlyList<(nint h, RECT at)> near, bool stands, bool animated)
    {
        if (held == null) return false;
        held.At = at;
        double slow = stands ? 1 : Math.Clamp((Fast - speed) / (Fast - Slow), 0, 1);
        if (near.Count == 0) slow = 0;
        if (!animated) { lit = near.Count > 0 && (stands || speed < (lit ? Fast : Slow)); slow = lit ? 1 : 0; }
        void To(Spring s, double v) => s.To(v, !animated ? SpringSpec.Reduced : v < s.Target ? Away : Out);
        // the one a held window was pulled away from: with nobody left beside it, it's a window like any other
        if (!stands && others.Count(o => o.Joined) == 1 && others.Find(o => o.Joined) is { } lone && !near.Any(n => n.h == lone.H)) lone.Joined = false;
        To(held.Rim, slow);
        foreach (var (h, r) in near)
        {
            var p = others.Find(x => x.H == h);
            if (p == null) others.Add(p = new Part { H = h, Rim = new Spring(0, Out) });
            p.At = r; if (!p.Joined) To(p.Rim, slow);
        }
        foreach (var p in others) if (!p.Joined && !near.Any(n => n.h == p.H)) To(p.Rim, 0);
        // let go, it holds on for as long as there's a way to go: the neck gets shorter, it never tears
        double left = 0;
        if (stands && near.Count > 0) { double apart = near.Min(n => Apart(at, n.at)); if (from < 0) from = apart; left = from > 0 ? Math.Clamp(apart / from, 0, 1) : 0; if (apart <= 14) left = 0; }
        else from = -1;
        reach.To(stands ? Resting + (Reach - Resting) * left : slow * Reach, stands ? Settling : Reaching);
        if (!animated) reach.Snap(Resting);
        bool moving = false;
        foreach (var s in others.Select(o => o.Rim).Append(held.Rim).Append(reach)) moving |= s.Step(dt);
        others.RemoveAll(o => !o.Joined && o.Rim.Target == 0 && o.Rim.Value < 0.01);
        return moving;
    }

    bool lit;   // with Reduce motion: whether there's glass now
    double from = -1;   // how far there was to go when it was let go
    static double Apart(RECT a, RECT b) => Math.Max(0, Math.Max(Math.Max(a.Left - b.Right, b.Left - a.Right), Math.Max(a.Top - b.Bottom, b.Top - a.Bottom)));

    /// <summary>Whether the glass between it and a window this many pixels away is in one piece now.</summary>
    public bool Bridges(int apart, float scale) => held != null && held.Rim.Value > 0.5 && apart <= Goo.Bridges((float)held.Rim.Value * Rim * scale, (float)Math.Max(0, reach.Value) * scale);

    /// <param name="round">how round the windows' own corners are, in DIPs</param>
    public void Drops(List<Goo.Drop> into, float scale, float round)
    {
        into.Clear(); if (held == null) return;
        // the ones that stand together first: how they meet doesn't change with what the held one does
        foreach (var o in others.OrderByDescending(o => o.Joined)) if (o.Rim.Value > 0.01) into.Add(new(o.At, round * scale, (float)o.Rim.Value * Rim * scale, o.Joined ? Resting * scale : 0));
        if (held.Rim.Value > 0.01) into.Add(new(held.At, round * scale, (float)held.Rim.Value * Rim * scale, (float)Math.Max(0, reach.Value) * scale));
    }

    public IEnumerable<RECT> Others => others.Where(o => o.Rim.Value > 0.01).Select(o => o.At);
    public float Shown => held == null ? 0 : (float)Math.Clamp(Math.Max(held.Rim.Value, others.Count == 0 ? 0 : others.Max(o => o.Rim.Value)) * 1.4, 0, 1);

    /// <summary>The glass of windows that stand together and lie still.</summary>
    public static void Still(List<Goo.Drop> into, IEnumerable<RECT> at, float scale, float round)
    {
        into.Clear(); foreach (var r in at) into.Add(new(r, round * scale, Rim * scale, Resting * scale));
    }
}
