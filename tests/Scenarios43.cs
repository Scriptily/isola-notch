using Isola.App;
using Isola.Native;
using Isola.Render;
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
}
