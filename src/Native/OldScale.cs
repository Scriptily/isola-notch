using System.Runtime.InteropServices;

namespace Isola.Native;

/// <summary>
/// Windows of programs that know nothing of a screen's scale, or only of the main screen's: Windows draws them bigger or
/// smaller itself, and translates every place they're given. It does so by the screen each corner is on, so one put
/// beside the edge to a screen with another scale (its unseen border is over there already) comes out in another size and
/// place than asked for, a quarter off and more. Told in the window's own measure, there's nothing to translate.
/// </summary>
public static unsafe partial class OldScale
{
    /// <summary>That measure; 0 for a program that minds each screen's scale itself.</summary>
    static nint Of(nint h) => GetWindowDpiAwarenessContext(h) is var c && c != 0 && GetAwarenessFromDpiAwarenessContext(c) is 0 or 1 ? c : 0;

    /// <summary>Puts such a window there, as it's seen; false when it's none.</summary>
    /// <param name="whole">where it is now with its borders, as Windows says</param>
    /// <param name="border">how far those reach past what's seen</param>
    public static bool Put(nint h, RECT to, RECT whole, (int l, int t, int r, int b) border, uint flags)
    {
        nint its = Of(h); if (its == 0) return false;
        nint on = Win32.MonitorFromRect(in to, Win32.MONITOR_DEFAULTTONEAREST); var screen = Win32.MonitorRect(on);
        nint ours = Win32.SetThreadDpiAwarenessContext(its);
        try
        {
            if (!Win32.GetWindowRect(h, out var own) || whole.Width <= 0) return false;
            var r = Told(to, border, (double)own.Width / whole.Width, screen, Win32.MonitorRect(on));
            Win32.SetWindowPos(h, 0, r.Left, r.Top, r.Width, r.Height, flags);
        }
        finally { Win32.SetThreadDpiAwarenessContext(ours); }
        return true;
    }

    /// <summary>A place on a screen in the window's own measure, borders and all.</summary>
    /// <param name="now">what a pixel is worth in that measure where the window is now: its borders were seen there</param>
    /// <param name="its">the same screen in that measure</param>
    internal static RECT Told(RECT to, (int l, int t, int r, int b) border, double now, RECT screen, RECT its)
    {
        double k = (double)its.Width / Math.Max(1, screen.Width);
        int x = (int)Math.Round(its.Left + (to.Left - screen.Left) * k - border.l * now), y = (int)Math.Round(its.Top + (to.Top - screen.Top) * k - border.t * now);
        return new RECT(x, y, x + (int)Math.Round(to.Width * k + (border.l + border.r) * now), y + (int)Math.Round(to.Height * k + (border.t + border.b) * now));
    }

    /// <summary>
    /// The same place in a size that stays the same as it moves: translated corner by corner, a window that's only moved
    /// is a pixel wider here and there, and looks as if it was being sized.
    /// </summary>
    public static RECT Even(nint h, RECT whole)
    {
        nint its = Of(h); if (its == 0) return whole;
        uint dpi = GetDpiFromDpiAwarenessContext(its) is > 0 and var d ? d : 96;
        if (Win32.GetDpiForMonitor(Win32.MonitorFromRect(in whole, Win32.MONITOR_DEFAULTTONEAREST), 0, out uint there, out _) != 0 || there == 0) return whole;
        nint ours = Win32.SetThreadDpiAwarenessContext(its);
        bool ok = Win32.GetWindowRect(h, out var own); Win32.SetThreadDpiAwarenessContext(ours);
        if (!ok) return whole;
        int w = (int)Math.Round((double)own.Width * there / dpi), t = (int)Math.Round((double)own.Height * there / dpi);
        return Math.Abs(w - whole.Width) <= 2 && Math.Abs(t - whole.Height) <= 2 ? new RECT(whole.Left, whole.Top, whole.Left + w, whole.Top + t) : whole;
    }

    [LibraryImport("user32.dll")] private static partial nint GetWindowDpiAwarenessContext(nint h);
    [LibraryImport("user32.dll")] private static partial int GetAwarenessFromDpiAwarenessContext(nint c);
    [LibraryImport("user32.dll")] private static partial uint GetDpiFromDpiAwarenessContext(nint c);
}
