using System.Diagnostics;
using System.Runtime.InteropServices;
using Isola.Native;
using Isola.Render;
using Color4 = Vortice.Mathematics.Color4;

namespace Isola.Tests;

/// <summary>
/// How evenly a window scrolls beside the island on this PC's own screens, with the two on one graphics device and on one
/// each: the main loop's way of taking turns, with two windows nobody sees (clear all through, and clicks go past them).
/// </summary>
static unsafe class PacePerf
{
    [UnmanagedCallersOnly]
    static nint Proc(nint h, uint m, nint w, nint l) => Win32.DefWindowProcW(h, m, w, l);

    static nint Window(string cls, RECT at)
    {
        fixed (char* name = cls)
        {
            var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &Proc, hInstance = Win32.GetModuleHandleW(null), lpszClassName = name };
            Win32.RegisterClassExW(&wc);
        }
        nint h = Win32.CreateWindowExW(Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_TOPMOST | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TRANSPARENT | 0x80000 /*layered*/,
            cls, "", Win32.WS_POPUP, at.Left, at.Top, at.Width, at.Height, 0, 0, Win32.GetModuleHandleW(null), 0);
        Win32.ShowWindow(h, 4);
        return h;
    }

    public static int Run()
    {
        Gfx.Init(false);
        Win32.GetCursorPos(out _);
        foreach (var (x, y) in Places()) { nint m = Win32.MonitorFromPoint(new POINT(x, y), 2); if (!screens.Contains(m)) screens.Add(m); }
        // what a device of its own costs
        long Private() { using var me = Process.GetCurrentProcess(); return me.PrivateMemorySize64 >> 20; }
        long before = Private(); foreach (var n in new[] { Gfx.Beside, "Isola.Switcher" }) { var t = Stopwatch.StartNew(); Gfx.LaneFor(n); long now = Private(); Console.WriteLine($"{n}: made in {t.ElapsedMilliseconds} ms, {now - before} MB"); before = now; }
        Gfx.Trim(); Console.WriteLine($"trimmed: {Private() - before} MB");
        int no = 0;
        foreach (nint mon in screens)
            foreach (int how in new[] { 0, 1, 2 })
                Case(mon, how, ++no);
        return 0;
    }

    static readonly List<nint> screens = new();
    static IEnumerable<(int, int)> Places() { for (int x = -8000; x <= 8000; x += 400) for (int y = -4000; y <= 4000; y += 400) yield return (x, y); }

    static void Case(nint mon, int how, int no)
    {
        bool apart = how > 0;
        var r = Win32.MonitorRect(mon); var q = how == 2 ? Win32.MonitorRect(screens.First(m => m != mon)) : r;
        nint hp = Window("Isola.PacePanel" + no, new RECT(r.Left + 200, r.Top + 200, r.Left + 1000, r.Top + 1300)), hi = Window("Isola.PaceIsland" + no, new RECT(q.Left + q.Width / 2 - 500, q.Top, q.Left + q.Width / 2 + 500, q.Top + 600));
        using var island = new Surface(hi, 1000, 600) { Lane = Gfx.Main };
        using var panel = apart ? new Surface(hp, 800, 1100) { Queue = 2 } : new Surface(hp, 800, 1100) { Lane = Gfx.Main, Queue = 2 };
        Canvas ci = new(), cp = new();
        var gaps = new List<double>(); double end = 0, present = 0, begin = 0, worst = 0, last = double.NaN, ie = 0, ip = 0; int n = 0;
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < 3)
        {
            while (Win32.PeekMessageW(out var msg, 0, 0, 0, Win32.PM_REMOVE)) { Win32.TranslateMessage(msg); Win32.DispatchMessageW(msg); }
            if (!panel.WaitForScreenRefresh()) { Console.WriteLine("  that screen isn't this GPU's"); break; }
            double t = sw.Elapsed.TotalMilliseconds; if (!double.IsNaN(last)) gaps.Add(t - last); last = t;
            Draw(panel, cp, 500); double b = sw.Elapsed.TotalMilliseconds - t - panel.LastEndDrawMs - panel.LastPresentMs;
            Draw(island, ci, 60);
            if (n++ > 10) { begin += b; end += panel.LastEndDrawMs; present += panel.LastPresentMs; ie += island.LastEndDrawMs; ip += island.LastPresentMs; worst = Math.Max(worst, panel.LastPresentMs + panel.LastEndDrawMs + b); }
        }
        if (gaps.Count > 20)
        {
            gaps = gaps.Skip(10).ToList(); double med = gaps.OrderBy(g => g).ElementAt(gaps.Count / 10);
            Console.WriteLine($"{r.Width}x{r.Height} {new[] { "one device", "a device each", "a device each, island on the other screen" }[how],-42}: {gaps.Average():0.0} ms apart (refresh {med:0.0}, Windows composes at {Win32.CompositorHz():0}), {gaps.Count(g => g > 1.5 * med)} of {gaps.Count} missed; panel builds {begin / n:0.0}, EndDraw {end / n:0.0}, Present {present / n:0.0} (longest {worst:0.0}); island EndDraw {ie / n:0.0}, Present {ip / n:0.0}");
        }
        Win32.DestroyWindow(hp); Win32.DestroyWindow(hi);
    }

    static void Draw(Surface s, Canvas c, int shapes)
    {
        c.Begin(s.Begin());
        for (int i = 0; i < shapes; i++) c.Fill(new Box(i % 20 * 38, i / 20 * 30, 34, 26), new Color4(1, 1, 1, 0.0001f), 6);
        s.End();
    }
}
