using System.Diagnostics;
using System.Runtime.InteropServices;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.App;

public enum StepState { Pending, Running, Done, Failed, Skipped }

public sealed class SetupStep
{
    public string Title = "", Detail = "";
    public StepState State;
    public Action Skip;    // offered while it waits on the user elsewhere (the Store)
}

/// <summary>
/// The setup wizard: IsolaSetup.exe unpacks the island to a temporary
/// folder and runs it with --setup-wizard, so the wizard is drawn by the
/// island's own renderer and looks like its settings. Pages: what this computer has,
/// the options, the install with a line per step (the
/// download tools among them: part of Isola, so there's nothing to choose), and
/// done. The island itself is installed by the setup program it came from
/// (/silent /nolaunch), so there is one install path for the wizard, updates
/// and silent installs alike.
///
/// When the other kind of install is there (the Microsoft Store version for
/// this setup, or the GitHub install for the Store version's first start), the
/// first page asks whether to replace it, keeping settings or not (Switchover).
///
/// Exit codes: 0 installed (or replaced), 2 closed before installing, 1 failed,
/// 3 the window couldn't be made (setup then falls back to its plain dialogs).
/// </summary>
public sealed unsafe partial class SetupWizard
{
    nint hwnd;
    /// <summary>The title bar, drawn in the window's own glass (GlassCaption).</summary>
    GlassCaption caption;
    Surface surface;
    readonly Canvas canvas = new();
    readonly Ux ux = new();
    float scale = 1;
    bool dirty = true, quit;
    int page, exitCode = 2;
    readonly string setupExe;
    static SetupWizard current;

    // checks (filled in the background)
    volatile bool checksDone;
    bool winOk = true, fontOk = true, btOk = true;
    string windowsName;
    string WindowsRow() => winOk ? windowsName ??= SystemInfo.WindowsShort() : "Needs Windows 10 version 2004 or later";
    internal static string WindowsRowForTest => new SetupWizard(null).WindowsRow();
    string access = "…";

    // options
    bool optAutostart = true;

    // already installed: update, repair or uninstall
    const int PWelcome = 0, POptions = 1, PInstalling = 2, PDone = 3, PMaintain = 4, PReplace = 5;

    // the other kind of install: Store for this setup, GitHub for the Store version
    enum Other { None, Store, GitHub }
    Other other;
    bool replaceAgreed, keepData = true;
    // running as the Store version, asked whether to replace the GitHub install
    bool StoreSide => other == Other.GitHub;
    enum Action { Update, Repair, Uninstall }
    Action action = Action.Repair;
    bool wipeData;
    // opened by Windows' Uninstall ("uninstall") or Modify ("maintain"): straight to Repair / Uninstall
    string maintain;
    Version installed, latestOnline;
    string onlineUrl, onlineSha, onlineNote = "Checking GitHub…";
    volatile bool onlineDone;
    readonly Version mine = typeof(SetupWizard).Assembly.GetName().Version is { } mv ? new Version(mv.Major, mv.Minor, Math.Max(0, mv.Build)) : new Version(1, 0, 0);
    Version UpdateTo => Choices(installed, mine, latestOnline).updateTo;
    bool CanUpdate => Choices(installed, mine, latestOnline).update;
    bool CanRepair => Choices(installed, mine, latestOnline).repair;

    /// <summary>
    /// What the wizard offers over an installed island: an update to the newer
    /// of this setup and GitHub's newest, if either is newer; a repair with this
    /// setup's version unless that would go backwards.
    /// </summary>
    internal static (bool update, Version updateTo, bool repair) Choices(Version installed, Version mine, Version online)
    {
        var to = online != null && online > mine ? online : mine;
        return (installed != null && to > installed, to, installed != null && mine >= installed);
    }

    readonly List<SetupStep> steps = new();
    volatile bool installing, finished, anyFailed;
    readonly string installedExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Isola", "Isola.exe");

    SetupWizard(string setup) { setupExe = setup; }
    int previewPage = -1;

    void Preview()
    {
        page = previewPage;
        if (page >= PReplace) { other = page == PReplace ? Other.Store : Other.GitHub; page = PReplace; checksDone = true; return; }
        if (page >= 2 && page <= 3)
        {
            var a = Add("Icon font"); a.State = StepState.Done; a.Detail = "Installed for your account";
            var b = Add("Isola"); b.State = StepState.Done; b.Detail = "Installed; starts when you sign in";
            var t = Add("Download tools"); t.State = page == 2 ? StepState.Running : StepState.Done; t.Detail = page == 2 ? "Getting FFmpeg… 46 of 106 MB" : "Installed: downloads, conversion and recording are ready";
            installing = page == 2; finished = page == 3; exitCode = 0;
        }
    }

    [LibraryImport("dwmapi.dll")] private static partial int DwmExtendFrameIntoClientArea(nint h, int* margins);

    public static int Run(string[] args)
    {
        int i = Array.IndexOf(args, "--setup");
        string setup = i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        // --preview-page N: show a page with sample steps and run nothing (for
        // screenshots); it opens on the main screen without taking the focus
        int pi = Array.IndexOf(args, "--preview-page");
        int preview = pi >= 0 && pi + 1 < args.Length && int.TryParse(args[pi + 1], out int pp) ? pp : -1;
        if (preview < 0 && (setup == null || !File.Exists(setup))) { Log.E("wizard", "no setup program given", null); return 3; }
        try
        {
            // Programs started from here (the installed island as the wizard closes, setup)
            // inherit the working folder; the wizard's own temp folder
            // would stay locked by the island and never be cleaned up.
            try { Directory.SetCurrentDirectory(Path.GetTempPath()); } catch { }
            Win32.OleInitialize(0);
            Gfx.Init(false);
            var w = current = new SetupWizard(setup) { previewPage = preview };
            // asked first: the Store version would otherwise keep this one from starting
            if (preview < 0 && Shared.Switchover.StoreInstalled()) { w.other = Other.Store; w.page = PReplace; Log.I("wizard", "the Microsoft Store version is installed"); }
            else if (preview < 0 && Array.IndexOf(args, "--maintain") is int mi && mi >= 0 && mi + 1 < args.Length) w.OpenForMaintenance(args[mi + 1]);
            if (!w.Create()) return 3;
            return w.Loop();
        }
        catch (Exception ex) { Log.Crash("wizard", ex); return 3; }
    }

    /// <summary>
    /// The Store version's first question when the GitHub install is also
    /// there, before the island starts. 0 replaced, 2 not now, 1 failed, 3 the
    /// window couldn't be made.
    /// </summary>
    public static int RunReplace()
    {
        try
        {
            Win32.OleInitialize(0);
            Gfx.Init(false);
            var w = current = new SetupWizard(null) { other = Other.GitHub, page = PReplace, checksDone = true };
            if (!w.Create()) return 3;
            int r = w.Loop();
            w.surface?.Dispose();
            current = null;
            return r;
        }
        catch (Exception ex) { Log.E("wizard", "replace question failed", ex); return 3; }
    }

    bool Create()
    {
        nint inst = Win32.GetModuleHandleW(null);
        fixed (char* name = "Isola.Setup")
        {
            var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &Proc, hInstance = inst, lpszClassName = name, hCursor = Win32.LoadCursorW(0, Win32.IDC_ARROW) };
            string ico = Path.Combine(AppContext.BaseDirectory, "assets", "island.ico");
            // at the screen's scale, so the taskbar and Alt+Tab get the .ico's own picture for their size, not a stretched one
            uint sdpi = Win32.GetDpiForSystem();
            int big = Win32.GetSystemMetricsForDpi(11 /*SM_CXICON*/, sdpi), small = Win32.GetSystemMetricsForDpi(49 /*SM_CXSMICON*/, sdpi);
            wc.hIcon = Win32.LoadImageW(0, ico, 1, big, big, 0x10); wc.hIconSm = Win32.LoadImageW(0, ico, 1, small, small, 0x10);
            Win32.RegisterClassExW(&wc);
        }
        // on the screen with the pointer, at its scale
        Win32.GetCursorPos(out var pt);
        if (previewPage >= 0) pt = new POINT(0, 0);   // the main screen, wherever the pointer is
        nint mon = Win32.MonitorFromPoint(pt, 2);
        Win32.GetDpiForMonitor(mon, 0, out uint dpi, out _);
        var wa = Win32.MonitorRect(mon, work: true);
        scale = Fits(wa, Math.Max(1, dpi / 96f));
        int w = (int)(720 * scale), h = (int)(560 * scale);
        hwnd = Win32.CreateWindowExW(Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_APPWINDOW, "Isola.Setup", StoreSide ? "Isola" : "Isola Setup",
            // a caption and a minimize box, but no system menu: with WS_SYSMENU Windows draws its own minimize,
            // maximize and close under the two the wizard draws, and its minimize shows through the glass
            0x00C00000 /*caption*/ | 0x00020000 /*minimize*/, wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2, w, h, 0, 0, inst, 0);
        if (hwnd == 0) return false;
        int dark = 1, acrylic = 3, round = 2;
        Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, 4);
        Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_SYSTEMBACKDROP_TYPE, &acrylic, 4);
        Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_WINDOW_CORNER_PREFERENCE, &round, 4);
        int* margins = stackalloc int[4] { -1, -1, -1, -1 };
        DwmExtendFrameIntoClientArea(hwnd, margins);
        caption = new GlassCaption(hwnd, () => scale, () => dirty = true, StoreSide ? "Isola" : "Isola Setup", canMaximize: false);
        caption.Apply();
        Win32.GetClientRect(hwnd, out var rc);
        surface = new Surface(hwnd, rc.Width, rc.Height) { Dpi = 96 * scale };
        ux.RequestFrame = () => dirty = true;
        ux.Now = () => Ui.Clock.Now;
        Ui.Init(hwnd);
        if (previewPage >= 0) { Win32.ShowWindow(hwnd, 4 /*SW_SHOWNOACTIVATE*/); Preview(); }
        else { Win32.ShowWindow(hwnd, Win32.SW_SHOWNORMAL); Win32.SetForegroundWindow(hwnd); }
        if (!StoreSide) Task.Run(Check);
        Log.I("wizard", StoreSide ? "asking whether to replace the GitHub install" : "setup wizard opened");
        return true;
    }

    /// <summary>The wizard's scale on a screen with this much free: Windows' own, or as large as fits (a small laptop at
    /// a high scale had its buttons under the taskbar, and the window can't be resized).</summary>
    internal static float Fits(RECT free, float scale) => Math.Max(0.5f, Math.Min(scale, Math.Min(free.Width / 720f, free.Height / 560f)));

    /// <summary>Straight to the Repair / Uninstall page, with Uninstall chosen when that's what was clicked in Windows.</summary>
    internal void OpenForMaintenance(string mode)
    {
        maintain = mode;
        page = PMaintain;
        if (mode == "uninstall") action = Action.Uninstall;
        Log.I("wizard", "opened from Windows' " + (mode == "uninstall" ? "Uninstall" : "Modify"));
    }

    void Check()
    {
        try
        {
            winOk = SetupChecks.WindowsSupported(Environment.OSVersion.Version);
            fontOk = SetupChecks.IconFontPresent();
            access = SetupChecks.NotificationAccess();
            btOk = SetupChecks.BluetoothPresent();
            installed = SetupChecks.InstalledVersion(installedExe);
            if (installed != null) { if (maintain != "uninstall") action = CanUpdate ? Action.Update : Action.Repair; Task.Run(CheckOnline); }
            // nothing there after all (removed by hand): the wizard installs it, as from a download
            else if (maintain != null) { maintain = null; action = Action.Repair; page = PWelcome; }
            Log.I("wizard", $"checks: windows={winOk} font={fontOk} notifications={access} bluetooth={btOk}");
        }
        catch (Exception ex) { Log.E("wizard", "checks failed", ex); }
        checksDone = true;
        Ui.Post(() => dirty = true);
    }

    /// <summary>The newest release on GitHub, with the installed island's own token (the repository is private).</summary>
    // the installed island's own settings (where its GitHub token is), wherever this copy runs from
    static string InstalledConfig => Environment.GetEnvironmentVariable("ISOLA_HOME") is { Length: > 0 } h
        ? Path.Combine(h, "isola.config.json")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Isola", "isola.config.json");

    void CheckOnline()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Isola-Setup/1.0");
            var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Services.Updater.Repo}/releases?per_page=30");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = http.Send(req);
            if (!resp.IsSuccessStatusCode) { onlineNote = $"GitHub said {(int)resp.StatusCode}: couldn't look for a newer release"; return; }
            var best = Services.Updater.Latest(System.Text.Json.Nodes.JsonNode.Parse(new StreamReader(resp.Content.ReadAsStream()).ReadToEnd()) as System.Text.Json.Nodes.JsonArray);
            if (best is { } b) { latestOnline = new Version(b.ver.Major, b.ver.Minor, Math.Max(0, b.ver.Build)); onlineUrl = b.assetUrl; onlineSha = b.sha; }
            onlineNote = latestOnline == null ? "No releases found" : $"Newest on GitHub: v{Services.Updater.Short(latestOnline)}";
            if (CanUpdate && action == Action.Repair) action = Action.Update;
        }
        catch (Exception ex) { onlineNote = Services.NetError.InWords(ex, "GitHub"); }
        finally { onlineDone = true; Ui.Post(() => dirty = true); }
    }

    int Loop()
    {
        double lastStep = Ui.Clock.Now;
        // the swap chain's frame-latency wait, taken while waiting for messages: the frame it signaled is drawn
        // without waiting on it again (it counts down once per signal, so a second wait would miss that vsync)
        bool vsyncTaken = false;
        while (!quit)
        {
            while (Win32.PeekMessageW(out var msg, 0, 0, 0, Win32.PM_REMOVE))
            {
                if (msg.message == Win32.WM_QUIT) { quit = true; break; }
                Win32.TranslateMessage(msg); Win32.DispatchMessageW(msg);
            }
            if (quit) break;
            Ui.Drain(); Ui.RunTimers();
            double now = Ui.Clock.Now;
            bool spin = !checksDone || installing;
            if (dirty || ux.Step(0) || spin)
            {
                if (surface.FrameWaitHandle == 0 || vsyncTaken || Win32.WaitForSingleObject(surface.FrameWaitHandle, 0) == 0)
                {
                    vsyncTaken = false;
                    ux.Step(Math.Clamp(now - lastStep, 0, 0.05)); lastStep = now; dirty = false;
                    var ctx = surface.Begin(); canvas.Begin(ctx);
                    try { Render(); } catch (Exception ex) { Log.E("wizard", "render failed", ex); }
                    surface.End();
                }
            }
            else lastStep = now;
            // while anything moves (a page sliding on its own, a spinner), wake on the next vsync, not after a fixed
            // pause: a 200 ms wait between frames made page changes slow and choppy
            bool moving = dirty || spin || ux.Step(0);
            nint fw = surface.FrameWaitHandle;
            if (moving && fw != 0 && !vsyncTaken)
                vsyncTaken = Win32.MsgWaitForMultipleObjectsEx(1, &fw, 100, Win32.QS_ALLINPUT, Win32.MWMO_INPUTAVAILABLE) == 0;
            else if (!moving)
                Win32.MsgWaitForMultipleObjectsEx(0, null, 200, Win32.QS_ALLINPUT, Win32.MWMO_INPUTAVAILABLE);
        }
        Log.I("wizard", "setup wizard closed: " + exitCode);
        Log.Flush();
        return exitCode;
    }

    [UnmanagedCallersOnly]
    static nint Proc(nint h, uint m, nint w, nint l)
    {
        try { if (current != null && current.hwnd == h) { var r = current.Handle(m, w, l); if (r.HasValue) return r.Value; } }
        catch (Exception ex) { Log.E("wizard", $"message 0x{m:X}", ex); }
        return Win32.DefWindowProcW(h, m, w, l);
    }

    nint? Handle(uint m, nint w, nint l)
    {
        float X() => Win32.LoWord(l) / scale;
        float Y() => Win32.HiWord(l) / scale - GlassCaption.H;   // the page sits below the title bar
        if (caption?.Handle(m, w, l) is nint byCaption) return byCaption;   // the title bar's own messages
        switch (m)
        {
            case Win32.WM_SIZE: if (surface != null) { surface.Resize(Win32.LoWord(l), Win32.HiWord(l)); dirty = true; } return 0;
            case Win32.WM_DPICHANGED:
            {
                scale = Win32.HiWord(w) / 96f; surface.Dpi = 96 * scale;
                var r = *(RECT*)l; Win32.SetWindowPos(hwnd, 0, r.Left, r.Top, r.Width, r.Height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
                dirty = true; return 0;
            }
            case Win32.WM_ERASEBKGND: return 1;
            case Win32.WM_MOUSEMOVE:
            {
                var tme = new TRACKMOUSEEVENT { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = Win32.TME_LEAVE, hwndTrack = hwnd };
                Win32.TrackMouseEvent(ref tme);
                ux.Move(X(), Y()); dirty = true;
                Win32.SetCursor(Win32.LoadCursorW(0, ux.CursorAt(X(), Y()) == CursorKind.Hand ? Win32.IDC_HAND : Win32.IDC_ARROW));
                return 0;
            }
            case Win32.WM_MOUSELEAVE: ux.Leave(); dirty = true; return 0;
            case Win32.WM_LBUTTONDOWN: Win32.SetCapture(hwnd); ux.Down(X(), Y()); dirty = true; return 0;
            case Win32.WM_LBUTTONUP: Win32.ReleaseCapture(); ux.Up(X(), Y()); dirty = true; return 0;
            case Win32.WM_KEYDOWN: return KeyDown((int)w, Win32.GetKeyState(0x10) < 0, (l >> 30 & 1) != 0) ? 0 : null;
            case Win32.WM_CLOSE:
                if (installing) return 0;            // never half-way: the install finishes first
                Win32.DestroyWindow(hwnd); return 0;
            case 0x0002 /*WM_DESTROY*/:
                quit = true;
                Closed();
                // The Store version's question runs on the island's own thread,
                // just before the island starts: a WM_QUIT left in the queue
                // ended the island the moment it was ready.
                if (!StoreSide) Win32.PostQuitMessage(0);
                return 0;
        }
        return null;
    }

    /// <summary>
    /// The keys of any setup: Tab and the arrows between its controls, Space for a switch, Enter for the blue button and
    /// Esc for Back or Cancel. (It answered none at all.)
    /// </summary>
    internal bool KeyDown(int vk, bool shift, bool again)
    {
        dirty = true;
        var on = ux.Focused is { } id ? ux.Find(id) : null;
        switch (vk)
        {
            case 0x0D when on == null || on.Id.StartsWith("o:") || on.Id.StartsWith("c:"):
                // held down, it doesn't run through the pages
                if (again || ux.LiveZone("p:") is not { } go) return true;
                // removing Isola isn't one stray Enter away: the first shows the button, the next presses it
                if (page == PMaintain && action == Action.Uninstall) ux.FocusOn(go.Id); else go.Click();
                return true;
            case 0x1B:
                if (installing || again) return true;
                if ((ux.Find("back") ?? ux.Find("cancel")) is { } back) back.Click(); else if (page == PDone) Win32.DestroyWindow(hwnd);
                return true;
            default:
                if (!ux.FocusKey(vk, false, shift, again)) return false;
                // one of a set: going to it chooses it
                if (vk is >= 0x25 and <= 0x28 && ux.Focused is { } to && to != on?.Id && to.StartsWith("c:")) ux.Find(to)?.Click();
                return true;
        }
    }

    // ======================================================================
    // drawing
    // ======================================================================

    static readonly Color4 Blue = Col.Hex(0x0a84ff), Green = Col.Hex(0x34c759), Amber = Col.Hex(0xff9f0a), Red = Col.Hex(0xff453a);
    int[] Order => StoreSide ? new[] { PReplace, PInstalling }
                 : other == Other.Store ? BaseOrder.Prepend(PReplace).ToArray() : BaseOrder;
    int[] BaseOrder => installed != null && action == Action.Uninstall ? new[] { PWelcome, PMaintain, PInstalling, PDone }
                 : installed != null ? new[] { PWelcome, PMaintain, POptions, PInstalling, PDone }
                 : new[] { PWelcome, POptions, PInstalling, PDone };

    /// <summary>A page with sample steps drawn off screen, at the window's size (tests).</summary>
    /// <summary>The wizard as Windows' Uninstall or Modify opens it over an installed version (tests).</summary>
    internal static (Ux ux, int page, string action) MaintainForTest(Vortice.Direct2D1.ID2D1DeviceContext ctx, string mode, Version installedVersion)
    {
        var w = new SetupWizard(null) { checksDone = true, winOk = true, onlineDone = true };
        w.OpenForMaintenance(mode);
        w.installed = installedVersion;
        if (mode != "uninstall") w.action = w.CanUpdate ? Action.Update : Action.Repair;
        w.canvas.Begin(ctx);
        w.Render(706, 560 - 7);
        return (w.ux, w.page, w.action.ToString());
    }

    /// <summary>A wizard on a page, driven by the test with its keys and its own frames.</summary>
    internal static SetupWizard ForKeys(int page, Version installed = null) => new(null) { checksDone = true, winOk = true, page = page, installed = installed, onlineDone = true };
    internal void FrameForTest(Vortice.Direct2D1.ID2D1DeviceContext ctx) { ux.Now = () => Ui.Clock.Now; canvas.Begin(ctx); Render(706, 560 - 7); }
    internal Ux UxForTest => ux;
    internal (int page, string action, bool autostart, bool installing) NowForTest => (page, action.ToString(), optAutostart, installing);
    internal static Ux DrawForTest(Vortice.Direct2D1.ID2D1DeviceContext ctx, int page)
    {
        var w = new SetupWizard(null) { previewPage = page, checksDone = true, winOk = true };
        w.Preview(); w.canvas.Begin(ctx);
        w.Render(706, 560 - 7);
        return w.ux;
    }

    void Render()
    {
        Win32.GetClientRect(hwnd, out var rc);
        Render(rc.Width / scale, rc.Height / scale);
    }

    void Render(float W, float H)
    {
        var c = canvas;
        ux.BeginFrame(c);
        H -= GlassCaption.H;
        // one tint from top to bottom, the title bar's included
        // solid where Windows can't blur, as in Settings
        c.Fill(new Box(0, 0, W, H + GlassCaption.H), Col.Hex(0x1c1c20, Gfx.NoBlur ? 1 : 0.9f));
        caption?.Draw(c, ux, W);
        // the page below the title bar (pointer positions are moved up to match, in Handle)
        c.Transform = System.Numerics.Matrix3x2.CreateTranslation(0, GlassCaption.H) * c.Transform;
        // what is being installed: its name, with the tagline under it
        if (Logo(c) is { } logo) c.Image(logo, c.OnPixels(Box.Centered(W / 2, 30, 52 * logo.Size.Width / logo.Size.Height, 52)), smooth: true);
        // where we are
        var order = Order; int at = Math.Max(0, Array.IndexOf(order, page));
        float dx = W / 2 - (order.Length - 1) * 9;
        for (int i = 0; i < order.Length; i++)
            c.Circle(dx + i * 18, 73, i == at ? 3.5f : 2.5f, Col.White.A(i == at ? 0.9f : i < at ? 0.5f : 0.2f));

        var area = new Box(48, 92, W - 96, H - 92 - 76);
        // a step forward slides the new page in from the right, a step back from the left, so the motion says which way you went
        if (page != shownPage) { slideFrom = SlideDir(order, shownPage, page); shownPage = page; ux.Forget("wiz:slide"); }
        float slide = ux.AnimFrom("wiz:slide", slideFrom, 0, SpringSpec.Smooth);
        bool sliding = Math.Abs(slide) > 0.002f;
        if (sliding) { area = new Box(area.X + slide * 56, area.Y, area.W, area.H); c.Push(null, 1 - Math.Min(1, Math.Abs(slide)) * 0.7f); }
        switch (page)
        {
            case 0: Welcome(c, area); break;
            case 1: Options(c, area); break;
            case 2: Installing(c, area); break;
            case 3: Done(c, area); break;
            case 4: Maintain(c, area); break;
            case PReplace: Replace(c, area); break;
        }
        if (sliding) c.Pop();
        Buttons(c, W, H);
        ux.DrawFocus(c);
        ux.EndFrame();
    }

    int shownPage = -1; float slideFrom;

    static Vortice.Direct2D1.ID2D1Bitmap1 logoBmp; static int logoGen = -1;
    /// <summary>The name and tagline, from inside the exe, made once per graphics device.</summary>
    static Vortice.Direct2D1.ID2D1Bitmap1 Logo(Canvas c)
    {
        if (logoGen == Gfx.Generation) return logoBmp;
        logoGen = Gfx.Generation; logoBmp?.Dispose(); logoBmp = null;
        try
        {
            using var s = typeof(SetupWizard).Assembly.GetManifestResourceStream("wordmark.png");
            if (s != null) { var data = new byte[s.Length]; s.ReadExactly(data); logoBmp = Canvas.Decode(c.C, data); }
        }
        catch (Exception ex) { Log.W("wizard", "the logo didn't load: " + ex.Message); }
        return logoBmp;
    }

    /// <summary>1 when <paramref name="to"/> comes after <paramref name="from"/> in the flow (it slides in from the right), -1 before, 0 for the first page.</summary>
    internal static int SlideDir(int[] order, int from, int to)
    {
        if (from < 0 || from == to) return 0;
        int a = from == PReplace ? -1 : Array.IndexOf(order, from), b = to == PReplace ? -1 : Array.IndexOf(order, to);
        return Math.Sign(b - a);
    }

    void Title(Canvas c, Box a, string title, string sub)
    {
        c.Text(title, new Box(a.X, a.Y, a.W, 34), 24, Col.White, FontWeight.SemiBold);
        if (sub != null) c.Text(sub, new Box(a.X, a.Y + 36, a.W, 40), 12.5f, Col.White.A(0.6f), FontWeight.Normal, HAlign.Left, VAlign.Top, true);
    }

    // one line of a checklist: a state mark, a title and what it means
    void Line(Canvas c, float x, float y, float w, StepState st, string title, string detail, Color4? mark = null)
    {
        var row = new Box(x, y, w, 46);
        c.Fill(row, Col.White.A(0.05f), 8);
        float mx = row.X + 22, my = row.CY;
        switch (st)
        {
            case StepState.Running: Paint.Spinner(c, mx, my, 14, Col.White.A(0.8f), Ui.Clock.Now); break;
            case StepState.Done: c.Circle(mx, my, 9, (mark ?? Green).A(0.95f)); c.Icon(Glyph.Check, mx, my, 11, Col.Black); break;
            case StepState.Failed: c.Circle(mx, my, 9, (mark ?? Red).A(0.95f)); c.Icon(Glyph.Warning, mx, my, 10, Col.Black); break;
            case StepState.Skipped: c.Circle(mx, my, 9, Col.White.A(0.18f)); c.Text("–", Box.Centered(mx, my, 18, 18), 12, Col.White.A(0.7f), FontWeight.Bold, HAlign.Center); break;
            default: c.Ring(mx, my, 8, Col.White.A(0.25f), 1.5f); break;
        }
        c.Text(title, new Box(row.X + 44, row.Y + 6, row.W - 60, 18), 13, Col.White.A(0.95f), FontWeight.Medium);
        c.Text(detail ?? "", new Box(row.X + 44, row.Y + 24, row.W - 60, 16), 11.5f, Col.White.A(0.5f), FontWeight.Normal);
    }

    void Welcome(Canvas c, Box a)
    {
        string ver = typeof(SetupWizard).Assembly.GetName().Version is { } v ? Services.Updater.Short(v) : "";
        Title(c, a, installed != null ? "Isola " + ver : "Install Isola " + ver,
            installed != null ? $"Version {Services.Updater.Short(installed)} is installed. First, what this computer has:" : "For your account only. First, what this computer already has:");
        float y = a.Y + 74, w = a.W;
        if (!checksDone)
        {
            for (int i = 0; i < 5; i++) { Paint.Skeleton(c, new Box(a.X, y, w, 46), 8, Ui.Clock.Now); y += 52; }
            return;
        }
        Line(c, a.X, y, w, winOk ? StepState.Done : StepState.Failed, "Windows", WindowsRow()); y += 52;
        Line(c, a.X, y, w, fontOk ? StepState.Done : StepState.Pending, "Icon font", fontOk ? "Segoe Fluent Icons is installed" : "Missing (Windows 10): it will be installed from Microsoft"); y += 52;
        bool allowed = access == "Allowed";
        Line(c, a.X, y, w, allowed ? StepState.Done : StepState.Failed, "Notification access", allowed ? "Windows lets the island read notifications" : "Off in Windows settings: notifications and calls need it", allowed ? null : Amber);
        if (!allowed) ux.Pill("w:notif", new Box(a.Right - 150, y + 9, 136, 28), "Open settings", () => Services.Shell.Open("ms-settings:privacy-notifications"), Col.White);
        y += 52;
        Line(c, a.X, y, w, btOk ? StepState.Done : StepState.Failed, "Bluetooth", btOk ? "AirPods and device popups will work" : "No Bluetooth radio: device popups stay off", btOk ? null : Amber); y += 52;
    }

    // the other copy: what changes, and whether settings come along
    void Replace(Canvas c, Box a)
    {
        bool store = other == Other.Store;
        Title(c, a, store ? "Isola is also installed from the Microsoft Store" : "Isola is also installed from GitHub",
            store ? "Only one copy can run at a time. Replace it with this version from GitHub?"
                  : "Only one copy can run at a time. Replace it with this Microsoft Store version?");
        float y = a.Y + 80;
        var info = new Box(a.X, y, a.W, 62);
        c.Fill(info, Col.White.A(0.055f), 8);
        c.Icon(Glyph.Refresh, info.X + 24, info.CY, 15, Col.White.A(0.6f));
        c.Text(store ? "This version updates itself from GitHub" : "The Store keeps this version up to date",
            new Box(info.X + 50, info.Y + 11, info.W - 70, 20), 13.5f, Col.White.A(0.95f), FontWeight.Medium);
        c.Text(store ? "The Store version is removed" : "The GitHub version is removed",
            new Box(info.X + 50, info.Y + 32, info.W - 70, 18), 11.5f, Col.White.A(0.5f), FontWeight.Normal);
        y += 68;
        var row = new Box(a.X, y, a.W, 62);
        c.Fill(row, Col.White.A(0.055f), 8);
        c.Icon(Glyph.Settings, row.X + 24, row.CY, 15, Col.White.A(0.6f));
        c.Text("Keep my settings, notes and shelf", new Box(row.X + 50, row.Y + 11, row.W - 130, 20), 13.5f, Col.White.A(0.95f), FontWeight.Medium);
        c.Text(keepData ? "They carry over to this version" : "Start fresh: they're removed with the other copy",
            new Box(row.X + 50, row.Y + 32, row.W - 130, 18), 11.5f, Col.White.A(0.5f), FontWeight.Normal);
        ux.Switch("o:keep", row.Right - 60, row.CY, keepData, () => { keepData = !keepData; dirty = true; }, Blue);
    }

    void AgreeReplace()
    {
        if (other == Other.Store) { replaceAgreed = true; page = PWelcome; dirty = true; return; }
        StartReplaceGitHub();
    }

    void Maintain(Canvas c, Box a)
    {
        if (installed == null) { float sy = a.Y; for (int i = 0; i < 4; i++) { Paint.Skeleton(c, new Box(a.X, sy, a.W, i == 0 ? 34 : 62), 8, Ui.Clock.Now); sy += i == 0 ? 80 : 68; } return; }
        Title(c, a, $"Version {Services.Updater.Short(installed)} is installed", onlineDone ? onlineNote : "Checking GitHub for a newer release…");
        float y = a.Y + 80;
        Choice(c, a, ref y, Action.Update, CanUpdate ? $"Update to {Services.Updater.Short(UpdateTo)}" : "Update",
            CanUpdate ? (UpdateTo > mine ? "Downloads it from GitHub, verified, then installs; settings kept" : "Installs this version; settings kept")
                      : onlineDone ? "You have the newest version" : "Looking for a newer version…", CanUpdate);
        Choice(c, a, ref y, Action.Repair, $"Repair / reinstall {Services.Updater.Short(mine)}",
            CanRepair ? "Puts the program files back as new; settings, notes and shelf kept" : $"This setup is older than the installed {Services.Updater.Short(installed)}", CanRepair);
        Choice(c, a, ref y, Action.Uninstall, "Uninstall", "Removes the island, its sign-in start and shortcuts, and gives Windows' own popups back", true);
        if (action == Action.Uninstall)
        {
            var row = new Box(a.X + 28, y, a.W - 28, 50);
            c.Fill(row, Col.White.A(0.04f), 8);
            c.Text("Also remove my settings, notes and shelf", new Box(row.X + 16, row.Y, row.W - 100, row.H), 13, Col.White.A(0.9f), FontWeight.Medium);
            ux.Switch("o:wipe", row.Right - 56, row.CY, wipeData, () => { wipeData = !wipeData; dirty = true; }, Red);
        }
    }

    // a selectable row (one of three); one that doesn't apply is greyed out
    void Choice(Canvas c, Box a, ref float y, Action act, string title, string sub, bool enabled)
    {
        var row = new Box(a.X, y, a.W, 62);
        bool sel = action == act && enabled;
        c.Fill(row, Col.White.A(!enabled ? 0.03f : sel ? 0.11f : 0.055f), 8);
        if (sel) c.Stroke(row, Blue.A(0.8f), 8, 1.5f);
        float alpha = enabled ? 1 : 0.4f;
        float rx = row.X + 24;
        c.Ring(rx, row.CY, 8, Col.White.A((sel ? 0.9f : 0.35f) * alpha), 1.5f);
        if (sel) c.Circle(rx, row.CY, 4.5f, Blue);
        c.Text(title, new Box(row.X + 46, row.Y + 11, row.W - 60, 20), 13.5f, Col.White.A(0.95f * alpha), FontWeight.Medium);
        c.Text(sub, new Box(row.X + 46, row.Y + 32, row.W - 60, 18), 11.5f, Col.White.A(0.5f * alpha), FontWeight.Normal);
        if (enabled) { var z = ux.Add("c:" + act, row, () => { action = act; dirty = true; }, 8); z.Group = "what"; z.First = sel; }
        y += 68;
    }

    const float OptH = 54;   // four options and the privacy line above the buttons
    void Options(Canvas c, Box a)
    {
        Title(c, a, "Options", "Isola needs nothing else installed: it searches and reads your AirPods itself.");
        float y = a.Y + 68;
        Option(c, a, ref y, "auto", "Start when I sign in", "Starts the moment you sign in, before other startup apps", optAutostart, false, v => optAutostart = v);
        Included(c, a, ref y, "Download tools", "yt-dlp, FFmpeg and QuickJS (130 MB), for downloads, conversion and screen recording");
        // The privacy policy, shown before anything is installed: no account or
        // tracking, and it talks only to services the user sets up.
        var row = new Box(a.X, y, a.W, OptH);
        c.Icon(Glyph.Shield, row.X + 14, row.CY, 15, Col.White.A(0.55f));
        c.Text("Your privacy", new Box(row.X + 38, row.Y + 8, row.W - 190, 20), 13.5f, Col.White.A(0.9f), FontWeight.Medium);
        c.Text("No account or tracking. The policy lists everything it connects to.",
            new Box(row.X + 38, row.Y + 28, row.W - 190, 18), 11.5f, Col.White.A(0.5f), FontWeight.Normal);
        ux.Pill("privacy", new Box(row.Right - 150, row.CY - 14, 136, 28), "Privacy policy", () => Services.Shell.Open(PrivacyUrl), Col.White);
    }

    public const string PrivacyUrl = "https://github.com/Scriptily/isola-notch/blob/main/PRIVACY.md";

    // a switch row; an installed helper's row is greyed out with a check instead of a switch
    void Option(Canvas c, Box a, ref float y, string id, string title, string sub, bool value, bool present, Action<bool> set)
    {
        var row = new Box(a.X, y, a.W, OptH);
        c.Fill(row, Col.White.A(present ? 0.03f : 0.055f), 8);
        float alpha = present ? 0.45f : 1;
        c.Text(title, new Box(row.X + 20, row.Y + 8, row.W - 130, 20), 13.5f, Col.White.A(0.95f * alpha), FontWeight.Medium);
        c.Text(sub, new Box(row.X + 20, row.Y + 28, row.W - 130, 18), 11.5f, Col.White.A(0.5f * alpha), FontWeight.Normal);
        if (present)
        {
            c.Circle(row.Right - 40, row.CY, 10, Col.White.A(0.2f));
            c.Icon(Glyph.Check, row.Right - 40, row.CY, 11, Col.White.A(0.7f));
        }
        else ux.Switch("o:" + id, row.Right - 60, row.CY, value, () => { set(!value); dirty = true; }, Blue);
        y += OptH + 6;
    }

    // part of every install: said, with nothing to switch
    void Included(Canvas c, Box a, ref float y, string title, string sub)
    {
        var row = new Box(a.X, y, a.W, OptH);
        c.Fill(row, Col.White.A(0.055f), 8);
        c.Text(title, new Box(row.X + 20, row.Y + 8, row.W - 130, 20), 13.5f, Col.White.A(0.95f), FontWeight.Medium);
        c.Text(sub, new Box(row.X + 20, row.Y + 28, row.W - 130, 18), 11.5f, Col.White.A(0.5f), FontWeight.Normal);
        c.Text("Included", new Box(row.Right - 110, row.Y, 92, row.H), 12.5f, Col.White.A(0.55f), FontWeight.Medium, HAlign.Right);
        y += OptH + 6;
    }

    // ---- the download tools, as a step of the install ----
    static string DataDir => Path.GetDirectoryName(InstalledConfig)!;
    Services.DownloadTools ToolsOf() => new(Path.Combine(Path.GetDirectoryName(installedExe)!, Shared.ToolsCarry.Folder), Ui.Clock) { RemovedNote = Path.Combine(DataDir, "download-tools.removed") };

    void Installing(Canvas c, Box a)
    {
        string doing = StoreSide ? "Replacing" : uninstalled ? "Uninstalling" : installed == null ? "Installing" : action == Action.Update ? "Updating" : "Repairing";
        Title(c, a, finished ? (anyFailed ? (StoreSide ? "Couldn't replace it" : "Done, with a note") : "All set") : doing,
            finished ? (StoreSide && anyFailed ? "Isola from GitHub stays installed and keeps running." : null) : "This takes a moment. Leave this window open.");
        float y = a.Y + 74;
        lock (steps)
            foreach (var s in steps)
            {
                Line(c, a.X, y, a.W, s.State, s.Title, s.Detail);
                if (s.Skip != null && s.State == StepState.Running)
                {
                    var act = s.Skip;
                    ux.Pill("skip:" + s.Title, new Box(a.Right - 96, y + 9, 82, 28), "Skip", act, Col.White);
                }
                y += 52;
            }
    }

    void Done(Canvas c, Box a)
    {
        if (uninstalled)
        {
            Title(c, a, anyFailed ? "Isola wasn't removed" : "Isola was removed", anyFailed ? "It's still on this PC, with your settings, notes and shelf." : wipeData ? "Its program, sign-in start, shortcuts and your data are gone." : "Your settings, notes and shelf are kept in case you install it again.");
            float yy = a.Y + 90;
            lock (steps) foreach (var s in steps) { Line(c, a.X, yy, a.W, s.State, s.Title, s.Detail); yy += 52; }
            return;
        }
        Title(c, a, anyFailed ? "Isola is installed" : "Isola is ready",
            "It sits at the top of your screen. Hover to peek, click to open, and find settings behind the gear." +
            (anyFailed ? " One optional step didn't finish; the island works without it." : ""));
        float y = a.Y + 90;
        lock (steps) foreach (var s in steps) { Line(c, a.X, y, a.W, s.State, s.Title, s.Detail); y += 52; }
    }

    void Buttons(Canvas c, float W, float H)
    {
        float y = H - 58, bw = 120;
        var primary = new Box(W - 48 - bw, y, bw, 34);
        var secondary = new Box(primary.X - 12 - bw, y, bw, 34);
        switch (page)
        {
            case PReplace:
                Primary(primary, "Replace", AgreeReplace);
                ux.Pill("cancel", secondary, StoreSide ? "Not now" : "Cancel", () => Win32.DestroyWindow(hwnd), Col.White);
                break;
            case PWelcome:
                if (!checksDone) { c.Fill(primary, Col.White.A(0.08f), 17); Paint.Spinner(c, primary.CX, primary.CY, 14, Col.White.A(0.8f), Ui.Clock.Now); }
                else if (winOk || installed != null) Primary(primary, "Next", () => { page = installed != null ? PMaintain : POptions; dirty = true; });
                if (other == Other.Store) ux.Pill("back", secondary, "Back", () => { page = PReplace; dirty = true; }, Col.White);
                else ux.Pill("cancel", secondary, "Cancel", () => Win32.DestroyWindow(hwnd), Col.White);
                break;
            case PMaintain:
                if (action == Action.Uninstall) Primary(primary, "Uninstall", StartUninstall, Red);
                else if ((action == Action.Update && CanUpdate) || (action == Action.Repair && CanRepair)) Primary(primary, "Next", () => { page = POptions; dirty = true; });
                // the first page when Windows opened it: nothing to go back to
                if (maintain != null) ux.Pill("cancel", secondary, "Cancel", () => Win32.DestroyWindow(hwnd), Col.White);
                else ux.Pill("back", secondary, "Back", () => { page = PWelcome; dirty = true; }, Col.White);
                break;
            case POptions:
                Primary(primary, installed == null ? "Install" : action == Action.Update ? "Update" : "Repair", StartInstall);
                ux.Pill("back", secondary, "Back", () => { page = installed != null ? PMaintain : PWelcome; dirty = true; }, Col.White);
                break;
            case 2:
                if (finished && StoreSide) { if (anyFailed) Primary(primary, "Close", () => Win32.DestroyWindow(hwnd)); }
                else if (finished) Primary(primary, "Next", () => { page = 3; dirty = true; });
                else { c.Fill(primary, Col.White.A(0.08f), 17); Paint.Spinner(c, primary.CX, primary.CY, 14, Col.White.A(0.8f), Ui.Clock.Now); }
                break;
            case 3:
                // one way out: the island starts as the wizard closes, whichever way it's closed (see Closed)
                Primary(primary, exitCode == 0 && !uninstalled ? "Done" : "Close", () => Win32.DestroyWindow(hwnd));
                break;
        }
    }

    /// <summary>
    /// The window is going. After an install, repair or update the island starts now, however the wizard was closed
    /// (Done, the X, Alt+F4): with "Close" beside "Open", closing left nothing running until the next sign-in, right
    /// after the page said the island sits at the top of the screen.
    /// </summary>
    void Closed()
    {
        if (!finished || exitCode != 0 || uninstalled || StoreSide || islandStarted) return;
        islandStarted = true;
        try { StartProgram(installedExe); Log.I("wizard", "started the island"); }
        catch (Exception ex) { Log.E("wizard", "couldn't start the island", ex); }
    }
    bool islandStarted;
    internal static Action<string> StartProgram = exe => Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) });

    /// <summary>The last page after an install, or after an uninstall, and what closing it starts (tests).</summary>
    internal static (Ux ux, List<string> started) DoneForTest(Vortice.Direct2D1.ID2D1DeviceContext ctx, bool uninstall)
    {
        var w = new SetupWizard(null) { checksDone = true, winOk = true, finished = true, exitCode = 0, uninstalled = uninstall, page = 3 };
        w.canvas.Begin(ctx);
        w.Render(706, 560 - 7);
        var started = new List<string>();
        var was = StartProgram;
        StartProgram = started.Add;
        try { w.Closed(); w.Closed(); } finally { StartProgram = was; }
        return (w.ux, started);
    }

    void Primary(Box b, string label, System.Action click, Color4? tint = null)
    {
        ux.Add("p:" + label, b, click, 17);
        float h = ux.HoverT("p:" + label);
        canvas.Fill(b, Col.Mix(tint ?? Blue, Col.White, 0.12f * h), 17);
        canvas.Text(label, b, 13, Col.White, FontWeight.SemiBold, HAlign.Center);
    }

    // ======================================================================
    // installing
    // ======================================================================

    SetupStep Add(string title, string detail = "Waiting")
    {
        var s = new SetupStep { Title = title, Detail = detail };
        lock (steps) steps.Add(s);
        return s;
    }

    void Set(SetupStep s, StepState st, string detail) { s.State = st; s.Detail = detail; Ui.Post(() => dirty = true); }

    /// <summary>What an exit code of setup's means, for the ones with something to do about (Maintenance.StillRunning).</summary>
    internal static string SetupSaid(int code) => code == 5 ? "Isola is running as administrator. Quit it from its tray icon, then try again" : null;

    bool uninstalled;

    void StartUninstall()
    {
        page = PInstalling; installing = true; uninstalled = true; dirty = true;
        var st = Add("Isola", "Removing");
        Task.Run(() =>
        {
            try
            {
                Set(st, StepState.Running, "Closing it and removing its files");
                string setup = Path.Combine(Path.GetDirectoryName(installedExe)!, "IsolaSetup.exe");
                if (!File.Exists(setup)) setup = setupExe;
                var (code, _) = SetupChecks.Run(setup, "/uninstall /silent" + (wipeData ? " /wipe" : ""), 2 * 60 * 1000);
                if (code == 0) { Set(st, StepState.Done, wipeData ? "Removed, with your data" : "Removed; your data kept"); exitCode = 0; }
                else { Set(st, StepState.Failed, SetupSaid(code) ?? "Uninstall failed (" + code + "); details in setup.log"); exitCode = 1; anyFailed = true; }
            }
            catch (Exception ex) { Log.E("wizard", "uninstall failed", ex); anyFailed = true; exitCode = 1; }
            installing = false; finished = true;
            Ui.Post(() => dirty = true);
        });
    }

    // the Store version replacing the GitHub install; the island starts once it's gone
    void StartReplaceGitHub()
    {
        page = PInstalling; installing = true; dirty = true;
        var st = Add("Isola from GitHub", "Waiting");
        Task.Run(() =>
        {
            try
            {
                Set(st, StepState.Running, "Closing it and removing it");
                var (ok, d) = Shared.Switchover.ReplaceGitHub(keepData, Shared.Switchover.GitHubDir, Paths.Home,
                    (f, a) => SetupChecks.Run(f, a, 2 * 60 * 1000).code, m => Log.I("switch", m), Paths.LogFile);
                Set(st, ok ? StepState.Done : StepState.Failed, d);
                exitCode = ok ? 0 : 1; anyFailed = !ok;
            }
            catch (Exception ex) { Log.E("wizard", "replace failed", ex); Set(st, StepState.Failed, ex.Message); exitCode = 1; anyFailed = true; }
            installing = false; finished = true;
            Ui.Post(() => { dirty = true; if (!anyFailed) Ui.After(0.8, () => Win32.DestroyWindow(hwnd)); });
        });
    }

    void StartInstall()
    {
        page = 2; installing = true; dirty = true;
        var store = replaceAgreed ? Add("Microsoft Store version") : null;
        var font = fontOk ? null : Add("Icon font");
        var island = Add("Isola");
        var tools = ToolsOf();
        bool downloadsOn = true;
        try { if (installed != null && File.Exists(InstalledConfig)) downloadsOn = Config.Load(InstalledConfig).Downloads; } catch { }
        var dt = SetupTools.Wanted(installed != null, tools.Ready, tools.Declined, downloadsOn) ? Add("Download tools") : null;
        Task.Run(() =>
        {
            try
            {
                if (store != null)
                {
                    Set(store, StepState.Running, "Closing it and removing it");
                    void log(string m) => Log.I("switch", m);
                    var (ok, d) = Shared.Switchover.ReplaceStore(keepData, Shared.Switchover.Data, Shared.Switchover.StoreData, () => Shared.Switchover.RemoveStorePackage(log), log);
                    Set(store, ok ? StepState.Done : StepState.Failed, d);
                    if (!ok) anyFailed = true;
                }

                if (font != null)
                {
                    Set(font, StepState.Running, "Downloading from Microsoft");
                    var (ok, d) = SetupChecks.InstallIconFont();
                    Set(font, ok ? StepState.Done : StepState.Failed, ok ? d : "Couldn't install it: " + d + " (icons may show as boxes)");
                    if (!ok) anyFailed = true;
                }

                string runSetup = setupExe;
                if (installed != null && action == Action.Update && latestOnline != null && latestOnline > mine)
                {
                    Set(island, StepState.Running, $"Downloading v{Services.Updater.Short(latestOnline)} from GitHub");
                    var (file, err) = SetupChecks.DownloadVerified(onlineUrl, onlineSha, latestOnline);
                    if (file == null) { Set(island, StepState.Running, "Download failed (" + err + "); installing this version instead"); }
                    else runSetup = file;
                }
                Set(island, StepState.Running, "Copying files");
                var (code, output) = SetupChecks.Run(runSetup, "/silent /nolaunch" + (optAutostart ? "" : " /noautostart"), 5 * 60 * 1000);
                if (code == 0) { Set(island, StepState.Done, optAutostart ? "Installed; starts when you sign in" : "Installed"); exitCode = 0; }
                else { Set(island, StepState.Failed, SetupSaid(code) ?? "Setup failed (" + code + "); details in setup.log"); exitCode = 1; anyFailed = true; }

                Task<bool> getting = null;
                if (dt != null && code == 0) getting = SetupTools.GetAsync(tools, (s, d) => Set(dt, s, d));
                else if (dt != null) Set(dt, StepState.Skipped, "Isola wasn't installed");

                getting?.Wait();
            }
            catch (Exception ex) { Log.E("wizard", "install failed", ex); anyFailed = true; if (exitCode != 0) exitCode = 1; }
            installing = false; finished = true;
            Ui.Post(() => dirty = true);
        });
    }
}
