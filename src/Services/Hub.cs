using System.Text.Json;
using System.Text.Json.Serialization;
using Isola.App;
using Isola.Native;
using Vortice.Mathematics;
using WinRT;

namespace Isola.Services;

/// <summary>
/// Every service the island draws from. Each one is optional: a feature whose
/// dependency is missing (Home Assistant unreachable, no Bluetooth radio, no
/// Spotify sign-in) is simply absent or reports
/// itself unavailable; nothing else is affected.
/// </summary>
public sealed class Hub
{
    public IMediaSourceEx Media;
    public CountdownTimer Timer;
    public ReminderClock ReminderClock;
    public LapTimer Stopwatch;
    public AgentSessions Agents = new();
    public CalendarService Calendar;
    /// <summary>The camera, for the Mirror tab (on only while that tab is on screen).</summary>
    public CameraMirror Mirror;
    /// <summary>How hard the computer is working, for the game strip.</summary>
    public PerfService Perf;
    /// <summary>Calls in apps on this computer (Discord, Teams, a meeting in a browser).</summary>
    public CallWatch Calls;
    /// <summary>Mutes (true) or unmutes the microphone for every app; false when it couldn't.</summary>
    public Func<bool, bool> MuteMic;
    public WeatherService Weather;
    public BatteryService Battery;
    public ShelfStore Shelf;
    public ClipboardHistory Clipboard;
    public ClipPins ClipPins;
    public NotesStore Notes;
    public HomeAssistant Ha;
    public FileSearch Search;
    public BluetoothService Bluetooth;
    public QuickSwitches Switches;
    public AirPodsService AirPods;
    public NotificationFeed Notifications;
    public AudioService Audio;
    public Updater Updates;
    /// <summary>The Store version's check for an update waiting in the Store (null on the GitHub version).</summary>
    public StoreUpdates StoreUpdates;
    public SpotifyService Spotify;
    public Feedback Feedback;
    public Crashes Crashes;
    public ReleaseNotes Releases;
    public LyricsService Lyrics;
    public DownloadTools Tools;
    public Voice.VoicePack Voices;
    public Voice.VoiceClient Voice;
    public Downloads Downloads;
    public WebAnswers Web;
}

public interface IMediaSourceEx : IMediaSource
{
    double LastPlayingAt { get; }
}

public static class MediaShown
{
    /// <summary>How long media that ended stays in the pill, with a check, before the island lets it go.</summary>
    public const double EndedFor = 60;

    /// <summary>
    /// Whether the island shows <paramref name="m"/> in its pill: playing, paused part way for as long as it's open,
    /// or for a minute after it ended (with a check). Paused, it used to go after a minute (and at once after a long
    /// stretch of playing).
    /// </summary>
    public static bool Showing(MediaInfo m, double now) => m != null && !string.IsNullOrEmpty(m.Title)
        && (m.Playing || !m.Ended || (!double.IsNaN(m.EndedAt) && now - m.EndedAt < EndedFor));
}

// ============================================================================
// Focus timer (Pomodoro)
// ============================================================================

/// <summary>
/// A countdown timer of any length. It keeps going across a restart or an
/// update: the end time is saved as a wall-clock moment, so a timer that ran
/// out while the island wasn't running is reported as such when it starts.
/// </summary>
public sealed class CountdownTimer
{
    readonly IClock clock;
    public Func<DateTime> Wall = () => RealClock.WallNow;
    public string File;
    public bool Running { get; private set; }
    public bool Paused { get; private set; }
    /// <summary>The whole length, in seconds (grows with +1 min).</summary>
    public double Length { get; private set; }
    /// <summary>The length last started: the island offers it again.</summary>
    public double Last { get; private set; }
    /// <summary>What's counting down: a plain "timer", or a "focus" session or a "break" between them.</summary>
    public string Phase { get; private set; } = "timer";
    /// <summary>Focus sessions finished in this run of them (a plain timer or Stop starts it over).</summary>
    public int Round { get; private set; }
    /// <summary>The focus and break lengths last chosen; every fourth break is three breaks long.</summary>
    public double FocusLength { get; private set; } = 25 * 60;
    public double BreakLength { get; private set; } = 5 * 60;
    public const int RoundsToLongBreak = 4;
    /// <summary>The break after this many rounds is the long one.</summary>
    public static bool LongBreakAfter(int round) => round > 0 && round % RoundsToLongBreak == 0;
    double endsAt, pausedLeft;
    long timer, nearly;
    /// <summary>The timer ran out: its length, and whether that happened while the island wasn't running.</summary>
    public event Action<double, bool> Finished;
    public event Action Changed;
    /// <summary>A second to go: what sounds at the end can get ready.</summary>
    public event Action Nearly;
    const double NearlyAt = 1;

    public CountdownTimer(IClock c) { clock = c; }

    public double Remaining(double now) => !Running ? 0 : Math.Max(0, Paused ? pausedLeft : endsAt - now);
    public double Fraction(double now) => !Running || Length <= 0 ? 0 : 1 - Remaining(now) / Length;
    public DateTime EndsAt(double now) => Wall().AddSeconds(Remaining(now));

    public void Start(double seconds) => Start(seconds, "timer");

    void Start(double seconds, string phase)
    {
        Length = Math.Clamp(seconds, 1, 24 * 3600);
        if (phase == "timer") { Last = Length; Round = 0; }
        Phase = phase;
        endsAt = clock.Now + Length; Running = true; Paused = false;
        Arm(); Save();
        Log.I("timer", $"started: {Describe(Length)} {phase}" + (phase == "timer" ? "" : $", round {Round + (phase == "focus" ? 1 : 0)}"));
        Changed?.Invoke();
    }

    /// <summary>A focus session of the chosen length.</summary>
    public void StartFocus() => Start(FocusLength, "focus");
    /// <summary>The break after a focus session: short, or long after every fourth.</summary>
    public void StartBreak() => Start(LongBreakAfter(Round) ? BreakLength * 3 : BreakLength, "break");

    /// <summary>Picks the focus and break lengths (kept for next time).</summary>
    public void SetFocusLengths(double focus, double brk)
    {
        FocusLength = Math.Clamp(focus, 60, 4 * 3600); BreakLength = Math.Clamp(brk, 60, 3600);
        Save(); Changed?.Invoke();
    }

    /// <summary>Ends a run of focus sessions: the count starts over.</summary>
    public void EndFocus()
    {
        if (Running && Phase != "timer") { Running = Paused = false; Ui.Cancel(ref timer); }
        Round = 0; Phase = "timer";
        Log.I("timer", "focus ended");
        Save(); Changed?.Invoke();
    }

    /// <summary>On to the next part: a focus session counts as done and its break starts; a break ends into focus.</summary>
    public void Skip()
    {
        if (!Running || Phase == "timer") return;
        if (Phase == "focus") { Round++; StartBreak(); } else StartFocus();
    }

    public void PauseResume()
    {
        if (!Running) return;
        if (Paused) { endsAt = clock.Now + pausedLeft; Paused = false; Arm(); }
        else { pausedLeft = Math.Max(0, endsAt - clock.Now); Paused = true; Ui.Cancel(ref timer); Ui.Cancel(ref nearly); }
        Save(); Changed?.Invoke();
    }

    public void AddMinute()
    {
        if (!Running) return;
        Length += 60;
        if (Paused) pausedLeft += 60; else { endsAt += 60; Arm(); }
        Save(); Changed?.Invoke();
    }

    public void Cancel()
    {
        if (!Running) return;
        if (Phase != "timer") { EndFocus(); return; }
        Running = Paused = false; Ui.Cancel(ref timer);
        Log.I("timer", "canceled");
        Save(); Changed?.Invoke();
    }

    void Arm()
    {
        Ui.Cancel(ref timer);
        timer = Ui.After(Math.Max(0, endsAt - clock.Now), Fire);
        Ui.Cancel(ref nearly);
        nearly = Ui.After(Math.Max(0, endsAt - clock.Now - NearlyAt), () => { if (Running && !Paused) Nearly?.Invoke(); });
    }

    void Fire()
    {
        if (!Running || Paused) return;
        Running = false;
        if (Phase == "focus") Round++;
        Save();
        Log.I("timer", $"finished: {Describe(Length)} {Phase}");
        Finished?.Invoke(Length, false);
        Changed?.Invoke();
    }

    // ---- surviving a restart -------------------------------------------------------

    void Save()
    {
        if (File == null) return;
        try
        {
            var js = new System.Text.Json.Nodes.JsonObject { ["length"] = Length, ["last"] = Last, ["phase"] = Phase, ["round"] = Round, ["focus"] = FocusLength, ["break"] = BreakLength };
            if (Running && Paused) js["paused_left"] = pausedLeft;
            else if (Running) js["ends_at"] = Wall().AddSeconds(endsAt - clock.Now).ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture);
            Isola.Shared.Vault.WriteText(File, js.ToJsonString());
        }
        catch (Exception ex) { Log.W("timer", "couldn't save: " + ex.Message); }
    }

    /// <summary>Picks up a timer from before a restart; one that ran out meanwhile is reported (Finished, whileClosed).</summary>
    public void Load()
    {
        if (File == null || !System.IO.File.Exists(File)) return;
        try
        {
            if (Isola.Shared.Vault.ReadText(File) is not { } text) return;
            var js = System.Text.Json.Nodes.JsonNode.Parse(text);
            Length = js?["length"]?.GetValue<double>() ?? 0;
            Last = js?["last"]?.GetValue<double>() ?? Length;
            Phase = js?["phase"]?.GetValue<string>() is "focus" or "break" ? js["phase"].GetValue<string>() : "timer";
            Round = js?["round"]?.GetValue<int>() ?? 0;
            FocusLength = js?["focus"]?.GetValue<double>() ?? FocusLength;
            BreakLength = js?["break"]?.GetValue<double>() ?? BreakLength;
            if (js?["paused_left"] is { } pl) { pausedLeft = pl.GetValue<double>(); Running = Paused = true; Log.I("timer", $"restored paused, {Describe(pausedLeft)} left"); }
            else if (js?["ends_at"] is { } ea && DateTime.TryParse(ea.ToString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var at))
            {
                double left = (at.ToLocalTime() - Wall()).TotalSeconds;
                if (left > 0) { endsAt = clock.Now + left; Running = true; Paused = false; Arm(); Log.I("timer", $"restored, {Describe(left)} left"); }
                else
                {
                    Running = false;
                    if (Phase == "focus") Round++;   // it was still a session done, toward the long break
                    Save(); Log.I("timer", "ran out while the island wasn't running"); Ui.Post(() => Finished?.Invoke(Length, true));
                }
            }
        }
        catch (Exception ex) { Log.W("timer", "couldn't restore: " + ex.Message); }
        Changed?.Invoke();
    }

    // ---- reading and writing lengths ---------------------------------------------

    /// <summary>
    /// A typed length in seconds: "10" (minutes), "90s", "5m", "1h 20m", "1h20",
    /// "1.5h", "1:30" (m:s), "1:02:03" (h:m:s). Null for anything else, or for zero.
    /// </summary>
    public static double? Parse(string text)
    {
        string s = (text ?? "").Trim().ToLowerInvariant();
        if (s.Length == 0) return null;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (s.Contains(':'))
        {
            var parts = s.Split(':');
            if (parts.Length is < 2 or > 3 || parts.Any(x => !int.TryParse(x.Trim(), System.Globalization.NumberStyles.None, inv, out _))) return null;
            var n = parts.Select(x => int.Parse(x.Trim(), inv)).ToArray();
            double secs = n.Length == 2 ? n[0] * 60 + n[1] : n[0] * 3600 + n[1] * 60 + n[2];
            return secs > 0 && secs <= 24 * 3600 ? secs : null;
        }
        var m = System.Text.RegularExpressions.Regex.Matches(s, @"(\d+(?:\.\d+)?)\s*(hours?|hrs?|h|minutes?|mins?|m|seconds?|secs?|s)?");
        string rest = System.Text.RegularExpressions.Regex.Replace(s, @"(\d+(?:\.\d+)?)\s*(hours?|hrs?|h|minutes?|mins?|m|seconds?|secs?|s)?", "").Replace("and", "").Replace(",", "");
        if (m.Count == 0 || rest.Trim().Length > 0) return null;
        double total = 0; string prev = null;
        for (int i = 0; i < m.Count; i++)
        {
            double v = double.Parse(m[i].Groups[1].Value, inv);
            string u = m[i].Groups[2].Value;
            if (u.Length == 0) u = m.Count == 1 ? "m" : prev == "h" ? "m" : prev == "m" ? "s" : null;   // "10", "1h20", "5m30"
            if (u == null) return null;
            char k = u[0];
            total += k == 'h' ? v * 3600 : k == 'm' ? v * 60 : v;
            prev = k.ToString();
        }
        return total > 0 && total <= 24 * 3600 ? Math.Round(total) : null;
    }

    /// <summary>"10 min", "1 h 20 min", "1 min 30 s", "45 s".</summary>
    public static string Describe(double seconds)
    {
        int t = (int)Math.Round(seconds), h = t / 3600, mi = t % 3600 / 60, se = t % 60;
        var parts = new List<string>();
        if (h > 0) parts.Add($"{h} h");
        if (mi > 0) parts.Add($"{mi} min");
        if (se > 0 && h == 0) parts.Add($"{se} s");
        return parts.Count == 0 ? "0 s" : string.Join(" ", parts);
    }
}

/// <summary>
/// A stopwatch with laps. Like the timer, it keeps going across a restart: when it started is saved as a moment
/// on the wall clock, so the time while the island wasn't running still counts.
/// </summary>
public sealed class LapTimer
{
    readonly IClock clock;
    public Func<DateTime> Wall = () => DateTime.Now;
    public string File;
    public bool Running { get; private set; }
    public bool Paused { get; private set; }
    /// <summary>The time at each lap, from the start.</summary>
    public List<double> Laps { get; } = new();
    public const int MaxLaps = 99;
    double startedAt, banked;
    public event Action Changed;

    public LapTimer(IClock c) { clock = c; }

    public double Elapsed(double now) => !Running ? 0 : banked + (Paused ? 0 : Math.Max(0, now - startedAt));

    public void Start()
    {
        Laps.Clear(); banked = 0; startedAt = clock.Now; Running = true; Paused = false;
        Log.I("timer", "stopwatch started");
        Save(); Changed?.Invoke();
    }

    public void PauseResume()
    {
        if (!Running) return;
        if (Paused) { startedAt = clock.Now; Paused = false; }
        else { banked += Math.Max(0, clock.Now - startedAt); Paused = true; }
        Save(); Changed?.Invoke();
    }

    public void Lap()
    {
        if (!Running || Paused || Laps.Count >= MaxLaps) return;
        Laps.Add(Elapsed(clock.Now));
        Save(); Changed?.Invoke();
    }

    public void Reset()
    {
        if (!Running) return;
        Running = Paused = false; banked = 0; Laps.Clear();
        Log.I("timer", "stopwatch reset");
        Save(); Changed?.Invoke();
    }

    /// <summary>"0:07.3", "12:34.5", "1:02:03" (tenths only under an hour).</summary>
    public static string Format(double s, bool tenths = true)
    {
        if (s < 0) s = 0;
        int h = (int)(s / 3600), m = (int)(s % 3600 / 60), sec = (int)(s % 60);
        if (h > 0) return $"{h}:{m:00}:{sec:00}";
        return tenths ? $"{m}:{sec:00}.{(int)(s * 10 % 10)}" : $"{m}:{sec:00}";
    }

    void Save()
    {
        if (File == null) return;
        try
        {
            var js = new System.Text.Json.Nodes.JsonObject { ["running"] = Running, ["paused"] = Paused, ["banked"] = banked };
            if (Running && !Paused) js["started"] = Wall().AddSeconds(startedAt - clock.Now).ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture);
            // JsonValue.Create(double), not Add(double): the generic Add needs serializer metadata the trimmed build doesn't have
            var laps = new System.Text.Json.Nodes.JsonArray(); foreach (var l in Laps) laps.Add((System.Text.Json.Nodes.JsonNode)System.Text.Json.Nodes.JsonValue.Create(l)); js["laps"] = laps;
            Isola.Shared.Vault.WriteText(File, js.ToJsonString());
        }
        catch (Exception ex) { Log.W("timer", "couldn't save the stopwatch: " + ex.Message); }
    }

    public void Load()
    {
        if (File == null || !System.IO.File.Exists(File)) return;
        try
        {
            if (Isola.Shared.Vault.ReadText(File) is not { } text) return;
            var js = System.Text.Json.Nodes.JsonNode.Parse(text);
            if (js?["running"]?.GetValue<bool>() != true) return;
            banked = js["banked"]?.GetValue<double>() ?? 0;
            Paused = js["paused"]?.GetValue<bool>() == true;
            if (js["laps"] is System.Text.Json.Nodes.JsonArray a) foreach (var l in a) if (l != null) Laps.Add(l.GetValue<double>());
            if (!Paused && js["started"] is { } st && DateTime.TryParse(st.ToString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var at))
                startedAt = clock.Now - Math.Max(0, (Wall() - at.ToLocalTime()).TotalSeconds);
            else if (!Paused) return;
            Running = true;
            Log.I("timer", $"stopwatch restored at {Format(Elapsed(clock.Now), false)}");
        }
        catch (Exception ex) { Log.W("timer", "couldn't restore the stopwatch: " + ex.Message); }
        Changed?.Invoke();
    }
}

// ============================================================================
// Notes / to-dos
// ============================================================================

public sealed class Note
{
    public string Text { get; set; } = "";
    public bool Done { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    /// <summary>A reminder's time (null for a plain note), and how it repeats: "", daily, weekdays, weekly.</summary>
    public DateTime? Due { get; set; }
    public string Repeat { get; set; } = "";
    /// <summary>Its notice was clicked away for this time: not called again when Isola starts.</summary>
    public DateTime? Seen { get; set; }
}

public sealed class NotesStore
{
    readonly string file;
    public List<Note> Items { get; private set; } = new();
    public event Action Changed;
    public NotesStore(string path)
    {
        file = path;
        try { if (LaterFile.Read(file) is { } text) Items = JsonSerializer.Deserialize(text, StoreJson.Default.ListNote) ?? new(); }
        catch (Exception ex) { Log.W("notes", "notes.json unreadable, starting empty (kept as .broken): " + ex.Message); try { File.Copy(file, file + ".broken", true); } catch { } }
    }
    public void Add(string text) { text = text?.Trim(); if (string.IsNullOrEmpty(text)) return; Items.Insert(0, new Note { Text = text }); Save(); }
    public void Toggle(Note n) { n.Done = !n.Done; Save(); }
    public void Remove(Note n) { Items.Remove(n); Save(); }
    public void ClearDone() { Items.RemoveAll(n => n.Done); Save(); }
    public Note AddReminder(ReminderAsk r) { var n = new Note { Text = r.What, Due = r.Due, Repeat = r.Repeat }; Items.Insert(0, n); Save(); return n; }
    public void SetDue(Note n, DateTime due) { n.Due = due; Save(); }
    public void MarkSeen(Note n) { n.Seen = n.Due; Save(); }
    public void MarkDone(Note n) { n.Done = true; Save(); }
    void Save()
    {
        try { LaterFile.Write(file, JsonSerializer.Serialize(Items, StoreJson.Default.ListNote)); }
        catch (Exception ex) { Log.W("notes", "save failed: " + ex.Message); }
        Changed?.Invoke();
    }
}

// ============================================================================
// Shelf: your own safe storage (files, text, links, images)
// ============================================================================

public sealed class ShelfItem
{
    public string Kind { get; set; } = "file";     // file, text, link, image
    public string Path { get; set; } = "";         // file/folder, or the stored image file
    public string Text { get; set; } = "";         // text snippet, or the link URL
    public string Title { get; set; } = "";        // link title when the browser gave one
    public DateTime Added { get; set; } = DateTime.Now;
    [JsonIgnore] public string Name => Kind switch
    {
        "text" => OneLine(Text, 80),
        "link" => string.IsNullOrWhiteSpace(Title) ? Text : Title,
        "image" => "Image",
        _ => System.IO.Path.GetFileName(Path.TrimEnd('\\')) is { Length: > 0 } n ? n : Path,
    };
    // (cut first: every frame asks for this, and a copied text can be megabytes long)
    // what a tile shows of a text, worked out once: it's drawn every frame, and the text can be megabytes long
    int words = -1, lines = -1; string start, tile;
    [JsonIgnore] internal int Words => words >= 0 ? words : words = Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length;
    [JsonIgnore] internal int Lines => lines >= 0 ? lines : lines = Text.Count(ch => ch == '\n') + 1;
    /// <summary>Its first words, as many as a tile could ever show.</summary>
    [JsonIgnore] internal string Start { get { if (start != null) return start; var s = Text.AsSpan().Trim(); return start = s[..Math.Min(600, s.Length)].ToString(); } }
    [JsonIgnore] internal string TileId => tile ??= "shelf:" + Kind + Path + Text.GetHashCode() + Added.Ticks;
    static string OneLine(string t, int max) { if (t.Length > max * 8) t = t.AsSpan().TrimStart()[..Math.Min(max * 8, t.AsSpan().TrimStart().Length)].ToString(); t = t.Replace("\r", " ").Replace("\n", " ").Trim(); return t.Length > max ? Isola.App.Alerts.Cut(t, max) + "…" : t; }
    [JsonIgnore] public bool IsFolder => Kind == "file" && FileFacts.Of(Path).Folder;
    [JsonIgnore] public bool Exists => Kind is "text" or "link" || FileFacts.Of(Path).Exists;
}

/// <summary>
/// The shelf: things you drop on the island to keep while you work, separate
/// from the clipboard so nothing you copy later can push them out. Files are
/// kept by reference (dropping a 40 GB folder costs nothing); text and links
/// are stored in shelf.json; images are saved under shelf\ beside it. All of it
/// survives restarts until you remove it.
/// </summary>
public sealed class ShelfStore
{
    readonly string file, imageDir;
    public List<ShelfItem> Items { get; private set; } = new();
    /// <summary>The item the last Add was about: the new one, or the one already on the shelf when it was kept again.</summary>
    public ShelfItem Latest { get; private set; }
    public event Action Changed;
    public ShelfStore(string path)
    {
        file = path;
        imageDir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, "shelf");
        try { if (LaterFile.Read(file) is { } text) Items = JsonSerializer.Deserialize(text, StoreJson.Default.ListShelfItem) ?? new(); }
        catch (Exception ex) { Log.W("shelf", "shelf.json unreadable (kept as .broken): " + ex.Message); try { File.Copy(file, file + ".broken", true); } catch { } }
    }
    public void Add(IReadOnlyList<string> paths)
    {
        int n = 0;
        foreach (var given in paths)
        {
            if (string.IsNullOrWhiteSpace(given)) continue;
            string p = KeepSafe(given);
            var had = Items.FirstOrDefault(i => i.Kind == "file" && string.Equals(OutsidePackage.Outside(i.Path), OutsidePackage.Outside(p), StringComparison.OrdinalIgnoreCase));   // dragged out and back: by its real path
            if (had != null) { Latest = had; continue; }
            Items.Insert(0, Latest = new ShelfItem { Kind = "file", Path = p }); n++;
        }
        Log.I("shelf", $"kept {n} file(s)");
        Save();
    }
    /// <summary>
    /// Isola's own captures were moved: what the shelf has of them follows. By where each went, and else by name in
    /// the folders they go to (Isola closed between the two last time).
    /// </summary>
    public void Follow(string from, IReadOnlyDictionary<string, string> moved, params string[] to)
    {
        string old = OutsidePackage.Outside(from);
        int n = 0;
        foreach (var i in Items.Concat(gone.Select(g => g.item)))
        {
            if (i.Kind != "file" || File.Exists(i.Path) || System.IO.Path.GetDirectoryName(i.Path) is not { } dir) continue;
            if (!string.Equals(dir, from, StringComparison.OrdinalIgnoreCase) && !string.Equals(dir, old, StringComparison.OrdinalIgnoreCase)) continue;
            string name = System.IO.Path.GetFileName(i.Path);
            if (!moved.TryGetValue(name, out string at)) at = to.Select(t => System.IO.Path.Combine(t, name)).FirstOrDefault(File.Exists);
            if (at != null) { i.Path = at; n++; }
        }
        if (n == 0) return;
        Log.I("shelf", $"{n} capture(s) on it moved: found where they are now");
        Save();
    }
    public void AddText(string text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) return;
        bool url = Uri.TryCreate(text, UriKind.Absolute, out var u) && (u.Scheme is "http" or "https") && !text.Contains(' ');
        if (Items.FirstOrDefault(i => i.Text == text) is { } had) { Latest = had; return; }
        if (text.Length > LongText && KeepAsFile(text)) return;
        Items.Insert(0, Latest = new ShelfItem { Kind = url ? "link" : "text", Text = text });
        Log.I("shelf", url ? "kept a link" : $"kept {text.Length} chars of text");
        Save();
    }
    /// <summary>
    /// Text longer than this is kept as a text file. The list is held in memory and written whole on every change: a
    /// copied log of 50 MB kept in it cost most of a gigabyte for as long as it was on the shelf.
    /// </summary>
    internal const int LongText = 200_000;
    bool KeepAsFile(string text)
    {
        try
        {
            string dir = System.IO.Path.Combine(imageDir, "files");
            Directory.CreateDirectory(dir);
            string f = Downloads.Unique(dir, $"Text {DateTime.Now:yyyy-MM-dd HHmmss}", ".txt");
            WholeFile.Write(f, System.Text.Encoding.UTF8.GetBytes(text));
            Items.Insert(0, Latest = new ShelfItem { Kind = "file", Path = f });
            Log.I("shelf", $"kept {text.Length} chars of text as a file");
            Save();
            return true;
        }
        catch (Exception ex) { Log.W("shelf", "couldn't keep long text as a file: " + ex.Message); return false; }
    }
    public void AddLink(string url, string title)
    {
        url = url?.Trim();
        if (string.IsNullOrWhiteSpace(url)) return;
        if (Items.FirstOrDefault(i => i.Text == url) is { } had) { Latest = had; return; }
        Items.Insert(0, Latest = new ShelfItem { Kind = "link", Text = url, Title = title?.Trim() ?? "" });
        Log.I("shelf", "kept a link");
        Save();
    }
    /// <summary>A picture couldn't be put on the shelf, and why.</summary>
    public Action<string> Failed;

    /// <summary>Keeps a picture; false if it couldn't be written.</summary>
    public bool AddImage(byte[] png)
    {
        if (png == null || png.Length == 0) return false;
        try
        {
            Directory.CreateDirectory(imageDir);
            string f = System.IO.Path.Combine(imageDir, $"image-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
            void Kept() { Items.Insert(0, Latest = new ShelfItem { Kind = "image", Path = f }); Log.I("shelf", $"kept an image ({png.Length / 1024} KB)"); Save(); }
            if (png.Length > Heavy)
            {
                Task.Run(() =>
                {
                    try { WholeFile.Write(f, png); Ui.Post(Kept); }
                    catch (Exception ex) { Log.W("shelf", "couldn't store a big image: " + ex.Message); Ui.Post(() => Failed?.Invoke(WholeFile.InWords(ex))); }
                });
                return true;
            }
            WholeFile.Write(f, png); Kept();
            return true;
        }
        catch (Exception ex) { Log.W("shelf", "couldn't store image: " + ex.Message); Failed?.Invoke(WholeFile.InWords(ex)); return false; }
    }
    /// <summary>
    /// A file in Windows' temporary folder won't be there long: a picture dragged out of a browser, a file dragged out
    /// of an archive that's cleaned up once it's dropped. The shelf keeps its own copy of those; anything else stays
    /// where it is, however big.
    /// </summary>
    string KeepSafe(string path)
    {
        try
        {
            if (!Passing(path) || !File.Exists(path)) return path;
            string dir = System.IO.Path.Combine(imageDir, "files");
            Directory.CreateDirectory(dir);
            string to = Downloads.Unique(dir, System.IO.Path.GetFileNameWithoutExtension(path), System.IO.Path.GetExtension(path));
            if (!path.StartsWith(DropFolder, StringComparison.OrdinalIgnoreCase) && new FileInfo(path).Length > Heavy) { CopyLater(path, to); return path; }
            // the shelf's is the only copy that lasts: on the disk itself before it has its name (this is the island's
            // thread, so a slow disk isn't waited for)
            string part = to + Isola.Shared.SafeFile.Part;
            if (path.StartsWith(DropFolder, StringComparison.OrdinalIgnoreCase)) File.Move(path, part, true); else File.Copy(path, part, true);
            Isola.Shared.SafeFile.ToDisk(part, Isola.Shared.Vault.Patience);
            File.Move(part, to);
            return to;
        }
        catch (Exception ex) { Log.W("shelf", "couldn't keep a copy of a temporary file: " + ex.Message); return path; }
    }
    /// <summary>A file or picture bigger than this is written off the island's thread, which it would hold still.</summary>
    internal static long Heavy = 8_000_000;

    /// <summary>A big file is on the shelf at once, where it is; the shelf's own copy takes its place when it's made.</summary>
    void CopyLater(string path, string to) => Task.Run(() =>
    {
        string part = to + Isola.Shared.SafeFile.Part;
        try
        {
            File.Copy(path, part, true); File.Move(part, to);
            Ui.Post(() =>
            {
                if (Items.FirstOrDefault(i => i.Kind == "file" && i.Path == path) is { } it) { it.Path = to; Save(); }
                else try { File.Delete(to); } catch { }   // taken off again meanwhile
            });
        }
        catch (Exception ex) { Log.W("shelf", "couldn't keep a copy of a big temporary file: " + ex.Message); try { File.Delete(part); } catch { } }
    });
    /// <summary>Whether a path is somewhere files don't stay (tests keep theirs there).</summary>
    internal static Func<string, bool> Passing = path => path.StartsWith(System.IO.Path.GetTempPath(), StringComparison.OrdinalIgnoreCase);
    /// <summary>Clears what earlier days left in Isola's temporary folder: pictures pasted to convert, things dropped from a browser that weren't kept.</summary>
    internal static void SweepTemp(string root = null, DateTime? now = null)
    {
        foreach (string dir in new[] { "pasted", "dropped" })
            try
            {
                var d = new DirectoryInfo(System.IO.Path.Combine(root ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Isola"), dir));
                if (!d.Exists) continue;
                foreach (var f in d.EnumerateFiles("*", SearchOption.AllDirectories))
                    if ((now ?? DateTime.Now) - (f.CreationTime > f.LastWriteTime ? f.CreationTime : f.LastWriteTime) > TimeSpan.FromDays(3)) try { f.Delete(); } catch { }
                foreach (var s in d.EnumerateDirectories()) if (!s.EnumerateFileSystemInfos().Any()) try { s.Delete(); } catch { }
            }
            catch (Exception ex) { Log.D("shelf", "couldn't tidy the temporary folder: " + ex.Message); }
    }
    /// <summary>Where what's dragged out of a browser or an email is put as it's dropped.</summary>
    public static string DropFolder => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Isola", "dropped");

    // ---- removing, with a way back ----
    /// <summary>What was just removed, while it can still be put back.</summary>
    public IReadOnlyList<ShelfItem> Gone => gone.Select(g => g.item).ToList();
    List<(ShelfItem item, int at)> gone = new();
    long goneTimer;
    /// <summary>How long Undo is offered.</summary>
    public const double UndoFor = 8;
    /// <summary>Files of the shelf's own go to the Recycle Bin (tests just delete theirs).</summary>
    internal static Action<string> Recycle = Shell.Recycle;

    public void Remove(ShelfItem i) => Remove(new[] { i });
    public void Clear() => Remove(Items.ToList());
    public void Remove(IReadOnlyCollection<ShelfItem> which)
    {
        Forget();
        gone = Items.Select((item, at) => (item, at)).Where(x => which.Contains(x.item)).ToList();
        if (gone.Count == 0) return;
        Items.RemoveAll(which.Contains);
        Log.I("shelf", $"removed {gone.Count}");
        goneTimer = Ui.After(UndoFor, () => { goneTimer = 0; Forget(); Changed?.Invoke(); });
        Save();
    }
    /// <summary>Back where they were.</summary>
    public void Undo()
    {
        Ui.Cancel(ref goneTimer);
        foreach (var (item, at) in gone) Items.Insert(Math.Min(at, Items.Count), item);
        gone = new();
        Save();
    }
    /// <summary>
    /// Too late for Undo: the files the shelf made for itself (pictures pasted, screenshots, downloads kept here) go
    /// to the Recycle Bin. Files of yours are only ever pointed at; they're left alone.
    /// </summary>
    public void Forget()
    {
        Ui.Cancel(ref goneTimer);
        var files = gone.Select(g => g.item).Where(i => i.Kind is "image" or "file" && i.Path.StartsWith(imageDir + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            && !Items.Any(k => string.Equals(k.Path, i.Path, StringComparison.OrdinalIgnoreCase))).Select(i => i.Path).ToList();
        gone = new();
        if (files.Count > 0) recycling = Task.WhenAll(recycling, Task.Run(() => { foreach (var f in files) try { Recycle(f); } catch (Exception ex) { Log.W("shelf", "couldn't remove a file: " + ex.Message); } }));
    }
    Task recycling = Task.CompletedTask;
    /// <summary>Isola is closing: what was removed is gone for good, without waiting out the Undo.</summary>
    public void Close() { Forget(); try { recycling.Wait(2000); } catch { } }
    /// <summary>Click: open files and links, copy text. Returns a word to flash, or null.</summary>
    public string Activate(ShelfItem i)
    {
        switch (i.Kind)
        {
            case "text": return Win32.SetClipboardText(i.Text) ? "Copied" : "Can't copy it";
            case "link": Services.Shell.Open(i.Text); return "Opened";
            default: if (i.Exists) Services.Shell.Open(i.Path); return null;
        }
    }
    /// <summary>Right-click: show files in Explorer; copy text and links.</summary>
    public string Secondary(ShelfItem i)
    {
        if (i.Kind is "file" or "image") { Shell.RevealInExplorer(i.Path); return null; }
        return Win32.SetClipboardText(i.Text) ? "Copied" : "Can't copy it";
    }
    void Save()
    {
        try { LaterFile.Write(file, JsonSerializer.Serialize(Items, StoreJson.Default.ListShelfItem)); }
        catch (Exception ex) { Log.W("shelf", "save failed: " + ex.Message); }
        Changed?.Invoke();
    }
}

// ============================================================================
// Clipboard history: Windows' own (the Win+V list)
// ============================================================================

public sealed class ClipItem
{
    public string Id = "";
    public string Kind = "text";          // text, image, files, other
    public string Text = "";              // text, or file names
    public byte[] Image;                  // a picture's bytes, or a small copy of a big one's (then Whole reads the rest)
    /// <summary>Reads a picture as it was copied, when <see cref="Image"/> is only a small copy of it.</summary>
    internal Func<Task<byte[]>> Whole;
    public DateTime At;
    /// <summary>The app it was copied in; null when that isn't known.</summary>
    public ClipFrom From;
    internal Windows.ApplicationModel.DataTransfer.ClipboardHistoryItem Source;
    /// <summary>What it's the same clip as, for its pin (worked out once: a picture's is a hash of its bytes).</summary>
    internal string PinKey;
    /// <summary>Windows' own history had it in this sign-in: gone from there, it was deleted there.</summary>
    internal bool WindowsHad;
    /// <summary>
    /// The whole of a big picture, packed, in memory: Windows throws its own away as soon as the next few copies need the
    /// room (its history holds about 4 MB in all). Null once it's on the disk, when the history is kept there.
    /// </summary>
    internal byte[] Held;
    /// <summary>How big the whole picture is, packed; 0 when that isn't known.</summary>
    internal int Size;
    /// <summary><see cref="Whole"/> reads Isola's own encrypted copy.</summary>
    internal bool OnDisk;
    string line, folded;
    /// <summary>Its start as one line, for its row: all of a long text would be laid out again for every frame.</summary>
    internal string Line => line ??= (Text.Length > 400 ? Text[..400] : Text).Replace("\r", " ").Replace("\n", " ⏎ ").Replace("\t", " ");
    /// <summary>Its text ready to be searched, worked out once.</summary>
    internal string Folded => folded ??= Isola.Island.DashboardPage.Fold(Text);
}

/// <summary>
/// The Win+V clipboard history, through Windows.ApplicationModel.DataTransfer:
/// the same list, so copying, deleting and clearing here is the same as doing
/// it there. If clipboard history is switched off in Windows, a memory-only list
/// of copied text stands in. Neither touches the disk, unless you ask for the
/// history to be kept (<see cref="ClipKept"/>).
/// Windows' list has room for about 4 MB in all: a new screenshot throws out the
/// ones before it, and the texts, and one that's bigger alone never gets in. What
/// it only had no room for stays here, and what it turned away is read by Isola.
/// </summary>
public sealed class ClipboardHistory
{
    public List<ClipItem> Items { get; private set; } = new();
    public int Max = 24;
    public bool WindowsHistory { get; internal set; }
    public event Action Changed;
    uint lastSeq;
    long refreshTimer, readTimer; double readBy;
    bool busy, pending;
    /// <summary>The history has been read once (whatever came back), so an empty list really is empty.</summary>
    public bool Loaded { get; private set; }

    internal readonly ClipSources Sources = new();
    /// <summary>The app that has just put something on the clipboard.</summary>
    internal Func<ClipFrom> Copier = ClipSources.Now;
    /// <summary>The app a pinned item is from: put back on the clipboard, it isn't "from Isola".</summary>
    public Func<ClipItem, ClipFrom> PinFrom = _ => null;
    /// <summary>Whose it is, of something copied now or again; one that Isola put back is still from where it was first.</summary>
    ClipFrom Whose(ClipItem i)
    {
        var f = Sources.At(i.At);
        if (f != ClipSources.Own) return f ?? i.From;
        if (i.From != null) return i.From;
        string key = ClipPins.KeyOf(i);
        return Items.FirstOrDefault(q => q != i && q.From != null && q.Kind == i.Kind && ClipPins.KeyOf(q) == key)?.From ?? PinFrom(i) ?? f;
    }

    ClipKept kept; bool reading;

    int keepDays; long pruneTimer;
    internal Func<DateTime> Today = () => DateTime.Now;
    /// <summary>
    /// While the history is kept, clips last copied longer ago than this many days go, from the disk too; 0 for never.
    /// Pinned clips are kept apart from it, and Windows' own history is left alone.
    /// </summary>
    public int KeepDays { get => keepDays; set { if (keepDays == value) return; keepDays = value; Prune(); } }

    bool Old(ClipItem i) => kept != null && keepDays > 0 && i.At < Today().AddDays(-keepDays);

    /// <summary>Deletes what's too old by now, and looks again in an hour.</summary>
    void Prune()
    {
        Ui.Cancel(ref pruneTimer);
        if (kept == null || keepDays == 0) return;
        if (Items.Any(Old)) Note();
        pruneTimer = Ui.After(3600, () => { pruneTimer = 0; Prune(); });
    }

    /// <summary>
    /// Kept through a restart from here on, with what was kept before put back; or no longer, and off the disk.
    /// </summary>
    public void Keep(ClipKept on)
    {
        if (on == null) { kept?.Wipe(); kept = null; reading = false; Prune(); return; }
        if (kept != null) return;
        kept = on; reading = true;
        Task.Run(() =>
        {
            var before = on.Read();
            Ui.Post(() =>
            {
                if (kept != on || !reading) return;   // turned off again, or cleared, while it was read
                reading = false;
                Items = Merge(Items, before, null);
                Log.I("clip", $"{before.Count} item(s) kept from before");
                Note(); Prune();
                Refresh();   // what was deleted from Windows' list while Isola was closed goes here too
            });
        });
    }
    public bool Kept => kept != null;
    public bool FlushKept(int milliseconds = 3000) => kept?.Flush(milliseconds) ?? true;

    /// <summary>The list changed: shown, and kept if it's to be (not before what was kept is back in it, or that would be lost).</summary>
    void Note()
    {
        // (a list of its own when some go: the old one may be being drawn or written)
        if (Items.Any(Old)) { int n = Items.Count; Items = Items.Where(i => !Old(i)).ToList(); Log.I("clip", $"{n - Items.Count} item(s) older than {keepDays} days deleted"); }
        Fit();
        if (!reading) kept?.Save(Items);
        Changed?.Invoke();
    }

    /// <summary>
    /// What Windows has now, with what was kept from before among it by age, each clip once. One Windows had in this
    /// sign-in and hasn't now was deleted there (Win+V), so it goes here too, unless its list was full and it only fell
    /// off the end. <paramref name="full"/>: whether it was; null when it isn't Windows' list that changed.
    /// <paramref name="room"/>: something was copied just now, so Windows made room for it: what's gone wasn't deleted by
    /// anyone, unless it says it was.
    /// </summary>
    internal List<ClipItem> Merge(List<ClipItem> now, List<ClipItem> had, bool? full, Func<ClipItem, bool> room = null)
    {
        var list = new List<ClipItem>(now);
        var ids = now.Select(i => i.Id).ToHashSet();
        var same = now.Where(ClipKept.Keeps).Select(ClipPins.KeyOf).ToHashSet();
        var oldest = now.Count == 0 ? DateTime.MaxValue : now.Min(i => i.At);
        foreach (var i in had)
        {
            // Windows' list, read anew after a restart, doesn't know what each is from; what was kept does
            if (i.From != null && ClipKept.Keeps(i) && now.FirstOrDefault(n => n.From == null && (n.Id == i.Id || ClipKept.Keeps(n) && ClipPins.KeyOf(n) == ClipPins.KeyOf(i))) is { } twin) twin.From = i.From;
            if (ids.Contains(i.Id) || !ClipKept.Keeps(i) || !same.Add(ClipPins.KeyOf(i))) continue;
            if (full != null && i.WindowsHad)
            {
                if (room?.Invoke(i) != true && (full == false || i.At > oldest)) continue;
                i.WindowsHad = false; i.Source = null;
            }
            int at = list.FindIndex(q => q.At < i.At);
            list.Insert(at < 0 ? list.Count : at, i);
        }
        if (list.Count > Max) list.RemoveRange(Max, list.Count - Max);
        return list;
    }
    /// <summary>As many as Windows' own history holds.</summary>
    internal const int WindowsHolds = 25;

    bool started;
    public void Start()
    {
        if (started) return;   // turned off and on again in Settings: its listeners are already there
        started = true;
        try
        {
            WindowsHistory = Windows.ApplicationModel.DataTransfer.Clipboard.IsHistoryEnabled();
            Windows.ApplicationModel.DataTransfer.Clipboard.HistoryEnabledChanged += (_, _) => Ui.Post(() => { WindowsHistory = Windows.ApplicationModel.DataTransfer.Clipboard.IsHistoryEnabled(); Refresh(); });
            Windows.ApplicationModel.DataTransfer.Clipboard.HistoryChanged += (_, _) => Ui.Post(Refresh);
            Log.I("clip", WindowsHistory ? "using Windows clipboard history" : "Windows clipboard history is off; keeping a memory-only list");
        }
        catch (Exception ex) { WindowsHistory = false; Log.W("clip", "clipboard history API unavailable: " + ex.Message); }
        Refresh();
    }

    /// <summary>Development only (recordings): a made-up list in place of Windows' clipboard history, which is never read then.</summary>
    public void Showcase(IEnumerable<ClipItem> items)
    {
        WindowsHistory = false; Items = items.ToList(); Loaded = true;
        Changed?.Invoke();
    }

    /// <summary>Debounced re-read of Windows' list.</summary>
    public void Refresh()
    {
        // Windows' history is off (as Windows comes): there's nothing to read, and what's copied from here on is added as
        // it comes. Not counted as read, the tab showed placeholders for a list that was never coming
        if (!WindowsHistory) { if (!Loaded) { Loaded = true; Changed?.Invoke(); } return; }
        Ui.Cancel(ref refreshTimer);
        refreshTimer = Ui.After(0.15, () => { refreshTimer = 0; _ = Load(); });
    }

    /// <summary>Windows' own list (tests give one, so they never read the real one).</summary>
    internal Func<Task<Windows.ApplicationModel.DataTransfer.ClipboardHistoryItemsResult>> List = () => Windows.ApplicationModel.DataTransfer.Clipboard.GetHistoryItemsAsync().AsTask();

    async Task Load()
    {
        if (busy) { pending = true; return; }
        busy = true;
        // taken here, on the UI thread: the list changes there while this reads
        var known = new Dictionary<string, ClipItem>();
        foreach (var i in Items) known[i.Id] = i;
        try
        {
            var r = await List().ConfigureAwait(false);
            if (r.Status != Windows.ApplicationModel.DataTransfer.ClipboardHistoryItemsResultStatus.Success) { Log.D("clip", "history read: " + r.Status); return; }
            var list = new List<ClipItem>(); var fresh = new List<ClipItem>();
            foreach (var it in r.Items.Take(Max))
            {
                if (known.TryGetValue(it.Id, out var have)) {
                    have.Source = it; have.WindowsHad = true; list.Add(have);
                    if (it.Timestamp.LocalDateTime is var again && again > have.At) { have.At = again; fresh.Add(have); }   // copied again: its age starts over
                    continue;
                }
                var ci = new ClipItem { Id = it.Id, At = it.Timestamp.LocalDateTime, Source = it, WindowsHad = true };
                if (Old(ci)) continue;   // Windows still has it: not read again at every copy only to be dropped
                var c = it.Content;
                try
                {
                    if (c.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)) { ci.Kind = "text"; ci.Text = await c.GetTextAsync().AsTask().ConfigureAwait(false); }
                    else if (c.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Bitmap))
                    {
                        ci.Kind = "image"; ci.Text = "Image";
                        Task<byte[]> Read() => ReadPicture(c);
                        Slim(ci, await Read().ConfigureAwait(false), Read);
                    }
                    else if (c.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
                    {
                        ci.Kind = "files";
                        var files = await c.GetStorageItemsAsync().AsTask().ConfigureAwait(false);
                        ci.Text = string.Join(", ", files.Select(f => f.Name));
                    }
                    else { ci.Kind = "other"; ci.Text = string.Join(", ", c.AvailableFormats.Take(2)); }
                }
                catch (Exception ex) { ci.Kind = "other"; ci.Text = "(unreadable: " + ex.Message + ")"; }
                list.Add(ci); fresh.Add(ci);
            }
            bool full = r.Items.Count >= Math.Min(Max, WindowsHolds);
            Ui.Post(() => Take(list, fresh, full));
        }
        catch (Exception ex) { Log.D("clip", "history read failed: " + ex.Message); }
        // on the UI thread too: a change noted between "not busy" and the look at it here was forgotten
        finally { Ui.Post(() => { busy = false; if (!Loaded) { Loaded = true; Changed?.Invoke(); } if (pending) { pending = false; Refresh(); } }); }
    }

    /// <summary>How long after a copy a change to Windows' list is still put down to it.</summary>
    const double JustNow = 3;

    /// <summary>Windows' list as it is now; <paramref name="fresh"/>: what's new in it, or copied again.</summary>
    internal void Take(List<ClipItem> list, List<ClipItem> fresh, bool full)
    {
        foreach (var i in fresh) i.From = Whose(i);
        // one Isola had read itself, thinking Windows had turned it away
        foreach (var i in fresh) if (i.Kind == "image") Items.RemoveAll(o => o.Kind == "image" && o.Source == null && !o.WindowsHad && Math.Abs((o.At - i.At).TotalSeconds) < Same && Alike(o, i));
        // Windows makes room only for something new. The list emptied is always somebody clearing it, and what was copied a
        // moment ago is never what it throws out
        var now = Today(); bool copied = Sources.Last > now.AddSeconds(-JustNow);
        bool Room(ClipItem i) => list.Count > 0 && (fresh.Count > 0 || copied && i.At < now.AddSeconds(-JustNow));
        int had = list.Count;
        Items = Merge(list, Items, full, Room); Loaded = true;
        if (Items.Count > had) Log.D("clip", $"{had} in Windows' list, {Items.Count} here");
        Note();
        var hold = kept == null ? fresh.Where(i => i.Whole != null && i.Held == null).ToList() : null;
        if (hold?.Count > 0) _ = Task.Run(() => Hold(hold));
    }

    /// <summary>What the whole pictures may take in memory together: past it the oldest go.</summary>
    internal long MaxHeld = 150_000_000;
    /// <summary>One bigger than this, packed, isn't held.</summary>
    internal const int MaxOneHeld = 60_000_000;
    /// <summary>
    /// The most dots a picture may have to be read by Isola: 8K has 33 million. On the clipboard each is 4 bytes, and it's
    /// there twice while it's read or put back.
    /// </summary>
    internal const long MaxDots = 64_000_000;

    /// <summary>Takes the pictures whole while Windows still has them.</summary>
    async Task Hold(List<ClipItem> fresh)
    {
        foreach (var i in fresh)
            try { if (ClipPins.Packed(await i.Whole().ConfigureAwait(false), MaxOneHeld) is { } b) Ui.Post(() => { i.Size = b.Length; if (!i.OnDisk) i.Held = b; Fit(); }); }
            catch (Exception ex) { Log.D("clip", "a picture couldn't be held whole: " + ex.Message); }
    }

    /// <summary>Lets go of the oldest whole pictures past what they may take; one there's no other copy of goes from the list too.</summary>
    void Fit()
    {
        long sum = 0; List<ClipItem> gone = null;
        foreach (var i in Items)
            if (i.Held is { } b && (sum += b.Length) > MaxHeld) { i.Held = null; if (i.Source == null && !i.OnDisk) (gone ??= new()).Add(i); }
        if (gone == null) return;
        Items = Items.Where(i => !gone.Contains(i)).ToList();
    }

    // ---- pictures Windows turned away --------------------------------------------------------------------------------

    /// <summary>How long Windows gets to put a picture in its history before Isola looks whether it did, and how near to the copy its time is.</summary>
    internal const double TurnedAway = 0.7, Same = 2;
    long ownTimer;
    /// <summary>A picture and nothing else is on the clipboard (a cell copied in Excel is one too, beside its text).</summary>
    internal Func<bool> PictureThere = Win32.ClipboardIsPicture;
    /// <summary>The picture on the clipboard, as PNG; null when there's none, or it asked not to be kept.</summary>
    internal Func<byte[]> PictureReader = () => Win32.ClipboardPrivate() ? null : Win32.GetClipboardPng(MaxDots, MaxOneHeld);

    void LookForPicture()
    {
        Ui.Cancel(ref ownTimer);
        if (!PictureThere()) return;
        var at = Today(); int tries = 0;
        void Look()
        {
            ownTimer = 0;
            if (Items.Any(i => i.Kind == "image" && Math.Abs((i.At - at).TotalSeconds) < Same)) return;
            if ((busy || pending || refreshTimer != 0) && tries++ < 10) { ownTimer = Ui.After(TurnedAway, Look); return; }   // it's still reading Windows' list
            uint seq = Sequence();
            Task.Run(() =>
            {
                try
                {
                    var b = PictureReader();
                    if (b == null || b.Length > MaxOneHeld) return;
                    if (Sequence() != seq) { Log.D("clip", "something else was copied as a picture was read"); return; }
                    var ci = new ClipItem { Id = Guid.NewGuid().ToString(), Kind = "image", Text = "Image", At = at };
                    Slim(ci, b, () => Task.FromResult<byte[]>(null));
                    if (ci.Image == null) return;
                    ci.Size = b.Length;
                    if (ci.Whole != null) ci.Held = b;   // a small one is kept whole as it is
                    Ui.Post(() => Add(ci));
                }
                catch (Exception ex) { Log.W("clip", "the copied picture couldn't be read: " + ex.Message); }
            });
        }
        ownTimer = Ui.After(TurnedAway, Look);
    }

    void Add(ClipItem ci)
    {
        if (!WindowsHistory) return;
        // put back on the clipboard from Win+V, or copied again: it's in the list
        if (Items.FirstOrDefault(i => i.Kind == "image" && Alike(i, ci)) is { } have)
        {
            if (have.WindowsHad || have.At > ci.At) return;
            Items.Remove(have); have.At = ci.At; ci = have;
        }
        else { ci.From = Whose(ci); Log.D("clip", $"a picture Windows' history had no room for: {(ci.Held ?? ci.Image).Length / 1000} KB"); }
        int at = Items.FindIndex(q => q.At <= ci.At);
        Items.Insert(at < 0 ? Items.Count : at, ci);
        if (Items.Count > Max) Items.RemoveRange(Max, Items.Count - Max);
        Note();
    }

    /// <summary>
    /// The same picture, though its bytes aren't: Windows hands it out as a bitmap, the app that copied it as PNG. By a small
    /// copy of each, which is the same but for rounding.
    /// </summary>
    internal static bool Alike(ClipItem a, ClipItem b)
    {
        if (ClipPins.KeyOf(a) == ClipPins.KeyOf(b)) return true;
        if (a.Image == null || b.Image == null) return false;
        try
        {
            using var wic = new Vortice.WIC.IWICImagingFactory();
            var (p, w, h) = PictureLoader.Small(wic, null, a.Image); var (q, w2, h2) = PictureLoader.Small(wic, null, b.Image);
            if (w != w2 || h != h2) return false;
            long off = 0; for (int i = 0; i < p.Length; i++) if ((i & 3) != 3) { int d = Math.Abs(p[i] - q[i]); if (d > 24) return false; off += d; }
            return off <= p.Length;
        }
        catch (Exception ex) { Log.D("clip", "two pictures couldn't be compared: " + ex.Message); return false; }
    }

    static async Task<byte[]> ReadPicture(Windows.ApplicationModel.DataTransfer.DataPackageView c)
    {
        var bmp = await c.GetBitmapAsync().AsTask().ConfigureAwait(false);
        using var s = await bmp.OpenReadAsync().AsTask().ConfigureAwait(false);
        if (s.Size > 150_000_000) return null;
        using var ns = s.AsStreamForRead(); using var ms = new MemoryStream((int)s.Size);
        await ns.CopyToAsync(ms).ConfigureAwait(false);
        return ms.ToArray();
    }

    /// <summary>A picture up to this big is kept as it is.</summary>
    internal const int SmallPicture = 400_000;

    /// <summary>
    /// Keeps a small copy of a big picture, and the way to read it whole again (to pin it). Windows hands out screenshots
    /// uncompressed, 8 MB for a full HD one and 33 for 4K: a list of them kept hundreds of megabytes for its thumbnails.
    /// </summary>
    internal static void Slim(ClipItem ci, byte[] whole, Func<Task<byte[]>> read)
    {
        if (whole == null || whole.Length <= SmallPicture) { ci.Image = whole; return; }
        ci.PinKey = ClipPins.Key("image", null, whole);
        try
        {
            using var wic = new Vortice.WIC.IWICImagingFactory();
            var (px, w, h) = PictureLoader.Small(wic, null, whole);
            ci.Image = Png.Encode(px, w, h); ci.Whole = async () => ci.Held ?? await read().ConfigureAwait(false);
        }
        catch (Exception ex) { Log.D("clip", "a copied picture didn't open: " + ex.Message); }
    }

    /// <summary>How long the clipboard is left alone after it changes, and the longest that's put off while it keeps changing.</summary>
    internal const double Settles = 0.15, SettlesBy = 0.6;

    /// <summary>
    /// WM_CLIPBOARDUPDATE: only used when Windows' history is off. Only one program can have the clipboard open, and most
    /// aren't done with it as it changes: read at once, the program copying failed to finish ("the clipboard operation did
    /// not succeed"), or the one being pasted into got nothing. So it's read a moment later.
    /// </summary>
    public void OnUpdate()
    {
        try { Sources.Note(Today(), Copier()); } catch (Exception ex) { Log.D("clip", "can't tell which app copied: " + ex.Message); }
        if (WindowsHistory) { if (Sequence() != lastSeq) LookForPicture(); return; }
        if (Sequence() == lastSeq) return;
        double now = Ui.Clock.Now;
        if (readTimer == 0) readBy = now + SettlesBy;
        Ui.Cancel(ref readTimer);
        readTimer = Ui.After(Math.Clamp(readBy - now, 0, Settles), () => { readTimer = 0; Read(); });
    }
    internal Func<uint> Sequence = Win32.GetClipboardSequenceNumber;
    /// <summary>The clipboard's text, or null for one that asked not to be kept (a password, as password managers mark them).</summary>
    internal Func<string> Reader = () => Win32.ClipboardPrivate() ? null : Win32.GetClipboardText();

    void Read()
    {
        uint seq = Sequence();
        if (WindowsHistory || seq == lastSeq) return;
        lastSeq = seq;
        string s = null;
        try { s = Reader(); } catch { }
        if (string.IsNullOrWhiteSpace(s) || s.Length > 20000) return;
        var one = new ClipItem { Id = Guid.NewGuid().ToString(), Kind = "text", Text = s, At = Today() }; one.From = Whose(one);
        Items.RemoveAll(i => i.Kind == "text" && i.Text == s);
        Items.Insert(0, one);
        if (Items.Count > Max) Items.RemoveRange(Max, Items.Count - Max);
        Note();
    }

    /// <summary>Puts it back on the clipboard; false when that couldn't be done.</summary>
    public bool Copy(ClipItem i)
    {
        if (i.Source != null)
        {
            var r = Windows.ApplicationModel.DataTransfer.Clipboard.SetHistoryItemAsContent(i.Source);
            Log.D("clip", "copy from history -> " + r);
            if (r == Windows.ApplicationModel.DataTransfer.SetHistoryItemAsContentStatus.Success) return true;
        }
        if (i.Kind == "text") return CopyText(i.Text);
        if (i.Kind != "image" || i.Image == null) return false;
        // a picture kept from before: Windows no longer has it, so it's put there whole, and not listed twice
        return i.Whole == null && First(i, ClipPins.Copy(new PinnedClip { Kind = "image", Image = i.Image }, null, ImageAgain));
    }

    bool First(ClipItem i, bool done)
    {
        if (!Own(done)) return false;
        i.At = Today(); Items.Remove(i); Items.Insert(0, i); Note();
        return true;
    }

    /// <summary>A picture bigger than this, packed, is opened off the island's thread: one in 8K takes a third of a second.</summary>
    internal const int Heavy = 500_000;

    /// <summary>
    /// Puts an item, or a pin, back on the clipboard, and says whether that worked: at once, or for a big picture as soon as
    /// it's opened. Nothing waits for it meanwhile.
    /// </summary>
    public void Copy(ClipItem i, PinnedClip pin, Action<bool> done)
    {
        if (pin != null)
        {
            if (pin.Kind == "image" && pin.Image?.Length > Heavy) Later(() => Task.FromResult(pin.Image), ImageWriter, done);
            else done(ClipPins.Copy(pin, CopyText, ImageWriter));
        }
        else if (Copy(i)) done(true);
        // (only the small copy is left when it can't be read: that isn't what was copied)
        else if (i.Kind == "image" && i.Whole is { } whole) Later(whole, ImageAgain, ok => done(First(i, ok)));
        else done(false);
    }

    static void Later(Func<Task<byte[]>> read, Func<Isola.Shell.Shot, byte[], bool> write, Action<bool> done) => Task.Run(async () =>
    {
        bool ok = false;
        try { ok = await read().ConfigureAwait(false) is { } b && ClipPins.Copy(new PinnedClip { Kind = "image", Image = b }, null, write); }
        catch (Exception ex) { Log.W("clip", "the whole picture couldn't be put back: " + ex.Message); }
        Ui.Post(() => done(ok));
    });

    /// <summary>Puts text on the clipboard, without it coming back as a new copy in the memory-only list.</summary>
    public bool CopyText(string s) => Own(TextWriter(s));
    /// <summary>Isola put it there itself: nothing to read (it's what a paste is about to).</summary>
    bool Own(bool done) { if (done) lastSeq = Sequence(); return done; }
    /// <summary>Puts text alone on the clipboard for one paste: it's in the history already, with its formatting, and isn't added again.</summary>
    public bool CopyPlain(string s) => Own(PlainWriter(s));
    internal Func<string, bool> PlainWriter = s => Win32.SetClipboardText(s, remember: false);
    /// <summary>Where text and pictures go when copied from here: the clipboard (tests catch them instead).</summary>
    internal Func<string, bool> TextWriter = Win32.SetClipboardText;
    internal Func<Isola.Shell.Shot, byte[], bool> ImageWriter = (s, png) => Isola.Shell.ScreenGrab.ToClipboard(s, png);
    internal Func<Isola.Shell.Shot, byte[], bool> ImageAgain = (s, png) => Isola.Shell.ScreenGrab.ToClipboard(s, png, remember: false);

    public void Delete(ClipItem i)
    {
        if (i.Source != null) { try { Windows.ApplicationModel.DataTransfer.Clipboard.DeleteItemFromHistory(i.Source); } catch (Exception ex) { Log.W("clip", "delete failed: " + ex.Message); } }
        Items.Remove(i);
        Note();
    }

    public void Clear()
    {
        if (WindowsHistory) { try { Windows.ApplicationModel.DataTransfer.Clipboard.ClearHistory(); } catch (Exception ex) { Log.W("clip", "clear failed: " + ex.Message); } }
        Items.Clear(); reading = false;
        Log.I("clip", "clipboard history cleared");
        Note();
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(List<Note>))]
[JsonSerializable(typeof(List<ShelfItem>))]
[JsonSerializable(typeof(List<PinnedClip>))]
public partial class StoreJson : JsonSerializerContext { }
