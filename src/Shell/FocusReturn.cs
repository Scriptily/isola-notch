using Isola.App;

namespace Isola.Shell;

/// <summary>
/// Gives the keyboard back to the window that had it, once the keys that closed the island are let go. Escape
/// closes search while the key is still down; handing the foreground back at once let the window behind get the
/// rest of that press, and YouTube, fullscreen on another screen, left fullscreen as if Escape had been meant for
/// it. Enter, which runs a result, could do the same to a chat. Waits at most a second (a key stuck down never
/// keeps the focus from going back).
/// </summary>
public sealed class FocusReturn
{
    /// <summary>The longest it waits for the keys to be let go.</summary>
    public const double MaxWait = 1.0;
    /// <summary>How often it looks.</summary>
    public const double Every = 0.016;

    readonly Func<bool> keysHeld;
    long timer;
    double since;

    /// <param name="keysHeld">whether Escape or Enter is down right now</param>
    public FocusReturn(Func<bool> keysHeld) { this.keysHeld = keysHeld; }

    /// <summary>Gives focus back (<paramref name="giveBack"/>) as soon as the keys are up, or after <see cref="MaxWait"/>.</summary>
    public void When(Action giveBack)
    {
        Cancel();
        since = Ui.Clock.Now;
        Check(giveBack);
    }

    void Check(Action giveBack)
    {
        if (keysHeld() && Ui.Clock.Now - since < MaxWait) { timer = Ui.After(Every, () => Check(giveBack)); return; }
        timer = 0;
        giveBack();
    }

    /// <summary>The island took the keyboard again before the keys were let go: nothing is given back.</summary>
    public void Cancel() => Ui.Cancel(ref timer);
}
