using System.Text;
using System.Text.RegularExpressions;

namespace Isola.Services.Voice;

/// <summary>
/// English words to the sounds the voice was trained on. The rules are misaki's (its en.py, Apache-2.0), which made
/// the text of its training: a hand-checked dictionary, then a larger one, with endings (-s, -ed, -ing) and stress
/// worked out from the word they're on; then the CMU dictionary, best with names; then eSpeak for a word none of them
/// has. misaki asks a language model of its own what part of speech each word is, a hundred megabytes for the few
/// hundred words it matters to ("record", "live"): here the words around it say.
/// </summary>
internal sealed class EnglishSounds
{
    readonly WordList gold, silver, names;
    readonly Func<string, string> otherwise;
    const char Primary = 'ˈ', Secondary = 'ˌ';
    const string Vowels = "AIOQWYaiuæɑɒɔəɛɜɪʊʌᵻ", Consonants = "bdfhjklmnpstvwzðŋɡɹɾʃʒʤʧθ", Stops = ";:,.!?—…", Marks = ";:,.!?—…\"“”", Taus = "AIOWYiuæɑəɛɪɹʊʌ", Junk = "',-._‘’/";

    /// <param name="otherwise">A word in none of the dictionaries, said by its spelling.</param>
    public EnglishSounds(string goldFile, string silverFile, string namesFile, Func<string, string> otherwise)
    {
        gold = new(goldFile); silver = new(silverFile); names = new(namesFile); this.otherwise = otherwise;
    }

    // ---- the text in pieces ----
    sealed class Token
    {
        public string Text = "", Tag = "NN", Said;   // Said: its sounds, once known
        public bool Head = true, Space, Gap;         // Gap: a space goes before it inside its word ("AA 1234")
    }

    // a word's own parts: "iPhone" is i + Phone, "well-known" three, "AA1234" two
    static readonly Regex Parts = new(@"^['‘’]+|\p{Lu}(?=\p{Lu}\p{Ll})|(?:^-)?(?:\d?[,.]?\d)+|[-_]+|['‘’]{2,}|\p{L}*?(?:['‘’]\p{L})*?\p{Ll}(?=\p{Lu})|\p{L}+(?:['‘’]\p{L})*|[^-_\p{L}'‘’\d]|['‘’]+$", RegexOptions.CultureInvariant);

    /// <summary>The words of a text, each one a list of its parts, punctuation at its ends as pieces of their own.</summary>
    static List<List<Token>> Split(string text)
    {
        var words = new List<List<Token>>();
        foreach (var chunk in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int from = 0, to = chunk.Length;
            var after = new List<Token>();
            while (from < to && Outer(chunk[from]) && !(chunk[from] == '\'' && to - from > 1 && char.IsLetter(chunk[from + 1]))) { words.Add(new() { Mark(chunk[from], true) }); from++; }
            while (to > from && (Outer(chunk[to - 1]) || chunk[to - 1] == '\'' && !(to - from > 2 && chunk[to - 2] == 's')))
            {
                // "U.S." and "a.m." keep the stop that's part of them
                if (chunk[to - 1] == '.' && Initials(chunk[from..to])) break;
                after.Insert(0, Mark(chunk[to - 1], false)); to--;
            }
            if (to > from)
            {
                var word = new List<Token>();
                foreach (Match m in Parts.Matches(chunk[from..to])) if (m.Length > 0) word.Add(new Token { Text = m.Value, Head = word.Count == 0 });
                if (word.Count > 0) words.Add(word);
            }
            words.AddRange(after.Select(a => new List<Token> { a }));
            if (words.Count > 0) words[^1][^1].Space = true;
        }
        return words;
    }
    static bool Outer(char c) => c is not '\'' and not '-' && !char.IsLetterOrDigit(c);
    static bool Initials(string s) => s.Length >= 4 && s.TrimEnd('.').Contains('.') && s.Split('.').All(p => p.Length < 3 && p.All(char.IsLetter));
    static Token Mark(char c, bool opening) => new() { Text = c.ToString(), Tag = ".", Said = c is '"' ? (opening ? "“" : "”") : c is '(' or ')' ? c.ToString() : Marks.Contains(c) ? c.ToString() : "" };

    // ---- what kind of word it is, from its neighbors ----
    static readonly HashSet<string> BeforeVerb = new("to will would can could should must may might shall do does did don't doesn't didn't won't can't cannot couldn't wouldn't shouldn't please let let's i you we they who i'll you'll we'll they'll it'll he'll she'll".Split(' '));
    static readonly HashSet<string> BeforeNoun = new("the a an this that these those my your his her its our their no any some each every another new in of for on with at from by per first last next latest daily weekly monthly's".Split(' '));
    static readonly HashSet<string> BeforeDone = new("has have had was were is are be been being got i've you've we've they've it's he's she's i'd you'd".Split(' '));
    static readonly HashSet<string> AfterOrder = new("the a an your this that these those my our it all now me us them more".Split(' '));

    static void Tag(List<List<Token>> words)
    {
        string At(int i) => i < 0 || i >= words.Count ? "" : string.Concat(words[i].Select(t => t.Text)).ToLowerInvariant();
        bool Stop(int i) => i < 0 || i >= words.Count || words[i][0].Tag == ".";
        for (int i = 0; i < words.Count; i++)
        {
            if (words[i][0].Tag == ".") continue;
            string prev = At(i - 1), next = At(i + 1), tag;
            if (Stop(i - 1)) tag = AfterOrder.Contains(next) ? "VB" : "";   // "Record the meeting", "Read more"
            else if (BeforeVerb.Contains(prev)) tag = "VB";
            else if (BeforeNoun.Contains(prev) || prev.EndsWith("'s") && !BeforeDone.Contains(prev)) tag = "NN";
            else if (BeforeDone.Contains(prev)) tag = "VBN";
            else tag = AfterOrder.Contains(next) ? "VB" : "";
            string own = At(i);
            if (own is "a" or "an" or "the") tag = "DT";
            else if (own is "in" or "by") tag = "IN";
            else if (own == "to") tag = "TO";
            else if (own == "i") tag = "PRP";
            else if (own == "am" && prev is not ("i" or "") && string.Concat(words[i].Select(t => t.Text)) == "AM") tag = "NNP";
            else if (own == "pm") tag = "NNP";
            foreach (var t in words[i]) t.Tag = tag;
        }
    }
    static string Family(string tag) => tag.StartsWith("VB") ? "VERB" : tag.StartsWith("NN") ? "NOUN" : tag;

    // ---- the dictionaries ----
    static string Lower(string s) => s.ToLowerInvariant();
    static string Capital(string s) => char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant();
    /// <summary>A word listed small counts for its capitalized form as well, and the other way around.</summary>
    static bool In(WordList l, string w) => l.Has(w) || Other(l, w) != null;
    static string Other(WordList l, string w)
    {
        if (w.Length < 2) return null;
        string low = Lower(w), cap = Capital(w);
        if (w == cap && w != low && l.Has(low)) return low;
        if (w == low && w != cap && l.Has(cap)) return cap;
        return null;
    }
    static string From(WordList l, string w, ReadOnlySpan<string> kinds, out bool spell)
    {
        spell = false;
        return l.Has(w) ? l.Say(w, kinds, out spell) : Other(l, w) is { } o ? l.Say(o, kinds, out spell) : null;
    }

    static bool Plain(string w) => w.All(c => char.IsAsciiLetter(c) || c is '\'' or '-');
    bool Known(string w) => In(gold, w) || In(silver, w) || (w.Length > 0 && w.All(char.IsAsciiLetter) && (w.Length == 1 || w == w.ToUpperInvariant() && In(gold, Lower(w)) || w[1..] == w[1..].ToUpperInvariant()));

    /// <summary>Letter by letter, the last one stressed: USB, FBI.</summary>
    string Spelled(string w)
    {
        var b = new StringBuilder();
        foreach (char c in w)
        {
            if (!char.IsLetter(c)) continue;
            if (From(gold, char.ToUpperInvariant(c).ToString(), default, out _) is not { } s) return null;
            b.Append(s);
        }
        string all = Stress(b.ToString(), 0);
        int last = all?.LastIndexOf(Secondary) ?? -1;
        return last < 0 ? all : all[..last] + Primary + all[(last + 1)..];
    }

    string Look(string w, string tag, double? stress, bool? vowelNext)
    {
        bool name = false;
        if (w == w.ToUpperInvariant() && !In(gold, w)) { w = Lower(w); name = tag == "NNP"; }
        string[] kinds = vowelNext == null ? new[] { "None", tag, Family(tag) } : new[] { tag, Family(tag) };
        string ps = From(gold, w, kinds, out bool spell);
        if (ps == null && !spell && !name) ps = From(silver, w, kinds, out spell);
        if (ps == null || name && !ps.Contains(Primary)) { if (Spelled(w) is { } s) return s; }
        return Stress(ps, stress);
    }

    /// <summary>Stress added, moved or taken off, as a word's place asks for it.</summary>
    static string Stress(string ps, double? stress)
    {
        if (ps == null || stress is not { } s) return ps;
        bool first = ps.Contains(Primary), second = ps.Contains(Secondary), sung = ps.Any(c => Vowels.Contains(c));
        if (s < -1) return ps.Replace("ˈ", "").Replace("ˌ", "");
        if (s == -1 || s is 0 or -0.5 && first) return ps.Replace("ˌ", "").Replace(Primary, Secondary);
        if (s is 0 or 0.5 or 1 && !first && !second) return sung ? Before(ps, Secondary) : ps;
        if (s >= 1 && !first && second) return ps.Replace(Secondary, Primary);
        if (s > 1 && !first && !second) return sung ? Before(ps, Primary) : ps;
        return ps;
    }
    /// <summary>The mark goes right before the first vowel.</summary>
    static string Before(string ps, char mark) { int i = 0; while (!Vowels.Contains(ps[i])) i++; return ps[..i] + mark + ps[i..]; }

    static string WithS(string stem) => string.IsNullOrEmpty(stem) ? null : "ptkfθ".Contains(stem[^1]) ? stem + "s" : "szʃʒʧʤ".Contains(stem[^1]) ? stem + "ᵻz" : stem + "z";
    static string WithEd(string stem) => string.IsNullOrEmpty(stem) ? null : "pkfθʃsʧ".Contains(stem[^1]) ? stem + "t" : stem[^1] == 'd' ? stem + "ᵻd" : stem[^1] != 't' ? stem + "d"
        : stem.Length < 2 ? stem + "ɪd" : Taus.Contains(stem[^2]) ? stem[..^1] + "ɾᵻd" : stem + "ᵻd";
    static string WithIng(string stem) => string.IsNullOrEmpty(stem) ? null : stem.Length > 1 && stem[^1] == 't' && Taus.Contains(stem[^2]) ? stem[..^1] + "ɾɪŋ" : stem + "ɪŋ";

    string EndingS(string w, string tag, double? stress, bool? vowel)
    {
        if (w.Length < 3 || !w.EndsWith('s')) return null;
        string stem = !w.EndsWith("ss") && Known(w[..^1]) ? w[..^1]
            : (w.EndsWith("'s") || w.Length > 4 && w.EndsWith("es") && !w.EndsWith("ies")) && Known(w[..^2]) ? w[..^2]
            : w.Length > 4 && w.EndsWith("ies") && Known(w[..^3] + "y") ? w[..^3] + "y" : null;
        return stem == null ? null : WithS(Look(stem, tag, stress, vowel));
    }
    string EndingEd(string w, string tag, double? stress, bool? vowel)
    {
        if (w.Length < 4 || !w.EndsWith('d')) return null;
        string stem = !w.EndsWith("dd") && Known(w[..^1]) ? w[..^1] : w.Length > 4 && w.EndsWith("ed") && !w.EndsWith("eed") && Known(w[..^2]) ? w[..^2] : null;
        return stem == null ? null : WithEd(Look(stem, tag, stress, vowel));
    }
    static readonly Regex Doubled = new(@"([bcdgklmnprstvxz])\1ing$|cking$", RegexOptions.CultureInvariant);
    string EndingIng(string w, string tag, double? stress, bool? vowel)
    {
        if (w.Length < 5 || !w.EndsWith("ing")) return null;
        string stem = w.Length > 5 && Known(w[..^3]) ? w[..^3] : Known(w[..^3] + "e") ? w[..^3] + "e" : w.Length > 5 && Doubled.IsMatch(w) && Known(w[..^4]) ? w[..^4] : null;
        return stem == null ? null : WithIng(Look(stem, tag, stress, vowel));
    }

    /// <summary>The little words whose sound depends on what follows.</summary>
    string Special(string w, string tag, double? stress, bool? vowel, bool toNext)
    {
        string low = Lower(w);
        if (w is "%" or "&" or "+" or "@") return Look(w switch { "%" => "percent", "&" => "and", "+" => "plus", _ => "at" }, "", null, vowel);
        if (w.Trim('.').Contains('.') && w.Replace(".", "").All(char.IsLetter) && w.Split('.').Max(p => p.Length) < 3) return Spelled(w);
        switch (low)
        {
            case "a": return tag == "DT" ? "ɐ" : "ˈA";
            case "am": return tag.StartsWith("NN") ? Spelled(w) : vowel == null || w != "am" || stress > 0 ? From(gold, "am", default, out _) : "ɐm";
            case "an" when w != "AN" || !tag.StartsWith("NN"): return "ɐn";
            case "i" when w == "I" && tag == "PRP": return "ˌI";
            case "to" when w != "TO" || tag is "TO" or "IN": return vowel switch { null => From(gold, "to", default, out _), false => "tə", _ => "tʊ" };
            case "in" when w != "IN" || tag != "NNP": return (vowel == null || tag != "IN" ? "ˈ" : "") + "ɪn";
            case "the" when w != "THE" || tag == "DT": return vowel == true ? "ði" : "ðə";
            case "used": return From(gold, "used", toNext ? new[] { "VBD" } : default, out _);
        }
        return null;
    }

    string Word(string w, string tag, double? stress, bool? vowel, bool toNext)
    {
        if (Special(w, tag, stress, vowel, toNext) is { } s) return s;
        string low = Lower(w);
        if (w.Length > 1 && w != low && w.Replace("'", "").All(char.IsLetter) && (tag != "NNP" || w.Length > 7) && !In(gold, w) && !In(silver, w)
            && (w == w.ToUpperInvariant() || w[1..] == Lower(w[1..]))
            && (In(gold, low) || In(silver, low) || (EndingS(low, tag, stress, vowel) ?? EndingEd(low, tag, stress, vowel) ?? EndingIng(low, tag, stress, vowel)) != null)) w = low;
        if (Known(w)) return Look(w, tag, stress, vowel);
        if (w.EndsWith("s'") && Known(w[..^2] + "'s")) return Look(w[..^2] + "'s", tag, stress, vowel);
        if (w.EndsWith('\'') && Known(w[..^1])) return Look(w[..^1], tag, stress, vowel);
        return EndingS(w, tag, stress, vowel) ?? EndingEd(w, tag, stress, vowel) ?? EndingIng(w, tag, stress ?? 0.5, vowel);
    }

    /// <summary>What digits are left once the text is spelled out: part of a name ("RTX5080", "B2").</summary>
    string Number(string w)
    {
        string n = w.Trim('-', ',', '.').Replace(",", "");
        if (n.Length == 0 || !n.All(c => char.IsAsciiDigit(c) || c == '.')) return null;
        string Of(string words) => string.Join(' ', words.Split(new[] { ' ', '-', ',' }, StringSplitOptions.RemoveEmptyEntries).Where(x => x != "and").Select(x => Look(x, "", x == "point" ? -2 : null, null)));
        string Each(string d) => string.Join(' ', d.Select(c => Of(SpokenText.Cardinal((ulong)(c - '0')))));
        return string.Join(' ', n.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(d =>
            d[0] == '0' || d.Length > 3 ? Each(d) : d.Length == 3 && !d.EndsWith("00")
                ? d[1] == '0' ? $"{Each(d[..1])} {Look("O", "", -2, null)} {Each(d[2..])}" : $"{Each(d[..1])} {Of(SpokenText.Cardinal(ulong.Parse(d[1..])))}"
                : Of(SpokenText.Cardinal(ulong.Parse(d)))));
    }

    string Lexicon(string text, string tag, bool? vowel, bool toNext)
    {
        string w = text.Replace('‘', '\'').Replace('’', '\'');
        double? stress = w == Lower(w) ? null : w == w.ToUpperInvariant() ? 2 : 0.5;
        return Word(w, tag, stress, vowel, toNext) ?? Number(w);
    }

    static readonly Dictionary<char, string> Folded = new() { ['ø'] = "o", ['Ø'] = "O", ['ß'] = "ss", ['æ'] = "ae", ['Æ'] = "AE", ['œ'] = "oe", ['Œ'] = "OE", ['ł'] = "l", ['Ł'] = "L", ['đ'] = "d", ['Đ'] = "D" };

    /// <summary>A name or a made-up word: the CMU dictionary, else by its spelling. Accents don't stop it ("café", "Søren").</summary>
    string Fallback(string text)
    {
        var plain = new StringBuilder();
        foreach (char c in Forms.Apart(string.Concat(text.Select(c => Folded.TryGetValue(c, out var f) ? f : c.ToString()))))
            if (char.IsAsciiLetterOrDigit(c) || c is '\'' or '-' or '.') plain.Append(c);
        var said = new List<string>();
        foreach (Match m in Regex.Matches(plain.ToString(), @"\d+|[A-Za-z'\-.]+"))
        {
            if (char.IsAsciiDigit(m.Value[0])) { said.Add(Number(m.Value)); continue; }
            string w = m.Value.Trim('\'', '-', '.');
            if (w.Length > 0) said.Add(Name(w) ?? (w.Contains('-') ? string.Join(' ', w.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(p => Name(p) ?? otherwise(p))) : otherwise(w)));
        }
        return said.Count == 0 ? null : string.Join(' ', said.Where(x => !string.IsNullOrEmpty(x)));
    }
    string Name(string w)
    {
        string low = Lower(w);
        return names.Say(low, default, out _) ?? (low.EndsWith("'s") ? WithS(names.Say(low[..^2], default, out _)) : null);
    }

    /// <summary>A sentence's sounds, in the voice's own alphabet, its punctuation in place.</summary>
    public string Say(string normalized)
    {
        var words = Split(normalized);
        Tag(words);
        bool? vowel = null; bool toNext = false;   // what the next word begins with: "the apple", "used to"
        for (int i = words.Count - 1; i >= 0; i--)
        {
            var w = words[i];
            if (w[0].Tag != ".") Pronounce(w, vowel, toNext);
            string ps = string.Concat(w.Select(t => t.Said));
            foreach (char c in ps) { if (Stops.Contains(c)) { vowel = null; break; } if (Vowels.Contains(c)) { vowel = true; break; } if (Consonants.Contains(c)) { vowel = false; break; } }
            toNext = Lower(w[0].Text) == "to" && w.Count == 1;
        }
        var o = new StringBuilder();
        foreach (var w in words) foreach (var t in w)
        {
            if (t.Gap && o.Length > 0 && o[^1] != ' ' && !string.IsNullOrEmpty(t.Said)) o.Append(' ');
            o.Append(t.Said);
            if (t.Space) o.Append(' ');
        }
        // the American t between vowels ("later") and the glottal one have letters of their own in the voice's alphabet
        return Regex.Replace(o.ToString(), " {2,}", " ").Trim().Replace('ɾ', 'T').Replace('ʔ', 't');
    }

    /// <summary>One word of one or more parts: the longest run of parts a dictionary knows, from its end back; if any part can't be said, the whole word by its spelling.</summary>
    void Pronounce(List<Token> w, bool? vowel, bool toNext)
    {
        int left = 0, right = w.Count;
        while (left < right)
        {
            string text = string.Concat(w.GetRange(left, right - left).Select(t => t.Text));
            string ps = w.GetRange(left, right - left).All(t => t.Said == null) ? Lexicon(text, w[left].Tag, vowel, toNext) : null;
            if (ps != null)
            {
                w[left].Said = ps;
                for (int k = left + 1; k < right; k++) w[k].Said = "";
                foreach (char c in ps) { if (Vowels.Contains(c)) { vowel = true; break; } if (Consonants.Contains(c)) { vowel = false; break; } }
                right = left; left = 0;
            }
            else if (left + 1 < right) left++;
            else
            {
                right--;
                if (w[right].Text.All(c => Junk.Contains(c))) w[right].Said = "";
                else
                {
                    w[0].Said = Fallback(string.Concat(w.Select(t => t.Text))) ?? "";
                    for (int k = 1; k < w.Count; k++) w[k].Said = "";
                    return;
                }
                left = 0;
            }
        }
        if (w.Count < 2) return;
        // two parts of different kinds are said apart ("AA 1234"); the lighter parts of one word give up their stress
        var kinds = w.SelectMany(t => t.Text).Where(c => !Junk.Contains(c)).Select(c => char.IsLetter(c) ? 0 : char.IsAsciiDigit(c) ? 1 : 2).Distinct().Count();
        if (kinds > 1 || w.Any(t => t.Text.Contains('/'))) { for (int i = 1; i < w.Count; i++) w[i].Gap = true; return; }
        static int Weight(string ps) => ps.Sum(c => "AIOQWYʤʧ".Contains(c) ? 2 : 1);
        var heard = w.Select((t, i) => (first: t.Said.Contains(Primary), weight: Weight(t.Said), i)).Where(x => w[x.i].Said.Length > 0).ToList();
        if (heard.Count == 2 && w[heard[0].i].Text.Length == 1) { w[heard[1].i].Said = Stress(w[heard[1].i].Said, -0.5); return; }
        if (heard.Count < 2 || heard.Count(x => x.first) <= (heard.Count + 1) / 2) return;
        foreach (var x in heard.OrderBy(x => x.first).ThenBy(x => x.weight).ThenBy(x => x.i).Take(heard.Count / 2)) w[x.i].Said = Stress(w[x.i].Said, -0.5);
    }
}
