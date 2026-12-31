using System.Numerics;
using Isola.App;
using Isola.Render;
using Isola.Services;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>
/// The expanded island: a tab strip and one panel per feature. Tabs slide in
/// the direction you moved; the island's height springs to fit each panel.
/// </summary>
public sealed partial class DashboardPage : Page
{
    sealed record TabDef(string Id, float Height)
    {
        public string Label => IslandTabs.Get(Id).Label;
        public char Glyph => IslandTabs.Get(Id).Glyph;
    }
    static readonly Dictionary<string, TabDef> AllTabs = new TabDef[]
    {
        new("media", 292), new("sound", 400), new("home", 330),
        new("weather", 312),   // the hours/days row needs its own 32
        new("calendar", 320),
        new("system", 384),
        new("controls", 300),
        new("notes", 320), new("shelf", 330), new("downloads", 330), new("convert", 352), new("clipboard", 320), new("timer", 270), new("mirror", 300), new("devices", 400), new("recent", 360),
    }.ToDictionary(t => t.Id);
    string visiting;   // a hidden tab opened by name (a note added from search, files dropped): shown until the island closes
    readonly Island isl;
    List<TabDef> tabs = new();
    int prevTab = -1; int dir = 1;
    // the tab on its way out keeps the layout it had: its panel, and what was picked on it (see Select). Drawn at the
    // new tab's size instead, everything placed from its bottom or middle jumped as the island set off for that size
    Box panelLive, panelOut; bool drawingOut, outConvShelf, outPromptShelf, tabMoving;
    internal Action<string, Ux> DrewOut;   // tests: the outgoing tab was drawn, with its controls
    float npCard, npLyr;   // Now Playing's card and lyrics heights, as last drawn live
    readonly TextBox noteBox = new() { Placeholder = "Add a to-do, or a reminder like \u201ccall Sam at 5\u201d", MaxLength = 400 };
    // a time picked from the quick times, for what's typed (or about to be); kept as a note anyway (the chip's x);
    // the quick times showing
    DateTime? noteWhen; bool noteAsNote, noteTimes;
    /// <summary>The reminder what's typed would add, or null for a plain note: a time picked from the quick times, or
    /// one read from the words ("at 20", "in 10 min", "every day at 8") unless the chip was closed.</summary>
    internal ReminderAsk NotePending()
    {
        string text = noteBox.Text.Trim();
        var read = !noteAsNote && Reminders.Sounds(text) ? Reminders.Parse(text, isl.Clock.Wall) : null;
        if (noteWhen is DateTime at) return new ReminderAsk(read?.What ?? (text.Length > 0 ? text : ""), at, "");
        return read;
    }
    internal bool NoteTimesForTest => noteTimes;
    double noteBadAt = -10;
    internal string NoteTextForTest => noteBox.Text;
    internal void TypeNoteForTest(string s) => noteBox.Set(s);
    // what's typed and not added yet, kept a second behind the typing: it's there again after a crash or a restart
    string draftFile, draftSaved = ""; long draftTimer;
    public void KeepDraft(string file)
    {
        try { draftSaved = LaterFile.Read(file) ?? ""; } catch { }
        if (draftSaved.Length > 0) noteBox.Set(draftSaved);
        draftFile = file;
    }
    public void SaveDraft()
    {
        Ui.Cancel(ref draftTimer);
        if (draftFile == null || noteBox.Text == draftSaved) return;
        LaterFile.Write(draftFile, draftSaved = noteBox.Text);
    }
    internal bool NoteHintForTest => isl.Clock.Now - noteBadAt < 3;
    bool noteFocused;
    readonly TextBox timerBox = new() { Placeholder = "Any length: 7m, 1:30, 1h 20m", MaxLength = 24 };
    bool timerFocused;
    double timerBadAt = -10;
    readonly Dictionary<string, float> scroll = new();   // scroll targets; what's drawn springs toward them
    static readonly SpringSpec ScrollSpring = new(0.28, 1.0);
    double lastMixer = -1, lastHa = -1;
    string copiedFlash; double copiedAt;

    public DashboardPage(Island isl)
    {
        this.isl = isl;
        requestFrame = () => isl.Host.RequestFrame();
        noteBox.Submit = () =>
        {
            var notes = isl.Svc?.Notes; if (notes == null) return;
            // a time in it makes it a reminder, said with "remind me" or not (the chip showed which time); "remind me"
            // without a time says what's missing rather than guess; a picked time with nothing typed waits for words
            var r = NotePending(); var top = notes.Items.FirstOrDefault();
            if (r is { What.Length: > 0 }) notes.AddReminder(r);
            else if (noteWhen != null || !noteAsNote && Reminders.Asks(noteBox.Text)) { noteBadAt = isl.Clock.Now; isl.Ux.Kick("notes:shake", 36); return; }
            else notes.Add(noteBox.Text);
            noteBox.Set(""); sentFrom = noteBox; noteBadAt = -10;
            if (notes.Items.FirstOrDefault() is { } made && made != top) Arrives(made);
            noteWhen = null; noteAsNote = false; noteTimes = false;
        };
        noteBox.Changed = () => { if (draftFile == null) return; if (noteBox.Text.Length == 0) SaveDraft(); else if (draftTimer == 0) draftTimer = Ui.After(1, SaveDraft); };
        noteBox.Escape = () => { noteFocused = false; isl.DoneTyping(); };
        timerBox.Submit = () => StartTyped();
        timerBox.Escape = () => { timerFocused = false; isl.DoneTyping(); };
        InitDownloads();
        InitClipboard();
    }

    public override string Key => "dashboard";
    // The tabs come in your order, without the ones you've hidden (Settings -> Widgets -> Tabs), and only once
    // they're set up: Home when Home Assistant is set up and reachable (an empty Home tab with "not set up" was most
    // people's first sight of it), Weather once it has somewhere to read the weather from.
    // Tabs are chosen by position, so when the set changes the island stays on
    // the same tab by name instead of sliding onto its neighbor.
    List<TabDef> Tabs()
    {
        var ready = IslandTabs.Ordered(isl.Cfg.TabOrder).Where(Ready).Select(id => AllTabs[id]).ToList();
        var now = ready.Where(t => !isl.Cfg.HiddenTabs.Contains(t.Id) || t.Id == visiting).ToList();
        if (now.Count == 0) now = ready;   // every one hidden (by hand, in the file): never an island with no tabs
        if (tabs != null && !now.Select(t => t.Id).SequenceEqual(tabs.Select(t => t.Id)))
        {
            string was = tabs.ElementAtOrDefault(Math.Clamp(isl.Tab, 0, Math.Max(0, tabs.Count - 1)))?.Id;
            int i = now.FindIndex(t => t.Id == was);
            isl.Tab = i >= 0 ? i : Math.Clamp(isl.Tab, 0, Math.Max(0, now.Count - 1));
        }
        tabs = now;
        return tabs;
    }
    bool Ready(string id) => IslandTabs.Unready(id, isl.Cfg, isl.Svc?.Ha?.Configured == true, isl.Svc?.Ha?.Usable == true, isl.Svc?.Bluetooth?.Missing == true) == null;

    /// <summary>
    /// A tab's place, to open it: one you've hidden is shown for this visit (opened by name, as adding a note from
    /// search does), and goes from the strip again once the island closes.
    /// </summary>
    public int TabIndex(string id)
    {
        if (isl.Cfg.HiddenTabs.Contains(id) && visiting != id && AllTabs.ContainsKey(id) && Ready(id)) visiting = id;
        return Math.Max(0, Tabs().FindIndex(t => t.Id == id));
    }
    internal IReadOnlyList<string> TabIds => Tabs().Select(t => t.Id).ToList();
    public string CurrentTabId => CurrentId;
    /// <summary>What's done on the open tab may be answered at once by a notice with a sound (nothing to paste, a file that can't be converted, a device let go of).</summary>
    internal bool MayAnswer => prompt == null && CurrentId is "shelf" or "clipboard" or "downloads" or "convert" or "devices";
    internal string CurrentIdForTest => CurrentId;
    string CurrentId => Tabs().ElementAtOrDefault(Math.Clamp(isl.Tab, 0, Math.Max(0, tabs.Count - 1)))?.Id ?? "media";

    /// <summary>
    /// How far a strip of tabs <paramref name="total"/> wide scrolls in a lane <paramref name="lane"/> wide so the
    /// chosen tab (starting at <paramref name="selStart"/>, <paramref name="selW"/> wide) sits in the middle where it
    /// can, without scrolling past either end.
    /// </summary>
    internal static float StripOffset(float total, float lane, float selStart, float selW)
        => total <= lane ? 0 : Math.Clamp(selStart + selW / 2 - lane / 2, 0, total - lane);

    /// <summary>
    /// Where a row too long for its lane comes to rest, and which ends then have tabs beyond them. An end with more has
    /// an arrow, its room narrows the lane, and a narrower lane scrolls the row further, which can bring out the other
    /// arrow: worked out to its end here. Taken a step a frame from the last frame's answer, the row found its place
    /// in view, sliding and bouncing every time the island opened on a tab in the middle.
    /// </summary>
    internal static (float offset, bool left, bool right) StripEnds(float total, float lane, float selStart, float selW)
    {
        bool left = false, right = false;
        float at = 0;
        for (int i = 0; i < 3; i++)   // an arrow only ever adds room: two at most, then nothing changes
        {
            float room = lane - (left ? ArrowRoom : 0) - (right ? ArrowRoom : 0);
            at = StripOffset(total, room, selStart, selW);
            bool l = left || at > 1, r = right || total - room - at > 1;
            if (l == left && r == right) break;
            (left, right) = (l, r);
        }
        return (at, left, right);
    }

    /// <summary>What's running that this tab doesn't already show (Downloads and Convert show their jobs, Timer the timer).</summary>
    List<string> Extras(string tab) => CompactPage.Running(isl).Where(k => !(k == "download" && tab is "downloads" or "convert") && !(k == "timer" && tab == "timer")).ToList();

    public override (float, float, float) Size(Island i)
    {
        if (prompt != null) return (Math.Min(620, isl.Host.WindowWidth - 24), PromptH + (Paint.StatusRowOn(isl) ? Paint.StatusRowH : 0), 40);
        var t = Tabs(); if (t.Count == 0) return (420, 120, 36);
        isl.Tab = Math.Clamp(isl.Tab, 0, t.Count - 1);
        float h = t[isl.Tab].Height;
        if (t[isl.Tab].Id == "home")
        {
            // four rows fit before the grid scrolls (440 clipped the fourth by 8 DIP)
            h = Math.Clamp(104 + HaRows() * (TileH + 10), 220, 450);
            // nothing to show yet: room for the words and their button with space around them (a one-row grid's
            // height crowded them against the island's edge)
            if (isl.Svc?.Ha is { Configured: false } || isl.Cfg.HaEntities.Count == 0) h = 270;
        }
        // room for the app chips: the same count the layout uses (sessions with something to show)
        if (t[isl.Tab].Id == "media" && (isl.Svc?.Media?.Sessions.Count(s => !string.IsNullOrEmpty(s.Title)) ?? 0) > 1) h += 34;
        if (t[isl.Tab].Id == "media" && SpotifyRow()) h += SpotifyRowH;
        if (FitHeight(t[isl.Tab].Id) is float fit) h = fit;
        if (t[isl.Tab].Id == "media") h += LyricsRoom(isl.Svc?.Media?.Current);
        h += Extras(t[isl.Tab].Id).Count * CompactPage.ActivityRowH;
        h += isl.InlineRoom;   // a notice came in: a row for it at the bottom (and its buttons' rows)
        if (Paint.StatusRowOn(isl)) h += Paint.StatusRowH + StatusGap;   // the time and battery along the top
        if (t[isl.Tab].Id == "weather" && wxDetail >= 0) h += WxDetailH - 94;   // an hour or day opened into its details
        // something was just deleted: the island keeps its size while that comes apart, then follows the rows. Made for
        // what was left at once, it cut the bottom row off, dust and all, and the rows closing up under the others
        settledH = h;
        if (isl.Ux.Dust.Blows != blows) { blows = isl.Ux.Dust.Blows; closingOn = CurrentId; closingFrom = isl.CurrentHeight; }
        if (closingOn == CurrentId && isl.Ux.Dust.KeepsRoom) h = Math.Max(h, closingFrom);
        // never wider than its screen (a small screen at a large scale is narrower than 620)
        return (Math.Min(620, isl.Host.WindowWidth - 24), h, 40);
    }
    int blows; string closingOn; float closingFrom, settledH;
    /// <summary>The room the open tab has beyond its own size, as the island closes up after a deletion.</summary>
    float spare;

    /// <summary>Rows the Home grid needs, counting climate tiles as two cells.</summary>
    int HaRows()
    {
        int k = 0;
        foreach (var id in isl.Cfg.HaEntities)
        {
            int span = id.StartsWith("climate.") ? 2 : 1;
            if (k % 4 + span > 4) k += 4 - k % 4;
            k += span;
        }
        return Math.Max(1, (int)Math.Ceiling(k / 4.0));
    }

    public override void Shown(Island i)
    {
        if (CurrentId == "sound") { isl.Svc?.Audio?.RefreshMixerAsync(() => isl.Host.RequestFrame()); lastMixer = isl.Clock.Now; }
        if (CurrentId == "home") RefreshHa(true);
    }
    double lastWarm = double.NegativeInfinity;
    /// <summary>
    /// The island is about to open (it's hovered) or has just started: what the tabs read when they're shown is
    /// read now, in the background, so the tab opens with it in place rather than a skeleton or a spinner that
    /// fills in a moment later. At most every ten seconds; each read keeps its own throttle too.
    /// </summary>
    public void Warm()
    {
        if (isl.Clock.Now - lastWarm < 10) return;
        lastWarm = isl.Clock.Now;
        if (Ready("sound") && isl.Svc?.Audio is { } au && isl.Clock.Now - lastMixer > 10) { au.RefreshMixerAsync(() => { }); lastMixer = isl.Clock.Now; }
        if (Ready("home")) RefreshHa(false);
        if (SpotifyRow()) isl.Svc.Spotify.Warm();
    }

    /// <summary>A text box on a tab has the caret.</summary>
    internal bool AnyFieldFocused => FieldId != null;
    string FieldId => noteFocused ? "notes:field" : timerFocused ? "timer:field" : linkFocused ? "link:field" : clipFocused ? "clip:field" : null;
    /// <summary>Where the keyboard starts: the open tab, so Down goes into it and Left and Right to its neighbors.</summary>
    internal string FocusStart => Prompting ? null : TabZone(CurrentId);
    static string TabZone(string id) => id == "recent" ? "dash:recent" : "tab:" + id;
    /// <summary>
    /// The box that has the caret is empty because what was in it was just sent (a link started, a note added): it's
    /// ready for another, but nothing is being typed, so the island may close as the pointer leaves. It stayed open
    /// until something else was clicked.
    /// </summary>
    internal bool FieldSent => sentFrom != null && AnyFieldFocused && sentFrom.Text.Length == 0;
    TextBox sentFrom;
    /// <summary>
    /// Takes the caret out of whichever box has it, as clicking away from a text box does everywhere else: a click on
    /// the island that isn't on a text box, or one in another window. The teleprompter keeps the keyboard it needs.
    /// </summary>
    internal void BlurFields()
    {
        if (!AnyFieldFocused) return;
        noteFocused = timerFocused = linkFocused = clipFocused = false;
        if (!Prompting) isl.DoneTyping();
        isl.Host.RequestFrame();
    }

    public override void Hidden(Island i) { shelfSel.Clear(); StopPrompter(); isl.Svc?.Mirror?.Stop(); isl.Svc?.Audio?.Listener.Stop(); DropMirror(); mirrorAsked = false; noteFocused = false; timerFocused = false; linkFocused = false; clipFocused = false; convShelf = false; visiting = null; timerMode = null; }

    public override double AmbientInterval(Island i) => prompt != null ? 1 / 60.0 : CurrentId switch
    {
        "media" => isl.Svc?.Media?.Current?.Playing == true ? 1 / 30.0 : 0.5,
        // a running stopwatch shows tenths
        "timer" => TimerMode == "stopwatch" && isl.Svc?.Stopwatch is { Running: true, Paused: false } ? 0.1 : isl.Svc?.Timer is { Running: true, Paused: false } ? 0.25 : timerFocused ? 0.5 : 0,
        "sound" => LevelsInterval(),
        "home" => 1.0,
        "notes" => noteFocused ? 0.5 : isl.Svc?.Notes?.Items.Count > 0 ? 30 : 0,
        "weather" => 30,
        "calendar" => isl.Svc?.Calendar is { Loading: true } ? 1 / 30.0 : 30,   // "Now" moves on with the clock
        "mirror" => 1 / 30.0,   // drawn every frame: that's also what keeps the camera on (CameraMirror.Want)
        // the spinner and the bar of a download in progress (its progress also asks for frames)
        // the ages under the items move on a minute at a time, so it's drawn again every half minute while open
        "recent" => isl.History.Count > 0 ? 30 : 0,   // the ages move on a minute at a time
        "controls" => 2,   // the power mode and brightness are read again every 2 s while shown
        "clipboard" => clipFocused ? 0.5 : isl.Svc?.Clipboard?.Items.Count > 0 || isl.Svc?.ClipPins?.Items.Count > 0 ? 30 : 0,
        "shelf" => isl.Svc?.Shelf?.Items.Count > 0 ? 30 : 0,
        // a job's spinner, ring and bar move while one runs; the ages in its list move on a minute at a time
        "downloads" => isl.Svc?.Downloads?.ActiveCount > 0 ? 1 / 30.0 : linkFocused ? 0.5 : isl.Svc?.Downloads?.Jobs.Count > 0 ? 30 : 0,
        "convert" => isl.Svc?.Downloads?.ActiveCount > 0 ? 1 / 30.0 : isl.Svc?.Downloads?.Jobs.Count > 0 ? 30 : 0,
        _ => 0,
    };
    public override bool WantsKeyboard => false;

    /// <summary>
    /// The wheel or a touchpad moving between tabs, by how far the fingers travel. A touchpad sends a swipe as a
    /// stream of small steps (and, moving fast, some exactly a wheel notch's size, so a notch-sized step doesn't
    /// prove a mouse). The steps add up, and every <see cref="SwipeStep"/> of travel is one tab, so a short swipe
    /// moves one and a long one several, in step with the fingers. A swipe in which every step is a whole notch is a
    /// mouse wheel: a tab a notch. Pulled faster than that, a step still moves one tab at most and carries no more
    /// than one more, so a flick can't race through them all or keep going after the fingers stop. Turning back
    /// starts over from where it is, and the swipe follows its main direction: the up-and-down a sideways swipe
    /// picks up doesn't count. On the way, the selection leans toward the next tab, so it moves with the fingers
    /// rather than in jumps. The ends hold (no wrapping around).
    /// </summary>
    public void WheelTabs(Island i, float delta, bool horizontal, bool touchpad = false)
    {
        double now = isl.Clock.Now;
        if (now - wheelLast > SwipeGap) EndSwipe();
        wheelLast = now;
        wheelEvents++;
        if (horizontal) wheelH += Math.Abs(delta); else wheelV += Math.Abs(delta);
        // the swipe's main direction decides; the other axis is the drift a swipe picks up
        if (horizontal ? wheelV > wheelH : wheelH > wheelV) { Leaned(); return; }
        bool notch = Math.Abs(delta) >= 120 && delta % 120 == 0;
        if (!notch || touchpad) wheelPrecise = true;
        float step = wheelPrecise ? SwipeStep : 120;
        float d = ((delta > 0) != horizontal ? -1 : 1) * Math.Abs(delta);
        if (wheelSum != 0 && Math.Sign(d) != Math.Sign(wheelSum)) wheelSum = 0;   // turning back answers at once
        wheelSum += d;
        var t = Tabs();
        if (Math.Abs(wheelSum) >= step)
        {
            int dir = Math.Sign(wheelSum);
            wheelSum -= dir * step;
            wheelSum = Math.Clamp(wheelSum, -step * 1.99f, step * 1.99f);
            int to = Math.Clamp(isl.Tab + dir, 0, t.Count - 1);
            if (to != isl.Tab) { wheelMoved++; Select(to); }
        }
        Leaned();
    }

    /// <summary>
    /// How far toward the next tab the selection leans while a swipe is under way: a third of the way at most, and
    /// a little at the first or last tab, as a rubber band. Zero once the swipe ends.
    /// </summary>
    float TabLean()
    {
        if (isl.Clock.Now - wheelLast > SwipeGap || wheelSum == 0) return 0;
        float f = Math.Clamp(wheelSum / (wheelPrecise ? SwipeStep : 120), -1, 1);
        return f * 0.33f;
    }

    void Leaned()
    {
        isl.Host.RequestFrame();
        if (!leanCheck) { leanCheck = true; Ui.After(SwipeGap + 0.02, Settle); }
    }

    /// <summary>The lean settles back once the fingers stop: one check per swipe, not one per step.</summary>
    void Settle()
    {
        double left = wheelLast + SwipeGap + 0.02 - isl.Clock.Now;
        if (left > 0) { Ui.After(left, Settle); return; }
        leanCheck = false;
        isl.Host.RequestFrame();
    }
    bool leanCheck;

    void EndSwipe()
    {
        if (wheelEvents > 0) Log.D("island", $"tabs swipe: {wheelEvents} steps, {wheelH:0} sideways, {wheelV:0} up/down, {(wheelPrecise ? "touchpad" : "wheel")}, {wheelMoved} tabs, now {Tabs().ElementAtOrDefault(isl.Tab)?.Id}");
        wheelSum = 0; wheelH = wheelV = 0; wheelEvents = wheelMoved = 0; wheelPrecise = false;
    }
    double wheelLast = double.NegativeInfinity; float wheelSum, wheelH, wheelV; int wheelEvents, wheelMoved; bool wheelPrecise;
    /// <summary>True while a swipe over the tabs is under way: the rest of it stays with the tabs wherever the pointer drifts.</summary>
    public bool TabSwipeOn => wheelEvents > 0 && isl.Clock.Now - wheelLast <= SwipeGap;
    /// <summary>A pause this long ends a swipe; touchpads send its steps every 8 to 16 ms while the fingers move.</summary>
    public const double SwipeGap = 0.2;
    /// <summary>How far a touchpad swipe travels per tab (a notch is 120): a short, deliberate swipe moves one.</summary>
    public const float SwipeStep = 160;

    public void Swipe(Island i, int d)
    {
        var t = Tabs(); if (t.Count == 0) return;
        Select((isl.Tab + d + t.Count) % t.Count);
    }

    void Select(int idx)
    {
        if (idx == isl.Tab) return;
        dir = idx > isl.Tab ? 1 : -1;
        prevTab = isl.Tab;
        panelOut = panelLive; outConvShelf = convShelf; outPromptShelf = promptShelf; tabMoving = true;
        isl.Tab = idx;
        isl.Ux.Forget("tabx");
        isl.Ux.ClearZones();
        noteFocused = false; timerFocused = false; linkFocused = false; clipFocused = false; convShelf = false; promptShelf = false; shelfSel.Clear();
        Shown(isl);
        isl.Retarget();
        isl.MarkActive();
    }

    void RefreshHa(bool force)
    {
        var ha = isl.Svc?.Ha;
        if (ha == null) return;
        if (force || ha.Stale(isl.Cfg.HaRefreshSeconds)) { lastHa = isl.Clock.Now; _ = ha.RefreshAsync(); }
        if (force) haSpinUntil = isl.Clock.Now + MinSpin;
    }

    // A refresh you asked for shows a spinner in place of its button, for at
    // least a beat: a 40 ms refresh would otherwise flash, or show nothing at
    // all and look like the press missed. The automatic ten-second refresh
    // stays silent.
    const double MinSpin = 0.45;
    double haSpinUntil, wxSpinUntil;

    void RefreshButton(Ux ux, Canvas c, string id, float cx, float cy, bool busy, double spinUntil, Action refresh, float t)
    {
        if (busy || isl.Clock.Now < spinUntil) Paint.Spinner(c, cx, cy, 13, Col.White.A(0.7f), isl.Clock.Now, t);
        else ux.IconButton(id, cx, cy, 24, Glyph.Refresh, refresh, null, 11);
    }

    // A service call that takes longer than a moment gets a spinner beside the
    // tile's icon: the tile already flipped (optimistic), this says Home
    // Assistant hasn't confirmed it yet. Quick calls never show one.
    void TileSpinner(Canvas c, HomeAssistant ha, HaEntity e, Box b, float t, bool offline)
    {
        double since = ha.CallingSince(e.Id);
        if (double.IsNaN(since) || isl.Clock.Now - since < 0.25) return;
        bool stateless = e.Runs;
        bool lit = e.On && !e.Unavailable && !offline && !stateless;
        Paint.Spinner(c, b.X + 56, b.Y + 26, 14, lit ? Col.Hex(0x1c1c1e) : Col.White, isl.Clock.Now, t * 0.9f);   // beside the icon
    }

    public override bool OnKey(Island i, int vk, bool ctrl, bool shift)
    {
        if (prompt != null) return PromptKey(vk, ctrl, shift);
        // Tab, up and down leave the box being typed in, for what's beside it
        if (FieldId is { } field && Ux.Leaves(vk, false))
        {
            noteFocused = timerFocused = linkFocused = clipFocused = false;
            i.KeepKeys(); i.Ux.FocusOn(field);
        }
        if (noteFocused) return noteBox.Key(vk, ctrl, shift, isl.Clock.Now);
        if (timerFocused) return timerBox.Key(vk, ctrl, shift, isl.Clock.Now);
        if (linkFocused) return linkBox.Key(vk, ctrl, shift, isl.Clock.Now);
        if (clipFocused) return clipBox.Key(vk, ctrl, shift, isl.Clock.Now);
        if (ctrl && !shift && vk == 0x56 && TakesPaste) { PasteHere(); return true; }
        if (CurrentId == "shelf" && ShelfKey(vk, ctrl)) return true;
        // the tabs: Ctrl+Tab through them, Ctrl+1 to Ctrl+9 straight to one, Left and Right with the focus on them (or nowhere)
        if (ctrl && vk == 0x09) { Swipe(i, shift ? -1 : 1); i.Ux.FocusOn(TabZone(CurrentId)); return true; }
        var row = Tabs().Select((t, k) => (t.Id, k)).Where(t => t.Id != "recent").ToList();
        if (ctrl && !shift && vk is >= 0x31 and <= 0x39)
        {
            if (vk - 0x31 < row.Count) { Select(row[vk - 0x31].k); i.Ux.FocusOn(TabZone(CurrentId)); }
            return true;
        }
        if (!ctrl && vk is 0x25 or 0x27)
        {
            int by = vk == 0x25 ? -1 : 1, at = row.FindIndex(t => t.k == i.Tab);
            if (i.Ux.Focused is not { } on) { Swipe(i, by); return true; }
            // along the top: search, the tabs (the open one, wherever they're come into from), the bell, the gear
            if (on.StartsWith("tab:"))
            {
                if (at + by >= 0 && at + by < row.Count) { Select(row[at + by].k); on = TabZone(CurrentId); }
                else on = by > 0 ? Tabs().Any(t => t.Id == "recent") ? "dash:recent" : "dash:settings" : i.Cfg.Search ? "dash:search" : on;
                i.Ux.FocusOn(on); return true;
            }
            if (on is "dash:search" && by > 0 || by < 0 && (on == "dash:recent" || on == "dash:settings" && Tabs().All(t => t.Id != "recent")))
            {
                if (at < 0) Select(by > 0 ? row[0].k : row[^1].k);
                i.Ux.FocusOn(TabZone(CurrentId)); return true;
            }
        }
        return false;
    }
    public override bool OnChar(Island i, char ch)
    {
        if (prompt != null) return PromptChar(ch);
        if (noteFocused) { noteBox.Char(ch, isl.Clock.Now); return true; }
        if (timerFocused) { timerBox.Char(ch, isl.Clock.Now); return true; }
        if (linkFocused) { linkBox.Char(ch, isl.Clock.Now); return true; }
        if (clipFocused) { clipBox.Char(ch, isl.Clock.Now); return true; }
        return false;
    }

    public override void Draw(Island i, Canvas c, Ux ux, Box a, float t)
    {
        if (prompt != null) { PrompterView(c, ux, a, t); return; }
        var tl = Tabs();
        if (tl.Count == 0) return;
        isl.Tab = Math.Clamp(isl.Tab, 0, tl.Count - 1);
        // ---- tab strip --------------------------------------------------
        // Every tab's width is a spring: the chosen tab grows to show its label
        // while the others glide aside, instead of being shoved in one frame.
        // Recent isn't in the row: the bell beside settings opens it, where a bell is expected.
        // the time, date and battery along the top edge, a phone's status bar; the tabs under it
        // with room between it and the tabs (its box ended a pixel above the track, and the time hugged the tabs)
        float status = Paint.StatusRowOn(isl) ? Paint.StatusRowH + StatusGap : 0;
        if (status > 0) Paint.StatusRow(isl, c, ux, new Box(a.X + 27, a.Y + 10, a.W - 54, Paint.StatusRowH), t, "dash:status");
        float stripY = a.Y + 14 + status, stripH = 32;
        const float iconW = 38, gap = 4;
        var row = Enumerable.Range(0, tl.Count).Where(k => tl[k].Id != "recent").ToList();
        int recentIdx = tl.FindIndex(tb => tb.Id == "recent");
        bool onRow = row.Contains(isl.Tab);
        // the label ends as far from the tab's edge as the icon starts from the other (it had 18 to the icon's 11)
        float LabelW(TabDef tb) => c.Measure(tb.Label, 12.5f, FontWeight.SemiBold).w + 8;
        var animW = row.Select(k => ux.Anim("tabw:" + tl[k].Id, k == isl.Tab ? iconW + LabelW(tl[k]) : iconW, SpringSpec.Snappy, 0.05)).ToArray();
        float aTotal = animW.Sum() + (row.Count - 1) * gap;
        int sel = row.IndexOf(isl.Tab);
        // centered between search on the left and the bell and settings on the right, with room either side: the
        // tabs are one group in their own track, the buttons beside it stand apart (6 px from them, the bell read
        // as one more tab)
        float laneL = a.X + 34 + 16 + TrackGap, laneR = a.Right - 34 - 16 - TrackGap - (recentIdx >= 0 ? 38 : 0);
        var lane = new Box(laneL, stripY - 2, laneR - laneL, stripH + 4);
        float ax0 = lane.X + (lane.W - aTotal) / 2;
        // too many tabs for the width (a narrow screen, more tabs): the strip scrolls sideways between the
        // buttons, keeping the chosen tab in view, its edges fading where more are hidden
        bool overflow = aTotal > lane.W;
        float stripOff = 0;
        // scrolling, the arrows at the track's ends get room of their own and the tabs scroll between them: over
        // the tabs, an arrow sat on top of one cut off at the edge. Only an end with tabs beyond it has an arrow, and
        // only that end keeps the room: at the start or the end of the row the track hugs the tabs there, as it does
        // when nothing scrolls (an empty slot sat between the track's edge and the first tab)
        var outer = lane;
        float roomL = 0, roomR = 0, target = 0;
        if (overflow)
        {
            float selStart = sel >= 0 ? animW.Take(sel).Sum() + sel * gap : 0;
            (target, bool moreLeft, bool moreRight) = StripEnds(aTotal, lane.W, selStart, sel >= 0 ? animW[sel] : 0);
            roomL = ux.Anim("tab:roomL", moreLeft ? ArrowRoom : 0, SpringSpec.Snappy);
            roomR = ux.Anim("tab:roomR", moreRight ? ArrowRoom : 0, SpringSpec.Snappy);
            lane = new Box(lane.X + roomL, lane.Y, lane.W - roomL - roomR, lane.H);
        }
        if (overflow)
        {
            stripOff = ux.Anim("tab:strip", target, SpringSpec.Smooth);
            ax0 = lane.X - stripOff;
        }
        // search on the left; the bell (Recent) and settings on the right
        if (ux.IconButton("dash:search", a.X + 34, stripY + stripH / 2, 32, Glyph.Search, () => isl.OpenSearch(), null, 14, isl.Cfg.Search) is { } find) find.Group = "tabs";
        ux.IconButton("dash:settings", a.Right - 34, stripY + stripH / 2, 32, Glyph.Settings, () => isl.OpenSettings(), null, 14).Group = "tabs";
        if (recentIdx >= 0)
        {
            bool onRecent = isl.Tab == recentIdx;
            // a lit circle behind it while Recent is open, as the chosen tab has its pill
            float lit = ux.Anim("dash:recent:on", onRecent ? 1 : 0, SpringSpec.Snappy);
            if (lit > 0.01f) c.Circle(a.Right - 72, stripY + stripH / 2, 16, Col.White.A(0.13f * lit * t));
            ux.IconButton("dash:recent", a.Right - 72, stripY + stripH / 2, 32, Glyph.Bell, () => Select(recentIdx), null, 14).Group = "tabs"; if (onRecent) ux.Find("dash:recent")!.First = true;
        }
        // the selection pill chases the chosen tab's live position, so pill and
        // label travel together instead of the pill arriving first (none while Recent is open)
        float selX = sel >= 0 ? ax0 + animW.Take(sel).Sum() + sel * gap : ax0;
        // mid-swipe, the pill leans toward the tab the fingers are heading for (less at the ends, as a rubber band)
        float lean = sel >= 0 ? TabLean() : 0;
        if (lean != 0)
        {
            int nb = sel + Math.Sign(lean);
            float reach = nb >= 0 && nb < row.Count ? (nb > sel ? animW[sel] + gap : animW[nb] + gap) : 24;
            selX += lean * reach * (nb >= 0 && nb < row.Count ? 1 : 0.35f);
        }
        float sx = ux.Anim("tab:selx", selX, SpringSpec.Snappy), sw = ux.Anim("tab:selw", sel >= 0 ? animW[sel] : 0, SpringSpec.Snappy);
        float pillA = ux.Anim("tab:pill", onRow ? 1 : 0, SpringSpec.Snappy);
        // the track: a recessed groove the tabs sit in, the chosen tab's pill inside it (3 px in: 19 - 3 = 16, the
        // pill's own radius); scrolling, it spans the lane and the tabs fade at its ends
        var track = overflow ? new Box(outer.X - TrackPad, stripY - TrackPad, outer.W + 2 * TrackPad, stripH + 2 * TrackPad)
            : new Box(ax0 - TrackPad, stripY - TrackPad, aTotal + 2 * TrackPad, stripH + 2 * TrackPad);
        c.Fill(track, Col.White.A(0.06f * t), track.H / 2);
        if (overflow) c.FadeClipX(new Box(lane.X, lane.Y, lane.W, lane.H), Math.Clamp(stripOff / 12, 0, 1), Math.Clamp((aTotal - lane.W - stripOff) / 12, 0, 1), 20);
        if (pillA > 0.01f) c.Fill(new Box(sx, stripY, sw, stripH), Col.White.A(0.13f * t * pillA), stripH / 2);
        float x = ax0;
        for (int j = 0; j < row.Count; j++)
        {
            int k = row[j];
            var tb = tl[k]; int idx = k;
            var b = new Box(x, stripY, animW[j], stripH);
            x += animW[j] + gap;
            // only the part in view takes clicks: a tab scrolled out under the bell took the bell's clicks
            var zb = b;
            if (overflow) { float l = Math.Max(b.X, lane.X), r = Math.Min(b.Right, lane.Right); zb = new Box(l, b.Y, Math.Max(0, r - l), b.H); }
            if (zb.W >= 8) { var tz = ux.Add("tab:" + tb.Id, zb, () => Select(idx), stripH / 2); tz.Group = "tabs"; tz.First = k == isl.Tab; }
            float h = ux.HoverT("tab:" + tb.Id), p = ux.PressT("tab:" + tb.Id);
            bool isSel = k == isl.Tab;
            if (!isSel && h > 0.01f) c.Fill(b, Col.White.A(0.07f * h * t), stripH / 2);
            float s = 1 - 0.03f * p;
            c.Icon(tb.Glyph, b.X + iconW / 2, b.CY, 15 * s, Col.White.A((isSel ? 1f : 0.55f + 0.35f * h) * t));
            // the label fades in as its tab opens up (and out as it closes)
            float open = Math.Clamp((animW[j] - iconW) / Math.Max(1, LabelW(tb)), 0, 1);
            if (open > 0.02f)
            {
                c.ClipRect(b);
                c.Text(tb.Label, new Box(b.X + iconW - 4, b.Y, 200, b.H), 12.5f, Col.White.A(t * open * open), FontWeight.SemiBold);
                c.Unclip();
            }
        }
        if (overflow)
        {
            c.Unfade();
            // more tabs out of view that way: a chevron over the faded end says so, and steps one tab toward them
            float more = 24;
            // each arrow fades in and out with its room
            if (roomL > 1) { c.Push(null, roomL / ArrowRoom); ux.IconButton("tab:more-left", outer.X + ArrowRoom / 2, stripY + stripH / 2, more, Glyph.Left, () => Swipe(i, -1), null, 10).MouseOnly = true; c.Pop(); }
            if (roomR > 1) { c.Push(null, roomR / ArrowRoom); ux.IconButton("tab:more-right", outer.Right - ArrowRoom / 2, stripY + stripH / 2, more, Glyph.Right, () => Swipe(i, 1), null, 10).MouseOnly = true; c.Pop(); }
        }
        var tw = ux.Add("tab:wheel", new Box(a.X, stripY - 6, a.W, stripH + 12), null); tw.Horizontal = true; tw.Wheel = (d, hz) => WheelTabs(i, d, hz);   // Island.Wheel sends it here first, with the device it came from

        // ---- panel ------------------------------------------------------
        var panel = new Box(a.X + 22, stripY + stripH + 14, a.W - 44, a.Bottom - (stripY + stripH + 14) - 18);
        // a download, timer or update running: listed at the bottom, whatever the tab
        var extras = Extras(tl[isl.Tab].Id);
        if (closingOn != null || ux.Dust.Blows != blows) Size(isl);   // as it is now: something may have been deleted since the last frame
        // closing up after a deletion, the tab reaches down to the island's edge as it is now
        spare = 0;
        if (closingOn != null)
        {
            if (closingOn == CurrentId) spare = Math.Max(0, Math.Max(a.H, isl.CurrentHeight) - settledH);
            if (spare < 0.5f && !ux.Dust.KeepsRoom) { closingOn = null; spare = 0; }
            else panel = new Box(panel.X, panel.Y, panel.W, panel.H + settledH - a.H + spare);
        }
        // a notice in the open island takes the bottom row (Island draws it there)
        if (isl.InlineAlert != null) panel = new Box(panel.X, panel.Y, panel.W, panel.H - isl.InlineRoom);
        if (extras.Count > 0)
        {
            float rh = extras.Count * CompactPage.ActivityRowH;
            panel = new Box(panel.X, panel.Y, panel.W, panel.H - rh);
            // between two tabs they ride the island's own lower edge as it moves to the new height
            float ride = tabMoving ? -isl.HeightToGo : 0;
            CompactPage.ActivityRows(isl, c, ux, extras, new Box(panel.X, panel.Bottom + 8 + ride, panel.W, rh), t);
        }
        // Tab change: each panel is faded as ONE layer, so every button, pill and
        // slider in it fades together (elements that ignore the alpha argument
        // would otherwise stay solid and pop out at the end). The old panel is
        // gone by ~40% of the slide; the new one comes in behind it.
        float tt = ux.AnimFrom("tabx", 0, 1, SpringSpec.Smooth);
        if (tabMoving && tt > 0.999f && Math.Abs(isl.HeightToGo) < 0.5f) tabMoving = false;
        if (panelOut.W <= 0) panelOut = panel;
        if (prevTab >= 0 && prevTab < tl.Count && tt < 0.999f)
        {
            float outA = (float)Math.Pow(1 - Ease.Range(tt, 0, 0.4), 2);
            if (outA > 0.004f)
            {
                float off = -dir * 46 * tt;
                var old = c.Transform; c.Transform = Matrix3x2.CreateTranslation(off, 0) * old;
                c.ClipRect(PanelClip(tl[prevTab].Id, panelOut, a));
                var g = Ghost(c);
                int pt = prevTab;
                bool shelfNow = convShelf, scriptNow = promptShelf;
                drawingOut = true; convShelf = outConvShelf; promptShelf = outPromptShelf;
                try { c.Blurred(6 * tt, () => DrawPanel(tl[pt].Id, c, g, panelOut, t), outA); DrewOut?.Invoke(tl[pt].Id, g); }
                finally { drawingOut = false; convShelf = shelfNow; promptShelf = scriptNow; }
                c.Unclip();
                c.Transform = old;
            }
        }
        else prevTab = -1;
        {
            float inA = prevTab >= 0 ? (float)Ease.Smooth(Ease.Range(tt, 0.12, 1)) : 1;
            float off = prevTab >= 0 ? dir * 46 * (1 - tt) : 0;
            var old = c.Transform; c.Transform = Matrix3x2.CreateTranslation(off, 0) * old;
            c.ClipRect(PanelClip(tl[isl.Tab].Id, panel, a));
            // the new tab's controls only take clicks once it is mostly in view
            var pux = inA >= 0.5f ? ux : Ghost(c);
            if (inA >= 0.999f) DrawPanel(tl[isl.Tab].Id, c, ux, panel, t);
            else if (inA > 0.004f) { c.Push(null, inA); DrawPanel(tl[isl.Tab].Id, c, pux, panel, t); c.Pop(); }
            c.Unclip();
            c.Transform = old;
            panelLive = panel;
        }
    }

    /// <summary>
    /// What a tab's panel may draw in: itself and a little around it. Now Playing's reaches up to the island's top: the
    /// cover's glow fades out behind the tabs, where the panel's own edge cut it off in a straight line.
    /// </summary>
    internal static Box PanelClip(string id, Box panel, Box island)
    {
        var b = panel.Inset(-22, -4);
        return id == "media" ? new Box(b.X, island.Y, b.W, b.Bottom - island.Y) : b;
    }

    /// <summary>The tab track's padding around the tabs, and the room between it and the buttons beside it.</summary>
    internal const float TrackPad = 3, TrackGap = 16, ArrowRoom = 22;
    /// <summary>Between the time row and the tabs in the open island.</summary>
    internal static float StatusGap = 6;   // static, not const: a test lays the island out with and without it

    Ux ghost;
    Ux Ghost(Canvas c) { ghost ??= new Ux { ReduceMotion = true }; ghost.BeginFrame(c); return ghost; }

    void DrawPanel(string id, Canvas c, Ux ux, Box p, float t)
    {
        if (t <= 0.004f) return;
        cleared = ux.Dust.After;
        switch (id)
        {
            case "media": Media(c, ux, p, t); break;
            case "sound": Sound(c, ux, p, t); break;
            case "home": Home(c, ux, p, t); break;
            case "weather": Weather(c, ux, p, t); break;
            case "calendar": CalendarTab(c, ux, p, t); break;
            case "mirror": MirrorTab(c, ux, p, t); break;
            case "system": SystemTab(c, ux, p, t); break;
            case "controls": Controls(c, ux, p, t); break;
            case "notes": Notes(c, ux, p, t); break;
            case "shelf": Shelf(c, ux, p, t); break;
            case "downloads": DownloadsTab(c, ux, p, t); break;
            case "convert": ConvertTab(c, ux, p, t); break;
            case "clipboard": Clipboard(c, ux, p, t); break;
            case "timer": Timer(c, ux, p, t); break;
            case "devices": Devices(c, ux, p, t); break;
            case "recent": Recent(c, ux, p, t); break;
        }
        ux.Dust.Paint(c);
    }

    // ==== Recent: every notification, call and notice the island showed since Isola started ==========
    void Recent(Canvas c, Ux ux, Box p, float t)
    {
        var h = isl.History;
        if (h.Count == 0) { Empty(c, p, Glyph.Bell, "Nothing yet", "Notifications, calls and notices that show on the island are listed here until Isola closes.", t); return; }
        c.Text($"{h.Count} since Isola started · newest first", new Box(p.X, p.Y - 2, p.W - 90, 16), 11, Col.White.A(0.45f * t), FontWeight.SemiBold);
        ux.Pill("recent:clear", new Box(p.Right - 70, p.Y - 4, 70, 22), "Clear", () => { ux.Dust.Blow(k => k.StartsWith("recent:row:")); h.Clear(); scroll["recent"] = 0; isl.Host.RequestFrame(); }, Col.White, '\0', false, 11);
        var list = new Box(p.X, p.Y + 26, p.W, p.H - 26);
        // each row as tall as its message, up to three lines (they were one line each, cut off); longer ones
        // scroll up inside the row while it's hovered, so a long list isn't all moving at once
        bool lane = Paint.Scrolls(recentH, list.H);
        float rw = list.W - (lane ? Paint.ScrollLane : 0), tw = rw - 9 - 30 - 11 - 70;
        var heights = new float[h.Count];
        float total = 0;
        float uw = rw - 9 - 30 - 11 - 12;   // the reply box and buttons: under the text, to the row's right edge
        for (int i = 0; i < h.Count; i++) { var ra = h[h.Count - 1 - i].alert; heights[i] = RecentRowH(c, ra, tw) + RecentUnder(ra, uw); total += heights[i]; }
        if (Math.Abs(total - recentH) > 0.5f) isl.Host.RequestFrame();
        recentH = total;
        float sc = Scrolled(ux, "recent", total, list.H);
        var rs = ux.Add("recent:scroll", list, null, 0, CursorKind.Arrow); rs.ScrollPx = 54;
        rs.Wheel = (d, hz) => { scroll["recent"] = Math.Clamp(scroll.GetValueOrDefault("recent") - d / 120f * 54, 0, Math.Max(0, total - list.H)); isl.Host.RequestFrame(); };
        Bar(c, ux, "recent", list, sc, total, t);
        if (lane) list = new Box(list.X, list.Y, rw, list.H);
        c.FadeScroll(list, sc, total - list.H);
        float y = list.Y - sc;
        for (int i = 0; i < h.Count; i++)
        {
            var (al, at) = h[h.Count - 1 - i];
            var row = new Box(list.X, y, list.W, heights[i] - 6);
            y += heights[i];
            if (row.Bottom < list.Y || row.Y > list.Bottom) continue;
            string rid = "recent:row:" + i; int nth = i;
            ux.Dust.Row(rid, row, list, () =>
            {
            // a notification opens what it's about, as it does in Windows' own list. The rest answer with nothing, but
            // still hover (a long message scrolls in it, and its full time shows)
            var opens = al.Kind == "notification" ? al.Opens : null;
            var rz = ux.Add(rid, row, () => { if (opens != null) Ui.Guard("recent opens", opens); }, 12, opens != null ? CursorKind.Hand : CursorKind.Arrow);
            rz.Backing = rz.Keyed = true; rz.Tooltip = On("Shown", at, DateTime.Now, isl.Cfg.Use24Hour);
            float hv = ux.HoverT(rid);
            bool hov = hv > 0.5f;
            c.Fill(row, Col.White.A((0.05f + 0.03f * hv) * t), 12);   // a step lighter on hover, as the shelf's and Downloads' rows
            var ib = new Box(row.X + 9, row.Y + 10, 30, 30);
            var img = Paint.Image(c, "recent:" + al.Key + al.Created, al.Image);
            if (img != null) c.Image(img, ib, t, al.Kind == "call" ? 15 : 8);
            else
            {
                var badge = Col.Legible(al.Accent, 0.22f);
                c.Fill(ib, badge.A(t), al.Kind == "call" || al.Message ? 15 : 8);
                var bink = Col.InkOn(badge);
                if (App.Alerts.Monogram(al) is { } ini) c.Text(ini, ib, ini.Length > 1 ? 11 : 12.5f, bink.A(t), FontWeight.SemiBold, HAlign.Center);
                else c.Icon(al.Glyph == '\0' ? Glyph.Bell : al.Glyph, ib.CX, ib.CY, 13, bink.A(t));
            }
            float tx = ib.Right + 11;
            c.Text(al.Title, new Box(tx, row.Y + (string.IsNullOrEmpty(al.Subtitle) && string.IsNullOrEmpty(al.Detail) ? 15.5f : 7), tw, 19), 13, Col.White.A(0.92f * t), FontWeight.SemiBold);
            c.Text(al.Subtitle ?? "", new Box(tx, row.Y + 26, tw, 16), 11, Col.White.A(0.45f * t), FontWeight.Medium);
            if (!string.IsNullOrEmpty(al.Detail))
            {
                var body = new Box(tx, row.Y + 44, tw, RecentLines(c, al, tw) * RecentLineH);
                if (hov) c.MarqueeV(al.Detail, body, 11.5f, Col.White.A(0.7f * t), FontWeight.Normal, isl.Clock.Now);
                else c.Text(al.Detail, body, 11.5f, Col.White.A(0.7f * t), FontWeight.Normal, HAlign.Left, VAlign.Top, true);
            }
            // how long ago, as on the shelf and in Downloads (the clock time is on hover)
            c.Text(Ago(at, DateTime.Now), new Box(row.Right - 66, row.Y + 8, 56, 18), 11, Col.White.A(0.45f * t), FontWeight.SemiBold, HAlign.Right);
            // a notification's reply box and buttons come along, as on its notice: still usable after it has gone
            float uy = row.Y + RecentRowH(c, al, tw) - 6;
            if (RecentUnder(al, uw) > 0) ux.Strip("recent:strip:" + nth, new Box(row.X, uy - 4, row.W, row.Bottom - uy + 4));
            if (al.Reply != null && !al.Gone)
            {
                AlertPage.DrawReply(isl, c, ux, al, new Box(tx, uy, uw, 30), t, "recent:reply:" + nth);
                uy += RecentReplyH;
            }
            if (al.ButtonRow && al.Actions.Count > 0 && !al.Gone)
            {
                var rows = AlertPage.ButtonRows(al.Actions, uw);
                AlertPage.DrawButtonRows(c, ux, al, rows, new Box(tx, uy, uw, AlertPage.RowH * (rows.Count - 1) + 32), t,
                    act => Ui.Guard("recent action", act.Run), "recent:btn:" + nth);
            }
            });
        }
        c.Unfade();
    }
    float recentH;
    const float RecentLineH = 15.5f;
    static int RecentLines(Canvas c, Alert al, float w) =>
        string.IsNullOrEmpty(al.Detail) ? 0 : Math.Clamp((int)Math.Ceiling(c.Measure(al.Detail, 11.5f, FontWeight.Normal, w, true).h / RecentLineH - 0.1f), 1, 3);
    const float RecentReplyH = 38;
    /// <summary>The room a Recent row's reply box and buttons take under its text.</summary>
    internal static float RecentUnder(Alert al, float w) => al.Gone ? 0 :
        (al.Reply != null ? RecentReplyH : 0) + (al.ButtonRow && al.Actions.Count > 0 ? AlertPage.RowH * (AlertPage.ButtonRows(al.Actions, w).Count - 1) + 32 + 10 : 0);

    /// <summary>A Recent row's height: title and app, then the message's lines (three at most), with even padding.</summary>
    static float RecentRowH(Canvas c, Alert al, float w) => string.IsNullOrEmpty(al.Detail) ? 56 : 44 + RecentLines(c, al, w) * RecentLineH + 10 + 6;

    /// <summary>A list's scroll bar, dragged or pressed to move the list (its scroll target and spring).</summary>
    /// <summary>
    /// Where a list is scrolled to, never past its end: rows taken away from under it (Clear done, a file removed)
    /// left it scrolled beyond what remained, showing nothing until the wheel was turned.
    /// </summary>
    float ScrollTo(string key, float content, float view) => Math.Clamp(scroll.GetValueOrDefault(key), 0, Math.Max(0, content - view));
    float Scrolled(Ux ux, string key, float content, float view) => ux.Place("scroll:" + key, ScrollTo(key, content, view), ScrollSpring, 0.05);

    void Bar(Canvas c, Ux ux, string key, Box view, float sc, float content, float t) =>
        Paint.ScrollBar(c, ux, key, view, sc, ScrollTo(key, content, view.H), content, t,
            v => { scroll[key] = v; isl.Host.RequestFrame(); }, "scroll:" + key);

    /// <summary>1, or less while what was here still crumbles: what a list says when it's empty comes in behind it.</summary>
    static float cleared = 1;
    /// <summary>The buttons of an empty page, coming in with its words.</summary>
    static void Appears(Canvas c, Action draw)
    {
        if (cleared < 0.995f) { c.Push(null, cleared); draw(); c.Pop(); } else draw();
    }
    static void Empty(Canvas c, Box p, char glyph, string title, string sub, float t)
    {
        t *= cleared;
        c.Icon(glyph, p.CX, p.CY - 26, 30, Col.White.A(0.35f * t));
        c.Text(title, new Box(p.X, p.CY - 2, p.W, 22), 14.5f, Col.White.A(0.8f * t), FontWeight.SemiBold, HAlign.Center);
        c.Text(sub, new Box(p.X + 20, p.CY + 20, p.W - 40, 36), 12, Col.White.A(0.5f * t), FontWeight.Normal, HAlign.Center, VAlign.Top, true);
    }

    // ==== Now Playing ======================================================
    string cardFor; MediaInfo cardLast, cardOld;
    readonly LyricsView npLyrics = new("lyr:np");
    bool npLyricsShowing;
    /// <summary>The visualizer's room under the lyrics when nothing else (Spotify's volume, the app chips) sits below them.</summary>
    float LyricsPad() => isl.VisualizerRoom && !SpotifyRow() && (isl.Svc?.Media?.Sessions.Count(s => !string.IsNullOrEmpty(s.Title)) ?? 0) <= 1 ? LyricsView.BarsPad : 0;
    /// <summary>The lyrics' room on Now Playing, with the visualizer's below them when they're last.</summary>
    float LyricsRoom(MediaInfo m) { float h = npLyrics.Target(isl, m, true); return h > 0 ? h + LyricsPad() : 0; }
    // the line filling in moves every frame while lyrics show on Now Playing
    public override bool WantsContinuousFrames(Island i) => CurrentId == "media" && LyricsView.Moving(isl, isl.Svc?.Media?.Current);
    void Media(Canvas c, Ux ux, Box p, float t)
    {
        var media = isl.Svc?.Media;
        if (media?.Current == null || string.IsNullOrEmpty(media.Current.Title)) { Empty(c, p, Glyph.Music, "Nothing playing", "Play something in Spotify, YouTube, Plex or any app that shows in the Windows media controls.", t); return; }
        var sessions = media.Sessions.Where(s => !string.IsNullOrEmpty(s.Title)).ToList();
        float rowH = SpotifyRow() ? SpotifyRowH : 0, pillsH = sessions.Count > 1 ? 34 : 0;
        // the lyrics' room follows the island's own height as it grows or shrinks: the card above holds still
        // The card at its natural height whatever is animating: the tab's own height less what's around the panel
        // right now. It used to take what was left after the rows and lyrics, and while the island shrank from
        // Spotify (lyrics, volume row) to a video, the video's controls landed on its seek bar. The lyrics get the
        // room between the card and the rows at the bottom, which grows or shrinks with the island.
        float lyrT = LyricsRoom(media.Current);
        // what's around the panel, from the size it's laid out at (the island's target): measured against the moving
        // height, the card shrank as the island did and the buttons rose 36 px and came back down with every song
        // that had no lyrics after one that did
        float around = isl.CurrentHeight + isl.HeightToGo - (p.H + Extras("media").Count * CompactPage.ActivityRowH + isl.InlineRoom);
        // the time row and the room under it are added to the island's height and taken back here: the card is the size
        // it is without them (only the room was: the card lost the row's height, and the lyrics came up under the buttons)
        if (Paint.StatusRowOn(isl)) around -= Paint.StatusRowH + StatusGap;
        float cardH = AllTabs["media"].Height - around + 14;
        // the lyrics take what the island has grown into so far: the panel as tall as the island is right now (coming in
        // from another tab, the room they're going to have: the island's height isn't about them)
        float panelNow = p.H - (tabMoving ? 0 : isl.HeightToGo);
        float lyrH = lyrT > 0 || npLyricsShowing ? Math.Max(0, panelNow + 14 - rowH - pillsH - cardH) : 0;
        // on the way out (another tab, or the island closing), as it was: the heights are the next view's by now
        if (npCard > 0 && (drawingOut || !isl.Showing(this))) { cardH = npCard; lyrH = npLyr; }
        else { npCard = cardH; npLyr = lyrH; }
        npLyricsShowing = lyrH > 1;
        var card = new Box(p.X - 22, p.Y - 14, p.W + 44, Math.Min(cardH, p.H + 14 - rowH - pillsH));
        // another app's media crossfades in: the old card fades out (drawn, not live) as the new one fades in
        var curM = media.Current;
        if (curM.TrackKey != cardFor) { if (cardFor != null && cardLast != null) { cardOld = cardLast; ux.Forget("np:swap"); } cardFor = curM.TrackKey; cardLast = curM.Snapshot(); }
        float sw = cardOld == null ? 1 : ux.AnimFrom("np:swap", 0, 1, SpringSpec.Content);
        if (cardOld != null && sw < 0.985f)
        {
            var g = Ghost(c);
            c.Push(null, 1 - sw);
            PeekPage.MediaCard(isl, c, g, card, t, true, cardOld);
            c.Pop();
            ghost.EndFrame();
        }
        else cardOld = null;
        if (sw < 0.985f) c.Push(null, sw);
        PeekPage.MediaCard(isl, c, ux, card, t, true);
        if (sw < 0.985f) c.Pop();
        // the lyrics under the buttons, then Spotify's volume
        float pad = lyrT > 0 ? LyricsPad() : 0;
        npLyrics.Draw(isl, c, ux, new Box(p.X + 2, card.Bottom - 8, p.W - 4, Math.Max(0, lyrH - 4 - pad)), media.Current, t, true);
        if (rowH > 0) SpotifyVolumeRow(c, ux, new Box(p.X, card.Bottom - 10 + lyrH, p.W, rowH), t);
        if (sessions.Count > 1)
        {
            float x = p.X; float y = p.Bottom - 26;
            foreach (var s in sessions.Take(5))
            {
                float w = Math.Min(170, c.Measure(s.AppName + "  " + s.Title, 11.5f, FontWeight.SemiBold).w + 40);
                bool cur = s == media.Current;
                ux.Pill("sess:" + s.SessionId, new Box(x, y, w, 26), s.AppName + " · " + s.Title, () => media.Select(s.SessionId), cur ? Col.White : Col.White, s.Playing ? Glyph.Play : Glyph.Pause, cur, 11.5f);
                x += w + 8;
            }
        }
    }

    // Spotify's own volume (the slider inside the app; see SpotifyService), on its
    // own row under the transport like the volume row in Apple's Now Playing.
    const float SpotifyRowH = 40;
    // Only once Spotify is connected (or was, and its sign-in ran out: one click renews it). Never set up, the row was
    // a "Connect Spotify" button under every Spotify song, for a feature most people never asked for.
    bool SpotifyRow() => isl.Cfg.SpotifyVolume && isl.Svc?.Spotify is { } sp && (sp.Connected || sp.Connecting || sp.Expired)
        && isl.Svc.Media?.Current is { } m && m.IsSpotify && !string.IsNullOrEmpty(m.Title);

    void SpotifyVolumeRow(Canvas c, Ux ux, Box row, float t)
    {
        var sp = isl.Svc.Spotify;
        if (!sp.Connected)
        {
            // signed in before and ran out: one click signs in again (Spotify remembers
            // the approval); never set up: the Spotify tab, which walks through it
            if (sp.Connecting) { Paint.Spinner(c, row.CX, row.CY, 14, Col.White.A(0.6f), isl.Clock.Now, t); return; }
            bool canRenew = sp.Expired && !string.IsNullOrEmpty(isl.Cfg.SpotifyClientId);
            ux.Pill("sp:connect", Box.Centered(row.CX, row.CY, 300, 28), canRenew ? "Spotify signed out - sign in again" : "Connect Spotify to control its volume",
                () => { if (canRenew) _ = sp.ConnectAsync(); else isl.OpenSettings("Spotify"); }, Col.White, Glyph.Settings, false, 11.5f);
            return;
        }
        sp.Poll();
        if (sp.Volume == null)
        {
            // the first read is out: a spinner; otherwise say why there's nothing to set.
            // A line of text needs more room under the play button than the thin
            // slider does, so it sits in the row's lower part, clear of the transport.
            var low = new Box(row.X, row.Y + 12, row.W, row.H - 12);
            if (sp.Loading) Paint.Spinner(c, low.CX, low.CY, 14, Col.White.A(0.6f), isl.Clock.Now, t);
            else c.Text(sp.Status, low, 11.5f, Col.White.A(0.45f * t), FontWeight.Medium, HAlign.Center);
            return;
        }
        int v = sp.Volume.Value;
        float x0 = row.X + 6, x1 = row.Right - 6;
        c.Icon(v == 0 ? Glyph.Mute : Glyph.Volume1, x0 + 8, row.CY, 13, Col.White.A(0.6f * t));
        c.Icon(Glyph.Volume3, x1 - 48, row.CY, 13, Col.White.A(0.6f * t));
        c.Text($"{v}%", new Box(x1 - 34, row.Y, 34, row.H), 11, Col.White.A(0.55f * t), FontWeight.Medium, HAlign.Right);
        var track = new Box(x0 + 26, row.CY - 6, x1 - 68 - (x0 + 26), 12);
        ux.Slider("spvol", track, v / 100f, (f, fin) => sp.SetVolume((int)Math.Round(f * 100), fin), Col.White.A((sp.SupportsVolume ? 0.9f : 0.4f) * t), 4.5f, wheelStep: sp.SupportsVolume ? 0.05f : 0);
        // under the slider: whose volume this is when it's another device, or that
        // Spotify's six-month sign-in is nearly up (it can't be renewed silently)
        var ub = new Box(track.X, row.Bottom - 12, track.W, 12);
        if (sp.ReauthDaysLeft is int d && d <= 14)
        {
            string txt = sp.Connecting ? "Renewing in your browser…" : $"Spotify sign-in ends in {Math.Max(0, d)} day{(d == 1 ? "" : "s")} · Renew";
            ux.Add("sp:renew", Box.Centered(ub.CX, ub.CY, 260, 16), () => { if (!sp.Connecting) _ = sp.ConnectAsync(); }, 6);
            c.Text(txt, ub, 10, Col.White.A((0.45f + 0.35f * ux.HoverT("sp:renew")) * t), FontWeight.SemiBold, HAlign.Center);
        }
        else if (sp.DeviceName.Length > 0 && !sp.DeviceName.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            c.Text("on " + sp.DeviceName, ub, 10, Col.White.A(0.4f * t), FontWeight.Medium, HAlign.Center);
    }

    // ==== Sound ============================================================
    void Sound(Canvas c, Ux ux, Box p, float t)
    {
        var au = isl.Svc?.Audio;
        if (au == null) { Empty(c, p, Glyph.Volume, "Sound unavailable", "Windows' audio service didn't answer.", t); return; }
        if (isl.Clock.Now - lastMixer > 1.0) { au.RefreshMixerAsync(() => isl.Host.RequestFrame()); lastMixer = isl.Clock.Now; }
        // a PC with no speakers or headphones (or none plugged in): said, not left loading
        if (au.MixerRead && au.Outputs.Count == 0 && au.Apps.Count == 0 && au.Inputs.Count == 0) { Empty(c, p, Glyph.Mute, "No sound output", "Speakers and headphones show here once they're connected.", t); return; }
        var view = p.Inset(0, -4);
        float sc = Scrolled(ux, "sound", contentH, view.H);
        Bar(c, ux, "sound", view, sc, contentH, t);
        if (Paint.Scrolls(contentH, view.H)) p = new Box(p.X, p.Y, p.W - Paint.ScrollLane, p.H);
        var soundScroll = ux.Add("sound:scroll", view, null, 0, CursorKind.Arrow); soundScroll.ScrollPx = 40; soundScroll.Overflows = contentH > view.H + 0.5f; soundScroll.Wheel = (d, h) => { scroll["sound"] = Math.Clamp(scroll.GetValueOrDefault("sound") - d / 120f * 40, 0, Math.Max(0, contentH - view.H)); isl.Host.RequestFrame(); };
        // the list's clip reaches a little past its sides: a row's highlight starts 6 left of its words, and the clip
        // sliced its rounded corners off
        c.FadeScroll(view.Inset(-8, 0), sc, contentH - view.H);
        float y = p.Y - sc;
        c.Text("OUTPUT", new Box(p.X, y, 200, 16), 10.5f, Col.White.A(0.45f * t), FontWeight.Bold);
        y += 20;
        if (au.Outputs.Count == 0)
            for (int k = 0; k < 3; k++) Paint.SkeletonRow(c, new Box(p.X, y + k * 42, p.W, 40), isl.Clock.Now, t * (1 - 0.2f * k), k);
        levelsMove = levelsMay = false;
        foreach (var d in au.Outputs) { float rh = d.Default ? 40 : 36; DeviceRow(c, ux, au, d, new Box(p.X, y, p.W, rh), t); y += rh + 2; }
        if (au.MixerRead || au.Inputs.Count > 0)
        {
            y += 8;
            c.Text("INPUT", new Box(p.X, y, 200, 16), 10.5f, Col.White.A(0.45f * t), FontWeight.Bold);
            y += 20;
            if (au.Inputs.Count == 0) { c.Text("No microphone connected", new Box(p.X, y, p.W, 30), 12, Col.White.A(0.45f * t)); y += 30; }
            foreach (var d in au.Inputs) { float rh = d.Default ? 40 : 36; DeviceRow(c, ux, au, d, new Box(p.X, y, p.W, rh), t); y += rh + 2; }
        }
        y += 8;
        c.Text("APPS", new Box(p.X, y, 200, 16), 10.5f, Col.White.A(0.45f * t), FontWeight.Bold);
        y += 20;
        if (au.Apps.Count == 0) { c.Text("No apps are playing sound", new Box(p.X, y, p.W, 30), 12, Col.White.A(0.45f * t)); y += 30; }
        foreach (var app in au.Apps)
        {
            var row = new Box(p.X, y, p.W, 38);
            var aa = app;
            var ic = AppIcon(c, app.ExePath, 22);
            if (ic != null) c.Image(ic, c.OnPixels(Box.Centered(row.X + 12, row.CY, 22, 22)), (app.Muted ? 0.4f : 1) * t);
            else c.Icon(Glyph.App, row.X + 12, row.CY, 16, Col.White.A(0.6f * t));
            c.Text(app.Name, new Box(row.X + 32, row.Y, 175, row.H), 12.5f, Col.White.A((app.Active ? 0.92f : 0.6f) * t), FontWeight.Medium);
            ux.Slider("appvol:" + app.Key, new Box(row.X + 220, row.CY - 6, row.W - 220 - 80, 12), app.Volume, (v, fin) => au.SetAppVolume(aa, v), (app.Muted ? Col.Gray(0.5f) : Col.White).A(0.9f * t), 4, wheelStep: 0.02f, enter: () => au.ToggleAppMute(aa),
                level: (app.Muted ? 0 : app.Volume) * Level("app:" + app.Key, app.Peak), levelFill: AppColor(app.ExePath).A(t));
            if (app.Active && !app.Muted) levelsMay = true;
            c.Text($"{Math.Round(app.Volume * 100)}", new Box(row.Right - 74, row.Y, 30, row.H), 11.5f, Col.White.A(0.55f * t), FontWeight.Medium, HAlign.Right);
            ux.IconButton("appmute:" + app.Key, row.Right - 20, row.CY, 30, app.Muted ? Glyph.Mute : Glyph.Volume2, () => au.ToggleAppMute(aa), app.Muted ? Col.Hex(0xff453a) : null, 13);
            y += 40;
        }
        float measured = y + sc - p.Y;
        if (Math.Abs(measured - contentH) > 0.5f) isl.Host.RequestFrame();   // the fade used last frame's height
        contentH = measured;
        c.Unfade();
    }
    float contentH;

    /// <summary>An output or a microphone: a tap on its name makes it the one in use, a second one opens its properties; its volume, level and mute.</summary>
    void DeviceRow(Canvas c, Ux ux, AudioService au, OutputDevice d, Box row, float t)
    {
        string k = d.Input ? "in" : "out";
        var (does, sub, subOn) = d.Input && d.Default ? MicRow(au, d) : (null, null, 0f);
        Action once = d.Default ? does : () =>
        {
            if (!au.SetDefault(d)) return;
            chose = (d.Id, d.Input); settles = isl.Clock.Now + 1.5;
            au.RefreshMixerAsync(() => { settles = 0; isl.Host.RequestFrame(); });
        };
        var z = ux.Add(k + ":" + d.Id, new Box(row.X, row.Y, 210, row.H), () => DeviceTap(d, once), 10);
        z.Enter = once; z.Hold = () => DeviceProperties(d);   // the keyboard has a key for each, and so nothing to wait for
        z.Tooltip = does != null && sub == ShowLevel ? "Listens only while this tab is open. Nothing is recorded" : "Double-click for properties";
        // the one switched to looks chosen from then on, until the devices have been read again. Not from the first tap:
        // the dot jumped there and back when a second one came and it was only a double-click
        bool chosen = isl.Clock.Now < settles && chose.input == d.Input ? chose.id == d.Id : d.Default;
        float h = ux.HoverT(k + ":" + d.Id), p = ux.PressT(k + ":" + d.Id);   // the press answers the tap meanwhile
        if (h > 0.01f || p > 0.01f) c.Fill(new Box(row.X - 6, row.Y, 216, row.H).Scale(1 - 0.03f * p), Col.White.A((0.06f * h + 0.06f * p) * t), 10);
        c.Circle(row.X + 9, row.CY, 6.5f, (chosen ? Paint.Accent(isl) : Col.White.A(0.15f)).A(t));
        if (chosen) c.Circle(row.X + 9, row.CY, 2.6f, Col.White.A(t));
        // a microphone's second line (its level offered, or why there's none) comes and goes under its name
        float two = d.Input ? ux.Anim("in:sub:" + d.Id, subOn, SpringSpec.Snappy) : 0;
        if (sub != null) lastSub = sub;
        c.Text(d.Name, new Box(row.X + 24, row.Y - 7 * two, 180, row.H), 12.5f, Col.White.A((chosen ? 0.95f : 0.7f) * t), chosen ? FontWeight.SemiBold : FontWeight.Medium);
        if (two > 0.02f && lastSub != null)
            c.Text(lastSub, new Box(row.X + 24, row.CY + 1, 180, 15), 10.5f, (does != null ? Paint.Accent(isl).A(0.8f + 0.2f * h) : Col.White.A(0.45f)).A(two * t), FontWeight.Medium);
        // the ones not in use are fainter, until the pointer is on them
        float on = ux.Anim(k + ":on:" + d.Id, chosen || ux.PointerIn(row) || ux.Focused?.EndsWith(d.Id) == true || ux.Dragging == k + "vol:" + d.Id ? 1 : 0.5, SpringSpec.Snappy);
        // what the speakers play is measured before their volume, what a microphone hears after its own
        float level = !d.Default || d.Muted ? 0 : Level(k + ":" + d.Id, d.Peak()) * (d.Input ? 1 : d.Volume);
        void Mute() { if (d.Input && d.Default) MuteMic(d); else au.ToggleDeviceMute(d); isl.Host.RequestFrame(); }
        c.Push(null, on);
        // muted, it's grey and stays where it is: shown at 0, a step with the keys or the wheel started from there and lost the volume
        ux.Slider(k + "vol:" + d.Id, new Box(row.X + 220, row.CY - 6, row.W - 220 - 80, 12), d.Volume, (v, fin) => au.SetDeviceVolume(d, v), (d.Muted || d.Fixed ? Col.Gray(0.5f) : Col.White).A(0.9f * t), 4, wheelStep: 0.02f, enter: Mute,
            level: level, levelFill: Paint.Accent(isl).A(t), locked: d.Fixed ? $"This {(d.Input ? "microphone" : "device")} has a fixed volume" : null);
        c.Text($"{Math.Round(d.Volume * 100)}", new Box(row.Right - 74, row.Y, 30, row.H), 11.5f, Col.White.A(0.55f * t), FontWeight.Medium, HAlign.Right);
        ux.IconButton(k + "mute:" + d.Id, row.Right - 20, row.CY, 30, d.Input ? d.Muted ? Glyph.MicOff : Glyph.Mic : d.Muted ? Glyph.Mute : Glyph.Volume3, Mute, d.Muted ? Col.Hex(0xff453a) : null, 13,
            tooltip: !d.Input ? null : d.Muted ? "Unmute the microphone" : "Mute the microphone");
        c.Pop();
    }

    /// <summary>
    /// A tap waits a moment to see whether a second one follows: the first half of a double-click would have moved the
    /// sound to a device you only wanted the properties of.
    /// </summary>
    void DeviceTap(OutputDevice d, Action once)
    {
        double now = isl.Clock.Now;
        bool second = tapped.id == d.Id && now - tapped.at < DoubleTap();
        Ui.Cancel(ref tapWaits);
        if (second) { tapped = default; DeviceProperties(d); isl.Host.RequestFrame(); return; }
        tapped = (d.Id, now);
        if (once != null) tapWaits = Ui.After(Math.Min(TapWait, DoubleTap()), () => { tapWaits = 0; once(); isl.Host.RequestFrame(); });
        isl.Host.RequestFrame();
    }
    (string id, double at) tapped; (string id, bool input) chose; long tapWaits; double settles;
    const double TapWait = 0.35;
    internal Func<double> DoubleTap = () => Native.Win32.GetDoubleClickTime() / 1000.0;
    internal Action<OutputDevice> DeviceProperties = d => { var (what, args) = AudioService.PropertiesOf(d.Id); Services.Shell.Open(what, args); };

    const string ShowLevel = "Show live level";
    string lastSub;

    /// <summary>
    /// The microphone in use: keeps it awake for its level when nothing else does, and says what a tap on its name
    /// does and what's under it. Isola listens only once you've asked for the level (newer Windows asks you about each
    /// app the first time it does, which mustn't come from just looking at the volumes), and never to a Bluetooth
    /// one, whose sound would drop to phone-call quality.
    /// </summary>
    (Action does, string sub, float on) MicRow(AudioService au, OutputDevice d)
    {
        if (d.Muted) return (null, null, 0);   // nothing to show, so nothing to listen for: it's let go
        levelsMay = true;
        if (d.InUse) return (null, null, 0);   // an app has it open: its meter runs by itself
        if (AudioService.DropsQuality(d, isl.Svc.Bluetooth?.Devices)) return (null, "Level shows while an app uses it", 1);
        if (!isl.Cfg.MicLevel) return (() => { isl.Cfg.MicLevel = true; isl.SaveConfig(); isl.Host.RequestFrame(); }, ShowLevel, 1);
        // not as the island closes: it's drawn a moment longer, enough to start listening again
        if (isl.Mode == Mode.Expanded) au.Listener.Want(d.Id);
        return au.Listener.Current switch
        {
            MicListener.State.Blocked => (() => isl.OpenLink("ms-settings:privacy-microphone"), "Blocked in Windows' settings", 1),
            MicListener.State.Failed => (null, "Its level can't be read now", 1),
            _ => (null, null, 0),
        };
    }

    /// <summary>The microphone's mute, for every app (and the one for calls, when that's another), as its shortcut does.</summary>
    void MuteMic(OutputDevice d)
    {
        bool want = !d.Muted;
        if (isl.Svc.MuteMic?.Invoke(want) != true) return;
        d.Muted = want;
        isl.Svc.Calls?.SetMutedNow(want);
    }

    // ---- live levels ----
    static readonly Dictionary<string, Color4?> appColors = new();

    /// <summary>An app's own color, from its icon, made to read on the island; the island's accent for one without any (or while its icon loads).</summary>
    Color4 AppColor(string exe)
    {
        if (string.IsNullOrEmpty(exe)) return Paint.Accent(isl);
        if (!appColors.TryGetValue(exe, out var own))
        {
            foreach (var (k, v) in iconPixels)
                if (k.Length > exe.Length && k[exe.Length] == '|' && k.StartsWith(exe, StringComparison.Ordinal))
                {
                    if (appColors.Count > 200) appColors.Clear();
                    appColors[exe] = own = v is { } px ? MediaService.IconColor(px.px) : null;
                    break;
                }
        }
        return own is { } c ? Col.Legible(c) : Paint.Accent(isl);
    }
    internal static void IconForTest(string exe, byte[] px, int w, int h) { iconPixels[exe + "|22"] = (px, w, h); appColors.Remove(exe); }

    readonly Dictionary<string, (float v, double at)> levels = new();
    bool levelsMove, levelsMay;   // one is moving; one could start to

    double LevelsInterval() => levelsMove ? 1 / 30.0 : levelsMay ? 0.1 : 1.0;

    /// <summary>
    /// A level as it's drawn: up at once, down gently, as meters fall, so it can be followed by eye. Loudness is heard
    /// by ratios, so quiet sounds are given more of the line than their share of the peak.
    /// </summary>
    internal float Level(string key, float peak)
    {
        double now = isl.Clock.Now;
        var (v, at) = levels.GetValueOrDefault(key, (0, now));
        float to = MathF.Pow(Math.Clamp(peak, 0, 1), 0.6f), dt = (float)Math.Clamp(now - at, 0, 1);
        v += (to - v) * (1 - MathF.Exp(-dt / (to > v ? 0.03f : 0.22f)));
        if (v < 0.003f && to < 0.003f) v = 0; else levelsMove = true;
        levels[key] = (v, now);
        return v;
    }

    static readonly Dictionary<string, (Vortice.Direct2D1.ID2D1Bitmap1 b, int gen)> appIcons = new();
    static readonly Dictionary<string, (byte[] px, int w, int h)?> iconPixels = new();
    static Action requestFrame;

    /// <summary>
    /// A file's shell icon as a GPU bitmap. Never blocks: the first ask queues
    /// the fetch on the icon thread and returns null (the caller draws a
    /// placeholder); the next frame after it arrives has the icon.
    /// </summary>
    /// <param name="dips">The size it's drawn at. Windows is asked for that many pixels on this screen: a 32 px icon
    /// stretched over the 48 or 64 px it covers at 150% or 200% had jagged edges.</param>
    public static Vortice.Direct2D1.ID2D1Bitmap1 AppIcon(Canvas c, string path, float dips)
    {
        if (string.IsNullOrEmpty(path)) return null;
        int size = Math.Clamp((int)MathF.Round(dips * c.C.Dpi.Width / 96f), 16, 256);
        string k = path + "|" + size;
        string on = Gfx.On is { } lane ? k + "|" + lane : k;   // the clipboard panel draws them too, on a device of its own
        if (appIcons.TryGetValue(on, out var e) && e.gen == Gfx.Generation) return e.b;
        if (!iconPixels.TryGetValue(k, out var px))
        {
            if (Services.IconLoader.Delivered == null)
                Services.IconLoader.Delivered = (pth, sz, r) => { iconPixels[pth + "|" + sz] = r; requestFrame?.Invoke(); };
            Services.IconLoader.Request(path, size);
            // moved to a screen scaled differently: the one it had, until the sharper one is here
            foreach (var (key, old) in appIcons)
                if (old.b != null && old.gen == Gfx.Generation && key.Length > path.Length && key[path.Length] == '|' && key.StartsWith(path, StringComparison.Ordinal)) return old.b;
            return null;
        }
        var bmp = px == null ? null : Canvas.FromBgra(c.C, px.Value.px, px.Value.w, px.Value.h);
        if (appIcons.Count > 200) { foreach (var kv in appIcons.Take(50).ToList()) { kv.Value.b?.Dispose(); appIcons.Remove(kv.Key); } }
        if (iconPixels.Count > 400) iconPixels.Clear();
        appIcons[on] = (bmp, Gfx.Generation);
        return bmp;
    }

    // ==== Home Assistant ===================================================
    Box homeBox;
    internal Box ContentBoxForTest => homeBox;

    void Home(Canvas c, Ux ux, Box p, float t)
    {
        homeBox = p;
        var ha = isl.Svc?.Ha;
        if (ha == null) return;
        if (isl.Clock.Now - lastHa > isl.Cfg.HaRefreshSeconds) RefreshHa(false);
        if (!ha.Configured) { EmptyWithSettings(c, ux, p, Glyph.Home, "Connect Home Assistant", "Add your Home Assistant URL and a long-lived access token in Settings.", t, "Open Settings"); return; }
        if (isl.Cfg.HaEntities.Count == 0) { EmptyWithSettings(c, ux, p, Glyph.Home, "Pick your devices", "Choose the lights, scenes, scripts and climate controls to show here.", t, "Choose entities"); return; }
        bool offline = ha.Status is HaStatus.Unreachable or HaStatus.Unauthorized or HaStatus.Error;
        // status line
        // connecting is a wait with nothing to preview: a spinner where the status dot goes
        if (ha.Status == HaStatus.Connecting) Paint.Spinner(c, p.X + 4, p.Y + 6, 11, Col.White.A(0.75f), isl.Clock.Now, t);
        else c.Circle(p.X + 4, p.Y + 6, 3.5f, (ha.Status == HaStatus.Online ? Col.Hex(0x34c759) : Col.Hex(0xff453a)).A(t));
        c.Text(ha.StatusText, new Box(p.X + 14, p.Y - 2, p.W - 60, 16), 11, Col.White.A(0.5f * t), FontWeight.Medium);
        RefreshButton(ux, c, "ha:refresh", p.Right - 10, p.Y + 6, false, haSpinUntil, () => RefreshHa(true), t);
        var grid = new Box(p.X, p.Y + 20, p.W, p.H - 20);
        var homeView = grid;
        if (Paint.Scrolls(homeH, grid.H)) grid = new Box(grid.X, grid.Y, grid.W - Paint.ScrollLane, grid.H);   // the tiles narrow for the bar
        int cols = 4; float gap = 10, tw = (grid.W - gap * (cols - 1)) / cols, th = TileH;
        int k = 0;
        float sc = Scrolled(ux, "home", homeH, grid.H);
        var haScroll = ux.Add("ha:scroll", grid, null, 0, CursorKind.Arrow); haScroll.Overflows = homeH > grid.H + 0.5f;
        haScroll.Wheel = (d, h) => { haMenu = null; scroll["home"] = Math.Clamp(scroll.GetValueOrDefault("home") - d / 120f * 50, 0, Math.Max(0, homeH - grid.H)); isl.Host.RequestFrame(); };
        Bar(c, ux, "home", homeView, sc, homeH, t);
        c.FadeScroll(grid.Inset(-4, -2), sc, homeH - grid.H);
        foreach (var id in isl.Cfg.HaEntities)
        {
            ha.Entities.TryGetValue(id, out var e);
            int span = id.StartsWith("climate.") ? 2 : 1;
            if (k % cols + span > cols) k += cols - k % cols;
            float bx = grid.X + (k % cols) * (tw + gap), by = grid.Y + (k / cols) * (th + gap) - sc;
            var b = new Box(bx, by, tw * span + gap * (span - 1), th);
            if (e == null && !offline)
            {
                // not fetched yet: a tile-shaped placeholder instead of a "…"
                Paint.Skeleton(c, b, 18, isl.Clock.Now, t);
                Paint.Skeleton(c, new Box(b.X + 12, b.Y + 12, 28, 28), 14, isl.Clock.Now, t);
                Paint.Skeleton(c, new Box(b.X + 12, b.Y + 46, b.W * 0.55f, 10), 5, isl.Clock.Now, t);
                Paint.Skeleton(c, new Box(b.X + 12, b.Y + 61, b.W * 0.35f, 8), 4, isl.Clock.Now, t * 0.8f);
            }
            else Tile(c, ux, ha, e ?? new HaEntity { Id = id, Name = id, State = "unavailable" }, b, t, offline);
            if (e != null) TileSpinner(c, ha, e, b, t, offline);
            k += span;
        }
        float measured = (float)Math.Ceiling(k / (double)cols) * (th + gap);
        if (Math.Abs(measured - homeH) > 0.5f) isl.Host.RequestFrame();   // the fade used last frame's height
        homeH = measured;
        c.Unfade();
        HaMenu(c, ux, homeView, t);
    }
    float homeH;
    /// <summary>A tile's height: even space above the icon and below the state line.</summary>
    internal const float TileH = 86;

    // ---- a tile's dropdown (a climate mode, a select's options) ----
    // Stepping through them with clicks sent one change per click and showed each before Home Assistant had
    // caught up; a list shows them all and sets the one picked.
    string haMenu;                       // the entity whose list is open
    bool showcaseMenu = Environment.GetEnvironmentVariable("ISOLA_SHOWCASE_HAMENU") == "1";   // screenshots: a climate list open
    Box haMenuAnchor;
    List<(string value, string label)> haMenuItems = new();
    string haMenuCurrent;
    Action<string> haMenuPick;

    void OpenHaMenu(string entity, Box anchor, List<(string, string)> items, string current, Action<string> pick)
    {
        if (haMenu == entity) { haMenu = null; return; }   // the button again closes it
        haMenu = entity; haMenuAnchor = anchor; haMenuItems = items; haMenuCurrent = current; haMenuPick = pick;
        isl.Ux.Forget("hamenu:in");
        isl.Host.RequestFrame();
    }

    internal const float MenuItemH = 30, MenuPad = 6, MenuR = 14;

    void HaMenu(Canvas c, Ux ux, Box view, float t)
    {
        if (haMenu == null || haMenuItems.Count == 0) return;
        // a click anywhere else closes it
        ux.Add("hamenu:away", view.Inset(-20, -30), () => haMenu = null, 0, CursorKind.Arrow).Covers = true;
        float w = Math.Max(haMenuAnchor.W, 132), h = haMenuItems.Count * MenuItemH + 2 * MenuPad;
        // below the button when it fits in the tab, above it when not
        float y = haMenuAnchor.Bottom + 6 + h <= view.Bottom + 8 ? haMenuAnchor.Bottom + 6 : haMenuAnchor.Y - 6 - h;
        float x = Math.Clamp(haMenuAnchor.Right - w, view.X, view.Right - w);
        var panel = new Box(x, y, w, h);
        // comes in from 97%, from the button it opened from
        float a = ux.AnimFrom("hamenu:in", 0, 1, SpringSpec.Content);
        var pb = panel.Scale(0.97f + 0.03f * a);
        c.Push(null, a * t);
        c.DropShadow(18, Col.Black.A(0.5f), 6, () => c.Fill(pb, Col.Black, MenuR));
        c.Fill(pb, Col.Hex(0x2c2c31), MenuR);   // a step lighter than the tiles: it floats above them
        c.Stroke(pb, Col.White.A(0.1f), MenuR, 1);
        for (int k = 0; k < haMenuItems.Count; k++)
        {
            var (value, label) = haMenuItems[k];
            var row = new Box(pb.X + MenuPad, pb.Y + MenuPad + k * MenuItemH, pb.W - 2 * MenuPad, MenuItemH);
            string zid = "hamenu:" + k;
            var pick = haMenuPick; string v = value;
            ux.Add(zid, row, () => { haMenu = null; pick?.Invoke(v); }, MenuR - MenuPad).First = value == haMenuCurrent;
            float hv = ux.HoverT(zid);
            if (hv > 0.01f) c.Fill(row, Col.White.A(0.1f * hv), MenuR - MenuPad);
            bool cur = value == haMenuCurrent;
            c.Text(label, new Box(row.X + 10, row.Y, row.W - 36, row.H), 12, Col.White.A(cur ? 1 : 0.85f), cur ? FontWeight.SemiBold : FontWeight.Medium);
            if (cur) c.Icon(Glyph.Check, row.Right - 14, row.CY, 11, Col.White);
        }
        c.Pop();
    }

    /// <summary>A climate mode or an option, as a person would write it: "fan_only" is "Fan only", "heat_cool" is "Heat/Cool".</summary>
    internal static string ModeLabel(string m) => m switch { "heat_cool" => "Heat/Cool", "fan_only" => "Fan only", _ => Pretty(m) };

    /// <summary>The modes the list offers: every one but off (tapping the tile turns it on and off).</summary>
    internal static List<string> PickableModes(HaEntity e) => e.List("hvac_modes").Where(m => m != "off").ToList();

    /// <summary>
    /// An empty Home page with its way forward: the button sits under the words and the group is centered as one,
    /// the button as wide as its label. Pinned to the page's bottom edge, a fixed 150 wide, it crowded the text and
    /// left room to spare after its label.
    /// </summary>
    void EmptyWithSettings(Canvas c, Ux ux, Box p, char glyph, string title, string sub, float t, string label)
    {
        float subH = Math.Min(34, c.Measure(sub, 12, FontWeight.Normal, p.W - 80, true).h + 2);
        float groupH = 30 + 12 + 20 + 6 + subH + 18 + 30;
        float top = Math.Max(p.Y, p.CY - groupH / 2);
        c.Icon(glyph, p.CX, top + 15, 30, Col.White.A(0.35f * t));
        c.Text(title, new Box(p.X, top + 42, p.W, 20), 14.5f, Col.White.A(0.8f * t), FontWeight.SemiBold, HAlign.Center);
        c.Text(sub, new Box(p.X + 40, top + 68, p.W - 80, subH), 12, Col.White.A(0.5f * t), FontWeight.Normal, HAlign.Center, VAlign.Top, true);
        float bw = ux.PillWidth(label, true);
        ux.Pill("ha:settings", Box.Centered(p.CX, top + 68 + subH + 18 + 15, bw, 30), label, () => isl.OpenSettings("Home Assistant"), Col.White, Glyph.Settings);
    }

    /// <summary>
    /// One Home Assistant tile, in Apple Home's visual language: off (and
    /// stateless scenes/scripts) is dark glass with white text; on is a light
    /// tile with dark text and the device's color in its icon disc. A light's
    /// brightness is a soft fill rising from the left that you drag to set.
    /// </summary>
    /// <summary>A light's brightness from the wheel, sent once the notches stop.</summary>
    long brightnessSend;
    void Tile(Canvas c, Ux ux, HomeAssistant ha, HaEntity e, Box b, float t, bool offline)
    {
        string id = "ha:" + e.Id;
        bool dead = e.Unavailable || offline;
        bool stateless = e.Runs;
        // a sensor only reports: it never lights up like a switched-on device, and takes no taps (a binary sensor
        // that was "on" looked like a switch that could be turned off, and a tap asked Home Assistant to toggle it)
        bool on = e.On && !dead && !stateless && !e.ReadOnly;
        var tint = TileTint(e);
        var disc = Col.Legible(tint, 0.18f);
        float h = ux.HoverT(id), p = ux.PressT(id);
        float onT = ux.Anim(id + ":on", on ? 1 : 0, SpringSpec.Snappy);
        var bb = b.Scale(1 - 0.03f * p);
        float alpha = t * (dead ? 0.45f : 1);
        const float R = 18, P = TilePad;

        // background: glass when off, near-white when on (cross-fades)
        c.Fill(bb, Col.White.A((0.085f + 0.045f * h) * alpha), R);
        if (onT > 0.003f) c.Fill(bb, Col.Mix(Col.Gray(0.93f), Col.White, 0.4f * h).A(onT * alpha), R);

        // brightness: a tinted fill from the left, inside the tile's rounded shape
        if (e.Domain == "light" && e.Dimmable && onT > 0.01f)
        {
            float bw = ux.Anim(id + ":bri", (float)e.Brightness, SpringSpec.Snappy);
            using var g = Gfx.D2DFactory.CreateRoundedRectangleGeometry(new Vortice.Direct2D1.RoundedRectangle(bb.Raw, R, R));
            c.Push(g, onT * alpha);
            c.Fill(new Box(bb.X, bb.Y, bb.W * bw, bb.H), tint.A(0.30f));
            c.Pop();
        }

        float ripple = ux.Anim(id + ":ripple", 0, SpringSpec.Slow);
        if (ripple > 0.01f)
        {
            using var g = Gfx.D2DFactory.CreateRoundedRectangleGeometry(new Vortice.Direct2D1.RoundedRectangle(bb.Raw, R, R));
            c.Push(g, 1);
            c.Circle(bb.X + P + 14, bb.Y + P + 14, bb.W * 1.3f * (1 - ripple / 6f), disc.A(ripple / 6f * 0.45f * t));
            c.Pop();
        }

        var z = ux.Add(id, bb, dead || e.ReadOnly ? null : () => { ha.Tap(e); if (stateless) ux.Kick(id + ":ripple", 6); }, R, e.ReadOnly ? CursorKind.Arrow : CursorKind.Hand);
        // only a dimmable light takes a drag or the wheel. (Without braces here the wheel went to every tile: a
        // scroll over a climate, a script or a switch sent it a light's brightness, and the grid couldn't scroll.)
        if (e.Domain == "light" && e.Dimmable && !dead)
        {
            z.Drag = (x, y, fin) =>
            {
                double v = Math.Clamp((x - bb.X) / bb.W, 0.01, 1);
                if (fin) ha.SetBrightness(e, v); else { e.State = "on"; e.Attr["brightness"] = (int)(v * 255); }
            };
            // Shift and the wheel dim it 5% a notch: shown at once, sent once the notches stop, not a request per notch
            z.WheelSets = true; z.Tooltip ??= ux.WheelHint(z.Id);
            z.Wheel = (d, hz) =>
            {
                double cur = e.On ? e.Brightness : 0;
                double v = Math.Clamp(cur + Math.Sign(d) * 0.05, 0.01, 1);
                e.State = "on"; e.Attr["brightness"] = (int)Math.Round(v * 255);
                Ui.Cancel(ref brightnessSend);
                brightnessSend = Ui.After(0.35, () => ha.SetBrightness(e, v));
            };
            z.Adjust = by => z.Wheel(by * 120, false);
        }

        // icon disc
        var ic = new Box(bb.X + P, bb.Y + P, 28, 28);
        var title = Col.Mix(Col.White, Col.Gray(0.08f), onT);
        // on a lit tile the state line is dark grey at 85%: at 55% it was a light grey on white, hard to read (small
        // text never reaches its full color at its thin strokes)
        var sub = Col.Mix(Col.White.A(0.55f), Col.Gray(0.08f, 0.85f), onT);
        bool coloredDisc = on || stateless || e.ReadOnly && e.State == "on" && !dead;
        c.Circle(ic.CX, ic.CY, 14, (coloredDisc ? disc : Col.White.A(0.14f)).A(alpha));
        c.Icon(HaText.Glyph(e), ic.CX, ic.CY, 14, (coloredDisc ? Col.White : Col.White.A(0.8f)).A(alpha));

        // the state line ends as far from the bottom as the icon starts from the top (it hugged the bottom edge).
        // Beside a climate tile's controls the name and state stop short of them: a long name ran into the mode list
        float textW = TileTextWidth(e.Domain, dead, bb.W);
        c.Text(e.Name, new Box(bb.X + P, bb.Bottom - P - 31, textW, 17), 12, title.A(alpha), FontWeight.SemiBold);
        c.Text(HaText.State(e, offline, DateTime.Now), new Box(bb.X + P, bb.Bottom - P - 14, textW, 14), 10.5f, sub.A(sub.A * alpha), FontWeight.Medium);

        if (e.Domain == "climate" && !dead)
        {
            double target = e.Num("temperature") ?? double.NaN;
            float cy = ic.CY;
            var btnFg = Col.Mix(Col.White, Col.Gray(0.1f), onT);
            // minus, the target and plus span the same width as the mode list under them, inside the tile's padding
            const float GroupW = ClimateGroupW;
            float gx = bb.Right - P - GroupW;
            // with no target known (some units report none while off) the buttons have nothing to step from: dimmed,
            // they take no clicks instead of doing nothing
            bool known = !double.IsNaN(target);
            ClimateButton(c, ux, id + ":minus", gx + 14, cy, '\uE738', known ? () => ha.StepTemperature(e, -1) : null, onT, alpha * (known ? 1 : 0.4f));
            c.Text(known ? $"{target:0.#}°" : "--°", Box.Centered(gx + GroupW / 2, cy, 40, 20), 14, btnFg.A(alpha * (known ? 1 : 0.5f)), FontWeight.SemiBold, HAlign.Center);
            if (known) z.Adjust = by => ha.StepTemperature(e, Math.Sign(by));
            ClimateButton(c, ux, id + ":plus", gx + GroupW - 14, cy, Glyph.Add, known ? () => ha.StepTemperature(e, 1) : null, onT, alpha * (known ? 1 : 0.4f));
            var modes = PickableModes(e);
            if (modes.Count > 1 || (modes.Count == 1 && e.State == "off"))
            {
                var mb = new Box(gx, bb.Bottom - P - 22, GroupW, 22);
                string mid = id + ":mode";
                // a list of the modes (picking one while it's off turns it on in that mode)
                ux.Add(mid, mb, () => OpenHaMenu(e.Id, mb, modes.Select(m => (m, ModeLabel(m))).ToList(), e.State, m => ha.SetHvacMode(e, m)), 11);
                if (showcaseMenu && haMenu == null) { showcaseMenu = false; OpenHaMenu(e.Id, mb, modes.Select(m => (m, ModeLabel(m))).ToList(), e.State, m => { }); }
                float mh = ux.HoverT(mid), mp = ux.PressT(mid);
                var mbb = mb.Scale(1 - 0.03f * mp);
                // a dark pill on the light tile, a light one on the dark tile
                c.Fill(mbb, Col.Mix(Col.White.A(0.16f + 0.08f * mh), Col.Gray(0.12f, 0.88f + 0.1f * mh), onT).A(alpha), 11);
                string ml = e.State == "off" ? "Mode" : ModeLabel(e.State);
                c.Text(ml, new Box(mbb.X + 10, mbb.Y, mbb.W - 30, mbb.H), 11, Col.White.A(alpha), FontWeight.SemiBold, HAlign.Center);
                c.Icon('\uE70D', mbb.Right - 13, mbb.CY, 9, Col.White.A(0.8f * alpha));   // a dropdown's chevron
            }
        }
        else if ((e.Domain is "select" or "input_select") && !dead)
        {
            var opts = e.List("options");
            var anchor = new Box(bb.X + P, bb.Bottom - P - 14, bb.W - 2 * P, 14);
            z.Click = () => { if (opts.Count > 0) OpenHaMenu(e.Id, anchor, opts.Select(o => (o, ModeLabel(o))).ToList(), e.State, o => ha.SelectOption(e, o)); };
        }
        else if (e.Domain is "number" or "input_number" && !dead)
        {
            double mn = e.Num("min") ?? 0, mx = e.Num("max") ?? 100;
            double.TryParse(e.State, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v);
            z.Click = null;
            z.Drag = (x, y, fin) => { double nv = mn + (mx - mn) * Math.Clamp((x - bb.X) / bb.W, 0, 1); double st = e.Num("step") ?? 1; nv = Math.Round(nv / st) * st; e.State = nv.ToString(System.Globalization.CultureInfo.InvariantCulture); if (fin) ha.SetNumber(e, nv); };
            z.Adjust = by => { double st = e.Num("step") ?? 1, nv = Math.Clamp(v + by * st, mn, mx); e.State = nv.ToString(System.Globalization.CultureInfo.InvariantCulture); ha.SetNumber(e, nv); };
            c.Fill(new Box(bb.X + P, bb.Bottom - 6, (bb.W - 2 * P) * (float)Math.Clamp((v - mn) / Math.Max(1e-9, mx - mn), 0, 1), 2.5f), Col.White.A(0.6f * alpha), 1.25f);
        }
        else if (e.Domain == "fan" && on && e.Num("percentage") is double pct)
        {
            z.Drag = (x, y, fin) => { double nv = Math.Clamp((x - bb.X) / bb.W, 0, 1); e.Attr["percentage"] = (int)(nv * 100); if (fin) ha.SetFanPercent(e, nv); };
            z.Adjust = by => { double nv = Math.Clamp(pct / 100 + by * (e.Num("percentage_step") ?? 10) / 100, 0, 1); e.Attr["percentage"] = (int)Math.Round(nv * 100); ha.SetFanPercent(e, nv); };
            using var g = Gfx.D2DFactory.CreateRoundedRectangleGeometry(new Vortice.Direct2D1.RoundedRectangle(bb.Raw, R, R));
            c.Push(g, onT * alpha);
            c.Fill(new Box(bb.X, bb.Y, bb.W * (float)(pct / 100), bb.H), tint.A(0.25f));
            c.Pop();
        }
    }

    const float ClimateGroupW = 96, TilePad = 12;

    /// <summary>How wide a tile's name and state may run: short of a climate tile's controls, with a gap.</summary>
    internal static float TileTextWidth(string domain, bool dead, float tileW) =>
        tileW - 2 * TilePad - (domain == "climate" && !dead ? ClimateGroupW + 12 : 0);

    static void ClimateButton(Canvas c, Ux ux, string id, float cx, float cy, char glyph, Action click, float onT, float alpha)
    {
        var b = Box.Centered(cx, cy, 28, 28);
        if (click != null) ux.Add(id, b, click, 14);
        float h = ux.HoverT(id), p = ux.PressT(id);
        float s = 1 - 0.03f * p;
        c.Circle(cx, cy, 14 * s, Col.Mix(Col.White.A(0.10f + 0.10f * h), Col.Gray(0.1f, 0.07f + 0.08f * h), onT).A(alpha));
        c.Icon(glyph, cx, cy, 12 * s, Col.Mix(Col.White, Col.Gray(0.1f), onT).A(alpha));
    }

    static Color4 TileTint(HaEntity e)
    {
        if (e.Domain == "light" && e.Rgb is var (r, g, b)) return Col.Vivid(new Color4(r / 255f, g / 255f, b / 255f, 1), 0.6f, 1.05f);
        return e.Domain switch
        {
            "light" => Col.Hex(0xffb340), "climate" => e.State switch { "cool" => Col.Hex(0x32ade6), "heat" => Col.Hex(0xff9500), "dry" => Col.Hex(0xaf52de), _ => Col.Hex(0x32ade6) },
            "fan" => Col.Hex(0x32ade6), "switch" or "input_boolean" => Col.Hex(0x34c759), "scene" => Col.Hex(0xaf52de), "script" => Col.Hex(0x007aff),
            "automation" => Col.Hex(0xff9500), "lock" => Col.Hex(0xff3b30), "media_player" => Col.Hex(0xff2d55), "humidifier" => Col.Hex(0x30b0c7), _ => Col.Hex(0x007aff),
        };
    }

    static string Pretty(string s) => string.IsNullOrEmpty(s) ? "" : (char.ToUpper(s[0]) + s[1..]).Replace('_', ' ');

    // ==== Weather ==========================================================
    void Weather(Canvas c, Ux ux, Box p, float t)
    {
        var ws = isl.Svc?.Weather;
        var w = ws?.Now;
        if (w == null)
        {
            if (ws != null && ws.Status is "Loading…" or "")
            {
                // the weather panel's shape, shimmering, until the first reading lands
                WeatherSkeleton(c, p, t);
                ux.Anim("wx:reveal", 0, SpringSpec.Content); ux.Snap("wx:reveal", 0);
                return;
            }
            Empty(c, p, Glyph.Cloud, "No weather yet", ws?.Status ?? "", t); return;
        }
        // The reading replaces its skeleton through a blurred crossfade (4 px, about 200 ms), as if the placeholder
        // came into focus. A reading that was already there when the tab opened just shows.
        float rv = ux.Anim("wx:reveal", 1, SpringSpec.Content);
        if (rv < 0.995f)
        {
            WeatherSkeleton(c, p, t * (1 - rv));
            c.Blurred(4 * (1 - rv), () => WeatherBody(c, ux, p, t * rv, ws, w));
            return;
        }
        WeatherBody(c, ux, p, t, ws, w);
    }

    void WeatherSkeleton(Canvas c, Box p, float t)
    {
        double n = isl.Clock.Now;
        Paint.Skeleton(c, new Box(p.X + 12, p.Y + 10, 46, 46), 23, n, t);
        Paint.Skeleton(c, new Box(p.X + 78, p.Y + 10, 110, 46), 10, n, t);
        Paint.Skeleton(c, new Box(p.X + 230, p.Y + 12, 120, 14), 7, n, t);
        Paint.Skeleton(c, new Box(p.X + 230, p.Y + 34, 90, 10), 5, n, t * 0.8f);
        Paint.Skeleton(c, new Box(p.X, p.Y + 84, p.W, 94), 16, n, t * 0.9f);
    }

    void WeatherBody(Canvas c, Ux ux, Box p, float t, WeatherService ws, WeatherNow w)
    {
        Paint.Weather(c, w.Icon, p.X + 34, p.Y + 34, 44, t);
        c.Text($"{w.Temp:0}°", new Box(p.X + 78, p.Y, 160, 66), 52, Col.White.A(t), FontWeight.SemiBold, HAlign.Left);
        c.Text(w.Condition, new Box(p.X + 230, p.Y + 8, p.W - 230, 22), 16, Col.White.A(0.92f * t), FontWeight.SemiBold);
        string hl = double.IsNaN(w.High) ? "" : $"H {w.High:0}°  L {w.Low:0}°";
        c.Text(hl, new Box(p.X + 230, p.Y + 32, 200, 18), 12.5f, Col.White.A(0.6f * t), FontWeight.Medium);
        var extra = new List<string>();
        if (!double.IsNaN(w.FeelsLike)) extra.Add($"feels {w.FeelsLike:0}°");
        if (!double.IsNaN(w.Precip)) extra.Add($"{w.Precip:0}% rain");
        if (!double.IsNaN(w.Humidity)) extra.Add($"{w.Humidity:0}% humidity");
        if (!double.IsNaN(w.Wind)) extra.Add($"wind {w.Wind:0}{(w.WindUnit.Length > 0 ? " " + w.WindUnit : "")}");
        c.Text(string.Join("  ·  ", extra), new Box(p.X + 230, p.Y + 50, p.W - 230, 18), 11.5f, Col.White.A(0.45f * t), FontWeight.Medium);
        // the forecast: hours or days, each opening into its details
        var list = wxDays ? w.Daily : w.Hourly;
        // its own row under the details: what the card shows, and the switch between hours and days
        float y0 = p.Y + 120;
        c.Text(wxDays ? "Next 7 days" : "Next hours", new Box(p.X + 2, p.Y + 84, 200, 18), 11, Col.White.A(0.45f * t), FontWeight.SemiBold);
        if (w.Hourly.Count > 0 && w.Daily.Count > 0)
        {
            ux.Pill("wx:hours", new Box(p.Right - 124, p.Y + 82, 60, 22), "Hours", () => { CloseWxDetail(); wxDays = false; isl.Retarget(); }, Col.White, '\0', !wxDays, 11);
            ux.Pill("wx:days", new Box(p.Right - 60, p.Y + 82, 60, 22), "Days", () => { CloseWxDetail(); wxDays = true; isl.Retarget(); }, Col.White, '\0', wxDays, 11);
        }
        if (wxDetail >= list.Count) wxDetail = -1;
        if (list.Count > 0)
        {
            if (wxDetail >= 0) WeatherDetail(c, ux, w, list, wxDetail, new Box(p.X, y0 - 8, p.W, WxDetailH), t);
            else
            {
                // a detail just closed fades and shrinks away over the row coming back (quicker than it opened),
                // taking no clicks on its way out
                var left = wxLeavingDays ? w.Daily : w.Hourly;
                float rowIn = 1;
                if (wxLeaving >= 0 && wxLeaving < left.Count)
                {
                    float o = ux.AnimFrom("wx:out", 1, 0, LeaveSpec);
                    WxLeavingForTest = o;
                    if (o > 0.01f)
                    {
                        rowIn = 1 - o;
                        int mark = ux.ZoneCount;
                        WeatherDetail(c, ux, w, left, wxLeaving, new Box(p.X, y0 - 8, p.W, WxDetailH), t, o);
                        ux.Inert(mark);
                    }
                    else { wxLeaving = -1; WxLeavingForTest = 0; }
                }
                else wxLeaving = -1;
                c.Push(null, rowIn);
                WeatherRow(c, ux, w, list, new Box(p.X, y0 - 8, p.W, 94), t);
                c.Pop();
            }
        }
        c.Text($"{w.Location} · {w.Source} · updated {Ago(w.Updated, DateTime.Now)}", new Box(p.X, p.Bottom - 16, p.W - 40, 16), 10.5f, Col.White.A(0.35f * t), FontWeight.Medium);
        RefreshButton(ux, c, "wx:refresh", p.Right - 10, p.Bottom - (ux.TouchMode ? 12 : 8), ws.Busy, wxSpinUntil, () => { wxSpinUntil = isl.Clock.Now + MinSpin; _ = ws.RefreshAsync(); }, t);
    }

    bool wxDays;          // the forecast shows days (else hours)
    int wxDetail = -1;    // the hour or day opened into its details, or -1
    int wxLeaving = -1; bool wxLeavingDays;   // the one just closed, fading out (and whether it was a day)
    static readonly SpringSpec LeaveSpec = new(0.13, 1.0);   // out in about 150 ms, quicker than the 250 in
    internal float WxLeavingForTest;

    void CloseWxDetail()
    {
        if (wxDetail < 0) return;
        wxLeaving = wxDetail; wxLeavingDays = wxDays;
        isl.Ux.Forget("wx:out");
        wxDetail = -1; wxShown = -1;
    }
    const float WxDetailH = 200;

    /// <summary>The hours or days in a row; each opens its details when clicked.</summary>
    void WeatherRow(Canvas c, Ux ux, WeatherNow w, List<Forecast> list, Box card, float t)
    {
        c.Fill(card, Col.White.A(0.05f * t), 16);
        int n = Math.Min(list.Count, wxDays ? 7 : 6);
        float cw = card.W / n;
        for (int i = 0; i < n; i++)
        {
            var f = list[i]; int idx = i;
            var cell = new Box(card.X + cw * i + 3, card.Y + 3, cw - 6, card.H - 6);
            ux.Add("wx:f" + i, cell, () => { wxDetail = idx; wxShown = -1; ux.Forget("wx:in"); isl.Retarget(); }, 12);
            float h = ux.HoverT("wx:f" + i), pr = ux.PressT("wx:f" + i);
            var cb = cell.Scale(1 - 0.03f * pr);
            if (h > 0.01f) c.Fill(cb, Col.White.A(0.06f * h * t), 12);
            float cx = cb.CX;
            c.Text(i == 0 && !wxDays ? "Now" : f.Label, Box.Centered(cx, card.Y + 16, cw, 16), 11, Col.White.A(0.55f * t), FontWeight.SemiBold, HAlign.Center);
            Paint.Weather(c, f.Icon, cx, card.Y + 42, 20, t);
            bool rain = !double.IsNaN(f.Precip) && f.Precip >= 10;
            float ty = card.Y + (rain ? 64 : 70);
            if (wxDays && !double.IsNaN(f.Low))
            {
                // high / low, the low a step dimmer
                string hi = $"{f.Temp:0}°", lo = $" / {f.Low:0}°";
                float hw = c.Measure(hi, 13, FontWeight.SemiBold).w, lw = c.Measure(lo, 13, FontWeight.SemiBold).w;
                c.Text(hi, new Box(cx - (hw + lw) / 2, ty - 9, hw + 2, 18), 13, Col.White.A(0.92f * t), FontWeight.SemiBold);
                c.Text(lo, new Box(cx - (hw + lw) / 2 + hw, ty - 9, lw + 2, 18), 13, Col.White.A(0.5f * t), FontWeight.SemiBold);
            }
            else c.Text($"{f.Temp:0}°", Box.Centered(cx, ty, cw, 18), 13, Col.White.A(0.9f * t), FontWeight.SemiBold, HAlign.Center);
            if (rain) c.Text($"{f.Precip:0}%", Box.Centered(cx, card.Y + 81, cw, 14), 10.5f, Col.Hex(0x64d2ff).A(0.9f * t), FontWeight.SemiBold, HAlign.Center);
        }
    }

    /// <summary>
    /// One hour or day opened up, in from 97%. On the left what it is: its sky, its temperature and how that compares
    /// with now. On the right the hours (or days) around it as a temperature curve, this one marked, any other a click
    /// away, with arrows to step through them. Along the bottom its readings as tiles, the ones with a scale (rain,
    /// humidity, UV) with a meter. It was a few values scattered over an empty card.
    /// </summary>
    void WeatherDetail(Canvas c, Ux ux, WeatherNow w, List<Forecast> list, int idx, Box card, float t, float leaving = 1)
    {
        var f = list[idx];
        float a = (leaving < 1 ? 1 : ux.AnimFrom("wx:in", 0, 1, SpringSpec.Content)) * leaving;
        var b = card.Scale(0.97f + 0.03f * a);
        c.Push(null, a);
        c.Fill(b, Col.White.A(0.07f * t), 16);
        // stepping to another: the new one slides in a little from the side it came from, out of a blur
        if (leaving < 1) { }   // on its way out: as it was, no step
        else if (wxShown != idx) { wxFrom = wxShown < 0 ? 0 : Math.Sign(idx - wxShown); wxShown = idx; ux.Forget("wx:step"); }
        float st = wxFrom == 0 ? 1 : ux.AnimFrom("wx:step", 0, 1, SpringSpec.Snappy);
        void Go(int k) { if (k >= 0 && k < list.Count) { wxDetail = k; isl.Host.RequestFrame(); } }
        ux.IconButton("wx:close", b.Right - 22, b.Y + 22, 26, Glyph.Close, () => { CloseWxDetail(); isl.Retarget(); }, null, 10, tooltip: "Close").Back = true;
        float apart = ux.Apart(29);
        ux.IconButton("wx:next", b.Right - 22 - apart, b.Y + 22, 26, Glyph.Right, () => Go(idx + 1), null, 10, idx < list.Count - 1, tooltip: wxDays ? "Next day" : "Next hour");
        ux.IconButton("wx:prev", b.Right - 22 - 2 * apart, b.Y + 22, 26, Glyph.Left, () => Go(idx - 1), null, 10, idx > 0, tooltip: wxDays ? "Day before" : "Hour before");

        // what it is
        float slide = (1 - st) * 10 * wxFrom;
        c.Blurred(4 * (1 - st), () =>
        {
            float lx = b.X + 18 + slide;
            string when = wxDays ? (idx == 0 ? "Today" : idx == 1 ? "Tomorrow" : Dates.WithWeekday(f.At, shortDay: false))
                : (idx == 0 ? "Now" : (f.At.Date == isl.Clock.Wall.Date ? "Today " : f.At.Date == isl.Clock.Wall.Date.AddDays(1) ? "Tomorrow " : f.At.ToString("ddd ")) + f.Label);
            c.Text(when, new Box(lx, b.Y + 14, 220, 16), 11.5f, Col.White.A(0.55f * t), FontWeight.SemiBold);
            Paint.Weather(c, f.Icon, lx + 22, b.Y + 62, 38, t);
            string temp = $"{f.Temp:0}°";
            float tw = c.Measure(temp, 34, FontWeight.SemiBold).w;
            c.Text(temp, new Box(lx + 52, b.Y + 38, tw + 6, 44), 34, Col.White.A(t), FontWeight.SemiBold);
            if (wxDays && !double.IsNaN(f.Low))
                c.Text($"/ {f.Low:0}°", new Box(lx + 56 + tw, b.Y + 52, 80, 24), 16, Col.White.A(0.5f * t), FontWeight.SemiBold);
            c.Text(f.Condition, new Box(lx, b.Y + 88, 220, 20), 14, Col.White.A(0.92f * t), FontWeight.SemiBold);
            // compared with now (an hour) or with today (a day), the way people say it
            string cmp = "";
            if (!wxDays && idx > 0 && !double.IsNaN(w.Temp)) cmp = Compare(f.Temp - w.Temp, "now");
            else if (wxDays && idx > 0 && list.Count > 0 && !double.IsNaN(list[0].Temp)) cmp = Compare(f.Temp - list[0].Temp, "today");
            else if (!double.IsNaN(f.FeelsLike) && Math.Abs(f.FeelsLike - f.Temp) >= 1) cmp = $"Feels like {f.FeelsLike:0}°";
            if (cmp.Length > 0) c.Text(cmp, new Box(lx, b.Y + 108, 220, 16), 11.5f, Col.White.A(0.5f * t), FontWeight.Medium);
        }, 1);

        // the hours or days around it, as a curve
        var g = new Box(b.X + 250, b.Y + 46, b.Right - 18 - (b.X + 250), 62);
        WeatherCurve(c, ux, list, idx, g, t, Go);

        // its readings, as tiles
        var tiles = new List<(string k, string v, double meter, Color4 col)>();
        string pu = w.PrecipUnit, wu = w.WindUnit.Length > 0 ? " " + w.WindUnit : "";
        if (!double.IsNaN(f.FeelsLike)) tiles.Add(("Feels like", $"{f.FeelsLike:0}°", double.NaN, Col.White));
        if (!double.IsNaN(f.Precip)) tiles.Add(("Chance of rain", $"{f.Precip:0}%", f.Precip / 100, Col.Hex(0x64d2ff)));
        if (!double.IsNaN(f.PrecipAmount) && (f.PrecipAmount > 0 || double.IsNaN(f.Precip))) tiles.Add(("Rain", $"{f.PrecipAmount:0.#} {pu}", double.NaN, Col.White));
        if (!double.IsNaN(f.Humidity)) tiles.Add(("Humidity", $"{f.Humidity:0}%", f.Humidity / 100, Col.Hex(0x5ac8c8)));
        if (!double.IsNaN(f.Wind)) tiles.Add(("Wind", $"{f.Wind:0}{wu}", double.NaN, Col.White));
        if (!double.IsNaN(f.Uv)) tiles.Add(("UV index", $"{f.Uv:0} · {UvWord(f.Uv)}", Math.Min(1, f.Uv / 11), UvColor(f.Uv)));
        if (wxDays && idx == 0 && w.Sunrise is DateTime sr && w.Sunset is DateTime ss)
        {
            string fmt = isl.Cfg.Use24Hour ? "HH:mm" : "h:mm tt";
            tiles.Add(("Sunrise and sunset", $"{sr.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture)} – {ss.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture)}", double.NaN, Col.White));
        }
        if (tiles.Count > 6) tiles = tiles.Take(6).ToList();
        // 10 in from the card's edges: 16 - 10 = 6 for the tiles' corners
        var row = new Box(b.X + 10, b.Bottom - 10 - 54, b.W - 20, 54);
        if (tiles.Count == 0) c.Text("No more detail from this source", row, 12, Col.White.A(0.45f * t), FontWeight.Medium, HAlign.Center);
        float gap = 6, tw2 = (row.W - gap * (tiles.Count - 1)) / Math.Max(1, tiles.Count);
        for (int i = 0; i < tiles.Count; i++)
        {
            var (k, v, meter, col) = tiles[i];
            var tb = new Box(row.X + i * (tw2 + gap), row.Y, tw2, row.H);
            c.Fill(tb, Col.White.A(0.05f * t), 6);
            c.Text(k, new Box(tb.X + 10, tb.Y + 7, tb.W - 16, 14), 10.5f, Col.White.A(0.5f * t), FontWeight.SemiBold);
            c.Text(v, new Box(tb.X + 10, tb.Y + 21, tb.W - 16, 20), 13.5f, Col.White.A(0.95f * t), FontWeight.SemiBold);
            if (!double.IsNaN(meter))
            {
                var m = new Box(tb.X + 10, tb.Bottom - 9, tb.W - 20, 3);
                c.Fill(m, Col.White.A(0.1f * t), 1.5f);
                float fw = (float)Math.Clamp(meter, 0, 1) * m.W;
                if (fw > 0.5f) c.Fill(new Box(m.X, m.Y, Math.Max(3, fw), m.H), col.A(0.9f * t), 1.5f);
            }
        }
        c.Pop();
    }
    internal int WxDetailForTest => wxDetail;
    int wxShown = -1, wxFrom;   // the hour or day the detail drew last, and which way it was stepped to

    static string Compare(double d, string than)
    {
        int r = (int)Math.Round(d);
        return r == 0 ? $"About the same as {than}" : $"{Math.Abs(r)}° {(r > 0 ? "warmer" : "cooler")} than {than}";
    }
    internal static string UvWord(double uv) => uv < 3 ? "Low" : uv < 6 ? "Moderate" : uv < 8 ? "High" : uv < 11 ? "Very high" : "Extreme";
    static Color4 UvColor(double uv) => uv < 3 ? Col.Hex(0x34c759) : uv < 6 ? Col.Hex(0xffd60a) : uv < 8 ? Col.Hex(0xff9f0a) : uv < 11 ? Col.Hex(0xff3b30) : Col.Hex(0xbf5af2);

    /// <summary>
    /// Up to seven hours (or days) around the open one as a temperature line, days with their lows as a dimmer line
    /// under the highs. Each point shows its temperature above and its time below; the open one is marked, and a
    /// click on any other opens it.
    /// </summary>
    void WeatherCurve(Canvas c, Ux ux, List<Forecast> list, int idx, Box g, float t, Action<int> go)
    {
        int n = Math.Min(7, list.Count);
        if (n < 2) return;
        int start = Math.Clamp(idx - n / 2, 0, list.Count - n);
        var pts = list.Skip(start).Take(n).ToList();
        bool lows = wxDays && pts.All(p => !double.IsNaN(p.Low));
        double lo = pts.Min(p => lows ? p.Low : p.Temp), hi = pts.Max(p => p.Temp);
        if (hi - lo < 4) { double mid = (hi + lo) / 2; lo = mid - 2; hi = mid + 2; }   // a flat day stays flat-looking
        float top = g.Y + 14, bot = g.Bottom - 16;
        float step = g.W / n;
        float X(int i) => g.X + step * (i + 0.5f);
        float Y(double v) => bot - (bot - top) * (float)((v - lo) / (hi - lo));
        var accent = Paint.Accent(isl);
        using var fill = c.Linear(new System.Numerics.Vector2(0, top), new System.Numerics.Vector2(0, bot + 8), (0, accent.A(0.32f * t)), (1, accent.A(0)));
        for (int i = 1; i < n; i++)
        {
            float xa = X(i - 1), xb = X(i), ya = Y(pts[i - 1].Temp), yb = Y(pts[i].Temp);
            c.Fill(new Box(xa, Math.Min(ya, yb), xb - xa + 0.6f, bot + 8 - Math.Min(ya, yb)), fill);
            c.Line(xa, ya, xb, yb, accent.A(0.9f * t), 2, c.RoundCap);
            if (lows) c.Line(xa, Y(pts[i - 1].Low), xb, Y(pts[i].Low), Col.White.A(0.3f * t), 1.5f, c.RoundCap);
        }
        for (int i = 0; i < n; i++)
        {
            int k = start + i; bool sel = k == idx;
            float x = X(i), y = Y(pts[i].Temp);
            var col = new Box(x - step / 2, g.Y, step, g.H + 4);
            if (!sel) { int kk = k; ux.Add("wx:pt:" + k, col, () => go(kk), 8).Tooltip = null; }
            float h = sel ? 0 : ux.HoverT("wx:pt:" + k);
            if (sel) c.Fill(col.Inset(3, 0), Col.White.A(0.06f * t), 8);
            else if (h > 0.01f) c.Fill(col.Inset(3, 0), Col.White.A(0.04f * h * t), 8);
            c.Circle(x, y, sel ? 4.5f : 2.5f, (sel ? Col.White : accent).A(t));
            if (lows) c.Circle(x, Y(pts[i].Low), 2, Col.White.A(0.45f * t));
            c.Text($"{pts[i].Temp:0}°", Box.Centered(x, y - 12, step, 14), 10.5f, Col.White.A((sel ? 0.95f : 0.55f) * t), FontWeight.SemiBold, HAlign.Center);
            string lbl = wxDays ? (k == 0 ? "Today" : pts[i].At.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture)) : (k == 0 ? "Now" : pts[i].Label);
            c.Text(lbl, Box.Centered(x, g.Bottom - 4, step, 14), 10.5f, Col.White.A((sel ? 0.92f : 0.45f) * t), FontWeight.SemiBold, HAlign.Center);
        }
    }

    // ==== Notes ============================================================
    /// <summary>Notes just added here, still coming in.</summary>
    readonly HashSet<long> notesIn = new();
    void Arrives(Note n)
    {
        scroll["notes"] = 0;   // it's at the top: seen, however far down the list was
        if (isl.Ux.ReduceMotion) return;
        notesIn.Add(n.Created.Ticks);
        isl.Ux.AnimFrom("note:" + n.Created.Ticks + ":in", 0, 1, SpringSpec.Smooth);
    }
    void Notes(Canvas c, Ux ux, Box p, float t)
    {
        var notes = isl.Svc?.Notes;
        if (notes == null) return;
        float nshake = ux.Anim("notes:shake", 0, SpringSpec.Wobbly) * 6;
        var field = new Box(p.X + nshake, p.Y, p.W, 36);
        float fh = ux.HoverT("notes:field");
        c.Fill(field, Col.White.A((noteFocused ? 0.13f : 0.08f + 0.04f * fh) * t), 12);
        if (noteFocused) c.Stroke(field, Paint.Accent(isl).A(0.6f * t), 12, 1.2f);
        c.Icon(Glyph.Add, field.X + 18, field.CY, 13, Col.White.A(0.6f * t));
        var tb = new Box(field.X + 34, field.Y, field.W - 34 - 40, field.H);
        noteBox.Draw(c, tb, 13, noteFocused, isl.Clock.Now, Paint.Accent(isl));
        void Focus() { noteFocused = true; isl.TakeKeyboard(); noteBox.Touch(isl.Clock.Now); }
        ux.Add("notes:field", field, Focus, 12, CursorKind.IBeam);
        // the clock at the field's end: quick times for a reminder, for when typing one out is more than wanted
        if (noteBox.Text.Length == 0 && noteWhen == null) noteAsNote = false;   // emptied: the next one is read afresh
        var pending = NotePending();
        if (pending == null || noteTimes || isl.Clock.Now - noteBadAt < 3) ux.Forget("notes:chip");
        float timesT = ux.Anim("notes:times", noteTimes ? 1 : 0, SpringSpec.Snappy);
        ux.IconButton("notes:when", field.Right - 20, field.CY, 30, Glyph.Clock, () => { noteTimes = !noteTimes; if (noteBox.Text.Length > 0) Focus(); isl.Host.RequestFrame(); },
            noteTimes || noteWhen != null ? Paint.Accent(isl) : null, 13, tooltip: "Remind me at a time");
        int done = notes.Items.Count(n => n.Done);
        bool noTime = isl.Clock.Now - noteBadAt < 3;
        var under = new Box(p.X, p.Y + 42, p.W, 22);
        if (noTime) c.Text(noteWhen != null ? "Type what to be reminded of" : "Add when: at 5, in 20 min, tomorrow, every day at 8am", new Box(p.X + 4, p.Y + 44, p.W - 100, 16), 11, Col.Hex(0xff6b5a).A(t), FontWeight.SemiBold);
        else if (timesT > 0.02f && noteTimes) NoteTimes(c, ux, under, timesT * t, Focus);
        else if (pending != null) NoteChip(c, ux, under, pending, t);
        else c.Text(notes.Items.Count == 0 ? "" : $"{done}/{notes.Items.Count} done", new Box(p.X + 4, p.Y + 44, 200, 16), 11, Col.White.A(0.45f * t), FontWeight.SemiBold);
        if (done > 0 && !noteTimes) ux.Pill("notes:clear", new Box(p.Right - 92, p.Y + 42, 92, 22), "Clear done", () => { var gone = notes.Items.Where(n => n.Done).Select(n => "note:" + n.Created.Ticks).ToHashSet(); ux.Dust.Blow(gone.Contains); notes.ClearDone(); }, Col.White, '\0', false, 11);
        var list = new Box(p.X, p.Y + 70, p.W, p.H - 70);
        float sc = Scrolled(ux, "notes", notes.Items.Count * 38, list.H);
        var notesScroll = ux.Add("notes:scroll", list, null, 0, CursorKind.Arrow); notesScroll.ScrollPx = 40; notesScroll.Wheel = (d, h) => { scroll["notes"] = Math.Clamp(scroll.GetValueOrDefault("notes") - d / 120f * 40, 0, Math.Max(0, notes.Items.Count * 38 - list.H)); isl.Host.RequestFrame(); };
        if (notes.Items.Count == 0) { c.Text("Nothing here yet. Type above and press Enter.", list.Inset(0, 30), 12, Col.White.A(0.4f * t * cleared), FontWeight.Normal, HAlign.Center, VAlign.Top); return; }
        Bar(c, ux, "notes", list, sc, notes.Items.Count * 38, t);
        if (Paint.Scrolls(notes.Items.Count * 38, list.H)) list = new Box(list.X, list.Y, list.W - Paint.ScrollLane, list.H);
        c.FadeScroll(list, sc, notes.Items.Count * 38 - list.H);
        float room = 0;   // what the notes coming in above haven't taken up yet
        for (int i = 0; i < notes.Items.Count; i++)
        {
            var n = notes.Items[i]; float at = i * 38;
            // a new one fades in as a whole where it belongs, coming down a little from the box, as the others make
            // room (its words alone used to wobble sideways, and the others jumped down in one frame)
            float come = notesIn.Contains(n.Created.Ticks) ? ux.Anim("note:" + n.Created.Ticks + ":in", 1, SpringSpec.Smooth) : 1;
            if (come >= 0.999f) notesIn.Remove(n.Created.Ticks);
            var row = new Box(list.X, list.Y - sc + at + ux.Dust.Under("notes", at) - room - (1 - come) * 10, list.W, 34);
            room += (1 - come) * 38;
            if (row.Bottom < list.Y || row.Y > list.Bottom) continue;
            string rid = "note:" + n.Created.Ticks;
            ux.Dust.Row(rid, row, list, () =>
            {
                float h = ux.HoverT(rid);
                if (come < 0.999f) c.Push(null, Math.Clamp((come - 0.3f) / 0.7f, 0, 1));
                if (h > 0.01f) c.Fill(row, Col.White.A(0.06f * h * t), 10);
                var check = Box.Centered(row.X + 16, row.CY, 18, 18);
                float dt = ux.Anim(rid + ":done", n.Done ? 1 : 0, SpringSpec.Press);
                c.Stroke(check, Col.White.A((0.5f - 0.5f * dt) * t), 9, 1.5f);
                c.Fill(check.Scale(dt), Paint.Accent(isl).A(t), 9);
                // the mark draws itself a beat after the box fills (and unwinds when cleared)
                float tick = ux.Anim(rid + ":tick", n.Done ? 1 : 0, SpringSpec.Content);
                c.DrawnCheck(check.CX, check.CY, 14, (tick - 0.2f) / 0.8f, Col.InkOn(Paint.Accent(isl)).A(t), 2.2f);
                var nn = n;
                // the whole row, up to its right end where the age and the delete button sit: entering from there
                // found nothing (the button only comes in once the note is hovered)
                ux.Add(rid, row, () => notes.Toggle(nn), 10).Tooltip = On("Added", nn.Created, DateTime.Now, isl.Cfg.Use24Hour);
                // how long ago it was added, like the other lists; it gives way to the delete button on hover. A
                // reminder shows when it's due instead (orange once it's past), with a bell; done, it keeps it, quieter,
                // so it still reads as a reminder among the notes
                float textW = row.W - 80;
                if (n.Due is DateTime due)
                {
                    string when = Reminders.When(due, n.Repeat, isl.Clock.Wall, isl.Cfg.Use24Hour);
                    bool past = due <= isl.Clock.Wall && !n.Done;
                    // a few pixels over the measured width: laid out in exactly that much, the text rounds a hair
                    // wider and loses its end to an ellipsis ("Sat 9:00 A…")
                    float ww = MathF.Ceiling(c.Measure(when, 11, FontWeight.SemiBold).w) + 4;
                    float right = row.Right - 36 * (ux.TouchMode ? 1 : h) - 10;   // clear of the remove button when that's up
                    var wc = (past ? Col.Hex(0xff9f0a) : Col.White).A((past ? 0.95f : 0.55f - 0.17f * dt) * t);
                    c.Text(when, new Box(right - ww, row.Y, ww, row.H), 11, wc, FontWeight.SemiBold, HAlign.Right);
                    c.Icon(Glyph.Bell, right - ww - 10, row.CY, 10, wc);
                    textW = right - ww - 22 - (row.X + 34);
                    ux.Find(rid)!.Tooltip = (n.Done ? "Done; was due " : n.Repeat != "" ? "Repeats; next " : "Due ") + On("", due, isl.Clock.Wall, isl.Cfg.Use24Hour).TrimStart();
                }
                else if (!ux.TouchMode && h < 0.95f)
                    c.Text(Ago(n.Created, DateTime.Now), new Box(row.Right - 44, row.Y, 34, row.H), 11, Col.White.A(0.4f * (1 - h) * t), FontWeight.SemiBold, HAlign.Right);
                c.Text(n.Text, new Box(row.X + 34, row.Y, textW, row.H), 13, Col.White.A((n.Done ? 0.4f : 0.92f) * t), FontWeight.Normal);
                if (n.Done) c.Line(row.X + 34, row.CY + 1, row.X + 34 + Math.Min(textW, c.Measure(n.Text, 13).w) * dt, row.CY + 1, Col.White.A(0.4f * t), 1.2f);
                if (h > 0.05f || ux.TouchMode) ux.IconButton(rid + ":del", row.Right - 18, row.CY, 26, Glyph.Delete, () => { ux.Dust.Blow(rid); notes.Remove(nn); }, null, 11);
                if (come < 0.999f) c.Pop();
            }, "notes", at, 38);
        }
        c.Unfade();
    }

    /// <summary>The quick times under the field: soon, in an hour, this evening, tomorrow morning. Picking one sets
    /// the time and puts the cursor in the field for what to be reminded of.</summary>
    void NoteTimes(Canvas c, Ux ux, Box row, float t, Action focus)
    {
        var now = isl.Clock.Wall;
        var picks = new List<(string label, DateTime at)> { ("In 20 min", now.AddMinutes(20)), ("In 1 hour", now.AddHours(1)) };
        // this evening while there's some of it left: 6 PM, or 9 PM once 6 is near
        var evening = now.Date.AddHours(now.Hour < 17 ? 18 : 21);
        if (evening - now > TimeSpan.FromMinutes(45)) picks.Add(("Today " + Reminders.When(evening, "", now, isl.Cfg.Use24Hour), evening));
        var morning = now.Date.AddDays(1).AddHours(9);
        picks.Add((Reminders.When(morning, "", now, isl.Cfg.Use24Hour), morning));
        float x = row.X;
        foreach (var (label, at) in picks)
        {
            float w = c.Measure(label, 11.5f, FontWeight.SemiBold).w + 26;
            var when = at;
            c.Push(null, t);
            ux.Pill("notes:at:" + label, new Box(x, row.Y, w, row.H), label, () => { noteWhen = when; noteTimes = false; noteAsNote = false; noteBadAt = -10; focus(); }, Col.White, '\0', false, 11.5f);
            c.Pop();
            x += w + 6;
        }
    }

    /// <summary>What Enter will add, said before it's added: "Reminder · Today 8:00 PM", with an x to keep it a plain
    /// note (or drop the picked time).</summary>
    void NoteChip(Canvas c, Ux ux, Box row, ReminderAsk r, float t)
    {
        var now = isl.Clock.Wall;
        string when = Reminders.When(r.Due, r.Repeat, now, isl.Cfg.Use24Hour);
        if (r.Repeat == "" && r.Due.Date == now.Date) when = "Today " + when;
        string label = "Reminder \u00b7 " + when;
        float lw = c.Measure(label, 11.5f, FontWeight.SemiBold).w;
        var accent = Paint.Accent(isl);
        // it comes in from 0.97 as it's read, and goes when what's typed stops sounding like one
        float show = ux.AnimFrom("notes:chip", 0, 1, SpringSpec.Snappy);
        var chip = new Box(row.X, row.Y, 26 + lw + 30, row.H);
        var oldT = c.Transform;
        c.Transform = System.Numerics.Matrix3x2.CreateScale(0.97f + 0.03f * show, 0.97f + 0.03f * show, new System.Numerics.Vector2(chip.X, chip.CY)) * oldT;
        c.Push(null, Math.Clamp(show, 0, 1));
        c.Fill(chip, accent.A(0.18f * t), row.H / 2);
        c.Icon(Glyph.Bell, chip.X + 14, chip.CY, 11, accent.A(t));
        c.Text(label, new Box(chip.X + 26, chip.Y, lw + 2, chip.H), 11.5f, Col.White.A(0.92f * t), FontWeight.SemiBold);
        ux.IconButton("notes:chip:off", chip.Right - 13, chip.CY, 20, Glyph.Close, () =>
        {
            if (noteWhen != null) noteWhen = null; else noteAsNote = true;
            noteFocused = true; isl.TakeKeyboard();   // back to typing: the x is part of the box
            isl.Host.RequestFrame();
        }, null, 9, tooltip: noteWhen != null ? "Drop the time" : "Keep it a plain to-do");
        c.Pop();
        c.Transform = oldT;
    }

    // ==== Shelf: your own storage =========================================
    string shelfFlash; double shelfFlashAt; string shelfFlashId;
    ShelfItem keptItem; double keptAt;

    /// <summary>Shows the Shelf scrolled to <paramref name="it"/>, marked for a moment.</summary>
    public void ShowKept(ShelfItem it)
    {
        JustKept(it);
        int i = isl.Svc?.Shelf?.Items.IndexOf(it) ?? -1;
        scroll["shelf"] = i < 0 ? 0 : (i / ShelfCols) * ShelfRowH;
    }
    /// <summary>Rings it for a moment, so the eye finds what was just dropped (or was already there).</summary>
    internal void JustKept(ShelfItem it) { keptItem = it; keptAt = isl.Clock.Now; }

    // several at once: Ctrl+click or Shift+click with a mouse, a press and hold with a finger, then a click each
    readonly HashSet<ShelfItem> shelfSel = new();
    ShelfItem shelfAnchor;
    internal IReadOnlyCollection<ShelfItem> ShelfPicked => shelfSel;
    internal void CancelPickForTest() => shelfSel.Clear();
    /// <summary>Whether a modifier key is down (tests hold their own).</summary>
    internal static Func<int, bool> KeyHeld = vk => Native.Win32.GetKeyState(vk) < 0;

    /// <summary>The open tab is one Ctrl+V does something on.</summary>
    internal bool TakesPaste => prompt == null && CurrentId switch { "shelf" => isl.Svc?.Shelf != null, "convert" or "downloads" => isl.Svc?.Downloads != null, _ => false };

    /// <summary>Ctrl+V on a tab: onto the shelf, into Convert, or into Downloads' link box.</summary>
    void PasteHere()
    {
        if (CurrentId == "shelf") PasteToShelf();
        else if (CurrentId == "convert") PasteToConvert();
        else if (ClipboardText()?.Trim() is { Length: > 0 } link) { linkFocused = true; isl.TakeKeyboard(); isl.Ux.FocusOn("link:field", false); linkBox.Set(link, true); linkBox.Touch(isl.Clock.Now); }
    }

    /// <summary>The keys a folder has: Ctrl+A, Ctrl+C, Delete, Ctrl+Z, and Escape lets go of what's picked before it closes the island.</summary>
    bool ShelfKey(int vk, bool ctrl)
    {
        if (isl.Svc?.Shelf is not { } shelf) return false;
        var picked = shelf.Items.Where(shelfSel.Contains).ToList();
        // nothing picked: Ctrl+C copies the one the keyboard is on
        if (picked.Count == 0 && ctrl && vk == 0x43) picked = shelf.Items.Where(it => TileId(it) == isl.Ux.Focused).ToList();
        switch (vk)
        {
            case 0x41 when ctrl && shelf.Items.Count > 0: foreach (var it in shelf.Items) shelfSel.Add(it); return true;
            case 0x43 when ctrl && picked.Count > 0: string said = CopyShelf(picked); foreach (var it in picked) Flash(TileId(it), said); shelfSel.Clear(); return true;
            case 0x2E when picked.Count > 0: OffShelf(picked); shelfSel.Clear(); return true;
            case 0x5A when ctrl && shelf.Gone.Count > 0: isl.Ux.Dust.Drop(); shelf.Undo(); return true;
            case 0x1B when picked.Count > 0: shelfSel.Clear(); return true;
        }
        return false;
    }

    void PickShelf(ShelfItem it, bool range = false)
    {
        var items = isl.Svc.Shelf.Items;
        if (range && shelfAnchor != null && items.IndexOf(shelfAnchor) is >= 0 and var from)
        {
            int to = items.IndexOf(it);
            for (int i = Math.Min(from, to); i <= Math.Max(from, to); i++) shelfSel.Add(items[i]);
        }
        else { if (!shelfSel.Remove(it)) shelfSel.Add(it); shelfAnchor = it; }
        isl.Host.RequestFrame();
    }

    void PressShelf(ShelfItem it, string id)
    {
        bool touch = isl.Ux.TouchMode;
        if (!touch && KeyHeld(0x10)) PickShelf(it, true);
        else if (shelfSel.Count > 0 || !touch && KeyHeld(0x11)) PickShelf(it);
        else Flash(id, isl.Svc.Shelf.Activate(it));
    }

    /// <summary>What a drag that starts on <paramref name="it"/> takes along: all that's picked, if it's one of them.</summary>
    void DragShelf(ShelfItem it)
    {
        isl.CloseMenu();   // held for its menu, then pulled: it's coming along instead
        var all = shelfSel.Contains(it) ? isl.Svc.Shelf.Items.Where(shelfSel.Contains).ToList() : new List<ShelfItem> { it };
        var files = all.Where(i => i.Kind is "file" or "image" && i.Exists).Select(i => i.Path).ToList();
        if (files.Count > 0) isl.Host.StartFileDrag(files);
        else if (all.Any(i => i.Kind is "text" or "link")) isl.Host.StartTextDrag(string.Join(Environment.NewLine, all.Where(i => i.Kind is "text" or "link").Select(i => i.Text)));
    }

    /// <summary>Several on the clipboard: files as files (they paste into a chat or a folder), notes and links as lines.</summary>
    string CopyShelf(List<ShelfItem> all)
    {
        var files = all.Where(i => i.Kind is "file" or "image" && i.Exists).Select(i => i.Path).ToList();
        if (files.Count > 0) return CopyFiles(files) ? "Copied" : "Can't copy it";
        string text = string.Join(Environment.NewLine, all.Where(i => i.Kind is "text" or "link").Select(i => i.Text));
        if (text.Length == 0) return "Can't copy it";
        return CopyWords(text) ? "Copied" : "Can't copy it";
    }
    internal static Func<IReadOnlyList<string>, bool> CopyFiles = Native.Win32.SetClipboardFiles;
    internal static Func<string, bool> CopyWords = Native.Win32.SetClipboardText;

    /// <summary>
    /// The line over the tiles. Usually how many there are, and three quiet buttons. With some picked, what can be done
    /// with them, in words. After something was removed, the way back.
    /// </summary>
    void ShelfHeader(Canvas c, Ux ux, Box p, float t, bool convertible)
    {
        var shelf = isl.Svc.Shelf;
        int n = shelf.Items.Count;
        shelfSel.RemoveWhere(i => !shelf.Items.Contains(i));
        var picked = shelf.Items.Where(shelfSel.Contains).ToList();
        string says = picked.Count > 0 ? $"{picked.Count} selected" : shelf.Gone.Count > 0 ? shelf.Gone.Count == 1 ? $"Removed {Short(shelf.Gone[0])}" : $"Removed {shelf.Gone.Count} items" : n == 0 ? "" : n == 1 ? "1 item" : $"{n} items";
        ux.SwapText("shelf:says", says, new Box(p.X + 2, p.Y + (picked.Count > 0 || shelf.Gone.Count > 0 ? 1 : -2), 200, 16), 11, Col.White.A(0.45f * t), FontWeight.SemiBold, HAlign.Left);
        float bar = ux.Anim("shelf:picked", picked.Count > 0 ? 1 : 0, SpringSpec.Snappy);
        if (picked.Count > 0)
        {
            float x = p.Right, gap = ux.TouchMode ? 10 : 6;
            void Act(string id, string word, Action run, Color4? tint = null)
            {
                float w = ux.PillWidth(word, false, 11.5f);
                x -= w;
                c.Push(null, bar); ux.Pill("shelf:sel:" + id, new Box(x, p.Y - 4 + 4 * (1 - bar), w, 26), word, run, tint ?? Col.White, '\0', false, 11.5f); c.Pop();
                x -= gap;
            }
            void Done() { shelfSel.Clear(); isl.Host.RequestFrame(); }
            // the two that are wanted most in words; take off the shelf, and leave, as icons
            void Icon(string id, char g, Action run, string tip) { c.Push(null, bar); ux.IconButton("shelf:sel:" + id, x - 13, p.Y + 9, 26, g, run, null, 11, tooltip: tip); c.Pop(); x -= ux.Apart(30); }
            Icon("done", Glyph.Close, Done, "Done");
            Icon("remove", Glyph.Delete, () => { OffShelf(picked); Done(); }, picked.Count > 1 ? "Remove them from the shelf" : "Remove it from the shelf");
            x -= 4;
            Act("copy", "Copy", () => { string said = CopyShelf(picked); foreach (var i in picked) Flash(TileId(i), said); Done(); });
            var files = picked.Where(i => i.Kind is "file" or "image" && i.Exists).Select(i => i.Path).ToList();
            if (convertible && files.Count > 0) Act("conv", files.Count > 1 ? "Convert or ZIP" : "Convert", () => { Done(); isl.ShowConvert(files); });
            return;
        }
        if (shelf.Gone.Count > 0)
        {
            float tw = Math.Min(200, c.Measure(says, 11, FontWeight.SemiBold).w) + 12;
            ux.Pill("shelf:undo", new Box(p.X + 2 + tw, p.Y - 4, ux.PillWidth("Undo", false, 11.5f), 26), "Undo", () => { ux.Dust.Drop(); shelf.Undo(); isl.Host.RequestFrame(); }, Paint.Accent(isl), '\0', false, 11.5f);
        }
        if (n == 0) return;
        float hx = p.Right - 12, step = ux.Apart(30);
        More(ux, "shelf:more", hx, p.Y + 6, () => new List<MenuItem>
        {
            new("Paste onto the shelf", Glyph.Clipboard, PasteToShelf),
            new("Select everything", '\uE762', () => { foreach (var i in shelf.Items) shelfSel.Add(i); }),
            new("Clear the shelf", Glyph.Delete, () => OffShelf(shelf.Items.ToList()), true),
        });
        ux.IconButton("shelf:capture", hx - step, p.Y + 6, 26, Recording ? Glyph.Stop : '\uE722', Capture, null, 11, tooltip: Recording ? "Stop recording" : "Capture the screen");
    }

    /// <summary>The "..." button: what else can be done, in a menu.</summary>
    void More(Ux ux, string id, float cx, float cy, Func<List<MenuItem>> items, Color4? accent = null, Func<string> note = null) =>
        ux.IconButton(id, cx, cy, 26, Glyph.More, () => isl.OpenMenu(id, Box.Centered(cx, cy, 26, 26), items(), note?.Invoke()), accent ?? (isl.MenuFor == id ? Col.White : null), 12, tooltip: isl.MenuFor == id ? null : "More");

    /// <summary>What can be done with something on the shelf besides opening it and dragging it out.</summary>
    List<MenuItem> ShelfMenu(ShelfItem it, string id)
    {
        var shelf = isl.Svc.Shelf; var m = new List<MenuItem>();
        bool file = it.Kind is "file" or "image" && it.Exists;
        // anything kept as a file can be converted, made smaller, or at least zipped
        if (file && isl.Cfg.Downloads && isl.Svc?.Downloads != null) m.Add(new("Convert or compress", Glyph.Convert, () => isl.ShowConvert(new[] { it.Path })));
        if (file && IsPicture(it)) m.Add(new("Copy the text in it", '\uE8D2', () => CopyText(it, id)));
        if (Readable(it)) m.Add(new("Read in the teleprompter", '\uE736', () => StartPrompter(it.Kind == "text" ? it.Text : ReadScript(it.Path))));
        m.Add(new("Copy", Glyph.Copy, () => Flash(id, CopyShelf(new() { it }))));
        if (it.Kind is "file" or "image") m.Add(new("Show in folder", Glyph.Folder, () => shelf.Secondary(it)));
        if (shelf.Items.Count > 1) m.Add(new("Select", '\uE762', () => PickShelf(it)));
        if (isl.Ux.TouchMode && ShelfCovered(it)) m.Add(new("Show it", Glyph.Eye, () => ShowCovered(id)));
        m.Add(new("Remove", Glyph.Delete, () => OffShelf(new() { it }), true));
        return m;
    }
    static string Short(ShelfItem i) => i.Kind switch { "text" => "a note", "link" => "a link", "image" => "a picture", _ => i.Name.Length > 24 ? App.Alerts.Cut(i.Name, 23) + "…" : i.Name };
    static string TileId(ShelfItem it) => it.TileId;
    void OffShelf(List<ShelfItem> which)
    {
        var ids = which.Select(TileId).ToHashSet();
        isl.Ux.Dust.Blow(ids.Contains);
        isl.Svc.Shelf.Remove(which);
    }

    // ---- passwords and keys, covered until they're rested on ----
    bool ShelfCovered(ShelfItem it) => isl.Cfg.BlurSensitive && (it.Kind is "text" or "link") && Services.Sensitive.Is(it.Text);
    string shownCovered; double shownCoveredAt;
    /// <summary>A finger can't rest on something: its menu shows it, for a few seconds.</summary>
    void ShowCovered(string id) { shownCovered = id; shownCoveredAt = isl.Clock.Now; isl.Host.RequestFrame(); }
    bool ShownNow(string id)
    {
        if (shownCovered != id) return false;
        if (isl.Clock.Now - shownCoveredAt > 6) { shownCovered = null; return false; }
        isl.Host.RequestFrame();
        return true;
    }
    /// <summary>Text, or a text file, can be read out in the teleprompter.</summary>
    static bool Readable(ShelfItem i) => i.Kind == "text" ? i.Text.Contains(' ') : i.Kind == "file" && IsScriptFile(i.Path) && i.Exists;

    /// <summary>How long it has been on the shelf, as short as fits in an item's corner: "now", "5m", "3h", "3d",
    /// "2w", "4mo", "1y".</summary>
    internal static string Ago(DateTime then, DateTime now)
    {
        var d = now - then;
        if (d.TotalMinutes < 1) return "now";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes}m";
        if (d.TotalDays < 1) return $"{(int)d.TotalHours}h";
        if (d.TotalDays < 7) return $"{(int)d.TotalDays}d";
        if (d.TotalDays < 30) return $"{(int)(d.TotalDays / 7)}w";
        if (d.TotalDays < 365) return $"{Math.Max(1, (int)(d.TotalDays / 30.44))}mo";
        return $"{(int)(d.TotalDays / 365.25)}y";
    }

    /// <summary>
    /// A shelf item's hover: what it is in a line (its kind, size, a picture's dimensions, a text's length, a link's
    /// site), then when it was added.
    /// </summary>
    internal static string Details(ShelfItem it, DateTime now, bool use24)
    {
        string what;
        switch (it.Kind)
        {
            case "text":
            {
                int lines = it.Lines;
                what = $"Note · {it.Text.Length:N0} characters" + (lines > 1 ? $" · {lines} lines" : "");
                break;
            }
            case "link":
                what = Uri.TryCreate(it.Text, UriKind.Absolute, out var u) ? $"Link · {u.Host.Replace("www.", "")}" : "Link";
                break;
            case "image":
            {
                var (w, h) = PngSize(it.Path);
                what = "Picture" + (w > 0 ? $" · {w} × {h}" : "") + (FileFacts.Of(it.Path) is { Exists: true, Size: >= 0 } pf ? $" · {Size(pf.Size)}" : "");
                break;
            }
            default:
                var ff = FileFacts.Of(it.Path);
                if (ff.Folder) what = $"{it.Name}\nFolder";
                else if (!ff.Exists) what = $"{it.Name}\nMoved or deleted";
                else
                {
                    string ext = Path.GetExtension(it.Path).TrimStart('.').ToUpperInvariant();
                    var (w, h) = Path.GetExtension(it.Path).Equals(".png", StringComparison.OrdinalIgnoreCase) ? PngSize(it.Path) : (0, 0);
                    what = $"{it.Name}\n{KindOf(ext)}" + (w > 0 ? $" · {w} × {h}" : "") + (ff.Size >= 0 ? $" · {Size(ff.Size)}" : "");
                }
                break;
        }
        return what + "\n" + AddedOn(it.Added, now, use24);
    }

    static string KindOf(string ext) => ext switch
    {
        "" => "File",
        "MP4" or "MKV" or "MOV" or "WEBM" or "AVI" or "M4V" => ext + " video",
        "MP3" or "M4A" or "WAV" or "FLAC" or "OGG" or "OPUS" or "AAC" => ext + " audio",
        "PNG" or "JPG" or "JPEG" or "GIF" or "WEBP" or "BMP" or "HEIC" => ext + " picture",
        "PDF" or "DOC" or "DOCX" or "TXT" or "MD" or "RTF" => ext + " document",
        "ZIP" or "7Z" or "RAR" => ext + " archive",
        "EXE" or "MSI" or "MSIX" => ext + " installer",
        _ => ext + " file",
    };

    /// <summary>A PNG's width and height from its header (the shelf's pictures and screenshots are PNGs); 0 when
    /// it isn't one or can't be read.</summary>
    static (int w, int h) PngSize(string path)
    {
        // read once: tiles ask on every frame, and a stored picture doesn't change
        if (pngSizes.TryGetValue(path, out var known)) return known;
        if (pngSizes.Count > 300) pngSizes.Clear();
        return pngSizes[path] = ReadPngSize(path);
    }
    static readonly Dictionary<string, (int w, int h)> pngSizes = new(StringComparer.OrdinalIgnoreCase);
    static (int w, int h) ReadPngSize(string path)
    {
        try
        {
            using var f = File.OpenRead(path);
            Span<byte> b = stackalloc byte[24];
            if (f.Read(b) < 24 || b[0] != 0x89 || b[1] != (byte)'P') return (0, 0);
            return (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(b[16..]), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(b[20..]));
        }
        catch { return (0, 0); }
    }

    /// <summary>When it was added, in full, for the hover: "Added today at 2:31 PM", "Added yesterday at 9:05 AM",
    /// "Added Mon, Dec 1 at 4:12 PM", with the year once it isn't this year's.</summary>
    internal static string AddedOn(DateTime then, DateTime now, bool use24) => On("Added", then, now, use24);

    /// <summary>"<paramref name="what"/> today at 2:31 PM", "... yesterday at ...", "... Mon, Dec 1 at ..." (Mon 1 Dec where the day comes first).</summary>
    internal static string On(string what, DateTime then, DateTime now, bool use24)
    {
        var en = System.Globalization.CultureInfo.InvariantCulture;
        string time = then.ToString(use24 ? "HH:mm" : "h:mm tt", en);
        string day = then.Date == now.Date ? "today" : then.Date == now.Date.AddDays(-1) ? "yesterday"
            : Dates.WithWeekday(then, year: then.Year != now.Year);
        return $"{what} {day} at {time}";
    }
    void Flash(string id, string word) { if (word == null) return; shelfFlash = word; shelfFlashId = id; shelfFlashAt = isl.Clock.Now; }

    /// <summary>A tile's second line: what it is in a few words ("PNG · 1.2 MB", "Note · 42 words", a link's site).</summary>
    internal static string TileLine(ShelfItem it)
    {
        switch (it.Kind)
        {
            case "text":
            {
                int words = it.Words;
                return words == 1 ? "1 word" : $"{words:N0} words";
            }
            case "link": return Host(it.Text).Replace("www.", "");
            case "image":
            {
                var (w, h) = PngSize(it.Path);
                return w > 0 ? $"{w} × {h}" : "PNG";
            }
            default:
                var f = FileFacts.Of(it.Path);
                if (f.Folder) return "Folder";
                if (!f.Exists) return "Moved or deleted";
                string ext = Path.GetExtension(it.Path).TrimStart('.').ToUpperInvariant();
                return (ext.Length > 0 ? ext : "File") + (f.Size >= 0 ? " · " + Size(f.Size) : "");
        }
    }

    /// <summary>Keeps whatever is on the clipboard: copied files, a picture or screenshot, or text and links; an empty
    /// clipboard says so.</summary>
    void PasteToShelf()
    {
        var shelf = isl.Svc?.Shelf; if (shelf == null) return;
        var files = ClipboardFiles();
        if (files.Count > 0) { shelf.Add(files); return; }
        if (ClipboardHasPicture()) { CopiedPicture(png => { if (png == null) PictureTooBig(); else shelf.AddImage(png); }); return; }
        var tx = ClipboardText();
        if (!string.IsNullOrWhiteSpace(tx)) { shelf.AddText(tx); return; }
        isl.Alert(new Alert { Key = "shelf:empty", Kind = "info", Title = "Nothing to add", Subtitle = "The clipboard is empty", Glyph = Glyph.Clipboard, Accent = Col.Gray(0.6f), Seconds = 2.2, Sound = Services.Sounds.Notice });
    }

    /// <summary>
    /// The Shelf, Downloads and Convert tabs as tall as what they show (a row of tiles, a few jobs, the files about to
    /// be converted), so one item doesn't sit above a long empty space; null for the tabs with one height. The panel
    /// starts 78 below the island's top edge, so a tab's height is its content plus that.
    /// </summary>
    float? FitHeight(string id)
    {
        const float Top = 78;
        switch (id)
        {
            case "shelf":
            {
                int n = isl.Svc?.Shelf?.Items.Count ?? 0;
                if (n == 0) return 300;
                return Top + 26 + Math.Clamp((int)Math.Ceiling(n / (double)ShelfCols), 1, 2) * ShelfRowH - 8 + 4;
            }
            case "controls":
                return Top + ControlsHeight();
            case "downloads":
            {
                int n = isl.Svc?.Downloads?.Jobs.Count(j => !j.IsConversion) ?? 0;
                return n == 0 ? 270 : Top + 50 + 24 + Math.Clamp(n, 2, 4) * 50 - 6 + 4;
            }
            case "convert":
            {
                if (convShelf) return Top + 26 + Math.Clamp(ShelfFiles().Count, 1, 4) * 44 - 4 + 14 + 34;
                if (staged.Count > 0) return Top + 26 + Math.Min(StagedRows, staged.Count) * StagedRowH - 4 + 14 + 30 + 14 + 34;
                int n = isl.Svc?.Downloads?.Jobs.Count(j => j.IsConversion) ?? 0;
                return n == 0 ? 330 : Top + 48 + 14 + 24 + Math.Clamp(n, 2, 4) * 50 - 6 + 4;
            }
        }
        return null;
    }

    /// <summary>The Shelf's grid: four across, each tile a preview with its name and one line under it.</summary>
    const int ShelfCols = 4; const float ShelfRowH = 118;

    void Shelf(Canvas c, Ux ux, Box p, float t)
    {
        var shelf = isl.Svc?.Shelf;
        if (shelf == null) return;
        bool convertible = isl.Cfg.Downloads && isl.Svc?.Downloads != null;
        if (shelf.Items.Count == 0)
        {
            p = new Box(p.X, p.Y, p.W, p.H - spare);
            var msg = new Box(p.X, p.Y, p.W, p.H - 46);
            Empty(c, msg, Glyph.Folder, isl.DragHover ? "Drop to keep it here" : "Your shelf is empty",
                "Drag files, text, links or pictures onto the island to keep them here while you work. They stay until you remove them.", t);
            string capLabel = Recording ? "Stop recording" : "Capture the screen";
            float pw = ux.PillWidth("Paste", true), cw0 = ux.PillWidth(capLabel, true);
            float x0 = p.CX - (pw + 8 + cw0) / 2;
            Appears(c, () =>
            {
                ux.Pill("shelf:paste", new Box(x0, p.Bottom - 37, pw, 30), "Paste", PasteToShelf, Col.White, Glyph.Clipboard);
                ux.Pill("shelf:capture", new Box(x0 + pw + 8, p.Bottom - 37, cw0, 30), capLabel, Capture, Col.White, Recording ? Glyph.Stop : '');
            });
            ux.Find("shelf:paste").Tooltip = "Add what's on the clipboard";
            ShelfHeader(c, ux, p, t, convertible);
            ShelfDrop(c, ux, p, t, convertible);
            return;
        }
        int n = shelf.Items.Count;
        ShelfHeader(c, ux, p, t, convertible);

        var grid = new Box(p.X, p.Y + 26, p.W, p.H - 26);
        float shelfH = (float)Math.Ceiling(n / (double)ShelfCols) * ShelfRowH - 8;
        float sc = Scrolled(ux, "shelf", shelfH, grid.H);
        Bar(c, ux, "shelf", grid, sc, shelfH, t);
        if (Paint.Scrolls(shelfH, grid.H)) grid = new Box(grid.X, grid.Y, grid.W - Paint.ScrollLane, grid.H);
        float cw = (grid.W + 8) / ShelfCols;
        ux.Add("shelf:scroll", grid, null, 0, CursorKind.Arrow).Wheel = (d, h) => { scroll["shelf"] = Math.Clamp(scroll.GetValueOrDefault("shelf") - d / 120f * 50, 0, Math.Max(0, shelfH - grid.H)); isl.Host.RequestFrame(); };
        c.FadeScroll(grid, sc, shelfH - grid.H);
        for (int i = 0; i < n; i++)
        {
            var it = shelf.Items[i];
            string id = TileId(it);
            // where one was taken away the others glide up into its place
            var cell = new Box(grid.X + ux.Place(id + ":col", i % ShelfCols, SpringSpec.Smooth, 0.005) * cw, grid.Y + ux.Place(id + ":line", i / ShelfCols, SpringSpec.Smooth, 0.005) * ShelfRowH - sc, cw - 8, ShelfRowH - 8);
            if (cell.Bottom < grid.Y || cell.Y > grid.Bottom) continue;
            ux.Dust.Row(id, cell, grid, () => ShelfTile(c, ux, it, id, cell, t));
        }
        c.Unfade();
        ShelfDrop(c, ux, p, t, convertible);
    }

    void ShelfTile(Canvas c, Ux ux, ShelfItem it, string id, Box cell, float t)
    {
        float h = ux.HoverT(id), pr = ux.PressT(id);
        // a new item fades in from 97%: grown from far smaller, it looked cartoonish
        float appear = ux.AnimFrom(id + ":in", 0, 1, SpringSpec.Content);
        var cb = cell.Scale((0.97f + 0.03f * appear) * (1 - 0.03f * pr));
        if (appear < 0.999f) c.Push(null, appear);
        c.Fill(cb, Col.White.A((0.055f + 0.05f * h) * t), 14);
        // the preview fills the top, inset 6 (its corners 14 - 6 = 8); the name and a line under it
        var pv = new Box(cb.X + 6, cb.Y + 6, cb.W - 12, cb.H - 48);
        ShelfPreview(c, it, pv, h, t, id);
        float alive = it.Exists || it.Kind is "text" or "link" ? 1 : 0.45f;
        bool hidden = ShelfCovered(it);
        c.Text(it.Kind == "text" ? "Note" : it.Kind == "image" ? "Picture" : hidden ? "Link" : it.Name, new Box(cb.X + 9, cb.Bottom - 40, cb.W - 18, 17), 11.5f, Col.White.A(0.92f * alive * t), FontWeight.SemiBold);
        c.Text(TileLine(it), new Box(cb.X + 9, cb.Bottom - 23, cb.W - 18, 15), 10.5f, Col.White.A(0.5f * alive * t), FontWeight.Medium);
        if (keptItem == it)
        {
            // just kept from a notice: an accent ring that fades, so the eye lands on it
            double age = isl.Clock.Now - keptAt;
            if (age < 1.6)
            {
                float k = (float)Math.Min(1, (1.6 - age) / 0.5);
                c.Stroke(cb.Inset(1), Paint.Accent(isl).A(0.9f * k * t), 13, 2);
                isl.Host.RequestFrame();
            }
            else keptItem = null;
        }
        if (shelfFlashId == id && isl.Clock.Now - shelfFlashAt < 1.2)
        {
            c.Fill(cb, Col.Black.A(0.6f * t), 14);
            c.Text(shelfFlash, cb, 12, Col.Hex(0x34c759).A(t), FontWeight.SemiBold, HAlign.Center);
            isl.Host.RequestFrame();
        }
        if (appear < 0.999f) c.Pop();
        var ii = it; string iid = id;
        // picked: ringed in the accent, its check drawn in the corner; while picking, the others show an empty one
        float pick = ux.Anim(id + ":pick", shelfSel.Contains(it) ? 1 : 0, SpringSpec.Snappy);
        if (pick > 0.01f) { c.Fill(cb, Paint.Accent(isl).A(0.14f * pick * t), 14); c.Stroke(cb.Inset(0.8f), Paint.Accent(isl).A(0.9f * pick * t), 13.2f, 1.6f); }   // inside the tile: half of it fell outside the list, cut off along the first row and column
        if (pick > 0.01f || shelfSel.Count > 0)
        {
            float cx = pv.Right - 14, cy = pv.Y + 14;
            c.Circle(cx, cy, 11, Col.Black.A((it.Kind == "text" ? 0.8f : 0.45f) * t));
            c.Ring(cx, cy, 9, Col.White.A(0.55f * (1 - pick) * t), 1.4f);
            if (pick > 0.01f) { c.Circle(cx, cy, 9 * (0.8f + 0.2f * pick), Paint.Accent(isl).A(pick * t)); c.DrawnCheck(cx, cy, 10, pick, Col.InkOn(Paint.Accent(isl), t), 1.8f); }
        }
        var z = ux.Add(id, cb, () => PressShelf(ii, iid), 14);
        // everything else it can do is in its menu: the "..." on hover, or a finger held on it. While picking,
        // holding picks too
        string about = Details(ii, DateTime.Now, isl.Cfg.Use24Hour).Split('\n')[^1];
        void Menu() { if (shelfSel.Count > 0) PickShelf(ii); else isl.OpenMenuHere(iid, ShelfMenu(ii, iid), about); }
        z.Hold = Menu; z.Delete = () => OffShelf(new() { ii });
        // the tile says what it is; its whole name only when it's cut short
        if (it.Kind == "file" && c.Measure(it.Name, 11.5f, FontWeight.SemiBold).w > cb.W - 18) z.Tooltip = it.Name;
        z.Drag = (x, y, fin) =>
        {
            if (fin || !ii.Exists) return;
            ux.CancelPress();
            DragShelf(ii);
        };
        // (under a finger there's no hover, and a small button on a tile it means to open is in the way: it holds)
        if (h <= 0.4f && isl.MenuFor != id + ":more" || ux.TouchMode || shelfSel.Count > 0) return;
        More(ux, id + ":more", pv.Right - 14, pv.Y + 14, () => ShelfMenu(ii, iid), Col.Black, () => about);
    }

    static string FirstLine(string s)
    {
        s = s.Trim();
        int nl = s.IndexOf('\n');
        return (nl > 0 ? s[..nl] : s).Trim();
    }

    /// <summary>A tile's preview: a picture's own, a note's words, a link's site, a file's icon.</summary>
    void ShelfPreview(Canvas c, ShelfItem it, Box pv, float h, float t, string id)
    {
        c.Fill(pv, Col.White.A(0.05f * t), 8);
        switch (it.Kind)
        {
            case "text":
                // clear of the check in the corner while picking
                var words = pv.Inset(9, 7); if (shelfSel.Count > 0) words = new Box(words.X, words.Y, words.W - 20, words.H);
                void Words() => c.Text(it.Kind == "link" ? it.Text : it.Start, words, 10.5f, Col.White.A(0.78f * t), FontWeight.Normal, HAlign.Left, VAlign.Top, true);
                if (!ShelfCovered(it)) { Words(); break; }
                float rest = isl.Ux.Covered("cover:" + id, isl.Ux.Over(id), pv, Words, ShownNow(id));
                if (rest < 1) isl.Ux.CoverLock(pv.CX, pv.CY, rest, t);
                break;
            case "link" when ShelfCovered(it): goto case "text";
            case "link":
                c.Circle(pv.CX, pv.CY, 17, Col.Hex(0x64d2ff).A(0.16f * t));
                c.Icon(Glyph.Globe, pv.CX, pv.CY, 16, Col.Hex(0x64d2ff).A(t));
                break;
            default:
                if (IsPicture(it) && it.Exists && Paint.Small(c, it.Path) is { } img)
                {
                    // out of a little blur, as if it came into focus
                    float seen = isl.Ux.AnimFrom("shelfimg:" + it.Path, 0, 1, SpringSpec.Content);
                    if (seen < 0.99f) c.Blurred(4 * (1 - seen), () => c.Image(img, pv, 1, 8, smooth: true), seen * t);
                    else c.Image(img, pv, t, 8, smooth: true);
                    break;
                }
                var ic = it.Exists && !it.IsFolder ? AppIcon(c, it.Path, 34) : null;
                var ib = Box.Centered(pv.CX, pv.CY, 34, 34).Scale(1 + 0.06f * h);
                if (ic != null) c.Image(ic, h > 0.01f ? ib : c.OnPixels(ib), (it.Exists ? 1 : 0.35f) * t);
                else c.Icon(it.IsFolder ? Glyph.Folder : Glyph.File, ib.CX, ib.CY, 24, Col.White.A((it.Exists ? 0.7f : 0.3f) * t));
                break;
        }
    }

    /// <summary>
    /// While something is dragged over the Shelf: the whole tab takes it, and with files (and conversion on), a
    /// "Convert" side to drop them on instead, lit while the pointer is over it.
    /// </summary>
    void ShelfDrop(Canvas c, Ux ux, Box p, float t, bool convertible)
    {
        float drop = ux.Anim("shelf:drop", isl.DragHover ? 1 : 0, SpringSpec.Snappy);
        if (drop <= 0.01f) return;
        var accent = Paint.Accent(isl);
        var all = p.Inset(-6);
        if (!(convertible && isl.DragFiles))
        {
            c.Fill(all, accent.A(0.12f * drop * t), 18);
            c.Stroke(all, accent.A(0.7f * drop * t), 18, 1.6f);
            return;
        }
        c.Fill(all, Col.Black.A(0.97f * drop * t), 18);
        var (mx, my, _) = isl.Host.Cursor();
        var keep = new Box(all.X, all.Y, all.W * 0.58f - 5, all.H);
        var conv = new Box(keep.Right + 10, all.Y, all.Right - keep.Right - 10, all.H);
        convDropZone = conv; convDropDrawn = isl.Clock.Now;
        bool onConv = conv.Contains(mx, my);
        void Side(Box b, char g, string title, string sub, bool on, string key)
        {
            float k = ux.Anim("shelf:drop:" + key, on ? 1 : 0, SpringSpec.Snappy);
            c.Fill(b, accent.A((0.08f + 0.14f * k) * drop * t), 18);
            c.Stroke(b, accent.A((0.3f + 0.5f * k) * drop * t), 18, 1 + 0.6f * k);
            float s = 1 + 0.08f * k;
            c.Circle(b.CX, b.CY - 22, 22 * s, accent.A((0.2f + 0.15f * k) * drop * t));
            c.Icon(g, b.CX, b.CY - 22, 18 * s, Col.White.A(drop * t));
            c.Text(title, new Box(b.X, b.CY + 8, b.W, 20), 13.5f, Col.White.A((0.7f + 0.3f * k) * drop * t), FontWeight.SemiBold, HAlign.Center);
            c.Text(sub, new Box(b.X + 12, b.CY + 28, b.W - 24, 18), 11, Col.White.A(0.5f * drop * t), FontWeight.Medium, HAlign.Center);
        }
        Side(keep, Glyph.Folder, "Keep on the shelf", "Here until you remove it", !onConv, "keep");
        Side(conv, Glyph.Convert, "Convert", "Format, size or ZIP", onConv, "conv");
        isl.Host.RequestFrame();
    }

    bool Recording => isl.Recording?.Invoke() == true;

    /// <summary>Opens capture mode (the island closes first, out of the way), or stops the recording that's going.</summary>
    void Capture()
    {
        if (Recording) { isl.StartCapture?.Invoke("record"); return; }
        isl.CloseToRest("capture");
        isl.StartCapture?.Invoke("screenshot");
    }

    static readonly string[] PictureTypes = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".jxr", ".ico", ".heic" };
    internal static bool IsPicture(ShelfItem i) => i.Kind == "image" || (i.Kind == "file" && PictureTypes.Contains(Path.GetExtension(i.Path).ToLowerInvariant()));

    /// <summary>Reads the text in a picture on the shelf and copies it, saying so on the item.</summary>
    void CopyText(ShelfItem i, string id)
    {
        Flash(id, "Reading…");
        Task.Run(() => TextRecognition.TryReadFileAsync(i.Path)).ContinueWith(t => Ui.Post(() =>
        {
            string text = t.Result;
            bool ok = string.IsNullOrEmpty(text) || CopyWords(text);
            Log.I("ocr", text == null ? "shelf picture: couldn't read" : $"shelf picture: {text.Length} chars");
            Flash(id, text == null ? "Can't read it" : text.Length == 0 ? "No text found" : ok ? "Text copied" : "Can't copy it");
            isl.Host.RequestFrame();
        }));
    }

    static string Host(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;

    // ==== Devices ==========================================================

    /// <summary>
    /// Whether the AirPods card shows: only while they're actually connected
    /// (radio on, a connected AirPods device). The last reading is kept, so a
    /// reading from earlier in the day used to keep the card up
    /// with stale percentages long after the buds went back in the case.
    /// Without the Bluetooth service, a reading under two minutes old will do.
    /// </summary>
    internal static bool AirPodsLive(AirPodsState s, BluetoothService bt, double now) =>
        s != null && (s.Left >= 0 || s.Right >= 0) &&
        (bt != null ? bt.RadioOn == true && bt.Devices.Any(d => d.IsAirPods && d.Connected) : now - s.UpdatedAt < 120);
    void Devices(Canvas c, Ux ux, Box p, float t)
    {
        var bt = isl.Svc?.Bluetooth; var pods = isl.Svc?.AirPods;
        float y = p.Y;
        var row = new Box(p.X, y, p.W, 36);
        c.Icon(Glyph.Bluetooth, row.X + 12, row.CY, 16, Col.White.A(t));
        c.Text("Bluetooth", new Box(row.X + 32, row.Y, 200, row.H), 14, Col.White.A(t), FontWeight.SemiBold);
        if (bt?.Available == true)
        {
            // 12 px from the settings button (it sat 47 px away, out on its own)
            ux.Switch("bt:radio", row.Right - 85, row.CY, bt.RadioOn == true, () => { if (!bt.Switching) _ = bt.SetRadio(bt.RadioOn != true); }, Col.Hex(0x0a84ff));
            // switching the radio takes a second or two; say it's happening. (This
            // once sat between the if above and its else, which then drew "No
            // radio" under the switch whenever it wasn't switching.)
            if (bt.Switching) Paint.Spinner(c, row.Right - 105, row.CY, 14, Col.White.A(0.75f), isl.Clock.Now, t);
        }
        else if (bt?.Enumerated == true) c.Text("Not available", new Box(row.Right - 165, row.Y, 120, row.H), 12, Col.White.A(0.5f * t), FontWeight.Medium, HAlign.Right);
        ux.IconButton("bt:settings", row.Right - 18, row.CY, 30, Glyph.Settings, () => Services.Shell.Open("ms-settings:bluetooth"), null, 13);
        y += 44;
        var s = pods?.State;
        if (AirPodsLive(s, bt, isl.Clock.Now))
        {
            var card = new Box(p.X, y, p.W, 96);
            c.Fill(card, Col.White.A(0.07f * t), 18);
            c.Icon(Glyph.Headphones, card.X + 30, card.CY - 10, 26, Col.White.A(t));
            c.Text(s.Name, new Box(card.X + 56, card.Y + 16, 220, 22), 15, Col.White.A(t), FontWeight.SemiBold);
            string ear = s.LeftInEar == true || s.RightInEar == true ? $"In ear: {(s.LeftInEar == true ? "L " : "")}{(s.RightInEar == true ? "R" : "")}" : s.LidOpen == true ? "Case open" : "In case";
            c.Text(ear, new Box(card.X + 56, card.Y + 38, 260, 18), 11.5f, Col.White.A(0.5f * t), FontWeight.Medium);
            float rx = card.Right - 34;
            foreach (var (lbl, pct, chg) in new[] { ("Case", s.Case, s.CaseCharging), ("R", s.Right, s.RightCharging), ("L", s.Left, s.LeftCharging) })
            {
                Paint.BatteryRing(c, rx, card.CY - 6, 16, pct, chg, t);
                c.Text(lbl, Box.Centered(rx, card.CY + 22, 40, 14), 10.5f, Col.White.A(0.55f * t), FontWeight.SemiBold, HAlign.Center);
                rx -= 54;
            }
            y += 106;
        }
        if (bt == null) return;
        var list = bt.Devices.GroupBy(d => d.Name).Select(g => g.OrderByDescending(d => d.Connected).First())
            .OrderByDescending(d => d.Connected).ThenBy(d => d.Name).ToList();
        if (list.Count == 0 && bt.Enumerated)
        {
            var rest = new Box(p.X, y, p.W, p.Bottom - y);
            Empty(c, rest, Glyph.Bluetooth, "Nothing paired yet", "Headphones, controllers and other Bluetooth devices show here once they're paired with this PC.", t);
            return;
        }
        c.Text("PAIRED", new Box(p.X, y, 200, 16), 10.5f, Col.White.A(0.45f * t), FontWeight.Bold);
        y += 20;
        var area = new Box(p.X, y, p.W, p.Bottom - y);
        c.ClipRect(area);
        float sc = Scrolled(ux, "dev", list.Count * 34, area.H);
        var devScroll = ux.Add("dev:scroll", area, null, 0, CursorKind.Arrow); devScroll.ScrollPx = 40; devScroll.Wheel = (d, h) => { scroll["dev"] = Math.Clamp(scroll.GetValueOrDefault("dev") - d / 120f * 40, 0, Math.Max(0, list.Count * 34 - area.H)); isl.Host.RequestFrame(); };
        Bar(c, ux, "dev", area, sc, list.Count * 34, t);
        if (Paint.Scrolls(list.Count * 34, area.H)) p = new Box(p.X, p.Y, p.W - Paint.ScrollLane, p.H);   // the rows are laid out across p
        y -= sc;
        // the watcher is still listing paired devices: rows in their shape
        if (list.Count == 0 && !bt.Enumerated)
            for (int k = 0; k < 3; k++) Paint.SkeletonRow(c, new Box(p.X, y + k * 34, p.W, 30), isl.Clock.Now, t * (1 - 0.2f * k), k);
        foreach (var d in list)
        {
            var r = new Box(p.X, y, p.W, 30);
            c.Icon(d.Glyph, r.X + 12, r.CY, 14, Col.White.A((d.Connected ? 0.95f : 0.45f) * t));
            c.Text(d.Name, new Box(r.X + 32, r.Y, r.W - 160, r.H), 12.5f, Col.White.A((d.Connected ? 0.95f : 0.5f) * t), FontWeight.Medium);
            string st = d.Connected ? (d.Battery >= 0 ? $"Connected · {d.Battery}%" : "Connected") : "Not connected";
            c.Text(st, new Box(r.Right - 160, r.Y, 150, r.H), 11.5f, (d.Connected ? Col.Hex(0x34c759) : Col.White).A(0.6f * t), FontWeight.Medium, HAlign.Right);
            y += 34;
        }
        c.Unclip();
    }
}
