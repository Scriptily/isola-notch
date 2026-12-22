using Isola.App;

namespace Isola.Services;

public sealed class SearchResult
{
    public string Name = "", Folder = "";
    /// <summary>A display name when the file name isn't one (Store apps: Name is their app id).</summary>
    public string Title;
    public bool IsFolder, IsApp;
    public long Size = -1;
    public DateTime Modified;
    public double Score;
    /// <summary>How well the name alone matches the query (see <see cref="SearchRank.NameMatch"/>).</summary>
    public double Match;
    public SearchResult Copy() => (SearchResult)MemberwiseClone();
    public string FullPath => IsFolder && Folder.Length == 0 ? Name : Path.Combine(Folder, Name);
    public string Display => Title ?? (IsApp && Name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Name[..^4] : Name);
}

/// <summary>
/// How well a result's name matches what was typed, and its place in the list. Used to rank Isola's own index of
/// apps and folders (it began as the ranking for Everything's answers, which Isola no longer uses).
/// </summary>
public static class SearchRank
{
    /// <summary>A match at least this good is a real one: an app leads the list only with one.</summary>
    public const double Strong = 55;

    /// <summary>
    /// How well a name matches what was typed: the whole name 100, its start 80 (closer to the whole name, a little
    /// more), a word's start 65, every typed word starting a word 60, a word's first letters ("tm" Task Manager,
    /// "vsc" Visual Studio Code) 58, each typed word's letters in order inside a word of its own ("ms store",
    /// "vs code") 55, the letters anywhere inside 25 (three or more: "ps" inside "apps" is noise), else 0.
    /// The last three that don't need the letters side by side are for apps only: few, and what's typed for them.
    /// </summary>
    public static double NameMatch(string name, string q, bool loose)
    {
        if (string.IsNullOrEmpty(name) || string.IsNullOrWhiteSpace(q)) return 0;
        name = Letters.Bare(name); q = Letters.Bare(q);   // "resume" finds "Résumé"
        string n = name.ToLowerInvariant(), s = q.Trim().ToLowerInvariant();
        if (n == s) return 100;
        if (n.StartsWith(s, StringComparison.Ordinal)) return 80 - Math.Min(8, (n.Length - s.Length) * 0.4);
        var words = Words(name);
        var typed = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (typed.Length == 1 && words.Any(w => w.StartsWith(s, StringComparison.Ordinal))) return 65;
        if (typed.Length > 1 && typed.All(t => words.Any(w => w.StartsWith(t, StringComparison.Ordinal)))) return 60;
        if (loose)
        {
            if (typed.Length == 1 && s.Length >= 2 && s.All(char.IsLetterOrDigit))
            {
                string initials = string.Concat(words.Select(w => w[0]));
                if (initials.Contains(s, StringComparison.Ordinal)) return 58;
            }
            if (typed.Length > 1 && Each(typed, words)) return 55;
        }
        if (s.Length >= 3 && n.Contains(s, StringComparison.Ordinal)) return 25;
        return loose && typed.Length == 1 && words.Any(w => Mistyped(w, s)) ? Typo : 0;
    }

    /// <summary>A name that matches but for one wrong letter: offered only when nothing matches as typed.</summary>
    public const double Typo = 20;

    /// <summary>
    /// The start of a word with one letter wrong, missing, extra or swapped with the next ("notepda", "chorme",
    /// "spotfy"). Five letters or more, the first one right: shorter words are too often another word.
    /// </summary>
    internal static bool Mistyped(string word, string typed)
    {
        if (typed.Length < 5 || word.Length < 4 || word[0] != typed[0]) return false;
        int i = 0;
        while (i < typed.Length && i < word.Length && typed[i] == word[i]) i++;
        bool Rest(int t, int w) => word.AsSpan(Math.Min(w, word.Length)).StartsWith(typed.AsSpan(Math.Min(t, typed.Length)));
        return Rest(i + 1, i) || Rest(i, i + 1) || Rest(i + 1, i + 1)
            || i + 1 < typed.Length && i + 1 < word.Length && typed[i] == word[i + 1] && typed[i + 1] == word[i] && Rest(i + 2, i + 2);
    }

    /// <summary>A name's words: split at spaces and punctuation, and where a capital follows a small letter (PowerShell, VSCodium).</summary>
    internal static List<string> Words(string name)
    {
        var words = new List<string>();
        var w = new System.Text.StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            char ch = name[i];
            bool split = !char.IsLetterOrDigit(ch) || (i > 0 && char.IsUpper(ch) && char.IsLower(name[i - 1]));
            if (split && w.Length > 0) { words.Add(w.ToString()); w.Clear(); }
            if (char.IsLetterOrDigit(ch)) w.Append(char.ToLowerInvariant(ch));
        }
        if (w.Length > 0) words.Add(w.ToString());
        return words;
    }

    // every typed word in a word of its own: starting it, its other letters in order inside it ("ms" in "microsoft")
    static bool Each(string[] typed, List<string> words)
    {
        var used = new bool[words.Count];
        foreach (var t in typed)
        {
            int found = -1;
            for (int k = 0; k < words.Count && found < 0; k++)
            {
                if (used[k] || words[k][0] != t[0]) continue;
                int at = 0;
                foreach (char ch in t) { at = words[k].IndexOf(ch, at); if (at < 0) break; at++; }
                if (at > 0) found = k;
            }
            if (found < 0) return false;
            used[found] = true;
        }
        return true;
    }

    internal static double Rank(SearchResult r, string q)
    {
        double m = NameMatch(r.Title ?? Path.GetFileNameWithoutExtension(r.Name), q, r.IsApp);
        r.Match = m;
        double s = m;
        // an app ahead of files only when its name really matches: "word" put 1Password (the letters inside it)
        // above files whose names start with "word"
        if (r.IsApp && m >= Strong) s += 45;
        if (r.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s += 10;
        double days = (DateTime.Now - r.Modified).TotalDays;
        if (days >= 0) s += Math.Max(0, 15 - Math.Log2(1 + days) * 2.5);
        string folder = r.Folder.ToLowerInvariant();
        if (folder.Contains("\\windows\\winsxs") || folder.Contains("\\$recycle.bin") || folder.Contains("\\appdata\\local\\temp") || folder.Contains("\\node_modules\\") || folder.Contains("\\.git\\")) s -= 40;
        s -= Math.Min(10, r.FullPath.Length / 30.0);
        return s;
    }
}
