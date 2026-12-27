using Isola.Native;

namespace Isola.Shell;

/// <summary>
/// Mouse buttons pressed since something opened, for what closes at a click beside it but has no focus to lose. One that
/// was already down when it opened isn't a click: something is being dragged, and Alt+Tab or Win+V in the middle of that
/// is how it gets to a window that isn't in sight.
/// </summary>
public sealed class ButtonWatch
{
    /// <summary>GetAsyncKeyState: negative while it's down, 1 for a press already over (tests replace it).</summary>
    internal Func<int, short> Read = Win32.GetAsyncKeyState;
    int held;

    /// <summary>Presses from before now don't count, nor does one still down.</summary>
    public void Start()
    {
        held = 0;
        for (int b = 1; b <= 6; b++) if (b != 3 && Read(b) < 0) held |= 1 << b;
    }

    /// <summary>Whether a button went down since the last look.</summary>
    public bool Pressed()
    {
        bool any = false;
        for (int b = 1; b <= 6; b++)
        {
            if (b == 3) continue;
            short s = Read(b);
            if (s < 0 && (held & 1 << b) != 0) continue;
            held &= ~(1 << b);
            any |= s != 0;
        }
        return any;
    }
}
