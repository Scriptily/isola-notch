using System.Net;
using System.Net.Sockets;
using Isola.App;
using Isola.Services;
using Box = Isola.Render.Box;

namespace Isola.Tests;

/// <summary>Settings drawn off screen: what its search lists, and the Feedback page's answer about whether it's open.</summary>
public static partial class Scenarios
{
    const float SetW = 920 - 220, SetH = 680;

    /// <summary>The real Settings page, drawn into a bitmap: no window, no App (the parts that need one draw a stand-in).</summary>
    sealed class SettingsRig : IDisposable
    {
        public readonly SettingsWindow W;
        public readonly Hub HubForTest;
        public readonly Offscreen Off = new(920, 720);
        public readonly FakeClock Clock = new();
        public Config Cfg;
        /// <summary>What the island was last shown by a drag in motion, and how often settings were applied (each
        /// one a save of the sealed config) or previewed.</summary>
        public Config Shown;
        public int Applies, Previews;
        /// <summary>How wide the window is drawn (at most the 920 of its picture).</summary>
        public float Width = 920;
        public SettingsRig(Hub hub, Config cfg = null)
        {
            Ui.Reset(); Ui.Clock = Clock; HubForTest = hub;
            Cfg = cfg ?? new Config();
            W = new SettingsWindow(null, hub, () => Cfg, c => { Cfg = c; Shown = c; Applies++; }, c => { Shown = c; Previews++; });
            W.OpenForTest();
        }
        /// <summary>A frame: posted work runs (answers from the network), the page is drawn, its springs move on.</summary>
        public void Frame(double dt = 1 / 60.0)
        {
            Ui.Drain();
            Clock.Now += dt;
            Off.Draw(_ => W.DrawForTest(Off.Ctx, Width, SetH));
            W.UxForTest.Step(dt);
        }
        public void Frames(int n) { for (int i = 0; i < n; i++) Frame(); }
        public bool Has(string zone) => W.UxForTest.Find(zone) != null;
        /// <summary>For eyeballing a change: the page saved where ISOLA_SHOTS points (nothing otherwise).</summary>
        public void Shot(string name) { if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir) Off.SavePng(Path.Combine(dir, name + ".png")); }
        /// <summary>Scrolled down by y (settled), then a shot.</summary>
        public void ScrollShot(float y, string name) { W.ScrollForTest(y); Frames(40); Shot(name); }
        public void Dispose() => Off.Dispose();
    }

    [Scenario("the settings search lists only what can be set: no sponsor link, no tool versions or folders to open, nothing from the Feedback form; a page named like the search is offered to go to")]
    public static void SearchListsOnlySettings()
    {
        var (fbs, _, _, _, file) = NewFeedback();
        using var rig = new SettingsRig(new Hub { Feedback = fbs });
        for (int i = 0; i < 200 && fbs.Checking; i++) Thread.Sleep(5);
        try { SearchOnlySettings(rig); } finally { File.Delete(file); }
    }

    static void SearchOnlySettings(SettingsRig rig)
    {
        List<string> Hits(string q) { rig.W.TypeSearchForTest(q); rig.Frames(2); return rig.W.HitsForTest; }

        True(Hits("glow").Count > 0, "settings are still found");
        False(Hits("sponsor").Contains("sponsor"), "Support Isola is a link out, not a setting");
        False(Hits("support isola").Contains("sponsor"), "by its title either");
        var log = Hits("log file");
        False(log.Contains("log") || log.Contains("folder"), "files and folders to open aren't settings");
        False(Hits("captures folder").Contains("capfolder"), "nor the captures folder");
        False(Hits("preview popups").Contains("preview"), "nor a preview");
        False(Hits("entities filter").Contains("hafilter"), "nor the filter for Home Assistant's list");
        var fb = Hits("attach logs");
        False(fb.Contains("fblogs") || fb.Contains("fbkind") || fb.Contains("fbid"), "nor the Feedback form");
        Eq("Feedback", SettingsWindow.Sections[SettingsWindow.SearchPages("feedback")[0]].name, "\"feedback\" offers its page");
        Eq("Feedback", SettingsWindow.Sections[SettingsWindow.SearchPages("bug")[0]].name, "as does \"bug\"");
        True(SettingsWindow.SearchPages("logs").Select(i => SettingsWindow.Sections[i].name).Contains("About"), "\"logs\" offers About, where the log is");
        Eq("notif", Hits("hide windows popups").FirstOrDefault(), "Windows' popups go with the island's notifications, on one switch");
        rig.Frames(40); rig.Shot("search-popups");
        Eq("sharehide", Hits("hide from screen sharing").FirstOrDefault(), "hiding the island from recordings is found by its old name");
        rig.Frames(40); rig.Shot("search-sharing");
        rig.Cfg.HideFromSharing = true; rig.W.OpenForTest();
        True(Hits("strip in recordings").Contains("stripcap"), "the strip's own setting is still listed with the island hidden"); rig.Frames(40); rig.Shot("search-strip-hidden");
        Hits("feedback"); rig.Shot("search-feedback");
        True(rig.Has("page:" + Array.FindIndex(SettingsWindow.Sections, s => s.name == "Feedback")), "the page is a link in the results");
    }

    [Scenario("Settings asks whether feedback is open every time it opens: paused or resumed while it was closed, the Feedback page knows, with a spinner (not the old answer) while it asks")]
    public static void FeedbackStatusAskedOnEveryOpen()
    {
        var (fb, relay, _, _, file) = NewFeedback();
        try
        {
            var hub = new Hub { Feedback = fb };
            using var rig = new SettingsRig(hub);
            rig.W.GoTo("Feedback");
            for (int i = 0; i < 200 && fb.Checking; i++) { Thread.Sleep(5); rig.Frame(); }
            rig.Frames(2);
            Eq(false, fb.Paused, "open");
            True(rig.Has("f:fbsub"), "the form shows");

            // paused while Settings was closed; it opens again, and the answer is slow to come
            relay.Paused = true;
            relay.Hold = new SemaphoreSlim(0);
            int asked = relay.StatusAsks;
            rig.W.OpenForTest();
            for (int i = 0; i < 200 && relay.StatusAsks == asked; i++) Thread.Sleep(5);
            Eq(asked + 1, relay.StatusAsks, "asked again on opening, though the last answer was seconds old");
            rig.Frames(2); rig.Shot("feedback-asking");
            False(rig.Has("f:fbsub"), "while it asks: not the form it had before");
            False(rig.Has("fb:recheck"), "nor a notice yet");
            relay.Hold.Release();
            for (int i = 0; i < 200 && fb.Checking; i++) { Thread.Sleep(5); rig.Frame(); }
            rig.Frames(2);
            Eq(true, fb.Paused, "paused");
            True(rig.Has("fb:recheck") && !rig.Has("f:fbsub"), "the paused notice, and no form");

            // resumed: the next open unlocks it
            relay.Paused = false; relay.Hold = null;
            rig.W.OpenForTest();
            for (int i = 0; i < 200 && (fb.Checking || fb.Paused == true); i++) { Thread.Sleep(5); rig.Frame(); }
            rig.Frames(2);
            True(rig.Has("f:fbsub") && !rig.Has("fb:recheck"), "resumed: the form again");

            // a search while it's paused: no slices of the notice, the page offered instead
            relay.Paused = true; rig.W.OpenForTest();
            for (int i = 0; i < 200 && (fb.Checking || fb.Paused != true); i++) { Thread.Sleep(5); rig.Frame(); }
            rig.W.TypeSearchForTest("feedback"); rig.Frames(2);
            Eq(0, rig.W.HitsForTest.Count, "nothing from the page listed as a setting");
            False(rig.Has("fb:recheck"), "and none of its notice drawn into the results");
        }
        finally { File.Delete(file); }
    }

    /// <summary>Settings over a Home Assistant of invented entities, its page open.</summary>
    static (SettingsRig rig, HomeAssistant ha, TcpListener listener) HaSettings(params string[] chosen)
    {
        var fake = new FakeHa();
        fake.Entity("light.desk", "on", "Desk Lamp", "\"brightness\":200");
        fake.Entity("light.hall", "off", "Hall Light");
        fake.Entity("light.porch", "off", "Porch Light");
        fake.Entity("switch.kettle", "off", "Kettle");
        fake.Entity("scene.movie", "unknown", "Movie Night");
        fake.Entity("sensor.desk_power", "26.4", "Desk Power", "\"unit_of_measurement\":\"W\",\"device_class\":\"power\"");
        fake.Entity("binary_sensor.front_door", "off", "Front Door", "\"device_class\":\"door\"");
        fake.Entity("climate.bedroom", "cool", "Bedroom AC", "\"hvac_modes\":[\"off\",\"cool\"],\"temperature\":22");
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var cfg = new Config { HaBaseUrl = $"http://127.0.0.1:{port}", HaToken = "t", HaEntities = chosen.ToList() };
        Ui.Reset();
        var hub = new Hub();
        var rig = new SettingsRig(hub, cfg);
        var ha = new HomeAssistant(rig.Clock, fake) { BaseUrl = () => cfg.HaBaseUrl, Token = () => "t", Wanted = () => rig.Cfg.HaEntities };
        hub.Ha = ha;
        ha.RefreshAsync(true).Wait(); Ui.Drain();
        rig.W.GoTo("Home Assistant");
        rig.Frames(30);
        return (rig, ha, listener);
    }

    [Scenario("Home Assistant's entities are reordered by the grip at each row's end: held and dragged, the others step aside, the row can't leave the list, and let go it lands in the slot it's over")]
    public static void HaReorderByGrip()
    {
        var (rig, _, listener) = HaSettings("light.desk", "light.hall", "switch.kettle", "scene.movie");
        try
        {
            var ux = rig.W.UxForTest;
            Box Grip(string id) => ux.Find("hagrip:" + id).Box;
            float step = SettingsWindow.HaRowH + SettingsWindow.HaGap;
            var g = Grip("light.desk");
            float top = g.Y;
            True(g.X > 650, "the grip sits at the row's far right");
            True(ux.Find("haup:light.desk") == null && ux.Find("hadn:light.desk") == null, "no up and down buttons any more");

            // held by the grip and dragged down two and a half rows
            ux.Move(g.CX, g.CY); ux.Down(g.CX, g.CY);
            for (int k = 1; k <= 20; k++) { ux.Move(g.CX, g.CY + step * 2.2f * k / 20); rig.Frame(); }
            rig.Frames(20); rig.Shot("ha-dragging");
            True(Math.Abs(Grip("light.hall").Y - (top)) < 1.5f, $"the row below moved up into its place ({Grip("light.hall").Y:0} vs {top:0})");
            True(Math.Abs(Grip("switch.kettle").Y - (top + step)) < 1.5f, "and the next one too");
            True(Math.Abs(Grip("scene.movie").Y - (top + 3 * step)) < 1.5f, "the last stays put");
            Eq("light.desk|light.hall|switch.kettle|scene.movie", string.Join("|", rig.Cfg.HaEntities), "nothing changed until it's let go");

            // pulled far past the end (the page scrolls along, near the window's edge): it stops at the last row
            ux.Move(g.CX, g.CY + 2000); rig.Frames(40);
            True(Math.Abs(Grip("light.desk").Y - (Grip("scene.movie").Y + step)) < 1.5f, "it can't be dragged out of the list, below");
            ux.Move(g.CX, -2000); rig.Frames(40);
            True(Math.Abs(Grip("light.desk").Y - (Grip("light.hall").Y - step)) < 1.5f, "nor above it");
            ux.Move(g.CX, g.CY); rig.Frames(40);
            g = Grip("light.hall"); top = g.Y - step;   // where the list is now the page has scrolled back

            // let go over the third slot
            var d = Grip("light.desk");
            ux.Move(d.CX, d.CY + step * 2.2f); rig.Frames(3);
            ux.Up(d.CX, d.CY + step * 2.2f); rig.Frames(40);
            Eq("light.hall|switch.kettle|light.desk|scene.movie", string.Join("|", rig.Cfg.HaEntities), "it lands where it was let go, and the island gets the order");
            True(Math.Abs(Grip("light.desk").Y - (top + 2 * step)) < 1.5f, "and settles into that slot");
            rig.Shot("ha-chosen");
        }
        finally { listener.Stop(); rig.Dispose(); }
    }

    [Scenario("adding a Home Assistant entity: a search across names, IDs and kinds in any order, pills for each kind, and a click anywhere on a row adds it")]
    public static void HaAddBySearchAndKind()
    {
        var (rig, _, listener) = HaSettings("light.desk");
        try
        {
            var ux = rig.W.UxForTest;
            True(ux.Find("haadd:light.hall") != null && ux.Find("haadd:sensor.desk_power") != null, "everything not on the island is listed");
            True(ux.Find("haadd:light.desk") == null, "not what's already on it");
            rig.Shot("ha-picker");

            rig.W.SetFieldForTest("hasearch", "lamp desk"); rig.Frames(3);
            True(ux.Find("haadd:light.desk") == null && ux.Find("haadd:sensor.desk_power") == null && ux.Find("haadd:light.hall") == null, "\"lamp desk\": only rows with both words");
            rig.W.SetFieldForTest("hasearch", "desk"); rig.Frames(3);
            True(ux.Find("haadd:sensor.desk_power") != null && ux.Find("haadd:light.hall") == null, "\"desk\": the desk's power sensor, not the hall");
            rig.W.SetFieldForTest("hasearch", "lights"); rig.Frames(3);
            True(ux.Find("haadd:light.hall") != null && ux.Find("haadd:switch.kettle") == null, "a kind's name finds that kind");
            rig.W.SetFieldForTest("hasearch", ""); rig.Frames(3);

            var pill = ux.Find("hakind:binary_sensor").Box;
            ux.Move(pill.CX, pill.CY); ux.Down(pill.CX, pill.CY); ux.Up(pill.CX, pill.CY); rig.Frames(3);
            True(ux.Find("haadd:binary_sensor.front_door") != null && ux.Find("haadd:light.hall") == null, "a kind's pill narrows the list to it");

            var row = ux.Find("haadd:binary_sensor.front_door").Box;
            ux.Move(row.X + 120, row.CY); ux.Down(row.X + 120, row.CY); ux.Up(row.X + 120, row.CY); rig.Frames(3);
            Eq("light.desk|binary_sensor.front_door", string.Join("|", rig.Cfg.HaEntities), "a click on the row's name adds it, at the end");
            True(ux.Find("hagrip:binary_sensor.front_door") != null, "and it's in the list above, with its grip");
            True(ux.Find("hakind:binary_sensor") == null, "its kind has nothing left to add: its pill goes");
            True(ux.Find("hakind:all") != null && ux.Find("haadd:light.hall") != null, "and the list is back to every kind");

            var rm = ux.Find("harm:light.desk").Box;
            ux.Move(rm.CX, rm.CY); ux.Down(rm.CX, rm.CY); ux.Up(rm.CX, rm.CY); rig.Frames(3);
            Eq("binary_sensor.front_door", string.Join("|", rig.Cfg.HaEntities), "removed with its cross");
        }
        finally { listener.Stop(); rig.Dispose(); }
    }
}
