using System.Numerics;
using Isola.App;
using Isola.Native;
using Isola.Render;
using Isola.Shell;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using Monitor = Isola.Shell.Monitor;
using Tool = Isola.App.Annotations.Tool;

namespace Isola.Tests;

/// <summary>The capture overlay in a few states, over a grab of the main screen, drawn to PNGs and never shown.</summary>
static unsafe partial class CaptureShots
{
    [System.Runtime.InteropServices.LibraryImport("user32.dll")] private static partial int SetProcessDpiAwarenessContext(nint ctx);

    public static void Run(string dir)
    {
        SetProcessDpiAwarenessContext(-4);   // per-monitor, as Isola itself runs: the screen at its real size and scale
        Directory.CreateDirectory(dir);
        Gfx.Init(false);
        var m = new RealDisplays().Monitors().FirstOrDefault(x => x.Bounds.Left == 0 && x.Bounds.Top == 0) ?? new RealDisplays().Monitors()[0];
        var desk = ScreenGrab.Area(m.Bounds);
        int W = m.Bounds.Width, H = m.Bounds.Height, x0 = m.Bounds.Left, y0 = m.Bounds.Top;
        float k = m.Dpi / 96f;
        POINT P(float fx, float fy) => new(x0 + (int)(W * fx), y0 + (int)(H * fy));
        Vector2 V(float fx, float fy) => new(x0 + W * fx, y0 + H * fy);

        // 1: a screenshot, its area picked, drawn on
        var o = CaptureOverlay.ForTest(CaptureOverlay.Kind.Screenshot, m, desk, ScreenGrab.Windows());
        o.Editor.Down(P(0.22f, 0.24f)); o.Editor.MoveTo(P(0.5f, 0.5f)); o.Editor.MoveTo(P(0.74f, 0.72f)); o.Editor.Up(P(0.74f, 0.72f));
        var a = o.Marks;
        a.Current = Tool.Blur; a.Down(V(0.27f, 0.3f)); a.Move(V(0.42f, 0.36f), false); a.Up(); o.Blurred();
        a.Current = Tool.Rect; a.Color = Annotations.Palette[0]; a.Down(V(0.45f, 0.42f)); a.Move(V(0.68f, 0.6f), false); a.Up();
        a.Current = Tool.Arrow; a.Color = Annotations.Palette[2]; a.Down(V(0.3f, 0.62f)); a.Move(V(0.44f, 0.5f), false); a.Up();
        a.Current = Tool.Pen; a.Color = Annotations.Palette[3];
        a.Down(V(0.5f, 0.66f)); for (int i = 1; i <= 40; i++) a.Move(V(0.5f + i * 0.004f, 0.66f + 0.02f * MathF.Sin(i * 0.35f)), false); a.Up();
        a.Current = Tool.Text; a.Color = Annotations.Palette[5]; a.Down(V(0.47f, 0.62f)); foreach (var ch in "Look here") a.Char(ch, false); a.CommitText();
        a.Current = Tool.Pen;
        o.Editor.MoveTo(P(0.6f, 0.3f));
        Save(o, W, H, Path.Combine(dir, "1-screenshot-drawn.png"));

        // 2: a screenshot, nothing picked yet: the window under the pointer outlined, the loupe
        o = CaptureOverlay.ForTest(CaptureOverlay.Kind.Screenshot, m, desk, ScreenGrab.Windows());
        o.Editor.MoveTo(P(0.55f, 0.45f));
        Save(o, W, H, Path.Combine(dir, "2-screenshot-start.png"));

        // 3: reading text: an area waiting for its double-click
        o = CaptureOverlay.ForTest(CaptureOverlay.Kind.Text, m, desk, ScreenGrab.Windows());
        o.Editor.Down(P(0.3f, 0.3f)); o.Editor.MoveTo(P(0.6f, 0.5f)); o.Editor.Up(P(0.6f, 0.5f));
        o.Editor.MoveTo(P(0.45f, 0.4f));
        Save(o, W, H, Path.Combine(dir, "3-text.png"));

        // 4: picking a color
        o = CaptureOverlay.ForTest(CaptureOverlay.Kind.Color, m, desk, new());
        o.Editor.MoveTo(P(0.5f, 0.5f));
        Save(o, W, H, Path.Combine(dir, "4-color.png"));

        // 5: a video: an area picked, waiting for the double-click that starts it
        o = CaptureOverlay.ForTest(CaptureOverlay.Kind.Video, m, desk, ScreenGrab.Windows());
        o.Editor.Down(P(0.25f, 0.28f)); o.Editor.MoveTo(P(0.7f, 0.66f)); o.Editor.Up(P(0.7f, 0.66f));
        o.Editor.MoveTo(P(0.5f, 0.5f));
        Save(o, W, H, Path.Combine(dir, "5-video.png"));

        // 6: a GIF, nothing picked yet
        o = CaptureOverlay.ForTest(CaptureOverlay.Kind.Gif, m, desk, ScreenGrab.Windows());
        o.Editor.MoveTo(P(0.4f, 0.4f));
        Save(o, W, H, Path.Combine(dir, "6-gif.png"));

        // 9: editing what's drawn: a filled box, a filled ellipse, the soft blur, and a selected box with its handles
        o = CaptureOverlay.ForTest(CaptureOverlay.Kind.Screenshot, m, desk, ScreenGrab.Windows());
        o.Editor.Down(P(0.22f, 0.24f)); o.Editor.MoveTo(P(0.5f, 0.5f)); o.Editor.MoveTo(P(0.74f, 0.72f)); o.Editor.Up(P(0.74f, 0.72f));
        a = o.Marks;
        a.Current = Tool.Soften; a.Down(V(0.27f, 0.3f)); a.Move(V(0.42f, 0.38f), false); a.Up(); o.Blurred();
        a.FillShapes = true;
        a.Current = Tool.Rect; a.Color = Annotations.Palette[4]; a.Down(V(0.26f, 0.5f)); a.Move(V(0.36f, 0.62f), false); a.Up();
        a.Current = Tool.Ellipse; a.Color = Annotations.Palette[1]; a.Down(V(0.4f, 0.52f)); a.Move(V(0.47f, 0.64f), false); a.Up();
        a.FillShapes = false;
        a.Current = Tool.Rect; a.Color = Annotations.Palette[0]; a.Down(V(0.5f, 0.32f)); a.Move(V(0.7f, 0.56f), false); a.Up();
        a.Selected = a.Marks[^1];
        o.Editor.MoveTo(P(0.6f, 0.44f));
        Save(o, W, H, Path.Combine(dir, "9-editing.png"));

        // 10: a recording mode before FFmpeg is here: what's missing and the button that gets it, mid-download
        double got = 0.42;
        CaptureOverlay.Needs = k => CaptureOverlay.Records(k)
            ? new CaptureOverlay.Need("Recording needs FFmpeg",
                "Isola downloads its own copy once, about 100 MB from FFmpeg's builds on GitHub, and records only with that one. Screenshots, text and colors work without it.",
                "Download FFmpeg", () => { }, () => true, () => got, () => "Downloading FFmpeg")
            : null;
        o = CaptureOverlay.ForTest(CaptureOverlay.Kind.Video, m, desk, ScreenGrab.Windows());
        o.Editor.MoveTo(P(0.5f, 0.6f));
        Save(o, W, H, Path.Combine(dir, "10-needs-ffmpeg.png"));
        CaptureOverlay.Needs = k => CaptureOverlay.Records(k)
            ? new CaptureOverlay.Need("Recording needs FFmpeg",
                "Isola downloads its own copy once, about 100 MB from FFmpeg's builds on GitHub, and records only with that one. Screenshots, text and colors work without it.",
                "Download FFmpeg", () => { })
            : null;
        o = CaptureOverlay.ForTest(CaptureOverlay.Kind.Gif, m, desk, ScreenGrab.Windows());
        o.Editor.MoveTo(P(0.5f, 0.6f));
        Save(o, W, H, Path.Combine(dir, "11-needs-ffmpeg-start.png"));
        CaptureOverlay.Needs = null;

        // 7: the recording controls at this screen's scale, on a patch of the screen
        var (pw, ph) = RecordingControls.PillSize(k);
        var rc = RecordingControls.ForTest(m.Dpi, "Video", TimeSpan.FromSeconds(83));
        Save(ctx => { ctx.Clear(new Color4(0.16f, 0.17f, 0.2f, 1)); rc.Render(ctx); }, pw, ph, Path.Combine(dir, "7-controls.png"));
        var rcp = RecordingControls.ForTest(m.Dpi, "Video", TimeSpan.FromSeconds(83), paused: true);
        Save(ctx => { ctx.Clear(new Color4(0.16f, 0.17f, 0.2f, 1)); rcp.Render(ctx); }, pw, ph, Path.Combine(dir, "8-controls-paused.png"));
        Console.WriteLine($"screen {W}x{H} at {m.Dpi} dpi ({k:0.##}x)");
    }

    static void Save(CaptureOverlay o, int w, int h, string file) => Save(o.Render, w, h, file);

    static void Save(Action<ID2D1DeviceContext> draw, int w, int h, string file) => File.WriteAllBytes(file, ScreenGrab.Png(w, h, Pixels(draw, w, h, false)));

    /// <summary>What's drawn, as BGRA: opaque for a whole screen, or with its alpha kept (straight, not premultiplied)
    /// for something drawn over the screen in its own see-through window, like the recording's bar.</summary>
    static byte[] Pixels(Action<ID2D1DeviceContext> draw, int w, int h, bool alpha)
    {
        var pf = new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied);
        using var ctx = Gfx.D2DDevice.CreateDeviceContext(DeviceContextOptions.None);
        ctx.UnitMode = UnitMode.Pixels;
        using var target = ctx.CreateBitmap(new SizeI(w, h), IntPtr.Zero, 0, new BitmapProperties1(pf, 96, 96, BitmapOptions.Target));
        ctx.Target = target;
        ctx.BeginDraw(); draw(ctx); ctx.EndDraw();
        ctx.Target = null;
        using var cpu = ctx.CreateBitmap(new SizeI(w, h), IntPtr.Zero, 0, new BitmapProperties1(pf, 96, 96, BitmapOptions.CannotDraw | BitmapOptions.CpuRead));
        cpu.CopyFromBitmap(target);
        var map = cpu.Map(MapOptions.Read);
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++) new ReadOnlySpan<byte>((byte*)map.Bits + y * map.Pitch, w * 4).CopyTo(px.AsSpan(y * w * 4));
        cpu.Unmap();
        for (int i = 0; i < px.Length; i += 4)
        {
            if (!alpha) { px[i + 3] = 255; continue; }
            int a = px[i + 3];
            if (a is 0 or 255) continue;
            for (int c = 0; c < 3; c++) px[i + c] = (byte)Math.Min(255, px[i + c] * 255 / a);
        }
        return px;
    }
}
