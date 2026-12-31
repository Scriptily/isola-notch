namespace Isola.Arrange;

/// <summary>When a maximized window is ready to be pulled down by a finger (<see cref="NativeSnap.Finger"/>): there is one, there's a touchscreen, and the mouse has lain still for a moment.</summary>
internal sealed class FingerReady
{
    internal const double Still = 1.2;
    double since; bool ready;
    /// <summary>There's something to be ready for.</summary>
    public bool On { get; private set; }

    public void Begin(double now) { if (!On) { On = true; since = now; } }
    /// <returns>whether it was ready, and has to be undone</returns>
    public bool End() { bool was = ready; On = ready = false; return was; }
    /// <summary>The mouse moved, or a button of it did something.</summary>
    /// <returns>whether it was ready, and has to be undone</returns>
    public bool Mouse(double now) { since = now; bool was = ready; ready = false; return was; }
    /// <summary>Now it's time, once.</summary>
    public bool Due(double now) { if (!On || ready || now - since < Still) return false; return ready = true; }
    /// <summary>Seconds until then.</summary>
    public double Wait(double now) => On && !ready ? Math.Max(0, since + Still - now) : double.PositiveInfinity;
}
