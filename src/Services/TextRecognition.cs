using System.Runtime.InteropServices.WindowsRuntime;
using Isola.App;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Isola.Services;

/// <summary>
/// Text out of a picture, with Windows' own text recognition: offline, nothing leaves the computer, in the
/// languages Windows has installed for it. Small text reads far better enlarged first, so anything short of a
/// full-height capture is scaled up before it's read.
/// </summary>
public static class TextRecognition
{
    /// <summary>Whether Windows has a language it can read text in (each comes with a language's optional features).</summary>
    public static bool CanRead
    {
        get { try { return OcrEngine.AvailableRecognizerLanguages.Count > 0; } catch { return false; } }
    }

    /// <summary>Why the last read found nothing to read with (no recognition language installed), or null.</summary>
    public static string Unavailable { get; private set; }

    /// <summary>The text in BGRA pixels, line by line; "" when there's none, null when Windows can't read text here at all.</summary>
    public static async Task<string> ReadAsync(int w, int h, byte[] bgra)
    {
        var engine = Engine();
        if (engine == null) return null;
        if (Math.Max(w, h) > OcrEngine.MaxImageDimension)
        {
            // past what the reader takes (a huge picture, or every screen at once): shrunk to fit, not refused
            var small = Isola.Shell.ScreenGrab.Thumbnail(new Isola.Shell.Shot(0, 0, w, h, bgra), (int)OcrEngine.MaxImageDimension);
            (w, h, bgra) = (small.W, small.H, small.Bgra);
        }
        int scale = Scale(w, h);
        if (scale > 1) (w, h, bgra) = (w * scale, h * scale, Enlarge(w, h, bgra, scale));
        using var dw = new DataWriter();
        dw.WriteBytes(bgra);
        using var bmp = SoftwareBitmap.CreateCopyFromBuffer(dw.DetachBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied);
        return Join(await engine.RecognizeAsync(bmp));
    }

    /// <summary><see cref="ReadAsync"/>, with a failure logged and read as null instead of thrown.</summary>
    public static async Task<string> TryReadAsync(int w, int h, byte[] bgra)
    {
        try { return await ReadAsync(w, h, bgra).ConfigureAwait(false); }
        catch (Exception ex) { Log.E("ocr", "reading text failed", ex); return null; }
    }

    /// <summary><see cref="ReadFileAsync"/>, with a failure logged and read as null instead of thrown.</summary>
    public static async Task<string> TryReadFileAsync(string path)
    {
        try { return await ReadFileAsync(path).ConfigureAwait(false); }
        catch (Exception ex) { Log.E("ocr", "reading text from a file failed", ex); return null; }
    }

    /// <summary>The text in an image file's bytes (a picture on the clipboard), with a failure logged and read as null.</summary>
    public static async Task<string> TryReadPictureAsync(byte[] file)
    {
        try { using var ms = new MemoryStream(file); return await ReadAsync(ms).ConfigureAwait(false); }
        catch (Exception ex) { Log.E("ocr", "reading text from a picture failed", ex); return null; }
    }

    /// <summary>The text in an image file (a PNG or JPEG kept on the shelf).</summary>
    public static async Task<string> ReadFileAsync(string path)
    {
        using var fs = File.OpenRead(path);
        return await ReadAsync(fs).ConfigureAwait(false);
    }

    static async Task<string> ReadAsync(Stream file)
    {
        var engine = Engine();
        if (engine == null) return null;
        using var ras = file.AsRandomAccessStream();
        var dec = await BitmapDecoder.CreateAsync(ras);
        // a huge one is made smaller as it's opened: whole, it would take a gigabyte, and the reader wouldn't take it anyway
        double k = OcrEngine.MaxImageDimension / (double)Math.Max(dec.PixelWidth, dec.PixelHeight);
        using var bmp = k >= 1 ? await dec.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied)
            : await dec.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, new BitmapTransform { ScaledWidth = (uint)(dec.PixelWidth * k), ScaledHeight = (uint)(dec.PixelHeight * k), InterpolationMode = BitmapInterpolationMode.Fant },
                ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        int w = bmp.PixelWidth, h = bmp.PixelHeight;
        if (Math.Max(w, h) > OcrEngine.MaxImageDimension || Scale(w, h) > 1)
        {
            var px = new byte[w * h * 4];
            bmp.CopyToBuffer(px.AsBuffer());
            return await ReadAsync(w, h, px);
        }
        return Join(await engine.RecognizeAsync(bmp));
    }

    static OcrEngine Engine()
    {
        var e = OcrEngine.TryCreateFromUserProfileLanguages();
        if (e == null && OcrEngine.AvailableRecognizerLanguages.Count > 0) e = OcrEngine.TryCreateFromLanguage(OcrEngine.AvailableRecognizerLanguages[0]);
        Unavailable = e == null ? "Windows has no text recognition installed for your languages" : null;
        if (e == null) Log.W("ocr", Unavailable);
        return e;
    }

    /// <summary>How much to enlarge a picture before reading it: up to 3x for a small one, never past what the reader takes.</summary>
    internal static int Scale(int w, int h)
    {
        int s = h < 120 ? 3 : h < 400 ? 2 : 1;
        while (s > 1 && Math.Max(w, h) * s > OcrEngine.MaxImageDimension) s--;
        return s;
    }

    /// <summary>A picture made <paramref name="s"/> times bigger, each pixel blended with its neighbors (blocky letters read worse).</summary>
    internal static byte[] Enlarge(int w, int h, byte[] src, int s)
    {
        int W = w * s, H = h * s;
        var o = new byte[W * H * 4];
        for (int y = 0; y < H; y++)
        {
            float fy = Math.Clamp((y + 0.5f) / s - 0.5f, 0, h - 1);
            int y0 = (int)fy, y1 = Math.Min(y0 + 1, h - 1); float ty = fy - y0;
            for (int x = 0; x < W; x++)
            {
                float fx = Math.Clamp((x + 0.5f) / s - 0.5f, 0, w - 1);
                int x0 = (int)fx, x1 = Math.Min(x0 + 1, w - 1); float tx = fx - x0;
                int a = (y0 * w + x0) * 4, b = (y0 * w + x1) * 4, c = (y1 * w + x0) * 4, d = (y1 * w + x1) * 4, t = (y * W + x) * 4;
                for (int k = 0; k < 4; k++)
                {
                    float top = src[a + k] + (src[b + k] - src[a + k]) * tx, bot = src[c + k] + (src[d + k] - src[c + k]) * tx;
                    o[t + k] = (byte)(top + (bot - top) * ty + 0.5f);
                }
            }
        }
        return o;
    }

    /// <summary>With Windows' line breaks: pasted into an older text box, a bare \n runs the lines together.</summary>
    static string Join(OcrResult r) => r == null ? "" : string.Join("\r\n", r.Lines.Select(l => l.Text)).Trim();
}
