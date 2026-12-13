using Isola.App;
using Isola.Island;
using Isola.Services;

namespace Isola.Tests;

/// <summary>
/// The island's tabs as you set them (Settings -> Widgets -> Tabs on the island): your order, the ones you've hidden,
/// and only ever the ones that are set up. Plus the other things that wait to be set up before they show.
/// </summary>
public static partial class Scenarios
{
    [Scenario("the tab order keeps what you placed, puts a tab you never placed (new in an update) at its default spot, and drops ids it doesn't know")]
    public static void TabOrderFillsIn()
    {
        string Def() => string.Join("|", IslandTabs.All.Select(t => t.Id));
        Eq(Def(), string.Join("|", IslandTabs.Ordered(null)), "nothing saved: the default order");
        Eq(Def(), string.Join("|", IslandTabs.Ordered(new List<string>())), "an empty list too");
        var saved = new List<string> { "recent", "notes", "media", "gone-tab", "notes" };
        var o = IslandTabs.Ordered(saved);
        Eq(IslandTabs.All.Length, o.Count, "every tab once, nothing unknown, no repeats");
        True(o.IndexOf("recent") < o.IndexOf("notes") && o.IndexOf("notes") < o.IndexOf("media"), "what you placed keeps your order");
        Eq(false, o.Contains("gone-tab"), "an id no longer known is dropped");
        Eq("sound", o[IslandTabs.All.ToList().FindIndex(t => t.Id == "sound")], "a tab you never placed comes at its default place");
    }

    [Scenario("the island's tabs come in your order without the ones you've hidden; hiding them all leaves the ones that are ready, never none")]
    public static void TabsFollowYourOrderAndHidden()
    {
        var cfg = new Config { TabOrder = new() { "timer", "media", "notes" }, HiddenTabs = new() { "clipboard", "recent" } };
        var (isl, _, _) = NewIsland(cfg);
        var ids = isl.P.Dashboard.TabIds.ToList();
        True(ids.IndexOf("timer") < ids.IndexOf("media") && ids.IndexOf("media") < ids.IndexOf("notes"), "your order: " + string.Join("|", ids));
        Eq("timer", ids[0], "your first tab first");
        Eq(false, ids.Contains("clipboard") || ids.Contains("recent"), "hidden tabs aren't on the island");
        True(ids.Contains("sound") && ids.Contains("shelf"), "the rest are");
        Eq(false, ids.Contains("home") || ids.Contains("weather"), "nothing set up for Home or Weather: neither shows, hidden or not");

        cfg.HiddenTabs = IslandTabs.All.Select(t => t.Id).ToList();
        True(isl.P.Dashboard.TabIds.Count > 0, "every tab hidden (by hand, in the file): the ready ones show rather than an empty island");
        Eq(false, isl.P.Dashboard.TabIds.Contains("home"), "and still not one that isn't set up");
    }

    [Scenario("a hidden tab opened by name (adding a note from search) shows for that visit and leaves the strip once the island closes")]
    public static void HiddenTabVisitedByName()
    {
        var cfg = new Config { HiddenTabs = new() { "notes" } };
        var (isl, _, clock) = NewIsland(cfg);
        var dash = isl.P.Dashboard;
        Eq(false, dash.TabIds.Contains("notes"), "hidden");
        isl.Expand(dash.TabIndex("notes")); clock.Advance(0.6, isl);
        Eq("notes", dash.CurrentTabId, "opened by name, the island goes to it");
        isl.CloseToRest("test"); clock.Advance(1, isl);
        Eq(false, dash.TabIds.Contains("notes"), "closed: hidden again");
        cfg.Notes = false;
        isl.Expand(dash.TabIndex("notes")); clock.Advance(0.6, isl);
        Eq(false, dash.TabIds.Contains("notes"), "a tab whose feature is off isn't brought back by name");
    }

    [Scenario("the Weather tab waits for somewhere to read the weather from: a city or Home Assistant, as the source allows")]
    public static void WeatherTabOnlyWhenSetUp()
    {
        var cfg = new Config();
        var (isl, _, _) = NewIsland(cfg);
        Eq(false, isl.P.Dashboard.TabIds.Contains("weather"), "no city, no Home Assistant: no Weather tab");
        cfg.City = "Springfield";
        Eq(true, isl.P.Dashboard.TabIds.Contains("weather"), "a city: the tab comes");
        cfg.WeatherSource = "homeassistant";
        Eq(false, isl.P.Dashboard.TabIds.Contains("weather"), "Home Assistant only, and it isn't set up: gone again");
        Eq(true, WeatherService.SetUp(cfg, haConfigured: true), "with Home Assistant set up it's back");
        cfg.WeatherSource = "openmeteo"; cfg.City = "";
        Eq(false, WeatherService.SetUp(cfg, haConfigured: true), "Open-Meteo only needs a city, whatever Home Assistant has");
        cfg.Latitude = 40.7; cfg.Longitude = -74;
        Eq(true, WeatherService.SetUp(cfg, haConfigured: false), "or a place");
        cfg.Weather = false;
        Eq(false, isl.P.Dashboard.TabIds.Contains("weather"), "and Weather turned off takes it away");
    }

    [Scenario("weather turned off leaves the island's clock and pill: its last reading isn't kept on show")]
    public static void WeatherOffHidesLastReading()
    {
        var cfg = new Config { City = "Springfield" };
        var ws = new WeatherService(new FakeClock(), null) { Now = new WeatherNow { Temp = 21, Condition = "Clear" } };
        Eq(21.0, ws.Shown(cfg)?.Temp ?? double.NaN, "on: the reading");
        cfg.Weather = false;
        Eq(null, ws.Shown(cfg), "off: nothing, though the service still holds the reading");
    }

    [Scenario("Spotify's volume row under Now Playing shows only once Spotify is connected (or its sign-in just ran out), not as a sign-up button for everyone")]
    public static void SpotifyRowOnlyWhenConnected()
    {
        double OpenHeight(bool signedIn)
        {
            var (isl, _, clock) = NewIsland(new Config { SpotifyVolume = true });
            isl.Svc.Media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Paper Lanterns", Playing = true } };
            isl.Svc.Spotify = SignedSpotify(clock, signedIn);
            isl.Expand(isl.P.Dashboard.TabIndex("media")); clock.Advance(0.6, isl);
            return isl.TargetHeight;
        }
        double never = OpenHeight(false), connected = OpenHeight(true);
        True(connected >= never + 39, $"connected: room for the row ({never:0} without, {connected:0} with)");
    }

    /// <summary>A Spotify that's signed in (a saved sign-in, as after connecting), or one never set up.</summary>
    static SpotifyService SignedSpotify(IClock clock, bool signedIn)
    {
        string dir = Path.Combine(Path.GetTempPath(), "di-sp-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        var sp = new SpotifyService(clock) { ClientId = () => "0123456789abcdef0123456789abcdef", TokenFile = Path.Combine(dir, "spotify.json") };
        if (signedIn) File.WriteAllText(sp.TokenFile, "{\"refresh_token\":\"refresh-1\"}");
        sp.Load();
        return sp;
    }

    [Scenario("Settings -> Widgets lists every tab with a round check and a grip: cleared, the tab is hidden and its row greys; dragged, the order changes; a tab not set up says why")]
    public static void SettingsTabsList()
    {
        using var rig = new SettingsRig(new Hub());
        rig.W.GoTo("Widgets"); rig.Frames(30);
        var ux = rig.W.UxForTest;
        foreach (var t in IslandTabs.All) True(ux.Find("tabgrip:" + t.Id) != null && ux.Find("tabcheck:" + t.Id) != null, $"{t.Label}: a check and a grip");
        rig.Shot("tabs-list");

        // a click on the row clears its check: hidden, and the island is told
        var c = ux.Find("tabcheck:clipboard").Box;
        ux.Move(c.CX, c.CY); ux.Down(c.CX, c.CY); ux.Up(c.CX, c.CY); rig.Frames(20);
        Eq(true, rig.Cfg.HiddenTabs.Contains("clipboard"), "cleared: hidden");
        rig.Shot("tabs-hidden");
        c = ux.Find("tabcheck:clipboard").Box;
        ux.Move(c.CX, c.CY); ux.Down(c.CX, c.CY); ux.Up(c.CX, c.CY); rig.Frames(20);
        Eq(false, rig.Cfg.HiddenTabs.Contains("clipboard"), "checked again: shown");

        // the grip drags Now Playing down below Home
        float step = SettingsWindow.HaRowH + SettingsWindow.HaGap;
        var g = ux.Find("tabgrip:media").Box;
        ux.Move(g.CX, g.CY); ux.Down(g.CX, g.CY);
        for (int k = 1; k <= 20; k++) { ux.Move(g.CX, g.CY + step * 2.2f * k / 20); rig.Frame(); }
        rig.Shot("tabs-dragging");
        ux.Up(g.CX, g.CY + step * 2.2f); rig.Frames(40);
        Eq("sound|home|media", string.Join("|", rig.Cfg.TabOrder.Take(3)), "let go two rows down, it lands there");

        Eq("Shows once Home Assistant is set up", IslandTabs.Unready("home", rig.Cfg, false, false), "Home says why it isn't on the island");
        Eq("Shows once a city is set below", IslandTabs.Unready("weather", rig.Cfg, false, false), "and Weather");
        Eq(null, IslandTabs.Unready("sound", rig.Cfg, false, false), "a tab that needs nothing is ready");
    }

    [Scenario("searching Settings for a tab or for \"tabs\" finds its row in the tabs list")]
    public static void SettingsSearchFindsTabs()
    {
        using var rig = new SettingsRig(new Hub());
        rig.W.TypeSearchForTest("tabs"); rig.Frames(2);
        True(rig.W.HitsForTest.Any(h => h.StartsWith("tab:")), "\"tabs\" finds the tabs list: " + string.Join(", ", rig.W.HitsForTest));
        rig.W.TypeSearchForTest("clipboard tab"); rig.Frames(2);
        True(rig.W.HitsForTest.Contains("tab:clipboard"), "and a tab by name");
    }
}
