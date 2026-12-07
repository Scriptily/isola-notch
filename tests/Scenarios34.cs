using System.Text.Json;
using Isola.App;
using Isola.Services;
using Isola.Island;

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
}
