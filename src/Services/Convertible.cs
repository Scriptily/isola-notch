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
        var sets = paths.Select(p => Options(FileFacts.Of(p).Folder ? "other" : KindOf(p), Path.GetExtension(p))).ToList();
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
        // a phone saves its photos lying down with a note of which way is up: PNGs and most apps ignore the note, so the
        // picture itself is turned. It came out on its side
        using var turner = Upright(wic, frame, WayUp(frame));
        IWICBitmapSource upright = (IWICBitmapSource)turner ?? frame;
        var size = upright.Size;
        int w = size.Width, h = size.Height;
        int max = format switch { "small" => 2560, "ico" => 256, _ => int.MaxValue };
        float k = Math.Min(1f, (float)max / Math.Max(w, h));
        int nw = Math.Max(1, (int)Math.Round(w * k)), nh = Math.Max(1, (int)Math.Round(h * k));
        if ((long)nw * nh * 4 > int.MaxValue - 64) throw new InvalidOperationException("This picture is too big to convert.");
        IWICBitmapSource source = upright;
        IWICBitmapScaler scaler = null;
        if (nw != w || nh != h)
        {
            scaler = wic.CreateBitmapScaler();
            scaler.Initialize(upright, (uint)nw, (uint)nh, BitmapInterpolationMode.HighQualityCubic);
            source = scaler;
        }
        using var _sc = scaler;
        var px = new byte[nw * nh * 4];
        if (!InStandardColors(wic, frame, source, nw, px))
        {
            using var conv = wic.CreateFormatConverter();
            conv.Initialize(source, PixelFormat.Format32bppBGRA, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom).CheckError();
            conv.CopyPixels((uint)(nw * 4), px);
        }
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

    /// <summary>
    /// The pixels in the colors every app takes a picture to be in (sRGB), when it carries a color profile of another
    /// kind, as an iPhone's photos do (Display P3). Copied as they were, without the profile, reds and greens came out
    /// dull. False when there's nothing to change, or it can't be.
    /// </summary>
    static bool InStandardColors(IWICImagingFactory wic, IWICBitmapFrameDecode frame, IWICBitmapSource source, int w, byte[] px)
    {
        IWICColorContext[] all = null;
        try
        {
            all = frame.TryGetColorContexts(wic);
            var from = all?.FirstOrDefault(c => c?.Type == ColorContextType.Profile);
            if (from == null || Standard(Bytes(from))) return false;
            using var to = wic.CreateColorContext();
            to.InitializeFromExifColorSpace(1);   // sRGB
            using var turn = wic.CreateColorTransformer();
            turn.Initialize(source, from, to, PixelFormat.Format32bppBGRA);
            turn.CopyPixels((uint)(w * 4), px);
            return true;
        }
        catch (Exception ex) { Isola.App.Log.D("convert", "colors kept as they are: " + ex.Message); return false; }
        finally { foreach (var c in all ?? Array.Empty<IWICColorContext>()) c?.Dispose(); }
    }
    static byte[] Bytes(IWICColorContext c) { using var d = c.Profile; if (d == null) return null; var b = new byte[(int)d.Length]; d.ReadRange(b, 0, b.Length); return b; }
    /// <summary>Whether a profile is sRGB itself, by the name it carries (in one byte a letter, or two).</summary>
    static bool Standard(byte[] profile) => profile is not { Length: > 128 } || profile.AsSpan().IndexOf("sRGB"u8) >= 0 && profile.AsSpan(128).IndexOf("P3"u8) < 0 || profile.AsSpan().IndexOf("s\0R\0G\0B"u8) >= 0;

    /// <summary>Which way up a photo was taken, as its Exif note says: 1 (upright) to 8.</summary>
    internal static int WayUp(IWICBitmapFrameDecode frame)
    {
        try
        {
            using var meta = frame.MetadataQueryReader;
            // Windows' own name for it, the same for every kind of picture; the answer comes wrapped, and read as a plain
            // number it threw, so every photo was taken for upright
            object v = meta?.GetMetadataByName("System.Photo.Orientation");
            if (v is SharpGen.Runtime.Win32.Variant wrapped) v = wrapped.Value;
            if (v is IConvertible && System.Convert.ToInt32(v) is >= 1 and <= 8 and var n) return n;
        }
        catch { }   // this kind of picture carries no notes
        return 1;
    }

    /// <summary>The picture turned upright, or null when it already is.</summary>
    internal static IWICBitmapFlipRotator Upright(IWICImagingFactory wic, IWICBitmapSource source, int way)
    {
        if (way == 1) return null;
        var turn = way switch
        {
            2 => BitmapTransformOptions.FlipHorizontal, 3 => BitmapTransformOptions.Rotate180, 4 => BitmapTransformOptions.FlipVertical,
            5 => BitmapTransformOptions.Rotate270 | BitmapTransformOptions.FlipHorizontal, 6 => BitmapTransformOptions.Rotate90,
            7 => BitmapTransformOptions.Rotate90 | BitmapTransformOptions.FlipHorizontal, _ => BitmapTransformOptions.Rotate270,
        };
        var r = wic.CreateBitmapFlipRotator();
        r.Initialize(source, turn);
        return r;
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
    /// Files (and folders, with what's in them, empty ones included) into one ZIP. Two files with the same name keep
    /// both ("photo.jpg", "photo (2).jpg"). A file open in another program is read as it is on the disk; one that can't
    /// be read at all stops the ZIP, naming it: an archive quietly missing a file is worse than none.
    /// <paramref name="progress"/> hears 0 to 1 as it goes, and it can be stopped in the middle of a big file.
    /// </summary>
    public static void Zip(IReadOnlyList<string> paths, string dst, Action<double> progress = null, CancellationToken stop = default)
    {
        var entries = new List<(string file, string name)>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string Free(string name, bool folder)
        {
            string ext = folder ? "" : Path.GetExtension(name), stem = name[..^ext.Length], n = name;
            for (int i = 2; !used.Add(n); i++) n = $"{stem} ({i}){ext}";
            return n;
        }
        foreach (var p in paths)
        {
            if (Directory.Exists(p))
            {
                string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(p));
                string root = Free(name.Length > 0 ? name : Path.GetPathRoot(p)[..1], true);   // a whole drive: its letter
                // links to other folders aren't followed: one back to its own parent never ended
                var all = new System.IO.Enumeration.FileSystemEnumerable<(string path, bool folder)>(p, (ref System.IO.Enumeration.FileSystemEntry e) => (e.ToFullPath(), e.IsDirectory),
                    new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false })
                { ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) == 0 };
                foreach (var (path, folder) in all)
                {
                    stop.ThrowIfCancellationRequested();
                    string at = root + "/" + Path.GetRelativePath(p, path).Replace('\\', '/');
                    if (!folder) entries.Add((path, at));
                    else if (!Directory.EnumerateFileSystemEntries(path).Any()) entries.Add((null, at + "/"));
                }
            }
            else if (File.Exists(p)) entries.Add((p, Free(Path.GetFileName(p), false)));
        }
        if (entries.Count == 0) throw new InvalidOperationException(paths.Any(Directory.Exists) ? "There's nothing in that folder." : "None of those files are there any more.");
        long total = Math.Max(1, entries.Sum(e => e.file == null ? 0 : new FileInfo(e.file).Length)), done = 0;
        using var zip = ZipFile.Open(dst, ZipArchiveMode.Create);
        var buf = new byte[1 << 17];
        foreach (var (file, name) in entries)
        {
            stop.ThrowIfCancellationRequested();
            if (file == null) { zip.CreateEntry(name); continue; }
            // already-compressed media gains nothing from a second squeeze: stored, it goes in far faster
            var level = KindOf(file) is "video" or "audio" or "gif" || Path.GetExtension(file).ToLowerInvariant() is ".jpg" or ".jpeg" or ".zip" or ".7z" or ".rar" or ".webp" or ".heic"
                ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
            FileStream src;
            try { src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new InvalidOperationException($"{Path.GetFileName(file)} can't be read: {(ex is UnauthorizedAccessException ? "Windows doesn't allow it" : ex is FileNotFoundException ? "it's gone" : "another program is using it")}."); }
            using (src)
            {
                var entry = zip.CreateEntry(name, level);
                var at = File.GetLastWriteTime(file);
                if (at.Year is >= 1980 and <= 2107) entry.LastWriteTime = at;   // the years a ZIP can hold
                using var to = entry.Open();
                int n;
                while ((n = src.Read(buf)) > 0)
                {
                    stop.ThrowIfCancellationRequested();
                    to.Write(buf, 0, n);
                    done += n;
                    progress?.Invoke(Math.Min(1, (double)done / total));
                }
            }
        }
    }
}
