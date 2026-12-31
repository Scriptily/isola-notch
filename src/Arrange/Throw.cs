using Isola.Native;

namespace Isola.Arrange;

/// <summary>
/// A window let go of while it moves carries on and slows down, as in m417z's "Slick Window Arrangement". Its feel is
/// kept: that one gives the window its speed and takes 15% off every 15.6 ms, which is this curve at any refresh rate.
/// </summary>
public sealed class Throw
{
    /// <summary>How long the speed takes to fall to a third, in seconds: a throw goes as far as this at its first speed.</summary>
    public const double Fade = 0.104;
    /// <summary>What the hand did longer ago than this has nothing to do with how it let go.</summary>
    const double Span = 0.1;
    /// <summary>Slower than this (pixels a second, at 100%) it was put down, not thrown.</summary>
    public const double Least = 120;

    readonly List<(double t, double x, double y)> path = new();

    public void Clear() => path.Clear();
    public void Add(double t, double x, double y)
    {
        path.Add((t, x, y));
        while (path.Count > 2 && t - path[1].t > Span) path.RemoveAt(0);
    }

    /// <summary>How fast it goes now, in pixels a second. Held still for a moment and it doesn't, however fast it came there.</summary>
    public (double x, double y) Speed(double now)
    {
        if (path.Count < 2) return default;
        var last = path[^1];
        // the newest point at least a tenth of a second old, or the oldest there is
        int i = 0; while (i + 1 < path.Count && now - path[i + 1].t >= Span) i++;
        double over = now - path[i].t;
        return over < 0.012 ? default : ((last.x - path[i].x) / Math.Max(over, 0.03), (last.y - path[i].y) / Math.Max(over, 0.03));
    }

    /// <summary>One step of the slide along one axis: how far it goes in <paramref name="dt"/> seconds, and the speed that's left.</summary>
    public static (double by, double left) Step(double speed, double dt)
    {
        double k = Math.Exp(-dt / Fade);
        return (speed * Fade * (1 - k), speed * k);
    }

    /// <summary>
    /// Where the point the window was held by may be: on any screen's work area. At its edge it bounces, hardly: a thrown
    /// window never leaves with its title bar.
    /// </summary>
    public static (double x, double y, bool hitX, bool hitY) Within(double x, double y, double fromX, double fromY, IReadOnlyList<RECT> works)
    {
        bool On(double px, double py) { foreach (var w in works) if (px >= w.Left && px < w.Right && py >= w.Top && py < w.Bottom) return true; return false; }
        if (works.Count == 0 || On(x, y) || !On(fromX, fromY)) return (x, y, false, false);
        var at = works.First(w => fromX >= w.Left && fromX < w.Right && fromY >= w.Top && fromY < w.Bottom);
        // one axis at a time: along a wall it slides on
        if (On(x, fromY)) return (x, Math.Clamp(y, at.Top, at.Bottom - 1), false, true);
        if (On(fromX, y)) return (Math.Clamp(x, at.Left, at.Right - 1), y, true, false);
        return (Math.Clamp(x, at.Left, at.Right - 1), Math.Clamp(y, at.Top, at.Bottom - 1), true, true);
    }
}
