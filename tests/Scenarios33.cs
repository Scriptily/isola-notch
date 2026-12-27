using Isola.App;

namespace Isola.Tests;

/// <summary>Searching the settings by what people call things.</summary>
public static partial class Scenarios
{
    static readonly SettingsSearch.Item[] SampleSettings =
    {
        new("Island style", "A floating pill, or a notch that melts into the top edge", "Style", "Appearance", "style"),
        new("Colorful rim", "A soft gradient along the island's edge", "Glow", "Appearance", "glow"),
        new("Size", "Scales the whole island on top of Windows' display scaling", "Style", "Appearance", "scale"),
        new("Start with Windows", "", "Fullscreen and stacking", "Behavior", "start"),
        new("In fullscreen apps", "Videos and presentations on the island's own screen", "Fullscreen and stacking", "Behavior", "fs"),
        new("Performance strip in games", "FPS, CPU, GPU, memory and network in a slim strip while a game is in front", "Performance strip", "Games", "strip"),
        new("In the strip", "Frames per second, CPU and GPU use and temperature, memory, network speed and the time", "Performance strip", "Games", "stripitems"),
        new("Show the strip in recordings and screenshots", "For other apps, while you play. Off, they leave the strip out", "Performance strip", "Games", "stripcap"),
        new("Show or hide the strip", "Works in fullscreen games too", "Performance strip", "Games", "hkstrip"),
        new("Show notifications in the island", "In place of Windows' own popups, iPhone messages through Phone Link included", "Windows notifications", "Notifications", "notif"),
        new("Calls in apps", "Discord, Teams, Zoom or a meeting in your browser", "Calls", "Notifications", "appcalls"),
        new("Mute the microphone", "In every app at once, in games too", "Shortcuts", "Search & Keys", "hkmute"),
        new("Island sounds", "Its own chimes and ringtone", "Chimes and ringtone", "Sounds", "snd"),
        new("Live waveform", "Bars that move with the actual sound", "Media", "Live Activities", "wave"),
        new("Open the launcher", "e.g. Alt+Space", "Shortcuts", "Search & Keys", "hks"),
        new("Isola's window switcher", "A different Alt+Tab, made by Isola, in place of Windows' own", "Isola's window switcher", "Search & Keys", "alttab"),
        new("Clipboard shortcut", "Opens Isola's panel on what you copied", "Isola's clipboard panel", "Clipboard & Emoji", "hkclip"),
        new("Open Isola's panel with Win+V", "In place of Windows' clipboard history", "Isola's clipboard panel", "Clipboard & Emoji", "clipwinv"),
    };

    static string Top(string q) => SettingsSearch.Rank(q, SampleSettings).FirstOrDefault()?.Tag as string;

    [Scenario("settings search: the words people use find the right setting first, typos and all")]
    public static void SettingsFound()
    {
        Eq("strip", Top("fps"), "fps: the performance strip it's shown in");
        True(SettingsSearch.Rank("fps", SampleSettings).Take(3).Any(r => r.Tag as string == "stripitems"), "and what the strip shows, close behind");
        Eq("strip", Top("performance overlay"), "an overlay: the strip");
        Eq("hkmute", Top("mute keybind"), "a keybind to mute: the microphone's shortcut");
        Eq("start", Top("startup"), "startup: Start with Windows");
        Eq("stripcap", Top("screenshot"), "screenshots: the strip in recordings");
        Eq("notif", Top("notifcation"), "a typo still finds notifications");
        Eq("appcalls", Top("discord"), "discord: calls in apps");
        Eq("style", Top("notch"), "notch: the island's style");
        Eq("glow", Top("colour"), "colour, British or not: the rim");
        Eq("snd", Top("chime"), "a chime: the island's sounds");
        Eq("wave", Top("visualizer"), "the visualizer: the waveform");
        Eq("scale", Top("make it bigger"), "bigger: the size");
        foreach (var q in new[] { "alttab", "alt tab", "alt+tab", "window switcher", "switcher", "virtual desktops" }) Eq("alttab", Top(q), q + ": the window switcher");
        foreach (var q in new[] { "winv", "win+v", "win v" }) Eq("clipwinv", Top(q), q + ": Win+V"); Eq("hkclip", Top("clipboard"), "the clipboard");
        Eq(0, SettingsSearch.Rank("zzzqqq", SampleSettings).Count, "gibberish: nothing");
        Eq(0, SettingsSearch.Rank("   ", SampleSettings).Count, "nothing typed: nothing");
        True(SettingsSearch.Rank("game", SampleSettings).Count >= 3, "a broad word: several, best first");
    }
}
