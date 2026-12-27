using System.Net;
using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    [Scenario("a video's session that closes while it still says playing (the pause never came, or came after): at its end the check shows its minute; part way it just goes; and a length cleared before the pause still counts as its end")]
    public static void ClosedWhilePlayingAtItsEnd()
    {
        var v = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Playing = true, Duration = 600, Position = 590, IsVideo = true };
        var (ms, clock) = EndRig(v);
        v.PositionStamp = clock.Now;
        clock.Advance(9.5);
        ms.Close(v.SessionId);
        True(v.Ended, "it had played to its end: ended");
        Eq("Chrome", ms.Current?.AppName, "the check shows");
        True(MediaShown.Showing(ms.Current, clock.Now), "in the pill");
        clock.Advance(MediaShown.EndedFor + 1);
        Eq(null, ms.Current, "and it goes after its minute");

        var half = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "Another", Playing = true, Duration = 600, Position = 200, IsVideo = true };
        var (ms2, clock2) = EndRig(half);
        half.PositionStamp = clock2.Now;
        clock2.Advance(5);
        ms2.Close(half.SessionId);
        True(!half.Ended, "closed part way: not ended");
        Eq(null, ms2.Current, "gone at once");

        // the browser clears the finished video's length first, then says it paused
        var cleared = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A third", Playing = true, Duration = 0, IsVideo = true };
        var (ms3, clock3) = EndRig(cleared);
        ms3.LengthChanged(cleared, predicted: 299.4, oldLength: 300);
        clock3.Advance(0.2);
        PauseAt(ms3, cleared, 0);
        True(cleared.Ended, "its length went at its end: ended");
        var live = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "Live", Playing = true, Duration = 0, IsVideo = true };
        var (ms4, _) = EndRig(live);
        PauseAt(ms4, live, 4000);
        True(!live.Ended, "a live stream paused hasn't ended");
    }

    [Scenario("a finished download's row says its real size; its file moved or deleted since, the size it had and that it's gone, never 1 KB")]
    public static void DownloadSizeKept()
    {
        string f = Path.Combine(Path.GetTempPath(), "isola-size-" + Guid.NewGuid().ToString("N")[..8] + ".mp4");
        File.WriteAllBytes(f, new byte[3_400_000]);
        var j = new DownloadJob { Kind = "video", Title = "A clip", Output = f, OutputBytes = 3_400_000, State = "done" };
        True(DashboardPage.Describe(j).StartsWith("MP4 · 3.4 MB · in "), DashboardPage.Describe(j));
        File.Delete(f); FileFacts.Forget(f);
        Eq("MP4 · 3.4 MB · moved or deleted", DashboardPage.Describe(j), "gone, its size kept");
        j.OutputBytes = 0;   // finished before sizes were kept
        Eq("MP4 · moved or deleted", DashboardPage.Describe(j), "gone, its size never known");
    }

    static (Island.Island isl, FakeHost host, FakeClock clock, Offscreen off, Action<double> run) Drawn(Config cfg, MediaInfo m = null, Action<Island.Island> setup = null)
    {
        var (isl, host, clock) = NewIsland(cfg);
        var lib = new FakeLrcLib { Answer = u => u.Contains("/api/get") ? (HttpStatusCode.OK, Record("Test Song", "Test Band", "Test Album", 180, Lrc, LyricsFile)) : (HttpStatusCode.OK, "[]") };
        isl.Svc.Lyrics = new LyricsService(clock, lib);
        if (m != null) isl.Svc.Media = new FakeMedia(clock) { Current = m };
        setup?.Invoke(isl);
        if (m != null && cfg.Lyrics) for (int i = 0; i < 200 && isl.Svc.Lyrics.For(m).state == LyricsService.State.Loading; i++) Thread.Sleep(10);
        var off = new Offscreen(1100, 700);
        return (isl, host, clock, off, s => { for (double k = 0; k < s - 1e-6; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } });
    }
    /// <summary>For eyeballing: a frame on a plain grey, saved where ISOLA_SHOTS points (nothing otherwise).</summary>
    static void Shot61(Island.Island isl, string name, float w = 1100, float h = 620)
    {
        if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is not { Length: > 0 } dir) return;
        using var off = new Offscreen((int)w, (int)h, 1.5f);
        off.Draw(c => { c.Fill(new Box(0, 0, w, h), Col.Gray(0.45f)); isl.Render(c); });
        off.SavePng(Path.Combine(dir, name + ".png"));
    }
    static MediaInfo TestSong() => new() { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Test Song", Artist = "Test Band", Album = "Test Album", Duration = 180, Position = 14, Playing = true };

    [Scenario("the time row on top takes no room from Now Playing's card: the buttons are as far under the tabs with it as without, so the lyrics don't come up under them (visualizer on and off)")]
    public static void TimeRowLeavesTheCardAlone()
    {
        foreach (bool bars in new[] { true, false })
        {
            (float play, float bottom, float h) Lay(bool row)
            {
                var (isl, _, _, off, run) = Drawn(new Config { StatusRow = row, MediaWaveform = bars }, TestSong());
                using (off)
                {
                    run(0.5); isl.Expand(isl.P.Dashboard.TabIndex("media")); run(2.5);
                    if (row) Shot61(isl, "np-" + (bars ? "bars" : "nobars"), 900);
                    var strip = isl.Ux.Find("tab:wheel").Box; var p = isl.Ux.Find("play").Box;
                    return (p.Y - strip.Bottom, isl.Shape.Bottom - p.Bottom, isl.Shape.H);
                }
            }
            var with = Lay(true); var without = Lay(false);
            Near(without.play, with.play, 0.6, $"the play button as far under the tabs (bars {bars})");
            Near(without.bottom, with.bottom, 0.6, $"and as much room below it for the lyrics (bars {bars})");
        }
    }

    [Scenario("moving between tabs of different heights, forward and back, the tab on its way out keeps every control where it was until it's gone (all tabs; Now Playing with lyrics)")]
    public static void OutgoingTabHoldsStill()
    {
        var cfg = new Config { Downloads = true, Shelf = true, Clipboard = true, Timer = true, Notes = true };
        string home = Path.Combine(Path.GetTempPath(), "isola-out-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(home);
        var (isl, _, clock, off, run) = Drawn(cfg, TestSong(), i =>
        {
            i.Svc.Perf = new PerfService(new FakePerf());
            i.Svc.Shelf = new ShelfStore(Path.Combine(home, "shelf.json"));   // empty: its buttons sit at the bottom
            i.Svc.Notes = new NotesStore(Path.Combine(home, "notes.json"));
            i.Svc.Downloads = new Downloads(Path.Combine(home, "downloads.json"), new DownloadTools(home, i.Clock));
            for (int k = 0; k < 4; k++) i.Svc.Downloads.Jobs.Add(new DownloadJob { Kind = k % 2 == 0 ? "video" : "convert", Title = "Clip " + k, State = "done", Output = Path.Combine(home, $"clip{k}.mp4"), Finished = DateTime.Now });
            i.Svc.Timer = new CountdownTimer(i.Clock);
        });
        using (off)
        {
            run(0.5); isl.Expand(isl.P.Dashboard.TabIndex("media")); run(2.5);
            var ids = isl.P.Dashboard.TabIds.Where(x => x != "recent").ToList();
            True(ids.Count >= 6, $"tabs to go through ({string.Join(", ", ids)})");
            var seen = new HashSet<float>(); int checkedZones = 0;
            List<(string id, Box b)> before = null;
            isl.P.Dashboard.DrewOut = (tab, ux) =>
            {
                foreach (var z in ux.DrawnForTest)
                {
                    int at = before.FindIndex(x => x.id == z.Id);
                    if (at < 0) continue;
                    checkedZones++;
                    Near(before[at].b.Y, z.Box.Y, 0.6, $"{tab}: {z.Id} holds its place");
                    Near(before[at].b.H, z.Box.H, 0.6, $"{tab}: {z.Id} keeps its height");
                }
            };
            foreach (var go in ids.Skip(1).Concat(ids.AsEnumerable().Reverse().Skip(1)))
            {
                before = isl.Ux.LiveForTest.Select(z => (z.Id, z.Box)).ToList();
                int dir = ids.IndexOf(go) > ids.IndexOf(isl.P.Dashboard.CurrentTabId) ? 1 : -1;
                isl.P.Dashboard.Swipe(isl, dir);
                Eq(go, isl.P.Dashboard.CurrentTabId, "the next one");
                run(1.6);
                seen.Add(MathF.Round(isl.Shape.H));
            }
            True(seen.Count >= 3, $"of different heights ({string.Join(", ", seen)})");
            True(checkedZones > 50, $"controls looked at on the way out ({checkedZones})");
        }
    }

    [Scenario("the performance strip with everything on fits its window, whole, on a wide screen and a narrow one; with one reading it's still wide enough for the song or the notification hanging under it, in both styles")]
    public static void StripFitsAndHolds()
    {
        foreach (float win in new[] { 1080f, 900f, 760f })
        {
            var cfg = new Config { StripItems = PerfStrip.Items.ToList(), StripGraphs = true, Style = "notch" };
            var (isl, host, clock) = NewIsland(cfg);
            host.Width = win;
            var src = new FakePerf { Next = new PerfSample { Cpu = 0.3, Gpu = 0.4, Ram = 0.5, CpuTemp = 60, GpuTemp = 55, Down = 1000, Up = 500, Fps = 120 } };
            src.Next.Gpus.Add(new GpuUse("0", "Card", 0.4, 55, 3e9, 8e9, 0)); src.Next.Battery = new BatteryReading(80, false, false, -20, 0, 0, 0);
            isl.Svc.Perf = new PerfService(src); isl.Svc.Perf.Apply(src.Read());
            isl.SetStrip(true, true, "Some Game"); clock.Advance(2, isl);
            var (cols, gap, scale, total) = PerfStrip.Layout(isl);
            Shot61(isl, "strip-all-" + win, win, 90);
            True(cols.Count >= 10, $"every reading is there ({cols.Count})");
            True(isl.Shape.W + 2 * Island.Island.UnderEar <= win, $"{win}: the strip and its ears are inside the window ({isl.Shape.W:0})");
            Near(total / scale, PerfStrip.Pad * 2 + cols.Sum(c => c.w) + gap * (cols.Count - 1), 1, $"{win}: the readings fill the strip exactly");
            if (win >= 1080) True(scale > 0.999f, "a wide screen: full size");
            True(scale > 0.65f, $"{win}: still readable ({scale:0.00})");
        }
        foreach (var style in new[] { "notch", "pill" })
        {
            var (isl, _, clock) = NewIsland(new Config { StripItems = new() { "time" }, Style = style });
            isl.Svc.Perf = new PerfService(new FakePerf());
            isl.SetStrip(true, true, "Some Game"); clock.Advance(2, isl);
            float alone = isl.Shape.W;
            void Holds(string what)
            {
                using var off = new Offscreen(1100, 700);
                for (int i = 0; i < 90; i++)
                {
                    clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c));
                    var u = isl.UnderBoxForTest; if (u.W <= 0) continue;
                    if (style == "notch") True(u.W + 2 * (Island.Island.UnderEar + isl.Shape.H / 2) <= isl.Shape.W + 1, $"{what}: hangs from the flat of the strip ({u.W:0} under {isl.Shape.W:0}, frame {i})");
                }
                Shot61(isl, $"strip-one-{style}-{what.Replace(' ', '-')}", 900, 130);
                True(isl.UnderBoxForTest.W > 200, $"{style}, {what}: there ({isl.UnderBoxForTest.W:0})");
                True(isl.Shape.W >= isl.UnderBoxForTest.W, $"{style}, {what}: the strip is at least as wide ({isl.Shape.W:0} over {isl.UnderBoxForTest.W:0})");
            }
            isl.Svc.Media = new FakeMedia(clock) { Current = TestSong() }; isl.ActivityChanged();
            Holds("a song");
            isl.Alert(new Alert { Key = "n", Kind = "notification", Title = "Sam", Subtitle = "A long message that runs on and on", Seconds = 5 });
            Holds("a notification");
            isl.Svc.Media = null; isl.ActivityChanged(); clock.Advance(9, isl);
            Near(alone, isl.Shape.W, 1, $"{style}: nothing under it, its own width again");
        }
    }

    [Scenario("a finished build in publish\\ uses the app's own settings, like an installed copy; only a build under bin\\ uses the project folder's")]
    public static void OnlyDevelopmentBuildsUseTheProjectFolder()
    {
        string root = Path.Combine(Path.GetTempPath(), "isola-home-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            foreach (var d in new[] { @"bin\Release\net10.0\win-x64", @"publish\test-build" }) Directory.CreateDirectory(Path.Combine(root, d));
            File.WriteAllText(Path.Combine(root, "Isola.csproj"), "<Project/>");
            Eq(root, Paths.DevelopmentHome(new DirectoryInfo(Path.Combine(root, @"bin\Release\net10.0\win-x64"))), "a development build");
            Eq(null, Paths.DevelopmentHome(new DirectoryInfo(Path.Combine(root, @"publish\test-build"))), "a finished one");
            Eq(null, Paths.DevelopmentHome(new DirectoryInfo(Path.GetTempPath())), "anywhere else");
        }
        finally { Directory.Delete(root, true); }
    }

    [Scenario("the download tools come by themselves: seconds after a start without them, updating automatically on or off, again in ten minutes after a failure, not on a metered connection or with downloads off; removed in Settings they stay gone, over restarts too, until something needs them")]
    public static void ToolsComeByThemselves()
    {
        var (_, _, clock) = NewIsland();
        var (gh, dir) = ToolsWorld();
        string note = dir + ".removed";
        bool auto = true, on = true, metered = false;
        DownloadTools New() => new(dir, clock, gh) { AutoUpdate = () => auto, Enabled = () => on, Metered = () => metered, RemovedNote = note };
        // advances the clock, letting whatever it started finish before the next timer is looked at
        void Pass(DownloadTools t, double s) { clock.Advance(s); for (int i = 0; i < 300 && (t.Busy || i < 3); i++) { Thread.Sleep(5); Ui.Drain(); } clock.Advance(0.01); }
        try
        {
            gh.Offline = true;
            var t = New(); t.Start();
            Pass(t, DownloadTools.FirstSeconds + 0.5);
            True(gh.Asked.Count > 0 && !t.Ready, "offline: tried, and not there");
            gh.Offline = false;
            Pass(t, DownloadTools.RetrySeconds + 1);
            True(t.Ready, $"ten minutes later, there ({t.Status})");

            True(t.Remove(), "removed in Settings");
            gh.Asked.Clear();
            Pass(t, 25 * 3600);
            Eq(0, gh.Asked.Count, "a day later, nothing asked and nothing back");
            t = New(); t.Start(); Pass(t, 3600);
            Eq(0, gh.Asked.Count, "nor after a restart");
            True(t.Declined, "still removed");
            True(Wait(t.EnsureAsync("ffmpeg")) && !t.Ready && t.Declined, "a recording gets FFmpeg alone; the rest stay gone");
            True(Wait(t.CheckAsync(true)) && !t.Declined, "a download gets them all, and they're kept again");

            // missing, with updating off (its other half: tools that are here aren't checked)
            Directory.Delete(dir, true); auto = false;
            t = New(); t.Start(); Pass(t, DownloadTools.FirstSeconds + 0.5);
            True(t.Ready, "updating automatically off: the missing ones still come");
            gh.Asked.Clear(); Pass(t, 25 * 3600);
            Eq(0, gh.Asked.Count, "and aren't looked at for updates");

            Directory.Delete(dir, true); metered = true; gh.Asked.Clear();
            t = New(); t.Start(); Pass(t, DownloadTools.FirstSeconds + 0.5);
            Eq(0, gh.Asked.Count, "a metered connection: 130 MB waits");
            metered = false; Pass(t, DownloadTools.RetrySeconds + 1);
            True(t.Ready, "off it: there");

            Directory.Delete(dir, true); on = false; gh.Asked.Clear();
            t = New(); t.Start(); Pass(t, 3600);
            Eq(0, gh.Asked.Count, "downloads off: nothing");
        }
        finally { try { Directory.Delete(dir, true); } catch { } try { File.Delete(note); } catch { } }
    }

    [Scenario("the setup wizard's download tools step: every new install and an update from a version without them; not over ones removed on purpose or with downloads off; its line follows the download and, when it can't, says Isola tries again")]
    public static void SetupGetsTheTools()
    {
        True(SetupTools.Wanted(false, ready: false, declined: true, downloadsOn: true), "a new install, even where an old one had removed them");
        True(SetupTools.Wanted(true, ready: false, declined: false, downloadsOn: true), "updating a version that never got them");
        True(!SetupTools.Wanted(true, ready: true, declined: false, downloadsOn: true), "already there");
        True(!SetupTools.Wanted(true, ready: false, declined: true, downloadsOn: true), "removed on purpose");
        True(!SetupTools.Wanted(true, ready: false, declined: false, downloadsOn: false), "downloads off");
        var (_, _, clock) = NewIsland();
        var (gh, dir) = ToolsWorld();
        try
        {
            gh.Offline = true;
            var said = new List<(StepState s, string d)>();
            True(!Wait(SetupTools.GetAsync(new DownloadTools(dir, clock, gh), (s, d) => said.Add((s, d)))), "offline");
            True(said[^1].s == StepState.Skipped && said[^1].d.Contains("tries again"), $"not a failed install ({said[^1]})");
            gh.Offline = false; gh.DelayMs = 40; said.Clear();
            True(Wait(SetupTools.GetAsync(new DownloadTools(dir, clock, gh), (s, d) => said.Add((s, d)))), "there");
            Eq(StepState.Done, said[^1].s, "done last");
            True(said.Any(x => x.s == StepState.Running && x.d.Contains("FFmpeg")), "naming what it's getting: " + string.Join(" / ", said.Select(x => x.d).Distinct()));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("Reset to default asks in a popup first (Cancel, Esc or a click beside it leave everything alone), puts every setting back to a first start's but the connections, the weather's place and the pinned apps, and can be undone until something else is changed")]
    public static void ResetToDefault()
    {
        var mine = new Config
        {
            Theme = "halo", Style = "pill", Scale = 1.3, Notifications = true, AutoHideMinutes = 9, HiddenTabs = new() { "notes" }, Downloads = false, Fahrenheit = true,
            HaBaseUrl = "http://home.example:8123", HaToken = "sample", HaEntities = new() { "light.desk" }, SpotifyClientId = "abc", Calendar = true,
            CalendarLinks = new() { "https://cal.example/a.ics" }, AgentNotices = true, WeatherEntity = "weather.home", City = "Springfield", Latitude = 10, Longitude = 20,
            PinnedApps = new() { "Notepad|notepad.exe" }, LiveNotificationApps = new() { "git" }, ClipboardKeep = true, ClipboardKeepDays = 7,
        };
        mine.Normalize();
        var kept = new HashSet<string> { "HaBaseUrl", "HaToken", "HaEntities", "SpotifyClientId", "Calendar", "CalendarLinks", "AgentNotices", "WeatherEntity", "City", "Latitude", "Longitude", "PinnedApps", "LiveNotificationApps", "ClipboardKeep", "ClipboardKeepDays", "Revision", "Unknown", "LoadError", "FirstRun", "Introduce" };
        static string J(Config c) => System.Text.Json.JsonSerializer.Serialize(c, ConfigJson.Default.Config);
        static System.Text.Json.Nodes.JsonObject N(Config c) => System.Text.Json.Nodes.JsonNode.Parse(J(c))!.AsObject();
        var fresh = Config.FirstStart(); fresh.Normalize();
        void IsReset(Config c)
        {
            c.Normalize();
            var (m, f, n) = (N(mine), N(fresh), N(c));
            True(f.Count > 100, $"every setting looked at ({f.Count})");
            foreach (var (name, v) in f) Eq((kept.Contains(name) ? m : f)[name]?.ToJsonString(), n[name]?.ToJsonString(), name);
        }
        IsReset(Config.Reset(mine));

        using var rig = new SettingsRig(new Hub(), mine.Clone());
        rig.W.GoTo("About"); rig.Frames(30);
        void Press(string id = "b:reset") { var z = rig.W.UxForTest.Find(id); True(z != null, id + " is there"); z.Click(); rig.Frames(3); }
        bool Open() => rig.W.UxForTest.Find("reset:yes") != null;
        rig.ScrollShot(330, "reset-idle");
        Press();
        True(Open() && rig.Cfg.Theme == "halo", "a popup asks first: nothing changed yet");
        rig.Frames(40); rig.Shot("reset-asks");
        foreach (var way in new[] { "reset:cancel", "reset:away", "esc" })
        {
            if (!Open()) Press();
            if (way == "esc") { rig.W.KeyForTest(0x1B); rig.Frames(3); } else Press(way);
            True(!Open() && rig.Cfg.Theme == "halo", way + ": closed, everything left alone");
        }
        Press(); Press("reset:card");
        True(Open(), "a click on the popup itself does nothing");
        rig.W.GoTo("Sounds"); rig.Frames(3); rig.W.GoTo("About"); rig.Frames(3);
        False(Open(), "another page closes it");
        Press(); Press("reset:yes");
        False(Open(), "done: closed");
        IsReset(rig.Cfg);
        rig.Frames(30); rig.Shot("reset-done");
        Press();
        Eq(J(mine.Clone()), J(rig.Cfg), "Undo: everything as it was, with nothing asked");
        Press(); Press("reset:yes");
        Eq("aurora", rig.Cfg.Theme, "reset again");
        rig.W.ChangedForTest(); rig.Frames(2);
        Press();
        True(Open() && rig.Cfg.Theme == "aurora", "after another change it's Reset again, not Undo");
        rig.W.KeyForTest(0x1B); rig.Frames(3);

        // found by the search, from another page: the same row, the same popup, and Undo where it was pressed
        rig.W.GoTo("Sounds"); rig.Frames(3);
        rig.W.TypeSearchForTest("reset to default"); rig.Frames(3);
        True(rig.W.HitsForTest.Contains("reset"), "the search finds it");
        Press();
        True(Open() && rig.Cfg.Theme == "aurora", "its button asks in the popup there too");
        rig.Frames(40); rig.Shot("reset-asks-search");
        rig.W.TypeSearchForTest("reset"); rig.Frames(3);
        False(Open(), "another search takes the popup away");
        Press(); Press("reset:yes");
        IsReset(rig.Cfg);
        rig.W.TypeSearchForTest("reset to default"); rig.Frames(3); rig.Shot("reset-done-search");
        True(rig.W.HitsForTest.Contains("reset"), "the same search still shows the row");
        Press();
        Eq("aurora", rig.Cfg.Theme, "and Undo works from the results");
    }

    [Scenario("every page of the setup wizard draws, under Isola's name and tagline, with the download tools said as included and as a step of the install")]
    public static void SetupPagesDraw()
    {
        Ui.Reset(); Ui.Clock = new FakeClock();
        foreach (int page in new[] { 0, 1, 2, 3 })
        {
            using var off = new Offscreen(706, 553);
            off.Draw(_ => SetupWizard.DrawForTest(off.Ctx, page));
            if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } d) off.SavePng(Path.Combine(d, $"setup-{page}.png"));
            // "Isola" and its tagline are at the top of each, in the middle, clear of the title bar and of the page's dots
            var px = off.Pixels(110); var (l, r, t, b) = (706, 0, 110, 0);
            for (int y = 32; y < 98; y++) for (int x = 180; x < 526; x++) { int o = (y * 706 + x) * 4; if (px[o + 1] > 110) (l, r, t, b) = (Math.Min(l, x), Math.Max(r, x), Math.Min(t, y), Math.Max(b, y)); }
            True(r - l > 150, $"page {page}: it's there ({l} to {r})"); Near(353, (l + r) / 2.0, 1.5, $"page {page}: centered");
            True(t > 36 && b < 94, $"page {page}: above the dots ({t} to {b})");
        }
    }
}

public static partial class Scenarios
{
    [Scenario("app icons are as sharp as the screen: a pinned app's icon at 150% and 200% is drawn pixel for pixel from Windows' own icon of that size (a 32 px one was stretched, with jagged edges)")]
    public static void AppIconsSharp()
    {
        const string exe = @"C:\Windows\explorer.exe";
        foreach (float scale in new[] { 1f, 1.5f, 2f })
        {
            var (isl, _, clock) = NewIsland(new Config { PinnedApps = new() { "One|C:\\Windows\\notepad.exe", "Explorer|" + exe } });
            using var off = new Offscreen(1000, 300, scale);
            isl.OpenSearch();
            for (int k = 0; k < 90; k++) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); Thread.Sleep(5); Ui.Drain(); }
            if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } shots) off.SavePng(Path.Combine(shots, $"icons-{scale * 100:0}.png"));
            int n = (int)(32 * scale), w = (int)(1000 * scale);
            (byte[] px, int w, int h)? icon = null;
            var sta = new Thread(() => icon = Isola.Services.Shell.Icon(exe, n)); sta.SetApartmentState(ApartmentState.STA); sta.Start(); sta.Join();
            True(icon is { } i && i.w == n && i.h == n, $"Windows has one of {n} px");
            for (int k = 0; k < icon.Value.px.Length; k += 4) if (Math.Max(icon.Value.px[k], Math.Max(icon.Value.px[k + 1], icon.Value.px[k + 2])) > icon.Value.px[k + 3] + 2) throw new Exception($"at {scale * 100:0}%: an edge pixel brighter than its alpha, drawn as a hard step");
            var tile = isl.Ux.Find("pin:1").Box;
            int x0 = (int)MathF.Round((tile.CX - 16) * scale), y0 = (int)MathF.Round((tile.Y + 12) * scale);
            var got = off.Pixels((int)(300 * scale));
            double best = double.MaxValue;
            for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)   // half a pixel rounds either way
            {
                double sum = 0; int count = 0;
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    int s = (y * n + x) * 4, d = ((y0 + dy + y) * w + x0 + dx + x) * 4;
                    if (icon.Value.px[s + 3] != 255) continue;
                    for (int k = 0; k < 3; k++) { sum += Math.Abs(icon.Value.px[s + k] - got[d + k]); count++; }
                }
                best = Math.Min(best, sum / count);
            }
            True(best < 1, $"at {scale * 100:0}% it's Windows' {n} px icon as it is (off by {best:0.00} a channel)");
        }
    }
}

public static partial class Scenarios
{
    sealed class SilentWeb : System.Net.Http.HttpMessageHandler
    {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage req, CancellationToken ct) =>
            Task.Delay(-1, ct).ContinueWith(_ => new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    [Scenario("a question's answer on its way: the placeholder is a card, its icon and lines where the answer's will be (it was a stretched list row, the icon alone halfway down an empty gap)")]
    public static void AnswerCardPlaceholder()
    {
        var (isl, _, clock) = NewIsland(new Config { WebAnswers = true, Glow = false });
        isl.Svc.Web = new Isola.Services.WebAnswers(new SilentWeb());
        using var off = new Offscreen(1000, 520);
        void Step(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
        isl.OpenSearch(); Step(0.6);
        foreach (char ch in "who is ada lovelace") isl.P.Search.OnChar(isl, ch);
        Step(0.8);
        if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } shots) off.SavePng(Path.Combine(shots, "card-waiting.png"));
        var first = isl.Ux.Find("sr:0").Box;   // the web search, under the card
        float top = first.Y - SearchPage.CardH, x = first.X + 22;
        int L(float px, float py) { var p = off.Pixel((int)px, (int)py); return p.r + p.g + p.b; }
        int tile = L(first.X + 8, top + 90), icon = L(x, top + 25), gap = L(x, top + 70);
        int outside = L(first.X - 6, top + 50);
        True(tile > outside + 10, $"the card has its tile ({tile} over {outside})");
        True(icon > tile + 20, $"its icon is by its title ({icon} over {tile})");
        True(Math.Abs(gap - tile) < 8, $"and nothing floats under it ({gap}, the tile {tile})");
        True(L(first.X + 60, top + 59) > tile + 10, "lines of text down the card");
    }
}

public static partial class Scenarios
{
    [Scenario("opening an app from the launcher closes it at once: Windows taking a second to start the app (the first one does) no longer holds the launcher on screen; a command too")]
    public static void LauncherClosesAtOnce()
    {
        var was = Isola.Services.Shell.Opener;
        var asked = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var answer = new ManualResetEventSlim();
        int ui = Environment.CurrentManagedThreadId, on = 0;
        Isola.Services.Shell.Opener = (file, args, verb, dir, show) => { on = Environment.CurrentManagedThreadId; asked.Enqueue(file); answer.Wait(3000); return true; };
        try
        {
            var (isl, _, clock) = NewIsland(new Config { PinnedApps = new() { @"Player|C:\Apps\player.exe" } });
            using var off = new Offscreen(1000, 520);
            void Step(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
            foreach (var (what, go) in new (string, Action)[]
            {
                ("Ctrl+1", () => True(isl.P.Search.OnKey(isl, 0x31, true, false), "taken")),
                ("a command", () => { foreach (char ch in "task manager") isl.P.Search.OnChar(isl, ch); isl.P.Search.OnKey(isl, 0x0D, false, false); }),
            })
            {
                isl.OpenSearch(); Step(0.6);
                float open = isl.Shape.W;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                go();
                True(sw.ElapsedMilliseconds < 500, $"{what}: didn't wait for Windows ({sw.ElapsedMilliseconds} ms)");
                Eq(Mode.Rest, isl.Mode, $"{what}: closed");
                Step(0.5);
                True(isl.Shape.W < open * 0.7f, $"{what}: and drawn closing while Windows is still at it ({open:0} to {isl.Shape.W:0})");
            }
            for (int k = 0; k < 100 && asked.Count < 2; k++) Thread.Sleep(10);
            Eq(@"C:\Apps\player.exe,taskmgr.exe", string.Join(",", asked), "both were opened");
            True(on != ui, "away from the thread that draws");
        }
        finally { answer.Set(); Isola.Services.Shell.Opener = was; }
    }
}

public static partial class Scenarios
{
    [Scenario("an app icon's soft edge stays soft: Windows' full-color edge pixels are faded by their alpha (they were drawn solid, and a round icon had steps), an icon that comes faded is left alone")]
    public static void AppIconsSoftEdges()
    {
        var straight = new byte[] { 94, 214, 31, 88,  94, 214, 31, 202,  96, 215, 30, 255,  94, 214, 31, 0 };
        Isola.Services.Shell.Premultiply(straight);
        Eq("32,74,11,88,74,170,25,202,96,215,30,255,0,0,0,0", string.Join(",", straight), "faded by their alpha");
        var faded = (byte[])straight.Clone();
        Isola.Services.Shell.Premultiply(faded);
        Eq(string.Join(",", straight), string.Join(",", faded), "once, not twice");
    }
}
