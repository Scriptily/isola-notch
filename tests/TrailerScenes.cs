using System.Text.Json.Nodes;
using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;

namespace Isola.Tests;

/// <summary>
/// The trailer's scenes. Every change on screen comes from the pointer and the keys going through the island's own
/// handlers (a tab clicked slides as it does for anyone; Next changes the song with its real transition). Only what
/// nobody clicks arrives from outside, as it would: a call starting, an agent asking, a game in front.
/// Sample data only: the README recordings' made-up home, notes, shelf and clipboard (tools/readme-media/.work).
/// </summary>
static partial class Trailer
{
    static string Samples
    {
        get
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (Directory.Exists(Path.Combine(d.FullName, "tools", "readme-media", ".work"))) return Path.Combine(d.FullName, "tools", "readme-media", ".work");
            throw new DirectoryNotFoundException("tools/readme-media/.work (run tools/readme-media/sample_data.py once)");
        }
    }

    // Home Assistant tries the port before it asks anything: something has to be listening (the answers come from FakeHa)
    static System.Net.Sockets.TcpListener haListener;
    static int HaPort
    {
        get
        {
            if (haListener == null) { haListener = new(System.Net.IPAddress.Loopback, 0); haListener.Start(); }
            return ((System.Net.IPEndPoint)haListener.LocalEndpoint).Port;
        }
    }

    static Config FullLook()
    {
        var c = Look();
        c.HaBaseUrl = $"http://127.0.0.1:{HaPort}"; c.HaToken = "sample";
        c.HaEntities = new() { "light.living_room", "light.desk_lamp", "light.kitchen", "scene.movie_night", "climate.thermostat", "fan.bedroom_fan", "lock.front_door", "switch.coffee_maker" };
        c.WeatherSource = "homeassistant"; c.WeatherEntity = "weather.home";
        c.Downloads = true; c.Clipboard = true; c.Shelf = true; c.Notes = true; c.Timer = true;
        c.AgentNotices = true;
        // tabs that would show this laptop's own things (its sound mixer, camera, Bluetooth devices, calendar)
        c.HiddenTabs = new() { "sound", "mirror", "devices", "calendar" };
        return c;
    }

    static ShowcasePerf perfSrc;

    /// <summary>The services the app wires, each on made-up data.</summary>
    static void Full(Take t, string media, string dir)
    {
        var svc = t.Isl.Svc;
        var isl = t.Isl;
        if (media != null) Songs(t, Path.Combine(media, "tracks.json"));

        var perf = perfSrc = new ShowcasePerf { WantApps = true };
        svc.Perf = new PerfService(perf);
        for (int i = 0; i < PerfService.HistoryLength; i++) svc.Perf.Apply(perf.Read());
        svc.Battery = new BatteryService(new ShowcasePower());
        svc.Battery.Refresh();

        File.Copy(Path.Combine(Samples, "home", "notes.json"), Path.Combine(dir, "notes.json"), true);
        File.Copy(Path.Combine(Samples, "home", "shelf.json"), Path.Combine(dir, "shelf.json"), true);
        svc.Notes = new NotesStore(Path.Combine(dir, "notes.json"));
        svc.Shelf = new ShelfStore(Path.Combine(dir, "shelf.json"));
        svc.ReminderClock = new ReminderClock(svc.Notes) { Wall = () => t.Clock.Wall };
        svc.Timer = new CountdownTimer(t.Clock);

        var items = new List<ClipItem>();
        if (JsonNode.Parse(File.ReadAllText(Path.Combine(Samples, "clipboard.json"))) is JsonArray arr)
            for (int i = 0; i < arr.Count; i++)
                items.Add(new ClipItem { Id = "showcase" + i, Kind = (string)arr[i]?["Kind"] ?? "text", Text = (string)arr[i]?["Text"] ?? "", At = t.Clock.Wall.AddMinutes(-(i * 7 + 2)) });
        svc.Clipboard = new ClipboardHistory { Max = 25 };
        svc.Clipboard.Showcase(items);
        svc.ClipPins = new ClipPins(Path.Combine(dir, "clip-pins.json"));
        svc.Switches = new QuickSwitches();
        svc.Switches.Showcase();

        var ha = new FakeHa();
        foreach (var s in JsonNode.Parse(File.ReadAllText(Path.Combine(Samples, "states.json")))!.AsArray()) ha.States[(string)s!["entity_id"]!] = s.ToJsonString();
        svc.Ha = new HomeAssistant(t.Clock, new Forecasts(ha, () => t.Clock.Wall)) { BaseUrl = () => isl.Cfg.HaBaseUrl, Token = () => "sample", Wanted = () => isl.Cfg.HaEntities };
        svc.Ha.Changed += () => isl.ActivityChanged();
        svc.Ha.RefreshAsync().Wait(); Ui.Drain();
        svc.Weather = new WeatherService(t.Clock, svc.Ha) { Cfg = () => isl.Cfg };
        // read before the take starts, as a running app has long since
        svc.Weather.RefreshAsync().Wait(); Ui.Drain();
        if (svc.Weather.Now == null) Console.WriteLine("weather: " + svc.Weather.Status);

        svc.Calls = new CallWatch(t.Clock, () => new(), () => false);
        svc.Calls.Changed += () => isl.ActivityChanged();
        svc.MuteMic = m => { svc.Calls.SetMutedNow(m); return true; };
    }

    /// <summary>The sample home's forecast (weather.get_forecasts), as the README's stand-in Home Assistant answers it.</summary>
    sealed class Forecasts(HttpMessageHandler inner, Func<DateTime> wall) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            if (!req.RequestUri!.AbsolutePath.EndsWith("/weather/get_forecasts")) return await base.SendAsync(req, ct);
            var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct));
            string id = (string)body?["entity_id"] ?? "weather.home", kind = (string)body?["type"] ?? "daily";
            var now = new DateTimeOffset(wall()).AddMinutes(-wall().Minute);
            var fc = new JsonArray();
            if (kind == "hourly")
            {
                int[] temps = { 22, 23, 23, 22, 21, 19, 18, 17 };
                string[] conds = { "partlycloudy", "sunny", "sunny", "partlycloudy", "cloudy", "cloudy", "clear-night", "clear-night" };
                for (int i = 0; i < temps.Length; i++) fc.Add(new JsonObject { ["datetime"] = now.AddHours(i + 1).ToString("o"), ["temperature"] = temps[i], ["condition"] = conds[i], ["precipitation_probability"] = i is 4 or 5 ? 30 : 5 });
            }
            else
            {
                (int hi, int lo, string c)[] days = { (24, 15, "partlycloudy"), (26, 16, "sunny"), (21, 14, "rainy"), (22, 13, "cloudy"), (25, 15, "sunny"), (23, 14, "partlycloudy"), (20, 12, "rainy") };
                for (int i = 0; i < days.Length; i++) fc.Add(new JsonObject { ["datetime"] = now.AddDays(i).ToString("o"), ["temperature"] = days[i].hi, ["templow"] = days[i].lo, ["condition"] = days[i].c });
            }
            var answer = new JsonObject { ["service_response"] = new JsonObject { [id] = new JsonObject { ["forecast"] = fc } } };
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(answer.ToJsonString()) };
        }
    }

    /// <summary>The ids on screen now, for writing a scene (scene "zones").</summary>
    static void Zones(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 1);
        Full(t, media, dir);
        t.Hold(0.5);
        foreach (var tab in t.Isl.P.Dashboard.TabIds)
        {
            t.Isl.Showcase("expand:" + tab);
            t.Hold(1.0);
            Console.WriteLine($"{tab} ({t.Isl.Shape.W:0}x{t.Isl.Shape.H:0}): {string.Join(" ", t.Isl.Ux.LiveZones.Select(z => z.Id).Distinct())}");
        }
    }

    // ---- the pointer's habits ---------------------------------------------------------------------------------

    /// <summary>Up from below onto the island's middle, and rests there until it peeks.</summary>
    static void ComeUp(Take t, double speed = 1)
    {
        var s = t.Isl.Shape;
        t.Move(s.CX + WinX + 14 + (float)t.Rnd.NextDouble() * 20, s.CY + 3, speed);
        t.Hold(0.6);
    }

    /// <summary>Off the island, down and to the side, as a hand leaves it when it's done.</summary>
    static void Leave(Take t)
    {
        t.Move(t.X + 260 + (float)t.Rnd.NextDouble() * 120, t.Y + 520, 1.1);
    }

    // ---- scenes ---------------------------------------------------------------------------------------------

    /// <summary>Now Playing: the island at rest with a song, hovered, opened, lyrics, Next, the next song.</summary>
    static void Music(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 3);
        Full(t, media, dir);
        LyricsReady(t, 1);
        t.Hold(1.2);
        ComeUp(t);
        t.Hold(0.8);
        t.Click();
        t.Hold(3.2);
        t.ClickOn("next");
        t.Hold(0.6);
        LyricsReady(t, 1);
        t.Hold(3.4);
        Leave(t);
        t.Hold(1.2);
    }

    /// <summary>Opened, then a walk across the tabs, each by a click on it.</summary>
    // the command palette: opened from its button on the open island, a unit conversion typed (an answer of its own,
    // no apps or files: a recording never searches the machine it runs on)
    static void Palette(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 5);
        Full(t, media, dir);
        LyricsReady(t, 1);
        t.Hold(0.4);
        ComeUp(t, 1.3);
        t.Click();
        t.Hold(0.9);
        t.ClickOn("dash:search", 1.1);
        t.Hold(0.6);
        t.Type("20 c in f");
        t.Hold(2.0);
    }

    // the Shelf with the README's sample items on it
    static void ShelfTab(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 5);
        Full(t, media, dir);
        LyricsReady(t, 1);
        t.Hold(0.4);
        ComeUp(t, 1.3);
        t.Click();
        t.Hold(0.9);
        t.ClickOn("tab:shelf", 1.2);
        t.Hold(2.5);
    }

    static void Tabs(string dir, string media, string[] tabs)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 5);
        Full(t, media, dir);
        LyricsReady(t, 1);
        t.Hold(0.4);
        ComeUp(t, 1.3);
        t.Click();
        t.Hold(1.0);
        foreach (var tab in tabs)
        {
            t.ClickOn("tab:" + tab, 1.2);
            t.Hold(1.5);
        }
        t.Hold(0.6);
    }

    /// <summary>Home: the kitchen light on with a tap, then the thermostat up a degree.</summary>
    static void Home(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 7);
        Full(t, media, dir);
        LyricsReady(t, 1);
        t.Hold(0.4);
        ComeUp(t, 1.3);
        t.Click();
        t.Hold(0.6);
        t.ClickOn("tab:home", 1.2);
        t.Hold(1.0);
        t.ClickOn("ha:light.kitchen");
        t.Hold(1.3);
        t.ClickOn("ha:climate.thermostat:plus");
        t.Hold(0.5);
        t.Click();
        t.Hold(1.6);
        Leave(t);
        t.Hold(0.8);
    }

    /// <summary>A game in front: the strip with its readings, and the next song tucked under it.</summary>
    static void Strip(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 11);
        Full(t, media, dir);
        LyricsReady(t, 1);
        var svc = t.Isl.Svc;
        // the frame rate a fast card holds in this game: steady, a few frames of wobble, a dip in a fight
        var rng = new Random(4);
        double fps = 288;
        svc.Perf.FramesNow = () => fps;
        t.OnSecond = () => { fps = Math.Clamp(fps + (292 - fps) * 0.3 + rng.Next(-9, 10), 240, 320); svc.Perf.Apply(perfSrc.Read()); };
        t.X = ScreenW + 100; t.Y = ScreenH / 2;   // the hand is on the game, not near the island
        t.Hold(0.5);
        t.Isl.GameOnScreen = true;
        t.Isl.SetStrip(true, true, "Counter-Strike 2");
        t.Hold(4.0);
        svc.Media.Next();
        t.Hold(4.5);
    }

    /// <summary>A call starts in Discord; the pointer comes up and mutes it from the island.</summary>
    static void Call(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 13);
        Full(t, media, dir);
        LyricsReady(t, 1);
        t.Hold(0.8);
        t.Isl.Svc.Calls.Showcase("Discord", false, t.Clock.Now - 3);
        t.Isl.ActivityChanged();
        t.Hold(1.6);
        ComeUp(t);
        t.ClickOn("act:call:mute");
        t.Hold(2.2);
        Leave(t);
        t.Hold(1.5);
    }

    /// <summary>An AI agent at work, then asking to run a command; Allow, from the island.</summary>
    static void Agent(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 17);
        Full(t, media, dir);
        LyricsReady(t, 1);
        var desk = new AgentDesk(t.Isl, t.Isl.Svc.Agents, () => t.Clock.Now);
        AgentEvent E(string kind, string detail = null) => new("Claude Code", kind, "s-1", "weather-app", kind == "permission" ? "Bash" : null, detail, kind == "done" ? "All 24 tests pass." : null);
        desk.On(E("working"), _ => { });
        t.Hold(1.5);
        desk.On(E("permission", "npm test"), _ => { });
        t.Hold(0.9);
        // Allow (the notice's buttons are Deny, then Allow)
        t.ClickOn("alert:act1");
        t.Hold(1.0);
        Leave(t);
        t.Hold(2.0);
        desk.On(E("done"), _ => { });
        t.Hold(3.0);
    }

    /// <summary>Reminders: typed as you'd say it, and it lands with its time.</summary>
    static void Notes(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 19);
        Full(t, media, dir);
        LyricsReady(t, 1);
        t.Hold(0.4);
        ComeUp(t, 1.3);
        t.Click();
        t.Hold(0.6);
        t.ClickOn("tab:notes", 1.2);
        t.Hold(0.7);
        t.ClickOn("notes:field");
        t.Hold(0.3);
        t.Type("Call Sam at 5");
        t.Key(0x0D);
        t.Hold(1.8);
        Leave(t);
        t.Hold(0.8);
    }

    /// <summary>yt-dlp, as the downloads tests stand it in: the lines it prints, said on cue.</summary>
    sealed class Job : IJobProcess
    {
        public event Action<string> Line;
        readonly TaskCompletionSource<int> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<int> Exit => done.Task;
        public void Kill() => done.TrySetResult(-1);
        public void Say(string l) => Line?.Invoke(l);
        public void End(int code) => done.TrySetResult(code);
    }

    /// <summary>A link pasted into Downloads, downloaded (its progress as yt-dlp reports it), and done.</summary>
    static void Download(string dir, string media)
    {
        var cfg = FullLook();
        string tools = Path.Combine(dir, "download-tools"), outDir = Path.Combine(dir, "Downloads");
        Directory.CreateDirectory(tools); Directory.CreateDirectory(outDir);
        foreach (var tool in DownloadTools.All) File.WriteAllText(Path.Combine(tools, tool.Exe), "x");
        cfg.DownloadTo = "folder"; cfg.DownloadFolder = outDir; cfg.AutoUpdate = false;
        using var t = new Take(dir, cfg, new Hub(), 23);
        Full(t, media, dir);
        LyricsReady(t, 1);
        var jobs = new List<Job>();
        var svc = t.Isl.Svc;
        if (File.Exists(Path.Combine(dir, "downloads.json"))) File.Delete(Path.Combine(dir, "downloads.json"));
        svc.Tools = new DownloadTools(tools, t.Clock) { Enabled = () => true, AutoUpdate = () => false };
        svc.Downloads = new Downloads(Path.Combine(dir, "downloads.json"), svc.Tools) { Cfg = () => t.Isl.Cfg, Shelf = svc.Shelf };
        svc.Downloads.Run = (exe, args) => { var j = new Job(); lock (jobs) jobs.Add(j); return j; };
        svc.Downloads.Changed += () => t.Isl.ActivityChanged();

        t.Hold(0.4);
        ComeUp(t, 1.3);
        t.Click();
        t.Hold(0.6);
        t.ClickOn("tab:downloads", 1.2);
        t.Hold(0.6);
        t.ClickOn("link:field");
        t.Hold(0.35);
        // pasted: the whole link in one go
        foreach (char ch in "https://youtu.be/Qw3rT8kLmZ0") t.Isl.CharIn(ch);
        t.Hold(0.7);
        t.ClickOn("link:go");
        for (int i = 0; i < 200 && jobs.Count == 0; i++) { Thread.Sleep(10); Ui.Drain(); }
        if (jobs.Count == 0) throw new Exception("the download never started");
        var job = jobs[0];
        t.Hold(0.3);
        job.Say("[youtube] Extracting URL: https://youtu.be/Qw3rT8kLmZ0");
        t.Hold(0.4);
        job.Say("ISOLA|title|Coastal Drive at Golden Hour (4K)");
        job.Say("ISOLA|fmt|2160");
        t.Hold(0.3);
        // the video stream, then the audio: about 18 MB a second
        double total = 48_200_000, audio = 3_100_000, speed = 18_400_000;
        for (double got = 0; got < total; got += speed / 10)
        {
            job.Say(FormattableString.Invariant($"ISOLA|dl|{got:0}|{total:0}|NA|{speed + (t.Rnd.NextDouble() - 0.5) * 2e6:0}|{(total - got) / speed:0}|avc1|none"));
            t.Hold(0.1);
        }
        for (double got = 0; got < audio; got += speed / 10)
        {
            job.Say(FormattableString.Invariant($"ISOLA|dl|{got:0}|{audio:0}|NA|{speed:0}|0|none|mp4a"));
            t.Hold(0.1);
        }
        job.Say("ISOLA|pp|started|Merger");
        t.Hold(0.6);
        string file = Path.Combine(outDir, "Coastal Drive at Golden Hour (4K).mp4");
        using (var f = File.Create(file)) f.SetLength((long)(total + audio));
        job.Say("ISOLA|file|" + file);
        job.End(0);
        t.Hold(2.5);
        Leave(t);
        t.Hold(1.0);
    }

    /// <summary>The same open island in each theme, two seconds each (the trailer cuts between them on the beat).</summary>
    static void Themes(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 29);
        Full(t, media, dir);
        LyricsReady(t, 1);
        t.Isl.Showcase("expand:media");
        t.Hold(1.5);
        foreach (var theme in new[] { "aurora", "halo", "tinted", "graphite", "ink", "glass" })
        {
            t.Isl.Cfg.Theme = theme;
            t.Isl.ApplyConfig(t.Isl.Cfg);
            t.Isl.UpdateGlowColors();
            Console.WriteLine($"{theme} from frame {t.Frame}");
            t.Hold(2.0);
        }
    }

    static void Dump(Take t) => Console.WriteLine(string.Join(" ", t.Isl.Ux.LiveZones.Select(z => z.Id).Distinct()));

    public static int Run(string scene, string dir, string media)
    {
        Gfx.Init(false);
        Directory.CreateDirectory(dir);
        switch (scene)
        {
            case "nowplaying": NowPlaying(dir, media); break;
            case "zones": Zones(dir, media); break;
            case "music": Music(dir, media); break;
            case "tabs": Tabs(dir, media, new[] { "system", "home", "weather", "notes", "clipboard" }); break;
            case "home": Home(dir, media); break;
            case "strip": Strip(dir, media); break;
            case "call": Call(dir, media); break;
            case "agent": Agent(dir, media); break;
            case "notes": Notes(dir, media); break;
            case "download": Download(dir, media); break;
            case "themes": Themes(dir, media); break;
            case "palette": Palette(dir, media); break;
            case "shelf": ShelfTab(dir, media); break;
            default: Console.WriteLine("scenes: nowplaying zones music tabs home strip call agent notes download themes palette shelf"); return 1;
        }
        return 0;
    }
}
