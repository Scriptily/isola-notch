using Isola.App;
using Isola.Island;
using Isola.Render;
using System.Net;
using System.Net.Sockets;
using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    [Scenario("the wheel over the resting or hover island turns the volume 2% a notch with the volume bar, turning it up unmutes, a touchpad's small steps add up; not when it's off, not over the open island")]
    public static void ScrollVolume()
    {
        var (isl, _, clock) = NewIsland(new Config { Style = "notch" });
        var au = new AudioService(); au.SetVolume(0.40f);
        isl.Svc.Audio = au;
        using var off = new Offscreen(1000, 400);
        void Run(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        Run(1);
        Eq(Mode.Rest, isl.Mode, "resting");
        var b = isl.Shape;
        isl.Wheel(b.CX, b.CY, 120, false); Run(0.1);
        Near(0.42, au.Volume, 0.001, "a notch up: 2% louder");
        Eq(Mode.Hud, isl.Mode, "the volume bar shows it");
        Near(0.42, isl.CurrentHud.value, 0.001, "at the new level");
        isl.Wheel(b.CX, b.CY, -120, false); isl.Wheel(b.CX, b.CY, -120, false); isl.Wheel(b.CX, b.CY, -120, false); Run(0.1);
        Near(0.36, au.Volume, 0.001, "three down while the bar is up");
        for (int k = 0; k < 4; k++) isl.Wheel(b.CX, b.CY, 30, false);
        Near(0.38, au.Volume, 0.001, "four touchpad steps of a quarter notch: one notch");
        isl.Wheel(b.CX, b.CY, 90, false); isl.Wheel(b.CX, b.CY, 90, false);
        Near(0.40, au.Volume, 0.001, "a notch and a half: one notch");
        isl.Wheel(b.CX, b.CY, 60, false);
        Near(0.42, au.Volume, 0.001, "and the half left over counts toward the next");
        for (int k = 0; k < 2; k++) isl.Wheel(b.CX, b.CY, -120, false);
        au.ToggleMute();
        isl.Wheel(b.CX, b.CY, -120, false);
        True(au.Muted, "down while muted stays muted");
        isl.Wheel(b.CX, b.CY, 120, false);
        False(au.Muted, "up unmutes, like the volume keys");
        for (int k = 0; k < 60; k++) isl.Wheel(b.CX, b.CY, 120, false);
        Near(1.0, au.Volume, 0.001, "stops at 100%");
        Run(4);
        isl.Cfg.ScrollVolume = false;
        isl.Wheel(b.CX, b.CY, -120, false);
        Near(1.0, au.Volume, 0.001, "turned off: the wheel does nothing");
        isl.Cfg.ScrollVolume = true;
        isl.Expand(isl.P.Dashboard.TabIndex("home")); Run(1);
        var e = isl.Shape;
        isl.Wheel(e.CX, e.CY, -120, false);
        Near(1.0, au.Volume, 0.001, "the open island keeps the wheel for its own lists");
        Eq(true, new Config().ScrollVolume, "on by default");
    }

    [Scenario("the wheel scrolls the Sound tab's list past its sliders and changes none of them; with Shift held it moves the one under the pointer 2% a notch and the list stays; tried without Shift where nothing scrolls, the slider says so")]
    public static void SliderWheelLatch()
    {
        var (isl, _, clock) = NewIsland(new Config { Style = "notch" });
        var au = new AudioService();
        for (int i = 0; i < 4; i++) au.Outputs.Add(new OutputDevice { Id = "out" + i, Name = "Speakers " + (i + 1), Default = i == 1, Volume = 0.5f });   // (the one in use shows its slider)
        for (int i = 0; i < 6; i++) au.Apps.Add(new AppSession { Key = "app" + i, Name = "App " + (i + 1), Volume = 0.8f, Active = true });
        isl.Svc.Audio = au;
        using var off = new Offscreen(1000, 600);
        void Run(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        Run(1);
        isl.Expand(isl.P.Dashboard.TabIndex("sound")); Run(1.2);
        var s1 = isl.Ux.Find("outvol:out1");
        True(s1 != null, "the second speaker's slider");
        var list = isl.Ux.Find("sound:scroll").Box;
        float y0 = s1.Box.CY;
        // a scroll starts on a row's name, then the slider of the next row passes under the pointer
        isl.Wheel(list.X + 60, s1.Box.CY, -120, false); Run(0.05);
        isl.Wheel(s1.Box.CX, isl.Ux.Find("outvol:out1").Box.CY, -120, false); Run(0.3);
        Near(0.5, au.Outputs[1].Volume, 0.001, "the slider it passed didn't move");
        True(isl.Ux.Find("outvol:out1").Box.CY < y0 - 40, $"the list scrolled ({y0} -> {isl.Ux.Find("outvol:out1").Box.CY})");
        Run(0.6);
        void Top() { isl.Wheel(list.X + 60, list.CY, 2400, false); Run(1); }
        var s = isl.Ux.Find("outvol:out1").Box;
        isl.Wheel(s.CX, s.CY, 120, false); Run(0.3); Near(0.5, au.Outputs[1].Volume, 0.001, "a new scroll starting on a slider: the list's"); Eq(null, isl.Ux.Find("outvol:out1").Tooltip, "which scrolled: nothing to explain"); Top();
        s = isl.Ux.Find("outvol:out1").Box;
        isl.Wheel(s.CX, s.CY, 120, false, shift: true); Run(0.1); isl.Wheel(s.CX, s.CY, 120, false, shift: true); Run(0.3);
        Near(0.54, au.Outputs[1].Volume, 0.001, "with Shift: its volume, 2% a notch"); Near(s.CY, isl.Ux.Find("outvol:out1").Box.CY, 0.5, "and the list stays"); au.Outputs[1].Volume = 0.5f;
        isl.Wheel(list.X + 60, s.CY, -120, false, shift: true); Run(0.3); True(isl.Ux.Find("outvol:out1").Box.CY < s.CY - 10, "Shift beside the sliders scrolls as ever"); Top();
        // a list short enough to fit: nothing to scroll, and still nothing changes without Shift
        while (au.Apps.Count > 1) au.Apps.RemoveAt(au.Apps.Count - 1);
        while (au.Outputs.Count > 2) au.Outputs.RemoveAt(au.Outputs.Count - 1);
        Run(1);
        s = isl.Ux.Find("outvol:out1").Box;
        isl.Wheel(s.CX, s.CY, 120, false); Run(0.1);
        Near(0.5, au.Outputs[1].Volume, 0.001, "a short list: the wheel alone changes nothing"); Eq("Hold Shift and scroll to change it", isl.Ux.Find("outvol:out1").Tooltip, "and the slider says what does");
        isl.Wheel(s.CX, s.CY, -120, false, shift: true); isl.Wheel(s.CX, s.CY, -120, false, shift: true); Run(0.1);
        Near(0.46, au.Outputs[1].Volume, 0.001, "two quick notches count as two");
        Run(3.5); isl.Host.RequestFrame(); Run(0.1); Eq(null, isl.Ux.Find("outvol:out1").Tooltip, "said for a moment");
        False(isl.Ux.WheelAt(-50, -50, 120, false, clock.Now), "nothing under the pointer: not taken");
    }

    [Scenario("Shift and the wheel over a dimmable light's tile dim it 5% a notch: the tile shows it at once, and Home Assistant gets one request once the notches stop")]
    public static void HaWheelBrightness()
    {
        var (ha, fake, clock, listener) = Ha("light.desk");
        try
        {
            fake.Entity("light.desk", "on", "Desk Lamp", "\"brightness\":128,\"supported_color_modes\":[\"brightness\"]");
            Refresh(ha, clock);
            var (isl, _, iclock) = NewIsland(new Config { HaEntities = new() { "light.desk" } });
            isl.Svc.Ha = ha;
            isl.Expand(isl.P.Dashboard.TabIndex("home"));
            using var off = new Offscreen(1000, 520);
            void Run(double s) { for (double k = 0; k < s; k += 1 / 60.0) { iclock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            Run(0.6);
            var tile = isl.Ux.Find("ha:light.desk").Box;
            double before = ha.Entities["light.desk"].Brightness;
            isl.Wheel(tile.CX, tile.CY, 120, false); Run(0.05); Near(before, ha.Entities["light.desk"].Brightness, 0.001, "without Shift, nothing");
            for (int k = 0; k < 3; k++) { isl.Wheel(tile.CX, tile.CY, 120, false, shift: true); Run(0.05); }
            Near(ha.Entities["light.desk"].Brightness, before + 0.15, 0.01, "three notches up: 15% brighter on the tile at once");
            Eq(0, fake.Calls.Count, "nothing sent while the notches come");
            Run(0.6);
            for (int i = 0; i < 200 && fake.Calls.Count < 1; i++) Thread.Sleep(5);
            Eq(1, fake.Calls.Count, "one request once they stop: " + string.Join(", ", fake.Calls));
            True(fake.Calls[0].Contains("light/turn_on") && fake.Calls[0].Contains("brightness"), "setting the brightness: " + fake.Calls[0]);
        }
        finally { listener.Stop(); }
    }
}

public static partial class Scenarios
{
    [Scenario("clipboard pins and search: a pin sits above the history (shown once), stays through Clear all and a restart, is stored encrypted, copies back (text and pictures); the search finds any part ignoring case and accents, Enter copies the first match, Esc clears then leaves")]
    public static void ClipboardPinsAndSearch()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-pins-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string png = Path.Combine(dir, "pic.png");
            using (var pic = new Offscreen(40, 20)) { pic.Draw(c => c.Fill(new Box(0, 0, 40, 20), Col.Hex(0x0a84ff), 0)); pic.SavePng(png); }
            byte[] picBytes = File.ReadAllBytes(png);
            ClipItem[] Items() => new[]
            {
                new ClipItem { Id = "c1", Kind = "text", Text = "Invoice 2041 for Northwind Traders", At = DateTime.Now.AddMinutes(-2) },
                new ClipItem { Id = "c4", Kind = "image", Text = "Image", Image = picBytes, At = DateTime.Now.AddMinutes(-2.5) },
                new ClipItem { Id = "c5", Kind = "files", Text = "report.pdf", At = DateTime.Now.AddMinutes(-3) },
                new ClipItem { Id = "c2", Kind = "text", Text = "Café on Maple Street", At = DateTime.Now.AddMinutes(-5) },
                new ClipItem { Id = "c3", Kind = "text", Text = "lunch order: two soups", At = DateTime.Now.AddMinutes(-9) },
            };
            var (isl, _, clock) = NewIsland();
            var cb = new ClipboardHistory(); cb.Showcase(Items());
            var copiedText = new List<string>(); var copiedPics = new List<(int w, int h, bool png)>();
            cb.TextWriter = s => { copiedText.Add(s); return true; }; cb.ImageWriter = (s, p) => { copiedPics.Add((s.W, s.H, p != null)); return true; };
            string file = Path.Combine(dir, "clip-pins.json");
            isl.Svc.Clipboard = cb; isl.Svc.ClipPins = new ClipPins(file);
            isl.Expand(isl.P.Dashboard.TabIndex("clipboard"));
            using var off = new Offscreen(1000, 700);
            void Step(double t) { for (double d = 0; d < t; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            Ux.Zone Z(string id) => isl.Ux.Find(id);
            Step(0.8);
            // a row's buttons come with the pointer
            Ux.Zone Over(string row, string button) { var b = Z(row).Box; isl.MouseMove(b.CX, b.Y + 20); Step(0.4); return Z(row + button); }
            True(Z("clip:c1:pin") == null, "at rest a row is only what was copied, and when");
            True(Over("clip:c1", ":pin") != null && Over("clip:c4", ":pin") != null, "text and pictures can be pinned");
            True(Z("clip:c5") != null && Over("clip:c5", ":pin") == null, "copied files can't (they couldn't be put back from here)");

            Over("clip:c1", ":pin").Click(); Step(0.5);
            var pin = isl.Svc.ClipPins.Items.Single();
            True(Z("clip:c1") == null, "pinned, it isn't in the history list as well");
            var pz = Z("clip:pin:" + pin.Id);
            True(pz != null && pz.Box.Y < Z("clip:c4").Box.Y, "it's at the top, above the history");
            True(Over("clip:pin:" + pin.Id, ":del") == null && Z("clip:pin:" + pin.Id + ":pin") != null, "a pin's button unpins it; it has no delete of its own");
            False(File.ReadAllText(file).Contains("Northwind"), "the pins file is encrypted: no copied text in it");
            Eq(1, new ClipPins(file).Items.Count, "and read back after a restart");
            if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } shots) off.SavePng(Path.Combine(shots, "clip-pinned.png"));

            pz.Click(); Step(0.1);
            Eq("Invoice 2041 for Northwind Traders", copiedText.LastOrDefault(), "a click on a pin copies it");

            // and by its menu, as a finger held on it opens
            Z("clip:c4").Hold(); Step(0.3); Pick(isl, "Pin to the top", Step);
            var picPin = isl.Svc.ClipPins.Items.First();
            Z("clip:pin:" + picPin.Id).Click(); Step(0.1);
            Eq((40, 20, true), copiedPics.LastOrDefault(), "a pinned picture goes back as a 40 x 20 bitmap, with its PNG");
            Step(1.3); Over("clip:pin:" + picPin.Id, ":pin").Click(); Step(0.3);
            Eq(1, isl.Svc.ClipPins.Items.Count, "unpinned");
            True(Z("clip:c4") != null, "and it's back in the history");

            cb.Clear(); Step(0.4);
            Eq(0, cb.Items.Count, "Clear all empties the history");
            True(Z("clip:pin:" + pin.Id) != null, "the pin stays, as Win+V's do");
            True(Z("clip:more") == null, "nothing left to clear");

            // search
            cb.Showcase(Items()); Step(0.3);
            var dash = isl.P.Dashboard;
            Z("clip:field").Click();
            foreach (char ch in "CAFE") dash.OnChar(isl, ch);
            Step(0.3);
            True(Z("clip:c2") != null, "CAFE finds Café");
            True(Z("clip:c3") == null && Z("clip:pin:" + pin.Id) == null, "the rest are hidden, pins too");
            dash.OnKey(isl, 0x0D, false, false); Step(0.1);
            Eq("Café on Maple Street", copiedText.LastOrDefault(), "Enter copies the first match");
            foreach (char ch in "zzz") dash.OnChar(isl, ch);
            Step(0.2);
            True(!isl.Ux.LiveForTest.Any(z => System.Text.RegularExpressions.Regex.IsMatch(z.Id, @"^clip:(c\d|pin:)")), "nothing matches: no rows");
            dash.OnKey(isl, 0x1B, false, false); Step(0.2);
            True(Z("clip:c4") != null && Z("clip:pin:" + pin.Id) != null, "Esc clears the search: everything's back");
            True(isl.KeyboardTaken, "still typing in it");
            dash.OnKey(isl, 0x1B, false, false); Step(0.1);
            False(isl.KeyboardTaken, "a second Esc leaves the field");
            // the store on its own: a second pin of the same clip unpins it; files aren't pinned; it stops at its limit
            var store = new ClipPins(Path.Combine(dir, "other.json"));
            var one = new ClipItem { Id = "x", Kind = "text", Text = "same words" };
            True(store.Toggle(one) && store.IsPinned(new ClipItem { Id = "y", Kind = "text", Text = "same words" }), "pinned, and the same words copied again are that pin");
            True(store.Toggle(one) && store.Items.Count == 0, "toggled again: unpinned");
            False(store.Toggle(new ClipItem { Id = "f", Kind = "files", Text = "a.txt" }), "files aren't pinned");
            for (int k = 0; k < ClipPins.Max; k++) store.Toggle(new ClipItem { Id = "n" + k, Kind = "text", Text = "note " + k });
            False(store.Toggle(new ClipItem { Id = "z", Kind = "text", Text = "one more" }), $"{ClipPins.Max} pins at most");
            True(DashboardPage.ClipMatches("Invoice 2041", "2041") && !DashboardPage.ClipMatches("Invoice", "invoices"), "any part matches, nothing more");
            Eq("CREME BRULEE A ZURICH", DashboardPage.Fold("Crème brûlée à Zürich"), "accents off, case folded");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}

public static partial class Scenarios
{
    [Scenario("focus sessions: a finished session starts its break and says so, the break asks before the next, every fourth break is three long; Skip and Stop; the run survives a restart")]
    public static void FocusSessions()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-focus-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var (isl, _, clock) = NewIsland();
            var tm = new CountdownTimer(clock) { File = Path.Combine(dir, "timer.json"), Wall = () => clock.Wall };
            isl.Svc.Timer = tm;
            var finished = new List<string>();
            Alert alert = null; int dismissed = 0;
            tm.Finished += (len, closed) => { finished.Add(tm.Phase); alert = App.App.FocusFollowUp(tm, () => dismissed++); };
            void Run(double s) { for (double k = 0; k < s; k += 0.5) clock.Advance(0.5, isl); }

            tm.SetFocusLengths(25 * 60, 5 * 60);
            tm.StartFocus();
            Eq("focus", tm.Phase, "a focus session");
            Run(25 * 60 + 1);
            Eq("focus", finished.Last(), "it finished");
            Eq(1, tm.Round, "one session done");
            True(tm.Running && tm.Phase == "break", "its break started on its own");
            Near(tm.Length, 5 * 60, 0.5, "a 5 minute break");
            Eq("1 focus session done", alert.Title, "and the notice says so");
            Eq("Take 5 min", alert.Subtitle, "with the break's length");
            Run(5 * 60 + 1);
            Eq("Break's over", alert.Title, "the break ends and asks");
            False(tm.Running, "nothing starts on its own after a break");
            alert.Actions.First(a => a.Label == "Focus").Run();
            True(tm.Running && tm.Phase == "focus" && dismissed == 1, "Focus starts session 2");

            // sessions 2-4, the long break after the fourth
            for (int r = 2; r <= 4; r++)
            {
                Run(25 * 60 + 1);
                if (r < 4) { Near(tm.Length, 5 * 60, 0.5, $"after session {r}: a short break"); Run(5 * 60 + 1); tm.StartFocus(); }
            }
            Eq(4, tm.Round, "four done");
            Near(tm.Length, 15 * 60, 0.5, "the fourth break is three breaks long");
            Eq("Take 15 min, a longer break", alert.Subtitle, "and says it's the long one");

            // restart: the break, its run and the lengths come back
            var again = new CountdownTimer(clock) { File = tm.File, Wall = () => clock.Wall };
            again.Load();
            True(again.Running && again.Phase == "break" && again.Round == 4, "a restart keeps the break and the count");
            Near(again.FocusLength, 25 * 60, 0.5, "and the lengths");

            // Skip from a break: focus; from focus: counts it and goes to its break
            tm.Skip();
            Eq("focus", tm.Phase, "skipping the break starts focus");
            tm.Skip();
            True(tm.Phase == "break" && tm.Round == 5, "skipping focus counts it and starts the break");
            tm.Cancel();
            True(!tm.Running && tm.Round == 0 && tm.Phase == "timer", "Stop ends the run: the count starts over");
            tm.StartFocus(); tm.Skip();
            Eq(1, tm.Round, "a new run");
            tm.Start(90);
            True(tm.Round == 0 && tm.Phase == "timer", "a plain timer started meanwhile ends the run too");
            tm.Cancel();

            // a plain timer is just a timer
            tm.Start(60); Run(61);
            Eq(null, App.App.FocusFollowUp(tm, () => { }), "a plain timer rings as before");
            tm.SetFocusLengths(10, 99999);
            True(tm.FocusLength == 60 && tm.BreakLength == 3600, "lengths kept to a minute up to an hour for breaks");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("the Timer tab switches between Timer, Focus and Stopwatch, opens on what's running; focus lengths, start, skip; a stopwatch with laps shows in the island's pill and survives a restart")]
    public static void TimerTabModes()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-sw-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var (isl, _, clock) = NewIsland(new Config { Style = "notch" });
            var tm = new CountdownTimer(clock); isl.Svc.Timer = tm;
            var sw = new LapTimer(clock) { File = Path.Combine(dir, "stopwatch.json"), Wall = () => clock.Wall };
            isl.Svc.Stopwatch = sw;
            using var off = new Offscreen(1000, 520);
            string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
            void Step(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            Ux.Zone Z(string id) => isl.Ux.Find(id);
            isl.Expand(isl.P.Dashboard.TabIndex("timer")); Step(0.8);
            Eq("timer", isl.P.Dashboard.TimerMode, "opens on the timer");
            True(Z("timer:p0") != null && Z("timer:field") != null, "its lengths and field");
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "timer-idle.png"));
            True(Z("timer:field").Box.Bottom <= isl.Shape.Bottom - 8, "the field sits inside the island");

            Z("timer:mode:focus").Click(); Step(0.4);
            True(Z("focus:p1") != null && Z("focus:start") != null, "Focus: its lengths and Start");
            Z("focus:p1").Click(); Step(0.2);
            True(tm.FocusLength == 50 * 60 && tm.BreakLength == 10 * 60, "50 / 10 picked");
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "timer-focus-idle.png"));
            Z("focus:start").Click(); Step(0.4);
            True(tm.Running && tm.Phase == "focus", "Start focus starts it");
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "timer-focus.png"));
            Z("focus:skip").Click(); Step(0.2);
            True(tm.Phase == "break" && tm.Round == 1, "Break: on to its break");
            Z("focus:stop").Click(); Step(0.2);
            False(tm.Running, "Stop");

            Z("timer:mode:stopwatch").Click(); Step(0.4);
            Z("sw:start").Click();
            Step(5.0);
            Z("sw:lap").Click(); Step(3.0);
            Z("sw:lap").Click(); Step(0.5);
            Eq(2, sw.Laps.Count, "two laps");
            // it counts with no end, so nothing fills: the lit seconds are a short tail at every moment, the same a minute on
            foreach (double at in new[] { 0.5, 12.4, 30, 41, 59.9, 60.2, 95, 3599.5 })
            {
                var lit = Enumerable.Range(0, 60).Select(i => DashboardPage.SecondLit(i, at)).ToArray();
                True(lit.Count(l => l > 0) <= 8 && lit.Max() == lit[(int)at % 60] && lit.Max() > 0.75f, $"{at} s: {lit.Count(l => l > 0)} lit, brightest where it is");
            }
            Eq(1, Enumerable.Range(0, 60).Count(i => DashboardPage.SecondLit(i, 0.5) > 0), "just started: one, with no tail from a minute there wasn't");
            Near(sw.Laps[0], 5.0, 0.2, "the first at 5 s");
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "timer-stopwatch.png"));
            Eq("0:08.0", LapTimer.Format(8.04), "tenths under an hour");
            Eq("1:02:03", LapTimer.Format(3723.9), "h:mm:ss past it");

            // closed and opened: the tab opens on the stopwatch, and the pill shows it while it runs
            isl.CloseToRest("test"); Step(1);
            True(CompactPage.Running(isl).Contains("timer"), "the stopwatch has the timer's pill");
            Eq(null, isl.P.Dashboard.TimerModeForTest, "the picked mode is forgotten when the island closes");
            Eq("stopwatch", isl.P.Dashboard.TimerMode, "and it opens on what's running");
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "timer-stopwatch-pill.png"));
            isl.SetMode(Mode.Peek, "hover"); Step(0.6);
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "timer-stopwatch-hover.png"));
            True(Z("act:sw:pp") != null, "hovered, its row has pause and reset");
            Z("act:sw:pp").Click(); Step(0.2);
            True(sw.Paused, "which pause it");
            double held = sw.Elapsed(clock.Now);
            Near(held, 10.3, 0.4, "paused at its time");
            Step(1);
            Near(sw.Elapsed(clock.Now), held, 0.001, "and it holds while paused");

            // a restart keeps it, paused, at its time, with its laps
            var again = new LapTimer(clock) { File = sw.File, Wall = () => clock.Wall };
            again.Load();
            True(again.Running && again.Paused && again.Laps.Count == 2, "restored paused, laps and all");
            Near(again.Elapsed(clock.Now), sw.Elapsed(clock.Now), 0.05, "at the same time");
            sw.PauseResume(); Step(1);
            var running = new LapTimer(clock) { File = sw.File, Wall = () => clock.Wall.AddSeconds(30) };
            running.Load();
            Near(running.Elapsed(clock.Now), sw.Elapsed(clock.Now) + 30, 0.1, "running, the time while closed counts");
            sw.Reset(); Step(0.2);
            False(CompactPage.Running(isl).Contains("timer"), "reset: the pill goes");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}

public static partial class Scenarios
{
    [Scenario("reminders are read the way people say them: at 5 (the next 5), in 20 min, tomorrow, on friday, tonight, every day, weekdays, every monday; a number that isn't a time stays in the text; no time is no reminder")]
    public static void ReminderParsing()
    {
        var now = new DateTime(2026, 11, 18, 15, 0, 0);   // a Wednesday, 3 pm
        string R(string s)
        {
            var r = Reminders.Parse(s, now);
            return r == null ? "null" : $"{r.What} | {r.Due:ddd yyyy-MM-dd HH:mm}{(r.Repeat == "" ? "" : " | " + r.Repeat)}";
        }
        Eq("call Sam | Wed 2026-11-18 17:00", R("remind me to call Sam at 5"), "at 5 in the afternoon is 5 pm today");
        Eq("call Sam | Thu 2026-11-19 08:00", R("remind me to call Sam at 8am"), "8 am has passed: tomorrow");
        Eq("call Sam | Wed 2026-11-18 20:00", R("remind me to call Sam at 8"), "a bare 8 at 3 pm: tonight");
        Eq("stretch | Wed 2026-11-18 15:20", R("remind me to stretch in 20 min"), "in 20 min");
        Eq("check the oven | Wed 2026-11-18 16:30", R("Remind me in 1h 30m to check the oven"), "in 1h 30m, anywhere in the sentence");
        Eq("dentist | Thu 2026-11-19 17:00", R("remind me dentist tomorrow at 5"), "tomorrow at 5 is the afternoon");
        Eq("dentist | Thu 2026-11-19 09:00", R("remind me dentist tomorrow"), "tomorrow alone: 9 am");
        Eq("pay rent | Fri 2026-11-20 09:00", R("remind me to pay rent on friday"), "on friday: this Friday");
        Eq("pay rent | Wed 2026-11-25 09:00", R("remind me to pay rent wednesday"), "a weekday that's today and past 9: next week's");
        Eq("take out the trash | Wed 2026-11-18 20:00", R("remind me to take out the trash tonight"), "tonight: 8 pm");
        Eq("water the plants | Thu 2026-11-19 08:00 | daily", R("remind me to water the plants every day at 8am"), "every day at 8am: from tomorrow");
        Eq("standup | Thu 2026-11-19 09:30 | weekdays", R("standup every weekday at 9:30"), "weekdays");
        Eq("team sync | Mon 2026-11-23 10:00 | weekly", R("remind me team sync every monday at 10"), "every monday at 10");
        Eq("vitamins | Wed 2026-11-18 17:00 | daily", R("remind me vitamins daily at 5"), "daily at 5: 5 pm");
        Eq("buy 2 eggs | Wed 2026-11-18 18:00", R("remind me to buy 2 eggs at 6pm"), "the 2 in the text stays");
        Eq("meeting | Wed 2026-11-18 17:30", R("remind me meeting at 17:30"), "24-hour times");
        Eq("lunch | Thu 2026-11-19 12:00", R("remind me lunch at noon"), "noon has passed: tomorrow");
        Eq("null", R("remind me to call Sam"), "no time: not a reminder");
        Eq("null", R("remind me at 5"), "nothing to remind of");
        Eq("null", R("remind me x at 13pm"), "13 pm isn't a time");
        True(Reminders.Asks("Remind me to go") && !Reminders.Asks("buy milk at 5"), "only \"remind ...\" asks for one in the notes field");

        // repeats roll on; how it's shown
        Eq(new DateTime(2026, 11, 23, 9, 30, 0), Reminders.Next(new DateTime(2026, 11, 20, 9, 30, 0), "weekdays", now), "weekdays skip the weekend");
        Eq(new DateTime(2026, 11, 19, 8, 0, 0), Reminders.Next(new DateTime(2026, 11, 10, 8, 0, 0), "daily", now), "a daily one missed for days: the next one ahead");
        Eq("5:00 PM", Reminders.When(new DateTime(2026, 11, 18, 17, 0, 0), "", now, false), "today: the time");
        Eq("Tomorrow 9:00 AM", Reminders.When(new DateTime(2026, 11, 19, 9, 0, 0), "", now, false), "tomorrow");
        Eq("Fri 09:00", Reminders.When(new DateTime(2026, 11, 20, 9, 0, 0), "", now, true), "this week: the day");
        Eq("Dec 5 9:00 AM", Reminders.When(new DateTime(2026, 12, 5, 9, 0, 0), "", now, false), "later: the date");
        Eq("Weekdays 9:30 AM", Reminders.When(new DateTime(2026, 11, 19, 9, 30, 0), "weekdays", now, false), "a repeat says so");
    }
}

public static partial class Scenarios
{
    [Scenario("reminders: typed in Notes, shown with their time, called once when due with In 10 min and Done; snoozed it comes back, done it's ticked off, a repeating one moves to its next time; one missed while closed is called at start")]
    public static void ReminderFlow()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-remind-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var (isl, _, clock) = NewIsland();
            var notes = new NotesStore(Path.Combine(dir, "notes.json"));
            isl.Svc.Notes = notes;
            var rc = new ReminderClock(notes) { Wall = () => clock.Wall };
            var called = new List<Note>();
            rc.Due += called.Add;
            rc.Start();
            using var off = new Offscreen(1000, 520);
            string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
            void Step(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
            void Wait(double s) { for (double k = 0; k < s; k += 1) clock.Advance(1, isl); }
            isl.Expand(isl.P.Dashboard.TabIndex("notes")); Step(0.5);
            var dash = isl.P.Dashboard;
            isl.Ux.Find("notes:field").Click();
            void Type(string s) { foreach (char ch in s) dash.OnChar(isl, ch); dash.OnKey(isl, 0x0D, false, false); Step(0.3); }
            Type("remind me to call Sam");
            Eq(0, notes.Items.Count, "no time: nothing added");
            True(isl.P.Dashboard.NoteTextForTest == "remind me to call Sam", "the text stays, to add the time to");
            True(isl.P.Dashboard.NoteHintForTest, "and it says what's missing");
            Type(" in 5 min");
            Type("buy bread");
            Type("remind me to stand up every day at 4pm");
            Eq(3, notes.Items.Count, "two reminders and a note");
            False(isl.P.Dashboard.NoteHintForTest, "the hint goes once one is added");
            var sam = notes.Items.First(n => n.Text == "call Sam");
            var stand = notes.Items.First(n => n.Text == "stand up");
            Near((sam.Due.Value - clock.Wall).TotalMinutes, 5, 0.1, "Sam in five minutes");
            Eq("daily", stand.Repeat, "standing up every day");
            Eq(null, notes.Items.First(n => n.Text == "buy bread").Due, "bread is just a note");
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "notes-reminders.png"));

            Wait(4 * 60);
            Eq(0, called.Count, "not before its time");
            Wait(70);
            Eq(1, called.Count, "called when due");
            True(ReferenceEquals(sam, called[0]), "Sam");
            Wait(120);
            Eq(1, called.Count, "once");
            var alert = Alerts.Reminder(sam, clock.Wall, false, () => rc.Snooze(sam), () => rc.Done(sam));
            True(alert.Sticky && alert.Actions.Any(a => a.Label == "In 10 min") && alert.Actions.Any(a => a.Label == "Done"), "it stays, with In 10 min and Done");
            Eq("Missed at 3:05 PM", alert.Subtitle, "two minutes late, it says when it was due");
            isl.CloseToRest("test"); Step(0.5);
            isl.Alert(alert); Step(0.8);
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "reminder-alert.png"));
            // its two buttons don't eat into "Missed at 3:05 PM": the popup grows for the second one
            True(isl.Shape.W >= 300, $"wide enough for its text and two buttons ({isl.Shape.W:0})");
            alert.Actions.First(a => a.Label == "In 10 min").Run();
            Wait(9 * 60); Eq(1, called.Count, "snoozed: quiet for ten minutes");
            Wait(70); Eq(2, called.Count, "then again");
            rc.Done(sam);
            True(sam.Done, "Done ticks it off");

            // the daily one: due at 4 pm (the clock started at 3), done it moves to tomorrow
            Wait(50 * 60);
            True(called.Contains(stand), "standing up, at 4");
            var at = stand.Due.Value;
            rc.Done(stand);
            True(!stand.Done && stand.Due == at.AddDays(1), "a repeating one isn't ticked off: tomorrow at 4");

            // from the launcher too
            var li = Launcher.Answers("remind me to stretch at 6pm", isl).FirstOrDefault(x => x.Tag == "Reminder");
            Eq("Remind me: stretch", li?.Title, "the launcher offers it");
            True(li.Subtitle.StartsWith("6:00 PM"), "with its time: " + li.Subtitle);
            li.Run();
            True(notes.Items.Any(n => n.Text == "stretch" && n.Due?.Hour == 18), "and Enter adds it");
            False(Launcher.Answers("remind me to stretch", isl).Any(x => x.Tag == "Reminder"), "not without a time");

            // the PC sleeps through one: the wall clock jumps an hour while timers stood still; it's called within a
            // minute of waking, not an hour late
            var nap = notes.AddReminder(new ReminderAsk("feed the cat", clock.Wall.AddMinutes(30), ""));
            Wait(1);
            clock.Wall = clock.Wall.AddHours(1);
            Wait(61);
            True(called.Contains(nap), "a reminder slept through is called on waking");

            // missed while closed: called as soon as Isola starts
            notes.AddReminder(new ReminderAsk("water the plants", clock.Wall.AddMinutes(-30), ""));
            var later = new NotesStore(Path.Combine(dir, "notes.json"));
            var rc2 = new ReminderClock(later) { Wall = () => clock.Wall };
            var called2 = new List<Note>(); rc2.Due += called2.Add;
            rc2.Start(); Wait(1);
            True(called2.Any(n => n.Text == "water the plants"), "a reminder missed while closed is called at start");
            False(called2.Any(n => n.Text == "call Sam"), "a done one isn't");

            // clicked away: still on the list, but not "Missed" again at every start
            rc2.Seen(called2.First(n => n.Text == "water the plants"));
            var rc3 = new ReminderClock(new NotesStore(Path.Combine(dir, "notes.json"))) { Wall = () => clock.Wall };
            var called3 = new List<Note>(); rc3.Due += called3.Add; rc3.Start(); Wait(1);
            False(called3.Any(n => n.Text == "water the plants"), "clicked away: not called again at the next start");

            // a repeating one nobody answered is called again the next day; three days later, once, for that day
            var own = new NotesStore(Path.Combine(dir, "daily.json"));
            var pill = own.AddReminder(new ReminderAsk("water", clock.Wall.AddMinutes(10), "daily"));
            var rc4 = new ReminderClock(own) { Wall = () => clock.Wall };
            int times = 0; rc4.Due += _ => times++; rc4.Start();
            var first = pill.Due.Value;
            Wait(700); Eq(1, times, "called"); Eq(first, pill.Due, "still the one to answer");
            clock.Wall = clock.Wall.AddDays(1); Wait(61); Eq(2, times, "left unanswered: called the next day too"); Eq(first.AddDays(1), pill.Due, "for that day");
            Wait(300); Eq(2, times, "once");
            clock.Wall = clock.Wall.AddDays(3); Wait(61); Eq(3, times, "three days asleep: one call, not three"); Eq(first.AddDays(4), pill.Due, "for the latest");
            rc4.Seen(pill); clock.Wall = clock.Wall.AddDays(1); Wait(61); Eq(4, times, "clicked away today, called tomorrow");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}

/// <summary>Switches that only remember what they were asked: nothing on the PC running the tests is touched.</summary>
sealed class FakeSwitches : QuickSwitches
{
    public readonly List<string> Asked = new();
    public FakeSwitches(bool power = true, int? brightness = 40)
    {
        Set(wifi: true, focusSupported: true, powerAvailable: power, mode: power ? 1 : -1, brightness: brightness);
    }
    public void Set(bool? wifi = null, bool? focusSupported = null, bool? powerAvailable = null, int? mode = null, int? brightness = -1)
    {
        if (wifi != null) WifiOn = wifi; if (focusSupported != null) FocusSupported = focusSupported.Value;
        if (powerAvailable != null) PowerAvailable = powerAvailable.Value; if (mode != null) PowerMode = mode.Value;
        if (brightness != -1) Brightness = brightness;
        RaiseChanged();
    }
    public void WindowsSetsFocus(bool on) { FocusOn = on; RaiseFocus(on); RaiseChanged(); }
    public override Task StartAsync() => Task.CompletedTask;
    public int Refreshes;
    public override void Refresh() => Refreshes++;
    public override Task SetWifi(bool on) { Asked.Add("wifi " + on); WifiOn = on; RaiseChanged(); return Task.CompletedTask; }
    public override void SetFocus(bool on) { Asked.Add("focus " + on); WindowsSetsFocus(on); }
    public override void SetPowerMode(int i) { Asked.Add("power " + i); PowerMode = i; RaiseChanged(); }
    public override void SetNightLight(bool on) { Asked.Add("night " + on); if (NightLightOn != null) NightLightOn = on; RaiseChanged(); }
    public void NightLightCan(bool? state) { NightLightOn = state; RaiseChanged(); }
    public override void SetBrightness(int level) { Asked.Add("bright " + level); Brightness = level; RaiseChanged(); }
}

public static partial class Scenarios
{
    [Scenario("the Controls tab: Wi-Fi, Focus and the power mode switch from their tiles, brightness and volume from sliders; what Windows can't do here isn't offered (no screen to dim, another power plan); read again while shown")]
    public static void ControlsTab()
    {
        var (isl, _, clock) = NewIsland();
        var sw = new FakeSwitches();
        isl.Svc.Switches = sw;
        sw.FocusChanged += isl.SetWindowsFocus;
        using var off = new Offscreen(1000, 520);
        string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
        void Step(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
        isl.Expand(isl.P.Dashboard.TabIndex("controls")); Step(0.6);
        Ux.Zone Z(string id) => isl.Ux.Find(id);
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "controls.png"));
        True(Z("ctl:wifi") != null && Z("ctl:focus") != null && Z("ctl:night") != null, "the tiles");
        Eq(null, Z("ctl:bt"), "no Bluetooth here: its tile can't be pressed");

        Z("ctl:wifi").Click(); Step(0.2);
        Z("ctl:focus").Click(); Step(0.2);
        Z("ctl:power:2").Click(); Step(0.2);
        Eq("wifi False|focus True|power 2", string.Join("|", sw.Asked), "each tile does what it says");
        True(isl.WindowsFocus, "Focus on: the island knows");
        Z("ctl:focus").Click(); Step(0.2);
        Eq("focus False", sw.Asked.Last(), "pressed again, it ends");
        False(isl.WindowsFocus, "and the island lets notices through again");
        Z("ctl:focus").Click(); Step(0.2);

        // Windows' Focus holds the island's notices like Windows' own banners; a call still rings
        isl.CloseToRest("test"); Step(0.5);
        isl.Alert(new Alert { Key = "n1", Kind = "notification", Title = "Sam", Subtitle = "Messages", Detail = "lunch?", Sound = Sounds.Notification });
        Step(0.5);
        Eq(1, isl.HeldAlerts.Count, "a notification waits");
        isl.Alert(new Alert { Key = "call", Kind = "call", Title = "Alex", Priority = 3, Sticky = true, MaxSeconds = 30 });
        Step(0.3);
        Eq("call", isl.CurrentAlert?.Kind, "a call comes through");
        isl.DismissAlert("call"); Step(0.5);
        sw.WindowsSetsFocus(false);   // ended from Windows' own Focus
        Step(2);
        Eq(0, isl.HeldAlerts.Count, "Focus over: what waited comes back");
        False(isl.WindowsFocus, "and the island knows that too");

        // brightness and volume
        isl.Expand(isl.P.Dashboard.TabIndex("controls")); Step(0.6);
        var b = Z("ctl:bright").Box;
        int asks = sw.Asked.Count; isl.Wheel(b.CX, b.CY, 120, false); Step(0.1); Eq(asks, sw.Asked.Count, "the wheel alone: nothing");
        isl.Wheel(b.CX, b.CY, 120, false, shift: true); Step(0.1);
        Eq("bright 42", sw.Asked.Last(), "with Shift, over the slider: 2% a notch");
        int before = sw.Refreshes;
        Step(4.5);
        True(sw.Refreshes >= before + 2, "read again every 2 s while shown");

        // a desktop: no built-in screen, a power plan other than Balanced
        sw.Set(powerAvailable: false, mode: -1, brightness: null); Step(0.3);
        Eq(null, Z("ctl:bright"), "no brightness without a screen Windows can dim");
        True(Z("ctl:power:plan") != null && Z("ctl:power:0") == null, "the power mode is the plan's: a link to its settings, no switch");
        sw.Set(focusSupported: false); Step(0.3);
        Eq(null, Z("ctl:focus"), "Focus can't be pressed where Windows hasn't got it");
    }
}

public static partial class Scenarios
{
    [Scenario("pinned apps: pinned from an app's actions in the launcher (six at most), shown under the bar before anything is typed, opened with a click or Ctrl+1 to Ctrl+6, unpinned from the tile; kept in the settings")]
    public static void PinnedLauncherApps()
    {
        var (isl, _, clock) = NewIsland();
        int saves = 0; isl.SaveConfig = () => saves++;
        var opened = new List<string>();
        var was = SearchPage.Launch;
        SearchPage.Launch = (path, verb, dir) => { opened.Add(path + (dir == null ? "" : " @ " + dir)); return true; };
        try
        {
            using var off = new Offscreen(1000, 520);
            string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
            void Step(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
            isl.OpenSearch(); Step(0.4);
            float bare = isl.Shape.H;
            var search = isl.P.Search;
            var notes = new SearchResult { Name = "Notepad.lnk", Folder = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs", IsApp = true };
            var calc = new SearchResult { Name = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", Title = "Calculator", Folder = "shell:AppsFolder", IsApp = true };
            var doc = new SearchResult { Name = "Budget.xlsx", Folder = @"C:\Users\Sam\Documents" };
            False(search.ActionsForTest(doc).Any(x => x.Label.Contains("launcher")), "a document can't be pinned");
            search.ActionsForTest(notes).First(x => x.Label == "Pin to the launcher").Run();
            search.ActionsForTest(calc).First(x => x.Label == "Pin to the launcher").Run();
            Eq(2, isl.Cfg.PinnedApps.Count, "two pinned");
            Eq(2, saves, "and saved each time");
            True(search.ActionsForTest(notes).Any(x => x.Label == "Unpin from the launcher"), "a pinned app offers to unpin");
            Step(0.5);
            True(isl.Shape.H > bare + 60, "the launcher grows for its pinned row");
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "pinned.png"));
            True(isl.Ux.Find("pin:0") != null && isl.Ux.Find("pin:1") != null, "both under the bar");

            var (p0, p1, shape) = (isl.Ux.Find("pin:0").Box, isl.Ux.Find("pin:1").Box, isl.Shape);
            True(p0.X - shape.X is > 17 and < 19 && p1.X > p0.Right, $"two start at the left, under the search bar ({p0.X - shape.X:0.0})");

            isl.Ux.Find("pin:0").Click(); Step(0.2);
            Eq(@"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Notepad.lnk @ C:\ProgramData\Microsoft\Windows\Start Menu\Programs", opened.Last(), "a click opens it");
            isl.OpenSearch(); Step(0.4);
            foreach (char ch in "wea") isl.P.Search.OnChar(isl, ch);
            Step(0.2);
            Eq(null, isl.Ux.Find("pin:0"), "typing: the row gives way to results");
            True(isl.P.Search.OnKey(isl, 0x32, true, false), "Ctrl+2");
            Eq(@"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", opened.Last(), "opens the second, a Store app with no working folder");
            False(isl.P.Search.OnKey(isl, 0x33, true, false) && opened.Count > 2, "Ctrl+3 with two pinned does nothing");

            // six at most
            for (int k = 0; k < 6; k++) PinnedApps.Toggle(isl.Cfg, "App " + k, $@"C:\Apps\app{k}.exe");
            Eq(6, isl.Cfg.PinnedApps.Count, "six at most");
            var seventh = new SearchResult { Name = "Paint.lnk", Folder = @"C:\Start", IsApp = true };
            False(search.ActionsForTest(seventh).Any(x => x.Label == "Pin to the launcher"), "a seventh isn't offered");

            // unpinned from its tile
            isl.OpenSearch(); Step(0.4);
            var t0 = isl.Ux.Find("pin:0").Box;
            var (left, right) = (t0.X - isl.Shape.X, isl.Shape.Right - isl.Ux.Find("pin:5").Box.Right);
            True(MathF.Abs(left - right) < 0.6f && left is > 17 and < 19, $"six fill the row, as far from each side as the search bar ({left:0.0} and {right:0.0})");
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "pinned-six.png"));
            isl.MouseMove(t0.CX, t0.CY); Step(0.3);
            isl.Ux.Find("pin:0:unpin").Click(); Step(0.3);
            Eq(5, isl.Cfg.PinnedApps.Count, "unpinned from the tile");
            Step(0.6);
            True(MathF.Abs(isl.Ux.Find("pin:0").Box.X - t0.X) < 0.6f, "the others close up to the left, where it was");
            False(PinnedApps.Has(isl.Cfg, @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Notepad.lnk"), "the first one");

            // the settings keep them clean: no duplicates, nothing broken, six at most
            var c = new Config { PinnedApps = new() { "A|C:\\a.exe", "A again|c:\\A.EXE", "broken", "|C:\\x.exe", "B|C:\\b.exe", "C|1", "D|2", "E|3", "F|4", "G|5" } };
            c.Normalize();
            Eq("A|C:\\a.exe,B|C:\\b.exe,C|1,D|2,E|3,F|4", string.Join(",", c.PinnedApps), "kept clean");
        }
        finally { SearchPage.Launch = was; }
    }
}

public static partial class Scenarios
{
    [Scenario("a browser's downloads: Chrome's \"Unconfirmed\" file named, growing with its speed in the pill, finished into the history with the Downloaded notice; Firefox's .part; canceled, stalled and old leftover files stay out; the setting off clears them")]
    public static void BrowserDownloadsSeen()
    {
        string home = Path.Combine(Path.GetTempPath(), "isola-bdl-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(home, "Downloads");
        Directory.CreateDirectory(folder);
        try
        {
            var (isl, _, clock) = NewIsland();
            var cfg = isl.Cfg;
            var dl = new Downloads(Path.Combine(home, "downloads.json"), new DownloadTools(Path.Combine(home, "tools"), clock)) { Cfg = () => cfg };
            isl.Svc.Downloads = dl;
            var done = new List<DownloadJob>(); dl.Finished += done.Add;
            void Grow(string name, int kb) { using var f = new FileStream(Path.Combine(folder, name), FileMode.Append); f.Write(new byte[kb * 1024]); }
            File.WriteAllBytes(Path.Combine(folder, "old.crdownload"), new byte[5000]);   // left behind long ago
            var whoWas = BrowserDownloads.WhoWrites;
            BrowserDownloads.WhoWrites = _ => "Chrome";   // what Windows' Restart Manager says has the file open
            var bd = new BrowserDownloads(dl, folder, () => cfg.BrowserDownloads);
            bd.Start();
            void Tick(double s) { clock.Advance(s, isl); bd.Scan(); clock.Advance(0.05, isl); }

            Tick(1);
            Eq(0, dl.ActiveCount, "an old leftover isn't a download");
            Grow("Unconfirmed 482913.crdownload", 200);
            Tick(1);
            Eq(1, dl.ActiveCount, "a new one is");
            Eq("Chrome download", dl.Current.Title, "not named yet: the browser it's in, not just \"Download\"");
            string firstId = dl.Current.Id;
            // Chrome names it once it's confirmed
            File.Move(Path.Combine(folder, "Unconfirmed 482913.crdownload"), Path.Combine(folder, "Setup 2.4.exe.crdownload"));
            Grow("Setup 2.4.exe.crdownload", 1000);
            Tick(1);
            Eq(1, dl.ActiveCount, "the same download under its name");
            Eq("Setup 2.4.exe", dl.Current.Title, "named");
            Eq(firstId, dl.Current.Id, "still the one it was, not a new one in its place");
            Grow("Setup 2.4.exe.crdownload", 2000);
            Tick(1);
            True(dl.Current.Speed > 1_000_000, $"its speed ({dl.Current.Speed:0} B/s)");
            Eq("download", CompactPage.Pick(isl), "in the pill");
            Grow("second.msi.crdownload", 50); Grow("third.zip.crdownload", 50);
            Tick(1);
            Eq(3, dl.ActiveCount, "three at once");
            Eq(Downloads.MaxRunning, dl.FreeSlots, "none of them takes a slot from Isola's own downloads");
            File.Delete(Path.Combine(folder, "second.msi.crdownload")); File.Delete(Path.Combine(folder, "third.zip.crdownload"));
            Grow("Setup 2.4.exe.crdownload", 1000);
            Tick(1);
            True(CompactPage.DownloadLabel(dl.Current, 1, dl.Current.ShownSpeed).StartsWith("Setup 2.4.exe · "), "the pill names it and its speed: " + CompactPage.DownloadLabel(dl.Current, 1, dl.Current.ShownSpeed));
            True(dl.Current.Stage.EndsWith("so far"), "the panel says how much so far: " + dl.Current.Stage);
            // done: renamed to the file
            File.Move(Path.Combine(folder, "Setup 2.4.exe.crdownload"), Path.Combine(folder, "Setup 2.4.exe"));
            Tick(1);
            Eq(0, dl.ActiveCount, "finished");
            Eq(1, done.Count, "the Downloaded notice");
            Eq(Path.Combine(folder, "Setup 2.4.exe"), done[0].Output, "with its file to open");
            True(dl.Jobs.Any(j => j.State == "done" && j.Kind == "browser"), "kept in the history");

            // Firefox: name.part next to the file it becomes
            File.WriteAllBytes(Path.Combine(folder, "photos.zip"), Array.Empty<byte>());
            Grow("photos.zip.part", 300);
            Tick(1);
            Eq("photos.zip", dl.Current?.Title, "Firefox's");
            File.Delete(Path.Combine(folder, "photos.zip.part"));
            File.WriteAllBytes(Path.Combine(folder, "photos.zip"), new byte[4096]);
            Tick(1);
            Eq(2, done.Count, "finished too");
            // and as it writes them now: random letters before the extension, the real name's empty file beside it
            File.WriteAllBytes(Path.Combine(folder, "trip.photos.zip"), Array.Empty<byte>());
            Grow("trip.photos.xK3f9QzA.zip.part", 300);
            Tick(1);
            Eq("trip.photos.zip", dl.Current?.Title, "Firefox's random letters aren't part of the name");
            File.Move(Path.Combine(folder, "trip.photos.xK3f9QzA.zip.part"), Path.Combine(folder, "trip.photos.zip"), true);
            Tick(1);
            Eq(3, done.Count, "finished, not taken for a canceled one");
            Eq(Path.Combine(folder, "trip.photos.zip"), done[2].Output, "with its file to open");
            // Opera's own ending
            Grow("tool.msi.opdownload", 100);
            Tick(1);
            Eq("tool.msi", dl.Current?.Title, "Opera's");
            File.Move(Path.Combine(folder, "tool.msi.opdownload"), Path.Combine(folder, "tool.msi"));
            Tick(1);
            Eq(4, done.Count, "and it finishes");

            // canceled: the partial file goes, no file comes
            Grow("movie.mkv.crdownload", 100);
            Tick(1);
            Eq(1, dl.ActiveCount, "downloading");
            File.Delete(Path.Combine(folder, "movie.mkv.crdownload"));
            Tick(1);
            Eq(0, dl.ActiveCount, "canceled: gone");
            Eq(4, done.Count, "without a notice");
            False(dl.Jobs.Any(j => j.Title == "movie.mkv"), "or a place in the history");

            // stalled (paused): out of the pill after a while, back when it grows
            Grow("big.iso.crdownload", 100);
            Tick(1);
            for (int k = 0; k < 22; k++) Tick(1);
            Eq(0, dl.ActiveCount, "stalled: out of the pill");
            Grow("big.iso.crdownload", 100);
            Tick(1);
            Eq(1, dl.ActiveCount, "resumed: back");

            File.Delete(Path.Combine(folder, "big.iso.crdownload")); Tick(1);

            // a big one (named only at the end, as when you choose where to save) and a small one that finishes
            // before the browser names it: the small one is "Unconfirmed" until it's simply the file
            Grow("Unconfirmed 111111.crdownload", 400);
            Tick(1);
            Grow("Unconfirmed 111111.crdownload", 400); Grow("Unconfirmed 222222.crdownload", 300);
            Tick(1);
            Eq(2, dl.ActiveCount, "two going");
            int doneBefore = done.Count;
            Grow("Unconfirmed 111111.crdownload", 400);
            File.Move(Path.Combine(folder, "Unconfirmed 222222.crdownload"), Path.Combine(folder, "SetupTool.exe"));
            Tick(1);
            Eq(doneBefore + 1, done.Count, "the small one: finished, with the Downloaded notice (it was taken for a canceled one)");
            Eq(Path.Combine(folder, "SetupTool.exe"), done[^1].Output, "under its file's name");
            Eq(1, dl.ActiveCount, "the big one still in the pill");
            Eq("Chrome download", dl.Current.Title, "and it's the one shown");
            for (int k = 0; k < 5; k++) { Grow("Unconfirmed 111111.crdownload", 400); Tick(1); }
            Eq(1, dl.ActiveCount, "and stays while it grows");
            File.Delete(Path.Combine(folder, "Unconfirmed 111111.crdownload")); Tick(1);

            // the setting off: nothing shown
            cfg.BrowserDownloads = false;
            Tick(1);
            Eq(0, dl.ActiveCount, "off: cleared");
            Grow("big.iso.crdownload", 100);
            Tick(1);
            Eq(0, dl.ActiveCount, "and nothing new");
            bd.Dispose();
            BrowserDownloads.WhoWrites = whoWas;
        }
        finally { try { Directory.Delete(home, true); } catch { } }
    }
}
