using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;

namespace Isola.Tests;

/// <summary>The resting eyes: what they feel, and when they ask to be drawn.</summary>
public static partial class Scenarios
{
    static Feeling FeltAfter(Island.Island isl, Offscreen off, FakeClock clock, double t = 0.1)
    {
        for (double d = 0; d < t; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); _ = isl.NeedsContinuousFrames; off.Draw(c => isl.Render(c)); }
        return isl.P.Idle.Face.Now;
    }

    [Scenario("the eyes answer: glad when a download is done, sorry when it failed, tired on a low battery, curious about a pointer that stays, dizzy when it circles them, asleep when left alone; at rest they ask for hardly any frames")]
    public static void EyesFeel()
    {
        using var off = new Offscreen(900, 200);
        var (isl, host, clock) = NewIsland(new Config { Style = "pill" });
        clock.Wall = new DateTime(2026, 11, 14, 14, 0, 0);
        var face = isl.P.Idle.Face;
        Feeling After(double t = 0.1) => FeltAfter(isl, off, clock, t);
        void S(string n) => Shot(off, "eyes-" + n);
        After(1); S("calm");
        // the plain face is really a face: a fresh Pose with every number at zero drew it as two dots
        Eq(new Face.Pose(1, 1, 1, 1), Face.PoseOf(Feeling.Calm), "calm: both eyes open, full size");
        foreach (var (f, n) in new[] { (Feeling.Happy, "happy"), (Feeling.Surprised, "surprised"), (Feeling.Sad, "sad"), (Feeling.Dizzy, "dizzy") })
        {
            After(3); face.React(f, clock.Now); Eq(f, After(0.55), n); S(n); After(3); Eq(Feeling.Calm, face.Now, n + " passes");
        }
        // a finished download's notice goes: the eyes come back glad; a failed one: sorry
        foreach (var (a, want) in new[] { (Alerts.DownloadDone(new DownloadJob { Output = @"C:\x\a.mp4" }, null, null), Feeling.Happy), (Alerts.DownloadFailed(new DownloadJob { Error = "No connection" }, null), Feeling.Crying) })
        {
            isl.Alert(a); After(0.5); isl.EndTransient("test"); Eq(want, After(0.5), a.Title); After(3);
        }
        // a pointer beside it that stays
        host.Pointer = (450 + 60, 60, true); After(0.5); Eq(Feeling.Calm, face.Now, "just there"); After(1.3); Eq(Feeling.Curious, face.Now, "still there"); S("curious");
        // round and round
        for (double a = 0; a < Math.PI * 2 * 3.2; a += 0.25) { host.Pointer = ((float)(450 + 110 * Math.Cos(a)), (float)(17 + 110 * Math.Sin(a)), true); clock.Advance(1 / 60.0, isl); _ = isl.NeedsContinuousFrames; off.Draw(c => isl.Render(c)); if (face.Now == Feeling.Dizzy) break; }
        Eq(Feeling.Dizzy, face.Now, "circled three times");
        // alone: heavy lids, then asleep, woken by company
        host.Pointer = (450, 900, true); After(3);
        int drawn = 0; double from = clock.Now;
        for (int i = 0; i < 60 * 60; i++) { clock.Advance(1 / 60.0, isl); if (isl.NeedsContinuousFrames || isl.P.Idle.AmbientInterval(isl) <= 1 / 45.0 + 1e-6 || i % 60 == 0) { off.Draw(c => isl.Render(c)); drawn++; } }
        True(drawn < 60 * 60 * 0.3, $"a minute alone takes {drawn} frames of 3600");
        True(!face.Asleep, "still up after a minute"); 
        for (int i = 0; i < 40; i++) After(1);
        True(face.Asleep, "asleep after a minute and a half"); S("asleep");
        host.Pointer = (450 + 60, 60, true); Eq(Feeling.Happy, After(0.4), "woken, glad"); S("woken");
        // unlocked: glad to see you, and nothing over what's open
        After(3); isl.Welcome(); Eq(Feeling.Happy, After(0.2), "unlocked");
        // late
        host.Pointer = (450, 900, true); clock.Wall = new DateTime(2026, 11, 14, 23, 30, 0); After(3); Eq(Feeling.Tired, face.Now, "up late"); S("late");
    }
}
