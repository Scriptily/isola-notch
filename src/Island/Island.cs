using System.Numerics;
using Isola.App;
using Isola.Render;
using Isola.Services;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

public enum Mode
{
    Hello,      // startup greeting
    Rest,       // idle pill, or compact live activity when something is going on
    Peek,       // hover: the medium card
    Expanded,   // click: the dashboard
    Search,     // Spotlight-style search (keyboard)
    Alert,      // transient banner
    Hud,        // transient volume / caps-lock bar
    Hidden,     // auto-hidden after inactivity: slid up, indicator left behind
    Off,        // fullscreen on the laptop, or no laptop screen: nothing at all
}

/// <summary>What the island needs from the windows that host it (fakeable in tests).</summary>
public interface IIslandHost
{
    float WindowWidth { get; }
    float WindowHeight { get; }
    void RequestFrame();
    /// <summary>Where the island takes input (DIPs, window coordinates). Empty = none.</summary>
    void SetHitArea(Box island, float radius, Box extra = default);   // extra: a menu that hangs past the island
    /// <summary>Show or hide the host windows entirely (Off saves all composition work).</summary>
    void SetShown(bool shown);
    /// <summary>Back above the window in front, if it's over the island (a fullscreen game that came forward while there was no strip).</summary>
    void BackOnTop();
    /// <summary>Take or release keyboard focus for typing.</summary>
    void TakeKeyboard(bool on);
    /// <summary>A text box was tapped with a finger (or is done with): Windows' touch keyboard, where it's wanted.</summary>
    void TouchTyping(bool on);
    void SetCursor(CursorKind k);
    /// <summary>Cursor in window DIPs, and whether it is on the laptop screen at all.</summary>
    (float x, float y, bool onScreen) Cursor();
    void OpenSettings(string section = null);
    void ShowContextMenu(float x, float y);
    void StartFileDrag(IReadOnlyList<string> paths);
    void StartTextDrag(string text);
    /// <summary>A mouse button is held right now (dragging a window or selecting under the island).</summary>
    bool MouseButtonDown => false;
    /// <summary>The window with the keyboard now (to tell whether someone moved on to another app meanwhile).</summary>
    nint Foreground() => 0;
    /// <summary>The island's own window, to own a dialog it opens (Windows' file picker).</summary>
    nint Window => 0;
}

/// <summary>A piece of content the island can show. Pages are cheap; views swap them.</summary>
public abstract class Page
{
    public abstract string Key { get; }
    /// <summary>Desired size (DIPs) and corner radius for this content.</summary>
    public abstract (float w, float h, float r) Size(Island isl);
    /// <param name="t">entrance progress 0..1 (content cross-fade)</param>
    public abstract void Draw(Island isl, Canvas c, Ux ux, Box area, float t);
    public virtual bool WantsContinuousFrames(Island isl) => false;
    /// <summary>Lower frame rate for ambient motion (waveform, caret blink), seconds per frame; 0 = none.</summary>
    public virtual double AmbientInterval(Island isl) => 0;
    public virtual bool OnKey(Island isl, int vk, bool ctrl, bool shift) => false;
    public virtual bool OnChar(Island isl, char ch) => false;
    public virtual void Shown(Island isl) { }
    public virtual void Hidden(Island isl) { }
    public virtual bool WantsKeyboard => false;
}

public sealed partial class Island : ITouchTarget
{
    public Config Cfg;
    /// <summary>Saves the settings after the island changed one itself (a pinned app).</summary>
    public Action SaveConfig = () => { };
    public readonly IIslandHost Host;
    public readonly IClock Clock;
    public readonly Ux Ux = new();
    public Services.Hub Svc;   // null in tests that do not need services
    public Action SettingsChanged;   // a command changed Cfg; persist it

    public Mode Mode { get; private set; } = Mode.Off;
    Mode modeBeforeTransient = Mode.Rest;   // where an alert/HUD returns to
    bool hiddenBeforeTransient;

    // geometry springs (DIPs)
    readonly Spring W, H, R, Y, styleT, presence, indicator, glowAmt, squish, lean, pull, reactive;
    /// <summary>The glass comes and goes in a breath: as a game came up, a frosted island was solid black in one frame.</summary>
    readonly Spring glassAmt = new(0, new SpringSpec(0.2, 1), 0.004); bool glassSet;
    public float CX => Host.WindowWidth / 2;
    public const float PillGap = 8;   // floats clear of the bezel, like the PROLED island

    // content
    Page page, prevPage;
    /// <summary>The page the island shows now (not one fading out).</summary>
    internal bool Showing(Page p) => ReferenceEquals(page, p);
    readonly Spring xfade;
    readonly Spring prevFade;
    Box prevArea;              // where the outgoing page was laid out: it fades in place
    double incomingAt;         // the incoming page waits a beat for the outgoing one to clear
    static readonly SpringSpec ExitSpec = new(0.14, 1.0), EnterSpec = new(0.30, 1.0);
    public Page CurrentPage => page;

    // pages
    public readonly Pages P;

    // state
    public bool Fullscreen { get; private set; }
    public bool LaptopPresent { get; private set; } = true;
    public bool Hovering { get; private set; }
    public bool KeyboardTaken { get; private set; }
    bool helloDone;
    double lastActivity;
    long hoverTimer, collapseTimer, autoHideTimer, transientTimer, helloTimer;
    readonly List<Alert> alertQueue = new();
    public Alert CurrentAlert { get; private set; }
    public (HudKind kind, float value, string label) CurrentHud { get; private set; }
    public int Tab;   // dashboard tab index
    public string LastModeReason { get; private set; } = "";

    // glow colors (lerped toward targets)
    readonly Color4[] glow = { Col.Hex(0x14d4c4), Col.Hex(0x2f6bff), Col.Hex(0x8b5cf6) };
    Color4[] glowTarget = { Col.Hex(0x14d4c4), Col.Hex(0x2f6bff), Col.Hex(0x8b5cf6) };

    public Island(Config cfg, IIslandHost host, IClock clock)
    {
        Cfg = cfg; Host = host; Clock = clock;
        W = new Spring(8, SpringSpec.Expand, 0.05); H = new Spring(8, SpringSpec.Expand, 0.05);
        R = new Spring(4, SpringSpec.Expand, 0.05); Y = new Spring(-60, SpringSpec.Expand, 0.05);
        styleT = new Spring(cfg.Style == "notch" ? 1 : 0, SpringSpec.Smooth, 0.002);
        presence = new Spring(0, SpringSpec.Smooth, 0.002);
        indicator = new Spring(0, SpringSpec.Smooth, 0.002);
        glowAmt = new Spring(0, SpringSpec.Slow, 0.002);
        squish = new Spring(0, SpringSpec.Press, 0.001);
        lean = new Spring(0, SpringSpec.Snappy, 0.01);
        pull = new Spring(0, SpringSpec.Wobbly, 0.05);
        reactive = new Spring(0, new SpringSpec(0.6, 1.0), 0.002);
        xfade = new Spring(1, SpringSpec.Content, 0.002);
        prevFade = new Spring(0, SpringSpec.Content, 0.002);
        Ux.RequestFrame = () => Host.RequestFrame();
        Ux.Now = () => Clock.Now;
        Ux.StartAt = () => Mode == Mode.Expanded ? P.Dashboard.FocusStart : null;
        Ux.ReduceMotion = cfg.ReduceMotion;
        P = new Pages(this);
        lastActivity = Clock.Now;
    }

    // ====================================================================
    // lifecycle
    // ====================================================================

    // The Home tab shows only while Home Assistant is reachable, and the tab
    // itself polls only while it's open. Without something else asking, a
    // closed island never learned Home Assistant was there (at start, or back
    // after an outage), so the tab never appeared. One request a minute while
    // the open Home tab isn't polling; a quick TCP probe fails fast away from home.
    long haWatch;
    void WatchHa()
    {
        haWatch = Ui.After(60, WatchHa);
        if (!Cfg.HomeAssistant || Svc?.Ha is not { Configured: true } ha || ha.Busy) return;
        bool tabPolling = Mode == Mode.Expanded && P.Dashboard.CurrentTabId == "home";
        if (!tabPolling && ha.Stale(50)) _ = ha.RefreshAsync();
    }

    public void Start()
    {
        Ui.Cancel(ref haWatch);
        haWatch = Ui.After(1.0, WatchHa);
        Ui.After(5, () => P.Dashboard.Warm());
        Log.I("island", $"start: style={Cfg.Style} hello={Cfg.HelloOnLaunch} fullscreen={Fullscreen} laptop={LaptopPresent}");
        if (Fullscreen || !LaptopPresent || Exclusive) { SetMode(Mode.Off, "start blocked"); return; }
        if (Cfg.HelloOnLaunch && !helloDone)
        {
            helloDone = true;
            // start as a tiny dot just below the top edge, then bloom
            W.Snap(10); H.Snap(10); R.Snap(5); Y.Snap(0);
            SetMode(Mode.Hello, "launch");
            helloTimer = Ui.After(3.4, () =>
            {
                if (Mode == Mode.Hello) SetMode(Mode.Rest, "hello done");
                if (pendingStrip is var (on, inGame, game)) { pendingStrip = null; SetStrip(on, inGame, game); }
            });
        }
        else SetMode(Mode.Rest, "launch");
    }

    /// <summary>Windows was unlocked: the resting eyes are glad to see you.</summary>
    public void Welcome()
    {
        if (Mode != Mode.Rest) return;
        P.Idle.Face.Greet(Clock.Now);
        Host.RequestFrame();
    }

    public void ApplyConfig(Config c)
    {
        Cfg = c;
        styleT.To(c.Style == "notch" ? 1 : 0);
        // the glow's colors are the setting's: picked again at once, not at the next song or notice
        UpdateGlowColors();
        Ux.ReduceMotion = c.ReduceMotion;
        ScheduleAutoHide();
        Retarget();
        CheckHeld();   // the setting turned off: what waited comes back
    }

    // ====================================================================
    // mode machine
    // ====================================================================

    public void SetMode(Mode m, string why)
    {
        var old = Mode;
        // the island closing: a notice in it was seen; a call or a timer's alarm moves to the pill instead
        if (InlineAlert != null && m is not Mode.Expanded) { bool keep = InlineAlert.Priority >= 2 || InlineAlert.Sticky; EndInline(keep ? "moved to the pill" : "island closed", keep); }
        if (old == m && m != Mode.Alert && m != Mode.Hud) { Retarget(); return; }
        LastModeReason = why;
        Log.D("island", $"mode {old} -> {m} ({why})");
        if (m == Mode.Expanded && old != Mode.Expanded) OpenedAt = Clock.Now;
        // hovering comes before a click: the dashboard reads ahead what its tabs will show
        if (m == Mode.Peek && old != Mode.Peek) P.Dashboard.Warm();
        // a finished video's check: opening the island on it is seeing it, so closing the island lets it go (it
        // waited out its minute, or its tab closing). Played again from Now Playing, it's no longer ended and stays
        if (m == Mode.Expanded && old != Mode.Expanded) endedSeen = Svc?.Media?.Current is { Playing: false, Ended: true } e ? e.SessionId : null;
        else if (old is Mode.Expanded or Mode.Search && m is Mode.Rest or Mode.Peek or Mode.Hidden && endedSeen != null)
        {
            if (Svc?.Media?.Current is { Playing: false, Ended: true } seen && seen.SessionId == endedSeen) Ui.Post(() => Svc.Media.DismissEnded());
            endedSeen = null;
        }
        if (old == Mode.Hello || m == Mode.Hello) Ui.Post(UpdateGlowColors);
        if (m != Mode.Peek && m != Mode.Expanded && m != Mode.Search) Ui.Cancel(ref collapseTimer);
        if (old == Mode.Search && m != Mode.Search && !byKeys || byKeys && m is not (Mode.Expanded or Mode.Search or Mode.Alert or Mode.Hud)) ReleaseKeyboard();
        if (old == Mode.Search && m is not (Mode.Search or Mode.Alert) && alertQueue.Count > 0) Ui.Post(PumpAlerts);   // what waited while typing
        // An alert's sound belongs to the alert being on screen. Leaving it any
        // other way than EndTransient (opened, hovered into, hidden for a
        // fullscreen app) used to leave a ringtone looping with nothing showing,
        // and the alert's timer then skipped its cleanup: it rang forever.
        if (old == Mode.Alert && m != Mode.Alert && CurrentAlert != null && SoundOff != null)
        {
            var silenced = CurrentAlert;
            Ui.Guard("alert sound", () => SoundOff(silenced));
        }
        // a notice over the hidden island goes back to hidden as it was: by itself or by hand
        if (m == Mode.Hidden && !why.StartsWith("back to hidden")) HiddenByItself = hidingByItself;
        // opened, hidden or gone for something fullscreen, it isn't aside any more; a notice only comes in between
        if (m is not (Mode.Rest or Mode.Peek or Mode.Alert or Mode.Hud)) EndAside();
        NoteInTheWay(old, m);
        Mode = m;
        if (m == Mode.Off) { Host.SetHitArea(default, 0); }
        else Host.SetShown(true);
        // a fullscreen app came up with notices still waiting their turn: they show once it's over, not only when
        // another one comes
        if (old == Mode.Off && alertQueue.Count > 0) Ui.Post(() => { if (CanShowAlerts) PumpAlerts(); });
        // opening the island brings them back, as its banner; hovering doesn't (released then, they popped up over
        // the hover view, and the click that followed to open it landed on the popup and dismissed it unseen)
        if (m == Mode.Expanded || m == Mode.Peek) MarkActive();
        if (m == Mode.Expanded && held.Count > 0) Ui.Post(() => ReleaseHeld("the island was opened"));
        Retarget();
        ScheduleAutoHide();
    }

    /// <summary>The page the current mode shows.</summary>
    Page PageFor(Mode m) => m switch
    {
        Mode.Hello => P.Hello,
        Mode.Rest => P.Compact.HasActivity(this) ? P.Compact : P.Idle,
        Mode.Peek => P.Peek,
        Mode.Expanded => P.Dashboard,
        Mode.Search => P.Search,
        Mode.Alert => AlertPageNow(),
        Mode.Hud => P.Hud,
        _ => null,
    };

    // Two alert pages take turns: a notice replacing another crossfades from the old one, instead of
    // the old page redrawing with the new text while it faded (it looked like the text just changed).
    string alertPageFor; bool alertFlip;
    internal Page ShownPage => PageFor(Mode);
    Page AlertPageNow()
    {
        // a notice that changes in place (the next output as you cycle them, AirPods connecting, then their
        // battery) switches page too, so its old text fades out as the new fades in; it just swapped before
        var al = CurrentAlert;
        string k = al == null ? "" : string.Join("", al.Key, al.Title, al.Subtitle, al.Detail, al.Image?.Length ?? 0,
            string.Join(",", al.Batteries.Select(x => x.percent)), al.Actions.Count);
        if (k != alertPageFor) { alertPageFor = k; alertFlip = !alertFlip; }
        return alertFlip ? P.AlertPage2 : P.AlertPage;
    }

    /// <summary>
    /// After a notice's Keep button: opens the Shelf tab on what was kept, with it marked for a moment, so the click
    /// shows where it went (the notice used to just close). Left alone while the island is busy elsewhere: stepped
    /// aside for a fullscreen app or showing the strip over a game.
    /// </summary>
    public bool ShowKept()
    {
        var it = Svc?.Shelf?.Latest;
        if (it == null || !Cfg.Shelf || Blocked || StripInGame) return false;
        P.Dashboard.ShowKept(it);
        Expand(P.Dashboard.TabIndex("shelf"));
        return true;
    }

    /// <summary>Opens the Downloads tab (after starting one from search, or the "downloads" command).</summary>
    public void ShowDownloads() => Expand(P.Dashboard.TabIndex("downloads"));

    /// <summary>Opens the Convert tab, with <paramref name="files"/> ready to convert (from the Shelf, search, a drop or
    /// Windows' file dialog), or on its list (after starting a conversion from search).</summary>
    public void ShowConvert(IEnumerable<string> files = null)
    {
        if (!Cfg.Downloads || Svc?.Downloads == null) return;
        if (files != null) P.Dashboard.StageConvert(files);
        if (Mode == Mode.Hidden) Reveal("convert");
        Expand(P.Dashboard.TabIndex("convert"));
    }

    /// <summary>Recompute targets: which page, what size, where.</summary>
    string glowKeyFor;

    /// <summary>
    /// The height's spring for growing <paramref name="by"/> DIPs. The bounce is a share of the distance, so opening
    /// onto a tall tab swelled 15 px past it and settled back (it looked too big, then shrank): a long way up is
    /// damped to overshoot by about 4 px, while short moves keep the bounce of Apple's (and the width keeps it all).
    /// </summary>
    internal static SpringSpec HeightSpec(SpringSpec spec, double by)
    {
        if (by <= 60 || spec.Damping >= 1) return spec;
        double f = Math.Min(Math.Exp(-spec.Damping * Math.PI / Math.Sqrt(1 - spec.Damping * spec.Damping)), 4 / by);
        double lf = Math.Log(f);
        return new SpringSpec(spec.Response, Math.Max(spec.Damping, -lf / Math.Sqrt(Math.PI * Math.PI + lf * lf)));
    }

    bool wasShown;
    public void Retarget()
    {
        // Hidden/Off keep whatever was showing, so it slides away with the body
        // instead of blinking out before the shape has moved.
        var np = Mode is Mode.Hidden or Mode.Off ? page : PageFor(Mode);
        if (np != page)
        {
            if (page != null && np != null)
            {
                // Apple's morph: the old content leaves quickly and in place
                // (it does not ride the shape), the new one arrives just behind
                // it as the shape settles - so the two never sit on top of each other.
                prevPage = page; prevArea = Shape; prevFade.Snap(xfade.Value); prevFade.To(0, ExitSpec);
                Ux.ClearZones();
                page.Hidden(this);
            }
            page = np;
            if (page != null)
            {
                xfade.Snap(0);
                xfade.To(1, EnterSpec);
                incomingAt = Clock.Now + (prevPage != null ? 0.06 : 0);
                page.Shown(this);
                if (page.WantsKeyboard) TakeKeyboard(); else if (KeyboardTaken && Mode != Mode.Search && !byKeys) ReleaseKeyboard();
            }
        }
        if (page?.Key != glowKeyFor) { glowKeyFor = page?.Key; UpdateGlowColors(); }
        bool shown = Mode is not (Mode.Hidden or Mode.Off) && !IsAside;
        var spec = SpringSpec.Expand;
        if (page != null && shown)
        {
            var (w, h, r) = page.Size(this);
            // shrinking uses the calmer collapse spring, as in Apple's footage
            spec = (w * h < W.Target * H.Target) ? SpringSpec.Collapse : SpringSpec.Expand;
            if (Cfg.ReduceMotion) spec = SpringSpec.Reduced;
            // coming down from out of sight: already the shape of what it shows, not of what it showed as it left (after a
            // game, it came down as wide as the strip with the song's pill under it, then shrank to the song's own)
            if (!wasShown && Y.Value < -1 && Math.Max(Shape.Bottom, underK > 0.01f ? underNow.Bottom : 0) <= 1)
            {
                W.Snap(w); H.Snap(h); R.Snap(r);
                Ux.Forget("under:on"); Ux.Forget("under:w"); underShown = underFrom = null; underK = 0; underNow = underBox = default;
                prevPage = null; xfade.Snap(1);
            }
            shrinkW = w < W.Value; shrinkH = h < H.Value;
            W.To(w, spec); H.To(h, HeightSpec(spec, h - H.Value)); R.To(r, spec);
        }
        wasShown = shown;
        float hiddenY = -(float)(H.Target + PillGap + 14 + (UnderKind != null ? 40 : 0));
        if (traveling) shown = false;   // sliding off this screen, to come down on another
        // (asked out of the way it leaves as it always does: faster looked like vanishing, slower like dragging. What's under it takes clicks from the start)
        Y.To(shown ? 0 : hiddenY, shown ? (Cfg.ReduceMotion ? SpringSpec.Reduced : new SpringSpec(0.5, 0.74)) : new SpringSpec(0.42, 1.0));
        presence.To(Mode == Mode.Off ? 0 : 1);
        indicator.To((Mode == Mode.Hidden || IsAside) && Cfg.ShowIndicatorWhenHidden ? 1 : 0);
        // over a game it's there or it isn't: no frames of it fading in
        if (StripInGame && Mode == Mode.Rest) glowAmt.Snap(GlowTarget()); else glowAmt.To(GlowTarget());
        Host.RequestFrame();
    }

    /// <summary>How strong the glow is right now (tests).</summary>
    internal double GlowNow => glowAmt.Value;

    double GlowTarget()
    {
        if (!Cfg.Glow || Cfg.Theme == "ink" || Mode is Mode.Hidden or Mode.Off) return 0;
        if (StripInGame && Mode == Mode.Rest && !Cfg.GlowOverGames) return 0;
        double k = Cfg.GlowIntensity;
        return Mode switch { Mode.Rest => 0.75 * k, Mode.Peek => 0.9 * k, Mode.Hello => 1.0 * k, Mode.Alert => 0.85 * k, Mode.Hud => 0.6 * k, _ => 0.55 * k };
    }

    /// <summary>Something happened that counts as "the island is in use".</summary>
    public void MarkActive() { lastActivity = Clock.Now; ScheduleAutoHide(); }

    /// <summary>"Stay while media plays": media playing, or paused part way (still open), keeps the island; ended or closed, it doesn't.</summary>
    bool KeptByMedia()
    {
        var m = Svc?.Media?.Current;
        NotePause(m);
        if (!Cfg.StayWhilePlaying || !Cfg.Media || !MediaShown.Showing(m, Clock.Now)) return false;
        // a long pause lets it go: paused half an hour, it's been left, not paused for a moment (ended, it stays the
        // minute its check shows)
        return m.Playing || m.Ended || Clock.Now - pausedAt < LongPause;
    }

    /// <summary>How long paused media keeps the island on screen with "Stay while media plays" (it stays in the pill after that).</summary>
    internal const double LongPause = 30 * 60;
    long endedTimer;
    /// <summary>When the island last opened (expanded): what's held "while it's open" keys on this.</summary>
    public double OpenedAt { get; private set; } = double.NaN;
    /// <summary>The finished media the island was opened on: closing it lets that go.</summary>
    string endedSeen;
    string signFor; bool signWasPlaying;
    /// <summary>When what's shown last played again after a pause or its end (the pill's play sign).</summary>
    public double PlaySignAt { get; private set; } = double.NegativeInfinity;
    double pausedAt = double.NaN; string pausedFor;

    /// <summary>Notes when what's shown was paused (or first seen paused), for <see cref="LongPause"/>.</summary>
    void NotePause(MediaInfo m)
    {
        if (m is { Playing: false, Ended: false })
        {
            if (pausedFor != m.SessionId || double.IsNaN(pausedAt)) { pausedFor = m.SessionId; pausedAt = Clock.Now; }
        }
        else
        {
            // paused, then it ended or closed: the inactivity counts from now, not from the pause
            if (!double.IsNaN(pausedAt) && m is not { Playing: true }) lastActivity = Math.Max(lastActivity, Clock.Now);
            pausedFor = null; pausedAt = double.NaN;
        }
    }

    void ScheduleAutoHide()
    {
        Ui.Cancel(ref autoHideTimer);
        if (Cfg.AutoHideMinutes <= 0 || Mode != Mode.Rest || StripOn) return;   // the strip stays while you play
        double due = lastActivity + Cfg.AutoHideMinutes * 60 - Clock.Now;
        // while media plays it stays (a setting): looked at again every few seconds, so the inactivity counts
        // from when the media stopped
        if (KeptByMedia()) due = Math.Min(due, Svc.Media.Current is { Playing: false, Ended: false } ? Math.Max(0.05, pausedAt + LongPause - Clock.Now) : 5);
        autoHideTimer = Ui.After(Math.Max(0.05, due), () =>
        {
            // kept: the inactivity counts from when it stops keeping it, or, paused, from the pause (so a long
            // pause tucks it away at half an hour, not two minutes after)
            if (aside) { lastActivity = Clock.Now; ScheduleAutoHide(); return; }   // it counts from when it's back
            if (Mode == Mode.Rest && KeptByMedia()) { lastActivity = Svc.Media.Current is { Playing: false, Ended: false } ? Math.Max(lastActivity, pausedAt) : Clock.Now; ScheduleAutoHide(); return; }
            // a timer running, a download, a call, an agent at work, a meeting about to start: its pill is the
            // activity, and tucked away it was out of sight
            if (Mode == Mode.Rest && CompactPage.Running(this).Count > 0) { lastActivity = Clock.Now; ScheduleAutoHide(); return; }
            if (Mode == Mode.Rest && !Hovering && Clock.Now - lastActivity >= Cfg.AutoHideMinutes * 60 - 0.01)
            { hidingByItself = true; SetMode(Mode.Hidden, $"no activity for {Cfg.AutoHideMinutes:0.#} min"); hidingByItself = false; }
            else ScheduleAutoHide();
        });
    }

    // ---- external state ---------------------------------------------------

    /// <summary>How long something has to stay fullscreen before the island steps aside for it.</summary>
    internal const double FullscreenConfirm = 0.4;
    long fsConfirm;

    /// <summary>
    /// Something went fullscreen on the laptop, or stopped: the island steps aside once it has stayed a moment. A
    /// screenshot tool's capture overlay is "fullscreen" for a tenth of a second, and the island closed whatever
    /// was open for it (it came back resting, collapsed).
    /// </summary>
    public void RequestFullscreen(bool on, string what)
    {
        if (!on) { Ui.Cancel(ref fsConfirm); SetFullscreen(false, what); return; }
        if (Fullscreen || fsConfirm != 0) return;
        fsConfirm = Ui.After(FullscreenConfirm, () => { fsConfirm = 0; SetFullscreen(true, what); });
    }

    public void SetFullscreen(bool on, string what)
    {
        if (Fullscreen == on) return;
        Fullscreen = on;
        Log.I("island", on ? $"fullscreen on the laptop ({what}) - stepping aside" : $"fullscreen ended ({what})");
        if (!Cfg.HideInFullscreen) return;
        if (on)
        {
            // a call ringing or an alarm stays, as one that comes in over the game does: it went without a word
            if (Mode == Mode.Alert && CurrentAlert != null && StaysOver(CurrentAlert)) wasHiddenBeforeOff = hiddenBeforeTransient;
            else if (Mode == Mode.Alert && CurrentAlert != null) { wasHiddenBeforeOff = hiddenBeforeTransient; StepAside("fullscreen"); }
            else if (Mode != Mode.Off && !StripOn) { wasHiddenBeforeOff = Mode == Mode.Hidden; SetMode(Mode.Off, "fullscreen"); }
            KeepForLater();
        }
        else if (Mode == Mode.Off && !Blocked) SetMode(wasHiddenBeforeOff ? Mode.Hidden : Mode.Rest, "fullscreen ended");
    }
    bool wasHiddenBeforeOff;

    /// <summary>A notice up as something comes fullscreen that stays up over it: what can't wait, or all of them with the setting to show there.</summary>
    bool StaysOver(Alert a) => !Exclusive && a.Priority >= 2 || CanShowAlerts && !WaitsForFocus(a);

    /// <summary>
    /// The notice showing makes room for what's fullscreen: it waits for the time it had left (or with what's held while
    /// you're focused), instead of staying over the game or being gone for good.
    /// </summary>
    void StepAside(string why)
    {
        var cur = CurrentAlert;
        SetMode(AsideMode, why);   // (its sound stops there)
        Ui.Cancel(ref transientTimer); CurrentAlert = null;
        if (cur.Kind != "track" && Moves(cur, transientEndsAt)) { if (!KeepForLater(cur)) Enqueue(cur); }
        else if (cur.Ended != null) Ui.Guard("alert ended", cur.Ended);
        UpdateGlowColors();
    }

    /// <summary>"Hold notifications until you're done" is on and this one waits (a call already ringing in front of you doesn't).</summary>
    bool WaitsForFocus(Alert a) => BusyFocused && a.Kind != "call" && Holdable(a);
    bool KeepForLater(Alert a)
    {
        if (!WaitsForFocus(a)) return false;
        held.RemoveAll(h => h.Key == a.Key && a.Key != "");
        held.Add(a);
        Log.D("alert", $"up as you started: held while focused ({held.Count} waiting)");
        return true;
    }
    /// <summary>Those still waiting their turn as you start: in the one summary too, not in a second one of their own.</summary>
    void KeepForLater() { foreach (var q in alertQueue.ToList()) if (KeepForLater(q)) alertQueue.Remove(q); }

    public void SetLaptopPresent(bool on)
    {
        if (LaptopPresent == on) return;
        LaptopPresent = on;
        Log.I("island", on ? "laptop screen is back" : "laptop screen is off or not part of the desktop - island off");
        if (!on) SetMode(Mode.Off, "no laptop screen");
        else if (!Blocked) { if (!helloDone && Cfg.HelloOnLaunch) Start(); else SetMode(Mode.Rest, "laptop screen back"); }
    }

    public bool Blocked => (Fullscreen && Cfg.HideInFullscreen) || !LaptopPresent || Exclusive;

    /// <summary>A game has the island's screen to itself: nothing shows, a call or an alarm neither (it would throw the
    /// player out of the game); those are heard, and come up after it.</summary>
    public bool Exclusive { get; private set; }

    public void SetExclusive(bool on)
    {
        if (Exclusive == on) return;
        if (on)
        {
            if (Mode != Mode.Off) wasHiddenBeforeOff = Mode is Mode.Alert or Mode.Hud ? hiddenBeforeTransient : Mode == Mode.Hidden || stripFromHidden;
            Exclusive = true;
            Log.I("island", "a game has the screen to itself - nothing over it");
            if (StripOn) SetStrip(false, false, "");
            if (Mode == Mode.Alert && CurrentAlert != null) StepAside("a game has the screen to itself");
            else if (Mode != Mode.Off) SetMode(Mode.Off, "a game has the screen to itself");
            KeepForLater();
            // its windows are gone already, so there's no sliding away to watch: left where it was, it finished that over
            // the game as you came out of it, or was simply there instead of sliding in
            Arrive();
            Host.SetShown(false);
            return;
        }
        Exclusive = false;
        Log.I("island", "the screen is shared again");
        // a call from long ago has rung out: it's in Recent
        alertQueue.RemoveAll(q => q.Kind == "call" && Clock.Now - q.Created > q.MaxSeconds);
        if (Mode == Mode.Off && !Blocked) SetMode(wasHiddenBeforeOff ? Mode.Hidden : Mode.Rest, "the screen is shared again");
    }
    /// <summary>How long an alarm sounds with nothing to see and no way to stop it.</summary>
    internal const double HeardFor = 8;

    // ---- the game strip ----
    /// <summary>
    /// A game's window is on the island's screen (in front or not): with transitions over games off, the island
    /// changes in one frame then too. It animated back as you clicked out of the game, over the game still showing.
    /// </summary>
    public bool GameOnScreen { get; set; }

    /// <summary>
    /// A game is the window in front on the island's screen: Sea glass is let go (see <see cref="GlassWanted"/>). It
    /// comes back a moment after you leave the game, though the game still shows: tabbing in and out quickly would make
    /// and drop Windows' backdrop each time.
    /// </summary>
    public bool GameInFront
    {
        get => gameInFront;
        set
        {
            if (gameInFront == value) return;
            gameInFront = value;
            Ui.Cancel(ref glassBack);
            if (value) noGlass = true;
            else glassBack = Ui.After(GlassBackAfter, () => { glassBack = 0; noGlass = false; Host.RequestFrame(); });
            Host.RequestFrame();
        }
    }
    bool gameInFront, noGlass; long glassBack;
    internal const double GlassBackAfter = 0.6;

    /// <summary>The performance strip is up (a game in front, or turned on with its key).</summary>
    public bool StripOn { get; private set; }
    (bool on, bool inGame, string game)? pendingStrip;
    /// <summary>The strip is over a game: nothing but the strip shows, and it takes no input (the game gets every click).</summary>
    public bool StripInGame { get; private set; }
    /// <summary>Clicks go through to the game: the strip only shows. Opened anyway (Isola launched again, the tray), the
    /// island is there to be used: its buttons were on screen, and each click on them landed in the game.</summary>
    public bool ClicksPassThrough => StripInGame && Mode is not (Mode.Expanded or Mode.Search);
    bool stripFromHidden;
    /// <summary>The game the strip is for ("" when it was turned on by hand).</summary>
    public string StripGame { get; private set; } = "";

    /// <summary>
    /// The strip on or off. A game fullscreen on the island's screen keeps the island stepped aside (as for any
    /// fullscreen app) except for the strip, which stays in its place; when the strip goes, so does the island.
    /// </summary>
    public void SetStrip(bool on, bool inGame, string game)
    {
        // started with a game in front: the hello plays out, glow and all, and the strip comes after it (its glow went
        // out mid-bloom and the strip cut in)
        if (Exclusive && on) return;   // it can't show there
        if (Mode == Mode.Hello && on) { pendingStrip = (on, inGame, game); return; }
        pendingStrip = null;
        if (StripOn == on && StripInGame == inGame && StripGame == (game ?? "")) return;
        bool enteringGame = on && inGame && !StripInGame;
        StripOn = on; StripInGame = on && inGame; StripGame = game ?? "";
        if (StripInGame) EndAside();   // the strip is for the game, and lets every click through as it is
        // the game may have come forward over the island while the strip was off: it slid in behind the game, and
        // popped up in place when the next check put it back on top
        if (enteringGame) { glowAmt.Snap(GlowTarget()); reactive.Snap(0); Host.BackOnTop(); }
        // out of sight until now (a fullscreen game): nothing to fade from. The glass faded out over the game as the
        // strip slid in, so Windows' blur was asked for again, over the game, for a fifth of a second.
        if (enteringGame && presence.Value < 0.05) glassAmt.Snap(0);
        Log.I("island", on ? $"performance strip on{(inGame ? $" for {StripGame}" : "")}" : "performance strip off");
        if (on && StackUnder && Mode is Mode.Alert or Mode.Hud)
        {
            // a notice up as you click into the game (a call ringing): it moves under the strip, quiet, and the strip
            // isn't covered; what was waiting to show goes there too
            var cur = Mode == Mode.Alert ? CurrentAlert : null;
            if (cur != null && SoundOff != null) Ui.Guard("alert sound", () => SoundOff(cur));
            Ui.Cancel(ref transientTimer); CurrentAlert = null;
            if (hiddenBeforeTransient) stripFromHidden = true;
            SetMode(Mode.Rest, "game strip: the notice moves under it");
            if (cur != null && cur.Kind != "track" && (Moves(cur, transientEndsAt) || cur.Sticky) && !KeepForLater(cur)) EnqueueUnder(cur);
            QueueGoesUnder();
        }
        else if (on && Mode is Mode.Off or Mode.Hidden && LaptopPresent)
        {
            stripFromHidden = Mode == Mode.Hidden;
            if (StackUnder) QueueGoesUnder();   // what waited while the strip was hidden
            SetMode(Mode.Rest, "game strip");
        }
        else if (!on && Blocked && Mode != Mode.Off && Mode is not (Mode.Alert or Mode.Hud)) SetMode(Mode.Off, "game strip off");
        else if (!on && stripFromHidden && Mode == Mode.Rest) SetMode(Mode.Hidden, "game strip off: hidden again");
        if (!on)
        {
            stripFromHidden = false;
            UnderHud = null; Ui.Cancel(ref underHudTimer);
            // the notice under the strip carries on as the usual one for the rest of its time (a call's clock started over
            // each time, and an app's reminder was dropped for good over a fullscreen game)
            var was = UnderAlert; double ends = underAlertEnds;
            var behind = underQueue.ToList();
            Ui.Cancel(ref underAlertTimer); UnderAlert = null; underQueue.Clear();
            if (was != null && SoundOff != null) Ui.Guard("alert sound", () => SoundOff(was));
            if (was != null) { if (Moves(was, ends) || was.Sticky) Enqueue(was); else if (was.Ended != null) Ui.Guard("alert ended", was.Ended); }
            // and those behind it still get their turn (they were dropped, and never seen)
            foreach (var q in behind) Enqueue(q);
            PumpAlerts();   // the notice carried over shows now
        }
        // the island resting as the strip comes on has its tucking away already counting: it ran out over the game and took
        // the strip with it, for as long as the game stayed in front. Afterwards it counts from now
        if (on) ScheduleAutoHide(); else MarkActive();
        ActivityChanged();
    }

    /// <summary>Notices waiting for the island take their turn under the strip instead.</summary>
    void QueueGoesUnder()
    {
        DropSeen();
        var all = alertQueue.ToList(); alertQueue.Clear();
        foreach (var q in all) if (q.Kind != "track" && !KeepForLater(q)) EnqueueUnder(q);
    }

    /// <summary>
    /// A notice changes places (under the strip as you click into a game, back on the island as you leave it) with only
    /// the time it had left; false when that's as good as none. It started over each time, sound and all, so going in and
    /// out of the game kept it up, chiming, for good.
    /// </summary>
    bool Moves(Alert a, double endsAt)
    {
        double left = endsAt - Clock.Now;
        a.ReadFor = 0;   // measured again where it goes
        if (a.Sticky) { if (a.MaxSeconds > 0) a.MaxSeconds = Math.Max(1, left); return left > 1; }
        if (a.FullSeconds == 0) a.FullSeconds = a.Seconds;
        a.Seconds = left;
        return left > 1;
    }

    /// <summary>A notice's sound, once; what rings until it's answered (a call, a timer) goes on ringing where it moves to.</summary>
    void Play(Alert a)
    {
        if (double.IsNaN(a.FirstShown)) a.FirstShown = Clock.Now;
        if (SoundOn == null || a.Quiet || a.Silenced || a.Heard && a.Kind is not ("call" or "timer")) return;
        a.Heard = true;
        Ui.Guard("alert sound", () => SoundOn(a));
    }

    /// <summary>Recordings: shows the strip as its key would (the app owns when it shows).</summary>
    public Action ShowcaseStrip;

    /// <summary>A notification over a game, shown in one line in the pill under the strip instead of the notice.</summary>
    public Alert UnderAlert { get; private set; }
    long underAlertTimer;

    /// <summary>The strip is up and what else is on goes under it (the setting), instead of covering it.</summary>
    bool StackUnder => StripOn && Cfg.StripStacked;
    readonly List<Alert> underQueue = new();
    /// <summary>The volume, Caps Lock or microphone notice, as a line under the strip for a moment.</summary>
    public (HudKind kind, float value, string label)? UnderHud { get; private set; }
    long underHudTimer;

    /// <summary>One more for under the strip: shown now if it's more urgent than what's there, else after it.</summary>
    void EnqueueUnder(Alert a)
    {
        underQueue.RemoveAll(q => q.Key == a.Key && a.Key != "");
        if (UnderAlert != null && UnderAlert.Key == a.Key && a.Key != "") { UnderAlert = a; underShownAt = Clock.Now; ArmUnder(a); ActivityChanged(); return; }
        if (UnderAlert == null) { ShowUnderAlert(a); return; }
        if (a.Priority > UnderAlert.Priority)
        {
            // more urgent (a call): the one showing waits its turn again if it must stay (a timer), else it's done
            if (UnderAlert.Sticky) underQueue.Insert(0, UnderAlert);
            ShowUnderAlert(a);
            return;
        }
        underQueue.Add(a);
        // another one waits: the one showing moves on sooner (it's in Recent)
        if (!UnderAlert.Sticky && underAlertEnds - Clock.Now > UnderSeconds(UnderAlert) - (Clock.Now - underShownAt)) ArmUnder(UnderAlert);
        MakeWayUnder();
    }

    void MakeWayUnder()
    {
        if (UnderAlert is not { } up || Waiting(up, underQueue, underShownAt, false, MakeWayUnder) is not { } brief) return;
        underQueue.Remove(brief);
        ComeBack(up, underQueue, underAlertEnds);
        ShowUnderAlert(brief);
    }

    void ShowUnderAlert(Alert a)
    {
        if (UnderAlert != null && SoundOff != null) Ui.Guard("alert sound", () => SoundOff(UnderAlert));
        UnderAlert = a;
        underShownAt = Clock.Now;
        Log.D("alert", $"{a.Kind} in one line under the strip");
        if (a.Shown != null) Ui.Guard("alert shown", a.Shown);
        Play(a);
        ArmUnder(a);
        ActivityChanged();
    }

    double underAlertEnds, underShownAt;
    void ArmUnder(Alert a)
    {
        Ui.Cancel(ref underAlertTimer);
        // a call stays until it's answered or ends (or gives up)
        double secs = a.Sticky ? a.MaxSeconds : Math.Max(0.8, UnderSeconds(a) - (Clock.Now - underShownAt));
        underAlertEnds = Clock.Now + secs;
        if (secs > 0) underAlertTimer = Ui.After(secs, () => EndUnderAlert("timeout"));
    }

    /// <summary>With others waiting, one under the strip moves on after this long.</summary>
    internal const double UnderBrisk = 5;

    /// <summary>
    /// How long one stays under the strip in all: a notification for the time in Settings, and until its message has gone
    /// past (it was cut off at eight seconds, with a long one halfway through); a device or a download for a few seconds.
    /// </summary>
    double UnderSeconds(Alert a)
    {
        double secs = Math.Max(a.FirstShown < underShownAt ? 1 : 3, a.Kind == "notification" ? a.Seconds : Math.Min(a.Seconds, 8));
        return underQueue.Any(q => !q.Quiet && q.Priority <= a.Priority) ? Math.Min(secs, Math.Max(UnderBrisk, a.AtLeast)) : Math.Max(secs, a.ReadFor);
    }

    void EndUnderAlert(string why)
    {
        Ui.Cancel(ref underAlertTimer);
        var was = UnderAlert; UnderAlert = null;
        if (was != null)
        {
            Log.D("alert", $"{was.Kind} under the strip gone ({why})");
            Away(was, why);
            if (SoundOff != null) Ui.Guard("alert sound", () => SoundOff(was));
            if (was.Ended != null) Ui.Guard("alert ended", was.Ended);
        }
        if (underQueue.Count > 0)
        {
            // (the most urgent first; one that made way comes back once the brief ones are through)
            var next = underQueue.OrderBy(q => q.Quiet).ThenByDescending(q => q.Priority).ThenByDescending(q => q.Next).First();
            underQueue.Remove(next);
            ShowUnderAlert(next);
            MakeWayUnder();
            return;
        }
        ActivityChanged();
    }



    /// <summary>What's shown in its own pill under the strip (a song, the timer, a download), or null.</summary>
    public string UnderKind
    {
        get
        {
            if (Mode != Mode.Rest || page != P.Compact) return null;
            string k = P.Compact.Kind;
            if (k == "perf") return PerfStrip.Stacked(this);
            // the song in the pill with a call, the timer or a download on: that one in its own pill under it
            // (only the call showed, and the song popped up over it at each change)
            if (k == "media") return CompactPage.Running(this).FirstOrDefault();
            return null;
        }
    }
    /// <summary>How far the notch under the strip curves out past its sides where they meet.</summary>
    internal const float UnderEar = 10;
    string underShown; Box underBox;
    internal Box UnderBoxForTest => underBox;

    /// <summary>
    /// The pill under the strip: the song (or the timer, a download) at its usual size, a little below the strip,
    /// in the notch style or the pill alike. It grows in from 97% as it fades in, and goes the same way.
    /// </summary>
    // the pill under the strip this frame: where, how far in (k), how far the crossfade between two contents (x)
    Box underNow; float underK, underX, underR; bool underNotch, underHangs;

    void LayoutUnder(Box box, float vis)
    {
        underK = 0;
        string kind = UnderKind;
        float k = Ux.Anim("under:on", kind != null ? 1 : 0, SpringSpec.Content);
        // something else comes under the strip (a notification over the song): the pill grows or shrinks to it, and
        // the new content fades in as it does (it swapped in a frame, and back)
        if (kind != null && kind != underShown) { if (underShown != null) { underFrom = underShown; Ux.Forget("under:x"); } underShown = kind; }
        if (k < 0.01f || underShown == null || vis < 0.01f) { underBox = default; if (k < 0.01f) { underShown = null; underFrom = null; } return; }
        var (tw, h, r) = CompactPage.SizeFor(underShown);
        float w = Ux.Anim("under:w", tw, SpringSpec.Content);
        // the notch under hangs from the strip's flat lower edge, so it never reaches into the strip's rounded corners,
        // also while either is still growing, and as it tucks away once the strip has gone: the island narrowed to the
        // song's own size faster, and the last of the notch under it stuck out past both sides as a black line
        if (kind != null) underHangs = StripOn;
        if (underHangs && styleT.Value >= 0.5) w = Math.Min(w, Math.Max(2 * r, box.W - 2 * (UnderEar + Math.Min(Radius, box.H / 2))));
        underX = underFrom == null ? 1 : Ux.AnimFrom("under:x", 0, 1, SpringSpec.Content);
        if (underX > 0.99f) underFrom = null;
        underK = k; underR = r; underNotch = styleT.Value >= 0.5;
        // the notch hangs from the strip, one shape with it (its ears where they meet), and opens downward; the pill
        // is its own, a little below, growing in from 97% as it fades in
        underNow = underNotch ? new Box(CX - w / 2, box.Bottom - 0.5f, w, h) : new Box(CX - w / 2, box.Bottom + 6 - (1 - k) * 6, w, h).Scale(0.97f + 0.03f * k);
        underBox = underNow;
    }

    ID2D1PathGeometry UnderNotch() => NotchGeometry(new Box(underNow.X, underNow.Y, underNow.W, Math.Max(1, underNow.H * underK)), underR, fromScreenEdge: false);

    void DrawUnderBody(Canvas c, Box strip, float vis, float glass)
    {
        if (underK < 0.01f || !underNotch) return;
        using var geo = UnderNotch();
        // both see-through, the two would be twice as dark along the line where they overlap
        if (glass > 0.001f) c.ClipRect(new Box(underNow.X - 20, strip.Bottom, underNow.W + 40, underNow.H + 20));
        c.Push(null, vis * Tint(glass));
        // in the theme's own body, so it reads as part of the strip it hangs from (Graphite's grey, Tinted's wash)
        FillBody(c, geo, underNow, strip);
        c.Pop();
        if (glass > 0.001f) c.Unclip();
    }

    void DrawUnder(Canvas c, Box box, float vis, float glass)
    {
        if (underK < 0.01f) return;
        var b = underNow; float k = underK, x = underX, r = underR;
        if (underNotch)
        {
            using var geo = UnderNotch();
            // below the strip's edge only: the song's fill reaches up past the row, and over the seam it covered the glow
            c.ClipRect(new Box(b.X - 20, box.Bottom, b.W + 40, b.H + 20));
            c.Push(geo, k * vis);
            RowShape = ShapeWithEars(new Box(b.X, b.Y, b.W, Math.Max(1, b.H * k)), true);
            DrawUnderContent(c, b, x);
            c.Pop();
            c.Unclip();
        }
        else
        {
            using var pill = PillGeometry(b, r);
            c.Push(null, k * vis * Tint(glass));
            FillBody(c, pill, b, box);
            c.Pop();
            c.Push(null, k * vis);
            c.Stroke(b, Col.White.A(0.08f), r, 1.5f);
            c.Pop();
            c.Push(pill, k * vis);
            RowShape = b;
            DrawUnderContent(c, b, x);
            c.Pop();
        }
    }

    /// <summary>
    /// The whole shape a row is drawn in, edge to edge: in the notch style its ears too (they curve out past its sides
    /// where it meets the screen's edge). The song's progress fill and its pause dimming cover all of it; they stopped
    /// at the content's edge, which left the ears and the corners black.
    /// </summary>
    internal Box RowShape { get; private set; }
    static Box ShapeWithEars(Box b, bool notch)
    {
        if (!notch) return b;
        float ear = Math.Min(10, b.H * 0.35f);
        return new Box(b.X - ear, b.Y, b.W + 2 * ear, b.H);
    }

    string underFrom;
    /// <summary>The pill's content, crossfading from what it showed before (<paramref name="x"/> 0 to 1).</summary>
    void DrawUnderContent(Canvas c, Box b, float x)
    {
        if (underFrom != null && x < 0.99f) P.Compact.DrawUnder(this, c, Ux, b, 1 - x, underFrom);
        P.Compact.DrawUnder(this, c, Ux, b, x, underShown);
    }

    bool traveling;
    /// <summary>
    /// Moves the island to another screen with a slide: up and off this one, then <paramref name="move"/> (the window
    /// placed there), then down into place, as when it shows again after hiding. It used to jump.
    /// </summary>
    public void Travel(Action move)
    {
        if (traveling) return;
        traveling = true; Retarget();
        Ui.After(Cfg.ReduceMotion ? 0.05 : 0.3, () =>
        {
            Ui.Guard("travel", move);
            traveling = false; Retarget();
        });
    }
    public bool Traveling => traveling;

    /// <summary>Where the island rests while something keeps it aside: the strip, if it's up, else nothing.</summary>
    Mode AsideMode => StripOn && LaptopPresent && !Exclusive ? Mode.Rest : Mode.Off;
    /// <summary>Whether a notification would actually appear (mirrors the check in Alert).</summary>
    public bool CanShowAlerts => !Exclusive && (!Blocked || (Cfg.AlertsOverFullscreen && Fullscreen && LaptopPresent) || (StackUnder && LaptopPresent));

    /// <summary>Hotkey: show if hidden, hide if shown.</summary>
    public void Toggle()
    {
        if (Blocked) return;
        if (IsAside) ComeBackFromAside("toggle");
        else if (Mode == Mode.Hidden) { MarkActive(); SetMode(Mode.Rest, "toggle"); }
        else { RevealSuppressed = true; SetMode(Mode.Hidden, "toggle"); }
    }

    public void Reveal(string why)
    {
        if (IsAside) ComeBackFromAside(why);
        if (Mode != Mode.Hidden) return;
        MarkActive();
        SetMode(Mode.Rest, why);
    }

    /// <summary>
    /// Isola started while it's already running: the island opens, to show where it is. Nobody pointed at it, so it
    /// closes by itself unless the pointer comes (it stayed open over everything until it was hovered and left).
    /// </summary>
    public void SecondLaunch()
    {
        Reveal("second launch");
        if (Mode != Mode.Rest) return;
        Expand();
        if (Mode != Mode.Expanded) return;
        Ui.Cancel(ref collapseTimer);
        collapseTimer = Ui.After(TouchIdleClose, () => { if (!Hovering && !KeyboardTaken && Mode == Mode.Expanded) CloseToRest("nobody came"); });
    }

    // ---- live activity hooks ------------------------------------------------

    /// <summary>
    /// What the island shows changed (another app's media, a download starting). At rest that can change the
    /// page; open, it can change the height: switching to Spotify adds its volume row, and without re-sizing
    /// the island squeezed the row against the controls until it was closed and opened again.
    /// </summary>
    List<string> runningWas = new();

    public void ActivityChanged()
    {
        lastChangeAt = Clock.Now;
        CheckHeld();
        // media starting brings back an island that tucked itself away after inactivity (and "Stay while media
        // plays" keeps it, or with that off it hides again after the inactivity time); one hidden by hand stays hidden
        bool playingNow = Svc?.Media?.Current is { Playing: true };
        NotePause(Svc?.Media?.Current);
        // played again after a pause or its end (the same media, not another track or app taking the pill): the
        // pill's play sign shows for a moment
        var cur = Svc?.Media?.Current;
        if (cur != null && cur.SessionId == signFor && cur.Playing && !signWasPlaying) PlaySignAt = Clock.Now;
        signFor = cur?.SessionId; signWasPlaying = cur?.Playing ?? false;
        // ended: the pill holds its check for a minute, then lets the media go (looked at again then)
        Ui.Cancel(ref endedTimer);
        if (Svc?.Media?.Current is { Playing: false, Ended: true } em && !double.IsNaN(em.EndedAt))
        {
            double left = em.EndedAt + MediaShown.EndedFor - Clock.Now;
            if (left > 0) endedTimer = Ui.After(left + 0.05, ActivityChanged);
        }
        // the same for something new in the pill (a meeting about to start, a timer, a download, an agent working)
        var running = CompactPage.Running(this);
        string started = running.FirstOrDefault(k => !runningWas.Contains(k));
        runningWas = running;
        if (playingNow && !mediaWasPlaying && Mode == Mode.Hidden && HiddenByItself)
        { MarkActive(); SetMode(Mode.Rest, "media started"); }
        else if (started != null && Mode == Mode.Hidden && HiddenByItself)
        { MarkActive(); SetMode(Mode.Rest, started + " started"); }
        else if (started != null && Mode == Mode.Alert && hiddenBeforeTransient && HiddenByItself)
        { MarkActive(); hiddenBeforeTransient = false; Log.D("island", started + " started under a notice: the island stays out after it"); }
        // it started while a notice was over the tucked-away island: when the notice goes, the island stays out
        // (it went back to hidden, and a video played ten minutes with the island out of sight)
        else if (playingNow && !mediaWasPlaying && Mode == Mode.Alert && hiddenBeforeTransient && HiddenByItself)
        { MarkActive(); hiddenBeforeTransient = false; Log.D("island", "media started under a notice: the island stays out after it"); }
        mediaWasPlaying = playingNow;
        if (Mode is Mode.Rest or Mode.Peek or Mode.Expanded) Retarget();
        else Host.RequestFrame();
    }
    internal double TargetHeight => H.Target;
    /// <summary>How much taller the island is heading for than it is right now (negative while it shrinks).</summary>
    internal float HeightToGo => (float)(H.Target - H.Value);
    /// <summary>The island's height right now, as it animates.</summary>
    internal float CurrentHeight => (float)H.Value;
    internal float CurrentWidth => (float)W.Value;
    internal double TargetWidth => W.Target;

    public void TrackChanged(MediaInfo old, MediaInfo now)
    {
        // the pill already showing this app's music: the next song (or a skip) changes the title in it; the
        // popup is for a listening session starting, or the island tucked away. It used to pop out at every
        // song, as if the music had only just started.
        inPill = Mode == Mode.Rest && page == P.Compact && P.Compact.Kind == "media" && old != null && now != null && old.AppName == now.AppName;
        UpdateGlowColors();
        // Media turned off while running: the media service carries on until the next launch, and its songs popped
        // out with Media off
        if (!Cfg.Media) return;
        Ux.Kick("trackbump", 1);
        if (Blocked) return;
        if (Mode == Mode.Rest) { Retarget(); squish.Kick(-2.2); }
        if (Cfg.ShowOnTrackChange && now != null && now.Playing && !string.IsNullOrEmpty(now.Title))
        {
            // announced once it has settled (see Announce): as soon as it's heard, or after TrackSettle
            Ui.Cancel(ref trackTimer);
            trackSince = Clock.Now;
            trackTimer = Ui.After(TrackQuick, AnnounceWhenSettled);
        }
    }

    // A website autoplaying silent previews (hovering videos on a profile page)
    // opens and closes a media session every few hundred milliseconds, and
    // "what's playing" flipped between it and Spotify each time: every flip was
    // a popup, the site's placeholder title included, Spotify's track again and
    // again. A track is now announced only once it has played for a moment,
    // never as a site's placeholder, once per track in a while, and with a
    // gap between announcements.
    internal const double TrackSettle = 1.5, TrackGap = 8, TrackForget = 600;
    /// <summary>
    /// The soonest a track is announced: once its sound has been measured it's real playback, and a silent preview
    /// never is, so it doesn't wait out TrackSettle. It did: a video started on a quiet island showed in the pill,
    /// then popped out as Now Playing a second and a half later (2026-12-08). A track not heard yet still waits.
    /// </summary>
    internal const double TrackQuick = 0.25;
    double trackSince;

    void AnnounceWhenSettled()
    {
        trackTimer = 0;
        double waited = Clock.Now - trackSince;
        var m = Svc?.Media?.Current;
        if (waited < TrackSettle - 1e-6 && !(m != null && Svc.Media.HeardNow(m)))
        {
            trackTimer = Ui.After(Math.Min(0.25, TrackSettle - waited), AnnounceWhenSettled);
            return;
        }
        Announce();
    }
    /// <summary>How far into a track it can be and still count as just started (a popup); further in, it was resumed.</summary>
    internal const double StartedWithin = 8;
    long trackTimer;
    bool inPill;
    double lastTrackAt = double.NegativeInfinity;
    readonly Dictionary<string, double> announced = new();

    internal static bool IsPlaceholder(MediaInfo m) => m == null || m.IsPlaceholder;

    void Announce()
    {
        trackTimer = 0;
        var m = Svc?.Media?.Current;
        double now = Clock.Now;
        if (m == null || !m.Playing || IsPlaceholder(m)) return;
        // only a song or video starting from its beginning: resuming one part way through (a paused video played
        // again, Spotify turned up from 0%) popped up as if it had just begun
        if (m.Duration > 0 && m.LivePosition(now) > TrackSettle + StartedWithin) return;
        // hidden or resting (the pill has one line: the popup shows the artists in full, then tucks away);
        // open or hovered, the track is already on screen
        if (Mode is not (Mode.Hidden or Mode.Rest) || Blocked) return;
        if (Mode == Mode.Rest && inPill) return;
        if (StripOn) return;   // with the strip up, the song in its pill changes in place
        // music you can't hear (Spotify playing at 0% in its own app) isn't announced: a video ending switched the
        // island to it, and every song after that popped out
        if (Svc?.Media is { } src && !src.Audible(m)) return;
        if (now - lastTrackAt < TrackGap) return;
        string key = m.AppName + "|" + m.Title + "|" + m.Artist;   // not the session: a reopened session is the same song
        if (announced.TryGetValue(key, out double at) && now - at < TrackForget) return;
        foreach (var old in announced.Where(kv => now - kv.Value >= TrackForget).Select(kv => kv.Key).ToList()) announced.Remove(old);
        announced[key] = now; lastTrackAt = now;
        if (aside) return;   // over what it made room for, a new song isn't worth coming back for
        // peek out with the new track, then tuck away again
        Alert(App.Alerts.Track(m.Title, m.Artist, m.Art, Hues(m.Palette)?[0] ?? Col.Hex(0x8b5cf6)));
    }

    public void UpdateGlowColors()
    {
        // hiding (or off), the glow keeps its colors while it fades with the island: re-picked as it slid away,
        // the song's colors turned to the theme's mid-slide. They're picked again when it comes back.
        if (Mode is Mode.Hidden or Mode.Off) return;
        Color4[] t = PaletteFor(Cfg.GlowColors, Cfg.GlowCustom);
        var m = Svc?.Media?.Current;
        // paused still counts: the cover is still what the island is about until
        // the media ends or closes (opened on Now Playing, an ended song is still
        // what's shown); hello always gets aurora
        bool mediaRecent = MediaShown.Showing(m, Clock.Now) || (m != null && Mode == Mode.Expanded);
        // a notification or call on screen lends the glow its app's colors;
        // when it goes, the glow returns to the music (whatever is playing by then)
        var alertPalette = Mode == Mode.Alert ? CurrentAlert?.Palette : null;
        if (Cfg.GlowColors == "auto" && alertPalette is { Length: > 0 }) t = Three(alertPalette);
        else if (Cfg.GlowColors == "auto" && Mode != Mode.Hello && mediaRecent && ShowsMedia() && m.Palette is { Length: > 0 }) t = Three(m.Palette);
        glowTarget = t;
        Host.RequestFrame();
    }

    /// <summary>
    /// The island is showing the media: the pill with the song, the card on hover, or the island opened. Resting
    /// on its eyes (or the plain island) it isn't, and the glow returns to the theme's colors: a paused song's
    /// colors stayed on the eyes.
    /// </summary>
    internal bool ShowsMedia() => Cfg.Media && Mode switch
    {
        Mode.Peek or Mode.Expanded or Mode.Search => true,
        // a volume HUD over the rest keeps what the rest would have; a notice or a call is its own moment: its
        // app's colors if it brings them, the theme's if not (it had the song's), then back to the song when it goes
        // a volume HUD (the sound) keeps the song's colors; Caps Lock, the keyboard, the microphone and brightness
        // aren't about the song, and take the theme's, as the timer does
        Mode.Rest => P.Compact.HasActivity(this) && P.Compact.Kind == "media",
        Mode.Hud => CurrentHud.kind is HudKind.Volume or HudKind.Mute && P.Compact.HasActivity(this) && P.Compact.Kind == "media",
        Mode.Alert => CurrentAlert?.Kind == "track",   // a new song's popup is the media: its colors stay
        _ => false,
    };

    static Color4[] Three(Color4[] p) => new[] { p[0], p.Length > 1 ? p[1] : p[0], p.Length > 2 ? p[2] : (p.Length > 1 ? p[1] : p[0]) };

    /// <summary>Colors for an alert's glow: from its picture, for the kinds whose picture is an app icon or a caller.</summary>
    static void PaletteForAlert(Alert a)
    {
        if (a.Palette != null || a.Image == null || a.Kind is not ("notification" or "call")) return;
        try { a.Palette = Services.MediaService.PaletteOf(a.Image) ?? Array.Empty<Color4>(); }
        catch { a.Palette = Array.Empty<Color4>(); }
    }

    /// <summary>The color the first glow blob is heading to (tests read it).</summary>
    internal Color4 GlowTarget0 => glowTarget[0];

    public static Color4[] PaletteFor(string name, IList<string> custom = null) => name switch
    {
        "custom" when custom is { Count: >= 3 } => custom.Take(3).Select(h => ColorText.TryParse(h, out var c) ? c : Col.Hex(0x8b5cf6)).ToArray(),
        "sunset" => new[] { Col.Hex(0xff8a3d), Col.Hex(0xff3d77), Col.Hex(0xa23dff) },
        "ocean" => new[] { Col.Hex(0x00c2ff), Col.Hex(0x0066ff), Col.Hex(0x00ffc6) },
        "mono" => new[] { Col.Hex(0x9aa4b2), Col.Hex(0xe6e9ef), Col.Hex(0x9aa4b2) },
        _ => new[] { Col.Hex(0x14d4c4), Col.Hex(0x2f6bff), Col.Hex(0x8b5cf6) },   // aurora: the teal-blue-violet of the reference
    };

    // ---- transient: alerts and HUDs ----------------------------------------

    // A burst of notifications must neither flood the island for minutes nor
    // lose anything: while others wait, each shows briefly; past the newest few,
    // or after waiting a minute, they fold into one "N more notifications".
    internal const int BacklogLimit = 4;
    internal const double BriskSeconds = 3, StaleAfter = 60;
    /// <summary>Starts the capture tool: "screenshot", "text" or "color".</summary>
    public Action<string> StartCapture;
    /// <summary>Whether a screen recording is going (the shelf's capture button stops it then).</summary>
    public Func<bool> Recording;
    /// <summary>Settings' "Preview popups", reachable from search.</summary>
    public Action PreviewPopups;
    /// <summary>An alert came on screen / left it: the app plays its sound, and stops a looping one.</summary>
    public Action<Alert> SoundOn, SoundOff;
    /// <summary>The island was sent off by hand (Ctrl, a shake): whatever it's playing or saying stops too.</summary>
    public Action SentAway;
    /// <summary>A notice's key as someone puts it away (clicked, swiped, its app cleared it), rather than its time running out.</summary>
    public Action<string> PutAway;
    /// <summary>This one is being read out, or is about to be.</summary>
    public Func<string, bool> ReadOut;
    /// <summary>The longest a notice stays past its time for its voice.</summary>
    internal const double ForItsVoice = 12;
    /// <summary>
    /// Its time is up, but it's still being read out: it stays until that's over, so there's something to dismiss to
    /// stop the voice. Not when others wait: they'd come later and later.
    /// </summary>
    bool StillRead(Alert a, double shownAt) => a != null && ReadOut != null && Clock.Now - shownAt < a.Seconds + ForItsVoice
        && !alertQueue.Any(q => !q.Quiet) && ReadOut(a.Key);
    void Away(Alert a, string why) { if (a != null && why != "timeout" && PutAway != null) Ui.Guard("put away", () => PutAway(a.Key)); }
    /// <summary>What's being done here may be answered with a sound any moment.</summary>
    public Action SoundNear;
    /// <summary>
    /// The open island is in use, on a tab that may answer with a sound: the output is woken now. Bluetooth headphones
    /// take 0.4 s to wake, and the first "Nothing to add" came that much after the click; the next, with them awake, at
    /// once. Kept up for a minute after the last move or key, as the pointer can rest on a button before it's pressed.
    /// Not just for being open: a stream holds AirPods on this PC.
    /// </summary>
    void MayAnswer()
    {
        if (Mode != Mode.Expanded || SoundNear == null || !P.Dashboard.MayAnswer) return;
        answerUntil = Clock.Now + AnswerWithin;
        if (answerTimer == 0) StayNear();
    }
    void StayNear()
    {
        answerTimer = 0;
        if (Mode != Mode.Expanded || !(Hovering || KeyboardTaken || DragHover) || !P.Dashboard.MayAnswer || Clock.Now > answerUntil) return;
        SoundNear();
        answerTimer = Ui.After(4, StayNear);
    }
    internal const double AnswerWithin = 60;
    double answerUntil; long answerTimer;

    // ---- a notice while the island is open: a row at its bottom -------------------------------
    // It dropped in over the top of the island, on whatever you were doing there; and a timer's alarm or a call
    // took the island over and closed what you had open. Now everything comes in at the bottom, the island grows
    // a row for it, and its buttons (Copy, Answer, Again) work there.
    public Alert InlineAlert { get; private set; }

    // ---- a reply typed on a notice (a notification whose app takes the text) ----
    /// <summary>The reply's box, shared by the notice and the row at the bottom of the open island.</summary>
    public readonly TextBox ReplyBox = new() { MaxLength = 2000 };
    /// <summary>The reply's box has the keyboard.</summary>
    public bool ReplyFocused { get; private set; }
    Alert replyFor;
    /// <summary>The notice whose reply is being written (null when none).</summary>
    public Alert ReplyFocusedOn => replyFor;
    /// <summary>What's typed for this notice's reply so far.</summary>
    public string ReplyText(Alert a) => ReferenceEquals(replyFor, a) ? ReplyBox.Text : "";
    /// <summary>A reply is being written: the notice it's on waits (it doesn't time out mid-sentence).</summary>
    bool Typing => replyFor != null && (ReplyFocused || ReplyBox.Text.Length > 0) && (ReferenceEquals(replyFor, CurrentAlert) || ReferenceEquals(replyFor, InlineAlert));

    /// <summary>The reply's box takes the keyboard (a click on it).</summary>
    public void FocusReply(Alert a)
    {
        if (a?.Reply == null) return;
        if (!ReferenceEquals(replyFor, a)) { replyFor = a; ReplyBox.Set(""); }
        ReplyBox.Placeholder = a.Reply.Placeholder;
        ReplyBox.Submit = SendReply;
        ReplyBox.Escape = () => { ReplyFocused = false; DoneTyping(); Host.RequestFrame(); };
        ReplyFocused = true;
        TakeKeyboard();
        ReplyBox.Touch(Clock.Now);
        Host.RequestFrame();
    }

    /// <summary>Sends what's typed (Enter, or the notice's Send) and lets the notice go.</summary>
    public void SendReply()
    {
        var a = replyFor;
        string text = ReplyBox.Text.Trim();
        if (a?.Reply == null || text.Length == 0) return;
        Ui.Guard("reply", () => a.Reply.Send(text));
        ReplyBox.Set(""); ReplyFocused = false; replyFor = null;
        DoneTyping();
        if (ReferenceEquals(InlineAlert, a)) EndInline("replied");
        else if (ReferenceEquals(CurrentAlert, a)) EndTransient("replied");
    }

    /// <summary>The notice the reply was for has gone: the box lets the keyboard go.</summary>
    void ReplyGone(Alert a)
    {
        if (a == null || !ReferenceEquals(replyFor, a)) return;
        bool had = ReplyFocused;
        ReplyFocused = false; replyFor = null; ReplyBox.Set("");
        if (had) DoneTyping();
    }

    /// <summary>The app updated the notice while a reply was being typed on it (the next message of the same chat):
    /// what's typed goes on in the new one. It was cleared, and the keys went into a box no longer there.</summary>
    void ReplyMoves(Alert from, Alert to)
    {
        if (from == null || !ReferenceEquals(replyFor, from)) return;
        if (to.Reply != null) replyFor = to; else ReplyGone(from);
    }

    /// <summary>The room the notice row takes at the bottom of the open island.</summary>
    public const float InlineH = 72;
    /// <summary>The room the notice takes at the bottom of the open island: its row, and its own buttons' rows under it.</summary>
    public float InlineRoom => InlineAlert == null ? 0 : InlineH + (InlineAlert.ButtonRow ? AlertPage.RowH * AlertPage.ButtonRows(InlineAlert.Actions, InlineButtonsW).Count : 0)
        + (InlineAlert.Reply != null ? AlertPage.RowH : 0) + (InlineAlert.Progress >= 0 ? AlertPage.ProgressH : 0);
    // the width its buttons get: the open island's (Dashboard.Size) less the card's insets (16 a side) and theirs (11)
    float InlineButtonsW => Math.Min(620, Host.WindowWidth - 24) - 32 - 22;
    long inlineTimer;
    double inlineShownAt, inlineEndsAt;
    Box inlineBox;

    void ShowInline(Alert a)
    {
        InlineAlert = a;
        inlineShownAt = Clock.Now; inlineEndsAt = Clock.Now + InlineSeconds(a);
        PaletteForAlert(a);
        Ux.Forget("inline:in");
        Log.D("alert", $"{a.Kind} at the bottom of the open island");
        Play(a);
        if (a.Shown != null) Ui.Guard("alert shown", a.Shown);
        ArmInline(InlineSeconds(a));
        Retarget();
        Host.RequestFrame();
    }

    // a call stays until it's answered or gone, an alarm for its time; a notification only a moment (you're busy)
    static double InlineSeconds(Alert a) => a.Sticky ? (a.MaxSeconds > 0 ? a.MaxSeconds : 3600) : a.Priority >= 2 ? a.Seconds : Math.Min(a.Seconds, Math.Max(5, a.AtLeast));

    // it waits while the pointer is on it, as a notice does
    void ArmInline(double seconds)
    {
        Ui.Cancel(ref inlineTimer);
        inlineTimer = Ui.After(seconds, () => { if (InUse(Ux.PointerIn(inlineBox))) ArmInline(1.5); else if (StillRead(InlineAlert, inlineShownAt)) ArmInline(0.25); else EndInline("timeout"); });
    }

    /// <param name="requeue">it isn't over (a call, an alarm, one stepping aside for a more urgent one): it waits to show again</param>
    public void EndInline(string why, bool requeue = false)
    {
        var a = InlineAlert;
        if (a == null) return;
        InlineAlert = null;
        Ui.Cancel(ref inlineTimer);
        ReplyGone(a);
        if (!requeue) Away(a, why);
        Log.D("alert", $"{a.Kind} gone from the open island ({why})");
        if (SoundOff != null) Ui.Guard("alert sound", () => SoundOff(a));
        if (requeue) { if (a.Suspended != null) Ui.Guard("alert suspended", a.Suspended); alertQueue.Insert(0, a); }
        else if (a.Ended != null) Ui.Guard("alert ended", a.Ended);   // a timer's alarm stops here
        Retarget();
        Host.RequestFrame();
        Ui.Post(PumpAlerts);   // the next one waiting, if any
    }

    void DrawInline(Canvas c, Box box)
    {
        var al = InlineAlert;
        if (al == null || Mode is not Mode.Expanded) return;
        float a = Ux.AnimFrom("inline:in", 0, 1, SpringSpec.Content);
        // rises into the row the island grew for it at its bottom
        // its own buttons (a Windows notification's) in rows under its text, as on the notice
        var rows = al.ButtonRow ? AlertPage.ButtonRows(al.Actions, box.W - 32 - 22) : null;
        float progressH = al.Progress >= 0 ? AlertPage.ProgressH : 0, replyH = al.Reply != null ? AlertPage.RowH : 0;
        float extra = (rows == null ? 0 : AlertPage.RowH * rows.Count) + progressH + replyH;
        var b = new Box(box.X + 16, box.Bottom - 14 - 58 - extra + (1 - a) * 18, box.W - 32, 58 + extra);
        inlineBox = b;
        c.Push(null, a);
        // its corners follow the island's: 40 less the 16 it sits in from the edge
        c.Fill(b, Col.Hex(0x2c2c31), 24);   // a step lighter than the island: it sits on it
        c.Stroke(b, Col.White.A(0.1f), 24, 1);
        var top = new Box(b.X, b.Y, b.W, 58);   // the icon and text, above any buttons' rows
        var ib = new Box(b.X + 11, top.CY - 18, 36, 36);
        var img = Paint.Image(c, "inline:" + al.Key + al.Created, al.Image);
        if (img != null) c.Image(img, ib, 1, al.Kind == "call" ? 18 : 9);
        else
        {
            c.Fill(ib, Col.Legible(al.Accent, 0.22f), al.Kind == "call" ? 18 : 9);
            if (App.Alerts.Monogram(al) is { } ini) c.Text(ini, ib, ini.Length > 1 ? 13 : 15, Col.White, Vortice.DirectWrite.FontWeight.SemiBold, HAlign.Center);
            else c.Icon(al.Glyph == '\0' ? Glyph.Bell : al.Glyph, ib.CX, ib.CY, 16, Col.White);
        }
        // its buttons on the right (Copy, Answer and Decline, Again and Stop), as on the notice
        float right = b.Right - 12;
        var acts = new List<(Box box, AlertAction act)>();
        for (int k = al.ButtonRow ? -1 : Math.Min(al.Actions.Count, 2) - 1; k >= 0; k--)
        {
            var act = al.Actions[k];
            float bw = string.IsNullOrEmpty(act.Label) ? 34 : c.Measure(act.Label, 12.5f, Vortice.DirectWrite.FontWeight.SemiBold).w + 28;
            var bb = new Box(right - bw, top.CY - 16, bw, 32);
            acts.Insert(0, (bb, act));
            right = bb.X - 8;
        }
        float tx = ib.Right + 12, tw = right - 4 - tx;
        string sub = string.IsNullOrEmpty(al.Detail) ? al.Subtitle : string.IsNullOrEmpty(al.Subtitle) ? App.Alerts.OneLine(al.Detail) : al.Subtitle + " · " + App.Alerts.OneLine(al.Detail);
        c.Marquee(al.Title, new Box(tx, string.IsNullOrEmpty(sub) ? top.CY - 10 : b.Y + 9, tw, 20), 13.5f, Col.White, Vortice.DirectWrite.FontWeight.SemiBold, Clock.Now);
        c.Marquee(sub?.Replace('\n', ' ') ?? "", new Box(tx, b.Y + 30, tw, 18), 12, Col.White.A(0.6f), Vortice.DirectWrite.FontWeight.Medium, Clock.Now);
        var says = Ux.Add("inline:body", new Box(b.X + 5, b.Y + 5, right - b.X - 5, 48), () => { var open = ClickOpens(al); EndInline("dismissed"); open?.Invoke(); }, 19);
        says.KeysOnly = says.Keyed = true; says.Delete = () => EndInline("dismissed");
        // a click dismisses it (and opens what it's for, if anything)
        Ux.Add("inline:alert", b, () => { var open = ClickOpens(al); EndInline("dismissed"); open?.Invoke(); }, 24).Backing = true;
        if (rows != null || replyH > 0) Ux.Strip("inline:strip", new Box(b.X, top.Bottom - 8 + progressH, b.W, b.Bottom - top.Bottom + 8 - progressH));
        else if (acts.Count > 0) Ux.Strip("inline:strip", new Box(acts[0].box.X - 6, b.Y, b.Right - acts[0].box.X + 6, b.H));
        float under = top.Bottom - 4;
        if (progressH > 0) { AlertPage.DrawProgress(c, al, new Box(b.X + 11, under, b.W - 22, AlertPage.ProgressH), 1); under += progressH; }
        if (replyH > 0) { AlertPage.DrawReply(this, c, Ux, al, new Box(b.X + 11, under, b.W - 22, 32), 1, "inline:reply"); under += replyH; }
        if (rows != null)
            AlertPage.DrawButtonRows(c, Ux, al, rows, new Box(b.X + 11, under, b.W - 22, AlertPage.RowH * (rows.Count - 1) + 32), 1,
                act => { Ui.Guard("alert action", act.Run); if (InlineAlert == al) EndInline("action"); }, "inline:row");
        for (int k = 0; k < acts.Count; k++)
        {
            var (bb, act) = acts[k];
            string zid = "inline:act" + k;
            Ux.Add(zid, bb, () => { act.Run?.Invoke(); if (InlineAlert == al) EndInline("action"); }, 16);
            float hv = Ux.HoverT(zid);
            var fill = act.Primary ? Col.Legible(act.Tint.A > 0 ? act.Tint : Col.Hex(0x0a84ff), 0.2f).A(0.85f + 0.15f * hv) : Col.White.A(0.12f + 0.08f * hv);
            c.Fill(bb, fill, 16);
            // a light button (Stop's white) gets dark text: white on it couldn't be read
            var ink = act.Primary && 0.299f * fill.R + 0.587f * fill.G + 0.114f * fill.B > 0.6f ? Col.Hex(0x1c1c1e) : Col.White;
            if (string.IsNullOrEmpty(act.Label)) c.Icon(act.Glyph, bb.CX, bb.CY, 14, ink);
            else c.Text(act.Label, bb, 12.5f, ink, Vortice.DirectWrite.FontWeight.SemiBold, HAlign.Center, VAlign.Middle);
        }
        c.Pop();
    }

    // ---- what showed this session (the Recent tab) -------------------------------------------
    public readonly List<(Alert alert, DateTime at)> History = new();
    internal const int HistoryMax = 300;

    void Remember(Alert a)
    {
        if (a.Kind is "hud" || a.Key == "updated") return;
        // the same notice updated in place (a download's, a count) is one entry
        if (a.Key != "" && History.Count > 0 && History[^1].alert.Key == a.Key) History[^1] = (a, DateTime.Now);
        else History.Add((a, DateTime.Now));
        if (History.Count > HistoryMax) History.RemoveAt(0);
    }
    public IReadOnlyList<Alert> QueuedAlerts => alertQueue;
    double alertShownAt, transientEndsAt;

    public void Alert(Alert a)
    {
        if (a == null) return;
        a.Created = Clock.Now;
        // The log is attached to reports: a notice's words go in it only where they're Isola's own about the computer
        // (the battery, a device, the timer). A reminder, a meeting, a downloaded file's name, text copied off the
        // screen or a script's message are the person's: what kind it was, and no more. Notifications and calls say
        // which app; an agent's names the agent and what it wants, never the command.
        Log.I("alert", a.Kind is "notification" or "call" or "summary" ? $"{a.Kind} from {a.Subtitle}" : a.Kind == "agent" ? $"agent: {a.Title}"
            : a.Kind is "battery" or "bluetooth" or "airpods" or "audio" or "display" or "timer" or "privacy" ? $"{a.Kind}: {a.Title} | {a.Subtitle}" : $"{a.Kind} ({a.Key.Split(':')[0]})");
        if (Hold(a)) return;
        // with the strip up, nothing covers it: a notification, a call, the timer, a device all come in the pill
        // under it, one line each, and the strip stays (a new song's popup isn't needed: its pill changes in place)
        if (StackUnder)
        {
            if (a.Kind == "track") return;
            Remember(a);
            EnqueueUnder(a);
            return;
        }
        alertQueue.RemoveAll(q => q.Key == a.Key && a.Key != "");   // (first: "Making the GIF" came back after its GIF was ready)
        if (!CanShowAlerts && a.Priority < 2) { Log.D("alert", "suppressed (island off)"); return; }
        Remember(a);
        if (Exclusive)
        {
            Enqueue(a); Play(a);
            Ui.After(HeardFor, () => { if (alertQueue.Contains(a) && SoundOff != null) Ui.Guard("alert sound", () => SoundOff(a)); });
            return;
        }
        // the open tab's own list shows it, with the same words and buttons: the sound, and no second copy under it
        if (a.ListedOn != null && Mode == Mode.Expanded && a.ListedOn == P.Dashboard.CurrentTabId)
        {
            alertQueue.RemoveAll(q => q.Key == a.Key && a.Key != "");
            Play(a);
            return;
        }
        alertQueue.RemoveAll(q => q.Key == a.Key && a.Key != "");
        if (InlineAlert != null && InlineAlert.Key == a.Key && a.Key != "" && Mode == Mode.Expanded)
        { ReplyMoves(InlineAlert, a); InlineAlert = a; ArmInline(InlineSeconds(a)); Host.RequestFrame(); return; }
        if (CurrentAlert != null && CurrentAlert.Key == a.Key && a.Key != "" && Mode == Mode.Alert)
        {
            ReplyMoves(CurrentAlert, a);
            CurrentAlert = a; PaletteForAlert(a); UpdateGlowColors(); Ux.Kick("alertbump", 1); squish.Kick(-1.5); alertShownAt = Clock.Now; ArmTransient(a.Sticky ? a.MaxSeconds : a.Seconds); Retarget(); return;
        }
        Enqueue(a);
        Fold();
        PumpAlerts();
        Hurry();
    }

    // ---- held while you're focused ----------------------------------------
    // With the setting on, while media plays or a game or video is fullscreen on any screen, notifications,
    // calls and notices wait (in Recent at once) and come back as one summary when it stops, when fullscreen
    // ends, or when the island is used. A timer you set and low battery never wait.

    /// <summary>A game or video fullscreen on any screen (the app looks); with <see cref="Fullscreen"/> only the island's.</summary>
    public bool AnyFullscreen { get; private set; }
    readonly List<Alert> held = new();
    readonly HashSet<Alert> heldOver = new();   // held calls that ended while waiting: missed
    long releaseTimer;
    public IReadOnlyList<Alert> HeldAlerts => held;

    // focused until both are over: the media stopped and nothing fullscreen (a paused video left fullscreen still holds)
    bool BusyFocused => Cfg.HoldWhileFocused && (Svc?.Media?.Current is { Playing: true } || AnyFullscreen || Fullscreen || StripInGame);
    /// <summary>Holding notices: Windows' Focus is on, or (with the setting) media plays or something is fullscreen.</summary>
    public bool Focused => WindowsFocus || BusyFocused || Prompting;
    /// <summary>The teleprompter is up: notices wait until it's closed, as they do for Windows' Focus.</summary>
    public bool Prompting => Mode == Mode.Expanded && P.Dashboard.Prompting;
    /// <summary>Windows' Focus (do not disturb) is on: notices wait, as Windows' own banners do; calls still ring.</summary>
    public bool WindowsFocus { get; private set; }

    public void SetWindowsFocus(bool on)
    {
        if (WindowsFocus == on) return;
        WindowsFocus = on;
        Log.I("island", on ? "Windows' Focus started: notices wait" : "Windows' Focus ended");
        CheckHeld();
    }

    static bool Holdable(Alert a) => a.Kind == "call" || (a.Priority < 2 && a.Kind is not ("track" or "hud") && a.Sound != Services.Sounds.Low);

    bool Hold(Alert a)
    {
        // the island being used isn't being focused elsewhere: shown as usual
        // the teleprompter is the island in use, but for reading a script: nothing comes over it, not even a call
        if (!Focused || !Holdable(a) || (a.Kind == "call" && !BusyFocused && !Prompting) || (Mode is Mode.Peek or Mode.Expanded or Mode.Search && !Prompting)) return false;
        Remember(a);
        held.RemoveAll(h => h.Key == a.Key && a.Key != "");
        held.Add(a);
        Log.D("alert", $"held while focused ({held.Count} waiting)");
        return true;
    }

    public void SetAnyFullscreen(bool on)
    {
        if (AnyFullscreen == on) return;
        AnyFullscreen = on;
        Log.D("island", on ? "something is fullscreen on a screen" : "nothing fullscreen on any screen");
        CheckHeld();
    }

    /// <summary>Focus over (media stopped, fullscreen ended, the setting off): what waited comes back, a beat later.</summary>
    void CheckHeld()
    {
        if (held.Count == 0 || Focused) { Ui.Cancel(ref releaseTimer); return; }
        if (releaseTimer != 0) return;
        // a skip or a seek reports paused for a moment: that isn't the media stopping
        releaseTimer = Ui.After(1.5, () => { releaseTimer = 0; if (!Focused) ReleaseHeld("focus ended"); });
    }

    public void ReleaseHeld(string why)
    {
        Ui.Cancel(ref releaseTimer);
        if (held.Count == 0) return;
        var all = held.ToList(); held.Clear();
        // a call still ringing comes in as itself; everything else is one summary (or itself, when it's alone)
        var live = all.Where(a => a.Sticky && !heldOver.Contains(a)).ToList();
        var rest = all.Except(live).ToList();
        bool missed(Alert a) => a.Kind == "call";
        heldOver.Clear();
        Log.I("alert", $"focus over ({why}): {rest.Count} waited, {live.Count} still live");
        foreach (var a in live) { a.Created = Clock.Now; Enqueue(a); }
        // cut short as you started, a while ago: its whole turn again (after a quick look away, what was left of it)
        foreach (var a in rest) if (a.FullSeconds > 0 && Clock.Now - a.Created > StaleAfter) a.Seconds = a.FullSeconds;
        if (rest.Count == 1 && !missed(rest[0])) { rest[0].Created = Clock.Now; Enqueue(rest[0]); }
        else if (rest.Count > 0)
        {
            foreach (var a in rest) if (a.Ended != null) Ui.Guard("alert ended", a.Ended);
            Enqueue(FocusSummary(rest));
        }
        PumpAlerts();
    }

    /// <summary>
    /// The app a notification came from, as a summary names it: a phone's app relayed by Phone Link ("Messages ·
    /// Phone Link") is the same app as on the PC, so a text from the phone and one from the PC read "Messages" once,
    /// not "Messages, Messages · Phone Link".
    /// </summary>
    internal static string AppName(string subtitle) =>
        subtitle != null && subtitle.EndsWith(" · Phone Link", StringComparison.Ordinal) ? subtitle[..^" · Phone Link".Length] : subtitle;

    /// <summary>Recent, from a summary's click: what still waited is in it, so it doesn't come up again one by one after.</summary>
    void OpenRecent()
    {
        foreach (var q in alertQueue.Where(q => q.Kind == "notification").ToList())
        {
            alertQueue.Remove(q);
            if (q.Ended != null) Ui.Guard("alert ended", q.Ended);
        }
        Expand(P.Dashboard.TabIndex("recent"));
    }

    Alert FocusSummary(List<Alert> rest)
    {
        static string From(Alert a) => a.Kind switch { "notification" => AppName(a.Subtitle), "call" => "Missed call", _ => a.Title };
        var sum = new Alert
        {
            Key = "focus:summary", Kind = "summary", Glyph = Glyph.Bell, Accent = Col.Hex(0x0a84ff), Seconds = 6, Created = Clock.Now,
            Sound = Services.Sounds.Notice, Folded = rest.Count, Opens = OpenRecent,
        };
        sum.FoldedFrom.AddRange(rest.Select(From).Where(s => !string.IsNullOrEmpty(s)));
        var from = sum.FoldedFrom.Distinct().ToList();
        sum.Title = $"{rest.Count} while you were focused";
        sum.Subtitle = string.Join(", ", from.Take(3)) + (from.Count > 3 ? $" +{from.Count - 3}" : "");
        sum.Detail = "All of them are in Recent";
        return sum;
    }

    /// <summary>Highest priority first; equal priorities keep their order of arrival, those that go <see cref="Alert.Next"/> before the rest.</summary>
    void Enqueue(Alert a)
    {
        int i = alertQueue.FindIndex(q => q.Priority < a.Priority || a.Next && !q.Next && q.Priority == a.Priority);
        if (i < 0) alertQueue.Add(a); else alertQueue.Insert(i, a);
    }

    /// <summary>Notices already seen, then held back for a good while (the strip hidden over a game): not news anymore.
    /// One that waits for an answer still does.</summary>
    void DropSeen() => alertQueue.RemoveAll(q => q.Priority < 2 && !q.Sticky && !double.IsNaN(q.FirstShown) && Clock.Now - q.Created > StaleAfter);

    /// <summary>Folds stale notifications, and all but the newest few, into one summary.</summary>
    void Fold()
    {
        DropSeen();
        // (Preview popups' samples, all queued at once, show one by one: never folded for waiting their turn)
        var waiting = alertQueue.Where(q => q.Kind == "notification" && !q.Sticky && !q.Next && !q.Key.StartsWith("preview:")).ToList();
        var stale = waiting.Where(q => Clock.Now - q.Created > StaleAfter).ToList();
        var fresh = waiting.Except(stale).ToList();
        var fold = stale.Concat(fresh.Take(Math.Max(0, fresh.Count - BacklogLimit))).ToList();
        if (fold.Count == 0) return;
        int at = alertQueue.IndexOf(fold.OrderBy(alertQueue.IndexOf).First());
        foreach (var f in fold) alertQueue.Remove(f);
        var sum = alertQueue.FirstOrDefault(q => q.Key == "notif:summary");
        if (sum == null)
        {
            sum = new Alert { Key = "notif:summary", Kind = "summary", Glyph = Glyph.Bell, Accent = Col.Hex(0x0a84ff), Seconds = 4, Created = Clock.Now, Sound = Services.Sounds.Notification };
            alertQueue.Insert(Math.Min(at, alertQueue.Count), sum);
        }
        sum.Opens = OpenRecent;
        sum.Folded += fold.Count;
        sum.FoldedFrom.AddRange(fold.Select(f => AppName(f.Subtitle)).Where(s => !string.IsNullOrEmpty(s)));
        sum.FoldedAloud.AddRange(fold.Where(f => !f.Unsaid).Select(f => AppName(f.Subtitle) ?? ""));
        var apps = sum.FoldedFrom.Distinct().ToList();
        sum.Title = sum.Folded == 1 ? "1 more notification" : $"{sum.Folded} more notifications";
        sum.Subtitle = apps.Count == 0 ? "" : string.Join(", ", apps.Take(3)) + (apps.Count > 3 ? $" +{apps.Count - 3}" : "");
        sum.Detail = "All of them are in Recent";
        Log.D("alert", $"folded {fold.Count} notification(s) into the summary ({sum.Folded} in all)");
    }

    /// <summary>While others wait, a showing notification makes way after a few seconds.</summary>
    void Hurry()
    {
        if (Mode != Mode.Alert || CurrentAlert == null || CurrentAlert.Sticky || CurrentAlert.Kind is not ("notification" or "summary")) return;
        if (!alertQueue.Any(q => q.Priority <= CurrentAlert.Priority)) return;
        double left = transientEndsAt - Clock.Now, brisk = Math.Max(0.8, Math.Max(BriskSeconds, CurrentAlert.AtLeast) - (Clock.Now - alertShownAt));
        if (brisk < left) ArmTransient(brisk);
    }

    /// <summary>A notification Windows no longer has: off the island, and kept in Recent without its buttons.</summary>
    public void NotificationGone(string key)
    {
        foreach (var (a, _) in History) if (a.Key == key) a.Gone = true;
        DismissAlert(key);
        Host.RequestFrame();
    }

    /// <summary>Opens a link the system's way (a browser, or Teams or Zoom for their own links); the tests watch it.</summary>
    public Action<string> OpenLink = url => Services.Shell.Open(url);

    /// <summary>Joins a meeting: its link opened, the island back to rest.</summary>
    public void Join(string url)
    {
        if (string.IsNullOrEmpty(url)) return;
        Log.I("calendar", "joining a meeting");
        OpenLink(url);
        CloseToRest("joined a meeting");
    }

    public void DismissAlert(string key)
    {
        if (PutAway != null) Ui.Guard("put away", () => PutAway(key));   // its time on screen may be over, and its voice not
        underQueue.RemoveAll(q => q.Key == key);
        if (UnderAlert?.Key == key) EndUnderAlert("dismissed");
        alertQueue.RemoveAll(q => q.Key == key);
        foreach (var h in held) if (h.Key == key) heldOver.Add(h);
        // also when the island was opened over it: the call ended, so it's gone
        if (CurrentAlert?.Key == key && Mode != Mode.Hud) EndTransient("dismissed");
        if (InlineAlert?.Key == key) EndInline("dismissed");   // the call ended while it showed in the open island
    }

    void PumpAlerts()
    {
        Fold();
        if (alertQueue.Count == 0) return;
        // stepped aside for a fullscreen app: they wait until it's over. The strip hidden with its key took its notice
        // out from under it and showed it in full over the game. (A call or an alarm still shows.)
        if (Exclusive || !CanShowAlerts && alertQueue.All(q => q.Priority < 2)) return;
        // one that made way comes back after what came meanwhile, whatever its rank
        var next = alertQueue.FirstOrDefault(q => !q.Quiet);
        if (next == null)
        {
            if (Mode == Mode.Alert && CurrentAlert != null || Mode == Mode.Expanded && InlineAlert != null) return;
            next = alertQueue[0];
        }
        // the island open on a tab or in search: a banner drops in at its top instead of the notice waiting
        // unseen until it closed; hovering the pill isn't being busy (and hovering a notice pauses it anyway)
        // typing in search: notices wait until it closes (a banner dropped over the field you were typing in);
        // the bar says how many are waiting
        if (Mode == Mode.Search && next.Priority < 2) return;
        if (Mode is Mode.Expanded)
        {
            // one at a time; a more urgent one (a call, an alarm) puts the current one back to follow it
            if (InlineAlert != null)
            {
                if (next.Priority <= InlineAlert.Priority)
                {
                    if (Waiting(InlineAlert, alertQueue, inlineShownAt, InUse(Ux.PointerIn(inlineBox)), PumpAlerts) is not { } brief) return;
                    var stays = InlineAlert;
                    alertQueue.Remove(brief);
                    EndInline("makes way", true);
                    alertQueue.Remove(stays);
                    ComeBack(stays, alertQueue, inlineEndsAt);
                    ShowInline(brief);
                    return;
                }
                var cut = InlineAlert;
                alertQueue.Remove(next);
                EndInline("steps aside", true);
                alertQueue.Remove(cut); alertQueue.Insert(0, cut);
                alertQueue.Insert(0, next);
                next = alertQueue[0];
            }
            alertQueue.Remove(next);
            ShowInline(next);
            return;
        }
        if (Mode == Mode.Alert && CurrentAlert != null)
        {
            var cut = CurrentAlert;
            if (next.Priority <= cut.Priority)
            {
                // let the current one finish; one that waits for an answer makes way for a brief one
                if (Waiting(cut, alertQueue, alertShownAt, InUse(Hovering), PumpAlerts) is not { } brief) return;
                next = brief;
                ComeBack(cut, alertQueue, transientEndsAt);
            }
            else
            {
                // Something more urgent: the current alert steps aside and comes back
                // after it. It used to be dropped, never shown again.
                int i = alertQueue.FindIndex(1, q => q.Priority <= cut.Priority);
                alertQueue.Insert(i < 0 ? alertQueue.Count : i, cut);
            }
            Log.D("alert", $"{cut.Kind} steps aside for {next.Kind}");
            if (cut.Suspended != null) Ui.Guard("alert suspended", cut.Suspended);
            if (SoundOff != null) Ui.Guard("alert sound", () => SoundOff(cut));
        }
        // a call or a timer over search: what was typed is kept, and it comes back after
        if (Mode == Mode.Search)
        {
            P.Search.Keep(Clock.Now);
            searchResume = true; searchLeftAt = Clock.Now;
            Ui.Post(() => fgAtInterrupt = Host.Foreground());   // once the keyboard has gone back
        }
        alertQueue.Remove(next);
        EnterTransient();
        CurrentAlert = next;
        alertShownAt = Clock.Now;
        if (Blocked) Host.SetShown(true);
        SetMode(Mode.Alert, "alert " + next.Kind);
        PaletteForAlert(next);
        UpdateGlowColors();
        squish.Kick(-2.5);
        bool others = next.Kind is "notification" or "summary" && alertQueue.Any(q => q.Priority <= next.Priority);
        ArmTransient(next.Sticky ? next.MaxSeconds : others ? Math.Min(next.Seconds, Math.Max(BriskSeconds, next.AtLeast)) : Math.Max(next.Seconds, next.ReadFor));
        if (next.Shown != null) Ui.Guard("alert shown", next.Shown);
        Play(next);
    }

    // ---- making way ---------------------------------------------------------
    // A notice that stays until it's answered (a reminder, an app's own reminder, an agent asking for permission) can
    // be up for ten minutes. Everything that came meanwhile waited behind it with no sign of it: messages went unseen.
    // After its moment it steps aside for each brief one, and comes back, without its sound, for the time it had left.

    /// <summary>How long a notice that waits for an answer is up, at least, before it makes way for a brief one.</summary>
    internal const double StickyTurn = 4;
    long wayTimer;

    /// <summary>The notice to show in place of <paramref name="up"/> now (a brief one, or another that waits for an
    /// answer and hasn't been seen yet: a second reminder sat unseen behind the first), or null: none waits, it isn't one to
    /// make way (a call never does), or it's in use or hasn't had its moment (looked at again when it has).</summary>
    Alert Waiting(Alert up, List<Alert> queue, double shownAt, bool inUse, Action again)
    {
        if (!up.Sticky || up.Kind == "call" || queue.FirstOrDefault(q => !q.Quiet) is not { } brief) return null;
        double wait = inUse ? 1.5 : StickyTurn - (Clock.Now - shownAt);
        if (wait <= 0.01) return brief;
        Ui.Cancel(ref wayTimer);
        wayTimer = Ui.After(wait, again);
        return null;
    }

    /// <summary>Back in the queue behind the brief ones, for the time it had left.</summary>
    void ComeBack(Alert a, List<Alert> queue, double endsAt)
    {
        a.Quiet = true;
        if (a.MaxSeconds > 0) a.MaxSeconds = Math.Max(StickyTurn, endsAt - Clock.Now);
        queue.Insert(queue.FindLastIndex(q => !q.Sticky) + 1, a);
    }

    public void Hud(HudKind kind, float value, string label = null)
    {
        if (!StackUnder && Blocked) return;   // with the strip up it goes under the strip (fullscreen or not)
        if (Mode is Mode.Expanded or Mode.Search or Mode.Hello) return;
        if (Mode == Mode.Alert) return;          // an alert outranks a volume tick
        if (StackUnder)
        {
            // the volume, Caps Lock, the microphone: a line under the strip for a moment, the strip staying
            UnderHud = (kind, value, label);
            Ui.Cancel(ref underHudTimer);
            underHudTimer = Ui.After(kind is HudKind.CapsLock or HudKind.Layout ? 1.6 : 1.8, () => { UnderHud = null; ActivityChanged(); });
            ActivityChanged();
            return;
        }
        bool already = Mode == Mode.Hud && CurrentHud.kind == kind;
        CurrentHud = (kind, value, label);
        if (!already) { EnterTransient(); SetMode(Mode.Hud, "hud " + kind); UpdateGlowColors(); }
        else Host.RequestFrame();
        ArmTransient(kind is HudKind.CapsLock or HudKind.Layout ? 1.6 : 1.8);
    }

    bool searchResume; double searchLeftAt; nint fgAtInterrupt;
    internal const double ResumeSearchWithin = 60;

    void EnterTransient()
    {
        if (Mode is not (Mode.Alert or Mode.Hud))
        {
            hiddenBeforeTransient = Mode == Mode.Hidden || Mode == Mode.Off;
            modeBeforeTransient = Mode is Mode.Peek ? Mode.Peek : Mode.Rest;
        }
    }

    /// <summary>
    /// The showing notice's message is longer than fits, and takes this long to scroll through: it stays for that, if
    /// the time in Settings is shorter. Not while others wait for their turn (it's all in Recent).
    /// </summary>
    internal void Reading(Alert a, double seconds)
    {
        if (a.ReadFor == seconds) return;
        // one that moved here halfway doesn't stay longer for it than it may in all
        if (!double.IsNaN(a.FirstShown) && Shown(a) is var here && a.FirstShown < here) seconds = Math.Min(seconds, a.FirstShown + Canvas.LongestRead - here);
        if (a.ReadFor == seconds) return;
        a.ReadFor = seconds;
        if (a == UnderAlert && !a.Sticky && UnderSeconds(a) - (Clock.Now - underShownAt) > underAlertEnds - Clock.Now) ArmUnder(a);
        if (a != CurrentAlert || Mode != Mode.Alert || a.Sticky || alertQueue.Any(q => q.Priority <= a.Priority)) return;
        double left = alertShownAt + seconds - Clock.Now;
        if (left > transientEndsAt - Clock.Now) ArmTransient(left);
    }

    double Shown(Alert a) => a == UnderAlert ? underShownAt : a == CurrentAlert ? alertShownAt : double.NegativeInfinity;

    // Hovering a notice keeps it up while it's read. But a pointer left lying on the island isn't reading: with the
    // laptop put aside, every notification after the first waited behind it, unseen and without its sound, for as
    // long as the pointer lay there.
    /// <summary>A pointer this long without moving, clicking or scrolling no longer holds a notice others wait behind.</summary>
    internal const double LeftLying = 8;
    double pointerUsedAt = double.NegativeInfinity;
    bool Lying => Clock.Now - pointerUsedAt >= LeftLying && alertQueue.Any(q => !q.Quiet);
    /// <summary>The notice is being used: pointed at, or its reply typed.</summary>
    bool InUse(bool over) => over && !Lying || Typing || KeyboardTaken && (Mode == Mode.Alert ? byKeys : Ux.Focused?.StartsWith("inline:") == true);

    void ArmTransient(double seconds)
    {
        Ui.Cancel(ref transientTimer);
        transientEndsAt = seconds > 0 ? Clock.Now + seconds : double.PositiveInfinity;
        if (seconds <= 0) return;
        transientTimer = Ui.After(seconds, () => { if (InUse(Hovering)) ArmTransient(1.5); else if (StillRead(CurrentAlert, alertShownAt)) ArmTransient(0.25); else EndTransient("timeout"); });
    }

    public void EndTransient(string why)
    {
        if (CurrentAlert != null) ReplyGone(CurrentAlert);
        Away(CurrentAlert, why);
        if (Mode is not (Mode.Alert or Mode.Hud))
        {
            // the alert was already off screen (the island was opened over it):
            // it's over all the same, so nothing of it (a sound, its hooks) lingers
            Ui.Cancel(ref transientTimer);
            var stale = CurrentAlert;
            CurrentAlert = null;
            if (stale != null && SoundOff != null) Ui.Guard("alert sound", () => SoundOff(stale));
            if (stale?.Ended != null) Ui.Guard("alert ended", stale.Ended);
            if (alertQueue.Count > 0 && CanShowAlerts) Ui.Post(PumpAlerts);   // what waited behind it still gets its turn
            return;
        }
        Ui.Cancel(ref transientTimer);
        var leaving = CurrentAlert;
        CurrentAlert = null;
        // turned all the way up: the eyes shake their head at it
        if (leaving == null && Mode == Mode.Hud && CurrentHud is (HudKind.Volume, >= 0.995f, _)) P.Idle.Face.React(Feeling.Shake, Clock.Now + 0.25);
        // the eyes come back with how it went: glad a download is done, sorry it failed
        if (leaving?.Feel is { } feel) P.Idle.Face.React(feel, Clock.Now + 0.25);
        if (leaving != null && SoundOff != null) Ui.Guard("alert sound", () => SoundOff(leaving));
        if (leaving?.Ended != null) Ui.Guard("alert ended", leaving.Ended);
        // the ended hook may itself have raised an alert that is now showing:
        // carrying on would put the island straight back to rest over it
        if (CurrentAlert != null && Mode == Mode.Alert) return;
        if (searchResume && !alertQueue.Any(q => q.Priority >= 2))
        {
            // back to search, text and all, if it was cut short a moment ago and nothing else took the keyboard
            // since (moved on to another app: it isn't pulled back; the text is there when search next opens)
            searchResume = false;
            if (Cfg.Search && !Blocked && Clock.Now - searchLeftAt < ResumeSearchWithin && Host.Foreground() == fgAtInterrupt)
            {
                P.Search.Resuming = true;
                SetMode(Mode.Search, "back to search after " + why);
                TakeKeyboard();
                UpdateGlowColors();
                return;
            }
        }
        if (alertQueue.Count > 0) { Mode = Mode.Rest; PumpAlerts(); if (Mode == Mode.Alert) return; }
        if (Blocked) { SetMode(AsideMode, "transient over, still blocked"); UpdateGlowColors(); return; }
        // the strip came on while a notice showed (a game came to the front): back to the strip, not to hidden; it
        // went back to hidden, and the strip stayed out of sight until the game was clicked again
        if (StripOn) { if (hiddenBeforeTransient) stripFromHidden = true; SetMode(Mode.Rest, "back to the strip after " + why); }
        else if (hiddenBeforeTransient && !Hovering) SetMode(Mode.Hidden, "back to hidden after " + why);
        else SetMode(Hovering && modeBeforeTransient == Mode.Peek ? Mode.Peek : Mode.Rest, "transient " + why);
        // a notice closed by a click (its button, or the notice itself): the pointer is still on the island, and its
        // peek opened under the click as if the click had gone through to the island. It waits for the pointer to move off.
        if (why is "action" or "dismissed" && Hovering) peekHold = (ptrX, ptrY);
        UpdateGlowColors();   // back to the music's colors (or the default)
    }

    // ---- search / expand ----------------------------------------------------

    public void OpenSearch()
    {
        if (!Cfg.Search) return;
        if (Blocked && !Fullscreen || Exclusive) return;
        MarkActive();
        if (Mode == Mode.Search) { CloseToRest("search toggled"); return; }
        if (Blocked) Host.SetShown(true);
        SetMode(Mode.Search, "search");
        TakeKeyboard();
    }

    /// <summary>
    /// The island opened to be used with the keyboard (its shortcut), or a notice that's up taken hold of. The keys stay
    /// with it, wherever the pointer is, until Escape, the shortcut again, or another window.
    /// </summary>
    public void OpenWithKeys()
    {
        if (Exclusive || Blocked) return;
        MarkActive();
        if (byKeys && KeyboardTaken && Mode is Mode.Expanded or Mode.Alert)
        {
            if (Mode == Mode.Alert) { ReleaseKeyboard(); ArmTransient(1.5); } else CloseToRest("shortcut again");
            return;
        }
        Ui.Cancel(ref hoverTimer);
        if (Mode != Mode.Alert) { if (Mode == Mode.Hidden) Reveal("opened with keys"); Expand(); if (Mode != Mode.Expanded) return; }
        KeepKeys();
        Ux.StartFocus(); MayAnswer();
    }
    /// <summary>The keys are being used to find the way around, not to type in one box: they stay when the box is left.</summary>
    internal void KeepKeys()
    {
        byKeys = true; lent = false;
        Ui.Cancel(ref collapseTimer);
        TakeKeyboard(typing: false);
    }
    /// <summary>A text box is done with the keys: back to moving around with them, if that's how it was reached, else to the window behind.</summary>
    internal void DoneTyping()
    {
        if (!byKeys) ReleaseKeyboard();
        else if (inKey) Ux.FocusOn(Ux.FocusPlace);
    }
    bool byKeys, inKey, eatChar;
    internal bool ByKeysForTest => byKeys;

    public void Expand(int tab = -1)
    {
        if (Blocked) return;
        // a tab opened from the launcher with Enter: the hands are on the keys, so they go on working there
        if (inKey && Mode == Mode.Search && KeyboardTaken) { byKeys = true; Ux.StartFocus(); }
        if (tab >= 0) Tab = tab;
        MarkActive();
        SetMode(Mode.Expanded, "expand");
        squish.Kick(1.8);
    }

    /// <summary>
    /// Development only (ISOLA_SHOWCASE): open a state for screenshots without
    /// input and without taking the keyboard from whatever has it.
    /// "expand:weather", "search:12*4.5", "popups".
    /// </summary>
    internal void Showcase(string what, int tries = 0)
    {
        string head = what.Split(':')[0], arg = what.Contains(':') ? what[(what.IndexOf(':') + 1)..] : "";
        MarkActive();
        if (head == "expand")
        {
            var ids = P.Dashboard.TabIds;
            int t = ids.ToList().IndexOf(arg);
            // a tab that appears once its service connects (Home): wait for it
            if (t < 0 && tries < 20) { Ui.After(0.5, () => Showcase(what, tries + 1)); return; }
            SetMode(Mode.Expanded, "showcase");
            if (t >= 0) Tab = t;
        }
        else if (head == "hud") Hud(arg switch { "mute" => HudKind.Mute, "mic" or "micoff" => HudKind.Mic, _ => HudKind.Volume }, arg == "micoff" ? 0 : arg == "mic" ? 1 : 0.62f);
        // "strip": the performance strip, as its key shows it (real numbers)
        else if (head == "strip") ShowcaseStrip?.Invoke();
        // "call:Discord" or "call:Discord/muted": a call in that app, 4 minutes in (nothing is recorded)
        else if (head == "call" && Svc?.Calls != null) { Svc.Calls.Showcase(arg.Split('/')[0], arg.EndsWith("/muted"), Clock.Now - 247); ActivityChanged(); }
        // "download:<link>": the Downloads tab, the link typed into its bar as if pasted, then downloaded (a real download)
        else if (head == "download" || head == "audio")
        {
            Showcase("expand:downloads");
            Ui.After(0.9, () => P.Dashboard.ShowcaseLink(arg, head == "audio"));
        }
        // "downloads": the Downloads tab
        else if (head == "downloads") ShowDownloads();
        // "convert:<path>|<path>": the Convert tab with those files ready
        else if (head == "convert") ShowConvert(arg.Split('|', StringSplitOptions.RemoveEmptyEntries));
        // "rest": just the island at rest (with whatever live activity it has)
        else if (head == "rest") SetMode(Mode.Rest, "showcase");
        // "peek": the island as when hovered
        else if (head == "peek") SetMode(Mode.Peek, "showcase");
        // "next": the next track (ShowcaseMedia), for the track change
        else if (head == "next") Svc?.Media?.Next();
        // "timer:65": a timer of that many seconds; "alert:11": one of the sample notices (Alerts.Samples)
        else if (head == "timer" && Svc?.Timer != null && double.TryParse(arg, System.Globalization.CultureInfo.InvariantCulture, out var secs)) Svc.Timer.Start(secs);
        // "alert:13/2.5": a sample notice shown for that many seconds (a call included), so a recording moves on
        else if (head == "alert" && int.TryParse(arg.Split('/')[0], out int n) && App.Alerts.Samples(DismissAlert, null, Col.Hex(0x8b5cf6)) is { } samples && n >= 0 && n < samples.Count)
        {
            var sa = samples[n];
            if (arg.Contains('/') && double.TryParse(arg[(arg.IndexOf('/') + 1)..], System.Globalization.CultureInfo.InvariantCulture, out var showFor)) { sa.Seconds = showFor; sa.Sticky = false; sa.MaxSeconds = 0; }
            Alert(sa);
        }
        // "pause" / "play": the track paused or played; "finish": it plays to its end, with nothing after it
        else if (head == "pause" && Svc?.Media?.Current is { Playing: true }) Svc.Media.PlayPause();
        else if (head == "play" && Svc?.Media?.Current is { Playing: false }) Svc.Media.PlayPause();
        else if (head == "finish" && Svc?.Media is ShowcaseMedia sm) sm.Finish();
        // "ha:light.kitchen": a Home Assistant tile tapped, exactly as a click taps it
        else if (head == "ha" && Svc?.Ha?.Entities.TryGetValue(arg, out var ent) == true) Svc.Ha.Tap(ent);
        else if (head == "search")
        {
            SetMode(Mode.Search, "showcase");
            for (int i = 1; i <= arg.Length; i++) { string part = arg[..i]; Ui.After(0.6 + i * 0.11, () => P.Search.Type(part)); }   // as if typed
        }
    }

    /// <summary>Settings, opened from the island: the island tucks away first, or it stays open over the window it just
    /// opened (on a small screen it covered Settings' title and search until the pointer left).</summary>
    public void OpenSettings(string section = null)
    {
        // Once Settings has drawn its first page, on this same thread: that takes a tenth of a second or two, and the island,
        // already closing, stood still halfway. The keyboard is given back first, or it would be taken from Settings again.
        ReleaseKeyboard();
        SettingsComing = false;
        closesFor = true;
        Host.OpenSettings(section);
        if (SettingsComing) Ui.After(0.4, SettingsShown); else SettingsShown();
    }
    bool closesFor;
    /// <summary>The window is being made, and says when it shows (<see cref="SettingsShown"/>).</summary>
    public bool SettingsComing;
    public void SettingsShown()
    {
        SettingsComing = false;
        if (!closesFor) return;
        closesFor = false;
        if (Mode is Mode.Expanded or Mode.Peek or Mode.Search) CloseToRest("settings opened");
    }

    public void CloseToRest(string why)
    {
        ReleaseKeyboard();
        if (Blocked) { SetMode(AsideMode, why); return; }
        SetMode(Mode.Rest, why);
        PumpAlerts();
    }

    /// <summary>The keys come to the island. For typing in a box a finger tapped, Windows' touch keyboard comes up too.</summary>
    public void TakeKeyboard(bool typing = true)
    {
        if (!KeyboardTaken) { KeyboardTaken = true; Host.TakeKeyboard(true); }
        if (typing) lent = false;
        if (typing && Ux.TouchMode) Host.TouchTyping(true);
    }
    /// <summary>
    /// The island has the keys for a tab that takes a paste (Shelf, Convert, Downloads), with nothing being typed:
    /// it still closes as the pointer leaves, and the keys go back to the window they came from.
    /// </summary>
    internal bool KeysLent => lent && KeyboardTaken;
    bool lent;

    // a click on one of those tabs, as on any window: Ctrl+V went to the window behind, which pasted the files there.
    // Not for a finger (no keys to press), nor over something fullscreen, which would lose the keyboard mid-game.
    void LendKeys()
    {
        if (Mode != Mode.Expanded || KeyboardTaken || Ux.TouchMode || AnyFullscreen || StripInGame || !P.Dashboard.TakesPaste) return;
        lent = true;
        TakeKeyboard(typing: false);
    }
    public void ReleaseKeyboard() { if (byKeys) { byKeys = false; Ux.HideFocus(); } if (KeyboardTaken) { KeyboardTaken = false; Host.TouchTyping(false); Host.TakeKeyboard(false); } }

    // ====================================================================
    // input (window DIPs)
    // ====================================================================

    public void MouseMove(float x, float y)
    {
        bool wasHover = Hovering;
        Hovering = true;
        if (!wasHover || x != ptrX || y != ptrY) pointerUsedAt = Clock.Now;   // Windows repeats a move when something changes under a still pointer
        ptrX = x; ptrY = y;
        if (pointerUsedAt == Clock.Now) MayAnswer();
        Ux.Move(x, y);
        Host.SetCursor(Ux.CursorAt(x, y));
        Ui.Cancel(ref collapseTimer);
        if (!wasHover) { hoverX = x; hoverY = y; OnEnter(); }
        else if (MathF.Abs(x - hoverX) + MathF.Abs(y - hoverY) > StillRadius && (Mode == Mode.Rest && Cfg.HoverToExpand || Mode == Mode.Hidden && !RevealSuppressed))
        {
            // still traveling: the wait starts again from here
            hoverX = x; hoverY = y;
            if (Mode == Mode.Hidden) ArmReveal(); else ArmPeek();
        }
    }

    // The peek waits for the pointer to settle on the island, not merely to be
    // over it: on the way to a tab or a button behind or beside the island, it
    // passed over for longer than the delay and the island opened in the way.
    internal const float StillRadius = 6;
    float hoverX, hoverY;

    void ArmPeek()
    {
        Ui.Cancel(ref hoverTimer);
        hoverTimer = Ui.After(Cfg.HoverDelayMs / 1000.0, () =>
        {
            if (!Hovering || Mode != Mode.Rest || Busy() || StripInGame || PeekHeld()) return;
            if (aside) return;   // out for a notice only, the pointer still at what it made room for: its card would open right over that
            if (page == P.Idle && P.Idle.Face.Playing(Clock.Now)) { ArmPeek(); return; }   // petted a moment ago: the card waits for the smile to pass
            SetMode(Mode.Peek, "hover");
        });
    }

    /// <summary>The mouse button is down on the island itself.</summary>
    internal bool PressedOnIt => pressedBackground;
    /// <summary>The resting island gives a little under a stroke.</summary>
    internal void GiveALittle() { if (Mode == Mode.Rest && !Cfg.ReduceMotion) { squish.Kick(-0.7); Host.RequestFrame(); } }

    /// <summary>Where a click closed a notice; the peek waits until the pointer has moved this far from it.</summary>
    (float x, float y)? peekHold;
    internal const float PeekHoldRadius = 40;
    float ptrX, ptrY;
    bool PeekHeld()
    {
        if (peekHold is not { } h) return false;
        if (MathF.Abs(ptrX - h.x) + MathF.Abs(ptrY - h.y) <= PeekHoldRadius) return true;
        peekHold = null;
        return false;
    }

    /// <summary>The hidden island comes back for a pointer resting on its sliver this long, not for one passing over it.</summary>
    internal const double HoverRevealDwell = 0.5;

    void ArmReveal()
    {
        Ui.Cancel(ref hoverTimer);
        hoverTimer = Ui.After(HoverRevealDwell, () => { if (Hovering && Mode == Mode.Hidden && !RevealSuppressed && !Busy()) Reveal("hover"); });
    }

    /// <summary>After a click near the top of the screen (not on the island), hover leaves the island alone this long.</summary>
    internal const double QuietAfterClick = 1.5;
    double quietUntil = double.NegativeInfinity;

    /// <summary>
    /// A mouse button went down near the top of the screen, beside the island: someone is working up
    /// there (tabs, a toolbar, a window's title), so for a moment hovering doesn't open or reveal it.
    /// </summary>
    public void WorkingNearby() { quietUntil = Clock.Now + QuietAfterClick; Ui.Cancel(ref hoverTimer); }

    /// <summary>Hover shouldn't open anything now: a button is held (a drag passing under it) or the user just clicked nearby.</summary>
    bool Busy() => Host.MouseButtonDown || Clock.Now < quietUntil;

    /// <summary>
    /// Set when the user hides the island (drag up, swipe, hotkey). The pointer
    /// is at the top of the screen at that moment, which would reveal it again
    /// at once; it has to leave the top first.
    /// </summary>
    public bool RevealSuppressed;

    void OnEnter()
    {
        MarkActive();
        // the hidden island waits for the pointer to rest on it: passing over the top edge on the way to a tab brought it back
        if (Mode == Mode.Hidden) { if (!RevealSuppressed) ArmReveal(); else Log.D("island", "hover on the indicator ignored: just hidden from here"); return; }
        if (Mode == Mode.Rest && Cfg.HoverToExpand) ArmPeek();
    }

    public void MouseLeave()
    {
        bool was = Hovering;
        Hovering = false;
        // (RevealSuppressed is NOT cleared here: hiding reshapes the input
        // region, which itself sends a leave + enter. It clears when the polled
        // pointer has really left the top strip - see App.PollCursor.)
        Ux.Leave();
        Ui.Cancel(ref hoverTimer);
        if (Ux.Dragging != null) return;
        if (Mode is Mode.Peek or Mode.Expanded)
        {
            if (Mode == Mode.Expanded && (KeyboardTaken && (byKeys || !KeysLent && !P.Dashboard.FieldSent) || P.Dashboard.Prompting)) return;   // typing a note, or reading a script: stay
            // A second leave for the same departure (Windows' own notice arriving
            // after the polled one) must not restart the countdown.
            if (!was && collapseTimer != 0) return;
            double delay = Cfg.CollapseDelayMs / 1000.0 + (Mode == Mode.Expanded ? 0.35 : 0);
            Ui.Cancel(ref collapseTimer);
            collapseTimer = Ui.After(delay, () => { if (!Hovering && Mode is Mode.Peek or Mode.Expanded) CloseToRest("pointer left"); });
        }
        MarkActive();
    }

    public void MouseDown(float x, float y)
    {
        MarkActive(); pointerUsedAt = pointerPressedAt = Clock.Now; MayAnswer();
        Ui.Cancel(ref hoverTimer);
        // a click anywhere but a text box takes the caret out of the one that has it (it stayed, and typing went on
        // into a box no longer looked at); a button that goes on typing (the reminder chip's x) puts it back
        if (Mode == Mode.Expanded && P.Dashboard.AnyFieldFocused && Ux.HitTest(x, y) is not { Cursor: CursorKind.IBeam }) P.Dashboard.BlurFields();
        LendKeys();   // before the click acts: a window it opens comes up in front
        pressedBackground = false;
        pressedNotice = NoticeUp;
        // the second half of a double click, after the first pressed a notice's button or put the notice away: it's for
        // nobody, not for the next notice that came up in its place
        if (Clock.Now - noticeClickedAt < DoubleClick && (Mode != Mode.Expanded || (Ux.HitTest(x, y)?.Id ?? "").StartsWith("inline:"))) { noticeClickedAt = double.NegativeInfinity; return; }
        if (Ux.Down(x, y)) return;
        squish.Kick(-1.2);
        pressedBackground = true;
    }
    bool pressedBackground;
    Alert pressedNotice;
    Alert NoticeUp => Mode == Mode.Alert ? CurrentAlert : Mode == Mode.Expanded ? InlineAlert : null;
    double noticeClickedAt = double.NegativeInfinity;
    const double DoubleClick = 0.35;
    static bool SameNotice(Alert a, Alert b) => ReferenceEquals(a, b) || a != null && b != null && a.Key != "" && a.Key == b.Key;

    /// <summary>Whether a press here can turn into a drag of the island: on its own body, or between a notice's buttons.</summary>
    public bool DragsFrom(float x, float y) => Ux.HitTest(x, y) is not { } z || Mode == Mode.Alert && z.Backing;

    /// <summary>
    /// What a click on a notice opens, besides putting it away: nothing for a notification (or a summary of them) when
    /// Settings says a click only dismisses. A notice that's there to open something (a screenshot just saved, an
    /// update) still opens it.
    /// </summary>
    internal Action ClickOpens(Alert a) => a?.Kind is "notification" or "summary" && Cfg.NotificationClick == "dismiss" ? null : a?.Opens;

    public void MouseUp(float x, float y)
    {
        string tab = Mode == Mode.Expanded ? P.Dashboard.CurrentTabId : null;
        // a notice came, went or was replaced by another between the press and the release: the click was meant for what
        // was there, and never works the new one's buttons or opens it
        var was = pressedNotice; pressedNotice = null;
        if (!SameNotice(was, NoticeUp) && (Mode != Mode.Expanded || Ux.Pressed?.StartsWith("inline:") == true)) { Ux.CancelPress(); pressedBackground = false; Host.RequestFrame(); return; }
        try { Release(x, y, tab); }
        finally { if (was != null && !SameNotice(was, NoticeUp)) noticeClickedAt = Clock.Now; }
    }
    void Release(float x, float y, string tab)
    {
        if (Ux.Up(x, y)) { pressedBackground = false; if (tab != null && tab != P.Dashboard.CurrentTabId) LendKeys(); return; }
        if (!pressedBackground) return;
        pressedBackground = false;
        switch (Mode)
        {
            case Mode.Rest: case Mode.Peek: case Mode.Hidden: Expand(); break;
            case Mode.Hud: Expand(); break;
            case Mode.Alert:
                // a click puts it away and opens what it's about; its own buttons still act
                var opens = ClickOpens(CurrentAlert);
                EndTransient("dismissed");
                opens?.Invoke();
                break;
        }
    }

    /// <summary>
    /// Right-click hides the island, quicker than dragging it up, or brings a hidden one back. Wherever it lands: a
    /// menu on some things and not on others made hiding it a matter of where the pointer was.
    /// </summary>
    public void RightClick(float x, float y)
    {
        MarkActive();
        CloseMenu();
        switch (Mode)
        {
            case Mode.Hidden: RevealSuppressed = false; Reveal("right-click"); break;
            case Mode.Alert: EndTransient("right-clicked"); break;
            default:
                Log.D("island", "right-click -> hide");
                ReleaseKeyboard(); RevealSuppressed = true; SetMode(Mode.Hidden, "right-click");
                break;
        }
    }

    public void Wheel(float x, float y, float delta, bool horizontal, bool touchpad = false, bool shift = false)
    {
        MarkActive(); pointerUsedAt = pointerPressedAt = Clock.Now; ctrlClean = false;   // (Ctrl held to zoom isn't a tap of it)
        if (menuOpen) { CloseMenu(); return; }   // what it was about would scroll away from under it
        // a swipe that started on the tabs stays with them: switching tabs rebuilds the zones under the pointer,
        // and the fingers drift down onto the panel as they go
        if (Mode == Mode.Expanded && P.Dashboard.TabSwipeOn) { P.Dashboard.WheelTabs(this, delta, horizontal, touchpad); return; }
        if (Mode == Mode.Expanded && Ux.Find("tab:wheel") is { } strip && strip.Box.Contains(x, y)) { P.Dashboard.WheelTabs(this, delta, horizontal, touchpad); return; }
        if (Ux.WheelAt(x, y, delta, horizontal, Clock.Now, shift)) return;
        if (Mode == Mode.Expanded && horizontal) { P.Dashboard.WheelTabs(this, delta, true, touchpad); return; }
        if (!horizontal) ScrollVolume(delta);
    }

    /// <summary>
    /// The wheel over the resting or hover island turns Windows' volume, 2% a notch like the volume keys, with the
    /// volume bar to show it; turning it up unmutes, as the keys do. A touchpad's small steps add up to a notch.
    /// </summary>
    void ScrollVolume(float delta)
    {
        if (!Cfg.ScrollVolume || Mode is not (Mode.Rest or Mode.Peek or Mode.Hud) || Svc?.Audio is not { } au) return;
        if (Mode == Mode.Hud && CurrentHud.kind is not (HudKind.Volume or HudKind.Mute)) return;
        wheelRest += delta;
        int notches = (int)(wheelRest / 120);
        if (notches == 0) return;
        wheelRest -= notches * 120;
        float v = Math.Clamp(MathF.Round((au.Volume + notches * 0.02f) * 50) / 50, 0, 1);
        if (au.Muted && notches > 0) au.ToggleMute();
        au.SetVolume(v);
        Log.D("island", $"wheel volume {v:P0}{(au.Fixed ? ", fixed" : "")}");
        if (Cfg.VolumeHud) Hud(au.Muted ? HudKind.Mute : HudKind.Volume, au.Volume);   // where it is: on a device with a fixed volume, unchanged
    }
    float wheelRest;

    /// <summary>
    /// The island follows a press-and-drag 1:1 through a rubber band (harder to
    /// pull the further it goes), the way the iPhone island can be tugged.
    /// </summary>
    public void DragTo(float dx, float dy)
    {
        Ui.Cancel(ref hoverTimer);
        pull.Snap(Rubber(dy, 140));
        Host.RequestFrame();
    }

    /// <summary>Released: far enough down opens search, up hides; anything less springs back.</summary>
    public void DragEnd(float dx, float dy, float velocityY)
    {
        // judge by where the flick was heading, not just where it stopped
        float projected = dy + velocityY * 0.12f;
        pull.To(0, SpringSpec.Wobbly);
        // the island keeps the speed it was really moving at: the finger's speed through the rubber band's slope there
        pull.Velocity = Math.Clamp(velocityY * RubberSlope(dy, 140), -1500, 1500);
        Ux.CancelPress();
        // a real pull, not a nudge: 10 px up used to hide it, which a shaky click could do
        // a notice dragged down springs back (it opened search, as the resting island does)
        if (projected > 50 && dy > 12 && Mode != Mode.Alert) { Log.D("island", $"dragged down {dy:0} (projected {projected:0}) -> search"); OpenSearch(); }
        else if (dy < -28 || (projected < -40 && dy < -8))
        {
            Log.D("island", $"dragged up {dy:0} (projected {projected:0}) -> hide");
            if (Mode is Mode.Alert) EndTransient("swiped away");
            else { ReleaseKeyboard(); RevealSuppressed = true; SetMode(Mode.Hidden, "dragged up"); }
        }
        Host.RequestFrame();
    }

    static float Rubber(float x, float dim)
    {
        const float c = 0.55f;
        float a = Math.Abs(x);
        return Math.Sign(x) * (a * dim * c) / (dim + c * a);
    }
    /// <summary>How fast the rubber-banded island moves per unit of pointer movement at <paramref name="x"/>.</summary>
    internal static float RubberSlope(float x, float dim)
    {
        const float c = 0.55f;
        float d = dim + c * Math.Abs(x);
        return c * dim * dim / (d * d);
    }
    internal double PullVelocity => pull.Velocity;

    Ux ITouchTarget.TouchUx => Ux;

    /// <summary>An island opened by a tap stays open this long after the last touch (touch has no hover to leave).</summary>
    internal const double TouchIdleClose = 8;

    /// <summary>
    /// A finger lifted. That isn't the pointer leaving: treated as one, an island opened with a tap
    /// closed a second later. It stays until it's left alone for a while, swiped up, or closed.
    /// </summary>
    public void TouchLifted()
    {
        Hovering = false;
        Ux.Leave();   // no hover highlight left behind where the finger was
        Ui.Cancel(ref hoverTimer);
        Ui.Cancel(ref collapseTimer);
        if (Mode is Mode.Peek or Mode.Expanded)
            collapseTimer = Ui.After(TouchIdleClose, () => { if (!Hovering && !KeyboardTaken && Mode is Mode.Peek or Mode.Expanded) CloseToRest("left alone after touch"); });
        MarkActive();
    }

    /// <summary>Touch / pen gesture recognized by the host: a swipe in DIPs (dx, dy) or a tap.</summary>
    public void Swipe(float dx, float dy)
    {
        MarkActive();
        if (Math.Abs(dy) > Math.Abs(dx))
        {
            if (dy > 24 && Mode is Mode.Rest or Mode.Peek or Mode.Hidden) { OpenSearch(); return; }
            if (dy < -24)
            {
                if (Mode is Mode.Expanded or Mode.Peek or Mode.Search) CloseToRest("swipe up");
                else if (Mode == Mode.Rest) { RevealSuppressed = true; SetMode(Mode.Hidden, "swipe up"); }
                else if (Mode == Mode.Alert) EndTransient("swiped away");
                return;
            }
        }
        else if (Math.Abs(dx) > 30)
        {
            if (Mode == Mode.Expanded) { P.Dashboard.Swipe(this, dx < 0 ? 1 : -1); return; }
            var m = Svc?.Media;
            if (m?.Current != null && Mode is Mode.Rest or Mode.Peek) { if (dx < 0) m.Next(); else m.Previous(); lean.Kick(dx < 0 ? -40 : 40); }
        }
    }

    /// <summary>A key the island has. <paramref name="again"/>: it's being held down.</summary>
    public bool KeyDown(int vk, bool ctrl, bool shift, bool again = false)
    {
        bool was = inKey; inKey = true; eatChar = false;
        try { return Key(vk, ctrl, shift, again); }
        finally { inKey = was; MayAnswer(); }
    }

    bool Key(int vk, bool ctrl, bool shift, bool again)
    {
        MarkActive();
        if (ReplyFocused && Ux.Leaves(vk, false)) { ReplyFocused = false; KeepKeys(); Ux.FocusOn(Ux.FocusPlace); Host.RequestFrame(); }
        // a reply being typed has the keys first (Enter sends it, Escape stops typing; the notice stays)
        if (ReplyFocused) { ReplyBox.Key(vk, ctrl, shift, Clock.Now); Host.RequestFrame(); return true; }
        if (MenuKey(vk)) return true;
        if (page != null && page.OnKey(this, vk, ctrl, shift)) { Host.RequestFrame(); return true; }
        if (vk == 0x1B)
        {
            if (Mode == Mode.Alert) EndTransient("dismissed");
            else if (Mode != Mode.Expanded || !Ux.BackOut()) CloseToRest("escape");
            return true;
        }
        if (Mode is not (Mode.Expanded or Mode.Alert)) return false;
        // a second Enter just after the first put a notice away is for nobody, not for the notice that came up in its place
        var up = NoticeUp;
        if (vk is 0x0D or 0x20 && !SameNotice(up, keyedNotice) && Clock.Now - noticeKeyAt < DoubleClick && (Mode == Mode.Alert || Ux.Focused?.StartsWith("inline:") == true)) return true;
        if (!Ux.FocusKey(vk, ctrl, shift, again)) return false;
        eatChar = vk is 0x0D or 0x20;   // the press isn't typed into the box it opened
        if (vk is 0x0D or 0x20 && up != null && !SameNotice(up, NoticeUp)) { noticeKeyAt = Clock.Now; keyedNotice = up; }
        return true;
    }
    double noticeKeyAt = double.NegativeInfinity; Alert keyedNotice;

    public bool CharIn(char ch)
    {
        if (ReplyFocused) { ReplyBox.Char(ch, Clock.Now); Host.RequestFrame(); return true; }
        if (eatChar) { eatChar = false; return true; }
        if (page != null && page.OnChar(this, ch)) { Host.RequestFrame(); return true; }
        // typing with no box chosen: into the one the focus is on, or the tab's only one
        if (Mode is Mode.Expanded or Mode.Alert && !menuOpen && ch > ' ' && !(Mode == Mode.Expanded && P.Dashboard.Prompting) && Ux.TypesInto() is { } box)
        {
            Ux.Type(box);
            if (ReplyFocused) ReplyBox.Char(ch, Clock.Now); else page?.OnChar(this, ch);
            Host.RequestFrame();
            return true;
        }
        return false;
    }

    /// <summary>The window lost keyboard focus (user clicked elsewhere).</summary>
    public void KeyboardLost()
    {
        if (!KeyboardTaken) return;
        KeyboardTaken = false; byKeys = false; Ux.HideFocus();
        // another window was clicked: the island, staying open under the pointer, no longer has the caret either
        P.Dashboard.BlurFields();
        if (Mode == Mode.Search) CloseToRest("focus lost");
        else if (!Hovering && Mode is Mode.Expanded) CloseToRest("focus lost");
    }

    // ---- files dragged over the island (shelf) ------------------------------
    public bool DragHover { get; private set; }
    /// <summary>What's dragged includes files (not only text, a link or a picture): the Shelf offers to convert them.</summary>
    public bool DragFiles { get; private set; }
    bool Converts => Cfg.Downloads && Svc?.Downloads != null;
    /// <summary>
    /// Something dragged over the island: it opens on the Shelf, or stays on the Convert or Downloads tab when that's
    /// the one open (they take drops too). With the shelf off, files go to Convert.
    /// </summary>
    public void DragEnter(bool files = true)
    {
        if (Blocked) return;
        string on = Mode == Mode.Expanded ? P.Dashboard.CurrentTabId : null;
        string tab = on == "convert" && Converts || on == "downloads" && Converts ? on : Cfg.Shelf ? "shelf" : files && Converts ? "convert" : null;
        if (tab == null) return;
        if (Mode != Mode.Expanded) dragOpened = true;
        Ui.Cancel(ref collapseTimer);
        DragHover = true; DragFiles = files; MarkActive();
        if (Mode == Mode.Hidden) Reveal("file drag");
        Expand(P.Dashboard.TabIndex(tab));
        MayAnswer();
    }
    /// <summary>The drag moved: the Shelf lights the side it's over.</summary>
    public void DragOver() { if (DragHover) Host.RequestFrame(); }
    /// <summary>The drag went away again: an island it had opened closes (it stayed open over everything).</summary>
    public void DragLeave() { DragHover = false; Host.RequestFrame(); CloseAfterDrag(0.6, "the drag left"); }
    bool dragOpened;
    /// <summary>After something was dropped, how long the island it opened shows where it went.</summary>
    internal const double AfterDrop = 2.5;
    void CloseAfterDrag(double after, string why)
    {
        if (!dragOpened) return;
        Ui.Cancel(ref collapseTimer);
        collapseTimer = Ui.After(after, () =>
        {
            if (DragHover) return;
            dragOpened = false;
            if (!Hovering && !KeyboardTaken && Mode == Mode.Expanded) CloseToRest(why);
        });
    }
    public void Drop(Shell.DropPayload d)
    {
        DragHover = false;
        CloseAfterDrag(AfterDrop, "dropped");
        // on the open teleprompter, text or a text file is its new script, not something for the shelf
        if (Prompting && P.Dashboard.PromptDrop(d)) { squish.Kick(2.5); Host.RequestFrame(); return; }
        string on = Mode == Mode.Expanded ? P.Dashboard.CurrentTabId : null;
        // files on the Convert tab, or on the Shelf's Convert side: ready to convert
        var (px, py, _) = Host.Cursor();
        if (d.Files.Count > 0 && Converts && (on == "convert" || on == "shelf" && P.Dashboard.ConvertDropAt(px, py) || !Cfg.Shelf))
        {
            ShowConvert(d.Files); squish.Kick(2.5); Host.RequestFrame(); return;
        }
        // a link on the Downloads tab: into its bar, ready to download
        string link = d.Url ?? d.Text;
        if (on == "downloads" && link != null && d.Files.Count == 0 && Converts && Services.Downloads.Links(link).Count > 0) { P.Dashboard.LinkDropped(link); squish.Kick(2.5); Host.RequestFrame(); return; }
        var sh = Cfg.Shelf ? Svc?.Shelf : null;
        if (sh != null)
        {
            if (d.Files.Count > 0) { sh.Add(d.Files); if (sh.Latest != null) P.Dashboard.JustKept(sh.Latest); }
            else if (d.Url != null) sh.AddLink(d.Url, d.UrlTitle);
            else if (d.Png != null) sh.AddImage(d.Png);
            else if (d.Text != null) sh.AddText(d.Text);
        }
        squish.Kick(2.5);
        Host.RequestFrame();
    }

    // ====================================================================
    // frame
    // ====================================================================

    /// <summary>Everything that's moving is where it was going, at once.</summary>
    void Arrive()
    {
        foreach (var sp in new[] { W, H, R, Y, styleT, presence, indicator, glowAmt, squish, lean, pull, reactive, xfade, prevFade }) sp.Snap(sp.Target);
        glassSet = false;
        Ux.SnapAll();
        incomingAt = 0;
    }

    /// <summary>Advance animations. Returns true while anything still moves.</summary>
    /// <param name="since">how long it's been since the last step, for what goes on by the clock (the glow's drift); the same as <paramref name="dt"/> unless told</param>
    public bool Step(double dt, double since = double.NaN)
    {
        // over a game with transitions off, every change lands in one frame: each frame drawn over a G-Sync game
        // can flicker it
        if ((StripInGame || GameOnScreen) && Cfg.StillOverGames) Arrive();
        if (Cfg.GlowDrift && !Cfg.ReduceMotion && !StripInGame && !GameOnScreen) driftT += (double.IsNaN(since) ? dt : since) * Cfg.GlowDriftSpeed;
        bool m = false;
        stepWhy = null;
        void S(Spring sp, string name) { if (sp.Step(dt)) { m = true; stepWhy ??= name; } }
        S(W, "W"); S(H, "H"); S(R, "R"); S(Y, "Y");
        S(styleT, "style"); S(presence, "presence"); S(indicator, "indicator"); S(glowAmt, "glow");
        S(squish, "squish"); S(lean, "lean"); S(pull, "pull");
        glassAmt.To(GlassOn ? 1 : 0); if (!glassSet) { glassSet = true; glassAmt.Snap(glassAmt.Target); }
        S(glassAmt, "glass");
        reactive.To(ReactiveShowing() ? 1 : 0); S(reactive, "reactive");
        if (Clock.Now >= incomingAt) S(xfade, "xfade"); else { m = true; stepWhy ??= "incoming"; }
        S(prevFade, "prevFade");
        if (prevPage != null && prevFade.Settled && prevFade.Value <= 0.001) prevPage = null;
        if (Ux.Step(dt)) { m = true; stepWhy ??= "ux:" + Ux.MovingKeys(); }
        bool before = m;
        // glow colors drift toward their targets; with the glow off, or over a game, they're set at once: drifting, they
        // asked for frames that showed nothing, drawn over the game all the same
        float k = StripInGame || glowAmt.Value < 0.001 && glowAmt.Target < 0.001 ? 1 : 1 - (float)Math.Exp(-dt * 5);
        for (int i = 0; i < 3; i++)
        {
            var a = glow[i]; var b = glowTarget[i];
            if (k >= 1) glow[i] = b;
            else if (Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 0.004f) { glow[i] = Col.Mix(a, b, k); m = true; }
            else glow[i] = b;
        }
        if (m && !before) stepWhy = "glow colors";
        if (m) { string why = stepWhy ?? "?"; stepReasons[why] = stepReasons.GetValueOrDefault(why) + 1; }
        if (Mode == Mode.Off && !m && presence.Value <= 0.001) Host.SetShown(false);
        return m;
    }

    /// <summary>Which springs are still moving (diagnostics).</summary>
    string stepWhy;
    readonly Dictionary<string, int> stepReasons = new();
    public string MovingWhat()
    {
        var l = new List<string>();
        void C(string n, Spring sp) { if (!sp.Settled) l.Add($"{n}={sp}"); }
        C("W", W); C("H", H); C("R", R); C("Y", Y); C("style", styleT); C("presence", presence); C("indicator", indicator);
        C("glow", glowAmt); C("squish", squish); C("lean", lean); C("pull", pull); C("xfade", xfade); C("prevFade", prevFade); C("reactive", reactive);
        if (Ux.Step(0)) l.Add("ux:" + Ux.MovingKeys());
        if (stepReasons.Count > 0) { l.Add("steps: " + string.Join(", ", stepReasons.OrderByDescending(x => x.Value).Take(4).Select(x => $"{x.Key} {x.Value}"))); stepReasons.Clear(); }
        for (int i = 0; i < 3; i++) if (Math.Abs(glow[i].R - glowTarget[i].R) + Math.Abs(glow[i].G - glowTarget[i].G) + Math.Abs(glow[i].B - glowTarget[i].B) > 0.004f) l.Add("glowcolor" + i);
        return string.Join(" ", l);
    }

    public bool NeedsContinuousFrames => page != null && page.WantsContinuousFrames(this) && Mode is not (Mode.Hidden or Mode.Off) && !IsAside;
    /// <summary>Seconds between looks at the pointer that the resting face wants (the eyes follow it); infinity for none.</summary>
    public double CursorPollInterval => Mode == Mode.Rest && page is IdlePage idle ? idle.CursorPoll(this) : double.PositiveInfinity;
    public double AmbientInterval
    {
        get
        {
            if (page == null || Mode is Mode.Hidden or Mode.Off || IsAside) return 0;
            double a = page.AmbientInterval(this);
            // the drifting glow is slow, but at 15 frames a second it was seen to step: 30. Not over a game, where it
            // holds still: these frames aren't held to the game's two a second, and each one drawn over a G-Sync game
            // can make it flicker (faster than usual, a few more, up to 60, so it doesn't step)
            bool drifts = Cfg.GlowDrift && !Cfg.ReduceMotion && !StripInGame && !GameOnScreen;
            double every = 1 / (30 * Math.Clamp(Cfg.GlowDriftSpeed, 1, 2));
            if (drifts && ((Cfg.Glow && glowAmt.Value > 0.01) || Cfg.Theme == "tinted")) a = a > 0 ? Math.Min(a, every) : every;
            // a spinner or skeleton on screen turns at 30 frames a second
            if (loaderShown) a = a > 0 ? Math.Min(a, 1 / 30.0) : 1 / 30.0;
            // a long title: every frame while it glides (smooth at the display's rate), a few a second while it rests
            if (marqueeShown) { double m = marqueeGliding ? 1 / 240.0 : 1 / 30.0; a = a > 0 ? Math.Min(a, m) : m; }
            return a;
        }
    }

    /// <summary>Its shape is still moving, or something changed a moment ago (a transition is under way).</summary>
    public bool Transitioning => !(W.Settled && H.Settled && R.Settled && Y.Settled && presence.Settled && xfade.Settled) || Clock.Now - lastChangeAt < 0.8;
    double lastChangeAt = double.NegativeInfinity;

    bool shrinkW, shrinkH;

    /// <summary>The island's current rectangle in window DIPs.</summary>
    public Box Shape
    {
        get
        {
            float notch = (float)styleT.Value;
            float sq = (float)squish.Value;           // press/bump: a quick breath of the whole shape
            // shrinking, the spring's bounce past its size isn't drawn: it dipped below what its text needs
            float ww = shrinkW ? (float)Math.Max(W.Value, W.Target) : (float)W.Value, hh = shrinkH ? (float)Math.Max(H.Value, H.Target) : (float)H.Value;
            float w = ww + sq * 6, h = hh + sq * 2;
            float top = Ease.Lerp(PillGap, 0, notch) is var t ? (float)t : 0;
            // dragging down stretches the island toward the pointer; dragging up lifts it
            float pl = (float)pull.Value;
            float y = top + (float)Y.Value;
            if (pl > 0) { h += pl; w += pl * 0.25f; }
            else y += pl;
            return new Box(CX - w / 2 + (float)lean.Value * 0.15f, y, Math.Max(1, w), Math.Max(1, h));
        }
    }
    public float Radius => (float)Math.Min(R.Value, H.Value / 2);
    /// <summary>How far down it reaches now, with the pill under the strip as far as that has come.</summary>
    public float Lowest { get { var b = Shape; return underK < 0.01f ? b.Bottom : Math.Max(b.Bottom, b.Bottom + (underNow.Bottom - b.Bottom) * Math.Min(underK, 1)); } }
    public float Presence => (float)presence.Value;

    bool loaderShown;

    bool marqueeShown, marqueeGliding;

    double tipWake = double.NaN;

    /// <summary>
    /// The hovered control's label (or a shelf item's details), in a small card under it, or above when there's no
    /// room. The first waits 400 ms, neighbors along a row then show at once (see Ux.Tip). The labels were set on the
    /// island's buttons all along, but only the Settings window drew them.
    /// </summary>
    void DrawTooltip(Canvas c)
    {
        if (Ux.TouchMode || Mode is Mode.Hidden or Mode.Off || StripInGame) return;
        // one waiting to show needs a frame though nothing moves
        double due = Ux.TipDue;
        if (!double.IsInfinity(due) && due != tipWake) { tipWake = due; Ui.After(Math.Max(0.01, due - Clock.Now), Host.RequestFrame); }
        if (Ux.TipFrame(Clock.Now) is not { } t || string.IsNullOrEmpty(t.text)) return;
        var (text, anchor, appear) = t;
        float W = Host.WindowWidth, H = Host.WindowHeight;
        var m = c.Measure(text, 11.5f, FontWeight.Medium, 280, true);
        float w = Math.Min(280, (float)Math.Ceiling(m.w) + 4) + 18, h = m.h + 12;   // a few pixels spare, or the wrapped layout trimmed the line
        float x = Math.Clamp(anchor.CX - w / 2, 6, W - w - 6), y = anchor.Bottom + 6;
        if (y + h > H - 6) y = anchor.Y - h - 6;
        var b = new Box(x, y, w, h).Scale(0.97f + 0.03f * appear);
        // above the island's own surfaces, so a step lighter (depth in the dark comes from lightness)
        c.Fill(b, Col.Hex(0x3a3a42, 0.98f * appear), 8);
        c.Stroke(b, Col.White.A(0.12f * appear), 8, 1);
        // the card's full height for the text: boxed to exactly its measured height, the wrapped layout trimmed
        // its last line away
        c.Text(text, new Box(b.X + 9, b.Y, b.W - 18, b.H), 11.5f, Col.White.A(0.92f * appear), FontWeight.Medium, HAlign.Center, VAlign.Middle, true);
        if (appear < 0.999f) Host.RequestFrame();
    }

    public void Render(Canvas c)
    {
        // over a game with transitions off, long titles hold still too: a slide redraws the island over the game
        c.StillText = (StripInGame || GameOnScreen) && Cfg.StillOverGames;
        bool mono = c.Mono;
        c.Mono = Cfg.Theme == "ink";
        try { RenderFrame(c); } finally { loaderShown = c.LoaderDrawn; marqueeShown = c.MarqueeMoved; marqueeGliding = c.MarqueeGliding; c.StillText = false; c.Mono = mono; }
    }

    /// <summary>
    /// The colors the island's own parts take from something with colors of its own (the song's accent, its progress,
    /// the lyrics, a new song's popup): its own under Glow colors' Auto, the chosen glow colors otherwise, so they
    /// match the glow; white and greys under Ink. Null: Auto with nothing to take them from.
    /// </summary>
    internal Color4[] Hues(Color4[] own)
    {
        if (Cfg.Theme == "ink") return InkHues;
        if (Cfg.GlowColors != "auto") return PaletteFor(Cfg.GlowColors, Cfg.GlowCustom);
        return own is { Length: > 0 } ? own : null;
    }
    static readonly Color4[] InkHues = { Col.White, Col.Gray(0.8f), Col.Gray(0.6f) };

    /// <summary>The frosted glass under the island this frame (DIPs, the window's): the pill's box and corners, or the notch's shape; null for none.</summary>
    public (Box Box, float R, float A, bool Notch)? Glass { get; private set; }
    /// <summary>The same under what hangs below the strip (a song, a notice): it was black there, below a frosted strip.</summary>
    public (Box Box, float R, float A, bool Notch)? GlassUnder { get; private set; }
    /// <summary>How much of a body's color is left over the glass: all of it without any.</summary>
    static float Tint(float glass) => 1 - glass * (1 - GlassTint);
    /// <summary>How much of the body's black lets the glass through: enough tint left that white text stays readable over a bright window.</summary>
    internal const float GlassTint = 0.55f;
    /// <summary>
    /// Sea glass shows: the theme, Windows drawing its blur, and no game in front. In a game the island is plain
    /// black and Windows' backdrop is let go altogether (<see cref="GlassWanted"/>): a window asking Windows to blur
    /// what's behind it makes Windows compose the game under it, which costs frames and can flicker a G-Sync screen.
    /// Whoever would rather have the glass there too turns that on (<see cref="Config.GlassOverGames"/>).
    /// </summary>
    internal bool GlassOn => GlassWanted && !glassUnavailable;
    /// <summary>
    /// Whether the glass should exist at all. The hello, started over a game, plays out as it began: the game is known two
    /// seconds in, and it went black halfway. (Its window target is kept while the island is out of sight.)
    /// </summary>
    public bool GlassWanted => Cfg.Theme == "glass" && (Mode == Mode.Hello || Cfg.GlassOverGames || !StripInGame && !noGlass) && Isola.Render.SeaGlass.Effects();
    bool glassUnavailable;
    /// <summary>Windows couldn't give the glass: the pill goes back to solid black, not a tint over the bare desktop.</summary>
    public void GlassUnavailable() { if (glassUnavailable) return; glassUnavailable = true; Host.RequestFrame(); }

    void RenderFrame(Canvas c)
    {
        Ux.BeginFrame(c);
        var box = Shape;
        float notch = (float)styleT.Value;
        float r = Math.Min(Radius, box.H / 2);
        float vis = (float)Math.Clamp(presence.Value, 0, 1);
        // in the pill's shape or the notch's (its ears too), whichever the island is closer to while it changes
        float glass = glassUnavailable ? 0 : (float)Math.Clamp(glassAmt.Value, 0, 1);
        Glass = glass > 0.001f && box.Bottom > 0.5f && vis > 0.002f ? (box, r, glass * vis, notch > 0.5f) : null;

        // The hidden-state indicator: a small neutral pill left behind at the top
        // edge. It used to sit on a slightly larger fill in the glow's color, meant
        // as a halo; unblurred, it read as a thin purple outline instead.
        float ind = (float)indicator.Value;
        if (ind > 0.01f)
            c.Fill(Box.Centered(CX, 3.5f, 44, 5), Col.Gray(0.42f, 0.9f * ind), 2.5f);

        // the pill under the strip goes in first, so the strip (its glow along the lower edge) is drawn over the seam
        // where they meet: drawn after, its top edge covered the glow's line wherever it hung
        LayoutUnder(box, vis);
        GlassUnder = Glass == null || underK < 0.01f ? null
            : underNotch ? (new Box(underNow.X, underNow.Y, underNow.W, Math.Max(1, underNow.H * underK)), underR, glass * vis, true) : (underNow, underR, glass * vis * underK, false);
        DrawUnderBody(c, box, vis, glass);

        if (box.Bottom > 0.5f && vis > 0.002f)
        {
            using var pill = PillGeometry(box, r);
            using var notchGeo = notch > 0.001f ? NotchGeometry(box, r) : null;

            float beat = Beat();
            // the music-reactive boost eases in and out (a hard switch on
            // pause or tab change was a visible flicker)
            float rx = (float)reactive.Value;
            float g = (float)glowAmt.Value * vis * (1 + rx * (0.75f * beat - 0.25f));
            var clip = notch > 0.5f && notchGeo != null ? notchGeo : pill;
            void Chrome()
            {
                // depth: a soft shadow once the island is large enough to float over content
                // (none under glass: it would show through, darkening it from inside)
                float shadowAmt = Ease.Clamp01((box.H - 60) / 80) is var sa ? (float)sa * (1 - glass) : 0;
                if (shadowAmt > 0.01f && !StripInGame)
                    c.DropShadow(16, new Color4(0, 0, 0, 0.55f * shadowAmt * vis), 6, () => c.C.FillGeometry(pill, c.Brush(Col.Black)));
                // the body: pure black, so on the OLED it is simply pixels switched off
                // (with Sea glass, a tint over the frosted desktop instead)
                if (notch < 0.999f) { c.Push(null, (1 - notch) * vis * Tint(glass)); FillBody(c, pill, box); c.Pop(); }
                if (notchGeo != null) { c.Push(null, notch * vis * Tint(glass)); FillBody(c, notchGeo, box); c.Pop(); }
            }
            // The shadow and body (the blurred, expensive part) are cached while
            // the shape is still; the glow is cheap gradients, drawn live so it
            // can drift.
            bool still = W.Settled && H.Settled && R.Settled && Y.Settled && styleT.Settled && presence.Settled && squish.Settled && lean.Settled && pull.Settled;
            // (Tinted's body follows the song's colors: drawn live)
            if (Cfg.Theme == "tinted") still = false;
            string key = still ? $"{box.X:0.0},{box.Y:0.0},{box.W:0.0},{box.H:0.0},{r:0.0},{notch:0.00},{vis:0.00},{glass:0.00},{Cfg.Theme},{Gfx.Generation}" : null;
            if (still && key == chromeKey && chromeBmp != null) c.DrawBitmapAtOrigin(chromeBmp);
            else if (still) { chromeBmp = c.Snapshot(chromeBmp, Chrome); chromeKey = key; c.DrawBitmapAtOrigin(chromeBmp); }
            else { chromeKey = null; Chrome(); }
            if (g > 0.01f || beat > 0.01f) DrawTheme(c, box, r, clip, g, beat);
            // a hairline highlight that catches the edge, like light on glass:
            // clipped to the shape, so only its inner half shows and nothing
            // spills past the island's outline
            // (no brighter on glass: a clear line all round read as a border drawn on it)
            float rim = Cfg.Theme switch { "graphite" => 0.12f, "ink" => 0.05f, _ => 0.08f };
            if (notch < 0.5f) { c.Push(pill, 1); c.C.DrawGeometry(pill, c.Brush(Col.White.A(rim * vis * (1 - notch))), 1.5f); c.Pop(); }

            // content
            RowShape = ShapeWithEars(box, notch > 0.5f);
            c.Push(clip, vis);
            // laid out at the size the island is heading for, and revealed by its shape as it grows: laid out
            // at the moving size, Home's tiles re-flowed (and re-measured their text) every frame of the
            // animation, which hitched, and a list too tall for the half-grown island showed a scroll bar
            var area = new Box(box.CX - (float)W.Target / 2, box.Y, (float)W.Target, (float)H.Target);
            float t = (float)xfade.Value;
            if (prevPage != null)
            {
                float pt = (float)prevFade.Value;
                // keep it centered on the island but at its own size and height
                var pa = new Box(area.CX - prevArea.W / 2, area.Y, prevArea.W, prevArea.H);
                DrawPage(c, prevPage, pa, pt * pt, false);
            }
            if (page != null) DrawPage(c, page, area, t, true);
            c.Pop();
        }
        DrawUnder(c, box, vis, glass);
        DrawInline(c, box);
        DrawMenu(c);
        Ux.DrawFocus(c);
        DrawTooltip(c);
        Ux.EndFrame();
        UpdateHitArea(box, r);
        // what's shown wants another size than the island is heading for (Home Assistant came up while the
        // island was open on its tab, and it kept another tab's height): it re-sizes
        if (page != null && Mode is not (Mode.Hidden or Mode.Off) && !resizeQueued)
        {
            var (tw, th, _) = page.Size(this);
            if (Math.Abs(tw - W.Target) > 0.5 || Math.Abs(th - H.Target) > 0.5) { resizeQueued = true; Ui.Post(() => { resizeQueued = false; Retarget(); }); }
        }
    }

    bool resizeQueued;
    bool mediaWasPlaying, hidingByItself;
    /// <summary>Hidden after inactivity (not by hand): media starting may bring it back.</summary>
    public bool HiddenByItself { get; private set; }
    ID2D1Bitmap1 chromeBmp; string chromeKey;
    bool GlowColorsSettled()
    {
        for (int i = 0; i < 3; i++) if (Math.Abs(glow[i].R - glowTarget[i].R) + Math.Abs(glow[i].G - glowTarget[i].G) + Math.Abs(glow[i].B - glowTarget[i].B) > 0.004f) return false;
        return true;
    }

    void DrawPage(Canvas c, Page p, Box area, float t, bool live)
    {
        if (t <= 0.003f) return;
        // Apple's content transition: the incoming page scales up from slightly
        // small, fades and de-blurs as the shape settles; the outgoing one shrinks
        // a touch and blurs away, quickly.
        float s = Ux.ReduceMotion ? 1 : live ? 0.93f + 0.07f * t : 0.96f + 0.04f * t;
        float blur = Ux.ReduceMotion ? 0 : (1 - t) * (live ? 8 : 12);
        var old = c.ScaleAbout(s, area.CX, area.Y + area.H * 0.45f);
        // The outgoing page is never clickable; the incoming one only once it is
        // at least half there - nothing can be pressed by accident mid-morph.
        var ux = live && t >= 0.5f ? Ux : GhostUx(c);
        c.Blurred(blur, () => p.Draw(this, c, ux, area, t), t);
        c.Transform = old;
    }

    Ux shadowUx;
    Ux GhostUx(Canvas c) { shadowUx ??= new Ux { ReduceMotion = true }; shadowUx.BeginFrame(c); return shadowUx; }

    float beatSmooth;
    /// <summary>The glow's visualizer is rising from the island's lower edge right now (media playing, shown, the settings on).</summary>
    internal bool VisualizerShowing => ReactiveShowing();
    internal float BeatNow => beatSmooth;
    bool ReactiveShowing() => VisualizerRoom && Svc.Media.Current.Playing;
    /// <summary>
    /// Whether the visualizer belongs in this view, playing or paused: the room kept for it goes by this, so a
    /// pause doesn't shrink the island under lyrics that stay where they are (it bounced on every pause and play).
    /// </summary>
    internal bool VisualizerRoom
    {
        get
        {
            var m = Svc?.Media;
            // it rises out of the glow, in its colors; Ink draws it white, with no glow to rise from
            return m?.Current != null && Cfg.MediaWaveform && (Cfg.Glow || Cfg.Theme == "ink") &&
                (Mode == Mode.Peek || (Mode == Mode.Rest && page == P.Compact && P.Compact.Kind == "media") || (Mode == Mode.Expanded && P.Dashboard.CurrentTabId == "media"));
        }
    }
    /// <summary>
    /// 0..1 loudness of what's playing, when the media is what the island is
    /// showing (compact, peek, Now Playing): the glow's pulse. The bars or wave along
    /// the edge follow the frequencies (<see cref="IMediaSource.Spectrum"/>) when known.
    /// </summary>
    float Beat()
    {
        var m = Svc?.Media;
        // a small floor keeps it breathing between beats, but only while sound plays: silent, it lies still
        float lv = ReactiveShowing() ? m.Loudness : 0;   // against the song's own peak: quiet playback pulses too
        float target = ReactiveShowing() && m.Sounding ? Math.Clamp(0.12f + lv * 1.6f, 0, 1) : 0;
        // over a game a frame comes once a second: fading by the frame, the bars of the song would stay for half a minute
        if (StripInGame && target == 0) return beatSmooth = 0;
        // fast attack, slower release, like a VU needle
        beatSmooth = target > beatSmooth ? beatSmooth + (target - beatSmooth) * 0.6f : beatSmooth + (target - beatSmooth) * 0.12f;
        if (beatSmooth < 0.002f) beatSmooth = 0;
        return beatSmooth;
    }

    /// <summary>Where each glow color sits along the edge (0..1), drifting slowly and independently.</summary>
    /// <summary>
    /// Where the edge gradient's three colors sit: at the pools, but never
    /// closer than <paramref name="gap"/> to each other or the ends. The pools
    /// drift in their own lanes (left, middle, right), so the order never
    /// changes, and clamping keeps every stop moving continuously.
    /// </summary>
    internal static float[] EdgeStops(float[] xs, float gap = EdgeGap)
    {
        float lo = 0.06f, hi = 0.94f;
        float p0 = Math.Clamp(xs[0], lo, hi - 2 * gap);
        float p1 = Math.Clamp(xs[1], p0 + gap, hi - gap);
        float p2 = Math.Clamp(xs[2], p1 + gap, hi);
        return new[] { p0, p1, p2 };
    }

    /// <summary>
    /// The clock the glow drifts by. It runs only while the colors may move: held where it is with Glow drift off or
    /// Reduce motion on, and over a game (every frame drawn over a G-Sync game can make it flicker, and the strip
    /// draws only when something changes); it carries on from there afterwards rather than jumping.
    /// </summary>
    double DriftNow => driftT;
    internal double DriftClockForTest => driftT;
    double driftT;

    float[] BlobX() => BlobX(DriftNow, (float)Cfg.GlowDriftRange);

    /// <summary>How close the edge's colors may come (a fraction of the width).</summary>
    internal const float EdgeGap = 0.16f;

    /// <summary>
    /// Where the glow's three colors are, across the island (0 to 1), at a time on the drift clock. Every theme takes
    /// them from here (Aurora's and Sea glass's pools, Halo's rim, the edge line and the visualizer, Tinted's wash), so
    /// they move together. Each wanders a fifth to a quarter of the width, one swing every 11 to 18 seconds: slower,
    /// it was too slow to see.
    /// </summary>
    /// <param name="range">How far they wander, against the usual (Settings' Drift distance).</param>
    internal static float[] BlobX(double now, float range = 1)
    {
        return new[]
        {
            0.20f + 0.20f * range * (float)Math.Sin(now * 0.58 + 0.4),
            0.50f + 0.24f * range * (float)Math.Sin(now * 0.34 + 2.1),
            0.80f + 0.20f * range * (float)Math.Sin(now * 0.46 + 4.0),
        };
    }

    /// <summary>
    /// The colorful rim: three soft color pools (radial gradients, no blur
    /// effects - cheap enough to redraw every frame) that drift left and right
    /// on their own slow rhythms. Inside the body they glow up from the lower
    /// edge; outside, a thin halo bleeds past it. With media showing, a small
    /// visualizer rises from the edge.
    /// </summary>
    void DrawGlow(Canvas c, Box box, float r, ID2D1Geometry clip, float g, float beat)
    {
        var xs = BlobX();
        float depth = Math.Min(box.H * 1.1f, (40 + box.H * 0.2f) * (1 + 0.45f * beat));
        // inner pools
        c.Push(clip, 1);
        for (int i = 0; i < 3; i++)
        {
            float cx = box.X + box.W * xs[i];
            using var br = c.Radial(new Vector2(cx, box.Bottom + depth * 0.15f), box.W * 0.30f, depth,
                (0, glow[i].A(0.95f * g)), (0.45f, glow[i].A(0.42f * g)), (1, glow[i].A(0)));
            c.Fill(new Box(cx - box.W * 0.30f, box.Bottom - depth, box.W * 0.60f, depth * 1.2f), br);
        }
        // a crisper bright line along the lower edge, colored by where the pools
        // are. Its stops are kept apart (EdgeStops): two pools passing close
        // put two colors a fraction of a pixel apart, a hard edge in the line
        // and in the visualizer drawn with it.
        var st = EdgeStops(xs);
        using var edge = c.Linear(new Vector2(box.X, 0), new Vector2(box.Right, 0),
            (0, glow[0].A(0)), (st[0], glow[0].A(0.9f * g)), (st[1], glow[1].A(g)), (st[2], glow[2].A(0.9f * g)), (1, glow[2].A(0)));
        c.Fill(new Box(box.X, box.Bottom - 2.2f, box.W, 2.2f), edge);
        DrawVisualizer(c, box, r, beat, edge);
        c.Pop();
        // Everything above is drawn inside the island's shape. There used to be
        // an "outer halo" here too, the pools again just past the lower edge,
        // which left a colored haze hanging under the island on any wallpaper.
    }

    /// <summary>The music rising from the lower edge, in <paramref name="brush"/> (already clipped to the shape): bars, or the wave (Settings' Live waveform). Bass on the left, treble on the right.</summary>
    /// <param name="r">The radius of the island's lower corners.</param>
    void DrawVisualizer(Canvas c, Box box, float r, float beat, ID2D1Brush brush)
    {
        if (beat <= 0.01f) return;
        float shown = Math.Clamp(beat / 0.12f, 0, 1);   // fades with the pulse when the media stops or leaves
        var spectrum = Svc?.Media?.Spectrum;
        if (Cfg.WaveformStyle == "wave") DrawWave(c, box, spectrum != null ? WaveLevels(spectrum, box.W) : OwnRhythm(WaveCount(box.W), beat), shown, brush);
        else DrawBars(c, box, r, spectrum != null ? EdgeLevels(spectrum, box.W - 2 * r) : OwnRhythm(BarCount(box.W - 2 * r, SpectrumAnalyzer.Bands), beat), shown, brush);
    }

    /// <summary>Levels for music of which only the loudness is known: each has its own rhythm.</summary>
    float[] OwnRhythm(int n, float beat)
    {
        double now = Clock.Now;
        var levels = new float[n];
        for (int i = 0; i < n; i++)
        {
            double ph = i * 2.399;   // golden-angle spread keeps neighbors out of step
            float wob = (float)(0.5 + 0.5 * Math.Sin(now * (4.2 + (i % 5) * 0.9) + ph)) * (float)(0.6 + 0.4 * Math.Sin(now * 1.7 + ph * 0.5));
            float center = 1 - Math.Abs(i - n / 2f) / (n / 2f) * 0.55f;
            levels[i] = beat * wob * center;
        }
        return levels;
    }

    /// <summary>Thin bars, each its own range of frequencies, softening into the glow toward their tops.</summary>
    void DrawBars(Canvas c, Box box, float r, float[] levels, float shown, ID2D1Brush brush)
    {
        var bars = BarBoxes(box, r, levels, shown);
        float high = bars.Max(b => b.H);
        // one fade for them all, by height: hard-topped, they read as a ruler's marks laid over the glow
        using var fade = c.Linear(new Vector2(0, box.Bottom - high), new Vector2(0, box.Bottom), (0, Col.White.A(0.45f)), (1, Col.White));
        c.Push(null, 1, fade);
        // only their tops are round: they grow out of the island's edge, and with round feet they read as pills laid on
        // it, plainest in Ink where nothing colors them. The feet go past the edge, where the island's shape cuts them
        foreach (var b in bars) c.Fill(new Box(b.X, b.Y, b.W, b.H + b.W), brush, b.W / 2);
        c.Pop();
    }

    /// <summary>
    /// Where the bars stand: only along the straight part of the lower edge, the ones at its ends held down a little.
    /// They used to run the island's whole width, and the rounded corners sliced the outer ones off, so they looked
    /// like they came out past its edge.
    /// </summary>
    internal static Box[] BarBoxes(Box box, float r, float[] levels, float shown)
    {
        int n = levels.Length;
        float x0 = box.X + r, step = (box.W - 2 * r) / n, scale = Math.Min(1, box.H / 60f);
        var bars = new Box[n];
        for (int i = 0; i < n; i++)
        {
            float end = Math.Min(i, n - 1 - i) switch { 0 => 0.6f, 1 => 0.85f, _ => 1 };
            float h = (3 + 28 * shown * levels[i] * end) * scale;
            bars[i] = new Box(x0 + i * step + step * 0.3f, box.Bottom - h, step * 0.4f, h);
        }
        return bars;
    }

    /// <summary>About one bar every 7 DIPs, but never more than there are bands: each has bands of its own.</summary>
    static int BarCount(float width, int bands) => Math.Clamp((int)(width / 7), 8, Math.Max(8, bands));

    /// <summary>The bars' levels for a lower edge <paramref name="width"/> long, bass first.</summary>
    internal static float[] EdgeLevels(float[] spectrum, float width)
    {
        return Lifted(spectrum, BarCount(width, spectrum.Length));
    }

    /// <summary><paramref name="n"/> levels from the bands, the quiet ones lifted a little: at their true size, all but the bass of a loud song lay flat along the edge.</summary>
    static float[] Lifted(float[] spectrum, int n)
    {
        var l = new float[n];
        for (int i = 0; i < n; i++) l[i] = MathF.Pow(SpectrumAnalyzer.Bar(spectrum, i, n), 0.7f);
        return l;
    }

    /// <summary>
    /// Three soft waves through the same levels, one behind the other, each with crests that travel slowly its own
    /// way: the sound lifts them, the travel keeps them waves. One still shape through the levels was a ramp, high at
    /// the bass and flat from there on. Each fades as it rises, and the front one has a fine lit crest.
    /// </summary>
    void DrawWave(Canvas c, Box box, float[] levels, float shown, ID2D1Brush brush)
    {
        double now = Cfg.ReduceMotion ? 0 : Clock.Now;
        float scale = Math.Min(1, box.H / 100f), top = WaveHeight * scale;   // the pill's stays under the song's name
        foreach (var (passes, tall, alpha, length, speed) in new[] { (3, 1f, 0.28f, 210f, 0.8), (2, 0.9f, 0.4f, 160f, -1.1), (1, 0.78f, 0.8f, 124f, 1.5) })
        {
            var h = Rippled(WaveHeights(levels, passes, top * tall * shown), box.W, length, now * speed + length);
            float high = h.Max();
            if (high < 0.5f) continue;
            using var shape = WaveGeometry(box, h);
            using var fade = c.Linear(new Vector2(0, box.Bottom - high), new Vector2(0, box.Bottom), (0, Col.White.A(0.3f * alpha)), (0.55f, Col.White.A(0.66f * alpha)), (1, Col.White.A(alpha)));
            c.Push(null, 1, fade);
            c.C.FillGeometry(shape, brush);
            c.Pop();
            if (passes > 1) continue;
            c.Push(null, 0.55f * Math.Clamp(high / 8, 0, 1));
            c.C.DrawGeometry(shape, brush, 1.2f);
            c.Pop();
        }
    }

    /// <summary>Crests <paramref name="length"/> DIPs apart across the wave's heights, at <paramref name="phase"/>: between half and all of each height, so a trough never reaches the edge.</summary>
    internal static float[] Rippled(float[] h, float width, float length, double phase)
    {
        var l = new float[h.Length];
        for (int i = 0; i < h.Length; i++)
            l[i] = h[i] * (0.74f + 0.26f * (float)Math.Sin((i + 0.5f) * width / h.Length / length * 2 * Math.PI - phase));
        return l;
    }

    /// <summary>How tall the wave stands at a full level (an island under 100 DIPs high scales it down).</summary>
    const float WaveHeight = 64;

    /// <summary>The wave's height at each level, each blended with its neighbors <paramref name="passes"/> times (a little of each pass's 1-2-1).</summary>
    internal static float[] WaveHeights(float[] levels, int passes, float top)
    {
        var h = (float[])levels.Clone();
        for (int p = 0; p < passes; p++)
        {
            var was = (float[])h.Clone();
            for (int i = 0; i < h.Length; i++) h[i] = (was[Math.Max(0, i - 1)] + 2 * was[i] + was[Math.Min(h.Length - 1, i + 1)]) / 4;
        }
        // the two points nearest each end are held down, so it rises out of the corners: at full height there, a loud
        // bass stood as a straight wall beside the rounded corner and looked cut off, or spilling past it
        for (int i = 0; i < h.Length; i++) h[i] *= top * Math.Min(i, h.Length - 1 - i) switch { 0 => 0.35f, 1 => 0.8f, _ => 1 };
        return h;
    }

    /// <summary>
    /// The wave's shape across <paramref name="box"/>'s lower edge: a level at the middle of its share of the width,
    /// down to nothing at both ends. It leans through each point the way its neighbors lie, but lies flat at a top or
    /// a bottom, so it never swings past a level or under the edge.
    /// </summary>
    static ID2D1PathGeometry WaveGeometry(Box box, float[] h)
    {
        int n = h.Length + 2;
        float share = box.W / h.Length;
        var x = new float[n]; var y = new float[n]; var lean = new float[n];
        x[0] = box.X; x[^1] = box.Right;
        for (int i = 0; i < h.Length; i++) { x[i + 1] = box.X + (i + 0.5f) * share; y[i + 1] = h[i]; }
        for (int i = 1; i < n - 1; i++)
        {
            float before = (y[i] - y[i - 1]) / (x[i] - x[i - 1]), after = (y[i + 1] - y[i]) / (x[i + 1] - x[i]);
            lean[i] = before * after <= 0 ? 0 : 2 * before * after / (before + after);
        }
        var g = Gfx.D2DFactory.CreatePathGeometry();
        using var s = g.Open();
        s.BeginFigure(new Vector2(x[0], box.Bottom), FigureBegin.Filled);
        for (int i = 1; i < n; i++)
        {
            float third = (x[i] - x[i - 1]) / 3;
            s.AddBezier(new BezierSegment
            {
                Point1 = new Vector2(x[i - 1] + third, box.Bottom - y[i - 1] - lean[i - 1] * third),
                Point2 = new Vector2(x[i] - third, box.Bottom - y[i] + lean[i] * third),
                Point3 = new Vector2(x[i], box.Bottom - y[i]),
            });
        }
        s.EndFigure(FigureEnd.Closed);
        s.Close();
        return g;
    }

    static int WaveCount(float width) => Math.Clamp((int)(width / 24), 8, 24);

    /// <summary>The levels the wave runs through for an island <paramref name="width"/> wide, about one every 24 DIPs: closer together it read as a jagged skyline.</summary>
    internal static float[] WaveLevels(float[] spectrum, float width)
    {
        return Lifted(spectrum, WaveCount(width));
    }

    // ---- themes (a prototype: Config.Theme, not in Settings yet) ----------------------------------------------

    /// <summary>The body: black, or Graphite's lifted grey, or Tinted's deep wash of the glow's colors.</summary>

    /// <param name="span">Where a wash across it runs from and to, when not its own width: the pill under the strip
    /// takes the strip's, so their colors line up.</param>
    void FillBody(Canvas c, ID2D1Geometry shape, Box box, Box? span = null)
    {
        // the whole shape, the notch's ears included: filled over the island's box alone, they were left black
        var rb = shape.GetBounds();
        box = new Box(rb.Left, Math.Max(rb.Top, box.Y - 1), rb.Right - rb.Left, box.Bottom - Math.Max(rb.Top, box.Y - 1));
        var across = span is { } sp ? new Box(sp.X, box.Y, sp.W, box.H) : box;
        switch (Cfg.Theme)
        {
            case "graphite":
                c.C.FillGeometry(shape, c.Brush(Col.Hex(0x1d1e22)));
                // light from above: the top a touch lighter, as a raised surface catches it
                using (var hi = c.Linear(new Vector2(0, box.Y), new Vector2(0, box.Y + Math.Min(40, box.H)), (0, Col.White.A(0.05f)), (1, Col.White.A(0))))
                { c.Push(shape, 1); c.Fill(box, hi); c.Pop(); }
                break;
            case "tinted":
                {
                    c.C.FillGeometry(shape, c.Brush(Col.Black));
                    // dithered: so dark a wash across the whole island banded in steps. Its colors sit where the
                    // glow's pools are and drift with them, the dithered picture refilled for each frame's place
                    // (see Canvas.DitheredLinearX)
                    var st = EdgeStops(BlobX(DriftNow, (float)Cfg.GlowDriftRange));
                    Color4 c0 = Col.Mix(Col.Black, glow[0], 0.25f), c1 = Col.Mix(Col.Black, glow[1], 0.17f), c2 = Col.Mix(Col.Black, glow[2], 0.25f);
                    c.Push(shape, 1);
                    // run across the span (the shape clips it); past the span's ends it holds the end colors
                    c.DitheredLinearX(across, (0, c0), (st[0], c0), (st[1], c1), (st[2], c2), (1, c2));
                    c.Pop();
                    break;
                }
            default:
                c.C.FillGeometry(shape, c.Brush(Col.Black));
                break;
        }
    }

    /// <summary>The light on the island, per theme; the visualizer in all of them.</summary>
    void DrawTheme(Canvas c, Box box, float r, ID2D1Geometry clip, float g, float beat)
    {
        string th = Cfg.Theme;
        if (th is "aurora" or "glass") { if (g > 0.01f) DrawGlow(c, box, r, clip, g, beat); return; }   // as it always was
        var xs = BlobX();
        var st = EdgeStops(xs);
        using var edge = c.Linear(new Vector2(box.X, 0), new Vector2(box.Right, 0),
            (0, glow[0].A(0)), (st[0], glow[0].A(0.9f * g)), (st[1], glow[1].A(g)), (st[2], glow[2].A(0.9f * g)), (1, glow[2].A(0)));
        c.Push(clip, 1);
        switch (th)
        {
            case "halo":
                // the rim lit all the way round, softest furthest in: strokes on the outline, clipped to its inside
                // (its colors where the pools are, so they drift along it as they do along Aurora's edge)
                foreach (var (w, a) in new[] { (12f, 0.06f), (6f, 0.14f), (2.6f, 0.85f) })
                {
                    using var ring = c.Linear(new Vector2(box.X, 0), new Vector2(box.Right, 0), (0, glow[0].A(a * g)), (st[0], glow[0].A(a * g)), (st[1], glow[1].A(a * g)), (st[2], glow[2].A(a * g)), (1, glow[2].A(a * g)));
                    c.C.DrawGeometry(clip, ring, w);
                }
                break;
            case "graphite":
            case "tinted":
                // one thin line of the color along the lower edge, nothing more
                c.Fill(new Box(box.X, box.Bottom - 1.6f, box.W, 1.6f), edge);
                break;
        }
        c.Pop();
        c.Push(clip, 1);
        // Ink's is white; the wave is a solid shape, so it takes less of it than the bars
        DrawVisualizer(c, box, r, beat, th == "ink" ? c.Brush(Col.White.A(Cfg.WaveformStyle == "wave" ? 0.34f : 0.42f)) : edge);
        c.Pop();
    }

    void UpdateHitArea(Box box, float r)
    {
        if (Mode == Mode.Off) { Host.SetHitArea(default, 0); return; }
        // over a game nothing on the strip takes a click, not even a call's line: every click is the game's
        if (ClicksPassThrough || IsAside) { Host.SetHitArea(default, 0); return; }
        if (Mode == Mode.Hidden)
        {
            if (box.Bottom > 10) { Host.SetHitArea(default, 0); return; }   // still sliding away: not a target
            // the indicator itself is clickable; reveal-on-approach is polled
            Host.SetHitArea(Box.Centered(CX, 4, 64, 8), 4);
            return;
        }
        // include the gap above the pill so throwing the cursor to the top edge lands on it (and the pill under
        // the strip, when there is one)
        float bottom = underBox.W > 0 ? Math.Max(box.Bottom, underBox.Bottom) : box.Bottom;
        var hit = new Box(Math.Min(box.X, underBox.W > 0 ? underBox.X : box.X), 0, Math.Max(box.W, underBox.W), Math.Max(4, bottom));
        Host.SetHitArea(hit, r, MenuBox);
    }

    // ---- shapes -------------------------------------------------------------

    public static ID2D1PathGeometry PillGeometry(Box b, float r)
    {
        var g = Gfx.D2DFactory.CreatePathGeometry();
        using var s = g.Open();
        r = Math.Min(r, Math.Min(b.W, b.H) / 2);
        float x0 = b.X, x1 = b.Right, y0 = b.Y, y1 = b.Bottom;
        s.BeginFigure(new Vector2(x0 + r, y0), FigureBegin.Filled);
        s.AddLine(new Vector2(x1 - r, y0));
        Corner(s, x1, y0 + r, r);
        s.AddLine(new Vector2(x1, y1 - r));
        Corner(s, x1 - r, y1, r);
        s.AddLine(new Vector2(x0 + r, y1));
        Corner(s, x0, y1 - r, r);
        s.AddLine(new Vector2(x0, y0 + r));
        Corner(s, x0 + r, y0, r);
        s.EndFigure(FigureEnd.Closed);
        s.Close();
        return g;
    }

    /// <summary>
    /// The classic notch: square top flush with the bezel, rounded bottom
    /// corners, and concave "ears" where it meets the screen edge so it reads as
    /// part of the display rather than a box stuck on it.
    /// </summary>
    public static ID2D1PathGeometry NotchGeometry(Box b, float r, bool fromScreenEdge = true)
    {
        var g = Gfx.D2DFactory.CreatePathGeometry();
        using var s = g.Open();
        float ear = Math.Min(10, b.H * 0.35f);
        r = Math.Min(r, Math.Min(b.W / 2, b.H - ear));
        float x0 = b.X, x1 = b.Right, y1 = b.Bottom, top = fromScreenEdge ? Math.Min(b.Y, 0) - 1 : b.Y - 1;
        float earTop = b.Y;   // ears hug the screen edge even while sliding
        s.BeginFigure(new Vector2(x0 - ear, top), FigureBegin.Filled);
        s.AddLine(new Vector2(x0 - ear, earTop));
        s.AddArc(new ArcSegment(new Vector2(x0, earTop + ear), new Size(ear, ear), 0, SweepDirection.Clockwise, ArcSize.Small));
        s.AddLine(new Vector2(x0, y1 - r));
        s.AddArc(new ArcSegment(new Vector2(x0 + r, y1), new Size(r, r), 0, SweepDirection.CounterClockwise, ArcSize.Small));
        s.AddLine(new Vector2(x1 - r, y1));
        s.AddArc(new ArcSegment(new Vector2(x1, y1 - r), new Size(r, r), 0, SweepDirection.CounterClockwise, ArcSize.Small));
        s.AddLine(new Vector2(x1, earTop + ear));
        s.AddArc(new ArcSegment(new Vector2(x1 + ear, earTop), new Size(ear, ear), 0, SweepDirection.Clockwise, ArcSize.Small));
        s.AddLine(new Vector2(x1 + ear, top));
        s.EndFigure(FigureEnd.Closed);
        s.Close();
        return g;
    }

    /// <summary>A quarter-circle corner ending at (ex, ey), clockwise.</summary>
    static void Corner(ID2D1GeometrySink s, float ex, float ey, float r)
    {
        s.AddArc(new ArcSegment(new Vector2(ex, ey), new Size(r, r), 0, SweepDirection.Clockwise, ArcSize.Small));
    }
}
