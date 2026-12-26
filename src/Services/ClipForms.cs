using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Isola.App;
using Isola.Render;
using Vortice.Mathematics;

namespace Isola.Services;

/// <summary>One other way to paste a clip: what it's called, and what would be pasted.</summary>
public sealed record ClipForm(string Name, string Text);

/// <summary>
/// The other ways a text can be pasted ("Paste as"): only those that suit it and would change something, so the list is
/// short. A color gets a color's, JSON gets JSON's, a link a link's.
/// </summary>
public static class ClipForms
{
    /// <summary>As many as the panel shows without scrolling.</summary>
    public const int Most = 8;
    /// <summary>Longer than this is a file's worth: working out every form of it would hold up the panel.</summary>
    internal const int Longest = 200_000;

    public static List<ClipForm> Of(string text)
    {
        var l = new List<ClipForm>();
        if (string.IsNullOrWhiteSpace(text) || text.Length > Longest) return l;
        void Add(string name, string s) { if (!string.IsNullOrEmpty(s) && s != text && l.Count < Most && l.All(f => f.Text != s)) l.Add(new(name, s)); }
        string t = text.Trim();
        if (ClipRows.IsColor(new ClipItem { Kind = "text", Text = text }, out var c))
        {
            if (t.StartsWith("rgba", StringComparison.OrdinalIgnoreCase)) return l;   // see-through: the others would lose that
            Add("Hex", ColorText.Hex(c)); Add("RGB", Rgb(c)); Add("HSL", Hsl(c)); Add("OKLCH", Oklch(c));
            return l;
        }
        if (ClipRows.IsLink(text))
        {
            string clean = CleanLink(t);
            if (clean != t) Add("Without tracking", clean);
            string to = clean.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + clean : clean;
            Add("Markdown link", $"[{Isola.Island.ClipView.Site(clean).site}]({to.Replace("(", "%28").Replace(")", "%29")})");
            return l;
        }
        if (Json(t, true) is { } tidy) { Add("Tidy JSON", tidy); Add("JSON on one line", Json(t, false)); return l; }

        string nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var said = lines.Where(x => x.Trim().Length > 0).ToList();
        if (said.Count > 1)
        {
            Add("Without indentation", Flush(lines, nl));
            Add("One line", string.Join(' ', said.Select(x => x.Trim())));
            Add("Bulleted list", string.Join(nl, said.Select(x => "- " + Unbulleted(x))));
            Add("Sorted A to Z", string.Join(nl, said.Select(x => x.TrimEnd()).OrderBy(x => x.TrimStart(), StringComparer.CurrentCultureIgnoreCase)));
            Add("No repeated lines", said.Select(x => x.Trim()).Distinct().Count() < said.Count ? string.Join(nl, said.Select(x => x.TrimEnd()).DistinctBy(x => x.Trim())) : null);
        }
        else if (t != text) Add("Trimmed", t);
        var ti = CultureInfo.CurrentCulture.TextInfo;
        Add("UPPERCASE", ti.ToUpper(text)); Add("lowercase", ti.ToLower(text)); Add("Title Case", ti.ToTitleCase(ti.ToLower(text)));
        return l;
    }

    /// <summary>Several clips as one text, each on its own line, in the order they were marked.</summary>
    public static string Together(IEnumerable<string> texts) => string.Join("\r\n", texts.Select(t => t.Trim('\r', '\n')));

    /// <summary>The words in a picture: from the whole of it when only a small copy is kept here. Null when it can't be read.</summary>
    public static Task<string> WordsIn(ClipItem i) => Task.Run(async () =>
    {
        byte[] b = null;
        try { b = i.Whole is { } whole ? await whole().ConfigureAwait(false) : null; } catch (Exception ex) { Log.W("clip", "the whole picture couldn't be read: " + ex.Message); }
        return (b ?? i.Image) is { } file ? await TextRecognition.TryReadPictureAsync(file).ConfigureAwait(false) : null;
    });

    static string Unbulleted(string s) { s = s.Trim(); return s.Length > 2 && s[0] is '-' or '*' or '\u2022' && s.Length > 1 && s[1] == ' ' ? s[2..].TrimStart() : s; }

    /// <summary>The lines moved left by what they're all indented by, with no blank ones at the ends.</summary>
    static string Flush(string[] lines, string nl)
    {
        static int Lead(string s) => s.Length - s.TrimStart(' ', '\t').Length;
        var full = lines.Where(x => x.Trim().Length > 0).ToList();
        int by = full.Min(Lead);
        // the first line was often copied from the middle of it, without its own spaces
        if (by == 0 && Lead(full[0]) == 0 && full.Skip(1).Min(Lead) is > 0 and var rest && full[^1].Trim() is "}" or "});" or "};" or "]" or ")" or "end") by = rest;
        int from = Array.FindIndex(lines, x => x.Trim().Length > 0), to = Array.FindLastIndex(lines, x => x.Trim().Length > 0);
        return string.Join(nl, lines[from..(to + 1)].Select(x => x[Math.Min(by, Lead(x))..].TrimEnd()));
    }

    /// <summary>JSON laid out again, its numbers and names untouched; null when it isn't an object or a list (or has comments, which would be lost).</summary>
    static string Json(string t, bool tidy)
    {
        if (t.Length < 2 || !(t[0] == '{' && t[^1] == '}' || t[0] == '[' && t[^1] == ']')) return null;
        try
        {
            using var d = JsonDocument.Parse(t, new JsonDocumentOptions { AllowTrailingCommas = true });
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = tidy, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, NewLine = "\n" })) d.RootElement.WriteTo(w);
            string s = Encoding.UTF8.GetString(ms.ToArray());
            return tidy ? s.Replace("\n", "\r\n") : s;
        }
        catch (Exception) { return null; }
    }

    // ---- links -------------------------------------------------------------------------------------------------

    static readonly HashSet<string> Tracking = new(StringComparer.OrdinalIgnoreCase)
    {
        "fbclid", "gclid", "gclsrc", "dclid", "gbraid", "wbraid", "msclkid", "yclid", "twclid", "ttclid", "igshid", "igsh", "mc_cid", "mc_eid", "mkt_tok", "_hsenc", "_hsmi",
        "vero_id", "oly_enc_id", "oly_anon_id", "ref_src", "ref_url", "srsltid", "li_fat_id", "_openstat", "s_kwcid", "cvid",
    };

    /// <summary>
    /// A link without what only says who shared it and from where. Only names known for that go: what a site itself needs
    /// to show the page stays, so it opens the same thing.
    /// </summary>
    internal static string CleanLink(string url)
    {
        int hash = url.IndexOf('#'); string end = hash >= 0 ? url[hash..] : "", s = hash >= 0 ? url[..hash] : url;
        int q = s.IndexOf('?'); if (q < 0) return url;
        string host = Isola.Island.ClipView.Site(s).site.ToLowerInvariant();
        bool On(params string[] sites) => sites.Any(x => host == x || host.EndsWith("." + x));
        bool Goes(string p)
        {
            int e = p.IndexOf('='); string n = e >= 0 ? p[..e] : p;
            return n.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) || Tracking.Contains(n)
                || n is "si" && On("youtube.com", "youtu.be", "spotify.com") || n is "feature" or "pp" && On("youtube.com") || n is "s" or "t" && On("x.com", "twitter.com");
        }
        var keep = s[(q + 1)..].Split('&').Where(p => p.Length > 0 && !Goes(p)).ToList();
        return s[..q] + (keep.Count > 0 ? "?" + string.Join('&', keep) : "") + end;
    }

    // ---- colors ------------------------------------------------------------------------------------------------

    static string N(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
    static int Byte(float v) => (int)Math.Round(Math.Clamp(v, 0, 1) * 255);
    static string Rgb(Color4 c) => $"rgb({Byte(c.R)}, {Byte(c.G)}, {Byte(c.B)})";

    static string Hsl(Color4 c)
    {
        double r = Byte(c.R) / 255.0, g = Byte(c.G) / 255.0, b = Byte(c.B) / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min, l = (max + min) / 2;
        double s = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1)), h = d == 0 ? 0 : max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        int deg = (int)Math.Round((h < 0 ? h + 6 : h) * 60) % 360;
        return $"hsl({deg}, {N(s * 100, "0")}%, {N(l * 100, "0")}%)";
    }

    static string Oklch(Color4 c)
    {
        static double Lin(float v) { double x = Byte(v) / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        double r = Lin(c.R), g = Lin(c.G), b = Lin(c.B);
        double l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b), m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b), s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        double L = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, A = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s, B = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s;
        double C = Math.Sqrt(A * A + B * B), H = C < 0.0005 ? 0 : (Math.Atan2(B, A) * 180 / Math.PI + 360) % 360;
        return $"oklch({N(L * 100, "0.#")}% {N(C, "0.###")} {N(H, "0.#")})";
    }
}
