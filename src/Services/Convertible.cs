using System.IO.Compression;
using Vortice.WIC;

namespace Isola.Services;

/// <summary>One thing a file can become: its id (a format, "small" to compress, "zip"), what the button says and a
/// short line on what you get.</summary>
public sealed record ConvertOption(string Id, string Label, string Hint);

/// <summary>
/// What a file is (video, audio, GIF, picture or anything else) and what it can become, the likeliest first so the
/// Convert tab can preselect it: a video that isn't an MP4 becomes one, an MP4 is compressed; a PNG becomes a JPG and
/// a JPG a PNG. Pictures are converted here with Windows' own imaging (no download needed); ZIPs with .NET's own;
/// everything else with FFmpeg (Downloads).
/// </summary>
public static class Convertible
{
    static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase)
    { ".mp4", ".mkv", ".webm", ".mov", ".avi", ".wmv", ".flv", ".m4v", ".mpg", ".mpeg", ".ts", ".3gp" };
    static readonly HashSet<string> Audio = new(StringComparer.OrdinalIgnoreCase)
    { ".mp3", ".m4a", ".aac", ".wav", ".flac", ".ogg", ".opus", ".wma", ".aiff" };
    static readonly HashSet<string> Pictures = new(StringComparer.OrdinalIgnoreCase)
    { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".webp", ".heic", ".heif", ".jxr", ".ico" };

    /// <summary>"video", "audio", "gif", "image" or "other", by the file's extension.</summary>
    public static string KindOf(string path)
    {
        string ext = Path.GetExtension(path ?? "");
        if (ext.Equals(".gif", StringComparison.OrdinalIgnoreCase)) return "gif";
        if (Videos.Contains(ext)) return "video";
        if (Audio.Contains(ext)) return "audio";
        if (Pictures.Contains(ext)) return "image";
        return "other";
    }

    /// <summary>"Video", "Song", "GIF", "Picture", "File", plural with <paramref name="n"/> over one.</summary>
    public static string Noun(string kind, int n = 1) => (kind, n > 1) switch
    {
        ("video", false) => "Video", ("video", true) => "Videos",
        ("audio", false) => "Audio file", ("audio", true) => "Audio files",
        ("gif", false) => "GIF", ("gif", true) => "GIFs",
        ("image", false) => "Picture", ("image", true) => "Pictures",
        (_, false) => "File", _ => "Files",
    };

    /// <summary>What a file of this kind (and extension) can become, the likeliest first. Never its own format.</summary>
    public static IReadOnlyList<ConvertOption> Options(string kind, string ext)
    {
        ext = (ext ?? "").TrimStart('.').ToLowerInvariant();
        if (ext == "jpeg") ext = "jpg";
        var o = new List<ConvertOption>();
        void Add(string id, string label, string hint) { if (id != ext) o.Add(new(id, label, hint)); }
        switch (kind)
        {
            case "video":
                Add("mp4", "MP4", "Plays everywhere");
                o.Add(new("small", "Compress", "A smaller MP4, up to 1280 px wide"));
                Add("webm", "WebM", "For the web");
                Add("gif", "GIF", "Up to 640 px, 15 frames a second");
                Add("mp3", "MP3", "Just the sound");
                Add("m4a", "M4A", "Just the sound, as AAC");
                Add("wav", "WAV", "Just the sound, uncompressed");
                break;
            case "audio":
                Add("mp3", "MP3", "Plays everywhere");
                Add("m4a", "M4A", "AAC, for Apple devices");
                Add("wav", "WAV", "Uncompressed");
                Add("flac", "FLAC", "Lossless and smaller than WAV");
                o.Add(new("small", "Compress", "MP3 at 96 kbps"));
                break;
            case "gif":
                Add("mp4", "MP4", "Much smaller, plays everywhere");
                Add("webm", "WebM", "Small, for the web");
                o.Add(new("small", "Compress", "Fewer colors and frames, up to 480 px"));
                break;
            case "image":
                if (ext == "png") { Add("jpg", "JPG", "Smaller, no transparency"); Add("png", "PNG", ""); }
                else { Add("png", "PNG", "Lossless, keeps transparency"); Add("jpg", "JPG", "Smaller, for photos"); }
                Add("webp", "WebP", "Small, for the web");
                Add("ico", "ICO", "An icon, 256 px");
                o.Add(new("small", "Compress", "A JPG up to 2560 px"));
                break;
        }
        o.Add(new("zip", "ZIP", "Packed into one archive"));
        return o;
    }

    /// <summary>What a set of files can all become: the choices every one of them has (two PNGs and a JPG: not PNG,
    /// not JPG). Files of different kinds share Compress (each smaller in its own format) and ZIP; anything that
    /// isn't media, only ZIP.</summary>
    public static IReadOnlyList<ConvertOption> OptionsFor(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return Array.Empty<ConvertOption>();
        var sets = paths.Select(p => Options(Directory.Exists(p) ? "other" : KindOf(p), Path.GetExtension(p))).ToList();
        var all = sets[0].Where(o => sets.All(s => s.Any(x => x.Id == o.Id))).ToList();
        bool mixed = paths.Select(KindOf).Distinct().Count() > 1;
        if (mixed) all = all.Select(o => o.Id == "small" ? o with { Hint = "Each one smaller, in its own kind of file" } : o).ToList();
        if (paths.Count > 1) all = all.Select(o => o.Id == "zip" ? o with { Hint = "All of them in one archive" } : o).ToList();
        return all;
    }

    /// <summary>The file a conversion makes: "png", "mp3"; "small" stays in the kind's own format (a JPG for a
    /// picture, an MP3 for audio).</summary>
    public static string Extension(string format, string kind) => format switch
    {
        "small" => kind switch { "image" => ".jpg", "audio" => ".mp3", "gif" => ".gif", _ => ".mp4" },
        "jpeg" => ".jpg",
        _ => "." + format,
    };

    /// <summary>Done here, with no download: pictures (all but WebP, which FFmpeg writes) and ZIPs.</summary>
    public static bool InProcess(string format, string kind) => format == "zip" || (kind == "image" && format != "webp");

    // ---- pictures, with Windows' imaging ----------------------------------------------------------------------

    /// <summary>
    /// A picture into another format: PNG keeps transparency; a JPG (and Compress, a JPG up to 2560 px) is laid on
    /// white, since a JPG has none and transparent pixels would otherwise come out black; an ICO is a 256 px PNG in an
    /// icon file, as Windows has read them since Vista. Throws with a sentence when it can't.
    /// </summary>
    public static void ConvertPicture(string src, string dst, string format)
    {
        using var wic = new IWICImagingFactory();
        IWICBitmapDecoder dec;
        try { dec = wic.CreateDecoderFromFileName(src, FileAccess.Read, DecodeOptions.CacheOnLoad); }
        catch
        {
            string ext = Path.GetExtension(src).ToLowerInvariant();
            throw new InvalidOperationException(ext is ".heic" or ".heif"
                ? "Windows can't open HEIC pictures without the HEIF Image Extensions from the Microsoft Store."
                : "Windows couldn't open this picture.");
        }
        using var _dec = dec;
        using var frame = dec.GetFrame(0);
        var size = frame.Size;
        int w = size.Width, h = size.Height;
        int max = format switch { "small" => 2560, "ico" => 256, _ => int.MaxValue };
        float k = Math.Min(1f, (float)max / Math.Max(w, h));
        int nw = Math.Max(1, (int)Math.Round(w * k)), nh = Math.Max(1, (int)Math.Round(h * k));
        IWICBitmapSource source = frame;
        IWICBitmapScaler scaler = null;
        if (nw != w || nh != h)
        {
            scaler = wic.CreateBitmapScaler();
            scaler.Initialize(frame, (uint)nw, (uint)nh, BitmapInterpolationMode.HighQualityCubic);
            source = scaler;
        }
        using var _sc = scaler;
        using var conv = wic.CreateFormatConverter();
        conv.Initialize(source, PixelFormat.Format32bppBGRA, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom).CheckError();
        var px = new byte[nw * nh * 4];
        conv.CopyPixels((uint)(nw * 4), px);
        bool flat = format is "jpg" or "jpeg" or "small" or "bmp";
        if (flat)
            for (int i = 0; i < px.Length; i += 4)
            {
                int a = px[i + 3];
                if (a == 255) continue;
                for (int c = 0; c < 3; c++) px[i + c] = (byte)((px[i + c] * a + 255 * (255 - a)) / 255);
                px[i + 3] = 255;
            }
        var container = format switch
        {
            "jpg" or "jpeg" or "small" => ContainerFormat.Jpeg,
            "bmp" => ContainerFormat.Bmp,
            "tif" or "tiff" => ContainerFormat.Tiff,
            _ => ContainerFormat.Png,   // png, and ico (a PNG inside)
        };
        string target = format == "ico" ? dst + ".png" : dst;
        try
        {
            IWICBitmap bmp;
            unsafe { fixed (byte* p = px) bmp = wic.CreateBitmapFromMemory((uint)nw, (uint)nh, flat ? PixelFormat.Format32bppBGR : PixelFormat.Format32bppBGRA, (uint)(nw * 4), (uint)px.Length, (nint)p); }
            using (bmp)
            using (var stream = wic.CreateStream(target, FileAccess.Write))
            using (var enc = wic.CreateEncoder(container, stream))
            {
                using var f = enc.CreateNewFrame(out var props);
                if (container == ContainerFormat.Jpeg) props.Set("ImageQuality", format == "small" ? 0.8f : 0.92f);
                f.Initialize(props);
                f.WriteSource(bmp);
                f.Commit();
                enc.Commit();
            }
            if (format == "ico") File.WriteAllBytes(dst, Icon(File.ReadAllBytes(target), nw, nh));
        }
        finally { if (format == "ico") { try { File.Delete(target); } catch { } } }
    }

    /// <summary>An .ico holding one PNG image (ICONDIR, one ICONDIRENTRY, the PNG).</summary>
    internal static byte[] Icon(byte[] png, int w, int h)
    {
        var o = new byte[22 + png.Length];
        o[2] = 1; o[4] = 1;                                         // type icon, one image
        o[6] = (byte)(w >= 256 ? 0 : w); o[7] = (byte)(h >= 256 ? 0 : h);   // 0 means 256
        o[10] = 1; o[12] = 32;                                      // planes, bits a pixel
        BitConverter.GetBytes(png.Length).CopyTo(o, 14);
        BitConverter.GetBytes(22).CopyTo(o, 18);
        png.CopyTo(o, 22);
        return o;
    }

    // ---- ZIPs --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Files (and folders, with what's in them) into one ZIP. Two files with the same name keep both ("photo.jpg",
    /// "photo (2).jpg"). <paramref name="progress"/> hears 0 to 1 as each file goes in.
    /// </summary>
    public static void Zip(IReadOnlyList<string> paths, string dst, Action<double> progress = null, Func<bool> cancelled = null)
    {
        var entries = new List<(string file, string name)>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string Free(string name)
        {
            string stem = Path.ChangeExtension(name, null), ext = Path.GetExtension(name), n = name;
            for (int i = 2; !used.Add(n); i++) n = $"{stem} ({i}){ext}";
            return n;
        }
        foreach (var p in paths)
        {
            if (Directory.Exists(p))
            {
                string root = Free(Path.GetFileName(Path.TrimEndingDirectorySeparator(p)));
                foreach (var f in Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories))
                    entries.Add((f, root + "/" + Path.GetRelativePath(p, f).Replace('\\', '/')));
            }
            else if (File.Exists(p)) entries.Add((p, Free(Path.GetFileName(p))));
        }
        if (entries.Count == 0) throw new InvalidOperationException("None of those files are there any more.");
        long total = Math.Max(1, entries.Sum(e => new FileInfo(e.file).Length)), done = 0;
        using var zip = ZipFile.Open(dst, ZipArchiveMode.Create);
        foreach (var (file, name) in entries)
        {
            if (cancelled?.Invoke() == true) return;
            // already-compressed media gains nothing from a second squeeze: stored, it goes in far faster
            var level = KindOf(file) is "video" or "audio" or "gif" || Path.GetExtension(file).ToLowerInvariant() is ".jpg" or ".jpeg" or ".zip" or ".7z" or ".rar" or ".webp"
                ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
            zip.CreateEntryFromFile(file, name, level);
            done += new FileInfo(file).Length;
            progress?.Invoke((double)done / total);
        }
    }
}
