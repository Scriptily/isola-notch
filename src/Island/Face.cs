using System.Numerics;
using Isola.Render;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>What the eyes can feel for a moment.</summary>
public enum Feeling { Calm, Happy, Surprised, Curious, Tired, Sad, Dizzy, Wink, Look, Petted, Shake, Grumpy, Yawn }

/// <summary>
/// The resting island's face: two eyes that blink, look about, follow the pointer, doze off, and answer what happens
/// on the PC and what the pointer does to them: stroked, they lean into it and smile; circled, they get dizzy, and
/// cross when it's kept up, until they're petted. Each feeling is a pose and springs do the moving, so one runs into the next. Nothing is drawn between
/// two moments: <see cref="Next"/> says when the next one is, and a face at rest costs no frames.
/// </summary>
public sealed class Face
{
    /// <summary>
    /// A face held still: how open each eye is and how big, how far the lid comes down (and slants), how much of a
    /// smile it is (both eyes, or one: a wink), how hard it's squeezed shut, and how much it blushes.
    /// </summary>
    internal readonly record struct Pose(float OpenL = 1, float OpenR = 1, float SizeL = 1, float SizeR = 1, float Lid = 0, float Slant = 0, float Smile = 0,
        float SmileL = 0, float SmileR = 0, float Squeeze = 0, float Blush = 0);

    /// <summary>
    /// What it can sense. The pointer's place from the middle of the island (On: it's on this screen, Near: close
    /// enough to follow, Over: on the island itself, Pressed: its button is down on it), and when it last moved.
    /// Calm: no antics (Windows' reduced motion, or a game showing).
    /// </summary>
    internal readonly record struct Senses(bool On, bool Near, bool Over, bool Pressed, float Dx, float Dy, double Moved, int Hour, bool Follows, bool Worn, bool Calm);

    internal static Pose PoseOf(Feeling f) => f switch
    {
        Feeling.Happy => new(Smile: 1),
        Feeling.Surprised => new(SizeL: 1.2f, SizeR: 1.2f),
        Feeling.Curious => new(SizeL: 1.16f, SizeR: 0.88f),
        Feeling.Tired => new(Lid: 0.42f),
        Feeling.Sad => new(SizeL: 0.96f, SizeR: 0.96f, Lid: 0.26f, Slant: 0.42f),
        Feeling.Wink => new(SizeL: 1.06f, SmileR: 1),
        Feeling.Petted => new(Smile: 1, Blush: 1),
        Feeling.Shake => new(Squeeze: 1),
        Feeling.Grumpy => new(SizeL: 0.98f, SizeR: 0.98f, Lid: 0.4f, Slant: -0.42f),
        Feeling.Yawn => new(OpenL: 0.3f, OpenR: 0.3f, SizeL: 1.12f, SizeR: 1.12f),
        _ => new(1),   // not new(): that's a face with every number zero, two dots
    };
    static double LengthOf(Feeling f) => f switch { Feeling.Happy => 1.6, Feeling.Surprised => 0.9, Feeling.Sad => 2.2, Feeling.Dizzy => 2.4, Feeling.Wink => 0.45, Feeling.Look => 0.7, Feeling.Shake => 0.5, Feeling.Grumpy => 3.2, Feeling.Yawn => 1.1, _ => 1.6 };

    /// <summary>Alone this long it dozes off; late at night, sooner. Its lids grow heavy a while before.</summary>
    internal const double DozeAfter = 90, DozeAfterLate = 45, HeavyFor = 12;
    /// <summary>A pointer this near and still for this long is looked at with interest.</summary>
    internal const double CuriousAfter = 1.0;
    const double BlinkTime = 0.22;

    readonly Random rng;
    public Face(Random rng = null) { this.rng = rng ?? new Random(); }

    Feeling feeling; double since = -10, until = -10;
    double blinkAt = -10, nextBlink, nextGlance = double.NaN, glanceUntil = -10, lastCompany = double.NaN, still = double.NaN;
    Vector2 glance;
    bool late;
    public bool Asleep { get; private set; }
    /// <summary>What it feels right now.</summary>
    public Feeling Now { get; private set; }

    /// <summary>The eye a wink closes; the feeling that follows this one.</summary>
    bool winkLeft; Feeling? then;
    bool yawned;
    double lastNear = double.NaN, startledAt = -100;
    float prevX = float.NaN, prevY; double prevAt;

    // the pointer going round and round it
    float angle = float.NaN, turned; double turnedAt;
    internal const float DizzyTurns = 2.5f;
    /// <summary>Made dizzy this many times within this long, it has had enough.</summary>
    internal const int DizzyPatience = 3; internal const double DizzyMemory = 45;
    readonly Queue<double> dizzied = new();
    /// <summary>How far round it's been taken, 0 to 1 (dizzy): it wobbles more with every turn.</summary>
    internal float Giddy => Math.Min(1, MathF.Abs(turned) / (DizzyTurns * 2 * MathF.PI));

    // the pointer going back and forth over it
    /// <summary>A stroke is this long, and this many there and back are petting; it goes on until none has come for this long.</summary>
    internal const float StrokeLength = 18; internal const int StrokesToPet = 2; internal const double StrokeGap = 0.9;
    /// <summary>Petted this long, hearts begin to rise.</summary>
    internal const double HeartsAfter = 1.4;
    int strokes, strokeDir; float strokeRun; double strokeAt = -10, petSince = double.NaN, pettedAt = -10, heartAt = -10;
    readonly List<(double born, int side, float size)> hearts = new();
    internal int Hearts => hearts.Count;
    /// <summary>A stroke went over it (the island gives a little under the hand).</summary>
    internal Action Stroked = () => { };

    /// <summary>Being played with, or only just: the hover card waits, or it would open over the smile.</summary>
    public bool Playing(double now) => Now is Feeling.Petted or Feeling.Dizzy or Feeling.Shake || now - pettedAt < 1.2;

    /// <summary>Something happened: the feeling shows at once, and passes.</summary>
    public void React(Feeling f, double now)
    {
        Asleep = false;
        lastCompany = now; feeling = f; since = now; until = now + LengthOf(f); then = null;
        if (f == Feeling.Wink) winkLeft = rng.Next(2) == 0;
        if (f == Feeling.Look) { glance = new(0, 1); glanceUntil = until; }
    }

    /// <summary>Something it does by itself: it isn't company, so it doesn't keep it awake.</summary>
    void ToItself(Feeling f, double now) { double c = lastCompany; React(f, now); lastCompany = c; }

    double Doze => late ? DozeAfterLate : DozeAfter;

    /// <summary>When it next moves by itself (a blink, a glance, a feeling passing); the present while it's moving.</summary>
    public double Next(double now)
    {
        if (now - blinkAt < BlinkTime + 0.04 || Now is Feeling.Dizzy or Feeling.Petted or Feeling.Shake || hearts.Count > 0) return now;   // moving
        if (Asleep) return now + 0.9;   // the z drifts slowly
        double at = nextBlink;
        void Also(double t) { if (t > now) at = Math.Min(at, t); }
        Also(until); Also(glanceUntil);
        if (turned != 0) Also(turnedAt + 0.6);
        if (strokes > 0) Also(strokeAt + StrokeGap);
        if (!double.IsNaN(nextGlance)) at = Math.Min(at, Math.Max(now, nextGlance));
        if (!double.IsNaN(still)) Also(still + CuriousAfter);
        if (!double.IsNaN(lastCompany)) { Also(lastCompany + Doze - HeavyFor); Also(lastCompany + Doze); }
        return at;
    }

    /// <summary>A moment of it: where the eyes go, -1 to 1 each way, and the pose.</summary>
    internal (Vector2 look, Pose pose) Step(double now, Senses s)
    {
        late = s.Hour is >= 23 or < 5;
        if (double.IsNaN(lastCompany)) lastCompany = now;   // awake when it first appears
        float dx = s.Dx, dy = s.Dy, dist = MathF.Sqrt(dx * dx + dy * dy);
        bool plays = s.Follows && !s.Calm;
        // how fast it came: between two looks while it was near (from further off, the looks are too far apart to tell)
        double dt = now - prevAt;
        float moveX = float.IsNaN(prevX) ? 0 : dx - prevX, moveY = float.IsNaN(prevX) ? 0 : dy - prevY;
        double speed = !float.IsNaN(prevX) && dt is > 0 and < 0.1 ? MathF.Sqrt(moveX * moveX + moveY * moveY) / dt : 0;
        (prevX, prevY, prevAt) = s.Near ? (dx, dy, now) : (float.NaN, 0, now);

        // dozing, it only wakes for a pointer that comes close, not one passing by
        if (s.Near && (!Asleep || dist < IdlePage.WakeRadius))
        {
            if (Asleep) { Asleep = false; React(speed > 1500 ? Feeling.Surprised : Feeling.Happy, now); }
            else if (plays && now > until && now - lastNear > 40 && rng.Next(3) == 0) React(Feeling.Wink, now);   // you're back
            lastCompany = lastNear = now; yawned = false;
        }
        else if (now - lastCompany > Doze) Asleep = true;
        if (double.IsNaN(lastNear)) lastNear = now;
        if (plays && speed > 3000 && dist < 150 && !s.Over && now > until && now - startledAt > 30) { startledAt = now; React(Feeling.Surprised, now); }

        Circled(now, s, dist, plays);
        bool petted = Petted(now, s, moveX, plays);

        // looking about: mostly to where you're working (the pointer), sometimes just around
        if (double.IsNaN(nextGlance)) nextGlance = now + 5 + rng.NextDouble() * 8;
        if (now >= nextGlance)
        {
            nextGlance = now + 7 + rng.NextDouble() * 12;
            if (!s.Near && !Asleep && !s.Calm && until < now)
            {
                double roll = rng.NextDouble();
                if (roll < 0.5 && s.On && dist > 1) glance = new Vector2(dx, dy) / dist;
                else if (roll < 0.86) glance = new((rng.Next(2) == 0 ? -1 : 1) * 0.95f, (float)rng.NextDouble() * 0.5f - 0.15f);
                else { glance = default; ToItself(Feeling.Wink, now); }
                glanceUntil = now + 0.9 + rng.NextDouble() * 1.1;
                if (rng.Next(3) == 0) blinkAt = now;   // people often blink as their eyes move
            }
        }
        if (now > nextBlink) { blinkAt = now; nextBlink = now + (rng.Next(6) == 0 ? 0.35 : 2.8 + rng.NextDouble() * 4.5); }

        bool heavy = now - lastCompany > Doze - HeavyFor;
        if (heavy && !yawned && !Asleep && !s.Calm && now > until) { yawned = true; ToItself(Feeling.Yawn, now); }
        if (now >= until && then is { } next) React(next, now);

        still = s.Near && !s.Over && dist < 130 ? s.Moved : double.NaN;
        Now = petted ? Feeling.Petted
            : now < until ? feeling
            : Asleep ? Feeling.Calm
            : !double.IsNaN(still) && now - still >= CuriousAfter ? Feeling.Curious
            : s.Worn || late || heavy ? Feeling.Tired
            : Feeling.Calm;
        if (Now == Feeling.Look) Now = Feeling.Calm;

        Vector2 look = default;
        if (Asleep || Now is Feeling.Dizzy or Feeling.Shake or Feeling.Yawn) { }
        else if (petted) look = new(Math.Clamp(dx / 34, -1, 1), 0.35f);   // into the hand
        else if (now < glanceUntil && (!s.Near || feeling == Feeling.Look && now < until)) look = glance;
        else if (s.Near && s.Follows) look = new Vector2(dx, dy) / (dist + 1) * Math.Min(1, dist / 45) * (Now == Feeling.Grumpy ? -1 : 1);   // cross, it won't look at you
        var pose = PoseOf(Now);
        if (Now == Feeling.Wink && winkLeft) pose = pose with { SizeL = pose.SizeR, SizeR = pose.SizeL, SmileL = pose.SmileR, SmileR = 0 };
        if (Now == Feeling.Tired && late && !s.Worn && !heavy) pose = pose with { Lid = 0.24f };   // up late, not yet nodding off
        // a first stroke is noticed, before it's petting
        if (Now == Feeling.Calm && plays && s.Over && strokes > 0) pose = pose with { Lid = 0.3f };
        if (s.Pressed && !Asleep) pose = new(Squeeze: 1);
        // round it goes: one eye swells as the other shrinks, more with every turn
        else if (Now != Feeling.Dizzy && Giddy > 0.25f) { float w = (Giddy - 0.25f) * 0.34f * MathF.Sin(turned * 1.5f); pose = pose with { SizeL = pose.SizeL + w, SizeR = pose.SizeR - w }; }
        Wearing = pose;
        return (look, pose);
    }
    /// <summary>The pose it was last given (tests).</summary>
    internal Pose Wearing;

    /// <summary>The pointer taken round and round, about it or on it: dizzy after a few turns, and cross when it's kept up.</summary>
    void Circled(double now, Senses s, float dist, bool plays)
    {
        if (turned != 0 && now - turnedAt > 0.6) turned = 0;   // it stopped
        if (!s.Near || dist < 7 || !plays || Now == Feeling.Dizzy) { angle = float.NaN; if (!s.Near || !plays || Now == Feeling.Dizzy) turned = 0; return; }
        float a = MathF.Atan2(s.Dy, s.Dx);
        if (!float.IsNaN(angle))
        {
            float d = a - angle; if (d > MathF.PI) d -= 2 * MathF.PI; if (d < -MathF.PI) d += 2 * MathF.PI;
            if (d * turned < 0 && MathF.Abs(d) > 0.05f) turned = 0;   // it turned back
            if (d != 0) { turned += d; turnedAt = now; }
            if (MathF.Abs(turned) > DizzyTurns * 2 * MathF.PI)
            {
                turned = 0; strokes = 0;
                while (dizzied.Count > 0 && now - dizzied.Peek() > DizzyMemory) dizzied.Dequeue();
                dizzied.Enqueue(now);
                React(Feeling.Dizzy, now);
                then = dizzied.Count >= DizzyPatience ? Feeling.Grumpy : Feeling.Shake;   // enough; or it shakes it off
            }
        }
        angle = a;
    }

    /// <summary>
    /// The pointer going back and forth over it, like a hand. Going round has a back and forth in it too, so a pointer
    /// well into a turn isn't petting.
    /// </summary>
    bool Petted(double now, Senses s, float moved, bool plays)
    {
        if (!plays || s.Pressed || Now == Feeling.Dizzy || MathF.Abs(turned) > 1.4f * MathF.PI) strokes = 0;
        else if (s.Over && MathF.Abs(moved) > 0.4f)
        {
            int dir = MathF.Sign(moved);
            if (dir != strokeDir)
            {
                if (strokeRun >= StrokeLength) { strokes++; strokeAt = now; if (strokes >= StrokesToPet) Stroked(); }
                strokeDir = dir; strokeRun = 0;
            }
            strokeRun += MathF.Abs(moved);
            if (strokes > 0 && strokeRun >= StrokeLength) strokeAt = now;   // a long one, still going
        }
        if (now - strokeAt > StrokeGap) strokes = 0;
        bool petted = strokes >= StrokesToPet && !Asleep;
        if (petted)
        {
            if (double.IsNaN(petSince)) { petSince = now; dizzied.Clear(); then = null; until = now; }   // all is forgiven
            pettedAt = lastCompany = now;
            if (now - petSince > HeartsAfter && now - heartAt > 0.6 && hearts.Count < 3)
            {
                hearts.Add((now, hearts.Count > 0 ? -hearts[^1].side : rng.Next(2) * 2 - 1, 0.85f + (float)rng.NextDouble() * 0.35f)); heartAt = now;
            }
        }
        else if (!double.IsNaN(petSince)) { petSince = double.NaN; React(Feeling.Happy, now); if (rng.Next(3) == 0) then = Feeling.Wink; }   // it was nice
        hearts.RemoveAll(h => now - h.born > HeartLife);
        return petted;
    }
    const double HeartLife = 1.2;

    /// <summary>How open the blink leaves the eyes, 1 most of the time.</summary>
    internal float Blink(double now)
    {
        double k = (now - blinkAt) / BlinkTime;
        return k is >= 0 and < 1 ? (float)(1 - Math.Sin(k * Math.PI) * 0.92) : 1;
    }

    // critically damped, about a third of a second: a glance, not a snap or a wobble; the poses a touch livelier
    static readonly SpringSpec Gaze = new(0.34, 1.0), Change = new(0.24, 0.8);

    /// <summary>How far the gaze takes the eyes: far enough to see from across the desk which way they look.</summary>
    const float ReachX = 5.6f, ReachY = 2.6f;
    static readonly Color4 Pink = Col.Hex(0xff8fab);   // about 76% lightness in OKLCH, as the app's other accents
    float drawnX; double drawnAt = -10;

    internal void Draw(Island isl, Canvas c, Ux ux, float cx, float cy, float alpha, Vector2 look, Pose p)
    {
        double now = isl.Clock.Now;
        // eased toward where they should look: set straight from the pointer, they jumped as it came near
        float lx = ux.Anim("eyes:lx", look.X * ReachX, Gaze), ly = ux.Anim("eyes:ly", look.Y * ReachY, Gaze);
        float sleep = ux.Anim("eyes:sleep", Asleep ? 1 : 0, SpringSpec.Slow);
        float A(string id, float to) => ux.Anim("eyes:" + id, to, Change);
        var q = new Pose(A("ol", p.OpenL), A("or", p.OpenR), A("sl", p.SizeL), A("sr", p.SizeR), A("lid", p.Lid), A("slant", p.Slant), A("smile", p.Smile),
            A("smileL", p.SmileL), A("smileR", p.SmileR), A("squeeze", p.Squeeze), A("blush", p.Blush));
        // a face turning: the eye on the far side is smaller, and both stretch the way they're going
        float turn = isl.Cfg.ReduceMotion ? 0 : Math.Clamp(lx / ReachX, -1, 1) * 0.09f;
        q = q with { SizeL = q.SizeL * (1 + turn), SizeR = q.SizeR * (1 - turn) };
        double dt = now - drawnAt;
        float stretch = !isl.Cfg.ReduceMotion && dt is > 0.001 and < 0.1 ? Math.Clamp(MathF.Abs(lx - drawnX) / (float)dt / 200, 0, 0.2f) : 0;
        drawnX = lx; drawnAt = now;
        float spin = ux.Anim("eyes:dizzy", Now == Feeling.Dizzy ? 1 : 0, SpringSpec.Content);
        if (Now == Feeling.Petted) ly += (float)Math.Sin((now - petSince) * 9) * 0.6f;   // purring
        if (Now == Feeling.Shake) { double k = Math.Clamp((now - since) / LengthOf(Feeling.Shake), 0, 1); lx += (float)(Math.Sin(k * Math.PI * 6) * (1 - k)) * 4.5f; }   // off it goes
        if (spin > 0.01f)
        {
            float a = (float)(now - since) * 7;
            lx += MathF.Cos(a * 0.6f) * 2.4f * spin; ly += MathF.Sin(a * 0.6f) * 1.4f * spin;
            for (int s = -1; s <= 1; s += 2) Spiral(c, cx + s * Sep + lx, cy + ly, 6.6f, a * s, Col.White.A(alpha * 0.96f * spin));
        }
        if (spin < 0.99f) Eyes(c, cx, cy, alpha * (1 - spin), lx, ly, 1 - sleep * 0.88f, Blink(now), q, stretch);
        foreach (var (born, side, size) in hearts)
        {
            float k = Math.Clamp((float)((now - born) / HeartLife), 0, 1), grow = Math.Min(1, k / 0.18f);
            Heart(c, cx + side * (30 + 2.2f * MathF.Sin(k * 5)), cy + 6 - 15 * k, 3.4f * size * (0.5f + 0.5f * grow), Pink.A(alpha * grow * (1 - k * k)));
        }
        if (sleep > 0.6f)
        {
            float zt = (float)((now * 0.5) % 1.0);
            c.Text("z", new Box(cx + 16 + zt * 8, cy - 15.5f - zt * 4, 14, 14), 9 + zt * 3, Col.White.A((sleep - 0.6f) * 2 * (1 - zt) * 0.7f), FontWeight.SemiBold);
        }
    }

    static void Heart(Canvas c, float x, float y, float r, Color4 col)
    {
        if (col.A <= 0.01f || r < 0.3f) return;
        using var g = Gfx.D2DFactory.CreatePathGeometry();
        using (var s = g.Open())
        {
            s.BeginFigure(new(x, y + r), FigureBegin.Filled);
            for (int k = -1; k <= 1; k += 2)
            {
                // up one side to the dip in the middle, and down the other to the point
                var side = new BezierSegment { Point1 = new(x + k * r * (k < 0 ? 1.7f : 0.45f), y + (k < 0 ? -0.1f : -1.35f) * r), Point2 = new(x + k * r * (k < 0 ? 0.45f : 1.7f), y + (k < 0 ? -1.35f : -0.1f) * r), Point3 = new(x, k < 0 ? y - r * 0.42f : y + r) };
                s.AddBezier(side);
            }
            s.EndFigure(FigureEnd.Closed); s.Close();
        }
        c.C.FillGeometry(g, c.Brush(col));
    }

    const float Sep = 13f, Rx = 5.2f, Ry = 8.2f;

    static void Spiral(Canvas c, float x, float y, float r, float turn, Color4 col)
    {
        if (col.A <= 0.01f) return;
        using var g = Gfx.D2DFactory.CreatePathGeometry();
        using (var s = g.Open())
        {
            const int N = 34;
            for (int i = 0; i <= N; i++)
            {
                float k = (float)i / N, a = turn + k * MathF.PI * 4.2f, rr = 0.6f + (r - 0.6f) * k;
                var pt = new Vector2(x + MathF.Cos(a) * rr, y + MathF.Sin(a) * rr);
                if (i == 0) s.BeginFigure(pt, FigureBegin.Hollow); else s.AddLine(pt);
            }
            s.EndFigure(FigureEnd.Open); s.Close();
        }
        c.C.DrawGeometry(g, c.Brush(col), 1.7f, c.RoundCap);
    }

    /// <summary>Two soft white eyes, looking (lx, ly) away from the middle. open: 0 closed to 1 open; happy bends them into a smile.</summary>
    public static void Eyes(Canvas c, float cx, float cy, float alpha, float lx, float ly, float open, float blink, float happy = 0) =>
        Eyes(c, cx, cy, alpha, lx, ly, open, blink, new Pose(Smile: happy));

    internal static void Eyes(Canvas c, float cx, float cy, float alpha, float lx, float ly, float open, float blink, Pose p, float stretch = 0)
    {
        if (alpha <= 0.01f) return;
        var col = Col.White.A(alpha * 0.96f);
        float squeeze = Math.Clamp(p.Squeeze, 0, 1), all = col.A;
        for (int s = -1; s <= 1; s += 2)
        {
            float smile = Math.Clamp(Math.Max(p.Smile, s < 0 ? p.SmileL : p.SmileR), 0, 1) * (1 - squeeze);
            float size = s < 0 ? p.SizeL : p.SizeR, o = Math.Clamp(open * blink * (s < 0 ? p.OpenL : p.OpenR), 0.06f, 1.1f);
            float ex = cx + s * Sep + lx, ey = cy + ly;
            // shut, an eye spreads a little: it's squeezed, not cut away
            float rx = Rx * size * (1 + 0.14f * (1 - Math.Min(1, o)) + stretch), ry = Ry * size * o * (1 - stretch * 0.7f);
            if (p.Blush > 0.01f) c.Ellipse(ex + s * 7.5f, ey + 6.8f, 4.2f, 2.1f, Pink.A(alpha * 0.42f * Math.Min(1, p.Blush)));
            if (squeeze > 0.02f)
            {
                // squeezed shut: > <
                float w = 4.2f * size, h = 4.6f * size; var sq = col.A(squeeze);
                c.Line(ex + s * w * 0.6f, ey - h, ex - s * w, ey, sq, 2.8f, c.RoundCap); c.Line(ex - s * w, ey, ex + s * w * 0.6f, ey + h, sq, 2.8f, c.RoundCap);
                if (squeeze > 0.98f) continue;
                ry *= 1 - 0.8f * squeeze; col = Col.White.A(all * (1 - squeeze));
            }
            else col = Col.White.A(all);
            if (smile < 0.99f)
            {
                float k = 1 - smile, lid = Math.Clamp(p.Lid, 0, 0.9f);
                using var under = lid > 0.02f && ry > 2 ? Lid(ex, ey, ry, lid, p.Slant * s) : null;
                if (under != null) c.Push(under);
                c.Ellipse(ex, ey, rx + 2.2f, ry * k + 2.2f, col.A(alpha * 0.10f * k));   // a soft halo, then the eye
                c.Ellipse(ex, ey, rx, Math.Max(0.9f, ry * (0.35f + 0.65f * k)), col.A(col.A * k));
                if (under != null)
                {
                    c.Pop();
                    // the lid's own edge, round at its ends: cut straight across, the eye had corners. It runs from where
                    // the slanted lid meets the eye on one side to where it does on the other (measured straight across,
                    // it stuck out past the eye at its high end)
                    float m = p.Slant * s, b = (lid * 2 - 1) * ry, qa = 1 / (rx * rx) + m * m / (ry * ry), qb = 2 * b * m / (ry * ry), disc = qb * qb - 4 * qa * (b * b / (ry * ry) - 1);
                    if (disc > 0)
                    {
                        float mid = -qb / (2 * qa), half = MathF.Sqrt(disc) / (2 * qa) - 0.9f;
                        if (half > 0.3f) c.Line(ex + mid - half, ey + b + m * (mid - half) + 0.5f, ex + mid + half, ey + b + m * (mid + half) + 0.5f, col.A(col.A * k), 2f, c.RoundCap);
                    }
                }
            }
            if (smile > 0.02f)
            {
                // a smile: the eye bent into an arch
                float hw = Rx * 1.12f * size, hh = Ry * 0.62f * size;
                using var g = Gfx.D2DFactory.CreatePathGeometry();
                using (var k = g.Open())
                {
                    k.BeginFigure(new(ex - hw, ey + hh * 0.42f), FigureBegin.Hollow);
                    k.AddBezier(new BezierSegment { Point1 = new(ex - hw * 0.72f, ey - hh * 0.86f), Point2 = new(ex + hw * 0.72f, ey - hh * 0.86f), Point3 = new(ex + hw, ey + hh * 0.42f) });
                    k.EndFigure(FigureEnd.Open); k.Close();
                }
                c.C.DrawGeometry(g, c.Brush(col.A(col.A * smile)), 3f, c.RoundCap);
            }
        }
    }

    /// <summary>What's left of an eye under its lid: everything below a line that comes down over it, slanted toward the outside.</summary>
    static ID2D1Geometry Lid(float ex, float ey, float ry, float down, float slant)
    {
        float y = ey - ry + down * 2 * ry, d = slant * 12;
        var g = Gfx.D2DFactory.CreatePathGeometry();
        using var s = g.Open();
        s.BeginFigure(new(ex - 12, y - d), FigureBegin.Filled);
        s.AddLine(new(ex + 12, y + d)); s.AddLine(new(ex + 12, ey + 20)); s.AddLine(new(ex - 12, ey + 20));
        s.EndFigure(FigureEnd.Closed); s.Close();
        return g;
    }
}
