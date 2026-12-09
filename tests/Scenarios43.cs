using Isola.App;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Vortice.WIC;

namespace Isola.Tests;

/// <summary>
/// The icon at small sizes: the tray and the title bars get the .ico's own picture for their size (drawn without
/// the glow, which bleeds into the letter there), never the big picture shrunk or a 16 px one stretched.
/// </summary>
public static partial class Scenarios
{
    static string RepoIco()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Isola.csproj"))) dir = dir.Parent;
        True(dir != null, "project folder above " + AppContext.BaseDirectory);
        return Path.Combine(dir.FullName, "assets", "island.ico");
    }

    static int PngWidth(byte[] png)
    {
        True(png.Length > 24 && png[0] == 0x89 && png[1] == (byte)'P', "a PNG");
        return (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
    }

    [Scenario("the title bar draws the .ico's own picture for its size (16 px at 100%, 28 at 175%), not the 256 px one shrunk, whose glow hid the letter")]
    public static void TitleBarIconPicksItsSize()
    {
        byte[] ico = File.ReadAllBytes(RepoIco());
        Eq(16, PngWidth(GlassCaption.IcoFrame(ico, 16)), "100%");
        Eq(20, PngWidth(GlassCaption.IcoFrame(ico, 20)), "125%");
        Eq(28, PngWidth(GlassCaption.IcoFrame(ico, 28)), "175%: the TV");
        Eq(32, PngWidth(GlassCaption.IcoFrame(ico, 30)), "between sizes: the next one up, scaled down");
        Eq(256, PngWidth(GlassCaption.IcoFrame(ico, 400)), "bigger than any: the biggest");
        byte[] notIco = { 1, 2, 3, 4, 5, 6, 7, 8 };
        True(ReferenceEquals(notIco, GlassCaption.IcoFrame(notIco, 16)), "anything else comes back as it was");
    }

    [Scenario("the tray icon is loaded at the size the screen's scale asks for (16 at 100%, 28 at 175%, 32 at 200%), not 16 stretched by Windows")]
    public static unsafe void TrayIconAtTheScreensSize()
    {
        foreach (var (dpi, want) in new[] { (96u, 16), (120u, 20), (168u, 28), (192u, 32) })
        {
            int size = Isola.App.App.TraySize(dpi);
            Eq(want, size, $"tray size at {dpi} dpi");
            nint h = Isola.App.App.TrayIcon(size, RepoIco());
            True(h != 0, $"icon loaded at {dpi} dpi");
            True(Win32.GetIconInfo(h, out var info), "icon info");
            BITMAP bm;
            Win32.GetObjectW(info.hbmColor, sizeof(BITMAP), &bm);
            Win32.DeleteObject(info.hbmColor); Win32.DeleteObject(info.hbmMask);
            Win32.DestroyIcon(h);
            Eq(want, bm.bmWidth, $"icon's own width at {dpi} dpi");
        }
    }

    [Scenario("the shipped icon drops the glow at 32 px and under (the letter stays clear in the tray), and keeps it from 36 up")]
    public static void SmallIconsHaveNoGlow()
    {
        byte[] ico = File.ReadAllBytes(RepoIco());
        // beside the letter, a little left of its middle: the glow's teal is there in the big picture, only the
        // dark tile in the small ones
        static (int r, int g, int b) Beside(byte[] png)
        {
            Gfx.InitImaging();
            var (c, w, h) = Gfx.DecodeImage(png, frame =>
            {
                var sz = frame.Size;
                using var conv = Gfx.Wic.CreateFormatConverter();
                conv.Initialize(frame, PixelFormat.Format32bppBGRA, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom);
                var buf = new byte[sz.Width * sz.Height * 4];
                conv.CopyPixels((uint)(sz.Width * 4), buf);
                return (buf, sz.Width, sz.Height);
            });
            int x = (int)(w * 0.38f), y = (int)(h * 0.52f), i = (y * w + x) * 4;
            return (c[i + 2], c[i + 1], c[i]);
        }
        foreach (int s in new[] { 16, 20, 24, 28, 32 })
        {
            var (r, g, b) = Beside(GlassCaption.IcoFrame(ico, s));
            True(r + g + b < 120, $"{s} px: dark tile beside the letter, no glow (got {r},{g},{b})");
        }
        foreach (int s in new[] { 36, 48, 256 })
        {
            var (r, g, b) = Beside(GlassCaption.IcoFrame(ico, s));
            True(g + b > 140, $"{s} px: the glow is there (got {r},{g},{b})");
        }
    }

    [Scenario("dragging the color wheel or a brightness, size or glow slider fast shows the island the value once a frame and applies (saves) the setting once, at the end: not on every mouse move")]
    public static void FastDragsApplyOnce()
    {
        using var rig = new SettingsRig(new Hub(), new Config { GlowColors = "custom" });
        var ux = rig.W.UxForTest;
        rig.W.GoTo("Appearance"); rig.Frames(10);
        Isola.Render.Box? Find(string id) => ux.Find(id)?.Box;
        for (int i = 0; i < 40 && (Find("glowsw:0") is not { } b0 || b0.Bottom > 640); i++) { rig.W.ScrollForTest(40 * (i + 1)); rig.Frames(8); }
        var sw = Find("glowsw:2").Value;
        ClickAt(rig, sw.CX, sw.CY); rig.Frames(20);
        Eq(2, rig.W.ColorOpenForTest, "the wheel is open");

        void Drag(string zone, Func<Isola.Render.Box, int, (float x, float y)> at, string what)
        {
            var z = Find(zone).Value;
            int applies = rig.Applies, previews = rig.Previews;
            var (x0, y0) = at(z, 0);
            ux.Move(x0, y0); ux.Down(x0, y0);
            // a quick hand: five mouse moves for every frame drawn
            for (int k = 1; k <= 60; k++) { var (x, y) = at(z, k); ux.Move(x, y); if (k % 5 == 0) rig.Frame(); }
            Eq(applies, rig.Applies, $"{what}: nothing applied or saved while it moves");
            True(rig.Previews - previews is > 0 and <= 12, $"{what}: the island shown it at most once a frame ({rig.Previews - previews} for 12 frames)");
            var (xe, ye) = at(z, 60);
            ux.Up(xe, ye); rig.Frames(3);
            Eq(applies + 1, rig.Applies, $"{what}: applied once when let go");
            Eq(rig.Cfg.GlowCustom[2], rig.Shown.GlowCustom[2], $"{what}: and what's applied is what was shown");
        }
        Drag("color:wheel", (b, k) => (b.CX + MathF.Cos(k * 0.2f) * b.W * 0.4f, b.CY + MathF.Sin(k * 0.2f) * b.H * 0.4f), "the wheel");
        Drag("color:value", (b, k) => (b.X + b.W * (k % 20) / 20f, b.CY), "the brightness");
        ClickAt(rig, 300, 40); rig.Frames(30);
        True(ux.Find("s:glow") != null, "the glow's strength slider is on the page");
        Drag("s:glow", (b, k) => (b.X + b.W * (k % 20) / 20f, b.CY), "the glow's strength");
    }

    [Scenario("the color code box while the wheel is used: a drag on the wheel or the brightness takes the box out of typing and it shows the new color; Esc in the box leaves the box (showing the color in use) and keeps the wheel open, a second Esc closes it")]
    public static void HexBoxFollowsTheWheel()
    {
        using var rig = new SettingsRig(new Hub(), new Config { GlowColors = "custom" });
        var ux = rig.W.UxForTest;
        rig.W.GoTo("Appearance"); rig.Frames(10);
        Isola.Render.Box? Find(string id) => ux.Find(id)?.Box;
        for (int i = 0; i < 40 && (Find("glowsw:0") is not { } b0 || b0.Bottom > 640); i++) { rig.W.ScrollForTest(40 * (i + 1)); rig.Frames(8); }
        var sw = Find("glowsw:0").Value;
        ClickAt(rig, sw.CX, sw.CY); rig.Frames(20);
        Eq(0, rig.W.ColorOpenForTest, "the wheel is open");

        void Type(string text)
        {
            var hb = Find("f:glowhex").Value;
            ClickAt(rig, hb.CX, hb.CY); rig.Frames(2);
            Eq("glowhex", rig.W.FocusForTest, "a click in the code box types in it");
            rig.W.SetFieldForTest("glowhex", text); rig.Frames(2);
        }

        Type("#00FF00");
        Eq("#00FF00", rig.Cfg.GlowCustom[0], "a typed color is taken");
        var w = Find("color:wheel").Value;
        ux.Move(w.CX, w.CY); ux.Down(w.CX, w.CY);
        for (int k = 1; k <= 6; k++) { ux.Move(w.CX - w.W * 0.06f * k, w.CY + 4); rig.Frame(); }
        Eq(null, rig.W.FocusForTest, "a drag on the wheel ends typing in the box");
        Eq(rig.Shown.GlowCustom[0], rig.W.FieldTextForTest("glowhex"), "and the box shows the wheel's color, not what was typed");
        True(rig.Shown.GlowCustom[0] != "#00FF00", "which is a new one");
        ux.Up(w.CX - w.W * 0.36f, w.CY + 4); rig.Frames(3);

        Type("#00FF00");
        var v = Find("color:value").Value;
        ux.Move(v.CX, v.CY); ux.Down(v.CX, v.CY); ux.Move(v.X + v.W * 0.3f, v.CY); rig.Frame();
        Eq(null, rig.W.FocusForTest, "so does a drag on the brightness");
        Eq(rig.Shown.GlowCustom[0], rig.W.FieldTextForTest("glowhex"), "and the box follows it too");
        ux.Up(v.X + v.W * 0.3f, v.CY); rig.Frames(3);

        string inUse = rig.Cfg.GlowCustom[0];
        Type("#12");
        rig.W.KeyForTest(0x1B); rig.Frames(3);
        Eq(0, rig.W.ColorOpenForTest, "Esc in the box keeps the wheel open");
        Eq(null, rig.W.FocusForTest, "it leaves the box");
        Eq(inUse, rig.W.FieldTextForTest("glowhex"), "which shows the color in use, not the half-typed code");
        Eq(inUse, rig.Cfg.GlowCustom[0], "and the color is unchanged");
        rig.W.KeyForTest(0x1B); rig.Frames(30);
        Eq(-1, rig.W.ColorOpenForTest, "a second Esc closes the wheel");
    }

    [Scenario("the island following a Settings drag's glow isn't taken for a spring stuck animating at rest: the watch (and its stack trace per frame request) waits until a second after the drag")]
    public static void PreviewIsntStuckAnimation()
    {
        True(Isola.App.App.AtRestForPerf(Isola.Island.Mode.Rest, 100, double.NegativeInfinity), "resting, nothing dragged: watched");
        False(Isola.App.App.AtRestForPerf(Isola.Island.Mode.Rest, 100, 99.9), "mid-drag: not");
        True(Isola.App.App.AtRestForPerf(Isola.Island.Mode.Rest, 101.5, 100), "a second after the drag: watched again");
        False(Isola.App.App.AtRestForPerf(Isola.Island.Mode.Expanded, 100, double.NegativeInfinity), "open isn't resting");
    }
}
