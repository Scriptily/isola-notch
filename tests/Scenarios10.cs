using System.Runtime.InteropServices;
using Isola.Island;
using Isola.Render;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using Box = Isola.Render.Box;

namespace Isola.Tests;

/// <summary>UI details from the design rules: click targets, icon swaps, faded scroll edges.</summary>
public static partial class Scenarios
{
    // An offscreen software target: draws exactly what a window would, and can be read back.
    internal sealed class Offscreen : IDisposable
    {
        public readonly ID2D1DeviceContext Ctx;
        public readonly ID2D1Bitmap1 Target;
        public readonly Canvas Canvas = new();
        readonly int w, h;
        public int PxW => w;
        /// <param name="scale">Pixels per DIP, as on a screen scaled that much (2: drawn as at 200%).</param>
        public Offscreen(int w, int h, float scale = 1)
        {
            if (Gfx.D2DDevice == null) Gfx.Init(true);
            this.w = w = (int)(w * scale); this.h = h = (int)(h * scale);
            Ctx = Gfx.D2DDevice.CreateDeviceContext(DeviceContextOptions.None);
            Target = Ctx.CreateBitmap(new SizeI(w, h), IntPtr.Zero, 0,
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96 * scale, 96 * scale, BitmapOptions.Target));
            Ctx.Target = Target;
            Ctx.Dpi = new Vortice.Mathematics.Size(96 * scale, 96 * scale);
        }
        public void Draw(Action<Canvas> draw)
        {
            Ctx.BeginDraw();
            Ctx.Clear(new Color4(0, 0, 0, 0));
            Canvas.Begin(Ctx);
            draw(Canvas);
            Ctx.EndDraw().CheckError();
        }
        /// <summary>Alpha (0..255) of each pixel down one column.</summary>
        public byte[] AlphaColumn(int x)
        {
            using var read = Ctx.CreateBitmap(new SizeI(w, h), IntPtr.Zero, 0,
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
            read.CopyFromBitmap(Target);
            var m = read.Map(MapOptions.Read);
            try { return Enumerable.Range(0, h).Select(y => Marshal.ReadByte(m.Bits, y * (int)m.Pitch + x * 4 + 3)).ToArray(); }
            finally { read.Unmap(); }
        }
        /// <summary>The frame as a PNG on black, for looking at (ISOLA_TEST_SHOTS).</summary>
        public void SavePng(string path)
        {
            using var read = Ctx.CreateBitmap(new SizeI(w, h), IntPtr.Zero, 0,
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
            read.CopyFromBitmap(Target);
            var m = read.Map(MapOptions.Read);
            var px = new byte[w * h * 4];
            try { for (int y = 0; y < h; y++) Marshal.Copy(m.Bits + y * (int)m.Pitch, px, y * w * 4, w * 4); }
            finally { read.Unmap(); }
            for (int i = 3; i < px.Length; i += 4) px[i] = 255;   // premultiplied over black is the color itself
            File.WriteAllBytes(path, Isola.Shell.ScreenGrab.Png(w, h, px));
        }
        /// <summary>Every pixel of the top <paramref name="rows"/> rows (BGRA, premultiplied), read in one copy.</summary>
        public byte[] Pixels(int rows)
        {
            using var read = Ctx.CreateBitmap(new SizeI(w, h), IntPtr.Zero, 0,
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
            read.CopyFromBitmap(Target);
            var m = read.Map(MapOptions.Read);
            try
            {
                var o = new byte[w * 4 * rows];
                for (int y = 0; y < rows; y++) Marshal.Copy(m.Bits + y * (int)m.Pitch, o, y * w * 4, w * 4);
                return o;
            }
            finally { read.Unmap(); }
        }
        /// <summary>One pixel's color (premultiplied, 0..255 each).</summary>
        /// <summary>How bright each pixel of a part of it is, row by row.</summary>
        public float[,] Luma(Box part)
        {
            using var read = Ctx.CreateBitmap(new SizeI(w, h), IntPtr.Zero, 0,
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
            read.CopyFromBitmap(Target);
            var m = read.Map(MapOptions.Read);
            try
            {
                var got = new float[(int)part.H, (int)part.W];
                for (int y = 0; y < got.GetLength(0); y++) for (int x = 0; x < got.GetLength(1); x++)
                { nint p = m.Bits + ((int)part.Y + y) * (int)m.Pitch + ((int)part.X + x) * 4; got[y, x] = (Marshal.ReadByte(p, 2) + Marshal.ReadByte(p, 1) + Marshal.ReadByte(p, 0)) / 3f; }
                return got;
            }
            finally { read.Unmap(); }
        }
        public (int r, int g, int b) Pixel(int x, int y)
        {
            using var read = Ctx.CreateBitmap(new SizeI(w, h), IntPtr.Zero, 0,
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
            read.CopyFromBitmap(Target);
            var m = read.Map(MapOptions.Read);
            try { nint p = m.Bits + y * (int)m.Pitch + x * 4; return (Marshal.ReadByte(p, 2), Marshal.ReadByte(p, 1), Marshal.ReadByte(p, 0)); }
            finally { read.Unmap(); }
        }
        /// <summary>Alpha (0..255) of each pixel along one row.</summary>
        public byte[] AlphaRow(int y)
        {
            using var read = Ctx.CreateBitmap(new SizeI(w, h), IntPtr.Zero, 0,
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
            read.CopyFromBitmap(Target);
            var m = read.Map(MapOptions.Read);
            try { return Enumerable.Range(0, w).Select(x => Marshal.ReadByte(m.Bits, y * (int)m.Pitch + x * 4 + 3)).ToArray(); }
            finally { read.Unmap(); }
        }
        /// <summary>The lines of text drawn: runs of rows with any ink in them.</summary>
        public int InkLines()
        {
            using var read = Ctx.CreateBitmap(new SizeI(w, h), IntPtr.Zero, 0,
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
            read.CopyFromBitmap(Target);
            var m = read.Map(MapOptions.Read);
            try
            {
                int lines = 0; bool inLine = false;
                for (int y = 0; y < h; y++)
                {
                    bool ink = Enumerable.Range(0, w).Any(x => Marshal.ReadByte(m.Bits, y * (int)m.Pitch + x * 4 + 3) > 60);
                    if (ink && !inLine) lines++;
                    inLine = ink;
                }
                return lines;
            }
            finally { read.Unmap(); }
        }
        public void Dispose() { Target.Dispose(); Ctx.Dispose(); }
    }

    [Scenario("a small round icon button can be clicked a few pixels outside its drawn circle; neighbors 36 apart never steal each other's clicks")]
    public static void IconButtonTargets()
    {
        using var off = new Offscreen(300, 100);
        var ux = new Ux();
        string hit = null;
        off.Draw(c =>
        {
            ux.BeginFrame(c);
            // the Home Assistant entity row's buttons: 28 px circles, 36 apart
            ux.IconButton("up", 100, 50, 28, Glyph.Up, () => hit = "up");
            ux.IconButton("down", 136, 50, 28, Glyph.Down, () => hit = "down");
            ux.EndFrame();
        });
        ux.Move(100, 50 + 16); ux.Down(100, 66); ux.Up(100, 66);
        Eq("up", hit, "16 px below the center of a 28 px button (outside the circle) still clicks it");
        hit = null; ux.Move(117, 50); ux.Down(117, 50); ux.Up(117, 50);
        Eq("up", hit, "just short of halfway goes to the nearer button");
        hit = null; ux.Move(119, 50); ux.Down(119, 50); ux.Up(119, 50);
        Eq("down", hit, "just past halfway goes to the other");
        True(Ux.MinHit >= 36, "targets at least 36 across");
    }

    [Scenario("an icon that changes crossfades through a blur instead of popping; with Reduce motion it changes at once")]
    public static void IconSwapBlurs()
    {
        using var off = new Offscreen(100, 100);
        var ux = new Ux();
        char glyph = Glyph.Play;
        void Frame() { off.Draw(c => { ux.BeginFrame(c); ux.IconButton("play", 50, 50, 44, glyph, () => { }); ux.EndFrame(); }); ux.Step(1 / 60.0); }
        Frame(); Frame();
        True(!ux.MovingKeys().Contains("swap:play"), "nothing moves while the icon stays the same");
        glyph = Glyph.Pause;
        Frame();
        True(ux.MovingKeys().Contains("swap:play"), "the change animates: " + ux.MovingKeys());
        for (int i = 0; i < 40; i++) Frame();
        True(!ux.MovingKeys().Contains("swap:play"), "and settles within the snappy spring's time");

        var calm = new Ux { ReduceMotion = true };
        void Calm() { off.Draw(c => { calm.BeginFrame(c); calm.IconButton("play", 50, 50, 44, glyph, () => { }); calm.EndFrame(); }); calm.Step(1 / 60.0); }
        Calm(); glyph = Glyph.Play; Calm();
        True(!calm.MovingKeys().Contains("swap:play"), "Reduce motion swaps it outright");
    }

    [Scenario("a scrolled list fades out at the edge with more to scroll toward, and stays solid at an edge that has nothing beyond it")]
    public static void ScrollEdgesFade()
    {
        using var off = new Offscreen(60, 200);
        void Fill(bool top, bool bottom) => off.Draw(c =>
        {
            c.FadeClip(new Box(0, 0, 60, 200), top, bottom);
            c.Fill(new Box(0, 0, 60, 200), Col.White);
            c.Unfade();
        });
        Fill(false, true);
        var a = off.AlphaColumn(30);
        True(a[100] > 250, "the middle is solid");
        True(a[0] > 250, "the top, with nothing above it, stays solid");
        True(a[198] < 40, $"the bottom fades out (alpha {a[198]})");
        Fill(true, false);
        a = off.AlphaColumn(30);
        True(a[1] < 40 && a[199] > 250, $"scrolled to the end: the top fades (alpha {a[1]}), the bottom doesn't");
        Fill(false, false);
        a = off.AlphaColumn(30);
        True(a[0] > 250 && a[199] > 250, "a list that fits fades nowhere");
    }
    [Scenario("a bug report's description asks for the steps to reproduce it, laid out as numbered lines in the field")]
    public static void BugHintAsksForSteps()
    {
        True(App.SettingsWindow.BugHint.Contains("Steps to reproduce"), "it names the steps");
        using var off = new Offscreen(520, 150);
        var tb = new TextBox { Multiline = true, Placeholder = App.SettingsWindow.BugHint };
        off.Draw(c => tb.Draw(c, new Box(0, 0, 520, 150), 13, false, 0, Col.White));
        int lines = off.InkLines();
        True(lines >= 5, $"what happened, the heading and three numbered steps, each on its own line ({lines} lines)");
    }
    [Scenario("About credits the author, and the name opens the project's GitHub page")]
    public static void AboutCreditsAuthor()
    {
        Eq("Scriptily", App.SettingsWindow.Author, "the name shown");
        Eq("https://github.com/Scriptily/isola-notch", App.SettingsWindow.RepoPage, "where it goes");
        Eq("https://github.com/sponsors/Scriptily?frequency=one-time&sponsor=Scriptily", App.SettingsWindow.SponsorPage, "Support Isola opens the GitHub Sponsors page, one-time first");
    }

    [Scenario("the song's progress fill and its pause dimming cover the whole shape: the notch's ears and the pill's rounded ends too")]
    public static void FillReachesTheEdges()
    {
        foreach (var style in new[] { "notch", "pill" })
        {
            var (isl, _, clock) = NewIsland(new App.Config { Style = style, Glow = false });
            var media = new FakeMedia(clock) { Current = new Services.MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Artist = "A band", Duration = 100, Position = 60, PositionStamp = clock.Now, Playing = true, Palette = new[] { Col.Hex(0x4f8cff) } } };
            isl.Svc.Media = media; media.LastPlayingAt = clock.Now; isl.ActivityChanged();
            using var off = new Offscreen(1000, 300);
            for (int i = 0; i < 60; i++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
            // paused: the pill dims under its pause sign
            media.Current.Position = media.Current.LivePosition(clock.Now); media.Current.PositionStamp = clock.Now; media.Current.Playing = false;
            media.LastPlayingAt = clock.Now; isl.ActivityChanged();
            for (int i = 0; i < 60; i++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
            var box = isl.Shape;
            // a spot on the shape's very edge (in the ear where the notch meets the screen's edge; at the pill's
            // rounded left end), and one well inside, both under the fill and the dimming: the same color
            var edge = style == "notch" ? off.Pixel((int)box.X - 2, (int)box.Y + 1) : off.Pixel((int)box.X + 3, (int)box.CY);
            var inside = off.Pixel((int)box.X + 14, (int)box.Bottom - 3);
            True(edge.b > 8, $"{style}: the edge is lit by the fill ({edge})");
            True(Math.Abs(edge.r - inside.r) + Math.Abs(edge.g - inside.g) + Math.Abs(edge.b - inside.b) <= 6, $"{style}: the edge {edge} matches the inside {inside}");
        }
    }

    [Scenario("the song's progress fill fades in from the left and feathers out at its head, with no hard edge")]
    public static void FillFeathersOut()
    {
        foreach (var style in new[] { "notch", "pill" })
        {
            var (isl, _, clock) = NewIsland(new App.Config { Style = style, Glow = false });
            var media = new FakeMedia(clock) { Current = new Services.MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Artist = "A band", Duration = 100, Position = 50, PositionStamp = clock.Now, Playing = true, Palette = new[] { Col.Hex(0x4f8cff) } } };
            isl.Svc.Media = media; media.LastPlayingAt = clock.Now; isl.ActivityChanged();
            using var off = new Offscreen(1000, 300);
            for (int i = 0; i < 60; i++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
            var box = isl.Shape;
            int y = (int)box.Bottom - 3;
            // along the lower edge, under no text: the biggest step from one pixel to the next, and how it ends
            int jump = 0, prev = -1, lit = 0, left = 0;
            // inside the rounded corners, so only the fill changes along the line
            int from = (int)(box.X + box.H / 2), to = (int)(box.Right - box.H / 2);
            for (int x = from; x < to; x++)
            {
                var (_, _, b) = off.Pixel(x, y);
                if (prev >= 0) jump = Math.Max(jump, Math.Abs(b - prev));
                prev = b; lit = Math.Max(lit, b);
                if (x == from) left = b;
            }
            True(lit > 30, $"{style}: the fill shows ({lit})");
            True(jump <= 3, $"{style}: no hard edge where it ends (largest step {jump})");
            True(left < lit - 6, $"{style}: fainter at the start ({left}) than near its head ({lit})");
        }
    }

    [Scenario("the song's pill under the strip hangs below the strip's glow, not over it")]
    public static void UnderPillBelowGlow()
    {
        var (isl, _, clock) = NewIsland(new App.Config { Style = "notch", Glow = true, GlowColors = "aurora" });
        isl.Svc.Perf = new Services.PerfService(new FakePerf());
        var media = new FakeMedia(clock) { Current = new Services.MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Duration = 200, Position = 20, PositionStamp = clock.Now, Playing = true } };
        isl.Svc.Media = media; media.LastPlayingAt = clock.Now; isl.ActivityChanged();
        isl.SetStrip(true, false, "");
        using var off = new Offscreen(1200, 300);
        float low = 0, step = 0; for (int i = 0; i < 180; i++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); if (i > 0) step = Math.Max(step, Math.Abs(isl.Lowest - low)); low = isl.Lowest; }
        Eq("media", isl.UnderKind, "the song under the strip");
        True(low > isl.Shape.Bottom + 15 && step < 12, $"what hangs under the island goes under the song too, sliding ({isl.Shape.Bottom:0}, {low:0}, by {step:0.0} at most)");
        var box = isl.Shape;
        // the glow's line along the strip's lower edge, where the song's pill hangs and beside it
        int Lum((int r, int g, int b) p) => p.r + p.g + p.b;
        int under = Lum(off.Pixel((int)box.CX, (int)box.Bottom - 1));
        int beside = Lum(off.Pixel((int)(box.X + box.W * 0.2f), (int)box.Bottom - 1));
        True(beside > 60, $"the glow's line shows beside the pill ({beside})");
        True(under > 60, $"and over the pill too ({under}); it was covered");
    }
}
