using System.Reflection;
using System.Text;
using System.Text.Json;
using Isola.App;
using Isola.Render;
using Isola.Shell;

namespace Isola.Services;

/// <summary>An emoji, kaomoji or symbol: what it types, where its skin tone goes (*), its name and its other words.</summary>
public sealed record GlyphItem(string Text, string Toned, string Name, string Words)
{
    string[] name, all;
    internal string[] NameWords => name ??= Split(Name);
    internal string[] AllWords => all ??= NameWords.Concat(Split(Words)).ToArray();
    static string[] Split(string s) => Isola.Island.DashboardPage.Fold(s).Split(new[] { ' ', ':', ',', '(', ')', '\u201c', '\u201d', '-' }, StringSplitOptions.RemoveEmptyEntries);
    /// <summary>With a skin tone (1 to 5, light to dark), when it takes one.</summary>
    public string With(int tone) => tone is < 1 or > 5 || Toned.Length == 0 ? Text : Toned.Replace("*", char.ConvertFromUtf32(0x1F3FA + tone));
}

public sealed record GlyphGroup(string List, string Id, string Name, string Icon, List<GlyphItem> Items);

/// <summary>
/// The emoji, kaomoji and symbols the panel lists, from assets/glyphs.txt (made by tools/emoji/make.py), without the
/// emoji this Windows has no picture for: an older one draws them as boxes, or a family as its members in a row.
/// </summary>
public static class Glyphs
{
    public const string Emoji = "emoji", Kaomoji = "kaomoji", Symbol = "symbol";
    static readonly Lazy<List<GlyphGroup>> groups = new(() => Drawable(Parse(Resource())));
    /// <summary>Read once, in the background at start (see <see cref="Warm"/>); it takes about a tenth of a second.</summary>
    public static List<GlyphGroup> Groups => groups.Value;
    public static void Warm() => Task.Run(() => { try { _ = Groups.Count; } catch (Exception ex) { Log.W("emoji", "the emoji list couldn't be read: " + ex.Message); } });

    static string Resource()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("glyphs.txt");
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
    }

    internal static List<GlyphGroup> Parse(string text)
    {
        var l = new List<GlyphGroup>();
        foreach (var line in text.Split('\n'))
        {
            var p = line.TrimEnd('\r').Split('\t');
            if (p.Length < 4) continue;
            // a section's line has a list of its own; "@}->--" is a rose
            if (p[0] is "@" + Emoji or "@" + Kaomoji or "@" + Symbol) l.Add(new(p[0][1..], p[1], p[2], p[3], new()));
            else if (l.Count > 0) l[^1].Items.Add(new(p[0], p[1], p[2], p[3]));
        }
        return l;
    }

    static List<GlyphGroup> Drawable(List<GlyphGroup> all)
    {
        try
        {
            using var fonts = Gfx.DWrite.GetSystemFontCollection(false);
            if (!fonts.FindFamilyName("Segoe UI Emoji", out var at)) return all;
            using var family = fonts.GetFontFamily(at); using var font = family.GetFont(0);
            using var fmt = Gfx.DWrite.CreateTextFormat("Segoe UI Emoji", 20);
            float Wide(string s) { using var l = Gfx.DWrite.CreateTextLayout(s, fmt, 4000, 100); return l.Metrics.WidthIncludingTrailingWhitespace; }
            float one = Wide("\U0001F600");
            bool Has(string s)
            {
                bool joined = false;
                foreach (var r in s.EnumerateRunes())
                {
                    if (r.Value is 0x200D) { joined = true; continue; }
                    if (r.Value is 0xFE0F or 0x20E3) continue;
                    if (!font.HasCharacter((uint)r.Value)) return false;
                }
                return !joined || Wide(s) < one * 1.4f;
            }
            int before = all.Sum(g => g.Items.Count);
            foreach (var g in all) if (g.List == Emoji) g.Items.RemoveAll(i => !Has(i.Text));
            Log.D("emoji", $"{all.Sum(g => g.Items.Count)} of {before} emoji and symbols can be drawn here");
        }
        catch (Exception ex) { Log.W("emoji", "couldn't ask the emoji font what it has: " + ex.Message); }
        return all;
    }

    /// <summary>
    /// What <paramref name="query"/> finds: every word typed has to begin one of its words. Its name first, a whole word
    /// before the beginning of one; otherwise as listed.
    /// </summary>
    public static List<GlyphItem> Find(string list, string query)
    {
        string raw = query.Trim();
        var q = Isola.Island.DashboardPage.Fold(raw).Split(new[] { ' ', ':', '-', ',' }, StringSplitOptions.RemoveEmptyEntries);
        var found = new List<(int score, int at, GlyphItem i)>(); int n = 0;
        foreach (var g in Groups)
            if (g.List == list)
                foreach (var i in g.Items) { int s = i.Text == raw ? 1000 : Score(i, q); if (s > 0) found.Add((s, n, i)); n++; }
        return found.OrderByDescending(f => f.score).ThenBy(f => f.at).Select(f => f.i).ToList();
    }

    static int Score(GlyphItem i, string[] q)
    {
        if (q.Length == 0) return 0;
        int total = 0;
        foreach (var w in q)
        {
            int best = 0;
            foreach (var x in i.NameWords) best = Math.Max(best, x == w ? 8 : x.StartsWith(w, StringComparison.Ordinal) ? 5 : 0);
            foreach (var x in i.AllWords)
                // "lol", "+1": what people call it, over another's that only has it among its words
                best = Math.Max(best, x[0] == '!' && x.Length > 1 ? x.AsSpan(1).SequenceEqual(w) ? 9 : x.AsSpan(1).StartsWith(w) ? 4 : 0 : x == w ? 6 : x.StartsWith(w, StringComparison.Ordinal) ? 3 : 0);
            if (best == 0) return 0;
            total += best;
        }
        return total * 4 + (i.NameWords.Length == q.Length ? 3 : i.NameWords.Length > 0 && i.NameWords[0] == q[0] ? 1 : 0);
    }

    static readonly Dictionary<string, GlyphItem> byText = new();
    /// <summary>What's listed under this text, or null when it isn't (any more).</summary>
    public static GlyphItem Of(string text)
    {
        lock (byText)
        {
            if (byText.Count == 0) foreach (var g in Groups) foreach (var i in g.Items) byText.TryAdd(i.Text, i);
            return byText.GetValueOrDefault(text);
        }
    }
}

/// <summary>What was used last from the panel, newest first, for each of its lists. Encrypted to this Windows account, like the rest of what you type.</summary>
public sealed class RecentGlyphs
{
    public const int Max = 40;
    readonly string file;
    readonly Dictionary<string, List<string>> lists = new();

    public RecentGlyphs(string path)
    {
        file = path;
        try { if (path != null && LaterFile.Read(file) is { } text) foreach (var line in text.Split('\n')) if (line.IndexOf('\t') is > 0 and var t) Of(line[..t]).Add(line[(t + 1)..]); }
        catch (Exception ex) { Log.W("emoji", "recent emoji unreadable, starting empty: " + ex.Message); }
    }

    public List<string> Of(string list) => lists.TryGetValue(list, out var l) ? l : lists[list] = new();

    public void Used(string list, string text)
    {
        var l = Of(list);
        l.Remove(text); l.Insert(0, text);
        if (l.Count > Max) l.RemoveRange(Max, l.Count - Max);
        if (file == null) return;
        try { LaterFile.Write(file, string.Join("\n", lists.SelectMany(k => k.Value.Select(v => k.Key + "\t" + v)))); }
        catch (Exception ex) { Log.W("emoji", "recent emoji not saved: " + ex.Message); }
    }
}
