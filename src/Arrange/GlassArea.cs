using Isola.Native;
using Isola.Shell;

namespace Isola.Arrange;

/// <summary>
/// How much of the screens the glass's window takes. Nothing of it is seen but the glass, but it lies there all the
/// same: over a game or a video, Windows has to put the picture together itself instead of handing it straight to the
/// screen, which costs frames. So glass at rest takes no more than it needs, and glass in motion only the screens it's on.
/// </summary>
public static class GlassArea
{
    /// <summary>More than the rim and its shine reach past a window, at any scale there is.</summary>
    const int Spill = 40;
    static bool Inside(RECT a, RECT b) => a.Left >= b.Left && a.Top >= b.Top && a.Right <= b.Right && a.Bottom <= b.Bottom;
    internal static bool Over(RECT a, RECT b) => a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;
    internal static RECT Both(RECT a, RECT b) => new(Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));

    /// <param name="need">where the glass is</param>
    /// <param name="now">what the window has, while it's seen: that's kept as long as it's enough, or the glass would jump for a frame</param>
    public static RECT Of(RECT need, RECT? now, bool still, IReadOnlyList<RECT> screens)
    {
        if (now is { } n && Inside(need, n)) return n;
        // the rim of a window at the edge of its screen isn't shown on the next one
        var on = screens.Where(s => Math.Min(s.Right, need.Right) - Math.Max(s.Left, need.Left) > Spill && Math.Min(s.Bottom, need.Bottom) - Math.Max(s.Top, need.Top) > Spill).ToList();
        if (on.Count == 0) on = screens.Where(s => Over(s, need)).ToList();
        if (on.Count == 0) return need;
        // a line less at the bottom: a window that covers a screen exactly is taken for a fullscreen one
        var all = on.Aggregate(Both); all.Bottom--;
        if (!still || now != null) return now is { } m ? Both(m, all) : all;
        return new RECT(Math.Max(need.Left, all.Left), Math.Max(need.Top, all.Top), Math.Min(need.Right, all.Right), Math.Min(need.Bottom, all.Bottom));
    }

    /// <summary>
    /// Whether a game is in sight there. The window in the hand is the one in front, not the game under it, so it's all
    /// the windows that are asked.
    /// </summary>
    /// <param name="full">it fills its screen, without a frame, and isn't a browser's</param>
    /// <param name="known">whether games are looked for at all (the performance strip is on); without it one that fills its screen is taken for one</param>
    public static bool Game(IEnumerable<(uint pid, RECT at, Func<bool> full)> windows, IReadOnlyCollection<uint> games, bool known, RECT area) =>
        (!known || games.Count > 0) && windows.Any(w => Over(w.at, area) && (games.Contains(w.pid) || !known && w.full()));

    /// <summary>The windows there are now, as <see cref="Game"/> asks for them.</summary>
    public static IEnumerable<(uint pid, RECT at, Func<bool> full)> Windows()
    {
        foreach (var (h, at) in WindowDrag.Others(0))
        {
            Win32.GetWindowThreadProcessId(h, out uint pid);
            if (pid == 0 || pid == Environment.ProcessId) continue;
            yield return (pid, at, () => Win32.MonitorRect(Win32.MonitorFromWindow(h, Win32.MONITOR_DEFAULTTONEAREST)).Equals(at)
                && ((long)Win32.GetWindowLongPtr(h, Win32.GWL_STYLE) & 0xC40000 /*WS_CAPTION, WS_THICKFRAME*/) != 0xC40000 && !ExclusiveScreen.Browser(Win32.ProcessPath(pid)));
        }
    }
}
