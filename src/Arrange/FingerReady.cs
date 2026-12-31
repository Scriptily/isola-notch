namespace Isola.Arrange;

/// <summary>When a maximized window is ready to be pulled down by a finger (<see cref="NativeSnap.Finger"/>): there is one, there's a touchscreen, and the mouse has lain still for a moment.</summary>
internal sealed class FingerReady
{
    internal const double Still = 1.2;
    double since; bool ready, none;
    /// <summary>There's something to be ready for.</summary>
    public bool On { get; private set; }

    public void Begin(double now) { if (!On) { On = true; since = now; none = false; } }
    /// <returns>whether it was ready, and has to be undone</returns>
    public bool End() { bool was = ready; On = ready = false; return was; }
    /// <summary>The mouse moved, or a button of it did something.</summary>
    /// <returns>whether it was ready, and has to be undone</returns>
    public bool Mouse(double now) { since = now; none = false; bool was = ready; ready = false; return was; }
    /// <summary>Now it's time, once. Without a touchscreen it's asked for again after the mouse's next rest: one may be plugged in.</summary>
    public bool Due(double now, Func<bool> touch) { if (!On || ready || none || now - since < Still) return false; none = !touch(); return ready = !none; }
    /// <summary>Seconds until then.</summary>
    public double Wait(double now) => On && !ready && !none ? Math.Max(0, since + Still - now) : double.PositiveInfinity;
}
