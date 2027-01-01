using Isola.App;
using Isola.Native;

namespace Isola.Arrange;

/// <summary>
/// Room is left beside a window that just got a place: once it has arrived, the other windows are offered for it. An
/// offer is only as good as the place it's beside. With the arrows pressed quickly the window is on its way somewhere
/// else, or has its own size back, before that moment has passed: the offer came up all the same then, for a half beside
/// nothing, and stayed.
/// </summary>
/// <param name="show">offers the windows; told where, and how to find out whether the window still stands there</param>
public sealed class RoomOffer(Arranged places, Action<nint, Screen, Cell, Cell[], Func<bool>> show)
{
    internal const double After = DragRun.Way + 0.04;
    long due;

    /// <param name="wanted">whether windows are to be offered at all; one that's waiting is over either way</param>
    public void Room(nint h, Screen s, List<Cell> free, Cell[] layout, bool wanted)
    {
        Ui.Cancel(ref due);
        if (!wanted || free.Count == 0 || places.PlaceOf(h) is not { } at) return;
        bool Stands() => places.Stands(h, s, at);
        due = Ui.After(After, () => { due = 0; if (Stands()) show(h, s, free[0], layout, Stands); });
    }
}
