using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    static float A(Offscreen o, int x, int y) => o.AlphaRow(y)[x] / 255f;

    [Scenario("Sea glass theme: Windows' blur under the island in its exact shape (the pill's, or the notch's with its ears) and a tint over it; let go altogether over a game and without Windows' transparency effects or with the energy saver; solid when Windows can't give it")]
    public static void SeaGlassTheme()
    {
        var was = SeaGlass.Effects;
        bool effects = true;
        SeaGlass.Effects = () => effects;
        try
        {
            string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
            var (isl, _, clock) = NewIsland(new Config { Style = "pill", Theme = "glass" });
            using var off = new Offscreen(1000, 420);
            void Step(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
            isl.Expand(isl.P.Dashboard.TabIndex("notes")); Step(1.2);

            True(isl.Glass is { } g0, "on: glass under the pill");
            var g = isl.Glass.Value;
            Eq(false, g.Notch, "the pill's shape");
            Near(isl.Shape.X, g.Box.X, 0.01, "in the pill's own place"); Near(isl.Shape.W, g.Box.W, 0.01, "and size");
            Near(Math.Min(isl.Radius, isl.Shape.H / 2), g.R, 0.01, "with its corners");
            Near(1, g.A, 0.01, "fully there once the island is");
            // the body is a tint now: the island's middle lets ~45% through (the offscreen backdrop is clear, so the
            // body's own alpha is what's left of black)
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "seaglass.png"));
            float bodyA = A(off, (int)g.Box.CX, (int)(g.Box.Bottom - 40));
            True(bodyA < 0.7f && bodyA > 0.45f, $"the body a tint over the glass, not solid black ({bodyA:0.00})");

            // the notch: glass too, in the notch's shape, its ears tinted like the rest
            isl.Cfg.Style = "notch"; isl.ApplyConfig(isl.Cfg); Step(1.5);
            True(isl.Glass is { Notch: true }, "the notch: glass in the notch's shape");
            float notchA = A(off, (int)isl.Shape.CX, (int)(isl.Shape.Bottom - 40));
            True(notchA < 0.7f && notchA > 0.45f, $"its body a tint ({notchA:0.00})");
            float earA = A(off, (int)isl.Shape.X - 2, 1);
            True(earA < 0.7f && earA > 0.3f, $"and its ears the same tint, not solid ({earA:0.00})");
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "seaglass-notch.png"));
            isl.Cfg.Style = "pill"; isl.ApplyConfig(isl.Cfg); Step(1.5);
            True(isl.Glass is { Notch: false }, "back to the pill: the pill's shape again");

            // over a game: plain black, and the glass let go, not just hidden
            isl.GameOnScreen = true; Step(0.2);
            Eq(null, isl.Glass, "no glass over a game");
            Eq(false, isl.GlassWanted, "Windows' backdrop let go over a game");
            True(A(off, (int)isl.Shape.CX, (int)(isl.Shape.Bottom - 40)) > 0.98f, "the body solid over a game");
            isl.GameOnScreen = false; Step(0.2);
            True(isl.GlassWanted, "wanted again once the game is gone");

            // Windows' transparency effects off, or the energy saver: no blur to show, so no tint either
            effects = false; Step(0.2);
            Eq(null, isl.Glass, "no glass without Windows' effects");
            Eq(false, isl.GlassWanted, "and none kept");
            True(A(off, (int)isl.Shape.CX, (int)(isl.Shape.Bottom - 40)) > 0.98f, "the body solid again");
            effects = true; Step(0.2);
            True(isl.Glass != null, "effects back: glass back");

            // Windows couldn't give the glass: solid, for good
            isl.GlassUnavailable(); Step(0.2);
            Eq(null, isl.Glass, "glass unavailable: none asked for");
            True(A(off, (int)isl.Shape.CX, (int)(isl.Shape.Bottom - 40)) > 0.98f, "the body solid black, not a tint over the bare desktop");

            // any other theme: none
            foreach (var t in new[] { "aurora", "halo", "tinted", "graphite", "ink" })
            {
                var (isl2, _, clock2) = NewIsland(new Config { Style = "pill", Theme = t });
                clock2.Advance(0.5, isl2); off.Draw(c => isl2.Render(c));
                Eq(null, isl2.Glass, $"{t}: no glass");
                Eq(false, isl2.GlassWanted, $"{t}: none kept");
            }
            Eq("aurora", new Config().Theme, "Aurora by default");
            var odd = new Config { Theme = "neon" }; odd.Normalize();
            Eq("aurora", odd.Theme, "an unknown theme reads as Aurora");
        }
        finally { SeaGlass.Effects = was; }
    }

    [Scenario("Theme in Settings: one dropdown, Aurora first, then Sea glass, Halo, Tinted, Graphite and Ink; Sea glass greyed out while Windows' transparency effects or the energy saver keep it off, saying why; the glow's rows greyed out for Ink; found by searching \"blur\", \"transparent\" or \"theme\"")]
    public static void ThemeSettings()
    {
        var was = SeaGlass.Effects;
        bool effects = true;
        SeaGlass.Effects = () => effects;
        try
        {
            Eq("aurora,glass,halo,tinted,graphite,ink", string.Join(",", SettingsWindow.Themes.Select(t => t.value)), "the order");
            using (var rig = new SettingsRig(new Hub(), new Config { Style = "notch" }))
            {
                rig.W.GoTo("Appearance"); rig.Frames(10);
                rig.W.UxForTest.Find("ch:theme").Click(); rig.Frames(6);
                int glassRow = 1;
                True(rig.W.UxForTest.Find("choice:" + glassRow) != null, "Sea glass can be picked, for the notch too");
                rig.W.UxForTest.Find("choice:" + glassRow).Click(); rig.Frames(3);
                Eq("glass", rig.W.WorkForTest.Theme, "picked");
                rig.ScrollShot(rig.W.UxForTest.Find("ch:theme").Box.Y - 200, "settings-theme");

                effects = false; rig.Frames(6);
                rig.W.UxForTest.Find("ch:theme").Click(); rig.Frames(6);
                Eq(null, rig.W.UxForTest.Find("choice:" + glassRow), "transparency effects off: Sea glass can't be picked");
                True(rig.W.UxForTest.Find("choice:0") != null, "the others still can");
                rig.ScrollShot(rig.W.UxForTest.Find("ch:theme").Box.Y - 200, "settings-theme-noglass");
                rig.W.UxForTest.Find("choice:away").Click(); rig.Frames(3);
                effects = true;

                // Ink: the glow's rows greyed out; the waveform stays (Ink's bars are white)
                rig.W.WorkForTest.Theme = "ink"; rig.Frames(10);
                True(rig.W.UxForTest.Find("s:glow") is not { Drag: not null }, "Ink: the rim greyed out");
                rig.W.WorkForTest.Theme = "halo"; rig.Frames(10);
                True(rig.W.UxForTest.Find("s:glow") is { Drag: not null }, "Halo: the rim can be set");

                foreach (var q in new[] { "blur", "transparent", "frosted", "glass", "theme", "graphite" })
                {
                    rig.W.TypeSearchForTest(q); rig.Frames(2);
                    True(rig.W.HitsForTest.Take(3).Contains("theme"), $"\"{q}\" finds it ({string.Join(", ", rig.W.HitsForTest.Take(3))})");
                }
            }
        }
        finally { SeaGlass.Effects = was; }
    }
}
