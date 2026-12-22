using System.Numerics;
using Isola.Render;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>What the eyes can feel for a moment.</summary>
public enum Feeling { Calm, Happy, Surprised, Curious, Tired, Sad, Dizzy, Wink, Look }

/// <summary>
/// The resting island's face: two eyes that blink, look about, follow the pointer, doze off, and answer what happens
/// on the PC. Each feeling is a pose and springs do the moving, so one runs into the next. Nothing is drawn between
/// two moments: <see cref="Next"/> says when the next one is, and a face at rest costs no frames.
/// </summary>
public sealed class Face
{
    /// <summary>A face held still: how open each eye is and how big, how far the lid comes down (and slants), and how much of a smile it is.</summary>
    internal readonly record struct Pose(float OpenL = 1, float OpenR = 1, float SizeL = 1, float SizeR = 1, float Lid = 0, float Slant = 0, float Smile = 0);

    internal static Pose PoseOf(Feeling f) => f switch
    {
        Feeling.Happy => new(Smile: 1),
        Feeling.Surprised => new(SizeL: 1.2f, SizeR: 1.2f),
        Feeling.Curious => new(SizeL: 1.16f, SizeR: 0.88f),
        Feeling.Tired => new(Lid: 0.42f),
        Feeling.Sad => new(SizeL: 0.96f, SizeR: 0.96f, Lid: 0.26f, Slant: 0.42f),
        Feeling.Wink => new(OpenR: 0.05f),
        _ => new(1),   // not new(): that's a face with every number zero, two dots
    };
    static double LengthOf(Feeling f) => f switch { Feeling.Happy => 1.6, Feeling.Surprised => 0.9, Feeling.Sad => 2.2, Feeling.Dizzy => 2.4, Feeling.Wink => 0.34, Feeling.Look => 0.7, _ => 1.6 };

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

    // the pointer going round and round it
    float angle = float.NaN, turned; double turnedAt;
    internal const float DizzyTurns = 2.5f;

    /// <summary>Something happened: the feeling shows at once, and passes.</summary>
    public void React(Feeling f, double now)
    {
        Asleep = false;
        lastCompany = now; feeling = f; since = now; until = now + LengthOf(f);
        if (f == Feeling.Look) { glance = new(0, 1); glanceUntil = until; }
    }

    double Doze => late ? DozeAfterLate : DozeAfter;

    /// <summary>When it next moves by itself (a blink, a glance, a feeling passing); the present while it's moving.</summary>
    public double Next(double now)
    {
        if (now - blinkAt < BlinkTime + 0.04 || Now == Feeling.Dizzy) return now;   // moving
        if (Asleep) return now + 0.9;   // the z drifts slowly
        double at = nextBlink;
        void Also(double t) { if (t > now) at = Math.Min(at, t); }
        Also(until); Also(glanceUntil);
        if (!double.IsNaN(nextGlance)) at = Math.Min(at, Math.Max(now, nextGlance));
        if (!double.IsNaN(still)) Also(still + CuriousAfter);
        if (!double.IsNaN(lastCompany)) { Also(lastCompany + Doze - HeavyFor); Also(lastCompany + Doze); }
        return at;
    }

    /// <summary>
    /// A moment of it. The pointer's place from the middle of the island (<paramref name="on"/>: it's on this screen,
    /// <paramref name="near"/>: close enough to follow), and where the eyes go is given back, -1 to 1 each way.
    /// </summary>
    internal (Vector2 look, Pose pose) Step(double now, bool on, bool near, float dx, float dy, double pointerMoved, int hour, bool follows, bool worn, bool calmOnly)
    {
        late = hour is >= 23 or < 5;
        if (double.IsNaN(lastCompany)) lastCompany = now;   // awake when it first appears
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        // dozing, it only wakes for a pointer that comes close, not one passing by
        if (near && (!Asleep || dist < IdlePage.WakeRadius))
        {
            if (Asleep) { Asleep = false; React(Feeling.Happy, now); }
            lastCompany = now;
        }
        else if (now - lastCompany > Doze) Asleep = true;

        // round and round it goes
        if (near && dist > 20 && follows && !calmOnly)
        {
            float a = MathF.Atan2(dy, dx);
            if (!float.IsNaN(angle))
            {
                float d = a - angle; if (d > MathF.PI) d -= 2 * MathF.PI; if (d < -MathF.PI) d += 2 * MathF.PI;
                if (now - turnedAt > 0.6 || d * turned < 0 && MathF.Abs(d) > 0.05f) turned = 0;   // it stopped, or turned back
                if (d != 0) { turned += d; turnedAt = now; }
                if (MathF.Abs(turned) > DizzyTurns * 2 * MathF.PI) { turned = 0; React(Feeling.Dizzy, now); }
            }
            angle = a;
        }
        else { angle = float.NaN; turned = 0; }

        // looking about: mostly to where you're working (the pointer), sometimes just around
        if (double.IsNaN(nextGlance)) nextGlance = now + 5 + rng.NextDouble() * 8;
        if (now >= nextGlance)
        {
            nextGlance = now + 7 + rng.NextDouble() * 12;
            if (!near && !Asleep && !calmOnly && until < now)
            {
                double roll = rng.NextDouble();
                if (roll < 0.55 && on && dist > 1) glance = new Vector2(dx, dy) / dist;
                else if (roll < 0.92) glance = new((rng.Next(2) == 0 ? -1 : 1) * 0.95f, (float)rng.NextDouble() * 0.5f - 0.15f);
                else { double c = lastCompany; glance = default; React(Feeling.Wink, now); lastCompany = c; }   // to itself: it isn't company
                glanceUntil = now + 0.9 + rng.NextDouble() * 1.1;
                if (rng.Next(3) == 0) blinkAt = now;   // people often blink as their eyes move
            }
        }
        if (now > nextBlink) { blinkAt = now; nextBlink = now + (rng.Next(6) == 0 ? 0.35 : 2.8 + rng.NextDouble() * 4.5); }

        still = near && dist < 130 ? pointerMoved : double.NaN;
        Now = now < until ? feeling
            : Asleep ? Feeling.Calm
            : !double.IsNaN(still) && now - still >= CuriousAfter ? Feeling.Curious
            : worn || late || now - lastCompany > Doze - HeavyFor ? Feeling.Tired
            : Feeling.Calm;
        if (Now == Feeling.Look) Now = Feeling.Calm;

        Vector2 look = default;
        if (Asleep || Now == Feeling.Dizzy) { }
        else if (now < glanceUntil && (!near || feeling == Feeling.Look && now < until)) look = glance;
        else if (near && follows) look = new Vector2(dx, dy) / (dist + 1) * Math.Min(1, dist / 60);
        var pose = PoseOf(Now);
        if (Now == Feeling.Tired && late && !worn && now - lastCompany <= Doze - HeavyFor) pose = pose with { Lid = 0.24f };   // up late, not yet nodding off
        return (look, pose);
    }

    /// <summary>How open the blink leaves the eyes, 1 most of the time.</summary>
    internal float Blink(double now)
    {
        double k = (now - blinkAt) / BlinkTime;
        return k is >= 0 and < 1 ? (float)(1 - Math.Sin(k * Math.PI) * 0.92) : 1;
    }

    // critically damped, about a third of a second: a glance, not a snap or a wobble; the poses a touch livelier
    static readonly SpringSpec Gaze = new(0.34, 1.0), Change = new(0.24, 0.8);

    internal void Draw(Island isl, Canvas c, Ux ux, float cx, float cy, float alpha, Vector2 look, Pose p)
    {
        double now = isl.Clock.Now;
        // eased toward where they should look: set straight from the pointer, they jumped as it came near
        float lx = ux.Anim("eyes:lx", look.X * 3.2f, Gaze), ly = ux.Anim("eyes:ly", look.Y * 2.2f, Gaze);
        float sleep = ux.Anim("eyes:sleep", Asleep ? 1 : 0, SpringSpec.Slow);
        float A(string id, float to) => ux.Anim("eyes:" + id, to, Change);
        var q = new Pose(A("ol", p.OpenL), A("or", p.OpenR), A("sl", p.SizeL), A("sr", p.SizeR), A("lid", p.Lid), A("slant", p.Slant), A("smile", p.Smile));
        float spin = ux.Anim("eyes:dizzy", Now == Feeling.Dizzy ? 1 : 0, SpringSpec.Content);
        if (spin > 0.01f)
        {
            float a = (float)(now - since) * 7;
            lx += MathF.Cos(a * 0.6f) * 1.6f * spin; ly += MathF.Sin(a * 0.6f) * 1.2f * spin;
            for (int s = -1; s <= 1; s += 2) Spiral(c, cx + s * Sep + lx, cy + ly, 6.6f, a * s, Col.White.A(alpha * 0.96f * spin));
        }
        if (spin < 0.99f) Eyes(c, cx, cy, alpha * (1 - spin), lx, ly, 1 - sleep * 0.88f, Blink(now), q);
        if (sleep > 0.6f)
        {
            float zt = (float)((now * 0.5) % 1.0);
            c.Text("z", new Box(cx + 16 + zt * 8, cy - 15.5f - zt * 4, 14, 14), 9 + zt * 3, Col.White.A((sleep - 0.6f) * 2 * (1 - zt) * 0.7f), FontWeight.SemiBold);
        }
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

    internal static void Eyes(Canvas c, float cx, float cy, float alpha, float lx, float ly, float open, float blink, Pose p)
    {
        if (alpha <= 0.01f) return;
        var col = Col.White.A(alpha * 0.96f);
        float smile = Math.Clamp(p.Smile, 0, 1);
        for (int s = -1; s <= 1; s += 2)
        {
            float size = s < 0 ? p.SizeL : p.SizeR, o = Math.Clamp(open * blink * (s < 0 ? p.OpenL : p.OpenR), 0.06f, 1.1f);
            float ex = cx + s * Sep + lx, ey = cy + ly;
            // shut, an eye spreads a little: it's squeezed, not cut away
            float rx = Rx * size * (1 + 0.14f * (1 - Math.Min(1, o))), ry = Ry * size * o;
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
                    // the lid's own edge, round at its ends: cut straight across, the eye had corners
                    float y = ey - ry + lid * 2 * ry, at = Math.Clamp((y - ey) / ry, -1, 1), half = rx * MathF.Sqrt(1 - at * at) - 0.6f, d = p.Slant * s * half;
                    if (half > 0.5f) c.Line(ex - half, y - d, ex + half, y + d, col.A(col.A * k), 2f, c.RoundCap);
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
