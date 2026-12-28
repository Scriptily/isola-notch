using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Isola.Services.Voice;

/// <summary>
/// eSpeak NG's reading of a text as phonemes (its own voice is never used), turned into the alphabet the voice was
/// trained on. For the languages other than English, and an English word no dictionary has. The conversions are
/// misaki's and phonemizer's (Apache-2.0 and GPL-3.0), which prepared the voice's training text.
/// </summary>
internal sealed unsafe class Espeak
{
    readonly delegate* unmanaged<byte*, int> setVoice;
    readonly delegate* unmanaged<byte**, int, int, byte*> toPhonemes;
    string current;

    /// <summary>Each language as eSpeak's files name it.</summary>
    internal static readonly Dictionary<string, string> Voices = new()
    {
        ["en"] = "gmw/en-US", ["de"] = "gmw/de", ["es"] = "roa/es", ["it"] = "roa/it", ["pt"] = "roa/pt-BR", ["ru"] = "zle/ru", ["hi"] = "inc/hi", ["fr"] = "roa/fr",
    };

    /// <param name="folder">Holds espeak-ng.dll and its espeak-ng-data.</param>
    public Espeak(string folder)
    {
        nint lib = NativeLibrary.Load(Path.Combine(folder, "espeak-ng.dll"));
        var init = (delegate* unmanaged<int, int, byte*, int, int>)NativeLibrary.GetExport(lib, "espeak_Initialize");
        setVoice = (delegate* unmanaged<byte*, int>)NativeLibrary.GetExport(lib, "espeak_SetVoiceByName");
        toPhonemes = (delegate* unmanaged<byte**, int, int, byte*>)NativeLibrary.GetExport(lib, "espeak_TextToPhonemes");
        // eSpeak opens its files by a path in the system's code page: a user name in another alphabet doesn't survive
        // that, so it's given one relative to the folder it runs in
        string was = Environment.CurrentDirectory;
        Environment.CurrentDirectory = folder;
        fixed (byte* p = "espeak-ng-data\0"u8)
            if (init(2 /* no sound */, 0, p, 0x8000 /* never ends the program */) <= 0) throw new IOException("eSpeak couldn't read its data");
        _ = was;   // stays: eSpeak opens each language's file as it's first used
    }

    void Use(string language)
    {
        if (current == language) return;
        fixed (byte* p = Encoding.UTF8.GetBytes(Voices[language] + "\0"))
            if (setVoice(p) != 0) throw new IOException("eSpeak has no " + language);
        current = language;
    }

    /// <summary>eSpeak's IPA for a piece without punctuation, the parts of one sound tied with "^".</summary>
    string Raw(string text)
    {
        var said = new List<string>();
        fixed (byte* bytes = Encoding.UTF8.GetBytes(text + "\0"))
        {
            byte* p = bytes;
            while (p != null)
            {
                byte* o = toPhonemes(&p, 1 /* UTF-8 */, 0x02 | 1 << 7 | 0x361 << 8);
                if (o != null && *o != 0) said.Add(Marshal.PtrToStringUTF8((nint)o));
            }
        }
        string s = string.Join(' ', said).Trim().Replace('\n', ' ').Replace("  ", " ");
        s = Regex.Replace(s, "_+", "_").Replace("_ ", " ");
        return Regex.Replace(s, @"\(.+?\)", "").Replace('͡', '^').Trim();   // "(en)" where it changes language for a word
    }

    static readonly Regex Marks = new(@"(?:\s*[;:,.!?¡¿—…""«»“”(){}\[\]]+\s*)+", RegexOptions.CultureInvariant);

    static readonly (string from, string to)[] Letters =
    {
        ("a^ɪ", "I"), ("a^ʊ", "W"), ("d^z", "ʣ"), ("d^ʒ", "ʤ"), ("e^ɪ", "A"), ("o^ʊ", "O"), ("s^s", "S"), ("t^s", "ʦ"), ("t^ʃ", "ʧ"), ("ɔ^ɪ", "Y"), ("ə^ʊ", "Q"),
    };
    static readonly (string from, string to)[] Folded =
    {
        ("\u032a", ""), ("\u0329", ""), ("\u030d", ""), ("\u032f", ""), ("\u026d", "l"), ("\u026b", "l"), ("\u0275", "ø"), ("\u03b5", "ɛ"),
        ("{", ""), ("}", ""), ("[", ""), ("]", ""), ("¿", ""), ("¡", ""), ("\u202f", " "),
    };

    /// <summary>A text's sounds, its punctuation kept where it was: the voice pauses by it.</summary>
    public string Say(string language, string text)
    {
        Use(language);
        text = text.Replace('«', '“').Replace('»', '”').Replace('(', '«').Replace(')', '»');
        var o = new StringBuilder();
        int from = 0;
        foreach (Match m in Marks.Matches(text))
        {
            if (m.Index > from) o.Append(Raw(text[from..m.Index]));
            o.Append(m.Value);
            from = m.Index + m.Length;
        }
        if (from < text.Length) o.Append(Raw(text[from..]));
        string s = o.ToString().Trim();
        foreach (var (a, b) in Letters) s = s.Replace(a, b);
        s = s.Replace("^", "").Replace("-", "").Replace('«', '(').Replace('»', ')').Trim();
        foreach (var (a, b) in Folded) s = s.Replace(a, b);
        return s;
    }

    static readonly (string from, string to)[] English =
    {
        ("ʔˌn\u0329", "ʔn"), ("ʔn\u0329", "ʔn"), ("a^ɪ", "I"), ("a^ʊ", "W"), ("d^ʒ", "ʤ"), ("e^ɪ", "A"), ("t^ʃ", "ʧ"), ("ɔ^ɪ", "Y"), ("ə^l", "ᵊl"), ("ʲo", "jo"), ("ʲə", "jə"),
        ("e", "A"), ("ʲ", ""), ("ɚ", "əɹ"), ("r", "ɹ"), ("x", "k"), ("ç", "k"), ("ɐ", "ə"), ("ɬ", "l"), ("\u0303", ""),
    };

    /// <summary>One English word by its spelling, in the dictionaries' alphabet.</summary>
    public string Word(string word)
    {
        Use("en");
        string s = Raw(word);
        foreach (var (a, b) in English) s = s.Replace(a, b);
        s = Regex.Replace(s, @"(\S)\u0329", "ᵊ$1").Replace("\u0329", "");
        return s.Replace("o^ʊ", "O").Replace("ɜːɹ", "ɜɹ").Replace("ɜː", "ɜɹ").Replace("ɪə", "iə").Replace("ː", "").Replace("o", "ɔ").Replace("ɾ", "T").Replace("ʔ", "t").Replace("^", "");
    }
}
