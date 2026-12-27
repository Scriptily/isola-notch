using System.Numerics;
using System.Runtime.InteropServices;
using Isola.Native;
using Isola.Render;
using Isola.Shell;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Monitor = Isola.Shell.Monitor;
using Box = Isola.Render.Box;
using Tool = Isola.App.Annotations.Tool;

namespace Isola.App;

/// <summary>
/// Isola's capture mode: the screen under the pointer, frozen, to pick part of it, with the modes along the top
/// (Tab moves between them): an area to keep as a picture (drawn on first, if you like), to record as a video or a
/// GIF, or to read the text out of, or one pixel's color. Like ShareX's, it works on the one screen the pointer is on
/// and holds the pointer there until it's done (giving back any hold a game had on it after), and it's drawn at that
/// screen's own resolution and scale, so the frozen picture lines up pixel for pixel with what was there. Windows
/// leaves it out of other captures, so a stream in OBS keeps showing the game while you pick.
/// <para>
/// The area is worked the way ShareX's region capture is (see <see cref="RegionEditor"/>): drag one out, move and
/// resize it, then double-click it (or press Enter) to take it; right-click it to clear it, right-click elsewhere
/// or press Esc to close. A screenshot also gets ShareX's tools along the top: pen, arrow, box, ellipse, text and
/// blur, in a choice of colors, with undo; a right-click on a drawing removes it. It opens instantly and never
/// animates: it's used often, and a capture tool that takes its time gets in the way.
/// </para>
/// </summary>
public sealed unsafe partial class CaptureOverlay
{
    public enum Kind { Screenshot, Video, Gif, Text, Color }

    /// <summary>The modes in the order they sit along the top (and Tab goes through them).</summary>
    public static readonly (Kind kind, string name, char glyph)[] Modes =
    {
        (Kind.Screenshot, "Screenshot", '\uE722'), (Kind.Video, "Video", '\uE714'), (Kind.Gif, "GIF", '\0'),
        (Kind.Text, "Text", '\uE8D2'), (Kind.Color, "Color", '\uEF3C'),
    };

    /// <summary>The modes that take an area to record.</summary>
    public static bool Records(Kind k) => k is Kind.Video or Kind.Gif;

    /// <summary>
    /// What a mode needs before it can be used (recording needs FFmpeg; copying text needs a language Windows can read),
    /// with a button that gets it and how that's going. Shown in place of the area picker until it's there.
    /// </summary>
    public sealed record Need(string Title, string Detail, string Button, Action Get, Func<bool> Busy = null, Func<double> Progress = null, Func<string> Note = null);
    /// <summary>Set by the app: the mode's missing piece, or null when it's ready.</summary>
    public static Func<Kind, Need> Needs;
    Need NeedNow => Needs?.Invoke(kind);

    /// <summary>Redraws the open overlay (a download it waits on moved on).</summary>
    public static void Redraw() { if (current is { closed: false, ending: false } o) o.Draw(); }

    public sealed class Result
    {
        public Kind Kind;
        /// <summary>The area (Screenshot, Text), in screen pixels, with anything drawn on it.</summary>
        public Shot Shot;
        public (byte r, byte g, byte b) Color;
        /// <summary>The area to record (Video, GIF), in screen pixels, and the screen it's on.</summary>
        public RECT Area;
        public Monitor Screen;
    }

    static CaptureOverlay current;
    public static bool Active => current != null;

    Kind kind;
    public Kind Mode => kind;
    readonly Monitor screen;
    /// <summary>The screen as it was, and the same with the blurs applied (what's shown and what's taken).</summary>
    readonly Shot desk;
    Shot view;
    readonly RECT mon;
    readonly float k;
    readonly List<RECT> windows;
    readonly Action<Result> done;
    readonly RegionEditor ed;
    readonly Annotations marks = new();
    nint hwnd;
    Surface surface;
    readonly Canvas canvas = new();
    ID2D1Bitmap1 picture;
    int pictureGen = -1;
    bool pictureStale;
    bool closed;
    int cells = 15;
    readonly List<(Box box, string id, string tip, Action act)> buttons = new();
    string hoverButton;

    // ---- with the clipboard panel, the switcher or the open island over it -------------------------------------

    /// <summary>One of them is open over the capture.</summary>
    public static Func<bool> Covered = () => false;
    /// <summary>Closes them.</summary>
    public static Action<string> Uncover = _ => { };
    /// <summary>The clipboard panel picks the keys out: one that still comes by here was meant for it.</summary>
    public static Func<bool> KeysTaken = () => false;
    /// <summary>Where the pointer was when the panel opened: what's chosen there goes there, not to where it was chosen.</summary>
    public static Func<POINT?> PanelFrom = () => null;

    /// <summary>Its window while it can be used, 0 otherwise.</summary>
    public static nint Window => current is { closed: false, ending: false } o ? o.hwnd : 0;

    /// <summary>Where the text being typed on the picture has its caret, on the screen; null when none is.</summary>
    public static RECT? Caret => current?.CaretAt();
    internal RECT? CaretAt()
    {
        if (marks.Typing is not { } m) return null;
        using var l = LayoutOf(m);
        var h = l.HitTestTextPosition((uint)marks.Box.Caret, false, out Vector2 at);
        // on this screen, whatever the text: a pixel past its edge is another one, and what opens at the cursor would open there
        int x = Math.Clamp((int)(m.A.X + at.X), mon.Left, mon.Right - 1), y = Math.Clamp((int)(m.A.Y + h.Top), mon.Top, mon.Bottom - 1);
        return new RECT(x, y, x + 1, y + (int)Math.Max(1, h.Height));
    }

    /// <summary>Over the island again, which had come above it to be used with the keyboard; the clipboard panel stays above both.</summary>
    public static void BackOver(params ReadOnlySpan<nint> island)
    {
        if (Window is not (not 0 and var h)) return;
        foreach (nint w in island) Win32.SetWindowPos(w, h, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
    }

    bool swallowed;   // the press that's down closed something over the capture, and is nothing more

    /// <summary>
    /// A press beside the panel, the switcher or the open island closes them, as anywhere, and that's all it does: it
    /// picked the color under it, or began an area. True when it was one.
    /// </summary>
    bool ClosesWhatsOver()
    {
        bool over = Covered();
        if (over) Uncover("a click beside it, on the capture");
        swallowed = over || closing; closing = false;
        return swallowed;
    }
    /// <summary>
    /// A press is about to give the capture the keyboard back. The switcher and the island close when they lose it, which
    /// is before the press itself arrives: that one closed them all the same.
    /// </summary>
    void Activating() { if (Covered()) { closing = true; Uncover("a click beside it, on the capture"); } }
    bool closing;

    /// <summary>The pointer is held to this screen, but not while something else has the keyboard: the switcher may be on another one.</summary>
    void HoldPointer(bool on)
    {
        if (!holds || closed || ending) return;
        if (on) { var c = mon; ClipCursor(&c); } else ClipCursor(null);
    }
    bool holds;

    CaptureOverlay(Kind k, Monitor m, Shot desk, List<RECT> windows, Action<Result> done)
    {
        kind = k; screen = m; mon = m.Bounds; this.k = Math.Max(1, m.Dpi / 96f); this.desk = desk; view = desk; this.windows = windows; this.done = done;
        marks.Scale = this.k; marks.Edge = mon.Right;
        ed = new RegionEditor(mon, new[] { mon }, Target) { Grip = (int)(7 * this.k), Slop = (int)(4 * this.k) };   // as big to the hand on every screen
    }

    /// <summary>
    /// Freezes the screen the pointer is on and shows the overlay over it. <paramref name="done"/> gets the result,
    /// or null when cancelled.
    /// </summary>
    public static bool Start(Kind k, IReadOnlyList<Monitor> monitors, Action<Result> done)
    {
        if (current != null) return false;
        Win32.GetCursorPos(out var at);
        var m = monitors.FirstOrDefault(x => In(x.Bounds, at)) ?? monitors.FirstOrDefault();
        if (m == null) return false;
        var desk = ScreenGrab.Area(m.Bounds);
        if (desk == null) return false;
        // the windows a click can take, for every mode (a color pick can turn into an area a Tab later)
        var wins = ScreenGrab.Windows().Where(w => Overlaps(w, m.Bounds)).ToList();
        var o = new CaptureOverlay(k, m, desk, wins, done);
        current = o;
        try { o.Open(at); }
        catch (Exception ex) { Log.E("capture", "overlay failed", ex); o.Close(); return false; }
        if (o.hwnd == 0) { o.Close(); return false; }
        Log.I("capture", $"{k} overlay on a {m.Bounds.Width}x{m.Bounds.Height} screen at {m.Dpi} dpi");
        return true;
    }

    static bool Overlaps(RECT a, RECT b) => a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;
    static bool In(RECT r, POINT p) => p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;

    void Open(POINT at)
    {
        nint inst = Win32.GetModuleHandleW(null);
        if (!registered)
            fixed (char* name = "Isola.Capture")
            {
                var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), style = 0x0008 /*CS_DBLCLKS*/, lpfnWndProc = &Proc, hInstance = inst, lpszClassName = name, hCursor = Win32.LoadCursorW(0, IDC_CROSS) };
                Win32.RegisterClassExW(&wc);
                registered = true;
            }
        ed.MoveTo(at);
        hwnd = Win32.CreateWindowExW(Win32.WS_EX_TOPMOST | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOREDIRECTIONBITMAP, "Isola.Capture", "Isola capture",
            Win32.WS_POPUP, mon.Left, mon.Top, mon.Width, mon.Height, 0, 0, inst, 0);
        if (hwnd == 0) return;
        surface = new Surface(hwnd, mon.Width, mon.Height) { Dpi = 96 };
        // left out of every other capture: a stream or recording in OBS keeps showing what's under it
        Win32.SetWindowDisplayAffinity(hwnd, 0x11 /*WDA_EXCLUDEFROMCAPTURE*/);
        Draw();   // drawn before it shows: the frozen screen appears in place of the live one, nothing flashes
        cameFrom = Shell.Overlays.Behind(Win32.GetForegroundWindow());
        Win32.ShowWindow(hwnd, 5 /*SW_SHOW*/);
        Win32.SetForegroundWindow(hwnd);
        // the pointer stays on this screen until the capture is done, as in ShareX; a game that was holding it to
        // its own window gets that hold back after
        RECT before;
        hadClip = GetClipCursor(&before) && !(before.Left <= virt.Left && before.Top <= virt.Top && before.Right >= virt.Right && before.Bottom >= virt.Bottom);
        priorClip = before;
        holds = true;
        HoldPointer(true);
    }
    nint cameFrom;
    bool hadClip;
    RECT priorClip;
    static RECT virt => new(Win32.GetSystemMetrics(76), Win32.GetSystemMetrics(77), Win32.GetSystemMetrics(76) + Win32.GetSystemMetrics(78), Win32.GetSystemMetrics(77) + Win32.GetSystemMetrics(79));
    static bool registered;
    const int IDC_CROSS = 32515, IDC_SIZEALL = 32646, IDC_SIZENWSE = 32642, IDC_SIZENESW = 32643, IDC_SIZEWE = 32644, IDC_SIZENS = 32645;

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ClipCursor(RECT* r);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetClipCursor(RECT* r);

    /// <summary>What a click takes: the window under the pointer, or the whole screen over the desktop.</summary>
    RECT Target(POINT p)
    {
        foreach (var w in windows) if (In(w, p)) return w;
        return mon;
    }

    void Close()
    {
        if (closed) return;
        closed = true;
        current = null;
        // whatever ended it, the pointer is free again (or held where a game had it)
        if (hadClip) { var c = priorClip; ClipCursor(&c); } else ClipCursor(null);
        Win32.ReleaseCapture();
        picture?.Dispose();
        surface?.Dispose();
        // back to what had the keyboard, unless something else has taken it since. Left to Windows, closing it over the
        // desktop put the keyboard on the taskbar's Start button, and the next Enter opened Start
        if (hwnd != 0 && cameFrom != 0 && Win32.GetForegroundWindow() == hwnd && Win32.IsWindow(cameFrom) && !Mine(cameFrom)) Win32.SetForegroundWindow(cameFrom);
        if (hwnd != 0) Win32.DestroyWindow(hwnd);
    }
    static bool Mine(nint h) { Win32.GetWindowThreadProcessId(h, out uint pid); return pid == Environment.ProcessId; }

    internal void Finish(Result r)
    {
        if (closed || ending) return;
        ending = true; ended = r;
        if (hwnd != 0) Shell.TouchKeyboard.Want(hwnd, false);
        Log.I("capture", r == null ? $"{kind} cancelled" : r.Shot != null ? $"{kind}: {r.Shot.W}x{r.Shot.H} at ({r.Shot.X},{r.Shot.Y}), {marks.Marks.Count} drawing(s)"
            : Records(r.Kind) ? $"{kind}: {r.Area.Width}x{r.Area.Height} at ({r.Area.Left},{r.Area.Top})" : $"color #{r.Color.r:X2}{r.Color.g:X2}{r.Color.b:X2}");
        // Closed on a press (a right-click, a double-click, a color clicked, Esc or Enter), the window would be gone
        // before the release, and the release would land in the app under it: a right-click's menu opening there,
        // a key-up the app acts on. So the frozen screen goes at once, but the window stays, invisible, holding the
        // mouse, until every button and the key that ended it are let go (at most two seconds).
        if (StillHeld())
        {
            Draw();
            if (hwnd != 0) { Win32.SetCapture(hwnd); Win32.SetTimer(hwnd, ReleaseTimer, 15, 0); }
            releaseBy = Environment.TickCount64 + 2000;
            return;
        }
        End();
    }

    void End()
    {
        if (closed) return;
        if (hwnd != 0) Win32.KillTimer(hwnd, ReleaseTimer);
        Close();
        var r = ended;
        Ui.Post(() => (doneOverride ?? done)(r));
    }

    /// <summary>Checked while waiting to close: everything let go (or waited long enough), so it closes.</summary>
    internal void ReleaseTick()
    {
        if (!ending || closed) return;
        if (!StillHeld() || Environment.TickCount64 > releaseBy) End();
    }

    const nuint ReleaseTimer = 7;
    bool ending;
    Result ended;
    long releaseBy;
    int endKey;
    /// <summary>Whether a key or button is down now (tests replace it).</summary>
    internal Func<int, bool> IsDown = vk => (Win32.GetAsyncKeyState(vk) & 0x8000) != 0;

    bool StillHeld()
    {
        // the mouse buttons (left and right swapped or not, middle, the two side ones), and the key that ended it
        foreach (int vk in new[] { 0x01, 0x02, 0x04, 0x05, 0x06 }) if (IsDown(vk)) return true;
        if (contact != 0) return true;   // or the finger or pen
        return endKey != 0 && IsDown(endKey);
    }

    /// <summary>For tests: the result handed over once capture mode has really closed.</summary>
    internal Action<Result> Done { set => doneOverride = value; }
    Action<Result> doneOverride;

    /// <summary>After any input: done, cancelled, or drawn again.</summary>
    internal void Settle()
    {
        if (closed) return;
        if (ed.WarpTo is POINT w) Win32.SetCursorPos(w.X, w.Y);
        switch (ed.Result)
        {
            case RegionEditor.Outcome.Cancel: Finish(null); return;
            case RegionEditor.Outcome.Capture when Records(kind):
                Finish(new Result { Kind = kind, Area = ed.Captured, Screen = screen });
                return;
            case RegionEditor.Outcome.Capture:
                marks.CommitText();
                // a blur still held counts too: its patch is only put in once it's let go, and the picture went out
                // with what it covers in plain sight
                LetGo();
                var c = ed.Captured;
                Shot s = null;
                try { s = Compose(view, c, kind == Kind.Screenshot ? marks : null); }
                catch (Exception ex) { Log.E("capture", "drawing the marks into the picture failed", ex); s = view.Crop(c.Left, c.Top, c.Width, c.Height); }
                Finish(s == null ? null : new Result { Kind = kind, Shot = s });
                return;
        }
        Draw();
    }

    /// <summary>
    /// The part of the picture that's taken, with what was drawn on it painted in, at full resolution. Blurs are
    /// already in <paramref name="src"/>; the rest is drawn with Direct2D into a copy and read back.
    /// </summary>
    internal static Shot Compose(Shot src, RECT area, Annotations a)
    {
        var crop = src.Crop(area.Left, area.Top, area.Width, area.Height);
        if (crop == null || a == null || !a.Marks.Any(m => !Annotations.Hides(m.Kind))) return crop;
        var pf = new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied);
        using var ctx = Gfx.D2DDevice.CreateDeviceContext(DeviceContextOptions.None);
        ctx.UnitMode = UnitMode.Pixels;
        ctx.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
        using var target = ctx.CreateBitmap(new SizeI(crop.W, crop.H), IntPtr.Zero, 0, new BitmapProperties1(pf, 96, 96, BitmapOptions.Target));
        ID2D1Bitmap1 img;
        fixed (byte* px = crop.Bgra) img = ctx.CreateBitmap(new SizeI(crop.W, crop.H), (nint)px, (uint)(crop.W * 4), new BitmapProperties1(pf, 96, 96));
        using (img)
        {
            ctx.Target = target;
            ctx.BeginDraw();
            ctx.DrawBitmap(img, 1, Vortice.Direct2D1.BitmapInterpolationMode.NearestNeighbor);
            ctx.Transform = Matrix3x2.CreateTranslation(-crop.X, -crop.Y);
            PaintMarks(ctx, a, false);
            ctx.Transform = Matrix3x2.Identity;
            ctx.EndDraw();
            ctx.Target = null;
        }
        using var cpu = ctx.CreateBitmap(new SizeI(crop.W, crop.H), IntPtr.Zero, 0, new BitmapProperties1(pf, 96, 96, BitmapOptions.CannotDraw | BitmapOptions.CpuRead));
        cpu.CopyFromBitmap(target);
        var map = cpu.Map(MapOptions.Read);
        var o = new byte[crop.W * crop.H * 4];
        try
        {
            for (int y = 0; y < crop.H; y++)
                new ReadOnlySpan<byte>((byte*)map.Bits + y * map.Pitch, crop.W * 4).CopyTo(o.AsSpan(y * crop.W * 4));
        }
        finally { cpu.Unmap(); }
        for (int i = 3; i < o.Length; i += 4) o[i] = 255;
        return new Shot(crop.X, crop.Y, crop.W, crop.H, o);
    }

    /// <summary>Undo or redo, from the toolbar or the keys; a blur that came or went changes the picture under it.</summary>
    internal void UndoRedo(bool redo)
    {
        LetGo();
        var m = redo ? marks.Redo() : marks.Undo();
        if (m != null && Annotations.Hides(m.Kind)) Reblur();
    }

    /// <summary>
    /// Ends the drag in progress where it is, as if the button had been let go there: a key, a click with the other
    /// button or another mode took over. The release that follows then finds nothing to end.
    /// </summary>
    void LetGo()
    {
        SelectText(ed.Cursor, true);
        var m = marks.Editing ?? marks.Drawing;
        if (marks.Editing != null) marks.EndEdit(); else if (marks.Drawing != null) marks.Up();
        ed.LetGo();
        if (m != null && Annotations.Hides(m.Kind)) Reblur();
    }

    /// <summary>The screen with every blur applied: what the overlay shows and what's taken.</summary>
    void Reblur()
    {
        // one being drawn or dragged shows as its outline until it's let go
        var blurs = marks.Marks.Where(m => Annotations.Hides(m.Kind) && m != marks.Drawing && m != marks.Editing).ToList();
        if (blurs.Count == 0) view = desk;
        else
        {
            var px = (byte[])desk.Bgra.Clone();
            foreach (var b in blurs)
                if (b.Kind == Tool.Soften) Annotations.Soften(px, desk.W, desk.H, desk.X, desk.Y, Annotations.PatchOf(b), (int)b.Size);
                else Annotations.Pixelate(px, desk.W, desk.H, desk.X, desk.Y, Annotations.PatchOf(b), (int)b.Size);
            view = new Shot(desk.X, desk.Y, desk.W, desk.H, px);
        }
        pictureStale = true;
    }

    // ---- drawing the marks: the same code for the overlay and for the picture taken ---------------------------

    static ID2D1StrokeStyle round, dashes;

    static IDWriteTextLayout LayoutOf(Annotations.Mark m)
    {
        using var fmt = Gfx.DWrite.CreateTextFormat("Segoe UI", null, FontWeight.SemiBold, Vortice.DirectWrite.FontStyle.Normal, FontStretch.Normal, m.Size);
        return Gfx.DWrite.CreateTextLayout(m.Text.Length > 0 ? m.Text : " ", fmt, m.Wrap, 4000);
    }

    static void PaintMarks(ID2D1DeviceContext ctx, Annotations a, bool editing)
    {
        round ??= Gfx.D2DFactory.CreateStrokeStyle(new StrokeStyleProperties { StartCap = CapStyle.Round, EndCap = CapStyle.Round, LineJoin = LineJoin.Round, DashCap = CapStyle.Round });
        foreach (var m in a.Marks)
        {
            if (Annotations.Hides(m.Kind))
            {
                // one being dragged out or moved: its patch, until it's let go and blurred
                if (editing && (m == a.Drawing || m == a.Editing))
                {
                    var s = m.Span;
                    using var fill = ctx.CreateSolidColorBrush(new Color4(1, 1, 1, 0.18f));
                    ctx.FillRectangle(new Box(s.X, s.Y, s.Width, s.Height).Raw, fill);
                    using var edge = ctx.CreateSolidColorBrush(new Color4(1, 1, 1, 0.8f));
                    ctx.DrawRectangle(new Box(s.X + 0.5f, s.Y + 0.5f, s.Width - 1, s.Height - 1).Raw, edge, 1);
                }
                continue;
            }
            using var brush = ctx.CreateSolidColorBrush(m.Color);
            float w = m.Size;
            switch (m.Kind)
            {
                case Tool.Pen:
                {
                    if (m.Points.Count == 1) { ctx.FillEllipse(new Ellipse(m.A, w / 2, w / 2), brush); break; }
                    using var g = Gfx.D2DFactory.CreatePathGeometry();
                    using (var sink = g.Open())
                    {
                        sink.BeginFigure(m.Points[0], FigureBegin.Hollow);
                        for (int i = 1; i < m.Points.Count; i++) sink.AddLine(m.Points[i]);
                        sink.EndFigure(FigureEnd.Open);
                        sink.Close();
                    }
                    ctx.DrawGeometry(g, brush, w, round);
                    break;
                }
                case Tool.Arrow:
                {
                    var d = m.B - m.A;
                    float len = d.Length();
                    if (len < 0.5f) break;
                    var u = d / len;
                    var n = new Vector2(-u.Y, u.X);
                    float head = Math.Min(w * 4.5f, len * 0.6f), half = head * 0.55f;
                    var baseP = m.B - u * head;
                    ctx.DrawLine(m.A, m.B - u * head * 0.6f, brush, w, round);
                    using var g = Gfx.D2DFactory.CreatePathGeometry();
                    using (var sink = g.Open())
                    {
                        sink.BeginFigure(m.B, FigureBegin.Filled);
                        sink.AddLine(baseP + n * half);
                        sink.AddLine(baseP - n * half);
                        sink.EndFigure(FigureEnd.Closed);
                        sink.Close();
                    }
                    ctx.FillGeometry(g, brush);
                    ctx.DrawGeometry(g, brush, Math.Max(1, w / 3), round);   // a rounded tip, not a needle
                    break;
                }
                case Tool.Rect:
                {
                    var s = m.Span;
                    var rr = new RoundedRectangle(new Box(s.X, s.Y, s.Width, s.Height).Raw, w / 2, w / 2);
                    if (m.Filled) ctx.FillRoundedRectangle(rr, brush);
                    ctx.DrawRoundedRectangle(rr, brush, w);
                    break;
                }
                case Tool.Ellipse:
                {
                    var s = m.Span;
                    var el = new Ellipse(new Vector2(s.X + s.Width / 2, s.Y + s.Height / 2), s.Width / 2, s.Height / 2);
                    if (m.Filled) ctx.FillEllipse(el, brush);
                    ctx.DrawEllipse(el, brush, w);
                    break;
                }
                case Tool.Text:
                {
                    using var layout = LayoutOf(m);
                    var mt = layout.Metrics;
                    m.TextWidth = m.Text.Length > 0 ? mt.WidthIncludingTrailingWhitespace : 0;
                    m.TextHeight = mt.Height;
                    // a soft edge in the opposite tone, so the text reads on any picture
                    float lum = 0.2126f * m.Color.R + 0.7152f * m.Color.G + 0.0722f * m.Color.B;
                    using var shade = ctx.CreateSolidColorBrush(lum > 0.5f ? new Color4(0, 0, 0, 0.55f) : new Color4(1, 1, 1, 0.55f));
                    float o = Math.Max(1, m.Size / 18);
                    bool typed = editing && m == a.Typing;
                    if (typed && a.Box.Selection is var (from, to) && to > from)
                    {
                        using var sel = ctx.CreateSolidColorBrush(Accent.A(0.55f));
                        for (int i = from; i < to; i++)
                        {
                            var ch = layout.HitTestTextPosition((uint)i, false, out Vector2 at);
                            ctx.FillRectangle(new Box(m.A.X + at.X, m.A.Y + ch.Top, Math.Max(m.Size / 5, ch.Width), ch.Height).Raw, sel);
                        }
                    }
                    ctx.DrawTextLayout(m.A + new Vector2(o, o), layout, shade);
                    ctx.DrawTextLayout(m.A, layout, brush, DrawTextOptions.EnableColorFont);
                    if (typed)
                    {
                        // where typing goes: a caret, in a dashed frame around the text
                        dashes ??= Gfx.D2DFactory.CreateStrokeStyle(new StrokeStyleProperties { DashStyle = DashStyle.Dash });
                        using var white = ctx.CreateSolidColorBrush(new Color4(1, 1, 1, 0.9f));
                        var hit = layout.HitTestTextPosition((uint)a.Box.Caret, false, out Vector2 car);
                        float cx = m.A.X + car.X + 1, cy = m.A.Y + hit.Top, lineH = hit.Height;
                        ctx.DrawLine(new Vector2(cx, cy + lineH * 0.15f), new Vector2(cx, cy + lineH * 0.85f), brush, Math.Max(1.5f, m.Size / 14));
                        var fb = new Box(m.A.X - 6, m.A.Y - 4, Math.Max(m.Size, m.TextWidth) + 14, mt.Height + 8);
                        ctx.DrawRectangle(fb.Raw, white, 1, dashes);
                    }
                    break;
                }
            }
        }
    }

    // ---- the overlay -----------------------------------------------------------------------------------------

    static readonly Color4 Accent = Col.Hex(0x0a84ff);

    /// <summary>A drawing tool is picked and the mode draws (the tools stay picked, unused, in the other modes).</summary>
    bool Drawing => kind == Kind.Screenshot && marks.Draws;

    /// <summary>Tab: the next mode (Shift+Tab, the one before). Text being typed is finished first.</summary>
    internal void NextMode(int dir)
    {
        LetGo();
        marks.CommitText();
        marks.Selected = null;
        int i = Array.FindIndex(Modes, m => m.kind == kind);
        kind = Modes[(i + dir + Modes.Length) % Modes.Length].kind;
        hoverButton = null;
    }

    internal void SetMode(Kind k) { LetGo(); marks.CommitText(); marks.Selected = null; kind = k; }

    /// <summary>
    /// Another capture key pressed while capture mode is open: it switches to that key's mode in place, the area and
    /// any drawings kept, instead of being ignored until capture mode is closed and opened again. The record key, in
    /// a recording mode already, goes between video and GIF. False when capture mode isn't open.
    /// </summary>
    public static bool SwitchTo(Kind k) => current?.Switch(k) == true;

    internal bool Switch(Kind k)
    {
        if (closed || ending) return false;
        if (Records(k) && Records(kind)) k = kind == Kind.Video ? Kind.Gif : Kind.Video;
        SetMode(k);
        hoverButton = null;
        Log.D("capture", $"switched to {k} by its key");
        Settle();
        return true;
    }

    void Draw()
    {
        if (closed || surface == null) return;
        var ctx = surface.Begin();
        try { Render(ctx); }
        finally { surface.End(); }
    }

    /// <summary>The overlay drawn into any target the size of the screen (its window, or a test's bitmap).</summary>
    internal void Render(ID2D1DeviceContext ctx)
    {
        // finished, waiting for the press that ended it to be let go: nothing shows, the live screen is back
        if (ending) { ctx.Clear(new Color4(0, 0, 0, 0)); return; }
        var c = canvas;
        c.Begin(ctx);
        try
        {
            if (picture == null || pictureGen != Gfx.Generation || pictureStale)
            {
                picture?.Dispose();
                var props = new BitmapProperties1(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied));
                fixed (byte* px = view.Bgra) picture = ctx.CreateBitmap(new SizeI(view.W, view.H), (nint)px, (uint)(view.W * 4), props);
                pictureGen = Gfx.Generation; pictureStale = false;
                dashes ??= Gfx.D2DFactory.CreateStrokeStyle(new StrokeStyleProperties { DashStyle = DashStyle.Dash });
            }
            ctx.DrawBitmap(picture, 1, Vortice.Direct2D1.BitmapInterpolationMode.NearestNeighbor);
            float ox = mon.Left, oy = mon.Top;
            var full = new Box(0, 0, mon.Width, mon.Height);
            Box Local(RECT r) => new(r.Left - ox, r.Top - oy, r.Width, r.Height);
            var cur = ed.Cursor;

            if (kind == Kind.Screenshot && marks.Marks.Count > 0)
            {
                var t = ctx.Transform;
                ctx.Transform = Matrix3x2.CreateTranslation(-ox, -oy) * t;
                PaintMarks(ctx, marks, true);
                ctx.Transform = t;
                if (marks.Selected is { } sel && marks.Typing == null) Selection(c, sel, ox, oy);
            }

            var need = NeedNow;
            if (need != null)
            {
                c.Fill(full, Col.Black.A(0.42f));
                buttons.Clear();
                ActionBar(c, full, ModeBar(c, full), false);
                NeedCard(c, full, need);
                return;
            }

            if (kind != Kind.Color)
            {
                var hr = ed.Highlight;
                var h = Local(hr);
                // the rest of the screen dimmed, the part to be taken left as it is
                var dim = Col.Black.A(0.42f);
                c.Fill(new Box(0, 0, full.W, Math.Max(0, h.Y)), dim);
                c.Fill(new Box(0, h.Bottom, full.W, Math.Max(0, full.H - h.Bottom)), dim);
                c.Fill(new Box(0, h.Y, Math.Max(0, h.X), h.H), dim);
                c.Fill(new Box(h.Right, h.Y, Math.Max(0, full.W - h.Right), h.H), dim);
                if (ed.HighlightIsRegion)
                {
                    // a region: ShareX's dashed outline (white under black dashes reads on any picture), with handles to resize it
                    var e = new Box(h.X + 0.5f, h.Y + 0.5f, h.W - 1, h.H - 1);
                    void Edge(float x0, float y0, float x1, float y1) { c.Line(x0, y0, x1, y1, Col.White, 1); c.Line(x0, y0, x1, y1, Col.Black, 1, dashes); }
                    Edge(e.X, e.Y, e.Right, e.Y); Edge(e.Right, e.Y, e.Right, e.Bottom); Edge(e.Right, e.Bottom, e.X, e.Bottom); Edge(e.X, e.Bottom, e.X, e.Y);
                    if (!ed.Creating && !Drawing && h.W >= 12 && h.H >= 12)
                        foreach (var (hx, hy) in new[] { (e.X, e.Y), (e.CX, e.Y), (e.Right, e.Y), (e.Right, e.CY), (e.Right, e.Bottom), (e.CX, e.Bottom), (e.X, e.Bottom), (e.X, e.CY) })
                        {
                            var hb = Box.Centered(hx, hy, 7 * k, 7 * k);
                            c.Fill(hb, Col.White, 1.5f * k);
                            c.Stroke(hb, Col.Black.A(0.6f), 1.5f * k, 1);
                        }
                    Info(c, full, k, h, $"X: {hr.Left - mon.Left}  Y: {hr.Top - mon.Top}  W: {hr.Width}  H: {hr.Height}");
                }
                else
                {
                    // nothing drawn yet: what a click would take
                    c.Stroke(h.Inset(-1), Col.Black.A(0.35f), 0, 1);
                    c.Stroke(h, Accent, 0, 2);
                    Info(c, full, k, h, $"{hr.Width} × {hr.Height}");
                }
            }

            buttons.Clear();
            barsBottom = ModeBar(c, full);
            barsBottom = kind == Kind.Screenshot ? Toolbar(c, full, barsBottom) : ActionBar(c, full, barsBottom, true);
            float cx = cur.X - ox + 0.5f, cy = cur.Y - oy + 0.5f;
            bool onBar = hoverButton != null;
            if (kind != Kind.Color && ed.Region == null && !ed.Dragging && !Drawing && !onBar)
            {
                c.Line(0, cy, full.W, cy, Col.White.A(0.22f));
                c.Line(cx, 0, cx, full.H, Col.White.A(0.22f));
            }
            Hint(c, full, cx, cy, barsBottom);
            if (!onBar && marks.Drawing == null && marks.Typing == null && !(byFinger && contact == 0)) Loupe(c, full, cx, cy);
        }
        catch (Exception ex) { Log.E("capture", "draw failed", ex); }
    }

    // ---- for tests: the overlay without its window, driven directly --------------------------------------------

    internal static CaptureOverlay ForTest(Kind k, Monitor m, Shot desk, List<RECT> windows) => new(k, m, desk, windows, _ => { });
    internal RegionEditor Editor => ed;
    internal Annotations Marks => marks;
    internal bool Over => closed || ending;
    internal Shot View => view;
    internal void Blurred() => Reblur();
    internal Shot Taken() => Compose(view, ed.Captured, kind == Kind.Screenshot ? marks : null);

    /// <summary>A label just above an outline (below it when there's no room), the way ShareX shows a region's position and size.</summary>
    static void Info(Canvas c, Box full, float k, Box h, string text)
    {
        if (h.Right < 0 || h.X > full.W || h.Bottom < 0 || h.Y > full.H) return;
        var (tw, _) = c.Measure(text, 11.5f * k, FontWeight.SemiBold);
        float lh = 22 * k, ly = h.Y - lh - 5 * k;
        if (ly < 0) ly = h.Bottom + 5 * k;
        if (ly + lh > full.H) ly = Math.Max(0, h.Y) + 5 * k;
        var lb = new Box(Math.Clamp(h.X, 0, Math.Max(0, full.W - tw - 16 * k)), ly, tw + 16 * k, lh);
        c.Fill(lb, Col.Black.A(0.75f), 5 * k);
        c.Text(text, lb, 11.5f * k, Col.White, FontWeight.SemiBold, HAlign.Center);
    }

    static readonly (Tool tool, string name, string key)[] Tools =
    {
        (Tool.Region, "Select an area", "S"), (Tool.Pen, "Pen", "P"), (Tool.Arrow, "Arrow", "A"), (Tool.Rect, "Box", "R"),
        (Tool.Ellipse, "Ellipse", "E"), (Tool.Text, "Text", "T"), (Tool.Blur, "Pixelate", "B"), (Tool.Soften, "Blur", "U"),
    };

    /// <summary>The card a mode shows while it can't be used yet: what's missing, and a button that gets it (a progress bar while it does).</summary>
    void NeedCard(Canvas c, Box full, Need need)
    {
        float w = 420 * k, pad = 22 * k;
        bool busy = need.Busy?.Invoke() == true;
        string note = need.Note?.Invoke();
        var (_, th) = c.Measure(need.Detail, 13 * k, FontWeight.Normal, w - 2 * pad, wrap: true);
        // while it downloads, the bar takes only its own height where the button was, close under the note
        float before = busy ? 12 * k : 18 * k, slot = busy ? 6 * k : 40 * k;
        float h = pad + 24 * k + 8 * k + th + (note != null ? 26 * k : 0) + before + slot + pad;
        var card = Box.Centered(full.W / 2, full.H / 2, w, h);
        float r = 22 * k;
        c.Fill(card, Col.Gray(0.13f, 0.96f), r);
        c.Stroke(card, Col.White.A(0.12f), r, 1);
        float y = card.Y + pad;
        c.Text(need.Title, new Box(card.X + pad, y, w - 2 * pad, 24 * k), 17 * k, Col.White, FontWeight.SemiBold);
        y += 32 * k;
        c.Text(need.Detail, new Box(card.X + pad, y, w - 2 * pad, th + 2), 13 * k, Col.White.A(0.7f), FontWeight.Normal, HAlign.Left, VAlign.Top, wrap: true);
        y += th;
        if (note != null) { c.Text(note, new Box(card.X + pad, y + 6 * k, w - 2 * pad, 20 * k), 12 * k, Col.White.A(busy ? 0.6f : 0.85f), FontWeight.Medium); y += 26 * k; }
        y += before;
        var bb = new Box(card.X + pad, y, w - 2 * pad, slot);
        float br = r - pad > 0 ? Math.Min(r - pad, bb.H / 2) : bb.H / 2;
        if (busy)
        {
            // a progress bar where the button was
            double p = need.Progress?.Invoke() ?? -1;
            var track = Box.Centered(bb.CX, bb.CY, bb.W, 6 * k);
            c.Fill(track, Col.White.A(0.1f), 3 * k);
            if (p >= 0) c.Fill(new Box(track.X, track.Y, Math.Max(6 * k, track.W * (float)Math.Clamp(p, 0, 1)), track.H), Accent, 3 * k);
        }
        else
        {
            Button(c, bb, "need", need.Button, need.Get, false, br);
            c.Fill(bb, Accent.A(hoverButton == "need" ? 1f : 0.9f), br);
            c.Text(need.Button, bb, 13.5f * k, Col.White, FontWeight.SemiBold, HAlign.Center);
        }
    }

    /// <summary>The selected drawing's outline and handles, as the region's are drawn (white with a dark edge).</summary>
    void Selection(Canvas c, Annotations.Mark m, float ox, float oy)
    {
        var b = m.Bounds;
        var box = new Box(b.X - ox - 3 * k, b.Y - oy - 3 * k, b.Width + 6 * k, b.Height + 6 * k);
        if (m.Kind is Tool.Pen or Tool.Text)
        {
            c.Stroke(box, Col.White, 0, 1);
            c.Line(box.X, box.Y, box.Right, box.Y, Col.Black, 1, dashes); c.Line(box.Right, box.Y, box.Right, box.Bottom, Col.Black, 1, dashes);
            c.Line(box.Right, box.Bottom, box.X, box.Bottom, Col.Black, 1, dashes); c.Line(box.X, box.Bottom, box.X, box.Y, Col.Black, 1, dashes);
        }
        foreach (var h in Annotations.Handles(m))
        {
            var hb = Box.Centered(h.X - ox, h.Y - oy, 8 * k, 8 * k);
            float r = m.Kind == Tool.Arrow ? hb.W / 2 : 1.5f * k;
            c.Fill(hb, Col.White, r);
            c.Stroke(hb, Accent, r, 1.5f * k);
        }
    }

    /// <summary>The modes, along the top: one segment each, the current one filled. Returns the bar's bottom edge.</summary>
    float ModeBar(Canvas c, Box full)
    {
        float bh = 32 * k, pad = 4 * k, gap = 2 * k, fs = 12.5f * k;
        var widths = Modes.Select(m => c.Measure(m.name, fs, FontWeight.SemiBold).Item1 + 46 * k).ToArray();
        float w = pad * 2 + widths.Sum() + gap * (Modes.Length - 1);
        var bar = Box.Centered(full.W / 2, 14 * k + (bh + 2 * pad) / 2, w, bh + 2 * pad);
        float r = bar.H / 2, ir = r - pad;
        c.Fill(bar, Col.Gray(0.13f, 0.94f), r);
        c.Stroke(bar, Col.White.A(0.12f), r, 1);
        float x = bar.X + pad;
        for (int i = 0; i < Modes.Length; i++)
        {
            var (mk, name, glyph) = Modes[i];
            var b = new Box(x, bar.Y + pad, widths[i], bh);
            bool on = kind == mk;
            var target = mk;
            Button(c, b, "mode:" + mk, $"{name} (Tab)", () => SetMode(target), on, ir);
            var col = on ? Col.White : Col.White.A(0.78f);
            float ix = b.X + 18 * k;
            if (glyph == '\0')
            {
                // no GIF glyph in the icon font: a small badge in its place, at the text's weight
                var gb = Box.Centered(ix, b.CY, 17 * k, 12 * k);
                c.Stroke(gb, col, 2.5f * k, 1.4f * k);
                c.Text("G", gb, 7.5f * k, col, FontWeight.Bold, HAlign.Center);
            }
            else c.Icon(glyph, ix, b.CY, 14 * k, col);
            c.Text(name, new Box(b.X + 30 * k, b.Y, b.W - 34 * k, b.H), fs, col, FontWeight.SemiBold);
            x += widths[i] + gap;
        }
        return bar.Bottom;
    }

    /// <summary>ShareX's tools, under the modes: what to draw with, in what color, undo, and take or cancel. Returns its bottom edge.</summary>
    float Toolbar(Canvas c, Box full, float top)
    {
        float bs = 34 * k, gap = 2 * k, pad = 5 * k, dot = 22 * k, sep = 13 * k;
        int nt = Tools.Length, nc = Annotations.Palette.Length;
        float w = pad * 2 + (nt + 2) * bs + (nt + 1) * gap + sep + nc * (dot + 6 * k) + sep + 4 * bs + 3 * gap;
        var bar = Box.Centered(full.W / 2, top + 8 * k + (bs + 2 * pad) / 2, w, bs + 2 * pad);
        float r = bar.H / 2;
        c.Fill(bar, Col.Gray(0.13f, 0.94f), r);
        c.Stroke(bar, Col.White.A(0.12f), r, 1);
        float x = bar.X + pad, y = bar.Y + pad;
        float ir = r - pad;   // concentric: the buttons' corners follow the bar's
        foreach (var (tool, name, key) in Tools)
        {
            var b = new Box(x, y, bs, bs);
            var t = tool;
            bool on = marks.Current == t;
            Button(c, b, "tool:" + t, $"{name} ({key})", () => Pick(t), on, ir);
            ToolIcon(c, t, b, on ? Col.White : Col.White.A(0.85f));
            x += bs + gap;
        }
        {
            // the size: for what's drawn next, and the selected drawing
            var sb = new Box(x, y, bs, bs);
            int step = marks.SizeStep;
            Button(c, sb, "size", $"Size: {Annotations.Sizes[step].name} (the wheel over a drawing changes it)", NextSize, false, ir);
            float d = (4 + step * 3.2f) * k;
            c.Fill(Box.Centered(sb.CX, sb.CY, d, d), Col.White.A(0.9f), d / 2);
            x += bs + gap;
        }
        {
            // fill: boxes and ellipses drawn filled in (and the selected one changed), as in ShareX
            var fb = new Box(x, y, bs, bs);
            bool on = marks.Selected is { } sm && Annotations.Mark.Fillable(sm.Kind) ? sm.Filled : marks.FillShapes;
            Button(c, fb, "fill", on ? "Fill: on (F)" : "Fill: off (F)", ToggleFill, on, ir);
            var sq = Box.Centered(fb.CX, fb.CY, 16 * k, 16 * k);
            if (on) c.Fill(sq, Col.White, 3 * k);
            else c.Stroke(sq, Col.White.A(0.85f), 3 * k, 2 * k);
            x += bs + gap;
        }
        x += sep - gap;
        c.Fill(new Box(x - sep / 2, y + 7 * k, 1, bs - 14 * k), Col.White.A(0.14f));
        for (int i = 0; i < nc; i++)
        {
            var col = Annotations.Palette[i];
            var b = new Box(x, y, dot + 6 * k, bs);
            var cc = col;
            buttons.Add((b, "color:" + i, "Color", () =>
            {
                marks.Color = cc;
                if (marks.Typing != null) marks.Typing.Color = cc;
                else if (marks.Selected != null) marks.Recolor(marks.Selected, cc);
            }));
            bool on = ColorEq(marks.Color, col);
            float d = hoverButton == "color:" + i ? dot + 2 * k : dot;
            if (on) c.Ring(b.CX, b.CY, dot / 2 + 3 * k, Col.White, 2 * k);
            c.Fill(Box.Centered(b.CX, b.CY, d - 4 * k, d - 4 * k), col, (d - 4 * k) / 2);
            c.Stroke(Box.Centered(b.CX, b.CY, d - 4 * k, d - 4 * k), Col.White.A(0.25f), (d - 4 * k) / 2, 1);
            x += dot + 6 * k;
        }
        x += sep;
        c.Fill(new Box(x - sep / 2, y + 7 * k, 1, bs - 14 * k), Col.White.A(0.14f));
        var ub = new Box(x, y, bs, bs);
        Button(c, ub, "undo", "Undo (Ctrl+Z)", () => UndoRedo(false), false, ir, marks.CanUndo);
        c.Icon('', ub.CX, ub.CY, 15 * k, Col.White.A(marks.CanUndo ? 0.9f : 0.35f));
        x += bs + gap;
        var rb = new Box(x, y, bs, bs);
        Button(c, rb, "redo", "Redo (Ctrl+Y)", () => UndoRedo(true), false, ir, marks.CanRedo);
        c.Icon('', rb.CX, rb.CY, 15 * k, Col.White.A(marks.CanRedo ? 0.9f : 0.35f));
        x += bs + gap;
        var tb = new Box(x, y, bs, bs);
        Button(c, tb, "take", ed.Region != null ? "Capture the area (Enter)" : "Capture the whole screen (Space)", Take, false, ir);
        c.Icon('', tb.CX, tb.CY, 15 * k, Col.Hex(0x34c759));
        x += bs + gap;
        var xb = new Box(x, y, bs, bs);
        Button(c, xb, "close", "Cancel (Esc)", () => Finish(null), false, ir);
        c.Icon('', xb.CX, xb.CY, 14 * k, Col.White.A(0.9f));
        return bar.Bottom;
    }

    /// <summary>
    /// The other modes' bar, where the drawing tools are in Screenshot: go, and close. Without it, recording or reading
    /// an area could only be started by double-clicking it or from the keyboard, and closing took Esc or a
    /// right-click, none of which a finger has. Returns its bottom edge.
    /// </summary>
    float ActionBar(Canvas c, Box full, float top, bool ready)
    {
        bool area = ed.Region != null;
        string word = !ready ? null : kind switch
        {
            Kind.Video => area ? "Start recording" : "Record the whole screen",
            Kind.Gif => area ? "Start the GIF" : "Make a GIF of the whole screen",
            Kind.Text => area ? "Copy the text" : "Copy all the text",
            _ => null,
        };
        float bs = 34 * k, pad = 5 * k, gap = 4 * k, fs = 12.5f * k;
        float ww = word == null ? 0 : c.Measure(word, fs, FontWeight.SemiBold).w + 28 * k;
        var bar = Box.Centered(full.W / 2, top + 8 * k + (bs + 2 * pad) / 2, pad * 2 + bs + (word != null ? ww + gap : 0), bs + 2 * pad);
        float r = bar.H / 2, ir = r - pad, x = bar.X + pad, y = bar.Y + pad;
        c.Fill(bar, Col.Gray(0.13f, 0.94f), r);
        c.Stroke(bar, Col.White.A(0.12f), r, 1);
        if (word != null)
        {
            var gb = new Box(x, y, ww, bs);
            Button(c, gb, "take", area ? word + " (Enter)" : word + " (Space)", Take, area, ir);
            c.Text(word, gb, fs, Col.White.A(area ? 1 : 0.85f), FontWeight.SemiBold, HAlign.Center);
            x += ww + gap;
        }
        var xb = new Box(x, y, bs, bs);
        Button(c, xb, "close", "Cancel (Esc)", () => Finish(null), false, ir);
        c.Icon('\uE711', xb.CX, xb.CY, 14 * k, Col.White.A(0.9f));
        return bar.Bottom;
    }

    static bool ColorEq(Color4 a, Color4 b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 0.01f;

    void Button(Canvas c, Box b, string id, string tip, Action act, bool on, float radius, bool enabled = true)
    {
        if (enabled) buttons.Add((b, id, tip, act));
        if (on) c.Fill(b, Accent.A(0.9f), radius);
        else if (hoverButton == id && enabled) c.Fill(b, Col.White.A(0.1f), radius);
    }

    /// <summary>Each tool's icon, drawn at the stroke weight of the hint's text.</summary>
    void ToolIcon(Canvas c, Tool t, Box b, Color4 col)
    {
        float s = 7 * k, sw = 1.6f * k, cx = b.CX, cy = b.CY;
        switch (t)
        {
            case Tool.Region:
                foreach (var (dx, dy) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
                {
                    float px = cx + dx * s, py = cy + dy * s;
                    c.Line(px, py, px - dx * s * 0.6f, py, col, sw);
                    c.Line(px, py, px, py - dy * s * 0.6f, col, sw);
                }
                break;
            case Tool.Pen:
                c.Line(cx - s, cy + s, cx + s * 0.7f, cy - s * 0.7f, col, sw * 1.2f);
                c.Line(cx - s, cy + s, cx - s * 0.6f, cy + s * 0.2f, col, sw);
                c.Line(cx - s, cy + s, cx - s * 0.2f, cy + s * 0.6f, col, sw);
                break;
            case Tool.Arrow:
                c.Line(cx - s, cy + s, cx + s, cy - s, col, sw);
                c.Line(cx + s, cy - s, cx + s * 0.1f, cy - s, col, sw);
                c.Line(cx + s, cy - s, cx + s, cy - s * 0.1f, col, sw);
                break;
            case Tool.Rect: c.Stroke(Box.Centered(cx, cy, 2 * s, 1.6f * s), col, 2 * k, sw); break;
            case Tool.Ellipse: c.Ring(cx, cy, s, col, sw); break;
            case Tool.Text: c.Text("T", Box.Centered(cx, cy, 2 * s, 2.4f * s), 16 * k, col, FontWeight.SemiBold, HAlign.Center); break;
            case Tool.Blur:
                float q = 2 * s / 3;
                for (int j = 0; j < 3; j++)
                    for (int i = 0; i < 3; i++)
                        if ((i + j) % 2 == 0) c.Fill(new Box(cx - s + i * q, cy - s + j * q, q, q), col.A(col.A * ((i + j) == 2 ? 1 : 0.55f)), 1);
                break;
            case Tool.Soften:
                // a dot going soft at its edge
                c.Fill(Box.Centered(cx, cy, 2 * s, 2 * s), col.A(col.A * 0.22f), s);
                c.Fill(Box.Centered(cx, cy, 1.45f * s, 1.45f * s), col.A(col.A * 0.45f), 0.725f * s);
                c.Fill(Box.Centered(cx, cy, 0.9f * s, 0.9f * s), col, 0.45f * s);
                break;
        }
    }

    void Pick(Tool t)
    {
        marks.CommitText();
        marks.Current = t;
    }

    /// <summary>Fill on or off: for boxes and ellipses drawn next, and the selected one.</summary>
    internal void ToggleFill()
    {
        if (marks.Selected is { } m && Annotations.Mark.Fillable(m.Kind)) { marks.SetFilled(m, !m.Filled); marks.FillShapes = m.Filled; return; }
        marks.FillShapes = !marks.FillShapes;
        // a fill only means something for a box or ellipse: picking it with another tool picks the box
        if (marks.FillShapes && !Annotations.Mark.Fillable(marks.Current)) Pick(Tool.Rect);
    }

    /// <summary>The size button: the next size, for new drawings and the selected one.</summary>
    void NextSize()
    {
        marks.SizeStep = (marks.SizeStep + 1) % Annotations.Sizes.Length;
        if (marks.Selected is { } m) { marks.SetSize(m, marks.SizeStep); if (Annotations.Hides(m.Kind)) Reblur(); }
    }

    /// <summary>The toolbar's check: the region, or the whole screen when there's none.</summary>
    internal void Take()
    {
        marks.CommitText();
        LetGo();
        // (Enter with no area takes the window under the pointer: from the toolbar, whatever is behind the toolbar)
        ed.Key(ed.Region != null ? 0x0D : 0x20, false, false, false);
    }

    float barsBottom;   // how far down the bars reach, in pixels from the screen's top

    /// <summary>Something to know, in the hint's place for a moment.</summary>
    void Say(string what)
    {
        said = what; saidUntil = Ui.Clock.Now + 2.6;
        if (hwnd != 0) Ui.After(2.65, Redraw);
    }
    string said; double saidUntil;
    internal string Said => said != null && Ui.Clock.Now < saidUntil ? said : null;

    void Hint(Canvas c, Box full, float cx, float cy, float barsBottom)
    {
        string text = Said ?? (hoverButton != null ? buttons.FirstOrDefault(b => b.id == hoverButton).tip ?? "" : kind switch
        {
            Kind.Color => "Click to copy a color   ·   Arrow keys move a pixel   ·   Tab for another mode   ·   Esc to cancel",
            Kind.Video or Kind.Gif when ed.Region != null => (kind == Kind.Gif ? "Double-click the area to start the GIF" : "Double-click the area to start recording") + "   ·   Drag to move or resize   ·   Right-click to clear",
            Kind.Video or Kind.Gif => "Drag the area to record   ·   Click a window   ·   Space for the whole screen   ·   Esc to cancel",
            Kind.Text when ed.Region != null => "Double-click the area to copy its text   ·   Right-click it to clear   ·   Esc to cancel",
            Kind.Text => "Drag over the text   ·   Click a window   ·   Esc to cancel",
            _ when marks.Typing != null => "Type the text   ·   Enter to finish   ·   Shift+Enter for a new line",
            _ when marks.Selected != null => "Drag to move   ·   Drag a handle to resize   ·   Wheel for its size   ·   Delete to remove" +
                (marks.Selected.Kind == Tool.Text ? "   ·   Double-click to change the text" : "   ·   Esc to let go"),
            _ when marks.Draws => "Draw on the picture   ·   Click a drawing to change it   ·   Right-click it to remove it   ·   Double-click the area to capture",
            _ when ed.Region != null => "Double-click the area to capture it   ·   Drag to move or resize   ·   Right-click to clear",
            _ => "Drag an area   ·   Click a window   ·   Space for the whole screen   ·   Tab for another mode   ·   Esc to cancel",
        });
        if (text.Length == 0) return;
        var (tw, _) = c.Measure(text, 12.5f * k, FontWeight.Medium);
        // at the bottom, out of the bars' way; under the bars when the pointer is down there
        var b = Box.Centered(full.W / 2, full.H - 40 * k, tw + 32 * k, 34 * k);
        if (Math.Abs(cy - b.CY) < b.H / 2 + 70 * k && Math.Abs(cx - b.CX) < b.W / 2 + 70 * k)
            b = Box.Centered(full.W / 2, barsBottom + 12 * k + b.H / 2, b.W, b.H);
        c.Fill(b, Col.Gray(0.12f, 0.88f), b.H / 2);
        c.Stroke(b, Col.White.A(0.12f), b.H / 2, 1);
        c.Text(text, b, 12.5f * k, Col.White.A(0.92f), FontWeight.Medium, HAlign.Center);
    }

    /// <summary>A magnified circle of the pixels around the pointer, the one under it outlined, with where it is (or its color).</summary>
    void Loupe(Canvas c, Box full, float cx, float cy)
    {
        var cur = ed.Cursor;
        var src = kind == Kind.Color ? desk : view;
        float cell = MathF.Round(150 * k / cells), d = cell * cells, r = d / 2;
        float lx = cx + 28 * k + r, ly = cy + 28 * k + r;
        if (lx + r > full.W - 4) lx = cx - 28 * k - r;
        if (ly + r + 34 * k > full.H - 4) ly = cy - 28 * k - r - 34 * k;
        var box = Box.Centered(lx, ly, d, d);
        using (var g = Gfx.D2DFactory.CreateEllipseGeometry(new Ellipse(new Vector2(lx, ly), r, r)))
        {
            c.Push(g);
            for (int j = 0; j < cells; j++)
                for (int i = 0; i < cells; i++)
                {
                    var (pr, pg, pb) = src.At(cur.X + i - cells / 2, cur.Y + j - cells / 2);
                    c.Fill(new Box(box.X + i * cell, box.Y + j * cell, cell, cell), new Color4(pr / 255f, pg / 255f, pb / 255f, 1));
                }
            for (int i = 1; i < cells; i++)
            {
                c.Line(box.X + i * cell, box.Y, box.X + i * cell, box.Bottom, Col.Black.A(0.12f));
                c.Line(box.X, box.Y + i * cell, box.Right, box.Y + i * cell, Col.Black.A(0.12f));
            }
            var mid = new Box(box.X + cells / 2 * cell, box.Y + cells / 2 * cell, cell, cell);
            c.Stroke(mid.Inset(-1), Col.Black.A(0.8f), 0, 1);
            c.Stroke(mid, Col.White, 0, 1.5f);
            c.Pop();
        }
        c.Ring(lx, ly, r, Col.Black.A(0.35f), 3 * k);
        c.Ring(lx, ly, r, Col.White.A(0.95f), 1.5f * k);

        var (cr, cg, cb) = src.At(cur.X, cur.Y);
        string label = kind == Kind.Color ? $"#{cr:X2}{cg:X2}{cb:X2}" : $"X: {cur.X - mon.Left}  Y: {cur.Y - mon.Top}";
        var (tw, _) = c.Measure(label, 12 * k, FontWeight.SemiBold);
        float sw = kind == Kind.Color ? 18 * k : 0;
        var lb = Box.Centered(lx, ly + r + 18 * k, tw + 20 * k + sw, 24 * k);
        c.Fill(lb, Col.Black.A(0.78f), 12 * k);
        if (kind == Kind.Color)
        {
            var sb = Box.Centered(lb.X + 15 * k, lb.CY, 12 * k, 12 * k);
            c.Fill(sb, new Color4(cr / 255f, cg / 255f, cb / 255f, 1), 3 * k);
            c.Stroke(sb, Col.White.A(0.35f), 3 * k, 1);
        }
        c.Text(label, new Box(lb.X + sw, lb.Y, lb.W - sw, lb.H), 12 * k, Col.White, FontWeight.SemiBold, HAlign.Center);
    }

    // ---- input -----------------------------------------------------------------------------------------------

    // The pointer's handlers, apart from the window's messages so a test can drive them (points in screen pixels).

    internal void Moved(POINT p, bool shift)
    {
        ed.MoveTo(p, shift);
        if (selecting) { SelectText(ed.Cursor, false); hoverButton = null; return; }
        if (marks.Editing != null) marks.Drag(V(ed.Cursor), shift);
        else if (marks.Drawing != null) marks.Move(V(ed.Cursor), shift);
        hoverButton = marks.Drawing == null && marks.Editing == null && !ed.Dragging ? ButtonAt(ed.Cursor) : null;
    }

    internal void LeftDown(POINT p)
    {
        // the bars first: in every mode, a click on them is never a pick
        if (ButtonAt(p) is string id) { buttons.First(b => b.id == id).act(); return; }
        if (kind == Kind.Color) { ed.MoveTo(p); Finish(new Result { Kind = kind, Color = desk.At(ed.Cursor.X, ed.Cursor.Y) }); return; }
        if (NeedNow != null) return;
        if (hwnd != 0) Win32.SetCapture(hwnd);
        ed.MoveTo(p);
        var v = V(ed.Cursor);
        if (kind == Kind.Screenshot)
        {
            // a press in the text being typed puts the caret there, and a drag selects; anywhere else ends it first
            if (marks.Typing != null)
            {
                if (marks.At(v) == marks.Typing) { selecting = true; SelectText(ed.Cursor, false); return; }
                marks.CommitText();
            }
            // what's drawn comes before drawing more, as in ShareX: a handle of the selected drawing resizes it, a
            // drawing picks it up to move (and selects it)
            int h = marks.HandleAt(v, (byFinger ? 18 : 7) * k);
            if (h >= 0) { marks.Grab(marks.Selected, h, v); return; }
            if (marks.At(v) is { } hit) { marks.Grab(hit, -1, v); if (Annotations.Hides(hit.Kind)) Reblur(); return; }
            marks.Selected = null;
        }
        if (Drawing) marks.Down(v);
        else ed.Down(p);
    }

    internal void LeftUp(POINT p)
    {
        if (kind == Kind.Color) return;
        if (selecting) { SelectText(p, true); return; }
        if (marks.Editing != null)
        {
            var m = marks.EndEdit();
            if (Annotations.Hides(m.Kind)) Reblur();
        }
        else if (marks.Drawing != null)
        {
            bool blur = Annotations.Hides(marks.Drawing.Kind);
            marks.Up();
            if (blur) Reblur();
        }
        else if (!Drawing) ed.Up(p);
    }

    bool selecting;   // the button is down in the text being typed

    /// <summary>The mouse in the text being typed, from the press to its release (<paramref name="done"/>).</summary>
    void SelectText(POINT p, bool done)
    {
        if (!selecting) return;
        if (done) selecting = false;
        if (marks.Typing is { } m) marks.Box.Mouse(IndexIn(m, V(p)), done, HeldKey(0x10), Ui.Clock.Now);
    }

    static int IndexIn(Annotations.Mark m, Vector2 p)
    {
        if (m.Text.Length == 0) return 0;
        using var l = LayoutOf(m);
        var hit = l.HitTestPoint(p.X - m.A.X, p.Y - m.A.Y, out var trailing, out _);
        return (int)hit.TextPosition + (trailing ? (int)hit.Length : 0);
    }

    /// <summary>
    /// Text put on the picture: into the one being typed, or a new one to go on typing in. That goes where the pointer is
    /// (from the clipboard panel, where it was when the panel opened), or in the middle where it would be out of the
    /// picture or under the bars, and up from the screen's bottom as far as it needs.
    /// </summary>
    internal void Put(string text, bool fromPanel)
    {
        if (kind != Kind.Screenshot) { Say("Text can only be added to a screenshot"); return; }
        text = text?.Replace("\0", "");
        if (string.IsNullOrEmpty(text)) { Say("There's no text to paste"); return; }
        LetGo();
        if (marks.Typing == null)
        {
            text = text.Trim('\r', '\n');
            if (text.Trim().Length == 0) { Say("There's no text to paste"); return; }
            var at = fromPanel && PanelFrom() is { } was ? was : ed.Cursor;
            var pic = ed.Region ?? mon;
            if (!In(pic, at) || at.Y - mon.Top < barsBottom) at = new POINT(pic.Left + pic.Width / 3, pic.Top + pic.Height / 2);
            marks.BeginText(V(at));
        }
        marks.Box.Insert(text, Ui.Clock.Now);
        KeepOnScreen();
    }

    /// <summary>A text that grows past the right or the bottom of the screen moves back onto it: what's past it isn't in the picture.</summary>
    void KeepOnScreen()
    {
        if (marks.Typing is not { } m) return;
        using var l = LayoutOf(m);
        var size = l.Metrics;
        float wide = m.A.X + size.WidthIncludingTrailingWhitespace + 12 * k - mon.Right, over = m.A.Y + size.Height + 8 * k - mon.Bottom;
        if (wide > 0 || over > 0) m.Points[0] = new(wide > 0 ? Math.Max(mon.Left + 12 * k, m.A.X - wide) : m.A.X, over > 0 ? Math.Max(mon.Top + 8 * k, m.A.Y - over) : m.A.Y);
    }

    /// <summary>Ctrl+V or Shift+Insert, the user's or the clipboard panel's.</summary>
    void Paste(bool fromPanel) => Put(Copied(), fromPanel);
    /// <summary>The words on the clipboard (tests replace it).</summary>
    internal Func<string> Copied = Win32.GetClipboardText;

    internal void DoubleClicked(POINT p)
    {
        // two quick clicks on a button are two clicks (Undo pressed fast undid every other one)
        if (ButtonAt(p) != null) { LeftDown(p); return; }
        if (kind == Kind.Color || NeedNow != null) return;
        // a text on the picture: typed into again, not the area taken
        if (kind == Kind.Screenshot && marks.At(V(p)) is { Kind: Tool.Text } t) { if (t == marks.Typing) marks.Box.SelectWordAt(IndexIn(t, V(p))); else marks.EditText(t); return; }
        // drawing, with no area here to take: the second of two quick strokes is a stroke (it was lost)
        if (Drawing && ed.EdgesAt(p) < 0) { LeftDown(p); return; }
        marks.CommitText();
        ed.DoubleClick(p);
    }

    internal void RightDown(POINT p)
    {
        if (kind == Kind.Color) { Finish(null); return; }
        ed.MoveTo(p);
        // ShareX: a right-click on a drawing removes it; on the region clears it; anywhere else closes
        if (marks.Typing != null) { marks.DropText(); return; }
        if (marks.Drawing != null) { marks.Remove(marks.Drawing); marks.Up(); return; }
        if (marks.Editing != null) { LetGo(); return; }
        if (kind == Kind.Screenshot && marks.At(V(ed.Cursor)) is { } hit)
        {
            bool blur = Annotations.Hides(hit.Kind);
            marks.Delete(hit);
            if (blur) Reblur();
            return;
        }
        ed.RightDown(p);
    }

    /// <summary>The wheel: over a selected drawing, its size; with Ctrl, the size for what's drawn next; else the magnifier's zoom, as in ShareX.</summary>
    internal void Wheel(int delta, bool ctrl)
    {
        int dir = delta > 0 ? 1 : -1;
        if (kind == Kind.Screenshot && marks.Selected is { } m && marks.Typing == null)
        {
            marks.Grow(m, dir);
            if (Annotations.Hides(m.Kind)) Reblur();
            return;
        }
        if (kind == Kind.Screenshot && ctrl) { marks.SizeStep = Math.Clamp(marks.SizeStep + dir, 0, Annotations.Sizes.Length - 1); return; }
        // the magnifier: wheel up shows fewer pixels, bigger
        cells = Math.Clamp(cells - 2 * dir, 7, 31);
    }

    /// <summary>A key with a drawing selected: Delete removes it, Esc lets go of it, the arrow keys move it (Shift: 10 px). True when the key was for it.</summary>
    internal bool SelectionKey(Annotations.Mark m, int vk, bool shift, bool ctrl, bool alt)
    {
        if (ctrl || alt) return false;
        if (vk is 0x2E or 0x08) { LetGo(); bool blur = Annotations.Hides(m.Kind); marks.Delete(m); if (blur) Reblur(); return true; }
        if (vk == 0x1B) { LetGo(); marks.Selected = null; return true; }
        if (vk is >= 0x25 and <= 0x28)
        {
            float step = shift ? 10 : 1;
            var by = vk switch { 0x25 => new Vector2(-step, 0), 0x26 => new Vector2(0, -step), 0x27 => new Vector2(step, 0), _ => new Vector2(0, step) };
            LetGo();
            marks.Nudge(m, by);
            if (Annotations.Hides(m.Kind)) Reblur();
            return true;
        }
        return false;
    }

    [UnmanagedCallersOnly]
    static nint Proc(nint h, uint m, nint w, nint l)
    {
        try { if (current is { } o && o.hwnd == h && o.Handle(m, w, l, m is Win32.WM_KEYDOWN or Win32.WM_SYSKEYDOWN ? Win32.GetMessageExtraInfo() : 0) is nint r) return r; }
        catch (Exception ex) { Log.E("capture", $"message 0x{m:X}", ex); current?.Finish(null); }
        return Win32.DefWindowProcW(h, m, w, l);
    }

    static bool Held(int vk) => (Win32.GetKeyState(vk) & 0x8000) != 0;

    static POINT Pointer() { Win32.GetCursorPos(out var p); return p; }

    static Vector2 V(POINT p) => new(p.X, p.Y);

    /// <summary>The pointer the overlay shows where it is now: a hand over a button, a resize arrow over a handle or an
    /// edge, a crosshair while picking or drawing. The README's animation draws the same one.</summary>
    internal int CursorId()
    {
        int id;
        int mh = kind == Kind.Screenshot && marks.Typing == null && marks.Drawing == null ? marks.HandleAt(V(ed.Cursor), 7 * k) : -1;
        if (hoverButton != null) id = Win32.IDC_HAND;
        else if (mh >= 0 && marks.Selected?.Kind != Tool.Arrow)
            id = (mh % 4) switch { 0 => IDC_SIZENWSE, 1 => IDC_SIZENS, 2 => IDC_SIZENESW, _ => IDC_SIZEWE };
        else if (mh >= 0 || marks.Editing != null) id = IDC_SIZEALL;
        else if (kind == Kind.Screenshot && marks.Typing == null && marks.Drawing == null && marks.At(V(ed.Cursor)) != null) id = IDC_SIZEALL;
        else if (Drawing && marks.Current == Tool.Text || marks.Typing != null && marks.At(V(ed.Cursor)) == marks.Typing) id = Win32.IDC_IBEAM;
        else if (kind == Kind.Color || Drawing || ed.Creating) id = IDC_CROSS;
        else id = ed.EdgesAt(ed.Cursor) switch
        {
            0 => IDC_SIZEALL,
            RegionEditor.L | RegionEditor.T or RegionEditor.R | RegionEditor.B => IDC_SIZENWSE,
            RegionEditor.R | RegionEditor.T or RegionEditor.L | RegionEditor.B => IDC_SIZENESW,
            RegionEditor.L or RegionEditor.R => IDC_SIZEWE,
            RegionEditor.T or RegionEditor.B => IDC_SIZENS,
            _ => IDC_CROSS,
        };
        return id;
    }

    /// <summary>A button's box on the screen, after a frame has been drawn; for the README's animation.</summary>
    internal RECT? ButtonRect(string id)
    {
        foreach (var b in buttons) if (b.id == id) return new RECT(mon.Left + (int)b.box.X, mon.Top + (int)b.box.Y, mon.Left + (int)b.box.Right, mon.Top + (int)b.box.Bottom);
        return null;
    }

    string ButtonAt(POINT p)
    {
        float x = p.X - mon.Left, y = p.Y - mon.Top;
        foreach (var b in buttons) if (x >= b.box.X && x < b.box.Right && y >= b.box.Y && y < b.box.Bottom) return b.id;
        if (!byFinger) return null;
        // a fingertip is wider than they are: the nearest one it lands beside
        string near = null; float best = 10 * k;
        foreach (var b in buttons)
        {
            float d = Vector2.Distance(new Vector2(x, y), new Vector2(Math.Clamp(x, b.box.X, b.box.Right), Math.Clamp(y, b.box.Y, b.box.Bottom)));
            if (d < best) { best = d; near = b.id; }
        }
        return near;
    }

    // ---- a finger or a pen -------------------------------------------------------------------------------------
    // Handled here, not as Windows' stand-in mouse: that one only starts once the finger has moved, so an area or a
    // stroke began well past where it was put down.

    internal enum Touch { Down, Move, Up, Lost }
    uint contact;          // the finger or pen that's down (the first; others are ignored)
    bool byFinger;         // what's used now is a finger: wider targets
    bool aiming, wandered;
    POINT contactFrom, tapAt, mouseAt = new(int.MinValue, 0);
    double tapTime = -10;

    void Hand(bool finger)
    {
        if (byFinger == finger) return;
        byFinger = finger;
        ed.Grip = (int)((finger ? 18 : 7) * k); ed.Slop = (int)((finger ? 10 : 4) * k);
    }

    bool TouchMessage(uint m, nint w)
    {
        uint id = (uint)(w & 0xFFFF);
        if (m == 0x24C /*WM_POINTERCAPTURECHANGED*/)
        {
            if (id != contact || contact == 0) return false;
            Contact(Touch.Lost, id, ed.Cursor, false, false, 0);
            return true;
        }
        if (!Win32.GetPointerInfo(id, out var pi) || pi.pointerType == Win32.PT_MOUSE) return false;
        bool pen = pi.pointerType == 3 /*PT_PEN*/, barrel = (pi.pointerFlags & 0x20 /*SECONDBUTTON*/) != 0;
        Contact(m == Win32.WM_POINTERDOWN ? Touch.Down : m == Win32.WM_POINTERUP ? Touch.Up : Touch.Move, id, pi.ptPixelLocation, pen, barrel, Environment.TickCount64 / 1000.0);
        return true;
    }

    /// <summary>A finger or pen put down, moved or lifted (screen pixels, seconds); apart from the messages so a test can drive it.</summary>
    internal void Contact(Touch what, uint id, POINT p, bool pen, bool barrel, double now)
    {
        if (closed) return;
        if (what is Touch.Up or Touch.Lost && id != contact) return;
        if (ending) { if (what is Touch.Up or Touch.Lost) { contact = 0; ReleaseTick(); } return; }
        switch (what)
        {
            case Touch.Down:
                if (contact != 0) return;
                contact = id; contactFrom = p; wandered = false; aiming = false; endKey = 0;
                Hand(!pen);
                if (ClosesWhatsOver()) return;
                if (barrel) { RightDown(p); break; }
                // a color is under the fingertip: it's aimed with the magnifier, and taken when the finger lifts
                if (kind == Kind.Color && !pen && ButtonAt(p) == null) { aiming = true; Moved(p, false); break; }
                float near = (pen || Drawing ? 8 : 24) * k;
                bool second = now - tapTime < Win32.GetDoubleClickTime() / 1000.0 && Vector2.Distance(V(p), V(tapAt)) < near;
                tapTime = -10;
                if (second) DoubleClicked(p); else LeftDown(p);
                break;
            case Touch.Move:
                if (contact == 0 && pen) { Hand(false); Moved(p, Held(0x10)); break; }   // a pen over the screen points like a mouse
                if (id != contact || swallowed) return;
                if (Vector2.Distance(V(p), V(contactFrom)) > ed.Slop) wandered = true;
                Moved(p, Held(0x10));
                break;
            case Touch.Up:
                contact = 0;
                if (swallowed) { swallowed = false; return; }
                if (hwnd != 0) Win32.ReleaseCapture();
                if (aiming) { aiming = false; LeftDown(p); break; }
                if (!wandered) { tapTime = now; tapAt = p; }
                LeftUp(p);
                hoverButton = null;
                if (hwnd != 0) Shell.TouchKeyboard.Want(hwnd, marks.Typing != null);
                break;
            case Touch.Lost:
                contact = 0; aiming = swallowed = false;
                if (hwnd != 0) Win32.ReleaseCapture();
                LetGo();
                break;
        }
        if (!closed && !ending) Settle();
    }

    bool sent;   // the last key down was one of Isola's own (the clipboard panel's paste, an emoji it types)
    /// <summary>The pointer, and whether a key is held (tests replace them).</summary>
    internal Func<POINT> PointerAt = Pointer;
    internal Func<int, bool> HeldKey = Held;

    internal nint? Handle(uint m, nint w, nint l = 0, nint extra = 0)
    {
        if (closed) return null;
        if (ending)
        {
            if (m == Win32.WM_TIMER && (nuint)w == ReleaseTimer) { ReleaseTick(); return 0; }
            if (m is >= 0x245 and <= 0x24C && TouchMessage(m, w)) return 0;
            // the release (and anything else) that would have gone to the app below
            if (m is >= Win32.WM_MOUSEMOVE and <= 0x20E || m is >= 0x100 and <= 0x109) { if (m is Win32.WM_LBUTTONUP or 0x205 or 0x208 or 0x20C or 0x101 or 0x105) ReleaseTick(); return 0; }
            if (m == Win32.WM_SETCURSOR) { Win32.SetCursor(Win32.LoadCursorW(0, Win32.IDC_ARROW)); return 1; }
            return null;
        }
        if (m is Win32.WM_KEYDOWN or Win32.WM_SYSKEYDOWN) sent = extra == Win32.OwnButton;
        if (m is Win32.WM_KEYDOWN or Win32.WM_SYSKEYDOWN or Win32.WM_CHAR && !sent && KeysTaken()) return 0;
        switch (m)
        {
            // a finger or pen held still is about to draw or drag: not Windows' press and hold, which ends as a
            // right-click and closed capture mode
            case 0x02CC /*WM_TABLET_QUERYSYSTEMGESTURESTATUS*/: return 0x00000001 /*no press and hold*/ | 0x00010000 /*no flicks*/;
            case Win32.WM_POINTERDOWN:
            case Win32.WM_POINTERUPDATE:
            case Win32.WM_POINTERUP:
            case 0x24C /*WM_POINTERCAPTURECHANGED*/:
                return TouchMessage(m, w) ? 0 : null;
            case Win32.WM_SETCURSOR:
            {
                int id = CursorId();
                Win32.SetCursor(Win32.LoadCursorW(0, id));
                return 1;
            }
            case Win32.WM_MOUSEMOVE:
            {
                var p = PointerAt();
                // (Windows also says so when nothing moved, a window having changed under the pointer: after a finger,
                // that put the pointer back where the mouse was last left)
                if (contact != 0 || p.X == ed.Cursor.X && p.Y == ed.Cursor.Y || p.X == mouseAt.X && p.Y == mouseAt.Y) return 0;
                mouseAt = p;
                Hand(false);
                Moved(p, HeldKey(0x10));
                Settle();
                return 0;
            }
            case Win32.WM_LBUTTONDOWN:
                endKey = 0;
                Hand(false);
                if (ClosesWhatsOver()) return 0;
                LeftDown(PointerAt());
                if (!closed && !ending) Settle();
                return 0;
            case Win32.WM_LBUTTONUP:
                Win32.ReleaseCapture();
                if (swallowed) return 0;
                LeftUp(PointerAt());
                if (!closed && !ending) Settle();
                return 0;
            case Win32.WM_LBUTTONDBLCLK:
                // (the click before it only closed what was over the capture: this one is the first here)
                bool first = swallowed;
                if (ClosesWhatsOver()) return 0;
                if (first) LeftDown(PointerAt()); else DoubleClicked(PointerAt());
                if (!closed && !ending) Settle();
                return 0;
            case Win32.WM_RBUTTONDOWN:
                endKey = 0;
                if (ClosesWhatsOver()) return 0;
                Win32.ReleaseCapture();
                RightDown(PointerAt());
                if (!closed && !ending) Settle();
                return 0;
            case 0x207 /*WM_MBUTTONDOWN*/ or 0x20B /*WM_XBUTTONDOWN*/: ClosesWhatsOver(); return 0;
            case Win32.WM_MOUSEWHEEL:
                Wheel((short)((long)w >> 16), HeldKey(0x11));
                Settle();
                return 0;
            case Win32.WM_CHAR:
                // Enter, Backspace and the rest that isn't a letter come as keys
                if (w < 32 || w == 0x7f || HeldKey(0x11) && !HeldKey(0x12)) return 0;
                if (marks.Typing != null) { marks.Char((char)w, false); KeepOnScreen(); Settle(); }
                else if (sent && NeedNow == null) { Put(((char)w).ToString(), true); Settle(); }   // an emoji from the clipboard panel
                return 0;
            case Win32.WM_KEYDOWN:
            case Win32.WM_SYSKEYDOWN:
            {
                int vk = (int)w;
                if (vk is 0x0D or 0x1B && (l >> 30 & 1) != 0) return 0;   // held since it ended a text: it would take the picture, or close
                if (vk == 0xE7) return 0;   // a character on its way (WM_CHAR), not a key
                endKey = vk;   // if this key ends it, its release is held back too
                if (vk == 0x09 && marks.Typing == null) { NextMode(HeldKey(0x10) ? -1 : 1); Settle(); return 0; }
                bool ctrl = HeldKey(0x11), alt = HeldKey(0x12), shift = HeldKey(0x10);
                if ((ctrl && !alt && vk == 'V' || shift && !ctrl && !alt && vk == 0x2D /*Insert*/) && NeedNow == null) { Paste(sent); Settle(); return 0; }
                if (kind == Kind.Color)
                {
                    if (vk == 0x1B) { Finish(null); return 0; }
                    if (vk == 0x0D) { Finish(new Result { Kind = kind, Color = desk.At(ed.Cursor.X, ed.Cursor.Y) }); return 0; }
                    if (vk is >= 0x25 and <= 0x28) { ed.Key(vk, shift, false, false); Settle(); }
                    return 0;
                }
                if (marks.Typing != null)
                {
                    // typing: Enter and Esc end the text (not the capture); the characters come as WM_CHAR
                    if (vk == 0x1B || vk == 0x0D && !shift) marks.CommitText();
                    else if (vk != 0x09 && !(ctrl && alt)) { marks.Box.Key(vk, ctrl && vk != 0x0D, shift, Ui.Clock.Now); KeepOnScreen(); }
                    Settle();
                    return 0;
                }
                // a mode that can't be used yet: Enter gets what it needs, Esc closes, nothing picks an area
                // Ctrl+C: copy it, as everywhere (the area, or the whole screen)
                if (ctrl && vk == 'C' && NeedNow == null) { Take(); Settle(); return 0; }
                if (NeedNow is { } nd)
                {
                    if (vk == 0x1B) { Finish(null); return 0; }
                    if (vk == 0x0D && nd.Busy?.Invoke() != true) nd.Get();
                    Settle();
                    return 0;
                }
                if (kind == Kind.Screenshot && marks.Selected is { } sel && SelectionKey(sel, vk, shift, ctrl, alt)) { Settle(); return 0; }
                if (kind == Kind.Screenshot)
                {
                    // Ctrl+Z undoes; Ctrl+Y and Ctrl+Shift+Z redo, as in every editor
                    if (ctrl && vk == 'Z' && !shift) { UndoRedo(false); Settle(); return 0; }
                    if (ctrl && (vk == 'Y' || vk == 'Z')) { UndoRedo(true); Settle(); return 0; }
                    if (!ctrl && !alt && Tools.FirstOrDefault(t => t.key[0] == vk) is { name: not null } pick) { Pick(pick.tool); Settle(); return 0; }
                    if (!ctrl && !alt && vk == 'F' && marks.Typing == null) { ToggleFill(); Settle(); return 0; }
                }
                ed.Key(vk, shift, ctrl, alt);
                Settle();
                return 0;
            }
            case Win32.WM_MOUSEACTIVATE or 0x24B /*WM_POINTERACTIVATE*/: Activating(); return null;
            case Win32.WM_ACTIVATE: HoldPointer((w & 0xFFFF) != 0); return null;
            case Win32.WM_ACTIVATEAPP:
                // another app took the foreground (Alt+Tab, a notification clicked): the frozen screen is stale now
                // at once: the press that took it away belongs to that app, and an invisible window waiting for its
                // release would swallow what the user does there next
                if (w == 0) { endKey = 0; contact = 0; IsDown = _ => false; Finish(null); }
                return 0;
        }
        return null;
    }
}
