namespace Isola.App;

/// <summary>
/// Whether frames are keeping up with the screen, from the times its refreshes were waited for: the shortest recent
/// gap is one refresh, and a gap half again as long missed at least one. Knows nothing of the screen's rate, so it
/// holds on any screen (60, 120, 144 Hz, or one whose rate changes).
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

    /// <summary>Forget it all (the motion it watched ended).</summary>
    public void Clear() { count = next = 0; last = -1; }

    /// <summary>One refresh, in seconds, as the shortest recent gap; 0 until something's been seen.</summary>
    public double Period
    {
        get
        {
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
