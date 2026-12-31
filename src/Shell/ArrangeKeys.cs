using Isola.Arrange;

namespace Isola.Shell;

/// <summary>
/// The Windows key and the arrows, for arranging windows. Windows keeps them for itself and refuses them to every app, so
/// like Alt+Tab they're picked out of the keyboard's hook (see <see cref="PanelKeys"/>), on that hook's thread.
///
/// Whatever isn't clearly fine is left to Windows, which then arranges the window as it always did: a game in front, or
/// Isola not having answered the last press. With Shift, Ctrl or Alt they're Windows' other shortcuts, and stay so.
/// </summary>
public sealed class ArrangeKeys
{
    volatile bool on, held;
    public bool On { get => on; set { if (on == value) return; on = value; Changed(); } }
    /// <summary>A window is in the hand: Esc puts it back.</summary>
    public bool Held { get => held; set { if (held == value) return; held = value; Changed(); } }
    internal Action Changed = () => { };
    /// <summary>Whether this press is Windows'. Asked on the hook's thread, so it has to be quick.</summary>
    public Func<bool> Theirs = () => false;
    /// <summary>On the UI thread.</summary>
    public Action<ArrangeKey> Pressed = _ => { };
    public Action GivenUp = () => { };

    internal const long Answers = 400;
    const int Esc = 0x1B;
    int left;   // a press left to Windows, still down: so are its repeats

    /// <summary>A key as the hook sees it; true keeps it from everyone else.</summary>
    internal bool OnKey(int vk, bool down, bool ctrl, bool shift, bool alt, bool win, HashSet<int> taken, long unanswered, Action<Action> tell, Action mask)
    {
        if (!down)
        {
            if (vk == left) left = 0;
            return vk is Esc or >= 0x25 and <= 0x28 && taken.Remove(vk);
        }
        if (vk == Esc && held && !win && !alt && !ctrl) { if (taken.Add(vk)) tell(() => GivenUp()); return true; }
        if (vk is < 0x25 or > 0x28 || !on || !win || ctrl || shift || alt) return false;
        if (taken.Contains(vk)) return true;   // held down it's one step: a window running through all its places is in nobody's interest
        if (vk == left) return false;
        if (unanswered > Answers || Theirs()) { left = vk; return false; }
        taken.Add(vk); mask();   // or Start opens as the Windows key is let go
        var k = (ArrangeKey)(vk - 0x25); tell(() => Pressed(k));
        return true;
    }
}
