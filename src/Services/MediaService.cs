using Isola.App;
using Isola.Render;
using Vortice.Mathematics;
using Vortice.WIC;
using Windows.Media.Control;
using WinRT;
using GSM = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using GSession = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace Isola.Services;

/// <summary>
/// Now Playing for anything that reports to Windows' media controls (the same
/// source as the volume flyout): Spotify, Chrome/Edge tabs (YouTube, Plex Web),
/// Plex for Windows, VLC, Apple Music, etc. One documented WinRT API, no per-app
/// integrations to break.
/// </summary>
public sealed partial class MediaService : IMediaSourceEx
{
    readonly IClock clock;
    readonly AudioService audio;
    GSM mgr;
    readonly Dictionary<string, GSession> sessions = new();
    readonly Dictionary<string, MediaInfo> infos = new();
    string pinned;          // user picked a session explicitly
    readonly Dictionary<string, Action> unhook = new();
    readonly Dictionary<string, TimelinePacer> pacers = new();
    readonly Dictionary<string, nint> sessionIdentity = new();   // which of an app's sessions its entry is following

    /// <summary>A session's native identity: the same for every handle to one session, different for another of the app's.</summary>
    static nint Identity(GSession s)
    {
        try { return ((WinRT.IWinRTObject)s).NativeObject.ThisPtr; } catch { return 0; }
    }
    readonly Dictionary<string, double> timelineStart = new();
    TimelinePacer Pacer(string id) => pacers.TryGetValue(id, out var p) ? p : pacers[id] = new TimelinePacer();
    long recheck;
    public MediaInfo Current { get; internal set; }
    public IReadOnlyList<MediaInfo> Sessions => infos.Values.ToList();
    public double LastPlayingAt { get; private set; } = -1e9;
    public event Action Changed;
    public event Action<MediaInfo, MediaInfo> TrackChanged;
    public Func<IReadOnlyCollection<string>> Ignored = () => Array.Empty<string>();
    /// <summary>
    /// The level the visualizer and glow follow: the shown app's own sound, not the whole output's. With
    /// Spotify playing at 0% under a video, Spotify's visualizer moved with the video. When Isola can't tell
    /// which audio sessions are the app's, it falls back to the output. Smoothed: fast attack, slow release.
    /// </summary>
    public float Level
    {
        get
        {
            var m = Current;
            float p = HeardLevel(m);
            level = p > level ? p : level * 0.82f + p * 0.18f;
            if (p > Silence) lastSoundAt = clock.Now;
            return level;
        }
    }
    float level;

    /// <summary>
    /// <see cref="Level"/> against the song's recent peak (which falls back over a few seconds), for the glow's pulse
    /// and the bars: Spotify at 75% in its own app peaks near 0.18 of full scale, and everything that moved with the
    /// level barely moved. A floor keeps near-silence from being blown up into motion.
    /// </summary>
    public float Loudness
    {
        get
        {
            float lv = Level;
            double now = clock.Now, dt = double.IsNaN(loudAt) ? 0 : Math.Clamp(now - loudAt, 0, 0.5);
            loudAt = now;
            loudRef = Math.Max(lv, loudRef * (float)Math.Exp(-dt / 4));
            return Math.Clamp(lv / Math.Max(0.05f, loudRef) * 0.9f, 0, 1);
        }
    }
    float loudRef; double loudAt = double.NaN;
    double lastSoundAt = double.NegativeInfinity;

    /// <summary>How loud what's shown is right now; turned down under a chime it counts as it was (the waveform keeps its size).</summary>
    float HeardLevel(MediaInfo m)
    {
        float? app = m == null ? null : AppPeak(m);
        if (app is float a) app = a / Math.Max(0.05f, Ducked());
        return LevelFrom(app, OutputPeak());
    }

    /// <summary>
    /// What's shown, by frequency, for the visualizer: its own captured sound through <see cref="SpectrumAnalyzer"/>,
    /// eased (quick to rise, slower to fall, like a meter) so bars don't flicker. Null where its sound isn't
    /// captured; the bars then follow <see cref="Level"/>. Turned down under a chime it reads as it was.
    /// </summary>
    public float[] Spectrum
    {
        get
        {
            var m = Current;
            var raw = m == null || !m.Playing ? null : AppSpectrum(m);
            if (raw == null) { eased.Clear(); return null; }
            // under a chime the media is turned down: lifted back by as many dB, so the bars keep their size
            float lift = -20 * MathF.Log10(Math.Clamp(Ducked(), 0.05f, 1)) / SpectrumAnalyzer.RangeDb;
            return eased.Next(raw, clock.Now, lift);
        }
    }
    readonly EasedBands eased = new();

    /// <summary>An app's sound by frequency right now, or null where it isn't captured (tests replace it).</summary>
    public Func<MediaInfo, float[]> AppSpectrum = _ => null;

    /// <summary>Tests: a session seen (or changed), as Windows' events report it.</summary>
    internal void Track(MediaInfo i) { infos[i.SessionId] = i; Choose(); }

    /// <summary>Tests: a session closed, as Windows reports it.</summary>
    internal void Close(string id) { if (infos.Remove(id, out var m)) { ClosedPlaying(m); Closed(m); } Choose(); }

    /// <summary>Tests: the quarter-second watch that StartAsync starts.</summary>
    internal void StartWatching() { Ui.Cancel(ref heardTimer); WatchHeard(); }
    /// <summary>How long without sound before the visualizer settles (a gap between songs is shorter).</summary>
    internal const double QuietFor = 1.2;
    /// <summary>
    /// Sound has come from what's shown within <see cref="QuietFor"/>. Spotify "playing" at 0% in its own
    /// app sends nothing, and its visualizer kept dancing anyway: it moved whenever something was playing.
    /// </summary>
    public bool Sounding => clock.Now - lastSoundAt < QuietFor;
    /// <summary>Sound has come from what's shown within <paramref name="seconds"/> (a quiet moment in a song isn't silence).</summary>
    public bool HeardWithin(double seconds) => clock.Now - lastSoundAt < seconds;
    /// <summary>How long without sound before playing media counts as silent for the island's sounds.</summary>
    internal const double SilentAfter = 3;
    internal static float LevelFrom(float? app, float output) => app ?? output;

    /// <summary>An app's own sound level right now, or null when its audio sessions can't be told apart (tests replace it).</summary>
    public Func<MediaInfo, float?> AppPeak;
    /// <summary>How far down the media is turned under a chime right now (1: not at all).</summary>
    public Func<float> Ducked = () => 1;
    /// <summary>The whole output's level right now (tests replace it).</summary>
    public Func<float> OutputPeak;
    /// <summary>Spotify's own volume, 0-100, when Isola knows it (connected to Spotify).</summary>
    public Func<int?> SpotifyVolume = () => null;
    /// <summary>Asks Spotify for its volume again (it throttles itself to one read every few seconds).</summary>
    public Action PollSpotify = () => { };
    /// <summary>Reads Spotify's volume ahead of time while a Spotify song is current (see SpotifyService.Warm).</summary>
    public Action WarmSpotify = () => { };

    /// <summary>
    /// What of an app's sound actually comes out. Its meter can read the music at full level while nothing
    /// plays: Spotify's own volume slider turns the sound down after that meter (its level read 1.0 at 0%,
    /// with the speakers silent). So it's scaled by that slider when Isola knows it, and never counts as
    /// louder than everything the speakers play.
    /// </summary>
    internal static float? Audible(float? app, float output, int? appVolume)
    {
        if (app == null) return null;
        float v = app.Value;
        if (appVolume is int pct) v *= Math.Clamp(pct, 0, 100) / 100f;
        return Math.Min(v, output);
    }

    // ---- which playing apps can be heard: one playing at 0% mustn't take the island from one you're listening to ----
    readonly Dictionary<string, double> heardAt = new();
    readonly HashSet<string> retrying = new();
    double levelLogAt = double.NegativeInfinity;
    string heardSet = "";
    long heardTimer;
    /// <summary>An app counts as heard for this long after its sound last rose above silence (quiet passages don't count as stopping).</summary>
    internal const double HeardFor = 3;
    const float Silence = 0.002f;

    bool? Heard(MediaInfo i)
    {
        if (AppPeak(i) == null) return null;   // can't tell
        if (heardAt.TryGetValue(i.SessionId, out var t) && clock.Now - t < HeardFor) return true;
        // only just started: not listened to long enough to call it silent (counted as heard until it has been)
        if (i.Playing && !double.IsNaN(i.PlayingSince) && clock.Now - i.PlayingSince < HeardFor) return null;
        return false;
    }

    /// <summary>While two or more apps play, checks four times a second which of them can be heard, and re-picks when that changes.</summary>
    void WatchHeard()
    {
        heardTimer = Ui.After(0.25, WatchHeard);
        // whether it's heard is kept up to date here, not only when the waveform is drawn: under a popup nothing
        // draws it, so a second chime a moment later took the video for silent and played without the dip
        if (Current is { Playing: true } cur)
        {
            audio?.RefreshAppMeters(clock.Now);   // the sessions the dip turns down stay current too
            if (HeardLevel(cur) > Silence) lastSoundAt = clock.Now;
        }
        var playing = infos.Values.Where(i => i.Playing).ToList();
        // Spotify's slider is invisible to Windows' meters: while Spotify plays on the island or beside another
        // app, keep reading it, or a volume of 0% set in Spotify goes unnoticed until its panel is opened
        // (only where its sound can't be captured: captured, its volume is already in the level)
        var spotify = playing.FirstOrDefault(i => i.IsSpotify);
        if (spotify != null && (playing.Count > 1 || Current?.IsSpotify == true) && audio?.CapturedPeak(spotify.SessionId, spotify.AppName, clock.Now) == null) PollSpotify();
        // with its sound captured nothing above reads it, so the volume row had nothing the first time Now Playing opened
        if (Current?.IsSpotify == true) WarmSpotify();
        if (Current is { Playing: true } c && clock.Now - levelLogAt > 5)
        {
            levelLogAt = clock.Now;
            audio?.RefreshAppMeters(clock.Now);
            float? app = AppPeak(c);
            float? cap = audio?.CapturedPeak(c.SessionId, c.AppName, clock.Now);
            Log.D("media", $"level of {c.SessionId}: {(cap != null ? "captured" : "metered")} {(app == null ? "unknown" : app.Value.ToString("0.0000"))}, output {OutputPeak():0.0000}, sounding {Sounding}");
        }
        // which playing apps can be heard, kept for every one of them, one alone included: it was only kept
        // while two or more played, so a video playing by itself never counted as heard, and a Spotify paused
        // for hours (the one on screen) kept the island, the sounds' dip and their volume from the video
        if (playing.Count == 0) { heardSet = ""; return; }
        audio?.RefreshAppMeters(clock.Now);
        double now = clock.Now;
        foreach (var i in playing) if (AppPeak(i) is float p && p > Silence) heardAt[i.SessionId] = now;
        string set = string.Join("|", playing.Where(i => Heard(i) == true).Select(i => i.SessionId).OrderBy(x => x));
        if (set != heardSet)
        {
            var was = heardSet.Split('|', StringSplitOptions.RemoveEmptyEntries);
            heardSet = set; Log.D("media", "heard: " + (set.Length > 0 ? set : "none"));
            // the one picked under Now Playing is paused and another can now be heard (Spotify turned up from 0%):
            // that's what's being listened to. It waited until Spotify was paused and played again.
            if (pinned != null && infos.TryGetValue(pinned, out var pin) && !pin.Playing
                && set.Split('|', StringSplitOptions.RemoveEmptyEntries).Any(id => id != pinned && !was.Contains(id)))
            { Log.D("media", "an app you can now hear takes over from the paused hand-picked one"); pinned = null; }
            Choose();
        }
    }


    public MediaService(IClock c, AudioService a)
    {
        clock = c; audio = a;
        // the app's own sound when Windows can capture it (exact, its volume control included); else its meters
        AppPeak = m => audio?.CapturedPeak(m.SessionId, m.AppName, clock.Now) ?? Audible(audio?.AppPeak(m.SessionId, m.AppName), OutputPeak(), m.IsSpotify ? SpotifyVolume() : null);
        OutputPeak = () => audio?.PeakNow() ?? 0;
        AppSpectrum = m => audio?.CapturedBands(m.SessionId, m.AppName);
    }

    /// <summary>Whether it's watching already: turned off and on in Settings, a second watch joined the first, and every
    /// event was handled twice from then on.</summary>
    internal bool Begin() => Interlocked.Exchange(ref started, 1) == 0;
    int started;

    public async Task StartAsync()
    {
        if (!Begin()) { Ui.Post(Resync); return; }
        try
        {
            mgr = await GSM.RequestAsync().AsTask().ConfigureAwait(false);
            mgr.SessionsChanged += (_, _) => Ui.Post(Resync);
            mgr.CurrentSessionChanged += (_, _) => Ui.Post(Resync);
            Ui.Post(Resync);
            Ui.Post(() => { audio?.RefreshAppMeters(clock.Now); WatchHeard(); });
            Log.I("media", "media session manager ready");
        }
        catch (Exception ex) { Volatile.Write(ref started, 0); Log.E("media", "media sessions unavailable; Now Playing disabled", ex); }
    }

    void Resync()
    {
        if (mgr == null) return;
        IReadOnlyList<GSession> list;
        try { list = mgr.GetSessions(); } catch (Exception ex) { Log.W("media", "GetSessions failed: " + ex.Message); return; }
        var seen = new HashSet<string>();
        foreach (var s in list)
        {
            string id;
            try { id = s.SourceAppUserModelId ?? "?"; } catch { continue; }
            // two tabs of the same browser share an AUMID; keep the first
            if (!seen.Add(id)) continue;
            if (!sessions.ContainsKey(id))
            {
                sessions[id] = s;
                infos[id] = new MediaInfo { SessionId = id, AppName = FriendlyApp(id) };
                Hook(s, id);
                Log.I("media", $"session appeared: {id}");
                sessionIdentity[id] = Identity(s);
                _ = RefreshProps(id);
                RefreshTimeline(id);
            }
            else if (Identity(s) is var now && now != 0 && sessionIdentity.TryGetValue(id, out var was) && was != 0 && was != now)
            {
                // Another of this app's sessions took its place: every tab of a browser, private ones included, is
                // one app here, so closing the tab whose video had ended left the paused one behind it showing that
                // video's check, and going a minute later as "ended". It's that session's own state from here, and
                // its own events (the closed one's were all that was being listened to).
                if (unhook.Remove(id, out var off)) { try { off(); } catch { } }
                sessions[id] = s; sessionIdentity[id] = now;
                ads.Returned(id, clock.Now);
                Hook(s, id);
                if (infos.TryGetValue(id, out var m)) TookOver(m);
                Log.I("media", $"another of {id}'s sessions took its place");
                _ = RefreshProps(id);
                RefreshTimeline(id);
            }
            else sessions[id] = s;
            // the others' timelines come with their own events: re-reading every one on each change of the list
            // (a site's preview opens and closes a session every few hundred ms) multiplied the reads, see TimelinePacer
            RefreshPlayback(id);
        }
        foreach (var gone in sessions.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            // an ad's session closes before the video's opens: the video stays on the island meanwhile
            if (infos.TryGetValue(gone, out var was) && ads.KeepGone(gone, was, IsBrowser(gone), clock.Now))
            {
                Ui.After(Math.Max(0.05, ads.GoneUntil(gone) - clock.Now + 0.05), Resync);
                continue;
            }
            ads.Forget(gone);
            // A site's preview opens and closes a session every few hundred ms;
            // without this every one left three event subscriptions behind.
            if (unhook.Remove(gone, out var off)) { try { off(); } catch { } }
            if (infos.TryGetValue(gone, out var closed)) { ClosedPlaying(closed); Closed(closed); }
            sessions.Remove(gone); infos.Remove(gone); pacers.Remove(gone); reports.Remove(gone); timelineStart.Remove(gone); sessionIdentity.Remove(gone); lengthTries.Remove(gone); adProps.Remove(gone);
            if (pinned == gone) pinned = null;
            Log.I("media", $"session closed: {gone}");
        }
        Choose();
    }

    void Hook(GSession s, string id)
    {
        Windows.Foundation.TypedEventHandler<GSession, MediaPropertiesChangedEventArgs> props = (_, _) => _ = RefreshProps(id);
        // what the session says is copied here, inside its event, and nowhere later: see SessionReports
        var said = reports[id] = new SessionReports();
        Windows.Foundation.TypedEventHandler<GSession, PlaybackInfoChangedEventArgs> playback = (from, _) => { said.PlaybackEvent(() => PlaybackOf(from)); Ui.Post(() => { if (Follows(id, said)) { RefreshPlayback(id); Choose(); } }); };
        // a burst of timeline events becomes one look, a moment after it settles (TimelinePacer)
        Windows.Foundation.TypedEventHandler<GSession, TimelinePropertiesChangedEventArgs> timeline = (from, _) => { said.TimelineEvent(() => TimelineOf(from)); Ui.Post(() => { if (Follows(id, said)) TimelineSoon(id); }); };
        s.MediaPropertiesChanged += props;
        s.PlaybackInfoChanged += playback;
        s.TimelinePropertiesChanged += timeline;
        unhook[id] = () => { s.MediaPropertiesChanged -= props; s.PlaybackInfoChanged -= playback; s.TimelinePropertiesChanged -= timeline; };
    }

    SessionReports Reports(string id) => reports.TryGetValue(id, out var r) ? r : reports[id] = new SessionReports();

    /// <summary>What each followed session last said (SessionReports), by app.</summary>
    readonly Dictionary<string, SessionReports> reports = new();

    /// <summary>Whether a report is from the session being followed, not from one another of its app's has replaced since.</summary>
    bool Follows(string id, SessionReports said) => reports.TryGetValue(id, out var now) && ReferenceEquals(now, said);

    static PlaybackReport PlaybackOf(GSession s)
    {
        var pi = s.GetPlaybackInfo();
        if (pi == null) return null;
        var c = pi.Controls;
        return new PlaybackReport(
            Playing: pi.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
            Stopped: pi.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped,
            CanNext: c.IsNextEnabled, CanPrev: c.IsPreviousEnabled, CanSeek: c.IsPlaybackPositionEnabled,
            CanPlayPause: c.IsPlayPauseToggleEnabled || c.IsPlayEnabled || c.IsPauseEnabled,
            Repeat: pi.AutoRepeatMode switch { Windows.Media.MediaPlaybackAutoRepeatMode.Track => 1, Windows.Media.MediaPlaybackAutoRepeatMode.List => 2, null => -1, _ => 0 },
            Shuffle: pi.IsShuffleActive, IsVideo: pi.PlaybackType == Windows.Media.MediaPlaybackType.Video, Rate: pi.PlaybackRate);
    }

    static TimelineReport TimelineOf(GSession s) =>
        s.GetTimelineProperties() is { } tl ? new TimelineReport(tl.StartTime.TotalSeconds, tl.EndTime.TotalSeconds, tl.Position.TotalSeconds, tl.LastUpdatedTime) : null;

    /// <summary>A look at the session's timeline, paced with its events (TimelinePacer).</summary>
    void TimelineSoon(string id)
    {
        if (!sessions.ContainsKey(id) || Pacer(id).Event(clock.Now) is not double wait) return;
        Ui.After(wait, () => { if (pacers.TryGetValue(id, out var p)) p.Done(); if (RefreshTimeline(id) && Current?.SessionId == id) Changed?.Invoke(); });
    }

    readonly AdBreaks ads = new();
    readonly Dictionary<string, (string title, string artist, string album, byte[] art)> adProps = new();

    /// <summary>Browsers, where a video's ads come through as tracks of their own.</summary>
    internal static bool IsBrowser(string aumid)
    {
        string a = (aumid ?? "").ToLowerInvariant();
        return a.Contains("chrome") || a.Contains("msedge") || a.Contains("microsoftedge") || a.Contains("firefox")
            || a.Contains("brave") || a.Contains("opera") || a.Contains("vivaldi");
    }

    /// <summary>Checks on a held ad once its wait is up (AdBreaks).</summary>
    void WatchAd(string id)
    {
        double until = ads.Until(id);
        if (double.IsNaN(until)) return;
        Ui.After(Math.Max(0.05, until - clock.Now + 0.05), () =>
        {
            if (ads.Expired(id, clock.Now)) { Log.D("media", "what played instead of the video went on: it's shown"); ReleaseAd(id); }
            else if (ads.Holding(id) && ads.Until(id) > until) WatchAd(id);
        });
    }

    /// <summary>The held titles weren't an ad after all: they show now (as a new track).</summary>
    void ReleaseAd(string id)
    {
        if (infos.TryGetValue(id, out var m) && adProps.Remove(id, out var p)) ApplyProps(id, m, p.title, p.artist, p.album, p.art);
        adProps.Remove(id);
        RefreshPlayback(id);
        RefreshTimeline(id);
        Choose();
        Changed?.Invoke();
    }

    async Task RefreshProps(string id)
    {
        if (!sessions.TryGetValue(id, out var s)) return;
        try
        {
            var p = await s.TryGetMediaPropertiesAsync().AsTask().ConfigureAwait(false);
            byte[] art = null;
            if (p?.Thumbnail != null)
            {
                try
                {
                    using var stream = await p.Thumbnail.OpenReadAsync().AsTask().ConfigureAwait(false);
                    if (stream.Size > 0 && stream.Size < 8_000_000)
                    {
                        using var ns = stream.AsStreamForRead();
                        using var ms = new MemoryStream();
                        await ns.CopyToAsync(ms).ConfigureAwait(false);
                        art = ms.ToArray();
                    }
                }
                catch (Exception ex) { Log.D("media", $"thumbnail read failed for {id}: {ex.Message}"); }
            }
            string title = Name(p?.Title), artist = Name(p?.Artist), album = Name(p?.AlbumTitle);
            Ui.Post(() =>
            {
                if (!infos.TryGetValue(id, out var m)) return;
                switch (ads.Props(id, m, title.Trim(), artist.Trim(), IsBrowser(id), clock.Now))
                {
                    case AdBreaks.Verdict.Hold:
                        adProps[id] = (title, artist, album, art);
                        // the video's progress stays where the ad cut in
                        m.Position = m.LivePosition(clock.Now); m.PositionStamp = clock.Now; m.Rate = 0;
                        Log.D("media", $"[{m.AppName}] an ad, it seems ({Log.Private(title.Trim())}): the video stays on the island");
                        WatchAd(id);
                        Changed?.Invoke();
                        return;
                    case AdBreaks.Verdict.Back:
                        adProps.Remove(id);
                        Log.D("media", $"[{m.AppName}] the hold is over: what plays now is shown");
                        ApplyProps(id, m, title, artist, album, art);
                        RefreshPlayback(id);
                        RefreshTimeline(id);
                        return;
                }
                ApplyProps(id, m, title, artist, album, art);
            });
        }
        catch (Exception ex) { Log.D("media", $"properties failed for {id}: {ex.Message}"); }
    }

    /// <summary>
    /// A title as one line. Some sites give a whole post as their video's title, line breaks and all: the lines above and
    /// below the first showed cut off along the island's edges.
    /// </summary>
    internal static string Name(string s) => App.Alerts.Cap(App.Alerts.OneLine(s), 240);

    readonly Dictionary<string, int> lengthTries = new();
    static readonly double[] LengthRetries = { 1, 3, 8 };

    void ApplyProps(string id, MediaInfo m, string title, string artist, string album, byte[] art)
    {
        string oldKey = m.TrackKey;
        var before = Clone(m);
        m.Title = title.Trim(); m.Artist = artist.Trim(); m.Album = album.Trim();
        // YouTube in a browser reports "Channel" as artist and nothing else; fine as is
        if (art != null)
        {
            string key = id + ":" + art.Length + ":" + Hash(art);
            if (key != m.ArtKey) { m.Art = art; m.ArtKey = key; m.Palette = PaletteOf(art); }
        }
        else if (oldKey != m.TrackKey) { m.Art = null; m.ArtKey = ""; m.Palette = null; }
        Log.D("media", $"[{m.AppName}] {Log.Private(m.Title)} - {Log.Private(m.Artist)} art={(m.Art?.Length ?? 0)}B");
        // a new item's length is read once it's there: the timeline read as the session appeared can come
        // before the browser knows it, and with its event missed the video showed "LIVE" all the way through
        if (oldKey != m.TrackKey) { lengthTries[id] = 0; TimelineSoon(id); }
        if (Current?.SessionId == id && oldKey != m.TrackKey && !string.IsNullOrEmpty(m.Title)) TrackChanged?.Invoke(before, m);
        Choose();
        Changed?.Invoke();
    }

    void RefreshPlayback(string id)
    {
        if (!sessions.TryGetValue(id, out var s) || !infos.TryGetValue(id, out var m)) return;
        try
        {
            var pi = Reports(id).Playback(() => PlaybackOf(s));
            if (pi == null)   // the app was mid-change: ask again in a moment, once
            {
                if (retrying.Add(id)) Ui.After(0.3, () => { RefreshPlayback(id); Choose(); });
                return;
            }
            retrying.Remove(id);
            bool was = m.Playing;
            double before = m.LivePosition(clock.Now);   // where it had got to, before this report re-anchors it
            bool reported = pi.Playing;
            m.Playing = id == heldPlayingFor ? Hold<bool>(reported, heldPlaying, clock.Now, ref playingHoldUntil) ?? reported : reported;
            if (m.Playing && !was) m.PlayingSince = clock.Now;
            else if (!m.Playing) m.PlayingSince = double.NaN;
            m.CanNext = pi.CanNext; m.CanPrev = pi.CanPrev; m.CanSeek = pi.CanSeek; m.CanPlayPause = pi.CanPlayPause;
            int? repeat = pi.Repeat;
            bool mine = id == heldFor;
            m.Shuffle = Hold(pi.Shuffle, mine ? heldShuffle : null, clock.Now, ref shuffleHoldUntil);
            m.Repeat = Hold(repeat, mine ? heldRepeat : null, clock.Now, ref repeatHoldUntil) ?? -1;
            m.IsVideo = pi.IsVideo;
            m.Rate = ads.Holding(id) ? 0 : pi.Rate ?? 1;   // held under an ad: the video's progress waits
            PlaybackChanged(m, was, before, pi.Stopped && !ads.Holding(id));   // an ad stopping isn't the video ending
            if (was != m.Playing)
            {
                Log.D("media", $"[{m.AppName}] {(m.Playing ? "playing" : "paused")}");
                // re-anchor the extrapolated position at the moment of the change
                m.Position = m.LivePosition(clock.Now); m.PositionStamp = clock.Now;
                RefreshTimeline(id);
            }
        }
        catch (Exception ex) { Log.D("media", $"playback info failed for {id}: {ex.Message}"); }
    }

    /// <summary>Whether it can be heard: false only for one measured silent (Spotify playing at 0%); one just started counts as heard.</summary>
    public bool Audible(MediaInfo m) => m != null && Heard(m) != false;
    public bool HeardNow(MediaInfo m) => m != null && Heard(m) == true;

    /// <summary>How close to its end (seconds) a pause counts as the media running out.</summary>
    internal const double EndSlack = 2.5;

    /// <summary>
    /// A session's playing state was read. Paused part way, it stays what the island shows for as long as it's
    /// open; stopped, or paused at its very end, it has ended: it stays a minute with a check (even if its app
    /// closes the session, as a YouTube tab does when its video ends), unless something you can hear starts.
    /// </summary>
    /// <param name="before">its position just before this report (extrapolated while it played)</param>
    /// <param name="stopped">the app said Stopped rather than Paused</param>
    /// <summary>Another session took this entry's place (a browser tab closed): nothing of the old one's end carries over.</summary>
    internal void TookOver(MediaInfo m)
    {
        m.Ended = false; m.EndedAt = double.NaN;
        if (ReferenceEquals(endedShown, m)) endedShown = null;
    }

    internal void PlaybackChanged(MediaInfo m, bool was, double before, bool stopped)
    {
        if (m.Playing) { m.Ended = false; m.EndedAt = double.NaN; if (ReferenceEquals(endedShown, m)) endedShown = null; LastPlayingAt = clock.Now; return; }
        if (!was) return;
        // the moment it paused counts as its last moment of playing: before, a video that had played for ten
        // minutes without a report looked like it stopped ten minutes ago, and its pill went at once
        LastPlayingAt = clock.Now;
        m.Ended = stopped || (m.Duration > 5 && before >= m.Duration - EndSlack)
            || (m.Duration <= 0 && lengthGone.id == m.SessionId && clock.Now - lengthGone.at < ClosesWithItsEnd);
        if (!m.Ended) return;
        Log.D("media", $"[{m.AppName}] reached its end");
        m.EndedAt = clock.Now;
        if (ReferenceEquals(Current, m)) endedShown = m;
        // the minute is up: the island lets it go (to what's playing, or the eyes)
        Ui.After(MediaShown.EndedFor + 0.05, () => { Choose(); });
        Changed?.Invoke();
    }

    /// <summary>
    /// What's shown ended and you've seen it: it goes now, as if its minute were up (to what else is playing, or the
    /// eyes). Played again, it would have stopped being ended, so a replay is never dismissed.
    /// </summary>
    public void DismissEnded()
    {
        var m = Current;
        if (m is not { Playing: false, Ended: true } || double.IsNaN(m.EndedAt)) return;
        m.EndedAt = clock.Now - MediaShown.EndedFor - 0.01;
        if (ReferenceEquals(endedShown, m)) endedShown = null;
        Log.D("media", $"[{m.AppName}] ended and seen: it goes now");
        Choose();
        Changed?.Invoke();
    }

    /// <summary>What ended on the island, kept on it for a minute even once its session closes.</summary>
    MediaInfo endedShown;

    /// <summary>
    /// A session closed while it was still playing, as far as it had said. A browser closes a video's session as the
    /// video ends, and now and then Windows says the session is gone before its pause is read (or the pause never
    /// comes): the end was only looked for at a pause, so those videos went straight to the eyes without their check.
    /// Closing is the last word on it: at its end, it has ended; part way, its tab was closed and it just goes.
    /// </summary>
    internal void ClosedPlaying(MediaInfo m)
    {
        if (!m.Playing) return;
        double before = m.LivePosition(clock.Now);
        m.Playing = false; m.PlayingSince = double.NaN;
        PlaybackChanged(m, true, before, false);
        m.Position = before; m.PositionStamp = clock.Now;
    }

    /// <summary>
    /// When a playing item's length went away at its very end (monotonic seconds): a browser clears a finished
    /// video's timeline before it says the video paused, and against a length of zero nothing ever reaches its end.
    /// </summary>
    (string id, double at) lengthGone;
    internal void LengthChanged(MediaInfo m, double predicted, double oldLength)
    {
        if (m.Duration <= 0 && m.Playing && oldLength > 5 && predicted >= oldLength - EndSlack) lengthGone = (m.SessionId, clock.Now);
    }

    /// <summary>A session that closes this soon after its media ended closed because it ended (YouTube does).</summary>
    internal const double ClosesWithItsEnd = 5;

    /// <summary>
    /// A session closed. Media that ended and was then closed (the tab shut, another page opened, the browser quit)
    /// goes at once instead of waiting out its minute with the check. A session closing as its media ends is the app
    /// tidying up (a YouTube tab does), and the check still shows for its minute, as before.
    /// </summary>
    internal void Closed(MediaInfo m)
    {
        if (!ReferenceEquals(endedShown, m) || double.IsNaN(m.EndedAt) || clock.Now - m.EndedAt < ClosesWithItsEnd) return;
        endedShown = null;
        Log.D("media", $"{m.AppName}'s ended media was closed: it goes now");
    }

    /// <summary>
    /// Whether the island keeps showing what just ended instead of <paramref name="pick"/>: for a minute, unless
    /// something you can hear plays. A YouTube tab closes its session as its video ends, and the island moved to
    /// Spotify playing at 0% at once; the check never showed.
    /// </summary>
    bool KeepsEnded(MediaInfo pick)
    {
        var e = endedShown;
        if (e == null) return false;
        if (e.Playing || !e.Ended || double.IsNaN(e.EndedAt) || clock.Now - e.EndedAt >= MediaShown.EndedFor) { endedShown = null; return false; }
        if (ReferenceEquals(pick, e)) return false;
        if (pick != null && pick.Playing && Heard(pick) != false) { endedShown = null; return false; }   // you're listening to something else
        return true;
    }

    /// <summary>Re-reads the session's timeline; true if that moved what the island shows.</summary>
    bool RefreshTimeline(string id)
    {
        if (!sessions.TryGetValue(id, out var s) || !infos.TryGetValue(id, out var m)) return false;
        try
        {
            double predicted = m.LivePosition(clock.Now), oldDuration = m.Duration;
            Pacer(id).Read(clock.Now);
            var tl = Reports(id).Timeline(() => TimelineOf(s));
            if (tl == null) return false;   // Windows has none for a moment (a track changing): read again next time
            double start = tl.Start, end = tl.End;
            if (ads.Holding(id))
            {
                // the ad's timeline: the video's stays as it was
                if (ads.Timeline(id, end - start, tl.Position - start, clock.Now)) { Log.D("media", $"[{m.AppName}] too long for an ad ({end - start:0} s): it's shown"); ReleaseAd(id); }
                else WatchAd(id);
                return false;
            }
            timelineStart[id] = start;
            m.Duration = Math.Max(0, end - start);
            LengthChanged(m, predicted, oldDuration);
            if (Math.Abs(m.Duration - oldDuration) > 0.5) Log.D("media", $"[{m.AppName}] length {(m.Duration > 0 ? TimeSpan.FromSeconds(m.Duration).ToString(@"h\:mm\:ss") : "none (live, or not known yet)")}");
            // playing with no length yet: asked again a few times before it's taken as live
            if (m.Duration <= 0 && m.Playing && lengthTries.TryGetValue(id, out int tries) && tries < LengthRetries.Length)
            {
                lengthTries[id] = tries + 1;
                Ui.After(LengthRetries[tries], () => TimelineSoon(id));
            }
            double pos = tl.Position - start;
            // Apps report the position as of LastUpdatedTime; move it to "now".
            double age = (DateTimeOffset.Now - tl.At).TotalSeconds;
            if (age < 0 || age > 86400 || tl.At.Year < 2000) age = 0;
            if (id == seekFor)
            {
                double target = seekTo + (m.Playing ? clock.Now - seekAt : 0), reported = pos + (m.Playing ? age : 0);
                if (StaleAfterSeek(target, reported, clock.Now, seekHoldUntil)) return false;   // from before the seek: keep the bar where it was sent
                seekFor = null;   // it arrived (or the hold ran out): reports are believed again
            }
            m.Position = Math.Max(0, pos);
            m.PositionStamp = clock.Now - (m.Playing ? age : 0);
            return TimelineMoved(predicted, m.LivePosition(clock.Now), oldDuration, m.Duration);
        }
        catch (Exception ex) { Log.D("media", $"timeline failed for {id}: {ex.Message}"); return false; }
    }

    /// <summary>
    /// Whether a timeline report changes anything on screen. Spotify reports its
    /// position every four or five seconds, paused or not, and the progress bar
    /// already extrapolates between reports - so a report that agrees with that
    /// is news to nobody. Treating every one as a change re-laid-out and redrew
    /// the resting island each time, which also counted as activity and kept
    /// re-arming the idle trim: a full GC every 4.5 s, all day. Only a seek (more
    /// than a second off the prediction) or a new duration counts.
    /// </summary>
    internal static bool TimelineMoved(double predicted, double reported, double oldDuration, double newDuration) =>
        Math.Abs(reported - predicted) > 1.0 || Math.Abs(newDuration - oldDuration) > 0.5;

    void Choose()
    {
        if (PinReleased(pinned, pinnedAt, infos.Values)) { Log.D("media", "another app started playing: the hand-picked one lets go"); pinned = null; }
        var ignored = Ignored();
        var (pick, recheckAt) = Pick(Current, infos.Values.ToList(), pinned, SafeCurrentId(), i => IsIgnored(i, ignored), clock.Now, Heard);
        if (KeepsEnded(pick)) pick = endedShown;
        Ui.Cancel(ref recheck);
        if (!double.IsNaN(recheckAt)) recheck = Ui.After(Math.Max(0.05, recheckAt - clock.Now + 0.02), Choose);
        if (!ReferenceEquals(pick, Current))
        {
            var old = Current;
            Current = pick;
            Log.D("media", $"showing {(pick == null ? "nothing" : pick.AppName + ": " + Log.Private(pick.Title))}");
            if (pick != null && !string.IsNullOrEmpty(pick.Title) && old?.TrackKey != pick.TrackKey) TrackChanged?.Invoke(old, pick);
        }
        Changed?.Invoke();
    }

    /// <summary>How long a session that just started playing has to keep playing before it takes over the island.</summary>
    internal const double Settle = 1.5, PlaceholderSettle = 4;

    /// <summary>
    /// Which session to show: one the user picked; else whatever is playing
    /// (Windows' "current" is often a paused tab); else Windows' current.
    /// Among those playing, one that can be heard comes first: Windows makes
    /// a session "current" when its track changes, so Spotify playing at 0%
    /// took the island from the video being watched at every new song.
    ///
    /// A session that has only just started playing doesn't take over from the
    /// one on screen until it has kept playing a moment (longer if it's only a
    /// "site is playing media" placeholder). Hovering videos on a profile page
    /// opens and closes a session every few hundred ms; without the wait the
    /// island switched to it and back each time, re-coloring its glow on every
    /// switch, two or three times a second. Returns the pick and, while a
    /// newcomer is waiting, when to look again (NaN otherwise).
    /// </summary>
    internal static (MediaInfo pick, double recheckAt) Pick(MediaInfo current, IReadOnlyList<MediaInfo> all, string pinned,
        string windowsCurrent, Func<MediaInfo, bool> ignored, double now, Func<MediaInfo, bool?> heard = null)
    {
        heard ??= _ => null;
        if (pinned != null && all.FirstOrDefault(i => i.SessionId == pinned) is { } pin) return (pin, double.NaN);
        var cand = all.Where(i => !ignored(i) && !string.IsNullOrEmpty(i.Title)).ToList();
        bool currentAlive = current != null && cand.Contains(current);
        // 4 playing and heard, 3 playing where Isola can't measure it (counted as heard, as before),
        // 2 the one on screen whatever it's doing (pausing it mustn't swap it for something silent),
        // 1 playing but silent (Spotify at 0% in its own app), 0 the rest
        int Rank(MediaInfo i)
        {
            if (i.Playing) { var h = heard(i); if (h == true) return 4; if (h == null) return 3; }
            if (ReferenceEquals(i, current)) return 2;
            return i.Playing ? 1 : 0;
        }
        // ties: among those playing aloud, the one started last (starting something is a choice);
        // otherwise the one on screen, then the one Windows calls current
        bool Before(MediaInfo a, MediaInfo b, int r)
        {
            if (r >= 3)
            {
                double sa = double.IsNaN(a.PlayingSince) ? double.NegativeInfinity : a.PlayingSince;
                double sb = double.IsNaN(b.PlayingSince) ? double.NegativeInfinity : b.PlayingSince;
                if (sa != sb) return sa > sb;
            }
            if (ReferenceEquals(a, current)) return true;
            if (ReferenceEquals(b, current)) return false;
            return a.SessionId == windowsCurrent && b.SessionId != windowsCurrent;
        }
        MediaInfo want = null; int best = -1;
        foreach (var i in cand)
        {
            int r = Rank(i);
            if (r > best || (r == best && Before(i, want, r))) { want = i; best = r; }
        }
        if (want == null)
        {
            var c = all.FirstOrDefault(i => i.SessionId == windowsCurrent);
            if (c != null && !ignored(c)) want = c;
        }
        // something that has only just started playing waits a moment before it takes over (a site's previews
        // open and close sessions every few hundred ms; without the wait the island flickered between them)
        if (currentAlive && want != null && !ReferenceEquals(want, current) && want.Playing)
        {
            // the one on screen is paused or silent and this one can be heard: it's what's being listened to, so it
            // shows now (it waited 1.5 s like a preview, which felt stuck when switching back and forth). Not for a
            // site's placeholder: hovering videos on a profile opens and closes those every 0.7 s, sound or not, and
            // the island flipped to each and back; those keep their full wait. Muted previews aren't heard, so wait too.
            if (!want.IsPlaceholder && heard(want) == true && (!current.Playing || heard(current) == false)) return (want, double.NaN);
            double settle = want.IsPlaceholder && !current.IsPlaceholder ? PlaceholderSettle : Settle;
            double since = double.IsNaN(want.PlayingSince) ? now : want.PlayingSince;
            if (now - since < settle) return (current, since + settle);
        }
        return (want, double.NaN);
    }

    static bool IsIgnored(MediaInfo i, IReadOnlyCollection<string> ignored) =>
        ignored.Any(x => !string.IsNullOrWhiteSpace(x) && (i.SessionId.Contains(x, StringComparison.OrdinalIgnoreCase) || i.AppName.Contains(x, StringComparison.OrdinalIgnoreCase)));

    string SafeCurrentId() { try { return mgr?.GetCurrentSession()?.SourceAppUserModelId; } catch { return null; } }

    GSession Target() => Current != null && sessions.TryGetValue(Current.SessionId, out var s) ? s : null;

    // Commands go to the app one after another: sent side by side, a quick
    // double click could reach Spotify in the wrong order.
    Task queue = Task.CompletedTask;

    void Do(string what, Func<GSession, Windows.Foundation.IAsyncOperation<bool>> op)
    {
        var s = Target();
        if (s == null) return;
        queue = queue.ContinueWith(async _ =>
        {
            try
            {
                bool ok = await op(s).AsTask().ConfigureAwait(false);
                Log.D("media", $"{what} -> {(ok ? "ok" : "refused by app")}");
            }
            catch (Exception ex) { Log.W("media", $"{what} failed: {ex.Message}"); }
        }, TaskScheduler.Default).Unwrap();
    }

    // What the user just chose for shuffle and repeat, held over the app's
    // reports for a few seconds. Right after a change Spotify still reports the
    // old value for a moment; taking that report undid the button, and a second
    // click a second later started from the stale state - so two clicks on
    // shuffle sent "on" twice, and three on repeat left it off instead of on
    // repeat-one (both seen in practice).
    string heldFor;
    bool? heldShuffle; int? heldRepeat;
    double shuffleHoldUntil, repeatHoldUntil;
    const double HoldSeconds = 3;

    /// <summary>The value to show: the held choice until the app reports the same or the hold runs out, then the app's.</summary>
    internal static T? Hold<T>(T? reported, T? held, double now, ref double holdUntil) where T : struct
    {
        if (held == null || now >= holdUntil) return reported;
        if (reported.HasValue && reported.Value.Equals(held.Value)) { holdUntil = 0; return reported; }
        return held;
    }

    // what play/pause asked for, held a moment against the app's late or repeated reports
    bool? heldPlaying; string heldPlayingFor; double playingHoldUntil;
    internal const double PlayHold = 1.5;

    /// <summary>
    /// Play or pause the shown session. The button answers at once; what was asked is sent as "play" or
    /// "pause", not "toggle" (a toggle sent while the app's report lagged flipped it the wrong way), held
    /// against stale reports for a moment, then read back from the app in case it never says.
    /// </summary>
    public void PlayPause()
    {
        var m = Current;
        if (m == null) return;
        bool play = !m.Playing;
        m.Position = m.LivePosition(clock.Now); m.PositionStamp = clock.Now;
        m.Playing = play; m.PlayingSince = play ? clock.Now : double.NaN;
        heldPlaying = play; heldPlayingFor = m.SessionId; playingHoldUntil = clock.Now + PlayHold;
        Changed?.Invoke();
        var s = Target();
        if (s != null)
            queue = queue.ContinueWith(async _ =>
            {
                try
                {
                    bool ok = await (play ? s.TryPlayAsync() : s.TryPauseAsync()).AsTask().ConfigureAwait(false);
                    if (!ok) ok = await s.TryTogglePlayPauseAsync().AsTask().ConfigureAwait(false);   // apps that only know "toggle"
                    Log.D("media", $"{(play ? "play" : "pause")} -> {(ok ? "ok" : "refused by app")}");
                }
                catch (Exception ex) { Log.W("media", $"play/pause failed: {ex.Message}"); }
            }, TaskScheduler.Default).Unwrap();
        string id = m.SessionId;
        Ui.After(0.4, () => { RefreshPlayback(id); Choose(); });
        Ui.After(PlayHold + 0.2, () => { RefreshPlayback(id); Choose(); });
    }
    public void Next() { AskedFor(); Do("next", s => s.TrySkipNextAsync()); }
    public void Previous() { AskedFor(); Do("previous", s => s.TrySkipPreviousAsync()); }
    void AskedFor() { if (Current is { } m) ads.Asked(m.SessionId, clock.Now); }
    // where a seek went, held a moment against reports from before the app applied it
    double seekTo, seekAt, seekHoldUntil; string seekFor;
    internal const double SeekHold = 1.5;

    /// <summary>
    /// A report after a seek that's still far from where it was sent: the app hasn't applied it yet. Held
    /// against for <see cref="SeekHold"/>, it would move the bar back for a moment (the flicker).
    /// </summary>
    internal static bool StaleAfterSeek(double target, double reported, double now, double holdUntil) => now < holdUntil && Math.Abs(reported - target) > 1.5;

    public void Seek(double seconds)
    {
        var m = Current; if (m == null) return;
        m.Position = seconds; m.PositionStamp = clock.Now;
        seekTo = seconds; seekAt = clock.Now; seekFor = m.SessionId; seekHoldUntil = clock.Now + SeekHold;
        Changed?.Invoke();
        // the start from the last read (one timeline read fewer, see TimelinePacer)
        double start = timelineStart.TryGetValue(m.SessionId, out var st) ? st : 0;
        Do($"seek {seconds:0.0}s", s => s.TryChangePlaybackPositionAsync((long)((start + seconds) * 10_000_000)));
    }
    public void ToggleShuffle()
    {
        var m = Current; if (m?.Shuffle == null) return;
        bool want = !(m.Shuffle ?? false);
        m.Shuffle = want; heldFor = m.SessionId; heldShuffle = want; shuffleHoldUntil = clock.Now + HoldSeconds;
        Changed?.Invoke();
        Do($"shuffle {want}", s => s.TryChangeShuffleActiveAsync(want));
    }
    public void CycleRepeat()
    {
        var m = Current; if (m == null) return;
        // off -> all -> one -> off, as in Spotify; the button shows the new state at once
        var next = m.Repeat switch { 0 => Windows.Media.MediaPlaybackAutoRepeatMode.List, 2 => Windows.Media.MediaPlaybackAutoRepeatMode.Track, _ => Windows.Media.MediaPlaybackAutoRepeatMode.None };
        m.Repeat = next switch { Windows.Media.MediaPlaybackAutoRepeatMode.List => 2, Windows.Media.MediaPlaybackAutoRepeatMode.Track => 1, _ => 0 };
        heldFor = m.SessionId; heldRepeat = m.Repeat; repeatHoldUntil = clock.Now + HoldSeconds;
        Changed?.Invoke();
        Do($"repeat {next}", s => s.TryChangeAutoRepeatModeAsync(next));
    }
    public void Select(string sessionId) { pinned = sessionId; pinnedAt = clock.Now; Choose(); }
    double pinnedAt;

    /// <summary>
    /// A session picked by hand stays on the island until another one starts playing: starting something is
    /// a choice too, so the island then goes back to showing what can be heard.
    /// </summary>
    internal static bool PinReleased(string pinned, double pinnedAt, IEnumerable<MediaInfo> all) =>
        pinned != null && all.Any(i => i.SessionId != pinned && i.Playing && !double.IsNaN(i.PlayingSince) && i.PlayingSince > pinnedAt);

    // ---- helpers -----------------------------------------------------------

    static MediaInfo Clone(MediaInfo m) => new() { SessionId = m.SessionId, AppName = m.AppName, Title = m.Title, Artist = m.Artist, Album = m.Album, Art = m.Art, ArtKey = m.ArtKey, Palette = m.Palette };

    static int Hash(byte[] b)
    {
        unchecked { int h = 17; for (int i = 0; i < b.Length; i += Math.Max(1, b.Length / 512)) h = h * 31 + b[i]; return h; }
    }

    public static string FriendlyApp(string aumid)
    {
        if (string.IsNullOrEmpty(aumid)) return "Media";
        string a = aumid.ToLowerInvariant();
        if (a.Contains("spotify")) return "Spotify";
        if (a.Contains("chrome")) return "Chrome";
        if (a.Contains("msedge") || a.Contains("microsoftedge")) return "Edge";
        if (a.Contains("firefox")) return "Firefox";
        if (a.Contains("plex")) return "Plex";
        if (a.Contains("vlc")) return "VLC";
        if (a.Contains("applemusic") || a.Contains("apple.music")) return "Apple Music";
        if (a.Contains("zunemusic") || a.Contains("media.player")) return "Media Player";
        if (a.Contains("youtube")) return "YouTube";
        try
        {
            var info = Windows.ApplicationModel.AppInfo.GetFromAppUserModelId(aumid);
            if (!string.IsNullOrWhiteSpace(info?.DisplayInfo?.DisplayName)) return info.DisplayInfo.DisplayName;
        }
        catch { }
        string n = Path.GetFileNameWithoutExtension(aumid.Split('!')[0].Split('\\')[^1]);
        return n.Length > 0 ? char.ToUpperInvariant(n[0]) + n[1..] : "Media";
    }

    /// <summary>Up to three vivid dominant colors of the artwork, for the glow and accents.</summary>
    public static Color4[] PaletteOf(byte[] img)
    {
        try
        {
            var px = Gfx.DecodeImage(img, frame =>
            {
                using var scaler = Gfx.Wic.CreateBitmapScaler();
                scaler.Initialize(frame, 24, 24, BitmapInterpolationMode.Fant);
                using var conv = Gfx.Wic.CreateFormatConverter();
                conv.Initialize(scaler, PixelFormat.Format32bppBGRA, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom);
                var buf = new byte[24 * 24 * 4];
                conv.CopyPixels(24 * 4, buf);
                return buf;
            });
            var (hues, (gr, gg, gb, gw)) = ByHue(px);
            var top = hues.Where(x => x.w > 0.4).Take(3).Select(Vivid).ToList();
            if (top.Count == 0 && gw == 0) return null;
            if (top.Count == 0) top.Add(Col.Vivid(new Color4((float)(gr / gw), (float)(gg / gw), (float)(gb / gw), 1), 0.5f, 1.2f));
            while (top.Count < 3) top.Add(Col.Mix(top[0], top[^1], 0.5f));
            return top.ToArray();
        }
        catch (Exception ex) { Log.D("media", "palette failed: " + ex.Message); return null; }
    }

    static Color4 Vivid((double r, double g, double b, double w) x) => Col.Vivid(new Color4((float)(x.r / x.w), (float)(x.g / x.w), (float)(x.b / x.w), 1), 0.55f, 1.3f);

    /// <summary>A picture's colors (BGRA) as a coarse histogram over hues, the strongest first, and the sum of all it shows.</summary>
    static (List<(double r, double g, double b, double w)> hues, (double r, double g, double b, double n) all) ByHue(byte[] px)
    {
        // weighted by saturation, so what's picked is what makes the cover recognizable, not the black border
        var buckets = new (double r, double g, double b, double w)[12];
        double gr = 0, gg = 0, gb = 0, gw = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            // app icons are mostly transparent corners, whose color means nothing
            if (px[i + 3] < 128) continue;
            double b = px[i] / 255.0, g = px[i + 1] / 255.0, r = px[i + 2] / 255.0;
            double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
            double sat = mx <= 0 ? 0 : (mx - mn) / mx;
            gr += r; gg += g; gb += b; gw++;
            if (mx < 0.12 || sat < 0.18) continue;
            double w = sat * sat * mx;
            int k = (int)(HueOf(r, g, b, mx, mn) / 30) % 12;
            buckets[k].r += r * w; buckets[k].g += g * w; buckets[k].b += b * w; buckets[k].w += w;
        }
        return (buckets.OrderByDescending(x => x.w).ToList(), (gr, gg, gb, gw));
    }

    /// <summary>The color an app's icon (BGRA) is known by; null for one that's black, white or grey but for a speck.</summary>
    internal static Color4? IconColor(byte[] px)
    {
        var (hues, all) = ByHue(px);
        return all.n > 0 && hues[0].w > all.n * 0.03 ? Vivid(hues[0]) : null;
    }

    static double HueOf(double r, double g, double b, double mx, double mn)
    {
        double d = mx - mn; if (d <= 0) return 0;
        double h = mx == r ? (g - b) / d % 6 : mx == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h *= 60; return h < 0 ? h + 360 : h;
    }
}

/// <summary>What a session said about its playing, copied out of Windows' object. Repeat: 1 one, 2 all, 0 off, -1 not said.</summary>
internal sealed record PlaybackReport(bool Playing, bool Stopped, bool CanNext, bool CanPrev, bool CanSeek, bool CanPlayPause, int? Repeat, bool? Shuffle, bool IsVideo, double? Rate);

/// <summary>What a session said about its timeline, in seconds, as of <paramref name="At"/>.</summary>
internal sealed record TimelineReport(double Start, double End, double Position, DateTimeOffset At);

/// <summary>
/// What one media session last said, copied at the only moment that's safe. Windows keeps a session's playback info and
/// timeline as one object each: when the app reports a change it frees the old one, makes the new one, then raises the
/// event, with no lock anywhere. Asked from another thread at that moment, it hands over freed memory, and Isola is
/// gone (access violations in GetPlaybackInfo, heap corruption when a timeline is let go of). Isola asked after each
/// event, on its own thread, just as the next change of a burst was on its way.
/// A session's events come one after another, and it changes nothing until each has returned: asked inside the event,
/// the object can't be replaced meanwhile. Nothing is lost by keeping the copy, since Windows' own answer only changes
/// with an event too. Only what a session says before its first event is asked for outside one, once.
/// </summary>
internal sealed class SessionReports
{
    PlaybackReport playback;
    TimelineReport timeline;

    /// <summary>In the session's own event, on the thread it came on.</summary>
    public void PlaybackEvent(Func<PlaybackReport> ask) { try { Volatile.Write(ref playback, ask()); } catch { } }
    public void TimelineEvent(Func<TimelineReport> ask) { try { Volatile.Write(ref timeline, ask()); } catch { } }

    /// <summary>What it last said; Windows is asked only while it has said nothing yet.</summary>
    public PlaybackReport Playback(Func<PlaybackReport> ask) => Volatile.Read(ref playback) ?? FirstOf(ref playback, ask());
    public TimelineReport Timeline(Func<TimelineReport> ask) => Volatile.Read(ref timeline) ?? FirstOf(ref timeline, ask());

    /// <summary>The first answer, unless an event came with a newer one while it was asked for.</summary>
    static T FirstOf<T>(ref T kept, T asked) where T : class => asked == null ? kept : Interlocked.CompareExchange(ref kept, asked, null) ?? asked;
}

/// <summary>
/// Paces looks at a session's timeline: players send timeline events in bursts (a browser several a second), and each
/// one would redo the island's progress. A burst is one look, a moment after it settles, and at most one a second; the
/// position is extrapolated between.
/// </summary>
internal sealed class TimelinePacer
{
    /// <summary>How long a burst must settle before the read.</summary>
    public const double Quiet = 0.3;
    /// <summary>The least time between two looks at one session's timeline.</summary>
    public const double MinGap = 1.0;
    double lastRead = double.NegativeInfinity;
    bool pending;

    /// <summary>A timeline event: seconds until the read to schedule, or null when one is already on its way.</summary>
    public double? Event(double now)
    {
        if (pending) return null;
        pending = true;
        return Math.Max(Quiet, lastRead + MinGap - now);
    }

    /// <summary>The scheduled read is happening.</summary>
    public void Done() => pending = false;

    /// <summary>A read happened (scheduled or not).</summary>
    public void Read(double now) => lastRead = now;
}
