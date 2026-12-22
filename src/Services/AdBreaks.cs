namespace Isola.Services;

/// <summary>
/// Ads in a browser's video, kept off the island. YouTube hands each ad to Windows as if it were the video: its own
/// title, the advertiser as the artist, its own length, nothing marking it as an ad. The island showed the ad, then
/// the next one, in place of the video (and announced each as a new track). Only the timing gives an ad away:
/// <list type="bullet">
/// <item>before the video (pre-roll): the video's title arrives, and within seconds something else plays instead;</item>
/// <item>partway through (mid-roll): something short cuts into a video that was playing and nowhere near its end;</item>
/// <item>after it: the video's title comes back.</item>
/// </list>
/// A browser gives each ad a session of its own: the video's closes a moment after its title came, the ad's opens,
/// and the video's opens again after the last ad. So a browser session that closes like that is kept a moment, and
/// the next session of the same browser is judged as what played in its place.
/// While an ad plays, the session keeps showing the video, held where it was. What turns out longer than an ad, or
/// never gives way to the video again, is shown after all: a hold that guessed wrong only delays it.
/// </summary>
internal sealed class AdBreaks
{
    /// <summary>A pre-roll ad comes this soon after the video's title.</summary>
    public const double PreRollWithin = 8;
    /// <summary>The longest a mid-roll or pre-roll ad runs before it counts as a video after all, seconds.</summary>
    public const double MidRollMax = 120, PreRollMax = 180;
    /// <summary>How long a hold waits to learn the ad's length, and past its end for the video to come back.</summary>
    public const double Tentative = 20, After = 8;
    /// <summary>How long a held session that closed (between an ad and the video) is kept, waiting for its return.</summary>
    public const double Grace = 12;
    /// <summary>How long a video's session that closed as an ad might start is kept, waiting for the ad's.</summary>
    public const double OpenGrace = 3;

    public enum Verdict { Apply, Hold, Back }

    sealed class Hold
    {
        public string Title, Artist;
        public bool Mid;
        public double VideoLen, Until, GoneAt = double.NaN, TitleSince, Grace = AdBreaks.Grace;
    }

    readonly Dictionary<string, Hold> holds = new();
    readonly Dictionary<string, double> titleSince = new();
    readonly Dictionary<string, double> asked = new();
    /// <summary>How soon after Next or Previous a new title is what was asked for.</summary>
    public const double AskedWithin = 6;

    /// <summary>
    /// Next or Previous was pressed for the session: the title that comes now was asked for, not an ad. It was held as
    /// one, so a song skipped partway through in a browser (YouTube Music, web Spotify) kept the old song on the
    /// island for 20 seconds.
    /// </summary>
    public void Asked(string id, double now) => asked[id] = now;
    bool WasAsked(string id, double now) => asked.TryGetValue(id, out var at) && now - at < AskedWithin;

    public bool Holding(string id) => holds.ContainsKey(id);

    /// <summary>When a hold gives up waiting, or NaN.</summary>
    public double Until(string id) => holds.TryGetValue(id, out var h) ? h.Until : double.NaN;

    /// <summary>
    /// A session's new title and artist: show them (<see cref="Verdict.Apply"/>), hold them back as an ad
    /// (<see cref="Verdict.Hold"/>), or it's the held video again (<see cref="Verdict.Back"/>, the hold over).
    /// <paramref name="shown"/> is what the session shows now, with its position and length.
    /// </summary>
    public Verdict Props(string id, MediaInfo shown, string title, string artist, bool browser, double now)
    {
        if (holds.TryGetValue(id, out var h))
        {
            if (title == h.Title && artist == h.Artist) { holds.Remove(id); titleSince[id] = h.TitleSince; return Verdict.Back; }
            if (WasAsked(id, now)) { holds.Remove(id); asked.Remove(id); titleSince[id] = now; return Verdict.Back; }
            // another ad after the first (or the gap between them): its length is learned from its timeline
            h.Until = Math.Max(h.Until, now + Tentative);
            h.GoneAt = double.NaN;
            return Verdict.Hold;
        }
        if (title == shown.Title && artist == shown.Artist) return Verdict.Apply;
        double since = titleSince.GetValueOrDefault(id, double.NaN);
        titleSince[id] = now;
        if (title.Length > 0 && WasAsked(id, now)) { asked.Remove(id); return Verdict.Apply; }   // an ad right after it is still caught, by the title's age
        if (!browser || title.Length == 0 || Cut(shown, since, now) is not bool mid) return Verdict.Apply;
        titleSince[id] = since;
        holds[id] = new Hold { Title = shown.Title, Artist = shown.Artist, Mid = mid, VideoLen = shown.Duration, Until = now + Tentative, TitleSince = since };
        return Verdict.Hold;
    }

    /// <summary>
    /// Whether something taking <paramref name="shown"/>'s place now would be cutting into it as an ad does: null if
    /// not, else whether it's partway through (mid-roll) rather than just after its title came (pre-roll). Near its
    /// end, paused, live, or long since started and barely played: a new video, not an ad.
    /// </summary>
    static bool? Cut(MediaInfo shown, double since, double now)
    {
        if (shown.Title.Length == 0) return null;
        if (now - since < PreRollWithin) return false;
        double pos = shown.LivePosition(now);
        if (shown.Playing && shown.Duration > 0 && pos > 5 && shown.Duration - pos > 10) return true;
        return null;
    }

    /// <summary>
    /// A held session's timeline: the length of what plays instead. True when it's too long for an ad, so it's let
    /// show. The video's own length (a read from before the ad took over) and none at all (between items) say nothing.
    /// </summary>
    public bool Timeline(string id, double len, double pos, double now)
    {
        if (!holds.TryGetValue(id, out var h)) return false;
        if (!double.IsNaN(h.GoneAt) || len <= 0 || Math.Abs(len - h.VideoLen) < 0.5) return false;
        if (len > (h.Mid ? MidRollMax : PreRollMax)) { holds.Remove(id); return true; }
        h.Until = now + Math.Max(0, len - pos) + After;
        return false;
    }

    /// <summary>The hold has waited long enough and the video never came back: show what plays.</summary>
    public bool Expired(string id, double now)
    {
        if (!holds.TryGetValue(id, out var h) || !double.IsNaN(h.GoneAt) || now < h.Until) return false;
        holds.Remove(id);
        return true;
    }

    /// <summary>
    /// A session closed: true while it's kept, waiting for the next. A held one waits for the video's session; a
    /// browser's video that closed as an ad would cut in (<see cref="Cut"/>) waits a moment for the ad's.
    /// </summary>
    public bool KeepGone(string id, MediaInfo shown, bool browser, double now)
    {
        if (!holds.TryGetValue(id, out var h))
        {
            if (!browser || WasAsked(id, now) || Cut(shown, titleSince.GetValueOrDefault(id, double.NaN), now) is not bool mid) return false;
            holds[id] = new Hold
            {
                Title = shown.Title, Artist = shown.Artist, Mid = mid, VideoLen = shown.Duration, Until = now + Tentative,
                TitleSince = titleSince.GetValueOrDefault(id, double.NaN), GoneAt = now, Grace = OpenGrace,
            };
            return true;
        }
        if (double.IsNaN(h.GoneAt)) { h.GoneAt = now; return true; }
        if (now - h.GoneAt < h.Grace) return true;
        holds.Remove(id);
        return false;
    }

    /// <summary>When a kept session that closed is let go, or NaN.</summary>
    public double GoneUntil(string id) => holds.TryGetValue(id, out var h) && !double.IsNaN(h.GoneAt) ? h.GoneAt + h.Grace : double.NaN;

    /// <summary>A new session of the held app took the closed one's place: its title decides.</summary>
    public void Returned(string id, double now)
    {
        if (!holds.TryGetValue(id, out var h)) return;
        h.GoneAt = double.NaN;
        h.Grace = Grace;   // from here, it waits for the video as long as any ad's session gap
        h.Until = Math.Max(h.Until, now + Tentative);
    }

    public void Forget(string id) { holds.Remove(id); titleSince.Remove(id); asked.Remove(id); }
}
