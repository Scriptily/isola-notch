using Isola.App;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Vortice.WIC;

namespace Isola.Tests;

/// <summary>
/// The icon at small sizes: the tray and the title bars get the .ico's own picture for their size (drawn without
/// the glow, which bleeds into the letter there), never the big picture shrunk or a 16 px one stretched.
/// </summary>
public static partial class Scenarios
{
    static string RepoIco()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Isola.csproj"))) dir = dir.Parent;
        True(dir != null, "project folder above " + AppContext.BaseDirectory);
        return Path.Combine(dir.FullName, "assets", "island.ico");
    }

    static int PngWidth(byte[] png)
    {
        True(png.Length > 24 && png[0] == 0x89 && png[1] == (byte)'P', "a PNG");
        return (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
    }

    [Scenario("the title bar draws the .ico's own picture for its size (16 px at 100%, 28 at 175%), not the 256 px one shrunk, whose glow hid the letter")]
    public static void TitleBarIconPicksItsSize()
    {
        byte[] ico = File.ReadAllBytes(RepoIco());
        Eq(16, PngWidth(GlassCaption.IcoFrame(ico, 16)), "100%");
        Eq(20, PngWidth(GlassCaption.IcoFrame(ico, 20)), "125%");
        Eq(28, PngWidth(GlassCaption.IcoFrame(ico, 28)), "175%: the TV");
        Eq(32, PngWidth(GlassCaption.IcoFrame(ico, 30)), "between sizes: the next one up, scaled down");
        Eq(256, PngWidth(GlassCaption.IcoFrame(ico, 400)), "bigger than any: the biggest");
        byte[] notIco = { 1, 2, 3, 4, 5, 6, 7, 8 };
        True(ReferenceEquals(notIco, GlassCaption.IcoFrame(notIco, 16)), "anything else comes back as it was");
    }

    [Scenario("the tray icon is loaded at the size the screen's scale asks for (16 at 100%, 28 at 175%, 32 at 200%), not 16 stretched by Windows")]
    public static unsafe void TrayIconAtTheScreensSize()
    {
        foreach (var (dpi, want) in new[] { (96u, 16), (120u, 20), (168u, 28), (192u, 32) })
        {
            int size = Isola.App.App.TraySize(dpi);
            Eq(want, size, $"tray size at {dpi} dpi");
            nint h = Isola.App.App.TrayIcon(size, RepoIco());
            True(h != 0, $"icon loaded at {dpi} dpi");
            True(Win32.GetIconInfo(h, out var info), "icon info");
            BITMAP bm;
            Win32.GetObjectW(info.hbmColor, sizeof(BITMAP), &bm);
            Win32.DeleteObject(info.hbmColor); Win32.DeleteObject(info.hbmMask);
            Win32.DestroyIcon(h);
            Eq(want, bm.bmWidth, $"icon's own width at {dpi} dpi");
        }
    }

    [Scenario("the shipped icon drops the glow at 32 px and under (the letter stays clear in the tray), and keeps it from 36 up")]
    public static void SmallIconsHaveNoGlow()
    {
        byte[] ico = File.ReadAllBytes(RepoIco());
        // beside the letter, a little left of its middle: the glow's teal is there in the big picture, only the
        // dark tile in the small ones
        static (int r, int g, int b) Beside(byte[] png)
        {
            Gfx.InitImaging();
            var (c, w, h) = Gfx.DecodeImage(png, frame =>
            {
                var sz = frame.Size;
                using var conv = Gfx.Wic.CreateFormatConverter();
                conv.Initialize(frame, PixelFormat.Format32bppBGRA, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom);
                var buf = new byte[sz.Width * sz.Height * 4];
                conv.CopyPixels((uint)(sz.Width * 4), buf);
                return (buf, sz.Width, sz.Height);
            });
            int x = (int)(w * 0.38f), y = (int)(h * 0.52f), i = (y * w + x) * 4;
            return (c[i + 2], c[i + 1], c[i]);
        }
        foreach (int s in new[] { 16, 20, 24, 28, 32 })
        {
            var (r, g, b) = Beside(GlassCaption.IcoFrame(ico, s));
            True(r + g + b < 120, $"{s} px: dark tile beside the letter, no glow (got {r},{g},{b})");
        }
        foreach (int s in new[] { 36, 48, 256 })
        {
            var (r, g, b) = Beside(GlassCaption.IcoFrame(ico, s));
            True(g + b > 140, $"{s} px: the glow is there (got {r},{g},{b})");
        }
    }

    [Scenario("dragging the color wheel or a brightness, size or glow slider fast shows the island the value once a frame and applies (saves) the setting once, at the end: not on every mouse move")]
    public static void FastDragsApplyOnce()
    {
        using var rig = new SettingsRig(new Hub(), new Config { GlowColors = "custom" });
        var ux = rig.W.UxForTest;
        rig.W.GoTo("Appearance"); rig.Frames(10);
        Isola.Render.Box? Find(string id) => ux.Find(id)?.Box;
        for (int i = 0; i < 40 && (Find("glowsw:0") is not { } b0 || b0.Bottom > 640); i++) { rig.W.ScrollForTest(40 * (i + 1)); rig.Frames(8); }
        var sw = Find("glowsw:2").Value;
        ClickAt(rig, sw.CX, sw.CY); rig.Frames(20);
        Eq(2, rig.W.ColorOpenForTest, "the wheel is open");

        void Drag(string zone, Func<Isola.Render.Box, int, (float x, float y)> at, string what)
        {
            var z = Find(zone).Value;
            int applies = rig.Applies, previews = rig.Previews;
            var (x0, y0) = at(z, 0);
            ux.Move(x0, y0); ux.Down(x0, y0);
            // a quick hand: five mouse moves for every frame drawn
            for (int k = 1; k <= 60; k++) { var (x, y) = at(z, k); ux.Move(x, y); if (k % 5 == 0) rig.Frame(); }
            Eq(applies, rig.Applies, $"{what}: nothing applied or saved while it moves");
            True(rig.Previews - previews is > 0 and <= 12, $"{what}: the island shown it at most once a frame ({rig.Previews - previews} for 12 frames)");
            var (xe, ye) = at(z, 60);
            ux.Up(xe, ye); rig.Frames(3);
            Eq(applies + 1, rig.Applies, $"{what}: applied once when let go");
            Eq(rig.Cfg.GlowCustom[2], rig.Shown.GlowCustom[2], $"{what}: and what's applied is what was shown");
        }
        Drag("color:wheel", (b, k) => (b.CX + MathF.Cos(k * 0.2f) * b.W * 0.4f, b.CY + MathF.Sin(k * 0.2f) * b.H * 0.4f), "the wheel");
        Drag("color:value", (b, k) => (b.X + b.W * (k % 20) / 20f, b.CY), "the brightness");
        ClickAt(rig, 300, 40); rig.Frames(30);
        True(ux.Find("s:glow") != null, "the glow's strength slider is on the page");
        Drag("s:glow", (b, k) => (b.X + b.W * (k % 20) / 20f, b.CY), "the glow's strength");
    }

    [Scenario("the color code box while the wheel is used: a drag on the wheel or the brightness takes the box out of typing and it shows the new color; Esc in the box leaves the box (showing the color in use) and keeps the wheel open, a second Esc closes it")]
    public static void HexBoxFollowsTheWheel()
    {
        using var rig = new SettingsRig(new Hub(), new Config { GlowColors = "custom" });
        var ux = rig.W.UxForTest;
        rig.W.GoTo("Appearance"); rig.Frames(10);
        Isola.Render.Box? Find(string id) => ux.Find(id)?.Box;
        for (int i = 0; i < 40 && (Find("glowsw:0") is not { } b0 || b0.Bottom > 640); i++) { rig.W.ScrollForTest(40 * (i + 1)); rig.Frames(8); }
        var sw = Find("glowsw:0").Value;
        ClickAt(rig, sw.CX, sw.CY); rig.Frames(20);
        Eq(0, rig.W.ColorOpenForTest, "the wheel is open");

        void Type(string text)
        {
            var hb = Find("f:glowhex").Value;
            ClickAt(rig, hb.CX, hb.CY); rig.Frames(2);
            Eq("glowhex", rig.W.FocusForTest, "a click in the code box types in it");
            rig.W.SetFieldForTest("glowhex", text); rig.Frames(2);
        }

        Type("#00FF00");
        Eq("#00FF00", rig.Cfg.GlowCustom[0], "a typed color is taken");
        var w = Find("color:wheel").Value;
        ux.Move(w.CX, w.CY); ux.Down(w.CX, w.CY);
        for (int k = 1; k <= 6; k++) { ux.Move(w.CX - w.W * 0.06f * k, w.CY + 4); rig.Frame(); }
        Eq(null, rig.W.FocusForTest, "a drag on the wheel ends typing in the box");
        Eq(rig.Shown.GlowCustom[0], rig.W.FieldTextForTest("glowhex"), "and the box shows the wheel's color, not what was typed");
        True(rig.Shown.GlowCustom[0] != "#00FF00", "which is a new one");
        ux.Up(w.CX - w.W * 0.36f, w.CY + 4); rig.Frames(3);

        Type("#00FF00");
        var v = Find("color:value").Value;
        ux.Move(v.CX, v.CY); ux.Down(v.CX, v.CY); ux.Move(v.X + v.W * 0.3f, v.CY); rig.Frame();
        Eq(null, rig.W.FocusForTest, "so does a drag on the brightness");
        Eq(rig.Shown.GlowCustom[0], rig.W.FieldTextForTest("glowhex"), "and the box follows it too");
        ux.Up(v.X + v.W * 0.3f, v.CY); rig.Frames(3);

        string inUse = rig.Cfg.GlowCustom[0];
        Type("#12");
        rig.W.KeyForTest(0x1B); rig.Frames(3);
        Eq(0, rig.W.ColorOpenForTest, "Esc in the box keeps the wheel open");
        Eq(null, rig.W.FocusForTest, "it leaves the box");
        Eq(inUse, rig.W.FieldTextForTest("glowhex"), "which shows the color in use, not the half-typed code");
        Eq(inUse, rig.Cfg.GlowCustom[0], "and the color is unchanged");
        rig.W.KeyForTest(0x1B); rig.Frames(30);
        Eq(-1, rig.W.ColorOpenForTest, "a second Esc closes the wheel");
    }

    [Scenario("the island following a Settings drag's glow isn't taken for a spring stuck animating at rest: the watch (and its stack trace per frame request) waits until a second after the drag")]
    public static void PreviewIsntStuckAnimation()
    {
        True(Isola.App.App.AtRestForPerf(Isola.Island.Mode.Rest, 100, double.NegativeInfinity), "resting, nothing dragged: watched");
        False(Isola.App.App.AtRestForPerf(Isola.Island.Mode.Rest, 100, 99.9), "mid-drag: not");
        True(Isola.App.App.AtRestForPerf(Isola.Island.Mode.Rest, 101.5, 100), "a second after the drag: watched again");
        False(Isola.App.App.AtRestForPerf(Isola.Island.Mode.Expanded, 100, double.NegativeInfinity), "open isn't resting");
    }

    [Scenario("starting with Windows takes one entry and writes nothing when it's already right: the task in place means no re-registering and no Run entry beside it (Defender took the pair, rewritten at every launch, for malware persistence); the Run entry only where the task can't be registered")]
    public static void AutostartOneEntryNoRewrites()
    {
        const string exe = @"C:\Users\Someone\AppData\Local\Programs\Isola\Isola.exe";
        string run = Isola.Shared.Autostart.RunCommand(exe);
        (bool task, int registers, int runWrites, string runAfter) Go(string target, string runBefore, bool canRegister = true)
        {
            int registers = 0, writes = 0; string runNow = runBefore;
            bool task = Isola.Shared.Autostart.Ensure(exe, null, () => target, _ => { registers++; return canRegister; }, () => runNow, v => { writes++; runNow = v; });
            return (task, registers, writes, runNow);
        }

        var r = Go(exe, null);
        True(r.task, "the task in place");
        Eq(0, r.registers, "a launch with the task already right registers nothing");
        Eq(0, r.runWrites, "and touches no Run entry");

        r = Go(exe.ToUpperInvariant(), run);
        Eq(0, r.registers, "the same path in other case is the same task");
        Eq(null, r.runAfter, "an older version's backup Run entry is removed");

        r = Go(null, null);
        Eq(1, r.registers, "no task: it's registered once");
        Eq(0, r.runWrites, "with no Run entry beside it");

        r = Go(@"D:\Old\Isola.exe", run);
        Eq(1, r.registers, "a task starting another copy is replaced");
        Eq(null, r.runAfter, "and the Run entry goes");

        r = Go(null, null, canRegister: false);
        False(r.task, "the task can't be registered");
        Eq(run, r.runAfter, "so the Run entry starts it instead");
        r = Go(null, run, canRegister: false);
        Eq(0, r.runWrites, "a Run entry already right isn't written again");
    }

    [Scenario("the watcher brings the island back after a crash, not after an antivirus ends it: STATUS_VIRUS_INFECTED and _DELETED aren't crashes")]
    public static void AntivirusEndIsntACrash()
    {
        False(Isola.Services.WindowsBanners.Crashed(0xC0000906), "virus infected");
        False(Isola.Services.WindowsBanners.Crashed(0xC0000907), "virus deleted");
        True(Isola.Services.WindowsBanners.Crashed(0xC0000409), "fail-fast still is");
        True(Isola.Services.WindowsBanners.Crashed(0xC0000005), "an access violation still is");
    }

    [Scenario("setup tells Explorer the program and its shortcut changed, then that icons are stale: an update with a new icon showed the old one on the taskbar (cached by path)")]
    public static void SetupRefreshesShellIcons()
    {
        var calls = new List<(uint ev, uint flags, string path)>();
        IsolaSetup.ShellIcons.Refresh(new[] { "C:/P/Isola.exe", "C:/S/Isola.lnk", null }, (e, f, p) => calls.Add((e, f, p)));
        Eq(3, calls.Count, "each file, then the icons");
        Eq("C:/P/Isola.exe|C:/S/Isola.lnk", calls[0].path + "|" + calls[1].path, "the program and its shortcut, as changed");
        True(calls[0].ev == IsolaSetup.ShellIcons.SHCNE_UPDATEITEM && (calls[0].flags & 0xFF) == IsolaSetup.ShellIcons.SHCNF_PATHW, "reported as updated paths");
        Eq(IsolaSetup.ShellIcons.SHCNE_ASSOCCHANGED, calls[2].ev, "and last, the change that drops Explorer's cached icons");
        IsolaSetup.ShellIcons.Refresh(Array.Empty<string>());   // the real call: harmless, never throws
    }

    [Scenario("a long right-to-left title opens on its first words (its right end) and slides right; a left-to-right one opens on its left and slides left; the artist goes on a right-to-left title's left")]
    public static void RtlTitlesSlideFromTheirStart()
    {
        // 300 wide in a 200 box: 100 too long
        var (h, _) = Canvas.MarqueeLayout(false, 300, 0, 200, 0);
        Eq(0f, h, "English, at rest: its first words at the box's left");
        (h, _) = Canvas.MarqueeLayout(false, 300, 0, 200, 100);
        Eq(-100f, h, "slid all the way: moved left to show its end");
        (h, _) = Canvas.MarqueeLayout(true, 300, 0, 200, 0);
        Eq(-100f, h, "right to left, at rest: its right end, where it starts, at the box's right edge");
        (h, _) = Canvas.MarqueeLayout(true, 300, 0, 200, 100);
        Eq(0f, h, "slid all the way: moved right to show its last words");

        // a 200-wide title with an 80-wide tail in a 200 box
        var (hd, tl) = Canvas.MarqueeLayout(true, 200, 80, 200, 0);
        True(hd == 0 && tl == -80, $"right to left, at rest: the title fills the box, the artist waiting off its left ({hd}, {tl})");
        (hd, tl) = Canvas.MarqueeLayout(false, 200, 80, 200, 0);
        True(hd == 0 && tl == 200, $"left to right: the artist waits off the right ({hd}, {tl})");

        Eq("Artist - ", Canvas.RtlTail(" - Artist"), "the separator faces the title");
        Eq("Detail  ", Canvas.RtlTail("  Detail"), "a gap too");
        True(Canvas.IsRtl("\u0645\u0631\u062d\u0628\u0627 \u0628\u0643"), "Arabic: right to left");
        True(Canvas.IsRtl("\u05e9\u05dc\u05d5\u05dd"), "Hebrew: right to left");
        True(!Canvas.IsRtl("Hello \u0645\u0631\u062d\u0628\u0627"), "the first letter decides");

        // drawn: the title's start is what shows first
        using var off = new Scenarios.Offscreen(400, 60);
        string title = string.Concat(Enumerable.Repeat("\u0645\u0631\u062d\u0628\u0627 \u0628\u0643\u0645 ", 8));
        off.Draw(c => c.Marquee(title, new Box(20, 10, 200, 30), 14, Col.White, Vortice.DirectWrite.FontWeight.SemiBold, 0));
        float Ink(int x0, int x1) { float sum = 0; for (int x = x0; x < x1; x++) for (int y = 12; y < 38; y++) sum += off.Pixel(x, y).r; return sum; }
        True(Ink(205, 220) > 0.5f * Ink(25, 40), $"the right edge shows text, unfaded (right {Ink(205, 220):0.0}, left {Ink(25, 40):0.0})");
    }

    // what Windows was told while YouTube played a video with two ads first (recorded from a browser, names invented)
    static MediaInfo Video(string title, string artist, double pos, double len, double at, bool playing = true) =>
        new() { SessionId = "Chrome", AppName = "Chrome", Title = title, Artist = artist, Position = pos, PositionStamp = at, Duration = len, Playing = playing };

    [Scenario("YouTube ads before a video: the video stays on the island through both, and nothing new is announced; it's the video again after the ads' session gap")]
    public static void AdsBeforeAVideoDontTakeOver()
    {
        var ads = new AdBreaks();
        var shown = Video("", "", 0, 0, 0);
        Eq(AdBreaks.Verdict.Apply, ads.Props("Chrome", shown, "Building a Lighthouse", "Harbor Notes", true, 1.5), "the video's title shows");
        shown = Video("Building a Lighthouse", "Harbor Notes", 0, 1283, 1.5);
        Eq(AdBreaks.Verdict.Hold, ads.Props("Chrome", shown, "Fresh Every Morning", "Corner Bakery", true, 4.5), "3 s later, something else: an ad, held back");
        True(!ads.Timeline("Chrome", 1283, 0, 4.6), "a read of the video's own timeline says nothing");
        True(!ads.Timeline("Chrome", 15, 0, 5), "15 s long: an ad");
        True(!ads.Expired("Chrome", 20), "and held while it plays");
        Eq(AdBreaks.Verdict.Hold, ads.Props("Chrome", shown, "Sky Racers Trailer", "Game Studio", true, 19.5), "a second ad after it: held too");
        True(!ads.Timeline("Chrome", 60, 0, 20), "60 s");
        True(!ads.Expired("Chrome", 75), "held while it plays");
        True(ads.KeepGone("Chrome", shown, true, 78), "the browser closes the ad's session: kept for the video's");
        True(ads.KeepGone("Chrome", shown, true, 85), "still waiting");
        ads.Returned("Chrome", 87);
        Eq(AdBreaks.Verdict.Back, ads.Props("Chrome", shown, "Building a Lighthouse", "Harbor Notes", true, 87.2), "the video again");
        True(!ads.Holding("Chrome"), "the hold is over");
        shown.Position = 30; shown.PositionStamp = 120; shown.Playing = false;
        Eq(AdBreaks.Verdict.Apply, ads.Props("Chrome", shown, "Next Video", "Harbor Notes", true, 400), "later, paused, choosing another video: it shows at once");
    }

    [Scenario("an ad partway through a video is held; something that cuts in but runs long, or a video ending into the next, shows")]
    public static void AdsPartwayAndRealSwitches()
    {
        var ads = new AdBreaks();
        var shown = Video("Building a Lighthouse", "Harbor Notes", 300, 1283, 100);
        ads.Props("Chrome", Video("", "", 0, 0, 0), "Building a Lighthouse", "Harbor Notes", true, 50);
        Eq(AdBreaks.Verdict.Hold, ads.Props("Chrome", shown, "Fresh Every Morning", "Corner Bakery", true, 110), "an ad at 5:10 into the video: held");
        True(!ads.Timeline("Chrome", 30, 0, 111), "30 s: an ad");
        Eq(AdBreaks.Verdict.Back, ads.Props("Chrome", shown, "Building a Lighthouse", "Harbor Notes", true, 142), "the video goes on");

        // a real switch mid-video: held only until its length shows it's no ad
        Eq(AdBreaks.Verdict.Hold, ads.Props("Chrome", shown, "Full Documentary", "Other Channel", true, 300), "another video, mid-way: held a moment");
        True(ads.Timeline("Chrome", 2400, 0, 300.6), "40 minutes long: no ad, it shows");
        True(!ads.Holding("Chrome"), "and the hold is gone");

        // never comes back: given up on, it shows
        var ads2 = new AdBreaks();
        ads2.Props("Chrome", Video("", "", 0, 0, 0), "Building a Lighthouse", "Harbor Notes", true, 0);
        Eq(AdBreaks.Verdict.Hold, ads2.Props("Chrome", Video("Building a Lighthouse", "Harbor Notes", 0, 1283, 0), "Short Clip", "Someone", true, 3), "a quick switch: held");
        True(!ads2.Expired("Chrome", 22), "not yet");
        True(ads2.Expired("Chrome", 23.1), "20 s with no length and no video back: shown");

        // near its end, the next video autoplays: no hold
        var ads3 = new AdBreaks();
        ads3.Props("Chrome", Video("", "", 0, 0, 0), "Building a Lighthouse", "Harbor Notes", true, 0);
        Eq(AdBreaks.Verdict.Apply, ads3.Props("Chrome", Video("Building a Lighthouse", "Harbor Notes", 1278, 1283, 1000), "Up Next", "Harbor Notes", true, 1004), "the last seconds: the next video shows");
        // paused, then another chosen: no hold
        Eq(AdBreaks.Verdict.Apply, ads3.Props("Chrome", Video("Up Next", "Harbor Notes", 200, 600, 1300, playing: false), "Third Video", "Harbor Notes", true, 1400), "paused: the new one shows");
        // not a browser: Spotify's next song shows at once
        var ads4 = new AdBreaks();
        ads4.Props("Spotify", Video("", "", 0, 0, 0), "Song One", "Band", false, 0);
        Eq(AdBreaks.Verdict.Apply, ads4.Props("Spotify", Video("Song One", "Band", 0, 200, 0), "Song Two", "Band", false, 3), "skipped after 3 s in Spotify: shows");
        // a session closed with no hold isn't kept
        True(!ads4.KeepGone("Spotify", Video("Song Two", "Band", 3, 200, 3), false, 10), "not a browser: closes as usual");
        True(MediaService.IsBrowser("Chrome") && MediaService.IsBrowser("MSEdge") && !MediaService.IsBrowser("Spotify.exe"), "browsers");
    }

    [Scenario("as a browser plays them: the video's session closes as its first ad starts in a session of its own, and the video's opens again after the last; the island keeps the video all along")]
    public static void AdsInSessionsOfTheirOwn()
    {
        var ads = new AdBreaks();
        var empty = Video("", "", 0, 0, 0);
        ads.Props("Edge", empty, "Building a Lighthouse", "Harbor Notes", true, 10.19);
        var shown = Video("Building a Lighthouse", "Harbor Notes", 0, 1283, 10.19);
        True(ads.KeepGone("Edge", shown, true, 10.45), "its session closes a moment after its title came: kept, for what comes next");
        True(Math.Abs(ads.GoneUntil("Edge") - 10.45 - AdBreaks.OpenGrace) < 1e-9, "for a few seconds");
        ads.Returned("Edge", 11.88);
        True(!ads.Timeline("Edge", 15, 0, 11.88), "the new session: 15 s long");
        Eq(AdBreaks.Verdict.Hold, ads.Props("Edge", shown, "Fresh Every Morning", "Corner Bakery", true, 11.88), "and something else: held");
        Eq(AdBreaks.Verdict.Hold, ads.Props("Edge", shown, "Sky Racers Trailer", "Game Studio", true, 27.1), "the second ad");
        True(!ads.Timeline("Edge", 60, 0, 27.1), "60 s");
        True(ads.KeepGone("Edge", shown, true, 87.1), "the ads' session closes");
        True(ads.KeepGone("Edge", shown, true, 94), "7 s on, still waiting (the gap measured)");
        ads.Returned("Edge", 94.5);
        True(!ads.Timeline("Edge", 1283, 0, 94.5), "the video's timeline");
        Eq(AdBreaks.Verdict.Back, ads.Props("Edge", shown, "Building a Lighthouse", "Harbor Notes", true, 94.6), "the video again: never left the island");

        // a tab closed just after opening it: kept only a moment, then gone
        var ads2 = new AdBreaks();
        ads2.Props("Edge", empty, "Building a Lighthouse", "Harbor Notes", true, 0);
        True(ads2.KeepGone("Edge", shown, true, 2), "closed 2 s in: kept a moment");
        True(ads2.KeepGone("Edge", shown, true, 4.9), "a moment");
        True(!ads2.KeepGone("Edge", shown, true, 5.1), "then gone");
        // a paused video's tab closed: gone at once
        var ads3 = new AdBreaks();
        ads3.Props("Edge", empty, "Building a Lighthouse", "Harbor Notes", true, 0);
        True(!ads3.KeepGone("Edge", Video("Building a Lighthouse", "Harbor Notes", 300, 1283, 100, playing: false), true, 200), "paused, long after it came: gone at once");
    }
}
