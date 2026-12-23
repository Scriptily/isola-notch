using Isola.App;
using Isola.Native;

namespace Isola.Shell;

/// <summary>
/// The strip over a fullscreen OpenGL game (Minecraft's F11). A window that matches the screen exactly gets its frames
/// put straight on it by the graphics driver, past Windows' desktop, and nothing any other window draws is there to see,
/// always on top or not. One pixel taller, the last row off the screen's edge, and the driver hands its frames to the
/// desktop as in a window: the same frames a second, with the strip over them. Nothing goes into the game; its window is
/// resized, as dragging its edge would, and stays so until the game leaves fullscreen or the setting is turned off.
///
/// It's done the moment the window takes the screen, before the game's next frame: left until its frames were seen going
/// past the desktop, the screen went black twice, once as the driver took it over and once as it gave it back.
///
/// DirectX games never need it: a borderless one goes through the desktop whenever something shows over it, and over one
/// in exclusive fullscreen nothing can show at all (see <see cref="ExclusiveScreen"/>).
/// </summary>
public sealed class OverFullscreen
{
    /// <summary>Where a window is, and moving it (the tests have their own).</summary>
    internal Func<nint, RECT> Rect = w => Win32.GetWindowRect(w, out var r) ? r : default;
    // asked, not waited for: a game busy loading would hold the island up until it answered
    internal Action<nint, RECT> Place = (w, r) =>
        Win32.SetWindowPos(w, 0, r.Left, r.Top, r.Width, r.Height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER | 0x4000 /*SWP_ASYNCWINDOWPOS*/);

    nint held, useless; RECT screen; double at; int tries; bool away;
    const int Tries = 3;
    const double Settle = 1.5;
    /// <summary>The game's window that's a pixel taller now, for the strip (0: none).</summary>
    public nint Held => held;
    /// <summary>Whether <paramref name="game"/> is that window, still on the same screen.</summary>
    public bool Holds(nint game, RECT on) => held != 0 && held == game && Same(on, screen);

    /// <summary>The windows OpenGL games are made with: GLFW's (Minecraft since 1.13) and LWJGL's own (before it).</summary>
    internal static bool Knows(string cls) => cls is "GLFW30" or "LWJGL";

    static bool Same(RECT a, RECT b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;
    static RECT Taller(RECT r) { r.Bottom++; return r; }

    /// <param name="game">the game's window, fullscreen on <paramref name="on"/> with the strip over it; 0 when there's none</param>
    /// <param name="direct">whether its frames still go straight to the screen, past the desktop</param>
    public void Look(nint game, RECT on, Func<bool> direct, double now)
    {
        if (held != 0 && (game != held || !Same(on, screen))) Release();
        if (game == 0) { tries = 0; return; }
        var r = Rect(game);
        // not fullscreen: the game took its window out itself, and going in again starts over
        if (!Same(r, on) && !Same(r, Taller(on))) { held = 0; tries = 0; return; }
        if (held != 0)
        {
            if (!Same(r, on))
            {
                away = false;
                if (now - at < Settle) return;
                if (direct()) { Release(); useless = game; Log.I("perf", "the game still draws past the desktop; its window is as it was"); }
                return;
            }
            // still as the game had it: just asked, and it hasn't got to it yet. Tabbed away from and back, though, it
            // starts over at once: a quick Alt+Tab there and back fell in this wait, and the screen went black twice
            if (!away && now - at < Settle) return;
            held = 0;   // it put its window back itself: a few goes, then it's left alone
        }
        if (tries >= Tries || game == useless || !Same(r, on)) return;
        tries++; held = game; screen = on; at = now; away = false;
        Place(game, Taller(on));
        Log.I("perf", "a fullscreen game that would cover the strip: its window made a pixel taller");
    }

    /// <summary>Something else is in front: the window stays as it is (put back and made taller again, the screen would go
    /// black each time), and coming back to it counts afresh.</summary>
    public void Away() { tries = 0; away = true; }

    /// <summary>The window as the game had it, unless the game has moved it since (out of fullscreen, minimized).</summary>
    public void Release()
    {
        if (held != 0 && Same(Rect(held), Taller(screen))) Place(held, screen);
        held = 0;
    }
}
