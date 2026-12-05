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

    [Scenario("a game is told from a video, a tool or a window: by what it does, not its folder alone; once known, it's back at once")]
    public static void GamesToldFromVideos()
    {
        var d = new GameWatch();
        var busy = new Dictionary<uint, double> { [10] = 0.3, [20] = 0.7, [30] = 0.5, [40] = 0.9, [60] = 0.14 };
        var running = new HashSet<uint> { 10, 11, 20, 30, 31, 40, 50, 60, 70 };
        bool Alive(uint p) => running.Contains(p);
        double now = 0, nf = double.NaN;
        string steam = @"D:\SteamLibrary\steamapps\common\Some Game\game.exe";

        d.Look(10, steam, false, busy, nf, Alive, now);
        Eq(0u, d.Front, "a Steam game: not on its folder alone");
        d.Look(10, steam, false, busy, nf, Alive, now += 1.2);
        Eq(10u, d.Front, "drawing a moment: a game");

        // ShareX and Wallpaper Engine come from Steam too
        var tools = new Dictionary<uint, double> { [11] = 0.0 };
        d.Look(11, @"D:\SteamLibrary\steamapps\common\ShareX\ShareX.exe", true, tools, nf, Alive, now += 1);
        d.Look(11, @"D:\SteamLibrary\steamapps\common\ShareX\ShareX.exe", true, tools, nf, Alive, now += 10);
        Eq(0u, d.Front, "ShareX's image viewer, fullscreen, from Steam's folder: not a game");
        var idle = new Dictionary<uint, double> { [12] = 0.0 };
        running.Add(12);
        d.Look(12, @"D:\SteamLibrary\steamapps\common\Some Tool\tool.exe", false, idle, nf, Alive, now += 1);
        d.Look(12, @"D:\SteamLibrary\steamapps\common\Some Tool\tool.exe", false, idle, nf, Alive, now += 10);
        Eq(0u, d.Front, "any other program in Steam's folder that draws nothing: not a game");

        d.Look(20, @"C:\Tools\Engine\shooter.exe", true, busy, nf, Alive, now += 1);
        Eq(0u, d.Front, "fullscreen and busy, but not for long yet");
        True(d.Watching, "being watched (the counters keep running)");
        d.Look(20, @"C:\Tools\Engine\shooter.exe", true, busy, nf, Alive, now += 3.5);
        Eq(20u, d.Front, "busy for over three seconds, fullscreen: a game");

        d.Look(30, @"C:\Program Files\Google\Chrome\Application\chrome.exe", true, busy, 60, Alive, now += 1);
        d.Look(30, @"C:\Program Files\Google\Chrome\Application\chrome.exe", true, busy, 60, Alive, now += 10);
        Eq(0u, d.Front, "a video fullscreen in Chrome: never, however busy");
        d.Look(31, @"C:\Program Files\Plex\Plex\Plex.exe", true, new Dictionary<uint, double> { [31] = 0.5 }, 24, Alive, now += 1);
        d.Look(31, @"C:\Program Files\Plex\Plex\Plex.exe", true, new Dictionary<uint, double> { [31] = 0.5 }, 24, Alive, now += 10);
        Eq(0u, d.Front, "Plex: never");

        d.Look(40, @"C:\Program Files\Blender\blender.exe", true, busy, 60, Alive, now += 1);
        d.Look(40, @"C:\Program Files\Blender\blender.exe", true, busy, 60, Alive, now += 10);
        Eq(0u, d.Front, "Blender: never");

        // Roblox in a window: its folder and its frames
        string roblox = @"C:\Users\x\AppData\Local\Roblox\Versions\version-1\RobloxPlayerBeta.exe";
        d.Look(60, roblox, false, busy, 140, Alive, now += 1);
        d.Look(60, roblox, false, busy, 140, Alive, now += 1.2);
        Eq(60u, d.Front, "Roblox in a window: a game");

        // an unknown program in a window: only with steady frames and a busy GPU
        var w = new Dictionary<uint, double> { [70] = 0.2 };
        d.Look(70, @"C:\Indie\windowed.exe", false, w, double.NaN, Alive, now += 1);
        d.Look(70, @"C:\Indie\windowed.exe", false, w, double.NaN, Alive, now += 10);
        Eq(0u, d.Front, "a busy window without counted frames: not judged a game");
        d.Look(70, @"C:\Indie\windowed.exe", false, w, 75, Alive, now += 1);
        d.Look(70, @"C:\Indie\windowed.exe", false, w, 75, Alive, now += 3.5);
        Eq(70u, d.Front, "with 75 frames a second, steadily: a game");

        var quiet = new Dictionary<uint, double> { [50] = 0.02 };
        d.Look(50, @"C:\Apps\slides.exe", true, quiet, nf, Alive, now += 1);
        d.Look(50, @"C:\Apps\slides.exe", true, quiet, nf, Alive, now += 10);
        Eq(0u, d.Front, "fullscreen but the GPU idle (a slideshow): not a game");

        // away and back: known, so at once (it was judged again for three seconds each time)
        d.Look(0, null, false, null, nf, Alive, now += 1);
        Eq(0u, d.Front, "nothing in front: no game");
        d.Look(20, @"C:\Tools\Engine\shooter.exe", true, new Dictionary<uint, double>(), nf, Alive, now += 0.1);
        Eq(20u, d.Front, "back to the shooter: at once, even idle for a moment");
        running.Remove(20);
        d.Look(0, null, false, null, nf, Alive, now += 1);
        True(!d.Known.Contains(20u), "it closed: forgotten");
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
        isl.Cfg.StripStacked = false;   // the full notice (with the pill under the strip, it's one line there)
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

    [Scenario("frames are counted by when they happened, not when Windows hands them over in batches; the busiest swap chain; 0 once it stops")]
    public static void FramesCounted()
    {
        long f = 1_000_000;   // a counter at a million ticks a second
        var t = new FrameTally();
        // a game held at 140: Windows hands the events over about once a second, in batches
        for (int s = 0; s < 4; s++)
        {
            for (int i = 0; i < 140; i++) t.Add(7, 0xA, s * f + i * f / 140);
            // reading between batches, sometimes just after one, sometimes nearly two seconds' worth
            double r = t.Rate(7, s * f + f + (s % 2 == 0 ? f / 10 : f * 9 / 10), f);
            True(Math.Abs(r - 140) <= 1, $"steady at 140 (read {r:0}), not swinging between 80 and 300");
        }
        // a second swap chain (a launcher's, an overlay's) drawing slowly doesn't count against the game's
        for (int i = 0; i < 10; i++) t.Add(7, 0xB, 4 * f + i * f / 10);
        for (int i = 0; i < 144; i++) t.Add(7, 0xA, 4 * f + i * f / 144);
        Eq(144.0, t.Rate(7, 5 * f, f), "the busiest swap chain: 144");
        Eq(0.0, t.Rate(7, 9 * f, f), "nothing for a few seconds (paused, minimized): 0");
        True(double.IsNaN(t.Rate(99, 9 * f, f)), "a program that never drew: unknown");
        True(double.IsNaN(FrameCounter.Running ? 0 : FrameCounter.Rate(7)), "not counting: unknown, so the strip has no FPS column");
    }

    [Scenario("an OpenGL or Vulkan game is counted from the kernel's frame events; a DirectX game keeps its own count; one frame's two kernel events count once")]
    public static void KernelFramesCounted()
    {
        long f = 1_000_000;
        var t = new FrameTally();
        // Minecraft on Java (OpenGL) at 138: each frame is copied into its window and handed to the desktop, two events
        for (int i = 0; i < 138; i++)
        {
            t.Add(11, FrameTally.Kernel | 166, i * f / 138);
            t.Add(11, FrameTally.Kernel | 215, i * f / 138 + 50);
        }
        Eq(138.0, t.Rate(11, f, f), "138, not 276: one frame's copy and hand-over are one frame");
        // a DirectX game at 140 with a launcher's swap chain at 20: the kernel sees both (160), its own count says 140
        for (int i = 0; i < 140; i++) { t.Add(12, 0xA, i * f / 140); t.Add(12, FrameTally.Kernel | 215, i * f / 140 + 10); }
        for (int i = 0; i < 20; i++) { t.Add(12, 0xB, i * f / 20); t.Add(12, FrameTally.Kernel | 215, i * f / 20 + 20); }
        Eq(140.0, t.Rate(12, f, f), "a DirectX game's own count, not the kernel's sum of its swap chains");
        True(FrameCounter.KernelFrames.Contains((ushort)166) && FrameCounter.KernelFrames.Contains((ushort)215), "the copy and hand-over events are watched");
    }

    [Scenario("frame events carry the performance counter's own time, so a swap chain a game stopped using counts as stopped (live, where allowed)")]
    public static void FrameTimesComparable()
    {
        string was = FrameCounter.Session;
        FrameCounter.Session = "Isola Frames Test";
        try
        {
            if (!FrameCounter.Start()) return;   // not allowed here (a build machine): nothing to check
            Thread.Sleep(2500);
            long newest = FrameCounter.Tally.Newest(), now = System.Diagnostics.Stopwatch.GetTimestamp();
            FrameCounter.Stop();
            if (newest == 0) return;             // nothing drew meanwhile
            double ago = (now - newest) / (double)System.Diagnostics.Stopwatch.Frequency;
            True(ago >= -1 && ago < 5, $"the newest frame was {ago:0.0} s ago by the counter's clock (the time of day instead: years off)");
        }
        finally { FrameCounter.Stop(); FrameCounter.Session = was; }
    }

    [Scenario("started with a game in front, the hello plays out with its glow and the strip comes after it")]
    public static void HelloBeforeStrip()
    {
        var (isl, host, clock) = NewIsland(new Config(), hello: true);
        isl.Svc.Perf = new PerfService(new FakePerf());
        clock.Advance(1.5, isl);
        isl.SetStrip(true, true, "Some Game");
        clock.Advance(0.3, isl);
        Eq(Mode.Hello, isl.Mode, "the hello goes on");
        True(!isl.StripOn, "no strip mid-hello");
        True(isl.GlowNow > 0.05, $"its glow stays ({isl.GlowNow:0.00})");
        clock.Advance(2, isl);
        True(isl.StripOn && isl.StripInGame, "the strip once the hello is done");
        Eq("perf", CompactPage.Pick(isl), "showing the strip");
    }

    [Scenario("over a game the song, timer or download stacks under the strip; a new song changes it in place, no popup over the game")]
    public static void StripStacks()
    {
        var (isl, host, clock) = NewIsland(new Config { HideInFullscreen = true, ShowOnTrackChange = true });
        isl.Svc.Perf = new PerfService(new FakePerf());
        var media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Playing = true, Duration = 200 } };
        isl.Svc.Media = media;
        isl.SetStrip(true, true, "Some Game");
        clock.Advance(1, isl);
        Eq("perf", CompactPage.Pick(isl), "the strip");
        Eq("media", isl.UnderKind, "the song in its own pill under it");
        True(Math.Abs(isl.TargetHeight - PerfStrip.H) < 0.5, "the strip stays one line; the song's pill is its usual size, under it");

        var next = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Next song", Artist = "Sample", Playing = true };
        var old = media.Current; media.Current = next;
        isl.TrackChanged(old, next);
        int popups = 0;
        for (int f = 0; f < 300; f++) { clock.Advance(1 / 60.0, isl); if (isl.Mode == Mode.Alert && isl.CurrentAlert?.Kind == "track") popups++; }
        Eq(0, popups, "no popup over the game");
        Eq(Mode.Rest, isl.Mode, "the strip stays");
        Eq("perf", CompactPage.Pick(isl), "still the strip, the new song in its row");

        // the strip turned off: back to the song in the pill
        isl.SetStrip(false, false, "");
        Eq("media", CompactPage.Pick(isl), "the pill shows the song again");

        // the timer stacks too
        media.Current = null;
        isl.Svc.Timer = new CountdownTimer(clock); isl.Svc.Timer.Start(60);
        isl.SetStrip(true, true, "Some Game");
        Eq("timer", PerfStrip.Stacked(isl), "the timer under the strip");
    }

    [Scenario("the strip's key: hides or shows it for the game it was pressed in, until that game closes; pressed outside a game, outside games only")]
    public static void StripKey()
    {
        True(App.App.StripWanted(null, 0, 7, true, true), "a game, the setting on: shown");
        True(!App.App.StripWanted(null, 0, 7, true, false), "the setting off: not");
        True(!App.App.StripWanted(false, 7, 7, true, true), "hidden by its key in this game");
        True(App.App.StripWanted(false, 7, 9, true, true), "another game: its own strip");
        True(App.App.StripWanted(true, 7, 7, true, false), "shown by its key in a game, the setting off");
        True(App.App.StripWanted(true, 0, 0, false, false), "shown by its key outside a game: there");
        True(App.App.StripWanted(false, 0, 7, true, true), "hidden by its key on the laptop: the game's own strip still shows");
    }

    [Scenario("moving to another screen, the island slides up off this one, is placed, and slides down onto the other")]
    public static void IslandTravels()
    {
        var (isl, host, clock) = NewIsland(new Config());
        clock.Advance(1, isl);
        bool moved = false;
        isl.Travel(() => moved = true);
        clock.Advance(0.15, isl);
        True(isl.Shape.Bottom < 30, $"sliding up off the screen ({isl.Shape.Bottom:0})");
        True(!moved, "not moved yet");
        clock.Advance(0.3, isl);
        True(moved, "placed on the other screen");
        clock.Advance(1, isl);
        True(isl.Shape.Y >= -0.5 && !isl.Traveling, "and down into place");
    }

    [Scenario("the strip shows its FPS column once the game's frames have been counted, and keeps it; never a dash for a game they can't be")]
    public static void FpsColumnKept()
    {
        var (isl, host, clock) = NewIsland(new Config());
        var src = new FakePerf { Next = new PerfSample { Cpu = 0.3, Gpu = 0.4, Ram = 0.5 } };
        isl.Svc.Perf = new PerfService(src); isl.Svc.Perf.Apply(src.Read());
        float before = PerfStrip.Width(isl);
        isl.Svc.Perf.Counting = true;
        Eq(before, PerfStrip.Width(isl), "counting, nothing counted yet (an OpenGL game's frames never are): no column, no dash");
        src.Next = new PerfSample { Cpu = 0.3, Gpu = 0.4, Ram = 0.5, Fps = 140 };
        isl.Svc.Perf.Apply(src.Read());
        float with = PerfStrip.Width(isl);
        True(with > before + 40, "frames counted: the column");
        src.Next = new PerfSample { Cpu = 0.3, Gpu = 0.4, Ram = 0.5 };
        isl.Svc.Perf.Apply(src.Read());
        Eq(with, PerfStrip.Width(isl), "a count missed after that: the column stays");
    }

    [Scenario("the HUD for Caps Lock and the keyboard has the theme's glow; the volume HUD keeps the song's")]
    public static void HudGlow()
    {
        var (isl, host, clock) = NewIsland(new Config());
        isl.Svc.Media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Playing = true, Duration = 600 } };
        isl.ActivityChanged(); clock.Advance(0.5, isl);
        isl.Hud(HudKind.CapsLock, 1);
        True(!isl.ShowsMedia(), "Caps Lock isn't the video: the theme's colors");
        clock.Advance(3, isl);
        isl.Hud(HudKind.Volume, 0.5f);
        True(isl.ShowsMedia(), "the volume is about the sound: the video's colors stay");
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
        Eq("68°C", PerfStrip.Degrees(67.6), "degrees Celsius");
        Eq("10:30 PM", PerfStrip.StripClock(new DateTime(2026, 1, 1, 22, 30, 0), false), "the time, with AM or PM");
        Eq("22:30", PerfStrip.StripClock(new DateTime(2026, 1, 1, 22, 30, 0), true), "or on a 24-hour clock");
        Eq("–", PerfStrip.Pct(double.NaN), "unknown: a dash");
        Eq("512 KB/s", PerfStrip.Rate(512 * 1024), "kilobytes");
        Eq("2.3 MB/s", PerfStrip.Rate(2.3 * 1024 * 1024), "megabytes, one decimal");
        Eq("48 MB/s", PerfStrip.Rate(48 * 1024 * 1024), "big: whole megabytes");
    }
}
