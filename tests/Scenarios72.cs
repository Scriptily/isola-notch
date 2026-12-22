using System.Net;
using System.Text.Json.Nodes;
using Isola.App;
using Isola.Native;
using Isola.Services;
using Isola.Shell;

namespace Isola.Tests;

/// <summary>What the read-through before 1.21 turned up in the services.</summary>
public static partial class Scenarios
{
    static string Feed(params string[] events) => "BEGIN:VCALENDAR\n" + string.Join("\n", events.Select(e => "BEGIN:VEVENT\n" + e + "\nEND:VEVENT")) + "\nEND:VCALENDAR";

    [Scenario("calendars: a meeting at a time the clocks skip doesn't lose the rest, the month's last weekday is one day, Friday the 13th, and a picture attached to an event doesn't hold it up")]
    public static void CalendarOddFeeds()
    {
        // New York, March 14, 2027: 2:00 to 3:00 doesn't exist; Egypt's days have begun at 1:00 on the change
        var ny = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        var got = ICal.Parse(Feed("UID:a\nDTSTART:20270310T023000\nRRULE:FREQ=DAILY\nSUMMARY:Backup", "UID:b\nDTSTART:20270315T100000\nSUMMARY:Standup"), new DateTime(2027, 3, 13), new DateTime(2027, 3, 17), ny);
        Eq(4, got.Count(e => e.Title == "Backup"), "every night's, the odd one too");
        Eq(new DateTime(2027, 3, 14, 3, 30, 0), got.Single(e => e.Title == "Backup" && e.Start.Day == 14).Start, "an hour later that night");
        True(got.Any(e => e.Title == "Standup"), "and the rest of the calendar is there");

        List<int> Days(string rule, int year = 2027, int month = 3) => ICal.Parse(Feed("UID:r\nDTSTART:20260101T090000\nRRULE:" + rule + "\nSUMMARY:R"), new DateTime(year, month, 1), new DateTime(year, month, 1).AddMonths(1), TimeZoneInfo.Utc).Select(e => e.Start.Day).ToList();
        Eq("31", string.Join(",", Days("FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1")), "the last weekday of March 2027 only");
        Eq("9", string.Join(",", Days("FREQ=MONTHLY;BYDAY=TU;BYSETPOS=2")), "Outlook's way to say the second Tuesday");
        Eq("25", string.Join(",", Days("FREQ=YEARLY;BYMONTH=11;BYDAY=TH;BYSETPOS=4", month: 11)), "Thanksgiving, once a year");
        Eq("", string.Join(",", Days("FREQ=MONTHLY;BYDAY=FR;BYMONTHDAY=13")), "no Friday the 13th in March 2027");
        Eq("13", string.Join(",", Days("FREQ=MONTHLY;BYDAY=FR;BYMONTHDAY=13", month: 8)), "but there is in August");

        // one it can't read is left out alone
        var odd = ICal.Parse("BEGIN:VCALENDAR\nBEGIN:VTIMEZONE\nTZID:Odd\nBEGIN:STANDARD\nDTSTART:19700101T000000\nTZOFFSETFROM:+xx00\nTZOFFSETTO:+0100\nEND:STANDARD\nEND:VTIMEZONE\nBEGIN:VEVENT\nUID:c\nDTSTART;TZID=Odd:20270315T100000\nSUMMARY:Kept\nEND:VEVENT\nEND:VCALENDAR", new DateTime(2027, 3, 15), new DateTime(2027, 3, 16), TimeZoneInfo.Utc);
        Eq("Kept", odd.Single().Title, "a zone with a broken offset: its events stay");

        // a 3 MB picture in 75-letter lines
        var big = new System.Text.StringBuilder("UID:d\nDTSTART:20270315T100000\nSUMMARY:With a picture\nATTACH;ENCODING=BASE64:");
        for (int i = 0; i < 40000; i++) big.Append("\n ").Append('A', 74);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Eq(1, ICal.Parse(Feed(big.ToString()), new DateTime(2027, 3, 15), new DateTime(2027, 3, 16), TimeZoneInfo.Utc).Count, "read");
        True(sw.Elapsed.TotalSeconds < 3, $"quickly ({sw.Elapsed.TotalSeconds:0.0} s)");
    }

    [Scenario("the calendar's answer comes in on another thread and is shown on the island's; one that failed is asked again in a minute; turned off meanwhile, the answer is dropped")]
    public static void CalendarThreads()
    {
        var (_, _, clock) = NewIsland();
        clock.Wall = new DateTime(2026, 12, 14, 9, 57, 0);
        Ui.Init(0);
        string feed = Feed("UID:m\nDTSTART:20261214T100000\nDTEND:20261214T103000\nSUMMARY:Design sync");
        bool fail = false; int asked = 0; int ui = Environment.CurrentManagedThreadId; var on = new List<int>();
        var cal = new CalendarService { Wall = () => clock.Wall, Links = new() { "https://calendar.example.com/a.ics" }, Fetch = async _ => { asked++; await Task.Delay(20).ConfigureAwait(false); return fail ? throw new HttpRequestException("no network") : feed; } };
        cal.Due += (_, _) => on.Add(Environment.CurrentManagedThreadId);
        cal.Changed += () => on.Add(Environment.CurrentManagedThreadId);
        fail = true; cal.Start();
        Until(() => { Ui.Drain(); return !cal.Loading; }, "the first try fails");
        Eq(0, cal.Events.Count, "signed in before the Wi-Fi was up: nothing yet");
        fail = false; clock.Now += 61; Ui.RunTimers();
        Until(() => { Ui.Drain(); return cal.Events.Count == 1; }, "asked again a minute later, not ten");
        Eq(2, asked, "twice in all");
        True(on.Count > 0 && on.All(t => t == ui), "every change and notice on the island's own thread");
        _ = cal.Refresh(); cal.Stop();
        Thread.Sleep(80); Ui.Drain();
        Eq(0, cal.Events.Count, "turned off while it was asking: stays empty");
        False(cal.Loading, "and isn't left loading");
    }

    [Scenario("an app with several streams (a call and its sounds) mutes and moves as one, and shows the volume of the one playing; muting the output in use there is the island's own mute too")]
    public static void MixerMovesEveryStream()
    {
        var a = new FakeVolume { V = 1 }; var b = new FakeVolume { V = 0.4f };
        var apps = new Dictionary<string, AppSession>();
        AudioService.Join(apps, new AppSession { Key = "talk", Name = "Talk", Volume = 1, Active = false, Vols = { a } });
        AudioService.Join(apps, new AppSession { Key = "talk", Name = "Talk", Volume = 0.4f, Active = true, Vols = { b } });
        var app = apps.Values.Single();
        True(app.Active && app.Volume == 0.4f, "the one playing is the one shown");
        var au = new AudioService();
        au.ToggleAppMute(app);
        True(a.M && b.M, "both muted");
        au.SetAppVolume(app, 0.6f);
        Eq((0.6f, 0.6f), (a.V, b.V), "both moved");
        a.Gone = true; au.ToggleAppMute(app);
        False(b.M, "one that has ended doesn't stop the other");
        var o = new OutputDevice { Id = "o", Default = true };
        au.ToggleDeviceMute(o);
        True(au.Muted, "the output in use, muted in the Sound tab");
    }
    sealed class FakeVolume : ISimpleAudioVolume
    {
        public float V; public bool M, Gone;
        public int SetMasterVolume(float v, in Guid ctx) { if (Gone) throw new InvalidOperationException(); V = v; return 0; }
        public int GetMasterVolume(out float v) { v = V; return 0; }
        public int SetMute(bool mute, in Guid ctx) { if (Gone) throw new InvalidOperationException(); M = mute; return 0; }
        public int GetMute(out bool mute) { mute = M; return 0; }
    }

    [Scenario("two mirrored screens that give no name of their own don't stop Isola from starting")]
    public static void MirroredNamelessScreens()
    {
        var clock = new FakeClock(); Ui.Reset(); Ui.Clock = clock;
        var fake = new FakeDisplays(); fake.Laptop();
        for (int i = 0; i < 2; i++) fake.Paths.Add(new DisplayPath(@"\\.\DISPLAY2", "", "", Win32.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_HDMI, 1920, 1080, 60));
        var w = new DisplayWatcher(fake);
        w.Refresh("start"); w.Refresh("change"); clock.Now += 5; Ui.RunTimers();
        True(w.Laptop != null, "started, on the laptop's screen");
    }

    [Scenario("a paired device whose first record goes (its second way of pairing dropped) stays listed by the other, unpaired it leaves; earphones aren't a phone")]
    public static void BluetoothRecordsGo()
    {
        var clock = new FakeClock(); Ui.Reset(); Ui.Clock = clock;
        var bt = new BluetoothService(clock);
        bt.TestAdd("classic", "Studio Buds", true, true, "c1"); bt.TestAdd("le", "Studio Buds", false, true, "c1");
        bt.Gone("le");
        True(bt.Devices.Single().Connected, "the other record going changes nothing");
        bt.TestAdd("le", "Studio Buds", false, true, "c1"); bt.Gone("classic");
        Eq(1, bt.Devices.Count, "still paired, over the other");
        False(bt.Devices.Single().Connected, "and not connected: that was the one that's gone");
        bt.Gone("le");
        Eq(0, bt.Devices.Count, "unpaired");
        foreach (var (name, kind) in new[] { ("Sony Earphones", "headphones"), ("Logi Headset", "headphones"), ("Jabra Speakerphone", "speaker"), ("USB Microphone", "device"), ("Ana's iPhone", "phone"), ("Pixel 9", "phone") })
            Eq(kind, BluetoothService.Classify(name), name);
    }

    [Scenario("a thermal zone that never moves (the same 28 degrees on many desktops) isn't shown as the processor's temperature; one that's measured is")]
    public static void StuckThermalZone()
    {
        var heat = new ThermalZones();
        for (int i = 0; i < 5; i++) True(double.IsNaN(heat.Hottest(new[] { ("TZ00", 27.85) })), "stuck: nothing to show");
        heat.Hottest(new[] { ("TZ00", 27.85), ("TZ01", 51.0) });
        Near(52.4, heat.Hottest(new[] { ("TZ00", 27.85), ("TZ01", 52.4) }), 0.01, "the one that moves");
        Near(51.0, heat.Hottest(new[] { ("TZ00", 27.85), ("TZ01", 51.0) }), 0.01, "back where it began: still measured");
        True(double.IsNaN(heat.Hottest(new[] { ("TZ01", 200.0) })), "nonsense: nothing");
    }

    [Scenario("an agent's hook with a long prompt, answer or file still reaches the island, cut short, in its own letters; someone's settings keep their letters and the link they're kept behind")]
    public static void AgentLongMessages()
    {
        string pipe = "Isola-agents-test-" + Guid.NewGuid().ToString("N")[..8]; AgentChannel.NameForTests = pipe;
        string dir = Path.Combine(Path.GetTempPath(), "isola-agentlong-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(dir);
        try
        {
            var (_, _, _) = NewIsland();
            var got = new List<AgentEvent>();
            using var ch = new AgentChannel((e, answer) => { got.Add(e); answer("allow"); }); ch.Start();
            string Hook(JsonObject h) { var o = new StringWriter(); var t = Task.Run(() => AgentChannel.Hook(new[] { "agent", "claude" }, new StringReader(h.ToJsonString()), o)); Until(() => { Ui.Drain(); return t.IsCompleted; }, "the hook ends"); return o.ToString(); }
            Hook(new JsonObject { ["hook_event_name"] = "UserPromptSubmit", ["session_id"] = "s", ["cwd"] = @"C:\Work\site", ["prompt"] = new string('é', 100_000) });
            Hook(new JsonObject { ["hook_event_name"] = "Stop", ["session_id"] = "s", ["cwd"] = @"C:\Work\site", ["last_assistant_message"] = "Déjà vu: " + new string('é', 90_000) });
            string said = Hook(new JsonObject { ["hook_event_name"] = "PermissionRequest", ["session_id"] = "s", ["cwd"] = @"C:\Work\site", ["tool_name"] = "Write", ["tool_input"] = new JsonObject { ["file_path"] = @"C:\Work\site\page.html", ["content"] = new string('x', 300_000) } });
            Eq("working,done,permission", string.Join(",", got.Select(e => e.Kind)), "all three came");
            True(got[1].Message.StartsWith("Déjà vu: é"), "in its own letters");
            Eq("page.html", got[2].Detail, "and which file");
            True(said.Contains("\"allow\""), "the answer went back");

            var claude = AgentSetup.Get("claude") with { File = Path.Combine(dir, "settings.json") };
            File.WriteAllText(claude.File, "{\"env\":{\"GREETING\":\"it's <b>déjà</b> & done\"}}");
            True(AgentSetup.Connect(claude, @"C:\Apps\Isola\Isola.exe"), "connected");
            True(File.ReadAllText(claude.File).Contains("it's <b>déjà</b> & done"), "written as it was, not in \\u codes");
        }
        finally { AgentChannel.NameForTests = null; try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("Home Assistant's address as people type it: without http://, or a page copied from the browser")]
    public static void HomeAssistantAddress()
    {
        foreach (var (typed, used) in new[] {
            ("homeassistant.local:8123", "http://homeassistant.local:8123"), ("192.168.1.20:8123", "http://192.168.1.20:8123"),
            ("home.example.com", "https://home.example.com"), (" https://home.example.com/lovelace/0?x=1 ", "https://home.example.com"),
            ("http://homeassistant.local:8123/", "http://homeassistant.local:8123"), ("", "") })
            Eq(used, HomeAssistant.CleanUrl(typed), $"'{typed}'");
    }

    [Scenario("reminders read dates as Windows writes them, and February 29 as the next one there is; lyrics match \"&\" with \"and\", and accents")]
    public static void ReminderAndLyricDetails()
    {
        bool was = Dates.DayFirst;
        try
        {
            var now = new DateTime(2026, 11, 14, 15, 0, 0);
            Dates.DayFirst = true;
            Eq(new DateTime(2026, 12, 5, 9, 0, 0), Reminders.Parse("call the bank on 5/12", now)?.Due, "5 December in most of the world");
            Eq(new DateTime(2028, 2, 29, 17, 0, 0), Reminders.Parse("leap party feb 29 at 5pm", now)?.Due, "the next February 29");
        }
        finally { Dates.DayFirst = was; }
        var song = new MediaInfo { Title = "Salt & Light", Artist = "Zoé", Duration = 200 };
        True(LyricsService.SameSong(song, "Salt and Light", "Zoé", 200), "& is and");
        True(LyricsService.SameSong(song, "Salt & Light", "Zoe", 200), "with or without its accent");
        True(LyricsService.SameSong(song, "Salt & Light", "Zoe\u0301", 200), "however the accent is written");
        False(LyricsService.SameSong(song, "Salt Light", "Zoé", 200), "another title isn't it");
    }

    [Scenario("the launcher finds names whatever their accents, typed with or without them")]
    public static void SearchWithoutAccents()
    {
        SearchResult F(string n) => new() { Name = n, Folder = @"C:\Docs", Modified = DateTime.Now };
        var files = new[] { F("Résumé 2026.docx"), F("Übersicht.xlsx"), F("Smørrebrød.txt"), F("Plain.txt"), F("がく.txt") };
        string First(string q) => LocalIndex.Match(Array.Empty<SearchResult>(), files, q, 5).FirstOrDefault()?.Name;
        Eq("Résumé 2026.docx", First("resume"), "plain letters find the accented name");
        Eq("Résumé 2026.docx", First("résu"), "and so does the accent");
        Eq("Übersicht.xlsx", First("ubersicht"), "a capital's too");
        Eq("Smørrebrød.txt", First("smorrebrod"), "letters no accent comes off of");
        Eq("Plain.txt", First("pláin"), "typed with one the name hasn't");
        Eq(null, First("かく"), "in Japanese the mark makes another letter: left alone");
        True(Isola.Island.Launcher.Match("Pokémon", "pokemon") >= 60, "a game, a pinned app");
    }

    [Scenario("a paused recording whose pieces won't join keeps every one of them, not the first alone")]
    public static void RecordingPiecesKept()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-pieces-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(dir);
        try
        {
            var parts = new List<string>();
            for (int i = 0; i < 3; i++) { string f = Path.Combine(dir, $"p{i}.mkv"); File.WriteAllText(f, "piece " + i); parts.Add(f); }
            Eq(2, ScreenRecorder.KeepBeside(parts, Path.Combine(dir, "Recording.mp4")), "two kept beside the first");
            Eq(1, parts.Count, "which is still the one being finished");
            Eq("piece 2", File.ReadAllText(Path.Combine(dir, "Recording.part3.mkv")), "each under its number");
        }
        finally { Directory.Delete(dir, true); }
    }

    sealed class SlowWeather : HttpMessageHandler
    {
        public readonly List<string> Asked = new();
        public readonly SemaphoreSlim Go = new(0);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            string u = r.RequestUri!.ToString();
            lock (Asked) Asked.Add(u);
            await Go.WaitAsync(ct);
            bool warm = u.Contains("latitude=30");
            return new(System.Net.HttpStatusCode.OK) { Content = new StringContent($$$"""{"utc_offset_seconds":0,"current":{"temperature_2m":{{{(warm ? 31 : 4)}}},"weather_code":0,"is_day":1}}""") };
        }
    }

    [Scenario("the weather of a city elsewhere starts at that city's hour and day; choosing another city while it's asked for shows the new one")]
    public static void WeatherElsewhere()
    {
        // 22:10 here on the 19th (UTC+0); already 07:10 on the 20th there
        var utc = new DateTime(2026, 11, 19, 22, 10, 0, DateTimeKind.Utc);
        var start = new DateTime(2026, 11, 20);
        string times = string.Join(",", Enumerable.Range(0, 48).Select(h => $"\"{start.AddHours(h):yyyy-MM-ddTHH:mm}\""));
        string nums = string.Join(",", Enumerable.Range(0, 48)), days = string.Join(",", Enumerable.Range(0, 7).Select(d => $"\"{start.AddDays(d):yyyy-MM-dd}\""));
        var j = System.Text.Json.Nodes.JsonNode.Parse($$$"""
            {"utc_offset_seconds":32400,"current":{"temperature_2m":7,"weather_code":0,"is_day":1},
             "hourly":{"time":[{{{times}}}],"temperature_2m":[{{{nums}}}]},"daily":{"time":[{{{days}}}],"temperature_2m_max":[1,2,3,4,5,6,7]}}
            """);
        var w = WeatherService.ParseOpenMeteo(j, "Far away", false, false, new DateTime(2026, 11, 19, 22, 10, 0), utc);
        Eq("7am", w.Hourly[0].Label, "its own hour");
        Eq("Today", w.Daily[0].Label, "its own day");
        Eq("Sat", w.Daily[1].Label, "tomorrow there");

        var cfg = new Config { Weather = true, WeatherSource = "openmeteo", Latitude = 60, Longitude = 10, City = "" };
        var web = new SlowWeather();
        var ws = new WeatherService(new FakeClock(), null, web) { Cfg = () => cfg };
        _ = ws.RefreshAsync();
        Until(() => web.Asked.Count == 1, "the first city asked for");
        cfg.Latitude = 30;
        web.Go.Release(2);
        Until(() => ws.Now != null, "an answer");
        Eq(31.0, ws.Now.Temp, "the city chosen last, not the one asked for first");
        Eq(2, web.Asked.Count, "asked again for it");
    }

    [Scenario("a phone call is one in any language Windows speaks: known by its mark, its buttons by their arguments or colors")]
    public static void CallsInAnyLanguage()
    {
        NotificationItem From(string xml, params string[] lines)
        {
            var it = new NotificationItem { App = "Phone Link", AppId = PhoneLink.Package + "!App", Toast = ToastActions.Parse(xml) };
            NotificationFeed.Shape(it, lines.ToList(), null);
            return it;
        }
        string xml = "<toast scenario='incomingCall'><visual/><actions><action content='Ablehnen' arguments='action=declineCall&amp;id=1'/><action content='Annehmen' arguments='action=acceptCall&amp;id=1'/></actions></toast>";
        var call = From(xml, "Sam", "Eingehender Anruf");
        Eq("Sam", NotificationFeed.CallerOf(call), "a call, and who from");
        Eq("Annehmen", PhoneLink.CallButton(call.Toast, true), "answers");
        Eq("Ablehnen", PhoneLink.CallButton(call.Toast, false), "declines");
        var colors = ToastActions.Parse("<toast scenario='incomingCall'><visual/><actions><action content='A' arguments='1' hint-buttonStyle='Critical'/><action content='B' arguments='2' hint-buttonStyle='Success'/></actions></toast>");
        Eq("B", PhoneLink.CallButton(colors, true), "green answers");
        Eq("A", PhoneLink.CallButton(colors, false), "red declines");
        Eq(null, PhoneLink.CallButton(ToastActions.Parse("<toast><visual/><actions><action content='Ja' arguments='1'/></actions></toast>"), true), "not known: nothing is guessed");
        Eq(null, NotificationFeed.CallerOf(From("<toast><visual/></toast>", "Sam", "Bis später")), "a message isn't a call");
    }

    sealed class QuietStream : MemoryStream
    {
        public override async Task<int> ReadAsync(byte[] b, int o, int n, CancellationToken ct) { await Task.Delay(-1, ct); return 0; }
        public override async ValueTask<int> ReadAsync(Memory<byte> b, CancellationToken ct = default) { await Task.Delay(-1, ct); return 0; }
    }

    [Scenario("a download of the tools or of an update that goes quiet halfway gives up, instead of holding everything for good")]
    public static void QuietDownloadGivesUp()
    {
        var was = DownloadTools.Quiet;
        try
        {
            DownloadTools.Quiet = TimeSpan.FromMilliseconds(150);
            var t = DownloadTools.Read(new QuietStream(), new byte[16]);
            True(Task.WhenAny(t, Task.Delay(5000)).Result == t, "it ends");
            True(t.Exception?.InnerException is IOException, "as a connection that failed");
        }
        finally { DownloadTools.Quiet = was; }
    }

    [Scenario("the sign-in task is known for its own even where schtasks garbles the folder's accents, so it isn't registered again at every start")]
    public static void AutostartAccentedFolder()
    {
        const string exe = @"C:\Users\Zoé Müller\AppData\Local\Programs\Isola\Isola.exe";
        foreach (var said in new[] { exe, exe.Replace("é", "\u201a").Replace("ü", "\u0081"), exe.Replace("é", "?").Replace("ü", "?"), exe.Replace("é", "\ufffd").Replace("ü", "\ufffd") })
        {
            int registered = 0;
            Isola.Shared.Autostart.Ensure(exe, null, () => said, _ => { registered++; return true; }, () => null, _ => { });
            Eq(0, registered, "said as " + said);
        }
        int other = 0;
        // as schtasks printed them on Windows 11
        const string far = @"C:\qa\Zoé Łukasz 東京\Isola.exe";
        True(Isola.Shared.Autostart.SamePath(@"C:\qa\Zoé Lukasz ??\Isola.exe", far), "a letter without its stroke, and signs it can't write");
        False(Isola.Shared.Autostart.SamePath(@"C:\qa\Zoé Lukasz ??\Old\Isola.exe", far), "not a folder deeper");
        False(Isola.Shared.Autostart.SamePath(@"C:\qa\Zoé Marek ??\Isola.exe", far), "nor someone else's");
        Isola.Shared.Autostart.Ensure(exe, null, () => @"C:\Users\Zoé Müller\Desktop\Isola.exe", _ => { other++; return true; }, () => null, _ => { });
        Eq(1, other, "another program's place is");
    }
}
