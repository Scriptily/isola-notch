namespace Isola.Arrange;

/// <summary>
/// What the button was pressed on, asked at the press itself. A browser says "a tab" then, but once its tab is dragged it
/// says "title bar" for all of the strip, and a tab pulled out is in a window that wasn't there yet. Taken for a title
/// bar's drag, the tab couldn't be put into another window: only the browser itself can do that.
/// </summary>
public sealed class Grip
{
    int hit;

    /// <summary>A window has taken the mouse. A browser lets go and takes it again as its window starts moving: the first time in a press counts.</summary>
    public void Taken(int on) { if (hit == 0) hit = on; }
    /// <summary>It's been let go of. With the button still down it's the same press.</summary>
    public void Let(bool down) { if (!down) hit = 0; }
    public bool Tab => hit == 1 /*HTCLIENT*/;
}
