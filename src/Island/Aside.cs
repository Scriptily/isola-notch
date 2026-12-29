using Isola.App;
using Isola.Services;
using Isola.Render;

namespace Isola.Island;

/// <summary>
/// The island out of the way of what's under it, for as long as that's in use: a tap of Ctrl or a shake of the mouse
/// on it, or typing in a box behind it. Hidden stays hidden until it's asked back; this comes back by itself.
/// The mode doesn't change while it's away, so a notice, a call or the volume shows as ever and it goes away again after.
/// </summary>
public sealed partial class Island
{
    /// <summary>What the app saw of the pointer and the keyboard at one look (the island's window, in DIPs).</summary>
    /// <param name="Other">a key besides Ctrl is down, or was since the last look</param>
    /// <param name="IBeam">the pointer is over text</param>
    /// <param name="Window">the window with the keyboard</param>
    public readonly record struct Look(float X, float Y, bool OnScreen, bool Button, bool Ctrl, bool Other, bool IBeam, nint Window);

    /// <summary>Ctrl held longer than this is held for something, not tapped.</summary>
    internal const double TapWithin = 0.5;
    /// <summary>It comes back this long after the pointer has left where it was and nothing is typed there.</summary>
    internal const double BackAfter = 0.45;
    /// <summary>The pointer is still at its place this far around it (DIPs).</summary>
    internal const float SpotMargin = 14;
    /// <summary>A text cursor in the island's row this far beside it is in a box that likely goes on under it.</summary>
    internal const float TypingReach = 360;
    /// <summary>A box's edge is about this far above its text, so text this little below the island is in a box it covers. (A browser's address bar, the row under its tabs, is further down.)</summary>
    internal const float BoxPadding = 8;

    bool aside, leftSpot, refused;
    string asideFor;                          // "typing", or what sent it away by hand
    Alert asideNotice;                        // the notice sent away with it; another one shows
    double clearSince = double.NaN, atEdgeSince = double.NaN, ctrlAt = double.NaN;
    bool ctrlClean, buttonWas;
    readonly Shake across = new(), upDown = new();

    // typing behind it: a text cursor the app read there, or a click on text there when the cursor can't be read
    bool caretThere, caretKnown, clickedText; Box? lastCaret, leftCaret; int caretMisses; nint typingIn;
    bool TypingThere => caretThere || clickedText;

    /// <summary>Stepped aside: nothing of it shows or takes a click, whatever the mode is.</summary>
    public bool IsAside => aside && Mode switch
    {
        Mode.Rest or Mode.Peek => (UnderAlert == null || ReferenceEquals(UnderAlert, asideNotice)) && UnderHud == null,
        Mode.Alert => asideNotice != null && SameNotice(CurrentAlert, asideNotice),
        _ => false,
    };

    /// <summary>Out of the way with something hidden or aside: what the shortcut and the tray menu bring back.</summary>
    public bool OutOfSight => Mode == Mode.Hidden || IsAside;

    /// <summary>Where the island is when it's out, the pill under it included.</summary>
    internal Box Spot
    {
        get
        {
            var s = Shape.Offset(0, -(float)Y.Value);
            if (underBox.W <= 0) return s;
            var u = underBox.Offset(0, -(float)Y.Value);
            float l = Math.Min(s.X, u.X), t = Math.Min(s.Y, u.Y);
            return new Box(l, t, Math.Max(s.Right, u.Right) - l, Math.Max(s.Bottom, u.Bottom) - t);
        }
    }

    bool AtSpot(float x, float y) { var s = Spot; return x >= s.X - SpotMargin && x <= s.Right + SpotMargin && y <= s.Bottom + SpotMargin; }
    /// <summary>In the row the island is in, under it or close enough beside it that the same box likely goes under it.</summary>
    bool InRow(float x, float top, float bottom) { var s = Spot; return bottom > 0 && top < s.Bottom + BoxPadding && x >= s.X - TypingReach && x <= s.Right + TypingReach; }

    /// <summary>Whether it could step aside now: resting, hovered or showing a notice (one that came while it was aside too), not over a game and not in use.</summary>
    bool CanStepAside => !IsAside && !StripInGame && !Blocked && !traveling && !KeyboardTaken && !menuOpen && Ux.Dragging == null
        && (Mode is Mode.Rest or Mode.Peek or Mode.Hud or Mode.Alert);

    /// <summary>How soon the app should look at the pointer again for this; infinity when there's nothing to look for.</summary>
    internal double AsidePoll(float x, float y, bool onScreen, bool moving)
    {
        if (StripInGame || Blocked || Mode is Mode.Off or Mode.Hidden or Mode.Hello or Mode.Expanded or Mode.Search) return double.PositiveInfinity;
        if (aside) return onScreen && AtSpot(x, y) ? 0.03 : 0.05;
        if (Cfg.AsideCtrl || Cfg.AsideShake)
        {
            if (onScreen && AtSpot(x, y)) return 0.016;
            var s = Spot;
            if (Cfg.AsideShake && moving && onScreen && Math.Abs(x - s.CX) < s.W / 2 + 400 && y < s.Bottom + 200) return 0.016;
        }
        if (Cfg.AsideTyping && onScreen && InRow(x, y, y + 1)) return 0.03;   // a click on the box beside it is over in a tenth of a second
        return Cfg.AsideTyping ? 0.15 : Cfg.AsideCtrl || Cfg.AsideShake ? 0.2 : double.PositiveInfinity;
    }

    /// <summary>One look at the pointer and the keyboard: steps aside or comes back.</summary>
    public void Watch(Look a)
    {
        double now = Clock.Now;
        bool pressed = a.Button && !buttonWas; buttonWas = a.Button;
        if (StripInGame || Blocked || Mode is Mode.Off or Mode.Hidden or Mode.Hello or Mode.Expanded or Mode.Search)
        {
            ctrlAt = double.NaN; across.Reset(); upDown.Reset(); return;
        }
        bool over = a.OnScreen && AtSpot(a.X, a.Y);

        // ---- typing there ----
        if (pressed)
        {
            // a click on text in the island's row: whatever the app says of its cursor, that's a box being typed in
            // (Spotify's search). A click anywhere else is done with it.
            bool text = a.IBeam && a.OnScreen && InRow(a.X, a.Y, a.Y + 1);
            if (text) { clickedText = true; typingIn = 0; refused = false; leftCaret = null; }
            else
            {
                clickedText = false;
                // a click away from it ends it, though the app may go on telling of a cursor there; one that moves is typed in
                if (caretThere && !(a.OnScreen && InRow(a.X, a.Y, a.Y + 1))) { caretThere = false; leftCaret = lastCaret; }
            }
        }
        else if (!a.Button && clickedText && typingIn == 0) typingIn = a.Window;   // (the click brings its window forward first)
        if (typingIn != 0 && a.Window != typingIn) { clickedText = caretThere = caretKnown = false; typingIn = 0; }
        if (!TypingThere) refused = false;

        // ---- sent away by hand ----
        if (CanStepAside)
        {
            if (Cfg.AsideCtrl) Tapped(a, over, now);
            if (Cfg.AsideShake && !IsAside) Shaken(a, now);
        }
        else { ctrlAt = double.NaN; across.Reset(); upDown.Reset(); }

        if (!aside)
        {
            if (Cfg.AsideTyping && TypingThere && !refused && CanStepAside && Mode is Mode.Rest or Mode.Peek && !(Mode == Mode.Peek && over)) StepAway("typing");
            return;
        }

        // ---- coming back ----
        if (!over) leftSpot = true;
        // resting at the top edge brings it back as it does when it's hidden, also while typing (to pause the song)
        bool edge = leftSpot && over && !a.Button && a.Y <= Cfg.RevealZoneHeight;
        if (!edge) atEdgeSince = double.NaN; else if (double.IsNaN(atEdgeSince)) atEdgeSince = now;
        if (edge && now - atEdgeSince >= HoverRevealDwell) { ComeBackFromAside("pointer resting at the top"); return; }
        bool typing = TypingThere && Cfg.AsideTyping;
        if (over && asideFor != "typing" || typing || a.Button) clearSince = double.NaN;
        else if (double.IsNaN(clearSince)) clearSince = now;
        else if (now - clearSince >= BackAfter) ComeBackFromAside(asideFor == "typing" ? "done typing" : "the pointer left");
    }

    /// <summary>
    /// Where the text cursor is, as the app last read it (the island's window, DIPs); null when there's none to be
    /// read, which some apps never tell. Only its place is ever read, not what's typed.
    /// </summary>
    public void CaretAt(Box? caret, nint window)
    {
        if (caret is { } c)
        {
            caretMisses = 0; caretKnown = true;
            lastCaret = c;
            if (c == leftCaret) return;
            leftCaret = null;
            caretThere = InRow(c.CX, c.Y, c.Bottom);
            if (caretThere) typingIn = window; else clickedText = false;
        }
        // one it told of a moment ago is gone: the box was left. Twice, as it's also gone while an app redraws
        else if (caretKnown && ++caretMisses >= 2) { caretKnown = caretThere = clickedText = false; leftCaret = null; }
    }

    // A tap of Ctrl on the island and nothing else with it: held for a click, a scroll or another key, it's that
    // app's shortcut, not for the island.
    void Tapped(Look a, bool over, double now)
    {
        if (a.Ctrl)
        {
            if (double.IsNaN(ctrlAt)) { ctrlAt = now; ctrlClean = over; }
            if (a.Other || a.Button || !over) ctrlClean = false;
            return;
        }
        bool tapped = !double.IsNaN(ctrlAt) && ctrlClean && over && !a.Other && now - ctrlAt <= TapWithin;
        ctrlAt = double.NaN;
        if (tapped) StepAway("Ctrl");
    }

    /// <summary>
    /// The mouse shaken across it. The eyes are petted by strokes back and forth too, so over them only sweeps that go
    /// past both sides count: strokes that stay on the island are for the eyes.
    /// </summary>
    void Shaken(Look a, double now)
    {
        var s = Spot;
        if (!a.OnScreen || a.Button || a.Ctrl || a.Y > s.Bottom + 90) { across.Reset(); upDown.Reset(); return; }
        bool eyes = Mode == Mode.Rest && page == P.Idle && Cfg.IdleFace == "eyes";
        bool on = across.Step(now, a.X, a.Y <= s.Bottom + 30, eyes ? s.X : s.CX - 45, eyes ? s.Right : s.CX + 45, 110);
        bool up = !eyes && upDown.Step(now, a.Y, a.X >= s.X - 20 && a.X <= s.Right + 20, s.CY, s.Bottom + 20, 45);
        if (on || up) StepAway("a shake");
    }

    /// <summary>Quick sweeps back and forth over a stretch, along one axis.</summary>
    internal sealed class Shake
    {
        /// <summary>So many sweeps, each this quick, are a shake; crossing the island on the way somewhere is one or two.</summary>
        internal const int Sweeps = 4; internal const double SweepWithin = 0.3;
        float at = float.NaN, from; int dir; double since; bool through, counted; int count;

        public void Reset() { at = float.NaN; dir = 0; count = 0; through = counted = false; }

        /// <param name="near">at the island's height (or width): each sweep has to pass it</param>
        /// <returns>true once, at the sweep that makes it a shake</returns>
        public bool Step(double now, float v, bool near, float lo, float hi, float least)
        {
            if (float.IsNaN(at)) { at = from = v; since = now; dir = 0; through = near; return false; }
            float d = v - at;
            if (now - since > SweepWithin) { count = 0; counted = false; from = at; since = now; through = near; dir = MathF.Sign(d); at = v; return false; }   // slowed down, or stopped
            if (MathF.Abs(d) < 0.5f) return false;
            int way = MathF.Sign(d);
            if (dir != 0 && way != dir) { from = at; since = now; through = near; counted = false; }
            dir = way; at = v; through |= near;
            if (!counted && through && MathF.Min(from, v) <= lo && MathF.Max(from, v) >= hi && MathF.Abs(v - from) >= least)
            {
                counted = true;
                if (++count >= Sweeps) { Reset(); return true; }
            }
            return false;
        }
    }

    void StepAway(string why)
    {
        bool byHand = why != "typing";
        Log.D("island", $"stepping aside: {why}");
        Ui.Cancel(ref hoverTimer); Ui.Cancel(ref collapseTimer);
        // pointed at no more: what waits for the pointer to leave it (a notice's time, the way back to hidden) goes on
        Hovering = false; Ux.Leave(); peekHold = null; pressedBackground = false;
        if (byHand && Cfg.AsideTips > 0) { Cfg.AsideTips = 0; TipsChanged?.Invoke(); }
        if (byHand && UnderHud != null) { UnderHud = null; Ui.Cancel(ref underHudTimer); }
        if (Mode == Mode.Hud) EndTransient("stepped aside");
        else if (Mode == Mode.Peek) SetMode(Mode.Rest, "stepped aside");
        if (Mode is not (Mode.Rest or Mode.Alert)) return;   // it was hidden before the volume came up
        aside = true; asideFor = why; asideNotice = byHand ? CurrentAlert ?? UnderAlert : null;
        if (byHand)
        {
            // sending it off says "not now" to what it was telling too: its chime, its ringing and the voice reading it
            // out went on with nothing on screen to stop them by. (The voice can be behind, still on one that has left.)
            foreach (var a in new[] { CurrentAlert, UnderAlert }) if (a != null) { a.Silenced = true; if (SoundOff != null) Ui.Guard("alert sound", () => SoundOff(a)); }
            if (SentAway != null) Ui.Guard("sent away", SentAway);
        }
        // sent off with the eyes out: they're startled as they go
        if (byHand && page == P.Idle) P.Idle.Face.React(Feeling.Surprised, Clock.Now);
        leftSpot = false; clearSince = atEdgeSince = ctrlAt = double.NaN; across.Reset(); upDown.Reset();
        Host.SetHitArea(default, 0);   // the next click is for what's under it, though it's still sliding away
        Retarget();
    }

    void ComeBackFromAside(string why)
    {
        if (!aside) return;
        Log.D("island", "back from aside: " + why);
        bool typing = TypingThere; var sent = asideNotice;
        EndAside();
        // a notice sent off was dismissed (it's in Recent); a call, an alarm or a reminder is still to be answered
        if (sent is { Sticky: false, Priority: < 2 }) { if (ReferenceEquals(UnderAlert, sent)) EndUnderAlert("sent away"); else if (SameNotice(CurrentAlert, sent) && Mode == Mode.Alert) EndTransient("sent away"); }
        refused = typing;   // asked back over a box still typed in: it stays until that's over
        MarkActive();
        Retarget();
    }

    void EndAside() { aside = false; asideNotice = null; asideFor = null; clearSince = atEdgeSince = double.NaN; }

    // ---- telling about it ----

    /// <summary>
    /// Nobody looks for a key they don't know of, so it's told where it's needed: when the island was hidden by hand and
    /// brought right back, or kept opening under the pointer and nothing on it was used. Three times at most, and never
    /// once either has been used.
    /// </summary>
    public Action TellAside;
    /// <summary>One of them was used: no more need to say how, which is worth saving.</summary>
    public Action TipsChanged;
    internal const double HiddenBriefly = 120, PeeksWithin = 25; internal const int PeeksInTheWay = 3;
    double hiddenByHandAt = double.NegativeInfinity;
    readonly Queue<double> idlePeeks = new();

    void NoteInTheWay(Mode old, Mode m)
    {
        double now = Clock.Now;
        if (m == Mode.Hidden) hiddenByHandAt = HiddenByItself ? double.NegativeInfinity : now;
        else if (old == Mode.Hidden && m == Mode.Rest)
        {
            if (now - hiddenByHandAt < HiddenBriefly) Tell();
            hiddenByHandAt = double.NegativeInfinity;
        }
        if (m == Mode.Expanded) idlePeeks.Clear();
        else if (old == Mode.Peek && m == Mode.Rest && !aside)
        {
            if (pointerPressedAt >= peekedAt) { idlePeeks.Clear(); return; }
            idlePeeks.Enqueue(now);
            while (now - idlePeeks.Peek() > PeeksWithin) idlePeeks.Dequeue();
            if (idlePeeks.Count >= PeeksInTheWay) { idlePeeks.Clear(); Tell(); }
        }
        if (m == Mode.Peek) peekedAt = now;
    }
    double peekedAt, pointerPressedAt = double.NegativeInfinity;

    void Tell()
    {
        if (Cfg.AsideTips <= 0 || !Cfg.AsideCtrl && !Cfg.AsideShake || StripOn || Ux.TouchMode) return;
        Ui.After(0.6, () => { if (Mode == Mode.Rest && !aside && Cfg.AsideTips > 0) { Cfg.AsideTips--; TellAside?.Invoke(); TipsChanged?.Invoke(); } });
    }
}
