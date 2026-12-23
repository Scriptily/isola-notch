using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;

namespace Isola.Tests;

/// <summary>The resting eyes under a hand: stroked, circled, pressed.</summary>
public static partial class Scenarios
{
    /// <summary>The resting island, drawn as the app draws it, and a pointer to touch it with.</summary>
    sealed class EyesRig : IDisposable
    {
        public readonly Offscreen Off = new(900, 200, 3);
        public readonly Island.Island Isl; public readonly FakeHost Host; public readonly FakeClock Clock;
        public Face Face => Isl.P.Idle.Face;
        public EyesRig(Config cfg = null)
        {
            (Isl, Host, Clock) = NewIsland(cfg ?? new Config { Style = "pill" });
            Clock.Wall = new DateTime(2026, 11, 14, 14, 0, 0);
            Wait(1);
        }
        public Action OnFrame;
        void Frame() { Clock.Advance(1 / 60.0, Isl); _ = Isl.NeedsContinuousFrames; Off.Draw(c => Isl.Render(c)); OnFrame?.Invoke(); }
        public void Wait(double t) { for (double d = 0; d < t; d += 1 / 60.0) Frame(); }
        /// <summary>The pointer here, from the middle of the island; on the island it's a mouse over it.</summary>
        public void At(double dx, double dy)
        {
            var s = Isl.Shape; float x = s.CX + (float)dx, y = s.CY + (float)dy;
            Host.Pointer = (x, y, true);
            if (Math.Abs(dx) < s.W / 2 && Math.Abs(dy) < s.H / 2) Isl.MouseMove(x, y); else if (Isl.Hovering) Isl.MouseLeave();
            Frame();
        }
        /// <summary>Back and forth over it, twice a second, this far either side.</summary>
        public void Stroke(double t, double reach = 26) { for (double d = 0; d < t; d += 1 / 60.0) At(reach * Math.Sin(d * Math.PI * 4), 3); }
        public void Circle(double turns, double rx = 110, double ry = 110) { for (double a = 0; a < Math.PI * 2 * turns; a += 0.2) At(rx * Math.Cos(a), ry * Math.Sin(a)); }
        public void Away() { Host.Pointer = (450, 900, true); if (Isl.Hovering) Isl.MouseLeave(); Frame(); }
        public void Shot(string n) => Scenarios.Shot(Off, "face-" + n);
        public void Dispose() => Off.Dispose();
    }

    [Scenario("stroking the eyes pets them: they smile and blush, hearts rise when it goes on, the hover card waits until it's over; one pass of the pointer isn't petting")]
    public static void EyesPetted()
    {
        using var r = new EyesRig();
        // passing over it once, on the way somewhere
        for (int x = -140; x <= 140; x += 6) r.At(x, 0);
        False(r.Face.Now == Feeling.Petted, "one pass isn't petting");
        r.Away(); r.Wait(3);
        r.Stroke(1.2); Eq(Feeling.Petted, r.Face.Now, "stroked"); r.Shot("petted");
        Eq(0, r.Face.Hearts, "no hearts yet");
        r.Stroke(2.5); True(r.Face.Hearts > 0, "kept up: hearts"); r.Shot("hearts");
        Eq(Mode.Rest, r.Isl.Mode, "the hover card didn't open over it");
        // the hand rests on it: the smile passes, then the card opens as ever
        r.Wait(1.1); Eq(Feeling.Happy, r.Face.Now, "it was nice"); r.Shot("after");
        r.Wait(3); Eq(Mode.Peek, r.Isl.Mode, "held still: the card, once it has passed");
        r.Away(); r.Wait(6); Eq(0, r.Face.Hearts, "the hearts are gone");
    }

    [Scenario("circling makes the eyes dizzy, on the island or around it, and they shake it off; kept up they're cross and look away; petting makes up for it")]
    public static void EyesDizzyThenCross()
    {
        using var r = new EyesRig();
        r.Circle(3.2, 24, 9); Eq(Feeling.Dizzy, r.Face.Now, "circled on the island itself: dizzy, not petted"); r.Shot("dizzy");
        r.Wait(2.25); Eq(Feeling.Shake, r.Face.Now, "shaken off"); r.Shot("shake");
        r.Away(); r.Wait(3);
        for (int i = 0; i < 2; i++) { r.Circle(3.2); Eq(Feeling.Dizzy, r.Face.Now, "again"); r.Away(); r.Wait(4.5); if (i == 0) False(r.Face.Now == Feeling.Grumpy, "twice is still play"); }
        Eq(Feeling.Grumpy, r.Face.Now, "three times: enough");
        r.At(120, 20); r.Wait(0.3); r.Shot("grumpy");
        r.Stroke(1.2); Eq(Feeling.Petted, r.Face.Now, "petted"); r.Away(); r.Wait(4); Eq(Feeling.Calm, r.Face.Now, "friends again");
        r.Circle(3.2); r.Away(); r.Wait(2.25); Eq(Feeling.Shake, r.Face.Now, "and forgiven: dizzy once more is only play");
    }

    [Scenario("the eyes keep still when asked: no antics with the pointer reaction off, with reduced motion or over a game, and a still face asks for hardly any frames")]
    public static void EyesKeepStill()
    {
        foreach (var (cfg, why) in new[] { (new Config { Style = "pill", EyesFollowCursor = false }, "reaction off"), (new Config { Style = "pill", ReduceMotion = true }, "reduced motion") })
        {
            using var r = new EyesRig(cfg);
            r.Stroke(1.2); False(r.Face.Now == Feeling.Petted, why + ": not petted");
            r.Away(); r.Wait(1); r.Circle(3.2); False(r.Face.Now == Feeling.Dizzy, why + ": not dizzy");
        }
        using var e = new EyesRig();
        e.Stroke(3); e.Away(); e.Wait(8);
        // left with its thoughts: the frames it asks for while nothing goes on
        int asked = 0; double next = 0;
        for (double t = 0; t < 30; t += 1 / 60.0)
        {
            e.Clock.Advance(1 / 60.0, e.Isl);
            if (e.Clock.Now < next && !e.Isl.NeedsContinuousFrames) continue;
            e.Off.Draw(c => e.Isl.Render(c)); asked++;
            next = e.Clock.Now + e.Isl.P.Idle.AmbientInterval(e.Isl);
        }
        True(asked < 30 * 60 * 0.3, $"at rest after the petting: {asked} frames in 30 s of 1800");
    }

    [Scenario("pressing the eyes squeezes them shut, a wink closes one eye, and every face is its own")]
    public static void EyesFaces()
    {
        using var r = new EyesRig();
        r.At(0, 2); var s = r.Isl.Shape;
        r.Isl.MouseDown(s.CX, s.CY + 2); r.Wait(0.2); r.Shot("pressed");
        Eq(1f, r.Face.Wearing.Squeeze, "held: squeezed shut");
        r.Isl.MouseUp(s.CX, s.CY + 2); r.Wait(0.5); Eq(0f, r.Face.Wearing.Squeeze, "let go"); Eq(Mode.Expanded, r.Isl.Mode, "and the click opens the island as ever");
        var all = Enum.GetValues<Feeling>().Where(f => f is not (Feeling.Look or Feeling.Dizzy)).ToList();
        Eq(all.Count, all.Select(Face.PoseOf).Distinct().Count(), "no two feelings share a face");
        foreach (var f in new[] { Feeling.Wink, Feeling.Grumpy, Feeling.Yawn, Feeling.Shake, Feeling.Curious, Feeling.Sad, Feeling.Happy, Feeling.Surprised })
        {
            using var e = new EyesRig(); e.Face.React(f, e.Clock.Now); e.Wait(0.28); e.Shot("is-" + f.ToString().ToLowerInvariant());
        }
    }
}
