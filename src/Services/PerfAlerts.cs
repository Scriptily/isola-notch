namespace Isola.Services;

/// <summary>
/// When to tell the user the computer is struggling (Settings, off by default): something the System tab would point
/// out (the processor maxed, memory or the Windows drive nearly full, a card running hot) that has lasted a minute, so a
/// moment's spike says nothing. Each kind is told once while it lasts; it has to clear and come back, at least half an
/// hour later, to be told again, so a drive that stays nearly full isn't repeated all day.
/// </summary>
public sealed class PerfAlerts
{
    public const double Sustain = 60, Quiet = 30 * 60;
    readonly Dictionary<string, double> since = new(), toldAt = new();
    readonly HashSet<string> toldNow = new();

    /// <summary>The latest reading's insights (most pressing first) at time t: the one to tell now, or null.</summary>
    public (string text, string kind)? Feed(IReadOnlyList<(string text, string kind)> insights, double t)
    {
        var kinds = insights.Select(x => x.kind).ToHashSet();
        foreach (var k in since.Keys.Where(k => !kinds.Contains(k)).ToList()) { since.Remove(k); toldNow.Remove(k); }
        (string, string)? tell = null;
        foreach (var x in insights)
        {
            if (!since.ContainsKey(x.kind)) { since[x.kind] = t; continue; }
            if (tell != null || toldNow.Contains(x.kind) || t - since[x.kind] < Sustain) continue;
            if (toldAt.TryGetValue(x.kind, out var at) && t - at < Quiet) continue;
            toldAt[x.kind] = t; toldNow.Add(x.kind);
            tell = x;
        }
        return tell;
    }
}
