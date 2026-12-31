using Isola.Native;

namespace Isola.Arrange;

/// <summary>
/// The button down on a maximized window's title bar, until it's pulled far enough to come out of it.
///
/// With its snapping off Windows doesn't take a maximized window out of that by dragging, and says nothing at all of the
/// press (Windows 10 and 11, 2026-12-31): Isola notices it itself, gives the window its size back under the pointer and
/// goes on as with any other drag.
/// </summary>
public sealed class BigPress
{
    nint window; POINT at; RECT frame; int slop;
    public bool Held => window != 0;

    /// <param name="slop">how far a hand may shake before it's a drag</param>
    public void Down(nint h, POINT p, RECT maximized, int slop) { window = h; at = p; frame = maximized; this.slop = slop; }
    public void Drop() => window = 0;

    /// <summary>What the mouse's report says of the button windows are dragged with: down, up, or nothing.</summary>
    public static bool? Main(ushort buttons, bool swapped) => (swapped ? buttons >> 2 : buttons) switch { var b when (b & 1) != 0 => true, var b when (b & 2) != 0 => false, _ => null };

    /// <summary>The window, where it was held and how it lay, once the pointer has gone far enough with the button down.</summary>
    public (nint h, POINT at, RECT frame)? Moved(POINT p)
    {
        if (window == 0) return null;
        if (Math.Max(Math.Abs(p.X - at.X), Math.Abs(p.Y - at.Y)) < slop) return null;
        var h = window; Drop();
        return (h, at, frame);
    }

    /// <summary>Where on the window it's held: as far along as it was, and as far down.</summary>
    public static (double x, int y) Grab(POINT at, RECT maximized) =>
        (maximized.Width > 0 ? Math.Clamp((double)(at.X - maximized.Left) / maximized.Width, 0, 1) : 0.5, Math.Max(0, at.Y - maximized.Top));

    /// <summary>The window with its own size, held there by the pointer.</summary>
    public static RECT Under(POINT p, (double x, int y) grab, int width, int height)
    {
        int x = p.X - (int)Math.Round(grab.x * width), y = p.Y - grab.y;
        return new RECT(x, y, x + width, y + height);
    }
}
