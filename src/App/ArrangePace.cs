using Isola.Arrange;
using Isola.Render;

namespace Isola.App;

/// <summary>Keeps the glass between windows to the refresh of the screen the held one is on. It has no swap chain of its own to wait for: Windows' composition draws it.</summary>
internal sealed class ArrangePace(Arranger arranger) : IMoving
{
    Surface on;   // only asked for its window's screen, never drawn on
    public nint Hwnd => arranger.Subject;
    public nint FrameWait => arranger.Moving ? 1 : 0;
    public bool PresentWaits => true;
    public bool WaitForScreenRefresh()
    {
        nint h = arranger.Subject;
        if (h != 0 && on?.Hwnd != h) { on?.Dispose(); on = new Surface(h, 1, 1); }
        if (on == null || !on.WaitForScreenRefresh()) Thread.Sleep(7);
        return true;
    }
    public void VsyncTaken() { }
    public void Tick()
    {
        try { arranger.Tick(); }
        catch (Exception ex) { Log.E("arrange", "drawing the glass failed", ex); arranger.Clear(); }
    }
}
