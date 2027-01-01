using System.Runtime.InteropServices;
using Isola.App;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Vortice.Mathematics;
using Box = Isola.Render.Box;

namespace Isola.Arrange;

/// <summary>
/// The ready-made layouts, small, in a panel at the top of the screen a window is dragged on: let go over a place in one
/// of them, it goes there. Where things are in it is worked out here, in DIPs from the panel's corner, apart from its window.
/// </summary>
public sealed class PickerShape
{
    public readonly Screen Screen; public readonly IReadOnlyList<Cell[]> All; public readonly float W, H, Top;
    readonly float tileW, tileH;
    internal const float Pad = 12, Between = 10, Radius = 20, TileRadius = Radius - Pad, In = 4, Gap = 3;

    /// <param name="top">how far under the screen's upper edge it hangs, in DIPs</param>
    public PickerShape(Screen s, float top)
    {
        Screen = s; Top = top; All = Layouts.For(s.Work);
        bool upright = s.Work.Height > s.Work.Width;
        (tileW, tileH) = upright ? (46, 74) : (96, 62);
        W = 2 * Pad + All.Count * tileW + (All.Count - 1) * Between; H = 2 * Pad + tileH;
        // a small screen, or one at a large scale
        float room = s.Work.Width / s.Scale - 24;
        if (W > room) { tileW -= (W - room) / All.Count; W = room; }
    }

    public Box Tile(int i) => new(Pad + i * (tileW + Between), Pad, tileW, tileH);
    public Box Place(int i, int cell)
    {
        var t = Tile(i).Inset(In); var c = All[i][cell]; float w = t.W + Gap, h = t.H + Gap;
        float x = t.X + w * c.L / 12, y = t.Y + h * c.T / 12;
        return new Box(x, y, t.X + w * c.R / 12 - Gap - x, t.Y + h * c.B / 12 - Gap - y);
    }

    /// <summary>The panel on the screen, in pixels.</summary>
    public RECT On
    {
        get { int w = Screen.Px(W), x = Screen.Bounds.Left + (Screen.Bounds.Width - w) / 2, y = Screen.Bounds.Top + Screen.Px(Top); return new RECT(x, y, x + w, y + Screen.Px(H)); }
    }
    (float x, float y) To(POINT p) { var r = On; return ((p.X - r.Left) / Screen.Scale, (p.Y - r.Top) / Screen.Scale); }

    /// <summary>The place under the pointer, or the nearest one anywhere on the panel: a finger covers what it's on, and there's no dead stripe between two.</summary>
    public (int layout, int cell)? At(POINT p)
    {
        var (x, y) = To(p);
        for (int i = 0; i < All.Count; i++)
        {
            var t = Tile(i); float l = i == 0 ? 0 : t.X - Between / 2, r = i == All.Count - 1 ? W : t.Right + Between / 2;   // (the gap between two layouts too: the preview would blink on the way across)
            if (!new Box(l, 0, r - l, H).Contains(x, y)) continue;
            float Away(Box b) => Math.Max(Math.Max(b.X - x, x - b.Right), 0) + Math.Max(Math.Max(b.Y - y, y - b.Bottom), 0);
            return (i, Enumerable.Range(0, All[i].Length).MinBy(c => Away(Place(i, c))));
        }
        return null;
    }

    /// <summary>
    /// Whether it's there with the pointer at a point: it comes when a window is brought up to the middle of the upper
    /// edge, and stays while the pointer is over it or just beside.
    /// </summary>
    public bool Wanted(POINT p, bool there)
    {
        var (x, y) = To(p);
        if (y < -Top - 1) return false;
        float side = there ? 48 : 0, low = there ? H + 56 : Math.Max(Math.Min(30, 114 - Top), 44 - Top);   // (under a tall notification it still takes going up to the edge)
        return x > -side && x < W + side && y < low;
    }
}

/// <summary>What shows the layouts (tests have their own).</summary>
public interface IPicker : IDisposable
{
    /// <summary>Null: it goes.</summary>
    void Show(PickerShape shape, (int layout, int cell)? over);
    /// <returns>whether something in it still moves</returns>
    bool Step(double dt);
}

/// <summary>The panel's window. The held window is in the hand, so nothing here is clicked: the pointer is only looked at.</summary>
public sealed unsafe partial class PickerWindow : IPicker
{
    const string Class = "Isola.Layouts"; const float Margin = 26;
    static bool registered;
    readonly Func<Config> cfg; readonly Func<Color4> accent; readonly Action<nint, bool> window; readonly Func<RECT, bool> covers; bool solid;
    readonly Canvas canvas = new(); readonly Animator anim = new(); readonly Spring shown; readonly Dictionary<(int, int), Spring> lit = new();
    nint hwnd; Surface surface; SeaGlass glass; bool glassFailed, leaving, dirty; PickerShape shape;

    static readonly SpringSpec In = new(0.24, 1), Out = new(0.15, 1), Light = new(0.13, 1);

    public PickerWindow(Func<Config> cfg, Func<Color4> accent, Action<nint, bool> window, Func<RECT, bool> solid) { this.cfg = cfg; this.accent = accent; this.window = window; covers = solid; shown = anim.Make(0, In, 0.004); }

    public void Show(PickerShape s, (int layout, int cell)? over)
    {
        if (s == null) { if (!leaving && hwnd != 0) { leaving = true; shown.To(0, Out); dirty = true; } return; }
        if (shape == null || shape.Screen != s.Screen) { Close(); shape = s; if (!Make()) return; }
        else if (shape.Top != s.Top) { shape = s; var r = s.On; int m = s.Screen.Px(Margin); Win32.SetWindowPos(hwnd, 0, r.Left - m, r.Top - above, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE); }
        if (leaving || shown.Target == 0) { leaving = false; shown.To(1, In); dirty = true; }
        for (int i = 0; i < s.All.Count; i++) for (int c = 0; c < s.All[i].Length; c++) At(i, c).To(over is { } o && o.layout == i && o.cell == c ? 1 : 0);
    }
    Spring At(int i, int c) => lit.TryGetValue((i, c), out var s) ? s : lit[(i, c)] = anim.Make(0, Light);

    bool Make()
    {
        nint inst = Win32.GetModuleHandleW(null);
        if (!registered)
            fixed (char* name = Class)
            {
                var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &Proc, hInstance = inst, lpszClassName = name };
                Win32.RegisterClassExW(&wc); registered = true;
            }
        var r = shape.On; solid = covers(r); int m = shape.Screen.Px(Margin); int up = above = Math.Min(m, r.Top - shape.Screen.Bounds.Top);
        hwnd = Win32.CreateWindowExW(Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_TOPMOST | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE, Class, "Isola layouts", Win32.WS_POPUP,
            r.Left - m, r.Top - up, r.Width + 2 * m, r.Height + up + m, 0, 0, inst, 0);
        if (hwnd == 0) return false;
        SetLayeredWindowAttributes(hwnd, 0, 255, 2);
        window(hwnd, true);
        at = new Box(m / shape.Screen.Scale, up / shape.Screen.Scale, shape.W, shape.H);
        surface = new Surface(hwnd, r.Width + 2 * m, r.Height + up + m) { Dpi = 96 * shape.Screen.Scale, Queue = SettingsWindow.FrameQueue };
        dirty = true; Draw();
        Win32.ShowWindow(hwnd, 4 /*SW_SHOWNOACTIVATE*/);
        return true;
    }
    Box at; int above;   // how much of its window is over the panel, for the shadow

    [UnmanagedCallersOnly] static nint Proc(nint h, uint m, nint w, nint l) => m == 0x84 ? -1 : Win32.DefWindowProcW(h, m, w, l);

    public bool Step(double dt)
    {
        if (hwnd == 0) return false;
        bool moving = anim.Step(dt);
        if (moving || dirty) Draw();
        if (leaving && shown.Value < 0.02) { Close(); return false; }
        return moving || leaving;
    }

    void Draw()
    {
        dirty = false;
        var c = canvas; c.Begin(surface.Begin()); c.Mono = cfg().Theme == "ink";
        try
        {
            float a = Math.Clamp((float)shown.Value, 0, 1), s = shape.Screen.Scale; var (b, k) = Coming(at, a, !cfg().ReduceMotion);
            bool see = !solid && SeaGlass.Effects() && !glassFailed;
            if (see && glass == null) { glass = SeaGlass.For(hwnd); glassFailed = glass == null; see = glass != null; }
            glass?.Place(b.X * s, b.Y * s, b.W * s, b.H * s, PickerShape.Radius * k * s, see ? a : 0);
            Paint(c, shape, b, k, a, see, accent(), (i, n) => (float)At(i, n).Value);
        }
        catch (Exception ex) { Log.E("arrange", "drawing the layouts failed", ex); }
        finally { surface.End(); }
    }

    /// <summary>Where it is on its way in: it comes down out of the edge it hangs from. With Reduce motion it only fades.</summary>
    internal static (Box at, float scale) Coming(Box at, float a, bool animated)
    {
        float still = animated ? 1 - a : 0, k = 1 - 0.03f * still;
        return (new Box(at.CX - at.W * k / 2, at.Y - still * 8, at.W * k, at.H * k), k);
    }

    /// <param name="lit">how much each place is lit</param>
    internal static void Paint(Canvas c, PickerShape shape, Box b, float k, float a, bool see, Color4 accent, Func<int, int, float> lit)
    {
        var was = c.C.Transform;
        c.C.Transform = System.Numerics.Matrix3x2.CreateScale(k) * System.Numerics.Matrix3x2.CreateTranslation(b.X, b.Y) * was;
        c.Push(null, a);
        var all = new Box(0, 0, shape.W, shape.H);
        c.Fill(all, ClipView.Back(see), PickerShape.Radius);
        c.Stroke(all.Inset(0.5f), Col.White.A(0.14f), PickerShape.Radius - 0.5f, 1);
        var on = Col.Legible(accent, 0.42f);
        for (int i = 0; i < shape.All.Count; i++)
        {
            float any = 0; for (int n = 0; n < shape.All[i].Length; n++) any = Math.Max(any, lit(i, n));
            c.Fill(shape.Tile(i), Col.White.A(0.05f + 0.05f * any), PickerShape.TileRadius);
            for (int n = 0; n < shape.All[i].Length; n++)
                c.Fill(shape.Place(i, n), Col.Mix(Col.White.A(0.20f), on, Math.Clamp(lit(i, n), 0, 1)), PickerShape.TileRadius - PickerShape.In);
        }
        c.Pop(); c.C.Transform = was;
    }

    void Close()
    {
        glass?.Dispose(); glass = null; surface?.Dispose(); surface = null;
        if (hwnd != 0) { window(hwnd, false); Win32.DestroyWindow(hwnd); }
        hwnd = 0; shape = null; leaving = false; shown.Snap(0); foreach (var s in lit.Values) s.Snap(0);
    }
    public void Dispose() => Close();

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);
}
