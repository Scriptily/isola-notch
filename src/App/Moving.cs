namespace Isola.App;

/// <summary>
/// A window beside the island that moves by itself: Settings, the clipboard panel, the window switcher. While one does,
/// the main loop keeps its time. Only Settings used to: the others got a look in once per frame of the island's, on the
/// island's clock, so with a song playing (the island draws its waveform all along) the clipboard panel's scrolling
/// missed refreshes, most visibly on a fast screen.
/// </summary>
internal interface IMoving
{
    nint Hwnd { get; }
    /// <summary>Its swap chain's ready signal while something in it moves; 0 while it's still.</summary>
    nint FrameWait { get; }
    /// <summary>Its Present waits for the refresh itself (see Surface.PresentWaits).</summary>
    bool PresentWaits { get; }
    /// <summary>Waits for the refresh of the screen it's on; false when that can't be told.</summary>
    bool WaitForScreenRefresh();
    /// <summary>The wait was its: it draws at its next turn without waiting again.</summary>
    void VsyncTaken();
    /// <summary>Draws its next frame, if one is due.</summary>
    void Tick();
}

/// <summary>
/// When a window kept to its screen's refresh may draw: once after each refresh, and not in between. Its swap chain's
/// signal says "ready" then too (nobody waits for it), so every wheel message that came by got a frame of its own, and
/// the next one on time had to wait behind it. With no refresh told of lately, that signal is what there is.
/// </summary>
internal sealed class ScreenPace
{
    internal const double Lately = 0.05;
    double told = double.NegativeInfinity; bool now;
    public void Refreshed(double at) { told = at; now = true; }
    public void Ready() => now = true;
    public bool May(double at, Func<bool> ready)
    {
        if (!now && (at - told < Lately || !ready())) return false;
        now = false; return true;
    }
}

/// <summary>How evenly a window's frames came while it moved, for the log.</summary>
internal sealed class FrameLog(string what)
{
    int n, gaps, late, answers; double sum, max, cost, dearest, wait, longest, asked = double.NaN, last = double.NegativeInfinity; bool still = true;
    /// <summary>Something changed (a key, the wheel): how long until it's drawn counts from here.</summary>
    public void Asked(double now) { if (double.IsNaN(asked)) asked = now; }
    /// <summary>A frame was drawn at <paramref name="now"/>, on a screen whose refresh takes <paramref name="period"/> seconds; it took <paramref name="ms"/>.</summary>
    public void Drew(double now, double period, double ms)
    {
        double gap = now - last; last = now;
        n++; cost += ms; dearest = Math.Max(dearest, ms);
        if (!double.IsNaN(asked)) { double w = now - asked + ms / 1000; answers++; wait += w; longest = Math.Max(longest, w); asked = double.NaN; }
        if (!still) { gaps++; sum += gap; max = Math.Max(max, gap); if (period > 0 && gap > 1.5 * period) late++; }   // the pause between two keys isn't a missed refresh
        still = false;
    }
    public void Still(double now) { still = true; if (n > 0 && now - last > 0.3) Say(); }
    internal (int Frames, int Gaps, int Late, double Longest) ForTest => (n, gaps, late, longest);
    public void Say()
    {
        if (n >= 20) Log.D("perf", $"{what} drew {n} frames, each in {cost / n:0.0} ms (longest {dearest:0.0}); moving, {sum / Math.Max(1, gaps) * 1000:0.0} ms apart on average (longest {max * 1000:0.0} ms, {late} of {gaps} missed a refresh); a key or the wheel shown after {wait / Math.Max(1, answers) * 1000:0.0} ms (longest {longest * 1000:0.0})");
        n = gaps = late = answers = 0; sum = max = cost = dearest = wait = longest = 0; still = true; asked = double.NaN;
    }
}
