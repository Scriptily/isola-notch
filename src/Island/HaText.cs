using System.Globalization;
using Isola.Render;
using Isola.Services;

namespace Isola.Island;

/// <summary>
/// How a Home Assistant entity reads on its tile: its state in a few words, and its icon. Home Assistant hands over
/// raw values ("2026-12-10T01:59:25+00:00", "472.001953125", a binary sensor's "on"), which the tiles showed as they
/// came; its own app words them by what the entity is (its device class), and so do these.
/// </summary>
internal static class HaText
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string State(HaEntity e, bool offline, DateTime now)
    {
        if (offline) return "Offline";
        if (e.State == "missing") return "Not found in HA";
        if (e.Unavailable) return "Unavailable";
        switch (e.Domain)
        {
            case "light": return e.On ? (e.Attr.ContainsKey("brightness") ? $"On · {Math.Round(e.Brightness * 100)}%" : "On") : "Off";
            case "climate":
                var cur = e.Num("current_temperature");
                return Pretty(e.State) + (cur.HasValue ? $" · {cur:0.#}° now" : "");
            case "fan":
                if (!e.On) return "Off";
                if (e.Num("percentage") is double p) return $"On · {p:0}%";
                // an air purifier runs by preset (auto, sleep) rather than a speed
                return e.Str("preset_mode") is { Length: > 0 } preset ? "On · " + Pretty(preset) : "On";
            case "humidifier":
            {
                string what = e.On ? (e.Str("mode") is { Length: > 0 } m ? Pretty(m) : "On") : "Off";
                return e.Num("current_humidity") is double h ? $"{what} · {h:0}% now" : what;
            }
            case "scene": case "script": case "button": case "input_button": return e.Domain == "script" && e.On ? "Running…" : "Tap to run";
            // tapped, it runs; one that's switched off in Home Assistant still runs, and says it won't on its own
            case "automation": return e.On ? "Tap to run" : "Off · tap to run";
            case "media_player":
            {
                string title = e.Str("media_title");
                return e.State is "playing" or "paused" && !string.IsNullOrEmpty(title) ? $"{Pretty(e.State)} · {title}" : Pretty(e.State);
            }
            case "sensor": return Sensor(e, now);
            case "binary_sensor": return Binary(e);
            case "number": case "input_number":
                return double.TryParse(e.State, NumberStyles.Float, Inv, out double v) ? WithUnit(Number(v, e.Num("step")), e.Str("unit_of_measurement")) : Pretty(e.State);
            default: return Pretty(e.State);
        }
    }

    /// <summary>A sensor's reading: a time as how long ago (or until), a number rounded and with its unit, words as words.</summary>
    internal static string Sensor(HaEntity e, DateTime now)
    {
        string s = e.State, unit = e.Str("unit_of_measurement");
        if (e.DeviceClass == "timestamp" && DateTimeOffset.TryParse(s, Inv, DateTimeStyles.AssumeUniversal, out var at)) return When(at.LocalDateTime, now);
        if (double.TryParse(s, NumberStyles.Float, Inv, out double v)) return WithUnit(Number(v), unit);
        if (unit != null) return WithUnit(s, unit);
        // an enum's options come as identifiers ("filter_clean", "idle"): written as words; anything else (a name, a
        // source, "PC") stays as it is
        return s.Length > 0 && s.All(ch => char.IsLower(ch) || ch is ' ' or '_') ? Pretty(s) : s;
    }

    /// <summary>A binary sensor's on and off in the words of what it senses: a door is open, a link connected.</summary>
    internal static string Binary(HaEntity e)
    {
        bool on = e.State == "on";
        return e.DeviceClass switch
        {
            "battery" => on ? "Low" : "Normal",
            "battery_charging" => on ? "Charging" : "Not charging",
            "cold" => on ? "Cold" : "Normal",
            "heat" => on ? "Hot" : "Normal",
            "connectivity" => on ? "Connected" : "Disconnected",
            "door" or "garage_door" or "opening" or "window" => on ? "Open" : "Closed",
            "lock" => on ? "Unlocked" : "Locked",
            "moisture" => on ? "Wet" : "Dry",
            "motion" or "occupancy" or "sound" or "vibration" or "tamper" or "gas" or "smoke" or "carbon_monoxide" => on ? "Detected" : "Clear",
            "light" => on ? "Light" : "No light",
            "moving" => on ? "Moving" : "Not moving",
            "plug" => on ? "Plugged in" : "Unplugged",
            "presence" => on ? "Home" : "Away",
            "problem" => on ? "Problem" : "OK",
            "running" => on ? "Running" : "Not running",
            "safety" => on ? "Unsafe" : "Safe",
            "update" => on ? "Update available" : "Up to date",
            _ => on ? "On" : e.State == "off" ? "Off" : Pretty(e.State),
        };
    }

    /// <summary>
    /// A reading rounded the way a person would say it: 472 MiB, not 472.001953125; 26.1 W; 0.31 A. A setting
    /// with a step keeps the step's decimals (300 for a step of 1, 2.5 for a step of 0.5).
    /// </summary>
    internal static string Number(double v, double? step = null)
    {
        int dp;
        if (step is double st && st > 0)
        {
            string ss = st.ToString("0.#####", Inv);
            dp = ss.Contains('.') ? ss.Length - ss.IndexOf('.') - 1 : 0;
        }
        else dp = Math.Abs(v) >= 100 ? 0 : Math.Abs(v) >= 10 ? 1 : 2;
        return Math.Round(v, dp).ToString("0." + new string('#', Math.Max(dp, 0)), Inv).TrimEnd('.');
    }

    /// <summary>A value and its unit: "73%" and "23°C" close up, "4.2 kWh" with a space.</summary>
    internal static string WithUnit(string value, string unit) =>
        string.IsNullOrEmpty(unit) ? value : unit is "%" || unit.StartsWith('°') ? value + unit : value + " " + unit;

    /// <summary>A time as how far away it is: "now", "5 min ago", "3 h ago", "in 2 days"; past a week, the date.</summary>
    internal static string When(DateTime t, DateTime now)
    {
        var d = t - now;
        double s = Math.Abs(d.TotalSeconds);
        if (s < 60) return "Now";
        string span = s < 3600 ? $"{(int)(s / 60)} min" : s < 86400 ? $"{(int)(s / 3600)} h" : s < 7 * 86400 ? (int)(s / 86400) is 1 ? "1 day" : $"{(int)(s / 86400)} days" : null;
        if (span == null) return t.ToString("d MMM", Inv);
        return d.TotalSeconds > 0 ? "In " + span : span + " ago";
    }

    public static char Glyph(HaEntity e) => e.Domain switch
    {
        "light" => Render.Glyph.Lightbulb, "switch" => Render.Glyph.Power, "input_boolean" => Render.Glyph.ToggleOn, "climate" => Render.Glyph.Thermometer,
        // wind lines: the glyph before (U+EDA7) drew as a window's blinds
        "fan" => '', "scene" => '', "script" => Render.Glyph.Play, "automation" => '', "button" or "input_button" => Render.Glyph.Button,
        "media_player" => Render.Glyph.Tv, "lock" => Render.Glyph.Lock, "cover" => '', "humidifier" => Render.Glyph.Drop,
        "select" or "input_select" => '', "number" or "input_number" => '',
        "sensor" => e.DeviceClass switch
        {
            "temperature" => Render.Glyph.Thermometer, "battery" => Render.Glyph.Battery, "humidity" or "moisture" => Render.Glyph.Drop,
            "power" or "energy" or "current" or "voltage" or "apparent_power" or "reactive_power" or "power_factor" => Render.Glyph.Plug,
            "timestamp" or "duration" => Render.Glyph.Clock, "illuminance" => Render.Glyph.Brightness, "signal_strength" => Render.Glyph.Wifi,
            "data_rate" or "data_size" => Render.Glyph.Download,
            _ => '',   // a chart: a reading of some kind
        },
        "binary_sensor" => e.DeviceClass switch
        {
            "connectivity" => Render.Glyph.Wifi, "battery" or "battery_charging" => Render.Glyph.Battery, "plug" or "power" => Render.Glyph.Plug,
            "door" or "garage_door" or "opening" or "window" => '', "motion" or "occupancy" or "presence" or "moving" => '',   // a person (Glyph.Run draws as a play triangle)
            "problem" or "safety" or "smoke" or "gas" or "carbon_monoxide" or "tamper" => Render.Glyph.Warning, "running" => Render.Glyph.Play,
            "lock" => Render.Glyph.Lock, "moisture" => Render.Glyph.Drop,
            _ => Render.Glyph.Eye,
        },
        _ => Render.Glyph.Home,
    };

    internal static string Pretty(string s) => string.IsNullOrEmpty(s) ? "" : (char.ToUpper(s[0]) + s[1..]).Replace('_', ' ');
}
