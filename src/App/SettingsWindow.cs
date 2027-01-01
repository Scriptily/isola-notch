using System.Runtime.InteropServices;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Vortice.Mathematics;
using Monitor = Isola.Shell.Monitor;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.App;

/// <summary>
/// Settings, as a normal Windows 11 window (acrylic backdrop under our own
/// tint and grain, dark title bar) drawn by the island's own renderer. Every change applies immediately and is
/// saved a moment later; there is no Apply button to forget.
/// </summary>
public sealed unsafe partial class SettingsWindow : IMoving
{
    readonly App app;
    readonly Hub svc;
    readonly Func<Config> getCfg;
    readonly Action<Config> apply;
    /// <summary>What a drag shows while it moves (the island's glow, its size): no saving, no hotkeys, no services.
    /// Applying everything on each mouse move (hundreds a second, each saving the sealed config) made the wheel
    /// lag the faster it went and ran the fans.</summary>
    readonly Action<Config> preview;
    bool previewPending;
    nint hwnd;
    Surface surface;
    readonly Canvas canvas = new();
    readonly Ux ux = new();
    float scale = 1;
    int section;
    bool dirty = true;
    double lastFrame;
    long saveTimer;
    Config work;
    readonly Dictionary<string, TextBox> fields = new();
    string focusField;
    float scrollY, scrollTarget, contentH;
    string testResult = "";
    // A pressed button shows its spinner for at least a beat, even when the
    // work is done in 30 ms: otherwise it flashes, or shows nothing and looks
    // like the press missed.
    const double MinSpin = 0.45;
    double testAt = -1, checkAt = -1;
    bool Spinning(double since) => Ui.Clock.Now - since < MinSpin;
    static readonly Dictionary<nint, SettingsWindow> byHwnd = new();
    public bool Alive => hwnd != 0 && Win32.IsWindow(hwnd);

    bool gameRunning;
    /// <summary>
    /// While a game runs, the window is fully opaque: one 254 of 255 opaque (so a browser behind keeps drawing) is
    /// blended over everything on every frame, and open beside a G-Sync game it switched the game in and out of
    /// being sent straight to the screen as the focus moved, which flashed the screen. Set once as a game starts and
    /// once as it ends, not on every look.
    /// </summary>
    public void SetGameRunning(bool on)
    {
        if (gameRunning == on) return;
        gameRunning = on;
        if (Alive) SetLayeredWindowAttributes(hwnd, 0, (byte)(on ? 255 : 254), 2 /*LWA_ALPHA*/);
        Log.D("settings", on ? "fully opaque while a game runs" : "glass again: no game running");
    }

    float sideTarget, sideMax;
    Box sideBox;

    internal static readonly (string name, char glyph)[] Sections =
    {
        ("Appearance", ''), ("Behavior", ''), ("Live Activities", ''), ("Games", ''), ("Notifications", Glyph.Bell), ("Sounds", ''),
        ("Widgets", ''), ("Capture", ''), ("Downloads", Glyph.Download), ("Windows", '\uE90C'), ("Search & Keys", Glyph.Keyboard), ("Clipboard & Emoji", Glyph.Clipboard), ("Home Assistant", Glyph.Home), ("Spotify", Glyph.Music), ("About", ''), ("Feedback", Glyph.Message),
    };

    public SettingsWindow(App a, Hub s, Func<Config> cfg, Action<Config> onApply, Action<Config> onPreview = null)
    {
        app = a; svc = s; getCfg = cfg; apply = onApply; preview = onPreview ?? onApply;
        fields["search"] = searchBox;
        searchBox.Changed = () => { scrollTarget = 0; ux.Forget("set:scroll"); dirty = true; };
        searchBox.Escape = () => { searchBox.Set(""); focusField = null; dirty = true; };
        searchBox.Submit = () =>
        {
            if (lastHits.Count > 0 && lastHits[0].Tag is SettingEntry e) Reveal(e);
            else if (SearchPages(searchBox.Text) is [int page, ..]) { searchBox.Set(""); focusField = null; GoTo(Sections[page].name); }
        };
        // screenshots (development only): Settings opened with a search typed
        if (Environment.GetEnvironmentVariable("ISOLA_SETTINGS_SEARCH") is { Length: > 0 } q) searchBox.Set(q);
        ux.RequestFrame = () => dirty = true;
        ux.Now = () => Ui.Clock.Now;
        ux.Part = z => z.Box.CX < 220 ? 0 : 1;   // up and down stay in the sidebar, or in the page
        ux.StartAt = () => "sec:" + section;
        if (App.ZoneDir != null)
        {
            ux.DumpFile = Path.Combine(App.ZoneDir, "settings.txt");
            // the page is drawn below the title bar (see Y() in the window procedure)
            ux.Origin = () => { var p = new POINT(0, 0); Win32.ClientToScreen(hwnd, ref p); return (p.X, p.Y + GlassCaption.H * scale, scale); };
        }
    }

    [LibraryImport("dwmapi.dll")] private static partial int DwmExtendFrameIntoClientArea(nint h, int* margins);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);
    [LibraryImport("user32.dll")] private static partial int GetSystemMetricsForDpi(int index, uint dpi);

    public void Show(Monitor m)
    {
        Opened();
        if (!Alive) Create(m);
        Win32.ShowWindow(hwnd, Win32.SW_SHOWNORMAL);
        Win32.SetForegroundWindow(hwnd);
    }

    /// <summary>Each time Settings opens: the settings as they are now, and anything that may have changed while it was closed.</summary>
    /// <summary>When the window was asked for, to log how long it took to show its first frame (0 once logged).</summary>
    internal long OpenAsked;
    /// <summary>Its first frame is on screen.</summary>
    internal Action FirstShown = () => { };

    void Opened()
    {
        work = getCfg().Clone();
        synced = work.Clone();
        beforeReset = null; resetOpen = false;
        themeView = -1;   // the theme carousel opens on the theme in use
        ux.HideFocus();
        dirty = true;
        if (Sections[section].name == "Home Assistant") _ = svc.Ha?.RefreshAsync(true);
        if (Sections[section].name == "Feedback") fbLogs = true;
        // whether feedback is open, asked every time: paused or resumed while Settings was closed, its page showed
        // the old answer until Isola restarted
        fbKnown = false;
        AskFeedbackOpen(true);
    }

    /// <summary>The settings as this window last had them from the app: what differs from it is what was changed here.</summary>
    Config synced;

    /// <summary>
    /// A setting was saved while this window is open, by it or by something else: the style from the tray, an app pinned
    /// in the launcher, an app found to need Windows' own banners. The window works on its own copy from when it
    /// opened, and the next thing changed in it put all of those back.
    /// </summary>
    internal void ChangedElsewhere(Config now)
    {
        if (synced == null) return;
        if (!Config.Same(now, work)) { work = Config.Merge(synced, work, now); dirty = true; }
        synced = now.Clone();
    }

    // ---- the page drawn off screen, for the tests ----
    internal Ux UxForTest => ux;
    /// <summary>Frames this window lets wait for the screen (see Surface.Queue).</summary>
    internal const int FrameQueue = 2;
    internal void OpenForTest() => Opened();
    /// <summary>The window made but not shown, and its surface (which device it draws on).</summary>
    internal void CreateForTest(Monitor m) => Create(m);
    internal Surface SurfaceForTest => surface;
    internal void TypeSearchForTest(string q) { searchBox.Set(q); scrollTarget = 0; dirty = true; }
    internal TextBox SearchBoxForTest => searchBox;
    internal void SubmitSearchForTest() => searchBox.Submit?.Invoke();
    internal void FocusSearchForTest() { focusField = "search"; dirty = true; }
    internal void DrawForTest(Vortice.Direct2D1.ID2D1DeviceContext ctx, float w, float h) { canvas.Begin(ctx); DrawPage(w, h); }
    internal void ChangedForTest() => Changed();
    internal Config WorkForTest => work;
    internal object ThemeShotForTest(string style, string theme) => ThemeShot(style, theme);
    internal void ScrollForTest(float y) { scrollTarget = y; dirty = true; }
    internal int ColorOpenForTest => colorOpen;
    internal bool KeyForTest(int vk, bool ctrl = false, bool shift = false, bool again = false) => KeyDown(vk, ctrl, shift, again);
    internal int SectionForTest => section;
    internal float ScrollTargetForTest => scrollTarget;
    internal void TypeForTest(string text) { foreach (char ch in text) CharTyped(ch); }
    internal string FocusForTest => focusField;
    /// <summary>How tall the page is: past the window's height, it scrolls.</summary>
    internal float ContentForTest => contentH;
    internal string FieldTextForTest(string id) => fields.TryGetValue(id, out var tb) ? tb.Text : null;
    internal void SetFieldForTest(string id, string text) { if (fields.TryGetValue(id, out var tb)) tb.Set(text); dirty = true; }
    /// <summary>The ids of the settings the search found, best first.</summary>
    internal IEnumerable<(string id, string title, string sub)> EntriesForTest => (index ?? new()).Select(e => (e.Id, e.Title, e.Sub));
    internal List<string> HitsForTest => lastHits.Select(h => ((SettingEntry)h.Tag).Id).ToList();

    /// <summary>
    /// Where the window opens: 920 x 720 in the middle of the screen's free area, or all of that when it's smaller
    /// (its page scrolls). Sized for the whole screen, on a 1080p laptop at 150% it was as tall as the screen and its
    /// bottom was behind the taskbar; at 1366 x 768 and 125%, its title bar was off the top.
    /// </summary>
    internal static RECT Place(RECT free, float scale)
    {
        int w = Math.Min((int)(920 * scale), free.Width), h = Math.Min((int)(720 * scale), free.Height);
        int x = free.Left + (free.Width - w) / 2, y = free.Top + (free.Height - h) / 2;
        return new RECT(x, y, x + w, y + h);
    }

    /// <summary>The smallest it can be made: never more than the screen has room for.</summary>
    internal static (int w, int h) Smallest(RECT free, float scale) =>
        (Math.Min((int)(760 * scale), free.Width > 0 ? free.Width : int.MaxValue), Math.Min((int)(520 * scale), free.Height > 0 ? free.Height : int.MaxValue));

    void Create(Monitor m)
    {
        nint inst = Win32.GetModuleHandleW(null);
        fixed (char* name = "Isola.Settings")
        {
            var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &Proc, hInstance = inst, lpszClassName = name, hCursor = Win32.LoadCursorW(0, Win32.IDC_ARROW) };
            string icoFile = Path.Combine(AppContext.BaseDirectory, "assets", "island.ico");
            uint dpi = (uint)(m?.Dpi ?? 96);
            wc.hIcon = Win32.LoadImageW(0, icoFile, 1, GetSystemMetricsForDpi(11, dpi), GetSystemMetricsForDpi(12, dpi), 0x10);
            wc.hIconSm = Win32.LoadImageW(0, icoFile, 1, GetSystemMetricsForDpi(49, dpi), GetSystemMetricsForDpi(50, dpi), 0x10);
            Win32.RegisterClassExW(&wc);
        }
        var mon = m?.Bounds ?? new RECT(0, 0, 1920, 1080);
        scale = (m?.Dpi ?? 96) / 96f;
        var at = Place(m == null ? mon : Win32.MonitorRect(m.Handle, work: true) is { Width: > 0 } wa ? wa : mon, scale);
        hwnd = Win32.CreateWindowExW(Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_APPWINDOW, "Isola.Settings", "Isola Settings",
            Win32.WS_OVERLAPPEDWINDOW, at.Left, at.Top, at.Width, at.Height, 0, 0, inst, 0);
        byHwnd[hwnd] = this;
        // Windows 11's acrylic: the blurred, tinted desktop shows through
        // (DWMSBT_TRANSIENTWINDOW), with the dark title bar to match.
        int dark = 1, acrylic = 3, round = 2;
        // 254 of 255 opaque, which no one can see. Browsers stop drawing a window another window covers
        // completely, and a fully opaque Settings, maximized over a video, left its glass blurring a window that
        // had gone blank: flat grey where a normal-sized window showed the video. Browsers don't count a window
        // that isn't fully opaque as covering them, so the video keeps playing behind the glass.
        Win32.SetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE, Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE) | (nint)Win32.WS_EX_LAYERED);
        SetLayeredWindowAttributes(hwnd, 0, (byte)(gameRunning ? 255 : 254), 2 /*LWA_ALPHA*/);
        Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, 4);
        Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_SYSTEMBACKDROP_TYPE, &acrylic, 4);
        Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_WINDOW_CORNER_PREFERENCE, &round, 4);
        // the island icon in the title bar and on the taskbar, at both sizes
        string ico = Path.Combine(AppContext.BaseDirectory, "assets", "island.ico");
        // per-monitor sizes: a 150% panel's taskbar wants 48 px, another screen something else
        uint mdpi = (uint)(m?.Dpi ?? 96);
        nint big = Win32.LoadImageW(0, ico, 1, GetSystemMetricsForDpi(11, mdpi), GetSystemMetricsForDpi(12, mdpi), 0x10);
        nint small = Win32.LoadImageW(0, ico, 1, GetSystemMetricsForDpi(49, mdpi), GetSystemMetricsForDpi(50, mdpi), 0x10);
        if (big != 0) Win32.SendMessageW(hwnd, 0x80 /*WM_SETICON*/, 1, big);
        if (small != 0) Win32.SendMessageW(hwnd, 0x80, 0, small);
        int* margins = stackalloc int[4] { -1, -1, -1, -1 };
        DwmExtendFrameIntoClientArea(hwnd, margins);
        caption = new GlassCaption(hwnd, () => scale, () => dirty = true, "Isola Settings", canMaximize: true);
        caption.Apply();
        Win32.GetClientRect(hwnd, out var rc);
        surface = new Surface(hwnd, rc.Width, rc.Height) { Dpi = 96 * scale, Queue = FrameQueue };
        Log.I("settings", "settings window opened");
    }

    public void Close() { KeepFeedback(); if (Alive) Win32.DestroyWindow(hwnd); hwnd = 0; }
    /// <summary>Something shown here changed elsewhere (a service's status): draw again.</summary>
    public void Invalidate() => dirty = true;

    /// <summary>Open at a section by its sidebar name (the island's "Connect Spotify" lands on Spotify).</summary>
    public void GoTo(string name)
    {
        int i = Array.FindIndex(Sections, s => s.name == name);
        if (i < 0) return;
        // the tab chosen from outside (the island, search) is scrolled into view in a short sidebar
        if (sideBox.H > 0) sideTarget = Math.Clamp(sideTarget, i * 40f + 48 - sideBox.H, i * 40f);
        StopListening();
        section = i; scrollTarget = appsTarget = 0; ux.Forget("apps:scroll"); focusField = null; helpOpen = null; choiceOpen = null; colorOpen = -1; notesOpen = resetOpen = false; ux.Forget("reset:in"); dirty = true;
        if (name == "About" && Environment.GetEnvironmentVariable("ISOLA_SETTINGS_NOTES") == "1") OpenNotes();   // testing: a screenshot of it
        // testing: open scrolled down, for a screenshot without touching the wheel
        if (float.TryParse(Environment.GetEnvironmentVariable("ISOLA_SETTINGS_SCROLL"), out float sy)) scrollTarget = sy;
        helpOpen = Environment.GetEnvironmentVariable("ISOLA_SETTINGS_HELP") is { Length: > 0 } hk ? hk : helpOpen;
        if (name == "Home Assistant") _ = svc.Ha?.RefreshAsync(true);
        if (name == "Feedback") fbLogs = true;   // on each time the page opens; switched off, it stays off until then
        if (Environment.GetEnvironmentVariable("ISOLA_SETTINGS_SCROLLTEST") == "1")
            for (int k = 1; k <= 6; k++) { int kk = k; Ui.After(1.5 + kk * 1.4, () => { if (notesOpen) notesScrollTarget = kk % 2 == 1 ? NotesMax() : 0; else scrollTarget = kk % 2 == 1 ? Math.Max(MaxScroll(), 600) : 0; dirty = true; }); }
    }

    /// <summary>When the main loop must wake for this window. A hidden window never needs to.</summary>
    public double NextWake()
    {
        if (!Alive || !Win32.IsWindowVisible(hwnd)) return double.PositiveInfinity;
        if (dirty || ux.Step(0)) return 0.002;   // poll the vsync waitable while animating
        if (loaderShown) return Math.Max(0, lastFrame + 1 / 30.0 - Ui.Clock.Now);   // a spinner or skeleton turns at 30 fps
        double tip = ux.TipDue - Ui.Clock.Now;   // a tooltip waiting to show draws without the mouse moving
        return Math.Max(0, Math.Min(tip, focusField != null ? lastFrame + 0.5 - Ui.Clock.Now : double.PositiveInfinity));
    }

    double lastStep;
    bool loaderShown, vsyncTaken;

    /// <summary>
    /// This window's vsync signal while it has something moving (0 when not): the main loop waits on it. It used
    /// to wake every 2 ms to look, but Windows rounds a short sleep up to about 16 ms, so on a 120 Hz screen a
    /// scroll got a frame every one or two refreshes, unevenly: choppy.
    /// </summary>
    public nint Window => hwnd;
    public nint Hwnd => hwnd;
    /// <summary>Where the text cursor is on the screen, null when nothing is typed in.</summary>
    public RECT? Caret => hwnd != 0 && canvas.Caret is { } b ? TextCursor.OnScreen(hwnd, b, scale) : null;
    public nint FrameWait => Alive && Win32.IsWindowVisible(hwnd) && (dirty || ux.Step(0)) ? surface.FrameWaitHandle : 0;
    /// <summary>Its Present waits for the refresh itself (see Surface.PresentWaits): draw now, Present keeps the time.</summary>
    public bool PresentWaits => surface.PresentWaits;
    /// <summary>The main loop's wait took this window's vsync signal: the next Tick draws without waiting for it again.</summary>
    public void VsyncTaken() => vsyncTaken = true;
    /// <summary>Waits for the refresh of the screen this window is on (see Surface.WaitForScreenRefresh).</summary>
    public bool WaitForScreenRefresh() => surface.WaitForScreenRefresh();
    int burstN, burstLong; double burstSum, burstMax, drawSum, drawMax, renderSum, endSum, presentSum, gapSum, gapMax; long lastEnd;

    /// <summary>
    /// Draw a frame when something changed, paced by the swap chain's
    /// frame-latency waitable (so frames land on vsync), stepping the springs
    /// by the real time since the last drawn frame. Stepping on every loop pass
    /// while only sometimes drawing made scrolling jump and stutter.
    /// </summary>
    public void Tick()
    {
        if (!Alive || !Win32.IsWindowVisible(hwnd)) return;
        double now = Ui.Clock.Now;
        bool blink = focusField != null && now - lastFrame > 0.5;
        bool loader = loaderShown && now - lastFrame >= 1 / 30.0;
        bool tipDue = now >= ux.TipDue;   // a tooltip that's due needs a frame though nothing else changed
        if (!dirty && !ux.Step(0) && !blink && !loader && !tipDue)
        {
            lastStep = now;
            if (burstN >= 20 && now - lastFrame > 0.3) Log.D("perf", $"settings drew {burstN} frames {burstSum / burstN * 1000:0.0} ms apart on average (longest {burstMax * 1000:0.0} ms, {burstLong} over 12.5 ms), each in {drawSum / burstN:0.0} ms (longest {drawMax:0.0} ms; building it {renderSum / burstN:0.0} ms, EndDraw {endSum / burstN:0.0} ms, Present {presentSum / burstN:0.0} ms; compositor at {Win32.CompositorHz():0} Hz; between frames {gapSum / burstN:0.0} ms, longest {gapMax:0.0})");
            if (now - lastFrame > 0.3) { burstN = burstLong = 0; burstSum = burstMax = drawSum = drawMax = renderSum = endSum = presentSum = gapSum = gapMax = 0; }
            return;
        }
        if (surface.FrameWaitHandle != 0 && !vsyncTaken && !surface.PresentWaits && Win32.WaitForSingleObject(surface.FrameWaitHandle, 0) != 0) return;   // not this vsync yet
        vsyncTaken = false;
        ux.Step(Math.Clamp(now - lastStep, 0, 0.05));
        lastStep = now;
        // how evenly frames came during a burst of motion (a scroll, a popup), for the verbose log
        if (now - lastFrame < 0.1) { burstN++; burstSum += now - lastFrame; burstMax = Math.Max(burstMax, now - lastFrame); if (now - lastFrame > 0.0125) burstLong++; }
        lastFrame = now;
        dirty = false;
        var ctx = surface.Begin();
        canvas.Begin(ctx);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (lastEnd != 0) { double gap = System.Diagnostics.Stopwatch.GetElapsedTime(lastEnd, t0).TotalMilliseconds; if (gap < 100) { gapSum += gap; gapMax = Math.Max(gapMax, gap); } }
        try { Render(); } catch (Exception ex) { Log.E("settings", "render failed", ex); }
        loaderShown = canvas.LoaderDrawn;
        renderSum += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        surface.End();
        if (OpenAsked != 0)
        {
            Log.D("perf", $"settings showed its first frame {System.Diagnostics.Stopwatch.GetElapsedTime(OpenAsked).TotalMilliseconds:0} ms after it was asked for (this frame {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms, page {Sections[section].name})");
            OpenAsked = 0;
            FirstShown();
        }
        double took = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds; drawSum += took; drawMax = Math.Max(drawMax, took); lastEnd = System.Diagnostics.Stopwatch.GetTimestamp(); endSum += surface.LastEndDrawMs; presentSum += surface.LastPresentMs;
    }


    /// <summary>The title bar, drawn in the window's own glass (GlassCaption).</summary>
    GlassCaption caption;

    [UnmanagedCallersOnly]
    static nint Proc(nint h, uint m, nint w, nint l)
    {
        try { if (byHwnd.TryGetValue(h, out var s)) { var r = s.Handle(m, w, l); if (r.HasValue) return r.Value; } }
        catch (Exception ex) { Log.E("settings", $"message 0x{m:X}", ex); }
        return Win32.DefWindowProcW(h, m, w, l);
    }

    nint? Handle(uint m, nint w, nint l)
    {
        float X() => Win32.LoWord(l) / scale;
        float Y() => Win32.HiWord(l) / scale - GlassCaption.H;   // the page sits below the title bar
        // moved, sized or with its menu open, by Windows' own loop
        if (m is 0x231 /*WM_ENTERSIZEMOVE*/ or 0x211 /*WM_ENTERMENULOOP*/) Ui.EnterModal(); else if (m is 0x232 /*WM_EXITSIZEMOVE*/ or 0x212 /*WM_EXITMENULOOP*/) Ui.LeaveModal();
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
                MayPreview();
                Win32.SetCursor(Win32.LoadCursorW(0, ux.CursorAt(X(), Y()) switch { CursorKind.Hand => Win32.IDC_HAND, CursorKind.IBeam => Win32.IDC_IBEAM, _ => Win32.IDC_ARROW }));
                return 0;
            }
            case Win32.WM_MOUSELEAVE: ux.Leave(); dirty = true; return 0;
            case Win32.WM_LBUTTONDOWN: StopListening(); Win32.SetCapture(hwnd); if (!ux.Down(X(), Y())) { focusField = null; } dirty = true; return 0;
            case Win32.WM_LBUTTONUP: Win32.ReleaseCapture(); ux.Up(X(), Y()); dirty = true; return 0;
            case Win32.WM_POINTERDOWN:
            case Win32.WM_POINTERUPDATE:
            case Win32.WM_POINTERUP:
                return TouchPointer(m, w) ? 0 : null;
            case Win32.WM_MOUSEWHEEL:
            {
                helpOpen = null;
                POINT p = new(Win32.LoWord(l), Win32.HiWord(l)); Win32.ScreenToClient(hwnd, ref p);
                float wx = p.X / scale, wy = p.Y / scale - GlassCaption.H;
                if (wx < 220)
                {
                    // over the sidebar: it scrolls if its tabs don't fit, and the page never does
                    if (wy >= sideBox.Y && wy < sideBox.Bottom) sideTarget = Math.Clamp(sideTarget - Win32.HiWord(w) / 120f * 80, 0, sideMax);
                }
                else WheelPage(wx, wy, Win32.HiWord(w), Win32.GetAsyncKeyState(0x10) < 0);
                dirty = true; return 0;
            }
            case Win32.WM_KEYDOWN or Win32.WM_KEYUP or Win32.WM_CHAR or Win32.WM_SYSKEYDOWN or 0x105 /*WM_SYSKEYUP*/ or Win32.WM_SYSCHAR
                when KeyFieldMessage(m, (int)w, HeldModifiers()): return 0;
            case Win32.WM_KILLFOCUS: StopListening(); return null;
            case Win32.WM_KEYDOWN:
                return KeyDown((int)w, Win32.CtrlHeld(), Win32.GetKeyState(0x10) < 0, (l >> 30 & 1) != 0) ? 0 : null;
            case Win32.WM_KEYUP:
                if (w == 0x1B && escToClose) { escToClose = false; KeepFeedback(); Win32.ShowWindow(hwnd, Win32.SW_HIDE); return 0; }
                return null;
            case Win32.WM_CHAR:
                return CharTyped((char)w) ? 0 : null;
            case Win32.WM_CLOSE:
                KeepFeedback();
                Win32.ShowWindow(hwnd, Win32.SW_HIDE);   // keep it around: reopening is instant
                if (pathTyped.id != null) { focusField = null; SettlePath(); }
                FlushSave();
                { var c = getCfg(); Sounds.Keep(Sounds.All.Select(k => (k, App.ToneFor(c, k)))); }   // only the chosen sounds stay built
                return 0;
            case Win32.WM_GETMINMAXINFO:
                var (minW, minH) = Smallest(Win32.MonitorRect(Win32.MonitorFromWindow(hwnd, 2), work: true), scale);
                ((POINT*)l)[3] = new POINT(minW, minH);
                return 0;
        }
        return null;
    }

    /// <summary>The wheel over the page: the list under it, or the page.</summary>
    internal void WheelPage(float x, float y, float delta, bool shift = false)
    {
        if (ux.WheelAt(x, y, delta, false, PopupOpen ? double.NaN : Ui.Clock.Now, shift)) return;
        // precision touchpads send small deltas; mouse wheels 120 per notch
        choiceOpen = null; colorOpen = -1;   // an open list stays with its row, so scrolling closes it
        scrollTarget = Math.Clamp(scrollTarget - delta / 120f * 110, 0, MaxScroll()); dirty = true;
    }

    // ---- a finger: taps press, sideways on a slider drags it, up and down scrolls the page, or the list on it ----
    uint touchId; float touchX0, touchY0; int touchKind;   // 0 undecided, 1 dragging a control, 2 scrolling
    readonly PagePan pan = new();

    /// <summary>
    /// Touch and pen, handled here instead of as Windows' stand-in mouse: dragged as a mouse, a finger
    /// selected nothing and the page couldn't be scrolled, and the hover highlight stayed where it lifted.
    /// </summary>
    bool TouchPointer(uint m, nint w)
    {
        uint id = (uint)(w & 0xFFFF);
        if (!Win32.GetPointerInfo(id, out var pi) || pi.pointerType == Win32.PT_MOUSE) return false;
        var p = pi.ptPixelLocation; Win32.ScreenToClient(hwnd, ref p);
        float x = p.X / scale, y = p.Y / scale - GlassCaption.H;   // the page sits below the title bar
        Touched(m, id, x, y, Ui.Clock.Now);
        return true;
    }

    internal void Touched(uint m, uint id, float x, float y, double now)
    {
        switch (m)
        {
            case Win32.WM_POINTERDOWN:
                touchId = id; touchX0 = x; touchY0 = y; touchKind = 0;
                ux.Slop = TouchInput.Slop; ux.Move(x, y);
                StopListening();
                if (!ux.Down(x, y)) focusField = null;
                if (ux.Dragging != null) touchKind = 1;   // a slider took it
                break;
            case Win32.WM_POINTERUPDATE:
                if (id != touchId) break;
                if (touchKind == 0 && Math.Abs(x - touchX0) + Math.Abs(y - touchY0) > TouchInput.Decide)
                {
                    bool vertical = Math.Abs(y - touchY0) > Math.Abs(x - touchX0);
                    if (!vertical && ux.PressedZone?.Drag != null) touchKind = 1;
                    else if (resetOpen) { touchKind = 4; ux.CancelPress(); }
                    else if (notesOpen) { touchKind = notesCard.Contains(touchX0, touchY0) ? 3 : 4; ux.CancelPress(); if (touchKind == 3) pan.Begin(notesScroll, NotesMax(), touchY0, now); }
                    // the apps' list, unless it's at its end that way: then the page, as with the wheel
                    else if (appsView.Contains(touchX0, touchY0) && AppsGo(y - touchY0)) { touchKind = 5; ux.CancelPress(); helpOpen = null; pan.Begin(appsScroll, appsMax, touchY0, now); }
                    else { touchKind = 2; ux.CancelPress(); helpOpen = null; pan.Begin(scrollY, MaxScroll(), touchY0, now); }
                }
                if (touchKind == 1) ux.Move(x, y);
                else if (touchKind == 2) { scrollTarget = pan.Move(y, now); ux.Snap("set:scroll", scrollTarget); }
                else if (touchKind == 3) { notesScrollTarget = pan.Move(y, now); ux.Snap("notes:scroll", notesScrollTarget); }
                else if (touchKind == 5) { appsTarget = pan.Move(y, now); ux.Snap("apps:scroll", appsTarget); }
                break;
            case Win32.WM_POINTERUP:
                if (id != touchId) break;
                if (touchKind == 2) { var (to, v) = pan.End(now); scrollTarget = to; ux.SetVelocity("set:scroll", v); }
                else if (touchKind == 3) { var (to, v) = pan.End(now); notesScrollTarget = to; ux.SetVelocity("notes:scroll", v); }
                else if (touchKind == 5) { var (to, v) = pan.End(now); appsTarget = to; ux.SetVelocity("apps:scroll", v); }
                else if (touchKind == 4) ux.CancelPress();   // a swipe beside the open popup scrolls nothing
                else { ux.Up(x, y); TouchKeyboard.Want(hwnd, focusField != null); }
                ux.Slop = 0; ux.Leave(); touchId = 0; touchKind = 0;
                break;
        }
        dirty = true;
    }

    float MaxScroll() => Math.Max(0, contentH - pageH);

    void Changed()
    {
        index = null;   // rows can come and go with a setting: the search looks again
        beforeReset = null;   // something was changed since a reset: putting it back would lose that
        work.Normalize();
        previewPending = false;
        apply(work.Clone());
        dirty = true;
    }

    /// <summary>A drag moved: the island is shown the new value with the next frame (however many moves came in
    /// between), and the setting is applied and saved once, when the drag ends.</summary>
    void Preview() { previewPending = true; dirty = true; }

    /// <summary>What was typed a moment ago is saved now: closing the window within the half second it waits threw it away.</summary>
    void FlushSave() { if (saveTimer == 0) return; Ui.Cancel(ref saveTimer); Changed(); }
    internal void CloseForTest() => FlushSave();

    /// <summary>A key pressed in the window; false when it isn't Settings' to take.</summary>
    bool KeyDown(int vk, bool ctrl, bool shift, bool again = false)
    {
        eatChar = false;
        bool typing = focusField != null;
        bool did = Key(vk, ctrl, shift, again);
        MayPreview();
        // the letter that comes after the press belongs to it: Space on a text box wrote one in it
        if (did && !typing && vk is 0x20 or 0x0D) eatChar = true;
        if (did) dirty = true;
        return did;
    }
    bool eatChar;
    /// <summary>A sound's preview may be a click or a key away, on its page or among what a search found: the output wakes for it.</summary>
    void MayPreview() { if (work.Sounds && (Searching || Sections[section].name == "Sounds")) Sounds.Expect(12); }

    bool PopupOpen => helpOpen != null || choiceOpen != null || notesOpen || colorOpen >= 0 || resetOpen;

    bool Key(int vk, bool ctrl, bool shift, bool again)
    {
        if (vk == 'F' && ctrl) { StartSearch(); return true; }
        // the next section and the one before, from anywhere: as in a browser's tabs
        if (ctrl && vk is 0x09 or 0x21 or 0x22)
        {
            bool back = vk == 0x21 || vk == 0x09 && shift;
            ToSection((section + (back ? Sections.Length - 1 : 1)) % Sections.Length); return true;
        }
        // a box being typed in takes the key first: Esc there leaves the box, not what it's in
        if (focusField != null && fields.TryGetValue(focusField, out var tb))
        {
            string box = focusField;
            if (ctrl || !Ux.Leaves(vk, tb.Multiline)) { tb.Key(vk, ctrl, shift, Ui.Clock.Now); dirty = true; return true; }
            focusField = null;   // Tab, and up and down in a box of one line, go on from it (what was typed stays)
            ux.FocusOn("f:" + box);
            // down from the search box: into what it found
            if (box == "search" && Searching && vk is 0x28 or 0x09 && !shift && ux.FocusIn(new Box(220, 0, 1e4f, pageH), z => z.Id.StartsWith("help:"))) return true;
            return ux.FocusKey(vk, ctrl, shift, again);
        }
        if (vk != 0x1B)
        {
            string on = ux.Focused;
            if (!ctrl && !PopupOpen)
            {
                // nothing used yet: the first key shows where it starts
                if (ux.FocusPlace == null && vk is 0x09 or (>= 0x25 and <= 0x28)) { ux.FocusOn("sec:" + section); return true; }
                if (on == null && ux.FocusPlace == "sec:" + section) on = ux.FocusPlace;
                // down the sidebar, each section opens as it's come to
                if (on == "sec:" + section && !Searching && vk is 0x26 or 0x28 or 0x24 or 0x23)
                {
                    int to = vk switch { 0x26 => section - 1, 0x28 => section + 1, 0x24 => 0, _ => Sections.Length - 1 };
                    if (to >= 0 && to < Sections.Length) { if (to != section) ToSection(to); return true; }
                }
                // the page itself, with nothing on it in use; and to its ends from anywhere on it
                bool side = on != null && ux.Find(on) is { } z && z.Box.CX < 220;
                if (!side && (vk is 0x24 or 0x23 || on == null && vk is 0x21 or 0x22))
                {
                    if (on != null && vk is 0x24 or 0x23) ux.EndOf(vk == 0x23, z => z.Box.CX > 220);
                    ScrollPage(vk switch { 0x21 => 80 - pageH, 0x22 => pageH - 80, 0x24 => -1e6f, _ => 1e6f }); return true;
                }
            }
            return ux.FocusKey(vk, ctrl, shift, again);
        }
        switch (EscapeCloses(helpOpen != null, choiceOpen != null, notesOpen, colorOpen >= 0, resetOpen))
        {
            case "color": colorOpen = -1; focusField = null; break;
            case "help": helpOpen = null; break;
            case "choice": choiceOpen = null; break;
            case "notes": notesOpen = false; break;
            case "reset": resetOpen = false; break;
            // closed when Esc is let go, not pressed: hidden on the press, its release went to the
            // window behind (a game, a fullscreen video), which could act on it
            default: escToClose = true; break;
        }
        dirty = true; return true;
    }

    void StartSearch()
    {
        focusField = "search"; searchBox.Touch(Ui.Clock.Now); searchBox.Set(searchBox.Text, true);
        ux.FocusOn("f:search"); dirty = true;
    }

    void ToSection(int i)
    {
        searchBox.Set(""); GoTo(Sections[i].name); ux.Forget("set:scroll");
        ux.FocusOn("sec:" + i);
    }

    void ScrollPage(float by) { scrollTarget = Math.Clamp(scrollTarget + by, 0, Math.Max(0, contentH - pageH)); dirty = true; }

    bool CharTyped(char ch)
    {
        if (eatChar) { eatChar = false; return true; }
        // typing with no box in use: into the one the outline is on, or it searches (as in Start)
        if (focusField == null && !char.IsControl(ch) && !PopupOpen)
        {
            if (ux.Focused is { } on && on.StartsWith("f:") && ux.Find(on)?.Edit is { } edit) edit();
            else if (char.IsLetterOrDigit(ch)) StartSearch();
        }
        if (focusField == null || !fields.TryGetValue(focusField, out var tb)) return false;
        tb.Char(ch, Ui.Clock.Now); dirty = true; return true;
    }

    // ======================================================================
    // drawing
    // ======================================================================

    void Render()
    {
        Win32.GetClientRect(hwnd, out var rc);
        DrawPage(rc.Width / scale, rc.Height / scale - GlassCaption.H);
    }

    void DrawPage(float W, float H)
    {
        if (previewPending) { previewPending = false; preview(work.Clone()); }
        var c = canvas;
        SettlePath();
        ux.BeginFrame(c);
        ux.ReduceMotion = work.ReduceMotion;
        ux.Page = (new Box(220, 0, W - 220, H), ScrollPage);
        var accent = Col.Hex(0x7aa2ff);
        // Fluent acrylic is the blurred backdrop under a strong tint and a fine
        // grain. DWM supplies only the blur, so the tint and grain are ours:
        // the desktop now just colors the window faintly, and when the window is
        // inactive (DWM shows plain grey underneath) it looks almost the same.
        // Windows' acrylic is the blurred desktop behind the window; a tint keeps text readable while it shows
        // through. One tint whatever the window's size: it used to be much heavier maximized, so the same page
        // looked like two different windows (the flat grey that made it seem needed was a browser behind it no
        // longer drawing, fixed where the window is made).
        // the tint runs the window's whole height, the title bar's included: one glass from top to bottom
        // Where Windows can't blur (no graphics driver, a virtual machine, Remote Desktop) its acrylic lets the
        // desktop through sharp, words and all, under the rows: there the tint is the whole background
        bool solid = Isola.Render.Gfx.NoBlur;
        c.Fill(new Box(0, 0, 220, H + GlassCaption.H), Col.Hex(0x202026, solid ? 1 : 0.62f));
        c.Fill(new Box(220, 0, W - 220, H + GlassCaption.H), Col.Hex(0x18181c, solid ? 1 : 0.74f));
        caption?.Draw(c, ux, W);
        // the page below the title bar (pointer positions are moved up to match, in Handle and TouchPointer)
        c.Transform = System.Numerics.Matrix3x2.CreateTranslation(0, GlassCaption.H) * c.Transform;
        // sidebar
        c.Text("Isola", new Box(24, 22, 190, 30), 18, Col.White, FontWeight.SemiBold);
        c.Text("Settings", new Box(24, 46, 190, 20), 12, Col.White.A(0.5f), FontWeight.Medium);
        SearchField(c, new Box(14, 76, 194, 32), accent);
        // the tabs, between the search box and Quit: in a window too short for them all, they scroll on their own
        // (the wheel over them moves them, never the page), fading at the edge where there's more
        const float step = 40, rowH = 34, listTop = 118;
        var list = new Box(0, listTop, 220, Math.Max(step, H - 92 - listTop));
        sideMax = Math.Max(0, Sections.Length * step + 8 - list.H);
        sideTarget = Math.Clamp(sideTarget, 0, sideMax);
        float sideY = ux.Anim("set:side", sideTarget, new SpringSpec(0.24, 1.0), 0.05);
        sideBox = list;
        float sy = listTop + 4 - sideY;
        c.FadeScroll(list, sideY, sideMax, 18);
        float selY = MarkerY(ux, sy, section, step);
        float selA = Searching ? 0.4f : 1;   // while searching no section is the page: the marker dims
        c.Fill(new Box(14, selY, 194, rowH), Col.White.A(0.1f * selA), 8);
        c.Fill(new Box(14, selY + rowH / 2 - 8, 3, 16), accent.A(selA), 1.5f);
        for (int i = 0; i < Sections.Length; i++)
        {
            int idx = i;
            var b = new Box(14, sy, 194, rowH);
            if (b.Bottom < list.Y || b.Y > list.Bottom) { sy += step; continue; }
            // a tab scrolled half out takes no clicks: the search box and Quit lie just past the list's ends
            if (b.CY > list.Y && b.CY < list.Bottom)
            {
                var z = ux.Add("sec:" + i, b, () => { searchBox.Set(""); if (focusField == "search") focusField = null; GoTo(Sections[idx].name); ux.Forget("set:scroll"); }, 8);
                z.Group = "sections"; z.First = i == section;
            }
            float h = ux.HoverT("sec:" + i);
            if (i != section && h > 0.01f) c.Fill(b, Col.White.A(0.05f * h), 8);
            c.Icon(Sections[i].glyph, b.X + 22, b.CY, 14, Col.White.A(i == section ? 1 : 0.7f));
            c.Text(Sections[i].name, new Box(b.X + 42, b.Y, b.W - 50, b.H), 13, Col.White.A(i == section ? 1 : 0.75f), i == section ? FontWeight.SemiBold : FontWeight.Medium);
            sy += step;
        }
        c.Unfade();
        // Quit, at the foot of the sidebar: Isola stops for now, and starts again
        // from Start, or with Windows if it's set to. Red only on approach.
        var qb = new Box(14, H - 84, 194, 34);
        var quit = ux.Add("quit", qb, () => { FlushSave(); app.Quit("Settings -> Quit Isola"); }, 8);
        quit.Tooltip = "Stops Isola until you open it again or Windows next starts it";
        // Tab goes from the sections into the page: stopping here first, Tab and then Space quit Isola
        quit.TabLast = true;
        float qh = ux.HoverT("quit");
        if (qh > 0.01f) c.Fill(qb, Col.Hex(0xff453a, 0.14f * qh), 8);
        var qcol = Col.Mix(Col.White.A(0.7f), Col.Hex(0xff6961), qh);
        c.Icon(Glyph.Power, qb.X + 22, qb.CY, 14, qcol);
        c.Text("Quit Isola", new Box(qb.X + 42, qb.Y, 150, qb.H), 13, qcol, FontWeight.Medium);
        c.Text("Changes apply instantly", new Box(24, H - 34, 190, 20), 11, Col.White.A(0.35f), FontWeight.Medium);

        // content: the scroll position follows its target on a spring
        scrollY = ux.Anim("set:scroll", scrollTarget, SpringSpec.Scroll, 0.05);
        var area = new Box(220 + 32, 0, W - 220 - 64, H);
        // the page fades where there's more to scroll, rather than slicing a card in half
        // its scroll bar sits in the page's right margin (32 px), so the cards needn't narrow for it
        Paint.ScrollBar(c, ux, "settings", new Box(220, 0, W - 220 - 6, H), scrollY, scrollTarget, contentH, 1, v => { scrollTarget = v; dirty = true; }, "set:scroll");
        if (touchKind == 2) c.MovingText = true;   // under a finger the page is always where it's going, and still moves
        c.FadeScroll(new Box(220, 0, W - 220, H), scrollY, contentH - H, 28);
        float y = 24 - scrollY;
        // under the release notes the page, its title too, goes out of focus (its controls can't be reached then)
        float nt = Sections[section].name == "About" ? ux.AnimFrom("notes:in", 0, notesOpen ? 1 : 0, SpringSpec.Content) : 0;
        // the reset row also shows in the search's results: its popup opens over those just the same
        if (resetOpen && searchBox.Text != resetFor) resetOpen = false;
        nt = Math.Max(nt, ux.AnimFrom("reset:in", 0, resetOpen ? 1 : 0, SpringSpec.Content));
        float pt = Sections[section].name == "Feedback" && !Searching ? ux.AnimFrom("paused:in", 0, FeedbackClosed ? 1 : 0, SpringSpec.Content) : 0;
        nt = Math.Max(nt, pt);
        if ((Searching || revealNext != null) && index == null) BuildIndex(area.W);
        if (revealNext != null)
        {
            var row = index?.FirstOrDefault(x => x.Id == revealNext);
            if (row != null) { Reveal(row); landOn = null; focusField = revealNext; }
            revealNext = null;
        }
        string title = Searching ? "Search" : Sections[section].name; float ty = y;
        c.Blurred(7 * nt, () => c.Text(title, new Box(area.X, ty, area.W, 36), 26, Col.White, FontWeight.SemiBold));
        y += 52;
        var L = new Layout(this, c, area.X, y, area.W);
        pageH = H; appsView = default;
        // under a popup the page goes out of focus, every page alike: only the title did on most pages, the rows
        // stayed sharp under "Forget what search has learned?" (About and the search results did it themselves)
        string name = Sections[section].name;
        bodyBlur = Searching || name is not ("About" or "Feedback") ? 7 * nt : 0;
        if (Searching) canvas.Blurred(7 * nt, () => SearchResults(L));
        else if (name is not ("About" or "Feedback")) canvas.Blurred(7 * nt, () => DrawSection(L, name));
        else switch (name)
        {
            case "About":
                // open, the page behind is recorded once and only blurred again each frame: it was drawn and
                // recorded anew for every frame of a scroll (7 ms of a 8 ms frame at 120 Hz), so it stuttered
                if (notesOpen && nt > 0.99f && W == backdropW && H == backdropH && notesBackdrop != null) { canvas.BlurredRecording(notesBackdrop, 7); L.Y = backdropEndY; }
                else if (notesOpen && nt > 0.99f)
                {
                    notesBackdrop?.Dispose();
                    var L0 = L;
                    notesBackdrop = canvas.Recording(() => About(L0));
                    backdropW = W; backdropH = H; backdropEndY = L.Y;
                    canvas.BlurredRecording(notesBackdrop, 7);
                }
                else { if (notesBackdrop != null) { notesBackdrop.Dispose(); notesBackdrop = null; } canvas.Blurred(7 * nt, () => About(L)); }
                break;
            case "Feedback": FeedbackSection(L); break;
        }
        ux.Dust.Paint(c);
        // the same 32 below the last card as at the sides. The fade above used
        // the height measured last frame: if this frame measured another (a page
        // just opened), draw once more so the edges match this page
        float measured = L.Y + scrollY + 32;
        if (pt > 0 && FeedbackClosed) measured = H;   // covered: nothing to scroll to
        // only the bottom margin past the window: no scrolling (and no scroll bar) for that alone
        if (measured > H && measured - H <= 32) measured = H;
        if (Math.Abs(measured - contentH) > 0.5f) dirty = true;
        contentH = measured;
        c.Unfade();
        if (Sections[section].name == "About") NotesPopover(W, H);
        ResetPopover(W, H);
        PausedPopover(W, H, pt);
        ChoiceMenu(W, H);
        ColorPopover(W, H);
        HelpPopover(W, H);
        if (focusField == null) ux.DrawFocus(c);   // (a box being typed in has its own outline)
        TooltipLayer(W, H);
        ux.EndFrame();
        // the setting a search led to, with the outline on it: ready to be changed
        if (landOn != null && landAt is { } found) { landOn = null; ux.FocusIn(found, z => z.Id.StartsWith("help:")); }
    }
    string landOn; Box? landAt;

    /// <summary>Row-by-row layout helper for settings cards.</summary>
    sealed class Layout
    {
        readonly SettingsWindow s; readonly Canvas c; public float X, Y, W;
        bool inCard; float cardTop;
        // a note just drawn (what follows keeps its distance), and where the last card ended (a note tucks under it)
        bool afterNote; float cardEnd = float.NaN;
        public Layout(SettingsWindow s, Canvas c, float x, float y, float w) { this.s = s; this.c = c; X = x; Y = y; W = w; }
        public void Header(string t) { End(); Clear(); s.currentHeader = t; c.Text(t.ToUpperInvariant(), new Box(X + 4, Y, W, 18), 11, Col.White.A(0.5f), FontWeight.Bold); Y += 24; }
        void Begin() { if (!inCard) { Clear(); inCard = true; cardTop = Y; } }
        public void End() { if (inCard) { inCard = false; Y += 14; cardEnd = Y; } }
        /// <summary>The room after a note, before the next header or card: it sat right on top of the next title.</summary>
        void Clear() { if (afterNote) { afterNote = false; Y += 12; } cardEnd = float.NaN; }
        public Box Row(float h = 52)
        {
            Begin();
            var b = new Box(X, Y, W, h);
            c.Fill(b, Col.White.A(0.055f), 8);
            Y += h + 3;
            return b;
        }
        // as tall as its text wraps to (a fixed line cut a longer note off with "..."). A note about the card above
        // sits close under it, in line with the card's text rather than with the section titles, so it reads as the
        // card's footnote and not as the start of what comes next
        public void Note(string t, float h = 18)
        {
            End();
            if (Y == cardEnd) Y -= 6;
            float hh = Math.Max(h, c.Measure(t, 11.5f, FontWeight.Normal, W - 40, true).h);
            c.Text(t, new Box(X + 20, Y, W - 40, hh + 2), 11.5f, Col.White.A(0.48f), FontWeight.Normal, HAlign.Left, VAlign.Top, true);
            Y += hh + 4;
            afterNote = true; cardEnd = float.NaN;
        }
    }

    // Every settings row: the title and (if any) a subtitle that wraps to two
    // lines, centered as a group against the row, stopping `reserve` short of
    // the row's control on the right. Rows used to put a subtitle on one line
    // that was simply cut off, set the two-line group a little high, and
    // reserve the same 300 for every control, so a slider crowded its subtitle.
    const float TitleH = 19, SubLineH = 16;
    /// <summary>Rows whose title or subtitle didn't fit and was cut off with "...", when a test asks for them.</summary>
    internal HashSet<string> CutForTest;
    Box LabeledRow(Layout L, string id, string title, string sub, float reserve, float minH, string help = null, string find = "")
    {
        float textW = L.W - 20 - reserve - 16;
        float fullH = sub == null ? 0 : canvas.Measure(sub, 11.5f, FontWeight.Normal, textW, true).h, subH = Math.Min(2 * SubLineH, fullH);
        if (fullH > 2 * SubLineH + 1 || canvas.Measure(title, 13.5f, FontWeight.Medium).w > textW) CutForTest?.Add($"{id}: {title} | {sub}");
        float groupH = TitleH + (sub == null ? 0 : 2 + subH);
        var b = L.Row(Math.Max(minH, groupH + 26));
        Indexed(id, title, sub, b, find);
        float top = b.Y + (b.H - groupH) / 2;
        canvas.Text(title, new Box(b.X + 20, top, textW, TitleH), 13.5f, Col.White.A(0.95f), FontWeight.Medium);
        if (sub != null) canvas.Text(sub, new Box(b.X + 20, top + TitleH + 2, textW, subH + 2), 11.5f, Col.White.A(0.5f), FontWeight.Normal, HAlign.Left, VAlign.Top, true);
        if (help != null) HelpDot(id, b.X + 20 + Math.Min(textW - 10, canvas.Measure(title, 13.5f, FontWeight.Medium).w) + 14, top + TitleH / 2, title, help);
        return b;
    }

    /// <summary>
    /// Rows drawn here stay on their page but out of the search: it lists what can be set, and these set nothing (a
    /// version, a link out, a folder to open, a filter for a list). The search found "Support Isola" and the FFmpeg
    /// version, which led nowhere.
    /// </summary>
    void Unlisted(Action draw) { bool was = unlisted; unlisted = true; try { draw(); } finally { unlisted = was; } }
    bool unlisted;

    /// <summary>A row as the settings search knows it, and lit for a moment when a search led to it.</summary>
    void Indexed(string id, string title, string sub, Box b, string find = "")
    {
        // the Feedback page is a form to send, not settings: its rows drawn as results showed slices of the page
        // (and of its notice, when feedback was paused)
        if (collecting != null && !unlisted && Sections[indexingSection].name != "Feedback") collecting.Add(new SettingEntry(indexingSection, id, title, sub ?? "", currentHeader ?? "", b.Y, find));
        if (measuring != null) measuring.TryAdd(id, b);
        else if (id == landOn && collecting == null) landAt = b;
        if (id == flashId)
        {
            // the setting a search led to, lit for a moment so the eye lands on it
            float k = 1 - (float)Math.Clamp((Ui.Clock.Now - flashAt) / 1.8, 0, 1);
            if (k > 0) { canvas.Fill(b, Col.Hex(0x0a84ff).A(0.22f * k), 8); dirty = true; } else flashId = null;
        }
    }

    /// <summary>
    /// A set of on/off choices that belong together (what the strip shows, which indicators appear), as chips under
    /// one title instead of a switch row each: nine rows for the strip's numbers were most of the Games group.
    /// A chip that's on is filled, with a check that comes in with it; the chips wrap to as many lines as they need.
    /// </summary>
    void Chips(Layout L, string id, string title, string sub, string find, (string key, string label, bool on, Action<bool> set)[] items)
    {
        const float ChipH = 30, Gap = 8, Pad = 20;
        float inner = L.W - 2 * Pad;
        var widths = items.Select(i => canvas.Measure(i.label, 12.5f, FontWeight.SemiBold).w + 46).ToArray();
        // lay the chips out first: the row is as tall as their lines
        var at = new (float x, int line)[items.Length];
        float x = 0; int line = 0;
        for (int i = 0; i < items.Length; i++)
        {
            if (x > 0 && x + widths[i] > inner) { line++; x = 0; }
            at[i] = (x, line); x += widths[i] + Gap;
        }
        float chipsH = (line + 1) * ChipH + line * Gap;
        float subH = sub == null ? 0 : canvas.Measure(sub, 11.5f, FontWeight.Normal, inner, true).h;
        float head = TitleH + (sub == null ? 0 : 2 + subH);
        var b = L.Row(16 + head + 12 + chipsH + 16);
        // the chips' own words find the row too (its results showed them run on after the description)
        Indexed(id, title, sub, b, (find + " " + string.Join(" ", items.Select(i => i.label))).Trim());
        canvas.Text(title, new Box(b.X + Pad, b.Y + 16, inner, TitleH), 13.5f, Col.White.A(0.95f), FontWeight.Medium);
        if (sub != null) canvas.Text(sub, new Box(b.X + Pad, b.Y + 16 + TitleH + 2, inner, subH + 2), 11.5f, Col.White.A(0.5f), FontWeight.Normal, HAlign.Left, VAlign.Top, true);
        float top = b.Y + 16 + head + 12;
        for (int i = 0; i < items.Length; i++)
        {
            var (key, label, on, set) = items[i];
            var chip = new Box(b.X + Pad + at[i].x, top + at[i].line * (ChipH + Gap), widths[i], ChipH);
            string zid = "chip:" + id + ":" + key;
            // a 30 px chip answers a little beyond its edge
            ux.Add(zid, chip.Inset(-2, -3), () => { set(!on); Changed(); }, ChipH / 2);
            float hv = ux.HoverT(zid), pr = ux.PressT(zid);
            float t = ux.Anim(zid + ":on", on ? 1 : 0, SpringSpec.Snappy);
            var cb = chip.Scale(1 - 0.03f * pr);
            canvas.Fill(cb, Col.White.A((0.07f + 0.05f * hv) * (1 - t)), ChipH / 2);
            if (t > 0.01f) canvas.Fill(cb, Col.Hex(0x0a84ff).A((0.9f + 0.1f * hv) * t), ChipH / 2);
            else canvas.Stroke(cb, Col.White.A(0.1f), ChipH / 2, 1);
            // the check grows in from 97% with the fill; off, a hollow ring keeps the same spot so the label never moves
            canvas.Ring(cb.X + 17, cb.CY, 6.5f, Col.White.A(0.35f * (1 - t)), 1.4f);
            if (t > 0.01f) { canvas.Push(null, t); canvas.Icon(Glyph.Check, cb.X + 17, cb.CY, 10 * (0.97f + 0.03f * t), Col.White); canvas.Pop(); }
            canvas.Text(label, new Box(cb.X + 30, cb.Y, cb.W - 38, cb.H), 12.5f, Col.White.A(0.72f + 0.28f * t), FontWeight.SemiBold);
        }
    }

    // ---- "?" help: the details that don't fit as a footnote, in a small popover ----
    string helpOpen, helpTitle, helpBody;
    Box helpAnchor;

    void HelpDot(string key, float cx, float cy, string title, string body)
    {
        var b = Box.Centered(cx, cy, 18, 18);
        bool open = helpOpen == key;
        ux.Add("help:" + key, b.Inset(-4), () => { helpOpen = open ? null : key; dirty = true; }, 11);
        float h = Math.Max(ux.HoverT("help:" + key), open ? 1 : 0);
        canvas.Circle(cx, cy, 8, Col.White.A(0.06f + 0.1f * h));
        canvas.Ring(cx, cy, 8, Col.White.A(0.3f + 0.35f * h), 1.2f);
        canvas.Text("?", b, 10.5f, Col.White.A(0.65f + 0.35f * h), FontWeight.SemiBold, HAlign.Center);
        if (open && Shown(b)) { helpAnchor = b; helpTitle = title; helpBody = body; }
    }

    // ---- tooltips: the first waits 400 ms, the next ones along a row appear at once (see Ux.Tip) ----
    readonly string forcedTip = Environment.GetEnvironmentVariable("ISOLA_SETTINGS_TIP");   // screenshots

    void TooltipLayer(float W, float H)
    {
        string text; Box anchor; float appear;
        if (forcedTip != null && ux.Find(forcedTip) is { Tooltip: { Length: > 0 } } f) (text, anchor, appear) = (f.Tooltip, f.Box, 1);
        // the first one after a pause comes in from 97%, the rest along a row just appear; leaving, it fades out
        else if (ux.TipFrame(Ui.Clock.Now) is { } t) (text, anchor, appear) = t;
        else return;
        float w = canvas.Measure(text, 12, FontWeight.Medium).w + 18, h = 26;
        float x = Math.Clamp(anchor.CX - w / 2, 8, W - w - 8), y = anchor.Bottom + 8;
        if (y + h > H - 8) y = anchor.Y - h - 8;
        var b = new Box(x, y, w, h).Scale(0.97f + 0.03f * appear);
        // a tooltip floats above the help popover, so it's a step lighter (depth in the dark comes from lightness)
        canvas.Fill(b, Col.Hex(0x3a3a42, 0.98f * appear), 8);
        canvas.Stroke(b, Col.White.A(0.12f * appear), 8, 1);
        canvas.Text(text, b, 12, Col.White.A(0.92f * appear), FontWeight.Medium, HAlign.Center);
    }

    string helpShown;   // the popover still on screen: the open one, or the one fading out

    void HelpPopover(float W, float H)
    {
        if (helpOpen != null) helpShown = helpOpen;
        if (helpShown == null || helpBody == null) return;
        bool closing = helpOpen == null;
        // anywhere else closes it, as a popover does
        if (!closing) ux.Add("help:dismiss", new Box(0, 0, W, H), () => { helpOpen = null; dirty = true; }, 0, CursorKind.Arrow).Covers = true;
        const float cw = 340, pad = 16;
        float bodyH = canvas.Measure(helpBody, 12, FontWeight.Normal, cw - 2 * pad, true).h;
        float ch = pad + 20 + 6 + bodyH + pad;
        float x = Math.Clamp(helpAnchor.CX - 28, 230, W - cw - 16);
        float y = helpAnchor.Bottom + 8;
        if (y + ch > H - 12) y = helpAnchor.Y - 8 - ch;          // no room below: above
        // closing, it shrinks back to 97% and fades, quicker than it came (it vanished at once)
        float appear = ux.AnimFrom("help:in:" + helpShown, 0, closing ? 0 : 1, closing ? SpringSpec.Snappy : SpringSpec.Content);
        if (closing && appear < 0.02f) { ux.Forget("help:in:" + helpShown); helpShown = null; return; }
        var card = new Box(x, y, cw, ch).Scale(0.97f + 0.03f * appear);   // in from 97%, not from nothing
        canvas.DropShadow(18, Col.Black.A(0.45f * appear), 8, () => canvas.Fill(card, Col.Black, 12));
        canvas.Fill(card, Col.Hex(0x2a2a30, 0.98f * appear), 12);
        canvas.Stroke(card, Col.White.A(0.1f * appear), 12, 1);
        if (!closing) ux.Add("help:card", card, () => { }, 12, CursorKind.Arrow);
        canvas.Text(helpTitle, new Box(card.X + pad, card.Y + pad, cw - 2 * pad, 20), 13.5f, Col.White.A(appear), FontWeight.SemiBold);
        canvas.Text(helpBody, new Box(card.X + pad, card.Y + pad + 26, cw - 2 * pad, bodyH + 2), 12, Col.White.A(0.78f * appear), FontWeight.Normal, HAlign.Left, VAlign.Top, true);
    }

    // ---- the glow's own colors: three circles, each opening a color wheel ----
    int colorOpen = -1, colorShown = -1, colorFor = -1;   // the circle whose wheel is open (or closing), and whose color the wheel holds
    Box colorAnchor;
    float colH, colS, colV = 1;   // the color on the wheel: hue, saturation, brightness
    Vortice.Direct2D1.ID2D1Bitmap1 wheelBmp; int wheelGen = -1, wheelPx;
    bool hexQuiet;   // the code box written by the wheel, not typed: read back, it would round the hue away (black has none)
    internal const float WheelD = 184;

    void GlowSwatches(Layout L)
    {
        var b = LabeledRow(L, "glowcustom", "Custom colors", "Click a color to change it. They run along the glow from left to right", 3 * 40 + 8, 52);
        for (int i = 0; i < 3; i++)
        {
            ColorText.TryParse(work.GlowCustom[i], out var col);
            float cx = b.Right - 20 - 14 - (2 - i) * 40, cy = b.CY;
            var hit = Box.Centered(cx, cy, 36, 36);
            string zid = "glowsw:" + i; int k = i;
            if (Shown(hit))
                ux.Add(zid, hit, () => { colorOpen = colorOpen == k ? -1 : k; colorAnchor = hit; helpOpen = null; choiceOpen = null; dirty = true; }, 18).Tooltip = colorOpen == k ? null : "Change this color";
            float hv = ux.HoverT(zid), pr = ux.PressT(zid);
            bool open = colorOpen == k;
            float r = 13 * (1 - 0.03f * pr) + 1.5f * hv;
            // a ring around it, brighter while its wheel is open
            canvas.Ring(cx, cy, r + 3, Col.White.A(open ? 0.9f : 0.18f + 0.3f * hv), open ? 2 : 1.5f);
            canvas.Circle(cx, cy, r, col);
        }
    }

    /// <summary>The wheel, built once at the screen's density: hue around it, saturation out from the middle.</summary>
    Vortice.Direct2D1.ID2D1Bitmap1 Wheel()
    {
        int px = (int)Math.Ceiling(WheelD * Math.Max(1, scale));
        if (wheelBmp != null && wheelGen == Gfx.Generation && wheelPx == px) return wheelBmp;
        wheelBmp?.Dispose();
        var data = new byte[px * px * 4];
        float rad = px / 2f;
        for (int y = 0; y < px; y++)
            for (int x = 0; x < px; x++)
            {
                float dx = x + 0.5f - rad, dy = y + 0.5f - rad, d = MathF.Sqrt(dx * dx + dy * dy);
                float a = Math.Clamp(rad - d, 0, 1);   // a soft pixel at the rim
                if (a <= 0) continue;
                float h = MathF.Atan2(dy, dx) / (2 * MathF.PI);
                var c = ColorText.FromHsv(h, Math.Min(1, d / rad), 1);
                int o = (y * px + x) * 4;
                data[o] = (byte)(c.B * 255 * a); data[o + 1] = (byte)(c.G * 255 * a); data[o + 2] = (byte)(c.R * 255 * a); data[o + 3] = (byte)(a * 255);
            }
        wheelBmp = Canvas.FromBgra(canvas.C, data, px, px); wheelGen = Gfx.Generation; wheelPx = px;
        return wheelBmp;
    }

    /// <summary>The wheel's color, put in its circle; live while dragging (the island's glow follows), saved when let go.</summary>
    void SetWheelColor(bool final)
    {
        if (colorFor < 0) return;
        string hex = ColorText.Hex(ColorText.FromHsv(colH, colS, colV));
        work.GlowCustom[colorFor] = hex;
        // picking on the wheel ends typing in the code box: left in it, the box went on showing what was typed
        // while the wheel showed (and the island took) another color
        if (focusField == "glowhex") focusField = null;
        if (fields.TryGetValue("glowhex", out var tb)) { hexQuiet = true; tb.Set(hex); hexQuiet = false; }
        if (final) Changed(); else Preview();
    }

    /// <summary>
    /// A circle's color wheel, as a popover under it (above when there's no room), like the "?" notes and the
    /// dropdowns: hue round the wheel and saturation out from its middle, a brightness slider, and the code to read
    /// or type (#8B5CF6, rgb(139, 92, 246) and the like). A click away or Esc closes it.
    /// </summary>
    void ColorPopover(float W, float H)
    {
        if (colorOpen >= 0) colorShown = colorOpen;
        if (colorShown < 0) return;
        bool closing = colorOpen < 0;
        if (!closing && colorFor != colorOpen)
        {
            // opened (or moved to another circle): the wheel starts at that circle's color
            colorFor = colorOpen;
            ColorText.TryParse(work.GlowCustom[colorFor], out var start);
            (colH, colS, colV) = ColorText.ToHsv(start);
            hexQuiet = true; Field("glowhex", ColorText.Hex(start)).Set(ColorText.Hex(start)); hexQuiet = false;
        }
        if (!closing) ux.Add("color:away", new Box(0, 0, W, H), () => { colorOpen = -1; if (focusField == "glowhex") focusField = null; dirty = true; }, 0, CursorKind.Arrow).Covers = true;
        const float cw = 248, pad = 16, R = 14;
        float ch = pad + 22 + 12 + WheelD + 18 + 12 + 16 + 34 + pad;
        float x = Math.Clamp(colorAnchor.CX - cw / 2, 230, W - cw - 16);
        float y = colorAnchor.Bottom + 8;
        if (y + ch > H - 12) y = Math.Max(8, colorAnchor.Y - 8 - ch);
        float appear = ux.AnimFrom("color:in:" + colorShown, 0, closing ? 0 : 1, closing ? SpringSpec.Snappy : SpringSpec.Content);
        if (closing && appear < 0.02f) { ux.Forget("color:in:" + colorShown); colorShown = -1; colorFor = -1; return; }
        var card = new Box(x, y, cw, ch).Scale(0.97f + 0.03f * appear);   // in from 97%
        canvas.Push(null, appear);
        canvas.DropShadow(18, Col.Black.A(0.45f), 8, () => canvas.Fill(card, Col.Black, R));
        canvas.Fill(card, Col.Hex(0x34343c, 0.99f), R);   // a step lighter than the cards: it floats above them
        canvas.Stroke(card, Col.White.A(0.1f), R, 1);
        if (!closing) ux.Add("color:card", card, () => { }, R, CursorKind.Arrow);
        var cur = ColorText.FromHsv(colH, colS, colV);
        canvas.Text($"Color {colorShown + 1} of 3", new Box(card.X + pad, card.Y + pad, cw - 2 * pad - 40, 22), 13.5f, Col.White, FontWeight.SemiBold);
        canvas.Circle(card.Right - pad - 11, card.Y + pad + 11, 11, cur);
        canvas.Ring(card.Right - pad - 11, card.Y + pad + 11, 11, Col.White.A(0.2f), 1);

        // the wheel, dimmed by the brightness, and its knob
        var wb = new Box(card.X + (cw - WheelD) / 2, card.Y + pad + 22 + 12, WheelD, WheelD);
        canvas.Image(Wheel(), wb);
        if (colV < 0.999f) canvas.Circle(wb.CX, wb.CY, WheelD / 2, Col.Black.A(1 - colV));
        float ka = colH * 2 * MathF.PI, kr = colS * WheelD / 2;
        float kx = wb.CX + MathF.Cos(ka) * kr, ky = wb.CY + MathF.Sin(ka) * kr;
        canvas.DropShadow(4, Col.Black.A(0.4f), 1, () => canvas.Circle(kx, ky, 9, Col.Black));
        canvas.Circle(kx, ky, 9, Col.White);
        canvas.Circle(kx, ky, 7, cur);
        if (!closing)
        {
            // held and moved anywhere on it (or off its edge: the knob stays on the rim)
            var wz = ux.Add("color:wheel", wb, null, WheelD / 2, CursorKind.Hand);
            wz.Drag = (px, py, fin) =>
            {
                float dx = px - wb.CX, dy = py - wb.CY;
                colH = (MathF.Atan2(dy, dx) / (2 * MathF.PI) + 1) % 1;
                colS = Math.Min(1, MathF.Sqrt(dx * dx + dy * dy) / (WheelD / 2));
                SetWheelColor(fin);
            };
            wz.Slides = wz.Arrows = true;   // round the wheel, a twenty-fourth at a time
            wz.Adjust = by => { colH = (colH + by / 24f + 1) % 1; if (colS < 0.15f) colS = 1; SetWheelColor(true); };
        }

        // brightness: black to the color at its fullest
        var track = new Box(card.X + pad, wb.Bottom + 18, cw - 2 * pad, 12);
        using (var br = canvas.Linear(new System.Numerics.Vector2(track.X, 0), new System.Numerics.Vector2(track.Right, 0), (0, Col.Black), (1, ColorText.FromHsv(colH, colS, 1))))
            canvas.Fill(track, br, 6);
        canvas.Stroke(track, Col.White.A(0.12f), 6, 1);
        float vx = track.X + 6 + colV * (track.W - 12);
        canvas.Circle(vx, track.CY, 9, Col.White);
        canvas.Circle(vx, track.CY, 7, cur);
        if (!closing)
        {
            var vz = ux.Add("color:value", track.Inset(-6, -10), null, 10, CursorKind.Hand);
            vz.Drag = (px, py, fin) => { colV = Math.Clamp((px - track.X - 6) / (track.W - 12), 0, 1); SetWheelColor(fin); };
            vz.Slides = true;
            vz.Adjust = by => { colV = Math.Clamp(colV + by * 0.05f, 0, 1); SetWheelColor(true); };
        }

        // its code, to read or type
        var hb = new Box(card.X + pad, track.Bottom + 16, cw - 2 * pad, 34);
        var tb = Field("glowhex", ColorText.Hex(cur));
        bool focused = focusField == "glowhex";
        tb.MaxLength = 24;
        tb.Changed = () =>
        {
            // as it's typed: a color it can read is used at once (Postel: "8b5cf6", "#abc", "rgb(1, 2, 3)")
            if (!hexQuiet && colorFor >= 0 && ColorText.TryParse(tb.Text, out var typed))
            {
                (colH, colS, colV) = ColorText.ToHsv(typed);
                work.GlowCustom[colorFor] = ColorText.Hex(typed);
                apply(work.Clone());
            }
            dirty = true;
        };
        tb.Submit = () => { focusField = null; tb.Set(work.GlowCustom[Math.Max(0, colorFor)]); Changed(); };
        // Esc leaves the box, and a second one closes the wheel: one press closed both, losing the wheel mid-edit.
        // Out of the box, it shows the color in use again (half-typed text that couldn't be read goes)
        tb.Escape = () => { focusField = null; dirty = true; };
        canvas.Fill(hb, Col.Black.A(focused ? 0.42f : 0.28f), 8);   // the card's 14 less its 16 inset, kept a little round
        canvas.Stroke(hb, focused ? Col.Hex(0x0a84ff) : Col.White.A(0.12f), 8, focused ? 1.5f : 1);
        tb.Draw(canvas, hb.Inset(12, 0), 13, focused, Ui.Clock.Now, Col.Hex(0x0a84ff));
        if (!closing) FieldZone("glowhex", tb, hb, 8);
        canvas.Pop();
    }

    /// <summary>
    /// Rows that only apply when another setting allows them: drawn dimmed and not answering while they don't
    /// (fading between the two), so what has no effect doesn't look like it does. Use: using (When("id", on)) { rows }
    /// </summary>
    IDisposable When(string id, bool on) => new Gate(this, id, on);

    /// <summary>The hover choice a config is on: off, or the nearest of the three delays (a hand-set 300 ms reads as Quick).</summary>
    internal static string HoverChoice(Config c) => !c.HoverToExpand ? "off"
        : new[] { 250, 450, 700 }.OrderBy(d => Math.Abs(d - c.HoverDelayMs)).First().ToString();

    int gatesOff;   // inside a part that's off now
    sealed class Gate : IDisposable
    {
        readonly SettingsWindow w; readonly bool on, layer; readonly int mark;
        public Gate(SettingsWindow w, string id, bool on)
        {
            this.w = w; this.on = on; mark = w.ux.ZoneCount;
            if (!on) w.gatesOff++;
            float a = w.ux.Anim("gate:" + id, on ? 1 : 0.38f, SpringSpec.Snappy);
            layer = a < 0.995f;
            if (layer) w.canvas.Push(null, a);
        }
        public void Dispose()
        {
            if (layer) w.canvas.Pop();
            if (!on) { w.ux.Inert(mark); w.gatesOff--; }
        }
    }

    /// <summary>Always there, dimmed while there's nothing to remove (it came and went, which read as a glitch).</summary>
    void RemoveTools(Layout L, Services.DownloadTools tools, string more)
    {
        bool can = tools.Ready && !tools.Busy;
        using (When("dlrm", can))
            Button(L, "dlrm", "Remove the tools", can ? $"Frees {tools.Bytes / 1_000_000} MB{more}" : tools.Busy ? "Busy with the tools" : "Not downloaded", "Remove", () => { tools.Remove(); dirty = true; });
    }

    const string ToolsHelp = "Free programs from their own projects: yt-dlp downloads from YouTube and most other sites, FFmpeg converts and merges, QuickJS lets yt-dlp read YouTube's player. Isola fetches them from each project's GitHub releases, checks each file against the checksum GitHub publishes, and keeps them up to date. They're removed when you uninstall Isola.";

    // ---- a dropdown: the choice on a pill, its list opening over the page (like the Home tab's mode list) ----
    string forcedChoice = Environment.GetEnvironmentVariable("ISOLA_SETTINGS_CHOICE");
    /// <summary>
    /// What Esc closes: the innermost thing open, and the window only when nothing is. An open dropdown wasn't on the
    /// list, so Esc to dismiss one closed Settings instead.
    /// </summary>
    bool escToClose;

    internal static string EscapeCloses(bool help, bool choice, bool notes, bool color = false, bool reset = false) => color ? "color" : help ? "help" : choice ? "choice" : notes ? "notes" : reset ? "reset" : "window";

    internal string hearingForTest;
    internal (string Id, string Name, bool Headphones)? heardForTest;
    (string Id, string Name, bool Headphones)? heardNow; double heardAt = double.NegativeInfinity;

    /// <summary>The output in use, asked of Windows at most once a second (the page is laid out every frame).</summary>
    (string Id, string Name, bool Headphones)? HeardNow()
    {
        if (heardForTest != null) return heardForTest;
        if (Ui.Clock.Now - heardAt > 1) { heardAt = Ui.Clock.Now; heardNow = svc.Audio?.Heard(); }
        return heardNow;
    }

    string choiceOpen; Box choiceAnchor; List<(string label, string value, bool ok, string why)> choiceItems = new(); string choiceValue; Action<string> choicePick; bool choiceHeard;
    (bool below, float windowH)? choiceSide;   // where the open list hangs, settled as it opens

    Box Choice(Layout L, string id, string title, string sub, (string label, string value, bool ok, string why)[] items, string value, Action<string> set, string help = null, bool heard = false, string find = "")
    {
        var b = LabeledRow(L, id, title, sub, 216, 52, help, find);
        var pill = new Box(b.Right - 20 - 180, b.CY - 15, 180, 30);
        string label = items.FirstOrDefault(i => i.value == value).label ?? value;
        var list = items.ToList();
        string zid = "ch:" + id;
        ux.Add(zid, pill, () =>
        {
            if (choiceOpen == id) choiceOpen = null;   // the pill again closes it
            else { choiceOpen = id; choiceAnchor = pill; choiceItems = list; choiceValue = value; choicePick = v => { set(v); Changed(); }; choiceHeard = heard; choiceSide = null; ux.Forget("choice:in"); }
            dirty = true;
        }, 15);
        if (forcedChoice == id && choiceOpen == null && Shown(pill)) { forcedChoice = null; choiceOpen = id; choiceItems = list; choiceValue = value; choicePick = v => { }; choiceHeard = heard; choiceSide = null; }   // screenshots
        if (choiceOpen == id && Shown(pill)) choiceAnchor = pill;   // follows the row if the page moves under it
        float h = ux.HoverT(zid), p = ux.PressT(zid);
        var pb = pill.Scale(1 - 0.03f * p);
        canvas.Fill(pb, Col.White.A(0.08f + 0.06f * h + (choiceOpen == id ? 0.06f : 0)), 15);
        canvas.Text(label, new Box(pb.X + 14, pb.Y, pb.W - 40, pb.H), 12.5f, Col.White.A(0.95f), FontWeight.SemiBold);
        canvas.Icon('\uE70D', pb.Right - 16, pb.CY, 10, Col.White.A(0.7f));   // a dropdown's chevron
        return b;
    }

    void ChoiceMenu(float W, float H)
    {
        if (choiceOpen == null || choiceItems.Count == 0) return;
        // a click anywhere else closes it
        ux.Add("choice:away", new Box(0, 0, W, H), () => { choiceOpen = null; dirty = true; }, 0, CursorKind.Arrow).Covers = true;
        const float ItemH = 34, Pad = 6, R = 14;
        bool notes = choiceItems.Any(i => !i.ok && !string.IsNullOrEmpty(i.why));
        float w = Math.Max(choiceAnchor.W, notes ? 340 : choiceHeard ? 290 : 220), h = choiceItems.Count * ItemH + 2 * Pad;
        // below the pill when it fits in the window, above it when not. Settled once: a row that came or went above it
        // while it was open threw the list from one side of its pill to the other, under the pointer
        if (choiceSide?.windowH != H) choiceSide = (choiceAnchor.Bottom + 6 + h <= H - 8, H);
        bool below = choiceSide.Value.below;
        float y = below ? Math.Max(8, Math.Min(choiceAnchor.Bottom + 6, H - 8 - h)) : Math.Max(8, choiceAnchor.Y - 6 - h);
        float x = Math.Clamp(choiceAnchor.Right - w, 228, W - w - 8);
        // comes in from 97%, out of the pill that opened it: scaled about the pill's corner it hangs from (its right
        // end, the edge it's on), so it reads as coming out of the pill rather than appearing beside it
        float a = ux.AnimFrom("choice:in", 0, 1, SpringSpec.Content);
        // all of it as one picture: with only the box scaled and the rows laid out in it, the names slid with its left
        // edge while the words at the right, by the corner that stays put, stood still and looked stuck
        var pb = new Box(x, y, w, h);
        var placed = canvas.ScaleAbout(0.97f + 0.03f * a, choiceAnchor.Right, below ? choiceAnchor.Bottom : choiceAnchor.Y);
        canvas.Push(null, a);
        canvas.DropShadow(18, Col.Black.A(0.45f), 8, () => canvas.Fill(pb, Col.Black, R));
        canvas.Fill(pb, Col.Hex(0x34343c, 0.99f), R);   // a step lighter than the cards: it floats above them
        canvas.Stroke(pb, Col.White.A(0.1f), R, 1);
        for (int k = 0; k < choiceItems.Count; k++)
        {
            var (label, value, ok, why) = choiceItems[k];
            var row = new Box(pb.X + Pad, pb.Y + Pad + k * ItemH, pb.W - 2 * Pad, ItemH);
            bool cur = value == choiceValue;
            if (ok)
            {
                string zid = "choice:" + k; var pick = choicePick; string v = value;
                // things to listen to (the voices) stay open as they're picked: each one is heard as it's tapped, and the
                // next is right there to compare it with. One thing to press in a row, all of it: a play button of its
                // own beside it was easy to miss with a finger, and picked the voice instead
                bool stays = choiceHeard && value.Length > 0;
                ux.Add(zid, row, () => { if (stays) choiceValue = v; else choiceOpen = null; dirty = true; pick?.Invoke(v); }, R - Pad).First = cur;
                float hv = ux.HoverT(zid);
                if (hv > 0.01f) canvas.Fill(row, Col.White.A(0.1f * hv), R - Pad);
            }
            canvas.Text(label, new Box(row.X + 12, row.Y, row.W - 40, row.H), 12.5f, Col.White.A(!ok ? 0.35f : cur ? 1 : 0.85f), cur ? FontWeight.SemiBold : FontWeight.Medium);
            // one this PC can't use says why, and can't be picked
            // (clear of the check, when the one that can't be picked now is the one chosen)
            if (!ok && !string.IsNullOrEmpty(why)) canvas.Text(why, new Box(row.X + 12, row.Y, row.W - 24 - (cur ? 22 : 0), row.H), 11, Col.White.A(0.35f), FontWeight.Medium, HAlign.Right);
            if (choiceHeard && ok && value.Length > 0)
            {
                // what it's like, and while it's speaking a sign of it where its check goes
                canvas.Text(why, new Box(row.X + 12, row.Y, row.W - 24 - 24, row.H), 11.5f, Col.White.A(0.45f), FontWeight.Medium, HAlign.Right);
                bool plays = (app?.HearingVoice ?? hearingForTest) == value;
                float t = ux.Anim("choice:plays:" + value, plays ? 1 : 0, SpringSpec.Snappy);
                if (t > 0.02f) canvas.Icon(Glyph.Volume, row.Right - 16, row.CY, 12 * (0.9f + 0.1f * t), Col.Hex(0x4da3ff).A(t));
                if (cur && t < 0.98f) canvas.Icon(Glyph.Check, row.Right - 16, row.CY, 11, Col.White.A(1 - t));
                if (plays) dirty = true;   // until it's over
                continue;
            }
            if (cur) canvas.Icon(Glyph.Check, row.Right - 16, row.CY, 11, Col.White);
        }
        canvas.Pop();
        canvas.Transform = placed;
    }

    void Toggle(Layout L, string id, string title, string sub, bool value, Action<bool> set, string help = null, bool asks = false, string find = "")
    {
        var b = LabeledRow(L, id, title, sub, 90, 48, help, find);
        ux.Switch("t:" + id, b.Right - 60, b.CY, value, () => { set(!value); if (!asks) Changed(); }, Col.Hex(0x0a84ff));   // asks: it may be asked about first, and says itself when it changed
    }

    void Seg(Layout L, string id, string title, string sub, string[] labels, string[] values, string value, Action<string> set, string help = null)
    {
        float w = Math.Max(240, labels.Sum(l => canvas.Measure(l, 12.5f, FontWeight.SemiBold).w + 28));
        var b = LabeledRow(L, id, title, sub, w + 44, 52, help);
        var seg = new Box(b.Right - w - 20, b.CY - 15, w, 30);
        canvas.Fill(seg, Col.White.A(0.08f), 15);
        float x = seg.X + 2;
        var widths = labels.Select(l => (canvas.Measure(l, 12.5f, FontWeight.SemiBold).w + 28) / labels.Sum(q => canvas.Measure(q, 12.5f, FontWeight.SemiBold).w + 28) * (seg.W - 4)).ToArray();
        int sel = Math.Max(0, Array.IndexOf(values, value));
        float sx = seg.X + 2 + widths.Take(sel).Sum();
        float ax = ux.Anim("seg:" + id + ":x", sx, SpringSpec.Snappy), aw = ux.Anim("seg:" + id + ":w", widths[sel], SpringSpec.Snappy);
        canvas.Fill(new Box(ax, seg.Y + 2, aw, seg.H - 4), Col.White.A(0.22f), 13);
        for (int i = 0; i < labels.Length; i++)
        {
            var cell = new Box(x, seg.Y, widths[i], seg.H);
            string v = values[i];
            var z = ux.Add("seg:" + id + i, cell, () => { set(v); Changed(); }, 13);
            z.Group = "seg:" + id; z.First = i == sel;   // one stop for Tab, at the choice in use
            canvas.Text(labels[i], cell, 12.5f, Col.White.A(i == sel ? 1 : 0.7f), FontWeight.SemiBold, HAlign.Center);
            x += widths[i];
        }
    }

    // a sound choice: the segmented control, Off first, and picking (or re-picking) a sound plays it. Off used to be a
    // switch row of its own above each picker, so every kind of sound took two rows
    void Tone(Layout L, string id, string title, string kind, bool on, string value, Action<bool> setOn, Action<string> set)
    {
        var ch = Sounds.Choices(kind);
        Seg(L, id, title, null, ch.Select(c => c.label).Prepend("Off").ToArray(), ch.Select(c => c.id).Prepend("off").ToArray(),
            on && value != "off" ? Sounds.Valid(kind, value) : "off",
            v => { if (v == "off") { setOn(false); return; } setOn(true); set(v); app.PreviewSound(kind, v); });
    }

    void Slider(Layout L, string id, string title, string sub, double value, double min, double max, Func<double, string> fmt, Action<double> set, double step = 0, string help = null)
    {
        // the track (220) and its value (54) with their gaps, plus breathing room before the text
        var b = LabeledRow(L, id, title, sub, 20 + 54 + 14 + 220 + 24, 52, help);
        var track = new Box(b.Right - 20 - 54 - 14 - 220, b.CY - 8, 220, 16);
        // the keys move it by its own steps, a twentieth of the way or so at a time: less than a step rounds back to where it was
        double keyBy = step > 0 ? Math.Max(1, Math.Round((max - min) / 20 / step)) * step : (max - min) / 20;
        ux.Slider("s:" + id, track, (float)((value - min) / (max - min)), (v, fin) =>
        {
            double nv = min + v * (max - min);
            if (step > 0) nv = Math.Round(nv / step) * step;
            set(nv);
            if (fin) { Changed(); if (id == "sndvol") app.PreviewSound(Sounds.Notification, work.NotificationTone); else if (id == "annvol") app?.HearVoice(Services.Voice.Voices.Picked(work.AnnounceVoices) is { Count: > 0 } v0 ? v0[0].Key : Services.Voice.Voices.First(Services.Voice.Voices.WindowsLanguage())); }
            else { work.Normalize(); dirty = true; if (id is "scale" or "glow" or "driftspeed" or "driftrange") Preview(); }
        }, Col.Hex(0x0a84ff), 4, true, wheelStep: (float)(keyBy / (max - min)));
        canvas.Text(fmt(value), new Box(b.Right - 20 - 54, b.Y, 54, b.H), 12.5f, Col.White.A(0.8f), FontWeight.SemiBold, HAlign.Right);
    }

    /// <summary>
    /// A text box takes the mouse as a drag from the press, so text can be selected by dragging over it (only
    /// Ctrl+A could select before) and a double-click selects a word.
    /// </summary>
    /// <summary>
    /// Where the selected tab's marker is drawn: it springs between tabs in the list's own space, then rides the
    /// scroll with them. Springing in the window's space made it trail behind its tab, bouncing, whenever the list scrolled.
    /// </summary>
    internal static float MarkerY(Ux ux, float listTop, int section, float step) => listTop + ux.Anim("set:sel", section * step, SpringSpec.Snappy);

    void FieldZone(string id, TextBox tb, Box b, float radius) =>
        ux.TextField("f:" + id, b, tb, () => { focusField = id; dirty = true; }, () => Ui.Clock.Now, () => Win32.GetKeyState(0x10) < 0, radius);

    TextBox Field(string id, string value, bool secret = false)
    {
        if (!fields.TryGetValue(id, out var tb)) { tb = new TextBox(); tb.Set(value); fields[id] = tb; }
        else if (focusField != id && tb.Text != value) tb.Set(value);
        return tb;
    }

    void Text(Layout L, string id, string title, string sub, string value, Action<string> set, string placeholder = "", bool secret = false, float width = 300, string help = null)
    {
        var b = LabeledRow(L, id, title, sub, width + 40, 52, help);
        var tb = Field(id, value);
        tb.Placeholder = placeholder;
        tb.Submit = () => { set(tb.Text.Trim()); focusField = null; Changed(); };
        tb.Escape = () => { tb.Set(value); focusField = null; };
        tb.Changed = () => { if (focusField == id) { set(tb.Text.Trim()); Ui.Cancel(ref saveTimer); saveTimer = Ui.After(0.6, () => { saveTimer = 0; Changed(); }); } };
        var fb = new Box(b.Right - width - 20, b.CY - 16, width, 32);
        bool focused = focusField == id;
        canvas.Fill(fb, Col.Black.A(focused ? 0.45f : 0.3f), 7);
        canvas.Stroke(fb, (focused ? Col.Hex(0x0a84ff) : Col.White.A(0.12f)), 7, focused ? 1.5f : 1);
        if (secret && !focused && tb.Text.Length > 0) canvas.Text(new string('•', Math.Min(24, tb.Text.Length)), fb.Inset(10, 0), 13, Col.White.A(0.8f));
        else tb.Draw(canvas, fb.Inset(10, 0), 13, focused, Ui.Clock.Now, Col.Hex(0x0a84ff));
        FieldZone(id, tb, fb, 7);
    }

    void Button(Layout L, string id, string title, string sub, string label, Action click, bool busy = false, string help = null)
    {
        var b = LabeledRow(L, id, title, sub, 196, 52, help);
        var pill = new Box(b.Right - 20 - 154, b.CY - 15, 154, 30);
        // while its action is in flight the button shows a spinner instead of its label, and can't be pressed again
        if (busy) { canvas.Fill(pill, Col.White.A(0.08f), 15); Paint.Spinner(canvas, pill.CX, pill.CY, 14, Col.White.A(0.8f), Ui.Clock.Now); }
        else ux.Pill("b:" + id, pill, label, click, Col.White);
    }

    /// <summary>
    /// A folder things are saved in, as its path: typed or pasted (quotes, %names% and forward slashes are fine), or
    /// picked with the folder icon. Emptied, or with its x, it's the usual one again. What's typed counts once it's
    /// done (Enter, or a click elsewhere), and only if Isola can save there: until then the old folder stays.
    /// </summary>
    void PathRow(Layout L, string id, string title, string folder, string usual, string pick, Action<string> set, string find = "")
    {
        const float FieldW = 340, Icon = 24;
        bool custom = !Services.CaptureFiles.Same(folder, usual), checking = pathChecking.id == id, refused = pathRefused.id == id, focused = focusField == id;
        string shown = pathTyped.id == id ? pathTyped.text : checking ? pathChecking.text : refused ? pathRefused.text : folder;
        void Take(string text) => TakePath(id, text, folder, usual, set);
        var b = LabeledRow(L, id, title, refused ? pathRefused.why : null, FieldW + 40, 52, find: find);
        var tb = Field(id, shown);
        tb.Placeholder = usual;
        tb.Changed = () => { if (focusField == id) pathTyped = (id, tb.Text, Take); };
        tb.Submit = () => { focusField = null; dirty = true; };   // taken with the next frame, as when it's left
        tb.Escape = () => { pathTyped = default; if (pathRefused.id == id) pathRefused = default; focusField = null; tb.Set(folder); dirty = true; };
        var fb = new Box(b.Right - FieldW - 20 + ux.Anim("path:shake:" + id, 0, SpringSpec.Wobbly), b.CY - 16, FieldW, 32);
        canvas.Fill(fb, Col.Black.A(focused ? 0.45f : 0.3f), 7);
        canvas.Stroke(fb, focused ? Col.Hex(0x0a84ff) : refused ? Col.Hex(0xff453a).A(0.8f) : Col.White.A(0.12f), 7, focused || refused ? 1.5f : 1);
        bool clear = custom && !checking && !focused;
        var inside = new Box(fb.X + 10, fb.Y, fb.W - 10 - 34 - (clear ? 28 : 0), fb.H);
        string fits = focused ? null : FitPath(shown, inside.W);
        if (focused || fits == shown) tb.Draw(canvas, inside, 13, focused, Ui.Clock.Now, Col.Hex(0x0a84ff));
        else canvas.Text(fits, inside, 13, Col.White);
        FieldZone(id, tb, fb, 7);
        if (clear) ux.IconButton("path:usual:" + id, fb.Right - 46, fb.CY, Icon, Glyph.Close, () => { pathRefused = default; pathTyped = default; set(""); Changed(); }, null, 9, fg: Col.White.A(0.6f), tooltip: "Use the default folder");
        if (checking) { Paint.Spinner(canvas, fb.Right - 18, fb.CY, 13, Col.White.A(0.8f), Ui.Clock.Now); dirty = true; }
        else ux.IconButton("path:pick:" + id, fb.Right - 18, fb.CY, Icon, Glyph.Folder, () =>
        {
            pathTyped = default; focusField = null;
            string at = folder;
            while (at != null && !Directory.Exists(at)) at = Path.GetDirectoryName(at);
            if (Ui.Modal(() => PickFolder(hwnd, pick, at)) is { } got) Take(got);
        }, null, 13, fg: Col.White.A(0.8f), tooltip: "Browse");
    }
    internal bool CheckingPathForTest => pathChecking.id != null;
    // a path being typed, one being tried, and one that wasn't taken, with why
    (string id, string text, Action<string> take) pathTyped;
    (string id, string text) pathChecking;
    (string id, string text, string why) pathRefused;

    /// <summary>A path that was being typed when its box lost the focus (Enter, a click elsewhere, another page, the window closing) is taken now.</summary>
    void SettlePath()
    {
        if (pathTyped.id == null || focusField == pathTyped.id) return;
        var (_, text, take) = pathTyped;
        pathTyped = default;
        take(text);
    }

    void TakePath(string id, string text, string folder, string usual, Action<string> set)
    {
        pathRefused = default; dirty = true;
        if (string.IsNullOrWhiteSpace(text)) { set(""); Changed(); return; }
        string path = CleanPath(text);
        if (path == null) { Refuse("Type the whole path, like D:\\Clips"); return; }
        if (Services.CaptureFiles.Same(path, folder)) return;
        // off this thread: a server that's gone takes its time to say so
        pathChecking = (id, path);
        Task.Run(() => Services.CaptureFiles.Writable(path)).ContinueWith(t => Ui.Post(() =>
        {
            if (pathChecking != (id, path)) return;
            pathChecking = default; dirty = true;
            if (!t.Result) { Refuse("Isola can't save in that folder"); return; }
            set(Services.CaptureFiles.Same(path, usual) ? "" : path);
            Changed();
        }));
        void Refuse(string why) { pathRefused = (id, path ?? text, why); ux.Kick("path:shake:" + id, 220); }
    }

    /// <summary>A path as people type and paste them, made one Windows knows; null when it isn't a whole one.</summary>
    internal static string CleanPath(string text)
    {
        try
        {
            string p = Environment.ExpandEnvironmentVariables(text.Trim().Trim('"').Trim()).Replace('/', '\\');
            if (p.Length == 2 && p[1] == ':') p += "\\";
            return Path.IsPathFullyQualified(p) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)) : null;
        }
        catch { return null; }
    }
    /// <summary>Windows' folder picker (tests stand in for it).</summary>
    internal Func<nint, string, string, string> PickFolder = Native.FolderPicker.Pick;

    /// <summary>A path cut in its middle until it fits: its start and its end are what tell it apart.</summary>
    string FitPath(string path, float w)
    {
        bool Fits(string s) => canvas.Measure(s, 13).w <= w;
        string root = (Path.GetPathRoot(path) ?? "").TrimEnd('\\'), s = path;
        var parts = path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (int cut = 1; !Fits(s) && cut < parts.Length; cut++) s = root + "\\…\\" + string.Join("\\", parts.Skip(cut));
        return s;
    }

    double forgotAt;

    // what each agent's settings say, read again every few seconds (not every frame: they're files)
    readonly Dictionary<string, (bool on, bool there)> agentState = new();
    double agentStateAt = -10;

    void AgentRow(Layout L, AgentSetup.Kind k)
    {
        double now = Ui.Clock.Now;
        if (now - agentStateAt > 3)
        {
            agentStateAt = now;
            foreach (var a in AgentSetup.Agents) agentState[a.Id] = (AgentSetup.Connected(a), AgentSetup.Installed(a));
        }
        var (on, there) = agentState.TryGetValue(k.Id, out var st) ? st : (false, false);
        string sub = on ? (k.Id == "codex" ? "Connected. Codex asks you to trust its hooks once, in /hooks" : k.Asks ? "Connected" : "Connected. Cursor still asks to run things in its own window")
            : there ? "Not connected" : "Not found on this PC";
        Button(L, "agent-" + k.Id, k.Name, sub, on ? "Disconnect" : "Connect", () =>
        {
            bool ok = on ? AgentSetup.Disconnect(k) : AgentSetup.Connect(k, App.AgentExe());
            if (!ok) agentNote = $"Couldn't change {k.Name}'s settings. Its file may not be valid JSON.";
            else agentNote = null;
            agentStateAt = -10;
            Changed();
        });
        if (agentNote != null && k == AgentSetup.Agents[^1]) L.Note(agentNote);
    }
    string agentNote;

    // ---- sections -----------------------------------------------------------

    /// <summary>The island's looks, in the order Settings offers them.</summary>
    internal static readonly (string label, string value)[] Themes =
        { ("Aurora", "aurora"), ("Sea glass", "glass"), ("Halo", "halo"), ("Tinted", "tinted"), ("Graphite", "graphite"), ("Ink", "ink") };

    /// <summary>What the chosen look does, under the Theme row.</summary>
    static string ThemeLine(string theme, string noGlass) => theme switch
    {
        "glass" => noGlass != null ? noGlass + ". Until then the island is solid" : "Frosted, with what's behind it showing through. Solid over a game, unless Settings -> Games says otherwise",
        "halo" => "A thin line of light around the island's edge",
        "tinted" => "The island takes on the glow's colors",
        "graphite" => "A raised dark grey island with a fine colored edge",
        "ink" => "Black and white throughout. Only warnings stay red",
        _ => "Colored light rising from the island's lower edge",
    };

    // ---- the theme carousel ---------------------------------------------------------------------------------

    const float ThemeCardW = 192, ThemeCardH = 108, ThemePitch = 212, ThemeRadius = 10;

    /// <summary>
    /// The themes side by side, each a picture of the island in it (in the style chosen above). The arrows only browse
    /// (greyed out at the ends), so stepping through quickly doesn't restyle the island at every step; a click on any
    /// card in view, the ones peeking in at the sides too, slides it to the middle and uses it. Sea glass waits, dimmed
    /// and saying why, while Windows draws no blur (transparency effects off, or the energy saver).
    /// </summary>
    void ThemeCarousel(Layout L)
    {
        string noGlass = Isola.Render.SeaGlass.Why();
        string sub = ThemeLine(work.Theme, noGlass);
        float subH = Math.Min(2 * SubLineH, canvas.Measure(sub, 11.5f, FontWeight.Normal, L.W - 40, true).h);
        float head = 16 + TitleH + 2 + subH + 14;
        var b = L.Row(head + ThemeCardH + 10 + 20 + 16);
        Indexed("theme", "Theme", sub, b);
        canvas.Text("Theme", new Box(b.X + 20, b.Y + 16, b.W - 40, TitleH), 13.5f, Col.White.A(0.95f), FontWeight.Medium);
        canvas.Text(sub, new Box(b.X + 20, b.Y + 16 + TitleH + 2, b.W - 40, subH + 2), 11.5f, Col.White.A(0.5f), FontWeight.Normal, HAlign.Left, VAlign.Top, true);

        int n = Themes.Length, sel = Math.Max(0, Array.FindIndex(Themes, t => t.value == work.Theme));
        // which card is in the middle: the theme in use until the arrows move it, and again once one is picked
        if (themeView < 0 || work.Theme != themeViewFor) { themeView = sel; themeViewFor = work.Theme; }
        bool Can(int i) => Themes[i].value != "glass" || noGlass == null;
        void Pick(int i) { themeView = i; if (work.Theme == Themes[i].value) return; work.Theme = themeViewFor = Themes[i].value; Changed(); Preview(); }
        // (from where the view is now, not as last drawn: two quick clicks are two steps)
        void Step(int dir) { themeView = Math.Clamp(themeView + dir, 0, n - 1); dirty = true; }

        // the strip slides to the chosen card; its ends fade out (transparent, then solid from 15% to 85%)
        var lane = new Box(b.X + 56, b.Y + head - 4, b.W - 112, ThemeCardH + 10 + 20 + 8);
        float pos = ux.Anim("theme:pos", themeView, SpringSpec.Content);
        float cy = lane.Y + 4 + ThemeCardH / 2;
        canvas.FadeClipX(lane, 1, 1, lane.W * 0.15f);
        for (int i = 0; i < n; i++)
        {
            float cx = lane.CX + (i - pos) * ThemePitch;
            if (cx + ThemeCardW / 2 < lane.X || cx - ThemeCardW / 2 > lane.Right) continue;
            var (label, value) = Themes[i];
            bool chosen = i == sel, ok = Can(i);
            string zid = "theme:" + value;
            // the ones beside it sit a touch smaller, so the chosen one reads as in front
            float near = Math.Clamp(1 - Math.Abs(i - pos), 0, 1);
            float hv = ux.HoverT(zid), pr = ux.PressT(zid);
            float sc = (0.92f + 0.08f * near) * (1 - 0.03f * pr) * (1 + 0.015f * hv * (1 - near));
            var card = Box.Centered(cx, cy, ThemeCardW * sc, ThemeCardH * sc);
            // every card in view takes clicks on its part inside the strip, the ones peeking in at the sides too
            var hitBox = new Box(Math.Max(card.X, lane.X), card.Y, Math.Min(card.Right, lane.Right) - Math.Max(card.X, lane.X), card.H);
            if (ok && Shown(card) && hitBox.W >= 16)
            {
                int k = i;
                var z = ux.Add(zid, hitBox, () => Pick(k), ThemeRadius);
                if (!chosen) z.Tooltip = "Use " + label;
                // with the keys: along them with Left and Right, Enter to use one
                z.Group = "themes"; z.First = i == themeView; z.Slides = z.Arrows = true;
                z.Adjust = by =>
                {
                    int to = k + Math.Sign(by);
                    while (to >= 0 && to < n && !Can(to)) to += Math.Sign(by);
                    if (to < 0 || to >= n) return;
                    themeView = to; dirty = true; ux.FocusOn("theme:" + Themes[to].value);
                };
            }
            canvas.Push(null, ok ? 1 : 0.42f);
            var shot = ThemeShot(work.Style == "pill" ? "pill" : "notch", value);
            if (shot != null) canvas.Image(shot, card, 1, ThemeRadius, smooth: true);
            else canvas.Fill(card, Col.White.A(0.06f), ThemeRadius);
            canvas.Stroke(card, Col.White.A(0.1f + 0.08f * hv), ThemeRadius, 1);
            canvas.Pop();
            // one that isn't in use answers the pointer with a faint ring: clicking it is what uses it
            if (ok && !chosen && hv > 0.01f) canvas.Stroke(new Box(card.X - 3, card.Y - 3, card.W + 6, card.H + 6), Col.White.A(0.35f * hv), ThemeRadius + 3, 1.5f);
            // the chosen one ringed, 3 px out, its corner following the card's (10 + 3)
            float ring = ux.Anim("theme:ring:" + value, chosen ? 1 : 0, SpringSpec.Snappy);
            if (ring > 0.01f)
            {
                canvas.Stroke(new Box(card.X - 3, card.Y - 3, card.W + 6, card.H + 6), Col.White.A(0.9f * ring), ThemeRadius + 3, 2);
                // and a check in its corner, so the one in use reads as such even when browsing has moved it aside
                float bx = card.Right - 13, by = card.Y + 13, br = 9 * (0.9f + 0.1f * ring);
                canvas.Circle(bx, by, br, Col.White.A(ring));
                canvas.Icon(Glyph.Check, bx, by, 10, Col.Black.A(ring));
            }
            canvas.Text(label, new Box(card.X - 10, card.Bottom + 9, card.W + 20, 18), 12.5f, Col.White.A(chosen ? 0.95f : ok ? 0.6f : 0.35f),
                chosen ? FontWeight.SemiBold : FontWeight.Medium, HAlign.Center);
            if (!ok)
            {
                string why = Isola.Render.SeaGlass.Why(brief: true);
                var tag = Box.Centered(card.CX, card.CY, Math.Min(card.W - 16, canvas.Measure(why, 11, FontWeight.Medium).w + 20), 24);
                canvas.Fill(tag, Col.Black.A(0.7f), 12);
                canvas.Text(why, tag, 11, Col.White.A(0.85f), FontWeight.Medium, HAlign.Center);
            }
        }
        canvas.Unfade();

        // previous and next: round buttons at the ends, their chevrons nudging the way they go on hover; greyed out
        // (and taking no clicks) at the first and last
        foreach (var (id, dir, x, glyph, tip) in new[] { ("theme:prev", -1, b.X + 30f, Glyph.Left, "Previous themes"), ("theme:next", 1, b.Right - 30f, Glyph.Right, "More themes") })
        {
            var hit = Box.Centered(x, cy, 44, 44);
            bool can = dir < 0 ? themeView > 0 : themeView < n - 1;
            float on = ux.Anim("theme:can:" + id, can ? 1 : 0, SpringSpec.Snappy);
            if (Shown(hit) && can) { var z = ux.Add(id, hit, () => Step(dir), 22); z.Tooltip = tip; z.MouseOnly = true; }
            float hv = can ? ux.HoverT(id) : 0, pr = ux.PressT(id);
            float r = 16 * (1 - 0.03f * pr);
            canvas.Circle(x, cy, r, Col.White.A((0.08f + 0.07f * hv) * (0.45f + 0.55f * on)));
            canvas.Icon(glyph, x + dir * 2 * hv, cy, 12, Col.White.A((0.75f + 0.25f * hv) * (0.3f + 0.7f * on)));
        }
    }

    int themeView = -1;
    string themeViewFor;
    readonly Dictionary<string, Vortice.Direct2D1.ID2D1Bitmap1> themeShots = new();
    int themeShotsGen = -1;

    /// <summary>A theme's picture, from inside the exe, made once per graphics device.</summary>
    Vortice.Direct2D1.ID2D1Bitmap1 ThemeShot(string style, string theme)
    {
        if (themeShotsGen != Gfx.Generation) { foreach (var x in themeShots.Values) x?.Dispose(); themeShots.Clear(); themeShotsGen = Gfx.Generation; }
        string key = style + "-" + theme;
        if (themeShots.TryGetValue(key, out var bmp)) return bmp;
        byte[] data = null;
        try
        {
            using var s = typeof(SettingsWindow).Assembly.GetManifestResourceStream("themes." + key + ".jpg");
            if (s != null) { data = new byte[s.Length]; s.ReadExactly(data); }
        }
        catch (Exception ex) { Log.W("settings", "a theme's picture didn't load: " + ex.Message); }
        return themeShots[key] = Canvas.Decode(canvas.C, data);
    }

    void Appearance(Layout L)
    {
        L.Header("Style");
        Seg(L, "style", "Island style", "A floating pill, or a notch that melts into the top edge", new[] { "Island", "Notch" }, new[] { "pill", "notch" }, work.Style, v => work.Style = v);
        ThemeCarousel(L);
        Seg(L, "face", "When idle, show", null, new[] { "Eyes", "Clock", "Nothing" }, new[] { "eyes", "clock", "none" }, work.IdleFace, v => work.IdleFace = v);
        using (When("eyes", work.IdleFace == "eyes"))
            Toggle(L, "eyes", "Eyes react to the pointer", (work.IdleFace == "eyes" ? "They watch it, like being petted, and get dizzy when it circles them" : "When idle shows the eyes"), work.EyesFollowCursor, v => work.EyesFollowCursor = v);
        // either side of it: Auto keeps the date and the weather beside the clock, and brings the battery when it matters
        var slots = Isola.Island.IdlePage.SlotKinds.Select((k, i) => (Isola.Island.IdlePage.SlotLabels[i], k, true, (string)null)).ToArray();
        Choice(L, "restl", "On its left", work.IdleFace == "clock" ? "Auto shows the date" : "Auto leaves it empty", slots, work.RestLeft, v => work.RestLeft = v);
        Choice(L, "restr", "On its right", work.IdleFace == "clock" ? "Auto shows the weather, or the battery when it's low or charging" : "Auto shows the battery when it's low or charging", slots, work.RestRight, v => work.RestRight = v);
        Seg(L, "hovershows", "Hover with nothing playing", "Auto adds a line when the computer is struggling", new[] { "Auto", "Clock", "System" }, new[] { "auto", "clock", "system" }, work.HoverShows, v => work.HoverShows = v);
        Toggle(L, "24h", "24-hour clock", "The idle clock, the strip and times across the island", work.Use24Hour, v => work.Use24Hour = v);
        Toggle(L, "statusrow", "Time and battery at the top", "Along the top of the open island and the song's hover card", work.StatusRow, v => work.StatusRow = v);
        Slider(L, "scale", "Size", "Scales the whole island on top of Windows' display scaling", work.Scale, 0.8, 1.4, v => $"{v * 100:0}%", v => work.Scale = v, 0.05);
        L.Header("Glow");
        // Ink has no color: the glow's rows wait, greyed out, saying why
        bool colored = work.Theme != "ink";
        using (When("glow1", colored))
            Slider(L, "glow", "Colorful rim", colored ? "A soft gradient along the island's edge" : "The Ink theme has no color", work.Glow ? work.GlowIntensity : 0, 0, 1, v => v <= 0.001 ? "Off" : $"{v * 100:0}%",
                v => { work.Glow = v > 0.001; if (work.Glow) work.GlowIntensity = v; }, 0.05);
        // the colors also give the island its accents (the song's controls, the tiles that are on), rim or no rim;
        // their drift shows in the rim, and in Tinted's whole island
        bool colorsUsed = colored && (work.Glow || work.Theme == "tinted");
        using (When("glow2", colored))
            Seg(L, "glowc", "Glow colors", "Accents too. Auto follows the album art", new[] { "Auto", "Aurora", "Sunset", "Ocean", "Mono", "Custom" }, new[] { "auto", "aurora", "sunset", "ocean", "mono", "custom" }, work.GlowColors, v => work.GlowColors = v);
        // the three colors of Custom, each a circle that opens a color wheel; set while another choice is on, they wait
        using (When("glow4", colored && work.GlowColors == "custom"))
            GlowSwatches(L);
        // Reduce motion holds them still whatever this says: greyed out then, saying so
        using (When("glow3", colorsUsed && !work.ReduceMotion))
            Toggle(L, "glowdrift", "Glow drift", work.ReduceMotion ? "Reduce motion keeps the colors still" : "Colors wander slowly along the edge; off, they hold still", work.GlowDrift, v => work.GlowDrift = v);
        using (When("glow5", colorsUsed && !work.ReduceMotion && work.GlowDrift))
        {
            Slider(L, "driftspeed", "Drift speed", "How fast the colors wander", work.GlowDriftSpeed, 0.25, 3, v => $"{v:0.##}×", v => work.GlowDriftSpeed = v, 0.25);
            Slider(L, "driftrange", "Drift distance", "How far along the edge they go", work.GlowDriftRange, 0.5, 1.5, v => $"{v * 100:0}%", v => work.GlowDriftRange = v, 0.1);
        }
        L.Header("Motion");
        Toggle(L, "rm", "Reduce motion", "Short, simple transitions with no bounce, and none over games", work.ReduceMotion, v => work.ReduceMotion = v);
        Toggle(L, "hello", "Say hello at startup", null, work.HelloOnLaunch, v => work.HelloOnLaunch = v);
        L.End();
    }

    void Behavior(Layout L)
    {
        L.Header("Hover and click");
        // a switch and a millisecond slider became one choice: how soon it peeks, or not at all
        Seg(L, "hover", "Peek on hover", "Hovering shows controls; clicking opens the full island", new[] { "Off", "Quick", "Normal", "Relaxed" }, new[] { "off", "250", "450", "700" },
            HoverChoice(work), v => { work.HoverToExpand = v != "off"; if (v != "off") work.HoverDelayMs = int.Parse(v); });
        Slider(L, "cdelay", "Collapse delay", "How long it waits after the pointer leaves", work.CollapseDelayMs, 0, 2000, v => $"{v:0} ms", v => work.CollapseDelayMs = (int)v, 50);
        L.Header("When it's in the way");
        Toggle(L, "asidetype", "Make room while I type", "Typing in a box behind the island slides it away until you're done", work.AsideTyping, v => work.AsideTyping = v,
            find: "covers, overlap, blocking, search bar, move, step aside, text box");
        Chips(L, "asideby", "Send it away with", "Point at the island and do one of these. It comes back once you're done there", "covers, overlap, blocking, move, step aside, click behind, wiggle", new[] {
            ("ctrl", "A tap of Ctrl", work.AsideCtrl, (Action<bool>)(v => work.AsideCtrl = v)),
            ("shake", "A shake of the mouse", work.AsideShake, v => work.AsideShake = v) });
        L.Header("Auto-hide");
        Slider(L, "autohide", "Hide after inactivity", "0 keeps it visible", work.AutoHideMinutes, 0, 30, v => v <= 0 ? "Never" : $"{v:0.#} min", v => work.AutoHideMinutes = v, 0.5);
        using (When("stayplay", work.AutoHideMinutes > 0))
            Toggle(L, "stayplay", "Stay while media plays", (work.AutoHideMinutes > 0 ? "Music and videos keep it on screen, paused ones for up to 30 minutes" : "Hide after inactivity is set to Never"), work.StayWhilePlaying, v => work.StayWhilePlaying = v);
        Toggle(L, "ind", "Leave a small indicator when hidden", "Point at the top center of the screen to bring it back", work.ShowIndicatorWhenHidden, v => work.ShowIndicatorWhenHidden = v);
        Slider(L, "zone", "Reveal zone width", null, work.RevealZoneWidth, 120, 1200, v => $"{v:0}", v => work.RevealZoneWidth = (int)v, 20);
        L.Header("Screen");
        var choices = app?.DisplayChoices() ?? new() { ("Built-in screen", "laptop") };
        // a dropdown, not a segmented control: with several screens connected the segments ran out of room
        var items = choices.Select(x => (x.label, x.value, true, "")).ToList();
        // a screen picked before and unplugged now stays the choice (the island waits on the built-in one), and says so
        if (!choices.Any(x => x.value == work.ShowOn) && work.ShowOn is not ("laptop" or "primary")) items.Add(("The screen picked before", work.ShowOn, false, "Not connected"));
        Choice(L, "showon", "Show the island on", "Built-in follows the laptop panel wherever it is; on a desktop it is the main screen",
            items.ToArray(), work.ShowOn, v => work.ShowOn = v);
        L.Header("Fullscreen and stacking");
        // two switches, the second only meaning anything with the first on, as one three-way choice
        Seg(L, "fs", "In fullscreen apps", "Videos and presentations on the island's own screen. A game with the performance strip keeps its strip either way",
            new[] { "Stay", "Step aside", "Only alerts" }, new[] { "stay", "aside", "alerts" },
            !work.HideInFullscreen ? "stay" : work.AlertsOverFullscreen ? "alerts" : "aside",
            v => { work.HideInFullscreen = v != "stay"; work.AlertsOverFullscreen = v == "alerts"; });
        Toggle(L, "top", "Stay on top of other always-on-top windows", null, work.KeepOnTop, v => work.KeepOnTop = v);
        Toggle(L, "start", "Start with Windows", null, work.StartWithWindows, v => work.StartWithWindows = v);
        // (it was among the notification settings, and read as if it hid only those)
        L.Header("Recordings and screen sharing");
        Toggle(L, "sharehide", "Hide the island from recordings", "And from screenshots and screen sharing, with Isola's clipboard panel and window switcher. Only you see them",
            work.HideFromSharing, v => work.HideFromSharing = v, find: "hide from screen sharing, privacy, meeting, stream, OBS, Teams, Zoom, Discord, capture");
        L.End();
    }

    void Activities(Layout L)
    {
        L.Header("Media");
        Toggle(L, "media", "Now Playing", "Spotify, YouTube in Chrome, Plex - anything in Windows' media controls", work.Media, v => work.Media = v);
        using (When("wave", work.Media && (work.Glow || work.Theme == "ink")))   // it rises out of the glow (Ink's is white, glow or not)
            Seg(L, "wave", "Live waveform", "Moves with the actual sound", new[] { "Off", "Bars", "Wave" }, new[] { "off", "bars", "wave" },
                work.MediaWaveform ? work.WaveformStyle : "off", v => { work.MediaWaveform = v != "off"; if (v != "off") work.WaveformStyle = v; });
        using (When("lyrics", work.Media))
            Toggle(L, "lyrics", "Lyrics", "Timed lyrics for songs under Now Playing, from LRCLIB", work.Lyrics, v => work.Lyrics = v);
        using (When("track", work.Media))
            Toggle(L, "track", "Peek out when the track changes", "Even while the island is hidden", work.ShowOnTrackChange, v => work.ShowOnTrackChange = v);
        L.Header("Devices");
        Toggle(L, "bt", "Bluetooth alerts", "Devices connecting and disconnecting, and the radio turning on or off", work.BluetoothAlerts, v => work.BluetoothAlerts = v);
        Toggle(L, "pods", "AirPods detail", "Left, right and case battery, in-ear and lid", work.AirPods, v => work.AirPods = v);
        Toggle(L, "disp", "Display alerts", "When a screen connects or disconnects", work.DisplayAlerts, v => work.DisplayAlerts = v);
        L.Header("Downloads");
        Toggle(L, "browserdl", "Browser downloads", "Chrome, Edge and Firefox downloading to your Downloads folder: the file and its speed, then Open when it's done",
            work.BrowserDownloads, v => work.BrowserDownloads = v);
        L.Header("System");
        Toggle(L, "bat", "Battery alerts", "Charger connected, unplugged, low and full", work.BatteryAlerts, v => work.BatteryAlerts = v);
        using (When("low", work.BatteryAlerts))
            Slider(L, "low", "Low battery at", null, work.LowBatteryPercent, 5, 50, v => $"{v:0}%", v => work.LowBatteryPercent = (int)v, 1);
        Chips(L, "huds", "Indicators", "A moment on the island when the volume, Caps Lock or keyboard language changes", "hud", new[] {
            ("vol", "Volume", work.VolumeHud, (Action<bool>)(v => work.VolumeHud = v)),
            ("caps", "Caps Lock", work.CapsLockHud, v => work.CapsLockHud = v),
            ("lay", "Keyboard language", work.KeyboardLayoutHud, v => work.KeyboardLayoutHud = v) });
        Toggle(L, "wheelvol", "Scroll over the island for volume", null, work.ScrollVolume, v => work.ScrollVolume = v);
        L.End();
    }

    void Notifications(Layout L)
    {
        L.Header("Windows notifications");
        // one or the other, never both: there was a switch to keep Windows' popups beside the island's, and every
        // notification then came twice
        Toggle(L, "notif", "Show notifications in the island", "In place of Windows' own popups, iPhone messages through Phone Link included. Off, Windows shows them", work.Notifications, v => work.Notifications = v,
            find: "hide Windows popups, chime, banners, duplicate, double, twice");
        using (When("prev", work.Notifications))
            Toggle(L, "prev", "Show message previews", null, work.NotificationPreviews, v => work.NotificationPreviews = v);
        using (When("alertsec", work.Notifications))
            Slider(L, "alertsec", "Keep notifications on screen for", "A long one stays until it has scrolled through, up to 20 s", work.AlertSeconds, 2, 15, v => $"{v:0} s", v => work.AlertSeconds = (int)v, 1);
        using (When("notifclick", work.Notifications))
            Seg(L, "notifclick", "Clicking a notification", work.NotificationClick == "dismiss" ? "Just closes it. It stays in Recent, and its buttons still work" : "Does what clicking Windows' own popup does, usually opening the app",
                new[] { "Open it", "Dismiss it" }, new[] { "open", "dismiss" }, work.NotificationClick, v => work.NotificationClick = v, "click, tap, press, dismiss, close, open the app");
        L.End();
        L.Note("Status: " + (svc.Notifications?.Status ?? "Off"));
        AppsSection(L);
        AnnounceSection(L);
        L.Header("Calls");
        Toggle(L, "calls", "Phone calls", "Incoming calls from Phone Link, with answer and decline", work.Calls, v => work.Calls = v);
        Toggle(L, "appcalls", "Calls in apps", "Discord, Teams, Zoom or a meeting in your browser: how long it's gone, and the microphone's mute", work.AppCalls, v => work.AppCalls = v);
        L.End();
        L.Header("Your computer");
        Toggle(L, "perfalerts", "When the computer is struggling", "A notice when the processor stays maxed, memory or the Windows drive is nearly full, or a part runs hot, for a minute or more",
            work.PerfAlerts, v => work.PerfAlerts = v);
        L.End();
        L.Header("Scripts");
        Toggle(L, "scripts", "Notices from scripts", "Your scripts and scheduled tasks can show a notice: Isola.exe notify \"Backup done\" \"212 files\". Only programs running as you can send one",
            work.ScriptNotices, v => work.ScriptNotices = v);
        L.End();
        L.Header("AI coding agents");
        Toggle(L, "agents", "Show what agents are doing", "A notice when one finishes or needs you. When one asks to run something, allow or deny it from the island",
            work.AgentNotices, v => work.AgentNotices = v);
        using (When("agentlist", work.AgentNotices))
            foreach (var k in AgentSetup.Agents) AgentRow(L, k);
        L.End();
        L.Note("Any other agent can call Isola.exe agent-event --agent Hermes --event done. With --event permission it waits for Allow or Deny.");
        L.Header("Privacy");
        Toggle(L, "devuse", "Show when the camera or microphone is used", "Names the app as it starts and stops. Apps that use them all day only show once in a while",
            work.DeviceUseNotices, v => work.DeviceUseNotices = v);
        L.End();
        L.Header("While you're focused");
        Toggle(L, "focushold", "Hold notifications until you're done", "While media plays, a game is in front, or a video is fullscreen on any screen, they wait and show as one summary when it stops, or when you open the island",
            work.HoldWhileFocused, v => work.HoldWhileFocused = v);
        L.End();
        L.Note("Timers and low battery always come through. Held ones are in Recent right away.");
    }

    /// <summary>Notifications read out loud: the switch, how much is read, a voice for each language, and where it stays quiet.</summary>
    void AnnounceSection(Layout L)
    {
        var pack = svc.Voices;
        bool on = work.Announce && work.Notifications;
        L.Header("Read out loud");
        var picked = Services.Voice.Voices.Picked(work.AnnounceVoices.Count > 0 ? work.AnnounceVoices : new List<string> { Services.Voice.Voices.First(Services.Voice.Voices.WindowsLanguage()) });
        using (When("announce", work.Notifications))
            Toggle(L, "announce", "Announce notifications", "A voice reads them out after the chime. It's made on this PC" + (work.Announce || pack == null || picked.Any(pack.Has) ? " and never sent anywhere" : $", after a one-time download of {pack.Size(picked) / 1e6:0} MB"), work.Announce, v =>
            {
                work.Announce = v;
                if (v && work.AnnounceVoices.Count == 0) work.AnnounceVoices.Add(Services.Voice.Voices.First(Services.Voice.Voices.WindowsLanguage()));
            }, find: "voice, speech, speak, read aloud, voiceover, text to speech, tts, narrator, siri");
        using (When("annread", on))
            Seg(L, "annread", "What it reads", work.AnnounceRead switch { "app" => "\"Discord sent you a notification.\"", "message" => "The message too, when it's short and previews are on. One-time codes and passwords are never said", _ => "A long title is left out: you hear which app it was" },
                new[] { "App", "App and title", "Message too" }, new[] { "app", "title", "message" }, work.AnnounceRead, v => work.AnnounceRead = v);
        using (When("annmore", on))
            Toggle(L, "annmore", "Calls, timers and reminders", "Also says who's calling, and speaks up for events, a low battery and AI agents", work.AnnounceMore, v => work.AnnounceMore = v, find: "caller, incoming call, alarm, calendar, meeting, focus, announce");
        // a voice for each language it reads. The first is the one it speaks as itself
        foreach (var v in picked)
            using (When("voice:" + v.Language, on))
            {
                var items = Services.Voice.Voices.All.Where(x => x.Language == v.Language).Select(x => (x.Name, x.Key, true, x.About)).ToList();
                if (picked.Count > 1) items.Add(("Don't read " + Services.Voice.Voices.In(v.Language).Name, "", true, ""));
                // its download shows in its own row. A row of its own above this one pushed the list being picked from down
                // the page, and back up once it was done
                bool here = pack == null || pack.Has(v), coming = on && !here && pack.Busy;
                float shown = ux.Anim("voiceget:" + v.Language, coming ? 1 : 0, SpringSpec.Content);
                // said once it's taken a moment: another voice of a language that's here is a small file, and the words
                // only flashed past. Its size is left out too when it would read "0 of 0 MB"
                string size = pack?.Total >= 2_000_000 ? $", {Math.Min(pack.Got, pack.Total) / 1e6:0} of {pack.Total / 1e6:0} MB" : "";
                var row = Choice(L, "voice:" + v.Language, picked.Count > 1 ? Services.Voice.Voices.In(v.Language).Name : "Voice", coming && shown > 0.5f ? "Downloading" + size : v == picked[0] && picked.Count > 1 ? "Also used when a language can't be told" : picked.Count == 1 ? Services.Voice.Voices.In(v.Language).Name + ", " + v.About.ToLowerInvariant() : v.About,
                    items.ToArray(), v.Key, key =>
                    {
                        work.AnnounceVoices = key.Length > 0 ? picked.Select(x => x.Language == v.Language ? key : x.Key).ToList() : picked.Where(x => x != v).Select(x => x.Key).ToList();
                        if (key.Length > 0) app?.HearVoice(key);
                    }, heard: true, find: "voice, language, speaker, " + Services.Voice.Voices.In(v.Language).Name);
                if (coming && shown < 0.02f) ux.Forget("voiceget:bar:" + v.Language);   // from nothing, not back from the last one's full bar
                float got = ux.Anim("voiceget:bar:" + v.Language, coming ? (float)Math.Max(0, pack.Progress) : here ? 1 : 0, SpringSpec.Content);
                if (shown > 0.02f)
                {
                    var bar = new Box(row.X + 20, row.Bottom - 6, row.W - 20 - 216 - 16, 3);
                    canvas.Fill(bar, Col.White.A(0.1f * shown), 1.5f);
                    canvas.Fill(new Box(bar.X, bar.Y, bar.W * Math.Clamp(got, 0, 1), bar.H), Col.Hex(0x0a84ff).A(shown), 1.5f);
                }
            }
        using (When("annvol", on))
            Slider(L, "annvol", "Voice volume", "100% is as loud as the notification sounds", work.AnnounceLevel, 0.5, 1.5, v => $"{v * 100:0}%", v => work.AnnounceLevel = v, 0.05);
        // under the voices, so a list open on one of them stays where it is
        if (on && pack is { Busy: false, Problem.Length: > 0 }) Unlisted(() => Button(L, "voiceget", "The voice isn't here yet", pack.Problem, "Try again", () => { app.GetVoices(true); dirty = true; }));
        var more = Services.Voice.Voices.Languages.Where(l => picked.All(v => v.Language != l.Id)).ToList();
        if (more.Count > 0)
            using (When("annlang", on))
                Choice(L, "annlang", "Read another language", "About 18 MB each. Any other is announced as one it can't read", more.Select(l => (l.Name, l.Id, true, "")).ToArray(), "Add", id =>
                {
                    string key = Services.Voice.Voices.All.First(v => v.Language == id).Key;
                    work.AnnounceVoices = picked.Select(v => v.Key).Append(key).ToList();
                    app?.HearVoice(key);
                }, find: "languages, " + string.Join(", ", more.Select(l => l.Name)));
        using (When("anngame", on))
            Toggle(L, "anngame", "While you play a game", "Off, nothing is read out over a game", work.AnnounceInGames, v => work.AnnounceInGames = v);
        using (When("annhead", on))
            Toggle(L, "annhead", "Only through headphones", "Off, anyone near your speakers can hear it", work.AnnounceOnlyHeadphones, v => work.AnnounceOnlyHeadphones = v);
        // Windows' word for an output is a guess, and a wrong one either stays silent in your ears or reads your
        // messages to the room: which way it's taken is shown, and yours to change
        if (work.AnnounceOnlyHeadphones && HeardNow() is { } output)
            using (When("annkind", on))
                Seg(L, "annkind", "This output is", output.Name, new[] { "Headphones", "Speakers" }, new[] { "headphones", "speakers" }, AudioService.Private(output, work.OutputKinds) ? "headphones" : "speakers",
                    v => { if (v == "headphones" == output.Headphones) work.OutputKinds.Remove(output.Id); else work.OutputKinds[output.Id] = v; });
        if (pack != null)
        {
            var keep = work.Announce ? picked : new List<Services.Voice.VoiceInfo>();
            long spare = pack.Spare(keep);
            using (When("voicerm", spare > 0 && !pack.Busy))
                Button(L, "voicerm", work.Announce ? "Remove unused voices" : "Remove the voices", spare > 0 ? $"Frees {Math.Max(1, spare / 1_000_000)} MB. They come back when you pick them" : work.Announce ? "Every downloaded voice is in use" : "None downloaded", "Remove", () => { app.RemoveVoices(); dirty = true; });
        }
        L.End();
        L.Note("Quiet during calls and while the PC is locked. Its volume follows Sounds, as the chimes do.");
    }

    void GamesSection(Layout L)
    {
        L.Header("Performance strip");
        Toggle(L, "strip", "Performance strip in games", "FPS, CPU, GPU, memory and network in a slim strip while a game is in front. A game set to exclusive fullscreen leaves no room for it: pick borderless in the game's settings",
            work.GameStrip, v => work.GameStrip = v);
        using (When("stripitems", work.GameStrip))
            Chips(L, "stripitems", "In the strip", "With none picked, it shows the time", "frames per second, CPU and GPU use and temperature, graphics memory, memory, disk, network speed, battery",
                new[] { ("fps", "FPS"), ("cpu", "CPU"), ("cputemp", "CPU temp"), ("gpu", "GPU"), ("gputemp", "GPU temp"), ("vram", "GPU memory"), ("ram", "Memory"), ("disk", "Disk"), ("down", "Download"), ("up", "Upload"), ("battery", "Battery"), ("time", "Time") }
                .Select(p => (p.Item1, p.Item2, work.StripItems.Contains(p.Item1), (Action<bool>)(v =>
                {
                    var l = work.StripItems.Where(x => x != p.Item1).ToList();
                    if (v) l.Add(p.Item1);
                    work.StripItems = PerfStrip.Items.Where(l.Contains).ToList();   // always in the strip's own order
                }))).ToArray());
        using (When("stripgraph", work.GameStrip))
            Toggle(L, "stripgraph", "Graphs in the strip", "The last minute of each number, faintly behind it", work.StripGraphs, v => work.StripGraphs = v);
        using (When("stripstack", work.GameStrip))
            Toggle(L, "stripstack", "Show what else is on under the strip", "A song, the timer, or a notification in one line. Off, only the strip shows, and notifications come up as usual",
                work.StripStacked, v => work.StripStacked = v);
        using (When("stripfollow", work.GameStrip))
            Toggle(L, "stripfollow", "Move the strip to the game's screen", "Off, a game on another screen leaves the island as it is. On, the strip goes to the game's screen while you play, and the island comes back after",
                work.StripFollowsGame, v => work.StripFollowsGame = v);
        using (When("stripfull", work.GameStrip))
            Toggle(L, "stripfull", "Show over fullscreen Minecraft", "Minecraft Java and other OpenGL games. On, input delay goes up by 5 to 10 ms on a 120 Hz screen. Off, they cover the strip in fullscreen",
                work.StripOverFullscreen, v => work.StripOverFullscreen = v);
        using (When("stripcap", work.GameStrip && !work.HideFromSharing))
            Toggle(L, "stripcap", "Show the strip in recordings and screenshots", work.HideFromSharing ? "The whole island is hidden from recordings, in Settings -> Behavior" : "For other apps, while you play. Off, they leave the strip out. Isola's own captures never include it",
                work.StripInCaptures, v => work.StripInCaptures = v);
        // Reduce motion turns them off whatever this says: greyed out then, saying so
        using (When("stripanim", work.GameStrip && !work.ReduceMotion))
            Toggle(L, "stripanim", "Smooth transitions over games", work.ReduceMotion ? "Off with Reduce motion, in Settings -> Appearance" : "Off, the island changes in a single frame and long titles hold still while you play. With G-Sync or FreeSync, each frame drawn over a game can make the screen flicker",
                work.AnimateOverGames, v => work.AnimateOverGames = v);
        // (Ink has no glow, and Appearance can turn it off everywhere)
        using (When("gameglow", work.GameStrip && work.Glow && work.Theme != "ink"))
            Toggle(L, "gameglow", "Glow on the strip", work.Theme == "ink" ? "The Ink theme has no glow" : !work.Glow ? "Off with the glow, in Settings -> Appearance" : "The theme's glow along the strip while you play. It holds still, so it adds no frames over the game",
                work.GlowOverGames, v => work.GlowOverGames = v);
        Toggle(L, "gameglass", "Frosted glass over games", "Panels, the window switcher, the glass around windows and Sea glass stay see-through over a game. Off, they turn solid. On, a game can lose some frames, and a G-Sync or FreeSync screen can flicker",
            work.GlassOverGames, v => work.GlassOverGames = v);
        // frames are counted without asking for anything; only a game Windows keeps to itself needs its permission, so the
        // row waits until one has run, and goes once it's given
        if (FrameCounter.GameHidden && (!FrameCounter.AllowedNow || FrameCounter.FromNextSignIn))
            using (When("fps", work.GameStrip && !FrameCounter.AllowedNow))
                Button(L, "fps", "Count frames in every game", !FrameCounter.AllowedNow ? "A game you played runs as an administrator or is guarded, so Windows hides its frames. Allowing it asks once, and applies from your next sign-in" : "Allowed. Sign out and back in to start counting",
                    !FrameCounter.AllowedNow ? "Allow" : "Allowed", () => { if (!FrameCounter.AllowedNow) FrameCounter.AllowAsync().ContinueWith(_ => Ui.Post(() => dirty = true)); });
        using (When("hkstrip", work.GameStrip))
            KeyRow(L, "hkstrip", "Show or hide the strip", "Works while you play too", work.StripHotkey, v => work.StripHotkey = v);
        L.End();
    }

    void SoundsSection(Layout L)
    {
        L.Header("Chimes and ringtone");
        Toggle(L, "snd", "Island sounds", "Its own chimes and ringtone; Windows' chime is off while the island shows notifications", work.Sounds, v => work.Sounds = v);
        bool voiced = work.Announce && work.Notifications;   // the voice goes by these too, chimes or not
        using (When("sndvol", work.Sounds || voiced))
            Slider(L, "sndvol", "Sound volume", "100% is the level they were tuned at; Windows' volume applies too", work.SoundLevel, 0.5, 1.5, v => $"{v * 100:0}%", v => work.SoundLevel = v, 0.05);
        using (When("tone:n", work.Sounds))
            Tone(L, "tone:n", "Notifications", Sounds.Notification, work.NotificationSound, work.NotificationTone, v => work.NotificationSound = v, v => work.NotificationTone = v);
        using (When("tone:c", work.Sounds && work.Calls))
            Tone(L, "tone:c", "Calls", Sounds.Call, work.CallRingtone, work.Ringtone, v => work.CallRingtone = v, v => work.Ringtone = v);
        using (When("tone:t", work.Sounds && work.Timer))
            Tone(L, "tone:t", "Timer ending", Sounds.Timer, work.TimerSound, work.TimerTone, v => work.TimerSound = v, v => work.TimerTone = v);
        using (When("tone:d", work.Sounds))
            Tone(L, "tone:d", "Devices connecting", Sounds.Connect, true, work.DeviceTone, v => { if (!v) work.DeviceTone = "off"; }, v => work.DeviceTone = v);
        using (When("tone:g", work.Sounds))
            Tone(L, "tone:g", "Charger plugged in", Sounds.Charge, true, work.ChargeTone, v => { if (!v) work.ChargeTone = "off"; }, v => work.ChargeTone = v);
        using (When("tone:l", work.Sounds))
            Tone(L, "tone:l", "Low battery", Sounds.Low, true, work.LowTone, v => { if (!v) work.LowTone = "off"; }, v => work.LowTone = v);
        using (When("tone:i", work.Sounds))
            Tone(L, "tone:i", "Notices", Sounds.Notice, work.NoticeSound, work.NoticeTone, v => work.NoticeSound = v, v => work.NoticeTone = v);
        L.End();
        L.Header("While media plays");
        using (When("focussnd", work.Sounds || voiced))
            Seg(L, "focussnd", "Sounds while media plays", (work.Sounds ? "For notifications, calls and notices. While you play a game, its sounds are always off" : voiced ? "For the voice that announces notifications" : "Island sounds are off"),
            new[] { "Full", "Quieter", "Muted" }, new[] { "full", "quiet", "mute" }, work.SoundsWhilePlaying, v => work.SoundsWhilePlaying = v);
        // muted while media plays: no sound to make room for
        using (When("focusduck", (work.Sounds || voiced) && work.SoundsWhilePlaying != "mute"))
            Toggle(L, "focusduck", "Lower the media for sounds", !work.Sounds && !voiced ? "Island sounds are off" : work.SoundsWhilePlaying == "mute" ? "Sounds are muted while media plays" : "The playing app dips while a chime, a ringtone or the voice plays, then comes back up",
            work.DuckMedia, v => work.DuckMedia = v);
        L.End();
        L.Note("Picking a sound plays it; pick it again to hear it again.");
        Unlisted(() => Button(L, "preview", "Preview popups", "Shows one of each kind the island can show, in turn, with its sound", "Preview", () => app.PreviewPopups()));
    }

    void CaptureSection(Layout L)
    {
        L.Header("Shortcuts");
        KeyRow(L, "hkcap", "Capture", "Opens on a screenshot; Tab moves to video, GIF, text and color", work.CaptureHotkey, v => work.CaptureHotkey = v);
        KeyRow(L, "hkrec", "Record the screen", "Pick an area, then the same key stops it", work.RecordHotkey, v => work.RecordHotkey = v);
        KeyRow(L, "hktext", "Copy text from the screen", "Works on pictures and videos too, offline", work.TextHotkey, v => work.TextHotkey = v);
        KeyRow(L, "hkcolor", "Pick a color", "Its hex code is copied", work.ColorHotkey, v => work.ColorHotkey = v);
        L.End();
        L.Header("Screenshots and recordings");
        Toggle(L, "savecap", "Save screenshots", "Besides copying them, keep each one as a picture file", work.SaveScreenshots, v => work.SaveScreenshots = v);
        using (When("shotfolder", work.SaveScreenshots))
            PathRow(L, "shotfolder", "Screenshots folder", Services.CaptureFiles.Screenshots(work), Services.CaptureFiles.DefaultFor(Services.KnownFolders.Pictures), "Save screenshots to", v => work.ScreenshotFolder = v, "save location path pictures");
        PathRow(L, "recfolder", "Recordings folder", Services.CaptureFiles.Recordings(work), Services.CaptureFiles.DefaultFor(Services.KnownFolders.Videos), "Save recordings to", v => work.RecordingFolder = v, "save location path videos gif");
        Toggle(L, "recpointer", "Show the pointer in recordings", null, work.RecordPointer, v => work.RecordPointer = v);
        Toggle(L, "recsound", "Record the computer's sound", "In videos, every app's sound but Isola's own. GIFs have none",
            work.RecordSound, v => work.RecordSound = v);
        // two choices, not FFmpeg's dozens: how good against how big, and how smooth
        Choice(L, "recq", "Recording quality", work.RecordQuality switch
            {
                "smaller" => "Smaller files; fine text can blur",
                "best" => "Sharpest, about twice the size",
                _ => "Sharp text at a modest size",
            },
            new[] { ("Smaller", "smaller", true, ""), ("Balanced", "balanced", true, ""), ("Best", "best", true, "") },
            work.RecordQuality, v => work.RecordQuality = v);
        Choice(L, "recfps", "Frame rate", work.RecordFps >= 60 ? "Smooth motion, for games; bigger files" : "Plenty for apps and the desktop",
            new[] { ("30 fps", "30", true, ""), ("60 fps", "60", true, "") },
            work.RecordFps >= 60 ? "60" : "30", v => work.RecordFps = v == "60" ? 60 : 30);
        // switched on, it plays the shutter: what it does, heard rather than described
        Toggle(L, "capsound", "Capture sounds", "A shutter, a tone as a recording starts and stops", work.CaptureSounds,
            v => { work.CaptureSounds = v; if (v) app.PreviewSound(Sounds.Capture, Sounds.Shutter); });
        // recording needs Isola's own FFmpeg: whether it's here, and a button that gets it
        if (svc.Tools is { } tools)
        {
            var ff = Services.DownloadTools.All.First(t => t.Id == "ffmpeg");
            bool fetchingIt = tools.Busy && tools.Fetching == ff.Name;
            if (tools.Has(ff) && !fetchingIt)
                Unlisted(() => LabeledRow(L, "capff", "FFmpeg", $"Version {tools.VersionOf("ffmpeg") ?? "?"}, Isola's own copy, used for video and GIF recordings", 20, 52));
            else
            {
                Button(L, "capff", "FFmpeg", tools.Busy ? tools.Status : "Needed for video and GIF recordings: a one-time download of about 100 MB", "Download",
                    () => { _ = tools.EnsureAsync("ffmpeg"); dirty = true; }, tools.Busy);
                if (tools.Busy && tools.Progress >= 0)
                {
                    var bar = new Box(L.X + 4, L.Y - 6, L.W - 8, 3);
                    canvas.Fill(bar, Col.White.A(0.08f), 1.5f);
                    canvas.Fill(new Box(bar.X, bar.Y, bar.W * (float)tools.Progress, bar.H), Col.Hex(0x0a84ff), 1.5f);
                    L.Y += 4;
                }
            }
        }
        L.End();
        L.Note("Text is read on this PC by Windows, nothing is sent anywhere. Recording uses the graphics card's encoder when it has one, with Isola's own FFmpeg. The island stays out of every capture.");
    }

    void Widgets(Layout L)
    {
        L.Header("Tabs on the island");
        TabsList(L);
        L.Header("Weather");
        Toggle(L, "wx", "Weather", null, work.Weather, v => work.Weather = v);
        // without Home Assistant there's one source: its rows wait, saying so, and the city's says plainly what it's for
        // (unless Home Assistant is the one chosen: that has to stay changeable)
        bool haWx = HaConfigured(work) || work.WeatherSource == "homeassistant";
        using (When("wxsrc", work.Weather && haWx))
            Seg(L, "wxsrc", "Source", haWx ? "Auto uses your Home Assistant weather when it's reachable" : "Home Assistant isn't set up, so it's Open-Meteo", new[] { "Auto", "Home Assistant", "Open-Meteo" }, new[] { "auto", "homeassistant", "openmeteo" }, work.WeatherSource, v => work.WeatherSource = v);
        using (When("city", work.Weather && work.WeatherSource != "homeassistant"))
            Text(L, "city", "City", haWx && work.WeatherSource == "auto" ? "Used when Home Assistant isn't reachable" : "The forecast is from Open-Meteo", work.City, v => work.City = v, "e.g. New York");
        using (When("wxent", work.Weather && haWx && work.WeatherSource != "openmeteo"))
            Text(L, "wxent", "Weather entity (Home Assistant)", "Leave empty for the first weather.* entity", work.WeatherEntity, v => work.WeatherEntity = v, "weather.home");
        using (When("f", work.Weather))
            Toggle(L, "f", "Fahrenheit", null, work.Fahrenheit, v => work.Fahrenheit = v);
        L.Header("Calendar");
        Toggle(L, "cal", "Calendar", "Your week in the island, and a notice before each meeting with Join", work.Calendar, v => work.Calendar = v);
        using (When("callinks", work.Calendar))
            Text(L, "callinks", "Calendar links", "Your calendar's iCal address. Add more than one with spaces between", string.Join(" ", work.CalendarLinks),
                v => work.CalendarLinks = CalendarService.Split(v), "https://\u2026/basic.ics", secret: true);
        using (When("callead", work.Calendar))
            Seg(L, "callead", "Remind me", "Before a meeting starts", new[] { "Off", "1 min", "5 min", "10 min", "15 min" }, new[] { "0", "1", "5", "10", "15" },
                work.CalendarLead.ToString(System.Globalization.CultureInfo.InvariantCulture), v => work.CalendarLead = int.Parse(v, System.Globalization.CultureInfo.InvariantCulture));
        L.End();
        if (work.Calendar)
        {
            var cal = svc.Calendar;
            string state = cal == null || work.CalendarLinks.Count == 0 ? "" : cal.Loading ? "Reading your calendar\u2026" : cal.Status is { Length: > 0 } st ? st
                : cal.Updated != null ? $"{cal.Events.Count} event{(cal.Events.Count == 1 ? "" : "s")} this week" : "";
            L.Note("Google Calendar: Settings -> your calendar -> Secret address in iCal format. Outlook: Settings -> Calendar -> Shared calendars -> Publish a calendar, then the ICS link."
                + (state.Length > 0 ? " " + state + "." : ""));
        }
        L.Header("Tools");
        Toggle(L, "notes", "Reminders", "To-dos, and a reminder when one has a time: \"call Sam at 5\"", work.Notes, v => work.Notes = v);
        Toggle(L, "shelf", "File shelf", "Drop files on the island to park them", work.Shelf, v => work.Shelf = v);
        Toggle(L, "timer", "Timer", "A countdown of any length; also \"timer 10m\" in search. Its sound is under Sounds", work.Timer, v => work.Timer = v);
        // greyed out while Windows keeps apps from the camera: a switch that can't work isn't offered
        string camBlocked = CameraPrivacy.Blocked(Ui.Clock.Now);
        using (When("mirror", camBlocked == null))
            Toggle(L, "mirror", "Mirror", camBlocked != null ? camBlocked + ": Settings -> Privacy & security -> Camera"
                : "Your camera in a tab, to check yourself before a call. On only while the tab is open", work.Mirror && camBlocked == null, v => work.Mirror = v);
        Toggle(L, "miclevel", "Microphone level", "Live, under its volume in the Sound tab. Isola listens only while that tab is open", work.MicLevel, v => work.MicLevel = v, find: "mic, input, meter");
        L.End();
    }

    void WindowsSection(Layout L)
    {
        L.Header("Arranging windows");
        Toggle(L, "arrange", "Arrange windows with Isola", work.Arrange ? "In place of Windows' own snapping, which comes back when you turn this off" : "Windows stick together as you drag them, and go to sides and ready-made layouts",
            work.Arrange, v => work.Arrange = v, find: "snap, snapping, tiling, layout");
        if (work.Arrange && Isola.Arrange.Slick.On) L.Note("The Slick Window Arrangement mod in Windhawk is on, so dragging is left to it. Turn the mod off to drag with Isola");
        using (When("arrdist", work.Arrange))
            Slider(L, "arrdist", "Windows stick from", work.ArrangeDistance == 0 ? "They don't stick" : null, work.ArrangeDistance, 0, 60, v => v < 1 ? "Off" : $"{v:0} px", v => work.ArrangeDistance = (int)v, 5);
        using (When("arrgap", work.Arrange))
            Slider(L, "arrgap", "Gap between windows", null, work.ArrangeGap, 0, 32, v => v < 1 ? "None" : $"{v:0} px", v => work.ArrangeGap = (int)v, 2);
        using (When("arrglass", work.Arrange))
            Toggle(L, "arrglass", "Glass between windows", work.ReduceMotion ? "Windows near each other get an outline, and joined ones share it. Reduce motion keeps it still" : "Windows near each other melt together, and joined ones share an outline", work.ArrangeGlass, v => work.ArrangeGlass = v);
        using (When("arrmatch", work.Arrange && work.ArrangeGlass))
            Toggle(L, "arrmatch", "Match the window it joins", "Let go with the glass joined, a window takes the other's height or width", work.ArrangeMatch, v => work.ArrangeMatch = v);
        using (When("arrslide", work.Arrange && !work.ReduceMotion))
            Toggle(L, "arrslide", "Throw windows", work.ReduceMotion ? "Off with Reduce motion, in Settings -> Appearance" : "Let go in motion, a window slides on and sticks to what it meets", work.ArrangeSlide, v => work.ArrangeSlide = v);
        using (When("arredges", work.Arrange))
            Toggle(L, "arredges", "Sides and layouts", "Drag to a side for half the screen, to a corner for a quarter, to the top middle for layouts", work.ArrangeEdges, v => work.ArrangeEdges = v);
        using (When("arrkeys", work.Arrange))
            Toggle(L, "arrkeys", "Win and the arrow keys", "In place of Windows' own. The same arrow again: the next screen, or other widths", work.ArrangeKeys, v => work.ArrangeKeys = v);
        using (When("arrassist", work.Arrange && (work.ArrangeEdges || work.ArrangeKeys)))
            Toggle(L, "arrassist", "Suggest a window to put beside it", "After a window goes to a side or a layout, pick another for the space that's left", work.ArrangeAssist, v => work.ArrangeAssist = v, find: "snap assist, snapping, offer, fill, window switcher, next to it");
        using (When("arrfree", work.Arrange))
            Seg(L, "arrfree", "Move freely with", "Held while dragging, nothing sticks. With Shift, joined windows move together", new[] { "Ctrl", "Alt" }, new[] { "ctrl", "alt" }, work.ArrangeFree, v => work.ArrangeFree = v);
        L.Header("Isola's window switcher");
        Toggle(L, "alttab", "Isola's window switcher", work.AltTab ? "On Alt+Tab, in place of Windows' own. Hold Alt and type to find a window" : "A different Alt+Tab, made by Isola, in place of Windows' own", work.AltTab, v => work.AltTab = v);
        using (When("alttabon", work.AltTab))
            Seg(L, "alttabon", "Opens on", "Alt+Tab and Win+Alt+Tab both open there", new[] { "Pointer's screen", "Main screen" }, new[] { "pointer", "main" }, work.AltTabScreen, v => work.AltTabScreen = v);
        using (When("alttabwin", work.AltTab))
            Seg(L, "alttabwin", "Alt+Tab shows", work.AltTabWindows == "screen" ? "Win+Alt+Tab shows them all" : "Win+Alt+Tab shows only the pointer's screen", new[] { "All windows", "Pointer's screen" }, new[] { "all", "screen" }, work.AltTabWindows, v => work.AltTabWindows = v);
        using (When("alttabstay", work.AltTab))
            Toggle(L, "alttabstay", "Alt+Tab stays open", work.AltTabStays ? "Enter or a click picks a window. Ctrl+Alt+Tab goes to it when you let go" : "Off: it goes to the window when you let go, and Ctrl+Alt+Tab stays open", work.AltTabStays, v => work.AltTabStays = v);
        using (When("alttabapp", work.AltTab))
            Toggle(L, "alttabapp", "Alt+` for one app", "Goes through the windows of the app you're in, with the key over Tab", work.AltTabSameApp, v => work.AltTabSameApp = v);
        L.End();
    }

    void Keys(Layout L)
    {
        L.Header("Search");
        // the launcher itself, apart from where its files come from: turning file search off used to take the whole
        // launcher (and its shortcut) with it
        Toggle(L, "search", "Launcher", "Apps, files, commands and math, from a keyboard shortcut", work.Search, v => work.Search = v);
        using (When("files", work.Search))
            Toggle(L, "files", "Files and folders", !work.SearchFiles ? "Off: apps only"
                : "Your Desktop, Documents, Downloads, Pictures, Music, Videos and OneDrive, indexed by Isola",
                work.SearchFiles, v => work.SearchFiles = v);
        using (When("learn", work.Search))
            Toggle(L, "learn", "Learn from what you open", "What you pick comes first the next time you type the same. Kept on this PC, encrypted",
                work.SearchLearn, v => work.SearchLearn = v);
        if (svc.Search?.Memory is { } mem)
            using (When("forget", work.Search && (mem.Count > 0 || forgotAt > 0)))
                Button(L, "forget", "What search has learned",
                    mem.Count > 0 ? $"{mem.Count} {(mem.Count == 1 ? "app or file" : "apps and files")} you've opened" : "Nothing yet",
                    mem.Count > 0 || forgotAt == 0 ? "Forget" : "Forgotten", () =>
                    {
                        if (mem.Count == 0) return;
                        Ask("Forget what search has learned?", "The launcher goes back to ranking by name alone, and starts learning again from what you open next. This can't be undone.",
                            "Forget", () => { mem.Forget(); forgotAt = Ui.Clock.Now; dirty = true; Log.I("search", "search memory forgotten"); });
                    });
        using (When("results", work.Search))
            Slider(L, "results", "Results to show", null, work.SearchResults, 3, 12, v => $"{v:0}", v => work.SearchResults = (int)v, 1);
        using (When("webans", work.Search))
            Toggle(L, "webans", "Web suggestions and answers", "Suggestions as you type, and definitions, translations and Wikipedia right in search. What you type is sent to Google, the dictionary and Wikipedia; file paths never are",
            work.WebAnswers, v => work.WebAnswers = v);
        L.Header("Shortcuts");
        KeyRow(L, "hks", "Open the launcher", "From anywhere, unless a game or video is fullscreen", work.SearchHotkey, v => work.SearchHotkey = v);
        KeyRow(L, "hkopen", "Open the island", "To use it from the keyboard, unless a game or video is fullscreen", work.IslandHotkey, v => work.IslandHotkey = v);
        KeyRow(L, "hkt", "Show / hide the island", "Unless a game or video is fullscreen", work.ToggleHotkey, v => work.ToggleHotkey = v);
        KeyRow(L, "hkmute", "Mute the microphone", "In every app at once, in games too", work.MuteHotkey, v => work.MuteHotkey = v);
        L.End();
    }

    /// <summary>
    /// The panel, the island's tab and what's saved, told apart: the first two are two ways into one history, which is
    /// there while either is. Emoji are part of the panel, on and off with it.
    /// </summary>
    void ClipboardSection(Layout L)
    {
        L.Header("Isola's clipboard panel");
        Toggle(L, "clippanel", "Isola's clipboard panel", work.ClipboardPanel ? "Isola's own list of what you copied, with emoji and symbols, over the app you're in" : "Off, and its emoji too. Windows' own still open with Win+V and Win+.",
            work.ClipboardPanel, v => SetClipboard(c => c.ClipboardPanel = v), asks: true);
        using (When("clipwinv", work.ClipboardPanel))
            Toggle(L, "clipwinv", "Open Isola's panel with Win+V", "In place of Windows' clipboard history", work.ClipboardWinV, v => work.ClipboardWinV = v);
        // the shortcut stays as it was chosen, dimmed while Win+V does its job
        using (When("hkclip", work.ClipboardPanel && !work.ClipboardWinV))
            KeyRow(L, "hkclip", "Clipboard shortcut", work.ClipboardPanel && work.ClipboardWinV ? "Win+V is used instead" : "Opens Isola's panel on what you copied", work.ClipboardHotkey, v => work.ClipboardHotkey = v);
        using (When("emojidot", work.ClipboardPanel))
            Toggle(L, "emojidot", "Open Isola's emoji with Win+.", "In place of Windows' emoji picker", work.EmojiWinDot, v => work.EmojiWinDot = v);
        using (When("hkemoji", work.ClipboardPanel && !work.EmojiWinDot))
            KeyRow(L, "hkemoji", "Emoji shortcut", work.ClipboardPanel && work.EmojiWinDot ? "Win+. is used instead" : "Opens Isola's panel on emoji and symbols", work.EmojiHotkey, v => work.EmojiHotkey = v);
        using (When("clipat", work.ClipboardPanel))
            Seg(L, "clipat", "Panel opens at", work.ClipboardAt == "pointer" ? "Wherever the mouse pointer is" : "In the corner of the screen when you aren't typing anywhere", new[] { "Text cursor", "Pointer" }, new[] { "caret", "pointer" }, work.ClipboardAt, v => work.ClipboardAt = v);
        L.Header("Clipboard tab");
        Toggle(L, "clip", "Clipboard tab in the island", "The same history as a tab when you open the island", work.ClipboardTab,
            v => SetClipboard(c => { c.Clipboard = v; if (v) c.HiddenTabs.Remove("clipboard"); }), asks: true);
        L.Header("Private items");
        using (When("blur", work.ClipboardOn || work.Shelf))
            Toggle(L, "blur", "Blur passwords and keys", work.BlurSensitive ? "In the clipboard panel, its tab and the shelf. Rest the pointer on one for a second to see it" : "Off: what you copied can be read by anyone who sees your screen",
                work.BlurSensitive, v => work.BlurSensitive = v, "Copied text that looks like a password, an access token or key, a card number or a recovery phrase is drawn out of focus, and again as soon as the pointer leaves it. Isola tells them by their shape, on this PC, so now and then it blurs something harmless or misses one. Pictures aren't checked.", find: "sensitive, private, hide, hidden, secret, token, credit card, api key, censor, privacy");
        L.Header("Saved history");
        using (When("clipkeep", work.ClipboardOn))
            Toggle(L, "clipkeep", "Save the clipboard history", !work.ClipboardOn ? "Nothing you copy is listed while the clipboard panel and tab are both off"
                : work.ClipboardKeep ? "Encrypted on this PC, and back after a restart" : "Off: it's only in memory, and gone after a restart. Pinned items stay",
                work.ClipboardKeep, v => SetClipboard(c => c.ClipboardKeep = v), "Text and pictures you copy are saved as you copy them, readable only from your Windows account, and what you delete from the history is deleted from the disk too. What an app marks as private, as password managers do, is never saved. Something private copied from an app that doesn't mark it would be.", asks: true);
        using (When("clipdays", work.ClipboardOn && work.ClipboardKeep))
            Choice(L, "clipdays", "Delete saved items after", work.ClipboardKeepDays == 0 ? "They stay until newer ones take their place" : "Counted from when you last copied them. Pinned items stay",
                new[] { ("1 day", "1", true, ""), ("7 days", "7", true, ""), ("14 days", "14", true, ""), ("30 days", "30", true, ""), ("Never", "0", true, "") },
                work.ClipboardKeepDays.ToString(), v => work.ClipboardKeepDays = int.Parse(v));
        L.End();
    }

    /// <summary>One of the clipboard's switches, asked about first when it would delete what's saved on this PC.</summary>
    void SetClipboard(Action<Config> set)
    {
        void Do() { set(work); Changed(); }
        var then = work.Clone(); set(then);
        int n = work.ClipboardSaves && !then.ClipboardSaves ? svc.Clipboard?.Items.Count(ClipKept.Keeps) ?? 0 : 0;
        if (n == 0) { Do(); return; }
        string items = n == 1 ? "The copied item saved on this PC will be" : $"The {n} copied items saved on this PC will be";
        Ask("Delete the saved clipboard history?", (then.ClipboardOn ? "" : "With the clipboard panel and tab both off, what you copy isn't listed or saved. ") + items + " deleted, and this can't be undone. Pinned items stay.",
            then.ClipboardOn ? "Delete" : "Turn off", Do);
    }

    void HomeAssistantSection(Layout L)
    {
        var ha = svc.Ha;
        L.Header("Connection");
        Text(L, "haurl", "Home Assistant URL", HomeAssistant.InsecureRemote(work.HaBaseUrl) ? "Not encrypted: use an https:// address when connecting over the internet" : null, work.HaBaseUrl, v => work.HaBaseUrl = v.TrimEnd('/'), "http://homeassistant.local:8123", false, 340,
            help: "The address you open Home Assistant at, such as http://homeassistant.local:8123. A remote address (Home Assistant Cloud or your own domain) works too, and keeps working when you're away from home.");
        Text(L, "hatok", "Access token", "A long-lived token from your Home Assistant profile", work.HaToken, v => work.HaToken = v, "Paste token", true, 340,
            help: "In Home Assistant, open your profile (your name at the bottom left), then the Security tab. Under Long-lived access tokens, press Create token, name it Isola, and copy it. Home Assistant shows it only once, so paste it here right away. The token stays on this computer.");
        Button(L, "hatest", "Test connection", testResult.Length > 0 ? testResult : ha?.StatusText, "Test", () => { testResult = "Testing…"; testAt = Ui.Clock.Now; Test(); }, testResult == "Testing…" || Spinning(testAt));
        if (ha == null) return;
        L.Header($"On the island ({work.HaEntities.Count})");
        HaChosen(L, ha);
        L.Header("Add entities");
        HaPicker(L, ha);
    }

    // ---- lists you put in order: the entities on the island, the island's tabs ----
    // A row is moved by the grip at its right end, held and dragged with a mouse or a finger: the others step aside
    // for it, it can't leave the list, and let go it springs into the slot it's over. (It was an up and a down
    // button on every row, a click per place.)
    sealed class GripList
    {
        public readonly string Prefix;   // the ids' start: "ha" gives harow:, hagrip:, halift
        public string Drag;              // the row being dragged
        public float DragY, Grab;        // the pointer's height on the page, and where in its row it took hold
        public float Top;                // the list's top this frame
        public GripList(string prefix) => Prefix = prefix;
    }
    readonly GripList haList = new("ha"), tabList = new("tab");
    string haFlash; double haFlashAt;   // a row just added, lit for a moment
    internal const float HaRowH = 52, HaGap = 3;

    /// <summary>The rows of a grip list, each drawn by <paramref name="row"/> (its id, box and how lifted it is).</summary>
    void GripRows(Layout L, GripList g, List<string> ids, Action<string, Box, float> row)
    {
        L.End();
        float step = HaRowH + HaGap, top = g.Top = L.Y;
        int n = ids.Count, from = g.Drag == null ? -1 : ids.IndexOf(g.Drag);
        if (from < 0) g.Drag = null;
        float dragOff = g.Drag == null ? 0 : DragOffset(g, n);
        int to = g.Drag == null ? -1 : Math.Clamp((int)MathF.Round(dragOff / step), 0, n - 1);
        for (int i = 0; i < n; i++)
        {
            string id = ids[i];
            if (id == g.Drag) continue;
            // the rows between where the dragged one was and where it would land move one slot toward its old place
            int slot = i;
            if (from >= 0) { if (from < i && i <= to) slot = i - 1; else if (to <= i && i < from) slot = i + 1; }
            float y = top + ux.Anim(g.Prefix + "row:" + id, slot * step, SpringSpec.Snappy);
            row(id, new Box(L.X, y, L.W, HaRowH), 0);
        }
        // the dragged row last, above the others: lifted, with a shadow, on a lighter surface
        if (g.Drag != null)
        {
            float lift = ux.Anim(g.Prefix + "lift", 1, SpringSpec.Snappy);
            row(g.Drag, new Box(L.X, top + dragOff, L.W, HaRowH), lift);
        }
        else ux.Anim(g.Prefix + "lift", 0, SpringSpec.Snappy);
        L.Y = top + n * step + 14 - HaGap;
    }

    /// <summary>How far below the list's top the dragged row is: under the pointer, but never out of the list.</summary>
    static float DragOffset(GripList g, int n) => Math.Clamp(g.DragY - g.Grab - g.Top, 0, (n - 1) * (HaRowH + HaGap));

    /// <summary>A row's surface, lifted while it's dragged (slightly larger, a shadow, lighter).</summary>
    Box GripSurface(Box b, float lift, float alpha = 1)
    {
        var rb = b.Scale(1 + 0.015f * lift);
        if (lift > 0.01f) canvas.DropShadow(16, Col.Black.A(0.5f * lift), 8 * lift, () => canvas.Fill(rb, Col.Black, 8));
        canvas.Fill(rb, Col.White.A((0.055f + 0.06f * lift) * alpha), 8);
        if (lift > 0.01f) canvas.Stroke(rb, Col.White.A(0.1f * lift), 8, 1);
        return rb;
    }

    /// <summary>The grip at a row's right end: a 48-wide hold along the row's height, six dots drawn.</summary>
    void Grip(GripList g, List<string> ids, string id, Box rb, float rowTop, float lift)
    {
        var grip = new Box(rb.Right - 48, rb.Y, 48, rb.H);
        string gid = g.Prefix + "grip:" + id;
        var z = ux.Add(gid, grip, null, 8, CursorKind.Hand);
        z.Drag = (x, y, fin) => GripDragTo(g, ids, id, y, fin, rowTop);
        z.Look = Box.Centered(grip.CX, grip.CY, 30, 36);
        z.Tooltip = g.Drag != null ? null : ux.Focused == gid ? "Ctrl+Up and Ctrl+Down move it" : "Drag to reorder";
        z.Nudge = by =>
        {
            int from = ids.IndexOf(id), to = from + by;
            if (from < 0 || to < 0 || to >= ids.Count) return;
            ids.RemoveAt(from); ids.Insert(to, id); Changed();
        };
        float hv = Math.Max(ux.HoverT(gid), lift);
        if (hv > 0.01f) canvas.Fill(Box.Centered(grip.CX, grip.CY, 30, 36), Col.White.A(0.07f * hv), 8);
        for (int r = 0; r < 3; r++)
            for (int col = 0; col < 2; col++)
                canvas.Circle(grip.CX - 3.5f + 7 * col, grip.CY - 7 + 7 * r, 1.7f, Col.White.A(0.4f + 0.45f * hv));
    }

    void GripDragTo(GripList g, List<string> ids, string id, float y, bool fin, float rowTop)
    {
        if (!ids.Contains(id)) { g.Drag = null; return; }
        if (g.Drag != id) { g.Drag = id; g.Grab = y - rowTop; helpOpen = null; choiceOpen = null; }
        g.DragY = y;
        // held near the window's top or bottom edge, the page scrolls to bring the rest of the list in
        if (y < 40) scrollTarget = Math.Max(0, scrollTarget - 14);
        else if (y > pageH - 40) scrollTarget = Math.Min(Math.Max(0, contentH - pageH), scrollTarget + 14);
        if (fin)
        {
            int n = ids.Count, from = ids.IndexOf(id);
            float off = DragOffset(g, n);
            int to = Math.Clamp((int)MathF.Round(off / (HaRowH + HaGap)), 0, n - 1);
            // it springs from where it was let go into its slot
            ux.Snap(g.Prefix + "row:" + id, off);
            g.Drag = null;
            if (to != from) { ids.RemoveAt(from); ids.Insert(to, id); Changed(); }
        }
        dirty = true;
    }

    void HaChosen(Layout L, HomeAssistant ha)
    {
        var ids = work.HaEntities;
        if (ids.Count == 0)
        {
            L.Note("Nothing on the island yet. Pick entities below: they show up here, and you can drag them into the order you like.");
            L.Y += 8;
            haList.Drag = null;
            return;
        }
        bool live = !OffScreen;
        GripRows(L, haList, ids, (id, b, lift) =>
        {
            if (live && lift < 0.01f) ux.Dust.Row("ha:" + id, b, new Box(0, 0, 10_000, pageH), () => HaChosenRow(ha, id, b, lift), "ha", b.Y - haList.Top, HaRowH + HaGap); else HaChosenRow(ha, id, b, lift);
        });
        L.Y += live ? ux.Dust.Under("ha", ids.Count * (HaRowH + HaGap)) : 0;   // what's under the list follows it up
    }

    void HaChosenRow(HomeAssistant ha, string id, Box b, float lift)
    {
        ha.Entities.TryGetValue(id, out var e);
        e ??= ha.All.FirstOrDefault(x => x.Id == id) ?? new HaEntity { Id = id, Name = id, State = "missing" };
        var rb = GripSurface(b, lift);
        if (id == haFlash)
        {
            float k = 1 - (float)Math.Clamp((Ui.Clock.Now - haFlashAt) / 1.4, 0, 1);
            if (k > 0) { canvas.Fill(rb, Col.Hex(0x0a84ff).A(0.2f * k), 8); dirty = true; } else haFlash = null;
        }
        // the kind's icon, the name over the id, the state, then remove and the grip at the far right
        canvas.Circle(rb.X + 34, rb.CY, 15, Col.White.A(0.08f));
        canvas.Icon(Isola.Island.HaText.Glyph(e), rb.X + 34, rb.CY, 13, Col.White.A(0.85f));
        float textW = rb.W - 58 - 250;
        canvas.Text(e.Name, new Box(rb.X + 58, rb.Y + 8, textW, 19), 13.5f, Col.White.A(0.95f), FontWeight.Medium);
        canvas.Text(id, new Box(rb.X + 58, rb.Y + 27, textW, 16), 11, Col.White.A(0.42f));
        canvas.Text(Isola.Island.HaText.State(e, false, DateTime.Now), new Box(rb.Right - 250, rb.Y, 150, rb.H), 11.5f, Col.White.A(0.5f), FontWeight.Medium, HAlign.Right);
        if (lift < 0.01f) ux.IconButton("harm:" + id, rb.Right - 74, rb.CY, 28, Glyph.Close, () => { ux.Dust.Blow("ha:" + id); work.HaEntities.Remove(id); Changed(); }, null, 10, fg: Col.White.A(0.7f), tooltip: "Remove from the island");
        Grip(haList, work.HaEntities, id, rb, b.Y, lift);
    }

    // ---- the island's tabs: their order, and which are shown ----
    // Every tab, in your order, each with a round check: cleared, the row greys and the tab leaves the island. A tab
    // that isn't ready (its feature off, or not set up) says why on its row, and stays off the island whatever its
    // check says (IslandTabs.Unready).
    void TabsList(Layout L)
    {
        // the whole order kept, so a tab added in an update finds its default place, and dragging has every row
        var order = IslandTabs.Ordered(work.TabOrder);
        if (!order.SequenceEqual(work.TabOrder)) { work.TabOrder.Clear(); work.TabOrder.AddRange(order); }
        GripRows(L, tabList, work.TabOrder, TabRow);
    }

    void TabRow(string id, Box b, float lift)
    {
        var tab = IslandTabs.Get(id);
        bool shown = !work.HiddenTabs.Contains(id);
        float on = ux.Anim("tabon:" + id, shown ? 1 : 0, SpringSpec.Snappy);
        bool haSet = HaConfigured(work);
        string why = IslandTabs.Unready(id, work, haSet, haSet && svc.Ha?.Usable == true, svc.Bluetooth?.Missing == true);
        Indexed("tab:" + id, tab.Label, "A tab on the island", b);
        var rb = GripSurface(b, lift, 0.55f + 0.45f * on);
        // the round check: the whole row up to the grip turns it on and off
        var hit = new Box(rb.X, rb.Y, rb.W - 52, rb.H);
        string cid = "tabcheck:" + id;
        if (lift < 0.01f) ux.Add(cid, hit, () => { void Set(Config c) { if (shown) c.HiddenTabs.Add(id); else c.HiddenTabs.Remove(id); } if (id == "clipboard") SetClipboard(Set); else { Set(work); Changed(); } }, 8, CursorKind.Hand).Tooltip = shown ? "Hide from the island" : "Show on the island";
        float hv = ux.HoverT(cid);
        if (hv > 0.01f && lift < 0.01f) canvas.Fill(rb, Col.White.A(0.03f * hv), 8);   // the whole row lights, grip included: no seam where the check's hold ends
        var box = Box.Centered(rb.X + 30, rb.CY, 20, 20);
        canvas.Stroke(box, Col.White.A((0.45f + 0.2f * hv) * (1 - on)), 10, 1.5f);
        canvas.Fill(box.Scale(on), Col.Hex(0x0a84ff), 10);
        // the mark draws itself a beat after the circle fills, and unwinds when cleared
        float tick = ux.Anim("tabtick:" + id, shown ? 1 : 0, SpringSpec.Content);
        canvas.DrawnCheck(box.CX, box.CY, 15, (tick - 0.2f) / 0.8f, Col.White, 2.2f);
        // the tab's icon and name, greyed when it's hidden
        float a = 0.4f + 0.55f * on;
        canvas.Icon(tab.Glyph, rb.X + 62, rb.CY, 15, Col.White.A(a));
        float textW = rb.W - 84 - 60;
        if (why == null)
            canvas.Text(tab.Label, new Box(rb.X + 82, rb.Y, textW, rb.H), 13.5f, Col.White.A(a), FontWeight.Medium);
        else
        {
            canvas.Text(tab.Label, new Box(rb.X + 82, rb.Y + 8, textW, 19), 13.5f, Col.White.A(a), FontWeight.Medium);
            canvas.Text(why, new Box(rb.X + 82, rb.Y + 27, textW, 16), 11, Col.White.A(0.42f));
        }
        Grip(tabList, work.TabOrder, id, rb, b.Y, lift);
    }

    static bool HaConfigured(Config c) => !string.IsNullOrWhiteSpace(c.HaBaseUrl) && !string.IsNullOrWhiteSpace(c.HaToken);

    // ---- adding: a search, the kinds as pills, and the matches ----
    string haKind = "";   // the kind the list is narrowed to ("" for every kind)

    internal static readonly Dictionary<string, string> HaKinds = new()
    {
        ["light"] = "Lights", ["switch"] = "Switches", ["climate"] = "Climate", ["fan"] = "Fans", ["scene"] = "Scenes", ["script"] = "Scripts",
        ["automation"] = "Automations", ["button"] = "Buttons", ["input_button"] = "Helper buttons", ["input_boolean"] = "Toggles",
        ["media_player"] = "Media players", ["cover"] = "Covers", ["lock"] = "Locks", ["humidifier"] = "Humidifiers", ["select"] = "Selects",
        ["input_select"] = "Helper selects", ["number"] = "Numbers", ["input_number"] = "Helper numbers", ["sensor"] = "Sensors",
        ["binary_sensor"] = "Binary sensors", ["vacuum"] = "Vacuums",
    };

    /// <summary>
    /// The entities a search finds: every word in the name, the ID or the kind, in any order ("desk lamp" finds
    /// "Lamp on the desk"); names that start with it first, then names that hold it, then IDs.
    /// </summary>
    internal static List<HaEntity> HaMatches(IEnumerable<HaEntity> all, string query, string kind, ICollection<string> chosen)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string q = query.Trim();
        bool Has(HaEntity e, string w) => e.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || e.Id.Contains(w, StringComparison.OrdinalIgnoreCase)
            || HaKinds.GetValueOrDefault(e.Domain, "").Contains(w, StringComparison.OrdinalIgnoreCase);
        return all.Where(e => HaKinds.ContainsKey(e.Domain) && !chosen.Contains(e.Id) && (kind.Length == 0 || e.Domain == kind) && words.All(w => Has(e, w)))
            .OrderBy(e => q.Length == 0 ? 0 : e.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 0 : e.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(e => q.Length > 0 ? 0 : DomainOrder(e.Domain)).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    const int HaShown = 60;

    /// <summary>
    /// "All" and each kind there is to add, with how many of them match the search (every one while it's empty). The
    /// counts were of everything addable, so typing narrowed the list under the pills while their numbers stayed put.
    /// A kind keeps its place with none matching (shown dimmed), so the pills don't jump about while typing.
    /// </summary>
    internal static List<(string kind, int count)> HaKindCounts(List<HaEntity> addable, string query, ICollection<string> chosen)
    {
        var matching = HaMatches(addable, query, "", chosen);
        var per = matching.GroupBy(e => e.Domain).ToDictionary(g => g.Key, g => g.Count());
        var kinds = addable.GroupBy(e => e.Domain).OrderBy(g => DomainOrder(g.Key)).ThenByDescending(g => g.Count())
            .Select(g => (g.Key, per.GetValueOrDefault(g.Key)));
        return new[] { ("", matching.Count) }.Concat(kinds).ToList();
    }

    void HaPicker(Layout L, HomeAssistant ha)
    {
        if (ha.All.Count == 0 && ha.Status is HaStatus.Online or HaStatus.Connecting)
        {
            // the entity list is on its way: rows in its shape
            for (int k = 0; k < 5; k++)
            {
                var r = L.Row(44);
                Paint.Skeleton(canvas, new Box(r.X + 20, r.CY - 5, r.W * (0.22f + 0.05f * (k % 3)), 10), 5, Ui.Clock.Now);
                Paint.Skeleton(canvas, new Box(r.X + r.W * 0.45f, r.CY - 4, r.W * 0.25f, 8), 4, Ui.Clock.Now, 0.7f);
            }
            L.End();
            return;
        }
        if (ha.All.Count == 0) { L.Note("Connect to Home Assistant to list your entities. (" + ha.StatusText + ")"); return; }

        // the search, a row of its own
        var sr = L.Row(56);
        var box = new Box(sr.X + 12, sr.Y + 10, sr.W - 24, 36);
        var tb = Field("hasearch", fields.TryGetValue("hasearch", out var t0) ? t0.Text : "");
        bool focused = focusField == "hasearch";
        tb.Placeholder = "Search by name or ID";
        tb.Escape = () => { tb.Set(""); focusField = null; dirty = true; };
        tb.Changed = () => dirty = true;
        canvas.Fill(box, Col.Black.A(focused ? 0.42f : 0.28f), 6);   // the row's 8 less its inset, kept a little round
        canvas.Stroke(box, focused ? Col.Hex(0x0a84ff) : Col.White.A(0.12f), 6, focused ? 1.5f : 1);
        canvas.Icon(Glyph.Search, box.X + 18, box.CY, 12, Col.White.A(0.5f));
        tb.Draw(canvas, new Box(box.X + 36, box.Y, box.W - 72, box.H), 13, focused, Ui.Clock.Now, Col.Hex(0x0a84ff));
        FieldZone("hasearch", tb, box, 6);
        if (tb.Text.Length > 0)
            ux.IconButton("hasearch:clear", box.Right - 18, box.CY, 22, Glyph.Close, () => { tb.Set(""); dirty = true; }, null, 9, tooltip: "Clear");

        // the kinds there are to add, with how many: one picked narrows the list to it
        var addable = ha.All.Where(e => HaKinds.ContainsKey(e.Domain) && !work.HaEntities.Contains(e.Id)).ToList();
        var kinds = HaKindCounts(addable, tb.Text, work.HaEntities);
        if (haKind.Length > 0 && !kinds.Any(k => k.kind == haKind)) haKind = "";
        HaKindPills(L, kinds);

        var list = HaMatches(addable, tb.Text, haKind, work.HaEntities);
        if (list.Count == 0)
        {
            L.Note(tb.Text.Trim().Length > 0 ? $"Nothing matches \"{tb.Text.Trim()}\"{(haKind.Length > 0 ? " in " + HaKinds[haKind].ToLowerInvariant() : "")}." : "Everything of this kind is on the island already.");
            return;
        }
        // grouped by kind while browsing; best match first while searching
        bool grouped = tb.Text.Trim().Length == 0 && haKind.Length == 0;
        string lastDom = null;
        foreach (var e in list.Take(HaShown))
        {
            if (grouped && e.Domain != lastDom)
            {
                L.End();
                canvas.Text(HaKinds[e.Domain].ToUpperInvariant(), new Box(L.X + 4, L.Y, 300, 18), 11, Col.White.A(0.4f), FontWeight.Bold);
                L.Y += 22; lastDom = e.Domain;
            }
            var b = L.Row(46);
            string id = e.Id, zid = "haadd:" + id;
            // the whole row adds it (a small plus at the end was the only way)
            ux.Add(zid, b, () => { work.HaEntities.Add(id); haFlash = id; haFlashAt = Ui.Clock.Now; Changed(); _ = svc.Ha.RefreshAsync(); }, 8).Tooltip = "Add to the island";
            float hv = ux.HoverT(zid), pr = ux.PressT(zid);
            if (hv > 0.01f) canvas.Fill(b, Col.White.A(0.045f * hv), 8);
            float dx = -0.5f * pr;
            canvas.Circle(b.X + 34 + dx, b.CY, 14, Col.White.A(0.07f));
            canvas.Icon(Isola.Island.HaText.Glyph(e), b.X + 34 + dx, b.CY, 12, Col.White.A(0.75f));
            float textW = b.W - 58 - 230;
            canvas.Text(e.Name, new Box(b.X + 58, b.Y + 6, textW, 18), 13, Col.White.A(0.92f), FontWeight.Medium);
            canvas.Text(id, new Box(b.X + 58, b.Y + 24, textW, 15), 10.5f, Col.White.A(0.4f));
            canvas.Text(Isola.Island.HaText.State(e, false, DateTime.Now), new Box(b.Right - 230, b.Y, 160, b.H), 11, Col.White.A(0.48f), FontWeight.Medium, HAlign.Right);
            // the plus, lit as the row is approached
            canvas.Circle(b.Right - 34, b.CY, 13, Col.Hex(0x34c759).A(0.14f + 0.2f * hv));
            canvas.Icon(Glyph.Add, b.Right - 34, b.CY, 11, Col.Mix(Col.Hex(0x34c759), Col.White, hv));
        }
        L.End();
        if (list.Count > HaShown) L.Note($"Showing {HaShown} of {list.Count}. Search to find the rest.");
    }

    /// <summary>The kinds as pills that wrap to as many lines as they need; the one picked is filled.</summary>
    void HaKindPills(Layout L, List<(string kind, int count)> kinds)
    {
        const float H = 30, Gap = 8;
        float x = 0, y = 0, inner = L.W;
        var at = new List<(Box b, string kind, string label)>();
        foreach (var (kind, count) in kinds)
        {
            string label = (kind.Length == 0 ? "All" : HaKinds[kind]) + "  " + count;
            float w = canvas.Measure(label, 12.5f, FontWeight.SemiBold).w + 28;
            if (x > 0 && x + w > inner) { x = 0; y += H + Gap; }
            at.Add((new Box(L.X + x, L.Y + y, w, H), kind, label));
            x += w + Gap;
        }
        foreach (var (b, kind, label) in at)
        {
            string zid = "hakind:" + (kind.Length == 0 ? "all" : kind);
            bool on = haKind == kind;
            ux.Add(zid, b.Inset(-2, -3), () => { haKind = kind; dirty = true; }, H / 2);
            float hv = ux.HoverT(zid), pr = ux.PressT(zid), t = ux.Anim(zid + ":on", on ? 1 : 0, SpringSpec.Snappy);
            var pb = b.Scale(1 - 0.03f * pr);
            canvas.Fill(pb, Col.White.A((0.07f + 0.05f * hv) * (1 - t)), H / 2);
            if (t > 0.01f) canvas.Fill(pb, Col.Hex(0x0a84ff).A((0.9f + 0.1f * hv) * t), H / 2);
            else canvas.Stroke(pb, Col.White.A(0.1f), H / 2, 1);
            bool none = kinds.First(k => k.kind == kind).count == 0;   // nothing of it matches the search
            canvas.Text(label, pb, 12.5f, Col.White.A((none ? 0.35f : 0.75f) + 0.25f * t), FontWeight.SemiBold, HAlign.Center);
        }
        L.Y += y + H + 14;
    }

    /// <summary>
    /// Spotify: connect once, then the volume slider inside the Spotify app shows
    /// under Now Playing. The steps are spelled out because Spotify's side (a
    /// developer app of your own) is the part nobody remembers how to do.
    /// </summary>
    void SpotifySection(Layout L)
    {
        var sp = svc.Spotify;
        if (sp == null) { L.Note("Spotify isn't available in this build."); return; }
        L.Header("Account");
        string sub = sp.Connected
            ? (sp.AccountName.Length > 0 ? "Signed in as " + sp.AccountName : "Signed in") + (sp.ReauthBy is DateTime by ? $" · sign in again by {Dates.MonthDay(by, year: true)}" : "")
            : sp.Status;
        Button(L, "spconnect", sp.Connected ? "Connected" : sp.Expired ? "Sign in again" : "Connect Spotify", sub, sp.Connecting ? "Open the page again" : sp.Connected ? "Disconnect" : "Connect",
            () => { if (sp.Connecting) _ = sp.ConnectAsync(); else if (sp.Connected) sp.Disconnect(); else { apply(work.Clone()); _ = sp.ConnectAsync(); } },
            help: "Spotify asks everyone to sign in again six months after they connect. Two weeks before that, a Renew button shows up here, and it usually takes one click. Spotify also only lets these apps work while the account that owns them has Premium.");
        if (sp.Connected)
        {
            if (sp.Status != "Connected") L.Note(sp.Status);
            Button(L, "sprenew", "Renew the sign-in", "Starts a new six months, usually without asking for your password", "Renew",
                () => { apply(work.Clone()); _ = sp.ConnectAsync(); }, sp.Connecting);
        }
        Toggle(L, "spvol", "Volume under Now Playing", "Spotify's own volume, not the Windows mixer's", work.SpotifyVolume, v => work.SpotifyVolume = v);

        L.Header("Set up once");
        Step(L, 1, "Open the Spotify developer dashboard and sign in, then press Create app.", "Open", () => Services.Shell.Open("https://developer.spotify.com/dashboard"));
        Step(L, 2, "Give it any name. Under Redirect URIs, paste this address and press Add. Tick Web API, then save.", Ui.Clock.Now - copiedAt < 2 ? "Copied" : "Copy address",
            () => { Win32.SetClipboardText(SpotifyService.RedirectUri); copiedAt = Ui.Clock.Now; });
        Step(L, 3, "Open your app's Settings, copy its Client ID, and paste it here. No client secret is needed.", null, null);
        Text(L, "spid", "Client ID", null, work.SpotifyClientId, v => work.SpotifyClientId = v, "Paste Client ID", false, 300,
            help: "Spotify needs a small developer app of your own so Isola can read what's playing and change Spotify's volume. It's free, takes about a minute, and you only do it once. The Client ID is on the app's page under Settings.");
        Step(L, 4, "Press Connect at the top. Your browser opens Spotify; agree, and you're done.", null, null);
    }
    double copiedAt = -10;

    // a numbered setup step, with an optional button for what the step needs
    void Step(Layout L, int n, string text, string button, Action click)
    {
        float reserve = button == null ? 0 : 170;
        float textW = L.W - 64 - reserve - 16;
        float th = canvas.Measure(text, 12.5f, FontWeight.Normal, textW, true).h;
        var b = L.Row(Math.Max(48, th + 24));
        canvas.Circle(b.X + 30, b.CY, 11, Col.White.A(0.1f));
        canvas.Text(n.ToString(), Box.Centered(b.X + 30, b.CY, 22, 22), 12, Col.White.A(0.85f), FontWeight.SemiBold, HAlign.Center);
        canvas.Text(text, new Box(b.X + 52, b.CY - th / 2, textW, th + 2), 12.5f, Col.White.A(0.85f), FontWeight.Normal, HAlign.Left, VAlign.Top, true);
        if (button != null) ux.Pill("step:" + n, new Box(b.Right - 20 - 150, b.CY - 15, 150, 30), button, click, Col.White);
    }

    /// <summary>A scene's or script's state is when it last ran, as an ISO timestamp: show that as a short local date and time.</summary>
    internal static string EntityState(string state) =>
        state != null && state.Length >= 19 && state[4] == '-' && state[10] == 'T' &&
        DateTime.TryParse(state, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var t)
            ? t.ToLocalTime().ToString("d MMM, HH:mm", System.Globalization.CultureInfo.InvariantCulture)
            : state;

    static int DomainOrder(string d) => d switch { "light" => 0, "scene" => 1, "script" => 2, "climate" => 3, "fan" => 4, "switch" => 5, "input_boolean" => 6, "humidifier" => 7, "media_player" => 8, "automation" => 9, _ => 10 };

    void Test()
    {
        apply(work.Clone());
        svc.Ha.RefreshAsync(true).ContinueWith(_ => Ui.Post(() => { testResult = svc.Ha.StatusText; dirty = true; }));
    }

    // ---- feedback ---------------------------------------------------------------

    /// <summary>Feedback is paused, as far as this page knows: while it's asked again by hand the notice stays, its button spinning.</summary>
    bool FeedbackClosed => svc.Feedback is { Paused: true } fb && (!fb.Checking || fbAsking || fbKnown);
    bool fbAsking;
    /// <summary>Whether feedback is open has been answered since Settings opened: asked again after that, it's quiet, and the form stays put.</summary>
    bool fbKnown;
    /// <summary>The page says the service can't be reached: from an answer (or none) as it opened, or a Try again. Never put up mid-writing, which would move the form.</summary>
    bool fbDown;

    void AskFeedbackOpen(bool force)
    {
        if (svc.Feedback is not { } fb) return;
        fb.CheckPausedAsync(Feedback.Endpoint, force).ContinueWith(t => Ui.Post(() =>
        {
            bool asked = t.IsCompletedSuccessfully && t.Result;
            if (fb.Checking || (!asked && fbKnown)) return;   // nothing new
            if (!fbKnown) fbDown = fb.Unreachable; else if (!fb.Unreachable) fbDown = false;
            fbKnown = true; dirty = true;
        }));
    }

    /// <summary>Keeps what's written and not sent, for when Settings, or Isola, is opened again.</summary>
    void KeepFeedback()
    {
        if (svc?.Feedback is { } fb && !fbBusy && fields.TryGetValue("fbsub", out var s) && fields.TryGetValue("fbtext", out var t)) fb.Keep(fbKind, s.Text, t.Text);
    }

    /// <summary>The service can't be reached: said before anyone writes, with a way to try again. The form under it still works.</summary>
    void FeedbackDown(Layout L, Feedback fb)
    {
        var b = L.Row(72);
        canvas.Fill(b, Col.Hex(0xff9f0a, 0.07f), 8);
        var tile = Box.Centered(b.X + 36, b.CY, 36, 36);
        canvas.Fill(tile, Col.Hex(0xff9f0a, 0.16f), 9);
        canvas.Icon(Glyph.Cloud, tile.CX, tile.CY, 16, Col.Hex(0xffb340));
        var again = new Box(b.Right - 16 - 104, b.CY - 16, 104, 32);
        float w = again.X - b.X - 66 - 16;
        canvas.Text("Can't reach the feedback service", new Box(b.X + 66, b.Y + 11, w, 18), 13.5f, Col.White.A(0.95f), FontWeight.SemiBold);
        canvas.Text("You may be offline, or it's down for a while. You can write it now: it's kept here until it's sent.", new Box(b.X + 66, b.Y + 31, w, 34), 12, Col.White.A(0.6f), FontWeight.Normal, HAlign.Left, VAlign.Top, true);
        bool checking = fbAsking || Spinning(fbAskAt);
        if (!checking) ux.Add("fb:again", again, () =>
        {
            fbAskAt = Ui.Clock.Now; fbAsking = true; fbHistAt = -1000; dirty = true;
            fb.CheckPausedAsync(Feedback.Endpoint, true).ContinueWith(_ => Ui.Post(() => { fbAsking = false; fbDown = fb.Unreachable; dirty = true; }));
        }, 16);
        canvas.Fill(again, Col.White.A(0.1f + 0.08f * ux.HoverT("fb:again")), 16);
        if (checking) { Paint.Spinner(canvas, again.CX, again.CY, 14, Col.White, Ui.Clock.Now); dirty = true; }
        else canvas.Text("Try again", again, 13, Col.White, FontWeight.SemiBold, HAlign.Center, VAlign.Middle);
        L.End();
    }

    /// <summary>
    /// The page while feedback is paused: the form and what was sent before, a still picture behind the notice
    /// (PausedPopover), out of focus with it. Nothing on it can be used.
    /// </summary>
    void FeedbackPausedPage(Layout L, Feedback fb, float t)
    {
        int z0 = ux.ZoneCount;
        canvas.Blurred(7 * t, () =>
        {
            L.Header("Send feedback");
            foreach (var (h, label) in new[] { (52f, "Type"), (82f, "Subject"), (162f, "Description"), (52f, "Attach logs for diagnostics") })
            {
                var r = new Box(L.X, L.Y, L.W, h);
                canvas.Fill(r, Col.White.A(0.055f), 8);
                canvas.Text(label, new Box(r.X + 20, r.Y + 14, 300, 20), 13.5f, Col.White.A(0.9f), FontWeight.Medium);
                if (h > 60) canvas.Fill(new Box(r.X + 20, r.Y + 40, r.W - 40, h - 54), Col.White.A(0.06f), 10);
                L.Y += h + 3;
            }
            L.Y += 14;
            FeedbackHistory(L, fb, covered: true);
        });
        ux.DropZonesFrom(z0);
    }

    /// <summary>Why nothing can be sent, over the whole page, with a way to check again.</summary>
    void PausedPopover(float W, float H, float a)
    {
        if (a < 0.01f) return;
        bool open = FeedbackClosed;
        var content = new Box(220, 0, W - 220, H);
        if (open) ux.Add("fb:paused", new Box(content.X, -1e4f, content.W, 3e4f), () => { }, 0, CursorKind.Arrow).Wheel = (_, _) => { };   // the page under it can't be used or scrolled
        canvas.Fill(content, Col.Black.A(0.28f * a));
        var card = Box.Centered(content.CX, H / 2, Math.Min(440, content.W - 64), 190);
        var oldT = canvas.Transform;
        canvas.Transform = System.Numerics.Matrix3x2.CreateScale(0.97f + 0.03f * a, new System.Numerics.Vector2(card.CX, card.CY)) * oldT;
        canvas.Push(null, a);
        PopupCard(card);
        canvas.Fill(Box.Centered(card.CX, card.Y + 38, 40, 40), Col.Hex(0xff9f0a, 0.16f), 12);
        canvas.Icon(Glyph.Pause, card.CX, card.Y + 38, 17, Col.Hex(0xffb340));
        canvas.Text("Feedback is paused", new Box(card.X + 20, card.Y + 66, card.W - 40, 22), 15, Col.White, FontWeight.SemiBold, HAlign.Center);
        canvas.Text("Isola's developer has paused feedback for a while, so nothing can be sent right now. Please try again later.", new Box(card.X + 28, card.Y + 92, card.W - 56, 40), 12.5f, Col.White.A(0.65f), FontWeight.Normal, HAlign.Center, VAlign.Top, true);
        var again = Box.Centered(card.CX, card.Bottom - 30, 140, 34);
        bool checking = fbAsking || Spinning(fbAskAt);
        if (open && !checking) ux.Add("fb:recheck", again, () =>
        {
            fbAskAt = Ui.Clock.Now; fbAsking = true; dirty = true;
            svc.Feedback.CheckPausedAsync(Feedback.Endpoint, true).ContinueWith(_ => Ui.Post(() => { fbAsking = false; dirty = true; }));
        }, 17);
        canvas.Fill(again, Col.White.A(0.1f + 0.08f * ux.HoverT("fb:recheck")), 17);
        if (checking) { Paint.Spinner(canvas, again.CX, again.CY, 14, Col.White, Ui.Clock.Now); dirty = true; }
        else canvas.Text("Check again", again, 13, Col.White, FontWeight.SemiBold, HAlign.Center, VAlign.Middle);
        canvas.Pop();
        canvas.Transform = oldT;
    }

    /// <summary>The card of a popup over a page: raised by a lighter surface and a thin edge. The page behind is dimmed and out of focus, so it needs no shadow.</summary>
    void PopupCard(Box card)
    {
        canvas.Fill(card, Col.Hex(0x2c2c33), 18);
        canvas.Stroke(card, Col.White.A(0.1f), 18);
    }

    internal const string BugHint = "What happened, and what did you expect instead?\nSteps to reproduce:\n1. Open …\n2. Click …\n3. See …";
    FeedbackKind fbKind = FeedbackKind.Feature;
    // on from the start: a report without the log rarely says enough to act on (one said only that no icons showed),
    // and the switch is right there to turn off
    bool fbLogs = true, fbBusy;
    internal bool FeedbackLogsForTest => fbLogs;
    string fbError;
    double fbSentAt = -10, fbShownAt = -10, fbCopiedAt = -10, fbSpinAt = -10, fbAskAt = -10, fbHistAt = -1000;
    long fbSentReport;
    float fbBurstX, fbBurstY;
    bool fbHistAll;
    /// <summary>Reports whose status changed since the person last heard: marked on this visit to the page.</summary>
    readonly HashSet<long> fbUpdated = new();
    /// <summary>How long the thank-you stays where the send row was.</summary>
    const double ThanksFor = 10;

    /// <summary>
    /// A subject, a description and, if the person wants, the log; sent to the
    /// relay that files it privately (Services/Feedback). The limits are shown
    /// before sending, not discovered after it.
    /// </summary>
    void FeedbackSection(Layout L)
    {
        var fb = svc.Feedback;
        if (fb == null) return;
        // is feedback open? asked each time Settings opens, and again on this page once the answer is a minute old;
        // while a question is out, a spinner rather than an answer that may be out of date (the form showed for a
        // moment before turning into the paused notice)
        AskFeedbackOpen(false);
        if (fb.Checking && !fbAsking && !fbKnown && !OffScreen)
        {
            L.Header("Send feedback");
            var wait = new Box(L.X, L.Y, L.W, 390);
            canvas.Fill(wait, Col.White.A(0.035f), 8);
            Paint.Spinner(canvas, wait.CX, wait.CY, 18, Col.White.A(0.8f), Ui.Clock.Now);
            dirty = true;
            L.Y += wait.H + 14;
            return;
        }
        if (fb.Paused == true) { if (!OffScreen) FeedbackPausedPage(L, fb, ux.AnimFrom("paused:in", 0, 1, SpringSpec.Content)); return; }
        // what was written and couldn't be sent is back where it was
        if (!fields.ContainsKey("fbsub") && fb.Draft is { } kept) fbKind = kept.Kind;
        var subject = Field("fbsub", fields.TryGetValue("fbsub", out var s0) ? s0.Text : fb.Draft?.Subject ?? "");
        var text = Field("fbtext", fields.TryGetValue("fbtext", out var t0) ? t0.Text : fb.Draft?.Text ?? "");
        subject.MaxLength = Feedback.SubjectMax;
        text.Multiline = true; text.MaxLength = Feedback.TextMax;
        bool justSent = Ui.Clock.Now - fbSentAt < ThanksFor;

        L.Header("Send feedback");
        if (fbDown && !OffScreen) FeedbackDown(L, fb);
        Seg(L, "fbkind", "Type", null, new[] { "Feature request", "Bug or glitch" }, new[] { "feature", "bug" },
            fbKind == FeedbackKind.Bug ? "bug" : "feature", v =>
            {
                fbKind = v == "bug" ? FeedbackKind.Bug : FeedbackKind.Feature;
            });
        // label above a full-width field: these hold sentences, not settings
        StackedField(L, "fbsub", "Subject", subject, fbKind == FeedbackKind.Bug ? "What went wrong, in a few words" : "What would you like Isola to do?", 32);
        StackedField(L, "fbtext", "Description", text,
            // a bug report is only as useful as its steps: the hint shows the shape of one
            fbKind == FeedbackKind.Bug ? BugHint : "Tell us how you'd use it and why it would help.", 132,
            $"{text.Text.Length:N0} / {Feedback.TextMax:N0}");
        Toggle(L, "fblogs", "Attach logs for diagnostics", "Isola's log and your computer's specs, with your name, folders, addresses and tokens removed", fbLogs, v => fbLogs = v);
        var idRow = LabeledRow(L, "fbid", "Your ID", "A one-way number made from this computer. It goes with your feedback and crash reports", 290, 52);
        canvas.Text(Feedback.Handle(fb.UserId), new Box(idRow.Right - 290, idRow.Y, 210, idRow.H), 12.5f, Col.White.A(0.9f), FontWeight.SemiBold, HAlign.Right);
        bool copied = Ui.Clock.Now - fbCopiedAt < 1.6;
        float ct = ux.Anim("fb:copied", copied ? 1 : 0, SpringSpec.Snappy);
        var copyBox = Box.Centered(idRow.Right - 44, idRow.CY, 40, 40);
        ux.Add("fb:copy", copyBox, () => { Win32.SetClipboardText(Feedback.Handle(fb.UserId)); fbCopiedAt = Ui.Clock.Now; dirty = true; }, 10).Tooltip = copied ? "Copied" : "Copy";
        float ch = ux.HoverT("fb:copy");
        canvas.Fill(Box.Centered(copyBox.CX, copyBox.CY, 30, 30), Col.White.A(0.06f + 0.08f * ch), 9);
        // the copy icon blurs into a check and back, as one shape
        canvas.Blurred(4 * ct, () => canvas.Icon(Glyph.Copy, copyBox.CX, copyBox.CY, 13, Col.White.A(0.8f)), 1 - ct);
        canvas.Blurred(4 * (1 - ct), () => canvas.Icon(Glyph.Check, copyBox.CX, copyBox.CY, 13, Col.Hex(0x34c759)), ct);
        L.End();

        // the send row: what's in the way (or how it went) on the left, the button on the right
        string problem = fbBusy || justSent ? null : fb.Problem(subject.Text, text.Text);
        bool waiting = fb.Wait > TimeSpan.Zero;
        bool untouched = subject.Text.Length == 0 && text.Text.Length == 0;
        var row = new Box(L.X, L.Y, L.W, 44);
        var btn = new Box(row.Right - 168, row.CY - 17, 168, 34);
        string note = justSent ? null
            : fbError ?? (!Signed.Can ? Feedback.OwnBuild : waiting || !untouched ? problem : null);
        if (justSent) FeedbackThanks(new Box(row.X + 4, row.Y, btn.X - row.X - 20, row.H));
        if (note != null)
            canvas.Text(note, new Box(row.X + 4, row.Y, btn.X - row.X - 20, row.H), 12, justSent ? Col.Hex(0x34c759) : fbError != null ? Col.Hex(0xff6961) : Col.White.A(0.55f),
                FontWeight.Medium, HAlign.Left, VAlign.Middle, true);
        bool can = problem == null && !fbBusy && !justSent && Signed.Can;
        float sent = ux.Anim("fb:sent", justSent ? 1 : 0, SpringSpec.Snappy);
        canvas.Fill(btn, Col.Mix(Col.Hex(0x0a84ff), Col.Hex(0x34c759), sent).A(can || justSent ? 1 : 0.35f), 17);
        if (can) { ux.Add("fb:send", btn, SendFeedback, 17); canvas.Fill(btn, Col.White.A(0.12f * ux.HoverT("fb:send")), 17); }
        if (fbBusy || Spinning(fbSpinAt)) Paint.Spinner(canvas, btn.CX, btn.CY, 15, Col.White, Ui.Clock.Now);
        else
        {
            canvas.Blurred(4 * sent, () => canvas.Text("Send feedback", btn, 13, Col.White.A(can ? 1 : 0.7f), FontWeight.SemiBold, HAlign.Center), 1 - sent);
            canvas.Blurred(4 * (1 - sent), () =>
            {
                canvas.Icon(Glyph.Check, btn.CX - 22, btn.CY, 13, Col.White);
                canvas.Text("Sent", new Box(btn.CX - 10, btn.Y, 60, btn.H), 13, Col.White, FontWeight.SemiBold);
            }, sent);
        }
        L.Y += row.H + 8;
        L.Note("Feedback goes to the developer privately, never to the public issue tracker. One a day, so each one gets read.", 34);
        fbBurstX = btn.CX; fbBurstY = btn.Y + 4;
        FeedbackHistory(L, fb);
        // last, so it flies over the cards above the button
        Confetti(fbBurstX, fbBurstY, Ui.Clock.Now - fbShownAt, (int)(fbSentAt * 1000));
    }

    /// <summary>The thank-you after sending: the report's number, and that its status will come back here.</summary>
    internal bool ThanksFitForTest;
    internal int ConfettiForTest;   // frames drawn with confetti in them

    internal static string ThanksLine(long report, Func<string, bool> fits)
    {
        if (report <= 0) return "It's with the developer now.";
        foreach (var s in new[] { $"Report #{report} is with the developer. You'll see its status below.", $"Report #{report} is with the developer.", $"Report #{report} sent." })
            if (fits(s)) return s;
        return $"Report #{report} sent.";
    }

    void FeedbackThanks(Box b)
    {
        float t = (float)Math.Clamp((Ui.Clock.Now - fbShownAt) / 0.45, 0, 1);
        if (t < 1) dirty = true;
        // each line follows the one before (and the second rises a little as it comes)
        float l1 = (float)Ease.OutCubic(Math.Clamp(t / 0.7f, 0, 1)), l2 = (float)Ease.OutCubic(Math.Clamp((t - 0.18f) / 0.7f, 0, 1));
        const string title = "Thank you!";
        // the longest that fits beside the button (one line: a narrow window cut the first one off mid-word)
        string line = ThanksLine(fbSentReport, s => canvas.Measure(s, 12, FontWeight.Medium).w <= b.W);
        ThanksFitForTest = canvas.Measure(line, 12, FontWeight.Medium).w <= b.W;
        canvas.Blurred(4 * (1 - l1), () => canvas.Text(title, new Box(b.X, b.Y + 4 + 4 * (1 - l1), b.W, 18), 13.5f, Col.White.A(0.95f), FontWeight.SemiBold), l1);
        canvas.Blurred(4 * (1 - l2), () => canvas.Text(line, new Box(b.X, b.Y + 23 + 4 * (1 - l2), b.W, 17), 12, Col.White.A(0.6f), FontWeight.Medium), l2);
    }

    // OKLCH lightness 80%, chroma 0.14, the hues spread round the wheel: bright and even, none louder than the rest
    static readonly Color4[] ConfettiColors = { Col.Hex(0xff95b2), Col.Hex(0xffa659), Col.Hex(0xd3bf46), Col.Hex(0x75d78d), Col.Hex(0x0ed4f6), Col.Hex(0x91bbff), Col.Hex(0xd9a3ff) };
    internal const double ConfettiLife = 0.7;

    /// <summary>
    /// A small burst out of the Send button once feedback is sent: paper, dots and a few hearts thrown up and out,
    /// slowing in the air and fading as they fall back toward it, in 0.7 s. Only here: sending is rare, so it can
    /// celebrate. Laid out from the seed, so every frame of one burst agrees.
    /// </summary>
    void Confetti(float cx, float cy, double t, int seed)
    {
        if (t < 0 || t > ConfettiLife || OffScreen) return;
        ConfettiForTest++;
        dirty = true;
        var rnd = new Random(seed);
        float tt = (float)t, fade = tt < 0.4f ? 1 : 1 - (tt - 0.4f) / (float)(ConfettiLife - 0.4);
        const float Gravity = 1300, Drag = 2.6f;
        for (int i = 0; i < 36; i++)
        {
            double ang = (-90 + (rnd.NextDouble() * 2 - 1) * 64) * Math.PI / 180;
            float speed = 380 + (float)rnd.NextDouble() * 360, ox = (float)(rnd.NextDouble() * 2 - 1) * 46;
            float spin = (float)(rnd.NextDouble() * 2 - 1) * 12, flutter = 7 + (float)rnd.NextDouble() * 9, tilt = (float)rnd.NextDouble() * 6.3f;
            int shape = rnd.Next(12);
            var col = ConfettiColors[rnd.Next(ConfettiColors.Length)].A(fade);
            // air slows the throw: the distance flown levels off instead of growing with time
            float k = (1 - MathF.Exp(-Drag * tt)) / Drag;
            float x = cx + ox + MathF.Cos((float)ang) * speed * k;
            float y = cy + MathF.Sin((float)ang) * speed * k + 0.5f * Gravity * tt * tt;
            if (shape < 7)
            {
                // a strip of paper, turning over as it flies (its width through a cosine: one side, then the other)
                var old = canvas.Transform;
                canvas.Transform = System.Numerics.Matrix3x2.CreateScale(MathF.Max(0.15f, MathF.Abs(MathF.Cos(flutter * tt))), 1, new System.Numerics.Vector2(x, y)) * System.Numerics.Matrix3x2.CreateRotation(tilt + spin * tt, new System.Numerics.Vector2(x, y)) * old;
                canvas.Fill(new Box(x - 5.5f, y - 2.5f, 11, 5), col, 2);
                canvas.Transform = old;
            }
            else if (shape < 10) canvas.Circle(x, y, 3.2f, col);
            else canvas.Icon('\uEB52', x, y, 11, col);   // a small filled heart
        }
    }

    /// <summary>
    /// What became of what was sent from here: each report with its status, and the developer's reply when there is
    /// one. Read from the hub when the page opens (a minute apart at most); changes found settled are marked, and
    /// counted as told so the island doesn't say them again.
    /// </summary>
    /// <param name="covered">behind the paused notice: drawn as it was last read, and no news taken from it, which would count as told unseen</param>
    void FeedbackHistory(Layout L, Feedback fb, bool covered = false)
    {
        if (!fb.HasSent) return;
        if (!covered && !OffScreen && !fb.Fetching && Ui.Clock.Now - fbHistAt > 60)
        {
            fbHistAt = Ui.Clock.Now;
            fb.RefreshHistoryAsync(Feedback.Endpoint).ContinueWith(_ => Ui.Post(() =>
            {
                foreach (var n in fb.TakeNews()) fbUpdated.Add(n.Number);
                dirty = true;
            }));
        }
        var list = fb.History;
        L.Header("Your feedback");
        float shown = ux.Anim("fb:hist", list != null ? 1 : 0, SpringSpec.Snappy);
        if (list == null)
        {
            if (covered) for (int i = 0; i < 2; i++) canvas.Fill(L.Row(58).Inset(16, 16), Col.White.A(0.07f), 8);
            else if (fb.Fetching)
            {
                // two rows in the list's own shape while it's read
                for (int i = 0; i < 2; i++) Paint.SkeletonRow(canvas, L.Row(58).Inset(8, 8), Ui.Clock.Now, 1, i);
                dirty = true;
                L.End();
            }
            else L.Note("Couldn't load your earlier feedback right now. It's tried again when you come back to this page.");
            return;
        }
        if (list.Count == 0) { L.Note("Feedback you send shows up here, with what became of it."); return; }
        int count = fbHistAll ? list.Count : Math.Min(list.Count, 5);
        var now = DateTime.UtcNow;
        for (int i = 0; i < count; i++)
        {
            var r = list[i];
            bool reply = r.Closed && r.Reply is { Length: > 0 };
            const float Text0 = 58, Pad = 16;
            float replyW = L.W - Text0 - Pad - 24;
            float replyH = reply ? canvas.Measure(r.Reply, 12.5f, FontWeight.Normal, replyW, true).h + 34 : 0;
            var b = L.Row(58 + (reply ? replyH + 12 : 0));
            // the skeleton comes into focus as the list lands
            canvas.Blurred(4 * (1 - shown), () =>
            {
                var tile = Box.Centered(b.X + 30, b.Y + 29, 32, 32);
                canvas.Fill(tile, Col.White.A(0.07f), 8);
                canvas.Icon(r.Kind == "bug" ? '\uEBE8' : Glyph.Lightbulb, tile.CX, tile.CY, 14, Col.White.A(0.8f));
                if (fbUpdated.Contains(r.Number)) { canvas.Circle(tile.Right - 1, tile.Y + 1, 5, Col.Hex(0x1c1c1e)); canvas.Circle(tile.Right - 1, tile.Y + 1, 3.5f, Col.Hex(0x0a84ff)); }
                // the status, as a tinted pill on the right
                var col = Alerts.FeedbackColor(r);
                float pw = canvas.Measure(r.Label, 11.5f, FontWeight.SemiBold).w + 20;
                var pill = new Box(b.Right - Pad - pw, b.Y + 18, pw, 22);
                canvas.Fill(pill, col.A(0.16f), 11);
                canvas.Text(r.Label, pill, 11.5f, col, FontWeight.SemiBold, HAlign.Center);
                var textBox = new Box(b.X + Text0, b.Y + 10, pill.X - b.X - Text0 - 12, 19);
                canvas.Text(r.Subject, textBox, 13.5f, Col.White.A(0.95f), FontWeight.Medium);
                string when = r.Closed ? "Closed " + Ago(r.Changed, now) : r.Planned ? "Planned " + Ago(r.Changed, now) : "Sent " + Ago(r.Sent, now);
                canvas.Text($"#{r.Number}  \u00b7  {when}", new Box(textBox.X, b.Y + 30, textBox.W, 17), 11.5f, Col.White.A(0.5f), FontWeight.Medium);
                if (reply)
                {
                    var bubble = new Box(b.X + Text0, b.Y + 58, b.W - Text0 - Pad, replyH);
                    canvas.Fill(bubble, Col.White.A(0.05f), 8);
                    canvas.Text("From the developer", new Box(bubble.X + 12, bubble.Y + 9, bubble.W - 24, 15), 11, Col.White.A(0.5f), FontWeight.SemiBold);
                    canvas.Text(r.Reply, new Box(bubble.X + 12, bubble.Y + 27, replyW, replyH - 34), 12.5f, Col.White.A(0.85f), FontWeight.Normal, HAlign.Left, VAlign.Top, true);
                }
            }, shown);
        }
        if (list.Count > count)
        {
            var more = L.Row(40);
            ux.Add("fb:all", more, () => { fbHistAll = true; dirty = true; }, 8);
            canvas.Fill(more, Col.White.A(0.04f * ux.HoverT("fb:all")), 8);
            canvas.Text($"Show all {list.Count}", more, 12.5f, Col.Hex(0x0a84ff), FontWeight.SemiBold, HAlign.Center);
        }
        L.End();
    }

    /// <summary>"just now", "5 minutes ago", "3 days ago", "on Mar 4".</summary>
    internal static string Ago(DateTime then, DateTime now)
    {
        var d = now - then;
        if (d.TotalMinutes < 1) return "just now";
        if (d.TotalHours < 1) return (int)d.TotalMinutes == 1 ? "a minute ago" : $"{(int)d.TotalMinutes} minutes ago";
        if (d.TotalDays < 1) return (int)d.TotalHours == 1 ? "an hour ago" : $"{(int)d.TotalHours} hours ago";
        if (d.TotalDays < 2) return "yesterday";
        if (d.TotalDays < 30) return $"{(int)d.TotalDays} days ago";
        return "on " + Dates.MonthDay(then.ToLocalTime(), year: then.Year != now.Year);
    }

    // a sentence field: its label above, the field across the card
    void StackedField(Layout L, string id, string title, TextBox tb, string placeholder, float fieldH, string counter = null)
    {
        var b = L.Row(fieldH + 54);
        canvas.Text(title, new Box(b.X + 20, b.Y + 12, b.W - 40, TitleH), 13.5f, Col.White.A(0.95f), FontWeight.Medium);
        if (counter != null) canvas.Text(counter, new Box(b.X + 20, b.Y + 12, b.W - 40, TitleH), 11.5f, Col.White.A(0.4f), FontWeight.Medium, HAlign.Right);
        // inner radius = card radius (8) minus the inset, never below a hairline of rounding
        var fbx = new Box(b.X + 14, b.Y + 38, b.W - 28, fieldH);
        bool focused = focusField == id;
        tb.Placeholder = placeholder;
        tb.Escape = () => { focusField = null; dirty = true; };
        tb.Submit = () => { focusField = null; dirty = true; };
        tb.Changed = () => { fbError = null; dirty = true; };
        canvas.Fill(fbx, Col.Black.A(focused ? 0.45f : 0.3f), 6);
        canvas.Stroke(fbx, focused ? Col.Hex(0x0a84ff) : Col.White.A(0.12f), 6, focused ? 1.5f : 1);
        var inner = tb.Multiline ? fbx.Inset(10, 8) : fbx.Inset(10, 0);
        tb.Draw(canvas, inner, 13, focused, Ui.Clock.Now, Col.Hex(0x0a84ff));
        FieldZone(id, tb, fbx, 6);
    }

    void SendFeedback()
    {
        var fb = svc.Feedback;
        string subject = fields["fbsub"].Text, text = fields["fbtext"].Text;
        KeepFeedback();   // if Isola is gone before the answer comes, it isn't lost
        fbBusy = true; fbError = null; fbSpinAt = Ui.Clock.Now; focusField = null; dirty = true;
        string logs = null;
        if (fbLogs)
        {
            try
            {
                string tail = Log.Tail(Feedback.LogMaxChars);   // today's end, and yesterday's when today's is short
                string details = "";
                try { details = app.SystemDetails(); } catch (Exception ex) { Log.W("feedback", "couldn't describe the computer: " + ex.Message); }
                logs = Feedback.WithDetails(details, tail, Environment.UserName, Environment.MachineName,
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), new[] { work.HaBaseUrl, work.HaToken, work.SpotifyClientId, work.City });
            }
            catch (Exception ex) { Log.W("feedback", "couldn't read the log: " + ex.Message); }
        }
        var kind = fbKind;
        string version = Updater.Short(typeof(App).Assembly.GetName().Version ?? new Version(1, 0, 0));
        string windows = Environment.OSVersion.Version.ToString();
        fb.SendAsync(Feedback.Endpoint, kind, subject, text, version, windows, Packaging.IsStore, logs).ContinueWith(t => Ui.Post(() =>
        {
            fbBusy = false;
            var res = t.IsFaulted ? new Feedback.Result("Couldn't send it. Try again later.", 0) : t.Result;
            if (res.Ok)
            {
                fbSentAt = Ui.Clock.Now;
                // when the button turns to Sent: its spinner keeps a short minimum, and the celebration waits for the check.
                // Set only here, for a report that went: worked out from the spinner, a failed send threw confetti too
                fbShownAt = Math.Max(fbSentAt, fbSpinAt + MinSpin);
                fbSentReport = res.Report; fields["fbsub"].Set(""); fields["fbtext"].Set("");
                fbHistAt = -1000;   // the list reads it back, so the new one is there with its status
            }
            else { fbError = res.Error; KeepFeedback(); }
            dirty = true;
        }));
    }

    void DownloadsSection(Layout L)
    {
        var tools = svc.Tools; var dl = svc.Downloads;
        Toggle(L, "dlon", "Downloads and conversion", "Save a video or its audio from a link; convert, compress or zip files", work.Downloads, v => work.Downloads = v);
        if (!work.Downloads)
        {
            L.Note("Off: the Downloads and Convert tabs and their commands are gone, and the tools aren't updated. " + (tools?.Ready == true ? "They stay installed until you remove them below." : ""));
            if (tools != null) RemoveTools(L, tools, "");
            return;
        }
        L.Note("Paste a link on the Downloads tab, or type download and a link in search (audio and a link for just the sound). Drop files on the Convert tab, or type convert, compress or zip in search.", 34);
        // where and how downloads are saved only matter with downloads on
        using (When("dlopts", work.Downloads))
        {
            // a folder (Downloads until another is given), or the shelf
            bool toShelf = work.DownloadTo == "shelf";
            Seg(L, "dlto", "Save to", toShelf ? "Kept on the shelf, in Isola's own folder" : "A folder on this PC",
                new[] { "Folder", "Shelf" }, new[] { "folder", "shelf" }, toShelf ? "shelf" : "folder",
                v => work.DownloadTo = v == "shelf" ? "shelf" : work.DownloadFolder.Length > 0 ? "folder" : "downloads");
            using (When("dlfolder", !toShelf))
                PathRow(L, "dlfolder", "Downloads folder", work.DownloadFolder.Length > 0 ? work.DownloadFolder : Services.KnownFolders.Downloads, Services.KnownFolders.Downloads, "Save downloads to",
                    v => { work.DownloadFolder = v; work.DownloadTo = v.Length > 0 ? "folder" : "downloads"; }, "save location path");
            Choice(L, "dlq", "Video quality", "The most it downloads; less if the video isn't that sharp",
                new[] { ("480p", "480", true, ""), ("720p", "720", true, ""), ("1080p", "1080", true, ""), ("1440p", "1440", true, ""), ("4K", "2160", true, ""), ("Best there is", "best", true, "") },
                work.DownloadQuality, v => work.DownloadQuality = v);
            // only codecs this PC can play are offered (H.265, VP9 and AV1 need Windows' extensions or a graphics card that does them)
            Choice(L, "dlcodec", "Video codec", work.DownloadCodec switch
                {
                    "h265" => "Smaller files; YouTube has none, so H.264 there", "vp9" => "YouTube's own, up to 4K",
                    "av1" => "The smallest files, up to 4K on YouTube", "any" => "Whatever the site has best", _ => "Plays everywhere; on YouTube, up to 1080p",
                },
                new[]
                {
                    ("H.264", "h264", true, ""),
                    ("H.265 (HEVC)", "h265", Services.Codecs.CanPlay("h265"), "Needs HEVC Video Extensions"),
                    ("VP9", "vp9", Services.Codecs.CanPlay("vp9"), "Needs VP9 Video Extensions"),
                    ("AV1", "av1", Services.Codecs.CanPlay("av1"), "Needs AV1 Video Extension"),
                    ("Any", "any", true, ""),
                },
                work.DownloadCodec, v => { work.DownloadCodec = v; if (work.DownloadContainer == "webm" && v is not ("vp9" or "av1")) work.DownloadContainer = "mp4"; });
            Choice(L, "dlcont", "File type", work.DownloadContainer switch { "mkv" => "Holds any codec and subtitles", "webm" => "The web's open format", _ => "Opens anywhere" },
                new[] { ("MP4", "mp4", true, ""), ("MKV", "mkv", true, ""), ("WebM", "webm", work.DownloadCodec is "vp9" or "av1", "Only with VP9 or AV1") },
                work.DownloadContainer, v => work.DownloadContainer = v);
            Choice(L, "dlfps", "Frame rate", "60 keeps games and sport smooth; 30 makes smaller files",
                new[] { ("Up to 60 fps", "60", true, ""), ("Up to 30 fps", "30", true, "") }, work.DownloadFps, v => work.DownloadFps = v);
            Toggle(L, "dlsubs", "Subtitles", "English subtitles kept inside the video, when it has them", work.DownloadSubtitles, v => work.DownloadSubtitles = v);
            Choice(L, "dla", "Audio format", "What downloading the audio makes",
                new[] { ("MP3", "mp3", true, ""), ("M4A (AAC)", "m4a", true, ""), ("Opus", "opus", true, ""), ("FLAC (lossless)", "flac", true, ""), ("WAV (lossless)", "wav", true, "") },
                work.DownloadAudioFormat, v => work.DownloadAudioFormat = v);
            bool lossy = work.DownloadAudioFormat is not ("flac" or "wav");
            using (When("dlaq", lossy))
                Choice(L, "dlaq", "Audio quality", lossy ? "Higher keeps more detail; lower makes smaller files" : "FLAC and WAV keep everything",
                    new[] { ("Best there is", "best", true, ""), ("320 kbps", "320", true, ""), ("192 kbps", "192", true, ""), ("128 kbps", "128", true, "") },
                    work.DownloadAudioQuality, v => work.DownloadAudioQuality = v);
        }
        if (tools != null)
        {
            string sub = tools.Busy ? tools.Status : tools.Ready ? $"{tools.Summary()} · {tools.Bytes / 1_000_000} MB · checked daily"
                : tools.Declined ? "Removed. They come back (about 130 MB) when you download, convert or record" : "Not here yet. Isola gets them on its own (about 130 MB)";
            // installed, they're kept up to date with Isola (About -> Check for updates); the button is for getting them
            if (tools.Ready && !tools.Busy) Unlisted(() => LabeledRow(L, "dltools", "yt-dlp, FFmpeg and QuickJS", sub, 20, 52, ToolsHelp));
            else Button(L, "dltools", "yt-dlp, FFmpeg and QuickJS", sub, "Get them now", () => { _ = tools.CheckAsync(true); dirty = true; }, tools.Busy,
                ToolsHelp);
            if (tools.Busy && tools.Progress >= 0)
            {
                var bar = new Box(L.X + 4, L.Y - 6, L.W - 8, 3);
                canvas.Fill(bar, Col.White.A(0.08f), 1.5f);
                canvas.Fill(new Box(bar.X, bar.Y, bar.W * (float)tools.Progress, bar.H), Col.Hex(0x0a84ff), 1.5f);
                L.Y += 4;
            }
            RemoveTools(L, tools, ". They come back when something needs them");
        }
        if (dl != null)
        {
            int n = dl.Jobs.Count(j => !j.Active);
            Button(L, "dlhist", "History", n == 0 ? "Nothing yet" : n == 1 ? "1 download or conversion" : $"{n} downloads and conversions", "Clear", () => { dl.ClearHistory(); dirty = true; });
        }
        L.Note("Download only what you have the right to keep.");
    }

    /// <summary>
    /// The memory line, read once a second: reading it takes a snapshot of every process on the computer (about
    /// 7 ms), and on every frame it made a scroll down the About page miss refreshes.
    /// </summary>
    string memLine; double memAt = double.NegativeInfinity;
    internal int MemReadsForTest;
    string MemoryLine()
    {
        if (memLine != null && Ui.Clock.Now - memAt < 1 && Ui.Clock.Now >= memAt) return memLine;
        memAt = Ui.Clock.Now; MemReadsForTest++;
        using var proc = System.Diagnostics.Process.GetCurrentProcess();
        return memLine = $"{proc.WorkingSet64 / 1048576.0:0} MB working set, {proc.PrivateMemorySize64 / 1048576.0:0} MB private";
    }

    void About(Layout L)
    {
        L.Header("Isola");
        var b = L.Row(106);
        VersionLine(b.X + 20, b.Y + 12);
        AuthorLine(b.X + 20, b.Y + 34);
        canvas.Text($"GPU: {Gfx.AdapterName}  ·  Memory: {MemoryLine()}", new Box(b.X + 20, b.Y + 58, b.W - 36, 18), 11.5f, Col.White.A(0.55f));
        canvas.Text($"Data folder: {Services.OutsidePackage.Outside(Paths.Home)}", new Box(b.X + 20, b.Y + 78, b.W - 36, 18), 11.5f, Col.White.A(0.55f));
        Unlisted(() => Button(L, "sponsor", "Support Isola", "It's free and open source. A one-time or monthly sponsorship on GitHub keeps it going", "Sponsor", () => Services.Shell.Open(SponsorPage)));
        L.Header("Updates");
        if (Packaging.IsStore && svc.StoreUpdates?.Available == true)
            Button(L, "updstore", "Update available", (svc.StoreUpdates.AvailableVersion is { } sv ? $"Isola {Updater.Short(sv)}" : "A new version") + " is ready in the Microsoft Store", "Update", () => Services.Shell.Open(StoreUpdates.ProductPage));
        else if (Packaging.IsStore)
            Unlisted(() => Button(L, "updstore", "Updates", "The Microsoft Store keeps Isola up to date", "Open Store", () => Services.Shell.Open(StoreUpdates.ProductPage)));
        else
        {
            Toggle(L, "autoupd", "Update automatically", svc.Updates?.Status ?? "", work.AutoUpdate, v => work.AutoUpdate = v);
            // Isola, and the download tools when they're installed (never fetched here for the first time)
            Button(L, "updnow", "Check for updates", $"{(svc.Tools?.Ready == true ? "Isola" : "Running")} v{(svc.Updates != null ? Updater.Short(svc.Updates.Current) : "?")}{(svc.Tools?.Ready == true ? " and the download tools" : "")}", "Check now",
                () => { checkAt = Ui.Clock.Now; apply(work.Clone()); _ = svc.Updates?.CheckAsync(true); if (svc.Tools?.Ready == true) _ = svc.Tools.CheckAsync(true); },
                svc.Updates?.Busy == true || svc.Tools?.Busy == true || Spinning(checkAt));
        }
        L.Header("Logs");
        if (Signed.Can) Toggle(L, "crashes", "Send crash reports", "When Isola crashes or an antivirus stops it: the error, its log and your computer's specs, with anything personal removed", work.CrashReports, v => work.CrashReports = v);
        Unlisted(() => Button(L, "log", "Log file", Services.OutsidePackage.Outside(Paths.LogFile), "Open log", () => { Log.Flush(); Services.Shell.Open(Paths.LogFile); }));
        Unlisted(() => Button(L, "folder", "Data folder", "Settings, notes, shelf and logs", "Open folder", () => Services.Shell.Open(Paths.Home)));
        L.Header("Reset");
        ResetRow(L);
        L.End();
    }

    float bodyBlur;
    internal float BodyBlurForTest => bodyBlur;

    // ---- every setting back to its default: a popup asks first, and it can be taken back after ----
    Config beforeReset; bool resetOpen;
    string resetFor;   // what was searched when it was asked: another search takes the popup away with its row
    /// <summary>What the confirm popup asks (reset, or forgetting what search learned): one popup, the same for both.</summary>
    (string title, string text, string yes, Action act) confirm;

    void Ask(string title, string text, string yes, Action act)
    {
        confirm = (title, text, yes, act);
        focusField = null; helpOpen = null; choiceOpen = null; resetOpen = true; resetFor = searchBox.Text; ux.Forget("reset:in"); dirty = true;
    }
    internal string ConfirmTitleForTest => resetOpen ? confirm.title : null;

    void ResetRow(Layout L)
    {
        if (beforeReset != null)
            Button(L, "reset", "Settings reset to default", "Changed your mind? This puts them back as they were", "Undo", () =>
            {
                work = beforeReset; Changed(); themeView = -1;
            });
        else
            Button(L, "reset", "Reset to default", "Every setting as it first was. Connections, notes, the shelf, pins and history stay", "Reset", () =>
                Ask("Reset every setting?", "Everything goes back to how it first was. Your connections, notes, the shelf, pinned apps and history stay. You can undo it right after.",
                    "Reset", ResetNow));
    }

    void ResetNow()
    {
        resetOpen = false; Ui.Cancel(ref saveTimer);
        var was = work.Clone();
        work = Config.Reset(work); Changed(); themeView = -1;
        beforeReset = was;
        Log.I("settings", "reset to default");
    }

    /// <summary>"Reset every setting?" (or another question <see cref="Ask"/> puts), over the page (blurred behind it, as for the release notes). Cancel, Esc or a click beside it leaves everything alone.</summary>
    void ResetPopover(float W, float H)
    {
        float a = ux.AnimFrom("reset:in", 0, resetOpen ? 1 : 0, SpringSpec.Content);
        if (a < 0.01f) return;
        var content = new Box(220, 0, W - 220, H);
        if (resetOpen)
        {
            var away = ux.Add("reset:away", content, () => { resetOpen = false; dirty = true; }, 0, CursorKind.Arrow); away.Covers = true;
            away.Wheel = (_, _) => { };   // the page under it stays where it is
        }
        canvas.Fill(content, Col.Black.A(0.28f * a));
        var (title, text, yes, act) = confirm;
        if (title == null) return;
        const float pad = 24, r = 18, bh = 36;
        float cw = Math.Min(380, content.W - 64), tw = cw - 2 * pad;
        float th = WrappedH(text, 13, tw);
        var card = Box.Centered(content.CX, H / 2, cw, pad + 24 + 8 + th + 22 + bh + 18);
        var oldT = canvas.Transform;
        canvas.Transform = System.Numerics.Matrix3x2.CreateScale(0.97f + 0.03f * a, new System.Numerics.Vector2(card.CX, card.CY)) * oldT;
        canvas.Push(null, a);
        PopupCard(card);
        if (resetOpen) ux.Add("reset:card", card, () => { }, r, CursorKind.Arrow);
        canvas.Text(title, new Box(card.X + pad, card.Y + pad - 2, tw, 24), 17, Col.White, FontWeight.SemiBold);
        canvas.Text(text, new Box(card.X + pad, card.Y + pad + 30, tw, th + 4), 13, Col.White.A(0.65f), FontWeight.Normal, HAlign.Left, VAlign.Top, true);
        // two equal buttons across the card, the one that does it on the right
        float bw = (cw - 2 * 18 - 10) / 2, by = card.Bottom - 18 - bh;
        void PopButton(string id, Box b, string label, Color4 fill, Color4 hover, Action click)
        {
            if (resetOpen) ux.Add(id, b, click, bh / 2);
            var bb = b.Scale(1 - 0.03f * ux.PressT(id));
            canvas.Fill(bb, Col.Mix(fill, hover, ux.HoverT(id)), bb.H / 2);
            canvas.Text(label, bb, 13, Col.White, FontWeight.SemiBold, HAlign.Center, VAlign.Middle);
        }
        PopButton("reset:cancel", new Box(card.X + 18, by, bw, bh), "Cancel", Col.White.A(0.1f), Col.White.A(0.17f), () => { resetOpen = false; dirty = true; });
        PopButton("reset:yes", new Box(card.Right - 18 - bw, by, bw, bh), yes, Col.Hex(0xd93a30), Col.Hex(0xec4a40), () => { resetOpen = false; dirty = true; act?.Invoke(); });
        canvas.Pop();
        canvas.Transform = oldT;
    }

    internal const string Author = "Scriptily", RepoPage = "https://github.com/" + Updater.Repo,
        SponsorPage = "https://github.com/sponsors/Scriptily?frequency=one-time&sponsor=Scriptily";

    static string Running => Updater.Short(typeof(App).Assembly.GetName().Version ?? new Version(1, 0, 0));

    /// <summary>"Version 1.8.1", the number a link to what's new (the release notes, in a popup on this page).</summary>
    void VersionLine(float x, float y)
    {
        const string lead = "Version ";
        const float size = 13.5f;
        string v = Running;
        float lw = canvas.Measure(lead, size, FontWeight.SemiBold).w, vw = canvas.Measure(v, size, FontWeight.SemiBold).w;
        canvas.Text(lead, new Box(x, y, lw + 4, 20), size, Col.White, FontWeight.SemiBold);
        var num = new Box(x + lw, y, vw, 20);
        ux.Add("about:version", num.Inset(-8, -6), OpenNotes, 6).Tooltip = "What's new";
        float h = ux.HoverT("about:version");
        var color = Col.Mix(Col.Hex(0x0a84ff), Col.Hex(0x64b5ff), h);
        canvas.Text(v, new Box(num.X, num.Y, vw + 4, num.H), size, color, FontWeight.SemiBold);
        if (h > 0.01f) canvas.Fill(new Box(num.X, num.Bottom - 1.5f, vw * h, 1.25f), color, 0.6f);
    }

    // ---- what's new: every release's changelog, from GitHub, over the About page ----
    bool notesOpen, notesJump;
    Vortice.Direct2D1.ID2D1CommandList notesBackdrop; float backdropW, backdropH, backdropEndY;
    float notesScroll, notesScrollTarget, notesContentH;
    Box notesCard, notesView;
    readonly Dictionary<(string, float), float> notesHeights = new();
    double notesRetryAt = -10;

    void OpenNotes()
    {
        notesOpen = true; notesJump = true; notesScroll = notesScrollTarget = 0;
        ux.Snap("notes:scroll", 0); ux.Forget("notes:in");
        helpOpen = null; choiceOpen = null; dirty = true;
        _ = svc.Releases?.LoadAsync();
    }

    float NotesMax() => Math.Max(0, notesContentH - notesView.H);

    float WrappedH(string text, float size, float w)
    {
        if (notesHeights.TryGetValue((text, w), out var h)) return h;
        if (notesHeights.Count > 4000) notesHeights.Clear();
        return notesHeights[(text, w)] = canvas.Measure(text, size, FontWeight.Normal, w, true).h;
    }

    /// <summary>
    /// The release notes, in a card over the page (which blurs behind it). It closes with a click beside
    /// it, its close button, Esc or another tab; the paused-feedback notice is a different thing and stays.
    /// </summary>
    void NotesPopover(float W, float H)
    {
        // from 0 when it opens: a spring made fresh starts at its target, and the popup appeared at once
        float a = ux.AnimFrom("notes:in", 0, notesOpen ? 1 : 0, SpringSpec.Content);
        if (a < 0.01f) return;
        var notes = svc.Releases;
        var content = new Box(220, 0, W - 220, H);
        if (notesOpen)
        {
            var away = ux.Add("notes:away", content, () => { notesOpen = false; dirty = true; }, 0, CursorKind.Arrow); away.Covers = true;
            away.Wheel = (_, _) => { };   // the page under it stays where it is
        }
        canvas.Fill(content, Col.Black.A(0.28f * a));
        float cw = Math.Min(600, content.W - 64), ch = Math.Min(H - 64, 600);
        notesCard = Box.Centered(content.CX, H / 2, cw, ch);
        // the whole card scales as one picture, laid out at its full size: scaling its box made the text reflow
        // to the narrower width and drift as it opened and closed
        var card = notesCard;
        var oldT = canvas.Transform;
        float sc = 0.97f + 0.03f * a;
        canvas.Transform = System.Numerics.Matrix3x2.CreateScale(sc, new System.Numerics.Vector2(card.CX, card.CY)) * oldT;
        canvas.Push(null, a);
        PopupCard(card);
        if (notesOpen)
        {
            var body = ux.Add("notes:card", notesCard, () => { }, 18, CursorKind.Arrow);
            body.Wheel = (d, _) => { notesScrollTarget = Math.Clamp(notesScrollTarget - d / 120f * 90, 0, NotesMax()); dirty = true; };
        }
        canvas.Text("What's new", new Box(card.X + 24, card.Y + 18, card.W - 100, 24), 17, Col.White, FontWeight.SemiBold);
        canvas.Text("The changelog of each release, from GitHub", new Box(card.X + 24, card.Y + 42, card.W - 100, 18), 11.5f, Col.White.A(0.5f), FontWeight.Medium);
        // close: a 28 px circle with a 44 px target
        var xb = Box.Centered(card.Right - 34, card.Y + 34, 28, 28);
        if (notesOpen) ux.Add("notes:close", xb.Inset(-8), () => { notesOpen = false; dirty = true; }, 22).Tooltip = "Close";
        float xh = ux.HoverT("notes:close");
        canvas.Fill(xb, Col.White.A(0.08f + 0.08f * xh), 14);
        canvas.Icon(Glyph.Close, xb.CX, xb.CY, 10, Col.White.A(0.75f + 0.25f * xh));
        canvas.Fill(new Box(card.X, card.Y + 72, card.W, 1), Col.White.A(0.08f));
        notesView = new Box(notesCard.X, notesCard.Y + 73, notesCard.W, notesCard.H - 73 - 50);
        var view = new Box(card.X, card.Y + 73, card.W, card.H - 73 - 50);
        // footer: the whole page on GitHub
        canvas.Fill(new Box(card.X, card.Bottom - 50, card.W, 1), Col.White.A(0.08f));
        var gh = new Box(card.X + 24, card.Bottom - 50, 200, 50);
        const string ghText = "All releases on GitHub";
        float gw = canvas.Measure(ghText, 12.5f, FontWeight.SemiBold).w;
        if (notesOpen) ux.Add("notes:github", new Box(gh.X - 8, gh.CY - 14, gw + 16, 28), () => Services.Shell.Open(RepoPage + "/releases"), 6).Tooltip = "github.com/" + Updater.Repo + "/releases";
        float gh2 = ux.HoverT("notes:github");
        var link = Col.Mix(Col.Hex(0x0a84ff), Col.Hex(0x64b5ff), gh2);
        canvas.Text(ghText, new Box(gh.X, gh.Y, gw + 4, gh.H), 12.5f, link, FontWeight.SemiBold);
        if (gh2 > 0.01f) canvas.Fill(new Box(gh.X, gh.CY + 8, gw * gh2, 1.25f), link, 0.6f);

        var list = notes?.Releases;
        double now = Ui.Clock.Now;
        if (list == null)
        {
            if (notes?.Error is { } err && !notes.Loading && !Spinning(notesRetryAt))
            {
                canvas.Fill(Box.Centered(view.CX, view.CY - 44, 40, 40), Col.Hex(0xff9f0a, 0.16f), 12);
                canvas.Icon(Glyph.Warning, view.CX, view.CY - 44, 17, Col.Hex(0xffb340));
                canvas.Text("Couldn't load the changelog", new Box(view.X + 24, view.CY - 14, view.W - 48, 22), 14, Col.White, FontWeight.SemiBold, HAlign.Center);
                canvas.Text(err, new Box(view.X + 40, view.CY + 10, view.W - 80, 36), 12, Col.White.A(0.6f), FontWeight.Normal, HAlign.Center, VAlign.Top, true);
                var again = Box.Centered(view.CX, view.CY + 66, 130, 34);
                if (notesOpen) ux.Add("notes:retry", again, () => { notesRetryAt = Ui.Clock.Now; dirty = true; _ = notes.LoadAsync(true); }, 17);
                canvas.Fill(again, Col.White.A(0.1f + 0.08f * ux.HoverT("notes:retry")), 17);
                canvas.Text("Try again", again, 13, Col.White, FontWeight.SemiBold, HAlign.Center, VAlign.Middle);
            }
            else
            {
                // loading: the shape of a release while it arrives
                float y = view.Y + 22;
                for (int r = 0; r < 2; r++)
                {
                    Paint.Skeleton(canvas, new Box(view.X + 24, y, 64, 14), 5, now, 1);
                    Paint.Skeleton(canvas, new Box(view.X + 24, y + 30, 46, 9), 4, now, 0.8f);
                    for (int k = 0; k < 3; k++) Paint.Skeleton(canvas, new Box(view.X + 42, y + 52 + k * 24, (view.W - 84) * (0.92f - 0.17f * ((k + r) % 3)), 10), 5, now, 0.8f);
                    y += 140;
                }
            }
            canvas.Pop();
            canvas.Transform = oldT;
            return;
        }

        notesScroll = ux.Anim("notes:scroll", notesScrollTarget, SpringSpec.Scroll, 0.05);
        // the scroll bar first: it lets the text glide while the list moves (drawn after, the text hopped a pixel at a time)
        Paint.ScrollBar(canvas, ux, "notes", new Box(view.X, view.Y, view.W - 4, view.H), notesScroll, notesScrollTarget, notesContentH, 1, v => { notesScrollTarget = v; dirty = true; }, "notes:scroll");
        canvas.FadeScroll(view, notesScroll, notesContentH - view.H, 20);
        bool Seen(float y0, float hh) => y0 + hh > view.Y - 10 && y0 < view.Bottom + 10;   // only what's in view is drawn
        float x = view.X + 24, w = view.W - 48, top = view.Y + 18 - notesScroll, yy = top;
        string running = Running;
        float jumpTo = -1;
        if (list.Count == 0) canvas.Text("No releases yet.", new Box(x, yy, w, 20), 12.5f, Col.White.A(0.6f));
        for (int r = 0; r < list.Count; r++)
        {
            var rel = list[r];
            if (r > 0) { if (Seen(yy, 1)) canvas.Fill(new Box(x, yy, w, 1), Col.White.A(0.07f)); yy += 18; }
            bool mine = rel.Version == running;
            if (mine) jumpTo = yy - top;
            if (!Seen(yy, 30)) goto body;
            float vw = canvas.Measure(rel.Version, 15, FontWeight.SemiBold).w;
            canvas.Text(rel.Version, new Box(x, yy, vw + 4, 22), 15, Col.White, FontWeight.SemiBold);
            if (mine)
            {
                const string tag = "This version";
                float tw = canvas.Measure(tag, 10.5f, FontWeight.SemiBold).w + 16;
                var pill = new Box(x + vw + 10, yy + 2, tw, 18);
                canvas.Fill(pill, Col.Hex(0x0a84ff, 0.2f), 9);
                canvas.Text(tag, pill, 10.5f, Col.Hex(0x64b5ff), FontWeight.SemiBold, HAlign.Center, VAlign.Middle);
            }
            if (rel.Date != default)
                canvas.Text(Dates.MonthDay(rel.Date.ToLocalTime(), shortMonth: false, year: true), new Box(x, yy, w, 22), 11.5f, Col.White.A(0.45f), FontWeight.Medium, HAlign.Right);
            body:
            yy += 30;
            if (rel.Sections.Count == 0) { if (Seen(yy, 18)) canvas.Text("No changelog for this release.", new Box(x, yy, w, 18), 12, Col.White.A(0.5f)); yy += 26; }
            foreach (var sec in rel.Sections)
            {
                if (Seen(yy, 16)) canvas.Text(sec.Heading.ToUpperInvariant(), new Box(x, yy, w, 16), 10.5f, Col.White.A(0.5f), FontWeight.Bold);
                yy += 20;
                foreach (var item in sec.Items)
                {
                    float th = WrappedH(item, 12.5f, w - 18);
                    // only what's in view is drawn; the rest is measured
                    if (yy + th > view.Y - 10 && yy < view.Bottom + 10)
                    {
                        canvas.Fill(Box.Centered(x + 4, yy + 9, 4, 4), Col.White.A(0.45f), 2);
                        canvas.Text(item, new Box(x + 18, yy, w - 18, th + 2), 12.5f, Col.White.A(0.85f), FontWeight.Normal, HAlign.Left, VAlign.Top, true);
                    }
                    yy += th + 7;
                }
                yy += 8;
            }
            yy += 4;
        }
        float measured = yy - top + 18;
        if (Math.Abs(measured - notesContentH) > 0.5f) dirty = true;
        notesContentH = measured;
        // opened on a Store version a release or two behind: it starts at the installed one
        if (notesJump) { notesJump = false; if (jumpTo > 0) { notesScrollTarget = Math.Min(jumpTo, NotesMax()); ux.Snap("notes:scroll", notesScrollTarget); } }
        canvas.Unfade();
        canvas.Pop();
        canvas.Transform = oldT;
    }

    // ---- searching the settings --------------------------------------------------------------------------

    readonly TextBox searchBox = new() { Placeholder = "Search settings", MaxLength = 60 };
    bool Searching => searchBox.Text.Trim().Length > 0;
    /// <summary>A row for the search: Find is more words it's known by, searched but never shown.</summary>
    sealed record SettingEntry(int Section, string Id, string Title, string Sub, string Group, float Y, string Find = "");
    List<SettingEntry> index, collecting;
    int indexingSection = -1;
    string currentHeader, flashId;
    double flashAt;
    List<SettingsSearch.Item> lastHits = new();

    /// <summary>The box at the top of the sidebar (Ctrl+F): typing shows matching settings from every section.</summary>
    void SearchField(Canvas c, Box b, Color4 accent)
    {
        bool focused = focusField == "search";
        c.Fill(b, Col.White.A(focused ? 0.1f : 0.06f + 0.03f * ux.HoverT("f:search")), 8);
        if (focused) c.Stroke(b, accent, 8, 1.5f);
        c.Icon(Glyph.Search, b.X + 16, b.CY, 12, Col.White.A(0.55f));
        var tb = new Box(b.X + 30, b.Y, b.W - 30 - (Searching ? 28 : 10), b.H);
        // always by the box itself: its hint stays where it is when it's clicked, and Enter, which clears it as it goes
        // to a page, plays its fade then, not on the next click
        searchBox.Draw(c, tb, 13, focused, Ui.Clock.Now, accent);
        FieldZone("search", searchBox, b, 8);
        if (Searching)
        {
            var x = Box.Centered(b.Right - 15, b.CY, 22, 22);
            ux.Add("search:clear", x.Inset(-4), () => { searchBox.Set(""); dirty = true; }, 11).Tooltip = "Clear";
            c.Icon(Glyph.Close, x.CX, x.CY, 9, Col.White.A(0.5f + 0.4f * ux.HoverT("search:clear")));
        }
    }

    /// <summary>
    /// Every section laid out once off screen, to know its settings: title, description, group and where it sits.
    /// Nothing of it is drawn or clickable (its drawing is recorded and thrown away, its controls dropped).
    /// </summary>
    void BuildIndex(float width)
    {
        int z0 = ux.ZoneCount;
        var (keepFocus, keepHelp, keepChoice) = (focusField, helpOpen, choiceOpen);
        collecting = new();
        for (int i = 0; i < Sections.Length; i++)
        {
            indexingSection = i; currentHeader = null;
            var L = new Layout(this, canvas, 0, 0, width);
            string name = Sections[i].name;
            try { using var rec = canvas.Recording(() => DrawSection(L, name)); }
            catch (Exception ex) { Log.D("settings", $"couldn't index {name}: {ex.Message}"); }
        }
        index = collecting; collecting = null; indexingSection = -1; currentHeader = null;
        ux.DropZonesFrom(z0);
        (focusField, helpOpen, choiceOpen) = (keepFocus, keepHelp, keepChoice);
    }

    /// <summary>A section's rows (the search's off-screen look at them; the page itself draws them in Render).</summary>
    void DrawSection(Layout L, string name)
    {
        switch (name)
        {
            case "Appearance": Appearance(L); break;
            case "Behavior": Behavior(L); break;
            case "Live Activities": Activities(L); break;
            case "Games": GamesSection(L); break;
            case "Notifications": Notifications(L); break;
            case "Sounds": SoundsSection(L); break;
            case "Widgets": Widgets(L); break;
            case "Capture": CaptureSection(L); break;
            case "Downloads": DownloadsSection(L); break;
            case "Windows": WindowsSection(L); break;
            case "Search & Keys": Keys(L); break;
            case "Clipboard & Emoji": ClipboardSection(L); break;
            case "Home Assistant": HomeAssistantSection(L); break;
            case "Spotify": SpotifySection(L); break;
            case "About": About(L); break;
            case "Feedback": FeedbackSection(L); break;
        }
    }

    /// <summary>
    /// The settings matching the search, each shown as itself and working in place (a switch, chips, a dropdown, a
    /// slider, a text box, a button): no trip to its section. They're grouped under their sections, the section with
    /// the best match first, and the best match first within each. A row is its section's own code, drawn where the
    /// result goes with the rest of the section clipped away and not clickable, so it looks and behaves as it does
    /// there, dimmed when another setting turns it off.
    /// </summary>
    void SearchResults(Layout L)
    {
        var items = (index ?? new()).GroupBy(e => (e.Section, e.Id)).Select(g => g.First())
            .Select(e => new SettingsSearch.Item(e.Title, (e.Sub + " " + e.Find).Trim(), e.Group, Sections[e.Section].name, e)).ToList();
        lastHits = SettingsSearch.Rank(searchBox.Text, items);
        var pages = SearchPages(searchBox.Text);
        if (lastHits.Count == 0 && pages.Count == 0)
        {
            L.Note($"Nothing matches \"{searchBox.Text.Trim()}\". Try a word like sound, game, shortcut or notifications.");
            return;
        }
        // a page named like the search, to go to (Feedback, About): what's on it may not be settings
        if (pages.Count > 0)
        {
            L.Header(pages.Count == 1 ? "Page" : "Pages");
            foreach (int i in pages) PageLink(L, i);
            L.End();
        }
        if (lastHits.Count == 0) return;
        L.Note(lastHits.Count == 1 ? "1 setting" : $"{Math.Min(lastHits.Count, 30)} settings");
        L.Y += 6;
        float viewH = pageH;
        foreach (var group in lastHits.Take(30).Select(h => (SettingEntry)h.Tag).GroupBy(e => e.Section))
        {
            string name = Sections[group.Key].name;
            // where its rows are right now (a row's height, or whether it's there at all, can depend on other settings)
            var rows = RowsOf(name, L.W);
            var shown = group.Where(e => rows.ContainsKey(e.Id)).ToList();
            if (shown.Count == 0) continue;
            L.Header(name);
            foreach (var e in shown)
            {
                var rb = rows[e.Id];
                var dest = new Box(L.X, L.Y, L.W, rb.H);
                if (dest.Bottom > -40 && dest.Y < viewH + 40) ShowRow(name, rb, dest);
                L.Y += rb.H + 3;
            }
            L.Y += 11;   // a card's gap, as under a group on its page
        }
    }

    /// <summary>What's on a page besides settings, so the search can find the page by it.</summary>
    static readonly Dictionary<string, string> PageWords = new()
    {
        ["About"] = "crash reports privacy telemetry antivirus log logs version updates sponsor credits data folder",
        ["Feedback"] = "report bug feature request",
        ["Clipboard & Emoji"] = "copy paste win+v win+. kaomoji symbols",
    };

    /// <summary>The sections whose name (or what's on them) the search matches, best first (two at most).</summary>
    internal static List<int> SearchPages(string query) =>
        SettingsSearch.Rank(query, Sections.Select((s, i) => new SettingsSearch.Item(s.name, PageWords.GetValueOrDefault(s.name, ""), "", "", i)).ToList())
            .Take(2).Select(h => (int)h.Tag).ToList();

    void PageLink(Layout L, int i)
    {
        var b = L.Row(44);
        string zid = "page:" + i;
        ux.Add(zid, b, () => { searchBox.Set(""); if (focusField == "search") focusField = null; GoTo(Sections[i].name); ux.Forget("set:scroll"); }, 8);
        float hv = ux.HoverT(zid), pr = ux.PressT(zid);
        if (hv > 0.01f) canvas.Fill(b, Col.White.A(0.04f * hv), 8);
        float dx = -0.5f * pr;   // a press nudges it, as a link does
        canvas.Icon(Sections[i].glyph, b.X + 26 + dx, b.CY, 14, Col.White.A(0.8f));
        canvas.Text(Sections[i].name, new Box(b.X + 48 + dx, b.Y, b.W - 100, b.H), 13.5f, Col.White.A(0.95f), FontWeight.Medium);
        canvas.Icon(Glyph.Right, b.Right - 22 + 2 * hv, b.CY, 11, Col.White.A(0.4f + 0.4f * hv));
    }

    float pageH;   // the page's height this frame: results below it aren't drawn
    // the search's look at a section: each row's box by id (null when not looking)
    Dictionary<string, Box> measuring;
    // the result being drawn: only what falls in it is drawn and clickable (null on a section's own page)
    Box? showOnly;
    // a row is on screen unless the search is laying sections out off screen, or it's another row of a result's section
    bool OffScreen => measuring != null || collecting != null;
    bool Shown(Box b) => !OffScreen && (showOnly is not { } o || o.Contains(b.CX, b.CY));

    // each section's rows as last laid out: again when a setting changes (rows come and go), the width changes, or a second has passed
    readonly Dictionary<string, Dictionary<string, Box>> rowsOf = new();
    float rowsWidth; double rowsAt; object rowsFor;
    Dictionary<string, Box> RowsOf(string name, float width)
    {
        double now = Ui.Clock.Now;
        if (!ReferenceEquals(index, rowsFor) || width != rowsWidth || now - rowsAt > 1) { rowsOf.Clear(); rowsFor = index; rowsWidth = width; rowsAt = now; }
        if (!rowsOf.TryGetValue(name, out var rows)) rowsOf[name] = rows = MeasureSection(name, width);
        return rows;
    }

    /// <summary>A section laid out off screen (drawn into a recording and thrown away, its controls dropped): its rows' boxes.</summary>
    Dictionary<string, Box> MeasureSection(string name, float width)
    {
        int z0 = ux.ZoneCount;
        var (keepFocus, keepHelp, keepChoice) = (focusField, helpOpen, choiceOpen);
        measuring = new();
        try { using var rec = canvas.Recording(() => DrawSection(new Layout(this, canvas, 0, 0, width), name)); }
        catch (Exception ex) { Log.D("settings", $"couldn't lay out {name} for the search: {ex.Message}"); }
        var rows = measuring; measuring = null;
        ux.DropZonesFrom(z0);
        (focusField, helpOpen, choiceOpen) = (keepFocus, keepHelp, keepChoice);
        return rows;
    }

    /// <summary>One row of a section, drawn at <paramref name="dest"/> by the section's own code, everything else in it clipped away.</summary>
    void ShowRow(string name, Box row, Box dest)
    {
        int z0 = ux.ZoneCount;
        // a little past the row's sides (a focus ring, a knob's shadow), not into the next row 3 px down
        var clip = new Box(dest.X - 8, dest.Y - 1.5f, dest.W + 16, dest.H + 3);
        showOnly = clip;
        canvas.ClipRect(clip); canvas.Cull = clip;
        try { DrawSection(new Layout(this, canvas, dest.X, dest.Y - row.Y, dest.W), name); }
        catch (Exception ex) { Log.D("settings", $"couldn't show a {name} row in the search: {ex.Message}"); }
        finally { canvas.Cull = null; canvas.Unclip(); showOnly = null; }
        ux.KeepZonesWithin(z0, clip);
    }

    static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant();

    /// <summary>Opens the setting's section scrolled to it, and lights it up for a moment.</summary>
    void Reveal(SettingEntry e)
    {
        searchBox.Set(""); focusField = null;
        GoTo(Sections[e.Section].name);
        // the page's rows start 76 below its top (the title above them); the row lands a little below the top
        scrollTarget = Math.Max(0, 76 + e.Y - 120);
        flashId = e.Id; flashAt = Ui.Clock.Now;
        landOn = e.Id; landAt = null;
        dirty = true;
    }

    /// <summary>Opened to set the weather's city: its row in view, the cursor in it.</summary>
    public void EditCity() { GoTo("Widgets"); revealNext = "city"; dirty = true; }
    string revealNext;   // a row to show once the page can be measured (the next frame)

    /// <summary>"Created by Scriptily", the name a link to the project's page.</summary>
    void AuthorLine(float x, float y)
    {
        const string lead = "Created by ";
        const float size = 12.5f;
        float lw = canvas.Measure(lead, size, FontWeight.Medium).w;
        float nw = canvas.Measure(Author, size, FontWeight.SemiBold).w;
        canvas.Text(lead, new Box(x, y, lw + 4, 18), size, Col.White.A(0.7f), FontWeight.Medium);
        var name = new Box(x + lw, y, nw, 18);
        // the clickable area reaches past the word, so it's easy to hit
        ux.Add("about:author", name.Inset(-8, -6), () => Services.Shell.Open(RepoPage), 6).Tooltip = RepoPage.Replace("https://", "");
        float h = ux.HoverT("about:author");
        var color = Col.Mix(Col.Hex(0x0a84ff), Col.Hex(0x64b5ff), h);
        canvas.Text(Author, new Box(name.X, name.Y, nw + 4, name.H), size, color, FontWeight.SemiBold);
        // an underline grows in on hover, the way links say "this goes somewhere"
        if (h > 0.01f) canvas.Fill(new Box(name.X, name.Bottom - 1.5f, nw * h, 1.25f), color, 0.6f);
    }
}
