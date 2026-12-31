using System.Numerics;
using System.Runtime.InteropServices;
using Isola.App;
using Isola.Native;
using Vortice.Direct2D1;
using Windows.UI.Composition;

namespace Isola.Render;

/// <summary>
/// Sea glass: the desktop behind the pill, blurred, under the island's own drawing. Windows does the blur (the host
/// backdrop brush, the one behind its own acrylic), in a second composition target under the window's DirectComposition
/// one, clipped to the pill's rounded shape, so a frame costs a clip update and nothing is captured or read back.
/// Anything failing leaves the island as it was, solid.
/// </summary>
public sealed unsafe class SeaGlass : IDisposable
{
    readonly Compositor compositor;
    readonly CompositionTarget target;
    readonly ContainerVisual root;
    readonly Pane pane; Pane second;

    readonly nint hwnd;

    SeaGlass(nint hwnd)
    {
        this.hwnd = hwnd;
        EnsureDispatcherQueue();
        compositor = new Compositor();
        target = CreateTarget(compositor, hwnd);
        int on = 1;
        Win32.DwmSetWindowAttribute(hwnd, DWMWA_USE_HOSTBACKDROPBRUSH, &on, 4);
        root = compositor.CreateContainerVisual();
        root.RelativeSizeAdjustment = Vector2.One;
        pane = new Pane(compositor, root);
        target.Root = root;
    }

    /// <summary>The glass for a window, or null when Windows can't give it (logged; the island stays solid).</summary>
    public static SeaGlass For(nint hwnd)
    {
        try { var g = new SeaGlass(hwnd); Log.I("glass", "on"); return g; }
        catch (Exception ex) { Log.E("glass", "Windows' backdrop isn't available; the island stays solid", ex); return null; }
    }

    /// <summary>One more piece of the same glass, with a shape and an opacity of its own: what hangs under the strip. Made when it's first asked for.</summary>
    public Pane Second => second ??= new Pane(compositor, root);
    /// <summary>That piece isn't there now; never having been, it isn't made for this.</summary>
    public void NoSecond() => second?.Place(0, 0, 0, 0, 0, 0);

    /// <summary>The glass itself.</summary>
    public Pane First => pane;
    public void Place(float x, float y, float w, float h, float radius, float opacity) => pane.Place(x, y, w, h, radius, opacity);

    /// <summary>A piece of the glass: Windows' backdrop, clipped to a shape.</summary>
    public sealed class Pane
    {
        readonly Compositor compositor;
        readonly SpriteVisual sprite;
        readonly CompositionRoundedRectangleGeometry shape;
        readonly CompositionGeometricClip clip;
        CompositionPathGeometry path;
        string pathKey;
        Vector4 last = new(-1);
        float lastRadius = -1, lastOpacity = -1;

        internal Pane(Compositor c, ContainerVisual root)
        {
            compositor = c;
            sprite = c.CreateSpriteVisual();
            sprite.RelativeSizeAdjustment = Vector2.One;
            sprite.Brush = c.CreateHostBackdropBrush();
            shape = c.CreateRoundedRectangleGeometry();
            shape.Size = Vector2.Zero;
            sprite.Clip = clip = c.CreateGeometricClip(shape);
            root.Children.InsertAtTop(sprite);
        }
        /// <summary>Where the glass is, in the window's pixels, and how much of it shows (0 hides it).</summary>
        public void Place(float x, float y, float w, float h, float radius, float opacity)
        {
            if (clip.Geometry != shape) { clip.Geometry = shape; DropPath(); }
            var box = new Vector4(x, y, w, h);
            if (box != last) { shape.Offset = new Vector2(x, y); shape.Size = new Vector2(Math.Max(0, w), Math.Max(0, h)); last = box; }
            if (radius != lastRadius) { shape.CornerRadius = new Vector2(radius, radius); lastRadius = radius; }
            if (opacity != lastOpacity) { sprite.Opacity = Math.Clamp(opacity, 0, 1); lastOpacity = opacity; }
        }

        /// <summary>
        /// The glass in any shape (the notch, with its ears), given as a Direct2D geometry in the window's pixels. The
        /// shape is handed over only when <paramref name="key"/> changes: Windows copies it, so a moving shape costs one
        /// small path a frame and a still one nothing.
        /// </summary>
        public void PlaceShape(Func<ID2D1Geometry> geometry, string key, float opacity)
        {
            if (key != pathKey || clip.Geometry != path)
            {
                using var g = geometry();
                var made = compositor.CreatePathGeometry(GeometrySource.Path(g));
                clip.Geometry = made;
                path?.Dispose();
                path = made; pathKey = key;
                last = new(-1);
            }
            if (opacity != lastOpacity) { sprite.Opacity = Math.Clamp(opacity, 0, 1); lastOpacity = opacity; }
        }

        void DropPath() { path?.Dispose(); path = null; pathKey = null; }
        internal void Dispose() { DropPath(); sprite.Dispose(); }
    }

    /// <summary>
    /// One more pane, in any shape: the blur with a light tint, a bright line along its outer edge and a soft shade
    /// around it. The glass between arranged windows, drawn by Windows' composition alone: a moving outline costs one
    /// small path a frame, and a sheet as big as the screens has no picture to keep.
    /// </summary>
    public Slab AddSlab() => new(compositor, root);

    public sealed class Slab
    {
        readonly Compositor compositor; readonly ContainerVisual box; readonly SpriteVisual blur;
        readonly CompositionPathGeometry around, inside;
        readonly CompositionSpriteShape tint, line; readonly CompositionSpriteShape[] shade;
        float opacity = -1, scale = -1; bool? see;

        static Windows.UI.Color Of(byte a, byte v) => Windows.UI.Color.FromArgb(a, v, v, v);

        internal Slab(Compositor c, ContainerVisual root)
        {
            compositor = c;
            box = c.CreateContainerVisual(); box.RelativeSizeAdjustment = Vector2.One; box.Opacity = 0;
            // never without a shape, not for a moment: a clip that has none yet brings Windows 10's compositor down, and
            // with it the whole screen for some seconds (Windows 11 takes it for nothing)
            using (var none = Gfx.D2DFactory.CreateRectangleGeometry(new Vortice.RawRectF(-20, -20, -10, -10))) { around = c.CreatePathGeometry(GeometrySource.Path(none)); inside = c.CreatePathGeometry(GeometrySource.Path(none)); }
            ShapeVisual Shapes() { var v = c.CreateShapeVisual(); v.RelativeSizeAdjustment = Vector2.One; box.Children.InsertAtTop(v); return v; }
            var under = Shapes();
            shade = new[] { 26, 18, 12 }.Select(a => { var s = c.CreateSpriteShape(around); s.StrokeBrush = c.CreateColorBrush(Of((byte)a, 0)); s.StrokeLineJoin = CompositionStrokeLineJoin.Round; under.Shapes.Add(s); return s; }).ToArray();
            blur = c.CreateSpriteVisual(); blur.RelativeSizeAdjustment = Vector2.One; blur.Brush = c.CreateHostBackdropBrush(); blur.Clip = c.CreateGeometricClip(inside);
            box.Children.InsertAtTop(blur);
            var over = Shapes();
            tint = c.CreateSpriteShape(inside); over.Shapes.Add(tint);
            line = c.CreateSpriteShape(around); line.StrokeBrush = c.CreateColorBrush(Of(150, 255)); over.Shapes.Add(line);
            root.Children.InsertAtTop(box);
        }

        /// <summary>Both outlines are there: Windows 10's compositor doesn't survive one that isn't.</summary>
        internal bool Shaped => around.Path != null && inside.Path != null;

        /// <param name="outline">its outer edge</param>
        /// <param name="holed">the same without what's cut out of it</param>
        /// <param name="glass">false: Windows draws no blur now, and the pane is a plain one</param>
        public void Shape(ID2D1Geometry outline, ID2D1Geometry holed, float k, bool glass)
        {
            around.Path = GeometrySource.Path(outline); inside.Path = GeometrySource.Path(holed);
            if (k != scale) { scale = k; line.StrokeThickness = MathF.Max(1, k); shade[0].StrokeThickness = 3 * k; shade[1].StrokeThickness = 6.5f * k; shade[2].StrokeThickness = 11 * k; }
            if (glass != see) { see = glass; blur.IsVisible = glass; tint.FillBrush = compositor.CreateColorBrush(glass ? Of(46, 255) : Of(235, 74)); }
        }
        public void Fade(float to) { if (to != opacity) box.Opacity = Math.Clamp(opacity = to, 0, 1); }
    }

    /// <summary>
    /// Whether Windows draws its blur at all: transparency effects on, and the energy saver off (it turns them off by
    /// its own route, which the transparency switch doesn't report; Windows' own acrylic checks both). Without them
    /// the backdrop comes out flat, so Sea glass waits, greyed out, and the island stays solid. Replaceable in tests.
    /// </summary>
    public static Func<bool> Effects = ReadEffects;
    /// <summary>Called (on any thread) when either changes, so the island and Settings look again.</summary>
    public static event Action EffectsChanged;
    static Windows.UI.ViewManagement.UISettings ui;
    static volatile bool transparency = true, saver;
    static bool effectsRead;
    static bool ReadEffects()
    {
        if (!effectsRead)
        {
            effectsRead = true;
            try
            {
                ui = new Windows.UI.ViewManagement.UISettings();
                transparency = ui.AdvancedEffectsEnabled;
                ui.AdvancedEffectsEnabledChanged += (s, _) => { try { transparency = s.AdvancedEffectsEnabled; EffectsChanged?.Invoke(); } catch { } };
            }
            catch (Exception ex) { transparency = false; Log.E("glass", "couldn't read Windows' transparency effects", ex); }
            try
            {
                saver = Windows.System.Power.PowerManager.EnergySaverStatus == Windows.System.Power.EnergySaverStatus.On;
                Windows.System.Power.PowerManager.EnergySaverStatusChanged += (_, _) =>
                {
                    try { saver = Windows.System.Power.PowerManager.EnergySaverStatus == Windows.System.Power.EnergySaverStatus.On; EffectsChanged?.Invoke(); } catch { }
                };
            }
            catch (Exception ex) { Log.E("glass", "couldn't read the energy saver", ex); }
        }
        return transparency && !saver && !Gfx.NoBlur;
    }

    internal static void Recheck() { try { EffectsChanged?.Invoke(); } catch { } }

    /// <summary>Why the glass can't show right now, for Settings (null when it can); <paramref name="brief"/> for a menu.</summary>
    public static string Why(bool brief = false) => Effects() ? null
        : Gfx.NoBlur ? (brief ? "Windows can't blur here" : "Windows can't blur on this display (no graphics driver, or a remote session)")
        : !transparency ? (brief ? "Needs transparency effects" : "Needs transparency effects: Settings -> Personalization -> Colors")
        : saver ? (brief ? "Off with energy saver" : "Waits while the energy saver is on")
        : "Needs transparency effects";

    public void Dispose()
    {
        try { target.Root = null; pane.Dispose(); second?.Dispose(); root.Dispose(); target.Dispose(); compositor.Dispose(); } catch { }
        // and the window stops asking Windows for what's behind it
        int off = 0;
        try { Win32.DwmSetWindowAttribute(hwnd, DWMWA_USE_HOSTBACKDROPBRUSH, &off, 4); } catch { }
    }

    /// <summary>
    /// Windows' composition takes a free-form shape only as a Windows.Graphics.IGeometrySource2D whose
    /// IGeometrySource2DInterop hands over a Direct2D geometry (what Win2D's geometries are). This is that object, made
    /// by hand: two small vtables over a block of native memory holding the geometry, so nothing managed is pinned or
    /// called back into once Windows has it.
    /// </summary>
    static class GeometrySource
    {
        static readonly Guid IID_IUnknown = new("00000000-0000-0000-C000-000000000046");
        static readonly Guid IID_IInspectable = new("AF86E2E0-B12D-4C6A-9C5A-D7AA65101E90");
        static readonly Guid IID_IAgileObject = new("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90");
        static readonly Guid IID_IGeometrySource2D = new("CAFF7902-670C-4181-A624-DA977203B845");
        static readonly Guid IID_IGeometrySource2DInterop = new("0657AF73-53FD-47CF-84FF-C8492D2A80A3");
        const int E_NOINTERFACE = unchecked((int)0x80004002), E_POINTER = unchecked((int)0x80004003);

        struct Obj { public void** Source; public void** Interop; public int Refs; public nint Geometry; }
        static void** sourceV, interopV;

        public static CompositionPath Path(ID2D1Geometry g)
        {
            Init();
            var o = (Obj*)NativeMemory.AllocZeroed((nuint)sizeof(Obj));
            o->Source = sourceV; o->Interop = interopV; o->Refs = 1;
            o->Geometry = g.NativePointer; Marshal.AddRef(o->Geometry);
            try
            {
                var src = WinRT.MarshalInterface<Windows.Graphics.IGeometrySource2D>.FromAbi((nint)o);
                return new CompositionPath(src);
            }
            finally { Release((Obj*)o); }
        }

        static void Init()
        {
            if (sourceV != null) return;
            var sv = (void**)NativeMemory.Alloc((nuint)(6 * sizeof(void*)));
            sv[0] = (delegate* unmanaged[Stdcall]<Obj*, Guid*, void**, int>)&SourceQI;
            sv[1] = (delegate* unmanaged[Stdcall]<Obj*, uint>)&SourceAddRef;
            sv[2] = (delegate* unmanaged[Stdcall]<Obj*, uint>)&SourceRelease;
            sv[3] = (delegate* unmanaged[Stdcall]<Obj*, uint*, Guid**, int>)&GetIids;
            sv[4] = (delegate* unmanaged[Stdcall]<Obj*, nint*, int>)&GetRuntimeClassName;
            sv[5] = (delegate* unmanaged[Stdcall]<Obj*, int*, int>)&GetTrustLevel;
            var iv = (void**)NativeMemory.Alloc((nuint)(5 * sizeof(void*)));
            iv[0] = (delegate* unmanaged[Stdcall]<nint, Guid*, void**, int>)&InteropQI;
            iv[1] = (delegate* unmanaged[Stdcall]<nint, uint>)&InteropAddRef;
            iv[2] = (delegate* unmanaged[Stdcall]<nint, uint>)&InteropRelease;
            iv[3] = (delegate* unmanaged[Stdcall]<nint, nint*, int>)&GetGeometry;
            iv[4] = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)&TryGetGeometryUsingFactory;
            interopV = iv; sourceV = sv;
        }

        static Obj* FromInterop(nint p) => (Obj*)(p - sizeof(void*));
        static uint Release(Obj* o)
        {
            int n = System.Threading.Interlocked.Decrement(ref o->Refs);
            if (n == 0) { Marshal.Release(o->Geometry); NativeMemory.Free(o); }
            return (uint)n;
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
        static int SourceQI(Obj* o, Guid* iid, void** ppv)
        {
            if (ppv == null) return E_POINTER;
            if (*iid == IID_IUnknown || *iid == IID_IInspectable || *iid == IID_IGeometrySource2D || *iid == IID_IAgileObject) *ppv = &o->Source;
            else if (*iid == IID_IGeometrySource2DInterop) *ppv = &o->Interop;
            else { *ppv = null; return E_NOINTERFACE; }
            System.Threading.Interlocked.Increment(ref o->Refs);
            return 0;
        }
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
        static uint SourceAddRef(Obj* o) => (uint)System.Threading.Interlocked.Increment(ref o->Refs);
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
        static uint SourceRelease(Obj* o) => Release(o);
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
        static int GetIids(Obj* o, uint* count, Guid** iids) { *count = 0; *iids = null; return 0; }
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
        static int GetRuntimeClassName(Obj* o, nint* name) { *name = 0; return 0; }
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
        static int GetTrustLevel(Obj* o, int* level) { *level = 0; return 0; }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
        static int InteropQI(nint p, Guid* iid, void** ppv)
        {
            var o = FromInterop(p);
            if (ppv == null) return E_POINTER;
            if (*iid == IID_IUnknown || *iid == IID_IInspectable || *iid == IID_IGeometrySource2D || *iid == IID_IAgileObject) *ppv = &o->Source;
            else if (*iid == IID_IGeometrySource2DInterop) *ppv = &o->Interop;
            else { *ppv = null; return E_NOINTERFACE; }
            System.Threading.Interlocked.Increment(ref o->Refs);
            return 0;
        }
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
        static uint InteropAddRef(nint p) => (uint)System.Threading.Interlocked.Increment(ref FromInterop(p)->Refs);
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
        static uint InteropRelease(nint p) => Release(FromInterop(p));
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
        static int GetGeometry(nint p, nint* geometry)
        {
            if (geometry == null) return E_POINTER;
            var g = FromInterop(p)->Geometry; Marshal.AddRef(g); *geometry = g; return 0;
        }
        // "the geometry made with this factory, if it can be": no, so Windows asks GetGeometry
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
        static int TryGetGeometryUsingFactory(nint p, nint factory, nint* geometry) { if (geometry != null) *geometry = 0; return 0; }
    }

    // ---- Windows' interop: a composition target for a plain window, and the thread's dispatcher queue it needs

    const uint DWMWA_USE_HOSTBACKDROPBRUSH = 17;
    static readonly Guid IID_ICompositorDesktopInterop = new("29E691FA-4567-4DCA-B319-D0F207EB6807");

    static CompositionTarget CreateTarget(Compositor c, nint hwnd)
    {
        nint unk = ((WinRT.IWinRTObject)c).NativeObject.ThisPtr;
        var iid = IID_ICompositorDesktopInterop;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unk, in iid, out nint interop));
        try
        {
            // ICompositorDesktopInterop::CreateDesktopWindowTarget(HWND, BOOL isTopmost, IDesktopWindowTarget**): not
            // topmost, so it sits under the DirectComposition target the island draws into
            var create = (delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)(*(void***)interop)[3];
            nint t;
            Marshal.ThrowExceptionForHR(create(interop, hwnd, 0, &t));
            try { return Windows.UI.Composition.Desktop.DesktopWindowTarget.FromAbi(t); }
            finally { Marshal.Release(t); }
        }
        finally { Marshal.Release(interop); }
    }

    static nint queueController;
    static void EnsureDispatcherQueue()
    {
        if (queueController != 0 || Windows.System.DispatcherQueue.GetForCurrentThread() != null) return;
        var o = new DispatcherQueueOptions { dwSize = sizeof(DispatcherQueueOptions), threadType = 2 /* current thread */, apartmentType = 0 /* none */ };
        Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(o, out queueController));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DispatcherQueueOptions { public int dwSize, threadType, apartmentType; }

    [DllImport("CoreMessaging.dll")]
    static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);
}
