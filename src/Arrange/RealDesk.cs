using Isola.App;
using Isola.Native;
using Isola.Services;
using Isola.Shell;

namespace Isola.Arrange;

/// <summary>The windows and screens of this PC.</summary>
public sealed unsafe partial class RealDesk(WindowDrag drag, Func<IReadOnlyList<Shell.Monitor>> monitors) : IDesk
{
    // the same objects for as long as nothing about the screens changes, so that "the same screen" is a question of ==
    IReadOnlyList<Screen> screens = [];
    public IReadOnlyList<Screen> Screens()
    {
        var now = monitors().Select(m => new Screen(m.Handle, Win32.MonitorRect(m.Handle), Win32.MonitorRect(m.Handle, work: true),
            (Win32.GetDpiForMonitor(m.Handle, 0, out uint dpi, out _) == 0 && dpi > 0 ? dpi : 96) / 96f)).Where(s => s.Bounds.Width > 0).ToList();
        if (!now.SequenceEqual(screens)) screens = now;
        return screens;
    }

    public RECT? Frame(nint h) => drag.Frame(h);
    public bool Exists(nint h) => Win32.IsWindow(h);
    public bool Maximized(nint h) => Win32.IsZoomed(OpenWindows.Shown(h));
    public bool Minimized(nint h) => Win32.IsIconic(OpenWindows.Shown(h));
    public bool Sizes(nint h) => (Win32.GetWindowLongPtr(h, Win32.GWL_STYLE) & 0x40000 /*WS_THICKFRAME*/) != 0;
    public RECT? Normal(nint h) => OpenWindows.Own(h);
    public void Send(IReadOnlyList<(nint h, RECT to)> places, RECT? within) => drag.Send(places, within);
    public void Maximize(nint h, RECT normal, Screen on) { drag.Leave(h); if (!OpenWindows.Maximize(h, normal, on?.Handle ?? 0)) Log.D("arrange", $"{Win32.ClassName(h)} can't be maximized"); }
    public void Minimize(nint h) { drag.Leave(h); Win32.PostMessageW(OpenWindows.Shown(h), 0x112 /*WM_SYSCOMMAND*/, 0xF020 /*SC_MINIMIZE*/, 0); }

    public void Return(nint h) => OpenWindows.GoTo(h);

    /// <summary>Right under <paramref name="front"/>, in the order they lie in now: ones that stand with it.</summary>
    public static void Follow(nint front, IReadOnlyList<nint> others)
    {
        if ((Win32.GetWindowLongPtr(front, Win32.GWL_EXSTYLE) & Win32.WS_EX_TOPMOST) != 0) return;
        nint after = front;
        foreach (nint h in Down(others))
        {
            if ((Win32.GetWindowLongPtr(h, Win32.GWL_EXSTYLE) & Win32.WS_EX_TOPMOST) != 0) continue;
            Win32.SetWindowPos(h, after, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | 0x4000 /*SWP_ASYNCWINDOWPOS*/ | 0x200 /*SWP_NOOWNERZORDER*/);
            after = h;
        }
    }

    /// <summary>These windows from the topmost down.</summary>
    static List<nint> Down(IEnumerable<nint> l)
    {
        var left = l.ToHashSet(); var found = new List<nint>(); int guard = 0;
        for (nint h = Win32.GetTopWindow(0); h != 0 && left.Count > 0 && guard++ < 3000; h = Win32.GetWindow(h, 2 /*GW_HWNDNEXT*/)) if (left.Remove(h)) found.Add(h);
        return found;
    }
    public static nint Lowest(IEnumerable<nint> l) => Down(l) is { Count: > 0 } d ? d[^1] : l.First();
}
