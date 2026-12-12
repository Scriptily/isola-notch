using System.Net;
using System.Net.Sockets;
using Isola.App;
using Isola.Island;
using Isola.Services;

namespace Isola.Tests;

/// <summary>Home Assistant entities of every kind: how each reads on its tile, what a tap does, and the mode an air conditioner comes back on in.</summary>
public static partial class Scenarios
{
    static HaEntity Ent(string id, string state, string attrs = "")
    {
        var e = new HaEntity { Id = id, Name = id, State = state };
        if (attrs.Length > 0) e.Attr = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse("{" + attrs + "}");
        return e;
    }

    [Scenario("a tile reads as Home Assistant's own app words it: times as how long ago, numbers rounded with their units, a binary sensor by what it senses")]
    public static void HaTilesReadLikeHomeAssistant()
    {
        var now = new DateTime(2026, 12, 9, 14, 0, 0, DateTimeKind.Local);
        string Read(HaEntity e) => HaText.State(e, false, now);
        string utc(DateTime t) => t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss+00:00");

        Eq("11 h ago", Read(Ent("sensor.backup_last", utc(now.AddHours(-11).AddMinutes(-5)), "\"device_class\":\"timestamp\"")), "a time in the past");
        Eq("In 12 h", Read(Ent("sensor.backup_next", utc(now.AddHours(12).AddMinutes(10)), "\"device_class\":\"timestamp\"")), "and one to come");
        Eq("Now", Read(Ent("sensor.seen", utc(now.AddSeconds(-20)), "\"device_class\":\"timestamp\"")), "just now");
        Eq("472 MiB", Read(Ent("sensor.backup_size", "472.001953125", "\"device_class\":\"data_size\",\"unit_of_measurement\":\"MiB\"")), "rounded, with its unit");
        Eq("26.1 W", Read(Ent("sensor.desk_power", "26.1079043096604", "\"device_class\":\"power\",\"unit_of_measurement\":\"W\"")), "a tenth for tens");
        Eq("0.31 A", Read(Ent("sensor.desk_current", "0.305079982904697", "\"unit_of_measurement\":\"A\"")), "hundredths below ten");
        Eq("73%", Read(Ent("sensor.phone_battery", "73", "\"device_class\":\"battery\",\"unit_of_measurement\":\"%\"")), "a percentage close up");
        Eq("21.5°C", Read(Ent("sensor.hall", "21.5", "\"unit_of_measurement\":\"°C\"")), "degrees close up");
        Eq("Filter clean", Read(Ent("sensor.purifier_status", "filter_clean", "\"device_class\":\"enum\"")), "an option as words");
        Eq("Idle", Read(Ent("sensor.backup_state", "idle")), "a lowercase word, capitalized");
        Eq("PC (HDMI 3)", Read(Ent("sensor.tv_source", "PC (HDMI 3)")), "a name stays as it is");

        Eq("Open", Read(Ent("binary_sensor.front_door", "on", "\"device_class\":\"door\"")), "a door is open");
        Eq("Closed", Read(Ent("binary_sensor.front_door", "off", "\"device_class\":\"door\"")), "or closed");
        Eq("Connected", Read(Ent("binary_sensor.bridge", "on", "\"device_class\":\"connectivity\"")), "a link connected");
        Eq("Detected", Read(Ent("binary_sensor.hall_motion", "on", "\"device_class\":\"motion\"")), "motion detected");
        Eq("OK", Read(Ent("binary_sensor.purifier_problem", "off", "\"device_class\":\"problem\"")), "no problem");
        Eq("On", Read(Ent("binary_sensor.thing", "on")), "no class: on and off");

        Eq("300 s", Read(Ent("number.scan_interval", "300.0", "\"step\":1,\"unit_of_measurement\":\"s\"")), "a number in its step's decimals");
        Eq("2.5", Read(Ent("number.ratio", "2.5", "\"step\":0.5")), "half steps keep theirs");
        Eq("On · Auto", Read(Ent("fan.purifier", "on", "\"percentage\":null,\"preset_mode\":\"auto\"")), "a purifier by its preset");
        Eq("On · 40%", Read(Ent("fan.desk", "on", "\"percentage\":40")), "a fan by its speed");
        Eq("Smart · 44% now", Read(Ent("humidifier.bedroom", "on", "\"mode\":\"Smart\",\"current_humidity\":44")), "a dehumidifier by its mode and the room's humidity");
        Eq("Playing · Ocean Drive", Read(Ent("media_player.tv", "playing", "\"media_title\":\"Ocean Drive\"")), "a player by what's on");
    }

    [Scenario("an air conditioner turned on shows the mode it last ran in (seen here, or from Home Assistant's history), not the first in its list; nobody knowing, just On")]
    public static void AcComesOnInItsLastMode()
    {
        var (ha, fake, clock, listener) = Ha("climate.ac", "climate.bedroom_ac", "climate.office_ac");
        try
        {
            // seen running in cool, then off: on again, it's cool, though dry and fan only come first in its list
            const string attrs = "\"hvac_modes\":[\"off\",\"dry\",\"fan_only\",\"cool\",\"auto\"],\"temperature\":22,\"current_temperature\":25";
            fake.Entity("climate.ac", "cool", "Air Conditioner", attrs);
            fake.Entity("climate.bedroom_ac", "off", "Bedroom", attrs);
            fake.Entity("climate.office_ac", "off", "Office", attrs);
            fake.History["climate.bedroom_ac"] = new() { "off", "heat", "cool", "off", "unavailable", "off" };
            Refresh(ha, clock);
            fake.Entity("climate.ac", "off", "Air Conditioner", attrs);
            Refresh(ha, clock);
            for (int i = 0; i < 200 && fake.HistoryAsks < 2; i++) Thread.Sleep(5);
            Thread.Sleep(50); Ui.Drain();
            Eq(2, fake.HistoryAsks, "history asked once for each one never seen on (not for the one seen in cool)");

            ha.Tap(ha.Entities["climate.ac"]); clock.Advance(0.05);
            Eq("cool", ha.Entities["climate.ac"].State, "seen in cool: on in cool");
            ha.Tap(ha.Entities["climate.bedroom_ac"]); clock.Advance(0.05);
            Eq("cool", ha.Entities["climate.bedroom_ac"].State, "the last mode in its history");
            ha.Tap(ha.Entities["climate.office_ac"]); clock.Advance(0.05);
            Eq("on", ha.Entities["climate.office_ac"].State, "no history: just on, no guess");
            Refresh(ha, clock);
            Eq(2, fake.HistoryAsks, "and history isn't asked again");
        }
        finally { listener.Stop(); }
    }

    [Scenario("sensors only report: their tiles take no taps and never light up like a switch; a media player's tap fits its state")]
    public static void HaTapsFitTheKind()
    {
        var (ha, fake, clock, listener) = Ha("binary_sensor.door", "sensor.power", "media_player.tv", "media_player.speaker", "media_player.radio", "media_player.box");
        try
        {
            fake.Entity("binary_sensor.door", "on", "Front door", "\"device_class\":\"door\"");
            fake.Entity("sensor.power", "120", "Desk power", "\"unit_of_measurement\":\"W\"");
            fake.Entity("media_player.tv", "off", "TV");
            fake.Entity("media_player.speaker", "playing", "Speaker");
            fake.Entity("media_player.radio", "idle", "Radio");
            fake.Entity("media_player.box", "on", "Box");
            Refresh(ha, clock);
            ha.Tap(ha.Entities["binary_sensor.door"]); ha.Tap(ha.Entities["sensor.power"]);
            foreach (var id in new[] { "media_player.tv", "media_player.speaker", "media_player.radio", "media_player.box" }) ha.Tap(ha.Entities[id]);
            for (int i = 0; i < 200 && fake.Calls.Count < 4; i++) Thread.Sleep(5);
            var calls = fake.Calls.Select(c => c.Split(' ')[0]).ToList();
            False(calls.Any(c => c.Contains("toggle")), "nothing asked to toggle a sensor: " + string.Join(", ", calls));
            Eq("/api/services/media_player/turn_on|/api/services/media_player/media_pause|/api/services/media_player/media_play|/api/services/media_player/turn_off",
                string.Join("|", calls), "off turns on, playing pauses, idle plays, on with nothing playing turns off");

            // on the island: the door's tile takes no clicks
            var (isl, _, iclock) = NewIsland(new Config { HaEntities = new() { "binary_sensor.door" } });
            isl.Svc.Ha = ha;
            isl.Expand(isl.P.Dashboard.TabIndex("home"));
            using var off = new Offscreen(1000, 520);
            for (int f = 0; f < 30; f++) { iclock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
            var z = isl.Ux.Find("ha:binary_sensor.door");
            True(z != null, "its tile is there");
            True(z.Click == null && z.Cursor == Isola.Island.CursorKind.Arrow, "and takes no click");
        }
        finally { listener.Stop(); }
    }

    [Scenario("an automation's tile runs it: a tap triggers it (it toggled the automation off), it never lights up like a switch, and says so; off in Home Assistant, it still runs")]
    public static void HaAutomationRunsOnTap()
    {
        var (ha, fake, clock, listener) = Ha("automation.tv_auto", "automation.heater_mute");
        try
        {
            fake.Entity("automation.tv_auto", "on", "TV lights auto");
            fake.Entity("automation.heater_mute", "off", "Heater mute");
            Refresh(ha, clock);
            var on = ha.Entities["automation.tv_auto"]; var off = ha.Entities["automation.heater_mute"];
            True(on.Runs && off.Runs, "automations run, like scripts and scenes");
            Eq("Tap to run", HaText.State(on, false, DateTime.Now), "an enabled one says a tap runs it");
            Eq("Off · tap to run", HaText.State(off, false, DateTime.Now), "a disabled one says it's off, and still runs");
            ha.Tap(on); ha.Tap(off);
            for (int i = 0; i < 200 && fake.Calls.Count < 2; i++) Thread.Sleep(5);
            var calls = fake.Calls.Select(c => c.Split(' ')[0]).ToList();
            Eq("/api/services/automation/trigger|/api/services/automation/trigger", string.Join("|", calls), "a tap triggers it: " + string.Join(", ", calls));
            Eq("on", ha.Entities["automation.tv_auto"].State, "and leaves it enabled");
        }
        finally { listener.Stop(); }
    }

    [Scenario("Home tab: with nothing chosen, the words and the button are one centered group and the button is as wide as its label; a climate tile's name stops short of its controls")]
    public static void HaEmptyAndClimateLayout()
    {
        var (ha, fake, hclock, listener) = Ha("light.desk");
        fake.Entity("light.desk", "off", "Desk");
        Refresh(ha, hclock);
        listener.Stop();
        var (isl, _, clock) = NewIsland(new Config());
        isl.Svc.Ha = ha;
        isl.Expand(isl.P.Dashboard.TabIndex("home"));
        using var off = new Offscreen(1000, 520);
        for (int f = 0; f < 30; f++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
        if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir) off.SavePng(Path.Combine(dir, "ha-empty.png"));
        var b = isl.Ux.Find("ha:settings")?.Box;
        True(b != null, "the button is there");
        True(b.Value.W < 140, $"as wide as its label, not a fixed 150 ({b.Value.W:0})");
        var page = isl.P.Dashboard.ContentBoxForTest;
        True(page.Bottom - b.Value.Bottom > 20, $"under the words, not pinned to the page's bottom edge ({page.Bottom - b.Value.Bottom:0} px above it)");

        // a long name beside the controls, to see
        var (ha2, fake2, hclock2, listener2) = Ha("climate.ac", "automation.tv");
        fake2.Entity("climate.ac", "off", "Air Conditioner (SmartThinQ)", "\"hvac_modes\":[\"off\",\"cool\",\"dry\"],\"temperature\":18,\"current_temperature\":24");
        fake2.Entity("automation.tv", "on", "TV DreamView Auto On/Off");
        Refresh(ha2, hclock2);
        listener2.Stop();
        var (isl2, _, clock2) = NewIsland(new Config { HaEntities = new() { "climate.ac", "automation.tv" } });
        isl2.Svc.Ha = ha2;
        isl2.Expand(isl2.P.Dashboard.TabIndex("home"));
        for (int f = 0; f < 30; f++) { clock2.Advance(1 / 60.0, isl2); off.Draw(c => isl2.Render(c)); }
        if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir2) off.SavePng(Path.Combine(dir2, "ha-climate.png"));

        float w = DashboardPage.TileTextWidth("climate", false, 400);
        Eq(400 - 24 - 96 - 12, w, "a climate tile's name ends 12 px before its controls");
        Eq(400 - 24, DashboardPage.TileTextWidth("climate", true, 400), "unavailable, it has no controls: the full width");
        Eq(400 - 24, DashboardPage.TileTextWidth("light", false, 400), "other tiles: the full width");
    }

    [Scenario("Settings -> Home Assistant: the kind pills count what the search matches, not everything; a kind with nothing matching keeps its place")]
    public static void HaKindCountsFollowSearch()
    {
        var all = new List<HaEntity>
        {
            new() { Id = "light.tv_backlight", Name = "TV backlight", State = "on" },
            new() { Id = "light.desk", Name = "Desk", State = "off" },
            new() { Id = "switch.tv_power", Name = "TV power", State = "on" },
            new() { Id = "script.movie", Name = "Movie night", State = "off" },
        };
        string Show(List<(string kind, int count)> k) => string.Join(" ", k.Select(x => (x.kind.Length == 0 ? "all" : x.kind) + "=" + x.count));
        Eq("all=4 light=2 script=1 switch=1", Show(Isola.App.SettingsWindow.HaKindCounts(all, "", new List<string>())), "no search: everything");
        Eq("all=2 light=1 script=0 switch=1", Show(Isola.App.SettingsWindow.HaKindCounts(all, "tv", new List<string>())), "\"tv\": what matches, each kind in its place");
        Eq("all=0 light=0 script=0 switch=0", Show(Isola.App.SettingsWindow.HaKindCounts(all, "zzz", new List<string>())), "nothing matches: every count says so");
    }
}
