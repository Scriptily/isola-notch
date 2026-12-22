using Isola.Native;

namespace Isola.App;

/// <summary>
/// The capture overlay's region, worked the way ShareX's region capture works, kept apart from any window so every
/// case can be tested. All coordinates are desktop pixels.
/// <list type="bullet">
/// <item>Drag to draw a region (Shift keeps it square). A click takes the window under the pointer as the region.</item>
/// <item>Drag inside it to move it, drag an edge or a corner to resize it. Dragging outside it draws a new one.</item>
/// <item>Double-click inside it, or Enter, captures it.</item>
/// <item>Right-click it (or Delete) to remove it; right-click outside it, or Esc, closes the overlay.</item>
/// <item>Arrow keys move the region (the pointer when there's none), Ctrl+arrows resize it from its bottom-right
/// corner, Alt+arrows from its top-left; Shift makes any of them ten pixels.</item>
/// <item>Space captures every screen, 1 to 9 one screen, ~ the screen under the pointer.</item>
/// </list>
/// </summary>
public sealed class RegionEditor
{
    public enum Outcome { None, Capture, Cancel }

    /// <summary>Edges a pointer is on: left, top, right, bottom (0 = inside, -1 = outside).</summary>
    public const int L = 1, T = 2, R = 4, B = 8;

    readonly RECT desk;
    readonly IReadOnlyList<RECT> screens;
    readonly Func<POINT, RECT> target;

    public RegionEditor(RECT desktop, IReadOnlyList<RECT> screens, Func<POINT, RECT> target)
    {
        desk = desktop; this.screens = screens; this.target = target;
    }

    public RECT? Region { get; private set; }
    public POINT Cursor { get; private set; }
    public Outcome Result { get; private set; }
    /// <summary>What's captured, once <see cref="Result"/> is Capture.</summary>
    public RECT Captured { get; private set; }
    /// <summary>Set when a key moved the pointer: where the overlay should put it.</summary>
    public POINT? WarpTo { get; private set; }

    enum Drag { None, Pending, Create, Move, Resize }
    Drag drag;
    POINT anchor, grab;
    RECT start;
    int edges;
    bool square;
    /// <summary>How far the pointer moves before a press counts as a drag.</summary>
    public int Slop = 4;
    /// <summary>How near an edge (pixels) counts as on it, for resizing.</summary>
    public int Grip = 6;

    public bool Creating => drag == Drag.Create;
    public bool Dragging => drag is Drag.Create or Drag.Move or Drag.Resize;

    /// <summary>What's outlined: the region, the one being drawn, or (with neither) what a click would take.</summary>
    public RECT Highlight => drag == Drag.Create ? Drawn() : Region ?? target(Cursor);
    /// <summary>The outline is a region being worked on, not just a window under the pointer.</summary>
    public bool HighlightIsRegion => drag == Drag.Create || Region != null;

    /// <summary>The edges of the region under a point: a mix of L, T, R, B on an edge or corner, 0 inside, -1 outside.</summary>
    public int EdgesAt(POINT p)
    {
        if (Region is not RECT r) return -1;
        int g = Grip;
        if (p.X < r.Left - g || p.X >= r.Right + g || p.Y < r.Top - g || p.Y >= r.Bottom + g) return -1;
        int e = 0;
        // a small region keeps a middle to grab: its edges don't swallow it whole
        int gx = Math.Min(g, Math.Max(1, r.Width / 3)), gy = Math.Min(g, Math.Max(1, r.Height / 3));
        if (Math.Abs(p.X - r.Left) <= gx) e |= L; else if (Math.Abs(p.X - (r.Right - 1)) <= gx) e |= R;
        if (Math.Abs(p.Y - r.Top) <= gy) e |= T; else if (Math.Abs(p.Y - (r.Bottom - 1)) <= gy) e |= B;
        if (e == 0 && !In(r, p)) return -1;
        return e;
    }

    static bool In(RECT r, POINT p) => p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;

    POINT Clamp(POINT p) => new(Math.Clamp(p.X, desk.Left, desk.Right - 1), Math.Clamp(p.Y, desk.Top, desk.Bottom - 1));

    RECT Drawn()
    {
        int x0 = anchor.X, y0 = anchor.Y, x1 = Cursor.X, y1 = Cursor.Y;
        if (square)
        {
            int s = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
            x1 = x0 + (x1 >= x0 ? s : -s); y1 = y0 + (y1 >= y0 ? s : -s);
        }
        return Fit(new RECT(Math.Min(x0, x1), Math.Min(y0, y1), Math.Max(x0, x1) + 1, Math.Max(y0, y1) + 1));
    }

    /// <summary>A rectangle cut to the desktop, never less than a pixel.</summary>
    RECT Fit(RECT r)
    {
        int l = Math.Clamp(r.Left, desk.Left, desk.Right - 1), t = Math.Clamp(r.Top, desk.Top, desk.Bottom - 1);
        int rr = Math.Clamp(r.Right, l + 1, desk.Right), b = Math.Clamp(r.Bottom, t + 1, desk.Bottom);
        return new RECT(l, t, rr, b);
    }

    // ---- the mouse -------------------------------------------------------------------------------------------

    public void MoveTo(POINT p, bool shift = false)
    {
        Cursor = Clamp(p);
        square = shift;
        int dx = Cursor.X - anchor.X, dy = Cursor.Y - anchor.Y;
        if (drag == Drag.Pending && (Math.Abs(dx) >= Slop || Math.Abs(dy) >= Slop))
        {
            // pressed outside the region (or with none): draw one; inside it: move it; on its edge: resize it
            if (edges < 0) { drag = Drag.Create; Region = null; }
            else drag = edges == 0 ? Drag.Move : Drag.Resize;
        }
        if (drag == Drag.Move)
        {
            int w = start.Width, h = start.Height;
            int x = Math.Clamp(start.Left + dx, desk.Left, desk.Right - w), y = Math.Clamp(start.Top + dy, desk.Top, desk.Bottom - h);
            Region = new RECT(x, y, x + w, y + h);
        }
        else if (drag == Drag.Resize) Region = Resized(start, edges, dx, dy);
    }

    /// <summary>A region with the given edges moved; dragged past the opposite edge it turns over, like ShareX's.</summary>
    RECT Resized(RECT r, int e, int dx, int dy)
    {
        int l = r.Left, t = r.Top, rt = r.Right - 1, b = r.Bottom - 1;   // inclusive, so turning over is symmetric
        if ((e & L) != 0) l += dx; if ((e & R) != 0) rt += dx;
        if ((e & T) != 0) t += dy; if ((e & B) != 0) b += dy;
        return Fit(new RECT(Math.Min(l, rt), Math.Min(t, b), Math.Max(l, rt) + 1, Math.Max(t, b) + 1));
    }

    public void Down(POINT p)
    {
        if (Result != Outcome.None) return;
        MoveTo(p);
        anchor = grab = Cursor;
        edges = EdgesAt(Cursor);
        start = Region ?? default;
        drag = Drag.Pending;
    }

    public void Up(POINT p)
    {
        if (Result != Outcome.None) return;
        MoveTo(p, square);
        var was = drag;
        drag = Drag.None;
        switch (was)
        {
            case Drag.Create: Region = Drawn(); break;
            // a click outside the region (or with none) takes what's under the pointer, ready to adjust
            case Drag.Pending when edges < 0: Region = Fit(target(Cursor)); break;
        }
    }

    public void DoubleClick(POINT p)
    {
        if (Result != Outcome.None) return;
        MoveTo(p);
        drag = Drag.None;
        if (Region is RECT r && EdgesAt(Cursor) >= 0) Capture(r);
        // a double-click on a window with no region yet: the first click made it the region, this takes it
    }

    /// <summary>Whatever is being dragged ends where it is, as if the button had been let go there (a key took over).</summary>
    public void LetGo()
    {
        if (drag == Drag.Create) Region = Drawn();
        drag = Drag.None;
    }

    public void RightDown(POINT p)
    {
        if (Result != Outcome.None) return;
        MoveTo(p);
        if (drag == Drag.Create) { drag = Drag.None; Region = null; return; }   // stops the one being drawn
        drag = Drag.None;
        if (Region != null && EdgesAt(Cursor) >= 0) { Region = null; return; }
        Result = Outcome.Cancel;
    }

    void Capture(RECT r) { Captured = r; Result = Outcome.Capture; }

    // ---- the keyboard ----------------------------------------------------------------------------------------

    /// <summary>A key pressed. Virtual-key codes; <paramref name="alt"/> for Alt held (the overlay gets those as system keys).</summary>
    public void Key(int vk, bool shift, bool ctrl, bool alt)
    {
        if (Result != Outcome.None) return;
        WarpTo = null;
        int step = shift ? 10 : 1;
        switch (vk)
        {
            case 0x1B: Result = Outcome.Cancel; return;
            // with an area still being drawn, that's the one meant, not the window under the pointer
            case 0x0D: LetGo(); if (Region is RECT r) Capture(r); else Capture(Fit(target(Cursor))); return;
            case 0x2E: Region = null; drag = Drag.None; return;   // Delete
            case 0x20: Capture(desk); return;                     // Space: every screen
            case 0xC0:                                            // ~: the screen under the pointer
                foreach (var s in screens) if (In(s, Cursor)) { Capture(s); return; }
                return;
            case >= 0x31 and <= 0x39:                             // 1-9: that screen
                if (vk - 0x31 < screens.Count) Capture(screens[vk - 0x31]);
                return;
            case 0x25 or 0x26 or 0x27 or 0x28:
            {
                int dx = vk == 0x25 ? -step : vk == 0x27 ? step : 0, dy = vk == 0x26 ? -step : vk == 0x28 ? step : 0;
                if (Region is RECT g && !Dragging)
                {
                    if (ctrl) Region = Resized(g, R | B, dx, dy);
                    else if (alt) Region = Resized(g, L | T, dx, dy);
                    else
                    {
                        int x = Math.Clamp(g.Left + dx, desk.Left, desk.Right - g.Width), y = Math.Clamp(g.Top + dy, desk.Top, desk.Bottom - g.Height);
                        Region = new RECT(x, y, x + g.Width, y + g.Height);
                    }
                }
                else WarpTo = Clamp(new POINT(Cursor.X + dx, Cursor.Y + dy));
                return;
            }
        }
    }
}
