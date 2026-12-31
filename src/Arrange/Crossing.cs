using Isola.Native;

namespace Isola.Arrange;

/// <summary>A screen as Windows counts it for a window's scale: all of it, and that scale.</summary>
public readonly record struct Pane(RECT Bounds, float Scale);

/// <summary>
/// A window on its way between two screens with different scales.
///
/// Windows gives a window the scale of the screen most of it is on, and its program sizes it anew for that. A window
/// that gets smaller around the pointer may have most of itself back on the first screen: it's scaled up again, is over
/// the edge again, and so on, dozens of times a second, for as long as the pointer is in a strip that's a few hundred
/// pixels wide for a large window. In its own drags Windows sees to that; a window moved from outside is only moved.
/// So where the window would go back, the pointer keeps its distance to the window's middle as the size changes, and a
/// window that has just come to a screen stays there until the hand has really moved on, or back.
/// </summary>
public sealed class Crossing
{
    IReadOnlyList<Pane> panes = []; int on; POINT at; bool held;
    /// <summary>How far the hand has to go before the screen may change again, in pixels at 100%.</summary>
    const int Hand = 24;
    /// <summary>How many times it went to a screen with another scale, for the log.</summary>
    public int Times;

    public void Begin(IReadOnlyList<Pane> all, RECT window)
    {
        panes = all is { Count: > 1 } && all.Any(p => p.Scale != all[0].Scale) ? all : [];
        on = On(window); held = false; Times = 0;
    }

    int On(RECT r)
    {
        int best = -1; long most = 0;
        for (int i = 0; i < panes.Count; i++)
        {
            var b = panes[i].Bounds; long w = Math.Min(r.Right, b.Right) - Math.Max(r.Left, b.Left), h = Math.Min(r.Bottom, b.Bottom) - Math.Max(r.Top, b.Top);
            if (w > 0 && h > 0 && w * h > most) { most = w * h; best = i; }
        }
        return best;
    }

    /// <summary>Where a window that's wanted there may go now.</summary>
    /// <param name="hand">where the pointer is; for a window that slides by itself, its middle</param>
    public RECT Keep(RECT want, POINT hand)
    {
        if (panes.Count == 0) return want;
        int to = On(want);
        if (held)
        {
            var (dx, dy) = Way(from, on);
            int gone = (hand.X - at.X) * dx + (hand.Y - at.Y) * dy, enough = (int)(Hand * Math.Max(panes[on].Scale, panes[from].Scale));
            if (gone <= -enough || to == on && Math.Max(Math.Abs(hand.X - at.X), Math.Abs(hand.Y - at.Y)) >= enough) held = false;
            else return to == on ? want : Onto(want, on);
        }
        if (to < 0 || to == on) return want;
        if (on >= 0 && panes[to].Scale != panes[on].Scale) { from = on; at = hand; held = true; Times++; }
        on = to;
        return want;
    }
    int from;

    /// <summary>
    /// For a window that gets another size at the same time: on the screen it's on, whatever that takes. Going to the
    /// next one in the same step, its program would have the new size scaled once more, and it stays that big.
    /// </summary>
    public RECT Stay(RECT want)
    {
        if (panes.Count == 0 || on < 0 || On(want) is var to && (to < 0 || to == on)) return want;
        from = On(want); return Onto(want, on);
    }

    /// <summary>The scale of the screen most of a window is on; 0 when it makes no difference.</summary>
    public float ScaleAt(RECT r) => panes.Count > 0 && On(r) is >= 0 and var i ? panes[i].Scale : 0;

    /// <summary>
    /// The size a window should have where it lies, when it has the one for another screen: sent over the edge and back
    /// quickly, a busy program (Explorer) may only get to the first of the two, and stays a third too big. One that never
    /// changes its size isn't touched.
    /// </summary>
    public (int w, int h)? Right(RECT now, (int w, int h) own, float ownScale)
    {
        float k = ScaleAt(now); if (k == 0 || ownScale == 0) return null;
        bool Is(float s) => Math.Abs(now.Width - own.w * s / ownScale) <= 6 && Math.Abs(now.Height - own.h * s / ownScale) <= 6;
        if (Is(k) || Is(ownScale) || !panes.Any(p => Is(p.Scale))) return null;
        return ((int)Math.Round(own.w * k / ownScale), (int)Math.Round(own.h * k / ownScale));
    }

    /// <summary>Whether a window there is on the screen it has come to.</summary>
    public bool Holds(RECT r) => panes.Count == 0 || on < 0 || On(r) == on;

    /// <summary>The direction from one screen to another: across the edge they share.</summary>
    (int x, int y) Way(int a, int b)
    {
        RECT p = panes[a].Bounds, q = panes[b].Bounds;
        bool beside = Math.Min(p.Bottom, q.Bottom) > Math.Max(p.Top, q.Top);
        return beside ? (Math.Sign((long)q.Left + q.Right - p.Left - p.Right), 0) : (0, Math.Sign((long)q.Top + q.Bottom - p.Top - p.Bottom));
    }

    /// <summary>Moved over the edge just as far as it takes for most of it to be on that screen.</summary>
    RECT Onto(RECT r, int screen)
    {
        var (dx, dy) = Way(from, screen); int most = (dx != 0 ? r.Width : r.Height) + 8, low = 0, high = most;
        if (On(Magnet.Moved(r, dx * most, dy * most)) != screen) return r;
        while (high - low > 1) { int mid = (low + high) / 2; if (On(Magnet.Moved(r, dx * mid, dy * mid)) == screen) high = mid; else low = mid; }
        // (its borders nobody sees count for Windows too)
        return Magnet.Moved(r, dx * (high + 4), dy * (high + 4));
    }

    /// <summary>
    /// Where it's held after its width changed, as a share of it: as far from its middle as before, so that its middle
    /// stays where it was. Not past its ends.
    /// </summary>
    public static double Grab(double share, int before, int now) => now <= 0 ? share : Math.Clamp(0.5 + (share - 0.5) * before / now, 0.02, 0.98);
}
