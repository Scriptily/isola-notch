using System.Numerics;
using Isola.Render;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>What the eyes can feel for a moment.</summary>
public enum Feeling { Calm, Happy, Surprised, Curious, Tired, Sad, Dizzy, Wink, Look, Petted, Shake, Grumpy, Yawn, Tickled, Adoring, Shy, Eager, Starry, Crying, Hot }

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
    /// smile it is (both eyes, or one: a wink), how hard it's squeezed shut, how much it blushes, how far
    /// the eyes cross, and how much of a heart or a star each has turned into.
    /// </summary>
    internal readonly record struct Pose(float OpenL = 1, float OpenR = 1, float SizeL = 1, float SizeR = 1, float Lid = 0, float Slant = 0, float Smile = 0,
        float SmileL = 0, float SmileR = 0, float Squeeze = 0, float Blush = 0, float Cross = 0, float Heart = 0, float Star = 0, float Twinkle = 0);

    /// <summary>
    /// What it can sense. The pointer's place from the middle of the island (On: it's on this screen, Near: close
    /// enough to follow, Over: on the island itself, Pressed: its button is down on it, Held: a button is down elsewhere), and when it last moved.
    /// Calm: no antics (Windows' reduced motion, or a game showing).
    /// </summary>
    internal readonly record struct Senses(bool On, bool Near, bool Over, bool Pressed, bool Held, float Dx, float Dy, double Moved, int Hour, bool Follows, bool Worn, bool Calm);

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
        Feeling.Tickled => new(SizeL: 1.08f, SizeR: 1.08f, Smile: 1, Blush: 0.6f),
        Feeling.Adoring => new(Heart: 1, Blush: 1),
        Feeling.Shy => new(SizeL: 0.9f, SizeR: 0.9f, Lid: 0.2f, Blush: 1),
        Feeling.Eager => new(SizeL: 1.18f, SizeR: 1.18f, Blush: 0.35f),
        Feeling.Starry => new(Star: 1),
        Feeling.Crying => new(SizeL: 0.94f, SizeR: 0.94f, Lid: 0.3f, Slant: 0.52f),
        Feeling.Hot => new(OpenL: 0.82f, OpenR: 0.82f, Lid: 0.34f, Slant: 0.2f),
        _ => new(1),   // not new(): that's a face with every number zero, two dots
    };
    static double LengthOf(Feeling f) => f switch { Feeling.Happy => 1.6, Feeling.Surprised => 0.9, Feeling.Sad => 2.2, Feeling.Dizzy => 2.4, Feeling.Wink => 0.45, Feeling.Look => 0.7, Feeling.Shake => 0.5, Feeling.Grumpy => 3.2, Feeling.Yawn => 1.1, Feeling.Shy => 2.6, Feeling.Starry => 2, Feeling.Crying => 2.8, Feeling.Hot => 2.8, _ => 1.6 };

    /// <summary>Alone this long it dozes off; late at night, sooner. Its lids grow heavy a while before.</summary>
    internal const double DozeAfter = 90, DozeAfterLate = 45, HeavyFor = 12;
    /// <summary>A pointer this near and still for this long is looked at with interest.</summary>
    internal const double CuriousAfter = 1.0;
    /// <summary>Stared at this long, it turns shy.</summary>
    internal const double StareFor = 7;
    /// <summary>Unlocked or woken after this long alone, it wakes with a yawn.</summary>
    internal const double LongAway = 3 * 3600;
    /// <summary>The pointer resting on an eye this long shuts it. One that moves over it is a hand on its way to stroke them: shut at once, each stroke poked both.</summary>
    internal const double PokeAfter = 0.5;
    const double BlinkTime = 0.22;

    readonly Random rng;
    public Face(Random rng = null) { this.rng = rng ?? new Random(); }

    Feeling feeling; double since = -10, until = -10;
    double blinkAt = -10, nextBlink, nextGlance = double.NaN, glanceUntil = -10, lastCompany = double.NaN, still = double.NaN;
    Vector2 glance;
    bool late, calm;
    double onEye = double.NaN;   // since when the pointer rests on one
    double shyOf = double.NaN, seenAt = double.NaN;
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
    /// <summary>
    /// A stroke is this long and goes sideways; this many in a row, over at least this long and without leaving it, are
    /// petting. Two short ones used to do, and the pointer going past and back on its way somewhere set it off. Once
    /// it's being petted any stroke keeps it going, until none has come for a while.
    /// </summary>
    internal const float StrokeLength = 24; internal const int StrokesToPet = 5; internal const double PetAfter = 1.0, StrokeGap = 0.7;
    /// <summary>Petted this long, hearts begin to rise.</summary>
    internal const double HeartsAfter = 1.4;
    int strokes, strokeDir; float strokeRun, strokeRise; double strokesFrom, strokeAt = -10, petSince = double.NaN, pettedAt = -10, heartAt = -10;
    readonly List<(double born, int side, float size)> hearts = new();
    internal int Hearts => hearts.Count;
    /// <summary>Strokes this many within this long tickle (faster still is a shake, which sends the island off: <see cref="Island.Shake.Brisk"/>); petted this long, it's in love.</summary>
    internal const int TickleStrokes = 6; internal const double TickleWithin = 1.0, AdoreAfter = 4;
    readonly Queue<double> quick = new(); double tickledAt = -10;

    // something carried past it (a button held, the pointer moving): a file on its way somewhere
    float heldX = float.NaN, heldY; bool carrying;

    // left alone, it sometimes watches a firefly go by
    const double FlyFor = 3.6; double flyAt = -10; int flyDir = 1;
    internal bool Watching(double now) => now - flyAt < FlyFor;
    /// <summary>Where the firefly is, from the middle of the face: from one side to the other, up and down on the way.</summary>
    Vector2 Fly(double now) { float k = (float)((now - flyAt) / FlyFor); return new(flyDir * (-32 + 64 * k) + 5 * MathF.Sin(k * 12), -3 + 8 * MathF.Sin(k * 9 + 1)); }
    internal void Daydream(double now) { flyAt = now; flyDir = rng.Next(2) * 2 - 1; }
    /// <summary>A stroke went over it (the island gives a little under the hand).</summary>
    internal Action Stroked = () => { };

    /// <summary>Being played with, or only just: the hover card waits, or it would open over the smile.</summary>
    public bool Playing(double now) => Now is Feeling.Petted or Feeling.Tickled or Feeling.Adoring or Feeling.Dizzy or Feeling.Shake || now - pettedAt < 1.2;

    /// <summary>Something happened: the feeling shows at once, and passes.</summary>
    public void React(Feeling f, double now)
    {
        Asleep = false;
        lastCompany = now; feeling = f; since = now; until = now + LengthOf(f); then = null;
        if (f == Feeling.Wink) winkLeft = rng.Next(2) == 0;
        if (f == Feeling.Look) { glance = new(0, 1); glanceUntil = until; }
    }

    /// <summary>The PC was unlocked: glad to see you; after a long while, with a yawn first.</summary>
    public void Greet(double now)
    {
        bool longAway = !double.IsNaN(lastCompany) && now - lastCompany > LongAway;
        seenAt = now;
        React(longAway ? Feeling.Yawn : Feeling.Happy, now);
        if (longAway) then = Feeling.Happy;
    }

    /// <summary>Something it does by itself: it isn't company, so it doesn't keep it awake.</summary>
    void ToItself(Feeling f, double now) { double c = lastCompany; React(f, now); lastCompany = c; }

    double Doze => late ? DozeAfterLate : DozeAfter;

    /// <summary>When it next moves by itself (a blink, a glance, a feeling passing); the present while it's moving.</summary>
    public double Next(double now)
    {
        if (now - blinkAt < BlinkTime + 0.04 || hearts.Count > 0) return now;   // moving
        if (!calm && (Watching(now) || Now is Feeling.Dizzy or Feeling.Petted or Feeling.Tickled or Feeling.Adoring or Feeling.Shake or Feeling.Starry or Feeling.Crying or Feeling.Hot)) return now;
        if (Asleep) return now + 0.9;   // the z drifts slowly
        double at = nextBlink;
        void Also(double t) { if (t > now) at = Math.Min(at, t); }
        Also(until); Also(glanceUntil);
        if (turned != 0) Also(turnedAt + 0.6);
        if (strokes > 0) Also(strokeAt + StrokeGap);
        if (!double.IsNaN(nextGlance)) at = Math.Min(at, Math.Max(now, nextGlance));
        if (!double.IsNaN(still)) { Also(still + CuriousAfter); if (shyOf != still) Also(still + StareFor); }
        if (!double.IsNaN(onEye)) Also(onEye + PokeAfter);
        if (!double.IsNaN(lastCompany)) { Also(lastCompany + Doze - HeavyFor); Also(lastCompany + Doze); }
        return at;
    }

    /// <summary>A moment of it: where the eyes go, -1 to 1 each way, and the pose.</summary>
    internal (Vector2 look, Pose pose) Step(double now, Senses s)
    {
        late = s.Hour is >= 23 or < 5; calm = s.Calm;
        // awake when it first appears, and no blink yet: it blinked on its first frame, right after the hello's wink
        if (double.IsNaN(lastCompany)) { lastCompany = now; nextBlink = now + 2.8 + rng.NextDouble() * 4.5; }
        // not seen for hours (tucked away overnight): it wakes with a yawn
        if (!calm && now - seenAt > LongAway) Greet(now);
        seenAt = now;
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
            lastCompany = lastNear = now; yawned = false; flyAt = -10;   // you're more interesting than a firefly
        }
        else if (now - lastCompany > Doze) Asleep = true;
        if (double.IsNaN(lastNear)) lastNear = now;
        if (plays && speed > 3000 && dist < 150 && !s.Over && now > until && now - startledAt > 30) { startledAt = now; React(Feeling.Surprised, now); }

        if (!s.Held || !s.Near || !plays) { heldX = float.NaN; carrying = false; }
        else if (float.IsNaN(heldX)) (heldX, heldY) = (dx, dy);
        else if (MathF.Abs(dx - heldX) + MathF.Abs(dy - heldY) > 14) carrying = true;

        Circled(now, s, dist, plays);
        bool petted = Petted(now, s, moveX, moveY, plays);

        // looking about: mostly to where you're working (the pointer), sometimes just around
        if (double.IsNaN(nextGlance)) nextGlance = now + 5 + rng.NextDouble() * 8;
        if (now >= nextGlance)
        {
            nextGlance = now + 7 + rng.NextDouble() * 12;
            if (!s.Near && !Asleep && !s.Calm && until < now)
            {
                double roll = rng.NextDouble();
                if (roll < 0.1) Daydream(now);
                else if (roll < 0.5 && s.On && dist > 1) glance = new Vector2(dx, dy) / dist;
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

        still = s.Near && !s.Over && !s.Held && dist < 130 ? s.Moved : double.NaN;
        if (plays && !double.IsNaN(still) && now - still >= StareFor && shyOf != still && now > until) { shyOf = still; React(Feeling.Shy, now); }
        Now = petted ? now - tickledAt < 0.45 ? Feeling.Tickled : now - petSince > AdoreAfter ? Feeling.Adoring : Feeling.Petted
            : carrying && !Asleep ? Feeling.Eager
            : now < until ? feeling
            : Asleep ? Feeling.Calm
            : !double.IsNaN(still) && now - still >= CuriousAfter ? Feeling.Curious
            : s.Worn || late || heavy ? Feeling.Tired
            : Feeling.Calm;
        if (Now == Feeling.Look) Now = Feeling.Calm;

        Vector2 look = default;
        if (Asleep || Now is Feeling.Dizzy or Feeling.Shake or Feeling.Yawn) { }
        else if (Watching(now)) { var f = Fly(now); look = new(Math.Clamp(f.X / 26, -1, 1), Math.Clamp(f.Y / 10, -1, 1)); }
        else if (Now == Feeling.Shy)
        {
            // away and down, with one quick look to see if you're still there
            double k = now - since; float away = dx > 0 ? -1 : 1;
            look = k is > 1.2 and < 1.7 ? new Vector2(dx, dy) / (dist + 1) * 0.8f : new(away * 0.9f, 0.8f);
        }
        else if (petted) look = new(Math.Clamp(dx / 34, -1, 1), 0.35f);   // into the hand
        else if (now < glanceUntil && (!s.Near || feeling == Feeling.Look && now < until)) look = glance;
        else if (s.Near && s.Follows) look = new Vector2(dx, dy) / (dist + 1) * Math.Min(1, dist / 45) * (Now == Feeling.Grumpy ? -1 : 1);   // cross, it won't look at you
        var pose = PoseOf(Now); onEye = double.NaN;
        if (Now == Feeling.Wink && winkLeft) pose = pose with { SizeL = pose.SizeR, SizeR = pose.SizeL, SmileL = pose.SmileR, SmileR = 0 };
        if (Now == Feeling.Tired && late && !s.Worn && !heavy) pose = pose with { Lid = 0.24f };   // up late, not yet nodding off
        // a hand that stays is noticed, before it's petting
        if (Now == Feeling.Calm && plays && s.Over && strokes > 2) pose = pose with { Lid = 0.3f };
        if (Now is Feeling.Calm or Feeling.Curious or Feeling.Tired && plays && s.Near && !Asleep)
        {
            // a finger kept in the eye: that one shuts. Between the two: they turn in a little to look at it.
            bool on = s.Over && strokes == 0 && MathF.Abs(dy) < 11 && MathF.Abs(MathF.Abs(dx) - Sep) < 7.5f;
            if (on) onEye = s.Moved;
            if (on && now - s.Moved >= PokeAfter) pose = dx < 0 ? pose with { OpenL = 0.1f } : pose with { OpenR = 0.1f };
            else pose = pose with { Cross = Math.Clamp(1.25f - MathF.Abs(dx) / 14, 0, 1) * Math.Clamp(1.5f - dist / 40, 0, 1) };
        }
        if (s.Pressed && !Asleep) pose = new(Squeeze: 1);
        // round it goes: one eye swells as the other shrinks, more with every turn
        else if (Now != Feeling.Dizzy && Giddy > 0.25f) { float w = (Giddy - 0.25f) * 0.34f * MathF.Sin(turned * 1.5f); pose = pose with { SizeL = pose.SizeL + w, SizeR = pose.SizeR - w }; }
        Wearing = pose;
        return (look, pose);
    }
    /// <summary>The pose it was last given (tests).</summary>
    internal Pose Wearing;
    internal bool Blinking(double now) => now - blinkAt < BlinkTime;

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

    bool Enough(double now) => strokes >= StrokesToPet && now - strokesFrom >= PetAfter;

    /// <summary>
    /// The pointer going back and forth over it, like a hand. Going round has a back and forth in it too, so a pointer
    /// well into a turn isn't petting.
    /// </summary>
    bool Petted(double now, Senses s, float moved, float rose, bool plays)
    {
        if (!plays || s.Pressed || Now == Feeling.Dizzy || MathF.Abs(turned) > 1.4f * MathF.PI) strokes = 0;
        else if (!s.Over && double.IsNaN(petSince)) { strokes = 0; strokeDir = 0; strokeRun = strokeRise = 0; }   // it only passed over
        else if (s.Over && MathF.Abs(moved) > 0.4f)
        {
            int dir = MathF.Sign(moved);
            if (dir != strokeDir)
            {
                bool full = strokeRun >= StrokeLength && strokeRise < strokeRun * 0.6f;   // along it, not up and down across it
                if (full)
                {
                    quick.Enqueue(now);
                    while (now - quick.Peek() > TickleWithin) quick.Dequeue();
                    if (quick.Count >= TickleStrokes) tickledAt = now;
                }
                if (full) { if (strokes++ == 0) strokesFrom = now; strokeAt = now; if (Enough(now)) Stroked(); }
                strokeDir = dir; strokeRun = strokeRise = 0;
            }
            strokeRun += MathF.Abs(moved); strokeRise += MathF.Abs(rose);
            if (strokes > 0 && strokeRun >= StrokeLength) strokeAt = now;   // a long one, still going
        }
        if (now - strokeAt > StrokeGap) strokes = 0;
        bool petted = strokes > 0 && (Enough(now) || !double.IsNaN(petSince)) && !Asleep;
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
    static readonly Color4 Water = Col.Hex(0x7cc4ff), Glow = Col.Hex(0xffd98a), Gold = Col.Hex(0xffd34d);
    float drawnX; double drawnAt = -10; bool sweats;

    internal void Draw(Island isl, Canvas c, Ux ux, float cx, float cy, float alpha, Vector2 look, Pose p)
    {
        double now = isl.Clock.Now;
        // eased toward where they should look: set straight from the pointer, they jumped as it came near
        float lx = ux.Anim("eyes:lx", look.X * ReachX, Gaze), ly = ux.Anim("eyes:ly", look.Y * ReachY, Gaze);
        float sleep = ux.Anim("eyes:sleep", Asleep ? 1 : 0, SpringSpec.Slow);
        float A(string id, float to) => ux.Anim("eyes:" + id, to, Change);
        var q = new Pose(A("ol", p.OpenL), A("or", p.OpenR), A("sl", p.SizeL), A("sr", p.SizeR), A("lid", p.Lid), A("slant", p.Slant), A("smile", p.Smile),
            A("smileL", p.SmileL), A("smileR", p.SmileR), A("squeeze", p.Squeeze), A("blush", p.Blush), A("cross", p.Cross), A("heart", p.Heart), A("star", p.Star), calm ? 0 : (float)Math.Sin(now * 8));
        // a face turning: the eye on the far side is smaller, and both stretch the way they're going
        float turn = isl.Cfg.ReduceMotion ? 0 : Math.Clamp(lx / ReachX, -1, 1) * 0.09f;
        q = q with { SizeL = q.SizeL * (1 + turn), SizeR = q.SizeR * (1 - turn) };
        double dt = now - drawnAt;
        float stretch = !isl.Cfg.ReduceMotion && dt is > 0.001 and < 0.1 ? Math.Clamp(MathF.Abs(lx - drawnX) / (float)dt / 200, 0, 0.2f) : 0;
        drawnX = lx; drawnAt = now;
        float spin = ux.Anim("eyes:dizzy", Now == Feeling.Dizzy ? 1 : 0, SpringSpec.Content);
        if (Now == Feeling.Tickled) { ly -= MathF.Abs((float)Math.Sin(now * 15)) * 2.4f; lx += (float)Math.Sin(now * 26) * 0.9f; }   // laughing
        if (Now is Feeling.Petted or Feeling.Adoring) ly += (float)Math.Sin((now - petSince) * 9) * 0.6f;   // purring
        if (Now == Feeling.Shake) { double k = Math.Clamp((now - since) / LengthOf(Feeling.Shake), 0, 1); lx += (float)(Math.Sin(k * Math.PI * 6) * (1 - k)) * 4.5f; }   // off it goes
        if (spin > 0.01f)
        {
            float a = (float)(now - since) * 7;
            lx += MathF.Cos(a * 0.6f) * 2.4f * spin; ly += MathF.Sin(a * 0.6f) * 1.4f * spin;
            for (int s = -1; s <= 1; s += 2) Spiral(c, cx + s * Sep + lx, cy + ly, 6.6f, a * s, Col.White.A(alpha * 0.96f * spin));
        }
        if (spin < 0.99f) Eyes(c, cx, cy, alpha * (1 - spin), lx, ly, 1 - sleep * 0.88f, Blink(now), q, stretch);
        // a tear down one cheek, a bead of sweat at the temple; held still where nothing should move
        float drop = ux.Anim("eyes:drop", Now is Feeling.Crying or Feeling.Hot ? 1 : 0, Change);
        if (Now is Feeling.Crying or Feeling.Hot) sweats = Now == Feeling.Hot;
        if (drop > 0.02f)
        {
            float k = calm ? 0.4f : (float)((now - since) % 1.3 / 1.3), show = Math.Min(1, k / 0.15f) * (1 - k * k * k), fall = k * k;
            var (x, y) = sweats ? (cx + 25.5f + lx, cy - 9 + 9 * fall) : (cx + Sep + 5.5f + lx, cy + 6.5f + 7.5f * fall);
            Drop(c, x, y, 2.5f, Water.A(alpha * drop * show));
        }
        float fly = ux.Anim("eyes:fly", Watching(now) && now - flyAt < FlyFor - 0.3 ? 1 : 0, SpringSpec.Content);
        if (Watching(now) && fly > 0.02f)
        {
            var f = Fly(now); float lit = fly * (0.65f + 0.35f * (float)Math.Sin(now * 7));   // its light comes and goes
            c.Circle(cx + f.X, cy + f.Y, 4.2f, Glow.A(alpha * lit * 0.22f)); c.Circle(cx + f.X, cy + f.Y, 1.5f, Glow.A(alpha * lit));
        }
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

    static void Drop(Canvas c, float x, float y, float r, Color4 col)
    {
        if (col.A <= 0.01f) return;
        using var g = Gfx.D2DFactory.CreatePathGeometry();
        using (var s = g.Open())
        {
            s.BeginFigure(new(x, y - r * 1.9f), FigureBegin.Filled);
            s.AddBezier(new BezierSegment { Point1 = new(x + r * 0.5f, y - r * 0.8f), Point2 = new(x + r * 1.1f, y - r * 0.2f), Point3 = new(x + r, y + r * 0.3f) });
            s.AddBezier(new BezierSegment { Point1 = new(x + r * 0.9f, y + r * 1.35f), Point2 = new(x - r * 0.9f, y + r * 1.35f), Point3 = new(x - r, y + r * 0.3f) });
            s.AddBezier(new BezierSegment { Point1 = new(x - r * 1.1f, y - r * 0.2f), Point2 = new(x - r * 0.5f, y - r * 0.8f), Point3 = new(x, y - r * 1.9f) });
            s.EndFigure(FigureEnd.Closed); s.Close();
        }
        c.C.FillGeometry(g, c.Brush(col));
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
    /// <summary>How much nearer each eye comes to look at something between them: a hint. Eyes turn in, the distance between them doesn't shrink.</summary>
    internal const float Converge = 0.8f;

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
        float squeeze = Math.Clamp(p.Squeeze, 0, 1), heart = Math.Clamp(p.Heart, 0, 1), star = Math.Clamp(p.Star, 0, 1), whole = col.A;
        for (int s = -1; s <= 1; s += 2)
        {
            float smile = Math.Clamp(Math.Max(p.Smile, s < 0 ? p.SmileL : p.SmileR), 0, 1) * (1 - squeeze);
            float size = s < 0 ? p.SizeL : p.SizeR, o = Math.Clamp(open * blink * (s < 0 ? p.OpenL : p.OpenR), 0.06f, 1.1f);
            float ex = cx + s * (Sep - Converge * p.Cross) + lx, ey = cy + ly;
            // shut, an eye spreads a little: it's squeezed, not cut away
            float rx = Rx * size * (1 + 0.14f * (1 - Math.Min(1, o)) + stretch), ry = Ry * size * o * (1 - stretch * 0.7f);
            if (p.Blush > 0.01f) c.Ellipse(ex + s * 7.5f, ey + 6.8f, 4.2f, 2.1f, Pink.A(alpha * 0.42f * Math.Min(1, p.Blush)));
            // the eyes turned into hearts, or stars that twinkle in turn
            if (heart > 0.02f) Heart(c, ex, ey + 0.5f, 7.2f * size * (0.6f + 0.4f * heart), Pink.A(alpha * heart * Math.Min(1, open)));
            if (star > 0.02f) c.SparkleShape(ex, ey, 19 * size * (0.6f + 0.4f * star) * (0.9f + 0.1f * p.Twinkle * s), Gold.A(alpha * star * Math.Min(1, open)));
            float all = whole * (1 - Math.Max(heart, star));
            if (all <= 0.01f) continue;
            if (squeeze > 0.02f)
            {
                // squeezed shut: > <
                float w = 4.2f * size, h = 4.6f * size; var sq = Col.White.A(all * squeeze);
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
