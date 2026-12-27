namespace Isola.Shell;

/// <summary>
/// The window switcher, the clipboard panel and the open island can have the keyboard, and are gone a moment later. Whoever
/// opens over them and means to give the keyboard back (the launcher, a capture, the switcher over the panel) has to give it
/// to the window they were opened from: given back to one of them, it was with a window nobody can see.
/// </summary>
public static class Overlays
{
    /// <summary>The window behind one of those; any other window is itself.</summary>
    public static Func<nint, nint> Behind = h => h;

    /// <param name="over">each of them, and the window it was opened from (the panel may be open over the switcher)</param>
    internal static nint Through(nint h, params ReadOnlySpan<(nint window, nint from)> over)
    {
        for (int turn = 0; turn < over.Length; turn++)
            foreach (var (window, from) in over)
                if (window != 0 && h == window) { h = from; break; }
        return h;
    }
}
