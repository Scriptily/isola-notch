using Isola.Native;

namespace Isola.Shell;

/// <summary>
/// Whether the game in front has its screen to itself (Direct3D's exclusive fullscreen; Rainbow Six Siege's
/// "Fullscreen"). Nothing else can show there, and a window that goes above the game makes it freeze and drop to the
/// desktop: the strip put itself back over Siege each time Siege took the top, and threw the player out again and again.
/// So over such a game Isola's windows are gone altogether.
///
/// Windows only says so once the game has the screen, a moment after it comes to the front. A game seen that way is
/// remembered, to be out of its way from the start when it's tabbed back into, and one not seen before is given a few
/// seconds before the strip shows over it.
/// </summary>
public sealed class ExclusiveScreen
{
    public enum Answer { No, Unsure, Yes }

    /// <summary>What Windows says is on (the tests have their own); 3 is a Direct3D game with the screen to itself.</summary>
    internal Func<int> State = () => Win32.SHQueryUserNotificationState(out int s) >= 0 ? s : 0;
    const int Direct3D = 3;

    /// <summary>
    /// The game had the screen and another window comes forward: its last picture stays up until it's out of the way (it
    /// minimizes a moment later), so it isn't time to come back yet. The island showed for a split second over it, left
    /// for the game still covering the screen, and came again. One that never goes away is given a second.
    /// </summary>
    internal static bool Leaving(bool had, nint front, nint game, bool showing, double since) =>
        had && front != game && (front == 0 || showing && since < 1);

    readonly HashSet<string> known = new(StringComparer.OrdinalIgnoreCase), shares = new(StringComparer.OrdinalIgnoreCase);
    string front; double since, seen, fullSince = double.NaN;
    /// <summary>How long a new fullscreen game is watched before it's taken to share its screen; and how long one known to
    /// keep it may take to get it back, or go without it before it's believed to have changed.</summary>
    internal const double Sure = 3, Settle = 2;

    /// <param name="who">the program in front (null when it's none that could: Isola itself, an OpenGL game)</param>
    /// <param name="full">its window covers its screen</param>
    public Answer Look(string who, bool full, double now)
    {
        if (who != front) { front = who; since = now; seen = double.NegativeInfinity; fullSince = double.NaN; }
        if (who == null) return Answer.No;
        if (full && State() == Direct3D) { known.Add(who); shares.Remove(who); seen = fullSince = now; return Answer.Yes; }
        if (known.Contains(who))
        {
            if (now - Math.Max(since, seen) < Settle) return Answer.Yes;
            known.Remove(who);   // set to a window, or to borderless, in its own settings
        }
        if (!full) { fullSince = double.NaN; return Answer.No; }
        if (shares.Contains(who)) return Answer.No;
        if (double.IsNaN(fullSince)) fullSince = now;
        if (now - fullSince < Sure) return Answer.Unsure;
        shares.Add(who);
        return Answer.No;
    }
}
