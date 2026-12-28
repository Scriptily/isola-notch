using System.Runtime.InteropServices;

namespace Isola.Services.Voice;

/// <summary>
/// Which of the chosen languages a text is in, or none of them. Its alphabet says most of it; between languages that
/// share one, their commonest words; then Windows' own language detection (part of every Windows since 7, on the PC),
/// which knows a hundred more languages but guesses at anything short. Unsure, the text is read: a name or two words
/// are no language in particular.
/// </summary>
internal static unsafe partial class TongueOf
{
    static readonly Dictionary<string, HashSet<string>> common = new()
    {
        ["en"] = Words("the a an and or of to in is are was were be been you your i my we our they it its this that with for on at from by not have has had will would can could do does did get got new now just what when where who how why all more one out up off if so but no yes please thanks thank hi hello ok okay see sent message messages photo photos video file files update updated updates available ready done finished complete completed failed download downloaded battery low connected disconnected meeting reminder today tomorrow tonight call missed order package delivered shipped arriving arrived invited shared liked commented mentioned replied joined started starting ended payment received sign login account security alert password expires unread email weather rain door open closed detected remaining minutes hours days running late lunch dinner home work"),
        ["de"] = Words("der die das und oder ist sind war ich du er sie es wir ihr mein dein ein eine einen einem einer nicht mit für auf von zu zum zur im am bei aus nach hat haben hast habe wird werden wurde kann noch nur schon neue neuer neues nachricht heute morgen gleich wie was wann wo wer bitte danke hallo guten kommt dich dir mir uns uhr minuten auch sich dass wenn"),
        ["es"] = Words("el la los las un una y o de del en es son está están estoy estás soy eres te tu tus me mi mis no con por para que qué cómo dónde cuándo ha han he hoy mañana nuevo nueva mensaje hola gracias ya se su sus lo al más pero muy envió llegará queda reunión en camino"),
        ["fr"] = Words("le la les un une et ou de du des en est sont suis es ai a as ont je tu il elle nous vous ils mon ma mes ton ta votre vos pas avec pour sur dans que qui quoi où quand comment ce cette ces au aux aujourd'hui demain nouveau nouvelle message bonjour merci ça va plus mais très envoyé arrive"),
        ["it"] = Words("il lo la gli le un una uno e o di del della dei in è sono sei siamo ho hai ha hanno ti mi ci si non con per che chi cosa come dove quando oggi domani nuovo nuova messaggio ciao grazie più ma molto inviato arriverà tra sto stai"),
        ["pt"] = Words("o a os as um uma e ou de do da dos das em no na é são está estão estou eu você meu minha seu sua não com por para que quem como onde quando hoje amanhã novo nova mensagem olá obrigado obrigada mais mas muito enviou chega tudo bem dez começa"),
    };
    static HashSet<string> Words(string s) => new(s.Split(' '), StringComparer.Ordinal);

    enum Script { None, Latin, Cyrillic, Devanagari, Other }
    static Script Of(char c) => !char.IsLetter(c) && c is not (>= '\u0900' and <= '\u097F') ? Script.None
        : c < '\u0250' || c is >= '\u1E00' and <= '\u1EFF' or >= '\uFF21' and <= '\uFF5A' ? Script.Latin
        : c is >= '\u0400' and <= '\u052F' ? Script.Cyrillic : c is >= '\u0900' and <= '\u097F' ? Script.Devanagari : Script.Other;

    /// <param name="chosen">The languages there's a voice for, the main one first.</param>
    public static string Pick(string text, IReadOnlyList<string> chosen) => Pick(text, chosen, Windows);

    internal static string Pick(string text, IReadOnlyList<string> chosen, Func<string, string[]> detect)
    {
        var n = new int[5];
        foreach (char c in text) n[(int)Of(c)]++;
        int letters = n[1] + n[2] + n[3] + n[4];
        if (letters == 0) return chosen[0];
        // a word or more in an alphabet nobody here reads: the whole isn't said, rather than with holes in it
        if (n[4] > 0 && n[4] * 5 >= letters) return null;
        if (n[3] * 4 >= letters) return chosen.Contains("hi") && !Else(text, "hi", detect) ? "hi" : null;
        if (n[2] * 4 >= letters)
            return chosen.Contains("ru") && text.IndexOfAny("іїєґўјљњћђџѓќІЇЄҐЎЈЉЊЋЂЏЃЌ".ToCharArray()) < 0 && !Else(text, "ru", detect) ? "ru" : null;
        // numbers and names of files say nothing about the language; nor does the "am" of a time, a German word
        var words = Half().Replace(text.ToLowerInvariant(), " ").Replace('’', '\'').Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !w.Any(c => char.IsDigit(c) || c is '_' or '/' or '\\' or '@') && w.TrimEnd('.', ',', ')').IndexOf('.') < 0)
            .Select(w => w.Trim('.', ',', '!', '?', ':', ';', '(', ')', '"', '“', '”', '«', '»', '¿', '¡', '-', '…', '\'')).Where(w => w.Length > 0).ToList();
        var mine = chosen.Where(common.ContainsKey).ToList();
        int Hits(string l) => words.Count(common[l].Contains);
        string best = mine.Count == 0 ? null : mine.MaxBy(Hits);
        int have = best == null ? 0 : Hits(best), other = common.Keys.Where(l => !mine.Contains(l)).Max(l => (int?)Hits(l)) ?? 0;
        bool shortOne = words.Count < 3 || words.Sum(w => w.Length) < 14;
        if (other >= have + 2 || other > have && !shortOne) return null;
        // several of its commonest words: settled. One could be chance ("no", "a", "me")
        if (have >= 2 || have == 1 && shortOne) return best;
        string fallback = best ?? (shortOne ? chosen[0] : null);
        if (shortOne || fallback == null) return fallback;
        var guess = detect(string.Join(' ', words)).Select(g => g.Split('-')[0]).ToArray();
        if (guess.Length == 0) return fallback;
        return mine.FirstOrDefault(l => l == guess[0]) ?? mine.FirstOrDefault(guess.Contains) ?? (have > 0 ? best : null);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\b\d[\d:.]*\s?[ap]\.?m\b\.?")] private static partial System.Text.RegularExpressions.Regex Half();

    /// <summary>Another language in the same alphabet (Bulgarian, Marathi), as far as Windows can tell from a longer text.</summary>
    static bool Else(string text, string language, Func<string, string[]> detect)
    {
        if (text.Count(char.IsLetter) < 20) return false;
        var g = detect(text);
        return g.Length > 0 && !g.Any(x => x.StartsWith(language));
    }

    // ---- Windows' language detection (Extended Linguistic Services) ----
    [StructLayout(LayoutKind.Sequential)] struct Options { public nint Size; public nint a, b, c, d, e, f, g; public Guid* Id; public uint Bits; }
    [StructLayout(LayoutKind.Sequential)] struct Range { public uint Start, End; public nint Text; public uint TextLength; public char* Data; public uint Bytes; }
    [StructLayout(LayoutKind.Sequential)] struct Bag { public nint Size; public Range* Ranges; public uint Count; public nint Service; public uint ServiceSize; public nint Caller; public uint CallerSize; public nint Context; }
    [LibraryImport("elscore.dll")] private static partial int MappingGetServices(Options* o, nint* services, uint* count);
    [LibraryImport("elscore.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int MappingRecognizeText(nint service, string text, uint length, uint at, nint options, Bag* bag);
    [LibraryImport("elscore.dll")] private static partial int MappingFreePropertyBag(Bag* bag);
    static nint service; static bool asked;
    static readonly object gate = new();

    /// <summary>The likeliest languages of a text, the first first; none when it can't tell.</summary>
    internal static string[] Windows(string text)
    {
        lock (gate) try
        {
            if (!asked)
            {
                asked = true;
                var id = new Guid("CF7E00B1-909B-4d95-A8F4-611F7C377702");
                var o = new Options { Size = sizeof(Options), Id = &id };
                nint s; uint n;
                if (MappingGetServices(&o, &s, &n) == 0 && n > 0) service = s;   // kept while Isola runs
            }
            if (service == 0) return Array.Empty<string>();
            var bag = new Bag { Size = sizeof(Bag) };
            if (MappingRecognizeText(service, text, (uint)text.Length, 0, 0, &bag) != 0) return Array.Empty<string>();
            try { return bag.Count == 0 ? Array.Empty<string>() : new string(bag.Ranges[0].Data, 0, (int)bag.Ranges[0].Bytes / 2).Split('\0', StringSplitOptions.RemoveEmptyEntries); }
            finally { MappingFreePropertyBag(&bag); }
        }
        catch { return Array.Empty<string>(); }
    }
}
