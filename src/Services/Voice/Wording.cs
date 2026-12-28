using System.Text;
using System.Text.RegularExpressions;

namespace Isola.Services.Voice;

/// <summary>What's said for a notification: which voice, and the words. Kept short, whatever the notification holds.</summary>
public static partial class Wording
{
    /// <summary>
    /// As long as an announcement gets, in letters (about 15 a second: seven or eight seconds), and a title in it.
    /// Longer, it's told more simply; nothing longer is even made, so a wall of text costs no time either.
    /// </summary>
    internal const int Longest = 110, LongestTitle = 75;

    /// <param name="read">"app", "title" or "message": how much of it is read.</param>
    /// <param name="voices">The chosen voices, the main one first.</param>
    public static (VoiceInfo voice, string text) Of(string app, string title, string body, string read, IReadOnlyList<VoiceInfo> voices) =>
        Of(app, title, body, read, voices, TongueOf.Windows);

    internal static (VoiceInfo voice, string text) Of(string app, string title, string body, string read, IReadOnlyList<VoiceInfo> voices, Func<string, string[]> detect)
    {
        var main = voices[0];
        var languages = voices.Select(v => v.Language).ToList();
        app = Clean(app, main.Language); title = Clean(title, main.Language); body = Clean(body, main.Language);
        // a name in a language of its own is still a name; only its alphabet has to be one this voice reads
        string who = app.Length is > 0 and <= 40 && Sayable(app, main.Language) ? app : Voices.In(main.Language).AnApp;
        (VoiceInfo, string) Simply(string line) => (main, string.Format(line, who));
        if (string.Equals(title, app, StringComparison.OrdinalIgnoreCase)) title = "";
        if (read == "app" || title.Length + body.Length == 0) return Simply(Voices.In(main.Language).Sent);
        // a code to sign in with, a password: never out loud. The rest of the notification says what it is
        if (Secret(title, body)) { body = ""; if (Secret(title, "")) return Simply(Voices.In(main.Language).Sent); }
        if (title.Length == 0) { title = body; body = ""; }
        if (read != "message") body = "";
        if (Length(title) > LongestTitle) return Simply(Voices.In(main.Language).Sent);
        if (Length(app) + Length(title) + Length(body) > Longest) body = "";
        string all = body.Length > 0 ? title + ". " + body : title;
        if (TongueOf.Pick(all, languages, detect) is not { } l) return Simply(Voices.In(main.Language).Unreadable);
        var voice = voices.First(v => v.Language == l);
        string name = Sayable(app, l) && app.Length <= 40 ? app : "";
        return (voice, (name.Length > 0 ? End(name) + " " : "") + End(title) + (body.Length > 0 ? " " + End(body) : ""));
    }

    /// <summary>Several at once, in one line: how many, and whose when they're all <paramref name="app"/>'s (null for a mix).</summary>
    public static (VoiceInfo voice, string text) Many(int count, string app, IReadOnlyList<VoiceInfo> voices)
    {
        var main = voices[0]; var lines = Voices.In(main.Language);
        app = Clean(app, main.Language);
        return (main, app.Length is > 0 and <= 40 && Sayable(app, main.Language) ? string.Format(lines.MoreFrom, count, app) : string.Format(lines.More, count));
    }

    static bool Secret(string title, string body) => OneTimeCode.Find(title, body) != null || Sensitive.Is(title) || Sensitive.Is(body);

    /// <summary>A digit takes about as long to say as four letters.</summary>
    static int Length(string s) => s.Length + 3 * s.Count(char.IsAsciiDigit);

    static bool Sayable(string s, string language) => s.Any(char.IsLetterOrDigit) && s.Where(char.IsLetter).All(c =>
        c < '\u0250' || c is >= '\u1E00' and <= '\u1EFF' || language == "ru" && c is >= '\u0400' and <= '\u045F' || language == "hi" && c is >= '\u0900' and <= '\u097F');

    /// <summary>Closed as a sentence, so the voice pauses after it.</summary>
    static string End(string s) => s.Length == 0 || ".!?…।".Contains(s[^1]) ? s : s.TrimEnd(',', ';', ':', '-', ' ') + ".";

    /// <summary>Without what nobody says: emoji, links spelled out, line breaks, rows of the same sign.</summary>
    internal static string Clean(string s, string language)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        s = Link().Replace(s, language switch { "es" => " enlace ", "fr" => " lien ", "ru" => " ссылка ", "hi" => " लिंक ", _ => " link " });
        var o = new StringBuilder(s.Length);
        foreach (var r in s.EnumerateRunes())
        {
            if (r.Value is '\n' or '\r') { if (o.Length > 0) o.Append(". "); continue; }
            var kind = Rune.GetUnicodeCategory(r);
            bool said = Rune.IsLetterOrDigit(r) || kind is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark && r.Value < 0xFE00;
            if (said || r.Value < 0x250 || "€₹–—‘’“”…।".Contains((char)Math.Min(r.Value, 0xFFFF))) o.Append(char.IsControl((char)Math.Min(r.Value, 0xFFFF)) ? " " : r.ToString()); else o.Append(' ');
        }
        s = Row().Replace(o.ToString(), "$1$1$1");      // "soooooo"
        s = Signs().Replace(s, "$1");                   // "!!!", "?!?!"
        s = Stops().Replace(s, "$1 ");                  // a line that already ended in one
        return Spaces().Replace(s, " ").Trim(' ', '·', '|', '-', '–', '—', ',', ';', ':');
    }

    [GeneratedRegex(@"(?:https?://|www\.)\S+", RegexOptions.IgnoreCase)] private static partial Regex Link();
    [GeneratedRegex(@"(\p{L})\1{3,}")] private static partial Regex Row();
    [GeneratedRegex(@"([!?.,*_=~#-])[!?.,*_=~#-]{2,}")] private static partial Regex Signs();
    [GeneratedRegex(@"([.!?…।:,;])\s*(?:\.\s)+")] private static partial Regex Stops();
    [GeneratedRegex(@"\s{2,}")] private static partial Regex Spaces();
}
