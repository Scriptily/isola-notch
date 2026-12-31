using System.Text.Json;
using System.Text.Json.Serialization;

namespace Isola.App;

/// <summary>
/// Every setting, with its default. The settings window edits this; the file
/// in the data folder (isola.config.json, gitignored; see Paths) persists it, and
/// isola.config.example.json is generated from these defaults.
/// Unknown keys are ignored and missing keys take the default, so old configs
/// keep working across versions.
/// </summary>
public sealed class Config
{
    // ---- look -------------------------------------------------------------
    public string Style { get; set; } = "notch";          // "notch" (blends into the top edge) or "pill" (a floating island)
    // the island's look: "aurora" (colored light rising from the lower edge), "glass" (Sea glass: frosted, the desktop
    // blurred behind), "halo" (a lit outline), "tinted" (the body washed in the colors), "graphite" (a lifted grey body), "ink" (no color)
    public string Theme { get; set; } = "aurora";
    public string IdleFace { get; set; } = "eyes";         // "eyes", "clock" or "none"
    public bool EyesFollowCursor { get; set; } = true;
    // either side of the resting island's face: "auto", "none", "date", "time", "battery", "weather", "cpu", "ram", "gpu", "net"
    public string RestLeft { get; set; } = "auto";
    public string RestRight { get; set; } = "auto";
    // the hover card with nothing playing: "auto" (the clock and weather, and a line when the computer is struggling),
    // "clock" (the clock and weather only) or "system" (the clock and how busy the computer is)
    public string HoverShows { get; set; } = "auto";
    public bool Glow { get; set; } = true;                 // colorful rim along the island's lower edge
    public double GlowIntensity { get; set; } = 0.75;
    public string GlowColors { get; set; } = "auto";       // "auto" (album art), "aurora", "sunset", "ocean", "mono", "custom"
    public List<string> GlowCustom { get; set; } = new(DefaultGlowCustom);   // "custom": its three colors, left to right
    internal static readonly string[] DefaultGlowCustom = { "#14D4C4", "#2F6BFF", "#8B5CF6" };
    public bool GlowDrift { get; set; } = true;            // the colors drift slowly left and right
    public double GlowDriftSpeed { get; set; } = 1.0;      // how fast they drift: 0.25 to 3 times the usual pace
    public double GlowDriftRange { get; set; } = 1.0;      // how far they wander: 0.5 to 1.5 times the usual distance
    public double Scale { get; set; } = 1.0;               // whole island, on top of Windows' display scaling
    public bool ReduceMotion { get; set; } = false;        // springs become short cross-fades
    public bool HelloOnLaunch { get; set; } = true;

    // ---- behavior ---------------------------------------------------------
    public bool HoverToExpand { get; set; } = true;
    public int HoverDelayMs { get; set; } = 450;   // of the pointer resting on the island (see Island.ArmPeek)
    public int CollapseDelayMs { get; set; } = 450;
    public double AutoHideMinutes { get; set; } = 5.0;     // 0 = never hide
    public bool StayWhilePlaying { get; set; } = true;     // playing media holds off the auto-hide
    public bool ShowIndicatorWhenHidden { get; set; } = true;
    public int RevealZoneWidth { get; set; } = 200;        // DIPs either side of center the cursor can reveal it from
    public int RevealZoneHeight { get; set; } = 6;
    public string ShowOn { get; set; } = "laptop";         // "laptop" (built-in panel), "primary", or a display's device path
    public bool HideInFullscreen { get; set; } = true;     // the island's screen only
    // out of the way of what's under it, and back by itself (see Island.Watch)
    public bool AsideTyping { get; set; } = true;          // typing in a box behind it
    public bool AsideCtrl { get; set; } = true;            // Ctrl tapped with the pointer on it
    public bool AsideShake { get; set; } = true;           // the mouse shaken across it
    public bool AlertsOverFullscreen { get; set; } = false;
    public bool StartWithWindows { get; set; } = true;
    public bool KeepOnTop { get; set; } = true;

    // ---- keys -------------------------------------------------------------
    public string SearchHotkey { get; set; } = "Alt+Space";
    public string ToggleHotkey { get; set; } = "Ctrl+Alt+I";
    /// <summary>Opens the island with the keyboard on it, to use it without the mouse.</summary>
    public string IslandHotkey { get; set; } = "Win+Alt+I";
    /// <summary>The panel with the clipboard history, emoji and symbols. Off: no shortcut, and Win+V and Win+. stay Windows'.</summary>
    public bool ClipboardPanel { get; set; } = true;
    /// <summary>Opens the clipboard list, in games too (see ClipPanel). Not while Win+V does.</summary>
    public string ClipboardHotkey { get; set; } = "Win+Alt+V";
    /// <summary>Win+V opens Isola's list instead of Windows' own.</summary>
    public bool ClipboardWinV { get; set; } = true;
    /// <summary>Opens the same panel on its emoji, kaomoji and symbols. Not while Win+. does.</summary>
    public string EmojiHotkey { get; set; } = "Win+Alt+.";
    /// <summary>Win+. opens Isola's emoji instead of Windows' own.</summary>
    public bool EmojiWinDot { get; set; } = true;
    /// <summary>The skin tone of the panel's hands and people: 0 none, 1 light to 5 dark.</summary>
    public int EmojiTone { get; set; } = 0;
    /// <summary>Where the list opens: at the "caret", or in the bottom right corner when you aren't typing anywhere, as Windows' does; or always at the "pointer".</summary>
    public string ClipboardAt { get; set; } = "caret";

    /// <summary>Alt+Tab opens Isola's window switcher instead of Windows' own (see WindowSwitcher).</summary>
    public bool AltTab { get; set; } = true;
    /// <summary>The screen it shows on, with either shortcut: the "pointer"'s or the "main" one.</summary>
    public string AltTabScreen { get; set; } = "pointer";
    /// <summary>What Alt+Tab shows: "all" windows or only those on the pointer's "screen". Win+Alt+Tab shows the other of the two.</summary>
    public string AltTabWindows { get; set; } = "all";
    /// <summary>Alt+Tab stays open when its keys are let go, and Ctrl+Alt+Tab goes to the window then; off, it's the other way around, as in Windows.</summary>
    public bool AltTabStays { get; set; } = false;
    /// <summary>With it, Alt and the key over Tab goes through the windows of the app in front.</summary>
    public bool AltTabSameApp { get; set; } = true;

    /// <summary>Isola arranges windows: they stick to each other as they're dragged, and go to sides and layouts (see src/Arrange).</summary>
    public bool Arrange { get; set; } = true;
    /// <summary>How near an edge has to be to pull a dragged window, in pixels at 100%; 0: they don't stick.</summary>
    public int ArrangeDistance { get; set; } = 25;
    /// <summary>Held while dragging, nothing pulls and nothing is offered: "ctrl" or "alt".</summary>
    public string ArrangeFree { get; set; } = "ctrl";
    /// <summary>Let go of in motion, a window slides on.</summary>
    public bool ArrangeSlide { get; set; } = true;
    /// <summary>Pixels between windows that stand beside each other, at 100%.</summary>
    public int ArrangeGap { get; set; } = 8;
    /// <summary>The glass between windows near each other, and around ones that stand together.</summary>
    public bool ArrangeGlass { get; set; } = true;
    /// <summary>A window let go with the glass joined gets the other's height, or its width.</summary>
    public bool ArrangeMatch { get; set; } = true;
    /// <summary>The sides of the screen, and the layouts at its top.</summary>
    public bool ArrangeEdges { get; set; } = true;
    /// <summary>The Windows key and the arrows are Isola's.</summary>
    public bool ArrangeKeys { get; set; } = true;
    /// <summary>With room left beside a window that got a place, the other windows are offered for it.</summary>
    public bool ArrangeAssist { get; set; } = true;

    // ---- live activities --------------------------------------------------
    public bool Media { get; set; } = true;
    public bool MediaWaveform { get; set; } = true;
    public string WaveformStyle { get; set; } = "bars";    // along the island's lower edge: "bars" or "wave"
    public bool Lyrics { get; set; } = true;               // timed lyrics for songs (from LRCLIB) under Now Playing
    public bool ShowOnTrackChange { get; set; } = true;
    public string SpotifyClientId { get; set; } = "";      // your own app at developer.spotify.com; the sign-in itself is kept in spotify.json
    public bool SpotifyVolume { get; set; } = true;        // Spotify's in-app volume under Now Playing
    public List<string> MediaIgnoredApps { get; set; } = new();
    public List<string> PinnedApps { get; set; } = new();   // the launcher's pinned apps, "name|path" (Island.PinnedApps)
    public bool BluetoothAlerts { get; set; } = true;
    public bool AirPods { get; set; } = true;
    public bool DisplayAlerts { get; set; } = true;
    public bool BatteryAlerts { get; set; } = true;
    public int LowBatteryPercent { get; set; } = 20;
    /// <summary>A notice when the computer has struggled for a minute (the processor maxed, memory or the Windows drive nearly full, a part hot).</summary>
    public bool PerfAlerts { get; set; } = false;
    public bool VolumeHud { get; set; } = true;
    /// <summary>Scrolling over the resting or hover island turns the volume.</summary>
    public bool ScrollVolume { get; set; } = true;
    public bool CapsLockHud { get; set; } = true;
    public bool KeyboardLayoutHud { get; set; } = true;
    /// <summary>The island shows notifications in place of Windows, whose own banners are off meanwhile: each one appears once, never twice.</summary>
    public bool Notifications { get; set; } = true;
    public bool NotificationPreviews { get; set; } = true;
    /// <summary>A voice made on this PC reads them out (its files are downloaded once this is on).</summary>
    public bool Announce { get; set; } = false;
    /// <summary>The voices picked (Voices.All's keys), one for each language it reads, the main one first; none yet: chosen as it's turned on.</summary>
    public List<string> AnnounceVoices { get; set; } = new();
    public string AnnounceRead { get; set; } = "title";       // "app", "title" (the app and the title) or "message" (all of it)
    /// <summary>Calls, timers, reminders, events, a low battery and agents are said too, not only notifications.</summary>
    public bool AnnounceMore { get; set; } = true;
    /// <summary>How loud the voice is beside the chimes, as it's heard: 0.5 is half as loud, 1.5 half as loud again.</summary>
    public double AnnounceLevel { get; set; } = 1;
    public bool AnnounceInGames { get; set; } = false;
    public bool AnnounceOnlyHeadphones { get; set; } = false;
    /// <summary>What an output really is, where Windows has it wrong: its id, and "headphones" or "speakers".</summary>
    public Dictionary<string, string> OutputKinds { get; set; } = new();
    /// <summary>The Sound tab shows how loud the microphone is with no app using it, by listening while the tab is open.</summary>
    public bool MicLevel { get; set; } = false;
    /// <summary>The island's own sounds: master switch and level (0..1).</summary>
    public bool Sounds { get; set; } = true;
    /// <summary>How loud Isola's sounds are, as a multiple of the level they were tuned at: 0.5 to 1.5.</summary>
    public double SoundLevel { get; set; } = 1;
    /// <summary>The volume setting before 1.5 (0 to 1, 0.6 by default): read once and turned into SoundLevel.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? SoundVolume { get; set; }
    public bool NotificationSound { get; set; } = true;
    public bool CallRingtone { get; set; } = true;
    /// <summary>
    /// The one switch for every device sound before 1.10: read once, and off becomes "off" in each of the three
    /// pickers (each kind can be off on its own now).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? DeviceSounds { get; set; }
    /// <summary>Which of each kind's sounds (Sounds.Choices).</summary>
    public string NotificationTone { get; set; } = "bloom";
    public string Ringtone { get; set; } = "classic-warm";
    public string TimerTone { get; set; } = "sweep-triple";
    /// <summary>Connecting and disconnecting (one choice: each sound has a rising and a falling form). "off" for none, as for the two below.</summary>
    public string DeviceTone { get; set; } = "bubble";
    public string ChargeTone { get; set; } = "energy";
    public string LowTone { get; set; } = "sink";
    /// <summary>A soft sound for notices: fully charged, a display or sound output change, updates, the download tools.</summary>
    public bool NoticeSound { get; set; } = true;
    public string NoticeTone { get; set; } = "drop";
    public string SoundsWhilePlaying { get; set; } = "full";   // "full", "quiet" or "mute": the island's sounds while media plays
    public bool DeviceUseNotices { get; set; } = true;       // a notice naming the app that starts or stops using the camera or microphone
    public bool WebAnswers { get; set; } = false;             // the command palette's suggestions and answers (sends what you type)
    public bool DuckMedia { get; set; } = true;               // the playing media dips under the island's sounds
    public bool HoldWhileFocused { get; set; } = false;        // notices wait while media plays or something is fullscreen, then one summary
    /// <summary>Downloading and converting (yt-dlp and FFmpeg, fetched and kept up to date by Isola).</summary>
    public bool Downloads { get; set; } = true;
    public bool BrowserDownloads { get; set; } = true;   // a browser's downloads in the island, from the Downloads folder
    /// <summary>Where finished files go: downloads (the Downloads folder), shelf, or folder (DownloadFolder).</summary>
    public string DownloadTo { get; set; } = "downloads";
    public string DownloadFolder { get; set; } = "";
    /// <summary>The most a video is downloaded at: 1080, 720 or best.</summary>
    public string DownloadQuality { get; set; } = "1080";
    /// <summary>What "download audio" makes: mp3 or m4a.</summary>
    public string DownloadAudioFormat { get; set; } = "mp3";
    public string DownloadCodec { get; set; } = "h264";        // "h264", "h265", "vp9", "av1" or "any" (preferred, not required)
    public string DownloadContainer { get; set; } = "mp4";     // "mp4", "mkv" or "webm" (VP9 and AV1 only)
    public string DownloadFps { get; set; } = "60";            // "60" (whatever it has) or "30" (at most)
    public string DownloadAudioQuality { get; set; } = "best"; // "best", "320", "192" or "128" kbps (lossy formats)
    public bool DownloadSubtitles { get; set; } = false;          // English subtitles kept inside the video
    /// <summary>Every app that has sent a notification, and whether its next ones are shown and read out (NotificationApps).</summary>
    public List<NotificationApp> NotificationApps { get; set; } = new();
    /// <summary>How an app starts in that list.</summary>
    public bool NewAppsShow { get; set; } = true;
    public bool NewAppsAnnounce { get; set; } = true;
    /// <summary>Names typed to be left out, before there was the list. They still count, until turned back on there.</summary>
    public List<string> NotificationMutedApps { get; set; } = new();
    /// <summary>
    /// Apps whose notifications only the app itself can act on, while it waits (Git's updater): their banners stay
    /// Windows' own, so a click reaches them in time. Found by Isola as their notifications arrive.
    /// </summary>
    public List<string> LiveNotificationApps { get; set; } = new();
    public bool Calls { get; set; } = true;
    /// <summary>A game in front gets a slim strip at the top: FPS, CPU, GPU, memory and network.</summary>
    public bool GameStrip { get; set; } = true;
    /// <summary>The strip draws the last minute of each number as a small graph behind it.</summary>
    public bool StripGraphs { get; set; } = true;
    /// <summary>The strip shows in other apps' recordings and screenshots (off: they leave it out while it shows; the island outside games is in them as ever).</summary>
    public bool StripInCaptures { get; set; } = false;
    /// <summary>The island left out of screen sharing, recordings and screenshots, always (you still see it).</summary>
    public bool HideFromSharing { get; set; } = false;
    /// <summary>Scripts can post notices to the island (`Isola.exe notify`), through a pipe only this account can open.</summary>
    public bool ScriptNotices { get; set; } = false;
    /// <summary>AI coding agents (Claude Code, Codex, Cursor, others) tell the island what they're doing and ask it to run things.</summary>
    public bool AgentNotices { get; set; } = false;
    /// <summary>Your calendar on the island: the week ahead from its iCal links, with a notice before each meeting.</summary>
    public bool Calendar { get; set; } = false;
    /// <summary>The calendars' iCal addresses (Google's secret address, Outlook's published one, any .ics link).</summary>
    public List<string> CalendarLinks { get; set; } = new();
    /// <summary>Minutes before a meeting to say so (0: only when it starts, for one with a Join link).</summary>
    public int CalendarLead { get; set; } = 5;
    /// <summary>What the strip shows, left to right: fps, cpu, cputemp, gpu, gputemp, ram, down, up, time.</summary>
    public List<string> StripItems { get; set; } = new() { "fps", "cpu", "gpu", "ram", "time" };
    /// <summary>Over a game the island animates its changes (off: it changes in one frame, the fewest drawn over the game).</summary>
    public bool AnimateOverGames { get; set; } = true;
    /// <summary>
    /// The clipboard panel, the window switcher and Sea glass stay frosted over a game. Off at first: Windows has to
    /// compose the game under the blur, which costs frames and can flicker a G-Sync screen.
    /// </summary>
    public bool GlassOverGames { get; set; } = false;
    /// <summary>The strip wears the theme's glow over a game, holding still: it's drawn only when the strip is, so it asks for no frames of its own.</summary>
    public bool GlowOverGames { get; set; } = true;
    /// <summary>Over a game every change lands in one frame: that was chosen, or less motion everywhere was.</summary>
    [JsonIgnore] public bool StillOverGames => ReduceMotion || !AnimateOverGames;
    /// <summary>What else is on (a song, the timer, a notification) shows in its own pill under the strip.</summary>
    public bool StripStacked { get; set; } = true;
    /// <summary>An OpenGL game in fullscreen (Minecraft's F11) gets a window one pixel taller, so the strip can show over it.</summary>
    public bool StripOverFullscreen { get; set; } = true;   // costs 5 to 10 ms of input delay at 120 Hz; a strip gone on F11 looks broken
    /// <summary>The strip goes to whichever screen the game is on (the island comes back to its own screen after).</summary>
    public bool StripFollowsGame { get; set; } = true;
    /// <summary>Shows or hides the strip, in a game or anywhere.</summary>
    public string StripHotkey { get; set; } = "Ctrl+Alt+F";
    /// <summary>A call in an app (Discord, Teams, Zoom, a meeting in a browser) shows on the island with its time and the microphone's mute.</summary>
    public bool AppCalls { get; set; } = true;
    /// <summary>Mutes and unmutes the microphone for every app; it works in fullscreen games too.</summary>
    public string MuteHotkey { get; set; } = "Ctrl+Alt+M";
    /// <summary>
    /// The capture keys, in a row under Ctrl+Alt, which neither Windows nor its own apps use (many keyboards have no
    /// PrintScreen key): capture (it opens on a screenshot, the other modes a key away), record the screen (again to
    /// stop), copy text and pick a color. "" for none.
    /// </summary>
    public string CaptureHotkey { get; set; } = "Ctrl+Alt+F1";
    public string RecordHotkey { get; set; } = "Ctrl+Alt+F2";
    public string TextHotkey { get; set; } = "Ctrl+Alt+F3";
    public string ColorHotkey { get; set; } = "Ctrl+Alt+F4";
    /// <summary>Screenshots are also saved as PNG files, besides going to the clipboard. Recordings are always saved.</summary>
    public bool SaveScreenshots { get; set; } = true;
    /// <summary>Where screenshots are saved; "" for Pictures\Isola (see CaptureFiles).</summary>
    public string ScreenshotFolder { get; set; } = "";
    /// <summary>Where recordings and GIFs are saved; "" for Videos\Isola.</summary>
    public string RecordingFolder { get; set; } = "";
    /// <summary>The pointer is drawn into screen recordings.</summary>
    public bool RecordPointer { get; set; } = true;
    /// <summary>Recordings' quality against file size: "smaller", "balanced" or "best" (a GIF's frame rate and width follow it).</summary>
    public string RecordQuality { get; set; } = "balanced";
    /// <summary>Video recordings' frames per second: 30 or 60.</summary>
    public int RecordFps { get; set; } = 30;
    /// <summary>Whether video recordings have the computer's sound (every app's but Isola's own).</summary>
    public bool RecordSound { get; set; } = true;
    /// <summary>Capture's sounds: a shutter for a screenshot, a tone as a recording starts and stops, a tap when text is copied, a droplet for a color.</summary>
    public bool CaptureSounds { get; set; } = true;
    public int AlertSeconds { get; set; } = 10;
    public string NotificationClick { get; set; } = "open";     // "open" (what Windows' banner does) or "dismiss": a click on a notification

    // ---- widgets ----------------------------------------------------------
    public bool Weather { get; set; } = true;
    public string WeatherSource { get; set; } = "auto";    // "auto" (Home Assistant, else Open-Meteo), "homeassistant", "openmeteo"
    public string WeatherEntity { get; set; } = "";        // empty = first weather.* entity
    public double Latitude { get; set; } = double.NaN;
    public double Longitude { get; set; } = double.NaN;
    public string City { get; set; } = "";
    public bool Fahrenheit { get; set; } = false;
    public bool Use24Hour { get; set; } = false;
    /// <summary>The time, date and battery along the top of the open island and the hover card.</summary>
    public bool StatusRow { get; set; } = true;
    public bool Notes { get; set; } = true;
    public bool Shelf { get; set; } = true;
    /// <summary>The island's Clipboard tab.</summary>
    public bool Clipboard { get; set; } = true;
    /// <summary>The tab is on, and not hidden in the list of tabs.</summary>
    [JsonIgnore] public bool ClipboardTab => Clipboard && !HiddenTabs.Contains("clipboard");
    /// <summary>What's copied is listed: there's a panel or a tab to show it.</summary>
    [JsonIgnore] public bool ClipboardOn => ClipboardPanel || ClipboardTab;
    /// <summary>And saved.</summary>
    [JsonIgnore] public bool ClipboardSaves => ClipboardOn && ClipboardKeep;
    public int ClipboardHistory { get; set; } = 24;
    /// <summary>The history is saved (encrypted) and comes back after a restart. Off as it comes: what's copied is often private.</summary>
    public bool ClipboardKeep { get; set; } = false;
    /// <summary>Kept clips are deleted this many days after they were last copied: 1, 7, 14 or 30, or 0 for never.</summary>
    public int ClipboardKeepDays { get; set; } = 30;
    /// <summary>Copied text that looks like a password, key or card number is out of focus in the clipboard panel, its tab and the shelf until it's rested on (see Sensitive).</summary>
    public bool BlurSensitive { get; set; } = true;
    public bool Timer { get; set; } = true;
    /// <summary>A Mirror tab with the camera's picture (the camera on only while that tab is open).</summary>
    public bool Mirror { get; set; } = false;
    /// <summary>The teleprompter's pace, in words a minute (Left and Right change it while it runs).</summary>
    public int PrompterWpm { get; set; } = 130;
    public bool TimerSound { get; set; } = true;            // the alarm when a timer ends (until dismissed, a minute at most)
    /// <summary>The launcher (Alt+Space) itself: apps, files, commands, math. Off frees its shortcut.</summary>
    public bool Search { get; set; } = true;
    public int SearchResults { get; set; } = 8;
    /// <summary>Files and folders in the launcher's results; off, only apps (and Isola doesn't walk your folders).</summary>
    public bool SearchFiles { get; set; } = true;
    /// <summary>What's opened from the launcher ranks higher next time (kept on this PC, encrypted).</summary>
    public bool SearchLearn { get; set; } = true;

    // ---- Home Assistant ---------------------------------------------------
    public bool HomeAssistant { get; set; } = true;
    public string HaBaseUrl { get; set; } = "";
    public string HaToken { get; set; } = "";              // environment ISOLA_HA_TOKEN wins
    public List<string> HaEntities { get; set; } = new();
    public int HaRefreshSeconds { get; set; } = 10;

    // ---- the island's tabs (Settings -> Widgets -> Tabs) -------------------
    public List<string> TabOrder { get; set; } = new();     // empty: the default order (IslandTabs)
    public List<string> HiddenTabs { get; set; } = new();

    // ---- the first start ------------------------------------------------------
    /// <summary>When this PC first ran Isola (null for a start from before this was kept).</summary>
    public DateTime? FirstRun { get; set; }
    /// <summary>What the island still has to say once to someone new (see <see cref="Introductions"/>).</summary>
    public List<string> Introduce { get; set; } = new();
    /// <summary>How many more times the island may say how to send it out of the way; 0 once that's been done.</summary>
    public int AsideTips { get; set; } = 3;

    /// <summary>The settings a first start begins with: the defaults, with the clock and temperature as Windows has them.</summary>
    public static Config FirstStart() => new() { Use24Hour = Region.Uses24Hour(), Fahrenheit = Region.UsesFahrenheit() };

    // ---- crash reports --------------------------------------------------------
    /// <summary>A crash, or an antivirus stopping Isola, is reported to the developer at the next start (Crashes).</summary>
    public bool CrashReports { get; set; } = true;

    // ---- updates ------------------------------------------------------------
    public bool AutoUpdate { get; set; } = true;

    [JsonIgnore] public string LoadError { get; private set; }

    /// <summary>
    /// Settings this version doesn't know - written by a newer one, or by the
    /// user for one - kept and written back untouched. Without this, saving
    /// dropped them: 1.0.3, starting up, rewrote the file without the Spotify
    /// client ID it had no field for, a minute before updating itself to the
    /// 1.0.4 that needed it, and Spotify answered invalid_client.
    /// </summary>
    [JsonExtensionData] public Dictionary<string, JsonElement> Unknown { get; set; }

    public Config Clone() => JsonSerializer.Deserialize(JsonSerializer.Serialize(this, ConfigJson.Default.Config), ConfigJson.Default.Config);

    static System.Text.Json.Nodes.JsonObject Json(Config c) => (System.Text.Json.Nodes.JsonObject)JsonSerializer.SerializeToNode(c, ConfigJson.Default.Config);

    /// <summary>The same settings, every one.</summary>
    public static bool Same(Config a, Config b) => JsonSerializer.Serialize(a, ConfigJson.Default.Config) == JsonSerializer.Serialize(b, ConfigJson.Default.Config);

    /// <summary>
    /// Two sets of changes to the same settings together: <paramref name="theirs"/>, with whatever
    /// <paramref name="mine"/> changed since <paramref name="since"/>.
    /// </summary>
    public static Config Merge(Config since, Config mine, Config theirs)
    {
        System.Text.Json.Nodes.JsonObject was = Json(since), my = Json(mine), all = Json(theirs);
        foreach (var key in my.Select(p => p.Key).ToList())
            if (!System.Text.Json.Nodes.JsonNode.DeepEquals(my[key], was[key])) all[key] = my[key]?.DeepClone();
        return JsonSerializer.Deserialize(all, ConfigJson.Default.Config);
    }

    /// <summary>
    /// The settings as a first start has them, with what isn't a preference left alone (Settings -> About -> Reset):
    /// the connections (Home Assistant and its devices, Spotify, calendars, AI agents), where the weather is for,
    /// the pinned apps, and what Isola found out or doesn't know itself.
    /// </summary>
    public static Config Reset(Config from)
    {
        var old = from.Clone();
        return new Config
        {
            Use24Hour = Region.Uses24Hour(), Fahrenheit = Region.UsesFahrenheit(),
            FirstRun = old.FirstRun, Introduce = old.Introduce, AsideTips = old.AsideTips,
            HaBaseUrl = old.HaBaseUrl, HaToken = old.HaToken, HaEntities = old.HaEntities,
            SpotifyClientId = old.SpotifyClientId,
            Calendar = old.Calendar, CalendarLinks = old.CalendarLinks,
            AgentNotices = old.AgentNotices,
            WeatherEntity = old.WeatherEntity, Latitude = old.Latitude, Longitude = old.Longitude, City = old.City,
            // (off, what's saved is deleted, and putting the settings back couldn't bring it back)
            ClipboardKeep = old.ClipboardKeep, ClipboardKeepDays = old.ClipboardKeepDays,
            PinnedApps = old.PinnedApps, LiveNotificationApps = old.LiveNotificationApps,
            // the apps found stay in the list, all turned on
            NotificationApps = old.NotificationApps.Select(a => new NotificationApp { Key = a.Key, Name = a.Name, Phone = a.Phone, Last = a.Last }).ToList(),
            Revision = old.Revision, Unknown = old.Unknown,
        };
    }

    public static Config Load(string file)
    {
        Config c;
        string err = null, text = null;
        try
        {
            // sealed for this Windows user (see Vault); an older plain file still reads
            text = Isola.Shared.Vault.ReadText(file);
            c = text != null ? JsonSerializer.Deserialize(text, ConfigJson.Default.Config) ?? new Config() : null;
            if (c == null)
            {
                // no settings yet: the first start (the showcase and tests are nobody's first)
                c = FirstStart();
                c.FirstRun = DateTime.Now;
                c.Introduce = new() { Introductions.Notifications, Introductions.Weather };
            }
        }
        catch (Exception ex)
        {
            // A typo in a hand-edited file must not stop the island starting:
            // run on defaults and say so, and keep the broken file for the user.
            err = ex.Message;
            c = FirstStart();   // the defaults, the clock and temperature as Windows has them
            try { File.Copy(file, file + ".broken", true); } catch { }
        }
        // 1.23 brought the clipboard panel, on by default. Until then turning the clipboard off meant nothing copied was
        // listed anywhere, and it still does for whoever did that.
        if (text != null && !c.Clipboard && !text.Contains("\"" + nameof(ClipboardPanel) + "\"")) c.ClipboardPanel = false;
        c.LoadError = err;
        bool plain = File.Exists(file) && !Isola.Shared.Vault.IsSealed(file) || !string.IsNullOrWhiteSpace(c.HaToken) && !Secret.IsProtected(c.HaToken);
        c.HaToken = Secret.Unprotect(c.HaToken);   // stored encrypted (see Secret)
        c.Normalize();
        // A file saved before encryption (or a token typed into it) is encrypted
        // now, not whenever a setting next changes, which could be never.
        if (plain && err == null) { try { c.Save(file); } catch (Exception ex) { Log.W("config", "couldn't re-save the config encrypted: " + ex.Message); } }
        string envToken = Environment.GetEnvironmentVariable("ISOLA_HA_TOKEN");
        if (!string.IsNullOrWhiteSpace(envToken)) c.HaToken = envToken.Trim();
        string envUrl = Environment.GetEnvironmentVariable("ISOLA_HA_URL");
        if (!string.IsNullOrWhiteSpace(envUrl)) c.HaBaseUrl = envUrl.Trim();
        return c;
    }

    /// <summary>Which of the changes to defaults below this file has been brought up to.</summary>
    public int Revision { get; set; }

    public void Normalize()
    {
        // 1.6.0: the island got in the way. It peeked after 200 ms of a resting pointer and came back from
        // hiding anywhere along 840 px of the top edge. A file still on those old defaults moves to the new
        // ones; values someone chose stay.
        if (Revision < 1)
        {
            if (HoverDelayMs == 200) HoverDelayMs = 450;
            if (RevealZoneWidth == 420) RevealZoneWidth = 200;
            Revision = 1;
        }
        Style = Style is "pill" ? "pill" : "notch";
        Theme = Theme is "glass" or "halo" or "tinted" or "graphite" or "ink" ? Theme : "aurora";
        IdleFace = IdleFace is "clock" or "none" ? IdleFace : "eyes";
        RestLeft = Isola.Island.IdlePage.SlotKinds.Contains(RestLeft) ? RestLeft : "auto";
        RestRight = Isola.Island.IdlePage.SlotKinds.Contains(RestRight) ? RestRight : "auto";
        WaveformStyle = WaveformStyle is "wave" ? "wave" : "bars";
        HoverShows = HoverShows is "clock" or "system" ? HoverShows : "auto";
        // only readings the strip knows, in its own order (a hand-edited name it doesn't know drew an empty column)
        StripItems = Isola.Island.PerfStrip.Items.Where((StripItems ?? new()).Contains).ToList();
        SoundsWhilePlaying = SoundsWhilePlaying is "quiet" or "mute" ? SoundsWhilePlaying : "full";
        GlowIntensity = Math.Clamp(double.IsFinite(GlowIntensity) ? GlowIntensity : 0.75, 0, 1);
        GlowDriftSpeed = Math.Clamp(double.IsFinite(GlowDriftSpeed) ? GlowDriftSpeed : 1, 0.25, 3);
        GlowDriftRange = Math.Clamp(double.IsFinite(GlowDriftRange) ? GlowDriftRange : 1, 0.5, 1.5);
        // always three colors, written the one way; one that can't be read (a hand-edited file) is the default's
        var custom = GlowCustom ?? new();
        GlowCustom = Enumerable.Range(0, 3).Select(i => i < custom.Count && Isola.Render.ColorText.TryParse(custom[i], out var c) ? Isola.Render.ColorText.Hex(c) : DefaultGlowCustom[i]).ToList();
        Scale = Math.Clamp(double.IsFinite(Scale) ? Scale : 1, 0.7, 1.6);
        AutoHideMinutes = Math.Clamp(double.IsFinite(AutoHideMinutes) ? AutoHideMinutes : 5, 0, 120);
        HoverDelayMs = Math.Clamp(HoverDelayMs, 0, 2000);
        if (SoundVolume is double old) { SoundLevel = double.IsFinite(old) && old > 0 ? old / 0.6 : 1; SoundVolume = null; }
        SoundLevel = double.IsFinite(SoundLevel) ? Math.Clamp(SoundLevel, 0.5, 1.5) : 1;
        AnnounceRead = AnnounceRead is "app" or "message" ? AnnounceRead : "title";
        AnnounceLevel = double.IsFinite(AnnounceLevel) ? Math.Clamp(AnnounceLevel, 0.5, 1.5) : 1;
        AnnounceVoices = AnnounceVoices is { Count: > 0 } ? Services.Voice.Voices.Picked(AnnounceVoices).Select(v => v.Key).ToList() : new();
        NotificationTone = Services.Sounds.Valid(Services.Sounds.Notification, NotificationTone);
        Ringtone = Services.Sounds.Valid(Services.Sounds.Call, Ringtone);
        TimerTone = Services.Sounds.Valid(Services.Sounds.Timer, TimerTone);
        if (DeviceSounds == false) DeviceTone = ChargeTone = LowTone = "off";
        DeviceSounds = null;
        DeviceTone = DeviceTone == "off" ? "off" : Services.Sounds.Valid(Services.Sounds.Connect, DeviceTone);
        ChargeTone = ChargeTone == "off" ? "off" : Services.Sounds.Valid(Services.Sounds.Charge, ChargeTone);
        LowTone = LowTone == "off" ? "off" : Services.Sounds.Valid(Services.Sounds.Low, LowTone);
        DownloadTo = DownloadTo is "shelf" or "folder" ? DownloadTo : "downloads";
        DownloadFolder = string.IsNullOrWhiteSpace(DownloadFolder) || !Path.IsPathFullyQualified(DownloadFolder) ? "" : DownloadFolder.Trim();
        if (DownloadTo == "folder" && DownloadFolder.Length == 0) DownloadTo = "downloads";
        ScreenshotFolder = string.IsNullOrWhiteSpace(ScreenshotFolder) || !Path.IsPathFullyQualified(ScreenshotFolder) ? "" : ScreenshotFolder.Trim();
        RecordingFolder = string.IsNullOrWhiteSpace(RecordingFolder) || !Path.IsPathFullyQualified(RecordingFolder) ? "" : RecordingFolder.Trim();
        DownloadQuality = DownloadQuality is "480" or "720" or "1440" or "2160" or "best" ? DownloadQuality : "1080";
        DownloadAudioFormat = DownloadAudioFormat is "m4a" or "opus" or "flac" or "wav" ? DownloadAudioFormat : "mp3";
        DownloadCodec = DownloadCodec is "h265" or "vp9" or "av1" or "any" ? DownloadCodec : "h264";
        DownloadContainer = DownloadContainer is "mkv" or "webm" ? DownloadContainer : "mp4";
        if (DownloadContainer == "webm" && DownloadCodec is not ("vp9" or "av1")) DownloadContainer = "mp4";   // WebM holds only those
        DownloadFps = DownloadFps == "30" ? "30" : "60";
        DownloadAudioQuality = DownloadAudioQuality is "320" or "192" or "128" ? DownloadAudioQuality : "best";
        CollapseDelayMs = Math.Clamp(CollapseDelayMs, 0, 5000);
        RevealZoneWidth = Math.Clamp(RevealZoneWidth, 80, 2000);
        RevealZoneHeight = Math.Clamp(RevealZoneHeight, 2, 40);
        AsideTips = Math.Clamp(AsideTips, 0, 3);
        AlertSeconds = Math.Clamp(AlertSeconds, 2, 30);
        NotificationClick = NotificationClick == "dismiss" ? "dismiss" : "open";
        LowBatteryPercent = Math.Clamp(LowBatteryPercent, 5, 50);
        ClipboardHistory = Math.Clamp(ClipboardHistory, 0, 100);
        // one of those Settings offers, up to it: never sooner than was asked. Not understood: nothing is deleted
        ClipboardKeepDays = ClipboardKeepDays switch { < 1 or > 30 => 0, 1 => 1, <= 7 => 7, <= 14 => 14, _ => 30 };
        SearchResults = Math.Clamp(SearchResults, 3, 12);
        HaRefreshSeconds = Math.Clamp(HaRefreshSeconds, 3, 300);
        HaBaseUrl = (HaBaseUrl ?? "").Trim().TrimEnd('/');
        HaToken = (HaToken ?? "").Trim();
        SpotifyClientId = (SpotifyClientId ?? "").Trim();
        PinnedApps = Isola.Island.PinnedApps.Normalize(PinnedApps);
        CalendarLinks = Isola.Services.CalendarService.Split(string.Join(" ", CalendarLinks ?? new()));
        if (CalendarLead is not (0 or 1 or 5 or 10 or 15)) CalendarLead = 5;
        PrompterWpm = Math.Clamp(PrompterWpm / 10 * 10, Isola.Island.DashboardPage.WpmMin, Isola.Island.DashboardPage.WpmMax);
        // a hand-edited null is an empty one
        SearchHotkey ??= ""; ToggleHotkey ??= ""; IslandHotkey ??= ""; StripHotkey ??= ""; MuteHotkey ??= "";
        CaptureHotkey ??= ""; RecordHotkey ??= ""; TextHotkey ??= ""; ColorHotkey ??= ""; ClipboardHotkey ??= ""; EmojiHotkey ??= ""; ClipboardAt = ClipboardAt == "pointer" ? "pointer" : "caret"; EmojiTone = Math.Clamp(EmojiTone, 0, 5);
        ArrangeDistance = Math.Clamp(ArrangeDistance, 0, 60); ArrangeGap = Math.Clamp(ArrangeGap, 0, 32); ArrangeFree = ArrangeFree == "alt" ? "alt" : "ctrl";
        AltTabScreen = AltTabScreen == "main" ? "main" : "pointer"; AltTabWindows = AltTabWindows == "screen" ? "screen" : "all";
        City ??= ""; WeatherEntity ??= ""; ShowOn ??= "laptop"; GlowColors ??= "auto";
        HaEntities ??= new(); MediaIgnoredApps ??= new(); NotificationMutedApps ??= new(); NotificationApps ??= new(); NotificationApps.RemoveAll(a => string.IsNullOrWhiteSpace(a?.Key)); foreach (var a in NotificationApps) if (string.IsNullOrWhiteSpace(a.Name)) a.Name = a.Key;
        LiveNotificationApps ??= new();
        Introduce ??= new(); TabOrder ??= new(); HiddenTabs ??= new();
        WeatherSource = WeatherSource is "homeassistant" or "openmeteo" ? WeatherSource : "auto";
    }

    public void Save(string file)
    {
        Normalize();
        // the token goes to disk encrypted for this Windows user; in memory it stays plain
        var disk = Clone();
        disk.HaToken = Secret.Protect(HaToken);
        // the whole file sealed for this Windows user (the Home Assistant address, the entities, everything), written
        // through a temporary file so a crash mid-save never leaves half a config
        Isola.Shared.Vault.WriteText(file, JsonSerializer.Serialize(disk, ConfigJson.Default.Config), keep: true);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
    NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals | JsonNumberHandling.AllowReadingFromString,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip)]
[JsonSerializable(typeof(Config))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
public partial class ConfigJson : JsonSerializerContext { }
