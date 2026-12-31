using System.Net;
using System.Net.Sockets;
using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;
using Box = Isola.Render.Box;

namespace Isola.Tests;

/// <summary>
/// Settings in combination: every switch on or off, any mix of them, changed while the island runs. A sweep of
/// random configurations through one scripted day on the real island, and the clashes it turned up, one by one.
/// </summary>
public static partial class Scenarios
{
    static MediaInfo Song(FakeClock clock, string app, string title) => new()
    {
        AppName = app, SessionId = app + ".exe", Title = title, Artist = "Someone", Duration = 200, Position = 1, PositionStamp = clock.Now,
        Playing = true, PlayingSince = clock.Now, Palette = new[] { Col.Hex(0xd03030), Col.Hex(0x30d030), Col.Hex(0x3030d0) },
    };

    /// <summary>Whether a new song popped out during the next few seconds.</summary>
    static bool SongPoppedOut(Island.Island isl, FakeClock clock)
    {
        for (int i = 0; i < 40; i++) { clock.Advance(0.1, isl); if (isl.Mode == Mode.Alert && isl.CurrentAlert?.Kind == "track") return true; }
        return false;
    }

    [Scenario("Media turned off while the island runs: no more songs pop out and the glow leaves the song's colors (the media service carries on until the next launch, and they kept coming)")]
    public static void MediaOffWhileRunning()
    {
        foreach (bool media in new[] { true, false })
        {
            var (isl, _, clock) = NewIsland(new Config { GlowColors = "auto" });
            var fm = new FakeMedia(clock) { Current = Song(clock, "Spotify", "First") };
            isl.Svc.Media = fm; fm.LastPlayingAt = clock.Now;
            isl.ApplyConfig(new Config { GlowColors = "auto", Media = media });
            isl.TrackChanged(null, fm.Current); isl.ActivityChanged();
            Eq(media, SongPoppedOut(isl, clock), media ? "on: the song pops out (the control)" : "off: it doesn't");
            clock.Advance(10, isl);
            Eq(media, isl.GlowTarget0.Equals(fm.Current.Palette[0]), media ? "on: the glow has the song's colors" : "off: the glow keeps the theme's");
            isl.Expand(); clock.Advance(1, isl);
            Eq(media, isl.GlowTarget0.Equals(fm.Current.Palette[0]), media ? "on, opened: the song's colors" : "off, opened: still the theme's");
        }
    }

    [Scenario("the live waveform rises out of the glow: with the glow off its choice is dimmed and takes no clicks (it looked like it did something)")]
    public static void WaveformNeedsTheGlow()
    {
        foreach (bool glow in new[] { true, false })
        {
            using var rig = new SettingsRig(new Hub(), new Config { Glow = glow, Media = true, MediaWaveform = true });
            rig.W.GoTo("Live Activities"); rig.Frames(10);
            (bool on, string style) Pick(int i)
            {
                var z = rig.W.UxForTest.Find("seg:wave" + i);
                True(z != null, "the waveform's choice is on the page");
                ClickAt(rig, z.Box.CX, z.Box.CY); rig.Frames(3);
                return (rig.W.WorkForTest.MediaWaveform, rig.W.WorkForTest.WaveformStyle);
            }
            Eq((true, "bars"), (rig.W.WorkForTest.MediaWaveform, rig.W.WorkForTest.WaveformStyle), "bars, until something else is picked");
            Eq((true, glow ? "wave" : "bars"), Pick(2), glow ? "glow on: Wave" : "glow off: Wave does nothing");
            if (glow) { rig.Frames(30); rig.Shot("waveform-choice"); }
            Eq((!glow, glow ? "wave" : "bars"), Pick(0), glow ? "glow on: Off turns it off" : "glow off: nor does Off");
            Eq((true, "bars"), Pick(1), glow ? "glow on: Bars turns it back on, as bars" : "glow off: still as it was");
        }
    }

    [Scenario("with the Timer turned off, the launcher doesn't offer to start one")]
    public static void LauncherTimerNeedsTheTimer()
    {
        foreach (bool timer in new[] { true, false })
        {
            var (isl, _, clock) = NewIsland(new Config { Timer = timer });
            isl.Svc.Timer = new CountdownTimer(clock);
            bool offered = Launcher.Answers("timer 10m", isl).Any(i => i.Tag == "Timer");
            Eq(timer, offered, timer ? "on: \"timer 10m\" offers a timer" : "off: it doesn't");
        }
    }

    [Scenario("Weather turned off: nothing more is asked of Home Assistant or Open-Meteo (it kept asking every twenty minutes until the next launch)")]
    public static void WeatherOffAsksNobody()
    {
        var fake = new FakeHa();
        fake.Entity("weather.home", "sunny", "Home", "\"temperature\":21,\"temperature_unit\":\"°C\"");
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        try
        {
            Ui.Reset();
            var clock = new FakeClock(); Ui.Clock = clock;
            string url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
            var cfg = new Config { Weather = true, WeatherSource = "homeassistant", HaBaseUrl = url, HaToken = "t" };
            var ha = new HomeAssistant(clock, fake) { BaseUrl = () => url, Token = () => "t", Wanted = () => new List<string>() };
            var wx = new WeatherService(clock, ha) { Cfg = () => cfg };
            wx.RefreshAsync().Wait(); Ui.Drain();
            True(fake.Requests.Count > 0, "on: it asks for the weather (the control)");
            True(wx.Now != null, "and has it: " + wx.Status + " " + string.Join(" ", fake.Requests));

            fake.Requests.Clear();
            cfg.Weather = false;
            clock.Advance(3 * 3600);   // the twenty-minute refreshes that were set
            wx.RefreshAsync().Wait(); Ui.Drain();
            Eq(0, fake.Requests.Count, "off: nothing is asked, now or later");

            cfg.Weather = true; wx.Start();
            clock.Advance(5); Thread.Sleep(50); for (int i = 0; i < 100 && fake.Requests.Count == 0; i++) { Thread.Sleep(10); Ui.Drain(); }
            True(fake.Requests.Count > 0, "on again: it starts asking again");
        }
        finally { listener.Stop(); }
    }

    // ---- the sweep ----

    static Config RandomConfig(Random r)
    {
        T P<T>(params T[] xs) => xs[r.Next(xs.Length)];
        bool B() => r.Next(2) == 0;
        var c = new Config
        {
            Style = P("notch", "pill"), IdleFace = P("eyes", "clock", "none"), EyesFollowCursor = B(),
            Glow = B(), GlowIntensity = P(0.0, 0.3, 1.0), GlowColors = P("auto", "aurora", "sunset", "ocean", "mono", "custom"), GlowDrift = B(),
            GlowDriftSpeed = P(0.25, 1.0, 3.0, 40.0, double.NaN), GlowDriftRange = P(0.5, 1.5, -2.0, double.PositiveInfinity),
            GlowCustom = new() { P("#FF0000", "#000000", "#FFFFFF"), P("#00FF00", "#123456"), P("#0000FF", "bogus") },
            Scale = P(0.8, 1.0, 1.5), ReduceMotion = B(),
            HoverToExpand = B(), HoverDelayMs = P(250, 450, 700), CollapseDelayMs = P(150, 450, 900),
            AutoHideMinutes = P(0.0, 0.5, 2.0), StayWhilePlaying = B(), ShowIndicatorWhenHidden = B(),
            HideInFullscreen = B(), AlertsOverFullscreen = B(), KeepOnTop = B(),
            Media = B(), MediaWaveform = B(), WaveformStyle = P("bars", "wave", "bogus"), Lyrics = B(), ShowOnTrackChange = B(), SpotifyVolume = B(),
            Notifications = B(), NotificationPreviews = B(), HoldWhileFocused = B(), AlertSeconds = P(3, 5, 10), NotificationClick = P("open", "dismiss", "bogus"),
            Calls = B(), AppCalls = B(), GameStrip = B(), StripGraphs = B(), StripStacked = B(), StripFollowsGame = B(), StripOverFullscreen = B(), AnimateOverGames = B(), GlassOverGames = B(), GlowOverGames = B(),
            StripItems = new[] { "fps", "cpu", "cputemp", "gpu", "gputemp", "ram", "down", "up", "time" }.Where(_ => r.Next(3) > 0).ToList(),
            Downloads = B(), Weather = B(), Fahrenheit = B(), Use24Hour = B(),
            Notes = B(), Shelf = B(), Clipboard = B(), Timer = B(), Search = B(), HomeAssistant = B(), SearchResults = P(4, 8, 12),
            Arrange = B(), ArrangeDistance = P(0, 25, 60, -5), ArrangeFree = P("ctrl", "alt", "bogus"), ArrangeSlide = B(), ArrangeGap = P(0, 8, 32, 99), ArrangeGlass = B(), ArrangeMatch = B(), ArrangeEdges = B(), ArrangeKeys = B(), ArrangeAssist = B(),
            Sounds = B(), SoundsWhilePlaying = P("full", "quiet", "mute"), DuckMedia = B(),
        };
        c.Normalize();
        return c;
    }

    /// <summary>The settings that differ from the defaults, to say which mix failed.</summary>
    static string Differs(Config c)
    {
        var d = new Config(); d.Normalize();
        return string.Join(", ", typeof(Config).GetProperties().Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0)
            .Select(p => (p.Name, a: p.GetValue(c), b: p.GetValue(d)))
            .Where(x => x.a is System.Collections.IEnumerable and not string ? !((System.Collections.IEnumerable)x.a).Cast<object>().SequenceEqual(((System.Collections.IEnumerable)x.b).Cast<object>()) : !Equals(x.a, x.b))
            .Select(x => $"{x.Name}={(x.a is not string && x.a is System.Collections.IEnumerable e ? "[" + string.Join(" ", e.Cast<object>()) + "]" : x.a)}"));
    }

    [Scenario("every mix of settings, and settings changed midway, gets through a day on the island: hello, songs, hover, the island opened on every tab, sounds, notices, a call, a timer, fullscreen, a game; nothing throws, nothing it shows is off, and it comes back to rest and stops animating")]
    public static void SettingsMixesSweep()
    {
        var seeds = Environment.GetEnvironmentVariable("ISOLA_SWEEP") is { Length: > 0 } n ? int.Parse(n) : 60;
        using var off = new Offscreen(1000, 400);
        for (int seed = 0; seed < seeds; seed++)
        {
            var r = new Random(seed);
            var cfg = RandomConfig(r);
            string step = "start";
            try { Day(cfg, r, off, s => step = s); }
            catch (Exception ex)
            {
                throw new Exception($"seed {seed}, at \"{step}\": {ex.Message}\n    settings: {Differs(cfg)}" + (ex is NullReferenceException or InvalidOperationException or IndexOutOfRangeException or ArgumentException ? "\n" + ex.StackTrace : ""));
            }
        }
    }

    static void Day(Config cfg, Random r, Offscreen off, Action<string> at)
    {
        bool hello = r.Next(2) == 0;
        var (isl, _, clock) = NewIsland(cfg, hello);
        isl.Svc.Timer = new CountdownTimer(clock);
        bool sawTrack = false;
        int frame = 0;
        double glowOffAt = double.NaN;   // when the glow was last seen turned off: it fades, then stays out
        void Run(double secs, double dt = 1 / 30.0)
        {
            for (double t = 0; t < secs - 1e-9; t += dt)
            {
                clock.Advance(dt, isl, dt);
                if (frame++ % 3 == 0) off.Draw(c => isl.Render(c));
                float w = isl.CurrentWidth, h = isl.CurrentHeight;
                if (!float.IsFinite(w) || !float.IsFinite(h) || w < 0 || h < 0 || w > 5000 || h > 5000) throw new Exception($"the island's size went wrong: {w} x {h} in {isl.Mode}");
                if (!double.IsFinite(isl.GlowNow)) throw new Exception("the glow's strength isn't a number");
                if (isl.Mode == Mode.Alert && isl.CurrentAlert?.Kind == "track") sawTrack = true;
                if (isl.Cfg.Glow) glowOffAt = double.NaN; else if (double.IsNaN(glowOffAt)) glowOffAt = clock.Now;
                if (!isl.Cfg.Glow && clock.Now - glowOffAt > 1.5 && isl.GlowNow > 0.02) throw new Exception($"the glow is off but still shows ({isl.GlowNow:0.00}) {clock.Now - glowOffAt:0.0} s later");
            }
        }
        at("hello"); Run(hello ? 4 : 1);

        at("a song starts");
        var fm = new FakeMedia(clock) { Current = Song(clock, "Spotify", "First") };
        isl.Svc.Media = fm; fm.LastPlayingAt = clock.Now;
        isl.TrackChanged(null, fm.Current); isl.ActivityChanged(); isl.UpdateGlowColors();
        Run(3);
        if (sawTrack && !(isl.Cfg.Media && isl.Cfg.ShowOnTrackChange)) throw new Exception("a song popped out with Media or its popup turned off");

        at("hover");
        isl.MouseMove(500, 10); Run(1.5);
        isl.MouseLeave(); Run(1.5);

        at("opened, every tab");
        var tabs = isl.P.Dashboard.TabIds;
        for (int i = 0; i < tabs.Count; i++) { at("opened on " + tabs[i]); isl.Expand(i); Run(0.6); }
        isl.CloseToRest("test"); Run(1);

        at("volume"); isl.Hud(HudKind.Volume, 0.4f); Run(2.5);
        at("a notice"); isl.Alert(App.Alerts.Notification("n1", "Mail", "Hello", "A line of text", null, isl.Cfg.AlertSeconds)); Run(isl.Cfg.AlertSeconds + 2);
        at("a call"); var call = App.Alerts.Call("c1", "Someone", null, () => { }, () => { }, () => { }); isl.Alert(call); Run(2); isl.DismissAlert(call.Key); Run(1.5);

        at("settings changed midway");
        var next = RandomConfig(r);
        isl.ApplyConfig(next); Run(2);

        at("next song");
        var old = fm.Current; fm.Current = Song(clock, "Chrome", "Second"); fm.LastPlayingAt = clock.Now;
        sawTrack = false; isl.TrackChanged(old, fm.Current); isl.ActivityChanged(); Run(3);
        if (sawTrack && !(next.Media && next.ShowOnTrackChange)) throw new Exception("a song popped out with Media or its popup turned off (changed midway)");

        at("a timer"); isl.Svc.Timer.Start(2); isl.ActivityChanged(); Run(3);
        isl.Alert(App.Alerts.Timer(2, false, () => { }, () => isl.DismissAlert("timer"), () => { })); Run(1); isl.DismissAlert("timer"); Run(1.5);

        at("fullscreen"); isl.SetFullscreen(true, "a video"); Run(1);
        isl.Alert(App.Alerts.Notification("n2", "Mail", "During", "Over a video", null, 3)); Run(4);
        isl.SetFullscreen(false, ""); Run(2);

        at("a game"); isl.SetStrip(true, true, "A Game"); Run(2);
        isl.Hud(HudKind.Volume, 0.6f); Run(2.5);
        isl.SetStrip(false, false, null); Run(2);

        at("the song ends");
        fm.Current.Playing = false; fm.Current.Ended = true; isl.ActivityChanged(); isl.UpdateGlowColors();
        at("left alone"); Run(240, 0.25);
        if (isl.Mode is not (Mode.Rest or Mode.Hidden)) throw new Exception($"left alone four minutes, it's still in {isl.Mode}");
        if (next.AutoHideMinutes == 0 && isl.Mode == Mode.Hidden) throw new Exception("hidden with auto-hide off");
        isl.MovingWhat();   // the reasons so far, cleared
        Run(1);
        var moving = string.Join(" ", isl.MovingWhat().Split(' ').Where(w => w.Length > 0 && !w.StartsWith("steps:")));
        if (moving.Contains('=') || moving.Contains("ux:") || moving.Contains("glowcolor")) throw new Exception("at rest, still animating: " + moving);
    }

    [Scenario("every Settings page, scrolled top to bottom, draws under any mix of settings without throwing, and every switch on it lands inside the window")]
    public static void SettingsPagesUnderEveryMix()
    {
        for (int seed = 0; seed < 4; seed++)
        {
            var cfg = RandomConfig(new Random(1000 + seed));
            using var rig = new SettingsRig(new Hub(), cfg);
            foreach (var (name, _) in SettingsWindow.Sections)
            {
                try
                {
                    rig.W.GoTo(name); rig.Frames(4);
                    for (int k = 1; k <= 8; k++) { rig.W.ScrollForTest(k * 250); rig.Frames(3); }
                    foreach (var z in rig.W.UxForTest.Zones.Where(z => z.Id.StartsWith("t:")))
                        True(z.Box.X >= 220 && z.Box.Right <= 920, $"{name}: the switch {z.Id} is inside the window ({z.Box.X:0}..{z.Box.Right:0})");
                }
                catch (Exception ex) { throw new Exception($"seed {1000 + seed}, page {name}: {ex.Message}\n    settings: {Differs(cfg)}\n{ex.StackTrace}"); }
            }
        }
    }
}
