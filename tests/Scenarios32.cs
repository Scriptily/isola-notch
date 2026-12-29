using Isola.App;
using Isola.Island;
using Isola.Services;

namespace Isola.Tests;

/// <summary>Recent keeps a notification's buttons; the Store version's first start; the strip's chosen items.</summary>
public static partial class Scenarios
{
    [Scenario("Recent keeps a notification's reply box and buttons, with room for them, so they still work after the notice went")]
    public static void RecentKeepsButtons()
    {
        var plain = Alerts.Notification("r1", "Example Chat", "Sam", "Hi", null, 4);
        Eq(0f, DashboardPage.RecentUnder(plain, 300), "a plain one: nothing under it");
        var reply = Alerts.WithButtons(Alerts.Notification("r2", "Example Chat", "Sam", "Hi", null, 4), "Mark as read");
        reply.Reply = new ReplySpec { Send = _ => { } };
        float under = DashboardPage.RecentUnder(reply, 300);
        True(under >= 38 + 32, $"a reply box and a row of buttons get their room ({under:0})");
        var many = Alerts.WithButtons(Alerts.Notification("r3", "Git", "Update", "Install?", null, 4), "Yes", "No", "Remind me later", "Skip this version", "Never ask again");
        True(DashboardPage.RecentUnder(many, 200) > DashboardPage.RecentUnder(Alerts.WithButtons(Alerts.Notification("r4", "Git", "Update", "Install?", null, 4), "Yes"), 200),
            "five buttons in a narrow row wrap to more rows, and the row grows");
    }

    [Scenario("the Store version next to a GitHub install offers to bring its settings over, without a setup wizard first")]
    public static void StoreOffersBringOver()
    {
        bool brought = false;
        var a = Alerts.GitHubCopy(() => brought = true);
        Eq("Bring over", a.Actions[0].Label, "the offer");
        a.Actions[0].Run();
        True(brought, "it starts bringing the settings over");
        True(a.ButtonRow && a.Actions.Count == 2, "and Not now");
    }

    [Scenario("the strip shows only what's chosen, in its own order; nothing chosen still shows the time")]
    public static void StripItemsChosen()
    {
        var (isl, host, clock) = NewIsland(new Config { StripItems = PerfStrip.Items.ToList() });
        var src = new FakePerf { Next = new PerfSample { Cpu = 0.3, Gpu = 0.4, Ram = 0.5, CpuTemp = 60, GpuTemp = 55, Down = 1000, Up = 500 } };
        isl.Svc.Perf = new PerfService(src); isl.Svc.Perf.Apply(src.Read());
        float all = PerfStrip.Width(isl);
        isl.Cfg.StripItems = new() { "cpu", "time" };
        float two = PerfStrip.Width(isl);
        True(two < all - 200, $"fewer items, a shorter strip ({all:0} -> {two:0})");
        isl.Cfg.StripItems = new() { "cpu" };
        float cpu = PerfStrip.Width(isl);
        isl.Cfg.StripItems = new() { "cpu", "cputemp" };
        True(PerfStrip.Width(isl) > cpu + 30, "CPU with its temperature: its column grows to fit both");
        isl.Cfg.StripItems = new();
        True(PerfStrip.Width(isl) > 0, "nothing chosen: the time, not an empty strip");
    }

    [Scenario("the strip brings a hidden island back for the game, keeps it from hiding while you play, and it hides again after")]
    public static void StripFromHidden()
    {
        var (isl, host, clock) = NewIsland(new Config { AutoHideMinutes = 1 });
        isl.Svc.Perf = new PerfService(new FakePerf());
        clock.Advance(1, isl);
        isl.SetMode(Mode.Hidden, "test");
        isl.SetStrip(true, true, "Some Game");
        clock.Advance(0.6, isl);
        Eq(Mode.Rest, isl.Mode, "the strip shows, though the island was hidden");
        clock.Advance(180, isl);
        Eq(Mode.Rest, isl.Mode, "three minutes of play: it didn't hide");
        isl.SetStrip(false, false, "");
        clock.Advance(0.6, isl);
        Eq(Mode.Hidden, isl.Mode, "the game's over: hidden again, as it was");
    }

    [Scenario("with the strip up, notifications, calls and the volume come in the line under it, with nothing to click, the strip staying; with the pill off, as usual")]
    public static void NotificationUnderStrip()
    {
        var (isl, host, clock) = NewIsland(new Config());
        isl.Svc.Perf = new PerfService(new FakePerf());
        isl.Svc.Media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Playing = true, Duration = 200 } };
        isl.SetStrip(true, true, "Some Game");
        clock.Advance(1, isl);
        Eq("media", isl.UnderKind, "the song under the strip");
        isl.Alert(Alerts.Notification("n1", "Example Chat", "Sam", "Are we still on?", null, 5));
        clock.Advance(0.5, isl);
        Eq(Mode.Rest, isl.Mode, "no notice over the game");
        Eq("alert", isl.UnderKind, "it's the line under the strip");
        True(isl.History.Count == 1, "and it's in Recent");
        clock.Advance(9, isl);
        Eq("media", isl.UnderKind, "then the song again");

        // a call: under the strip too, a line without buttons (nothing takes a click over a game), until it ends
        var call = Alerts.Call("c1", "Sam", null, () => { }, () => { }, null);
        isl.Alert(call);
        clock.Advance(0.5, isl);
        Eq(Mode.Rest, isl.Mode, "the strip stays for a call");
        Eq("alert", isl.UnderKind, "the call is the line under it");
        clock.Advance(30, isl);
        Eq("alert", isl.UnderKind, "it stays while it rings");
        isl.DismissAlert(call.Key);
        clock.Advance(0.5, isl);
        Eq("media", isl.UnderKind, "it ended: the song again");

        // the volume and Caps Lock: a line under the strip, then gone
        isl.Hud(HudKind.Volume, 0.4f);
        clock.Advance(0.3, isl);
        Eq(Mode.Rest, isl.Mode, "no HUD over the strip");
        Eq("hud", isl.UnderKind, "the volume under it");
        clock.Advance(2.5, isl);
        Eq("media", isl.UnderKind, "and gone");

        // a call ringing when the strip goes (the game closed): it comes up in full
        isl.Alert(Alerts.Call("c2", "Sam", null, () => { }, () => { }, null));
        clock.Advance(0.3, isl);
        isl.SetStrip(false, false, "");
        clock.Advance(0.6, isl);
        Eq(Mode.Alert, isl.Mode, "the call comes up in full once the strip has gone");
        isl.DismissAlert(isl.CurrentAlert.Key); clock.Advance(1, isl);
        isl.SetStrip(true, true, "Some Game"); clock.Advance(1, isl);

        isl.Cfg.StripStacked = false;
        Eq(null, isl.UnderKind, "the pill under the strip turned off: just the strip");
        isl.Alert(Alerts.Notification("n2", "Example Chat", "Sam", "Hello?", null, 5));
        clock.Advance(0.5, isl);
        Eq(Mode.Alert, isl.Mode, "and notifications come up as usual");
    }

    [Scenario("a notice showing as the strip comes on (a game clicked) ends back on the strip, not hidden; no song popups while the strip shows")]
    public static void NoticeEndsOnStrip()
    {
        var (isl, host, clock) = NewIsland(new Config { ShowOnTrackChange = true });
        isl.Svc.Perf = new PerfService(new FakePerf());
        clock.Advance(1, isl);
        isl.SetMode(Mode.Hidden, "test");
        isl.Alert(Alerts.Notification("n1", "Example Chat", "Sam", "Hi", null, 3));
        clock.Advance(0.5, isl);
        Eq(Mode.Alert, isl.Mode, "a notice while hidden");
        isl.SetStrip(true, true, "Some Game");
        clock.Advance(5, isl);
        Eq(Mode.Rest, isl.Mode, "it ends on the strip, not hidden");
        Eq("perf", CompactPage.Pick(isl), "the strip");

        isl.SetStrip(true, false, "");   // shown by its key, outside a game
        clock.Advance(0.5, isl);
        var media = new FakeMedia(clock); isl.Svc.Media = media;
        var next = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Next", Artist = "Sample", Playing = true };
        media.Current = next; isl.TrackChanged(null, next);
        int popups = 0;
        for (int f = 0; f < 300; f++) { clock.Advance(1 / 60.0, isl); if (isl.Mode == Mode.Alert) popups++; }
        Eq(0, popups, "no song popup with the strip up");
    }

    [Scenario("while you play, the island makes no sound at all (notifications, calls, the timer), whatever the setting for sounds while media plays")]
    public static void SilentInGame()
    {
        foreach (var mode in new[] { "full", "quiet", "mute" })
        {
            var cfg = new Config { Sounds = true, SoundsWhilePlaying = mode };
            bool inGame = true; int played = 0;
            var snd = new AlertSounds(() => cfg, () => true, () => true, null) { Silenced = () => inGame, Play = (_, _, _) => played++ };
            snd.On(Alerts.Notification("s1", "Example Chat", "Sam", "Hi", null, 4) is var n && (n.Sound = Isola.Services.Sounds.Notification) != null ? n : n);
            snd.On(Alerts.Call("c1", "Sam", null, () => { }, () => { }, null));
            Eq(0, played, $"in a game, '{mode}' while media plays: silent");
            inGame = false;
            snd.On(Alerts.Call("c2", "Sam", null, () => { }, () => { }, null));
            True(played > 0 || mode == "mute", $"out of the game the ringtone plays again ('{mode}')");
        }
    }

    [Scenario("a call ringing as you click into the game moves under the strip (quiet), and what was waiting goes there too; holding while focused counts the game")]
    public static void NoticeMovesUnderStrip()
    {
        var (isl, host, clock) = NewIsland(new Config());
        isl.Svc.Perf = new PerfService(new FakePerf());
        int soundsOff = 0; isl.SoundOff = _ => soundsOff++;
        isl.Alert(Alerts.Call("c1", "Sam", null, () => { }, () => { }, null));
        isl.Alert(Alerts.Notification("n1", "Example Chat", "Sam", "Hi", null, 4));
        clock.Advance(0.5, isl);
        Eq(Mode.Alert, isl.Mode, "the call rings on the island");
        isl.SetStrip(true, true, "Some Game");
        clock.Advance(0.5, isl);
        Eq(Mode.Rest, isl.Mode, "clicking into the game: the strip isn't covered");
        Eq("alert", isl.UnderKind, "the call is under it");
        True(soundsOff > 0, "and its ringtone stopped");
        isl.DismissAlert("call:c1");
        clock.Advance(0.5, isl);
        Eq("alert", isl.UnderKind, "the notification that was waiting comes next");

        var (i2, _, c2) = NewIsland(new Config { HoldWhileFocused = true });
        i2.Svc.Perf = new PerfService(new FakePerf());
        True(!i2.Focused, "nothing on: not focused");
        i2.SetStrip(true, true, "Some Game");
        True(i2.Focused, "a game in a window, nothing playing: focused, as fullscreen is");
    }

    [Scenario("a call with a song playing: the song stays in the pill and the call goes in its own pill under it; a new song changes in place, no popup")]
    public static void SongUnderCall()
    {
        var (isl, host, clock) = NewIsland(new Config { ShowOnTrackChange = true });
        var media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Artist = "A", Playing = true } };
        isl.Svc.Media = media;
        var w = new CallWatch(clock, null); isl.Svc.Calls = w;
        var discord = new List<(uint, string)> { (5, "Discord") };
        w.Apply(discord, false); clock.Now += 3; w.Apply(discord, false);
        isl.ActivityChanged(); clock.Advance(0.6, isl);
        Eq("media", CompactPage.Pick(isl), "the song stays in the pill");
        Eq("call", isl.UnderKind, "the call in its own pill under it");
        True(isl.VisualizerShowing, "the song with its visualizer, as always");
        True(isl.TargetWidth >= CompactPage.SizeFor("call").w + 2 * (10 + 17) - 0.5, $"in the notch style, the song's pill wider than the call's, so its ears meet a flat edge ({isl.TargetWidth:0})");
        isl.Cfg.Style = "pill"; isl.Retarget();
        True(Math.Abs(isl.TargetWidth - CompactPage.SizeFor("media").w) < 0.5, "in the pill style, the song's usual width");
        isl.Cfg.Style = "notch"; isl.Retarget();
        var next = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Next", Artist = "B", Playing = true };
        var old = media.Current; media.Current = next; isl.TrackChanged(old, next);
        int popups = 0;
        for (int f = 0; f < 300; f++) { clock.Advance(1 / 60.0, isl); if (isl.Mode == Mode.Alert) popups++; }
        Eq(0, popups, "a new song changes in its pill, no popup");
    }

    [Scenario("a notification under the strip as you click out of the game carries on as the usual notice for the rest of its time")]
    public static void UnderAlertCarriesOver()
    {
        var (isl, host, clock) = NewIsland(new Config());
        isl.Svc.Perf = new PerfService(new FakePerf());
        isl.SetStrip(true, true, "Some Game"); clock.Advance(0.5, isl);
        isl.Alert(Alerts.Notification("n1", "Example Chat", "Sam", "Hi", null, 6));
        clock.Advance(1, isl);
        Eq("alert", isl.UnderKind, "under the strip");
        isl.SetStrip(false, false, "");
        clock.Advance(0.5, isl);
        Eq(Mode.Alert, isl.Mode, "out of the game: the usual notice");
        Eq("Sam", isl.CurrentAlert?.Title, "the same one");
        Eq(1, isl.History.Count, "listed once in Recent");
        clock.Advance(8, isl);
        True(isl.Mode != Mode.Alert, "for the rest of its time, then gone");
    }

    [Scenario("shrinking, the island never dips below its new size (the bounce cut its text); clicking into a game, it grows into the strip")]
    public static void ShapeSettlesCleanly()
    {
        var (isl, host, clock) = NewIsland(new Config());
        isl.Svc.Perf = new PerfService(new FakePerf());
        isl.Expand(); clock.Advance(1, isl);
        isl.CloseToRest("test");
        float min = float.MaxValue;
        for (int f = 0; f < 120; f++) { clock.Advance(1 / 60.0, isl); min = Math.Min(min, isl.Shape.H); }
        True(min >= isl.TargetHeight - 0.5, $"never below its size ({min:0.0} for {isl.TargetHeight:0})");

        isl.SetStrip(true, true, "Some Game");
        clock.Advance(1 / 60.0, isl);
        True(Math.Abs(isl.Shape.W - PerfStrip.Width(isl)) > 1, "clicking into a game, the island grows into the strip (a transition, not a jump)");
        clock.Advance(1.5, isl);
        True(Math.Abs(isl.Shape.W - PerfStrip.Width(isl)) < 1, "and settles as the strip");
    }

    [Scenario("with the strip taking alerts over a fullscreen game, Windows' own banners aren't handed back")]
    public static void StripKeepsAlerts()
    {
        var (isl, host, clock) = NewIsland(new Config { HideInFullscreen = true, AlertsOverFullscreen = false });
        isl.Svc.Perf = new PerfService(new FakePerf());
        isl.SetFullscreen(true, "a game");
        True(!isl.CanShowAlerts, "a fullscreen app, alerts not over it: the island can't show them");
        isl.SetStrip(true, true, "Some Game");
        True(isl.CanShowAlerts, "with the strip, it can (under it)");
        isl.Cfg.StripStacked = false;
        True(!isl.CanShowAlerts, "the pill under the strip off: it can't");
    }

    [Scenario("the strip keeps the glow over a game, there at once and holding still: no frames of it fading, drifting or changing color; turned off in Settings, none, and it's back after the game")]
    public static void GlowOnStrip()
    {
        foreach (string theme in new[] { "aurora", "halo", "graphite", "tinted", "ink" })
        {
            var (isl, host, clock) = NewIsland(new Config { Glow = true, Theme = theme, GlowColors = "ocean", GlowDrift = true, StripItems = new() { "fps", "cpu", "gpu", "ram" } }); isl.Svc.Perf = new PerfService(new FakePerf());
            using var off = new Offscreen(900, 120, 2); void Step(double s) { for (double t = 0; t < s; t += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            Step(2); isl.SetStrip(true, true, "Sample Game"); Step(1 / 60.0); double at = isl.GlowNow; if (theme == "ink") { True(at < 0.001, "Ink has none"); continue; }
            True(at > 0.3, $"{theme}: there at once ({at:0.00})"); Step(2.5); True(Math.Abs(isl.GlowNow - at) < 0.001, "and as strong after"); False(isl.Step(1 / 60.0), $"{theme}: at rest ({isl.MovingWhat()})"); False(isl.NeedsContinuousFrames, "asks for no frames");
            var before = off.Pixels(240); Step(2); Eq(0, off.Pixels(240).Zip(before).Count(x => x.First != x.Second), $"{theme}: not a pixel of it moves");
            Shot(off, "strip-glow-" + theme);
            isl.Cfg.GlowColors = "sunset"; isl.UpdateGlowColors(); clock.Advance(1 / 60.0, isl); False(isl.Step(1 / 60.0), $"{theme}: other colors, in one frame ({isl.MovingWhat()})");
            isl.Cfg.GlowOverGames = false; isl.ApplyConfig(isl.Cfg); Step(1 / 60.0); True(isl.GlowNow < 0.001, "turned off, at once"); isl.SetStrip(false, false, ""); Step(3); True(isl.GlowNow > 0.3, "back after the game");
        }
        using var rig = new SettingsRig(new Hub(), new Config()); rig.W.GoTo("Games"); rig.Frames(10); var z = rig.W.UxForTest.Find("t:gameglow"); True(z?.Click != null, "in Settings"); z.Click(); rig.Frames(3); False(rig.W.WorkForTest.GlowOverGames, "turned off");
        rig.ScrollShot(z.Box.Y - 300, "settings-gameglow");
    }

    [Scenario("clicking into a game with its glow turned off, the glow goes at once: no frames of it fading over the game")]
    public static void GlowOffInGame()
    {
        var (isl, host, clock) = NewIsland(new Config { Glow = true, GlowOverGames = false });
        isl.Svc.Perf = new PerfService(new FakePerf());
        clock.Advance(2, isl);
        True(isl.GlowNow > 0.1, $"the glow, at rest ({isl.GlowNow:0.00})");
        isl.SetStrip(true, true, "Some Game");
        clock.Advance(1 / 60.0, isl);
        True(isl.GlowNow < 0.001, $"gone at once in the game ({isl.GlowNow:0.000})");
    }

    [Scenario("with smooth transitions over games off, the strip arrives in a single frame; on, it grows in")]
    public static void InstantOverGames()
    {
        foreach (bool smooth in new[] { false, true })
        {
            var (isl, host, clock) = NewIsland(new Config { AnimateOverGames = smooth });
            isl.Svc.Perf = new PerfService(new FakePerf());
            clock.Advance(1, isl);
            isl.SetStrip(true, true, "Some Game");
            clock.Advance(1 / 60.0, isl); clock.Advance(1 / 60.0, isl);
            bool there = Math.Abs(isl.Shape.W - PerfStrip.Width(isl)) < 1;
            True(there != smooth, smooth ? "smooth: still growing two frames in" : "instant: the strip's there at once");
        }
        // less motion everywhere is less of it here too, whatever this one says
        var (still, _, t) = NewIsland(new Config { AnimateOverGames = true, ReduceMotion = true });
        still.Svc.Perf = new PerfService(new FakePerf()); t.Advance(1, still); still.SetStrip(true, true, "Some Game"); t.Advance(1 / 60.0, still); t.Advance(1 / 60.0, still);
        True(Math.Abs(still.Shape.W - PerfStrip.Width(still)) < 1, "Reduce motion: there at once as well");
    }

    [Scenario("Reduce motion reaches Settings itself, right as it's switched, and greys out Smooth transitions over games, which it turns off; that one's own choice is kept")]
    public static void ReduceMotionInSettings()
    {
        using var rig = new SettingsRig(new Hub(), new Config { GameStrip = true }); rig.W.GoTo("Games"); rig.Frames(10);
        var ux = rig.W.UxForTest; var w = rig.W.WorkForTest; bool Live() { rig.Frames(5); return ux.Find("t:stripanim") is { } z && z.Click != null; }
        True(Live(), "live"); False(ux.ReduceMotion, "as usual"); False(w.StillOverGames, "smooth over games");
        w.ReduceMotion = true; False(Live(), "greyed out"); True(ux.ReduceMotion, "Settings moves less too"); True(w.StillOverGames, "none over games"); True(w.AnimateOverGames, "the choice is kept");
        rig.ScrollShot(ux.Find("t:stripanim").Box.Y - 300, "settings-stripanim-reduced");
        w.ReduceMotion = false; True(Live(), "live again"); w.GameStrip = false; False(Live(), "no strip: nothing to change"); rig.W.GoTo("Appearance"); rig.Frames(10); rig.ScrollShot(ux.Find("t:rm").Box.Y - 300, "settings-motion");
    }

    [Scenario("a sensor skipping a reading doesn't change the strip's width (it animated over the game every few seconds)")]
    public static void StripWidthSteady()
    {
        var (isl, host, clock) = NewIsland(new Config());
        var src = new FakePerf { Next = new PerfSample { Cpu = 0.3, Gpu = 0.4, Ram = 0.5, CpuTemp = 60, GpuTemp = 55, Fps = 120 } };
        isl.Svc.Perf = new PerfService(src); isl.Svc.Perf.Apply(src.Read());
        float w = PerfStrip.Width(isl);
        src.Next = new PerfSample { Cpu = 0.3, Gpu = 0.4, Ram = 0.5 };   // no temperatures, no frames this time
        isl.Svc.Perf.Apply(src.Read());
        Eq(w, PerfStrip.Width(isl), "the same width: the columns stay, showing a dash");
    }

    [Scenario("with transitions over games off, a game showing on the island's screen (not in front) still gets changes in one frame")]
    public static void InstantWhileGameShows()
    {
        var (isl, host, clock) = NewIsland(new Config { AnimateOverGames = false });
        clock.Advance(1, isl);
        isl.GameOnScreen = true;
        isl.Alert(Alerts.Notification("n1", "Example Chat", "Sam", "Hi", null, 4));
        clock.Advance(1 / 60.0, isl); clock.Advance(1 / 60.0, isl);
        True(Math.Abs(isl.Shape.H - isl.TargetHeight) < 0.5, $"the notice in one frame over the game showing ({isl.Shape.H:0} of {isl.TargetHeight:0})");
        isl.GameOnScreen = false;
        isl.DismissAlert("notif:n1");
        clock.Advance(1 / 60.0, isl); clock.Advance(1 / 60.0, isl);
        True(Math.Abs(isl.Shape.H - isl.TargetHeight) > 0.5, "no game showing: it animates as usual");
    }

    [Scenario("with the glow off (over a game), its colors changing ask for no frames")]
    public static void NoGlowNoFrames()
    {
        var (isl, host, clock) = NewIsland(new Config { Glow = true, GlowColors = "ocean" });
        isl.Svc.Perf = new PerfService(new FakePerf());
        isl.SetStrip(true, true, "Some Game");
        clock.Advance(2, isl);
        isl.Cfg.GlowColors = "sunset";   // the glow's colors change while it's off
        isl.UpdateGlowColors();
        clock.Advance(1 / 60.0, isl);
        True(!isl.MovingWhat().Contains("glowcolor"), $"the colors set at once, no frames drifting toward them ({isl.MovingWhat()})");
    }

    [Scenario("a game on Java is known by its window's title (Minecraft, in a window) and named by it; a library's game fullscreen counts at once")]
    public static void JavaAndFullscreenGames()
    {
        var d = new GameWatch();
        var busy = new Dictionary<uint, double> { [8] = 0.12, [9] = 0.2 };
        bool Alive(uint p) => true;
        string java = @"C:\Users\x\AppData\Roaming\PrismLauncher\java\java-runtime-delta\bin\javaw.exe";
        d.Look(8, java, false, busy, double.NaN, Alive, 0, "Minecraft* 26.1.2");
        d.Look(8, java, false, busy, double.NaN, Alive, 1.2, "Minecraft* 26.1.2");
        Eq(8u, d.Front, "Minecraft in a window: a game");
        Eq("Minecraft", d.Name, "named by its title, not \"OpenJDK Platform binary\"");
        var other = new GameWatch();
        other.Look(8, java, false, busy, double.NaN, Alive, 0, "Some Java tool");
        other.Look(8, java, false, busy, double.NaN, Alive, 10, "Some Java tool");
        Eq(0u, other.Front, "another Java program: not a game");
        var f = new GameWatch();
        f.Look(9, @"D:\SteamLibrary\steamapps\common\Some Racer\racer.exe", true, busy, double.NaN, Alive, 0);
        Eq(9u, f.Front, "a library's game fullscreen and drawing: at once");
    }

    [Scenario("the mute key's notice goes under the strip with a fullscreen game too; a call that ends is still drawn as its line slides away")]
    public static void MuteUnderFullscreenStrip()
    {
        var (isl, host, clock) = NewIsland(new Config { HideInFullscreen = true });
        isl.Svc.Perf = new PerfService(new FakePerf());
        isl.SetFullscreen(true, "a game");
        isl.SetStrip(true, true, "Some Game");
        clock.Advance(0.5, isl);
        isl.Hud(HudKind.Mic, 0);
        Eq("hud", isl.UnderKind, "the microphone's notice under the strip");

        var clock2 = new FakeClock();
        var w = new CallWatch(clock2, null);
        var discord = new List<(uint, string)> { (5, "Discord") };
        w.Apply(discord, false); clock2.Now += 3; w.Apply(discord, false);
        clock2.Now += 1; w.Apply(new(), false); clock2.Now += 5; w.Apply(new(), false);
        True(w.Current == null && w.Last?.App == "Discord", "ended: kept as the last one, to draw as it goes");
    }
}
