using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    static float A(Offscreen o, int x, int y) => o.AlphaRow(y)[x] / 255f;

    [Scenario("Sea glass: the pill frosted, Windows' blur under it in the pill's exact shape and a tint over it; the notch stays black, and so does the pill over a game, without Windows' transparency effects, or when Windows can't give the glass")]
    public static void SeaGlassPill()
    {
        var was = SeaGlass.Effects;
        bool effects = true;
        SeaGlass.Effects = () => effects;
        try
        {
            string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
            var (isl, _, clock) = NewIsland(new Config { Style = "pill", Glass = true });
            using var off = new Offscreen(1000, 420);
            void Step(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
            isl.Expand(isl.P.Dashboard.TabIndex("notes")); Step(1.2);

            True(isl.Glass is { } g0, "on: glass under the pill");
            var g = isl.Glass.Value;
            Near(isl.Shape.X, g.Box.X, 0.01, "in the pill's own place"); Near(isl.Shape.W, g.Box.W, 0.01, "and size");
            Near(Math.Min(isl.Radius, isl.Shape.H / 2), g.R, 0.01, "with its corners");
            Near(1, g.A, 0.01, "fully there once the island is");
            // the body is a tint now: the island's middle lets ~45% through (the offscreen backdrop is clear, so the
            // body's own alpha is what's left of black)
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "seaglass.png"));
            float bodyA = A(off, (int)g.Box.CX, (int)(g.Box.Bottom - 40));
            True(bodyA < 0.7f && bodyA > 0.45f, $"the body a tint over the glass, not solid black ({bodyA:0.00})");

            // the notch: black, no glass
            isl.Cfg.Style = "notch"; isl.ApplyConfig(isl.Cfg); Step(1.5);
            Eq(null, isl.Glass, "the notch stays black");
            Near(1, A(off, (int)isl.Shape.CX, (int)(isl.Shape.Bottom - 40)), 0.02, "solid");
            isl.Cfg.Style = "pill"; isl.ApplyConfig(isl.Cfg); Step(1.5);
            True(isl.Glass != null, "back to the pill: glass again");

            // over a game: plain black
            isl.GameOnScreen = true; Step(0.2);
            Eq(null, isl.Glass, "no glass over a game");
            isl.GameOnScreen = false; Step(0.2);

            // Windows' transparency effects off (or the energy saver): no blur to show, so no tint either
            effects = false; Step(0.2);
            Eq(null, isl.Glass, "no glass without Windows' effects");
            True(A(off, (int)isl.Shape.CX, (int)(isl.Shape.Bottom - 40)) > 0.98f, "and the body solid again");
            effects = true; Step(0.2);
            True(isl.Glass != null, "effects back: glass back");

            // Windows couldn't give the glass: solid, for good
            isl.GlassUnavailable(); Step(0.2);
            Eq(null, isl.Glass, "glass unavailable: none asked for");
            True(A(off, (int)isl.Shape.CX, (int)(isl.Shape.Bottom - 40)) > 0.98f, "the body solid black, not a tint over the bare desktop");

            // off in Settings
            var (isl2, _, clock2) = NewIsland(new Config { Style = "pill" });
            clock2.Advance(0.5, isl2); off.Draw(c => isl2.Render(c));
            Eq(null, isl2.Glass, "off by default");
        }
        finally { SeaGlass.Effects = was; }
    }

    [Scenario("Sea glass in Settings sits under Island style: greyed out for the notch and while Windows' transparency effects are off, saying why; found by searching \"blur\" or \"transparent\"")]
    public static void SeaGlassSettings()
    {
        var was = SeaGlass.Effects;
        bool effects = true;
        SeaGlass.Effects = () => effects;
        try
        {
            using (var rig = new SettingsRig(new Hub(), new Config { Style = "notch" }))
            {
                rig.W.GoTo("Appearance"); rig.Frames(10);
                Eq(null, rig.W.UxForTest.Find("t:glass").Click, "notch: greyed out");
                rig.W.WorkForTest.Style = "pill"; rig.Frames(10);
                rig.W.UxForTest.Find("t:glass").Click(); rig.Frames(3);
                Eq(true, rig.W.WorkForTest.Glass, "pill: the switch turns it on");
                rig.ScrollShot(rig.W.UxForTest.Find("t:glass").Box.Y - 200, "settings-seaglass");
                effects = false; rig.Frames(10);
                Eq(null, rig.W.UxForTest.Find("t:glass").Click, "transparency effects off: greyed out");
                foreach (var q in new[] { "blur", "transparent", "frosted", "glass" })
                {
                    rig.W.TypeSearchForTest(q); rig.Frames(2);
                    True(rig.W.HitsForTest.Take(3).Contains("glass"), $"\"{q}\" finds it ({string.Join(", ", rig.W.HitsForTest.Take(3))})");
                }
            }
        }
        finally { SeaGlass.Effects = was; }
    }
}
