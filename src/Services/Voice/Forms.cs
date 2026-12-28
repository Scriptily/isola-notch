using Isola.Native;

namespace Isola.Services.Voice;

/// <summary>Unicode's normal forms from Windows itself: .NET's own do nothing in a program built without its language data, as Isola is.</summary>
internal static unsafe class Forms
{
    /// <summary>Accents apart from their letters, and look-alikes (full-width letters, ligatures) as plain ones.</summary>
    public static string Apart(string s) => Of(s, 6);
    /// <summary>The same, with accents and letters together.</summary>
    public static string Together(string s) => Of(s, 5);

    static string Of(string s, int form)
    {
        if (string.IsNullOrEmpty(s) || s.All(char.IsAscii)) return s;
        fixed (char* p = s)
        {
            int n = Win32.NormalizeString(form, p, s.Length, null, 0);
            if (n <= 0) return s;
            var buf = new char[n];
            fixed (char* b = buf) n = Win32.NormalizeString(form, p, s.Length, b, buf.Length);
            return n > 0 ? new string(buf, 0, n) : s;   // broken text (half of an emoji): as it came
        }
    }
}
