using System.IO.Compression;
using System.Numerics;
using System.Text;
using Isola.App;
using Isola.Shell;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Isola.Render;

/// <summary>
/// The emoji panel's pictures. Windows 11 builds each emoji out of gradients and shapes every time it draws one, 5 to 8
/// ms apiece whatever draws them: a screenful took half a second to open and froze it at every turn of the wheel. So
/// they're drawn on threads of their own, once, kept in a file for the next time, and the island's thread only ever
/// shows pictures that are ready. One that isn't yet is a faint dot for a moment.
/// </summary>
public sealed class EmojiTiles : IDisposable
{
    /// <summary>A tile's side and the emoji in it, in DIPs.</summary>
    public const float Side = 31, Size = 23;
    /// <summary>One is ready: draw again (called from another thread).</summary>
    public Action Ready = () => { };
    /// <summary>Not now: a game is in front, the rest can be drawn ahead later.</summary>
    public Func<bool> Hold = () => false;
    /// <summary>Tests that look at pictures: each drawn when it's asked for.</summary>
    internal static bool AtOnce;

    readonly string folder;
    readonly int keep;
    readonly Dictionary<string, (ID2D1Bitmap1 bmp, int used, double since)> ready = new();
    readonly Queue<(string text, int px, byte[] bits)> arrived = new();
    readonly List<string> missing = new(), wanted = new();   // wanted: what this frame lacked, nearest the top first
    readonly HashSet<string> busy = new();
    readonly object gate = new();
    int px, frame, generation, workers; float scale; double now; bool first;
    EmojiStore store;
    volatile bool stop, filling;

    public EmojiTiles(string folder, int keep = 420) { this.folder = folder; this.keep = keep; }

    internal int ReadyCount => ready.Count;
    internal int DrawnForTest;   // how many were drawn rather than read

    static int PxOf(float scale) => (int)MathF.Ceiling(Side * scale);

    /// <summary>Before a frame that draws some: takes in what's arrived.</summary>
    public void Begin(ID2D1DeviceContext ctx, float scale, double now)
    {
        this.now = now; frame++;
        int want = PxOf(scale);
        if (want != px || generation != Gfx.Generation) { Forget(); generation = Gfx.Generation; Sized(scale); }
        lock (gate)
            while (arrived.Count > 0)
            {
                var (text, at, bits) = arrived.Dequeue();
                if (at != px || ready.ContainsKey(text)) continue;
                ready[text] = (Upload(ctx, bits), frame, now);
            }
        missing.Clear();
    }

    void Sized(float s) { scale = s; px = PxOf(s); first = true; lock (gate) { store = new EmojiStore(folder, px); wanted.Clear(); arrived.Clear(); } }

    unsafe ID2D1Bitmap1 Upload(ID2D1DeviceContext ctx, byte[] bits)
    {
        fixed (byte* p = bits)
            return ctx.CreateBitmap(new SizeI(px, px), (nint)p, (uint)px * 4, new BitmapProperties1(
                new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96 * scale, 96 * scale, BitmapOptions.None));
    }

    /// <summary>Draws one centered at a point, <paramref name="size"/> DIPs high, or asks for it.</summary>
    public void Draw(Canvas c, string text, float cx, float cy, float size, float alpha = 1)
    {
        if (!ready.TryGetValue(text, out var t))
        {
            if (AtOnce) ready[text] = t = (Upload(c.C, Render(text)), frame, now - 1);
            else
            {
                missing.Add(text);
                c.Circle(cx, cy, size * 0.36f, Col.White.A(0.05f * alpha));
                return;
            }
        }
        if (t.used != frame) ready[text] = (t.bmp, frame, t.since);
        // in out of its dot, quickly; one that was there when the panel opened just is
        float a = alpha * (first ? 1 : Math.Clamp((float)(now - t.since) / 0.12f, 0.15f, 1));
        float side = Side * size / Size;
        c.C.DrawBitmap(t.bmp, new Vortice.RawRectF(cx - side / 2, cy - side / 2, cx + side / 2, cy + side / 2), a,
            Math.Abs(size - Size) < 0.01f ? Vortice.Direct2D1.InterpolationMode.Linear : Vortice.Direct2D1.InterpolationMode.HighQualityCubic, null, null);
    }
    /// <summary>One is still fading in: another frame is needed.</summary>
    public bool Fading => !first && ready.Values.Any(t => t.used == frame && now - t.since < 0.12);

    /// <summary>After the frame: what it lacked is asked for, and nothing scrolled past still is.</summary>
    public void End(bool panelNew)
    {
        if (!panelNew) first = false;
        lock (gate)
        {
            wanted.Clear();
            // each once: a section's icon is often in the grid under it too, and one may have come in during this frame
            var asked = new HashSet<string>(busy); foreach (var a in arrived) if (a.px == px) asked.Add(a.text);
            foreach (var m in missing) if (asked.Add(m)) wanted.Add(m);
            int most = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
            while (workers < Math.Min(most, wanted.Count)) { workers++; new Thread(Work) { IsBackground = true, Name = "emoji", Priority = ThreadPriority.BelowNormal }.Start(); }
        }
        if (ready.Count > keep) Trim(keep * 3 / 4);
    }

    /// <summary>The panel closed: what it last showed stays for the next opening, the rest goes.</summary>
    public void Rest() { lock (gate) wanted.Clear(); Trim(140); }

    void Trim(int to)
    {
        foreach (var k in ready.OrderBy(t => t.Value.used).Take(ready.Count - to).Where(t => t.Value.used != frame).Select(t => t.Key).ToList()) { ready[k].bmp.Dispose(); ready.Remove(k); }
    }

    void Forget() { foreach (var t in ready.Values) t.bmp.Dispose(); ready.Clear(); }

    void Work()
    {
        Pen pen = null;
        try
        {
            while (!stop)
            {
                string text; EmojiStore from; int at; float s;
                lock (gate)
                {
                    if (wanted.Count == 0) { workers--; return; }
                    text = wanted[0]; wanted.RemoveAt(0); busy.Add(text);
                    from = store; at = px; s = scale;
                }
                byte[] bits = null;
                try
                {
                    bits = from.Read(text);
                    if (bits == null) { if (pen?.Px != at) { pen?.Dispose(); pen = new Pen(at, s); } bits = pen.Draw(text); Interlocked.Increment(ref DrawnForTest); from.Write(text, bits); }
                }
                catch (Exception ex) { Log.D("emoji", $"couldn't draw one: {ex.Message}"); bits = new byte[at * at * 4]; }   // left blank rather than asked for on every frame
                lock (gate) { busy.Remove(text); arrived.Enqueue((text, at, bits)); }
                Ready();
            }
            lock (gate) workers--;
        }
        finally { pen?.Dispose(); }
    }

    byte[] Render(string text)
    {
        if (store.Read(text) is { } have) return have;
        using var pen = new Pen(px, scale);
        var bits = pen.Draw(text); store.Write(text, bits);
        return bits;
    }

    /// <summary>
    /// Draws the ones not kept yet, one after another at the lowest priority, so the next time all of them are there.
    /// About ten seconds of one core, once for each screen scale.
    /// </summary>
    public void Fill(float scale, IEnumerable<string> texts)
    {
        if (filling || stop) return;
        filling = true;
        new Thread(() =>
        {
            try
            {
                int at = PxOf(scale), n = 0; EmojiStore s;
                lock (gate) s = store != null && px == at ? store : new EmojiStore(folder, at);
                var left = texts.Where(t => !s.Has(t)).ToList();
                if (left.Count == 0) return;
                using var pen = new Pen(at, scale);
                foreach (var t in left)
                {
                    while (!stop && Hold()) Thread.Sleep(2000);
                    if (stop) return;
                    if (s.Has(t)) continue;
                    s.Write(t, pen.Draw(t)); n++;
                }
                Log.D("emoji", $"drew {n} emoji ahead at {at} px");
            }
            catch (Exception ex) { Log.D("emoji", "drawing ahead stopped: " + ex.Message); }
            finally { filling = false; }
        }) { IsBackground = true, Name = "emoji ahead", Priority = ThreadPriority.Lowest }.Start();
    }

    public void Dispose() { stop = true; lock (gate) wanted.Clear(); Forget(); }

    /// <summary>Draws emoji into memory, on whichever thread owns it: nothing of the island's device or the GPU.</summary>
    sealed class Pen : IDisposable
    {
        public readonly int Px;
        readonly ID2D1Factory1 factory; readonly Vortice.WIC.IWICImagingFactory wic; readonly Vortice.WIC.IWICBitmap page;
        readonly ID2D1RenderTarget target; readonly ID2D1DeviceContext ctx; readonly IDWriteTextFormat fmt; readonly ID2D1SolidColorBrush ink;

        public Pen(int px, float scale)
        {
            Px = px;
            factory = D2D1.D2D1CreateFactory<ID2D1Factory1>(Vortice.Direct2D1.FactoryType.SingleThreaded);
            wic = new Vortice.WIC.IWICImagingFactory();
            page = wic.CreateBitmap((uint)px, (uint)px, Vortice.WIC.PixelFormat.Format32bppPBGRA, Vortice.WIC.BitmapCreateCacheOption.CacheOnLoad);
            target = factory.CreateWicBitmapRenderTarget(page, new RenderTargetProperties());
            ctx = target.QueryInterface<ID2D1DeviceContext>();
            ctx.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
            fmt = Gfx.DWrite.CreateTextFormat("Segoe UI Emoji", Size * scale);
            fmt.WordWrapping = WordWrapping.NoWrap;
            ink = ctx.CreateSolidColorBrush(new Color4(1, 1, 1, 1));
        }

        public byte[] Draw(string text)
        {
            using var l = Gfx.DWrite.CreateTextLayout(text, fmt, 4000, 4000);
            var m = l.Metrics;
            ctx.BeginDraw(); ctx.Clear(new Color4(0, 0, 0, 0));
            ctx.DrawTextLayout(new Vector2((Px - m.WidthIncludingTrailingWhitespace) / 2, (Px - m.Height) / 2), l, ink, DrawTextOptions.EnableColorFont);
            ctx.EndDraw().CheckError();
            var bits = new byte[Px * Px * 4];
            page.CopyPixels((uint)(Px * 4), bits);
            return bits;
        }

        public void Dispose() { ink.Dispose(); fmt.Dispose(); ctx.Dispose(); target.Dispose(); page.Dispose(); wic.Dispose(); factory.Dispose(); }
    }
}

/// <summary>
/// The pictures already drawn, for one size: a file of them one after another, each with what it's of. Added to and
/// never changed, so a crash or a power cut costs at most the one being written. Another version of Windows' emoji
/// font starts another file.
/// </summary>
sealed class EmojiStore
{
    readonly object gate = new();
    readonly string file; readonly int size;
    readonly Dictionary<string, (long at, int len)> index = new();
    long end;

    public EmojiStore(string folder, int px)
    {
        size = px * px * 4;
        if (folder == null) return;
        try
        {
            var font = new FileInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "seguiemj.ttf"));
            string stamp = $"{(font.Exists ? font.Length : 0):x}";
            Directory.CreateDirectory(folder);
            file = Path.Combine(folder, $"emoji-{stamp}-{px}.bin");
            var old = new DirectoryInfo(folder).GetFiles("emoji-*.bin").Where(f => f.FullName != file).OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            // an older font's, and sizes beyond the last few screens'
            foreach (var f in old.Where((f, i) => i >= 3 || !f.Name.StartsWith($"emoji-{stamp}-", StringComparison.Ordinal))) try { f.Delete(); } catch { }
            if (!File.Exists(file)) return;
            using var s = File.OpenRead(file); using var r = new BinaryReader(s);
            while (s.Position + 6 <= s.Length)
            {
                int name = r.ReadUInt16(), len = r.ReadInt32();
                if (name is 0 or > 200 || len <= 0 || len > size + 1000 || s.Position + name + len > s.Length) break;   // cut short: written over from here
                index[Encoding.UTF8.GetString(r.ReadBytes(name))] = (s.Position, len);
                s.Position += len; end = s.Position;
            }
        }
        catch (Exception ex) { Log.D("emoji", "the drawn emoji can't be kept: " + ex.Message); file = null; }
    }

    public bool Has(string text) { lock (gate) return index.ContainsKey(text); }

    public byte[] Read(string text)
    {
        try
        {
            lock (gate)
            {
                if (file == null || !index.TryGetValue(text, out var e)) return null;
                using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                s.Position = e.at;
                var packed = new byte[e.len]; s.ReadExactly(packed);
                using var z = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress);
                var bits = new byte[size]; z.ReadExactly(bits);
                return bits;
            }
        }
        catch { lock (gate) index.Remove(text); return null; }   // damaged: drawn again
    }

    public void Write(string text, byte[] bits)
    {
        if (file == null) return;
        try
        {
            var m = new MemoryStream();
            using (var z = new DeflateStream(m, CompressionLevel.Fastest, true)) z.Write(bits);
            var name = Encoding.UTF8.GetBytes(text); var packed = m.ToArray();
            lock (gate)
            {
                if (index.ContainsKey(text)) return;
                using var s = new FileStream(file, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                s.Position = end; s.SetLength(end);
                using var w = new BinaryWriter(s);
                w.Write((ushort)name.Length); w.Write(packed.Length); w.Write(name); w.Write(packed); w.Flush();
                index[text] = (end + 6 + name.Length, packed.Length);
                end = s.Position;
            }
        }
        catch (Exception ex) { Log.D("emoji", "a drawn emoji wasn't kept: " + ex.Message); }
    }
}
