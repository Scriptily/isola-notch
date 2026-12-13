using Isola.App;

namespace Isola.Island;

/// <summary>
/// Apps pinned to the launcher: up to six, shown under its search bar before anything is typed and opened with
/// Ctrl+1 to Ctrl+6. Kept in the settings as "name|path" ('|' can't be in a path, so the last one splits them); a
/// Store app's path is its shell:AppsFolder id.
/// </summary>
public static class PinnedApps
{
    public const int Max = 6;

    public static (string Title, string Path) Parse(string entry)
    {
        int i = entry?.LastIndexOf('|') ?? -1;
        return i <= 0 || i == entry.Length - 1 ? (null, null) : (entry[..i], entry[(i + 1)..]);
    }

    public static string Entry(string title, string path) => (title ?? "").Replace('|', ' ').Trim() + "|" + path;

    public static List<string> Normalize(List<string> list) =>
        (list ?? new()).Where(e => Parse(e).Path != null).DistinctBy(e => Parse(e).Path, StringComparer.OrdinalIgnoreCase).Take(Max).ToList();

    public static bool Has(Config c, string path) => c.PinnedApps.Any(e => string.Equals(Parse(e).Path, path, StringComparison.OrdinalIgnoreCase));

    public static bool Full(Config c) => c.PinnedApps.Count >= Max;

    /// <summary>Pins it at the end, or unpins it. False when it can't be pinned (six already).</summary>
    public static bool Toggle(Config c, string title, string path)
    {
        if (Has(c, path)) { c.PinnedApps.RemoveAll(e => string.Equals(Parse(e).Path, path, StringComparison.OrdinalIgnoreCase)); return true; }
        if (Full(c)) return false;
        c.PinnedApps.Add(Entry(title, path));
        return true;
    }
}
