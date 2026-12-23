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
            isl.GameOnScreen = isl.GameInFront = true; Step(0.6);
            Eq(null, isl.Glass, "no glass over a game");
            Eq(false, isl.GlassWanted, "Windows' backdrop let go over a game");
            True(A(off, (int)isl.Shape.CX, (int)(isl.Shape.Bottom - 40)) > 0.98f, "the body solid over a game");
            for (int i = 0; i < 5; i++) { isl.GameInFront = false; Step(0.4); Eq(false, isl.GlassWanted, "out of the game for a moment: not made and dropped each time"); isl.GameInFront = true; Step(0.3); }
            isl.GameInFront = false; Step(1.5);
            True(isl.GlassWanted && isl.Glass is { A: > 0.98f }, "out of the game, its window still showing: glass again");
            isl.GameInFront = true; Step(0.6); Eq(null, isl.Glass, "back in the game: solid");
            isl.GameOnScreen = isl.GameInFront = false; Step(1.5);
            True(isl.GlassWanted, "wanted again once the game is gone");

            // Windows' transparency effects off, or the energy saver: no blur to show, so no tint either
            effects = false; Step(0.6);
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

    [Scenario("Theme in Settings: a carousel of pictures, Aurora first, then Sea glass, Halo, Tinted, Graphite and Ink, the arrows only browse and grey out at the ends, a click on a card is what uses it, the ones peeking in at the sides too (slid to the middle); each picture is in the island style chosen; Sea glass dimmed and skipped while Windows' transparency effects or the energy saver keep it off, saying why; the glow's rows greyed out for Ink; found by searching \"blur\", \"transparent\" or \"theme\"")]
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
                var ux = rig.W.UxForTest;
                string theme() => rig.W.WorkForTest.Theme;
                True(ux.Find("theme:aurora") != null, "Aurora's card, chosen by default");
                float mid = ux.Find("theme:aurora").Box.CX;   // the one in use sits in the middle
                rig.ScrollShot(ux.Find("theme:aurora").Box.Y - 160, "settings-theme");
                Eq(null, ux.Find("theme:prev"), "at the first: Previous greyed out, taking no click");

                // the arrows only browse: the theme stays until a card is clicked
                var applied = (rig.Applies, rig.Previews);
                for (int i = 0; i < 2; i++) { ux.Find("theme:next").Click(); }
                rig.Frames(25);
                Eq("aurora", theme(), "two steps on: still Aurora");
                Eq(applied, (rig.Applies, rig.Previews), "and nothing applied or previewed while browsing");
                Near(mid, ux.Find("theme:halo").Box.CX, 1.5, "two quick clicks, two steps: Halo in the middle");
                rig.ScrollShot(ux.Find("theme:halo").Box.Y - 160, "settings-theme-browse");
                ux.Find("theme:halo").Click(); rig.Frames(20);
                Eq("halo", theme(), "a click on its card uses it");
                // one cut off at the side of the strip, only partly in view (a narrower window shows less of the ones
                // beside the middle): a click slides it in and uses it
                rig.Width = 840; rig.Frames(25);
                mid = ux.Find("theme:halo").Box.CX;
                var peek = SettingsWindow.Themes.Select(t => ux.Find("theme:" + t.value))
                    .FirstOrDefault(z => z != null && z.Box.W < 115 && Math.Abs(z.Box.CX - mid) > 100);
                True(peek != null, "a theme only partly in view takes a click");
                string peekId = peek.Id;
                peek.Click(); rig.Frames(25);
                Eq(peekId, "theme:" + theme(), "clicked: it's used");
                Near(mid, ux.Find(peekId).Box.CX, 1.5, "and slid to the middle");
                ux.Find("theme:halo").Click(); rig.Frames(25);
                Eq("halo", theme(), "and back the same way");
                rig.Width = 920; rig.Frames(25);
                mid = ux.Find("theme:halo").Box.CX;
                for (int i = 0; i < 8; i++) { if (ux.Find("theme:next") is { } nx) { nx.Click(); rig.Frames(2); } }
                rig.Frames(20);
                Eq(null, ux.Find("theme:next"), "at the last: Next greyed out");
                Near(mid, ux.Find("theme:ink").Box.CX, 1.5, "stopped at Ink, not round to the first");
                Eq("halo", theme(), "still Halo, after browsing to the end");
                True(ux.Find("theme:prev") != null, "Previous back once there's somewhere to go");
                ux.Find("theme:ink").Click(); rig.Frames(20);
                Eq("ink", theme(), "Ink used");
                for (int i = 0; i < 4; i++) { ux.Find("theme:prev").Click(); rig.Frames(2); }
                rig.Frames(20);
                ux.Find("theme:glass").Click(); rig.Frames(20);
                Eq("glass", theme(), "Sea glass used, for the notch too");
                rig.ScrollShot(ux.Find("theme:glass").Box.Y - 160, "settings-theme-glass");

                effects = false; rig.Frames(20);
                rig.ScrollShot(ux.Find("theme:prev").Box.Y - 160, "settings-theme-noglass");
                rig.W.WorkForTest.Theme = "aurora"; rig.Frames(20);
                Eq(null, ux.Find("theme:glass"), "transparency effects off: Sea glass's card takes no click");
                effects = true;

                // the pictures follow the island style: the notch's and the pill's are different pictures
                True(rig.W.ThemeShotForTest("notch", "halo") != null && rig.W.ThemeShotForTest("pill", "halo") != null, "a picture for each style, from inside the exe");
                foreach (var t in SettingsWindow.Themes) foreach (var st in new[] { "pill", "notch" })
                    True(rig.W.ThemeShotForTest(st, t.value) != null, $"{st}/{t.value}: its picture loads");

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
