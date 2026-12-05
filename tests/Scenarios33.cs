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
        new("Step aside for fullscreen apps", "Only on the island's own screen", "Fullscreen and stacking", "Behavior", "fs"),
        new("Performance strip in games", "FPS, CPU, GPU, memory and network in a slim strip while a game is in front", "Games", "Live Activities", "strip"),
        new("Frames per second", "Windows asks once for an administrator's OK", "Games", "Live Activities", "fps"),
        new("Show the strip in recordings and screenshots", "Off, screen recorders and screenshots leave the island out", "Games", "Live Activities", "stripcap"),
        new("Show or hide the strip", "In a game or anywhere", "Games", "Live Activities", "hkstrip"),
        new("Show notifications in the island", "Including iPhone messages through Phone Link", "Windows notifications", "Notifications & Sounds", "notif"),
        new("Calls in apps", "Discord, Teams, Zoom or a meeting in your browser", "Calls", "Notifications & Sounds", "appcalls"),
        new("Mute the microphone", "In every app at once, in games too", "Calls", "Notifications & Sounds", "hkmute"),
        new("Island sounds", "Its own chimes and ringtone", "Sounds", "Notifications & Sounds", "snd"),
        new("Live waveform", "Bars that move with the actual sound", "Media", "Live Activities", "wave"),
        new("Open search", "e.g. Alt+Space", "Shortcuts", "Search & Keys", "hks"),
    };

    static string Top(string q) => SettingsSearch.Rank(q, SampleSettings).FirstOrDefault()?.Tag as string;

    [Scenario("settings search: the words people use find the right setting first, typos and all")]
    public static void SettingsFound()
    {
        Eq("fps", Top("fps"), "fps: the frames a second");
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
        Eq(0, SettingsSearch.Rank("zzzqqq", SampleSettings).Count, "gibberish: nothing");
        Eq(0, SettingsSearch.Rank("   ", SampleSettings).Count, "nothing typed: nothing");
        True(SettingsSearch.Rank("game", SampleSettings).Count >= 3, "a broad word: several, best first");
    }
}
