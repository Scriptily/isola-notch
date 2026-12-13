using Isola.App;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    static SYSTEM_POWER_STATUS OnBattery(byte pct) => new() { ACLineStatus = 0, BatteryFlag = 0, BatteryLifePercent = pct, BatteryLifeTime = 7200 };

    [Scenario("the resting island's sides: Auto keeps the eyes alone, brings the battery when it's low or charging, the date and the weather beside the clock; a chosen reading shows at a fixed width with the face still centered")]
    public static void RestSlots()
    {
        var (isl, host, clock) = NewIsland(new Config { Style = "pill" });
        var power = new Power { S = OnBattery(80) };
        isl.Svc.Battery = new BatteryService(power) { LowThreshold = () => 20 }; isl.Svc.Battery.Refresh();
        string dir = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
        using var off = new Offscreen(600, 120);
        void Step(double s) { for (double d = 0; d < s; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        void Shot(string name) { if (dir is { Length: > 0 }) off.SavePng(Path.Combine(dir, name + ".png")); }
        Step(1);
        Eq(null, IdlePage.Slot(isl, true), "eyes, Auto: nothing on the left");
        Eq(null, IdlePage.Slot(isl, false), "nor on the right at 80% on battery");
        Eq(186f, IdlePage.RestWidth(isl), "the eyes' small pill");

        power.S = OnBattery(15); isl.Svc.Battery.Refresh(); Step(1);
        Eq("battery", IdlePage.Slot(isl, false), "low on battery: the battery on the right");
        True(IdlePage.RestWidth(isl) > 186, "and the pill makes room for it");
        Shot("rest-low");
        power.S = new SYSTEM_POWER_STATUS { ACLineStatus = 1, BatteryFlag = 8, BatteryLifePercent = 40, BatteryLifeTime = -1 }; isl.Svc.Battery.Refresh(); Step(1);
        Eq("battery", IdlePage.Slot(isl, false), "charging: the battery too");
        Shot("rest-charging");
        power.S = new SYSTEM_POWER_STATUS { ACLineStatus = 1, BatteryFlag = 0, BatteryLifePercent = 100, BatteryLifeTime = -1 }; isl.Svc.Battery.Refresh(); Step(1);
        Eq(null, IdlePage.Slot(isl, false), "full on the charger: nothing to say");

        // the clock: the date on its left, the weather on its right when there is weather
        isl.Cfg.IdleFace = "clock"; Step(1);
        Eq("date", IdlePage.Slot(isl, true), "the clock's Auto left is the date");
        Eq(null, IdlePage.Slot(isl, false), "no weather set up: nothing on the right");
        isl.Svc.Weather = new WeatherService(clock, null) { Now = new WeatherNow { Temp = 18, Condition = "Cloudy", Icon = "cloud" } };
        isl.Cfg.Weather = true; Step(1);
        Eq("weather", IdlePage.Slot(isl, false), "the weather once there is some");
        Shot("rest-clock");
        power.S = OnBattery(12); isl.Svc.Battery.Refresh(); Step(1);
        Eq("battery", IdlePage.Slot(isl, false), "a low battery comes before the weather");

        // chosen readings: a fixed width, so 9% to 100% doesn't move the island
        var src = new ShowcasePerf();
        isl.Svc.Perf = new PerfService(src); isl.Svc.Perf.Want("test", PerfLevel.Full);
        isl.Cfg.IdleFace = "eyes"; isl.Cfg.RestLeft = "cpu"; isl.Cfg.RestRight = "net"; Step(2);
        Eq("cpu", IdlePage.Slot(isl, true), "the processor on the left");
        Eq("net", IdlePage.Slot(isl, false), "the network on the right");
        float w = IdlePage.RestWidth(isl);
        True((w - 32) / 2 - IdlePage.SlotW(isl, "net") >= 26 + 12, $"the wider slot clears the eyes on both sides, so they stay centered ({w:0})");
        src.CpuBase = 0.98; Step(2);
        Eq(w, IdlePage.RestWidth(isl), "a busier processor doesn't change the width");
        Shot("rest-readings");
        isl.Cfg.RestLeft = "battery"; isl.Cfg.RestRight = "none"; Step(1);
        Eq(null, IdlePage.Slot(isl, false), "Nothing is nothing, battery or not");
        isl.Svc.Battery = new BatteryService(new Power { S = new SYSTEM_POWER_STATUS { ACLineStatus = 1, BatteryFlag = 128, BatteryLifePercent = 255, BatteryLifeTime = -1 } }); isl.Svc.Battery.Refresh();
        Eq(null, IdlePage.Slot(isl, true), "a desktop chosen to show the battery shows nothing there");
        Eq(186f, IdlePage.RestWidth(isl), "and keeps the small pill");

        // the readings run only when something shows them
        Eq(PerfLevel.Light, App.App.RestReadings(new Config { RestLeft = "ram", HoverShows = "clock" }), "a reading on the pill: light readings");
        Eq(PerfLevel.Off, App.App.RestReadings(new Config { RestLeft = "date", RestRight = "battery", HoverShows = "clock" }), "the date and the battery need none");
        Eq(PerfLevel.Light, App.App.RestReadings(new Config { HoverShows = "system" }), "the hover card's System does");
        var bad = new Config { RestLeft = "bogus", RestRight = "cpu", HoverShows = "nope" }; bad.Normalize();
        Eq("auto", bad.RestLeft, "a hand-edited value that isn't a choice falls back to Auto");
        Eq("cpu", bad.RestRight, "a real one stays");
        Eq("auto", bad.HoverShows, "and the hover card's too");
    }

    [Scenario("the hover card with nothing playing: Auto adds a line when the computer struggles, Clock never does, System shows rings for the processor, memory and graphics card")]
    public static void HoverGlanceChoices()
    {
        var (isl, host, clock) = NewIsland();
        var src = new ShowcasePerf();
        isl.Svc.Perf = new PerfService(src); isl.Svc.Perf.Want("test", PerfLevel.Full);
        string dir = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
        using var off = new Offscreen(700, 260);
        void Step(double s) { for (double d = 0; d < s; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        void Shot(string name) { if (dir is { Length: > 0 }) off.SavePng(Path.Combine(dir, name + ".png")); }
        isl.SetMode(Mode.Peek, "hover"); Step(2);
        Eq(null, PeekPage.GlanceInsight(isl), "a quiet computer: nothing to say");
        float h0 = isl.P.Peek.Size(isl).Item2;

        src.CFree = 3.2; Step(2);
        Eq("C: is nearly full: 3.2 GB left", PeekPage.GlanceInsight(isl)?.text, "Auto: the Windows drive nearly full");
        True(isl.P.Peek.Size(isl).Item2 > h0, "the card grows a line for it");
        Shot("hover-auto");
        isl.Cfg.HoverShows = "clock"; Step(1);
        Eq(null, PeekPage.GlanceInsight(isl), "Clock: never");
        Eq(h0, isl.P.Peek.Size(isl).Item2, "and the card keeps its height");
        isl.Cfg.HoverShows = "system"; Step(1);
        Eq(null, PeekPage.GlanceInsight(isl), "System: the rings say it");
        Shot("hover-system");
        isl.Svc.Perf.Want("test", PerfLevel.Off);
        isl.Cfg.HoverShows = "auto"; Step(1);
        Eq(null, PeekPage.GlanceInsight(isl), "nothing reading the computer: no stale line");
    }
}

public static partial class Scenarios
{
    [Scenario("Settings -> Appearance: the resting island's two sides as dropdowns of every choice, the hover card's choice as a segmented row, the time and battery row as a switch; a choice reaches the island")]
    public static void RestSettingsRows()
    {
        using var rig = new SettingsRig(new Hub());
        rig.W.GoTo("Appearance");
        rig.Frames(30);
        foreach (var z in new[] { "ch:restl", "ch:restr", "seg:hover0", "seg:hover2", "t:statusrow" }) True(rig.Has(z), "there is " + z);
        rig.Shot("settings-appearance");
        rig.W.UxForTest.Find("ch:restr").Click();
        rig.Frames(20);
        rig.Shot("settings-appearance-choice");
        int k = Array.IndexOf(IdlePage.SlotKinds, "cpu");
        True(rig.Has("choice:" + k), "Processor is a choice");
        rig.W.UxForTest.Find("choice:" + k).Click();
        rig.Frames(5);
        Eq("cpu", rig.Shown.RestRight, "picked, it reaches the island");
        rig.W.UxForTest.Find("seg:hover2").Click();
        rig.Frames(5);
        Eq("system", rig.Shown.HoverShows, "and the hover card's choice");
    }
}
