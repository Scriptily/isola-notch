using Isola.App;
using Isola.Native;

namespace Isola.Shell;

/// <summary>
/// The strip over a fullscreen OpenGL game (Minecraft's F11). A window that matches the screen exactly gets its frames
/// put straight on it by the graphics driver, past Windows' desktop, and nothing any other window draws is there to see,
/// always on top or not. One pixel taller, the last row off the screen's edge, and the driver hands its frames to the
/// desktop as in a window: the same frames a second, with the strip over them. Nothing goes into the game; its window is
/// resized, as dragging its edge would, and put back when the strip goes.
///
/// DirectX games never need it: Windows itself brings them back to the desktop when something shows over them.
/// </summary>
public sealed class OverFullscreen
{
    /// <summary>Where a window is, and moving it (the tests have their own).</summary>
    internal Func<nint, RECT> Rect = w => Win32.GetWindowRect(w, out var r) ? r : default;
    // asked, not waited for: a game busy loading would hold the island up until it answered
    internal Action<nint, RECT> Place = (w, r) =>
        Win32.SetWindowPos(w, 0, r.Left, r.Top, r.Width, r.Height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER | 0x4000 /*SWP_ASYNCWINDOWPOS*/);

    nint held; RECT screen; double at; int tries;
    const int Tries = 3;
    const double Settle = 1.5;
    /// <summary>A game's window is a pixel taller now, for the strip.</summary>
    public bool Holding => held != 0;

    /// <summary>The windows OpenGL games are made with: GLFW's (Minecraft since 1.13) and LWJGL's own (before it).</summary>
    internal static bool Knows(string cls) => cls is "GLFW30" or "LWJGL";

    static bool Same(RECT a, RECT b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;
    static RECT Taller(RECT r) { r.Bottom++; return r; }

    /// <param name="game">the game's window, fullscreen on <paramref name="on"/> with the strip over it; 0 when there's none</param>
    /// <param name="direct">whether its frames go straight to the screen now</param>
    public void Look(nint game, RECT on, Func<bool> direct, double now)
    {
        if (held != 0 && (game != held || !Same(on, screen))) Release();
        if (game == 0) { tries = 0; return; }
        if (held != 0)
        {
            if (now - at < Settle) return;
            // the game put its window back itself, or it made no difference: left alone after a few goes
            if (Same(Rect(held), screen)) held = 0;
            else if (direct()) { Release(); tries = Tries; Log.I("perf", "the game still draws past the desktop; its window is as it was"); }
            return;
        }
        if (tries >= Tries || !Same(Rect(game), on) || !direct()) return;
        tries++; held = game; screen = on; at = now;
        Place(game, Taller(on));
        Log.I("perf", "the game draws past the desktop: its window made a pixel taller, so the strip shows");
    }

    /// <summary>The window as the game had it, unless the game has moved it since (out of fullscreen, minimized).</summary>
    public void Release()
    {
        if (held != 0 && Same(Rect(held), Taller(screen))) Place(held, screen);
        held = 0;
    }
}
