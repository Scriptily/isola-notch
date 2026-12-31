using System.Security.Cryptography;
using System.Text.Json;
using Isola.App;
using Isola.Render;
using Isola.Shell;
using Vortice.WIC;

namespace Isola.Services;

/// <summary>Something kept from the clipboard: text, or a picture as the bytes Windows' history gave.</summary>
public sealed class PinnedClip
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "text";   // text, image
    public string Text { get; set; } = "";
    public byte[] Image { get; set; }
    /// <summary>What it's the same clip as, when the picture was packed smaller than it was copied (<see cref="ClipPins.Key"/>).</summary>
    public string Of { get; set; }
    public DateTime At { get; set; } = DateTime.Now;
    /// <summary>The app it was copied in, and its program.</summary>
    public string App { get; set; }
    public string AppPath { get; set; }
    internal ClipFrom From => App == null ? null : new(App, AppPath);
}

/// <summary>
/// The Clipboard tab's pins: what you copy often, kept above the history. Windows has its own pins in Win+V, but no
/// way for another app to read or set them, so Isola keeps its own. They stay through "Clear all" and restarts, in
/// a file encrypted to this Windows account like the notes, since what's copied is often private.
/// </summary>
public sealed class ClipPins
{
    public const int Max = 30;
    /// <summary>A picture bigger than this isn't kept (a screenshot of a 4K screen is about 8 MB as PNG).</summary>
    public const int MaxImageBytes = 12_000_000;
    readonly string file;
    public List<PinnedClip> Items { get; private set; } = new();
    public event Action Changed;
    readonly Dictionary<string, string> keys = new();

    public ClipPins(string path)
    {
        file = path;
        try { if (LaterFile.Read(file) is { } text) Items = JsonSerializer.Deserialize(text, StoreJson.Default.ListPinnedClip) ?? new(); }
        catch (Exception ex) { Log.W("clip", "clip-pins.json unreadable, starting empty (kept as .broken): " + ex.Message); try { File.Copy(file, file + ".broken", true); } catch { } }
    }

    /// <summary>What makes two clips the same one: the text itself, or the picture's bytes (hashed once).</summary>
    public static string Key(string kind, string text, byte[] image) =>
        kind == "image" && image != null ? "i:" + Convert.ToHexString(SHA256.HashData(image)) : "t:" + text;

    string KeyOf(PinnedClip p) => keys.TryGetValue(p.Id, out var k) ? k : keys[p.Id] = p.Of ?? Key(p.Kind, p.Text, p.Image);
    public static string KeyOf(ClipItem i) => i.PinKey ??= Key(i.Kind, i.Text, i.Image);

    /// <summary>Text and pictures can be pinned; copied files and other formats can't be put back from here.</summary>
    public static bool CanPin(ClipItem i) => i.Kind == "text" && i.Text.Length > 0 || i.Kind == "image" && i.Image is { Length: > 0 and <= MaxImageBytes } && !TooBig(i);
    /// <summary>A picture that would only be pinned as its small copy.</summary>
    public static bool TooBig(ClipItem i) => i.Size > MaxImageBytes;
    /// <summary>What the pinned pictures may take together: they're all in memory, and in one file.</summary>
    internal const long MaxAll = 120_000_000;
    public bool Full(ClipItem i) => Items.Count >= Max || i.Kind == "image" && Items.Sum(p => (long)(p.Image?.Length ?? 0)) + Math.Max(i.Size, i.Image?.Length ?? 0) > MaxAll;

    public PinnedClip Find(ClipItem i) { string k = KeyOf(i); return Items.FirstOrDefault(p => KeyOf(p) == k); }
    public bool IsPinned(ClipItem i) => Find(i) != null;

    /// <summary>Pins the clip, or unpins it if it's pinned. False when it can't be pinned or the pins are full.</summary>
    public bool Toggle(ClipItem i)
    {
        if (Find(i) is { } have) { Remove(have); return true; }
        if (!CanPin(i) || Full(i)) return false;
        var pin = new PinnedClip { Kind = i.Kind, Text = i.Kind == "image" ? "Image" : i.Text, Image = i.Kind == "image" ? i.Image : null, At = DateTime.Now, App = i.From?.Name, AppPath = i.From?.Path };
        if (i.Whole != null) { pin.Of = KeyOf(i); _ = Fill(pin, i.Whole); }   // pinned at once, with its small copy until the whole one is read
        Items.Insert(0, pin);
        Save();
        return true;
    }

    async Task Fill(PinnedClip pin, Func<Task<byte[]>> whole)
    {
        try
        {
            var bytes = await Task.Run(async () => Packed(await whole().ConfigureAwait(false))).ConfigureAwait(false);
            if (bytes == null) return;
            Ui.Post(() => { if (!Items.Contains(pin)) return; pin.Image = bytes; Save(); });
        }
        catch (Exception ex) { Log.W("clip", "the pinned picture is kept small, the whole one couldn't be read: " + ex.Message); }
    }

    /// <summary>A bitmap as PNG, a tenth of the size; anything already packed as it is. Null when it's still too big to keep.</summary>
    internal static byte[] Packed(byte[] image, int most = MaxImageBytes)
    {
        if (image is { Length: > 2 } && image[0] == 'B' && image[1] == 'M')
        {
            using var wic = new IWICImagingFactory();
            using var ms = new MemoryStream(image); using var dec = wic.CreateDecoderFromStream(ms, DecodeOptions.CacheOnDemand); using var frame = dec.GetFrame(0);
            using var conv = wic.CreateFormatConverter();
            conv.Initialize(frame, PixelFormat.Format32bppBGRA, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom).CheckError();
            var size = frame.Size; var px = new byte[size.Width * size.Height * 4];
            conv.CopyPixels((uint)(size.Width * 4), px);
            image = Png.Pack(wic, px, size.Width, size.Height);
        }
        return image?.Length <= most ? image : null;
    }

    public void Remove(PinnedClip p) { Items.Remove(p); keys.Remove(p.Id); Save(); }

    /// <summary>A pin as a clipboard row, so the tab draws both the same way.</summary>
    public static ClipItem AsItem(PinnedClip p) => new() { Id = "pin:" + p.Id, Kind = p.Kind, Text = p.Text, Image = p.Image, At = p.At, From = p.From };

    /// <summary>Puts a pin back on the clipboard: its text, or its picture as a bitmap and PNG.</summary>
    public static bool Copy(PinnedClip p, Func<string, bool> setText, Func<Shot, byte[], bool> setImage)
    {
        if (p.Kind == "text") return setText(p.Text);
        if (p.Image == null) return false;
        try
        {
            Gfx.InitImaging();
            var (w, h, px) = Gfx.DecodeImage(p.Image, frame =>
            {
                var size = frame.Size;
                using var conv = Gfx.Wic.CreateFormatConverter();
                conv.Initialize(frame, PixelFormat.Format32bppBGRA, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom);
                var buf = new byte[size.Width * size.Height * 4];
                conv.CopyPixels((uint)(size.Width * 4), buf);
                return (size.Width, size.Height, buf);
            });
            bool png = p.Image.Length > 8 && p.Image[0] == 0x89 && p.Image[1] == (byte)'P' && p.Image[2] == (byte)'N' && p.Image[3] == (byte)'G';
            return setImage(new Shot(0, 0, w, h, px), png ? p.Image : null);
        }
        catch (Exception ex) { Log.W("clip", "couldn't put the pinned picture back: " + ex.Message); return false; }
    }

    void Save()
    {
        try { LaterFile.Write(file, JsonSerializer.Serialize(Items, StoreJson.Default.ListPinnedClip)); }
        catch (Exception ex) { Log.W("clip", "pins save failed: " + ex.Message); }
        Changed?.Invoke();
    }
}
