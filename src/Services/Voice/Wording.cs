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
    /// <param name="turn">Goes up by one each time: which of the ways to put it is used.</param>
    /// <param name="again">The same one wrote a moment ago.</param>
    /// <param name="plain">Its title is no sender's name, whatever the app (a calendar's reminder).</param>
    public static (VoiceInfo voice, string text) Of(string app, string title, string body, string read, IReadOnlyList<VoiceInfo> voices, int turn = 0, bool again = false, bool plain = false) =>
        Of(app, title, body, read, voices, TongueOf.Windows, turn, again, plain);

    internal static (VoiceInfo voice, string text) Of(string app, string title, string body, string read, IReadOnlyList<VoiceInfo> voices, Func<string, string[]> detect, int turn = 0, bool again = false, bool plain = false)
    {
        var main = voices[0];
        var languages = voices.Select(v => v.Language).ToList();
        app = Clean(app, main.Language); title = Clean(title, main.Language); body = Clean(body, main.Language);
        // a name in a language of its own is still a name; only its alphabet has to be one this voice reads
        string who = app.Length is > 0 and <= 40 && Sayable(app, main.Language) ? app : Voices.In(main.Language).AnApp;
        (VoiceInfo, string) Simply() => (main, string.Format(Way(Phrases.In(main.Language).Sent, turn), who));
        if (string.Equals(title, app, StringComparison.OrdinalIgnoreCase)) title = "";
        // rows of dots and marks: nothing to say
        if (!title.Any(char.IsLetterOrDigit)) title = "";
        if (!body.Any(char.IsLetterOrDigit)) body = "";
        // an email that has only its sender's address: who that is
        bool address = Mails().IsMatch(app) && Address().Match(title) is { Success: true };
        if (address) title = Sender(title);
        if (read == "app" || title.Length + body.Length == 0) return Simply();
        // a code to sign in with, a password: never out loud. The rest of the notification says what it is
        if (Secret(title, body)) { body = ""; if (Secret(title, "")) return Simply(); }
        if (title.Length == 0) { title = body; body = ""; plain = true; }
        bool news = News().IsMatch(body);   // also when it isn't read out
        if (read != "message") body = "";
        int length = !plain && Unsaved(app, title) ? 30 : Length(title);   // a number that isn't said isn't long either
        if (length > LongestTitle) return Simply();
        if (Length(app) + length + Length(body) > Longest) body = "";
        // a sender's name is in no language, only in an alphabet: it's what they wrote that says which voice
        bool sender = !plain && (address || From(app, title));
        string l = !sender ? TongueOf.Pick(body.Length > 0 ? title + ". " + body : title, languages, detect)
            : body.Length > 0 ? TongueOf.Pick(body, languages, detect) is { } b && Sayable(title, b) ? b : null : languages.FirstOrDefault(x => Sayable(title, x));
        if (l == null) return (main, string.Format(Voices.In(main.Language).Unreadable, who));
        return (voices.First(v => v.Language == l), Put(Phrases.In(l), Sayable(app, l) && app.Length <= 40 ? app : "", title, body, turn, again, plain, news));
    }

    /// <summary>"orders@mail.example.com" is Example; at a provider everybody has, the name in front.</summary>
    static string Sender(string address)
    {
        var m = Address().Match(address);
        var at = m.Groups["at"].Value.Split('.');
        int name = at.Length > 2 && at[^2] is "co" or "com" or "org" or "net" or "ac" or "gov" ? at.Length - 3 : at.Length - 2;
        string who = at[Math.Max(0, name)];
        if (who.ToLowerInvariant() is "gmail" or "googlemail" or "outlook" or "hotmail" or "live" or "msn" or "yahoo" or "icloud" or "me" or "proton" or "protonmail" or "aol" or "gmx" or "web" or "mail" or "yandex")
            who = m.Groups["who"].Value;
        who = string.Join(' ', who.Split('.', '_', '-', '+').Where(w => w.Any(char.IsLetter)).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
        return who.Length == 0 ? m.Groups["who"].Value : who;
    }

    /// <summary>A message from a number with no name to it.</summary>
    static bool Unsaved(string app, string title) => (app == Texts || Chats().IsMatch(app) && !Social().IsMatch(app)) && !title.Any(char.IsLetter) && title.Count(char.IsDigit) is >= 3 and <= 15;

    static string Way(string[] ways, int turn) => ways[(int)((uint)turn % (uint)ways.Length)];

    static bool From(string app, string title) => (app == Texts || Chats().IsMatch(app) || Social().IsMatch(app) || Mails().IsMatch(app)) && Count().Replace(title, "") is var t && (Named(t) || Place().Match(t) is { Success: true } m && Named(m.Groups["who"].Value));

    /// <summary>
    /// As a person would pass it on, by what kind of app it's from: someone wrote, an email came, or an app has
    /// something to say. "Discord. Sam." was every one of them read off like a label.
    /// </summary>
    static string Put(Phrases p, string app, string title, string body, int turn, bool again, bool plain, bool news = false)
    {
        string rest = body.Length > 0 ? " " + End(body) : "";
        bool text = app == Texts, chat = text || Chats().IsMatch(app);
        // where people post as well as write, a name alone may be a like or a new video: no message unless it is one
        if (!plain && Social().IsMatch(app) && (news || !chat) && Count().Replace(title, "") is var name && Named(name)) return string.Format(p.New, name, app) + rest;
        if (!plain && (chat || Mails().IsMatch(app)))
        {
            title = Count().Replace(title, "");
            if (Unsaved(app, title)) return p.Stranger + rest;
            if (Place().Match(title) is { Success: true } m && Named(m.Groups["who"].Value) && chat && !text)
                return string.Format(p.Channel, m.Groups["who"].Value, m.Groups["in"].Value.Trim(), app) + rest;
            if (Named(title))
            {
                if (!chat) return string.Format(Way(p.Mail, turn), title) + rest;
                if (again) return string.Format(p.Again, title) + rest;
                // a group's message names its writer itself ("Sam: hi"): "Family says: Sam, hi" would be odd
                if (body.Length == 0 || Writer().IsMatch(body)) return (text ? string.Format(Way(p.Text, turn), title) : string.Format(Way(p.Chat, turn), title, app)) + rest;
                return text ? string.Format(Way(p.TextSays, turn), title, End(body)) : string.Format(Way(p.Says, turn), title, app, End(body));
            }
            turn = 0;
        }
        if (Named(title)) turn = 0;   // "Steam has news: Nova" is no news
        // one that names its app already doesn't need it said twice
        if (app.Length == 0 || title.Contains(app, StringComparison.OrdinalIgnoreCase)) return End(title) + rest;
        return string.Format(Way(p.Plain, turn), app, End(title)) + rest;
    }

    /// <summary>The app a text from the phone is said to come from.</summary>
    internal const string Texts = "Messages";

    /// <summary>Reads like a person's or a group's name, not like a sentence ("New message in design", "Sync failed").</summary>
    internal static bool Named(string s)
    {
        if (s.Length is 0 or > 40 || !char.IsLetter(s[0]) || Initial().Replace(s, "").IndexOfAny(new[] { '.', '!', '?', ':', ';', '/' }) >= 0) return false;
        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 5 || Telling().IsMatch(s)) return false;
        return words.Length == 1 || words.All(w => !char.IsLower(w[0]) || w is "and" or "of" or "the" or "de" or "da" or "di" or "del" or "la" or "van" or "von" or "der" or "den" or "bin" or "al" or "el" or "y" or "e" or "und" or "et");
    }

    /// <summary>What's said for something that isn't a notification.</summary>
    public static (VoiceInfo voice, string text) Own(Announcement a, string read, IReadOnlyList<VoiceInfo> voices, int turn = 0) => Own(a, read, voices, TongueOf.Windows, turn);

    internal static (VoiceInfo voice, string text) Own(Announcement a, string read, IReadOnlyList<VoiceInfo> voices, Func<string, string[]> detect, int turn = 0)
    {
        var main = voices[0]; var p = Phrases.In(main.Language);
        string what = Clean(a.What, main.Language);
        switch (a.Kind)
        {
            case "call":
                if (string.IsNullOrWhiteSpace(a.What) || a.What == "Unknown caller" || !a.What.Any(char.IsLetter)) return (main, p.CallUnknown);
                if (read == "app") return (main, p.CallSomeone);
                // a name goes to a voice that knows its letters
                if (what.Length > 40 || voices.FirstOrDefault(v => Sayable(what, v.Language)) is not { } voice) return (main, p.CallSomeone);
                p = Phrases.In(voice.Language); string app = Clean(a.App, voice.Language);
                return (voice, app.Length is > 0 and <= 40 && Sayable(app, voice.Language) ? string.Format(p.CallOn, what, app) : string.Format(p.Call, what));
            case "timer": return (main, a.Number > 0 ? string.Format(p.TimerOf, a.Number, p.Lasting(a.Number, main.Language)) : p.TimerUp);
            case "break": return (main, Way(p.Break, turn));
            case "break-over": return (main, p.BreakOver);
            case "battery": return (main, string.Format(p.Battery, a.Number));
            case "agent-waits": return (main, string.Format(p.AgentWaits, what));
            case "agent-done": return (main, string.Format(p.AgentDone, what));
            case "reminder" or "event":
                bool note = a.Kind == "reminder"; string bare = note ? p.ReminderBare : p.EventBare;
                if (read == "app" || what.Length == 0 || Length(what) > Longest - 20 || Secret(what, "") || TongueOf.Pick(what, voices.Select(v => v.Language).ToList(), detect) is not { } l) return (main, bare);
                p = Phrases.In(l);
                return (voices.First(v => v.Language == l), note ? string.Format(Way(p.Reminder, turn), End(what)) : string.Format(a.Number > 0 ? p.EventIn : p.EventNow, what.TrimEnd('.'), p.Lasting(a.Number, l)));
            default: throw new ArgumentException(a.Kind);
        }
    }

    /// <summary>Several at once, in one line: how many, and whose when they're all <paramref name="app"/>'s (null for a mix).</summary>
    public static (VoiceInfo voice, string text) Many(int count, string app, IReadOnlyList<VoiceInfo> voices)
    {
        var main = voices[0]; var lines = Voices.In(main.Language);
        app = Clean(app, main.Language);
        return (main, app.Length is > 0 and <= 40 && Sayable(app, main.Language) ? string.Format(lines.MoreFrom, count, app) : string.Format(lines.More, count));
    }

    static bool Secret(string title, string body) => OneTimeCode.Find(title, body) != null || Sensitive.Is(title) || Sensitive.Is(body);

    /// <summary>How long it is to say: a number in words is many times its digits, in any of the languages.</summary>
    static int Length(string s) => Math.Max(s.Length, SpokenText.Normalize(s).Length);

    static bool Sayable(string s, string language) => s.Any(char.IsLetterOrDigit) && s.Where(char.IsLetter).All(c =>
        c < '\u0250' || c is >= '\u1E00' and <= '\u1EFF' || language == "ru" && c is >= '\u0400' and <= '\u045F' || language == "hi" && c is >= '\u0900' and <= '\u097F');

    /// <summary>Closed as a sentence, so the voice pauses after it.</summary>
    static string End(string s) => s.Length == 0 || ".!?…।".Contains(s[^1]) ? s : s.TrimEnd(',', ';', ':', '-', ' ') + ".";

    /// <summary>Without what nobody says: emoji, links spelled out, line breaks, rows of the same sign.</summary>
    internal static string Clean(string s, string language)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        s = Link().Replace(s, language switch { "en" => " a link ", "de" => " ein Link ", "es" => " un enlace ", "fr" => " un lien ", "ru" => " ссылка ", "hi" => " लिंक ", "it" => " un link ", _ => " um link " });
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
    [GeneratedRegex(@"^(?<who>[\w.+-]+)@(?<at>[\w-]+(?:\.[\w-]+)+)$")] private static partial Regex Address();
    [GeneratedRegex(@"(\p{L})\1{3,}")] private static partial Regex Row();
    [GeneratedRegex(@"([!?.,*_=~#-])[!?.,*_=~#-]{2,}")] private static partial Regex Signs();
    [GeneratedRegex(@"([.!?…।:,;])\s*(?:\.\s)+")] private static partial Regex Stops();
    [GeneratedRegex(@"\s{2,}")] private static partial Regex Spaces();

    [GeneratedRegex(@"^(discord|whatsapp|telegram|signal|slack|(microsoft )?teams|messenger|instagram|snapchat|skype|viber|element|line|wechat|google chat|google messages|kakaotalk|threema|tiktok|groupme|kik|zalo|beeper)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Chats();
    /// <summary>Apps where people post and like as well as write to each other.</summary>
    [GeneratedRegex(@"^(tiktok|instagram|snapchat|facebook|threads|x|twitter|bluesky|mastodon|reddit|linkedin|pinterest|tumblr|bereal|youtube|twitch)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Social();
    /// <summary>What tells of a post, a like or a new follower there.</summary>
    [GeneratedRegex(@"\b(liked|commented|posted|follow(s|ed|ing)|tagged|mentioned|reposted|shared (a|your|their)|(is|went|going) live|live now|new (video|post|story|follower)|gefällt|kommentiert|gepostet|folgt|comentó|publicó|sigue|aimé|commenté|publié|commentato|pubblicato|curtiu|comentou|publicou|seguir)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex News();
    [GeneratedRegex(@"\b(g?mail|outlook|thunderbird|spark|e-?mail)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Mails();
    /// <summary>"Sam (#general, Club)", "Sam @ Family".</summary>
    [GeneratedRegex(@"^(?<who>.+?) (?:\(#(?<in>[^,)]+)(?:,[^)]*)?\)|@ (?<in>.+))$")] private static partial Regex Place();
    /// <summary>"Sam (3 messages)", "Sam (2)".</summary>
    [GeneratedRegex(@"\s*\(\d+[^)]*\)$")] private static partial Regex Count();
    [GeneratedRegex(@"^[^:.!?]{1,30}: ")] private static partial Regex Writer();
    /// <summary>"Dr.", "J. R.": stops that belong to a name.</summary>
    [GeneratedRegex(@"\b(dr|mr|mrs|ms|mx|prof|st|jr|sr|\p{L})\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Initial();
    /// <summary>Words that tell of something, in the languages it speaks: no name.</summary>
    [GeneratedRegex(@"\b(new|missed|incoming|messages?|calls?|calling|voicemail|reacted|mentioned|replied|invited|sent|your?|update[ds]?|failed|error|notifications?|e-?mails?|nachricht(en)?|anruf|mensajes?|llamada|correos?|appel|messaggi[o]?|chiamata|mensage(m|ns)|chamada|нов(ое|ые|ый)|сообщени[ея]|звонок|письмо|संदेश|कॉल|नया)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Telling();
}
