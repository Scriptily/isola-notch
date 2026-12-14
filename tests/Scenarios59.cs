using System.Numerics;
using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    static readonly string[] Themes = { "aurora", "glass", "halo", "tinted", "graphite", "ink" };

    [Scenario("island themes: each draws its own body and light in the pill and the notch, Aurora as it always was, and the music bars in every one; Tinted fills the notch's ears too")]
    public static void IslandThemes()
    {
        string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
        string art = Environment.GetEnvironmentVariable("ISOLA_BOARD_ART");
        var seen = new Dictionary<string, (int r, int g, int b)>();
        var seenEar = new Dictionary<string, (int r, int g, int b)>();
        var seenMid = new Dictionary<string, (int r, int g, int b)>();
        var wasEffects = SeaGlass.Effects;
        foreach (string style in new[] { "pill", "notch" })
            foreach (string theme in Themes)
            {
                var (isl, _, clock) = NewIsland(new Config { Style = style, Theme = theme });
                if (theme == "glass") SeaGlass.Effects = () => true;
                var media = new FakeMedia(clock)
                {
                    Current = new MediaInfo
                    {
                        AppName = "Spotify", SessionId = "Spotify.exe", Title = "Slow Tide", Artist = "The Harbor Lights", Playing = true, Duration = 214, Position = 63,
                        Art = art is { Length: > 0 } && File.Exists(art) ? File.ReadAllBytes(art) : null,
                        Palette = new[] { Col.Hex(0xff5e78), Col.Hex(0xffaa3c), Col.Hex(0x5a50ff) },
                    }
                };
                using var off = new Offscreen(1000, 420);
                void Frame() => off.Draw(c =>
                {
                    // a dark wallpaper behind, as on most desks, so the edges and the body's own color show
                    using var bg = c.Linear(new Vector2(0, 0), new Vector2(1000, 420), (0, Col.Hex(0x0b1030)), (0.6f, Col.Hex(0x1a0b2e)), (1, Col.Hex(0x2a0a24)));
                    c.Fill(new Box(0, 0, 1000, 420), bg);
                    isl.Render(c);
                });
                void Step(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); Frame(); } }
                void Shot(string state) { if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, $"theme-{theme}-{style}-{state}.png")); }

                Step(1.2); Shot("1rest");
                // Ink has no glow at all, so nothing drifts in it to wake the island for frames nobody sees
                if (theme == "ink") True(isl.GlowNow < 0.001, $"Ink: no glow kept ({isl.GlowNow:0.000})");
                else True(isl.GlowNow > 0.1, $"{theme}: its glow ({isl.GlowNow:0.000})");
                seen[$"{style}/{theme}"] = off.Pixel(420, 10);   // inside the resting pill, clear of its eyes
                isl.Svc.Media = media; isl.ActivityChanged(); Step(1.5); Shot("2music");
                isl.Expand(isl.P.Dashboard.TabIndex("media")); Step(1.5); Shot("4open");
                isl.CloseToRest("board"); Step(1.0);
                isl.Showcase("alert:0"); Step(1.2); Shot("3notice");
                if (style == "notch")
                {
                    // the ears (the curves where the notch meets the screen's edge) carry the body's color like the rest
                    isl.DismissAlert(null); isl.CloseToRest("board"); Step(1.2);
                    seenEar[theme] = off.Pixel((int)isl.Shape.X - 2, 1);
                    seenMid[theme] = off.Pixel((int)isl.Shape.X + 30, 4);
                }
                SeaGlass.Effects = wasEffects;
            }
        // the body differs where it should: Graphite lifted off black, the others black at rest
        True(seen["pill/graphite"].r > seen["pill/ink"].r + 10, $"Graphite's body is lifted ({seen["pill/graphite"]} vs {seen["pill/ink"]})");
        True(seen["pill/ink"].r + seen["pill/ink"].g + seen["pill/ink"].b < 6, $"Ink's body is black ({seen["pill/ink"]})");
        foreach (var t in new[] { "tinted", "graphite" })
        {
            var (e, m) = (seenEar[t], seenMid[t]);
            True(Math.Abs(e.r - m.r) + Math.Abs(e.g - m.g) + Math.Abs(e.b - m.b) < 30 && e.r + e.g + e.b > 15, $"{t}: the notch's ears filled like its body (ear {e}, body {m})");
        }
    }

    [Scenario("over a game every theme holds still: no frames asked for by its light or its colors, Sea glass let go, and with transitions off changes land in one frame")]
    public static void ThemesOverGames()
    {
        var was = SeaGlass.Effects;
        SeaGlass.Effects = () => true;
        try
        {
            foreach (string theme in Themes)
                foreach (bool smooth in new[] { false, true })
                {
                    var (isl, host, clock) = NewIsland(new Config { Theme = theme, Glow = true, GlowColors = "ocean", AnimateOverGames = smooth });
                    isl.Svc.Media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Slow Tide", Playing = true, Palette = new[] { Col.Hex(0xff5e78), Col.Hex(0xffaa3c), Col.Hex(0x5a50ff) } } };
                    isl.ActivityChanged();
                    isl.Svc.Perf = new PerfService(new FakePerf());
                    isl.SetStrip(true, true, "Some Game");
                    using var off = new Offscreen(1000, 420);
                    for (int i = 0; i < 90; i++) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); }
                    Eq(null, isl.Glass, $"{theme}: no glass over the game");
                    Eq(false, isl.GlassWanted, $"{theme}: Windows' backdrop let go");
                    isl.Cfg.GlowColors = "sunset"; isl.UpdateGlowColors();
                    clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c));
                    clock.Advance(1 / 60.0, isl);
                    True(!isl.Step(1 / 60.0), $"{theme} (smooth {smooth}): nothing moving over the game ({isl.MovingWhat()})");
                    True(!isl.NeedsContinuousFrames, $"{theme} (smooth {smooth}): no frames asked for");
                }
        }
        finally { SeaGlass.Effects = was; }
    }
}

public static partial class Scenarios
{
    /// <summary>
    /// The theme previews Settings shows (assets/themes): each theme in each style, playing a song, drawn by the real
    /// renderer over an abstract wallpaper with a light window behind the island, so Sea glass shows what it frosts.
    /// Run with --theme-previews DIR after changing how a theme looks.
    /// </summary>
    internal static void MakeThemePreviews(string dir, string art)
    {
        Directory.CreateDirectory(dir);
        var wasEffects = SeaGlass.Effects;
        SeaGlass.Effects = () => true;
        const int X0 = 186, CW = 528, CH = 297;
        try
        {
            foreach (string style in new[] { "pill", "notch" })
                foreach (string theme in Themes)
                {
                    var (isl, _, clock) = NewIsland(new Config { Style = style, Theme = theme, GlowColors = "auto" });
                    isl.Svc.Media = new FakeMedia(clock)
                    {
                        Current = new MediaInfo
                        {
                            AppName = "Spotify", SessionId = "Spotify.exe", Title = "Slow Tide", Artist = "The Harbor Lights", Playing = true, Duration = 214, Position = 63,
                            Art = art != null && File.Exists(art) ? File.ReadAllBytes(art) : null,
                            Palette = new[] { Col.Hex(0xff5e78), Col.Hex(0xffaa3c), Col.Hex(0x5a50ff) },
                        }
                    };
                    // drawn as at 200% (twice the pixels, text and edges sharp), shown smaller in Settings
                    const int S = 2;
                    using var off = new Offscreen(1000, 420, S);
                    void Wallpaper(Canvas c)
                    {
                        using var bg = c.Linear(new Vector2(X0, 0), new Vector2(X0 + CW, CH), (0, Col.Hex(0x10183a)), (0.55f, Col.Hex(0x2a1548)), (1, Col.Hex(0x4a1838)));
                        c.Fill(new Box(0, 0, 1000, 420), bg);
                        foreach (var (x, y, rad, col) in new[] { (X0 + 60f, 230f, 200f, Col.Hex(0x2fd4c0)), (X0 + 470f, 30f, 180f, Col.Hex(0xff7a59)), (X0 + 280f, 310f, 220f, Col.Hex(0x7b5cff)) })
                        {
                            using var blob = c.Radial(new Vector2(x, y), rad, rad, (0, col.A(0.75f)), (1, col.A(0)));
                            c.Fill(new Box(x - rad, y - rad, 2 * rad, 2 * rad), blob);
                        }
                        // a light window behind the island's right side: what Sea glass frosts, and what the others cover
                        var win = new Box(X0 + 276, 34, 236, 280);
                        c.Fill(win, Col.Hex(0xf2f3f7), 12);
                        c.Fill(new Box(win.X, win.Y, win.W, 30), Col.Hex(0xe2e4ec), 12);
                        for (int i = 0; i < 6; i++) c.Fill(new Box(win.X + 18, win.Y + 48 + i * 22, (i % 3 == 2 ? 120 : 180), 9), Col.Hex(0xb9bdcc), 4.5f);
                        c.Fill(new Box(win.X + 18, win.Y + 190, 70, 26), Col.Hex(0x3a7bff), 8);
                    }
                    void Frame() => off.Draw(c =>
                    {
                        Wallpaper(c);
                        if (isl.Glass is { } g)
                        {
                            // what Windows does on the real screen: the wallpaper blurred, in the island's shape
                            using var shape = g.Notch ? Isola.Island.Island.NotchGeometry(g.Box, g.R) : Isola.Island.Island.PillGeometry(g.Box, g.R);
                            c.Push(shape, g.A); c.Blurred(22, () => Wallpaper(c)); c.Pop();
                        }
                        isl.Render(c);
                    });
                    for (double k = 0; k < 1.2; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); Frame(); }
                    isl.ActivityChanged();
                    for (double k = 0; k < 1.0; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); Frame(); }
                    // hovered: the song's card, where a theme's body, edge and light all show
                    isl.Showcase("peek");
                    for (double k = 0; k < 2.0; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); Frame(); }
                    var px = off.Pixels(CH * S);
                    var crop = new byte[CW * S * CH * S * 4];
                    for (int y = 0; y < CH * S; y++) Buffer.BlockCopy(px, (y * 1000 * S + X0 * S) * 4, crop, y * CW * S * 4, CW * S * 4);
                    for (int i = 3; i < crop.Length; i += 4) crop[i] = 255;
                    SaveJpeg(crop, CW * S, CH * S, Path.Combine(dir, $"{style}-{theme}.jpg"));
                }
        }
        finally { SeaGlass.Effects = wasEffects; }
    }

    static void SaveJpeg(byte[] bgra, int w, int h, string path)
    {
        Vortice.WIC.IWICBitmap bmp;
        unsafe { fixed (byte* p = bgra) bmp = Gfx.Wic.CreateBitmapFromMemory((uint)w, (uint)h, Vortice.WIC.PixelFormat.Format32bppBGR, (uint)(w * 4), (uint)bgra.Length, (nint)p); }
        using var _bmp = bmp;
        using var file = File.Create(path);
        using var stream = Gfx.Wic.CreateStream(file);
        using var enc = Gfx.Wic.CreateEncoder(Vortice.WIC.ContainerFormat.Jpeg, stream);
        using var frame = enc.CreateNewFrame(out var props);
        props.Set("ImageQuality", 0.94f);
        props.Set("JpegYCrCbSubsampling", (byte)3);   // 4:4:4: colored text and thin colored lines keep their color
        frame.Initialize(props);
        frame.WriteSource(bmp);
        frame.Commit();
        enc.Commit();
    }
}
