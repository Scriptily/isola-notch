using System.Collections.Concurrent;
using Isola.App;
using Vortice.WIC;

namespace Isola.Services;

/// <summary>
/// Pictures small enough for a tile or a row, opened on a thread of their own. Opening the shelf used to read and
/// decode every picture on it whole, on the island's thread: a dozen photos from a phone held it still for a second.
/// Callers get null, then the picture a few frames later. Turned the right way up, as the phone noted it.
/// </summary>
public static class PictureLoader
{
    /// <summary>The shorter side of what's kept, enough for a tile on a screen at 200%.</summary>
    internal const int Short = 360;
    /// <summary>One with more dots than this gets no preview; 144 million take about two seconds.</summary>
    internal const long MaxDots = 200_000_000;
    static readonly ConcurrentDictionary<string, bool> pending = new(StringComparer.OrdinalIgnoreCase);
    static readonly BlockingCollection<(string key, string path, byte[] data)> queue = new(new ConcurrentStack<(string, string, byte[])>());   // newest first: what's on screen now
    static Thread worker;
    /// <summary>A picture is ready (premultiplied BGRA), or null when it can't be opened. On the UI thread.</summary>
    public static Action<string, (byte[] px, int w, int h)?> Delivered;

    /// <summary>Asks for a file's picture, or one already in memory (<paramref name="data"/>), under a name for it.</summary>
    public static void Request(string key, string path, byte[] data = null)
    {
        if (!pending.TryAdd(key, true)) return;
        if (worker == null)
        {
            worker = new Thread(Run) { IsBackground = true, Name = "pictures", Priority = ThreadPriority.BelowNormal };
            worker.Start();
        }
        queue.Add((key, path, data));
    }

    static void Run()
    {
        using var wic = new IWICImagingFactory();
        foreach (var (key, path, data) in queue.GetConsumingEnumerable())
        {
            (byte[], int, int)? r = null;
            try { r = Small(wic, path, data); } catch (Exception ex) { Log.D("pictures", "can't open one: " + ex.Message); }
            Ui.Post(() => { pending.TryRemove(key, out _); Delivered?.Invoke(key, r); });
        }
    }

    internal static (byte[] px, int w, int h) Small(IWICImagingFactory wic, string path, byte[] data)
    {
        using var stream = data != null ? new MemoryStream(data) : (Stream)new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var dec = wic.CreateDecoderFromStream(stream, DecodeOptions.CacheOnDemand);
        // an icon file holds several sizes: the biggest
        uint best = 0; int bestW = 0;
        if (path?.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) == true)
            for (uint i = 0; i < Math.Min(dec.FrameCount, 12); i++)
            {
                using var f = dec.GetFrame(i);
                if (f.Size.Width > bestW) { bestW = f.Size.Width; best = i; }
            }
        using var frame = dec.GetFrame(best);
        var size = frame.Size;
        // seconds of work for a picture the size of a stamp, with every other one waiting: its kind's icon does
        if ((long)size.Width * size.Height > MaxDots) throw new NotSupportedException($"{size.Width} x {size.Height} is too big for a preview");
        float k = Math.Min(1, (float)Short / Math.Max(1, Math.Min(size.Width, size.Height)));
        // a panorama or a long page: its long side has an end too
        k = Math.Min(k, 2048f / Math.Max(size.Width, size.Height));
        int w = Math.Max(1, (int)MathF.Round(size.Width * k)), h = Math.Max(1, (int)MathF.Round(size.Height * k));
        using var scaler = wic.CreateBitmapScaler();
        scaler.Initialize(frame, (uint)w, (uint)h, BitmapInterpolationMode.Fant);
        using var conv = wic.CreateFormatConverter();
        conv.Initialize(scaler, PixelFormat.Format32bppPBGRA, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom).CheckError();
        using var turned = Convertible.Upright(wic, conv, Convertible.WayUp(frame));
        IWICBitmapSource src = (IWICBitmapSource)turned ?? conv;
        w = src.Size.Width; h = src.Size.Height;
        var px = new byte[w * h * 4];
        src.CopyPixels((uint)(w * 4), px);
        return (px, w, h);
    }
}
