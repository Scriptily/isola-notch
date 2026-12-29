using System.Net;
using System.Text.Json.Nodes;
using Isola.App;
using Isola.Native;
using Isola.Services;

namespace Isola.Tests;

/// <summary>Crash reports: what counts as a crash, what a report holds, and how it's sent.</summary>
public static partial class Scenarios
{
    static readonly DateTime Noon = new(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc);
    const string DefenderLog = "Microsoft-Windows-Windows Defender/Operational";

    static string AppError(int pid, string module = "graphics.dll", string code = "c0000005", string offset = "0000000000001a2b", string app = "Isola.exe") =>
        "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='Application Error'/><EventID>1000</EventID><TimeCreated SystemTime='2026-11-17T12:30:00.1234567Z'/></System><EventData>"
        + string.Concat(new[] { app, "1.24.0.0", "6733a1b2", module, "32.0.1.2", "6733a1b2", code, offset, pid.ToString("x"), "01db", @"C:\Users\Jordan\Isola.exe", @"C:\x\" + module }.Select(v => $"<Data>{v}</Data>")) + "</EventData></Event>";
    static string DefenderEvent(string path, string threat = "Trojan:Win32/Example.A!ml") =>
        $"<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='Microsoft-Windows-Windows Defender'/><EventID>1117</EventID><TimeCreated SystemTime='2026-11-17T12:30:00Z'/></System><EventData><Data Name='Threat Name'>{threat}</Data><Data Name='Path'>{path}</Data><Data Name='Action Name'>Quarantine</Data><Data Name='Security intelligence Version'>AV: 1.421.5.0</Data></EventData></Event>";

    /// <summary>A run that began at noon in a folder of its own, ended by whatever <paramref name="end"/> does, and what the next start makes of it.</summary>
    static (Crashes.Found found, Crashes.Left left, List<string> asked) AfterRun(Action<string> end, string windows = null, string defender = null)
    {
        string dir = Directory.CreateTempSubdirectory("isola-crash-").FullName;
        try
        {
            True(Crashes.Begin(dir, "1.24", Noon) == null, "nothing before the first run");
            end(dir);
            var left = Crashes.Begin(dir, "1.25", Noon.AddHours(1));
            var asked = new List<string>();
            var c = new Crashes(Path.Combine(dir, "crashes.json"), new CrashHub())
            {
                Exe = @"C:\Users\Jordan\AppData\Local\Programs\Isola\Isola.exe",
                Events = (log, _) => { asked.Add(log); return (log == "Application" ? windows : defender) is { } x ? new[] { x } : Array.Empty<string>(); },
            };
            return (left == null ? null : c.Judge(left), left, asked);
        }
        finally { Directory.Delete(dir, true); }
    }
    static int Me => Environment.ProcessId;

    [Scenario("what counts as a crash: an error of Isola's, one in a driver, a hang Windows closed and an antivirus are; a quit, Task Manager, setup, sign-out and a power cut aren't")]
    public static void WhatCountsAsACrash()
    {
        var at = Noon.AddMinutes(30);
        var quit = AfterRun(Crashes.End, AppError(Me), DefenderEvent(@"file:_C:\x\Isola.exe"));
        True(quit.left == null && quit.asked.Count == 0, "a quit leaves nothing, and Windows' logs aren't looked at");
        foreach (var (code, how) in new[] { (1u, "Task Manager"), (0xFFFFFFFFu, "setup"), (0xC000013Au, "Ctrl+C"), (0xC000026Bu, "sign-out") })
        {
            var r = AfterRun(d => Crashes.Saw(d, Me, code, at));
            True(r.left != null && r.found == null, how + " isn't a crash");
            False(r.asked.Contains("Application"), how + ": the exit code says enough, whatever else crashed");
        }
        Eq(null, AfterRun(_ => { }).found, "a power cut, or killed with its watcher: nobody knows, so nothing");
        Eq(null, AfterRun(_ => { }, AppError(Me + 4)).found, "another run's crash isn't this one's");

        var own = AfterRun(d => { try { throw new InvalidOperationException("boom", new KeyNotFoundException("gone")); } catch (Exception ex) { Crashes.Note(d, ex, at); } Crashes.Saw(d, Me, 0xE0434352, at); });
        Eq("crash|KeyNotFoundException", own.found.Kind + "|" + own.found.What, "Isola's own error, by what caused it");
        True(own.found.Place.StartsWith("Isola.Tests.Scenarios.WhatCountsAsACrash", StringComparison.Ordinal) && own.found.Detail.Contains("boom") && own.found.Detail.Contains("gone"), "with where it was and all of it: " + own.found.Place);
        Eq(TimeSpan.FromMinutes(30), own.left.Ran(own.found.At).Value, "and how long it had run"); Eq("1.24", own.left.Version, "in the version that crashed, not the one that says so");
        Eq(0, own.asked.Count, "no need of Windows' logs");

        var driver = AfterRun(d => Crashes.Saw(d, Me, 0xC0000005, at), AppError(Me)).found;
        Eq("Access violation (0xC0000005)|graphics.dll", driver.What + "|" + driver.Place, "in a driver: which one"); True(driver.Detail.Contains("v32.0.1.2") && driver.Detail.Contains("0x1A2B"), "its version and where in it: " + driver.Detail);
        Eq("Isola.exe+0x1A2B (1.24)", AfterRun(d => Crashes.Saw(d, Me, 0xC0000409, at), AppError(Me, "Isola.exe", "c0000409")).found.Place, "in Isola itself: the spot in that version");
        const string died = "Process terminated. Access Violation: Attempted to read or write protected memory.\r\n   at System.RuntimeExceptionHelpers.FailFast(String, Exception) + 0x137\r\n   at System.Runtime.EH.GetClasslibException(ExceptionIDs, IntPtr) + 0x34\r\n   at System.SpanHelpers.Memmove(Byte&, Byte&) + 0x2\r\n";
        var said = AfterRun(d => { File.WriteAllText(Path.Combine(d, "stderr.txt"), died + "   at Isola.Island.Dashboard.<Draw>b__3() + 0xfa\r\n"); Crashes.Saw(d, Me, 0xC0000409, at); }, AppError(Me, "Isola.exe", "c0000409")).found;
        Eq("Access violation (0xC0000005)|Isola.Island.Dashboard.Draw", said.What + "|" + said.Place, ".NET stops the program itself, always at the same spot: what it says as it does tells where it really was"); True(said.Detail.Contains("Memmove"), "with the whole way there");
        Eq("System.SpanHelpers.Memmove", AfterRun(d => { File.WriteAllText(Path.Combine(d, "stderr.txt"), died); Crashes.Saw(d, Me, 0xC0000409, at); }, AppError(Me, "Isola.exe", "c0000409")).found.Place, "none of Isola's: the nearest, past .NET's own way down");
        Eq("Isola.exe+0x1A2B (1.24)", AfterRun(d => { File.WriteAllText(Path.Combine(d, "stderr.txt"), "\r\nProcess is terminating due to StackOverflowException.\r\n"); Crashes.Saw(d, Me, 0xC00000FD, at); }, AppError(Me, "Isola.exe", "c00000fd")).found.Place, "nothing said about where: Windows' spot stays");
        Eq(null, AfterRun(d => { File.WriteAllText(Path.Combine(d, "stderr.txt"), died); Crashes.Saw(d, Me, 1, at); }).found, "ended in Task Manager, whatever was printed");
        nint console = Win32.GetStdHandle(Win32.STD_ERROR_HANDLE);
        var heard = AfterRun(d =>
        {
            Crashes.Listen(d);
            try { using var f = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(Win32.GetStdHandle(Win32.STD_ERROR_HANDLE), false), FileAccess.Write, 0); f.Write("   at Isola.App.App.Run() + 0x1"u8); }
            finally { Win32.SetStdHandle(Win32.STD_ERROR_HANDLE, console); }
            Crashes.Saw(d, Me, 0xC0000409, at);
        });
        Eq("Isola.App.App.Run", heard.found.Place, "what's printed is kept for the next start");
        Eq("Fail-fast (0xC0000409)", AfterRun(d => Crashes.Saw(d, Me, 0xC0000409, at)).found.What, "still a crash when Windows wrote nothing");
        Eq("graphics.dll", AfterRun(_ => { }, AppError(Me)).found.Place, "in the first seconds, before the watcher: Windows' log has it");
        Eq("hang", AfterRun(d => Crashes.Saw(d, Me, 0xCFFFFFFF, at)).found.Kind, "stopped responding");
        Eq("graphics.dll", AfterRun(_ => { }, AppError(Me).Replace($"<Data>{Me:x}</Data>", $"<Data Name='ProcessId'>0x{Me:x}</Data>")).found.Place, "however this Windows writes the process");
    }

    [Scenario("an antivirus stopping Isola is told by its exit code or Defender's log, and only when it's about Isola; Defender's log is looked at only after a run that ended without a word")]
    public static void AntivirusBlocksAreFound()
    {
        var at = Noon.AddMinutes(30);
        var b = AfterRun(d => Crashes.Saw(d, Me, 0xC0000906, at), null, DefenderEvent(@"file:_C:\Users\Jordan\AppData\Local\Programs\Isola\Isola.exe; process:_pid:77,ProcessStart:1")).found;
        Eq("blocked|Trojan:Win32/Example.A!ml|Isola.exe", $"{b.Kind}|{b.What}|{b.Place}", "the threat and the file"); True(b.Detail.Contains("Quarantine") && b.Detail.Contains("v1.421.5.0") && !b.Detail.Contains("Jordan"), "what it did and with which signatures: " + b.Detail);
        Eq("Stopped by an antivirus", AfterRun(d => Crashes.Saw(d, Me, 0xC0000907, at)).found.What, "another antivirus: only the exit code");
        Eq("IsolaSetup.exe", AfterRun(_ => { }, null, DefenderEvent(@"file:_C:\Users\Jordan\Downloads\IsolaSetup-1.24.exe")).found.Place, "the setup, whatever its version");
        Eq("IsolaSetup.exe", AfterRun(_ => { }, null, DefenderEvent(@"file:_C:\Users\Jordan\Downloads\IsolaSetup (1).exe")).found.Place, "or a second copy");
        Eq("Isola.exe", AfterRun(_ => { }, null, DefenderEvent($"process:_pid:{Me},ProcessStart:133")).found.Place, "by its process alone");
        Eq(null, AfterRun(_ => { }, null, DefenderEvent(@"file:_C:\Users\Jordan\Downloads\keygen.exe")).found, "someone else's threat is none of Isola's business");
        Eq(null, AfterRun(_ => { }, null, DefenderEvent(@"file:_C:\Users\Jordan\Isola notes\other.exe")).found, "nor one in a folder with the name");
        Eq(0, EventLogs.Read("No such log/Here", "*").Count, "a log that isn't there: nothing, not an error");
        foreach (var x in EventLogs.Read("Application", "*[System[Level<=4]]", 2)) True(x.StartsWith("<Event ", StringComparison.Ordinal) && x.EndsWith("</Event>", StringComparison.Ordinal), "the real log reads as XML");
    }

    [Scenario("where a crash was reads the same in every build: no arguments, offsets or compiler's numbers")]
    public static void CrashPlaces()
    {
        Eq("Isola.Island.Dashboard.Draw", Crashes.Method("Isola.Island.Dashboard.Draw(Canvas, Box) + 0x1f2"), "a method");
        Eq("Isola.App.App.Run", Crashes.Method("Isola.App.App.<>c__DisplayClass12_0.<Run>b__3() + 0x2d"), "a lambda is where it's written");
        Eq("Isola.App.App.Run", Crashes.Method("Isola.App.App.<>c.<Run>b__41_7(Object)"), "one without a capture");
        Eq("Isola.Services.Updater.CheckAsync", Crashes.Method("Isola.Services.Updater.<CheckAsync>d__31.MoveNext() + 0x88"), "an async method");
        Eq("Isola.App.App.Run.Tell", Crashes.Method("Isola.App.App.<Run>g__Tell|80_2(String)"), "a local function");
    }

    /// <summary>The hub's crash intake, as the reports meet it.</summary>
    sealed class CrashHub : HttpMessageHandler
    {
        public HttpStatusCode Code = HttpStatusCode.Created; public string User; public string Instead; public bool Offline;
        public readonly List<JsonNode> Bodies = new(); public int Asks;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Asks++;
            if (Offline) throw new HttpRequestException("offline");
            if (Instead != null) return new(Code) { Content = new StringContent(Instead) };
            var b = JsonNode.Parse(await r.Content!.ReadAsStringAsync(ct)); Bodies.Add(b);
            return new(Code) { Content = new StringContent(new JsonObject { ["ok"] = true, ["user"] = User ?? (string)b["user"] }.ToJsonString()) };
        }
    }
    const string CrashUrl = "https://hub.example/crashes";
    static Crashes.Left Crashed(string what = "NullReferenceException", string detail = null, string version = "1.24") =>
        new(Noon, Me, version, 0xE0434352, Noon.AddSeconds(95), new("crash", what, "Isola.Island.Dashboard.Draw", detail, Noon.AddSeconds(95)));

    [Scenario("a crash report holds the error, the log of the run that crashed, the computer's specs and the same ID as feedback, and nothing personal: no names, folders, files, addresses or quoted text")]
    public static void CrashReportHoldsNothingPersonal()
    {
        Feedback.HardwareOverride = TestMachine;
        string user = Environment.UserName, file = Path.Combine(Path.GetTempPath(), "isola-cr-" + Guid.NewGuid().ToString("N")[..6] + ".json");
        string log = string.Join("\n",
            "2026-11-17 11:00:00.000 INF [app       ] Isola 1.23.0.0 starting · home %USERPROFILE%\\AppData\\Local\\Isola · Windows",
            "2026-11-17 11:59:00.000 INF [app       ] the run before",
            "2026-11-17 12:00:00.000 INF [app       ] Isola 1.24.0.0 starting · home %USERPROFILE%\\AppData\\Local\\Isola · Windows",
            "2026-11-17 12:00:01.000 INF [theme     ] theme \"dark\" on",
            "2026-11-17 12:00:02.000 INF [shelf     ] added D:\\Tax returns 2025\\scan.pdf, 3 items now",
            $"2026-11-17 12:00:03.000 WRN [shelf     ] couldn't open 'Letter to Sam.docx' for {user}, it isn't there",
            "2026-11-17 12:00:03.500 INF [display   ] laptop panel \\\\.\\DISPLAY1 (0,0)-(1920,1080) dpi 120, films on \\\\nas-box\\Films",
            "2026-11-17 12:00:04.000 DBG [ha        ] http://home.example:8123/api answered",
            "2026-11-17 12:00:05.000 ERR [crash     ] unhandled: FileNotFoundException 0x80070002: Could not find file 'C:\\Users\\Jordan\\Secret plan.txt'.",
            "   at Isola.Island.Dashboard.Draw(Canvas) + 0x1f");
        try
        {
            var hub = new CrashHub(); var c = new Crashes(file, hub, () => Noon.AddHours(1));
            True(c.Report(Crashed("FileNotFoundException", "FileNotFoundException 0x80070002: Could not find file 'C:\\Users\\Jordan\\Secret plan.txt'.\n   at Isola.Island.Dashboard.Draw(Canvas) + 0x1f"), log, () => "---- this computer ----\nProcessor  Example 9000\n", "1.25", true, new[] { "Springfield" }), "something to send");
            False(File.ReadAllText(file).Contains("Example 9000"), "kept encrypted until it's sent");
            True(c.SendAsync(CrashUrl).Result, "sent"); Eq(0, c.Waiting, "and gone from here");
            var b = hub.Bodies.Single(); string all = b.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), logs = (string)b["logs"], detail = (string)b["detail"];
            Eq("isola|crash|FileNotFoundException|Isola.Island.Dashboard.Draw|1.24|store|95", $"{b["app"]}|{b["kind"]}|{b["what"]}|{b["place"]}|{b["version"]}|{b["source"]}|{b["ran"]}", "what, where, which version and how long it ran");
            Eq(Feedback.UserIdFrom(TestMachine) + Feedback.VerifierFrom(TestMachine), (string)b["user"] + (string)b["verifier"], "the ID feedback goes by"); Eq(Feedback.Offset(Noon), (string)b["tz"], "and the time zone");
            True(logs.StartsWith("---- this computer") && logs.Contains("Example 9000") && logs.Contains("1.24.0.0 starting") && !logs.Contains("the run before"), "specs, then that run's log alone:\n" + logs);
            True(logs.Contains("theme \"dark\" on") && logs.Contains("3 items now") && logs.Contains("DISPLAY1 (0,0)-(1920,1080) dpi 120") && logs.Contains("it isn't there") && logs.Contains("Dashboard.Draw") && detail.Contains("0x80070002") && detail.Contains("Dashboard.Draw"), "what says how it went stays:\n" + logs + "\n" + detail);
            foreach (var secret in new[] { "Tax returns", "scan.pdf", "Letter to Sam", "Jordan", "Secret plan", "home.example", "nas-box" }) False(all.Contains(secret), $"\"{secret}\" doesn't leave the PC:\n" + all);
            hub.Bodies.Clear(); True(c.Report(Crashed("Access violation (0xC0000005)", "Windows reported the crash in graphics.dll v32.0.1.2, offset 0x1A2B."), log, null, "1.25", true) && c.SendAsync(CrashUrl).Result, "one in a driver"); True(((string)hub.Bodies.Single()["detail"]).Contains("v32.0.1.2"), "its version isn't taken for an address");
            if (user.Length >= 3) False(logs.Contains(" for " + user), "nor the account's name");
        }
        finally { File.Delete(file); }
    }

    [Scenario("a crash report waits until the hub itself has it, across restarts; the same crash goes once a day and at most five in all; turned off, what waited is dropped")]
    public static void CrashReportsWaitAndAreFew()
    {
        Feedback.HardwareOverride = TestMachine;
        string file = Path.Combine(Path.GetTempPath(), "isola-cr-" + Guid.NewGuid().ToString("N")[..6] + ".json");
        var now = Noon; var hub = new CrashHub { Offline = true }; string given = null; var told = new List<string>();
        Crashes New() { var n = new Crashes(file, hub, () => now) { Given = id => given = id, Patience = 0 }; n.Sent += told.Add; return n; }
        bool Say(Crashes c, string what, string version = "1.24") => c.Report(Crashed(what, null, version), "log", null, "1.24", false);
        try
        {
            var c = New(); True(Say(c, "A"), "a crash"); False(c.SendAsync(CrashUrl).Result, "offline: not yet");
            hub.Offline = false; hub.Code = HttpStatusCode.OK; hub.Instead = "<html>Sign in to the Wi-Fi</html>"; False(c.SendAsync(CrashUrl).Result, "a sign-in page answering for the hub isn't the hub");
            hub.Instead = null; hub.Code = HttpStatusCode.ServiceUnavailable; False(c.SendAsync(CrashUrl).Result, "nor is the hub when it's down"); Eq(0, told.Count, "nothing's been said to have gone");
            hub.Code = HttpStatusCode.Created; hub.User = "2718281828459045"; hub.Bodies.Clear(); c = New(); Eq(1, c.Waiting, "still there after a restart");
            True(c.SendAsync(CrashUrl).Result && hub.Bodies.Count == 1 && told.SequenceEqual(new[] { "crash" }), "then it goes, once"); Eq("2718281828459045", given, "and the ID the hub gave comes back");
            False(Say(c, "A"), "the same one again the same day"); True(Say(c, "A", "1.24.1"), "in another version it's news"); True(Say(c, "B") && Say(c, "C") && Say(c, "D"), "others");
            False(Say(c, "E"), "five a day is enough"); now = now.AddHours(25); True(Say(New(), "A"), "a day later it counts again");
            c = New(); True(c.Waiting is > 0 and <= Crashes.MostWaiting, "waiting"); c.Forget(); Eq(0, New().Waiting, "turned off: they never go");
            hub.Code = HttpStatusCode.TooManyRequests; True(Say(c, "F"), "another"); True(c.SendAsync(CrashUrl).Result && c.Waiting == 0, "the hub has had enough of them today: not kept for later");
            False(c.Told, "not mentioned yet"); c.SetTold(); True(New().Told, "said once, for good");
            var (fb, _, _, _, ff) = NewFeedback(); fb.Given(fb.UserId); False(File.Exists(ff) || fb.HasSent, "the ID it already has changes nothing"); fb.Given("2718281828459045"); Eq("2718281828459045", fb.UserId, "another one is what Settings shows, in feedback too"); File.Delete(ff);
        }
        finally { File.Delete(file); }
    }

    [Scenario("crash reports are on until turned off, in About with the logs; test runs send theirs nowhere; Feedback shows \"Your ID\"; an update an antivirus takes says so")]
    public static void CrashReportsSetting()
    {
        True(new Config().CrashReports, "on by default");
        var (fb, _, _, _, file) = NewFeedback();
        using (var rig = new SettingsRig(new Hub { Feedback = fb }))
        {
            rig.W.GoTo("About"); rig.Frames(10); True(rig.Has("t:crashes"), "in About"); rig.ScrollShot(rig.W.UxForTest.Find("t:crashes").Box.Y - 360, "settings-crashes");
            rig.W.UxForTest.Find("t:crashes").Click(); rig.Frames(5); False(rig.W.WorkForTest.CrashReports, "turned off");
            True(SettingsWindow.SearchPages("crash").Count > 0, "found by searching");
            rig.W.GoTo("Feedback"); rig.Frames(10); rig.ScrollShot(200, "settings-your-id");
        }
        File.Delete(file);
        string was = Environment.GetEnvironmentVariable("ISOLA_HOME"); Environment.SetEnvironmentVariable("ISOLA_HOME", Path.GetTempPath());
        try { Eq(null, Paths.CrashHub, "a test run reports nowhere"); } finally { Environment.SetEnvironmentVariable("ISOLA_HOME", was); }
        True(Updater.Antivirus(new System.ComponentModel.Win32Exception(225)) && Updater.Antivirus(new IOException("x", unchecked((int)0x800700E1))) && !Updater.Antivirus(new System.ComponentModel.Win32Exception(5)) && !Updater.Antivirus(new HttpRequestException("x")), "an antivirus, told from any other failure");
    }
}
