using Isola.App;
using Isola.Render;
using Isola.Services;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>
/// The Timer tab: a countdown of any length, focus sessions (focus, a break, again; every fourth break longer) and a
/// stopwatch with laps, under one switch.
/// </summary>
public sealed partial class DashboardPage
{
    static readonly (string label, double secs)[] TimerPresets =
        { ("1 min", 60), ("3 min", 180), ("5 min", 300), ("10 min", 600), ("15 min", 900), ("25 min", 1500), ("30 min", 1800), ("1 hour", 3600) };
    /// <summary>Focus and break lengths to pick from, in minutes.</summary>
    internal static readonly (int focus, int brk)[] FocusPresets = { (25, 5), (50, 10), (90, 20) };
    static readonly string[] TimerModes = { "timer", "focus", "stopwatch" };
    static readonly Color4 TimerOrange = Col.Hex(0xff9f0a), StopwatchBlue = Col.Hex(0x64d2ff);

    /// <summary>The mode picked while the island is open; closed, it opens on whatever is running.</summary>
    string timerMode;
    internal string TimerModeForTest => timerMode;
    internal string TimerMode
    {
        get
        {
            if (timerMode != null) return timerMode;
            var tm = isl.Svc?.Timer; var sw = isl.Svc?.Stopwatch;
            if (tm?.Running == true && tm.Phase != "timer") return "focus";
            if (sw?.Running == true && tm?.Running != true) return "stopwatch";
            return "timer";
        }
    }

    void StartTyped()
    {
        if (CountdownTimer.Parse(timerBox.Text) is double secs)
        {
            isl.Svc?.Timer?.Start(secs);
            timerBox.Set(""); timerFocused = false; isl.DoneTyping();
        }
        else { timerBadAt = isl.Clock.Now; isl.Ux.Kick("timer:shake", 36); }
    }

    void Timer(Canvas c, Ux ux, Box p, float t)
    {
        var tm = isl.Svc?.Timer;
        if (tm == null) return;
        float x = p.X + 210, w = p.Right - x;
        string mode = TimerMode;
        ModeSwitch(c, ux, new Box(x, p.Y + 4, w, 30), mode, t);
        var body = new Box(p.X, p.Y + 44, p.W, p.H - 44);
        switch (mode)
        {
            case "focus": Focus(c, ux, p, body, x, w, t); break;
            case "stopwatch": StopwatchView(c, ux, p, body, x, w, t); break;
            default: Countdown(c, ux, p, body, x, w, t); break;
        }
    }

    void ModeSwitch(Canvas c, Ux ux, Box seg, string mode, float t)
    {
        c.Fill(seg, Col.White.A(0.07f * t), seg.H / 2);
        float sw = seg.W / TimerModes.Length;
        float knob = ux.Anim("timer:mode", Array.IndexOf(TimerModes, mode), SpringSpec.Snappy);
        c.Fill(new Box(seg.X + 2 + knob * sw, seg.Y + 2, sw - 4, seg.H - 4), Col.White.A(0.16f * t), (seg.H - 4) / 2);
        string[] labels = { "Timer", "Focus", "Stopwatch" };
        for (int i = 0; i < TimerModes.Length; i++)
        {
            var part = new Box(seg.X + i * sw, seg.Y, sw, seg.H);
            bool on = TimerModes[i] == mode;
            c.Text(labels[i], part, 12, Col.White.A((on ? 0.95f : 0.55f) * t), FontWeight.SemiBold, HAlign.Center);
            string m = TimerModes[i];
            ux.Add("timer:mode:" + m, part, () => { timerMode = m; timerFocused = false; isl.DoneTyping(); isl.Host.RequestFrame(); }, seg.H / 2);
        }
    }

    /// <summary>The big ring on the left: its track, what's left of it, the time and a line under it.</summary>
    void Dial(Canvas c, Ux ux, Box p, string digits, float left, bool running, Color4 col, string caption, float t)
    {
        float cx = p.X + 92, cy = p.CY;
        c.Ring(cx, cy, 70, (running ? col : Col.White).A((running ? 0.18f : 0.1f) * t), 8);
        if (running && left > 0) c.Arc(cx, cy, 70, 0, MathF.PI * 2 * Math.Max(0.001f, left), col.A(t), 8);
        DialText(c, ux, cx, cy, digits, running, col, caption, t, true);
    }

    void DialText(Canvas c, Ux ux, float cx, float cy, string digits, bool running, Color4 col, string caption, float t, bool rolling)
    {
        var db = Box.Centered(cx, cy - 4, 140, 40);
        float size = digits.Length > 6 ? 26 : 30;
        if (rolling) ux.RollingText("timer:digits", digits, db, size, Col.White.A((running ? 1 : 0.55f) * t), FontWeight.SemiBold);
        else c.Text(digits, db, size, Col.White.A((running ? 1 : 0.55f) * t), FontWeight.SemiBold, HAlign.Center);
        c.Text(caption, Box.Centered(cx, cy + 24, 130, 18), 12, col.A(0.9f * t), FontWeight.SemiBold, HAlign.Center);
    }

    /// <summary>Idle, the ring starts what it shows: a click on it.</summary>
    void RingStarts(Canvas c, Ux ux, Box p, Color4 col, Action start, float t)
    {
        float cx = p.X + 92, cy = p.CY;
        ux.Add("timer:ring", Box.Centered(cx, cy, 150, 150), start, 75);
        float rh = ux.HoverT("timer:ring");
        if (rh > 0.01f) c.Ring(cx, cy, 70, col.A(0.35f * rh * t), 8);
    }

    string Clock12(DateTime at) => at.ToString(isl.Cfg.Use24Hour ? "HH:mm" : "h:mm tt", System.Globalization.CultureInfo.InvariantCulture);

    // ---- countdown -------------------------------------------------------------------------------------------

    void Countdown(Canvas c, Ux ux, Box p, Box body, float x, float w, float t)
    {
        var tm = isl.Svc.Timer;
        double now = isl.Clock.Now;
        // a focus session or break counts down in the Focus view; here the timer is idle
        bool mine = tm.Running && tm.Phase == "timer";
        var col = mine && tm.Paused ? Col.White.A(0.55f) : TimerOrange;
        double shown = mine ? tm.Remaining(now) : (tm.Last > 0 ? tm.Last : 600);
        string caption = !mine ? (ux.HoverT("timer:ring") > 0.5f ? "Start" : "Ready") : tm.Paused ? "Paused" : "ends " + Clock12(tm.EndsAt(now));
        Dial(c, ux, p, Paint.Time(shown), mine ? 1 - (float)tm.Fraction(now) : 0, mine, col, caption, t);
        if (!mine) RingStarts(c, ux, p, TimerOrange, () => tm.Start(shown), t);

        if (mine)
        {
            c.Text(CountdownTimer.Describe(tm.Length) + " timer", new Box(x, body.Y + 6, w, 24), 18, Col.White.A(t), FontWeight.SemiBold);
            c.Text(tm.Paused ? "Paused" : "Running", new Box(x, body.Y + 32, w, 18), 12, Col.White.A(0.55f * t), FontWeight.Medium);
            float by = p.Bottom - 40;
            ux.Pill("timer:go", new Box(x, by, 130, 36), tm.Paused ? "Resume" : "Pause", tm.PauseResume, TimerOrange, tm.Paused ? Glyph.Play : Glyph.Pause, true, 13);
            ux.Pill("timer:more", new Box(x + 140, by, 100, 36), "+1 min", tm.AddMinute, Col.White, Glyph.Add, false, 13);
            ux.Pill("timer:stop", new Box(x + 250, by, 100, 36), "Cancel", tm.Cancel, Col.White, Glyph.Close, false, 13);
            return;
        }
        // a length it can't read: say so where the hint is (below the field it fell off the panel)
        bool bad = now - timerBadAt < 2.5;
        string hint = tm.Running ? "Starting one ends the focus session" : "Tap a length, or type one";
        c.Text(bad ? "Try 7m, 90s, 1:30 or 1h 20m" : hint, new Box(x, body.Y - 2, w, 18), 12, bad ? Col.Hex(0xff6b5a).A(t) : Col.White.A(0.55f * t), FontWeight.Medium);
        float gap = 8, cw = (w - 3 * gap) / 4;
        for (int i = 0; i < TimerPresets.Length; i++)
        {
            var (label, secs) = TimerPresets[i];
            var chip = new Box(x + (i % 4) * (cw + gap), body.Y + 22 + (i / 4) * 38, cw, 30);
            ux.Pill("timer:p" + i, chip, label, () => tm.Start(secs), Col.White, '\0', false, 12);
        }
        // any length: a field and a Start button
        float shake = ux.Anim("timer:shake", 0, SpringSpec.Wobbly) * 6;
        var field = new Box(x + shake, body.Y + 100, w - 98, 36);
        float fh = ux.HoverT("timer:field");
        c.Fill(field, Col.White.A((timerFocused ? 0.13f : 0.08f + 0.04f * fh) * t), 12);
        if (timerFocused) c.Stroke(field, TimerOrange.A(0.6f * t), 12, 1.2f);
        timerBox.Draw(c, field.Inset(14, 0), 13, timerFocused, now, TimerOrange);
        ux.Add("timer:field", field, () => { timerFocused = true; noteFocused = false; isl.TakeKeyboard(); timerBox.Touch(now); }, 12, CursorKind.IBeam);
        ux.Pill("timer:start", new Box(field.Right + 8 - shake, field.Y, 90, 36), "Start", StartTyped, TimerOrange, Glyph.Play, true, 13);
    }

    // ---- focus sessions --------------------------------------------------------------------------------------

    void Focus(Canvas c, Ux ux, Box p, Box body, float x, float w, float t)
    {
        var tm = isl.Svc.Timer;
        double now = isl.Clock.Now;
        bool on = tm.Running && tm.Phase != "timer";
        bool brk = on && tm.Phase == "break";
        var col = on && tm.Paused ? Col.White.A(0.55f) : brk ? Alerts.BreakColor : Alerts.FocusColor;
        double shown = on ? tm.Remaining(now) : tm.FocusLength;
        string caption = !on ? (ux.HoverT("timer:ring") > 0.5f ? "Start" : "Focus") : tm.Paused ? "Paused" : (brk ? "break till " : "focus till ") + Clock12(tm.EndsAt(now));
        Dial(c, ux, p, Paint.Time(shown), on ? 1 - (float)tm.Fraction(now) : 0, on, col, caption, t);
        if (!on) RingStarts(c, ux, p, Alerts.FocusColor, tm.StartFocus, t);

        // where you are in the run: four dots, one per session, filled as they're done
        int round = tm.Round, inCycle = round % CountdownTimer.RoundsToLongBreak;
        if (brk && inCycle == 0 && round > 0) inCycle = CountdownTimer.RoundsToLongBreak;   // the long break: all four done
        string title = !on ? $"{tm.FocusLength / 60:0} min focus, {tm.BreakLength / 60:0} min break"
            : brk ? (CountdownTimer.LongBreakAfter(round) ? "Long break" : "Short break") : $"Session {round + 1}";
        c.Text(title, new Box(x, body.Y - 4, w - 70, 24), on ? 18 : 15, Col.White.A(t), FontWeight.SemiBold);
        for (int i = 0; i < CountdownTimer.RoundsToLongBreak; i++)
        {
            float dx = x + w - 8 - (CountdownTimer.RoundsToLongBreak - 1 - i) * 16, dy = body.Y + 8;
            bool done = i < inCycle, now_ = on && !brk && i == inCycle;
            c.Circle(dx, dy, 4.5f, (done ? Alerts.FocusColor : now_ ? Alerts.FocusColor.A(0.45f) : Col.White.A(0.14f)).A(t));
        }

        if (on)
        {
            c.Text(brk ? "The next session starts when you say" : "A break starts on its own when it's done", new Box(x, body.Y + 22, w, 18), 12, Col.White.A(0.55f * t), FontWeight.Medium);
            float by = p.Bottom - 40;
            ux.Pill("focus:go", new Box(x, by, 120, 36), tm.Paused ? "Resume" : "Pause", tm.PauseResume, col.A(1), tm.Paused ? Glyph.Play : Glyph.Pause, true, 13);
            ux.Pill("focus:skip", new Box(x + 130, by, 110, 36), brk ? "Focus" : "Break", tm.Skip, Col.White, Glyph.Next, false, 13);
            ux.Pill("focus:stop", new Box(x + 250, by, 100, 36), "Stop", tm.EndFocus, Col.White, Glyph.Close, false, 13);
            return;
        }
        c.Text($"Every {CountdownTimer.RoundsToLongBreak}th break is {tm.BreakLength * 3 / 60:0} min", new Box(x, body.Y + 22, w, 18), 12, Col.White.A(0.55f * t), FontWeight.Medium);
        float gap = 8, cw = (w - 2 * gap) / 3;
        for (int i = 0; i < FocusPresets.Length; i++)
        {
            var (f, b) = FocusPresets[i];
            bool chosen = Math.Abs(tm.FocusLength - f * 60) < 1 && Math.Abs(tm.BreakLength - b * 60) < 1;
            var chip = new Box(x + i * (cw + gap), body.Y + 50, cw, 30);
            ux.Pill("focus:p" + i, chip, $"{f} / {b} min", () => tm.SetFocusLengths(f * 60, b * 60), chosen ? Alerts.FocusColor : Col.White, '\0', chosen, 12);
        }
        ux.Pill("focus:start", new Box(x, p.Bottom - 40, 150, 36), "Start focus", tm.StartFocus, Alerts.FocusColor, Glyph.Play, true, 13);
    }

    // ---- stopwatch -------------------------------------------------------------------------------------------

    /// <summary>How lit a second's mark is: the one it's on, and a short tail fading behind it. Never more, however long it runs.</summary>
    internal static float SecondLit(int mark, double elapsed)
    {
        double age = ((elapsed - mark) % 60 + 60) % 60;
        return age > elapsed ? 0 : (float)Math.Pow(Math.Max(0, 1 - age / 8), 1.5);   // (before the first minute's end, no tail from a minute there wasn't)
    }

    void StopwatchView(Canvas c, Ux ux, Box p, Box body, float x, float w, float t)
    {
        var sw = isl.Svc?.Stopwatch;
        if (sw == null) return;
        double now = isl.Clock.Now, el = sw.Elapsed(now);
        bool on = sw.Running;
        var col = sw.Paused ? Col.White.A(0.55f) : StopwatchBlue;
        string caption = !on ? (ux.HoverT("timer:ring") > 0.5f ? "Start" : "Ready") : sw.Paused ? "Paused" : "Running";
        // a watch's face, not the timer's ring: it counts up with no end, and a ring filling said there was one
        float cx = p.X + 92, cy = p.CY;
        if (!on) ux.Add("timer:ring", Box.Centered(cx, cy, 150, 150), sw.Start, 75);
        float ready = on ? 0 : ux.HoverT("timer:ring");
        for (int i = 0; i < 60; i++)
        {
            float lit = on ? SecondLit(i, el) : 0, inner = i % 5 == 0 ? 61 : 65;
            var (sin, cos) = MathF.SinCos(i * MathF.PI / 30);
            var rest = Col.Mix(Col.White.A(i % 5 == 0 ? 0.45f : 0.24f), StopwatchBlue.A(0.6f), ready);
            var tick = Col.Mix(rest, col, lit);
            c.Line(cx + sin * inner, cy - cos * inner, cx + sin * 74, cy - cos * 74, tick.A(tick.A * t), 2.6f);
        }
        DialText(c, ux, cx, cy, LapTimer.Format(el), on, col, caption, t, rolling: false);

        c.Text("Stopwatch", new Box(x, body.Y - 4, w, 24), 18, Col.White.A(t), FontWeight.SemiBold);
        // the last laps, newest first, each with its own length
        var laps = sw.Laps;
        if (laps.Count == 0) c.Text(on ? "Lap marks a split; it keeps running" : "Counts up from zero, with laps", new Box(x, body.Y + 22, w, 18), 12, Col.White.A(0.55f * t), FontWeight.Medium);
        for (int k = 0; k < Math.Min(3, laps.Count); k++)
        {
            int i = laps.Count - 1 - k;
            double split = laps[i] - (i > 0 ? laps[i - 1] : 0);
            var row = new Box(x, body.Y + 22 + k * 20, w, 18);
            c.Text($"Lap {i + 1}", row, 12, Col.White.A((k == 0 ? 0.8f : 0.5f) * t), FontWeight.Medium);
            c.Text(LapTimer.Format(split), new Box(row.X, row.Y, 140, row.H), 12, Col.White.A((k == 0 ? 0.9f : 0.55f) * t), FontWeight.SemiBold, HAlign.Right);
            c.Text(LapTimer.Format(laps[i]), row, 12, Col.White.A(0.4f * t), FontWeight.Medium, HAlign.Right);
        }
        float by = p.Bottom - 40;
        if (!on) { ux.Pill("sw:start", new Box(x, by, 130, 36), "Start", sw.Start, StopwatchBlue, Glyph.Play, true, 13); return; }
        ux.Pill("sw:go", new Box(x, by, 120, 36), sw.Paused ? "Resume" : "Pause", sw.PauseResume, StopwatchBlue, sw.Paused ? Glyph.Play : Glyph.Pause, true, 13);
        if (!sw.Paused) ux.Pill("sw:lap", new Box(x + 130, by, 100, 36), "Lap", sw.Lap, Col.White, Glyph.Add, false, 13);
        ux.Pill("sw:reset", new Box(x + (sw.Paused ? 130 : 240), by, 100, 36), "Reset", sw.Reset, Col.White, Glyph.Close, false, 13);
    }
}
