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

/// <summary>
/// How evenly the island moved, from the first frame of a movement to its last, and what the main thread was doing in the
/// frames that came late: a line for the log, so a stutter somewhere else can be told from a report.
/// </summary>
internal sealed class MotionLog(string[] parts)
{
    readonly double[] late = new double[parts.Length], worstOf = new double[parts.Length];
    int n, missed, paused; double sum, worst;

    /// <param name="gap">seconds since the frame before</param>
    /// <param name="spent">what of it went where, in ms</param>
    public void Frame(double gap, double[] spent)
    {
        // a stop in the middle with nothing to draw (a movement that waits a moment) isn't a frame that came late: the thread
        // slept, and none of the parts took that time
        if (gap > 0.025 && spent.Sum() < gap * 500) { paused++; return; }
        n++; sum += gap;
        if (gap > worst) { worst = gap; Array.Copy(spent, worstOf, spent.Length); }
        if (gap <= 1.5 / 120) return;
        missed++; for (int i = 0; i < spent.Length; i++) late[i] += spent[i];
    }

    /// <summary>The movement is over: its line, or null for one too short to tell.</summary>
    public string Line(string to)
    {
        string s = n < 8 ? null : FormattableString.Invariant($"moved to {to}: {n} frames {sum / n * 1000:0.0} ms apart, {missed} late{(missed > 0 ? $" ({Told(late, 1.0 / missed)} ms each)" : "")}, the longest {worst * 1000:0.0} ms ({Told(worstOf, 1)})");
        if (s != null && paused > 0) s += $", stopped {paused} time{(paused > 1 ? "s" : "")} in between";
        n = missed = paused = 0; sum = worst = 0; Array.Clear(late);
        return s;
    }
    string Told(double[] ms, double by) => string.Join(", ", parts.Select((p, i) => (p, v: ms[i] * by)).Where(x => x.v >= 0.3).Select(x => FormattableString.Invariant($"{x.p.ToLowerInvariant()} {x.v:0.0}")));
}

/// <summary>
/// The refresh the island's next frame is for. Input is handled before the frame is drawn, and a frame Windows hasn't taken
/// yet is waited for: with both, the wait for a refresh began anew each time the pointer moved, and the one just waited for
/// went by without a frame. With a second screen at another rate that was as many as one in three, just as the pointer
/// came to the island. One that was waited for is kept until it's drawn, for as long as it's still that refresh.
/// </summary>
internal sealed class RefreshTurn
{
    /// <summary>About a refresh of a 60 Hz screen: after that, the next one is waited for.</summary>
    internal const double Lasts = 0.016;
    double at = double.NegativeInfinity;

    /// <summary>Waits for the refresh, unless input came between it and its frame.</summary>
    public bool Wait(Func<bool> refresh, Func<double> now)
    {
        if (now() - at < Lasts) return true;
        at = double.NegativeInfinity;
        if (!refresh()) return false;
        at = now();
        return true;
    }
    public void Drawn() => at = double.NegativeInfinity;
}
