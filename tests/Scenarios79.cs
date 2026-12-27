using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;
using Vortice.Mathematics;
using Box = Isola.Render.Box;

namespace Isola.Tests;

/// <summary>Isola worked with the keyboard alone: the island and its tabs, notices, menus, Settings and the setup window.</summary>
public static partial class Scenarios
{
    const int Up = 0x26, Down = 0x28, Left = 0x25, Right = 0x27, TabKey = 0x09, Enter = 0x0D, Space = 0x20, Esc = 0x1B, Del = 0x2E;

    /// <summary>The island with something on every tab, all invented.</summary>
    sealed class KeyRig : IDisposable
    {
        public readonly Island.Island Isl; public readonly FakeHost Host; public readonly FakeClock Clock; public readonly Offscreen Off;
        public readonly FakeHa HaApi = new(); public readonly AudioService Audio = new();
        public readonly Action<double> Run;
        readonly string dir = Path.Combine(Path.GetTempPath(), "isola-keys-" + Guid.NewGuid().ToString("N"));
        System.Net.Sockets.TcpListener port;
        public KeyRig(Config cfg = null, bool ha = true)
        {
            Directory.CreateDirectory(dir);
            cfg ??= new Config { Downloads = true, Clipboard = true, Shelf = true, Notes = true, Timer = true, Lyrics = false };
            if (ha)
            {
                port = new(System.Net.IPAddress.Loopback, 0); port.Start();
                cfg.HaBaseUrl = $"http://127.0.0.1:{((System.Net.IPEndPoint)port.LocalEndpoint).Port}"; cfg.HaToken = "t";
                cfg.HaEntities = new() { "light.desk", "light.shelf", "switch.fan", "climate.room", "scene.evening", "sensor.hall", "number.level", "select.mode", "light.a", "light.b", "light.c", "light.d", "light.e" };
                HaApi.Entity("light.desk", "on", "Desk lamp", "\"supported_color_modes\":[\"brightness\"],\"brightness\":128");
                HaApi.Entity("light.shelf", "off", "Shelf lamp"); HaApi.Entity("switch.fan", "off", "Fan"); HaApi.Entity("scene.evening", "x", "Evening"); HaApi.Entity("sensor.hall", "21", "Hall");
                HaApi.Entity("climate.room", "cool", "Room", "\"hvac_modes\":[\"off\",\"cool\",\"heat\",\"dry\"],\"temperature\":22,\"min_temp\":16,\"max_temp\":30");
                HaApi.Entity("number.level", "4", "Level", "\"min\":0,\"max\":10,\"step\":1"); HaApi.Entity("select.mode", "Eco", "Mode", "\"options\":[\"Eco\",\"Boost\"]");
                foreach (var l in new[] { "a", "b", "c", "d", "e" }) HaApi.Entity("light." + l, "off", "Light " + l);
            }
            (Isl, Host, Clock, Off, Run) = Drawn(cfg, TestSong(), isl =>
            {
                var s = isl.Svc;
                if (ha) { s.Ha = new HomeAssistant(isl.Clock, HaApi) { BaseUrl = () => cfg.HaBaseUrl, Token = () => "t", Wanted = () => cfg.HaEntities }; s.Ha.RefreshAsync().Wait(); Ui.Drain(); }
                for (int i = 0; i < 3; i++) Audio.Outputs.Add(new OutputDevice { Id = "o" + i, Name = "Speakers " + i, Default = i == 0, Volume = 0.5f });
                for (int i = 0; i < 7; i++) Audio.Apps.Add(new AppSession { Key = "app" + i, Name = "App " + i, Volume = 0.8f, Active = true });
                s.Audio = Audio;
                s.Perf = new PerfService(new FakePerf());
                s.Notes = new NotesStore(Path.Combine(dir, "notes.json")); s.Shelf = new ShelfStore(Path.Combine(dir, "shelf.json"));
                for (int i = 0; i < 14; i++) { s.Notes.Add("note " + i); s.Notes.Items[0].Created = DateTime.Now.AddMinutes(-i); s.Shelf.AddText("text number " + i); }
                s.Timer = new CountdownTimer(isl.Clock); s.Stopwatch = new LapTimer(isl.Clock);
                s.Clipboard = new ClipboardHistory { Max = 25 };
                s.Clipboard.Showcase(Enumerable.Range(0, 14).Select(i => new ClipItem { Id = "k" + i, Text = "copied " + i, At = DateTime.Now.AddMinutes(-i) }));
                s.ClipPins = new ClipPins(Path.Combine(dir, "pins.json"));
                s.Switches = new FakeSwitches();
                s.Downloads = new Downloads(Path.Combine(dir, "downloads.json"), new DownloadTools(dir, isl.Clock));
                for (int k = 0; k < 8; k++)
                {
                    string f = Path.Combine(dir, $"clip{k}.mp4"); if (k % 2 == 0) File.WriteAllText(f, "x");
                    s.Downloads.Jobs.Add(new DownloadJob { Kind = "video", Title = "Clip " + k, State = k % 2 == 0 ? "done" : "failed", Output = f, Source = "https://example.com/" + k, Finished = DateTime.Now });
                }
                var w = new WeatherNow { Temp = 18, High = 20, Low = 10, Condition = "Cloudy", Icon = "cloud", Location = "Home", Source = "Open-Meteo", Updated = DateTime.Now };
                for (int h = 0; h < 12; h++) w.Hourly.Add(new Forecast { At = DateTime.Now.AddHours(h), Label = h + "h", Condition = "Cloudy", Icon = "cloud", Temp = 15 + h % 4 });
                for (int d = 0; d < 7; d++) w.Daily.Add(new Forecast { At = DateTime.Now.Date.AddDays(d), Label = "D" + d, Condition = "Cloudy", Icon = "cloud", Temp = 20, Low = 10 });
                s.Weather = new WeatherService(isl.Clock, null) { Now = w };
                for (int i = 0; i < 9; i++)
                {
                    var a = Alerts.Notification("n" + i, "Chat", "Person " + i, "message " + i, null, 5);
                    if (i == 7) a.Reply = new ReplySpec { Placeholder = "Reply", Send = _ => { } };
                    isl.History.Add((a, DateTime.Now.AddMinutes(i - 9)));
                }
            });
            Run(0.5);
        }
        public string At => Isl.Ux.Focused;
        public void Key(int vk, bool ctrl = false, bool shift = false, double then = 0.1) { Isl.KeyDown(vk, ctrl, shift); Run(then); }
        public void Type(string s) { foreach (char ch in s) Isl.CharIn(ch); Run(0.05); }
        public void Open(string tab = null) { if (tab != null) Isl.Tab = Isl.P.Dashboard.TabIndex(tab); Isl.OpenWithKeys(); Run(1.2); }
        public void Shot(string name) => Shot61(Isl, name);
        public void Dispose() { Off.Dispose(); port?.Stop(); try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>What a mouse could press here that a key ought to reach.</summary>
    static List<string> Pressable(Ux ux) => ux.LiveForTest.Where(z => (z.Click != null || z.Drag != null) && (z.Cursor != CursorKind.Arrow || z.Keyed) && !z.Covers && !z.MouseOnly && (!z.Backing || z.Keyed) && z.Box.W > 0).Select(z => z.Id).Distinct().ToList();

    [Scenario("keyboard: on Now Playing, Sound, Home, Weather and Calendar, everything a mouse can press is reached with Tab alone and with the arrows alone, going down and coming back up to the tab")]
    public static void KeysReachEverything1() => WalkTabs("media", "sound", "home", "weather", "calendar");
    [Scenario("keyboard: the same on System, Controls, Notes, Shelf and Devices")]
    public static void KeysReachEverything2() => WalkTabs("system", "controls", "notes", "shelf", "devices");
    [Scenario("keyboard: the same on Downloads, Convert, Clipboard, Timer, Mirror and Recent")]
    public static void KeysReachEverything3() => WalkTabs("downloads", "convert", "clipboard", "timer", "mirror", "recent");

    static void WalkTabs(params string[] tabs)
    {
        using var rig = new KeyRig();
        var ux = rig.Isl.Ux;
        var report = new List<string>();
        int walked = 0;
        foreach (var tab in tabs.Where(rig.Isl.P.Dashboard.TabIds.Contains))
        {
            walked++;
            rig.Isl.CloseToRest("test"); rig.Run(0.6);
            rig.Open(tab);
            string start = tab == "recent" ? "dash:recent" : "tab:" + tab;
            Eq(start, rig.At, $"{tab}: opened with the keyboard on its tab");
            var want = new HashSet<string>();
            void Look(HashSet<string> seen, string how)
            {
                seen.Add(rig.At); want.UnionWith(Pressable(ux));
                var z = ux.LiveForTest.LastOrDefault(q => q.Id == rig.At);
                if (z == null) report.Add($"{tab}: {how}: the outline is on {rig.At}, which isn't there");
                else if (z.Box.CY < 0 || z.Box.CY > rig.Isl.Shape.Bottom) report.Add($"{tab}: {how}: {rig.At} is out of view");
            }
            var byTab = new HashSet<string>();
            for (int i = 0; i < 120; i++) { rig.Key(TabKey, then: 0.25); Look(byTab, "Tab"); if (rig.At == start) break; }
            Eq(start, rig.At, $"{tab}: Tab comes round to where it started");
            // down from the top of its lists, and along each row to its end
            foreach (var l in ux.LiveForTest.Where(z => z.Wheel != null && z.Drag == null && !z.Horizontal).ToList()) l.Wheel(120 * 200, false);
            rig.Run(0.5);
            var byArrow = new HashSet<string> { start }; var along = new HashSet<string> { start };
            void Sideways()
            {
                string row = rig.At;
                if (!along.Add(row) || row.StartsWith("dash:")) return;
                rig.Run(0.15);   // its own buttons have come out
                foreach (int way in new[] { Right, Left })   // to the end, and back past where it started to the other
                {
                    for (int k = 0; k < 14 && ux.Find(rig.At) is not { Slides: true }; k++) { string at = rig.At; rig.Key(way); Look(byArrow, "sideways"); if (rig.At == at) break; }
                    if (way != Right) continue;
                    // what's over the end of a row (a list's own buttons, at its top right), and what's beside that
                    string end = rig.At; rig.Key(Up); Look(byArrow, "Up from the end");
                    if (!rig.At.StartsWith("tab:") && !rig.At.StartsWith("dash:") && ux.Find(rig.At) is not { Slides: true }) for (int by = Right; by >= Left; by -= 2) { rig.Key(by); Look(byArrow, "beside it"); }
                    ux.FocusOn(end); rig.Run(0.1);
                }
                ux.FocusOn(row); rig.Run(0.1);
            }
            for (int i = 0; i < 60; i++)
            {
                string was = rig.At;
                rig.Key(Down, then: 0.15); Look(byArrow, "Down");
                if (rig.At == was) break;
                Sideways();
            }
            for (int i = 0; i < 80 && rig.At != start; i++) { string was = rig.At; rig.Key(Up, then: 0.15); if (rig.At == was) rig.Run(0.35); Look(byArrow, "Up"); if (rig.At == was) break; Sideways(); }   // (a list still settling at its top is waited for)
            if (rig.At != start) report.Add($"{tab}: Up ends on {rig.At}, not back on the tab");
            want.RemoveWhere(id => id.StartsWith("tab:") && id != start || id.StartsWith("dash:"));
            foreach (var id in want.Where(id => !byTab.Contains(id))) report.Add($"{tab}: Tab never gets to {id}");
            foreach (var id in want.Where(id => !byArrow.Contains(id) && !ByEnter(id) && !InTile(id))) report.Add($"{tab}: the arrows never get to {id}");
            Console.WriteLine($"    {tab}: {want.Count} controls");
        }
        foreach (var r in report.Take(60)) Console.WriteLine("    " + r);
        Eq(0, report.Count, "controls out of the keyboard's reach");
        True(walked >= 4, $"tabs walked ({walked})");
        // a slider's own keys are Left and Right: the mute beside it is Enter on the slider
        // a tile's own buttons, in a grid where Left and Right are for the tiles: Tab's to reach (its menu key and + - do the same)
        bool InTile(string id) => id.StartsWith("shelf:text") && id.EndsWith(":more") || id.StartsWith("ha:climate.") && id.Count(c => c == ':') == 2;
        bool ByEnter(string id) => id.StartsWith("outmute:") || id.StartsWith("appmute:");
    }

    /// <summary>Settings with something on every page, for walking it with the keys.</summary>
    static SettingsRig KeySettings()
    {
        var cfg = new Config { Glow = true, Clipboard = true };
        cfg.HaEntities.AddRange(new[] { "light.a", "light.b", "light.c" });
        return new SettingsRig(new Hub(), cfg);
    }
    static void Press(SettingsRig r, int vk, bool ctrl = false, bool shift = false, int frames = 10) { r.W.KeyForTest(vk, ctrl, shift); r.Frames(frames); }

    [Scenario("keyboard: in Settings, every control of the first three sections is reached with Tab alone and with the arrows alone, always in view, and Left and Up lead back to the sidebar")]
    public static void SettingsKeys1() => WalkSettings(0, 3);
    [Scenario("keyboard: the same for the next three")]
    public static void SettingsKeys2() => WalkSettings(3, 6);
    [Scenario("keyboard: and the three after them")]
    public static void SettingsKeys3() => WalkSettings(6, 9);
    [Scenario("keyboard: and the last six")]
    public static void SettingsKeys4() => WalkSettings(9, SettingsWindow.Sections.Length);

    static void WalkSettings(int from, int to)
    {
        using var rig = KeySettings();
        var ux = rig.W.UxForTest; var report = new List<string>();
        rig.Frames(5);
        Press(rig, Down); Eq("sec:0", ux.Focused, "the first key shows where the keyboard is");
        for (int s = 0; s < to; s++)
        {
            string name = SettingsWindow.Sections[s].name;
            if (s != rig.W.SectionForTest) foreach (var r in report.Take(20)) Console.WriteLine("    " + r);
            Eq(s, rig.W.SectionForTest, name + " opened by going down the sidebar"); Eq("sec:" + s, ux.Focused, name + " has the outline");
            if (s >= from)
            {
                rig.Frames(20);
                var want = new HashSet<string>(); var tab = new HashSet<string>(); var arrows = new HashSet<string>();
                void Look(HashSet<string> seen, string how)
                {
                    string at = ux.Focused; seen.Add(at);
                    want.UnionWith(Pressable(ux).Where(id => !id.StartsWith("sec:") && id is not ("quit" or "f:search")));
                    var z = ux.Find(at);
                    if (z == null) report.Add($"{name}: {how}: on {at}, which isn't there");
                    else if (z.Box.CY < 0 || z.Box.CY > SetH) report.Add($"{name}: {how}: {at} is out of view");
                }
                for (int i = 0; i < 150; i++) { Press(rig, TabKey, frames: 16); Look(tab, "Tab"); if (ux.Focused == "sec:" + s) break; }
                Eq("sec:" + s, ux.Focused, $"{name}: Tab comes round to where it started");
                rig.W.ScrollForTest(0); rig.Frames(20);
                Press(rig, Right);
                if (want.Count == 0) { Console.WriteLine($"    {name}: nothing on it here"); Eq("sec:" + s, ux.Focused, name + ": nowhere to go"); Press(rig, Down); continue; }
                if (ux.Focused == "sec:" + s) report.Add($"{name}: Right doesn't go into the page");
                Look(arrows, "Right");
                float top = Pressable(ux).Where(id => !id.StartsWith("sec:") && id is not ("quit" or "f:search")).Select(id => ux.Find(id).Box).Where(b => b.Y >= 0).Min(b => b.Bottom);
                if (ux.Find(ux.Focused).Box.Y > top) report.Add($"{name}: Right goes to {ux.Focused}, not to the top of the page");
                var along = new HashSet<string>();
                void Row()
                {
                    string row = ux.Focused;
                    if (!along.Add(row)) return;
                    foreach (int way in new[] { Right, Left })
                    {
                        for (int k = 0; k < 14 && ux.Find(ux.Focused) is not ({ Slides: true } and { Group: null }); k++)
                        {
                            string at = ux.Focused; Press(rig, way, frames: 6);
                            if (ux.Focused.StartsWith("sec:")) break;
                            Look(arrows, "sideways"); if (ux.Focused == at) break;
                        }
                        ux.FocusOn(row); rig.Frames(8);
                    }
                }
                Row();
                for (int i = 0; i < 90; i++) { string at = ux.Focused; Press(rig, Down, frames: 16); Look(arrows, "Down"); if (ux.Focused == at) break; Row(); }
                for (int i = 0; i < 90; i++) { string at = ux.Focused; Press(rig, Up, frames: 16); Look(arrows, "Up"); if (ux.Focused == at) break; Row(); }
                if (rig.W.ScrollTargetForTest > 1) report.Add($"{name}: Up to the top leaves the page scrolled by {rig.W.ScrollTargetForTest:0}");
                for (int i = 0; i < 14 && !ux.Focused.StartsWith("sec:"); i++) if (ux.Find(ux.Focused).Slides) Press(rig, Up); else Press(rig, Left);
                if (ux.Focused != "sec:" + s && !ux.Find(ux.Focused).Slides) report.Add($"{name}: Left ends on {ux.Focused}, not back in the sidebar");
                want.RemoveWhere(id => ux.Find(id)?.MouseOnly == true || id == "theme:prev");
                foreach (var id in want.Where(id => !tab.Contains(id) && !(ux.Find(id) is { Group: not null, First: false }) && !id.StartsWith("theme:"))) report.Add($"{name}: Tab never gets to {id}");
                foreach (var id in want.Where(id => !arrows.Contains(id))) report.Add($"{name}: the arrows never get to {id}");
                Console.WriteLine($"    {name}: {want.Count} controls");
                ux.FocusOn("sec:" + s); rig.Frames(4);
            }
            if (s < to - 1) Press(rig, Down);
        }
        foreach (var r in report.Take(60)) Console.WriteLine("    " + r);
        Eq(0, report.Count, "controls out of the keyboard's reach");
    }
}
