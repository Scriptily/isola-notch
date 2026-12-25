using System.IO.Compression;
using System.Runtime.InteropServices;
using Isola.App;
using Isola.Native;

namespace Isola.Shell;

/// <summary>
/// Pixels in physical screen coordinates: the whole desktop as it was the moment it was taken (every screen, at
/// each one's own resolution), or a piece cropped out of it. Blue, green, red, alpha, top row first.
/// </summary>
public sealed class Shot
{
    public int X, Y, W, H;
    public byte[] Bgra;
    public Shot(int x, int y, int w, int h, byte[] bgra) { X = x; Y = y; W = w; H = h; Bgra = bgra; }

    /// <summary>The pixel at a desktop point, or black outside the shot.</summary>
    public (byte r, byte g, byte b) At(int x, int y)
    {
        x -= X; y -= Y;
        if (x < 0 || y < 0 || x >= W || y >= H) return (0, 0, 0);
        int i = (y * W + x) * 4;
        return (Bgra[i + 2], Bgra[i + 1], Bgra[i]);
    }

    /// <summary>A desktop rectangle out of the shot (clamped to it); null when nothing is left.</summary>
    public Shot Crop(int x, int y, int w, int h)
    {
        int x0 = Math.Max(x, X), y0 = Math.Max(y, Y), x1 = Math.Min(x + w, X + W), y1 = Math.Min(y + h, Y + H);
        if (x1 <= x0 || y1 <= y0) return null;
        int cw = x1 - x0, ch = y1 - y0;
        var o = new byte[cw * ch * 4];
        for (int r = 0; r < ch; r++) Buffer.BlockCopy(Bgra, ((y0 - Y + r) * W + (x0 - X)) * 4, o, r * cw * 4, cw * 4);
        return new Shot(x0, y0, cw, ch, o);
    }
}

/// <summary>
/// Takes the screen, and hands a picture to the clipboard and to disk, without anything beyond Windows itself. A
/// PNG is written here by hand (a few lines over zlib) rather than through an imaging library: it has to happen in
/// the moment after the capture, synchronously, and the clipboard and the file both want the same bytes.
/// </summary>
public static unsafe partial class ScreenGrab
{
    /// <summary>The whole desktop, every screen, as it is now. Null when Windows refused (a secure desktop is up).</summary>
    public static Shot Desktop() => Area(new RECT(Win32.GetSystemMetrics(76), Win32.GetSystemMetrics(77),
        Win32.GetSystemMetrics(76) + Win32.GetSystemMetrics(78), Win32.GetSystemMetrics(77) + Win32.GetSystemMetrics(79)));

    /// <summary>One part of the desktop (a screen), in physical pixels, as it is now. Null when Windows refused.</summary>
    public static Shot Area(RECT r)
    {
        int x = r.Left, y = r.Top, w = r.Width, h = r.Height;
        if (w <= 0 || h <= 0) return null;
        nint screen = GetDC(0), mem = 0, bmp = 0, old = 0;
        try
        {
            mem = Win32.CreateCompatibleDC(screen);
            var bi = new BITMAPINFOHEADER { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            bmp = CreateDIBSection(screen, &bi, 0, out nint bits, 0, 0);
            if (bmp == 0) return null;
            old = SelectObject(mem, bmp);
            // CAPTUREBLT: layered windows (menus, tooltips, Isola's own island) are part of what's on screen
            if (!BitBlt(mem, 0, 0, w, h, screen, x, y, 0x00CC0020 | 0x40000000)) { Log.W("capture", "the screen couldn't be read (" + Marshal.GetLastPInvokeError() + ")"); return null; }
            var px = new byte[w * h * 4];
            Marshal.Copy(bits, px, 0, px.Length);
            for (int i = 3; i < px.Length; i += 4) px[i] = 255;   // GDI leaves alpha undefined
            return new Shot(x, y, w, h, px);
        }
        finally
        {
            if (old != 0) SelectObject(mem, old);
            if (bmp != 0) Win32.DeleteObject(bmp);
            if (mem != 0) Win32.DeleteDC(mem);
            ReleaseDC(0, screen);
        }
    }

    /// <summary>A small copy, at most <paramref name="max"/> pixels across, each pixel the average of the ones it covers.</summary>
    public static Shot Thumbnail(Shot s, int max)
    {
        float f = Math.Min(1f, (float)max / Math.Max(s.W, s.H));
        int w = Math.Max(1, (int)(s.W * f)), h = Math.Max(1, (int)(s.H * f));
        var o = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            int y0 = y * s.H / h, y1 = Math.Max(y0 + 1, (y + 1) * s.H / h);
            for (int x = 0; x < w; x++)
            {
                int x0 = x * s.W / w, x1 = Math.Max(x0 + 1, (x + 1) * s.W / w);
                int b = 0, g = 0, r = 0, n = 0;
                for (int yy = y0; yy < y1; yy++)
                    for (int xx = x0, i = (yy * s.W + x0) * 4; xx < x1; xx++, i += 4) { b += s.Bgra[i]; g += s.Bgra[i + 1]; r += s.Bgra[i + 2]; n++; }
                int t = (y * w + x) * 4;
                o[t] = (byte)(b / n); o[t + 1] = (byte)(g / n); o[t + 2] = (byte)(r / n); o[t + 3] = 255;
            }
        }
        return new Shot(s.X, s.Y, w, h, o);
    }

    // ---- PNG -------------------------------------------------------------------------------------------------

    public static byte[] Png(Shot s) => Png(s.W, s.H, s.Bgra);

    /// <summary>An opaque RGB PNG of the pixels (each row filtered by its left neighbor, which screenshots compress well under).</summary>
    public static byte[] Png(int w, int h, byte[] bgra)
    {
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Fastest, true))
        {
            var row = new byte[1 + w * 3];
            row[0] = 1;   // Sub
            for (int y = 0; y < h; y++)
            {
                int o = y * w * 4;
                byte pr = 0, pg = 0, pb = 0;
                for (int x = 0; x < w; x++, o += 4)
                {
                    byte r = bgra[o + 2], g = bgra[o + 1], b = bgra[o];
                    int d = 1 + x * 3;
                    row[d] = (byte)(r - pr); row[d + 1] = (byte)(g - pg); row[d + 2] = (byte)(b - pb);
                    pr = r; pg = g; pb = b;
                }
                z.Write(row);
            }
        }
        using var png = new MemoryStream();
        png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var ihdr = new byte[13];
        Be(ihdr, 0, w); Be(ihdr, 4, h); ihdr[8] = 8; ihdr[9] = 2;   // 8 bits, truecolor
        Chunk(png, "IHDR", ihdr);
        Chunk(png, "IDAT", raw.ToArray());
        Chunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    static void Be(byte[] b, int at, int v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; Be(len, 0, data.Length); s.Write(len);
        var t = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(t); s.Write(data);
        uint c = Crc(Crc(0xFFFFFFFF, t), data) ^ 0xFFFFFFFF;
        var cb = new byte[4]; Be(cb, 0, (int)c); s.Write(cb);
    }

    static readonly uint[] crcTable = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    static uint Crc(uint c, byte[] data) { foreach (var b in data) c = crcTable[(c ^ b) & 0xFF] ^ (c >> 8); return c; }

    // ---- clipboard -------------------------------------------------------------------------------------------

    /// <summary>
    /// Puts a picture on the clipboard twice over: as a device-independent bitmap, which every app pastes, and as
    /// PNG, which browsers, chat apps and image editors prefer.
    /// </summary>
    public static bool ToClipboard(Shot s, byte[] png, bool remember = true)
    {
        if (!Win32.ClipboardOpen()) return false;
        try
        {
            Win32.EmptyClipboard();
            int stride = s.W * 4, size = sizeof(BITMAPINFOHEADER) + stride * s.H;
            nint dib = Win32.GlobalAlloc(Win32.GMEM_MOVEABLE, (nuint)size);
            byte* p = dib == 0 ? null : (byte*)Win32.GlobalLock(dib);
            if (p == null) { Log.W("capture", "no memory for the clipboard's copy"); return false; }
            *(BITMAPINFOHEADER*)p = new BITMAPINFOHEADER { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = s.W, biHeight = s.H, biPlanes = 1, biBitCount = 32, biSizeImage = (uint)(stride * s.H) };
            byte* rows = p + sizeof(BITMAPINFOHEADER);
            fixed (byte* src = s.Bgra)
                for (int y = 0; y < s.H; y++) Buffer.MemoryCopy(src + (s.H - 1 - y) * stride, rows + y * stride, stride, stride);   // a DIB is bottom row first
            Win32.GlobalUnlock(dib);
            Win32.SetClipboardData(Win32.CF_DIB, dib);
            if (png != null)
            {
                nint m = Win32.GlobalAlloc(Win32.GMEM_MOVEABLE, (nuint)png.Length);
                nint to = m == 0 ? 0 : Win32.GlobalLock(m);
                if (to != 0) { Marshal.Copy(png, 0, to, png.Length); Win32.GlobalUnlock(m); Win32.SetClipboardData(Win32.RegisterClipboardFormatW("PNG"), m); }
            }
            if (!remember) Win32.NotInHistory();
            return true;
        }
        finally { Win32.CloseClipboard(); }
    }

    // ---- windows under the pointer ---------------------------------------------------------------------------

    /// <summary>The visible top-level windows, front to back, by the bounds they're drawn at (no invisible resize border).</summary>
    public static List<RECT> Windows(nint skipFrom = 0)
    {
        var list = new List<RECT>();
        uint me = (uint)Environment.ProcessId;
        var handles = new List<nint>();
        var gc = GCHandle.Alloc(handles);
        try { EnumWindows(&Collect, GCHandle.ToIntPtr(gc)); } finally { gc.Free(); }
        foreach (var hwnd in handles)
        {
            if (!Win32.IsWindowVisible(hwnd) || Win32.IsIconic(hwnd) || Win32.IsCloaked(hwnd)) continue;
            Win32.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == me) continue;   // Isola's own windows: the island's is mostly see-through
            if (Win32.ClassName(hwnd) is "Progman" or "WorkerW") continue;   // the desktop: clicking it takes the screen instead
            RECT r;
            if (Win32.DwmGetWindowAttribute(hwnd, 9 /*DWMWA_EXTENDED_FRAME_BOUNDS*/, &r, (uint)sizeof(RECT)) != 0 && !Win32.GetWindowRect(hwnd, out r)) continue;
            if (r.Width < 8 || r.Height < 8) continue;
            list.Add(r);
        }
        return list;
    }

    [UnmanagedCallersOnly]
    static int Collect(nint hwnd, nint state)
    {
        ((List<nint>)GCHandle.FromIntPtr(state).Target!).Add(hwnd);
        return 1;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
    }

    [LibraryImport("user32.dll")] private static partial nint GetDC(nint h);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint h, nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint dc, nint o);
    [LibraryImport("gdi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool BitBlt(nint dst, int x, int y, int w, int h, nint src, int sx, int sy, uint rop);
    [LibraryImport("gdi32.dll")] private static partial nint CreateDIBSection(nint dc, BITMAPINFOHEADER* bi, uint usage, out nint bits, nint section, uint offset);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumWindows(delegate* unmanaged<nint, nint, int> cb, nint state);
}
