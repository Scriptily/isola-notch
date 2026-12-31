using Isola.Native;

namespace Isola.Arrange;

/// <summary>
/// Windows on their way to where they were sent. A program takes its new size when it gets round to it: a browser with a
/// 4K film in it needed a third of a second. Taken for there after a fixed moment, what was written down was a place it
/// was only passing through; it lay elsewhere the next time anyone looked, so the pair came apart and its glass went out.
/// They're there once none has moved for a moment, and after a while in any case.
/// </summary>
internal sealed class Coming(IReadOnlyList<nint> who, double since)
{
    internal const double Moment = 0.15, Longest = 2;
    public readonly IReadOnlyList<nint> Who = who;
    Dictionary<nint, RECT> last; double moved = since;

    public bool Still(Dictionary<nint, RECT> now, double t)
    {
        if (last == null || last.Count != now.Count || now.Any(n => !last.TryGetValue(n.Key, out var r) || !r.Equals(n.Value))) { last = now; moved = t; }
        return t - moved >= Moment || t - since >= Longest;
    }
}
