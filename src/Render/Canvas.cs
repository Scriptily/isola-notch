using System.Text;
using System.Numerics;
using Isola.App;
using Vortice;
using Vortice.Direct2D1;
using Vortice.Direct2D1.Effects;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Vortice.WIC;
using FontStyle = Vortice.DirectWrite.FontStyle;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Render;

public enum HAlign { Left, Center, Right }
public enum VAlign { Top, Middle, Bottom }

/// <summary>A rectangle in DIPs with the small amount of geometry the views need.</summary>
public readonly record struct Box(float X, float Y, float W, float H)
{
    public float Right => X + W; public float Bottom => Y + H;
    public float CX => X + W / 2; public float CY => Y + H / 2;
    public bool Contains(float px, float py) => px >= X && px < X + W && py >= Y && py < Y + H;
    public Box Inset(float d) => new(X + d, Y + d, W - 2 * d, H - 2 * d);
    public Box Inset(float dx, float dy) => new(X + dx, Y + dy, W - 2 * dx, H - 2 * dy);
    public Box Offset(float dx, float dy) => new(X + dx, Y + dy, W, H);
    public Box Scale(float s) => new(CX - W * s / 2, CY - H * s / 2, W * s, H * s);
    public RawRectF Raw => new(X, Y, X + W, Y + H);
    /// <summary>Where it is once drawn through a transform (none that turns it).</summary>
    public Box Through(Matrix3x2 t) { var a = Vector2.Transform(new(X, Y), t); var b = Vector2.Transform(new(Right, Bottom), t); return new(a.X, a.Y, b.X - a.X, b.Y - a.Y); }
    public static Box Centered(float cx, float cy, float w, float h) => new(cx - w / 2, cy - h / 2, w, h);
    public static Box Lerp(Box a, Box b, float t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.W + (b.W - a.W) * t, a.H + (b.H - a.H) * t);
}

public static class Col
{
    public static Color4 Hex(uint rgb, float a = 1) => new(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a);
    public static Color4 A(this Color4 c, float a) => new(c.R, c.G, c.B, c.A * a);
    public static Color4 Mix(Color4 a, Color4 b, float t) => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);
    public static readonly Color4 White = new(1, 1, 1, 1), Black = new(0, 0, 0, 1), Clear = new(0, 0, 0, 0);
    public static Color4 Gray(float v, float a = 1) => new(v, v, v, a);

    /// <summary>Relative luminance (WCAG): how bright a color looks, 0 for black to 1 for white.</summary>
    /// <summary>The grey a color looks as light as (the same luminance), its opacity kept.</summary>
    public static Color4 Grey(Color4 c)
    {
        float L = Luma(c);
        float v = L <= 0.0031308f ? 12.92f * L : 1.055f * MathF.Pow(L, 1 / 2.4f) - 0.055f;
        return new(v, v, v, c.A);
    }

    /// <summary>The alert red (#FF453A) at any opacity: the one color Ink keeps.</summary>
    public static bool IsAlert(Color4 c) => c.R > 0.995f && Math.Abs(c.G - 0x45 / 255f) < 0.003f && Math.Abs(c.B - 0x3a / 255f) < 0.003f;

    public static float Luma(Color4 c)
    {
        static float Lin(float v) => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
        return 0.2126f * Lin(c.R) + 0.7152f * Lin(c.G) + 0.0722f * Lin(c.B);
    }

    /// <summary>
    /// The ink for text and icons on a solid fill: white on a dark one, and on a light one (a bright accent taken from
    /// a video or album art) a deep shade of the fill's own hue, as iOS does with the time over a bright wallpaper.
    /// Dark goes where it reads better than white; white is kept a little longer, as the island's own ink.
    /// </summary>
    public static Color4 InkOn(Color4 fill)
    {
        float L = Luma(fill);
        // contrast with white (1.05 / (L + 0.05)) against contrast with the dark ink (about (L + 0.05) / 0.06)
        return 1.05f / (L + 0.05f) >= (L + 0.05f) / 0.06f * 0.8f ? White : Mix(Black, new Color4(fill.R, fill.G, fill.B, 1), 0.16f);
    }

    /// <summary>The ink for a fill of <paramref name="fill"/> laid at <paramref name="alpha"/> over the black island.</summary>
    public static Color4 InkOn(Color4 fill, float alpha) => InkOn(Mix(Black, new Color4(fill.R, fill.G, fill.B, 1), Math.Clamp(alpha, 0, 1)));
    /// <summary>Lift dark colors so a glow taken from dark album art still reads on black.</summary>
    public static Color4 Vivid(Color4 c, float minLum = 0.45f, float sat = 1.25f)
    {
        float l = 0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B;
        float r = l + (c.R - l) * sat, g = l + (c.G - l) * sat, b = l + (c.B - l) * sat;
        float mx = MathF.Max(r, MathF.Max(g, b));
        if (mx < minLum && mx > 0.001f) { float k = minLum / mx; r *= k; g *= k; b *= k; }
        else if (mx <= 0.001f) { r = g = b = minLum; }
        return new(Math.Clamp(r, 0, 1), Math.Clamp(g, 0, 1), Math.Clamp(b, 0, 1), c.A);
    }

    /// <summary>
    /// A color made legible on the black island: its perceived (relative)
    /// luminance is raised to at least <paramref name="minLuma"/> by mixing
    /// toward white, keeping the hue. A navy from album art becomes a clear
    /// periwinkle instead of disappearing into the black.
    /// </summary>
    public static Color4 Legible(Color4 c, float minLuma = 0.32f)
    {
        c = Vivid(c, 0.5f, 1.1f);
        static float Lin(float v) => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
        float L = 0.2126f * Lin(c.R) + 0.7152f * Lin(c.G) + 0.0722f * Lin(c.B);
        if (L >= minLuma) return c;
        for (int i = 1; i <= 20; i++)
        {
            var m = Mix(c, new Color4(1, 1, 1, c.A), i / 20f);
            if (0.2126f * Lin(m.R) + 0.7152f * Lin(m.G) + 0.0722f * Lin(m.B) >= minLuma) return m;
        }
        return new Color4(1, 1, 1, c.A);
    }
}

/// <summary>
/// Thin immediate-mode layer over a Direct2D device context, working in DIPs.
/// Text formats and layouts are cached (creating a DirectWrite layout is the
/// one expensive thing views would otherwise do every frame), and one solid
/// brush is recolored per use instead of allocating brushes.
/// </summary>
public sealed class Canvas
{
    public ID2D1DeviceContext C { get; private set; }
    public int Frame { get; private set; }
    /// <summary>
    /// The frame a spinner or skeleton was last drawn on. Windows here draw
    /// only when something moves, so while a loader is on screen its window
    /// keeps animating (see Island.AmbientInterval, SettingsWindow.NextWake).
    /// </summary>
    public int LoaderFrame { get; set; } = -1;
    public bool LoaderDrawn => LoaderFrame == Frame;
    /// <summary>Titles too long for their room hold still, cut off with an ellipsis, instead of sliding (set per frame).</summary>
    public bool StillText { get; set; }
    /// <summary>A title slid this frame (<see cref="Marquee"/>): the window keeps drawing so it keeps moving.</summary>
    public bool MarqueeMoved => marqueeFrame == Frame;
    int marqueeFrame = -1;
    /// <summary>A title was mid-glide this frame: the window draws every frame until it rests (at 30 a second it stuttered).</summary>
    public bool MarqueeGliding => glideFrame == Frame;
    int glideFrame = -1;
    ID2D1SolidColorBrush brush;
    int brushGen;
    readonly Dictionary<string, IDWriteTextFormat> formats = new();
    readonly Dictionary<string, (IDWriteTextLayout layout, int used)> layouts = new();
    IDWriteInlineObject ellipsis; IDWriteTextFormat ellipsisFmt;
    // Effects are evaluated when Direct2D flushes, not when DrawImage is called,
    // so an instance cannot be re-pointed at new input within a frame: each use
    // takes its own from a per-frame pool (reset in Begin).
    readonly List<GaussianBlur>[] blurs = Enumerable.Range(0, 5).Select(_ => new List<GaussianBlur>()).ToArray();
    readonly List<Shadow>[] shadows = Enumerable.Range(0, 5).Select(_ => new List<Shadow>()).ToArray();
    readonly int[] blurUsed = new int[5], shadowUsed = new int[5]; int effectGen;   // per nesting depth = per device context
    readonly Stack<ID2D1Layer> layerPool = new();
    readonly Stack<(ID2D1Layer layer, bool pooled)> pushed = new();

    public const string TextFont = "Segoe UI Variable Text";
    public const string DisplayFont = "Segoe UI Variable Display";
    public const string SmallFont = "Segoe UI Variable Small";
    public const string IconFont = "Segoe Fluent Icons";

    /// <summary>
    /// The icon fonts, best first. Windows 10 has no Segoe Fluent Icons: the GitHub setup installs it there, but the
    /// Store version has no setup, so every icon came out blank. Segoe MDL2 Assets, which Windows 10 has, holds the same
    /// code points for every icon Isola draws.
    /// </summary>
    internal static string[] IconFonts = { IconFont, "Segoe MDL2 Assets" };
    static string iconFamily;
    static IDWriteFontCollection iconCollection;
    static int iconCollectionGen;
    static bool askedForFont;

    /// <summary>
    /// Isola's own copy of Segoe Fluent Icons, for a Windows that has none. The Store version can't add a font to
    /// Windows (what it writes there stays inside its package), so the copy is read from this file directly.
    /// </summary>
    internal static string PrivateIconFontFile;

    /// <summary>Called once when the font is missing and there's no copy yet: the app fetches one, then calls <see cref="ForgetIconFamily"/>.</summary>
    internal static Action IconFontMissing;

    /// <summary>The first of <see cref="IconFonts"/> this computer has (or Isola's own copy of the first), looked up once.</summary>
    internal static string IconFamily
    {
        get
        {
            if (iconFamily != null) return iconFamily;
            string pick = null;
            try
            {
                using var fonts = Gfx.DWrite.GetSystemFontCollection(false);
                pick = IconFonts.FirstOrDefault(f => fonts.FindFamilyName(f, out _));
            }
            catch (Exception ex) { Log.W("gfx", "couldn't list the fonts: " + ex.Message); }
            if (pick != IconFonts[0])
            {
                if (OwnIconFont() is { } own) { iconCollection = own; iconCollectionGen++; pick = IconFont; Log.I("gfx", $"icons drawn with Isola's own copy of {IconFont}"); }
                else
                {
                    pick ??= IconFonts[0];
                    Log.I("gfx", $"no {IconFont} on this computer: icons drawn with {pick}");
                    if (!askedForFont && IconFontMissing != null) { askedForFont = true; try { IconFontMissing(); } catch (Exception ex) { Log.W("gfx", "couldn't ask for the icon font: " + ex.Message); } }
                }
            }
            return iconFamily = pick;
        }
    }

    static IDWriteFontCollection OwnIconFont()
    {
        string file = PrivateIconFontFile;
        if (file == null || !File.Exists(file)) return null;
        try
        {
            using var f5 = Gfx.DWrite.QueryInterface<IDWriteFactory5>();
            using var builder = f5.CreateFontSetBuilder();
            using var font = f5.CreateFontFileReference(file, null);
            builder.AddFontFile(font);
            using var set = builder.CreateFontSet();
            var fonts = f5.CreateFontCollectionFromFontSet(set);
            if (fonts.FindFamilyName(IconFont, out _)) return fonts;
            fonts.Dispose();
            Log.W("gfx", $"{file} has no {IconFont} in it");
        }
        catch (Exception ex) { Log.W("gfx", "couldn't read Isola's copy of the icon font: " + ex.Message); }
        return null;
    }

    /// <summary>Look again: the copy arrived, or (tests) <see cref="IconFonts"/> changed. Not disposed: a format drawn elsewhere may hold it.</summary>
    internal static void ForgetIconFamily(bool askAgain = false)
    {
        iconFamily = null; iconCollection = null;
        if (askAgain) askedForFont = false;
    }

    /// <summary>Where the text cursor was drawn in this frame, in the window's DIPs; null when nothing is typed in.</summary>
    public Box? Caret;

    public void Begin(ID2D1DeviceContext ctx)
    {
        Frame++;
        moving.Clear(); scrolling.Clear();
        if (C != ctx || brushGen != Gfx.Generation)
        {
            brush?.Dispose(); DropEffects();
            foreach (var l in layerPool) l.Dispose(); layerPool.Clear();
            C = ctx; brushGen = Gfx.Generation;
            brush = C.CreateSolidColorBrush(new Color4(1, 1, 1, 1));
        }
        C.Transform = Matrix3x2.Identity; Caret = null;
        Array.Clear(blurUsed); Array.Clear(shadowUsed);
        if ((Frame & 255) == 0) TrimLayouts();
    }

    public ID2D1SolidColorBrush Brush(Color4 c) { brush.Color = Tone(c); return brush; }

    /// <summary>
    /// Ink: every color drawn becomes the grey of the same lightness (so text on it keeps its contrast, and ink that
    /// follows the fill still picks the same side), except the alert red, which still says something's wrong: a low
    /// battery, a muted microphone, a button that deletes. Pictures (album art, app icons, emoji) keep their colors.
    /// </summary>
    public bool Mono;

    internal Color4 Tone(Color4 c) => Mono && !Col.IsAlert(c) ? Col.Grey(c) : c;

    // ---- shapes ------------------------------------------------------------
    /// <summary>
    /// While set, shapes, text and icons wholly outside this box aren't drawn at all (a search result in Settings
    /// draws its whole section to show one row: the rest was most of its frame).
    /// </summary>
    public Box? Cull;
    bool Culled(float x, float y, float w, float h) => Cull is { } k && (x > k.Right || x + w < k.X || y > k.Bottom || y + h < k.Y);

    public void Fill(Box b, Color4 c, float radius = 0)
    {
        if (c.A <= 0.001f || b.W <= 0 || b.H <= 0 || Culled(b.X, b.Y, b.W, b.H)) return;
        if (radius <= 0) C.FillRectangle(b.Raw, Brush(c));
        else C.FillRoundedRectangle(new RoundedRectangle(b.Raw, radius, radius), Brush(c));
    }
    public void Fill(Box b, ID2D1Brush br, float radius = 0)
    {
        if (Culled(b.X, b.Y, b.W, b.H)) return;
        if (radius <= 0) C.FillRectangle(b.Raw, br);
        else C.FillRoundedRectangle(new RoundedRectangle(b.Raw, radius, radius), br);
    }
    public void Stroke(Box b, Color4 c, float radius, float width = 1)
    {
        if (c.A <= 0.001f || Culled(b.X - width, b.Y - width, b.W + 2 * width, b.H + 2 * width)) return;
        C.DrawRoundedRectangle(new RoundedRectangle(b.Raw, radius, radius), Brush(c), width);
    }
    public void Circle(float cx, float cy, float r, Color4 c)
    {
        if (c.A <= 0.001f || r <= 0 || Culled(cx - r, cy - r, 2 * r, 2 * r)) return;
        C.FillEllipse(new Ellipse(new Vector2(cx, cy), r, r), Brush(c));
    }
    public void Ellipse(float cx, float cy, float rx, float ry, Color4 c)
    {
        if (c.A <= 0.001f || rx <= 0 || ry <= 0) return;
        C.FillEllipse(new Ellipse(new Vector2(cx, cy), rx, ry), Brush(c));
    }
    public void Ring(float cx, float cy, float r, Color4 c, float width)
    {
        if (Culled(cx - r - width, cy - r - width, 2 * (r + width), 2 * (r + width))) return;
        C.DrawEllipse(new Ellipse(new Vector2(cx, cy), r, r), Brush(c), width);
    }
    public void Line(float x0, float y0, float x1, float y1, Color4 c, float width = 1, ID2D1StrokeStyle style = null) =>
        C.DrawLine(new Vector2(x0, y0), new Vector2(x1, y1), Brush(c), width, style);

    /// <summary>
    /// A check mark that draws itself: <paramref name="p"/> 0 is nothing, 1 the
    /// whole mark, traced from its short stroke into the long one (the same
    /// path as the hub's, a 24-unit box). Round caps, so the tip reads as a pen.
    /// </summary>
    public void DrawnCheck(float cx, float cy, float size, float p, Color4 c, float width)
    {
        p = Math.Clamp(p, 0, 1);
        if (p <= 0.001f || c.A <= 0.003f) return;
        float k = size / 24f;
        var a = new Vector2(cx + (6 - 12) * k, cy + (12.5f - 12) * k);
        var b = new Vector2(cx + (10 - 12) * k, cy + (16.5f - 12) * k);
        var e = new Vector2(cx + (18 - 12) * k, cy + (8 - 12) * k);
        float l1 = Vector2.Distance(a, b), l2 = Vector2.Distance(b, e), d = p * (l1 + l2);
        if (d <= l1) { Line(a.X, a.Y, a.X + (b.X - a.X) * d / l1, a.Y + (b.Y - a.Y) * d / l1, c, width, RoundCap); return; }
        Line(a.X, a.Y, b.X, b.Y, c, width, RoundCap);
        float t = (d - l1) / l2;
        Line(b.X, b.Y, b.X + (e.X - b.X) * t, b.Y + (e.Y - b.Y) * t, c, width, RoundCap);
    }

    /// <summary>Arc for progress rings, from angle a0 to a1 in radians (0 = up, clockwise).</summary>
    public void Arc(float cx, float cy, float r, float a0, float a1, Color4 c, float width)
    {
        if (Math.Abs(a1 - a0) < 0.001f) return;
        if (Math.Abs(a1 - a0) >= MathF.PI * 2 - 0.001f) { Ring(cx, cy, r, c, width); return; }
        using var g = Gfx.D2DFactory.CreatePathGeometry();
        using (var s = g.Open())
        {
            var p0 = new Vector2(cx + r * MathF.Sin(a0), cy - r * MathF.Cos(a0));
            var p1 = new Vector2(cx + r * MathF.Sin(a1), cy - r * MathF.Cos(a1));
            s.BeginFigure(p0, FigureBegin.Hollow);
            s.AddArc(new ArcSegment(p1, new Size(r, r), 0, a1 > a0 ? SweepDirection.Clockwise : SweepDirection.CounterClockwise,
                Math.Abs(a1 - a0) > MathF.PI ? ArcSize.Large : ArcSize.Small));
            s.EndFigure(FigureEnd.Open); s.Close();
        }
        C.DrawGeometry(g, Brush(c), width, RoundCap);
    }

    /// <summary>A filled triangle pointing right with softly rounded corners (a play sign), centered on cx, cy.</summary>
    public void PlayShape(float cx, float cy, float h, Color4 c)
    {
        float w = h * 0.9f, x0 = cx - w * 0.4f;
        using var g = Gfx.D2DFactory.CreatePathGeometry();
        using (var s = g.Open())
        {
            s.BeginFigure(new Vector2(x0, cy - h / 2), FigureBegin.Filled);
            s.AddLine(new Vector2(x0 + w, cy));
            s.AddLine(new Vector2(x0, cy + h / 2));
            s.EndFigure(FigureEnd.Closed); s.Close();
        }
        C.FillGeometry(g, Brush(c));
        C.DrawGeometry(g, Brush(c), h * 0.12f, RoundCap);   // rounds the corners a touch
    }

    /// <summary>A four-point sparkle h across, its sides curving in toward the middle, centered on cx, cy.</summary>
    public void SparkleShape(float cx, float cy, float h, Color4 c)
    {
        float r = h / 2, k = r * 0.16f;
        using var g = Gfx.D2DFactory.CreatePathGeometry();
        using (var s = g.Open())
        {
            Vector2 P(float x, float y) => new(cx + x, cy + y);
            s.BeginFigure(P(0, -r), FigureBegin.Filled);
            s.AddQuadraticBezier(new QuadraticBezierSegment { Point1 = P(k, -k), Point2 = P(r, 0) });
            s.AddQuadraticBezier(new QuadraticBezierSegment { Point1 = P(k, k), Point2 = P(0, r) });
            s.AddQuadraticBezier(new QuadraticBezierSegment { Point1 = P(-k, k), Point2 = P(-r, 0) });
            s.AddQuadraticBezier(new QuadraticBezierSegment { Point1 = P(-k, -k), Point2 = P(0, -r) });
            s.EndFigure(FigureEnd.Closed); s.Close();
        }
        C.FillGeometry(g, Brush(c));
    }

    /// <summary>A lightning bolt h tall, centered on cx, cy: the charging sign, drawn (the icon font's is a battery).</summary>
    public void BoltShape(float cx, float cy, float h, Color4 c)
    {
        using var g = Gfx.D2DFactory.CreatePathGeometry();
        using (var s = g.Open())
        {
            Vector2 P(float x, float y) => new(cx + x * h, cy + y * h);
            s.BeginFigure(P(0.12f, -0.5f), FigureBegin.Filled);
            s.AddLine(P(-0.28f, 0.07f)); s.AddLine(P(-0.02f, 0.07f)); s.AddLine(P(-0.12f, 0.5f));
            s.AddLine(P(0.28f, -0.07f)); s.AddLine(P(0.02f, -0.07f));
            s.EndFigure(FigureEnd.Closed); s.Close();
        }
        C.FillGeometry(g, Brush(c));
        C.DrawGeometry(g, Brush(c), h * 0.06f, RoundCap);
    }

    ID2D1StrokeStyle roundCap;
    public ID2D1StrokeStyle RoundCap => roundCap ??= Gfx.D2DFactory.CreateStrokeStyle(new StrokeStyleProperties
    { StartCap = CapStyle.Round, EndCap = CapStyle.Round, DashCap = CapStyle.Round, LineJoin = LineJoin.Round });

    /// <summary>
    /// An opaque left-to-right gradient, dithered: 8 bits a channel leave a dark gradient spread across hundreds of
    /// pixels only a few shades to step through, and Direct2D rounds each pixel to the nearest, so the steps show as
    /// bands. Worked out here instead, one value a device pixel across, with a little noise (-1 to +1 shade, most
    /// often near 0) added before the rounding, the steps dissolve into a grain too fine to see. Noise laid over
    /// the rounded gradient afterwards (as this first did) kept the steps under it. Stops blend in sRGB values, as
    /// Direct2D's own gradients do. Made again whenever the colors or stops change (every frame while the glow drifts:
    /// remade only ten times a second, it moved on two frames in three and held on the third, and looked jumpy), so
    /// it's kept small and refilled in place: as many texels across as the box has device pixels, rounded up to a
    /// power of two (each pixel still lands on a dithered value, and the island growing or shrinking seldom changes
    /// its size), a tile 32 rows tall repeating down at one texel a device pixel.
    /// </summary>
    /// <summary>
    /// The wash's picture, <paramref name="w"/> by <paramref name="h"/> (BGRA): the gradient worked out per texel in
    /// full precision with triangular noise added, then rounded to 8 bits, so down each column the shades average out
    /// to the gradient's true value between two 8-bit steps instead of all rounding to the same one (a band).
    /// </summary>
    internal static byte[] DitherPixels((float pos, Color4 c)[] stops, int w, int h, bool noiseOn = true, byte[] into = null)
    {
        var px = into != null && into.Length == w * h * 4 ? into : new byte[w * h * 4];
        if (ditherNoise == null || ditherNoise.Length < w * h)
        {
            var rnd = new Random(1234);
            ditherNoise = new float[w * h];
            for (int i = 0; i < ditherNoise.Length; i++) ditherNoise[i] = (float)(rnd.NextDouble() + rnd.NextDouble() - 1);   // triangular, -1 to 1
        }
        var noise = ditherNoise;
        for (int x = 0; x < w; x++)
        {
            var (r, g, bl) = GradientAt(stops, w == 1 ? 0 : x / (float)(w - 1));
            for (int y = 0; y < h; y++)
            {
                float n = noiseOn ? noise[y * w + x] : 0;
                int o = (y * w + x) * 4;
                px[o] = (byte)Math.Clamp((int)MathF.Round(bl + n), 0, 255);
                px[o + 1] = (byte)Math.Clamp((int)MathF.Round(g + n), 0, 255);
                px[o + 2] = (byte)Math.Clamp((int)MathF.Round(r + n), 0, 255);
                px[o + 3] = 255;
            }
        }
        return px;
    }

    /// <summary>The gradient's true color at <paramref name="f"/> (0 to 1), in 0 to 255 per channel, unrounded.</summary>
    internal static (float r, float g, float b) GradientAt((float pos, Color4 c)[] stops, float f)
    {
        int k = 0; while (k < stops.Length - 2 && f > stops[k + 1].pos) k++;
        var (p0, c0) = stops[k]; var (p1, c1) = stops[Math.Min(k + 1, stops.Length - 1)];
        float u = p1 > p0 ? Math.Clamp((f - p0) / (p1 - p0), 0, 1) : 0;
        return ((c0.R + (c1.R - c0.R) * u) * 255, (c0.G + (c1.G - c0.G) * u) * 255, (c0.B + (c1.B - c0.B) * u) * 255);
    }

    public void DitheredLinearX(Box box, params (float pos, Color4 c)[] stops)
    {
        float s = C.Dpi.Width / 96f;
        const int H = 32;
        int w = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Clamp((int)MathF.Ceiling(box.W * s), 256, 4096));
        var key = w + "|" + string.Join(";", stops.Select(st => $"{st.pos:0.####},{st.c.R:0.####},{st.c.G:0.####},{st.c.B:0.####}"));
        if (dither == null || ditherGen != Gfx.Generation || ditherKey != key)
        {
            ditherPx = DitherPixels(stops, w, H, true, ditherPx);
            if (dither != null && ditherGen == Gfx.Generation && ditherW == w)
                unsafe { fixed (byte* p = ditherPx) ditherBmp.CopyFromMemory((nint)p, (uint)(w * 4)); }   // refilled in place
            else
            {
                dither?.Dispose(); ditherBmp?.Dispose();
                ditherBmp = FromBgra(C, ditherPx, w, H);
                dither = C.CreateBitmapBrush(ditherBmp, new BitmapBrushProperties1 { ExtendModeX = ExtendMode.Clamp, ExtendModeY = ExtendMode.Wrap, InterpolationMode = InterpolationMode.NearestNeighbor });
                ditherW = w;
            }
            ditherGen = Gfx.Generation; ditherKey = key; DitherBuildsForTest++;
        }
        // across the box's width, and one texel a device pixel down
        dither.Transform = Matrix3x2.CreateScale(box.W / w, 1 / s) * Matrix3x2.CreateTranslation(box.X, box.Y);
        C.FillRectangle(box.Raw, dither);
    }
    ID2D1BitmapBrush1 dither; ID2D1Bitmap1 ditherBmp; int ditherGen = -1, ditherW; string ditherKey; byte[] ditherPx; static float[] ditherNoise;
    internal int DitherBuildsForTest;

    public ID2D1LinearGradientBrush Linear(Vector2 a, Vector2 b, params (float pos, Color4 c)[] stops) =>
        C.CreateLinearGradientBrush(new LinearGradientBrushProperties(a, b), Stops(stops));
    public ID2D1RadialGradientBrush Radial(Vector2 center, float rx, float ry, params (float pos, Color4 c)[] stops) =>
        C.CreateRadialGradientBrush(new RadialGradientBrushProperties(center, Vector2.Zero, rx, ry), Stops(stops));

    // A gradient stop collection is a small GPU texture, and the glow used to
    // make five of them per frame, fifteen frames a second, all with the same
    // colors (they hold still at rest; only the positions drift). Collections
    // are kept by their stops for the device's lifetime, capped so animated
    // alphas can't grow it without bound. Brushes stay per use: they're cheap.
    readonly Dictionary<string, ID2D1GradientStopCollection> stopCache = new();
    int stopGen = -1;
    readonly StringBuilder stopKey = new();

    ID2D1GradientStopCollection Stops((float pos, Color4 c)[] stops)
    {
        if (stopGen != Gfx.Generation || stopCache.Count >= 256) { foreach (var v in stopCache.Values) v.Dispose(); stopCache.Clear(); stopGen = Gfx.Generation; }
        stopKey.Clear();
        if (Mono) stopKey.Append("mono;");
        foreach (var (pos, c) in stops)
            stopKey.Append((int)(pos * 4096)).Append(',').Append((int)(c.R * 1024)).Append(',').Append((int)(c.G * 1024)).Append(',').Append((int)(c.B * 1024)).Append(',').Append((int)(c.A * 1024)).Append(';');
        string key = stopKey.ToString();
        if (stopCache.TryGetValue(key, out var col)) return col;
        var gs = new GradientStop[stops.Length];
        for (int i = 0; i < stops.Length; i++) gs[i] = new GradientStop { Position = stops[i].pos, Color = Tone(stops[i].c) };
        col = C.CreateGradientStopCollection(gs, Gamma.StandardRgb, ExtendMode.Clamp);
        stopCache[key] = col;
        return col;
    }

    // ---- layers ------------------------------------------------------------
    ID2D1Layer RentLayer() => layerPool.Count > 0 ? layerPool.Pop() : C.CreateLayer(null);

    /// <summary>Clip to a geometry and/or fade, until <see cref="Pop"/>.</summary>
    public void Push(ID2D1Geometry clip = null, float opacity = 1, ID2D1Brush opacityBrush = null)
    {
        if (clip == null && opacityBrush == null && (opacity >= 0.999f || RecordParts))
        {
            // only an opacity: nothing at all when it's full. Drawn in software, it's recorded and played back through
            // a layer only as big as what was drawn: a layer here covers the whole view, and Settings pushes one for
            // every greyed-out row and every chip's check mark, about a millisecond each there (the Notifications
            // page twice what the rest of it cost). A GPU fills such a layer in a fraction of that, and recording
            // costs it more than it saves, so there it stays a layer.
            var g = new Recorded();
            if (opacity < 0.999f && recDepth < 4) { StartRecording(g); g.Opacity = opacity; GroupsRecordedForTest++; }
            else if (opacity < 0.999f) g = null;   // too deep in recordings: a layer, as before
            if (g != null) { groups.Push(g); pushed.Push((null, false)); return; }
        }
        var l = RentLayer();
        var p = new LayerParameters1
        {
            ContentBounds = new RawRectF(-1e6f, -1e6f, 1e6f, 1e6f), GeometricMask = clip, MaskAntialiasMode = AntialiasMode.PerPrimitive,
            MaskTransform = Matrix3x2.Identity, Opacity = opacity, OpacityBrush = opacityBrush, LayerOptions = LayerOptions1.None,
        };
        C.PushLayer(p, l);
        pushed.Push((l, true));
    }
    public void Pop()
    {
        var (l, pooled) = pushed.Peek();
        if (l == null)
        {
            pushed.Pop();
            var g = groups.Pop();
            if (g.List != null) EndGroup(g);
            return;
        }
        C.PopLayer();
        pushed.Pop();
        if (pooled) layerPool.Push(l);
    }

    /// <summary>Plays a recorded opacity group back through a layer bounded to what it drew.</summary>
    void EndGroup(Recorded g)
    {
        StopRecording(g);
        var old = C.Transform;
        C.Transform = Matrix3x2.Identity;   // the recording already holds device-space drawing
        var bounds = C.GetImageLocalBounds(g.List);
        if (bounds.Right > bounds.Left && bounds.Bottom > bounds.Top)
        {
            // out to whole pixels and one more: a bound through a pixel clipped the soft edge of what was drawn
            float px = C.Dpi.Width / 96f, py = C.Dpi.Height / 96f;
            bounds = new RawRectF(MathF.Floor(bounds.Left * px - 1) / px, MathF.Floor(bounds.Top * py - 1) / py,
                MathF.Ceiling(bounds.Right * px + 1) / px, MathF.Ceiling(bounds.Bottom * py + 1) / py);
            var l = RentLayer();
            C.PushLayer(new LayerParameters1
            {
                ContentBounds = bounds, MaskAntialiasMode = AntialiasMode.PerPrimitive, MaskTransform = Matrix3x2.Identity,
                Opacity = g.Opacity, LayerOptions = LayerOptions1.None,
            }, l);
            C.DrawImage(g.List, InterpolationMode.NearestNeighbor, CompositeMode.SourceOver);
            C.PopLayer();
            layerPool.Push(l);
        }
        C.Transform = old;
        g.List.Dispose();
    }

    /// <summary>Drawing being recorded, to be played back when it's done (a fade's view, an opacity group).</summary>
    class Recorded
    {
        public ID2D1CommandList List;
        public ID2D1DeviceContext Main, Rec;
        public Stack<(ID2D1Layer, bool)> SavedPushed;
        public float Opacity = 1;
    }
    readonly Stack<Recorded> groups = new();
    /// <summary>Layers over the whole view for fades and opacity, as before (what the recorded way is checked against).</summary>
    internal static bool LayersAsBefore;
    /// <summary>Fades and opacity recorded and played back by parts: only when drawing in software (see <see cref="Push"/>).</summary>
    static bool RecordParts => !LayersAsBefore && (Gfx.Software || RecordOnGpuForTest);
    internal static bool RecordOnGpuForTest;
    internal int GroupsRecordedForTest;

    void StartRecording(Recorded r)
    {
        if (recGen != Gfx.Generation) { foreach (var r0 in recs) r0.Dispose(); recs.Clear(); recGen = Gfx.Generation; }
        while (recs.Count <= recDepth)
        {
            var nc = Gfx.D2DDevice.CreateDeviceContext(DeviceContextOptions.None);
            nc.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
            recs.Add(nc);
        }
        r.Rec = recs[recDepth++];
        r.List = C.CreateCommandList();
        r.Main = C;
        r.SavedPushed = new Stack<(ID2D1Layer, bool)>(pushed.Reverse());
        pushed.Clear();
        r.Rec.Target = r.List;
        r.Rec.Dpi = C.Dpi;
        r.Rec.UnitMode = C.UnitMode;
        r.Rec.BeginDraw();
        r.Rec.Transform = C.Transform;
        C = r.Rec;
    }

    void StopRecording(Recorded r)
    {
        while (pushed.Count > 0) Pop();   // anything left open inside it
        C = r.Main;
        recDepth--;
        foreach (var p in r.SavedPushed.Reverse()) pushed.Push(p);
        var res = r.Rec.EndDraw();
        if (res.Failure) Log.D("canvas", $"recording EndDraw 0x{res.Code:X8}");
        r.Rec.Target = null;
        r.List.Close();
    }
    public void ClipRect(Box b) => C.PushAxisAlignedClip(b.Raw, AntialiasMode.PerPrimitive);
    public void Unclip() => C.PopAxisAlignedClip();

    /// <summary>
    /// An open fade: the brush that fades its edges and, when it's being recorded (see <see cref="FadeClip"/>), the
    /// recording and what's needed to play it back.
    /// </summary>
    sealed class Fade : Recorded
    {
        public ID2D1LinearGradientBrush Brush;
        public Box View; public float Lead, Trail, Edge; public bool Across;
    }
    readonly Stack<Fade> fades = new();
    /// <summary>Fades drawn since this was last read (by recording, by a layer), for tests.</summary>
    internal int FadesRecordedForTest, FadesLayeredForTest;

    /// <summary>
    /// Clips to a scrolling view, fading the edges that have more to scroll
    /// toward, until <see cref="Unfade"/>. A hard clip sliced rows and tiles
    /// off mid-line, which read as broken rather than as "there's more".
    /// </summary>
    public void FadeClip(Box view, bool top, bool bottom, float edge = 18) => FadeClip(view, top ? 1f : 0f, bottom ? 1f : 0f, edge);

    /// <summary>How faded the top and bottom edges are, 0 (sharp) to 1.</summary>
    public void FadeClip(Box view, float top, float bottom, float edge = 18)
    {
        C.PushAxisAlignedClip(view.Raw, AntialiasMode.PerPrimitive);
        top = Math.Clamp(top, 0, 1); bottom = Math.Clamp(bottom, 0, 1);
        if ((top <= 0.001f && bottom <= 0.001f) || view.H < 4 * edge) { fades.Push(null); return; }
        float t = edge / view.H;
        var brush = Linear(new Vector2(view.X, view.Y), new Vector2(view.X, view.Bottom),
            (0, Col.Black.A(1 - top)), (t, Col.Black), (1 - t, Col.Black), (1, Col.Black.A(1 - bottom)));
        BeginFade(new Fade { Brush = brush, View = view, Lead = top, Trail = bottom, Edge = edge });
    }

    /// <summary>
    /// Starts a fade. A layer with the fading brush over the whole view drew everything in it twice (into the layer,
    /// then through the brush): with software drawing (no GPU) about 2 ms a frame for Settings' page, most of what it
    /// cost. So the view is recorded instead, and <see cref="Unfade"/> plays it back plainly where nothing fades and
    /// through a layer only over the faded edges. Too deep in recordings already, it's the layer as before.
    /// </summary>
    void BeginFade(Fade f)
    {
        if (!RecordParts || recDepth >= 4)
        {
            Push(null, 1, f.Brush);   // the layer reads the brush until it's popped
            FadesLayeredForTest++;
            fades.Push(f);
            return;
        }
        StartRecording(f);
        FadesRecordedForTest++;
        fades.Push(f);
    }

    /// <summary>
    /// Ends a recorded fade: the middle, where nothing fades, played back as it is; each faded edge through the brush.
    /// The parts meet on whole pixels (aliased clips, inside the view's own soft one), so no row is drawn twice or
    /// missed where they meet.
    /// </summary>
    void EndRecordedFade(Fade f)
    {
        StopRecording(f);

        // the edges in device pixels, rounded, so the parts share their borders exactly
        var m = C.Transform;
        float sx = C.Dpi.Width / 96f, sy = C.Dpi.Height / 96f;
        Box v = f.View;
        float lead = f.Lead > 0.001f ? f.Edge : 0, trail = f.Trail > 0.001f ? f.Edge : 0;
        float a0 = f.Across ? v.X : v.Y, a1 = f.Across ? v.Right : v.Bottom;
        // where the faded edges end, snapped to device pixels along the fade, back in this transform's units
        float scale = f.Across ? m.M11 * sx : m.M22 * sy, offset = f.Across ? m.M31 * sx : m.M32 * sy;
        float Snap(float u) => scale == 0 ? u : (MathF.Round(u * scale + offset) - offset) / scale;
        float cut0 = Snap(a0 + lead), cut1 = Snap(a1 - trail);
        float far = 1e5f;   // the view's own clip, already pushed, bounds every part
        Box Part(float p0, float p1) => f.Across ? new Box(p0, v.Y - far, p1 - p0, 2 * far) : new Box(v.X - far, p0, 2 * far, p1 - p0);
        void Play()
        {
            var old = C.Transform;
            C.Transform = Matrix3x2.Identity;   // the recording already holds device-space drawing
            C.DrawImage(f.List, InterpolationMode.NearestNeighbor, CompositeMode.SourceOver);
            C.Transform = old;
        }
        void Through(Box part, bool faded)
        {
            if (part.W <= 0 || part.H <= 0) return;
            C.PushAxisAlignedClip(part.Raw, AntialiasMode.Aliased);
            if (faded) Push(null, 1, f.Brush);
            Play();
            if (faded) Pop();
            C.PopAxisAlignedClip();
        }
        if (lead > 0) Through(Part(a0 - far, cut0), true);
        Through(Part(lead > 0 ? cut0 : a0 - far, trail > 0 ? cut1 : a1 + far), false);
        if (trail > 0) Through(Part(cut1, a1 + far), true);
        f.List.Dispose();
    }

    /// <summary>
    /// A scrolling list's clip: each edge fades in as you scroll away from that end, over the first 1.5 fade
    /// heights, and eases out as you arrive back. It switched on in one frame, the moment the list moved.
    /// </summary>
    public void FadeScroll(Box view, float scroll, float maxScroll, float edge = 18)
    {
        var (top, bottom) = ScrollFade(scroll, maxScroll, edge);
        FadeClip(view, top, bottom, edge);
        scrolling.Push((view, fades.Count));
    }
    // (a list can be in a page that scrolls itself: when the list ends, what follows is the page's again)
    readonly Stack<(Box view, int depth)> scrolling = new();
    /// <summary>The scrolling list being drawn into, if any: what's added now moves with it, even scrolled out of its box.</summary>
    public Box? Scrolling => scrolling.TryPeek(out var s) ? s.view : null;

    /// <summary>How faded a list's top and bottom are, scrolled <paramref name="scroll"/> of <paramref name="maxScroll"/>.</summary>
    public static (float top, float bottom) ScrollFade(float scroll, float maxScroll, float edge = 18)
    {
        float ramp = edge * 1.5f;
        return (Math.Clamp(scroll / ramp, 0, 1), Math.Clamp((maxScroll - scroll) / ramp, 0, 1));
    }

    /// <summary>
    /// Like <see cref="FadeClip"/>, across: how faded the left and right edges are, 0 (sharp) to 1. Text that
    /// runs on past an edge fades out there instead of being sliced off.
    /// </summary>
    public void FadeClipX(Box view, float left, float right, float edge = 16)
    {
        C.PushAxisAlignedClip(view.Raw, AntialiasMode.PerPrimitive);
        left = Math.Clamp(left, 0, 1); right = Math.Clamp(right, 0, 1);
        if ((left <= 0.001f && right <= 0.001f) || view.W < 3 * edge) { fades.Push(null); return; }
        float t = edge / view.W;
        var brush = Linear(new Vector2(view.X, view.Y), new Vector2(view.Right, view.Y),
            (0, Col.Black.A(1 - left)), (t, Col.Black), (1 - t, Col.Black), (1, Col.Black.A(1 - right)));
        BeginFade(new Fade { Brush = brush, View = view, Lead = left, Trail = right, Edge = edge, Across = true });
    }

    readonly Dictionary<string, double> marqueeStart = new();
    /// <summary>The wait at the start before a long title slides, and at its end before it slides back, in seconds.</summary>
    public const double MarqueeHoldStart = 2.2, MarqueeHoldEnd = 1.6;
    /// <summary>How fast it slides, DIPs a second: slow enough to read along.</summary>
    public const float MarqueeSpeed = 28;

    /// <summary>
    /// How far a title that's <paramref name="over"/> DIPs too long has slid, <paramref name="t"/> seconds after
    /// it appeared: it rests at the start, eases along to the end, rests, and eases back, over and over.
    /// </summary>
    public static float MarqueeOffset(float over, double t)
    {
        if (over <= 0) return 0;
        double glide = Math.Max(1.2, over / MarqueeSpeed), cycle = MarqueeHoldStart + glide + MarqueeHoldEnd + glide;
        t %= cycle;
        static double Ease(double x) => x < 0.5 ? 2 * x * x : 1 - Math.Pow(-2 * x + 2, 2) / 2;   // slow in, slow out
        double p = t < MarqueeHoldStart ? 0
            : t < MarqueeHoldStart + glide ? Ease((t - MarqueeHoldStart) / glide)
            : t < MarqueeHoldStart + glide + MarqueeHoldEnd ? 1
            : 1 - Ease((t - MarqueeHoldStart - glide - MarqueeHoldEnd) / glide);
        return (float)(p * over);
    }

    /// <summary>Written right to left (Arabic, Hebrew and others): the first letter decides, as it sets the reading direction.</summary>
    public static bool IsRtl(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        foreach (char ch in s)
        {
            if (ch >= 0x0590 && ch <= 0x08FF || ch >= 0xFB1D && ch <= 0xFDFF || ch >= 0xFE70 && ch <= 0xFEFF) return true;
            if (char.IsLetter(ch)) return false;
        }
        return false;
    }

    /// <summary>
    /// Where a sliding line's title and tail sit, from the box's left edge, <paramref name="off"/> DIPs into its
    /// slide. Left to right, the title leads at the left and the line moves left. Right to left, it reads from the
    /// right: it starts with its right end in the box and moves right, the tail on the title's left. A right-to-left
    /// title slid like an English one opened on its last words and scrolled toward its first.
    /// </summary>
    public static (float head, float tail) MarqueeLayout(bool rtl, float headW, float tailW, float boxW, float off)
    {
        float over = Math.Max(0, headW + tailW - boxW);
        if (!rtl) return (-off, headW - off);
        float start = -(over - off);
        return (start + tailW, start);
    }

    /// <summary>
    /// A tail put on a right-to-left title's left side: its separator (" - ", a gap) moves to the side facing the
    /// title, so "Title - Artist" reads "Artist - " then the title, as it would in a right-to-left sentence.
    /// </summary>
    public static string RtlTail(string tail)
    {
        if (string.IsNullOrEmpty(tail)) return tail;
        // the separator only: a message that opens with a picture or a quote keeps it at its start
        int i = 0;
        while (i < tail.Length && (char.IsWhiteSpace(tail[i]) || tail[i] is '-' or '\u2013' or '\u2014' or '\u00b7' or '\u2022' or '|')) i++;
        return Embedded(tail[i..]) + tail[..i];
    }

    /// <summary>
    /// Right-to-left text marked as such (Unicode's embedding marks, which draw nothing), so its punctuation, pictures and
    /// any English in it fall where they do in a right-to-left sentence: a question mark ended up at its start.
    /// </summary>
    static string Embedded(string s) => IsRtl(s) ? "\u202b" + s + "\u202c" : s;

    /// <summary>Text for one line: one with line breaks in it would draw its other lines above and below.</summary>
    static string Line(string s) => s != null && s.AsSpan().IndexOfAny('\n', '\r') >= 0 ? App.Alerts.OneLine(s) : s;

    /// <summary>
    /// Text that fits is drawn as usual. Text that doesn't slides slowly back and forth inside its box so all of
    /// it can be read, instead of ending in "...": its edges fade where more of it lies beyond, and each fade
    /// clears as the text reaches that end. A right-to-left title starts from its right end and slides the other way.
    /// </summary>
    /// <param name="tail">more text after it in another color (the pill's " - artist" in grey), sliding as one line</param>
    /// <param name="once">a message to read, not a title: it goes along once at a reading pace and stays at its end</param>
    /// <param name="fromRight">which way the line reads, when that isn't the title's own: a message goes on from the name of who
    /// sent it, and it's the message's direction that counts</param>
    /// <returns>how much longer than its box the line is, when it slides (0: it fits, or is held still)</returns>
    public float Marquee(string text, Box b, float size, Color4 color, FontWeight weight, double now, VAlign va = VAlign.Middle, string tail = null, Color4 tailColor = default, bool once = false, bool? fromRight = null)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        text = Line(text); tail = Line(tail);
        bool rtl = fromRight ?? IsRtl(text);
        text = Embedded(text);
        if (rtl && !string.IsNullOrEmpty(tail)) tail = RtlTail(tail);
        float headW = Measure(text, size, weight).w, tailW = string.IsNullOrEmpty(tail) ? 0 : Measure(tail, size, weight).w;
        float tw = headW + tailW;
        if (tw <= b.W + 0.5f)
        {
            if (rtl && tailW > 0)
            {
                Text(tail, new Box(b.X, b.Y, tailW + 6, b.H), size, tailColor, weight, HAlign.Left, va);
                Text(text, new Box(b.X + tailW, b.Y, b.W - tailW, b.H), size, color, weight, HAlign.Left, va);
                return 0;
            }
            Text(text, b, size, color, weight, HAlign.Left, va);
            if (tailW > 0) Text(tail, new Box(b.X + headW, b.Y, b.W - headW, b.H), size, tailColor, weight, HAlign.Left, va);
            return 0;
        }
        // held still (over a game, transitions off): cut off with an ellipsis, never sliding, since each step of a
        // slide is a frame drawn over the game. Right to left, its start (the right end) shows, the cut edge faded.
        if (StillText && rtl)
        {
            var (h0, t0) = MarqueeLayout(true, headW, tailW, b.W, 0);
            FadeClipX(new Box(b.X, b.Y - 4, b.W, b.H + 8), 1, 0);
            Text(text, new Box(b.X + h0, b.Y, headW + 6, b.H), size, color, weight, HAlign.Left, va);
            if (tailW > 0) Text(tail, new Box(b.X + t0, b.Y, tailW + 6, b.H), size, tailColor, weight, HAlign.Left, va);
            Unfade();
            return 0;
        }
        if (StillText)
        {
            Text(text, new Box(b.X, b.Y, Math.Min(headW + 1, b.W), b.H), size, color, weight, HAlign.Left, va);
            if (tailW > 0 && headW + 24 < b.W) Text(tail, new Box(b.X + headW, b.Y, b.W - headW, b.H), size, tailColor, weight, HAlign.Left, va);
            return 0;
        }
        // keyed by its width too: while the island grows or shrinks around it, the box changes every frame, and
        // sliding by a share of a changing distance jumped back and forth. A new width starts again from rest.
        // and by its size: the Now Playing card switches its title between two sizes as it grows
        string key = text + "|" + tail + "|" + MathF.Round(b.W) + "|" + size + "|" + (int)weight;
        double start;
        if (once)
        {
            // the same message a second time starts over
            if (!marqueeV.TryGetValue(key = "h|" + key, out var m) || now - m.seen > 0.7 || now < m.seen) { if (marqueeV.Count > 64) marqueeV.Clear(); m.start = now; }
            marqueeV[key] = (start = m.start, now);
        }
        else if (!marqueeStart.TryGetValue(key, out start))
        {
            if (marqueeStart.Count > 64) marqueeStart.Clear();
            marqueeStart[key] = start = now;
        }
        float over = tw - b.W, off = once ? LineOffset(over, now - start) : MarqueeOffset(over, now - start);
        marqueeFrame = Frame;
        bool gliding = off > 0.01f && off < over - 0.01f;
        if (gliding) glideFrame = Frame;
        else off = MathF.Round(off);   // resting at an end: on whole pixels, crisp
        // the edges fade only where there's more to read, and ease off as it arrives
        var (hx, tx) = MarqueeLayout(rtl, headW, tailW, b.W, off);
        float hidL = -Math.Min(hx, tx), hidR = over - hidL;   // how much of the line lies past each edge
        FadeClipX(new Box(b.X, b.Y - 4, b.W, b.H + 8), Math.Clamp(hidL / 10, 0, 1), Math.Clamp(hidR / 10, 0, 1));
        Text(text, new Box(b.X + hx, b.Y, headW + 6, b.H), size, color, weight, HAlign.Left, va, moving: gliding);
        if (tailW > 0) Text(tail, new Box(b.X + tx, b.Y, tailW + 6, b.H), size, tailColor, weight, HAlign.Left, va, moving: gliding);
        Unfade();
        return over;
    }

    /// <summary>
    /// A message on one line goes past at the pace it's read, DIPs a second (about ten letters), or up to twice that if
    /// it gets a long one through within <see cref="LongestRead"/>. A title's slow slide took a minute and a half.
    /// </summary>
    public const float LineSpeed = 65, LineFastest = 120;
    const double LineHold = 1.8;
    static double LinePace(float over) => Math.Clamp(over / (LongestRead - LineHold - ReadEnd - ReadRamp), LineSpeed, LineFastest);
    /// <summary>How much of a line can be read past its box in <see cref="LongestRead"/>; what's longer is cut off with an ellipsis.</summary>
    public const float LongestLine = (float)((LongestRead - LineHold - ReadEnd - ReadRamp) * LineFastest);

    /// <summary>How long a message on one line, <paramref name="over"/> DIPs too long, takes to read: the pause, the way, and a moment at the end.</summary>
    public static double LineSeconds(float over) => over <= 0 ? 0 : LineHold + over / LinePace(over) + ReadRamp + ReadEnd;

    /// <summary>How far it has gone <paramref name="t"/> seconds in: a pause, then steadily to its end, where it stays.</summary>
    public static float LineOffset(float over, double t) => over <= 0 ? 0 : Along(over, t - LineHold, LinePace(over));

    /// <summary>How fast a long message scrolls up, DIPs a second: a line about every 1.8 s, the pace of reading along.</summary>
    public const float MarqueeVSpeed = 9;
    /// <summary>A very long one, at the most: a line every 1.2 s, still followed by eye.</summary>
    public const float MarqueeVFastest = 13;
    /// <summary>How long a notice stays for its message to be read through, at the most.</summary>
    public const double LongestRead = 20;
    const double ReadHold = 2, ReadEnd = 1.5, ReadRamp = 0.5;

    /// <summary>The pace for a message <paramref name="over"/> DIPs taller than its box: the reading one, a little quicker if that gets it read within <see cref="LongestRead"/>.</summary>
    static double PaceOf(float over) => Math.Clamp(over / (LongestRead - ReadHold - ReadEnd - ReadRamp), MarqueeVSpeed, MarqueeVFastest);

    /// <summary>How long it takes to read a message through as it scrolls: the pause before, the way up, and a moment at the end.</summary>
    public static double ReadSeconds(float over) => over <= 0 ? 0 : Math.Min(LongestRead, ReadHold + over / PaceOf(over) + ReadRamp + ReadEnd);

    /// <summary>
    /// How far a message <paramref name="over"/> DIPs taller than its box has scrolled, <paramref name="t"/> seconds in:
    /// a pause, then up at a steady reading pace (easing in and out), and it stays at the end. It used to go as fast as
    /// it took to be through before its notice left, which with a long message and a short time was a blur; the notice
    /// waits for it now (<see cref="ReadSeconds"/>). <paramref name="loop"/>: back to the top after a moment, and again.
    /// </summary>
    public static float MarqueeVOffset(float over, double t, bool loop = false)
    {
        if (over <= 0) return 0;
        double v = PaceOf(over), glide = over / v + Math.Min(ReadRamp, over / v);
        if (!loop) return Along(over, t - ReadHold, v);
        const double back = 0.6;
        t %= ReadHold + glide + ReadEnd + back;
        if (t < ReadHold + glide + ReadEnd) return Along(over, t - ReadHold, v);
        double q = (t - ReadHold - glide - ReadEnd) / back;
        return (float)(over * (1 - q * q * (3 - 2 * q)));
    }

    /// <summary>Steady along <paramref name="over"/> at <paramref name="v"/>, its speed easing up at the start and down at the end.</summary>
    static float Along(float over, double x, double v)
    {
        double ramp = Math.Min(ReadRamp, over / v), glide = over / v + ramp;
        return (float)(x <= 0 ? 0 : x >= glide ? over
            : x < ramp ? v * x * x / (2 * ramp) : x > glide - ramp ? over - v * (glide - x) * (glide - x) / (2 * ramp) : v * (x - ramp / 2));
    }

    /// <summary>
    /// A message wrapped in its box; one taller than the box scrolls up slowly so all of it can be read (like a
    /// long title slides sideways), its top and bottom fading where more of it lies beyond. Returns how much taller it
    /// is, and where it has got to. <paramref name="at"/>: where the wheel put it, which it then stays at.
    /// </summary>
    public (float over, float off) MarqueeV(string text, Box b, float size, Color4 color, FontWeight weight, double now, bool loop = true, float? at = null)
    {
        if (string.IsNullOrEmpty(text)) return default;
        float h = Measure(text, size, weight, b.W, true).h;
        if (h <= b.H + 0.5f) { Text(text, b, size, color, weight, HAlign.Left, VAlign.Top, true); return default; }
        string key = "v|" + text + "|" + MathF.Round(b.W) + "|" + size;
        // off screen for a moment: from the top again (the same message a second time started at its end)
        if (!marqueeV.TryGetValue(key, out var m) || now - m.seen > 0.7 || now < m.seen) { if (marqueeV.Count > 64) marqueeV.Clear(); m.start = now; }
        marqueeV[key] = (m.start, now);
        float over = h - b.H, off = at is { } put ? Math.Clamp(put, 0, over) : MarqueeVOffset(over, now - m.start, loop);
        marqueeFrame = Frame;
        bool gliding = off > 0.01f && off < over - 0.01f;
        if (gliding) glideFrame = Frame; else off = MathF.Round(off);
        FadeScroll(new Box(b.X - 2, b.Y, b.W + 4, b.H), off, over, 6 + 5 * Math.Clamp(Math.Min(off, over - off) / 8, 0, 1));   // a line on its way out dissolves before it meets what's above
        Text(text, new Box(b.X, b.Y - off, b.W, h + 4), size, color, weight, HAlign.Left, VAlign.Top, true, moving: gliding);
        Unfade();
        return (over, off);
    }
    readonly Dictionary<string, (double start, double seen)> marqueeV = new();

    /// <summary>
    /// A list is gliding to a new scroll position: its text is drawn unsnapped until the list's fade ends. A fade
    /// inside it (a row's sliding title) ending used to turn this off, and every row after it hopped a pixel at a
    /// time while the rest of the list glided: choppy scrolling. A still list inside a page that glides moves with the
    /// page, and what comes after it still does too.
    /// </summary>
    public bool MovingText
    {
        get => moving.TryPeek(out var m) && m.on;
        set { while (moving.TryPeek(out var m) && m.depth >= fades.Count) moving.Pop(); moving.Push((value || MovingText, fades.Count)); }
    }
    readonly Stack<(bool on, int depth)> moving = new();

    public void Unfade()
    {
        var f = fades.Pop();
        while (scrolling.TryPeek(out var s) && fades.Count < s.depth) scrolling.Pop();
        while (moving.TryPeek(out var m) && fades.Count <= m.depth) moving.Pop();
        if (f?.List != null) EndRecordedFade(f);
        else if (f != null) Pop();
        f?.Brush.Dispose();
        C.PopAxisAlignedClip();
    }

    public Matrix3x2 Transform { get => C.Transform; set => C.Transform = value; }

    /// <summary>Scale about a point, composed with the current transform.</summary>
    public Matrix3x2 ScaleAbout(float s, float cx, float cy)
    {
        var old = C.Transform;
        C.Transform = Matrix3x2.CreateScale(s, s, new Vector2(cx, cy)) * old;
        return old;
    }

    // ---- effects -----------------------------------------------------------
    void DropEffects()
    {
        foreach (var l in blurs) { foreach (var b in l) b.Dispose(); l.Clear(); }
        foreach (var l in shadows) { foreach (var b in l) b.Dispose(); l.Clear(); }
        effectGen = Gfx.Generation;
    }
    GaussianBlur NextBlur()
    {
        if (effectGen != Gfx.Generation) DropEffects();
        var pool = blurs[recDepth];
        if (blurUsed[recDepth] == pool.Count) pool.Add(new GaussianBlur(C) { BorderMode = BorderMode.Soft, Optimization = GaussianBlurOptimization.Balanced });
        return pool[blurUsed[recDepth]++];
    }
    Shadow NextShadow()
    {
        if (effectGen != Gfx.Generation) DropEffects();
        var pool = shadows[recDepth];
        if (shadowUsed[recDepth] == pool.Count) pool.Add(new Shadow(C) { Optimization = ShadowOptimization.Balanced });
        return pool[shadowUsed[recDepth]++];
    }

    /// <summary>
    /// Draw <paramref name="draw"/> through a Gaussian blur. Used for the
    /// content cross-fade (Apple blurs content in and out as the island morphs)
    /// and for glows. Records into a command list so it costs nothing extra
    /// when sigma is ~0.
    /// </summary>
    public void Blurred(float sigma, Action draw, float opacity = 1)
    {
        if (opacity <= 0.003f) return;
        if (sigma < 0.35f)
        {
            if (opacity < 0.999f) { Push(null, opacity); draw(); Pop(); } else draw();
            return;
        }
        using var list = Record(draw);
        if (list == null) return;
        var blur = NextBlur();
        blur.SetInput(0, list, true);
        blur.StandardDeviation = sigma;
        var oldT = C.Transform;
        C.Transform = Matrix3x2.Identity;   // the command list already holds world-space content
        if (opacity < 0.999f) Push(null, opacity);
        C.DrawImage(blur, InterpolationMode.Linear, CompositeMode.SourceOver);
        if (opacity < 0.999f) Pop();
        C.Transform = oldT;
    }

    /// <summary>Records drawing to play back later (dispose it when done); null when it can't.</summary>
    public ID2D1CommandList Recording(Action draw) => Record(draw);

    /// <summary>Draws a <see cref="Recording"/> through a Gaussian blur: the blur without drawing the content again.</summary>
    public void BlurredRecording(ID2D1CommandList list, float sigma, float opacity = 1)
    {
        if (list == null || opacity <= 0.003f) return;
        var blur = NextBlur();
        blur.SetInput(0, list, true);
        blur.StandardDeviation = Math.Max(0.4f, sigma);
        var oldT = C.Transform;
        C.Transform = Matrix3x2.Identity;
        if (opacity < 0.999f) Push(null, opacity);
        C.DrawImage(blur, InterpolationMode.Linear, CompositeMode.SourceOver);
        if (opacity < 0.999f) Pop();
        C.Transform = oldT;
    }

    /// <summary>Soft drop shadow of whatever <paramref name="draw"/> paints.</summary>
    public void DropShadow(float sigma, Color4 color, float dy, Action draw)
    {
        using var list = Record(draw);
        if (list == null) return;
        var shadow = NextShadow();
        shadow.SetInput(0, list, true);
        shadow.BlurStandardDeviation = sigma;
        shadow.Color = new Vector4(color.R, color.G, color.B, color.A);
        var oldT = C.Transform;
        C.Transform = Matrix3x2.CreateTranslation(0, dy);
        C.DrawImage(shadow, InterpolationMode.Linear, CompositeMode.SourceOver);
        C.Transform = oldT;
    }

    readonly List<ID2D1DeviceContext> recs = new(); int recGen, recDepth;

    /// <summary>
    /// Record drawing into a command list on a second device context. Direct2D
    /// refuses a target change while clips or layers are pushed on the main
    /// context (EndDraw fails with 0x8899001E), and blurred content is always
    /// drawn inside the island's clip - so it is recorded on its own context,
    /// with the current transform and DPI, and played back as an image.
    /// </summary>
    ID2D1CommandList Record(Action draw)
    {
        if (recGen != Gfx.Generation) { foreach (var r0 in recs) r0.Dispose(); recs.Clear(); recGen = Gfx.Generation; }
        // one recording context per nesting level: a blur drawn inside a blur
        // (artwork glow inside the page cross-fade) needs its own target too
        if (recDepth >= 4) { draw(); return null; }
        while (recs.Count <= recDepth)
        {
            var nc = Gfx.D2DDevice.CreateDeviceContext(DeviceContextOptions.None);
            nc.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
            recs.Add(nc);
        }
        var rec = recs[recDepth++];
        var list = C.CreateCommandList();
        var main = C;
        var savedPushed = new Stack<(ID2D1Layer, bool)>(pushed.Reverse());
        pushed.Clear();
        rec.Target = list;
        rec.Dpi = main.Dpi;
        rec.UnitMode = main.UnitMode;
        rec.BeginDraw();
        rec.Transform = main.Transform;
        C = rec;
        try { draw(); }
        finally
        {
            while (pushed.Count > 0) Pop();     // a draw that threw mid-layer must not leak it
            C = main;
            recDepth--;
            foreach (var p in savedPushed.Reverse()) pushed.Push(p);
            var r = rec.EndDraw();
            if (r.Failure) Log.D("canvas", $"record EndDraw 0x{r.Code:X8}");
            rec.Target = null;
            list.Close();
        }
        return list;
    }

    /// <summary>
    /// Render <paramref name="draw"/> once into a bitmap the size of the target
    /// (on a side context, so it works mid-frame). Used to cache the island's
    /// static chrome - glow blurs are the expensive part of a frame, and at rest
    /// they do not change.
    /// </summary>
    public ID2D1Bitmap1 Snapshot(ID2D1Bitmap1 reuse, Action draw)
    {
        var px = C.PixelSize;
        var dpi = C.Dpi;
        if (reuse == null || reuse.PixelSize.Width != px.Width || reuse.PixelSize.Height != px.Height || snapGen != Gfx.Generation)
        {
            reuse?.Dispose();
            reuse = C.CreateBitmap(new SizeI(px.Width, px.Height), new BitmapProperties1(
                new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), dpi.Width, dpi.Height, BitmapOptions.Target));
            snapGen = Gfx.Generation;
        }
        if (recGen != Gfx.Generation) { foreach (var r0 in recs) r0.Dispose(); recs.Clear(); recGen = Gfx.Generation; }
        while (recs.Count <= recDepth) { var nc = Gfx.D2DDevice.CreateDeviceContext(DeviceContextOptions.None); nc.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale; recs.Add(nc); }
        var rec = recs[recDepth++];
        var main = C;
        var savedPushed = new Stack<(ID2D1Layer, bool)>(pushed.Reverse()); pushed.Clear();
        rec.Target = reuse; rec.Dpi = dpi; rec.UnitMode = main.UnitMode;
        // it records where things land on the page: drawn under a transform (Settings' page sits below its title
        // bar), its content keeps that, so a recording played back at the origin lines up with the page
        rec.BeginDraw(); rec.Clear(new Color4(0, 0, 0, 0)); rec.Transform = main.Transform;
        C = rec;
        try { draw(); }
        finally
        {
            while (pushed.Count > 0) Pop();
            C = main; recDepth--;
            foreach (var p in savedPushed.Reverse()) pushed.Push(p);
            var r = rec.EndDraw();
            if (r.Failure) Log.D("canvas", $"snapshot EndDraw 0x{r.Code:X8}");
            rec.Target = null;
        }
        return reuse;
    }
    int snapGen;

    /// <summary>Pixels to a DIP on what's being drawn to.</summary>
    public float Scale => C.Dpi.Width / 96f;

    /// <summary>
    /// <paramref name="draw"/> into a picture of its own of so many pixels, with <paramref name="at"/> (in DIPs) at its
    /// corner; null when it can't be made. The caller disposes it.
    /// </summary>
    public ID2D1Bitmap1 Picture(int w, int h, Vector2 at, Action draw)
    {
        if (w <= 0 || h <= 0 || w > 8192 || h > 8192) return null;
        ID2D1Bitmap1 pic = null; var cull = Cull; Cull = null;
        try
        {
            using var list = Record(() => { C.Transform = Matrix3x2.Identity; draw(); });
            if (list == null) return null;
            var dpi = C.Dpi;
            pic = C.CreateBitmap(new SizeI(w, h), new BitmapProperties1(
                new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), dpi.Width, dpi.Height, BitmapOptions.Target));
            using var ctx = Gfx.D2DDevice.CreateDeviceContext(DeviceContextOptions.None);
            ctx.Target = pic; ctx.Dpi = dpi; ctx.UnitMode = C.UnitMode;
            ctx.BeginDraw(); ctx.Clear(new Color4(0, 0, 0, 0));
            ctx.Transform = Matrix3x2.CreateTranslation(-at.X, -at.Y);
            ctx.DrawImage(list, InterpolationMode.NearestNeighbor, CompositeMode.SourceOver);
            var r = ctx.EndDraw(); ctx.Target = null;
            if (r.Success) return pic;
            Log.D("canvas", $"picture EndDraw 0x{r.Code:X8}");
        }
        catch (Exception ex) { Log.D("canvas", "picture failed: " + ex.Message); }
        finally { Cull = cull; }
        pic?.Dispose();
        return null;
    }

    ID2D1SpriteBatch grains; int grainsGen;
    /// <summary>
    /// Many small parts of a few pictures, each at its own place and strength, in one go (a sprite batch). False where
    /// Windows can't.
    /// </summary>
    public bool Grains(RawRectF[] to, RawRect[] of, Color4[] ink, int count, List<(ID2D1Bitmap picture, int from, int count)> parts)
    {
        try
        {
            using var c3 = C.QueryInterfaceOrNull<ID2D1DeviceContext3>();
            if (c3 == null) return false;
            if (grains == null || grainsGen != Gfx.Generation) { grains?.Dispose(); grains = c3.CreateSpriteBatch(); grainsGen = Gfx.Generation; }
            grains.Clear();
            unsafe { grains.AddSprites((uint)count, to, of, ink, null, (uint)sizeof(RawRectF), (uint)sizeof(RawRect), (uint)sizeof(Color4), 0); }
            var was = C.AntialiasMode;
            C.AntialiasMode = AntialiasMode.Aliased;   // the only way they're drawn
            try { foreach (var (pic, from, n) in parts) c3.DrawSpriteBatch(grains, (uint)from, (uint)n, pic, Vortice.Direct2D1.BitmapInterpolationMode.Linear, SpriteOptions.ClampToSourceRectangle); }
            finally { C.AntialiasMode = was; }
            return true;
        }
        catch (Exception ex) { Log.D("canvas", "grains failed: " + ex.Message); return false; }
    }

    public void DrawBitmapAtOrigin(ID2D1Bitmap1 b)
    {
        var old = C.Transform; C.Transform = Matrix3x2.Identity;
        C.DrawImage(b, InterpolationMode.NearestNeighbor, CompositeMode.SourceOver);
        C.Transform = old;
    }

    // ---- text --------------------------------------------------------------
    public IDWriteTextFormat Format(float size, FontWeight weight = FontWeight.Normal, string family = null, bool italic = false,
                                    HAlign align = HAlign.Left, bool wrap = false, bool trim = true, bool rtl = false)
    {
        family ??= size >= 20 ? DisplayFont : size <= 11 ? SmallFont : TextFont;
        var own = family == IconFont ? iconCollection : null;
        string key = $"{family}|{size:0.0}|{(int)weight}|{italic}|{align}|{wrap}|{trim}|{rtl}" + (own != null ? "|own" + iconCollectionGen : "");
        if (formats.TryGetValue(key, out var f)) return f;
        f = Gfx.DWrite.CreateTextFormat(family, own, weight, italic ? FontStyle.Italic : FontStyle.Normal, FontStretch.Normal, size, "en-us");
        f.TextAlignment = align switch { HAlign.Center => TextAlignment.Center, HAlign.Right => TextAlignment.Trailing, _ => TextAlignment.Leading };
        f.ParagraphAlignment = ParagraphAlignment.Near;
        f.WordWrapping = wrap ? WordWrapping.Wrap : WordWrapping.NoWrap;
        if (rtl) f.ReadingDirection = ReadingDirection.RightToLeft;   // leading is then the right edge
        if (trim)
        {
            ellipsisFmt ??= Gfx.DWrite.CreateTextFormat(TextFont, 12);
            ellipsis ??= Gfx.DWrite.CreateEllipsisTrimmingSign(ellipsisFmt);
            f.SetTrimming(new Trimming { Granularity = TrimmingGranularity.Character }, ellipsis);
        }
        formats[key] = f;
        return f;
    }

    public IDWriteTextLayout Layout(string text, IDWriteTextFormat fmt, float maxW, float maxH = 1000)
    {
        text ??= "";
        string key = $"{fmt.NativePointer}|{maxW:0.0}|{maxH:0}|{text}";
        if (layouts.TryGetValue(key, out var e)) { layouts[key] = (e.layout, Frame); return e.layout; }
        var l = Gfx.DWrite.CreateTextLayout(text, fmt, Math.Max(1, maxW), Math.Max(1, maxH));
        layouts[key] = (l, Frame);
        return l;
    }

    void TrimLayouts()
    {
        if (layouts.Count < 400) return;
        foreach (var k in layouts.Where(kv => Frame - kv.Value.used > 240).Select(kv => kv.Key).ToList())
        {
            layouts[k].layout.Dispose(); layouts.Remove(k);
        }
    }

    /// <summary>Draws text inside a box; returns the laid-out width.</summary>
    public float Text(string text, Box b, float size, Color4 color, FontWeight weight = FontWeight.Normal, HAlign align = HAlign.Left,
                      VAlign valign = VAlign.Middle, bool wrap = false, string family = null, bool italic = false, bool moving = false)
    {
        if (string.IsNullOrEmpty(text) || color.A <= 0.003f || b.W <= 1 || Culled(b.X, b.Y - 4, b.W, b.H + 8)) return 0;
        if (!wrap && b.H < size * 2.4f) text = Line(text);   // room for one line only
        var fmt = Format(size, weight, family, italic, align, wrap);
        var l = Layout(text, fmt, b.W, wrap ? b.H : 1000);
        var m = l.Metrics;
        float y = valign switch { VAlign.Top => b.Y, VAlign.Bottom => b.Bottom - m.Height, _ => b.Y + (b.H - m.Height) / 2 };
        // moving text isn't snapped to whole pixels: snapped, it hopped a pixel at a time and looked choppy
        moving |= MovingText;
        // color emoji: Windows 11 draws each one from its vector layers every time, so a title ending in a row of
        // them took the resting pill from 0.4 to 3.5 ms a frame (the open island 1.3 to 10, past a 120 Hz frame).
        // Drawn once into a picture and reused, they cost what plain text does
        // (wrapped text too: a chat notification's message is where emoji are most often)
        if (HasColorGlyphs(text) && EmojiCache && DrawCachedText(text, fmt, l, b.W, new Vector2(b.X, y), color, moving)) return m.WidthIncludingTrailingWhitespace;
        C.DrawTextLayout(new Vector2(b.X, y), l, Brush(color), DrawTextOptions.EnableColorFont | DrawTextOptions.Clip | (moving ? DrawTextOptions.NoSnap : 0));
        return m.WidthIncludingTrailingWhitespace;
    }

    /// <summary>Tests only: off, text with emoji is drawn as it was (each frame from the font).</summary>
    internal static bool EmojiCache = true;
    /// <summary>How many pictures of text with emoji are kept.</summary>
    public int TextPicsKept = 64;
    /// <summary>Tests only: how many there are.</summary>
    internal int TextPicCount => textPics.Count;

    /// <summary>
    /// Text already laid out (a typing box's, which it also uses to place the caret), drawn at <paramref name="at"/>:
    /// from a picture of it when it has color emoji, like <see cref="Text"/>.
    /// </summary>
    public void DrawLayout(string text, IDWriteTextFormat fmt, IDWriteTextLayout l, Vector2 at, Color4 color, bool moving = false)
    {
        if (string.IsNullOrEmpty(text) || color.A <= 0.003f) return;
        float w = Math.Min(l.MaxWidth, l.Metrics.WidthIncludingTrailingWhitespace + 2);
        if (HasColorGlyphs(text) && EmojiCache && DrawCachedText(text, fmt, l, w, at, color, moving)) return;
        C.DrawTextLayout(at, l, Brush(color), DrawTextOptions.EnableColorFont | (moving ? DrawTextOptions.NoSnap : 0));
    }

    /// <summary>Whether <paramref name="s"/> has what Windows draws in color: emoji (outside the basic plane) and the symbol blocks.</summary>
    internal static bool HasColorGlyphs(string s)
    {
        foreach (char ch in s)
            if (char.IsSurrogate(ch) || ch is >= '\u2190' and <= '\u2BFF' || ch == '\uFE0F') return true;
        return false;
    }

    readonly Dictionary<string, (ID2D1Bitmap1 bmp, int used, float pad)> textPics = new();
    int textPicGen;

    /// <summary>
    /// A line of text drawn from a picture of it, made once (on a side context) at this screen's scale: its own
    /// color at full strength, then drawn at the text's opacity, so a fade doesn't make a new picture each frame.
    /// False if it couldn't be made (the caller draws it as usual).
    /// </summary>
    bool DrawCachedText(string text, IDWriteTextFormat fmt, IDWriteTextLayout l, float w, Vector2 at, Color4 color, bool moving)
    {
        try
        {
            if (textPicGen != Gfx.Generation) { foreach (var e0 in textPics.Values) e0.bmp.Dispose(); textPics.Clear(); textPicGen = Gfx.Generation; }
            var dpi = C.Dpi;
            float scale = dpi.Width / 96f, h = Math.Min(l.Metrics.Height, l.MaxHeight);
            if (w * scale > 4096 || h * scale > 1024) return false;
            color = Tone(color);
            byte r = (byte)(color.R * 255), g = (byte)(color.G * 255), bl = (byte)(color.B * 255);
            string key = $"{fmt.NativePointer}|{w:0.0}|{h:0.0}|{r},{g},{bl}|{dpi.Width:0}|{text}";
            if (!textPics.TryGetValue(key, out var pic))
            {
                const float pad = 3;   // room for ink past the line (an emoji's top, a descender)
                var bmp = C.CreateBitmap(new SizeI((int)Math.Ceiling(w * scale) + 1, (int)Math.Ceiling((h + pad * 2) * scale) + 1), new BitmapProperties1(
                    new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), dpi.Width, dpi.Height, BitmapOptions.Target));
                if (recGen != Gfx.Generation) { foreach (var r0 in recs) r0.Dispose(); recs.Clear(); recGen = Gfx.Generation; }
                while (recs.Count <= recDepth) { var nc = Gfx.D2DDevice.CreateDeviceContext(DeviceContextOptions.None); nc.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale; recs.Add(nc); }
                var rec = recs[recDepth++];
                try
                {
                    rec.Target = bmp; rec.Dpi = dpi; rec.UnitMode = C.UnitMode;
                    rec.BeginDraw(); rec.Clear(new Color4(0, 0, 0, 0)); rec.Transform = Matrix3x2.Identity;
                    using var ink = rec.CreateSolidColorBrush(new Color4(color.R, color.G, color.B, 1));
                    rec.PushAxisAlignedClip(new Vortice.RawRectF(0, 0, w, h + pad * 2), AntialiasMode.Aliased);
                    rec.DrawTextLayout(new Vector2(0, pad), l, ink, DrawTextOptions.EnableColorFont);
                    rec.PopAxisAlignedClip();
                    var res = rec.EndDraw();
                    rec.Target = null;
                    if (res.Failure) { bmp.Dispose(); return false; }
                }
                finally { recDepth--; }
                pic = (bmp, Frame, pad);
                if (textPics.Count >= TextPicsKept) TrimTextPics();
            }
            textPics[key] = (pic.bmp, Frame, pic.pad);
            var dest = new Vortice.RawRectF(at.X, at.Y - pic.pad, at.X + pic.bmp.Size.Width, at.Y - pic.pad + pic.bmp.Size.Height);
            if (!moving)
            {
                // where plain text would land: on whole pixels, so a still line is as sharp as before
                var tr = C.Transform;
                float px = MathF.Round((at.X + tr.M31) * scale) / scale - tr.M31, py = MathF.Round((at.Y - pic.pad + tr.M32) * scale) / scale - tr.M32;
                dest = new Vortice.RawRectF(px, py, px + pic.bmp.Size.Width, py + pic.bmp.Size.Height);
            }
            C.DrawBitmap(pic.bmp, dest, color.A, moving ? Vortice.Direct2D1.BitmapInterpolationMode.Linear : Vortice.Direct2D1.BitmapInterpolationMode.NearestNeighbor, null);
            return true;
        }
        catch (Exception ex) { Log.D("canvas", "text picture failed: " + ex.Message); return false; }
    }

    /// <summary>Tests only: as if nothing had been drawn yet.</summary>
    internal void ForgetPictures() { foreach (var e in textPics.Values) e.bmp.Dispose(); textPics.Clear(); }

    void TrimTextPics()
    {
        foreach (var k in textPics.Where(kv => Frame - kv.Value.used > 240).Select(kv => kv.Key).ToList()) { textPics[k].bmp.Dispose(); textPics.Remove(k); }
        if (textPics.Count >= TextPicsKept) foreach (var k in textPics.OrderBy(kv => kv.Value.used).Take(textPics.Count - TextPicsKept * 3 / 4).Select(kv => kv.Key).ToList()) { textPics[k].bmp.Dispose(); textPics.Remove(k); }
    }

    /// <summary>A word of a lyric line: which characters, how far it has been sung (0 to 1), and whether it's too quick to sweep (it fades in).</summary>
    public readonly record struct Sung(int Start, int Length, float Progress, bool Fade);

    /// <summary>
    /// Wrapped text drawn in <paramref name="dim"/>, each of <paramref name="words"/> lit in <paramref name="lit"/>
    /// as far as it has been sung: a lit edge sweeps across a word over the time it's sung (left to right, or right
    /// to left for a right-to-left language), softened over part of the word; a word sung too quickly to sweep
    /// fades in. With <paramref name="glow"/>, what's lit glows softly. Works on characters as laid out, so words
    /// without spaces (Japanese, Chinese) and joined scripts fill as they're drawn. Returns the text's height.
    /// </summary>
    public float FillWords(string text, Box b, float size, FontWeight weight, Color4 dim, Color4 lit, IReadOnlyList<Sung> words, bool rtl, Color4? glow = null, float glowAlpha = 0)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var fmt = Format(size, weight, null, false, HAlign.Left, true, false, rtl);
        var l = Layout(text, fmt, b.W, b.H);
        var at = new Vector2(b.X, b.Y);
        if (dim.A > 0.003f) C.DrawTextLayout(at, l, Brush(dim), DrawTextOptions.NoSnap);
        var pieces = new List<(Box r, float p, bool fade)>();
        var hm = new HitTestMetrics[8];
        foreach (var w in words)
        {
            if (w.Progress <= 0 || w.Length <= 0 || w.Start >= text.Length) continue;
            int len = Math.Min(w.Length, text.Length - w.Start);
            l.HitTestTextRange((uint)w.Start, (uint)len, b.X, b.Y, hm, out uint n);
            for (int i = 0; i < Math.Min(n, (uint)hm.Length); i++)
                pieces.Add((new Box(hm[i].Left, hm[i].Top - 3, hm[i].Width, hm[i].Height + 6), Math.Clamp(w.Progress, 0, 1), w.Fade));
        }
        void Lit(Color4 col)
        {
            foreach (var (r, p, fade) in pieces)
            {
                // a little past the word's box either side, for glyphs that reach over it
                ClipRect(new Box(r.X - 1.5f, r.Y, r.W + 3, r.H));
                if (p >= 0.999f) C.DrawTextLayout(at, l, Brush(col), DrawTextOptions.NoSnap);
                else if (fade)
                {
                    Push(null, (float)Ease.OutCubic(p));
                    C.DrawTextLayout(at, l, Brush(col), DrawTextOptions.NoSnap);
                    Pop();
                }
                else
                {
                    // the edge travels the word and its soft fringe in the time the word is sung
                    float feather = Math.Min(r.W * 0.6f, size * 0.8f) + 2, travel = r.W + feather;
                    float edge = rtl ? r.Right - travel * p : r.X + travel * p;
                    using var mask = rtl
                        ? Linear(new Vector2(edge + feather, 0), new Vector2(edge, 0), (0, Col.White), (1, Col.White.A(0)))
                        : Linear(new Vector2(edge - feather, 0), new Vector2(edge, 0), (0, Col.White), (1, Col.White.A(0)));
                    Push(null, 1, mask);
                    C.DrawTextLayout(at, l, Brush(col), DrawTextOptions.NoSnap);
                    Pop();
                }
                Unclip();
            }
        }
        if (glow is { } g && glowAlpha > 0.003f && pieces.Count > 0) Blurred(size * 0.4f, () => Lit(g), glowAlpha);
        Lit(lit);
        return l.Metrics.Height;
    }

    public (float w, float h) Measure(string text, float size, FontWeight weight = FontWeight.Normal, float maxW = 4000, bool wrap = false, string family = null)
    {
        if (string.IsNullOrEmpty(text)) return (0, size * 1.33f);
        var l = Layout(text, Format(size, weight, family, false, HAlign.Left, wrap), maxW);
        var m = l.Metrics;
        return (m.WidthIncludingTrailingWhitespace, m.Height);
    }

    /// <summary>
    /// Vertical center of the text's actual ink within its layout. Script fonts
    /// carry tall ascenders and descenders, so centering the line box leaves the
    /// letters visibly low; this centers what you actually see.
    /// </summary>
    public static float InkCenter(Vortice.DirectWrite.IDWriteTextLayout l)
    {
        var o = l.OverhangMetrics;
        float top = -o.Top, bottom = l.MaxHeight + o.Bottom;
        return (top + bottom) / 2;
    }

    /// <summary>A Segoe Fluent Icons glyph centered on (cx, cy).</summary>
    public void Icon(char glyph, float cx, float cy, float size, Color4 color)
    {
        if (color.A <= 0.003f || Culled(cx - size, cy - size, 2 * size, 2 * size)) return;
        // the icon font has no sparkle (its codepoint is a lightning bolt): drawn, a big star and a small one
        if (glyph == Glyph.Sparkle) { SparkleShape(cx + size * 0.08f, cy + size * 0.08f, size * 0.92f, color); SparkleShape(cx - size * 0.38f, cy - size * 0.38f, size * 0.36f, color); return; }
        var fmt = Format(size, FontWeight.Normal, IconFamily, false, HAlign.Center, false, false);
        var l = Layout(glyph.ToString(), fmt, size * 2, size * 2);
        var m = l.Metrics;
        C.DrawTextLayout(new Vector2(cx - size, cy - m.Height / 2), l, Brush(color), DrawTextOptions.None);
    }

    /// <summary>A color emoji (Segoe UI Emoji) centered on (cx, cy).</summary>
    public void Emoji(string e, float cx, float cy, float size, float alpha = 1)
    {
        if (string.IsNullOrEmpty(e) || alpha <= 0.003f) return;
        var fmt = Format(size, FontWeight.Normal, "Segoe UI Emoji", false, HAlign.Center, false, false);
        var l = Layout(e, fmt, size * 3, size * 3);
        var m = l.Metrics;
        var at = new Vector2(cx - size * 1.5f, cy - m.Height / 2);
        if (EmojiCache && DrawCachedText(e, fmt, l, size * 3, at, Col.White.A(alpha), false)) return;
        if (alpha < 0.999f) Push(null, alpha);
        C.DrawTextLayout(at, l, Brush(Col.White), DrawTextOptions.EnableColorFont);
        if (alpha < 0.999f) Pop();
    }

    // ---- images ------------------------------------------------------------
    /// <summary>Decode an image (album art, icons) into a GPU bitmap. Call on the UI thread.</summary>
    public static ID2D1Bitmap1 Decode(ID2D1DeviceContext ctx, byte[] data)
    {
        if (data == null || data.Length == 0) return null;
        try
        {
            return Gfx.DecodeImage(data, frame =>
            {
                using var conv = Gfx.Wic.CreateFormatConverter();
                conv.Initialize(frame, PixelFormat.Format32bppPBGRA, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom).CheckError();
                return ctx.CreateBitmapFromWicBitmap(conv, null);
            });
        }
        catch (Exception ex) { Log.D("canvas", "image decode failed: " + ex.Message); return null; }
    }

    public static ID2D1Bitmap1 FromBgra(ID2D1DeviceContext ctx, byte[] bgraPremul, int w, int h)
    {
        unsafe
        {
            fixed (byte* p = bgraPremul)
                return ctx.CreateBitmap(new SizeI(w, h), (nint)p, (uint)(w * 4),
                    new BitmapProperties1(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied)));
        }
    }

    /// <summary>The box moved onto whole device pixels (by half a pixel at most), so a picture made at exactly its size
    /// is drawn pixel for pixel. Left as it is while the page is scaled, mid-animation.</summary>
    public Box OnPixels(Box b)
    {
        var m = C.Transform;
        if (m.M11 != 1 || m.M22 != 1 || m.M12 != 0 || m.M21 != 0) return b;
        float s = C.Dpi.Width / 96f;
        return new Box(MathF.Round((b.X + m.M31) * s) / s - m.M31, MathF.Round((b.Y + m.M32) * s) / s - m.M32, MathF.Round(b.W * s) / s, MathF.Round(b.H * s) / s);
    }

    /// <param name="smooth">Scaled down with high-quality cubic filtering (a picture with text in it shown well under
    /// its own size: the plain linear one left it grainy).</param>
    public void Image(ID2D1Bitmap img, Box dst, float opacity = 1, float radius = 0, bool smooth = false)
    {
        if (img == null || opacity <= 0.003f) return;
        var sz = img.Size;
        // cover-fit: crop the source to the destination's aspect
        float sa = sz.Width / sz.Height, da = dst.W / dst.H;
        RawRectF src = sa > da
            ? new RawRectF((sz.Width - sz.Height * da) / 2, 0, (sz.Width + sz.Height * da) / 2, sz.Height)
            : new RawRectF(0, (sz.Height - sz.Width / da) / 2, sz.Width, (sz.Height + sz.Width / da) / 2);
        void Draw()
        {
            if (smooth) C.DrawBitmap(img, dst.Raw, opacity, InterpolationMode.HighQualityCubic, src, null);
            else C.DrawBitmap(img, dst.Raw, opacity, Vortice.Direct2D1.BitmapInterpolationMode.Linear, src);
        }
        if (radius > 0)
        {
            using var g = Gfx.D2DFactory.CreateRoundedRectangleGeometry(new RoundedRectangle(dst.Raw, radius, radius));
            Push(g, 1);
            Draw();
            Pop();
        }
        else Draw();
    }
}

/// <summary>Segoe Fluent Icons code points used across the views.</summary>
public static class Glyph
{
    public const char Play = '', Pause = '', Next = '', Prev = '', Music = '', Volume = '', Mute = '',
        Volume1 = '', Volume2 = '', Volume3 = '', Bluetooth = '', Headphones = '', Display = '', Tv = '',
        Battery = '', Charging = '', Plug = '', Brightness = '', Settings = '', Search = '', Note = '',
        Folder = '', File = '', Clipboard = '', Cloud = '', Sun = '', Moon = '', Rain = '',
        Home = '', Lightbulb = '', Power = '', Timer = '', Close = '', Check = '', Add = '',
        Delete = '', Bell = '', Phone = '', PhoneEnd = '', Mouse = '', Keyboard = '', CapsLock = '', Globe = '',
        Thermometer = '', Flame = '', Scene = '', Script = '', Automation = '',
        ToggleOn = '', Up = '', Down = '', Left = '', Right = '', OpenFile = '', Shield = '',
        OnTop = '\ue81e', Pin = '', Unpin = '', Copy = '', More = '', Link = '', App = '', Shuffle = '', Repeat = '',
        Airplay = '', Warning = '', Error = '', Wifi = '', Eye = '', Drop = '', Calendar = '', Clock = '',
        Wind = '', Sparkle = '', Run = '', Uninstall = '', Location = '', Refresh = '',
        Mail = '', Message = '', Back = '', Forward = '', Lock = '', Cast = '', Remote = '', Button = '', Download = '', Video = '', Convert = '', Stop = '', Star = '', Mic = '', MicOff = '', Camera = '';
}
