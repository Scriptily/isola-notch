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
    void Show(IReadOnlyList<Goo.Drop> drops, IEnumerable<RECT> holes, float round, float scale, float opacity, ZonePane? zone);
    /// <summary>Right under that window.</summary>
    void Under(nint h);
    void Hide();
}

/// <summary>
/// A window over all screens with nothing in it but the glass between windows. It takes no clicks and no keyboard, and is
/// kept right under the window it's about, so it never covers one.
/// </summary>
public sealed unsafe partial class GlassSheet : IGlass
{
    const string Class = "Isola.Glass";
    static bool registered;
    readonly nint hwnd; readonly SeaGlass glass; readonly SeaGlass.Slab pane, zone;
    readonly Action<nint, bool> window; readonly Func<bool> solid;
    readonly Goo goo = new(); readonly List<Goo.Drop> last = new(); readonly List<RECT> lastHoles = new(); ZonePane? lastZone; bool shown; bool? lastSee;
    int x, y, w, h; nint under;

    /// <param name="window">told of the window as it comes and goes</param>
    public static GlassSheet Make(Action<nint, bool> window, Func<bool> solid)
    {
        var s = new GlassSheet(window, solid);
        if (s.glass != null) return s;
        s.Dispose(); return null;
    }

    GlassSheet(Action<nint, bool> window, Func<bool> solid)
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
        Cover();
        glass = SeaGlass.For(hwnd);
        if (glass == null) return;
        zone = glass.AddSlab(); pane = glass.AddSlab();
    }

    /// <summary>All of the screens, but for a line at the bottom: a window that covers a screen exactly is taken for a fullscreen one.</summary>
    void Cover()
    {
        int l = Win32.GetSystemMetrics(76), t = Win32.GetSystemMetrics(77), cx = Win32.GetSystemMetrics(78), cy = Win32.GetSystemMetrics(79) - 1;
        if (l == x && t == y && cx == w && cy == h) return;
        (x, y, w, h) = (l, t, cx, cy);
        Win32.SetWindowPos(hwnd, 0, x, y, w, h, Win32.SWP_NOACTIVATE | Win32.SWP_NOZORDER);
        last.Clear(); lastZone = null;
    }

    [UnmanagedCallersOnly] static nint Proc(nint h, uint m, nint w, nint l) => m == 0x84 /*WM_NCHITTEST*/ ? -1 /*HTTRANSPARENT*/ : Win32.DefWindowProcW(h, m, w, l);

    public void Show(IReadOnlyList<Goo.Drop> drops, IEnumerable<RECT> holes, float round, float scale, float opacity, ZonePane? place)
    {
        Cover();
        bool see = !solid() && SeaGlass.Effects(); if (see != lastSee) { lastSee = see; last.Clear(); lastHoles.Clear(); lastZone = null; }
        var cut = holes.ToList();
        if (drops.Count > 0 && !(last.SequenceEqual(drops) && lastHoles.SequenceEqual(cut)))
        {
            last.Clear(); last.AddRange(drops); lastHoles.Clear(); lastHoles.AddRange(cut);
            goo.Set(drops);
            var lines = goo.Lines(MathF.Max(3, 3.5f * scale));
            using var around = Path(lines, [], 0); using var inside = Path(lines, cut, round * scale);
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

    ID2D1PathGeometry Path(List<Vector2[]> lines, List<RECT> holes, float round)
    {
        var g = Gfx.D2DFactory.CreatePathGeometry();
        using var s = g.Open(); var o = new Vector2(x, y);
        s.SetFillMode(Vortice.Direct2D1.FillMode.Alternate);
        foreach (var l in lines)
        {
            s.BeginFigure(l[0] - o, FigureBegin.Filled);
            for (int i = 1; i < l.Length; i++) s.AddLine(l[i] - o);
            s.EndFigure(FigureEnd.Closed);
        }
        foreach (var h in holes)
        {
            float a = h.Left - x, b = h.Top - y, c = h.Right - x, d = h.Bottom - y, r = Math.Min(round, Math.Min(c - a, d - b) / 2);
            void Corner(float px, float py) => s.AddArc(new ArcSegment { Point = new(px, py), Size = new D2D.Size(r, r), SweepDirection = SweepDirection.Clockwise, ArcSize = ArcSize.Small });
            s.BeginFigure(new Vector2(a + r, b), FigureBegin.Filled);
            s.AddLine(new Vector2(c - r, b)); Corner(c, b + r); s.AddLine(new Vector2(c, d - r)); Corner(c - r, d);
            s.AddLine(new Vector2(a + r, d)); Corner(a, d - r); s.AddLine(new Vector2(a, b + r)); Corner(a + r, b);
            s.EndFigure(FigureEnd.Closed);
        }
        s.Close();
        return g;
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
