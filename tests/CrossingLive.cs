using System.Runtime.InteropServices;
using Isola.App;
using Isola.Arrange;
using Isola.Native;
using Isola.Shell;

namespace Isola.Tests;

/// <summary>
/// Isola.Tests.exe --crossing: a window nobody sees (it's all transparent and takes nothing) dragged between two real
/// screens with different scales, by a made-up pointer, and how often Windows had it change its size.
/// </summary>
static unsafe class CrossingLive
{
    static int changes;
    [UnmanagedCallersOnly] static nint Proc(nint h, uint m, nint w, nint l)
    {
        if (m == 0x2E0 /*WM_DPICHANGED*/) { changes++; var r = (RECT*)l; Win32.SetWindowPos(h, 0, r->Left, r->Top, r->Width, r->Height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE); return 0; }
        return Win32.DefWindowProcW(h, m, w, l);
    }
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);

    public static void Go()
    {
        var all = new RealDisplays().Monitors().Select(m => new Pane(Win32.MonitorRect(m.Handle), Win32.GetDpiForMonitor(m.Handle, 0, out uint d, out _) == 0 ? d / 96f : 1)).OrderBy(p => p.Bounds.Left).ToList();
        if (all.Count < 2 || all[0].Scale == all[1].Scale) { Console.WriteLine("needs two screens with different scales"); return; }
        nint inst = Win32.GetModuleHandleW(null);
        fixed (char* name = "Isola.Tests.Crossing") { var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &Proc, hInstance = inst, lpszClassName = name }; Win32.RegisterClassExW(&wc); }
        nint h = Win32.CreateWindowExW(Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE, "Isola.Tests.Crossing", "", 0xCF0000 /*WS_OVERLAPPEDWINDOW*/, 100, 100, 1400, 1000, 0, 0, inst, 0);
        SetLayeredWindowAttributes(h, 0, 0, 2); Win32.ShowWindow(h, 4);
        var clock = new RealClock(); var drag = new WindowDrag(clock); var none = new Magnet([], [], 0); var works = all.Select(p => p.Bounds).ToList();
        int line = all[0].Bounds.Right, top = Math.Max(all[0].Bounds.Top, all[1].Bounds.Top) + 150;
        void Pump(double s) { double e = clock.Now + s; do { while (Win32.PeekMessageW(out var m, 0, 0, 0, Win32.PM_REMOVE)) Win32.DispatchMessageW(m); drag.Run.Step(clock.Now); Thread.Sleep(2); } while (clock.Now < e); }
        foreach (bool aware in new[] { false, true })
        foreach (double grab in new[] { 0.1, 0.5, 0.85 })
            foreach (bool right in new[] { true, false })
            {
                drag.Run.Set = new DragSettings(0, 0, false, true, 0);
                Win32.SetWindowPos(h, 0, right ? line - 2000 : line + 700, top, 1200, 900, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE); Pump(0.05); var f = drag.Frame(h).Value; changes = 0;
                var p = new POINT(f.Left + (int)(grab * f.Width), f.Top + 15); var was = f; int off = 0;
                drag.Run.Begin(new DragStart(h, p, f, null, right ? all[0].Scale : all[1].Scale, new Dictionary<nint, RECT>(), none, none, works, (grab, 15), Panes: aware ? all : null)); drag.Run.Move(p, clock.Now);
                for (int i = 0; i < 200; i++) { p.X += right ? 16 : -16; if (i % 5 == 4) p.X += right ? -24 : 24; drag.Run.Move(p, clock.Now); Pump(0.002); f = drag.Frame(h).Value; off = Math.Max(off, Math.Max(f.Left - p.X, p.X - f.Right)); }
                int during = changes; Pump(0.1); drag.Run.Release(p, clock.Now); Pump(0.2); f = drag.Frame(h).Value;
                Console.WriteLine($"{(aware ? "with" : "without")} the crossing minded, held at {grab:0.00}, to the {(right ? "right" : "left")}: {during} changes of size, {changes - during} after; {was.Width}x{was.Height} -> {f.Width}x{f.Height}, at most {off} px off the pointer");
            }
        // one that stands at the edge in a smaller size, and gets its own back as it's pulled away
        foreach (bool aware in new[] { false, true })
            foreach (int back in new[] { 4, 14, 40 })
            {
                Win32.SetWindowPos(h, 0, line - 1500, top, 640, 1000, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE); Pump(0.05); Win32.SetWindowPos(h, 0, line - 660, top, 640, 1000, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE); Pump(0.05);
                var f = drag.Frame(h).Value; changes = 0; var p = new POINT(f.Left + 80, f.Top + 15);
                drag.Run.Begin(new DragStart(h, p, f, new RECT(300, top, 300 + 1833, top + 1109), all[0].Scale, new Dictionary<nint, RECT>(), none, none, works, (80.0 / f.Width, 15), Panes: aware ? all : null)); drag.Run.Move(p, clock.Now);
                for (int i = 0; i < 30; i++) { p.X += 1; p.Y += 1; drag.Run.Move(p, clock.Now); Pump(0.002); }
                for (int i = 0; i < 900 / back; i++) { p.X -= back; drag.Run.Move(p, clock.Now); Pump(0.002); }
                drag.Run.Release(p, clock.Now); Pump(0.3); f = drag.Frame(h).Value;
                Console.WriteLine($"{(aware ? "with" : "without")} the crossing minded, pulled {back} px at a time: 1833x1109 asked for, {f.Width}x{f.Height} at rest, {changes} changes of size");
            }
        Win32.DestroyWindow(h);
    }
}
