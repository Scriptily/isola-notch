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

    // each starts already where its first beat should find it (its tab open, the pointer near), so a cut never opens
    // on another tab sliding away

    /// <summary>The tab open and settled, the pointer resting on the island at a point of it (0 to 1 across and down), and then it rolls.</summary>
    static void On(Take t, string tab, float atX = 0.6f, float atY = 0.7f)
    {
        if (tab != null) t.Isl.Showcase("expand:" + tab);
        t.Hold(1.2);
        var s = t.Isl.Shape;
        t.X = s.X + WinX + s.W * atX; t.Y = s.Y + s.H * atY;
        t.Hold(0.6);
    }

    /// <summary>The pointer resting a short way off a control, where a hand would wait to press it.</summary>
    static void Near(Take t, string id, float dx = 60, float dy = 46)
    {
        t.Hold(0.4);
        t.MoveTo(id);
        t.Move(t.X + dx, t.Y + dy);
        t.Hold(0.5);
    }

    /// <summary>The scene to its last beat, and a little past it for the cut.</summary>
    static void Wrap(Take t) { t.Until(t.Cut.To); t.Hold(0.25); }

    /// <summary>The song at rest; the pointer comes up and opens it on the drop; lyrics; Next.</summary>
    static void Music(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 3, "music");
        Full(t, media, dir);
        LyricsReady(t, 1);
        t.Isl.Cfg.HoverToExpand = false;   // at rest until the click: the drop is what opens it
        t.Hold(2.0);
        t.Roll();
        double b = t.Cut.From;
        t.Until(b + 0.8);
        var s = t.Isl.Shape;
        t.Move(s.CX + WinX + 24, s.CY + 3, 0.95);
        t.Until(b + 4);   // the drop
        t.Press();
        t.Until(b + 10.2);
        t.ClickOn("next", b + 12, 1);
        LyricsReady(t, 1);
        Wrap(t);
    }

    /// <summary>The same open island in each theme, one a beat, Sea glass last and longest.</summary>
    static void Themes(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 29, "themes");
        Full(t, media, dir);
        LyricsReady(t, 1);
        void Wear(string theme) { t.Isl.Cfg.Theme = theme; t.Isl.ApplyConfig(t.Isl.Cfg); t.Isl.UpdateGlowColors(); }
        Wear("aurora");
        t.Isl.Showcase("expand:media");
        t.Hold(2.0);
        t.Roll();
        int k = 1;
        foreach (var theme in new[] { "halo", "tinted", "graphite", "ink", "glass" }) { t.Until(t.Cut.From + k++); Wear(theme); }
        Wrap(t);
    }

    /// <summary>A game in front: the pill stretches into the strip, the song (well into it) opens under it, and a message comes and goes there while it plays.</summary>
    static void Strip(string dir, string media)
    {
        // every reading, not just the few it starts with
        var cfg = FullLook(); cfg.StripItems = new() { "fps", "cpu", "cputemp", "gpu", "gputemp", "ram", "down", "up", "time" };
        using var t = new Take(dir, cfg, new Hub(), 11, "strip");
        Full(t, media, dir);
        LyricsReady(t, 1);
        var svc = t.Isl.Svc;
        // the frame rate a fast card holds in this game: steady, a few frames of wobble, a dip in a fight
        var rng = new Random(4);
        double fps = 288;
        svc.Perf.FramesNow = () => fps;
        t.OnSecond = () => { fps = Math.Clamp(fps + (292 - fps) * 0.3 + rng.Next(-9, 10), 240, 320); svc.Perf.Apply(perfSrc.Read()); };
        t.X = ScreenW + 100; t.Y = ScreenH / 2;   // the hand is on the game, not near the island
        svc.Media.Next(); svc.Media.Next();   // the song with the most colorful cover: its progress shows on black
        svc.Media.Seek(112);
        t.Isl.GameOnScreen = true;
        t.Hold(4.0);
        t.Roll();
        double b = t.Cut.From;
        t.Until(b + 1);
        t.Isl.SetStrip(true, true, "Counter-Strike 2");
        t.Until(b + 4);
        var a = Alerts.Notification("maya", "Messages", "Maya", "gg! One more after this?", File.ReadAllBytes(Path.Combine(media, "maya.png")), 3);
        a.ImageRound = true;
        t.Isl.Alert(a);
        Wrap(t);
    }

    /// <summary>A message, answered where it lands.</summary>
    static void Reply(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 13, "reply");
        Full(t, media, dir);
        LyricsReady(t, 1);
        t.X = ScreenW / 2 + 150; t.Y = 330;
        t.Hold(2.0);
        t.Roll();
        double b = t.Cut.From;
        t.Hold(0.1);
        var a = Alerts.Notification("sam", "Messages", "Sam", "Dinner at 7? I found that ramen place", File.ReadAllBytes(Path.Combine(media, "sam.png")), 8);
        a.ImageRound = true;
        a.Reply = new ReplySpec { Placeholder = "Type a reply", Send = _ => { } };
        t.Isl.Alert(a);
        t.Until(b + 1.2);
        t.ClickOn("alert:reply:box", b + 3, 1.6);
        t.Hold(0.1);
        t.Type("On my way!");
        t.ClickOn("alert:reply:send", b + 6, 1.5);
        Wrap(t);
    }

    /// <summary>The phone rings on the island; answered there, and then muted there.</summary>
    static void Call(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 13, "call");
        Full(t, null, dir);   // no music: the call is all there is
        t.X = ScreenW / 2 + 190; t.Y = 200;
        t.Hold(2.0);
        t.Roll();
        double b = t.Cut.From;
        t.Isl.Alert(Alerts.Call("alex", "Alex Rivera", null, () => { }, () =>
        {
            t.Isl.Svc.Calls.Showcase("Phone Link", false, t.Clock.Now);
            t.Isl.ActivityChanged();
        }, () => { }));
        t.Until(b + 0.8);
        t.ClickOn("alert:act1", b + 2, 1.5);
        t.Hold(0.12);
        // the call is the pill now: onto it, and its card opens with Mute
        t.Move(ScreenW / 2 + 60, 20, 1.6);
        for (int i = 0; i < 90 && !t.Has("act:call:mute"); i++) t.Step();
        t.Hold(0.1);
        t.ClickOn("act:call:mute", b + 5.5, 1.5);
        t.Until(b + 5.9);
        t.Move(t.X + 90, t.Y, 1.4);   // off the button, so its tooltip stays out of the picture
        Wrap(t);
    }

    /// <summary>yt-dlp, as the downloads tests stand it in: the lines it prints, said on cue.</summary>
    sealed class Job : IJobProcess
    {
        public List<string> Args;
        public event Action<string> Line;
        readonly TaskCompletionSource<int> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<int> Exit => done.Task;
        public void Kill() => done.TrySetResult(-1);
        public void Say(string l) => Line?.Invoke(l);
        public void End(int code) => done.TrySetResult(code);
    }

    /// <summary>The services behind Downloads and Convert, on a folder of the take's own, with the tools' output said on cue.</summary>
    static (Take t, List<Job> jobs, string folder) Tools(string dir, string media, int seed, string scene)
    {
        var cfg = FullLook();
        string tools = Path.Combine(dir, "download-tools"), folder = Path.Combine(dir, "Downloads");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(tools); Directory.CreateDirectory(folder);
        foreach (var tool in DownloadTools.All) File.WriteAllText(Path.Combine(tools, tool.Exe), "x");
        cfg.DownloadTo = "folder"; cfg.DownloadFolder = folder; cfg.AutoUpdate = false;
        var t = new Take(dir, cfg, new Hub(), seed, scene);
        Full(t, media, dir);
        LyricsReady(t, 1);
        var jobs = new List<Job>();
        var svc = t.Isl.Svc;
        if (File.Exists(Path.Combine(dir, "downloads.json"))) File.Delete(Path.Combine(dir, "downloads.json"));
        svc.Tools = new DownloadTools(tools, t.Clock) { Enabled = () => true, AutoUpdate = () => false };
        svc.Downloads = new Downloads(Path.Combine(dir, "downloads.json"), svc.Tools) { Cfg = () => t.Isl.Cfg, Shelf = svc.Shelf };
        svc.Downloads.Run = (exe, args) => { var j = new Job { Args = args?.ToList() }; lock (jobs) jobs.Add(j); return j; };
        svc.Downloads.Changed += () => t.Isl.ActivityChanged();
        return (t, jobs, folder);
    }

    /// <summary>The job the click just started (it starts on another thread, in real time).</summary>
    static Job Started(List<Job> jobs)
    {
        for (int i = 0; i < 300 && jobs.Count == 0; i++) { Thread.Sleep(10); Ui.Drain(); }
        return jobs.Count > 0 ? jobs[0] : throw new Exception("it never started");
    }

    static void Settle() { for (int i = 0; i < 20; i++) { Thread.Sleep(10); Ui.Drain(); } }

    static void Sized(string file, long bytes) { using var f = File.Create(file); f.SetLength(bytes); }

    const string Clip = "Coastal Drive at Golden Hour (4K)";

    /// <summary>A link pasted, downloaded on a fast connection, and done.</summary>
    static void Download(string dir, string media)
    {
        var (t, jobs, folder) = Tools(dir, media, 23, "download");
        using var _ = t;
        On(t, "downloads", 0.5f, 0.75f);
        t.ClickOn("link:field");
        t.Hold(0.5);
        t.Roll();
        double b = t.Cut.From;
        t.Until(b + 0.5);
        foreach (char ch in "https://youtu.be/Qw3rT8kLmZ0") t.Isl.CharIn(ch);   // pasted: the whole link in one go
        t.ClickOn("link:go", b + 2, 1.2);
        var job = Started(jobs);
        job.Say("[youtube] Extracting URL: https://youtu.be/Qw3rT8kLmZ0");
        job.Say("ISOLA|title|" + Clip);
        job.Say("ISOLA|fmt|2160");
        double total = 48_200_000, start = b + 2.2, end = b + 4.3;
        while (t.BeatNow < end)
        {
            double u = Math.Clamp((t.BeatNow - start) / (end - start), 0, 1), got = total * u;
            job.Say(FormattableString.Invariant($"ISOLA|dl|{got:0}|{total:0}|NA|{46_000_000 + (t.Rnd.NextDouble() - 0.5) * 4e6:0}|{Math.Ceiling((1 - u) * 1.2):0}|avc1|none"));
            t.Hold(1 / 30.0);
        }
        string file = Path.Combine(folder, Clip + ".mp4");
        Sized(file, (long)total);
        job.Say("ISOLA|file|" + file);
        job.End(0);
        Settle();
        Wrap(t);
    }

    /// <summary>The same video made smaller: Compress picked, run, and done.</summary>
    static void Convert(string dir, string media)
    {
        var (t, jobs, folder) = Tools(dir, media, 31, "convert");
        using var _ = t;
        string file = Path.Combine(folder, Clip + ".mp4");
        Sized(file, 48_200_000);
        t.Isl.ShowConvert(new[] { file });
        On(t, null, 0.6f, 0.8f);
        Near(t, "conv:go", -90, -30);
        t.Roll();
        double b = t.Cut.From;
        t.ClickOn("conv:go", b + 1.5, 1.5);   // Compress is picked already, as it is for any video
        var job = Started(jobs);
        job.Say("  Duration: 00:02:41.00, start: 0.000000, bitrate: 2395 kb/s");
        double start = b + 1.6, end = b + 3;
        while (t.BeatNow < end)
        {
            job.Say(FormattableString.Invariant($"out_time_us={Math.Clamp((t.BeatNow - start) / (end - start), 0, 1) * 161e6:0}"));
            job.Say("speed=" + "90x");
            t.Hold(1 / 30.0);
        }
        Sized(job.Args[^1], 11_800_000);
        job.End(0);
        Settle();
        Wrap(t);
    }

    /// <summary>Home: the kitchen light on with a tap, then the thermostat up two degrees.</summary>
    static void Home(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 7, "home");
        Full(t, media, dir);
        LyricsReady(t, 1);
        On(t, "home", 0.45f, 0.75f);
        Near(t, "ha:light.kitchen");
        t.Roll();
        double b = t.Cut.From;
        t.ClickOn("ha:light.kitchen", b + 1, 1.8);
        t.ClickOn("ha:climate.thermostat:plus", b + 3, 1.6);
        t.Until(b + 4);
        t.Press();
        Wrap(t);
    }

    /// <summary>A reminder typed as you'd say it, then a to-do, then one ticked off.</summary>
    static void Notes(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 19, "notes");
        Full(t, media, dir);
        LyricsReady(t, 1);
        On(t, "notes", 0.4f, 0.5f);
        t.ClickOn("notes:field");
        t.Move(t.X + 130, t.Y + 2);   // still on the field: resting on a row, its tooltip tells the real time
        t.Hold(0.4);
        t.Roll();
        double b = t.Cut.From;
        t.Until(b + 0.4);
        t.Type("Call Sam at 5", 0.9);
        t.Until(b + 3);
        t.Isl.KeyDown(0x0D, false, false);
        t.Until(b + 3.4);
        t.Type("Buy coffee");
        t.Until(b + 5);
        t.Isl.KeyDown(0x0D, false, false);
        Wrap(t);
    }

    /// <summary>The command palette: a sum typed, then a few more questions, one after another (answers of its own: no apps or files, so a recording never searches the machine it runs on).</summary>
    static void Palette(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 5, "palette");
        Full(t, media, dir);
        t.Isl.Cfg.SearchResults = 2;   // an answer and a web search: the window keeps one height as they change
        t.X = ScreenW + 100; t.Y = ScreenH / 2;   // hands on the keys
        t.Isl.Showcase("search");
        t.Hold(1.5);
        t.Roll();
        double b = t.Cut.From;
        t.Until(b + 0.4);
        t.Type("35% of 180");
        double at = b + 3;
        foreach (var q in new[] { "72 f in c", "#8b5cf6", "timer 10m", "kitchen" })
        {
            t.Until(at);
            t.Isl.KeyDown(0x41, true, false);   // Ctrl+A, and typed over
            foreach (char ch in q[..Math.Min(4, q.Length)]) t.Isl.CharIn(ch);   // a flash through them, not four more lines typed out
            t.Type(q[Math.Min(4, q.Length)..], 0.35);
            at += 1.25;
        }
        Wrap(t);
    }

    /// <summary>
    /// The palette finding files and commands together, a still for the closing grid. The files are made up and put straight into the
    /// index, which would otherwise hold this computer's own; the search, the ranking and the drawing are the app's.
    /// </summary>
    static void Search(string dir, string media)
    {
        var index = new LocalIndex { Roots = Array.Empty<string>(), IncludeApps = false };
        SearchResult File(string folder, string name, int daysAgo) => new() { Name = name, Folder = @"C:\Users\Sam\" + folder, Size = 48_000, Modified = new DateTime(2026, 12, 18).AddDays(-daysAgo) };
        void Put(string field, object value) => typeof(LocalIndex).GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(index, value);
        Put("files", new List<SearchResult> { File(@"Videos\Band", "Recording session.mp4", 1), File(@"Documents\Music", "Record collection.xlsx", 3) });
        Put("builtAt", DateTime.MaxValue.AddDays(-1));   // never stale, so nothing on this computer is walked
        using var t = new Take(dir, FullLook(), new Hub { Search = new FileSearch(index) { HideNote = true } }, 5, "palette");
        Full(t, media, dir);
        t.Isl.Cfg.SearchResults = 4;
        t.X = ScreenW + 100; t.Y = ScreenH / 2;
        t.Isl.Showcase("search");
        t.Hold(1);
        t.Type("record");   // a few commands and some files: most words bring so many commands that the files are further down
        for (int k = 0; k < 40; k++) { t.Hold(0.05); Thread.Sleep(25); Ui.Drain(); }   // the results and their icons arrive from their own threads
        t.Roll();
        t.Hold(0.3);
    }

    /// <summary>The launcher as it opens, with six pinned apps under its box (for the Store's screenshot). Their icons are Windows' own, for the apps installed here.</summary>
    static void Pins(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 5, "palette");
        Full(t, media, dir);
        var menus = new[] { Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu }.Select(f => Path.Combine(Environment.GetFolderPath(f), "Programs")).ToList();
        foreach (var (title, link) in new[] { ("Spotify", "Spotify.lnk"), ("Discord", "Discord.lnk"), ("Chrome", "Google Chrome.lnk"), ("Plex", @"Plex\Plex.lnk") })
            if (menus.Select(m => Path.Combine(m, link)).FirstOrDefault(File.Exists) is { } lnk) PinnedApps.Toggle(t.Isl.Cfg, title, lnk);
        PinnedApps.Toggle(t.Isl.Cfg, "Store", @"shell:AppsFolder\Microsoft.WindowsStore_8wekyb3d8bbwe!App");
        PinnedApps.Toggle(t.Isl.Cfg, "Settings", @"shell:AppsFolder\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel");
        t.X = ScreenW + 100; t.Y = ScreenH / 2;
        t.Isl.Showcase("search");
        for (int k = 0; k < 40; k++) { t.Hold(0.05); Thread.Sleep(25); Ui.Drain(); }   // the icons arrive from their own thread
        t.Roll();
        t.Hold(1);
    }

    /// <summary>System, the Shelf and the clipboard, one after another on the beat: the island is open on the first, so each tab slides in from the one before.</summary>
    static void Tabs(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 5, "tabs");
        Full(t, media, dir);
        LyricsReady(t, 1);
        On(t, "system", 0.45f, 0.35f);
        Near(t, "tab:shelf", 30, 60);
        t.Roll();
        double b = t.Cut.From;
        t.Until(b + 0.9);
        t.ClickOn("tab:shelf", b + 2, 1.2);
        t.Until(b + 2.9);
        t.ClickOn("tab:clipboard", b + 4, 1.2);
        Wrap(t);
    }

    /// <summary>The teleprompter a few lines into a script: a still for the closing grid.</summary>
    static void Prompter(string dir, string media)
    {
        using var t = new Take(dir, FullLook(), new Hub(), 23, "tabs");
        Full(t, media, dir);
        t.X = ScreenW + 100; t.Y = ScreenH / 2;
        t.Hold(0.5);
        t.Isl.P.Dashboard.StartPrompter("Hi everyone, and thanks for joining.\nToday I'm showing you the app\nwe've been building since spring.\nIt's quick, it stays out of your way,\nand it's ready for you to try.\nLet's start with the first screen\nand take it from there.");
        t.Hold(6.5);
        t.Roll();
        t.Hold(0.3);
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
            case "themes": Themes(dir, media); break;
            case "strip": Strip(dir, media); break;
            case "reply": Reply(dir, media); break;
            case "call": Call(dir, media); break;
            case "download": Download(dir, media); break;
            case "convert": Convert(dir, media); break;
            case "home": Home(dir, media); break;
            case "notes": Notes(dir, media); break;
            case "palette": Palette(dir, media); break;
            case "search": Search(dir, media); break;
            case "pins": Pins(dir, media); break;
            case "tabs": Tabs(dir, media); break;
            case "prompter": Prompter(dir, media); break;
            default: Console.WriteLine("scenes: nowplaying zones music themes strip reply call download convert home notes palette search pins tabs prompter"); return 1;
        }
        return 0;
    }
}
