using System.Numerics;
using System.Runtime.InteropServices;
using Isola.App;
using Isola.Native;
using Isola.Render;
using Vortice.Direct2D1;
using D2D = Vortice.Mathematics;

namespace Isola.Arrange;

/// <summary>Where a pane goes that shows a place on the screen.</summary>
public readonly record struct ZonePane(float L, float T, float R, float B, float Radius, float Opacity);

/// <summary>What the glass is drawn on (tests have their own).</summary>
public interface IGlass : IDisposable
{
    /// <param name="holes">the windows it goes around: they stay seen</param>
    /// <param name="still">it's at rest</param>
    void Show(IReadOnlyList<Goo.Drop> drops, IEnumerable<RECT> holes, float round, float scale, float opacity, ZonePane? zone, bool still = false);
    /// <summary>Right under that window.</summary>
    void Under(nint h);
    void Hide();
}

/// <summary>
/// A window with nothing in it but the glass between windows (how much it covers: <see cref="GlassArea"/>). It takes no clicks and no keyboard, and is
/// kept right under the window it's about, so it never covers one.
/// </summary>
public sealed unsafe partial class GlassSheet : IGlass
{
    const string Class = "Isola.Glass";
    static bool registered;
    readonly nint hwnd; readonly SeaGlass glass; readonly SeaGlass.Slab pane, zone;
    readonly Action<nint, bool> window; readonly Func<RECT, bool> solid;
    readonly Goo goo = new(); readonly List<Goo.Drop> last = new(); readonly List<RECT> lastHoles = new(); ZonePane? lastZone; bool shown; bool? lastSee;
    List<Vector2[]> lines = new(); RECT glassAt, area; long judged; nint under;

    /// <param name="window">told of the window as it comes and goes</param>
    /// <param name="solid">whether what's behind it mustn't show through there (a game)</param>
    public static GlassSheet Make(Action<nint, bool> window, Func<RECT, bool> solid)
    {
        var s = new GlassSheet(window, solid);
        if (s.glass != null) return s;
        s.Dispose(); return null;
    }

    GlassSheet(Action<nint, bool> window, Func<RECT, bool> solid)
    {
        this.window = window; this.solid = solid;
        nint inst = Win32.GetModuleHandleW(null);
        if (!registered)
            fixed (char* name = Class)
            {
                var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &Proc, hInstance = inst, lpszClassName = name };
                Win32.RegisterClassExW(&wc); registered = true;
            }
        hwnd = Win32.CreateWindowExW(Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE, Class, "Isola", Win32.WS_POPUP, 0, 0, 1, 1, 0, 0, inst, 0);
        if (hwnd == 0) { Log.W("arrange", $"the glass's window couldn't be made ({Marshal.GetLastPInvokeError()})"); return; }
        SetLayeredWindowAttributes(hwnd, 0, 255, 2 /*LWA_ALPHA*/);
        window(hwnd, true);
        glass = SeaGlass.For(hwnd);
        if (glass == null) return;
        pane = glass.AddSlab(); zone = glass.AddSlab();   // (the place it would get lies over the rims of what's under it)
    }

    /// <summary>Everything in it is drawn anew when it's somewhere else.</summary>
    bool Cover(RECT need, bool still)
    {
        var to = GlassArea.Of(need, shown ? area : null, still, new Isola.Shell.RealDisplays().Monitors().Select(m => Win32.MonitorRect(m.Handle)).ToList());
        if (to.Equals(area)) return false;
        area = to; judged = 0;
        Win32.SetWindowPos(hwnd, 0, to.Left, to.Top, to.Width, to.Height, Win32.SWP_NOACTIVATE | Win32.SWP_NOZORDER);
        return true;
    }

    static RECT Bounds(List<Vector2[]> lines, float more)
    {
        float l = float.MaxValue, t = float.MaxValue, r = float.MinValue, b = float.MinValue;
        foreach (var line in lines) foreach (var p in line) { l = Math.Min(l, p.X); t = Math.Min(t, p.Y); r = Math.Max(r, p.X); b = Math.Max(b, p.Y); }
        return l > r ? default : new((int)MathF.Floor(l - more), (int)MathF.Floor(t - more), (int)MathF.Ceiling(r + more), (int)MathF.Ceiling(b + more));
    }

    [UnmanagedCallersOnly] static nint Proc(nint h, uint m, nint w, nint l) => m == 0x84 /*WM_NCHITTEST*/ ? -1 /*HTTRANSPARENT*/ : Win32.DefWindowProcW(h, m, w, l);

    public void Show(IReadOnlyList<Goo.Drop> drops, IEnumerable<RECT> holes, float round, float scale, float opacity, ZonePane? place, bool still = false)
    {
        var cut = holes.ToList();
        bool anew = drops.Count > 0 && !(last.SequenceEqual(drops) && lastHoles.SequenceEqual(cut));
        if (anew)
        {
            last.Clear(); last.AddRange(drops); lastHoles.Clear(); lastHoles.AddRange(cut);
            goo.Set(drops);
            lines = goo.Lines(MathF.Max(3, 3.5f * scale)); glassAt = Bounds(lines, 2 * scale);
        }
        RECT need = drops.Count > 0 ? glassAt : default;
        if (place is { } pl) { var q = new RECT((int)pl.L - 2, (int)pl.T - 2, (int)pl.R + 3, (int)pl.B + 3); need = need.Width > 0 ? GlassArea.Both(need, q) : q; }
        if (need.Width > 0 && Cover(need, still)) { anew = drops.Count > 0; lastZone = null; }
        // looked at again as the glass goes over the screen, but not with every frame
        long now = Environment.TickCount64;
        if (lastSee is not { } see || judged == 0 || now - judged > 400 || still)
        {
            judged = now; see = !solid(area) && SeaGlass.Effects();
            if (see != lastSee) { lastSee = see; anew = drops.Count > 0; lastZone = null; }
        }
        int x = area.Left, y = area.Top;
        if (anew)
        {
            using var around = Path(lines, new(x, y)); using var inside = Cut(around, cut, new(x, y), round * scale);
            pane.Shape(around, inside, scale, see);
        }
        pane.Fade(drops.Count == 0 ? 0 : opacity);
        if (place is { } z)
        {
            if (lastZone is not { } was || was with { Opacity = z.Opacity } != z)
            {
                using var g = Gfx.D2DFactory.CreateRoundedRectangleGeometry(new RoundedRectangle(new System.Drawing.RectangleF(z.L - x, z.T - y, z.R - z.L, z.B - z.T), z.Radius, z.Radius));
                zone.Shape(g, g, scale, see);
            }
            zone.Fade(z.Opacity);
        }
        else zone.Fade(0);
        lastZone = place;
        if (!shown) { shown = true; Win32.ShowWindow(hwnd, 4 /*SW_SHOWNOACTIVATE*/); if (under != 0) Below(under); }
    }

    internal static ID2D1PathGeometry Path(List<Vector2[]> lines, Vector2 o)
    {
        var g = Gfx.D2DFactory.CreatePathGeometry();
        using var s = g.Open();
        s.SetFillMode(Vortice.Direct2D1.FillMode.Alternate);
        foreach (var l in lines)
        {
            s.BeginFigure(l[0] - o, FigureBegin.Filled);
            for (int i = 1; i < l.Length; i++) s.AddLine(l[i] - o);
            s.EndFigure(FigureEnd.Closed);
        }
        s.Close();
        return g;
    }

    /// <summary>Without the windows in it. One after the other: windows lie over each other, and what's in two of them is no less in one.</summary>
    internal static ID2D1Geometry Cut(ID2D1PathGeometry from, List<RECT> holes, Vector2 o, float round)
    {
        ID2D1Geometry left = from;
        foreach (var h in holes)
        {
            using var hole = Gfx.D2DFactory.CreateRoundedRectangleGeometry(new RoundedRectangle(new System.Drawing.RectangleF(h.Left - o.X, h.Top - o.Y, h.Width, h.Height), round, round));
            var less = Gfx.D2DFactory.CreatePathGeometry();
            using (var s = less.Open()) { left.CombineWithGeometry(hole, CombineMode.Exclude, s); s.Close(); }
            if (left != from) left.Dispose();
            left = less;
        }
        return left;
    }

    public void Under(nint h)
    {
        under = h;
        if (shown && Win32.GetWindow(h, 2 /*GW_HWNDNEXT*/) != hwnd) Below(h);
    }
    void Below(nint h) => Win32.SetWindowPos(hwnd, h, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | 0x200 /*SWP_NOOWNERZORDER*/);

    public void Hide()
    {
        if (!shown) return;
        shown = false; pane.Fade(0); zone.Fade(0); Win32.ShowWindow(hwnd, 0);
    }

    public void Dispose()
    {
        glass?.Dispose();
        if (hwnd != 0) { window(hwnd, false); Win32.DestroyWindow(hwnd); }
    }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);
}
