namespace Isola.App;

/// <summary>
/// Whether frames are keeping up with the screen, from the times its refreshes were waited for: a gap half again as
/// long as one refresh missed at least one. The refresh is the screen's own rate when it's known (<see cref="Known"/>);
/// only without it is it guessed from the shortest recent gap, which goes wrong when every frame misses: the shortest
/// gap was then two refreshes, every gap counted as on time or not by that, and the island, held to every other
/// "refresh", drew 34 times a second on a 120 Hz screen.
/// </summary>
internal sealed class RefreshWatch
{
    const int Keep = 60;
    readonly double[] gaps = new double[Keep];
    int count, next;
    double last = -1;

    /// <summary>A refresh was waited for at <paramref name="now"/> (seconds).</summary>
    public void Refreshed(double now)
    {
        if (last >= 0)
        {
            double g = now - last;
            if (g > 0 && g < 0.1) { gaps[next] = g; next = (next + 1) % Keep; if (count < Keep) count++; }   // a pause isn't a missed refresh
        }
        last = now;
    }

    /// <summary>One refresh of the screen, in seconds, when Windows says what its rate is (0 if not).</summary>
    public double Known { get; set; }

    /// <summary>Forget it all (the motion it watched ended).</summary>
    public void Clear() { count = next = 0; last = -1; }

    /// <summary>One refresh, in seconds: the screen's, or else the shortest recent gap; 0 until something's known.</summary>
    public double Period
    {
        get
        {
            if (Known > 0) return Known;
            if (count == 0) return 0;
            double p = double.MaxValue;
            for (int i = 0; i < count; i++) p = Math.Min(p, gaps[i]);
            return p;
        }
    }

    /// <summary>Recent gaps that missed a refresh.</summary>
    public int Missed
    {
        get
        {
            double p = Period, n = 0;
            for (int i = 0; i < count; i++) if (gaps[i] > 1.5 * p) n++;
            return (int)n;
        }
    }

    /// <summary>Falling behind: after a fifth of a second or so, more than one refresh in six was missed.</summary>
    public bool Behind => count >= 20 && Missed * 6 > count;
}
