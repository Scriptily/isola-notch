using System.Runtime.InteropServices;
using Isola.Native;
using Isola.Render;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Box = Isola.Render.Box;

namespace Isola.App;

/// <summary>
/// What's on screen while an area is being recorded: a thin red frame just outside it, and a small pill beside it
/// with the time, Stop and Discard, as ShareX shows. Windows leaves both out of the recording (and out of OBS and
/// every other capture), and the frame is four strips around the area rather than one window over it, so nothing
/// covers what's recorded: a window over a game makes Windows compose it, which costs frames and, with G-Sync,
/// flickers. The pill redraws once a second, for its clock.
/// </summary>
public sealed unsafe partial class RecordingControls
{
    readonly RECT area, screen;
    readonly float k;
    readonly string label;
    readonly Func<TimeSpan> elapsed;
    readonly Action stop, discard, pauseResume;
    readonly Func<bool> paused;
    readonly nint[] edges = new nint[4];
    nint pill;
    Surface surface;
    readonly Canvas canvas = new();
    RECT pillRect;
    long tick;
    string hover, pressed;
    bool closed;
    readonly List<(Box box, string id)> buttons = new();
    static RecordingControls current;

    public const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
    static readonly Color4 Red = Col.Hex(0xff3b30);

    public RecordingControls(RECT area, RECT screen, uint dpi, string label, Func<TimeSpan> elapsed, Action stop, Action discard,
                             Action pauseResume = null, Func<bool> paused = null)
    {
        this.area = area; this.screen = screen; k = Math.Max(1, dpi / 96f); this.label = label; this.elapsed = elapsed; this.stop = stop; this.discard = discard;
        this.pauseResume = pauseResume; this.paused = paused ?? (() => false);
    }

    /// <summary>The pill's size in pixels, for its width at this scale.</summary>
    public static (int w, int h) PillSize(float k) => ((int)(292 * k), (int)(44 * k));

    /// <summary>Paused or going again: the pill shows it at once.</summary>
    public void Refresh() => Draw();

    /// <summary>
    /// Where the pill goes: centered under the area, else over it, else inside its bottom edge (a whole-screen
    /// recording); always on the screen. It's left out of the recording, so inside costs nothing but the view.
    /// </summary>
    public static RECT PlacePill(RECT area, RECT screen, int w, int h, int gap)
    {
        int x = Math.Clamp(area.Left + area.Width / 2 - w / 2, screen.Left + gap, Math.Max(screen.Left + gap, screen.Right - w - gap));
        int y;
        if (area.Bottom + gap + h <= screen.Bottom - gap) y = area.Bottom + gap;
        else if (area.Top - gap - h >= screen.Top + gap) y = area.Top - gap - h;
        else y = area.Bottom - gap * 2 - h;
        y = Math.Clamp(y, screen.Top + gap, Math.Max(screen.Top + gap, screen.Bottom - h - gap));
        return new RECT(x, y, x + w, y + h);
    }

    /// <summary>The frame's four strips (top, bottom, left, right), each <paramref name="t"/> thick, just outside the area.</summary>
    /// <summary>
    /// The frame's four strips: just outside the area, but never past the edge of its screen. An area against an
    /// edge (a maximized window) gets that side drawn just inside it instead: outside, it was off screen on one side
    /// and on the next screen (a TV beside the laptop) on the other. Inside is safe, since the frame is left out of
    /// every capture.
    /// </summary>
    public static RECT[] Edges(RECT a, int t, int gap, RECT screen)
    {
        var o = new RECT(Math.Max(a.Left - gap - t, screen.Left), Math.Max(a.Top - gap - t, screen.Top),
                         Math.Min(a.Right + gap + t, screen.Right), Math.Min(a.Bottom + gap + t, screen.Bottom));
        return new[]
        {
            new RECT(o.Left, o.Top, o.Right, o.Top + t),
            new RECT(o.Left, o.Bottom - t, o.Right, o.Bottom),
            new RECT(o.Left, o.Top + t, o.Left + t, o.Bottom - t),
            new RECT(o.Right - t, o.Top + t, o.Right, o.Bottom - t),
        };
    }

    public void Show()
    {
        current = this;
        nint inst = Win32.GetModuleHandleW(null);
        if (!registered)
        {
            fixed (char* n1 = "Isola.RecordEdge")
            {
                var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &EdgeProc, hInstance = inst, lpszClassName = n1, hbrBackground = CreateSolidBrush(0x00303BFF /* BGR of #ff3b30 */) };
                Win32.RegisterClassExW(&wc);
            }
            fixed (char* n2 = "Isola.RecordPill")
            {
                var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &PillProc, hInstance = inst, lpszClassName = n2, hCursor = Win32.LoadCursorW(0, Win32.IDC_ARROW) };
                Win32.RegisterClassExW(&wc);
            }
            registered = true;
        }
        int t = Math.Max(2, (int)MathF.Round(2 * k)), gap = 1;
        // the whole screen: nothing outside it to frame
        bool full = area.Left <= screen.Left && area.Top <= screen.Top && area.Right >= screen.Right && area.Bottom >= screen.Bottom;
        if (!full)
        {
            var e = Edges(area, t, gap, screen);
            for (int i = 0; i < 4; i++)
            {
                edges[i] = Win32.CreateWindowExW(Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_TOPMOST | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE,
                    "Isola.RecordEdge", "", Win32.WS_POPUP, e[i].Left, e[i].Top, e[i].Width, e[i].Height, 0, 0, inst, 0);
                if (edges[i] == 0) continue;
                SetLayeredWindowAttributes(edges[i], 0, 255, 2);
                Win32.SetWindowDisplayAffinity(edges[i], WDA_EXCLUDEFROMCAPTURE);
                Win32.ShowWindow(edges[i], 4 /*SW_SHOWNOACTIVATE*/);
            }
        }
        var (pw, ph) = PillSize(k);
        pillRect = PlacePill(area, screen, pw, ph, (int)(10 * k));
        pill = Win32.CreateWindowExW(Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_TOPMOST | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE,
            "Isola.RecordPill", "Isola recording", Win32.WS_POPUP, pillRect.Left, pillRect.Top, pw, ph, 0, 0, inst, 0);
        if (pill != 0)
        {
            if (!Win32.SetWindowDisplayAffinity(pill, WDA_EXCLUDEFROMCAPTURE)) Log.W("record", "Windows can't leave the controls out of the recording here (Windows 10 2004 or newer is needed)");
            surface = new Surface(pill, pw, ph) { Dpi = 96 };
            Draw();
            Win32.ShowWindow(pill, 4 /*SW_SHOWNOACTIVATE*/);
        }
        tick = Ui.After(1, Tick);
    }
    static bool registered;

    void Tick()
    {
        if (closed) return;
        Draw();
        // on the second, so the clock never skips one
        double frac = elapsed().TotalSeconds % 1;
        tick = Ui.After(1.02 - frac, Tick);
    }

    public void Close()
    {
        if (closed) return;
        closed = true;
        if (current == this) current = null;
        Ui.Cancel(ref tick);
        surface?.Dispose();
        foreach (var e in edges) if (e != 0) Win32.DestroyWindow(e);
        if (pill != 0) Win32.DestroyWindow(pill);
    }

    public static string Clock(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    void Draw()
    {
        if (closed || surface == null) return;
        var ctx = surface.Begin();
        try { ctx.Clear(new Color4(0, 0, 0, 0)); Render(ctx); }
        catch (Exception ex) { Log.E("record", "drawing the controls failed", ex); }
        finally { surface.End(); }
    }

    /// <summary>The pill, drawn into any target its size (its window, or a test's bitmap).</summary>
    internal void Render(ID2D1DeviceContext ctx)
    {
        var c = canvas;
        c.Begin(ctx);
        var (w, h) = PillSize(k);
        var all = new Box(0, 0, w, h);
        float r = h / 2f, pad = 5 * k;
        c.Fill(all, Col.Gray(0.12f, 0.94f), r);
        c.Stroke(all.Inset(0.5f), Col.White.A(0.12f), r - 0.5f, 1);
        // a red dot, the time and what's being made; paused, the dot goes grey and the label says so
        bool held = paused();
        c.Circle(pad + 13 * k, h / 2f, 5 * k, held ? Col.White.A(0.45f) : Red);
        string time = Clock(elapsed());
        c.Text(time, new Box(pad + 25 * k, 0, 60 * k, h), 14 * k, Col.White.A(held ? 0.6f : 1), FontWeight.SemiBold);
        c.Text(held ? "Paused" : label, new Box(pad + 78 * k, 0, 52 * k, h), 11.5f * k, Col.White.A(0.55f), FontWeight.Medium);
        // Pause, Stop, then Discard: concentric with the pill
        buttons.Clear();
        float bs = h - 2 * pad, ir = r - pad;
        var pauseBox = new Box(w - pad - bs - 6 * k - (bs + 34 * k) - 6 * k - bs, pad, bs, bs);
        Btn(c, pauseBox, "pause", ir, Col.White.A(hover == "pause" ? 0.14f : 0.07f));
        // filled, as Stop's square is: two bars, or Segoe's solid play to go on
        if (held) c.Icon('\uf5b0', pauseBox.CX + 1 * k, pauseBox.CY, 12 * k, Col.White.A(0.92f));
        else
        {
            float bw = 3.5f * k, bh = 12 * k, g = 3.5f * k;
            c.Fill(Box.Centered(pauseBox.CX - (bw + g) / 2, pauseBox.CY, bw, bh), Col.White.A(0.92f), 1.2f * k);
            c.Fill(Box.Centered(pauseBox.CX + (bw + g) / 2, pauseBox.CY, bw, bh), Col.White.A(0.92f), 1.2f * k);
        }
        var stopBox = new Box(w - pad - bs - 6 * k - (bs + 34 * k), pad, bs + 34 * k, bs);   // room for "Stop" past its square, 6 px from Discard
        var discardBox = new Box(w - pad - bs, pad, bs, bs);
        Btn(c, stopBox, "stop", ir, Red.A(hover == "stop" ? 0.32f : 0.22f));
        float sq = 10 * k, sx = stopBox.X + 13 * k;
        c.Fill(Box.Centered(sx + sq / 2, stopBox.CY, sq, sq), Red, 2.5f * k);
        c.Text("Stop", new Box(sx + sq + 6 * k, stopBox.Y, stopBox.Right - sx - sq - 6 * k, bs), 13 * k, Col.White, FontWeight.SemiBold);
        Btn(c, discardBox, "discard", ir, Col.White.A(hover == "discard" ? 0.14f : 0.07f));
        c.Icon('', discardBox.CX, discardBox.CY, 12.5f * k, Col.White.A(0.85f));
    }

    void Btn(Canvas c, Box b, string id, float radius, Color4 fill)
    {
        buttons.Add((b, id));
        // pressed: shrinks a little, answering the click before anything else happens
        if (pressed == id) b = Box.Centered(b.CX, b.CY, b.W * 0.97f, b.H * 0.97f);
        c.Fill(b, fill, radius);
    }

    internal static RecordingControls ForTest(uint dpi, string label, TimeSpan at, bool paused = false) => new(new RECT(100, 100, 500, 400), new RECT(0, 0, 1920, 1080), dpi, label, () => at, () => { }, () => { }, () => { }, () => paused);

    string At(int x, int y)
    {
        foreach (var (box, id) in buttons) if (x >= box.X && x < box.Right && y >= box.Y && y < box.Bottom) return id;
        return null;
    }

    nint? Handle(uint m, nint l)
    {
        int x = (short)(l & 0xFFFF), y = (short)((l >> 16) & 0xFFFF);
        switch (m)
        {
            case Win32.WM_MOUSEMOVE:
            {
                var tme = new TRACKMOUSEEVENT { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = 2 /*TME_LEAVE*/, hwndTrack = pill };
                Win32.TrackMouseEvent(ref tme);
                var h = At(x, y);
                if (h != hover) { hover = h; Draw(); }
                return 0;
            }
            case Win32.WM_MOUSELEAVE:
                if (hover != null || pressed != null) { hover = pressed = null; Draw(); }
                return 0;
            case Win32.WM_SETCURSOR:
                Win32.SetCursor(Win32.LoadCursorW(0, hover != null ? Win32.IDC_HAND : Win32.IDC_ARROW));
                return 1;
            case Win32.WM_LBUTTONDOWN:
                pressed = At(x, y);
                if (pressed != null) { Win32.SetCapture(pill); Draw(); }
                return 0;
            case Win32.WM_LBUTTONUP:
            {
                Win32.ReleaseCapture();
                var was = pressed; pressed = null;
                if (was != null && At(x, y) == was)
                {
                    if (was == "stop") stop(); else if (was == "pause") { pauseResume?.Invoke(); Draw(); } else discard();
                    return 0;
                }
                Draw();
                return 0;
            }
            case 0x0021: /*WM_MOUSEACTIVATE*/ return 3; /*MA_NOACTIVATE: a click never takes focus from the game or app being recorded*/
        }
        return null;
    }

    [UnmanagedCallersOnly]
    static nint PillProc(nint h, uint m, nint w, nint l)
    {
        try { if (current is { } o && o.pill == h && o.Handle(m, l) is nint r) return r; }
        catch (Exception ex) { Log.E("record", $"controls message 0x{m:X}", ex); }
        return Win32.DefWindowProcW(h, m, w, l);
    }

    [UnmanagedCallersOnly]
    static nint EdgeProc(nint h, uint m, nint w, nint l) => m == 0x0084 /*WM_NCHITTEST*/ ? -1 /*HTTRANSPARENT*/ : Win32.DefWindowProcW(h, m, w, l);

    [LibraryImport("gdi32.dll")] private static partial nint CreateSolidBrush(uint color);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);
}
