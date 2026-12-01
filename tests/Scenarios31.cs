using Isola.App;
using Isola.Island;
using Isola.Services;

namespace Isola.Tests;

/// <summary>The game strip: telling games from videos, the strip over a game, and its numbers.</summary>
public static partial class Scenarios
{
    sealed class FakePerf : IPerfSource
    {
        public PerfSample Next = new();
        public PerfSample Read() => Next;
        public void Dispose() { }
    }

    [Scenario("a game is told from a video: a game library's folder at once, else fullscreen and the GPU busy a few seconds; browsers and players never")]
    public static void GamesToldFromVideos()
    {
        var d = new GameDetector();
        var busy = new Dictionary<uint, double> { [10] = 0.6, [20] = 0.7, [30] = 0.5, [40] = 0.9 };
        double now = 0;
        d.Look(10, @"D:\SteamLibrary\steamapps\common\Some Game\game.exe", false, null, now);
        Eq(10u, d.Game, "a game in Steam's folder: at once, even windowed");

        d.Look(20, @"C:\Tools\Engine\shooter.exe", true, busy, now);
        Eq(0u, d.Game, "fullscreen and busy, but not for long yet");
        True(d.Watching, "being watched (the counters keep running)");
        d.Look(20, @"C:\Tools\Engine\shooter.exe", true, busy, now += 1.5);
        Eq(0u, d.Game, "a second and a half: not yet");
        d.Look(20, @"C:\Tools\Engine\shooter.exe", true, busy, now += 2);
        Eq(20u, d.Game, "busy for over three seconds, fullscreen: a game");

        d.Look(30, @"C:\Program Files\Google\Chrome\Application\chrome.exe", true, busy, now += 1);
        d.Look(30, @"C:\Program Files\Google\Chrome\Application\chrome.exe", true, busy, now += 10);
        Eq(0u, d.Game, "a video fullscreen in Chrome: never, however busy");
        d.Look(31, @"C:\Program Files\Plex\Plex\Plex.exe", true, new Dictionary<uint, double> { [31] = 0.5 }, now += 1);
        d.Look(31, @"C:\Program Files\Plex\Plex\Plex.exe", true, new Dictionary<uint, double> { [31] = 0.5 }, now += 10);
        Eq(0u, d.Game, "Plex: never");

        d.Look(40, @"C:\Program Files\Blender\blender.exe", false, busy, now += 1);
        d.Look(40, @"C:\Program Files\Blender\blender.exe", false, busy, now += 10);
        Eq(0u, d.Game, "a 3D app in a window isn't a game");
        True(!d.Watching, "and isn't watched");

        var quiet = new Dictionary<uint, double> { [50] = 0.02 };
        d.Look(50, @"C:\Apps\slides.exe", true, quiet, now += 1);
        d.Look(50, @"C:\Apps\slides.exe", true, quiet, now += 10);
        Eq(0u, d.Game, "fullscreen but the GPU idle (a slideshow): not a game");

        d.Look(10, @"D:\SteamLibrary\steamapps\common\Some Game\game.exe", true, null, now += 1);
        Eq(10u, d.Game, "back to the game");
        d.Look(0, null, false, null, now += 1);
        Eq(0u, d.Game, "nothing in front: no game");
    }

    [Scenario("over a fullscreen game the island stays aside except for the strip; a video stays aside entirely; a notice over the game goes back to the strip")]
    public static void StripOverAGame()
    {
        var (isl, host, clock) = NewIsland(new Config { HideInFullscreen = true });
        isl.Svc.Perf = new PerfService(new FakePerf());
        isl.SetFullscreen(true, "a video");
        clock.Advance(1, isl);
        Eq(Mode.Off, isl.Mode, "a fullscreen video: the island steps aside");

        isl.SetStrip(true, true, "Some Game");
        clock.Advance(0.6, isl);
        Eq(Mode.Rest, isl.Mode, "a game: the strip shows");
        Eq("perf", CompactPage.Pick(isl), "as the strip");
        True(isl.Blocked, "everything else stays aside (no hovering it open over the game)");

        isl.Expand();
        Eq(Mode.Rest, isl.Mode, "it can't be opened over the game");

        isl.CloseToRest("test");
        Eq(Mode.Rest, isl.Mode, "closing keeps the strip, not nothing");

        // a notice allowed over fullscreen apps comes and goes: the strip comes back, not nothing
        isl.Cfg.AlertsOverFullscreen = true;
        isl.Alert(Alerts.Notification("g1", "Example Chat", "Sam", "Ready?", null, 2));
        clock.Advance(0.5, isl);
        Eq(Mode.Alert, isl.Mode, "the notice shows over the game");
        clock.Advance(4, isl);
        Eq(Mode.Rest, isl.Mode, "and the strip is back after it");
        Eq("perf", CompactPage.Pick(isl), "the strip");

        isl.SetStrip(false, false, "");
        clock.Advance(0.6, isl);
        Eq(Mode.Off, isl.Mode, "the strip goes: the island steps aside again");

        // a game found while windowed, then made fullscreen: the strip stays put
        isl.SetFullscreen(false, "game windowed");
        clock.Advance(0.6, isl);
        isl.SetStrip(true, true, "Some Game");
        isl.SetFullscreen(true, "game fullscreen");
        clock.Advance(0.6, isl);
        Eq(Mode.Rest, isl.Mode, "going fullscreen keeps the strip");

        // turned on by its key outside a game, it's the pill's live activity, ahead of everything
        var (i2, _, c2) = NewIsland(new Config());
        i2.Svc.Perf = new PerfService(new FakePerf());
        i2.Svc.Timer = new CountdownTimer(c2); i2.Svc.Timer.Start(120);
        Eq("timer", CompactPage.Pick(i2), "the timer");
        i2.SetStrip(true, false, "");
        Eq("perf", CompactPage.Pick(i2), "the strip, turned on by hand");
        True(!i2.StripInGame, "not over a game");
    }

    [Scenario("frames are counted per program and read as a rate since the last read, which starts the count again")]
    public static void FramesCounted()
    {
        var t = new FrameTally();
        t.Reset(100);
        for (int i = 0; i < 144; i++) t.Add(7);
        for (int i = 0; i < 30; i++) t.Add(9);
        Eq(144.0, t.Rate(7, 101), "the game: 144 in a second");
        Eq(0.0, t.Rate(7, 102), "nothing since: 0, the count started again");
        for (int i = 0; i < 120; i++) t.Add(7);
        Eq(60.0, t.Rate(7, 104), "120 over two seconds: 60");
        True(double.IsNaN(t.Rate(7, 104.01)), "read twice at once: no rate, not a wild one");
        True(double.IsNaN(FrameCounter.Running ? 0 : FrameCounter.Rate(7)), "not counting: unknown, so the strip has no FPS column");
    }

    [Scenario("the strip keeps a minute of each number, the frames come from the frame counter, and its numbers read plainly")]
    public static void StripNumbers()
    {
        var src = new FakePerf();
        var perf = new PerfService(src) { FramesNow = () => 144 };
        for (int i = 0; i < 75; i++) { src.Next = new PerfSample { Cpu = i / 100.0, Gpu = 0.5, Ram = 0.4 }; perf.Apply(perf.Now == null ? src.Next : src.Read()); }
        Eq(PerfService.HistoryLength, perf.Cpu.Count, "a minute kept, no more");
        Eq(0.74, perf.Cpu[^1], "newest last");
        Eq(144.0, perf.Now.Fps, "the frames from the counter");
        Eq("34%", PerfStrip.Pct(0.344), "a percentage");
        Eq("–", PerfStrip.Pct(double.NaN), "unknown: a dash");
        Eq("512 KB/s", PerfStrip.Rate(512 * 1024), "kilobytes");
        Eq("2.3 MB/s", PerfStrip.Rate(2.3 * 1024 * 1024), "megabytes, one decimal");
        Eq("48 MB/s", PerfStrip.Rate(48 * 1024 * 1024), "big: whole megabytes");
    }
}
