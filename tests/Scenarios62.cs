using System.Runtime.InteropServices;
using Isola.App;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Box = Isola.Render.Box;

namespace Isola.Tests;

/// <summary>1.20's last round: shortcut fields, sounds on time, first-start defaults, logs that survive a power cut.</summary>
public static partial class Scenarios
{
    const uint CtrlAlt = Win32.MOD_CONTROL | Win32.MOD_ALT;

    [Scenario("a shortcut in Settings: a click listens, the keys pressed become it, Esc leaves it with none, a click elsewhere changes nothing; a bare letter or keys another shortcut or app has are refused with the reason")]
    public static void ShortcutFieldsTakeKeys()
    {
        using var rig = new SettingsRig(new Hub(), new Config());
        rig.W.GoTo("Capture"); rig.Frames(20);
        rig.Shot("keys-idle");
        void Click(string id) { var z = rig.W.UxForTest.Find("key:" + id); True(z != null, id + " is a field"); z.Click(); rig.Frames(2); }
        void Press(uint mods, int vk) { rig.W.KeyMessageForTest(mods == Win32.MOD_ALT || mods == CtrlAlt ? 0x104u : 0x100u, vk, mods); rig.Frames(2); }

        Click("hkcap");
        Eq("hkcap", rig.W.KeyFieldForTest, "listening");
        rig.W.KeyMessageForTest(0x100, 0x11, Win32.MOD_CONTROL); rig.Frames(8); rig.Shot("keys-listening");
        Eq("Ctrl+Alt+F1", rig.Cfg.CaptureHotkey, "a modifier alone isn't a shortcut yet");
        Press(Win32.MOD_CONTROL | Win32.MOD_SHIFT, 'X');
        Eq("Ctrl+Shift+X", rig.Cfg.CaptureHotkey, "the keys pressed are it");
        Eq(null, rig.W.KeyFieldForTest, "and it stops listening");

        Click("hkrec");
        Press(0, 'K');
        True(rig.W.KeyFieldForTest == "hkrec" && rig.W.KeySaysForTest.StartsWith("Add Ctrl"), $"a letter alone would take that letter from every app: {rig.W.KeySaysForTest}");
        rig.Frames(10); rig.Shot("keys-refused");
        Press(Win32.MOD_CONTROL | Win32.MOD_SHIFT, 'X');
        True(rig.W.KeyFieldForTest == "hkrec" && rig.W.KeySaysForTest.Contains("Capture"), $"another shortcut's keys say whose: {rig.W.KeySaysForTest}");
        // a shortcut some other app has: Windows gives that app the press, and only the release comes here
        rig.W.KeyMessageForTest(0x101, 'Q', CtrlAlt); rig.Frames(2);
        True(rig.W.KeySaysForTest.Contains("Ctrl+Alt+Q is already used by another app"), $"taken elsewhere: {rig.W.KeySaysForTest}");
        Eq("Ctrl+Alt+F2", rig.Cfg.RecordHotkey, "none of that changed it");
        Press(0, 0x1B);
        Eq("", rig.Cfg.RecordHotkey, "Esc: no keys");
        Eq(null, rig.W.KeyFieldForTest, "done");
        rig.Frames(10); rig.Shot("keys-none");

        Click("hktext");
        True(rig.W.UxForTest.Find("f:hktext") == null, "no text box to type into");
        rig.W.GoTo("Shortcuts" is var s && SettingsWindow.Sections.Any(x => x.name == s) ? s : "Search & Keys"); rig.Frames(10);
        Eq(null, rig.W.KeyFieldForTest, "another page: it stops listening");
        Eq("Ctrl+Alt+F3", rig.Cfg.TextHotkey, "as it was");
        Click("hks");
        // Alt+Space, as Windows sends it: the character after it would open the window's own menu
        rig.W.KeyMessageForTest(0x100, 0x12, Win32.MOD_ALT);
        Press(Win32.MOD_ALT, 'J');
        Eq("Alt+J", rig.Cfg.SearchHotkey, "with Alt");
        rig.Shot("keys-search");
        // the same keys however they're written: Win+Alt+V as it comes is Alt+Win+V to someone pressing it
        Click("hkmute"); Press(Win32.MOD_WIN | Win32.MOD_ALT, 'V'); True(rig.W.KeyFieldForTest == "hkmute" && rig.W.KeySaysForTest.Contains("Open the clipboard history"), $"the clipboard's: {rig.W.KeySaysForTest}"); Press(0, 0x1B);
        True(Hotkey.Same("Win+Alt+V", "alt+win+v") && !Hotkey.Same("Win+Alt+V", "Ctrl+Alt+V") && !Hotkey.Same("", ""), "the same keys, and not"); Eq("Win+Ctrl+Alt+Shift+V", Hotkey.Format(15, 'V'), "Win first, as Windows writes them");
        // PrintScreen only ever says it was let go
        Click("hkmute");
        rig.W.KeyMessageForTest(0x101, 0x2C, 0); rig.Frames(2);
        Eq("PrintScreen", rig.Cfg.MuteHotkey, "PrintScreen on its own");
    }

    [Scenario("a shortcut reads back as it was written: every key with a name, with and without modifiers")]
    public static void ShortcutsRoundTrip()
    {
        int n = 0;
        for (uint vk = 1; vk < 255; vk++)
        {
            if (Hotkey.ModifierOf((int)vk) != 0 || Hotkey.Format(CtrlAlt, vk) is not { } s) continue;
            True(Hotkey.TryParse(s, out var m, out var k) && m == CtrlAlt && k == vk, $"{s} ({vk:x}) -> {k:x}");
            n++;
        }
        True(n > 90, $"{n} keys have a name");
        foreach (var d in new[] { new Config().CaptureHotkey, new Config().RecordHotkey, new Config().TextHotkey, new Config().ColorHotkey })
            True(Hotkey.TryParse(d, out var m, out var k) && m == CtrlAlt && k is >= 0x70 and <= 0x73, $"a capture key by default: {d}");
        True(Hotkey.TryParse("F13", out _, out _), "a macro key on its own");
        False(Hotkey.TryParse("F5", out _, out _), "F5 alone belongs to every app");
    }

    [Scenario("previewing a repeating sound plays whole rounds and rings out: it isn't looped, and it ends in silence, every ringtone and timer sound")]
    public static void PreviewsRingOut()
    {
        NewIsland();
        var oldOut = Sounds.Output; var oldSilence = Sounds.Silence;
        uint flags = 0; short[] heard = null;
        Sounds.Output = (wav, f) => { flags = f; int bytes = Marshal.ReadInt32(wav, 40); heard = new short[bytes / 2]; Marshal.Copy(wav + 44, heard, 0, heard.Length); return true; };
        Sounds.Silence = () => { };
        try
        {
            foreach (var kind in new[] { Sounds.Call, Sounds.Timer })
            foreach (var (id, _) in Sounds.Choices(kind))
            {
                Sounds.Preview(kind, 0.6f, id);
                Eq(0u, flags & Win32.SND_LOOP, $"{kind} {id}: played once through");
                double loudest = heard.Max(x => Math.Abs((int)x)), end = heard[^(Sounds.Rate / 50 * 2)..].Max(x => Math.Abs((int)x));
                True(end < loudest * 0.004, $"{kind} {id}: quiet by its last 20 ms ({end} of {loudest})");
                double secs = heard.Length / 2.0 / Sounds.Rate;
                True(secs is > 2.5 and < 10, $"{kind} {id}: long enough to hear it repeat ({secs:0.0} s)");
                Sounds.Play(kind, 0.6f, id);
                Eq(Win32.SND_LOOP, flags & Win32.SND_LOOP, $"{kind} {id}: the real one still repeats");
                Sounds.Stop();
            }
        }
        finally { Sounds.Output = oldOut; Sounds.Silence = oldSilence; Sounds.Stop(); Sounds.Doze(); }
    }

    [Scenario("a sound that was seen coming doesn't wait for the output to wake: the silence in front of it shrinks by how long the output has been waking")]
    public static void ExpectedSoundsStartSooner()
    {
        var (_, _, clock) = NewIsland();
        var oldBt = Sounds.OutputIsBluetooth; var oldAwake = Sounds.OutputAwake; var oldOpen = Sounds.KeepOutputOpen;
        var opened = new List<double>();
        try
        {
            Sounds.OutputIsBluetooth = () => true; Sounds.OutputAwake = () => false; Sounds.KeepOutputOpen = opened.Add;
            Sounds.Doze();
            Near(Sounds.LeadInBluetooth, Sounds.LeadFor(Sounds.Notification), 0.001, "out of nowhere: all of it");
            Sounds.Expect(2);
            Eq(1, opened.Count, "the output is opened");
            clock.Advance(0.15);
            Near(Sounds.LeadInBluetooth - 0.15, Sounds.LeadFor(Sounds.Notification), 0.02, "0.15 s later, that much less");
            clock.Advance(0.5);
            Near(0, Sounds.LeadFor(Sounds.Notification), 0.001, "awake: none");
            for (int i = 0; i < 20; i++) { Sounds.Expect(2); clock.Advance(0.05); }
            True(opened.Count <= 5, $"the pointer moving over the page doesn't open it again and again ({opened.Count})");
            Near(0, Sounds.LeadFor(Sounds.Notification), 0.001, "kept open, still none");
            clock.Advance(4);
            Near(Sounds.LeadInBluetooth, Sounds.LeadFor(Sounds.Notification), 0.001, "closed again: all of it");
            Sounds.KeepOutputOpen = _ => throw new InvalidOperationException("no device");
            Sounds.Expect(2);
            Near(Sounds.LeadInBluetooth, Sounds.LeadFor(Sounds.Notification), 0.001, "it couldn't be opened: the sound keeps its silence");
        }
        finally { Sounds.OutputIsBluetooth = oldBt; Sounds.OutputAwake = oldAwake; Sounds.KeepOutputOpen = oldOpen; Sounds.Doze(); }
    }

    [Scenario("a change to Windows' notification store is looked into at once, not at the next 1.5 s; the feed's own reading of it doesn't set it off again")]
    public static void NotificationsDontWaitForTheTimer()
    {
        var (_, _, clock) = NewIsland();
        string dir = Path.Combine(Path.GetTempPath(), "isola-wpn-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(dir);
        string was = NotificationFeed.StoreFolder;
        try
        {
            NotificationFeed.StoreFolder = dir;
            var feed = new NotificationFeed(clock); int stirred = 0; feed.Stirring += () => stirred++;
            False(feed.StoreChanged(), "not running: nothing");
            feed.Pretend();
            True(feed.StoreChanged(), "a change: looked into");
            Eq(1, stirred, "and said, so the sound can get ready");
            False(feed.StoreChanged(), "the rest of the same write doesn't count again");
            clock.Advance(0.4);   // a slow read
            Near(0.2, feed.NextLook(false), 0.001, "nothing there yet: one more look soon");
            False(feed.StoreChanged(), "the store settling after the feed's own reading: nothing");
            clock.Advance(0.2);
            Near(1.5, feed.NextLook(false), 0.001, "then back to the timer");
            clock.Advance(0.2);
            True(feed.StoreChanged(), "the next change counts");
            Near(1.5, feed.NextLook(true), 0.001, "found: no second look");

            // the real watcher on a real file
            clock.Advance(1); stirred = 0;
            feed.Watch();
            File.WriteAllText(Path.Combine(dir, "wpndatabase.db-wal"), "x");
            for (int i = 0; i < 100 && stirred == 0; i++) { Thread.Sleep(10); Ui.Drain(); }
            Eq(1, stirred, "a write to the store reaches the feed");
            feed.Stop();
            NotificationFeed.StoreFolder = Path.Combine(dir, "gone");
            var other = new NotificationFeed(clock); other.Pretend(); other.Watch(); other.Stop();   // no such folder: the timer alone
        }
        finally { NotificationFeed.StoreFolder = was; try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("the log reaches the disk itself within a moment, a line before something risky is there when it starts, and a disk that doesn't answer holds that up for 50 ms at most; settings save the same way")]
    public static void LogsSurviveAPowerCut()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-disk-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(dir);
        string log = Path.Combine(dir, "a.log");
        var flush = Isola.Shared.Vault.ToDisk;
        try
        {
            Log.Init(log);
            int at = Log.ToDisk;
            Log.D("test", "an ordinary line");
            for (int i = 0; i < 100 && Log.ToDisk == at; i++) Thread.Sleep(10);
            True(Log.ToDisk > at && File.ReadAllText(log).Contains("an ordinary line"), "written through to the disk");
            Log.D("test", "before it"); Log.First("test", "opening the graphics card");
            var text = File.ReadAllText(log);
            True(text.IndexOf("before it", StringComparison.Ordinal) is var b && b > 0 && text.IndexOf("opening the graphics card", StringComparison.Ordinal) > b, "on disk when the call returns, with what came before it");
            Log.SlowDisk = 600;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Log.First("test", "a disk asleep");
            True(sw.ElapsedMilliseconds < 200, $"it isn't waited for ({sw.ElapsedMilliseconds} ms)");
            sw.Restart(); Log.D("test", "and an ordinary line doesn't wait at all");
            True(sw.ElapsedMilliseconds < 30, $"{sw.ElapsedMilliseconds} ms");
            Log.SlowDisk = 0;
            Thread.Sleep(900);

            string file = Path.Combine(dir, "settings.json"); int pushed = 0;
            Isola.Shared.Vault.ToDisk = h => { pushed++; flush(h); };
            Isola.Shared.Vault.WriteText(file, "one");
            True(pushed == 1 && Isola.Shared.Vault.ReadText(file) == "one", "a settings file is on the disk before it takes the old one's place");
            Isola.Shared.Vault.ToDisk = _ => Thread.Sleep(1500);
            sw.Restart(); Isola.Shared.Vault.WriteText(file, "two");
            True(sw.ElapsedMilliseconds < 800, $"a slow disk: saved without waiting for it ({sw.ElapsedMilliseconds} ms)");
            Eq("two", Isola.Shared.Vault.ReadText(file), "and saved");
        }
        finally { Log.SlowDisk = 0; Isola.Shared.Vault.ToDisk = flush; Log.Init(null); try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("a first start: the clock and temperature are Windows' region's, notifications show on the island, the strip is short, it tucks away after 5 minutes; settings already saved keep every choice")]
    public static void FirstStartDefaults()
    {
        var read = Region.Read;
        string dir = Path.Combine(Path.GetTempPath(), "isola-first-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(dir);
        try
        {
            void Pc(string time, string geo) => Region.Read = (sub, name) => name == "sShortTime" ? time : name == "Name" ? geo : null;
            Pc("HH:mm", "FR");
            string file = Path.Combine(dir, "isola.config.json");
            var c = Config.Load(file);
            True(c.Use24Hour && !c.Fahrenheit, "France: 24 hours, Celsius");
            True(c.Notifications && c.HideWindowsBanners && c.Calls, "notifications and calls on the island, Windows' popups hidden");
            Eq("fps cpu gpu ram time", string.Join(" ", c.StripItems), "a short strip");
            Eq(5.0, c.AutoHideMinutes, "5 minutes");
            False(c.HiddenTabs.Contains("clipboard") || c.HiddenTabs.Contains("controls"), "every tab on");
            Eq("bloom classic-warm sweep-triple bubble energy sink drop", string.Join(" ", c.NotificationTone, c.Ringtone, c.TimerTone, c.DeviceTone, c.ChargeTone, c.LowTone, c.NoticeTone), "the sounds");
            Eq("notifications weather", string.Join(" ", c.Introduce), "two things to say once");
            Pc("h:mm tt", "US");
            c = Config.FirstStart();
            True(!c.Use24Hour && c.Fahrenheit, "the US: 12 hours, Fahrenheit");
            Pc("H 'h' mm", "CA");
            c = Config.FirstStart();
            True(c.Use24Hour && !c.Fahrenheit, "24 hours with words in the pattern, Celsius");
            Region.Read = (_, _) => null;
            c = Config.FirstStart();
            True(!c.Use24Hour && !c.Fahrenheit, "Windows won't say: as before");

            // someone who already has Isola
            Pc("HH:mm", "US");
            var mine = new Config { Notifications = false, Fahrenheit = false, Use24Hour = false, AutoHideMinutes = 2, CaptureHotkey = "Alt+Shift+S" };
            mine.Save(file);
            c = Config.Load(file);
            True(!c.Notifications && !c.Fahrenheit && !c.Use24Hour && c.AutoHideMinutes == 2 && c.CaptureHotkey == "Alt+Shift+S" && c.Introduce.Count == 0, "keeps all of it, and is told nothing");
        }
        finally { Region.Read = read; try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("what a first start says: notifications are here now, once they really are and the island is quiet, with Windows' popups a press away; the weather offered from the second day, unless it's set up; each once")]
    public static void IntroductionsOnce()
    {
        var (isl, _, clock) = NewIsland(new Config { Introduce = new() { "notifications", "weather" }, FirstRun = new DateTime(2026, 11, 14, 15, 0, 0) });
        var c = isl.Cfg; int popups = 0, city = 0;
        bool Tick(DateTime now, bool on = true, bool wx = false) => Introductions.Tick(isl, c, now, on, wx, () => popups++, () => city++);
        var first = c.FirstRun.Value;
        False(Tick(first.AddMinutes(1), on: false), "Windows hasn't allowed it: nothing to say yet");
        isl.Alert(new Alert { Key = "x", Kind = "info", Title = "Something", Seconds = 3 }); clock.Advance(0.5, isl);
        False(Tick(first.AddMinutes(1)), "something else is showing");
        clock.Advance(6, isl);
        True(Tick(first.AddMinutes(2)), "said");
        clock.Advance(0.6, isl);
        Eq("intro", isl.CurrentAlert?.Key, "on the island");
        Shot61(isl, "intro-notifications", 700, 160);
        isl.CurrentAlert.Actions[0].Run(); Eq(1, popups, "Windows' popups are a press away");
        isl.DismissAlert("intro"); clock.Advance(1, isl);
        False(Tick(first.AddHours(3)), "the weather waits for another day");
        True(Tick(first.AddHours(20)), "the next day");
        clock.Advance(0.6, isl);
        Shot61(isl, "intro-weather", 700, 160);
        isl.CurrentAlert.Actions[0].Run(); Eq(1, city, "to its city");
        isl.DismissAlert("intro"); clock.Advance(1, isl);
        False(Tick(first.AddDays(9)), "never again");
        c.Introduce = new() { "weather" };
        Tick(first.AddDays(2), wx: true); clock.Advance(0.6, isl);
        Eq(null, isl.CurrentAlert, "already set up: not offered");
        Eq(0, c.Introduce.Count, "and done with");
    }

    [Scenario("the weather's offer opens Settings at the city, its box ready to type in")]
    public static void WeatherOfferOpensTheCity()
    {
        using var rig = new SettingsRig(new Hub(), new Config());
        rig.W.EditCity(); rig.Frames(60);
        Eq("city", rig.W.FocusForTest, "the box is being typed in");
        var z = rig.W.UxForTest.Find("f:city");
        True(z != null && z.Box.Y > 60 && z.Box.Bottom < 700, $"and in view ({z?.Box.Y:0})");
        rig.W.TypeForTest("Springfield"); rig.Frames(60); Ui.RunTimers(); rig.Frames(2);
        Eq("Springfield", rig.Cfg.City, "what's typed is the city");
    }

    [Scenario("the Controls tab repeats nothing: no Bluetooth while Devices is on the island, no volume while Sound is; with those tabs hidden, both are here, and the tab is as tall as what it holds")]
    public static void ControlsRepeatsNothing()
    {
        foreach (bool hidden in new[] { false, true })
        {
            var cfg = new Config();
            if (hidden) cfg.HiddenTabs = new() { "devices", "sound" };
            var (isl, _, clock) = NewIsland(cfg);
            isl.Svc.Switches = new FakeSwitches();
            isl.Svc.Audio = new AudioService();
            using var off = new Offscreen(1000, 520);
            isl.Expand(isl.P.Dashboard.TabIndex("controls"));
            for (int k = 0; k < 90; k++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
            Shot61(isl, "controls-" + (hidden ? "alone" : "with"), 800, 420);
            Eq(hidden, isl.Ux.Find("ctl:vol") != null, $"volume, Sound hidden {hidden}");
            float last = isl.Ux.Find(hidden ? "ctl:vol" : "ctl:bright").Box.Bottom;
            True(isl.Shape.Bottom - last is > 14 and < 44, $"its edge is close under the last row ({isl.Shape.Bottom - last:0})");
            var tiles = new[] { "ctl:wifi", "ctl:focus", "ctl:night" }.Select(i => isl.Ux.Find(i).Box).ToList();
            float gap = tiles[1].X - tiles[0].Right;
            if (hidden) True(gap > tiles[0].W, "room left for Bluetooth's tile between them");
            else Near(10, gap, 0.6, "the three tiles side by side, no hole where Bluetooth was");
        }
    }

    [Scenario("the Wi-Fi signal counts as Windows' icon does: four bars, and what Windows reports as 4 or 5 is full")]
    public static void WifiBarsAsWindowsDrawsThem()
    {
        Eq("0 1 2 3 4 4", string.Join(" ", Enumerable.Range(0, 6).Select(PerfExtras.IconBars)), "Windows' 0 to 5 onto its icon's four");
        True(Dashboard("4").Contains("full signal"), "full is said as full");
        True(Dashboard("2").Contains("2 of 4 bars"), "less, in bars");
        static string Dashboard(string bars) => DashboardPage.Footer(new PerfSample { WifiBars = int.Parse(bars) });
    }

    [Scenario("the cover's glow on Now Playing fades out behind the tabs instead of ending in a straight line")]
    public static void CoverGlowIsntCut()
    {
        var song = TestSong(); song.Palette = new[] { Col.Hex(0x4488ff) };
        var (isl, _, clock, off, run) = Drawn(new Config { Theme = "ink", Lyrics = false, MediaWaveform = false, Glow = false }, song);
        using (off)
        {
            ((FakeMedia)isl.Svc.Media).Level = 0.9f;
            isl.Expand(isl.P.Dashboard.TabIndex("media")); run(2.5);
            Shot61(isl, "np-glow", 900);
            var px = off.Pixels(700);
            var strip = isl.Ux.Find("tab:wheel").Box;
            // straight up through the glow from the cover's top, left of the tabs' own track: no step from lit to dark
            int x = (int)isl.Shape.X + 40; float biggest = 0; int at = 0;
            float Blue(int y) => px[(y * 1100 + x) * 4];
            int top = (int)strip.Bottom + 2, end = (int)strip.Bottom + 14;   // the cover itself starts 4 px lower
            for (int y = top; y < end; y++) if (Math.Abs(Blue(y + 1) - Blue(y)) > biggest) { biggest = Math.Abs(Blue(y + 1) - Blue(y)); at = y; }
            True(Blue(end) > 20, $"the glow is there above the cover ({Blue(end)})");
            True(biggest <= 9, $"it fades evenly (biggest step {biggest} at {at - strip.Bottom:0} under the tabs)");
        }
    }

    [Scenario("the visualizer's bars grow out of the island's edge: as wide where they meet it as above, no rounded feet, in Ink too")]
    public static void BarsHaveNoFeet()
    {
        var (isl, _, clock) = NewIsland(new Config { Theme = "ink", Lyrics = false });
        isl.Svc.Media = new FakeMedia(clock) { Current = TestSong(), Level = 0.8f, Spectrum = Enumerable.Repeat(0.8f, SpectrumAnalyzer.Bands).ToArray() };
        using var off = new Offscreen(1000, 520);
        isl.ActivityChanged();
        isl.Expand(isl.P.Dashboard.TabIndex("media"));
        for (int i = 0; i < 180; i++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
        Shot61(isl, "ink-bars", 900, 420);
        var px = off.Pixels(520);
        int Lit(int y) { int n = 0; for (int x = (int)isl.Shape.X + 60; x < isl.Shape.Right - 60; x++) if (px[(y * 1000 + x) * 4] > 60) n++; return n; }
        int edge = (int)Math.Floor(isl.Shape.Bottom) - 1;
        True(Lit(edge - 6) > 100, $"bars above the edge ({Lit(edge - 6)} px lit)");
        True(Lit(edge) > Lit(edge - 6) * 0.9, $"as wide at the edge ({Lit(edge)} px against {Lit(edge - 6)})");
    }

    [Scenario("opening the island on a tab in the middle of the row finds the row already scrolled there: nothing slides or bounces on the way")]
    public static void TabsOpenInPlace()
    {
        foreach (var tab in new[] { "media", "notes", "downloads", "convert", "timer" })
        {
            var (isl, _, clock) = NewIsland(new Config { Theme = "ink" });
            isl.Svc.Media = new FakeMedia(clock) { Current = TestSong() };
            using var off = new Offscreen(1000, 520);
            void Frame() { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
            isl.Expand(isl.P.Dashboard.TabIndex(tab));
            for (int i = 0; i < 150; i++) Frame();
            float rest = isl.Ux.Find("tab:" + tab).Box.X - isl.Shape.CX;
            for (int round = 0; round < 2; round++)
            {
                isl.CloseToRest("test");
                for (int i = 0; i < 150; i++) Frame();
                isl.Expand();
                float lo = 0, hi = 0; int seen = 0; var path = new List<string>();
                for (int i = 0; i < 90; i++)
                {
                    Frame();
                    if (isl.Ux.Find("tab:" + tab) is not { } z) continue;
                    float d = z.Box.X - isl.Shape.CX - rest; seen++;
                    lo = Math.Min(lo, d); hi = Math.Max(hi, d);
                    if (i % 3 == 0) path.Add($"{d:0.0}");
                }
                True(seen > 40 && hi - lo < 1.5f, $"{tab}: still from the first frame ({string.Join(" ", path)})");
            }
        }
    }
}
