using Vortice.Mathematics;

namespace Isola.Services;

/// <summary>One media session as the island sees it (Spotify, a YouTube tab in Chrome, Plex...).</summary>
public sealed class MediaInfo
{
    public string SessionId = "";      // SourceAppUserModelId
    public string AppName = "";
    public bool IsSpotify => SessionId.Contains("Spotify", StringComparison.OrdinalIgnoreCase) || AppName.Equals("Spotify", StringComparison.OrdinalIgnoreCase);
    public string Title = "";
    public string Artist = "";
    public string Album = "";
    public bool Playing;
    public double Position;            // seconds, as of PositionStamp
    public double PositionStamp;       // monotonic seconds when Position was true
    public double Duration;            // 0 = unknown / live
    public double Rate = 1;
    public bool CanSeek, CanNext, CanPrev, CanPlayPause = true;
    public bool? Shuffle; public int Repeat; // 0 none, 1 track, 2 list
    public byte[] Art;                 // encoded image (jpg/png) or null
    public string ArtKey = "";         // changes when the art changes
    public Color4[] Palette;           // dominant colors of the art, vivid
    public bool IsVideo;
    public double PlayingSince = double.NaN;   // monotonic seconds it last started playing; NaN while paused
    /// <summary>It played to its end and stopped there (not paused part way): the island lets it go. Cleared when it plays again.</summary>
    public bool Ended;
    /// <summary>When it ended (monotonic seconds); NaN while it hasn't.</summary>
    public double EndedAt = double.NaN;

    public string TrackKey => $"{SessionId}|{Title}|{Artist}";
    /// <summary>A copy as it is now: the session's own object changes in place when the song does, so a fading-out view keeps a copy.</summary>
    public MediaInfo Snapshot() => (MediaInfo)MemberwiseClone();

    /// <summary>
    /// The main artist, without the ones featured: "mgk, Avril Lavigne" and "mgk feat. X" are "mgk". Not cut at
    /// "&amp;", which is part of many band names (Simon &amp; Garfunkel).
    /// </summary>
    public static string MainArtist(string artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return "";
        string a = artist.Trim();
        // commas that are part of one name ("Tyler, The Creator" was shown as "Tyler")
        foreach (var name in CommaNames)
            if (a.StartsWith(name, StringComparison.OrdinalIgnoreCase)) return a[..name.Length];
        foreach (var sep in new[] { ", ", "; ", " / ", " feat. ", " feat ", " ft. ", " ft ", " featuring ", " with ", " x " })
        {
            int i = a.IndexOf(sep, StringComparison.OrdinalIgnoreCase);
            if (i > 0) a = a[..i];
        }
        return a.Trim();
    }

    static readonly string[] CommaNames =
    {
        "Tyler, The Creator", "Earth, Wind & Fire", "Crosby, Stills, Nash & Young", "Crosby, Stills & Nash", "Emerson, Lake & Palmer",
        "Peter, Paul and Mary", "Peter, Paul & Mary", "Blood, Sweat & Tears", "Now, Now",
    };

    /// <summary>A session with nothing to show but the app: Chrome's "A site is playing media", an empty title, or the app's own name.</summary>
    public bool IsPlaceholder =>
        string.IsNullOrWhiteSpace(Title) || Title.Contains("is playing media", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Title.Trim(), AppName?.Trim(), StringComparison.OrdinalIgnoreCase);
    public double LivePosition(double now) =>
        Duration <= 0 ? Position : Math.Clamp(Position + (Playing ? (now - PositionStamp) * Rate : 0), 0, Duration);
}

public interface IMediaSource
{
    MediaInfo Current { get; }
    IReadOnlyList<MediaInfo> Sessions { get; }
    event Action Changed;                // anything about the current session (UI thread)
    event Action<MediaInfo, MediaInfo> TrackChanged;   // old, new (UI thread)
    void PlayPause(); void Next(); void Previous();
    void Seek(double seconds);
    void ToggleShuffle(); void CycleRepeat();
    void Select(string sessionId);
    float Level { get; }                 // output peak 0..1, for the waveform
    /// <summary>Sound has come from what's shown in the last moment: the visualizer moves only then.</summary>
    bool Sounding => true;
    /// <summary>Whether <paramref name="m"/> can be heard (not Spotify playing at 0% in its own app); true where that can't be told.</summary>
    bool Audible(MediaInfo m) => true;
    /// <summary>Its sound has actually been measured (not only "can't tell yet"): real playback, never a site's silent preview.</summary>
    bool HeardNow(MediaInfo m) => false;
    /// <summary>What's shown ended and you've seen it (opened the island on it): it goes now, not when its minute is up.</summary>
    void DismissEnded() { }
    /// <summary>What's shown, by frequency (<see cref="SpectrumAnalyzer.Bands"/> bands, 0..1, bass first); null when only its loudness is known.</summary>
    float[] Spectrum => null;
    /// <summary>The level measured against the song's own recent peak, 0..1, for what moves with the music: quiet playback moves as much as loud.</summary>
    float Loudness => Level;
}

public enum HudKind { Volume, Brightness, CapsLock, Layout, Mute, Mic }

public sealed class AlertAction
{
    public string Label; public char Glyph; public Action Run; public Color4 Tint; public bool Primary;
}

/// <summary>A reply typed on a notice: what the box says before anything's typed, its button, and where the text goes.</summary>
public sealed class ReplySpec
{
    public string Placeholder = "Type a reply";
    public string SendLabel = "Send";
    public Action<string> Send;
}

/// <summary>
/// Something to say that isn't an app's notification. <paramref name="Kind"/>: call, timer, break, break-over,
/// reminder, event, battery, agent-waits, agent-done; <paramref name="What"/>: who or what it's about;
/// <paramref name="Number"/>: a timer's minutes, the minutes until an event (0: now), the battery's percent.
/// </summary>
public sealed record Announcement(string Kind, string What = "", int Number = 0, string App = "");

/// <summary>A transient banner: Bluetooth connect, a display plugged in, a notification, a call.</summary>
public sealed class Alert
{
    public string Key = "";            // a newer alert with the same key replaces the queued one
    public string Kind = "info";       // bluetooth, airpods, display, battery, notification, call, timer, ha, info, error
    /// <summary>What the resting eyes make of it once it's gone; null: nothing.</summary>
    public Isola.Island.Feeling? Feel;
    public string Title = "";
    public string Subtitle = "";
    public string Detail = "";         // third line (notification body)
    public char Glyph = '\0';
    public byte[] Image;               // app icon / avatar
    public Color4 Accent = new(0.35f, 0.6f, 1f, 1f);
    public double Seconds = 5;
    /// <summary>How long its message takes to scroll through (known once it's drawn): it stays at least that long.</summary>
    public double ReadFor;
    public int Priority;               // 3 = call, 2 = timer (both interrupt anything), 1 = high, 0 = normal
    /// <summary>
    /// Ahead of the ordinary ones waiting: the answer to something just pressed ("Code copied" came up half a minute
    /// later, behind the rest), or a one-time code someone is waiting to type.
    /// </summary>
    public bool Next;
    /// <summary>With others waiting, a notice moves on after a few seconds; this one not before so many.</summary>
    public double AtLeast;
    public List<AlertAction> Actions = new();
    /// <summary>
    /// Its Windows notification is gone (cleared from the notification center, or the call ended): its buttons and
    /// reply box can't reach the app any more, so Recent stops offering them. They stayed and did nothing.
    /// </summary>
    public bool Gone;
    /// <summary>Its actions are a row of labelled buttons under the text (a Windows notification's own buttons), not icons beside it.</summary>
    public bool ButtonRow;
    /// <summary>The tab whose list shows the same thing: with that tab open there's no notice under it as well.</summary>
    public string ListedOn;
    /// <summary>A box to type a reply in, with its Send beside it (a notification whose app can take the text).</summary>
    public ReplySpec Reply;
    /// <summary>A progress bar under the text (0..1), with its status; below 0 for none.</summary>
    public float Progress = -1;
    public string ProgressStatus = "";
    /// <summary>Its picture is cut to a circle (a sender's avatar, as the app asked).</summary>
    public bool ImageRound;
    /// <summary>A click on the notice does this as well as dismissing it (the Store's review page); most notices only go away.</summary>
    public Action Opens;
    /// <summary>Called once when the alert leaves, however it goes (timeout, dismissed, clicked): the timer's alarm stops here.</summary>
    public Action Ended;
    /// <summary>Called each time it comes on screen (again, after being interrupted): the timer's alarm starts here.</summary>
    public Action Shown;
    /// <summary>Called when something more urgent pushes it off screen; it is queued again and Shown when it returns.</summary>
    public Action Suspended;
    /// <summary>A sticky alert gives up after this long (0: never), in case its end is never seen: a call's notification removal can be missed.</summary>
    public double MaxSeconds;
    /// <summary>For the "N more notifications" summary: how many it stands for, and from which apps.</summary>
    public int Folded;
    public List<string> FoldedFrom = new();
    /// <summary>The app of each one it stands for that would have been read out.</summary>
    public List<string> FoldedAloud = new();
    /// <summary>Its app is turned off for Announce notifications: shown, not read out.</summary>
    public bool Unsaid;
    // AirPods-style accessory: up to three labeled battery rings
    public List<(string label, int percent, bool charging)> Batteries = new();
    /// <summary>The glow's colors while it shows (from the app icon); worked out when it first comes on screen.</summary>
    public Color4[] Palette;
    /// <summary>An app's notification: what of it may be read out (Announcer). The body only with previews on.</summary>
    public (string App, string Title, string Body)? Spoken;
    /// <summary>A notice of Isola's own that's worth hearing across the room (a call, a timer): what's said for it.</summary>
    public Announcement Says;
    /// <summary>It's been said: a call that moves under a game's strip and back isn't announced each time.</summary>
    public bool Announced;
    /// <summary>The island's sound for it (Sounds.*), played when it comes on screen; null for none.</summary>
    public string Sound;
    public double Created;
    public bool Sticky;                // stays until dismissed or resolved (calls)
    /// <summary>Back after making way for a brief notice: it's been heard once, so it comes back without its sound.</summary>
    public bool Quiet;
    /// <summary>Its sound has played: moving to another place (under the strip as you click into a game, and back) doesn't play it again.</summary>
    public bool Heard;
    /// <summary>Sent off with the island while it rang: it stays to be answered, without ringing again.</summary>
    public bool Silenced;
    /// <summary>When it first came up (NaN: it hasn't); moving to another place, it goes on from there.</summary>
    public double FirstShown = double.NaN;
    /// <summary>How long it shows when nothing cuts it short (0: nothing has).</summary>
    public double FullSeconds;
    public bool Message;               // a text from the phone (Phone Link's messages): the sender's initials when there's no picture
}
