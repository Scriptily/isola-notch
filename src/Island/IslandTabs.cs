using Isola.App;

namespace Isola.Island;

/// <summary>
/// The island's tabs: which there are, the order they come in by default, and the order you've put them in
/// (Settings -> Widgets -> Tabs). Showing a tab also takes its feature being on and set up: the Home tab waits for
/// Home Assistant, Weather for somewhere to read it from (<see cref="DashboardPage"/>).
/// </summary>
public static class IslandTabs
{
    public sealed record Tab(string Id, string Label, char Glyph);

    public static readonly Tab[] All =
    {
        new("media", "Now Playing", Isola.Render.Glyph.Music),
        new("sound", "Sound", Isola.Render.Glyph.Volume3),
        new("home", "Home", Isola.Render.Glyph.Home),
        new("weather", "Weather", Isola.Render.Glyph.Sun),
        new("calendar", "Calendar", Isola.Render.Glyph.Calendar),
        new("system", "System", '\uE9D9'),
        new("controls", "Controls", Isola.Render.Glyph.ToggleOn),
        new("notes", "Reminders", Isola.Render.Glyph.Note),   // notes and to-dos, with or without a time: named for what it does that a notepad doesn't
        new("shelf", "Shelf", Isola.Render.Glyph.Folder),
        new("downloads", "Downloads", Isola.Render.Glyph.Download),
        new("convert", "Convert", Isola.Render.Glyph.Convert),
        new("clipboard", "Clipboard", Isola.Render.Glyph.Clipboard),
        new("timer", "Timer", Isola.Render.Glyph.Timer),
        new("mirror", "Mirror", Isola.Render.Glyph.Camera),
        new("devices", "Devices", Isola.Render.Glyph.Bluetooth),
        new("recent", "Recent", Isola.Render.Glyph.Bell),
    };

    public static Tab Get(string id) => All.First(t => t.Id == id);

    /// <summary>
    /// Why a tab can't be on the island yet (its feature is off, or not set up), or null when it can. Your own
    /// show/hide choice comes on top of this: a tab that isn't ready stays off whatever you chose, so nobody opens a
    /// Home tab that says "not set up".
    /// </summary>
    public static string Unready(string id, Config c, bool haConfigured, bool haUsable, bool noBluetooth = false) => id switch
    {
        "media" when !c.Media => "Now Playing is off in Live Activities",
        "home" when !c.HomeAssistant => "Home Assistant is off",
        "home" when !haConfigured => "Shows once Home Assistant is set up",
        "home" when !haUsable => "Home Assistant isn't reachable",
        "weather" when !c.Weather => "Weather is off below",
        "weather" when !Isola.Services.WeatherService.SetUp(c, haConfigured) => "Shows once a city is set below",
        "calendar" when !c.Calendar => "The calendar is off below",
        "calendar" when c.CalendarLinks.Count == 0 => "Shows once a calendar link is set below",
        "notes" when !c.Notes => "Reminders are off below",
        "shelf" when !c.Shelf => "The shelf is off below",
        "downloads" or "convert" when !c.Downloads => "Downloads and conversion are off in Downloads",
        "clipboard" when !c.Clipboard => "Clipboard history is off in Search & Keys",
        "timer" when !c.Timer => "The timer is off below",
        "mirror" when !c.Mirror => "The mirror is off below",
        "mirror" when Isola.Services.CameraPrivacy.Blocked(Ui.Clock.Now) is { } why => why,
        "devices" when noBluetooth => "This PC has no Bluetooth",
        "devices" when !c.BluetoothAlerts && !c.AirPods => "Bluetooth alerts and AirPods are off in Live Activities",
        _ => null,
    };

    /// <summary>
    /// Every tab, in your order: the ones you've placed as you placed them, then any you never have (a tab added in
    /// an update) where it comes by default. Ids no longer known are dropped.
    /// </summary>
    public static List<string> Ordered(IEnumerable<string> saved)
    {
        var known = All.Select(t => t.Id).ToList();
        var list = (saved ?? Enumerable.Empty<string>()).Where(known.Contains).Distinct().ToList();
        for (int i = 0; i < known.Count; i++)
            if (!list.Contains(known[i])) list.Insert(Math.Min(i, list.Count), known[i]);
        return list;
    }
}
