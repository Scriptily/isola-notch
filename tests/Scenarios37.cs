using Isola.App;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Monitor = Isola.Shell.Monitor;
using Kind = Isola.App.CaptureOverlay.Kind;

namespace Isola.Tests;

/// <summary>Capture mode's modes, screen recording's pieces and its controls, and selecting text with the mouse.</summary>
public static partial class Scenarios
{
    [Scenario("capture mode: Tab goes Screenshot, Video, GIF, Text, Color and round again; Shift+Tab goes back")]
    public static void CaptureModesCycle()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true);
        var mon = new Monitor(0, "TEST", new RECT(0, 0, 800, 600), 96);
        var o = CaptureOverlay.ForTest(Kind.Screenshot, mon, Flat(0, 0, 800, 600, 200, 200, 200), new());
        var seen = new List<Kind> { o.Mode };
        for (int i = 0; i < 5; i++) { o.NextMode(1); seen.Add(o.Mode); }
        Eq("Screenshot,Video,Gif,Text,Color,Screenshot", string.Join(",", seen), "Tab: every mode, then back to the first");
        o.NextMode(-1);
        Eq(Kind.Color, o.Mode, "Shift+Tab from the first: the last");
        True(CaptureOverlay.Records(Kind.Video) && CaptureOverlay.Records(Kind.Gif) && !CaptureOverlay.Records(Kind.Screenshot), "video and GIF record; the others don't");
    }

    [Scenario("capture mode: another capture key while it's open switches to that key's mode in place, keeping the area; the record key goes between video and GIF")]
    public static void CaptureKeysSwitchModes()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true);
        var mon = new Monitor(0, "TEST", new RECT(0, 0, 800, 600), 96);
        var o = CaptureOverlay.ForTest(Kind.Screenshot, mon, Flat(0, 0, 800, 600, 200, 200, 200), new());
        o.Editor.MoveTo(new POINT(100, 100)); o.Editor.Down(new POINT(100, 100)); o.Editor.MoveTo(new POINT(300, 250)); o.Editor.Up(new POINT(300, 250));
        var area = o.Editor.Region;
        True(area != null, "an area picked");
        True(o.Switch(Kind.Text), "the text key"); Eq(Kind.Text, o.Mode, "text");
        True(o.Switch(Kind.Video), "the record key"); Eq(Kind.Video, o.Mode, "video");
        True(o.Switch(Kind.Video), "the record key again"); Eq(Kind.Gif, o.Mode, "GIF");
        True(o.Switch(Kind.Video), "and again"); Eq(Kind.Video, o.Mode, "back to video");
        True(o.Switch(Kind.Color), "the color key"); Eq(Kind.Color, o.Mode, "color");
        True(o.Switch(Kind.Screenshot), "the screenshot key"); Eq(Kind.Screenshot, o.Mode, "screenshot");
        Eq(area, o.Editor.Region, "the area stayed through all of it");
        False(CaptureOverlay.SwitchTo(Kind.Text), "with no capture mode open, a key opens one instead (nothing to switch)");
    }

    [Scenario("capture mode: the modes sit along the top in every mode; the drawing tools only under them for a screenshot, and they don't draw in the other modes")]
    public static void CaptureModeBarAndTools()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true);
        var mon = new Monitor(0, "TEST", new RECT(0, 0, 1000, 700), 96);
        var o = CaptureOverlay.ForTest(Kind.Screenshot, mon, Flat(0, 0, 1000, 700, 220, 220, 220), new());
        (int r, int g, int b) At(int x, int y)
        {
            using var off = new Offscreen(1000, 700);
            off.Ctx.BeginDraw(); o.Render(off.Ctx); off.Ctx.EndDraw();
            return off.Pixel(x, y);
        }
        // the mode bar: 14 px down, 40 tall; the tools 8 px under it, 44 tall
        True(At(500, 34).r < 80, "the modes along the top in a screenshot");
        // most of the row under the modes is the tools' dark bar (its middle is a color dot, so not one pixel)
        int Dark(int y) { using var off = new Offscreen(1000, 700); off.Ctx.BeginDraw(); o.Render(off.Ctx); off.Ctx.EndDraw(); int n = 0; for (int x = 300; x < 700; x += 4) if (off.Pixel(x, y).r < 80) n++; return n; }
        True(Dark(84) > 60, $"the drawing tools under them ({Dark(84)} of 100 dark)");
        foreach (var k in new[] { Kind.Video, Kind.Gif, Kind.Text, Kind.Color })
        {
            o.SetMode(k);
            True(At(500, 34).r < 80, $"{k}: the modes along the top");
            True(At(500, 84).r > 100, $"{k}: no drawing tools under them");
        }
        // a drawing tool picked in Screenshot mode, then Video: a drag makes an area, not a stroke
        o.SetMode(Kind.Screenshot);
        o.Marks.Current = Annotations.Tool.Pen;
        o.SetMode(Kind.Video);
        o.Editor.Down(new POINT(200, 200)); o.Editor.MoveTo(new POINT(500, 400)); o.Editor.Up(new POINT(500, 400));
        Eq(0, o.Marks.Marks.Count, "nothing drawn");
        Eq("200,200,301,201", o.Editor.Region is RECT r ? $"{r.Left},{r.Top},{r.Width},{r.Height}" : "none", "an area to record");
        o.Editor.DoubleClick(new POINT(300, 300));
        Eq(RegionEditor.Outcome.Capture, o.Editor.Result, "a double-click inside it starts the recording");
    }

    [Scenario("recording: the area is made even (H.264 needs it), at least 16 px, and never past its screen")]
    public static void RecordAreaEven()
    {
        var scr = new RECT(-1920, 0, 0, 1080);
        string S(RECT r) => $"{r.Left},{r.Top},{r.Width},{r.Height}";
        Eq("-1800,100,300,200", S(ScreenRecorder.Even(new RECT(-1800, 100, -1499, 301), scr)), "odd width and height lose their last pixel");
        Eq("-1800,100,16,16", S(ScreenRecorder.Even(new RECT(-1800, 100, -1795, 103), scr)), "a tiny area grows to 16 x 16");
        Eq("-1920,0,1920,1080", S(ScreenRecorder.Even(new RECT(-2000, -50, 40, 1200), scr)), "an area hanging off the screen is cut to it");
        Eq("-16,1064,16,16", S(ScreenRecorder.Even(new RECT(-5, 1075, 30, 1300), scr)), "one in the corner: moved in to fit 16 x 16");
    }

    [Scenario("recording: Windows Graphics Capture takes the screen by its handle and crops from its edges; GDI takes desktop coordinates; each encoder gets its own pixel layout")]
    public static void RecordArgsPerPlan()
    {
        var mon = new RECT(-1920, 0, 0, 1080);
        var area = new RECT(-1800, 100, -1500, 300);
        string wgc = ScreenRecorder.RecordArgs(new ScreenRecorder.Plan(ScreenRecorder.Source.WindowsCapture, "h264_nvenc"), 0x1234, mon, area, true, @"C:\t\a.mkv");
        True(wgc.Contains("gfxcapture=hmonitor=4660"), "the screen by its handle");
        True(wgc.Contains("crop_left=120:crop_top=100:crop_right=1500:crop_bottom=780"), $"cropped from the screen's own edges ({wgc})");
        True(wgc.Contains("display_border=0") && wgc.Contains("capture_cursor=1"), "no yellow border; the pointer drawn");
        True(wgc.Contains("-c:v h264_nvenc") && wgc.Contains("-pix_fmt nv12"), "NVENC, in NV12");
        string gdi = ScreenRecorder.RecordArgs(new ScreenRecorder.Plan(ScreenRecorder.Source.Gdi, ScreenRecorder.Software), 0, mon, area, false, @"C:\t\a.mkv");
        True(gdi.Contains("-f gdigrab") && gdi.Contains("-offset_x -1800 -offset_y 100 -video_size 300x200") && gdi.Contains("-draw_mouse 0"), $"GDI: desktop coordinates, no pointer ({gdi})");
        True(gdi.Contains("-c:v libx264") && gdi.Contains("-pix_fmt yuv420p"), "x264 in 4:2:0");
        foreach (var e in ScreenRecorder.HardwareEncoders) True(ScreenRecorder.EncoderArgs(e, 640, 480).Contains("-c:v " + e) && ScreenRecorder.EncoderArgs(e, 640, 480).Contains("nv12"), $"{e}: its own settings, in NV12");
        True(ScreenRecorder.RemuxArgs("a.mkv", "a.mp4").Contains("-c copy"), "the MP4 is the recording copied, not encoded again");
        True(ScreenRecorder.GifArgs("a.mkv", "a.gif").Contains("palettegen") && ScreenRecorder.GifArgs("a.mkv", "a.gif").Contains("paletteuse"), "the GIF gets its own palette");
    }

    [Scenario("recording: the ways to record go hardware encoders first, then software, with Windows Graphics Capture before GDI; GDI with software is always last, so any PC can record")]
    public static void RecordPlansOrder()
    {
        string P(List<ScreenRecorder.Plan> l) => string.Join(" ", l.Select(p => (p.Source == ScreenRecorder.Source.WindowsCapture ? "W:" : "G:") + p.Encoder));
        Eq("W:h264_nvenc W:h264_amf W:libx264 G:h264_nvenc G:h264_amf G:libx264", P(ScreenRecorder.PlansFor(new[] { "h264_nvenc", "h264_amf" }, true)), "an NVIDIA and AMD laptop");
        Eq("W:h264_mf W:libx264 G:h264_mf G:libx264", P(ScreenRecorder.PlansFor(new[] { "h264_mf" }, true)), "a Snapdragon PC: Windows' own encoder");
        Eq("W:libx264 G:libx264", P(ScreenRecorder.PlansFor(Array.Empty<string>(), true)), "no hardware encoder: software");
        Eq("G:h264_qsv G:libx264", P(ScreenRecorder.PlansFor(new[] { "h264_qsv" }, false)), "no Windows Graphics Capture: GDI only");
    }

    [Scenario("recording: only Isola's own FFmpeg is used; when it isn't there, recording refuses rather than look for another one")]
    public static void RecordOnlyIsolasFfmpeg()
    {
        string missing = Path.Combine(Path.GetTempPath(), "isola-test-no-ffmpeg", "ffmpeg.exe");
        var rec = new ScreenRecorder(() => missing);
        var t = rec.StartAsync(0, new RECT(0, 0, 800, 600), new RECT(0, 0, 200, 200), ScreenRecorder.Format.Video, true, Path.GetTempPath());
        False(t.GetAwaiter().GetResult(), "nothing started");
        False(rec.Recording, "not recording");
    }

    [Scenario("recording names: by the time, .mp4 or .gif, a number added when two land in the same second")]
    public static void RecordingNames()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-test-rec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var when = new DateTime(2026, 3, 4, 5, 6, 7);
            string a = ScreenRecorder.NameFor(dir, ScreenRecorder.Format.Video, when);
            Eq("Recording 2026-03-04 05-06-07.mp4", Path.GetFileName(a), "a video");
            File.WriteAllText(a, "x");
            Eq("Recording 2026-03-04 05-06-07 (2).mp4", Path.GetFileName(ScreenRecorder.NameFor(dir, ScreenRecorder.Format.Video, when)), "the second in that second");
            Eq("Recording 2026-03-04 05-06-07.gif", Path.GetFileName(ScreenRecorder.NameFor(dir, ScreenRecorder.Format.Gif, when)), "a GIF");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Scenario("recording controls: the pill sits under the area, else over it, else inside it (the whole screen); always on screen; the frame's strips stay outside the area")]
    public static void RecordingControlsPlace()
    {
        var scr = new RECT(0, 0, 1920, 1080);
        string S(RECT r) => $"{r.Left},{r.Top},{r.Width},{r.Height}";
        Eq("610,520,300,44", S(RecordingControls.PlacePill(new RECT(560, 200, 960, 510), scr, 300, 44, 10)), "under the area, centered");
        Eq("610,936,300,44", S(RecordingControls.PlacePill(new RECT(560, 990, 960, 1070), scr, 300, 44, 10)), "no room under: over it");
        Eq("810,1016,300,44", S(RecordingControls.PlacePill(scr, scr, 300, 44, 10)), "the whole screen: inside its bottom edge");
        Eq("10,520,300,44", S(RecordingControls.PlacePill(new RECT(0, 200, 100, 510), scr, 300, 44, 10)), "near the left edge: kept on screen");
        var area = new RECT(500, 300, 900, 600);
        foreach (var e in RecordingControls.Edges(area, 3, 1, scr))
        {
            bool overlaps = e.Left < area.Right && e.Right > area.Left && e.Top < area.Bottom && e.Bottom > area.Top;
            False(overlaps, $"a frame strip ({S(e)}) stays outside an area with room around it");
        }
        // a maximized window: against the left, top and right edges. Every strip stays on this screen (the TV to its
        // right got the right-hand one) and none is off it (the left one was), each still 3 px wide
        var max = new RECT(0, 0, 1920, 1040);
        var me = RecordingControls.Edges(max, 3, 1, scr);
        foreach (var e in me)
            True(e.Left >= scr.Left && e.Top >= scr.Top && e.Right <= scr.Right && e.Bottom <= scr.Bottom && e.Width > 0 && e.Height > 0, $"on its own screen ({S(e)})");
        Eq("0,0,1920,3", S(me[0]), "top: just inside the top edge");
        Eq("0,1041,1920,3", S(me[1]), "bottom: outside, where there's room");
        Eq("0,3,3,1038", S(me[2]), "left: just inside the left edge");
        Eq("1917,3,3,1038", S(me[3]), "right: just inside the right edge, not on the next screen");
        Eq("0:07", RecordingControls.Clock(TimeSpan.FromSeconds(7.9)), "under a minute");
        Eq("12:05", RecordingControls.Clock(TimeSpan.FromSeconds(725)), "minutes");
        Eq("1:00:03", RecordingControls.Clock(TimeSpan.FromSeconds(3603)), "an hour");
    }

    [Scenario("recording controls: the pill draws its time, Stop and Discard at 100% and 200%")]
    public static void RecordingControlsDraw()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true);
        foreach (uint dpi in new uint[] { 96, 192 })
        {
            float k = dpi / 96f;
            var (w, h) = RecordingControls.PillSize(k);
            var rc = RecordingControls.ForTest(dpi, "GIF", TimeSpan.FromSeconds(83));
            using var off = new Offscreen(w, h);
            off.Ctx.BeginDraw(); rc.Render(off.Ctx); off.Ctx.EndDraw();
            var dot = off.Pixel((int)(18 * k), h / 2);
            True(dot.r > 200 && dot.g < 100, $"{dpi} dpi: the red dot ({dot})");
            var body = off.Pixel(w / 2 - (int)(20 * k), (int)(4 * k));
            True(body.r < 60, $"{dpi} dpi: a dark pill ({body})");
        }
    }

    [Scenario("text boxes: Ctrl+Backspace's DEL character isn't typed, so an emptied box shows its placeholder again")]
    public static void TextBoxIgnoresDel()
    {
        var tb = new TextBox { Placeholder = "App names" };
        foreach (var ch in "Discord") tb.Char(ch, 0);
        tb.Key(0x08, true, false, 1);   // Ctrl+Backspace: the word goes...
        tb.Char('\x7f', 1);             // ...and Windows sends DEL as a character after it
        Eq("", tb.Text, "empty, with no invisible character left in it");
    }

    [Scenario("text boxes: dragging selects, Shift+click extends, a double-click selects the word")]
    public static void TextBoxMouseSelects()
    {
        var tb = new TextBox();
        tb.Set("Discord, Teams, Zoom");
        string Sel() => tb.Text[Math.Min(tb.Anchor, tb.Caret)..Math.Max(tb.Anchor, tb.Caret)];
        // press at 9, drag to 14, release
        tb.Mouse(9, false, false, 10); tb.Mouse(12, false, false, 10.05); tb.Mouse(14, true, false, 10.1);
        Eq("Teams", Sel(), "a drag over a word selects it");
        // a click elsewhere, then Shift+click further on
        tb.Mouse(0, false, false, 20); tb.Mouse(0, true, false, 20.05);
        tb.Mouse(7, false, true, 21); tb.Mouse(7, true, true, 21.05);
        Eq("Discord", Sel(), "Shift+click extends from the caret");
        // a double-click
        tb.Mouse(17, false, false, 30); tb.Mouse(17, true, false, 30.05);
        tb.Mouse(17, false, false, 30.2); tb.Mouse(17, true, false, 30.25);
        Eq("Zoom", Sel(), "a double-click selects the word");
        // two clicks far apart in time are two clicks
        tb.Mouse(10, false, false, 40); tb.Mouse(10, true, false, 40.05);
        tb.Mouse(10, false, false, 41); tb.Mouse(10, true, false, 41.05);
        Eq("", Sel(), "slow clicks just place the caret");
    }
    [Scenario("text boxes: in a real text field zone, pressing and dragging the mouse across the words selects them; a double-click selects a word")]
    public static void TextFieldZoneDragSelects()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true);
        using var off = new Offscreen(400, 60);
        var ux = new Ux();
        var tb = new TextBox();
        tb.Set("Discord, Teams, Zoom");
        double now = 100; bool focused = false;
        var field = new Box(20, 15, 360, 30);
        void Frame() => off.Draw(c =>
        {
            ux.BeginFrame(c);
            ux.TextField("f:apps", field, tb, () => focused = true, () => now, () => false);
            tb.Draw(c, field.Inset(8, 0), 13, focused, now, Col.White);
            ux.EndFrame();
        });
        Frame();
        string Sel() => tb.Text[Math.Min(tb.Anchor, tb.Caret)..Math.Max(tb.Anchor, tb.Caret)];
        // the x of a character's leading edge, found by asking the box where each x lands
        float XOf(int index) { for (float x = field.X; x < field.Right; x += 0.5f) if (tb.IndexAt(x, field.CY) >= index) return x + 0.25f; return field.Right - 1; }
        float a = XOf(9), b = XOf(14);
        ux.Move(a, field.CY); ux.Down(a, field.CY);
        True(focused, "the press focuses the box");
        ux.Move((a + b) / 2, field.CY); Frame();
        ux.Move(b, field.CY); ux.Up(b, field.CY); Frame();
        Eq("Teams", Sel(), "a drag from before Teams to after it selects it");
        now += 1;
        float z = XOf(17) + 2;
        ux.Move(z, field.CY); ux.Down(z, field.CY); ux.Up(z, field.CY); Frame();
        now += 0.15;
        ux.Down(z, field.CY); ux.Up(z, field.CY); Frame();
        Eq("Zoom", Sel(), "a double-click selects the word");
    }
    [Scenario("settings sidebar: the selected tab's marker moves with the list as it scrolls, exactly on its tab every frame, instead of springing after it")]
    public static void SidebarMarkerRidesScroll()
    {
        var clock = new FakeClock(); Ui.Clock = clock;
        var ux = new Ux();
        const float step = 36;
        // settled on the sixth tab, the list at rest
        float y = SettingsWindow.MarkerY(ux, 80, 5, step);
        for (int i = 0; i < 120; i++) { clock.Advance(1 / 60.0); ux.Step(1 / 60.0); y = SettingsWindow.MarkerY(ux, 80, 5, step); }
        Eq(80 + 5 * step, y, "on its tab");
        // the wheel scrolls the list 50 px up: the next frame, and every one after, the marker is still on its tab
        for (int i = 0; i < 20; i++)
        {
            float top = 80 - 50 * Math.Min(1, (i + 1) / 6f);
            clock.Advance(1 / 60.0); ux.Step(1 / 60.0);
            y = SettingsWindow.MarkerY(ux, top, 5, step);
            Eq(top + 5 * step, y, $"frame {i + 1} of the scroll: on its tab");
        }
    }
    [Scenario("the island and strip stay out of Isola's own screenshots and recordings even with \"show the strip in recordings\" on; that setting only shows the strip to other recorders over a game")]
    public static void IslandOutOfOwnCaptures()
    {
        True(Isola.App.App.HideFromCaptures(captureOpen: true, recording: false, stripUp: true, stripInCaptures: true), "capture mode open over a game, the setting on: hidden");
        True(Isola.App.App.HideFromCaptures(false, recording: true, stripUp: true, stripInCaptures: true), "recording over a game, the setting on: hidden");
        True(Isola.App.App.HideFromCaptures(true, false, stripUp: false, stripInCaptures: false), "capture mode open, no game: hidden");
        False(Isola.App.App.HideFromCaptures(false, false, stripUp: true, stripInCaptures: true), "playing, the setting on, Isola not capturing: OBS sees the strip");
        True(Isola.App.App.HideFromCaptures(false, false, stripUp: true, stripInCaptures: false), "playing, the setting off: hidden");
        False(Isola.App.App.HideFromCaptures(false, false, false, false), "no game, not capturing: the island is an ordinary window");
        var strip = new Isola.App.App.StripShown();
        False(strip.Counts(0), "no strip yet"); False(strip.Look(true, 10), "it comes"); True(strip.Counts(300), "for as long as it shows, however long since a look");
        True(strip.Look(false, 301), "it goes, long after the last look");
        True(strip.Counts(301.5), "a screenshot tool coming in front of the game still takes the game without the strip");
        False(strip.Look(false, 302.1) || strip.Counts(302.1), "on the desktop with the game behind: the island is in screenshots as ever");
        True(Isola.App.App.HideFromCaptures(false, false, false, false, always: true), "hidden from screen sharing: out of every capture");
        True(Isola.App.App.HideFromCaptures(false, false, stripUp: true, stripInCaptures: true, always: true), "even with the strip asked for in recordings");
        Eq(false, new Config().HideFromSharing, "off by default");
    }
    [Scenario("capture mode closed by a press (a right-click outside the area, a double-click on it) stays, invisible, until the button is let go, so the release never reaches the app under it")]
    public static void CaptureSwallowsTheRelease()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true);
        var mon = new Monitor(0, "TEST", new RECT(0, 0, 800, 600), 96);
        foreach (var how in new[] { "right-click outside", "double-click inside" })
        {
            var o = CaptureOverlay.ForTest(Kind.Screenshot, mon, Flat(0, 0, 800, 600, 200, 200, 200), new());
            bool done = false; CaptureOverlay.Result got = null;
            o.Done = r => { done = true; got = r; };
            var held = new HashSet<int>();
            o.IsDown = vk => held.Contains(vk);
            if (how == "right-click outside")
            {
                held.Add(0x02);
                o.Editor.RightDown(new POINT(700, 500)); o.Settle();
            }
            else
            {
                o.Editor.Down(new POINT(100, 100)); o.Editor.MoveTo(new POINT(300, 200)); o.Editor.Up(new POINT(300, 200));
                held.Add(0x01);
                o.Editor.DoubleClick(new POINT(150, 150)); o.Settle();
            }
            Ui.Drain();
            False(done, $"{how}: not closed while the button is still down");
            using (var off = new Offscreen(800, 600))
            {
                off.Ctx.BeginDraw(); o.Render(off.Ctx); off.Ctx.EndDraw();
                Eq((0, 0, 0), off.Pixel(400, 300), $"{how}: the frozen screen is gone at once (nothing drawn)");
            }
            o.ReleaseTick(); Ui.Drain();
            False(done, $"{how}: still waiting");
            held.Clear();
            o.ReleaseTick(); Ui.Drain();
            True(done, $"{how}: closed once the button is up");
            if (how == "right-click outside") True(got == null, "cancelled"); else True(got?.Shot != null, "the area taken");
        }
    }
    [Scenario("capture sounds: one for each moment (shutter, recording started and stopped, text, color), each short, as loud as the island's other sounds, and none the same as another")]
    public static void CaptureSoundsRender()
    {
        Eq(5, Sounds.CaptureMoments.Length, "five moments");
        var seen = new List<(string m, double[] l)>();
        foreach (var m in Sounds.CaptureMoments)
        {
            Eq(m, Sounds.Valid(Sounds.Capture, m), $"{m}: a sound of its own, not the default");
            var (l, r) = Sounds.Decode(Sounds.Render(Sounds.Capture, 1f, m));
            double sec = l.Length / (double)48000;
            True(sec > 0.05 && sec < 1.2, $"{m}: short ({sec:0.00} s)");
            var (loud, ceiling) = Sounds.Measure(Sounds.Capture, m);
            True(ceiling ? loud <= Sounds.TargetLoudness + 0.1 : Math.Abs(loud - Sounds.TargetLoudness) < 0.1, $"{m}: as loud as the others ({loud:0.0} dB{(ceiling ? ", held by its peak" : "")})");
            foreach (var (o, ol) in seen) False(ol.Length == l.Length && ol.Zip(l).All(p => Math.Abs(p.First - p.Second) < 1e-4), $"{m} differs from {o}");
            seen.Add((m, l));
        }
        // the shutter: two blades, about 75 ms apart
        var (sl, _) = Sounds.Decode(Sounds.Render(Sounds.Capture, 1f, Sounds.Shutter));
        double Peak(int from, int to) { double p = 0; for (int i = from; i < to && i < sl.Length; i++) p = Math.Max(p, Math.Abs(sl[i])); return p; }
        int ms = 48;
        double first = Peak(0, 20 * ms), gap = Peak(50 * ms, 72 * ms), second = Peak(75 * ms, 95 * ms);
        True(first > 0.2 && second > 0.2 && gap < Math.Min(first, second) * 0.6, $"the shutter opens, then closes 75 ms later ({first:0.00}, {gap:0.00}, {second:0.00})");
        // not crunchy: little of its energy up where hiss lives (the first one, noise bursts, had 13% there)
        True(HighShare(sl, 5000) < 0.04, $"smooth, not hissy: {HighShare(sl, 5000):P1} of its energy above 5 kHz");
    }

    /// <summary>The share of a sound's energy above <paramref name="hz"/>: the difference to the next sample, which a high-pass would leave, against the whole.</summary>
    static double HighShare(double[] x, double hz)
    {
        // a one-pole high-pass at hz, then energy against the original's
        double rc = 1 / (2 * Math.PI * hz), dt = 1 / 48000.0, al = rc / (rc + dt), y = 0, prev = 0, hi = 0, all = 0;
        for (int i = 0; i < x.Length; i++) { y = al * (y + x[i] - prev); prev = x[i]; hi += y * y; all += x[i] * x[i]; }
        return all > 0 ? hi / all : 0;
    }

    [Scenario("capture sounds stay built when Settings lets go of the sounds it doesn't use, so the shutter answers the key at once")]
    public static void CaptureSoundsStayBuilt()
    {
        var oldOut = Sounds.Output; var oldSilence = Sounds.Silence;
        try
        {
            Sounds.Output = (wav, flags) => true; Sounds.Silence = () => { };
            foreach (var m in Sounds.CaptureMoments) Sounds.Warm(Sounds.Capture, m);
            Sounds.Keep(new[] { (Sounds.Notification, "bubble") });
            int built = Sounds.Built;
            foreach (var m in Sounds.CaptureMoments) Sounds.Play(Sounds.Capture, 0.6f, m);
            Eq(built, Sounds.Built, "none built again");
        }
        finally { Sounds.Output = oldOut; Sounds.Silence = oldSilence; Sounds.Stop(); Sounds.Doze(); }
    }
    [Scenario("the island comes back on top after sinking under an app's window: real windows, the island's pair pushed under an ordinary one (and a hidden window owned by the input one, as Windows' text input makes)")]
    public static void IslandResurfaces()
    {
        const uint POPUP = 0x80000000, TOOL = 0x80, NOACT = 0x08000000, TOP = 0x8;
        nint visual = Win32.CreateWindowExW(TOP | TOOL | NOACT, "Static", "visual", POPUP, -4000, -4000, 20, 20, 0, 0, 0, 0);
        nint input = Win32.CreateWindowExW(TOP | TOOL | NOACT, "Static", "input", POPUP, -4000, -4000, 20, 20, 0, 0, 0, 0);
        nint ime = Win32.CreateWindowExW(TOOL, "Static", "ime", POPUP, -4000, -4000, 20, 20, input, 0, 0, 0);   // owned, hidden
        nint app = Win32.CreateWindowExW(TOOL | NOACT, "Static", "app", POPUP, -4000, -4000, 20, 20, 0, 0, 0, 0);
        try
        {
            foreach (var h in new[] { visual, input, app }) Win32.ShowWindow(h, Win32.SW_SHOWNA);
            Eq((nint)0, Isola.Shell.Host.SunkUnder(visual), "on top to begin with");
            False(Isola.Shell.Host.Resurface(visual, input, null), "nothing to do while on top");
            // sunk: out of the band and an app's window brought above
            const uint f = Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE;
            Win32.SetWindowPos(visual, Win32.HWND_NOTOPMOST, 0, 0, 0, 0, f);
            Win32.SetWindowPos(input, Win32.HWND_NOTOPMOST, 0, 0, 0, 0, f);
            Win32.SetWindowPos(app, 0 /*HWND_TOP*/, 0, 0, 0, 0, f);
            Eq(app, Isola.Shell.Host.SunkUnder(input), "the app's window is above the island");
            // above it, but somewhere else (the other screen): it hides nothing, so the window order is left alone
            Win32.SetWindowPos(app, 0, -3000, -3000, 20, 20, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
            Eq((nint)0, Isola.Shell.Host.SunkUnder(input), "a window above that doesn't cover the island doesn't count");
            False(Isola.Shell.Host.Resurface(visual, input, null), "and the island isn't moved for it");
            Win32.SetWindowPos(app, 0, -4000, -4000, 20, 20, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
            bool? fixedIt = null;
            True(Isola.Shell.Host.Resurface(visual, input, (_, ok) => fixedIt = ok), "noticed it had sunk");
            True(fixedIt == true, "and said it's back on top");
            Eq((nint)0, Isola.Shell.Host.SunkUnder(visual), "the island's window is above the app's again");
            Eq((nint)0, Isola.Shell.Host.SunkUnder(input), "so is its input window");
            True((Win32.GetWindowLongPtr(visual, Win32.GWL_EXSTYLE) & TOP) != 0, "always-on-top again");
        }
        finally { foreach (var h in new[] { ime, app, input, visual }) Win32.DestroyWindow(h); }
    }
    [Scenario("a notice's button: it runs, and the island doesn't open its peek under the click (it looked as if the click went through); moving off and back still peeks")]
    public static void NoticeButtonDoesntPeek()
    {
        var (isl, host, clock) = NewIsland();
        clock.Advance(1, isl);
        bool ran = false;
        isl.Alert(Alerts.Screenshot(800, 600, true, "C:/x.png", null, () => ran = true));
        using var off = new Offscreen(1000, 700);
        void Step(double t) { for (double d = 0; d < t; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        Step(0.6);
        var z = isl.Ux.Find("alert:act0");
        float x = z.Box.CX, y = z.Box.CY;
        isl.MouseMove(x, y); Step(0.05);
        isl.MouseDown(x, y); Step(0.08);
        isl.MouseUp(x, y);
        True(ran, "the button ran");
        // the notice's window shape changes under the pointer: Windows sends a leave and a fresh enter
        isl.MouseLeave(); isl.MouseMove(x, y); isl.MouseMove(x + 2, y + 1);
        Step(2);
        Eq(Mode.Rest, isl.Mode, "no peek under the click");
        // off the island and back: the hover works as always
        isl.MouseLeave(); Step(0.3);
        isl.MouseMove(450, 20); Step(0.05); isl.MouseMove(452, 21);
        Step(2);
        Eq(Mode.Peek, isl.Mode, "back on it, it peeks");
    }
    [Scenario("recording quality: Smaller, Balanced and Best set every encoder's level (Balanced is what it always was), 60 fps reaches the capture, and a GIF's frame rate and width follow")]
    public static void RecordQualityArgs()
    {
        Eq(ScreenRecorder.Quality.Balanced, ScreenRecorder.ParseQuality(null), "no choice: balanced");
        Eq(ScreenRecorder.Quality.Best, ScreenRecorder.ParseQuality("BEST"), "any case");
        True(ScreenRecorder.EncoderArgs("libx264", 640, 480).Contains("-crf 23"), "balanced x264: as before");
        True(ScreenRecorder.EncoderArgs("h264_nvenc", 640, 480).Contains("-cq 23"), "balanced NVENC: as before");
        True(ScreenRecorder.EncoderArgs("libx264", 640, 480, ScreenRecorder.Quality.Best).Contains("-crf 19"), "best: sharper");
        True(ScreenRecorder.EncoderArgs("h264_nvenc", 640, 480, ScreenRecorder.Quality.Smaller).Contains("-cq 28"), "smaller: smaller");
        True(ScreenRecorder.EncoderArgs("h264_amf", 640, 480, ScreenRecorder.Quality.Best).Contains("-qp_i 18 -qp_p 20"), "AMD follows");
        True(ScreenRecorder.EncoderArgs("h264_qsv", 640, 480, ScreenRecorder.Quality.Best).Contains("-global_quality 19"), "Intel follows");
        long Rate(ScreenRecorder.Quality q, int fps) { var a = ScreenRecorder.EncoderArgs("h264_mf", 1920, 1080, q, fps); int i = a.IndexOf("-b:v ") + 5; return long.Parse(a[i..a.IndexOf(' ', i)]); }
        True(Rate(ScreenRecorder.Quality.Smaller, 30) < Rate(ScreenRecorder.Quality.Balanced, 30) && Rate(ScreenRecorder.Quality.Balanced, 30) < Rate(ScreenRecorder.Quality.Best, 30), "Windows' encoder: the bit rate follows the quality");
        True(Rate(ScreenRecorder.Quality.Balanced, 60) > Rate(ScreenRecorder.Quality.Balanced, 30), "and the frame rate");
        var mon = new RECT(0, 0, 1920, 1080); var area = new RECT(100, 100, 500, 400);
        string wgc60 = ScreenRecorder.RecordArgs(new ScreenRecorder.Plan(ScreenRecorder.Source.WindowsCapture, "h264_nvenc"), 1, mon, area, true, "a.mkv", ScreenRecorder.Quality.Best, 60);
        True(wgc60.Contains("max_framerate=60") && wgc60.Contains("fps=60") && wgc60.Contains("-cq 19"), $"60 fps and Best reach Windows' capture ({wgc60})");
        string gdi60 = ScreenRecorder.RecordArgs(new ScreenRecorder.Plan(ScreenRecorder.Source.Gdi, ScreenRecorder.Software), 0, mon, area, true, "a.mkv", ScreenRecorder.Quality.Balanced, 60, 120);
        True(gdi60.Contains("-framerate 60") && gdi60.Contains("-t 120"), "and GDI, with a time limit of what's left");
        True(ScreenRecorder.GifArgs("a.mkv", "a.gif").Contains("fps=15,scale='min(960,iw)'"), "balanced GIF: as before");
        True(ScreenRecorder.GifArgs("a.mkv", "a.gif", ScreenRecorder.Quality.Best).Contains("fps=20,scale='min(1280,iw)'"), "best GIF: smoother and wider");
        True(ScreenRecorder.GifArgs("a.mkv", "a.gif", ScreenRecorder.Quality.Smaller).Contains("fps=12,scale='min(720,iw)'"), "smaller GIF");
    }

    [Scenario("recording pause: the pieces are listed for FFmpeg's concat with forward slashes and quotes escaped, and joined by copying, not encoding again")]
    public static void RecordPiecesJoin()
    {
        string list = ScreenRecorder.JoinList(new[] { @"C:\Temp\a.mkv", @"C:\Users\O'Neil\b.mkv" });
        Eq("file 'C:/Temp/a.mkv'\nfile 'C:/Users/O'\\''Neil/b.mkv'\n", list, "one line each, in order");
        string args = ScreenRecorder.JoinArgs("list.txt", "out.mkv");
        True(args.Contains("-f concat -safe 0 -i \"list.txt\"") && args.Contains("-c copy"), $"concat, copied ({args})");
    }
}
