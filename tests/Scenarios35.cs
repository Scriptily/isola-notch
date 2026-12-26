using Isola.App;
using Isola.Native;
using Isola.Services;
using Isola.Shell;

namespace Isola.Tests;

/// <summary>Screen capture: the region worked like ShareX's, the picture it makes, the text read out of it.</summary>
public static partial class Scenarios
{
    // two screens side by side, the second to the LEFT of the main one (negative coordinates, the case that breaks
    // code assuming the desktop starts at 0,0), and one window on the main screen
    static readonly RECT CapMain = new(0, 0, 1920, 1080), CapLeft = new(-1280, 0, 0, 1024), CapWin = new(200, 150, 1000, 750);
    static readonly RECT CapDesk = new(-1280, 0, 1920, 1080);

    static RegionEditor Editor() => new(CapDesk, new[] { CapMain, CapLeft }, p =>
        p.X >= CapWin.Left && p.X < CapWin.Right && p.Y >= CapWin.Top && p.Y < CapWin.Bottom ? CapWin
        : p.X < 0 ? CapLeft : CapMain);

    static string R(RECT? r) => r is RECT x ? $"{x.Left},{x.Top},{x.Right},{x.Bottom}" : "none";
    static string R(RECT x) => $"{x.Left},{x.Top},{x.Right},{x.Bottom}";

    static void Drag(RegionEditor e, int x0, int y0, int x1, int y1, bool shift = false)
    {
        e.Down(new POINT(x0, y0));
        e.MoveTo(new POINT((x0 + x1) / 2, (y0 + y1) / 2), shift);
        e.MoveTo(new POINT(x1, y1), shift);
        e.Up(new POINT(x1, y1));
    }

    [Scenario("capture: dragging draws a region; it stays until it's double-clicked, and only a double-click inside takes it")]
    public static void RegionDrawnThenDoubleClicked()
    {
        var e = Editor();
        Drag(e, 1100, 100, 1400, 300);
        Eq("1100,100,1401,301", R(e.Region), "the region spans both ends of the drag, inclusive");
        Eq(RegionEditor.Outcome.None, e.Result, "letting go doesn't capture: the region waits to be adjusted");
        e.DoubleClick(new POINT(1700, 900));
        Eq(RegionEditor.Outcome.None, e.Result, "a double-click outside the region does nothing");
        e.DoubleClick(new POINT(1200, 200));
        Eq(RegionEditor.Outcome.Capture, e.Result, "a double-click inside it captures");
        Eq("1100,100,1401,301", R(e.Captured), "exactly the region");
    }

    [Scenario("capture: a region is drawn from any corner, and Shift keeps it square")]
    public static void RegionAnyDirectionAndSquare()
    {
        var e = Editor();
        Drag(e, 1400, 300, 1100, 100);
        Eq("1100,100,1401,301", R(e.Region), "dragged up and to the left: the same region");
        e = Editor();
        Drag(e, 1100, 100, 1400, 200, shift: true);
        var r = e.Region.Value;
        Eq(r.Width, r.Height, "Shift: square, as wide as the longer side");
        Eq(301, r.Width, "300 across, inclusive");
    }

    [Scenario("capture: a click (no drag) takes the window under the pointer as the region, ready to adjust; the desktop gives its screen")]
    public static void RegionClickTakesWindow()
    {
        var e = Editor();
        Eq(R(CapMain), R(e.Highlight), "before anything (pointer at 0,0, on the main screen's desktop): that screen is outlined");
        e.MoveTo(new POINT(500, 400));
        Eq(R(CapWin), R(e.Highlight), "over the window: it's outlined");
        False(e.HighlightIsRegion, "only outlined, not a region yet");
        e.Down(new POINT(500, 400)); e.MoveTo(new POINT(502, 401)); e.Up(new POINT(502, 401));   // a shaky click stays a click
        Eq(R(CapWin), R(e.Region), "the click made the window the region");
        Eq(RegionEditor.Outcome.None, e.Result, "and waits, as ShareX does");
        e.DoubleClick(new POINT(502, 401));
        Eq(RegionEditor.Outcome.Capture, e.Result, "the second click of the double-click takes it");
        Eq(R(CapWin), R(e.Captured), "the window");

        e = Editor();
        e.Down(new POINT(-600, 500)); e.Up(new POINT(-600, 500));
        Eq(R(CapLeft), R(e.Region), "a click on the left screen's desktop: that whole screen");
    }

    [Scenario("capture: dragging inside a region moves it, never off the desktop; dragging an edge or corner resizes it")]
    public static void RegionMoveAndResize()
    {
        var e = Editor();
        Drag(e, 1100, 100, 1400, 300);
        Drag(e, 1250, 200, 1350, 250);
        Eq("1200,150,1501,351", R(e.Region), "moved by the drag, the same size");
        Drag(e, 1300, 250, 5000, 5000);
        Eq("1619,879,1920,1080", R(e.Region), "pushed past the corner: it stops at the desktop's edge, the same size");

        e = Editor();
        Drag(e, 1100, 100, 1400, 300);
        Drag(e, 1400, 300, 1600, 500);   // bottom-right corner
        Eq("1100,100,1601,501", R(e.Region), "the corner dragged: the region grows from it");
        Drag(e, 1100, 200, 1000, 200);   // left edge
        Eq("1000,100,1601,501", R(e.Region), "the left edge: only the width changes");
        Drag(e, 1300, 100, 1300, 600);   // top edge dragged past the bottom
        Eq("1000,500,1601,601", R(e.Region), "dragged past the opposite edge: it turns over instead of going negative");
    }

    [Scenario("capture: a tiny region keeps a middle to grab, so it can still be moved")]
    public static void TinyRegionStillMoves()
    {
        var e = Editor();
        Drag(e, 500, 500, 509, 509);
        Eq("500,500,510,510", R(e.Region), "a 10 x 10 region");
        Eq(0, e.EdgesAt(new POINT(505, 505)), "its middle is inside, not an edge");
        Drag(e, 505, 505, 605, 505);
        Eq("600,500,610,510", R(e.Region), "it moved whole");
    }

    [Scenario("capture: dragging outside a region throws it away and draws a new one")]
    public static void DragOutsideStartsOver()
    {
        var e = Editor();
        Drag(e, 1100, 100, 1400, 300);
        Drag(e, 1500, 600, 1700, 800);
        Eq("1500,600,1701,801", R(e.Region), "only the new region");
    }

    [Scenario("capture: right-click a region to clear it; right-click outside one (or with none) closes the overlay")]
    public static void RightClickClearsThenCancels()
    {
        var e = Editor();
        Drag(e, 1100, 100, 1400, 300);
        e.RightDown(new POINT(1200, 200));
        Eq("none", R(e.Region), "right-click on the region: cleared");
        Eq(RegionEditor.Outcome.None, e.Result, "and the overlay stays");
        e.RightDown(new POINT(1200, 200));
        Eq(RegionEditor.Outcome.Cancel, e.Result, "right-click with no region: closed");

        e = Editor();
        Drag(e, 1100, 100, 1400, 300);
        e.RightDown(new POINT(1700, 900));
        Eq(RegionEditor.Outcome.Cancel, e.Result, "right-click outside the region: closed at once");

        e = Editor();
        e.Down(new POINT(1100, 100)); e.MoveTo(new POINT(1300, 300));
        True(e.Creating, "mid-drag");
        e.RightDown(new POINT(1300, 300));
        Eq(RegionEditor.Outcome.None, e.Result, "right-click while drawing stops the drawing only");
        Eq("none", R(e.Region), "and leaves no region");
        e.Up(new POINT(1300, 300));
        Eq("none", R(e.Region), "letting go of the left button after that doesn't bring it back");
    }

    [Scenario("capture: keys: Enter takes the region (or what's under the pointer), Esc and Delete, arrows move and resize, Space and 1-9 take screens")]
    public static void RegionKeys()
    {
        var e = Editor();
        e.MoveTo(new POINT(500, 400));
        e.Key(0x0D, false, false, false);
        Eq(R(CapWin), R(e.Captured), "Enter with no region: the window under the pointer");

        e = Editor();
        Drag(e, 1100, 100, 1400, 300);
        e.Key(0x27, false, false, false);
        Eq("1101,100,1402,301", R(e.Region), "Right arrow: moved a pixel");
        e.Key(0x28, true, false, false);
        Eq("1101,110,1402,311", R(e.Region), "Shift+Down: ten pixels");
        e.Key(0x27, false, true, false);
        Eq("1101,110,1403,311", R(e.Region), "Ctrl+Right: wider from the bottom-right corner");
        e.Key(0x25, false, false, true);
        Eq("1100,110,1403,311", R(e.Region), "Alt+Left: wider from the top-left corner");
        e.Key(0x2E, false, false, false);
        Eq("none", R(e.Region), "Delete clears it");
        e.MoveTo(new POINT(50, 50));
        e.Key(0x25, false, false, false);
        Eq("49,50", e.WarpTo is POINT w ? $"{w.X},{w.Y}" : "none", "with no region an arrow moves the pointer, for pixel-exact work");
        e.Key(0x1B, false, false, false);
        Eq(RegionEditor.Outcome.Cancel, e.Result, "Esc closes");
        e.Key(0x0D, false, false, false);
        Eq(RegionEditor.Outcome.Cancel, e.Result, "nothing after it's closed changes that");

        e = Editor(); e.Key(0x20, false, false, false);
        Eq(R(CapDesk), R(e.Captured), "Space: every screen");
        e = Editor(); e.Key(0x32, false, false, false);
        Eq(R(CapLeft), R(e.Captured), "2: the second screen");
        e = Editor(); e.Key(0x39, false, false, false);
        Eq(RegionEditor.Outcome.None, e.Result, "9 with two screens: nothing");
        e = Editor(); e.MoveTo(new POINT(-10, 10)); e.Key(0xC0, false, false, false);
        Eq(R(CapLeft), R(e.Captured), "~: the screen under the pointer");
    }

    [Scenario("capture: the pointer and every region stay on the desktop, even dragged far off it")]
    public static void RegionClampedToDesktop()
    {
        var e = Editor();
        Drag(e, -1200, 900, -9000, 9000);
        Eq("-1280,900,-1199,1080", R(e.Region), "cut at the desktop's left and bottom edges");
        e.MoveTo(new POINT(99999, -99999));
        Eq("1919,0", $"{e.Cursor.X},{e.Cursor.Y}", "the pointer too");
    }

    static Shot Pattern(int x, int y, int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int k = (j * w + i) * 4;
                px[k] = (byte)(i * 7); px[k + 1] = (byte)(j * 11); px[k + 2] = (byte)((i + j) * 3); px[k + 3] = 255;
            }
        return new Shot(x, y, w, h, px);
    }

    [Scenario("capture: crops cut at the shot's edges, work at negative coordinates, and are null outside it")]
    public static void ShotCrops()
    {
        var s = Pattern(-100, -50, 40, 30);
        var c = s.Crop(-90, -45, 10, 5);
        Eq("-90,-45,10,5", $"{c.X},{c.Y},{c.W},{c.H}", "inside: as asked");
        Eq(s.At(-90, -45), c.At(-90, -45), "the same pixel at the same desktop point");
        Eq(s.At(-81, -41), c.At(-81, -41), "and the far corner");
        c = s.Crop(-70, -30, 100, 100);
        Eq("-70,-30,10,10", $"{c.X},{c.Y},{c.W},{c.H}", "hanging off the corner: cut to what's there");
        True(s.Crop(0, 0, 10, 10) == null, "entirely outside: null");
        Eq(((byte)0, (byte)0, (byte)0), s.At(500, 500), "a pixel outside reads black, not a crash");
    }

    [Scenario("capture: the PNG decodes back to the same pixels, at odd sizes and one pixel")]
    public static void PngRoundTrips()
    {
        Isola.Render.Gfx.InitImaging();
        foreach (var (w, h) in new[] { (1, 1), (3, 7), (37, 19), (256, 3) })
        {
            var s = Pattern(0, 0, w, h);
            var png = ScreenGrab.Png(s);
            var back = Isola.Render.Gfx.DecodeImage(png, f =>
            {
                using var conv = Isola.Render.Gfx.Wic.CreateFormatConverter();
                conv.Initialize(f, Vortice.WIC.PixelFormat.Format32bppBGRA, Vortice.WIC.BitmapDitherType.None, null, 0, Vortice.WIC.BitmapPaletteType.Custom);
                var sz = conv.Size;
                var px = new byte[sz.Width * sz.Height * 4];
                conv.CopyPixels((uint)(sz.Width * 4), px);
                return (sz.Width, sz.Height, px);
            });
            Eq($"{w}x{h}", $"{back.Width}x{back.Height}", "its size");
            True(back.px.AsSpan().SequenceEqual(s.Bgra), $"{w}x{h}: every pixel the same");
        }
    }

    [Scenario("capture: a thumbnail fits the size asked, keeps the shape, and averages what it covers")]
    public static void ThumbnailAverages()
    {
        var s = new Shot(0, 0, 4, 2, new byte[] { 0, 0, 0, 255, 200, 200, 200, 255, 10, 20, 30, 255, 10, 20, 30, 255,
                                                   0, 0, 0, 255, 200, 200, 200, 255, 10, 20, 30, 255, 10, 20, 30, 255 });
        var t = ScreenGrab.Thumbnail(s, 2);
        Eq("2x1", $"{t.W}x{t.H}", "half size, same shape");
        Eq(((byte)100, (byte)100, (byte)100), t.At(0, 0), "black and grey average to the middle");
        Eq(((byte)30, (byte)20, (byte)10), t.At(1, 0), "a flat patch keeps its color");
        var big = ScreenGrab.Thumbnail(Pattern(0, 0, 3000, 10), 240);
        Eq("240x1", $"{big.W}x{big.H}", "a long strip: never less than a pixel tall");
        var same = ScreenGrab.Thumbnail(Pattern(0, 0, 50, 40), 240);
        Eq("50x40", $"{same.W}x{same.H}", "already small: not enlarged");
    }

    [Scenario("capture: screenshots go in Isola's folder, named by time; two in the same second don't overwrite")]
    public static void ScreenshotNames()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-cap-" + Guid.NewGuid().ToString("N"));
        try
        {
            var t = new DateTime(2026, 3, 9, 14, 5, 7);
            var a = App.App.SaveScreenshot(new byte[] { 1 }, dir, t);
            var b = App.App.SaveScreenshot(new byte[] { 2 }, dir, t);
            var c = App.App.SaveScreenshot(new byte[] { 3 }, dir, t);
            Eq("Screenshot 2026-03-09 14-05-07.png", Path.GetFileName(a), "the first");
            Eq("Screenshot 2026-03-09 14-05-07 (2).png", Path.GetFileName(b), "the second in that second");
            Eq("Screenshot 2026-03-09 14-05-07 (3).png", Path.GetFileName(c), "the third");
            Eq((byte)1, File.ReadAllBytes(a)[0], "the first is untouched");
            var bad = App.App.SaveScreenshot(new byte[] { 1 }, Path.Combine(dir, "a\0b"), t);
            True(bad == null, "a folder that can't be written: null, not a crash");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("ocr: small pictures are enlarged before reading, never past what Windows' reader takes")]
    public static void OcrScales()
    {
        Eq(3, TextRecognition.Scale(300, 40), "one line of small text: 3x");
        Eq(2, TextRecognition.Scale(800, 300), "a paragraph: 2x");
        Eq(1, TextRecognition.Scale(1920, 1080), "a whole screen: as it is");
        True(TextRecognition.Scale(9000, 50) * 9000 <= (int)Windows.Media.Ocr.OcrEngine.MaxImageDimension, "a very long line: kept within the reader's limit");
        var src = new byte[] { 10, 20, 30, 255, 50, 60, 70, 255 };
        var big = TextRecognition.Enlarge(2, 1, src, 2);
        Eq(4 * 2 * 4, big.Length, "2x1 at 2x: 4x2");
        Eq((byte)10, big[0], "the first pixel keeps its color");
        Eq((byte)50, big[(1 * 4 + 3) * 4], "the last pixel keeps its color");
    }

    [Scenario("ocr: text drawn on screen is read back, line by line, and an empty picture reads as no text")]
    public static void OcrReadsText()
    {
        var (w, h, px) = RenderText(new[] { "Isola reads text", "Second line 42" }, 520, 120);
        var text = TextRecognition.TryReadAsync(w, h, px).GetAwaiter().GetResult();
        if (text == null) { Console.WriteLine("    (no text recognition language installed: skipped)"); return; }
        Eq(1, text.Split("\r\n").Length - 1, "with Windows' line break, which every text box understands");
        var lines = text.Split('\n');
        Eq(2, lines.Length, $"two lines (read: {text.Replace("\n", " | ")})");
        True(lines[0].Contains("Isola") && lines[0].Contains("reads"), "the first line: " + lines[0]);
        True(lines[1].Contains("42"), "the second line: " + lines[1]);

        var blank = new byte[200 * 80 * 4];
        for (int i = 3; i < blank.Length; i += 4) { blank[i - 3] = blank[i - 2] = blank[i - 1] = 255; blank[i] = 255; }
        Eq("", TextRecognition.TryReadAsync(200, 80, blank).GetAwaiter().GetResult(), "a blank picture: no text, not null");

        var tiny = RenderText(new[] { "tiny 7" }, 60, 14);
        var t2 = TextRecognition.TryReadAsync(tiny.w, tiny.h, tiny.px).GetAwaiter().GetResult();
        True(t2 != null, "a 60 x 14 crop doesn't throw (it's enlarged first)");
    }

    /// <summary>Black text on white, drawn by Direct2D off screen: what a capture of text looks like.</summary>
    static (int w, int h, byte[] px) RenderText(string[] lines, int w, int h)
    {
        Isola.Render.Gfx.Init(warp: true);
        var props = new Vortice.Direct2D1.BitmapProperties1(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96,
            Vortice.Direct2D1.BitmapOptions.Target);
        using var ctx = Isola.Render.Gfx.D2DDevice.CreateDeviceContext(Vortice.Direct2D1.DeviceContextOptions.None);
        using var target = ctx.CreateBitmap(new Vortice.Mathematics.SizeI(w, h), IntPtr.Zero, 0, props);
        ctx.Target = target;
        ctx.BeginDraw();
        ctx.Clear(new Vortice.Mathematics.Color4(1, 1, 1, 1));
        using var brush = ctx.CreateSolidColorBrush(new Vortice.Mathematics.Color4(0, 0, 0, 1));
        float size = h / (lines.Length * 1.6f);
        using var fmt = Isola.Render.Gfx.DWrite.CreateTextFormat("Segoe UI", size);
        for (int i = 0; i < lines.Length; i++)
            ctx.DrawText(lines[i], fmt, new Vortice.Mathematics.Rect(4, 2 + i * size * 1.5f, w - 8, size * 1.5f), brush);
        ctx.EndDraw();
        ctx.Target = null;
        using var cpu = ctx.CreateBitmap(new Vortice.Mathematics.SizeI(w, h), IntPtr.Zero, 0,
            new Vortice.Direct2D1.BitmapProperties1(props.PixelFormat, 96, 96, Vortice.Direct2D1.BitmapOptions.CannotDraw | Vortice.Direct2D1.BitmapOptions.CpuRead));
        cpu.CopyFromBitmap(target);
        var map = cpu.Map(Vortice.Direct2D1.MapOptions.Read);
        var px = new byte[w * h * 4];
        unsafe
        {
            for (int y = 0; y < h; y++)
                new ReadOnlySpan<byte>((byte*)map.Bits + y * map.Pitch, w * 4).CopyTo(px.AsSpan(y * w * 4));
        }
        cpu.Unmap();
        return (w, h, px);
    }
}
