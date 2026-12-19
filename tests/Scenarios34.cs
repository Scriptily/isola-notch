using System.Text.Json;
using Isola.App;
using Isola.Services;
using Isola.Island;
using Isola.Render;
using Box = Isola.Render.Box;

namespace Isola.Tests;

/// <summary>The settings audit: rows merged into one choice keep every setting they stood for.</summary>
public static partial class Scenarios
{
    [Scenario("settings: peek on hover is one choice (off, or how soon), and a hand-set delay reads as the nearest")]
    public static void HoverIsOneChoice()
    {
        Eq("off", SettingsWindow.HoverChoice(new Config { HoverToExpand = false, HoverDelayMs = 450 }), "off");
        Eq("450", SettingsWindow.HoverChoice(new Config()), "the default: Normal");
        Eq("250", SettingsWindow.HoverChoice(new Config { HoverDelayMs = 300 }), "300 ms: Quick");
        Eq("700", SettingsWindow.HoverChoice(new Config { HoverDelayMs = 800 }), "800 ms: Relaxed");
    }

    [Scenario("settings: each device sound has its own Off, and the old single switch turns all three off once")]
    public static void DeviceSoundsEachOff()
    {
        var connect = Alerts.Device("x", "AirPods", 'x', true, -1, null);
        // a config from before: the one switch off
        var old = JsonSerializer.Deserialize("{\"DeviceSounds\": false, \"DeviceTone\": \"rise\"}", ConfigJson.Default.Config);
        old.Normalize();
        Eq("off|off|off", $"{old.DeviceTone}|{old.ChargeTone}|{old.LowTone}", "the old switch off: every device sound off");
        False(App.App.SoundAllowed(old, connect), "and none plays");
        False(JsonSerializer.Serialize(old, ConfigJson.Default.Config).Contains("DeviceSounds"), "the old switch isn't written back");
        // with it on (or never set), the picks stay
        var on = JsonSerializer.Deserialize("{\"DeviceSounds\": true, \"DeviceTone\": \"rise\"}", ConfigJson.Default.Config);
        on.Normalize();
        Eq("rise|energy|sink", $"{on.DeviceTone}|{on.ChargeTone}|{on.LowTone}", "the old switch on: the picks stay");
        // one kind off on its own, and "off" survives a save and a load (Normalize used to turn an unknown pick into the default)
        var one = new Config { ChargeTone = "off" };
        one.Normalize();
        var back = JsonSerializer.Deserialize(JsonSerializer.Serialize(one, ConfigJson.Default.Config), ConfigJson.Default.Config);
        back.Normalize();
        Eq("off", back.ChargeTone, "off stays off through a save");
        True(App.App.SoundAllowed(back, connect), "connecting still sounds");
        False(App.App.SoundAllowed(back, Alerts.Battery("plugged", 80)), "plugging in doesn't");
    }

    [Scenario("settings: the strip stays above a game with \"stay on top of other always-on-top windows\" off")]
    public static void StripOverGameWithoutKeepOnTop()
    {
        True(App.App.KeepStripOver(new Config { KeepOnTop = false }, true), "keep-on-top off: the strip still goes back above the game");
        False(App.App.KeepStripOver(new Config(), false), "no strip: nothing to keep above");
    }

    [Scenario("the mixer names an app it can't read the path of by its process name, and leaves out one that has exited")]
    public static void MixerNames()
    {
        Eq("Spotify", Isola.Services.AudioService.NameFor(@"C:\x\Spotify.exe", "Spotify", () => "x"), "the description");
        Eq("game", Isola.Services.AudioService.NameFor(@"C:\x\game.exe", "", () => "x"), "else the file's name");
        Eq("audiodg", Isola.Services.AudioService.NameFor("", "", () => "audiodg"), "a protected process: the name Windows lists it under");
        Eq("", Isola.Services.AudioService.NameFor("", "", () => null), "gone: left out, not \"PID 17228\"");
    }

    [Scenario("settings: Esc closes an open dropdown, not the window")]
    public static void EscapeClosesTheDropdown()
    {
        Eq("choice", SettingsWindow.EscapeCloses(false, true, false), "a dropdown open: it closes");
        Eq("help", SettingsWindow.EscapeCloses(true, true, false), "a help bubble over it goes first");
        Eq("window", SettingsWindow.EscapeCloses(false, false, false), "nothing open: the window");
    }

    [Scenario("a notification cleared from Windows' notification center stays in Recent without its buttons and reply box")]
    public static void RecentDropsButtonsOfGoneNotification()
    {
        var (isl, host, clock) = NewIsland();
        var n = Alerts.WithButtons(Alerts.Notification("7", "Git", "Update", "Install now?", null, 4), "Yes", "No");
        n.Reply = new ReplySpec { Send = _ => { } };
        var other = Alerts.WithButtons(Alerts.Notification("8", "Example Chat", "Sam", "Hi", null, 4), "Mark as read");
        isl.Alert(n); isl.Alert(other); clock.Advance(0.3, isl);
        True(DashboardPage.RecentUnder(isl.History[0].alert, 300) > 0, "while it's in Windows: its buttons and box, in Recent too");
        isl.NotificationGone("notif:7"); clock.Advance(0.3, isl);
        Eq(2, isl.History.Count, "still listed");
        Eq(0f, DashboardPage.RecentUnder(isl.History[0].alert, 300), "gone from Windows: no buttons or reply box (they did nothing)");
        True(DashboardPage.RecentUnder(isl.History[1].alert, 300) > 0, "another notification keeps its own");
        True(isl.CurrentAlert?.Key != "notif:7", "and it's off the island");
    }

    [Scenario("the song's progress fill slides to a seek instead of jumping, and a restart or new song fades in from the start instead of sweeping back")]
    public static void FillSlidesAndFades()
    {
        var page = new CompactPage(); var ux = new Ux();
        var m = new MediaInfo { SessionId = "s", Title = "One", Artist = "A", Duration = 200, Position = 40, PositionStamp = 0, Playing = true, Rate = 1 };
        double now = 0;
        (float at, float alpha, float ghost, float ga) Frame(double dt) { now += dt; ux.Step(dt); return page.FillMotion(ux, m, (float)(m.LivePosition(now) / m.Duration), now); }
        for (int k = 0; k < 40; k++) Frame(1 / 60.0);
        var r = Frame(1 / 60.0);
        True(Math.Abs(r.at - m.LivePosition(now) / 200) < 0.001 && r.alpha > 0.99f, $"playing on, it follows the song exactly ({r.at:0.000})");
        // a seek ahead to 150 s: it eases there
        m.Position = 150; m.PositionStamp = now;
        r = Frame(1 / 60.0);
        True(r.at < 0.5f, $"a frame after the seek it's still on its way ({r.at:0.000}), not at 0.75");
        for (int k = 0; k < 60; k++) r = Frame(1 / 60.0);
        True(Math.Abs(r.at - m.LivePosition(now) / 200) < 0.002, $"and arrives within a second ({r.at:0.000})");
        // a restart: the old fill fades where it stood, the new one fades in from the start
        float before = r.at;
        m.Position = 0; m.PositionStamp = now;
        r = Frame(1 / 60.0);
        True(r.at < 0.02f, $"the new fill is at the start at once ({r.at:0.000}), no sweep back");
        True(Math.Abs(r.ghost - before) < 0.01f && r.ga > 0.8f, "the old one fades out where it was");
        True(r.alpha < 0.3f, "the new one fades in");
        for (int k = 0; k < 60; k++) r = Frame(1 / 60.0);
        True(r.ga < 0.02f && r.alpha > 0.98f, "and they settle");
        // a new song whose session still reports the last one's position: nothing until its own comes
        m.Title = "Two"; m.Position = 150;
        r = Frame(1 / 60.0);
        Eq(0f, r.alpha, "the last song's position isn't drawn for the new one");
        m.Position = 0.4; m.PositionStamp = now;
        for (int k = 0; k < 40; k++) r = Frame(1 / 60.0);
        True(r.at < 0.02f && r.alpha > 0.9f, $"its own position: in from the start ({r.at:0.000})");
        // over a game with transitions off every spring snaps: the seek lands in one frame
        m.Position = 100; m.PositionStamp = now;
        now += 1 / 60.0; page.FillMotion(ux, m, (float)(m.LivePosition(now) / m.Duration), now); ux.SnapAll();
        r = page.FillMotion(ux, m, (float)(m.LivePosition(now) / m.Duration), now);
        True(Math.Abs(r.at - 0.5f) < 0.002f, $"snapped: there at once ({r.at:0.000})");
    }

    [Scenario("settings search: a result keeps only its own row's controls clickable, not the rest of its section drawn around it")]
    public static void ResultKeepsOnlyItsRow()
    {
        using var off = new Offscreen(400, 400);
        var ux = new Ux();
        string hit = null;
        off.Draw(c =>
        {
            ux.BeginFrame(c);
            ux.Add("before", new Box(0, 0, 400, 20), () => hit = "before");
            int mark = ux.ZoneCount;
            // a section drawn so its matching row lands at 100-152; its other rows fall above and below
            ux.Add("row-above", new Box(0, 40, 400, 52), () => hit = "above");
            ux.Add("the-row", new Box(300, 110, 40, 30), () => hit = "row");
            ux.Add("row-below", new Box(0, 160, 400, 52), () => hit = "below");
            ux.KeepZonesWithin(mark, new Box(0, 100, 400, 52));
            ux.EndFrame();
        });
        ux.Move(320, 125); ux.Down(320, 125); ux.Up(320, 125);
        Eq("row", hit, "the result's own control answers");
        hit = null; ux.Move(200, 60); ux.Down(200, 60); ux.Up(200, 60);
        Eq(null, hit, "a row clipped away above it doesn't");
        hit = null; ux.Move(200, 180); ux.Down(200, 180); ux.Up(200, 180);
        Eq(null, hit, "nor one below");
        hit = null; ux.Move(200, 10); ux.Down(200, 10); ux.Up(200, 10);
        Eq("before", hit, "what was there before the result is left alone");
    }

    [Scenario("update: \"is available\" shows only for a download still going after a while, not before a quick install")]
    public static void UpdateAnnouncedOnlyWhenSlow()
    {
        var v = new Version(1, 11, 0);
        True(Alerts.StillDownloading("downloading", v, v), "still downloading: say so");
        False(Alerts.StillDownloading("installing", v, v), "already installing (Isola is about to restart): nothing");
        False(Alerts.StillDownloading(null, null, v), "given up or done: nothing");
        False(Alerts.StillDownloading("downloading", new Version(1, 12, 0), v), "a newer one took over: not this one");
        True(Alerts.AnnounceUpdateAfter >= 4, "a quick download (2 s here) finishes before the notice would show");
        False(Alerts.AnnounceFound("downloading", v, v, "update"), "the pill already shows the update's ring: no notice saying the same");
        True(Alerts.AnnounceFound("downloading", v, v, "media"), "a song in the pill hides the ring: the notice tells");
        True(Alerts.AnnounceFound("downloading", v, v, null), "nothing in the pill either");
        False(Alerts.AnnounceFound("installing", v, v, "media"), "and never once it's installing");
    }

    [Scenario("Store version: an update waiting in the Store is announced once per version, never for the running one, and a failed check is quiet")]
    public static void StoreUpdateAnnouncedOnce()
    {
        var current = new Version(1, 10, 0);
        (bool, Version) answer = (true, new Version(1, 11, 0));
        bool fail = false;
        var su = new StoreUpdates(current, () => fail ? throw new InvalidOperationException("no package identity") : Task.FromResult(answer));
        True(su.CheckAsync().Result, "a new version in the Store: say so");
        Eq(new Version(1, 11, 0), su.AvailableVersion, "with its version");
        False(su.CheckAsync().Result, "the next day's check, same version: not again");
        answer = (true, new Version(1, 12, 0));
        True(su.CheckAsync().Result, "a newer one since: say so");
        answer = (false, null);
        var fresh = new StoreUpdates(current, () => Task.FromResult(answer));
        False(fresh.CheckAsync().Result, "nothing in the Store: nothing");
        False(fresh.Available, "and Settings shows no update");
        answer = (true, new Version(1, 10, 0));
        fresh = new StoreUpdates(current, () => Task.FromResult(answer));
        True(fresh.CheckAsync().Result, "the Store has an update but names this version: still an update, version not shown");
        Eq(null, fresh.AvailableVersion, "the version isn't claimed");
        False(fresh.CheckAsync().Result, "and only once");
        fail = true;
        var broken = new StoreUpdates(current, () => throw new InvalidOperationException("no package identity"));
        False(broken.CheckAsync().Result, "a check that fails says nothing and doesn't throw");
        True(StoreUpdates.ProductPage.StartsWith("ms-windows-store://pdp/?ProductId=") && StoreUpdates.ProductPage.EndsWith(ReviewAsk.StoreId), "the notice opens Isola's own Store page");
    }

    [Scenario("the hover card's third line (the app and a long album) slides like the title instead of being cut off")]
    public static void LongAlbumSlides()
    {
        var (isl, _, clock) = NewIsland(new App.Config { Glow = false });
        var media = new FakeMedia(clock) { Current = new Services.MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Song", Artist = "Band", Album = "The Complete Recordings, Deluxe Anniversary Edition (Remastered with Bonus Tracks and Live Sessions)", Duration = 200, Position = 20, PositionStamp = clock.Now, Playing = true } };
        isl.Svc.Media = media; media.LastPlayingAt = clock.Now; isl.ActivityChanged();
        isl.MouseMove(450, 20); clock.Advance(0.6, isl);
        Eq(Mode.Peek, isl.Mode, "the hover card is open");
        using var off = new Offscreen(1000, 500);
        bool moved = false;
        // through the card growing in and the hold at the start, into the slide
        for (int i = 0; i < 300; i++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); moved |= off.Canvas.MarqueeGliding; }
        True(moved, "the album slides (the title and artist fit, so only it can)");
    }

    static float[] Tone(double hz, double amp = 0.4, double seconds = 0.5)
    {
        var a = new SpectrumAnalyzer();
        var bands = new float[SpectrumAnalyzer.Bands];
        int n = (int)(seconds * 48000), packet = 480;
        for (int i = 0; i < n; i += packet)
        {
            for (int j = 0; j < packet; j++) a.Push((float)(amp * Math.Sin(2 * Math.PI * hz * (i + j) / 48000.0)));
            a.Analyze(bands, packet / 48000.0);
        }
        return bands;
    }

    [Scenario("visualizer: every band reads frequencies of its own, so a note at a band's middle lifts that band above its neighbors, bass to treble")]
    public static void EveryBandIsItsOwn()
    {
        var e = SpectrumAnalyzer.Edges();
        for (int k = 0; k < SpectrumAnalyzer.Bands; k++)
            True(e[k + 1] - e[k] >= 48000f / SpectrumAnalyzer.LongSize - 0.01f, $"band {k} ({e[k]:0}-{e[k + 1]:0} Hz) is at least a bin wide");
        for (int k = 0; k < SpectrumAnalyzer.Bands; k++)
        {
            var b = Tone(Math.Sqrt(e[k] * e[k + 1]));
            int top = Array.IndexOf(b, b.Max());
            Eq(k, top, $"a note at {Math.Sqrt(e[k] * e[k + 1]):0} Hz peaks in its own band");
            if (k > 0) True(b[k - 1] < b[k] - 0.05f, $"band {k}: the one below ({b[k - 1]:0.00}) is lower than it ({b[k]:0.00})");
            if (k < SpectrumAnalyzer.Bands - 1) True(b[k + 1] < b[k] - 0.05f, $"band {k}: the one above ({b[k + 1]:0.00}) is lower than it ({b[k]:0.00})");
        }
    }

    [Scenario("visualizer: a single note lifts only the bars around it, not a wide stretch of copies")]
    public static void ANoteStaysNarrow()
    {
        foreach (var hz in new[] { 70.0, 440, 2500, 9000 })
        {
            var b = Tone(hz);
            int lit = b.Count(v => v > 0.5f);
            True(lit >= 1 && lit <= 3, $"{hz} Hz lights {lit} band(s) over half height ({string.Join(" ", b.Select(v => v.ToString("0.0")))})");
        }
    }

    [Scenario("visualizer: sound shaped like music's average (4.5 dB less an octave up) reads about level from bass to treble, the mids included")]
    public static void MidsHoldTheirOwn()
    {
        // noise as many sines spread evenly in Hz, each octave 4.5 dB quieter: the long-run shape of most music.
        // The treble used to be lifted 4.5 dB an octave on top of the widening bands, so it set the scale and the
        // mids (voices, most instruments) sat near the floor.
        var rnd = new Random(7);
        int count = 1500;
        var hz = new double[count]; var amp = new double[count]; var ph = new double[count];
        for (int i = 0; i < count; i++)
        {
            hz[i] = 30 + rnd.NextDouble() * 17000;
            amp[i] = 0.004 * Math.Pow(10, -4.5 / 20 * Math.Log2(hz[i] / 1000));
            ph[i] = rnd.NextDouble() * 2 * Math.PI;
        }
        var a = new SpectrumAnalyzer();
        var bands = new float[SpectrumAnalyzer.Bands];
        var mean = new double[SpectrumAnalyzer.Bands];
        int packet = 480, frames = 0;
        var buf = new float[packet];
        for (int t = 0; t < 48000 * 6 / 10; t += packet)
        {
            Array.Clear(buf);
            for (int i = 0; i < count; i++)
            {
                double w = 2 * Math.PI * hz[i] / 48000, p0 = ph[i] + w * t;
                for (int j = 0; j < packet; j++) buf[j] += (float)(amp[i] * Math.Sin(p0 + w * j));
            }
            a.Push(buf);
            a.Analyze(bands, packet / 48000.0);
            if (t >= 48000 / 5) { frames++; for (int k = 0; k < bands.Length; k++) mean[k] += bands[k]; }
        }
        for (int k = 0; k < mean.Length; k++) mean[k] /= frames;
        double Avg(int from, int to) => mean.Skip(from).Take(to - from).Average();
        double low = Avg(0, 12), mid = Avg(12, 32), high = Avg(32, 48);
        string all = string.Join(" ", mean.Select(v => v.ToString("0.00")));
        True(mid > 0.3, $"the mids read {mid:0.00}, not near the floor ({all})");
        True(Math.Abs(high - mid) < 0.25 && Math.Abs(low - mid) < 0.3, $"bass {low:0.00}, mids {mid:0.00} and treble {high:0.00} about level ({all})");
    }

    [Scenario("visualizer along the edge: bass on the left, treble on the right, not mirrored, and no two points share their bands")]
    public static void EdgeBarsRunLeftToRight()
    {
        var ramp = Enumerable.Range(0, SpectrumAnalyzer.Bands).Select(k => (float)k / (SpectrumAnalyzer.Bands - 1)).ToArray();
        foreach (var w in new[] { 200f, 440f, 680f })
        {
            var l = Isola.Island.Island.WaveLevels(ramp, w);
            True(l.Length <= SpectrumAnalyzer.Bands, $"{w} wide: no more points ({l.Length}) than bands");
            for (int i = 1; i < l.Length; i++) True(l[i] > l[i - 1], $"{w} wide: point {i} ({l[i]:0.000}) is higher in pitch than point {i - 1} ({l[i - 1]:0.000}), never a copy");
            var e = Isola.Island.Island.EdgeLevels(ramp, w);
            True(e.Length <= SpectrumAnalyzer.Bands, $"{w} wide: no more bars ({e.Length}) than bands");
            for (int i = 1; i < e.Length; i++) True(e[i] > e[i - 1], $"{w} wide: bar {i} ({e[i]:0.000}) is higher in pitch than bar {i - 1} ({e[i - 1]:0.000}), never a copy");
        }
        var bass = new float[SpectrumAnalyzer.Bands]; for (int k = 0; k < 6; k++) bass[k] = 1;
        var lb = Isola.Island.Island.WaveLevels(bass, 440);
        True(lb[0] > 0.9f && lb[^1] < 0.01f, $"the bass lifts the left end only ({lb[0]:0.00} left, {lb[^1]:0.00} right)");
    }

    [Scenario("visualizer: the bars keep to the straight part of the lower edge (the rounded corners cut the outer ones, and they looked like they came out past the island)")]
    public static void EdgeBarsKeepOffTheCorners()
    {
        var loud = Enumerable.Repeat(1f, SpectrumAnalyzer.Bands).ToArray();
        foreach (var (w, h, r) in new[] { (230f, 36f, 14f), (440f, 150f, 30f), (680f, 420f, 36f) })
        {
            var box = new Box(100, 0, w, h);
            var bars = Isola.Island.Island.BarBoxes(box, r, Isola.Island.Island.EdgeLevels(loud, w - 2 * r), 1);
            foreach (var b in bars) True(b.X >= box.X + r && b.Right <= box.Right - r && b.Bottom <= box.Bottom + 0.01f, $"{w} wide: a bar from {b.X:0} to {b.Right:0} inside {box.X + r:0} to {box.Right - r:0}");
            Near(bars[0].X - box.X, box.Right - bars[^1].Right, 0.1, $"{w} wide: as far from both ends");
        }
    }

    [Scenario("visualizer: bars along the island's lower edge by default, one smooth wave when that's picked")]
    public static void BarsOrWaveOnTheIsland()
    {
        foreach (var style in new[] { null, "bars", "wave" })
            foreach (var theme in new[] { "aurora", "ink" })
            {
                var cfg = new Config { Theme = theme, Lyrics = false };
                if (style != null) cfg.WaveformStyle = style;
                var (isl, _, clock) = NewIsland(cfg);
                isl.Svc.Media = new FakeMedia(clock) { Current = TestSong(), Level = 0.8f, Spectrum = Enumerable.Repeat(0.8f, SpectrumAnalyzer.Bands).ToArray() };
                using var off = new Offscreen(1000, 520);
                isl.ActivityChanged();
                for (int i = 0; i < 120; i++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
                if (style != null) Shot61(isl, $"pill-{theme}-{style}", 500, 60);
                isl.Expand(isl.P.Dashboard.TabIndex("media"));
                for (int i = 0; i < 180; i++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
                // along a line a little above the edge: how often it goes from lit to unlit
                var px = off.Pixels(520); int y = (int)isl.Shape.Bottom - 8, turns = 0; double was = 0, dir = 0;
                for (int x = (int)isl.Shape.X + 60; x < isl.Shape.Right - 60; x++)
                {
                    int o = (y * 1000 + x) * 4; double v = px[o] + px[o + 1] + px[o + 2];
                    if (Math.Abs(v - was) > 12) { int d = Math.Sign(v - was); if (dir != 0 && d != dir) turns++; dir = d; was = v; }
                }
                if (style == "wave") True(turns < 8, $"{theme}, wave: smooth along the edge ({turns} turns)");
                else True(turns > 30, $"{theme}, {style ?? "default"}: separate bars ({turns} turns)");
            }
    }

    /// <summary>However loud the bass, the wave climbs out of the corners rather than standing as a wall beside them.</summary>
    [Scenario("visualizer: the wave rises out of both corners")]
    public static void EdgeBarsRiseFromTheCorners()
    {
        foreach (var w in new[] { 200f, 440f, 680f })
            foreach (int passes in new[] { 0, 2 })
            {
                var loud = Enumerable.Repeat(1f, SpectrumAnalyzer.Bands).ToArray();
                var h = Isola.Island.Island.WaveHeights(Isola.Island.Island.WaveLevels(loud, w), passes, 64);
                True(h[0] < 64 * 0.5f && h[^1] < 64 * 0.5f, $"{w} wide: low beside the corners ({h[0]:0} and {h[^1]:0} of 64)");
                True(h[0] < h[1] && h[1] < h[2] && h[^1] < h[^2] && h[^2] < h[^3], $"{w} wide: and climbing from both");
                True(Math.Abs(h[h.Length / 2] - 64) < 0.01f, $"{w} wide: full height in the middle ({h[h.Length / 2]:0})");
                // its travelling crests never pass the sound's height, nor let a trough down to the edge
                for (double phase = 0; phase < 6.3; phase += 0.7)
                {
                    var l = Isola.Island.Island.Rippled(h, w, 124, phase);
                    for (int i = 0; i < l.Length; i++) True(l[i] <= h[i] + 0.01f && l[i] >= h[i] * 0.45f, $"{w} wide: point {i} at {l[i]:0} of {h[i]:0}");
                }
            }
    }
}
