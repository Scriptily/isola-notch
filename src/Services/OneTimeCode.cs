using System.Text.RegularExpressions;

namespace Isola.Services;

/// <summary>
/// Finds a one-time code (a sign-in or verification code) in a notification,
/// the way Windows' own notifications offer to copy one. While the island
/// shows notifications, Windows' banners (and their Copy button) are off, so
/// the island offers it instead.
///
/// It looks for 4 to 8 digits (also "123 456", "123-456" and "G-123456") close to
/// words about a code (in English and a few more languages), or right after a
/// colon ("Delivery code: 3036"). A number far from those words isn't one: "could you
/// provide an access code" in a message with an order number in it offered to copy
/// a number that had nothing to do with it. It leaves alone what only looks like one:
/// amounts, phone numbers, order numbers, times, dates, years and percentages.
/// </summary>
public static partial class OneTimeCode
{
    // the message has to be about a code, or any number would do
    [GeneratedRegex(@"\b(code|codes|otp|passcode|pass code|password|verification|verify|one[- ]time|2fa|two[- ]factor|2-step|security|log ?in|sign[- ]?in|pin|authenticat\w*|confirm\w*|token)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TalkLatin();

    // the same in other languages and scripts, where \b doesn't always fit
    [GeneratedRegex(@"(código|codigo|kod|kode|код|пароль|验证码|驗證碼|コード|認証)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TalkOther();

    static IEnumerable<Match> Talk(string text) => TalkLatin().Matches(text).Concat(TalkOther().Matches(text));

    /// <summary>How close to the words about a code it has to be (in characters).</summary>
    internal const int Near = 40;

    // the code itself: digits, alone (not part of a longer number, a decimal, a
    // time, a date, or a spaced-out run of digits like a phone number)
    [GeneratedRegex(@"(?<![\w$€£¥#+.,:/\\-])(?<!\d[ -])(?:[A-Z]{1,3}-)?(?<code>\d{4,8}|\d{3}[ -]\d{3}|\d{4}[ -]\d{4})(?![\w%$€£,/:]|\.\d|-\d|[ -]\d)", RegexOptions.CultureInvariant)]
    private static partial Regex Candidate();

    // words right before a number that make it something else
    [GeneratedRegex(@"(order|invoice|ticket|tracking|account|acct|ref(erence)?|case|room|flight|booking|po|no\.?|number|#|total|amount|balance|pay|paid|price|cost|usd|sar|aed|eur|gbp|rs|sr|ext|call|phone|tel|mobile)\W*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Before();

    // words right after a number that make it something else
    [GeneratedRegex(@"^\W*(usd|sar|aed|eur|gbp|dollars?|riyals?|points?|steps?|km|mi|kg|mb|gb|items?|followers?|likes?|views?|am|pm)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex After();

    /// <summary>The code to copy (digits only), or null when there's none.</summary>
    public static string Find(string title, string body)
    {
        // "<#>" opens texts meant for Android's automatic code reading; its "#" made the code read as an order number
        string text = $"{title} \n {body}".Replace("<#>", " ");
        if (string.IsNullOrWhiteSpace(text)) return null;
        bool talks = Talk(text).Any();
        string best = null; int bestScore = int.MinValue;
        foreach (Match m in Candidate().Matches(text))
        {
            string digits = new string(m.Groups["code"].Value.Where(char.IsDigit).ToArray());
            string before = text[..m.Index], after = text[(m.Index + m.Length)..];
            if (Before().IsMatch(before.TrimEnd().Length > 24 ? before.TrimEnd()[^24..] : before.TrimEnd())) continue;
            if (After().IsMatch(after)) continue;
            // right after a colon ("Code: 4821", "Delivery code: 3036"), or close to the words about a code
            bool colon = Regex.IsMatch(before, @"[:：]\s*(?:[A-Z]{1,3}-)?$");
            int dist = talks ? Distance(text, m.Index) : int.MaxValue;
            // "OTP for your purchase of USD 125.00 at STORE is 482913": a bank's text names the code, then what it's
            // for, then the code; introduced by "is" (or "use", "enter") it may sit twice as far from the word
            bool lead = Regex.IsMatch(before, @"\b(is|was|use|enter)\s*$", RegexOptions.IgnoreCase);
            if (!colon && dist > (lead ? 2 * Near : Near)) continue;
            // a year is a year unless it's plainly the code: "code: 2024", or first in the text the way iPhone
            // texts put it, "1938 is your OTP" (which was dropped as a year)
            if (digits.Length == 4 && digits is ['1' or '2', '0' or '9', _, _] && !Regex.IsMatch(before, @"(code|otp|pin|passcode)(\s+(is|was))?\W{0,3}$", RegexOptions.IgnoreCase)
                && !Regex.IsMatch(after, @"^\s+(is|was)\s+(your|the|a)\s+([\w-]+\s+){0,3}?(code|otp|pin|passcode|password)\b", RegexOptions.IgnoreCase)) continue;
            // nearest to the talk of a code wins; six digits is the usual length
            int score = -(talks ? Math.Min(dist, 1000) : 0) + (colon ? 25 : 0) + (digits.Length == 6 ? 30 : 0) + (digits.Length is >= 5 and <= 8 ? 10 : 0);
            if (score > bestScore) { bestScore = score; best = digits; }
        }
        return best;
    }

    static int Distance(string text, int at)
    {
        int best = int.MaxValue;
        foreach (Match t in Talk(text)) best = Math.Min(best, Math.Min(Math.Abs(t.Index - at), Math.Abs(t.Index + t.Length - at)));
        return best == int.MaxValue ? 1000 : best;
    }

    /// <summary>"123 456" for six digits (easier to read back), the code as is otherwise.</summary>
    public static string Pretty(string code) => code is { Length: 6 } ? code[..3] + " " + code[3..] : code is { Length: 8 } ? code[..4] + " " + code[4..] : code;
}
