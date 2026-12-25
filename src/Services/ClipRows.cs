using Isola.Render;
using Vortice.Mathematics;

namespace Isola.Services;

/// <summary>One line of the clipboard list: a heading, or something copied (with its pin, when it's shown for that).</summary>
public sealed record ClipRow(string Label, ClipItem Item, PinnedClip Pin);

/// <summary>What the Clipboard tab and the clipboard panel both list, and how a thing copied is told apart.</summary>
public static class ClipRows
{
    public const string All = "all", Pinned = "pinned", Text = "text", Link = "link", Image = "image", Files = "files";

    /// <summary>What it is, for the panel's filters: a link is text too, but it's looked for as a link.</summary>
    public static string KindOf(ClipItem i) => i.Kind switch { "image" => Image, "files" => Files, "text" => IsLink(i.Text) ? Link : Text, _ => Files };

    /// <summary>One web address and nothing else.</summary>
    internal static bool IsLink(string s)
    {
        if (s == null || s.Length > 4000) return false;
        s = s.Trim();
        if (s.Any(char.IsWhiteSpace)) return false;
        return (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && s.Length > 8 || s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && s.Length > 7
            || s.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && s.Length > 6);
    }

    /// <summary>
    /// A color, written as code writes one. The bare "139 92 246" or "facade" that <see cref="ColorText"/> also reads in
    /// a color field would be a stretch here: a phone number or a word.
    /// </summary>
    internal static bool IsColor(ClipItem i, out Color4 c)
    {
        c = default;
        string s = i.Kind == "text" && i.Text.Length <= 40 ? i.Text.Trim() : "";
        return (s.StartsWith('#') || s.StartsWith("rgb", StringComparison.OrdinalIgnoreCase)) && ColorText.TryParse(s, out c);
    }

    /// <summary>
    /// The first two lines worth showing, without the indentation they share: what was copied out of the middle of some
    /// code started with a blank line and twelve spaces, and its row looked empty.
    /// </summary>
    internal static (string a, string b) Lines(string text)
    {
        var l = (text.Length > 2000 ? text[..2000] : text).Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "  ").Split('\n')
            .Select(x => x.TrimEnd()).Where(x => x.Length > 0).ToList();
        if (l.Count == 0) return ("", null);
        // a second line that's only a brace or a rule says nothing
        l = l.Take(1).Concat(l.Skip(1).Where(x => x.Any(char.IsLetterOrDigit)).Take(1)).ToList();
        int lead = l.Min(x => x.Length - x.TrimStart().Length);
        string Cut(string x) { x = x[lead..]; return x.Length > 300 ? x[..300] : x; }
        return (Cut(l[0]), l.Count > 1 ? Cut(l[1]) : null);
    }

    /// <summary>
    /// The pins and the history that match <paramref name="query"/>, each clip once: a pin is shown among the pins and
    /// not in the history as well. Headings only when both are there.
    /// </summary>
    /// <param name="recentFirst">the history above the pins (the panel, where the last thing copied is what's wanted most)</param>
    /// <param name="kind">only these (<see cref="All"/>, <see cref="Pinned"/>, ...)</param>
    public static List<ClipRow> Of(ClipboardHistory cb, ClipPins pins, string query, Dictionary<string, ClipItem> views, bool recentFirst = false, string kind = All, Func<ClipItem, bool> hidden = null)
    {
        string q = (query ?? "").Trim();
        q = q.Length == 0 ? "" : Isola.Island.DashboardPage.Fold(q);
        bool Has(ClipItem i) => (q.Length == 0 || i.Folded.Contains(q, StringComparison.Ordinal)) && (kind is All or Pinned || KindOf(i) == kind) && hidden?.Invoke(i) != true;
        ClipItem View(PinnedClip p) => views.TryGetValue(p.Id, out var v) ? v : views[p.Id] = ClipPins.AsItem(p);
        var pinned = (pins?.Items ?? new()).Where(p => Has(View(p))).ToList();
        var history = kind == Pinned ? new() : (cb?.Items ?? new()).Where(i => Has(i) && pins?.IsPinned(i) != true).ToList();
        var rows = new List<ClipRow>();
        bool both = pinned.Count > 0 && history.Count > 0;
        void Pins() { if (both) rows.Add(new("Pinned", null, null)); foreach (var p in pinned) rows.Add(new(null, View(p), p)); }
        void Recent(string label) { if (both && label != null) rows.Add(new(label, null, null)); foreach (var i in history) rows.Add(new(null, i, null)); }
        if (recentFirst) { Recent(null); Pins(); } else { Pins(); Recent("History"); }
        return rows;
    }
}
