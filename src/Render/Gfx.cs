using Isola.App;
using Isola.Native;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using Vortice.WIC;
using D2DFactory = Vortice.Direct2D1.ID2D1Factory1;
using FeatureLevel = Vortice.Direct3D.FeatureLevel;

namespace Isola.Render;

/// <summary>
/// The process-wide GPU objects: a D3D11 device on the low-power adapter, the
/// Direct2D device over it, DirectWrite, WIC and DirectComposition. When the device
/// is lost (driver update, GPU reset, a hybrid-GPU switch) <see cref="Recover"/>
/// rebuilds it and each surface rebuilds its swap chain on the next frame; nothing
/// has to restart.
///
/// The device comes in lanes (<see cref="Lane"/>): the island draws on the main one,
/// and every other kind of window (Settings, the clipboard panel, setup, capture, the recording controls)
/// on one of its own, made the first time that window draws. Two windows presenting
/// in the same refresh from one device made the second Present wait about 6 ms, until
/// close to the next refresh (whichever window went second, on any GPU), so with the
/// island animating, Settings drew every other refresh while it scrolled. On devices
/// of their own, both present at once. <see cref="Device"/> and the rest are the lane
/// being drawn now: a surface enters its lane in Begin and leaves it in End.
/// </summary>
public static class Gfx
{
    /// <summary>One D3D11 device with its Direct2D device and DirectComposition device.</summary>
    public sealed class Lane
    {
        public string Name;
        public ID3D11Device Device;
        public IDXGIDevice DxgiDevice;
        public ID2D1Device D2DDevice;
        public IDCompositionDevice DComp;
        public int Generation;
        /// <summary>Its own device couldn't be made: it draws on the main lane's (not its own to release).</summary>
        public bool Borrowed;
    }

    static Lane main, cur;
    static int generations;
    public static ID3D11Device Device => cur?.Device;
    public static IDXGIDevice DxgiDevice => cur?.DxgiDevice;
    public static D2DFactory D2DFactory { get; private set; }
    public static ID2D1Device D2DDevice => cur?.D2DDevice;
    public static IDWriteFactory DWrite { get; private set; }
    public static IWICImagingFactory Wic { get; private set; }

    /// <summary>
    /// Decodes an image held in memory and hands its first frame to <paramref name="use"/>.
    ///
    /// The bytes go to WIC as its own memory stream over a pinned copy, never as
    /// a .NET Stream: Vortice wraps a .NET stream in a managed COM object, and
    /// WIC can release that object after .NET has disposed it ("Shadow
    /// SharpGen.Runtime.IUnknown is dead"), which ends the process. Media apps
    /// opening and closing sessions every few hundred milliseconds (a website
    /// autoplaying previews) made that race real. Everything is decoded on load
    /// and released before the bytes are unpinned.
    /// </summary>
    public static T DecodeImage<T>(byte[] data, Func<IWICBitmapFrameDecode, T> use)
    {
        var pin = System.Runtime.InteropServices.GCHandle.Alloc(data, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            using var stream = Wic.CreateStream();
            stream.Initialize(data).CheckError();   // WIC reads this array in place: it stays pinned until all is released
            using var dec = Wic.CreateDecoderFromStream(stream, DecodeOptions.CacheOnLoad);
            using var frame = dec.GetFrame(0);
            return use(frame);
        }
        finally { pin.Free(); }
    }
    public static IDCompositionDevice DComp => cur?.DComp;
    public static IDXGIFactory2 DxgiFactory { get; private set; }
    /// <summary>Which device the lane being drawn is on: changes when a device is made again (and differs between lanes).</summary>
    public static int Generation => cur?.Generation ?? 0;
    /// <summary>The lane being drawn on, by name (null: the island's), for what keeps its pictures by it: one made on a device can't be drawn on another.</summary>
    public static string On => cur == main ? null : cur?.Name;
    /// <summary>
    /// The lane of the clipboard panel and of the window switcher's lower layer. The two are hardly ever moving at once, and
    /// each device takes memory.
    /// </summary>
    public const string Beside = "Isola.Beside";
    /// <summary>The lane the island draws on.</summary>
    public static Lane Main => main;
    /// <summary>Draw on this lane (null: the main one) until <see cref="Leave"/>.</summary>
    public static void Enter(Lane l) => cur = l ?? main;
    public static void Leave() => cur = main;

    static readonly Dictionary<string, Lane> lanes = new();
    /// <summary>
    /// A kind of window's own lane (by its window class), made the first time it's asked for, on the same GPU as the
    /// main one (WARP if that's what the main one is), and kept: making a device takes tens of milliseconds, too
    /// long to pay every time a capture opens. If it can't be made, the window draws on the main lane as before.
    /// </summary>
    public static Lane LaneFor(string name)
    {
        if (string.IsNullOrEmpty(name) || main == null) return main;
        if (lanes.TryGetValue(name, out var l)) return l;
        lanes[name] = l = new Lane { Name = name };
        try { Build(l); Log.I("gfx", $"{name} draws on a device of its own (generation {l.Generation})"); }
        catch (Exception ex) { Borrow(l); Log.W("gfx", $"{name} couldn't have a device of its own; it shares the island's: " + ex.Message); }
        return l;
    }

    /// <summary>A lane made over the main lane's GPU (its adapter, or WARP).</summary>
    static void Build(Lane l)
    {
        var levels = new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 };
        ID3D11Device dev;
        if (Software) D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Warp, DeviceCreationFlags.BgraSupport, levels, out dev).CheckError();
        else
        {
            using var ad = main.DxgiDevice.GetAdapter();
            D3D11.D3D11CreateDevice(ad, DriverType.Unknown, DeviceCreationFlags.BgraSupport, levels, out dev).CheckError();
        }
        l.Device = dev;
        l.DxgiDevice = dev.QueryInterface<IDXGIDevice>();
        l.D2DDevice = D2DFactory.CreateDevice(l.DxgiDevice);
        l.DComp = DCompositionCreate(l.DxgiDevice);
        l.Borrowed = false;
        l.Generation = ++generations;
    }

    static void Borrow(Lane l)
    {
        l.Device = main.Device; l.DxgiDevice = main.DxgiDevice; l.D2DDevice = main.D2DDevice; l.DComp = main.DComp;
        l.Generation = main.Generation; l.Borrowed = true;
    }

    static void Release(Lane l)
    {
        if (l.Borrowed) { l.Device = null; l.DxgiDevice = null; l.D2DDevice = null; l.DComp = null; return; }
        try { l.DComp?.Dispose(); } catch { }
        try { l.D2DDevice?.Dispose(); } catch { }
        try { l.DxgiDevice?.Dispose(); } catch { }
        try { l.Device?.Dispose(); } catch { }
        l.DComp = null; l.D2DDevice = null; l.DxgiDevice = null; l.Device = null;
    }

    /// <summary>Give back the memory every lane's driver keeps for later (idle).</summary>
    public static void Trim()
    {
        foreach (var l in lanes.Values.Prepend(main))
        {
            if (l == null || l.Borrowed || l.DxgiDevice == null) continue;
            try { using var d3 = l.DxgiDevice.QueryInterfaceOrNull<IDXGIDevice3>(); d3?.Trim(); } catch { }
        }
    }
    public static string AdapterName { get; private set; } = "?";
    /// <summary>Software rendering (tests, or a machine with no usable GPU).</summary>
    public static bool Warp { get; private set; }
    /// <summary>Drawing on the processor (Windows' WARP), asked for or fallen back to: no GPU to do it.</summary>
    public static bool Software { get; internal set; }
    /// <summary>
    /// The screen is drawn by one of Windows' own adapters (the Basic Render Driver on a PC still waiting for its
    /// graphics driver or in a virtual machine, the Remote Display Adapter over Remote Desktop). DWM doesn't blur
    /// there: acrylic lets the desktop through sharp and the host backdrop comes out black, so Settings goes solid
    /// and Sea glass waits. Never set for the software renderer tests ask for.
    /// </summary>
    public static bool NoBlur { get; internal set; }
    static bool warpAsked;

    /// <summary>Only the imaging factory (tests decode images without a GPU device).</summary>
    public static void InitImaging() => Wic ??= new IWICImagingFactory();

    public static void Init(bool warp = false)
    {
        Warp = warpAsked = warp;
        D2DFactory ??= D2D1.D2D1CreateFactory<D2DFactory>(Vortice.Direct2D1.FactoryType.SingleThreaded);
        DWrite ??= Vortice.DirectWrite.DWrite.DWriteCreateFactory<IDWriteFactory>(Vortice.DirectWrite.FactoryType.Shared);
        Wic ??= new IWICImagingFactory();
        // once: the Store version's replace question draws with it before the island starts
        if (main == null) CreateDevice();
    }

    /// <summary>
    /// The island is tiny 2D work, so it draws on the power-saving GPU, as long as that GPU drives a screen. A
    /// laptop set to use its discrete GPU for the display (a MUX switch, Advanced Optimus) has its panel on the
    /// discrete one: drawn on the integrated GPU, every frame was copied across to it, and Present waited about
    /// 6 ms for the copy, so a 120 Hz scroll got a new frame only every other refresh. Then it draws on the GPU
    /// the screens are on (which is powered up for them anyway).
    /// </summary>
    static IDXGIAdapter1 PickAdapter()
    {
        using var f6 = DxgiFactory.QueryInterfaceOrNull<IDXGIFactory6>();
        if (f6 == null) return null;
        var found = new List<(IDXGIAdapter1 a, string name, bool screens)>();
        for (uint i = 0; f6.EnumAdapterByGpuPreference(i, GpuPreference.MinimumPower, out IDXGIAdapter1 a).Success; i++)
        {
            var d = a.Description1;
            if ((d.Flags & AdapterFlags.Software) != 0) { a.Dispose(); continue; }
            bool screens = a.EnumOutputs(0, out IDXGIOutput o).Success;
            o?.Dispose();
            found.Add((a, d.Description, screens));
        }
        if (found.Count == 0) return null;
        Log.I("gfx", "GPUs, most power-saving first: " + string.Join("; ", found.Select(f => f.name + (f.screens ? " (drives a screen)" : " (no screen)"))));
        var pick = found.FirstOrDefault(f => f.screens);
        if (pick.a == null) pick = found[0];
        foreach (var f in found) if (!ReferenceEquals(f.a, pick.a)) f.a.Dispose();
        return pick.a;
    }

    static void CreateDevice()
    {
        DxgiFactory = DXGI.CreateDXGIFactory2<IDXGIFactory2>(false);
        IDXGIAdapter1 adapter = null;
        if (!Warp)
        {
            try { adapter = PickAdapter(); }
            catch (Exception ex) { Log.W("gfx", "GPU preference query failed, using default adapter: " + ex.Message); }
        }
        var levels = new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 };
        ID3D11Device dev = null;
        Log.First("gfx", Warp ? "opening the software renderer" : "opening the graphics card");
        if (Warp)
        {
            D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Warp, DeviceCreationFlags.BgraSupport, levels, out dev).CheckError();
            AdapterName = "WARP"; Software = true;
        }
        else
        {
            var r = D3D11.D3D11CreateDevice(adapter, adapter == null ? DriverType.Hardware : DriverType.Unknown, DeviceCreationFlags.BgraSupport, levels, out dev);
            if (r.Failure)
            {
                Log.W("gfx", $"hardware device failed 0x{r.Code:X8}; falling back to WARP");
                D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Warp, DeviceCreationFlags.BgraSupport, levels, out dev).CheckError();
                AdapterName = "WARP (fallback)"; Software = true;
            }
            else { AdapterName = adapter?.Description1.Description ?? "default"; Software = false; }
        }
        adapter?.Dispose();
        main ??= new Lane { Name = "main" };
        main.Device = dev;
        main.DxgiDevice = dev.QueryInterface<IDXGIDevice>();
        main.D2DDevice = D2DFactory.CreateDevice(main.DxgiDevice);
        main.DComp = DCompositionCreate(main.DxgiDevice);
        main.Generation = ++generations;
        cur = main;
        bool noBlur = false;
        if (!warpAsked)
        {
            try { using var ad = main.DxgiDevice.GetAdapter(); noBlur = Software || ad.Description.VendorId == 0x1414; }
            catch { noBlur = Software; }
        }
        if (noBlur != NoBlur) { NoBlur = noBlur; if (noBlur) Log.I("gfx", "Windows' own display adapter: no blur, so Settings is solid and Sea glass waits"); SeaGlass.Recheck(); }
        // a lane sharing the main device has to follow it to the new one
        foreach (var l in lanes.Values) if (l.Borrowed) Borrow(l);
        Log.I("gfx", $"device ready on {AdapterName} (generation {main.Generation})");
    }

    static IDCompositionDevice DCompositionCreate(IDXGIDevice dxgi)
    {
        return Vortice.DirectComposition.DComp.DCompositionCreateDevice<IDCompositionDevice>(dxgi);
    }

    public static bool IsDeviceLost(int hr) =>
        hr == unchecked((int)0x887A0005) /*REMOVED*/ || hr == unchecked((int)0x887A0007) /*RESET*/ ||
        hr == unchecked((int)0x887A0020) /*DRIVER_INTERNAL*/ || hr == unchecked((int)0x8899000C) /*D2DERR_RECREATE_TARGET*/;

    /// <summary>The lane being drawn lost its device: make it again (the main lane, or a lane of its own).</summary>
    public static void Recover(string why)
    {
        if (cur != null && cur != main && !cur.Borrowed)
        {
            var l = cur;
            Log.W("gfx", $"recovering {l.Name}'s GPU device: " + why);
            Release(l);
            try { Build(l); Log.I("gfx", $"{l.Name}'s device ready (generation {l.Generation})"); }
            catch (Exception ex) { Borrow(l); Log.W("gfx", $"{l.Name} couldn't have its device again; it shares the island's: " + ex.Message); }
            return;
        }
        Log.W("gfx", "recovering GPU device: " + why);
        if (main != null) Release(main);
        for (int i = 0; ; i++)
        {
            try { CreateDevice(); return; }
            catch (Exception ex)
            {
                // During a driver install the adapter can be missing for a few
                // seconds. Fall back to WARP rather than leaving the island dead.
                if (i >= 3) { Log.E("gfx", "device recreation keeps failing; using WARP", ex); Warp = true; CreateDevice(); return; }
                Thread.Sleep(500 * (i + 1));
            }
        }
    }
}

/// <summary>
/// One window's drawing surface: a composition swap chain (premultiplied alpha,
/// so the island is a true per-pixel-alpha overlay with nothing redirected
/// through GDI), its Direct2D context, and the DirectComposition visual that
/// puts it on the window. Rebuilt transparently after a device loss.
/// </summary>
public sealed class Surface : IDisposable
{
    public readonly nint Hwnd;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public float Dpi { get; set; } = 96;
    public ID2D1DeviceContext Ctx { get; private set; }
    public nint FrameWaitHandle { get; private set; }

    IDXGIOutput output; nint outputFor; int outputGen;
    long refreshed;       // when the last wait for a refresh returned
    bool pacedByScreen;   // this frame was timed to its screen's refresh: Present needn't wait for one as well
    /// <summary>
    /// Waits for the refresh of the screen this window is on, then returns true; false when that screen isn't one
    /// this GPU drives (the caller paces as before). With two screens at different rates (a 120 Hz laptop panel
    /// and a 144 Hz monitor) Windows composes at the faster one's rate, and a window paced to that clock on the
    /// slower screen had one frame in six thrown away: a steady stutter. Paced to its own screen, each refresh
    /// shows one new frame.
    /// </summary>
    public bool WaitForScreenRefresh()
    {
        try
        {
            nint mon = Win32.MonitorFromWindow(Hwnd, 2 /* nearest */);
            if (mon != outputFor || outputGen != Gfx.Generation)
            {
                output?.Dispose(); output = null; outputFor = mon; outputGen = Gfx.Generation;
                using var adapter = Gfx.DxgiDevice.GetAdapter();
                for (uint i = 0; adapter.EnumOutputs(i, out IDXGIOutput o).Success; i++)
                {
                    if (o.Description.Monitor == mon) { output = o; break; }
                    o.Dispose();
                }
                Log.D("gfx", output != null ? $"window paced to the refresh of {output.Description.DeviceName}" : "window's screen isn't on this GPU: paced by the swap chain");
            }
            if (output == null) return false;
            output.WaitForVBlank();
            // a screen that's asleep has no refresh, and the wait returns at once: without this, an animation ran as
            // fast as the processor could
            if (System.Diagnostics.Stopwatch.GetElapsedTime(refreshed).TotalMilliseconds < 1) Thread.Sleep(8);
            refreshed = System.Diagnostics.Stopwatch.GetTimestamp();
            pacedByScreen = true;
            return true;
        }
        catch { output = null; return false; }
    }

    /// <summary>The window's other surface waited for its screen: this one's next frame needn't wait either.</summary>
    public void PacedToo() => pacedByScreen = true;
    /// <summary>Its swap chain can take a frame now.</summary>
    public bool Ready => FrameWaitHandle == 0 || PresentWaits || Win32.WaitForSingleObject(FrameWaitHandle, 0) == 0;

    IDXGISwapChain1 swap;
    IDCompositionTarget target;
    IDCompositionVisual visual;
    ID2D1Bitmap1 backbuffer;
    int generation;
    bool drawing;


    public Surface(nint hwnd, int w, int h) { Hwnd = hwnd; Width = Math.Max(1, w); Height = Math.Max(1, h); }

    /// <summary>
    /// How many frames may wait for the screen (1 unless set). Settings takes 2: on a 120 Hz laptop beside a
    /// 144 Hz TV, Windows composes at 144 and each Present, timed to the laptop's refresh, waited ~5 ms for the
    /// frame before it to be taken, so the next refresh was missed as often as not (a scroll at about 75 frames a
    /// second). With room for one more, the Present returns at once, a frame later on screen. One more buffer
    /// with it, so drawing the next frame doesn't wait for one either.
    /// </summary>
    public int Queue { get; init; } = 1;
    /// <summary>
    /// The device it draws on: unless set (the island sets the main one), a lane of its own for its kind of window
    /// (see <see cref="Gfx.Lane"/>), so a new kind of window can't quietly share the island's device again.
    /// </summary>
    public Gfx.Lane Lane { get => lane ??= Gfx.LaneFor(Win32.ClassName(Hwnd)); init => lane = value; }
    Gfx.Lane lane;
    internal static uint BuffersFor(int queue) => (uint)(Math.Clamp(queue, 1, 3) + 1);

    void Build()
    {
        Release();
        generation = Gfx.Generation;
        var desc = new SwapChainDescription1
        {
            Width = (uint)Width, Height = (uint)Height, Format = Format.B8G8R8A8_UNorm, BufferCount = BuffersFor(Queue),
            SwapEffect = SwapEffect.FlipSequential, BufferUsage = Usage.RenderTargetOutput, SampleDescription = new SampleDescription(1, 0),
            AlphaMode = Vortice.DXGI.AlphaMode.Premultiplied, Scaling = Scaling.Stretch, Flags = SwapChainFlags.FrameLatencyWaitableObject,
        };
        swap = Gfx.DxgiFactory.CreateSwapChainForComposition(Gfx.Device, desc);
        using (var s2 = swap.QueryInterface<IDXGISwapChain2>())
        {
            s2.MaximumFrameLatency = (uint)Math.Clamp(Queue, 1, 3);
            FrameWaitHandle = s2.FrameLatencyWaitableObject;
        }
        Ctx = Gfx.D2DDevice.CreateDeviceContext(DeviceContextOptions.None);
        Ctx.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;   // ClearType cannot blend over transparency
        Ctx.UnitMode = UnitMode.Pixels;
        BindBackbuffer();
        Gfx.DComp.CreateTargetForHwnd(Hwnd, true, out target).CheckError();
        Gfx.DComp.CreateVisual(out visual).CheckError();
        visual.SetContent(swap).CheckError();
        target.SetRoot(visual).CheckError();
        Gfx.DComp.Commit().CheckError();
    }

    void BindBackbuffer()
    {
        backbuffer?.Dispose();
        using var surf = swap.GetBuffer<IDXGISurface>(0);
        var props = new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
            96, 96, BitmapOptions.Target | BitmapOptions.CannotDraw);
        backbuffer = Ctx.CreateBitmapFromDxgiSurface(surf, props);
        Ctx.Target = backbuffer;
    }

    public void Resize(int w, int h)
    {
        w = Math.Max(1, w); h = Math.Max(1, h);
        if (w == Width && h == Height) return;
        Width = w; Height = h;
        if (swap == null) return;
        Ctx.Target = null; backbuffer?.Dispose(); backbuffer = null;
        var r = swap.ResizeBuffers(BuffersFor(Queue), (uint)w, (uint)h, Format.B8G8R8A8_UNorm, SwapChainFlags.FrameLatencyWaitableObject);
        if (r.Failure) { Log.W("gfx", $"ResizeBuffers 0x{r.Code:X8}; rebuilding surface"); Release(); return; }
        BindBackbuffer();
    }

    // Development only (ISOLA_BACKDROP=rrggbb): an opaque color behind the island,
    // so screenshots don't carry whatever is on the desktop underneath.
    static readonly Color4 Backdrop = int.TryParse(Environment.GetEnvironmentVariable("ISOLA_BACKDROP"), System.Globalization.NumberStyles.HexNumber, null, out int bd)
        ? new Color4(((bd >> 16) & 255) / 255f, ((bd >> 8) & 255) / 255f, (bd & 255) / 255f, 1) : new Color4(0, 0, 0, 0);

    /// <summary>Begin a frame. Coordinates are DIPs (the context's DPI is set).</summary>
    public ID2D1DeviceContext Begin()
    {
        Gfx.Enter(Lane);
        if (swap == null || generation != Gfx.Generation) Build();
        Ctx.Dpi = new Vortice.Mathematics.Size(Dpi, Dpi);
        Ctx.UnitMode = UnitMode.Dips;
        Ctx.BeginDraw();
        Ctx.Clear(Backdrop);
        drawing = true;
        return Ctx;
    }

    /// <summary>How long the last frame's EndDraw (the GPU catching up) and Present took, for the perf log.</summary>
    public double LastEndDrawMs, LastPresentMs;
    double presentAvg;
    /// <summary>
    /// Present waits for the refresh itself here: it took most of a refresh, frame after frame (with the panel on a
    /// laptop's discrete GPU it did, even for an empty frame). Then the frame loop lets Present keep the time and
    /// doesn't wait for the swap chain's ready signal as well: that signal came a refresh after Present returned,
    /// so a frame came every other refresh (72 a second on a 144 Hz screen), and scrolling looked choppy. Where
    /// Present returns at once, the signal paces as before.
    /// </summary>
    public bool PresentWaits => presentAvg > 2.5;


    /// <param name="noWait">present only if that doesn't wait for the display: otherwise the frame is dropped (another window's smooth motion comes first)</param>
    public void End(bool noWait = false)
    {
        try { EndOnLane(noWait); }
        finally { Gfx.Leave(); }
    }

    void EndOnLane(bool noWait)
    {
        if (!drawing) return;
        drawing = false;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var r = Ctx.EndDraw();
        LastEndDrawMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        if (r.Failure)
        {
            if (Gfx.IsDeviceLost(r.Code)) { Gfx.Recover($"EndDraw 0x{r.Code:X8}"); Release(); return; }
            Log.W("gfx", $"EndDraw 0x{r.Code:X8}");
        }
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        uint sync = pacedByScreen ? 0u : 1u;
        pacedByScreen = false;
        var p = swap.Present(sync, noWait ? PresentFlags.DoNotWait : PresentFlags.None);
        if (noWait && p.Code == unchecked((int)0x887A000A)) { LastPresentMs = 0; return; }   // DXGI_ERROR_WAS_STILL_DRAWING: dropped
        LastPresentMs = System.Diagnostics.Stopwatch.GetElapsedTime(t1).TotalMilliseconds;
        if (!noWait && sync == 1) presentAvg += (Math.Min(LastPresentMs, 20) - presentAvg) * 0.2;   // one that wasn't allowed to wait says nothing
        if (p.Failure && Gfx.IsDeviceLost(p.Code)) { Gfx.Recover($"Present 0x{p.Code:X8}"); Release(); }
    }

    void Release()
    {
        if (Ctx != null) Ctx.Target = null;
        backbuffer?.Dispose(); backbuffer = null;
        Ctx?.Dispose(); Ctx = null;
        visual?.Dispose(); visual = null;
        target?.Dispose(); target = null;
        if (FrameWaitHandle != 0) { Win32.CloseHandle(FrameWaitHandle); FrameWaitHandle = 0; }
        swap?.Dispose(); swap = null;
    }

    public void Dispose() => Release();
}
