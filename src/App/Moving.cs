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
}

/// <summary>How evenly a window's frames came while it moved, for the log.</summary>
internal sealed class FrameLog(string what)
{
    int n, late; double sum, max, cost, dearest, last = double.NegativeInfinity;
    /// <summary>A frame was drawn at <paramref name="now"/>, on a screen whose refresh takes <paramref name="period"/> seconds; it took <paramref name="ms"/>.</summary>
    public void Drew(double now, double period, double ms)
    {
        double gap = now - last; last = now;
        if (gap > 0.1) { Say(); return; }   // it had been still
        n++; cost += ms; dearest = Math.Max(dearest, ms); sum += gap; max = Math.Max(max, gap);
        if (period > 0 && gap > 1.5 * period) late++;
    }
    public void Still(double now) { if (n > 0 && now - last > 0.3) Say(); }
    void Say()
    {
        if (n >= 20) Log.D("perf", $"{what} drew {n} frames {sum / n * 1000:0.0} ms apart on average (longest {max * 1000:0.0} ms, {late} missed a refresh), each in {cost / n:0.0} ms (longest {dearest:0.0})");
        n = late = 0; sum = max = cost = dearest = 0;
    }
}
