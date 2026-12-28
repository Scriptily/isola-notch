using System.Globalization;
using System.Text.RegularExpressions;

namespace Isola.Services.Voice;

/// <summary>
/// English text as it's said out loud: "3:45pm" is "three forty-five PM", "$5.99" is "five dollars and ninety-nine
/// cents". A port of the voice's own text rules (tts_norm.py in KittenML's kittenml package, Apache-2.0): the voice
/// was trained on text that went through them, so it's read the same words here. The other languages don't need it:
/// eSpeak says their numbers itself.
/// </summary>
internal static partial class SpokenText
{
    const RegexOptions Any = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly string[] Months = { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" };

    static readonly Dictionary<string, string> Units = new()
    {
        ["km"] = "kilometres", ["mi"] = "miles", ["cm"] = "centimetres", ["mm"] = "millimetres", ["kg"] = "kilograms", ["lb"] = "pounds", ["lbs"] = "pounds",
        ["oz"] = "ounces", ["ml"] = "millilitres", ["l"] = "litres", ["ft"] = "feet", ["in"] = "inches", ["hr"] = "hours", ["hrs"] = "hours", ["min"] = "minutes",
        ["mins"] = "minutes", ["sec"] = "seconds", ["secs"] = "seconds", ["ms"] = "milliseconds", ["gb"] = "gigabytes", ["mb"] = "megabytes", ["kb"] = "kilobytes",
        ["tb"] = "terabytes", ["hz"] = "hertz", ["khz"] = "kilohertz", ["mhz"] = "megahertz", ["ghz"] = "gigahertz", ["kw"] = "kilowatts",
        ["mph"] = "miles per hour", ["kph"] = "kilometres per hour",
    };
    static readonly Dictionary<char, string> Magnitudes = new() { ['k'] = "thousand", ['m'] = "million", ['b'] = "billion", ['t'] = "trillion" };
    static readonly Dictionary<(int, int), string> Fractions = new()
    {
        [(1, 2)] = "a half", [(1, 3)] = "a third", [(2, 3)] = "two thirds", [(1, 4)] = "a quarter", [(3, 4)] = "three quarters", [(1, 8)] = "an eighth",
    };
    static readonly (string from, string to)[] Dotted =
    {
        ("Mon", "Monday"), ("Tue", "Tuesday"), ("Tues", "Tuesday"), ("Wed", "Wednesday"), ("Weds", "Wednesday"), ("Thu", "Thursday"), ("Thur", "Thursday"),
        ("Thurs", "Thursday"), ("Fri", "Friday"), ("Sat", "Saturday"), ("Sun", "Sunday"), ("Jan", "January"), ("Feb", "February"), ("Mar", "March"),
        ("Apr", "April"), ("Jun", "June"), ("Jul", "July"), ("Aug", "August"), ("Sep", "September"), ("Sept", "September"), ("Oct", "October"),
        ("Nov", "November"), ("Dec", "December"),
    };
    static readonly (string from, string to)[] Shortened =
    {
        ("mr", "Mister"), ("mrs", "Missus"), ("ms", "Miss"), ("dr", "Doctor"), ("prof", "Professor"), ("rev", "Reverend"), ("hon", "Honourable"),
        ("ext", "extension"), ("approx", "approximately"), ("vs", "versus"), ("est", "estimated"), ("dept", "department"), ("univ", "university"),
        ("fig", "figure"), ("eq", "equation"), ("ref", "reference"), ("vol", "volume"), ("incl", "including"), ("excl", "excluding"), ("min", "minimum"),
        ("max", "maximum"), ("avg", "average"), ("mt", "mount"), ("ft", "fort"), ("appt", "appointment"), ("pp", "pages"), ("jr", "Junior"), ("sr", "Senior"),
        ("inc", "Incorporated"), ("ltd", "Limited"), ("corp", "Corporation"), ("mins", "minutes"), ("hrs", "hours"), ("wks", "weeks"), ("yrs", "years"),
    };
    static readonly (string from, string to)[] Symbols =
    {
        ("%", " percent "), ("&", " and "), ("@", " at "), ("+", " plus "), ("=", " equals "), ("×", " times "), ("÷", " divided by "), ("<", " less than "),
        (">", " greater than "), ("~", " about "), ("°", " degrees "), ("€", " euros "), ("£", " pounds "), ("¥", " yen "), ("©", " copyright "),
        ("™", " trademark "), ("§", " section "),
    };
    static readonly string[] Roman = { "", "i", "ii", "iii", "iv", "v", "vi", "vii", "viii", "ix", "x", "xi", "xii" };

    static readonly string[] Ones =
    {
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen",
        "sixteen", "seventeen", "eighteen", "nineteen",
    };
    static readonly string[] Tens = { "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };
    static readonly string[] Big = { "", "thousand", "million", "billion", "trillion", "quadrillion", "quintillion" };

    /// <summary>A whole number in words: "one thousand, two hundred and thirty-four".</summary>
    internal static string Cardinal(ulong n)
    {
        if (n < 20) return Ones[n];
        if (n < 100) return Tens[n / 10] + (n % 10 > 0 ? "-" + Ones[n % 10] : "");
        if (n < 1000) return Ones[n / 100] + " hundred" + (n % 100 > 0 ? " and " + Cardinal(n % 100) : "");
        int i = 1; ulong unit = 1000;
        while (i + 1 < Big.Length && n / unit >= 1000) { unit *= 1000; i++; }
        ulong rest = n % unit;
        return Cardinal(n / unit) + " " + Big[i] + (rest == 0 ? "" : rest < 100 ? " and " + Cardinal(rest) : ", " + Cardinal(rest));
    }

    /// <summary>"third", "twenty-first".</summary>
    internal static string Ordinal(ulong n)
    {
        string s = Cardinal(n);
        int cut = s.LastIndexOfAny(new[] { ' ', '-' }) + 1;
        string last = s[cut..];
        last = last switch
        {
            "one" => "first", "two" => "second", "three" => "third", "five" => "fifth", "eight" => "eighth", "nine" => "ninth", "twelve" => "twelfth",
            _ => last.EndsWith('y') ? last[..^1] + "ieth" : last + "th",
        };
        return s[..cut] + last;
    }

    internal static string Year(int y)
    {
        if (y is < 1100 or > 2099) return Cardinal((ulong)y);
        int high = y / 100, low = y % 100;
        if (high % 10 == 0 && low < 10) return Cardinal((ulong)y);   // 2005: two thousand and five
        return Cardinal((ulong)high) + (low == 0 ? " hundred" : low < 10 ? " oh-" + Ones[low] : " " + Cardinal((ulong)low));
    }

    static string Card(string digits) => ulong.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out ulong n) ? Cardinal(n) : Digits(digits);
    static string Digits(string s) => string.Join(' ', s.Where(char.IsAsciiDigit).Select(c => Ones[c - '0']));
    static int Int(Group g) => int.TryParse(g.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : int.MaxValue;

    static string Decimal(string tok)
    {
        tok = tok.Replace(",", "");
        if (!tok.Any(char.IsAsciiDigit)) return tok;
        int dot = tok.IndexOf('.');
        return dot < 0 ? Card(tok) : $"{Card(dot == 0 ? "0" : tok[..dot])} point {Digits(tok[(dot + 1)..])}";
    }

    static string OrdinalOf(string digits) => ulong.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out ulong n) ? Ordinal(n) : Digits(digits);

    static string Date(int year, int month, int day, string otherwise) =>
        month is < 1 or > 12 || day is < 1 or > 31 ? otherwise : $"{Months[month - 1]} {Ordinal((ulong)day)}, {Year(year)}";

    /// <summary>The am or pm at the end took a sentence's full stop with it: put back when that's what it was.</summary>
    static string KeepStop(Match m, string whole, string o)
    {
        if (!m.Value.EndsWith('.')) return o;
        string rest = whole[(m.Index + m.Length)..];
        return rest.Trim().Length == 0 || char.IsWhiteSpace(rest[0]) && char.IsUpper(rest.TrimStart()[0]) ? o + "." : o;
    }

    /// <summary>The text with everything in it spelled out as words, its punctuation kept (the voice pauses by it).</summary>
    public static string Normalize(string text)
    {
        var s = Forms.Together(text ?? "")
            .Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"').Replace("—", " - ").Replace("–", "-").Replace("…", "...");
        s = Regex.Replace(s, @"https?://\S+|www\.\S+", " link ");
        s = Regex.Replace(s, @"\b[\w.+-]+@[\w-]+\.[\w.]+\b", " email address ");
        // a file's or a site's name: "report dot PDF", not a sentence that ends and one that starts with "exe"
        s = Regex.Replace(s, @"(?<=[\p{L}\p{N}_)-])\.(?=(?:docx?|xlsx?|pptx?|pdf|txt|csv|zip|rar|7z|exe|msi|apk|iso|png|jpe?g|gif|webp|svg|psd|mp3|mp4|wav|flac|mov|mkv|webm|avi|json|xml|html?|css|js|ts|py|cs|cpp|md|com|org|net|io|dev|app|gg|tv|co|uk|edu|gov|ai)\b)", " dot ", Any);
        s = Regex.Replace(s, @"\bv(?=\d+(?:\.\d+)+\b)", "version ", Any);
        s = Regex.Replace(s, @"\b\d+(?:\.\d+){3,}\b", m => string.Join(" point ", m.Value.Split('.').Select(Card)));
        // an order's or a ticket's number: said as one up to four digits, then digit by digit, and not at all when nobody would listen to the end
        s = Regex.Replace(s, @"(?<![\w&])#\s?(\d+)\b", m => m.Groups[1].Length switch { <= 4 => "number " + Card(m.Groups[1].Value), <= 8 => "number " + Digits(m.Groups[1].Value), _ => "" });
        s = Regex.Replace(s, @"\be\.\s?g\.", "for example,", Any);
        s = Regex.Replace(s, @"\bi\.\s?e\.", "that is,", Any);
        s = Regex.Replace(s, @"\betc\.", "etcetera", Any);
        s = Regex.Replace(s, @"\bvs\.?\b", "versus", Any);
        // dates and times before the plain numbers, which would read 2026-10-13 as three of them
        s = Regex.Replace(s, @"\b(\d{4})-(\d{1,2})-(\d{1,2})\b", m => Date(Int(m.Groups[1]), Int(m.Groups[2]), Int(m.Groups[3]), m.Value));
        s = Regex.Replace(s, @"\b(\d{1,2})/(\d{1,2})/(\d{2,4})\b", m =>
        {
            int y = Int(m.Groups[3]);
            return Date(y < 100 ? y + (y < 50 ? 2000 : 1900) : y, Int(m.Groups[1]), Int(m.Groups[2]), m.Value);
        });
        s = Regex.Replace(s, @"\b(" + string.Join('|', Months) + @")\s+(\d{1,2}),?\s+(\d{4})\b",
            m => $"{m.Groups[1].Value} {Ordinal((ulong)Int(m.Groups[2]))}, {Year(Int(m.Groups[3]))}", Any);
        string before = s;
        s = Regex.Replace(s, @"\b(\d{1,2}):(\d{2})(?:\s*([ap]\.?m\.?))?", m =>
        {
            int h = Int(m.Groups[1]), mi = Int(m.Groups[2]);
            if (h > 23 || mi > 59) return m.Value;
            string half = m.Groups[3].Value.ToLowerInvariant(), suffix = "";
            if (half.Length > 0) suffix = half[0] == 'a' ? " AM" : " PM";
            else if (h == 0) { h = 12; suffix = " AM"; }
            string hour = Cardinal((ulong)(h <= 12 || suffix.Length == 0 ? h : h - 12));
            string said = mi == 0 ? hour + (suffix.Length == 0 ? " o'clock" : "") : mi < 10 ? $"{hour} oh {Ones[mi]}" : $"{hour} {Cardinal((ulong)mi)}";
            return KeepStop(m, before, said + suffix);
        }, Any);
        string timed = s;
        s = Regex.Replace(s, @"\b(\d{1,2})\s*([ap])\.?m\.?(?![a-z])", m =>
            Int(m.Groups[1]) is >= 1 and <= 12 ? KeepStop(m, timed, $"{Card(m.Groups[1].Value)} {(m.Groups[2].Value is "a" or "A" ? "AM" : "PM")}") : m.Value, Any);
        s = Regex.Replace(s, @"\b(?:\+?1[-.\s]?)?(?:\(\d{3}\)|\d{3})[-.\s]\d{3}[-.\s]?\d{0,4}\b", m =>
        {
            string d = new(m.Value.Where(char.IsAsciiDigit).ToArray());
            if (d.Length is < 7 or > 11) return m.Value;
            var groups = new List<string>();
            int i = 0;
            if (d.Length == 11 && d[0] == '1') { groups.Add("one"); i = 1; }
            foreach (var (a, b) in new[] { (i, i + 3), (i + 3, i + 6), (i + 6, d.Length) }) if (a < d.Length) groups.Add(Digits(d[a..Math.Min(b, d.Length)]));
            return string.Join(", ", groups.Where(g => g.Length > 0));
        });
        s = Regex.Replace(s, @"\$\s?(\d[\d,]*(?:\.\d+)?)(?:\s?([KkMmBbTt])\b)?", m =>
        {
            string amount = m.Groups[1].Value.Replace(",", "").TrimEnd('.');
            int dot = amount.IndexOf('.');
            string whole = dot < 0 ? amount : amount[..dot], part = dot < 0 ? "" : amount[(dot + 1)..];
            if (m.Groups[2].Success) return $"{Card(whole)}{(part.Trim('0').Length > 0 ? " point " + Digits(part) : "")} {Magnitudes[char.ToLowerInvariant(m.Groups[2].Value[0])]} dollars";
            string dollars = $"{Card(whole)} dollar{(whole.TrimStart('0') == "1" ? "" : "s")}";
            int cents = part.Length == 0 ? 0 : int.Parse((part + "00")[..2], CultureInfo.InvariantCulture);
            return cents == 0 ? dollars : $"{dollars} and {Cardinal((ulong)cents)} cent{(cents == 1 ? "" : "s")}";
        });
        s = Regex.Replace(s, @"\b(\d+)\.(\d+)\.(\d+)\b", m => $"{Card(m.Groups[1].Value)} point {Card(m.Groups[2].Value)} point {Card(m.Groups[3].Value)}");
        s = Regex.Replace(s, @"\b(\d{1,3})/(\d{1,3})\b", m =>
        {
            int a = Int(m.Groups[1]), b = Int(m.Groups[2]);
            if (Fractions.TryGetValue((a, b), out var known)) return known;
            return b == 0 ? m.Value : $"{Cardinal((ulong)a)} {Ordinal((ulong)b)}{(a != 1 ? "s" : "")}";
        });
        s = Regex.Replace(s, @"\b(\d[\d,]*(?:\.\d+)?)\s*([KMBT])\b", m => $"{Decimal(m.Groups[1].Value)} {Magnitudes[char.ToLowerInvariant(m.Groups[2].Value[0])]}");
        s = Regex.Replace(s, @"\b(\d[\d,]*(?:\.\d+)?)\s?(" + string.Join('|', Units.Keys.OrderByDescending(k => k.Length)) + @")\b", m =>
        {
            string word = Units[m.Groups[2].Value.ToLowerInvariant()];
            return $"{Decimal(m.Groups[1].Value)} {(m.Groups[1].Value.Replace(",", "") is "1" or "1.0" ? word.TrimEnd('s') : word)}";
        }, Any);
        s = Regex.Replace(s, @"([-−]?[\d.]+)\s?°\s?([CF])\b", m =>
        {
            string raw = m.Groups[1].Value; bool below = raw[0] is '-' or '−';
            return $"{(below ? "minus " : "")}{Decimal(below ? raw[1..] : raw)} degrees {(m.Groups[2].Value == "C" ? "Celsius" : "Fahrenheit")}";
        });
        // "St. Paul" is Saint, "Paul St." is Street; one that ends the sentence keeps its stop
        s = Regex.Replace(s, @"\bSt\.\s+(?=[A-Z])", "Saint ");
        s = Regex.Replace(s, @"\bSt\.(?=\s*$)", "Street.");
        s = Regex.Replace(s, @"\bSt\.(?=\s*[""'\)])", "Street.");
        s = Regex.Replace(s, @"\bSt\.(?!\s+[A-Z])", "Street");
        s = Regex.Replace(s, @"\bAve\.", "Avenue");
        s = Regex.Replace(s, @"\bRd\.", "Road");
        s = Regex.Replace(s, @"\bBlvd\.", "Boulevard");
        s = Regex.Replace(s, @"\bNo\.\s*(?=\d)", "number ");
        s = Regex.Replace(s, @"\bNos\.\s*(?=\d)", "numbers ");
        if (s.Contains('.'))
        {
            foreach (var (from, to) in Dotted) s = Regex.Replace(s, $@"\b{from}\.", to);
            foreach (var (from, to) in Shortened) { string whole = s; s = Regex.Replace(s, $@"\b{from}\.", m => m.Index + m.Length == whole.Length ? to + "." : to, Any); }
        }
        s = Regex.Replace(s, @"\b(?:(chapter|section|part|volume|book|act|phase|appendix|world war|type|class|figure|table|step|stage))\s+([IVX]{1,4})\b",
            m => Array.IndexOf(Roman, m.Groups[2].Value.ToLowerInvariant()) is > 0 and int n ? $"{m.Groups[1].Value} {Ones[n]}" : m.Value, Any);
        s = Regex.Replace(s, @"\b(\d+)(?:st|nd|rd|th)\b", m => OrdinalOf(m.Groups[1].Value), Any);
        s = Regex.Replace(s, @"\b(\d+)\s?[-–—]\s?(\d+)\b", m => $"{Card(m.Groups[1].Value)} to {Card(m.Groups[2].Value)}");
        foreach (var (from, to) in Symbols) s = s.Replace(from, to);
        s = Regex.Replace(s, @"(?<![\w.])[-−](\d)", "minus $1");
        s = Regex.Replace(s, @"\b\d[\d,]*(?:\.\d+)?\b", m =>
            // four digits written bare are usually a year; "1,234" never is
            m.Value.Length == 4 && m.Value.All(char.IsAsciiDigit) && int.Parse(m.Value, CultureInfo.InvariantCulture) is >= 1100 and <= 2099 and int y ? Year(y) : Decimal(m.Value));
        s = s.Replace(':', ',');
        s = Regex.Replace(s, @"[_*`^|\\/\[\]{}<>]", " ");
        s = Regex.Replace(s, @"\s+([.,!?;])", "$1");
        s = Regex.Replace(s, @"([.,!?;])(?=[^\s""',.!?;])", "$1 ");
        return Regex.Replace(s, @"\s{2,}", " ").Trim();
    }
}
