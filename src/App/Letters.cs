using System.Globalization;

namespace Isola.App;

/// <summary>
/// Letters without their accents, so "resume" finds "Résumé" and "Zoe" is "Zoé", for the scripts that write them so
/// (Latin, Greek, Cyrillic, Hebrew, Arabic); others are left alone, where a mark makes another letter. Isola runs
/// without culture data (invariant globalization), where .NET's own ways of doing this quietly do nothing, so Windows
/// takes each letter apart, once.
/// </summary>
static class Letters
{
    // letters no accent comes off of, as people type them
    const string Odd = "øØłŁđĐıħĦ", OddBare = "oOlLdDihH";
    static readonly char[] low = Table(0x80, 0x900), high = Table(0x1E00, 0x2000);

    static bool Marked(char c) => c is >= '\u0080' and < '\u0900' or >= '\u1E00' and < '\u2000';

    static unsafe char[] Table(int from, int to)
    {
        var t = new char[to - from];
        char* buf = stackalloc char[16];
        for (int c = from; c < to; c++)
        {
            char ch = (char)c, bare = ch;
            int odd = Odd.IndexOf(ch);
            if (odd >= 0) bare = OddBare[odd];
            else if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) bare = '\0';
            else if (Native.Win32.NormalizeString(2 /* taken apart */, &ch, 1, buf, 16) > 1) bare = buf[0];
            t[c - from] = bare;
        }
        return t;
    }

    public static string Bare(string s)
    {
        if (string.IsNullOrEmpty(s)) return s ?? "";
        int i = 0;
        while (i < s.Length && !Marked(s[i])) i++;
        if (i == s.Length) return s;   // nearly every name: nothing to do, nothing made
        var b = new System.Text.StringBuilder(s.Length).Append(s, 0, i);
        for (; i < s.Length; i++)
        {
            char c = s[i];
            if (Marked(c)) c = c < '\u0900' ? low[c - 0x80] : high[c - 0x1E00];
            if (c != '\0') b.Append(c);
        }
        return b.ToString();
    }
}
