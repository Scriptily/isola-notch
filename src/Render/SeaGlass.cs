using System.Numerics;
using System.Runtime.InteropServices;
using Isola.App;
using Isola.Native;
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
    readonly SpriteVisual sprite;
    readonly CompositionRoundedRectangleGeometry shape;
    Vector4 last = new(-1);
    float lastRadius = -1, lastOpacity = -1;

    SeaGlass(nint hwnd)
    {
        EnsureDispatcherQueue();
        compositor = new Compositor();
        target = CreateTarget(compositor, hwnd);
        int on = 1;
        Win32.DwmSetWindowAttribute(hwnd, DWMWA_USE_HOSTBACKDROPBRUSH, &on, 4);
        sprite = compositor.CreateSpriteVisual();
        sprite.RelativeSizeAdjustment = Vector2.One;
        sprite.Brush = compositor.CreateHostBackdropBrush();
        shape = compositor.CreateRoundedRectangleGeometry();
        shape.Size = Vector2.Zero;
        sprite.Clip = compositor.CreateGeometricClip(shape);
        target.Root = sprite;
    }

    /// <summary>The glass for a window, or null when Windows can't give it (logged; the island stays solid).</summary>
    public static SeaGlass For(nint hwnd)
    {
        try { var g = new SeaGlass(hwnd); Log.I("glass", "on"); return g; }
        catch (Exception ex) { Log.E("glass", "Windows' backdrop isn't available; the island stays solid", ex); return null; }
    }

    /// <summary>Where the glass is, in the window's pixels, and how much of it shows (0 hides it).</summary>
    public void Place(float x, float y, float w, float h, float radius, float opacity)
    {
        var box = new Vector4(x, y, w, h);
        if (box != last) { shape.Offset = new Vector2(x, y); shape.Size = new Vector2(Math.Max(0, w), Math.Max(0, h)); last = box; }
        if (radius != lastRadius) { shape.CornerRadius = new Vector2(radius, radius); lastRadius = radius; }
        if (opacity != lastOpacity) { sprite.Opacity = Math.Clamp(opacity, 0, 1); lastOpacity = opacity; }
    }

    /// <summary>
    /// Whether Windows draws its blur at all: transparency effects on, and no energy saver turning them off. Without
    /// them the backdrop comes out flat, so the island stays solid. Replaceable in tests.
    /// </summary>
    public static Func<bool> Effects = ReadEffects;
    static Windows.UI.ViewManagement.UISettings ui;
    static volatile bool effects = true;
    static bool effectsRead;
    static bool ReadEffects()
    {
        if (effectsRead) return effects;
        effectsRead = true;
        try
        {
            ui = new Windows.UI.ViewManagement.UISettings();
            effects = ui.AdvancedEffectsEnabled;
            ui.AdvancedEffectsEnabledChanged += (s, _) => { try { effects = s.AdvancedEffectsEnabled; } catch { } };
        }
        catch (Exception ex) { effects = false; Log.E("glass", "couldn't read Windows' transparency effects", ex); }
        return effects;
    }

    public void Dispose()
    {
        try { target.Root = null; sprite.Dispose(); target.Dispose(); compositor.Dispose(); } catch { }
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
