using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Isola.Services;

/// <summary>
/// Whether copied text is something to keep from the eyes around you: a password, a key or token, a card's number, a
/// recovery phrase. It's told from the text alone, here on the PC, and nothing about it is kept or sent. It's a guess: a
/// miss shows what a list always showed, and a false alarm costs a second's hover, so it leans to the second.
/// </summary>
public static partial class Sensitive
{
    /// <summary>As much of a long text as is looked at.</summary>
    const int Most = 20_000;

    sealed class Told { public string What; }
    static readonly ConditionalWeakTable<string, Told> told = new();

    /// <summary>What it looks like ("password", "key", "card", "phrase"), or null. Each text is only worked out once.</summary>
    public static string What(string text) => string.IsNullOrEmpty(text) || text.Length < 6 ? null : told.GetValue(text, t => new Told { What = Look(t) }).What;
    public static bool Is(string text) => What(text) != null;

    static string Look(string text)
    {
        string s = (text.Length > Most ? text[..Most] : text).Trim();
        if (Key().IsMatch(s)) return "key";
        if (Login().Match(s) is { Success: true } at && !Placeholder(at.Groups[1].Value)) return "password";
        if (InLink().IsMatch(s)) return "key";
        foreach (Match m in Named().Matches(s))
        {
            string v = m.Groups["v"].Value.TrimEnd('"', '\'', ',', ';', '.', ')', '`');
            bool said = m.Groups["is"].Value.Equals("is", StringComparison.OrdinalIgnoreCase);
            if (v.Length < 4 || Placeholder(v) || Code(v)) continue;
            // "the password is wrong" isn't one; "password: letmein" is, alone on its line
            bool plain = v.All(char.IsAsciiLetter);
            if (plain && (said || s.Length > 120 || !AloneOnLine(s, m))) continue;
            if (!plain && said && !v.Any(char.IsAsciiDigit) && !v.Any(Strong)) continue;
            return m.Groups["k"].Value.Contains("pass", StringComparison.OrdinalIgnoreCase) || m.Groups["k"].Value.Contains("pwd", StringComparison.OrdinalIgnoreCase) ? "password" : "key";
        }
        if (Card(s)) return "card";
        if (Phrase(s)) return "phrase";
        // on its own, or beside the name it goes with: a couple of short lines, one of them a password
        if (s.Length > 600) return null;
        var lines = s.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length > 4) return null;
        foreach (string l in lines) if (Word(l) is { } w) return w;
        return null;
    }

    static bool AloneOnLine(string s, Match m)
    {
        int end = s.IndexOf('\n', m.Index + m.Length);
        return s[(m.Index + m.Length)..(end < 0 ? s.Length : end)].Trim().Length == 0;
    }

    /// <summary>One word: a password someone or something made up, or a key with no name on it.</summary>
    static string Word(string w)
    {
        if (w.Length is < 8 or > 512 || w.Any(ch => ch is <= ' ' or > '~')) return null;
        if (ProductKey().IsMatch(w) || DriveKey().IsMatch(w)) return "key";
        if (Ordinary().IsMatch(w) || Piece().IsMatch(w)) return null;
        bool lower = w.Any(char.IsAsciiLetterLower), upper = w.Any(char.IsAsciiLetterUpper), digit = w.Any(char.IsAsciiDigit), strong = w.Any(Strong);
        int kinds = (lower ? 1 : 0) + (upper ? 1 : 0) + (digit ? 1 : 0) + (strong ? 1 : 0);
        double words = Worded(w);
        // letters, digits and signs mixed, and not written as code or a path is
        if (w.Length <= 128 && strong && kinds >= 3 && digit && (words < 0.5 || !w.Any(ch => "()[]{}<>/\\\"'`,;:|=".Contains(ch)))) return "password";
        // long, letters and digits both, and no words in it
        if (w.Length >= 32 && digit && (lower || upper) && w.Length != 40 && words < 0.35 && KeyLetters().IsMatch(w)) return "key";
        if (kinds >= 3 && digit && w.Length <= 128 && words < 0.4) return "password";
        return null;
    }

    static bool Strong(char ch) => "!@#$%^&*?+~=".Contains(ch);

    /// <summary>How much of it reads as words (Invoice, getElement, report): a run of four letters or more, one case or only its first big, with a vowel in every few.</summary>
    static double Worded(string w)
    {
        int n = 0;
        foreach (Match m in Run().Matches(w))
        {
            string r = m.Value.ToLowerInvariant(); int since = 0, worst = 0, vowels = 0;
            foreach (char ch in r) { if ("aeiouy".Contains(ch)) { since = 0; vowels++; } else worst = Math.Max(worst, ++since); }
            if (vowels > 0 && worst <= 4 && vowels < r.Length) n += r.Length;
        }
        return (double)n / w.Length;
    }

    /// <summary>What stands where a secret goes: "your_password", "***", "undefined".</summary>
    static bool Placeholder(string v) => v.Length == 0 || v.Distinct().Count() < 3 || Stand().IsMatch(v);
    /// <summary>A name or a call from a program rather than a value.</summary>
    static bool Code(string v) => v.Contains('(') || v.StartsWith('$') && v.Length > 1 && (v[1] == '{' || char.IsAsciiLetterUpper(v[1])) || v.StartsWith("{") || v.StartsWith('<') || v.StartsWith('%') && v.EndsWith('%') || Member().IsMatch(v);

    /// <summary>A payment card: 13 to 19 digits, alone or in groups, that add up as a card's do.</summary>
    static bool Card(string s)
    {
        foreach (Match m in Digits().Matches(s))
        {
            var d = m.Value.Where(char.IsAsciiDigit).Select(ch => ch - '0').ToArray();
            // in a longer text only as it's printed on one, in groups: any other long number is an order, a time, an id
            if (d.Length is < 13 or > 19 || d.Length == m.Value.Length && s.Length > m.Value.Length + 40) continue;
            if (!(d[0] is 4 or 5 or 6 || d[0] == 3 && d[1] is 4 or 7 or 5 or 6 || d[0] == 2 && d[1] is 2 or 3 or 4 or 5 or 6 or 7)) continue;
            int sum = 0;
            for (int i = 0; i < d.Length; i++) { int x = d[d.Length - 1 - i]; if (i % 2 == 1 && (x *= 2) > 9) x -= 9; sum += x; }
            if (sum % 10 == 0 && d.Distinct().Count() > 1) return true;
        }
        return false;
    }

    /// <summary>A wallet's recovery phrase: 12 to 24 short plain words, with none of the little ones a sentence can't do without.</summary>
    static bool Phrase(string s)
    {
        if (s.Length > 260) return false;
        var w = s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        return w.Length is 12 or 15 or 18 or 21 or 24 && w.All(x => x.Length is >= 3 and <= 8 && x.All(char.IsAsciiLetterLower)) && !w.Any(Little.Contains) && w.Distinct().Count() > w.Length - 3;
    }
    static readonly HashSet<string> Little = ["the", "and", "for", "are", "but", "not", "you", "all", "was", "with", "this", "that", "from", "have", "has", "had", "they", "will", "your", "their", "our", "its", "his", "her", "she", "him", "were", "been", "which", "who", "than", "then", "into", "these", "those", "would", "could", "should", "does", "did", "please", "let", "too", "out", "how", "what", "why"];

    // keys that say what they are: by how they start, or by their shape
    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY|PuTTY-User-Key-File-|(?<![A-Za-z0-9])(?:gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,}|glpat-[\w-]{18,}|sk-[A-Za-z0-9_-]{20,}|[srp]k_(?:live|test)_[A-Za-z0-9]{16,}|whsec_[A-Za-z0-9+/=]{20,}|(?:AKIA|ASIA)[0-9A-Z]{16}|AIza[\w-]{35}|ya29\.[\w-]{20,}|GOCSPX-[\w-]{20,}|xox[abeoprs]-[\w-]{10,}|xapp-[\w-]{20,}|npm_[A-Za-z0-9]{30,}|pypi-[\w-]{30,}|hf_[A-Za-z0-9]{30,}|SG\.[\w-]{16,}\.[\w-]{16,}|do[opr]_v1_[a-f0-9]{40,}|shp(?:at|ca|pa|ss)_[a-fA-F0-9]{30,}|tskey-[\w-]{16,}|age-secret-key-1[a-z0-9]{40,}|AGE-SECRET-KEY-1[A-Z0-9]{40,}|\d{8,10}:AA[\w-]{32,}|eyJ[\w-]{8,}\.eyJ[\w-]{8,}\.[\w-]{8,}|[MNO][A-Za-z\d_-]{23,27}\.[\w-]{6}\.[\w-]{27,}|(?:[Bb]earer|[Bb]asic) [A-Za-z0-9+/=._~-]{24,})|hooks\.slack\.com/services/T|discord(?:app)?\.com/api/webhooks/\d")]
    private static partial Regex Key();
    // https://name:password@site
    [GeneratedRegex(@"\b[a-z][a-z0-9+.-]{0,20}://[^\s:/@]{0,120}:([^\s@/]{3,200})@[^\s/]", RegexOptions.IgnoreCase)] private static partial Regex Login();
    [GeneratedRegex(@"[?&#](?:(?:access|refresh|id|auth|session|reset|login)[_-]?)?(?:token|secret|password|api[_-]?key|client_secret|signature|x-amz-signature|sig)=[^&\s]{16,}", RegexOptions.IgnoreCase)] private static partial Regex InLink();
    // password: x, "api_key": "x", DB_PASSWORD=x, the password is x
    [GeneratedRegex("""(?<![A-Za-z])(?<k>(?:[A-Za-z0-9]{1,24}[_.-]){0,4}(?:pass(?:word|wd|phrase|code)?|pwd|secret|(?:api|access|private|secret|client|account|auth|encryption|license|product|recovery)[ _-]?(?:key|secret|token|code)|(?:auth|bearer|refresh|session|bot|security)?[ _-]?token|apikey|authkey)(?:[_-][A-Za-z0-9]{1,24})?)["'`]?[ \t]*(?<is>:=|=>|[:=]|\bis\b)[ \t]*["'`]?(?<v>[^\s"'`]{4,})""", RegexOptions.IgnoreCase)] private static partial Regex Named();
    [GeneratedRegex(@"^(?:[A-Z0-9]{5}-){4}[A-Z0-9]{5}$")] private static partial Regex ProductKey();
    [GeneratedRegex(@"^(?:\d{6}-){7}\d{6}$")] private static partial Regex DriveKey();
    // an address, a path, a file, a GUID, a version, a date, a color: none of them a secret
    [GeneratedRegex(@"^(?:[a-z][a-z0-9+.-]*:(?://|(?=\S)).*|www\..*|[^@\s]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+|[A-Za-z]:[\\/].*|(?:\\\\|/|\./|\.\./|~/|\$[A-Z]|%[A-Z]).*|[\w.()+-]*\.[A-Za-z][A-Za-z0-9]{0,5}|\{?[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}\}?|v?\d+(?:[.\-:/T]\d+)+\S{0,8}|#[0-9a-fA-F]{3,8}|[@#][A-Za-z_][\w-]*|[+\d()\-. ]+|0x[0-9a-fA-F]+|(?:[a-z0-9-]+\.)+[a-z]{2,}(?:[/:?].*)?)$", RegexOptions.IgnoreCase)] private static partial Regex Ordinary();
    // a piece of a link: a number and names, each on its own between the signs (a game's id and its name, an order's page)
    [GeneratedRegex(@"^(?=.*/|.*(?<!\w)\d{8,}(?!\w))/?(?:(?:\d+|[A-Z]?[a-z]+(?:[A-Z][a-z]+){0,4}|[A-Z]+)(?:[/_-]|$)){2,16}$")] private static partial Regex Piece();
    [GeneratedRegex(@"^[A-Za-z0-9+/=_.\-]+$")] private static partial Regex KeyLetters();
    [GeneratedRegex(@"[A-Z]?[a-z]{3,}|[A-Z]{4,}")] private static partial Regex Run();
    [GeneratedRegex(@"^(?:null|nil|none|true|false|undefined|string|str|text|number|int|bool|boolean|required|optional|empty|unknown|invalid|incorrect|wrong|expired|missing|changeme|example|placeholder|redacted|hidden|password|secret|token|value|(?:your|my|the|some|enter|insert|new|old|current|forgot|reset)[ _-]?\S*|x{3,}\S*|\*+|\.{3,}|<.*>|\[.*\]|\{\{.*)$", RegexOptions.IgnoreCase)] private static partial Regex Stand();
    [GeneratedRegex(@"^[A-Za-z_]\w*(?:(?:\.|->|::)[A-Za-z_]\w*)+;?$|^[A-Za-z_]\w*\[")] private static partial Regex Member();
    [GeneratedRegex(@"(?<![\d.])(?:\d{13,19}|\d{4}(?:[ -]\d{4}){2,3}(?:[ -]\d{1,3})?|3\d{3}[ -]\d{6}[ -]\d{5})(?![\d.])")] private static partial Regex Digits();
}
