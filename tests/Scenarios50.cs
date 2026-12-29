using Isola.Island;
using Isola.Services;
using Isola.App;
using Isola.Native;
using Isola.Render;

namespace Isola.Tests;

/// <summary>The System tab: tiles, details, what stands out, and the busiest apps with End.</summary>
public static partial class Scenarios
{
    [Scenario("the System tab: four tiles with the number, a line and the last minute; the counters run once a second only while it shows; a tile opens into its details and the last hour; a sentence when something stands out; the busiest apps, ended only on a second press and never Windows' own")]
    public static void SystemTabShows()
    {
        var (isl, host, clock) = NewIsland();
        var src = new ShowcasePerf();
        isl.Svc.Perf = new PerfService(src);
        var ended = new List<string>();
        var realEnd = DashboardPage.EndApp;
        DashboardPage.EndApp = exe => { ended.Add(exe); return 1; };
        string dir = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
        using var off = new Offscreen(1000, 560);
        void Step(double s) { for (double d = 0; d < s; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        void Shot(string name) { if (dir is { Length: > 0 }) off.SavePng(Path.Combine(dir, name + ".png")); }
        void Click(string id) { var z = isl.Ux.Find(id); True(z != null, "there is " + id); isl.MouseMove(z.Box.CX, z.Box.CY); isl.MouseDown(z.Box.CX, z.Box.CY); isl.MouseUp(z.Box.CX, z.Box.CY); Step(0.1); }
        void Hover(string id) { var z = isl.Ux.Find(id); True(z != null, "there is " + id); isl.MouseMove(z.Box.CX, z.Box.CY); Step(0.3); }
        try
        {
            Step(2);
            Eq(0, src.Reads, "nothing samples while the tab isn't open");
            True(isl.P.Dashboard.TabIds.Contains("system"), "the tab is there by default");
            isl.Expand(isl.P.Dashboard.TabIndex("system"));
            Step(0.5);
            True(src.Reads >= 1, "a first reading as soon as it opens");
            Step(30);
            int reads = src.Reads;
            True(reads >= 28 && reads <= 33, $"then once a second ({reads} in 30 s)");
            True(src.AppsAsked, "and the busiest apps with them");
            Shot("system-tab");
            foreach (var k in new[] { "cpu", "gpu", "ram", "disk" }) True(isl.Ux.Find("sys:tile:" + k) != null, "a tile for " + k);
            Eq(0, DashboardPage.Insights(isl.Svc.Perf.Now).Count, "a quiet computer: nothing to point out");

            // what stands out: an app hogging the processor, memory nearly full, the Windows drive nearly out of space
            src.ChromeCpu = 0.62; src.RamUse = 30.1; src.CFree = 3.2;
            Step(2);
            var said = DashboardPage.Insights(isl.Svc.Perf.Now);
            True(said.Count == 3, "three things: " + string.Join(" | ", said.Select(x => x.text)));
            Eq("C: is nearly full: 3.2 GB left", said[0].text, "the Windows drive first");
            True(said.Any(x => x.text == "Chrome is using 62% of the processor"), "the app hogging the processor, by name");
            True(said.Any(x => x.text.StartsWith("Memory is nearly full (95%); Chrome uses the most, 3.1 GB")), "memory, and who uses the most");
            Shot("system-insights");
            // two of them, each on its own line (both were written on the first), told by the dot before each
            bool Line(int k) { var b = isl.Ux.Find("sys:tile:cpu").Box; var px = off.Pixels(500); int i = ((int)(b.Bottom + 21 + 22 * k) * off.PxW + (int)(b.X + 7)) * 4; return Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])) > 140; }
            True(Line(0) && Line(1), $"a line each ({Line(0)}, {Line(1)})"); False(Line(2), "and no third");
            src.ChromeCpu = 0.21; src.RamUse = 14.2; src.CFree = 212;
            Step(2);

            // End: hidden until the row is hovered, asks on the first press, ends on the second
            Hover("sys:app:chrome.exe");
            Click("sys:end:chrome.exe");
            Eq(0, ended.Count, "the first press only asks");
            Shot("system-end-ask");
            Click("sys:end:chrome.exe");
            for (int i = 0; i < 200 && ended.Count == 0; i++) Thread.Sleep(5);
            Eq("chrome.exe", ended.Single(), "the second ends it, by its program file");
            Hover("sys:app:chrome.exe");
            Click("sys:end:chrome.exe");
            Step(5);
            Click("sys:end:chrome.exe");
            Thread.Sleep(50);
            Eq(1, ended.Count, "a first press forgotten after a few seconds asks again rather than ending");
            Click("sys:bycpu");
            Hover("sys:app:explorer.exe");
            True(isl.Ux.Find("sys:end:explorer.exe") == null, "Windows Explorer can't be ended from here");
            Hover("sys:app:Spotify.exe");
            True(isl.Ux.Find("sys:end:Spotify.exe") != null, "while the app above it can");
            True(!Isola.Services.PerfExtras.CanEnd("explorer.exe") && !Isola.Services.PerfExtras.CanEnd("Isola.exe"), "nor Isola, nor the taskbar");

            // by memory
            Click("sys:byram");
            Step(1.2);
            Shot("system-by-memory");

            // a tile opens into its details; the hour
            Click("sys:tile:cpu");
            Step(0.6);
            Shot("system-cpu");
            True(isl.Ux.Find("sys:tile:gpu") == null, "the details take the tiles' place");
            var hour = isl.Svc.Perf.Hour;
            for (int i = 0; i < 40; i++) { hour.Cpu.Add(0.2 + 0.15 * Math.Sin(i / 5.0)); hour.Ram.Add(0.44); }
            Click("sys:hour");
            Step(0.4);
            Shot("system-cpu-hour");
            Click("sys:close");
            Step(0.4);
            Click("sys:tile:ram");
            Step(0.6);
            Shot("system-ram");
            Click("sys:close");
            Click("sys:tile:gpu"); Step(0.6); Shot("system-gpu"); Click("sys:close");
            Click("sys:tile:disk"); Step(0.6); Shot("system-disk"); Click("sys:close");
            True(isl.Ux.Find("sys:tile:cpu") != null, "closed: the tiles again");

            // leaving the tab stops the once-a-second counters
            isl.Expand(isl.P.Dashboard.TabIndex("media"));
            Step(4);
            int after = src.Reads;
            Step(10);
            Eq(after, src.Reads, "the tab gone, nothing more is sampled");
            Eq(false, isl.Svc.Perf.WantApps, "nor the apps");
        }
        finally { DashboardPage.EndApp = realEnd; }
    }

    [Scenario("the System tab's words: GPU names shortened, rates and sizes short, uptime in plain units, the footer saying only what it knows")]
    public static void SystemTabWords()
    {
        Eq("RTX 4060", DashboardPage.ShortGpu("NVIDIA GeForce RTX 4060 Laptop GPU"), "an NVIDIA name");
        Eq("Radeon 760M", DashboardPage.ShortGpu("AMD Radeon 760M Graphics"), "an AMD name");
        Eq("UHD 770", DashboardPage.ShortGpu("Intel(R) UHD Graphics 770"), "an Intel name");
        Eq("820 KB/s", DashboardPage.Rate(820 * 1024), "KB/s");
        Eq("1.5 MB/s", DashboardPage.Rate(1.5 * 1024 * 1024), "MB/s with a decimal under 10");
        Eq("120 MB/s", DashboardPage.Rate(120 * 1024 * 1024), "whole MB/s above");
        Eq("640 MB", DashboardPage.Size(640.0 * 1024 * 1024), "MB");
        Eq("3.1 GB", DashboardPage.Size(3.1 * 1024 * 1024 * 1024), "GB");
        Eq("45 min", DashboardPage.Span(TimeSpan.FromMinutes(45)), "minutes");
        Eq("3 h 20 min", DashboardPage.Span(TimeSpan.FromMinutes(200)), "hours");
        Eq("2 days", DashboardPage.Span(TimeSpan.FromHours(53)), "days");
        var s = new PerfSample { Down = 2048, Up = 1024, Battery = new BatteryReading(41, false, false, -9, 5400, double.NaN, -1), Uptime = TimeSpan.FromMinutes(30) };
        Eq("↓ 2 KB/s  ↑ 1 KB/s  ·  Battery 41%, 1 h 30 min left  ·  Up 30 min", DashboardPage.Footer(s), "on battery");
        Eq("", DashboardPage.Footer(new PerfSample()), "nothing known, nothing said");
        Eq(("--", "Not available"), DashboardPage.TileText("gpu", new PerfSample()), "no graphics reading");
    }
}

public static partial class Scenarios
{
    [Scenario("the sampler's users don't trip each other: a game's strip keeps it once a second when the System tab closes, the hour's light reading stays when both go, and a hidden System tab runs nothing for its hour")]
    public static void PerfUsersShare()
    {
        Ui.Reset(); var clock = new FakeClock(); Ui.Clock = clock;
        var src = new CountingPerf();
        var perf = new PerfService(src);
        perf.Want("history", Isola.App.App.SystemHistory(new Isola.App.Config()));
        Eq(PerfLevel.Light, perf.Level, "the System tab on the island: a light reading for its hour");
        perf.Want("system", PerfLevel.Full);
        perf.Want("strip", PerfLevel.Full);
        perf.Want("system", PerfLevel.Off);
        Eq(PerfLevel.Full, perf.Level, "the tab closed while a game runs: still once a second for the strip");
        perf.Want("strip", PerfLevel.Off);
        Eq(PerfLevel.Light, perf.Level, "the game gone: back to the light reading");
        clock.Advance(10.3);
        int n = src.Reads;
        clock.Advance(20.3);
        Eq(n + 4, src.Reads, "every 5 s");
        var hidden = new Isola.App.Config(); hidden.HiddenTabs.Add("system");
        perf.Want("history", Isola.App.App.SystemHistory(hidden));
        Eq(PerfLevel.Off, perf.Level, "the tab hidden: nothing runs for it");
        n = src.Reads;
        clock.Advance(30);
        Eq(n, src.Reads, "and nothing is read");
    }
}

public static partial class Scenarios
{
    [Scenario("the time, date and battery along the top of the open island and the song's hover card: the time zone on hovering the time, what's left on hovering the battery, no battery on a desktop, none of it when turned off")]
    public static void StatusRowShows()
    {
        var (isl, host, clock) = NewIsland();
        var power = new Power { S = new SYSTEM_POWER_STATUS { ACLineStatus = 0, BatteryFlag = 0, BatteryLifePercent = 78, BatteryLifeTime = 9000 } };
        isl.Svc.Battery = new BatteryService(power); isl.Svc.Battery.Refresh();
        string dir = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
        using var off = new Offscreen(1000, 560);
        void Step(double s) { for (double d = 0; d < s; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        void Shot(string name) { if (dir is { Length: > 0 }) off.SavePng(Path.Combine(dir, name + ".png")); }
        string Tip(string id) { var z = isl.Ux.Find(id); True(z != null, "there is " + id); return z.Tooltip; }

        isl.Expand(isl.P.Dashboard.TabIndex("notes"));
        Step(1);
        Shot("status-open");
        Eq(Paint.ZoneText(TimeZoneInfo.Local, clock.Wall), Tip("dash:status:time"), "the time names the time zone");
        Eq("2 h 30 min left", Tip("dash:status:battery"), "the battery, what's left");
        float withRow = isl.Ux.Find("tab:notes").Box.Y, tall = isl.P.Dashboard.Size(isl).Item2;
        True(isl.Ux.Find("dash:status:time").Box.Bottom <= withRow, "the row sits above the tabs");

        power.S = new SYSTEM_POWER_STATUS { ACLineStatus = 1, BatteryFlag = 8, BatteryLifePercent = 12, BatteryLifeTime = -1 };
        isl.Svc.Battery.Refresh(); Step(0.3);
        Eq("Charging", Tip("dash:status:battery"), "charging says so");
        Shot("status-charging");

        // a desktop: the time, no battery
        isl.Svc.Battery = new BatteryService(new Power { S = new SYSTEM_POWER_STATUS { ACLineStatus = 1, BatteryFlag = 128, BatteryLifePercent = 255, BatteryLifeTime = -1 } });
        isl.Svc.Battery.Refresh(); Step(0.3);
        True(isl.Ux.Find("dash:status:time") != null && isl.Ux.Find("dash:status:battery") == null, "a desktop shows the time and no battery");

        // turned off: the tabs move up into its room and the island is that much shorter
        isl.Cfg.StatusRow = false; Step(1);
        True(isl.Ux.Find("dash:status:time") == null, "off, no row");
        Eq(withRow - Paint.StatusRowH - DashboardPage.StatusGap, isl.Ux.Find("tab:notes").Box.Y, "the tabs where they were before");
        Eq(tall - Paint.StatusRowH - DashboardPage.StatusGap, isl.P.Dashboard.Size(isl).Item2, "and the island shorter by the row and the room under it");
        isl.Cfg.StatusRow = true;

        // the hover card: over a song, the row; over the glance, its own big clock says it (the time zone on its clock)
        isl.CloseToRest("test"); Step(1);
        isl.SetMode(Mode.Peek, "hover"); Step(1);
        True(isl.Ux.Find("peek:status:time") == null, "no row over the glance");
        Eq(Paint.ZoneText(TimeZoneInfo.Local, clock.Wall), Tip("peek:time"), "the glance's clock names the time zone");
        isl.Svc.Battery = new BatteryService(power); isl.Svc.Battery.Refresh();
        isl.Svc.Media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Paper Lanterns", Artist = "The Lamplighters", Playing = true } };
        Step(1);
        True(isl.Ux.Find("peek:status:time") != null, "over a song, the row");
        Shot("status-peek");
        float peekH = isl.P.Peek.Size(isl).Item2;
        isl.Cfg.StatusRow = false; Step(0.5);
        Eq(peekH - Paint.StatusRowH, isl.P.Peek.Size(isl).Item2, "the card is the row shorter without it");
    }

    [Scenario("the time zone in words: Windows' name for it and its offset from UTC")]
    public static void ZoneWords()
    {
        var india = TimeZoneInfo.CreateCustomTimeZone("t1", new TimeSpan(5, 30, 0), "India", "India Standard Time");
        Eq("India Standard Time, UTC+05:30", Paint.ZoneText(india, new DateTime(2026, 6, 1, 12, 0, 0)), "ahead of UTC");
        var nf = TimeZoneInfo.CreateCustomTimeZone("t2", new TimeSpan(-3, -30, 0), "Newfoundland", "Newfoundland Standard Time");
        Eq("Newfoundland Standard Time, UTC-03:30", Paint.ZoneText(nf, new DateTime(2026, 1, 1, 12, 0, 0)), "behind it");
        var plain = TimeZoneInfo.CreateCustomTimeZone("t3", TimeSpan.Zero, "UTC", "UTC");
        Eq("UTC", Paint.ZoneText(plain, new DateTime(2026, 1, 1)), "UTC itself is just UTC");
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday));
        var cet = TimeZoneInfo.CreateCustomTimeZone("t4", TimeSpan.FromHours(1), "Central Europe", "Central European Standard Time", "Central European Summer Time", new[] { rule });
        Eq("Central European Summer Time, UTC+02:00", Paint.ZoneText(cet, new DateTime(2026, 7, 1, 12, 0, 0)), "its summer name and offset in summer");
        Eq("Central European Standard Time, UTC+01:00", Paint.ZoneText(cet, new DateTime(2026, 12, 1, 12, 0, 0)), "and in winter its own");
    }
}
