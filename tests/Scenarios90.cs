using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Isola.App;
using Isola.Render;
using Isola.Services;
using Isola.Shell;

namespace Isola.Tests;

public static partial class Scenarios
{
    /// <summary>What a report arrives with: its address, its body to the byte, and its signature.</summary>
    sealed class Postbox : HttpMessageHandler
    {
        public readonly List<(string Path, string Body, string Signature)> Got = new();
        public HttpStatusCode Code = HttpStatusCode.Created; public string Answer = "{\"ok\":true,\"user\":\"2718281828459045\",\"report\":7}"; public bool Offline; public volatile int Asks;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Asks++;
            if (Offline) throw new HttpRequestException("offline");
            if (r.Content != null) Got.Add((r.RequestUri!.AbsolutePath, await r.Content.ReadAsStringAsync(ct), r.Headers.TryGetValues(Signed.Header, out var v) ? v.Single() : null));
            return new(Code) { Content = new StringContent(Answer) };
        }
    }
    static string Temp(string what) => Path.Combine(Path.GetTempPath(), $"isola-{what}-{Guid.NewGuid().ToString("N")[..6]}.json");

    [Scenario("feedback and crash reports are signed with the build's own key, over exactly what's sent; a build without one sends neither and says so")]
    public static void ReportsAreSigned()
    {
        // the same example is in the hub's tests: the two have to agree to the byte
        Eq("1.24:e644f58f846a054e9466dfdbcadfeff43bb99fdeb791cfe47f75a588813dc012", Signed.For("/crashes", "{\"a\":\"\u00e9\"}"), "one signature, both sides");
        Feedback.HardwareOverride = TestMachine;
        var was = Signed.Instead; string file = Temp("cr"), ff = Temp("fb");
        try
        {
            var box = new Postbox(); var fb = new Feedback(ff, box, () => Noon); var c = new Crashes(file, box, () => Noon) { Patience = 0 };
            True(fb.SendAsync("https://hub.example/feedback", FeedbackKind.Bug, "Glow flickers \u2014 often", "It flickers on my second screen.", "1.24", "10.0", false, null).Result.Ok, "feedback sent");
            True(c.Report(Crashed(), "log", null, "1.24", false) && c.SendAsync(CrashUrl).Result, "a crash sent");
            Eq("/feedback /crashes", string.Join(' ', box.Got.Select(g => g.Path)), "both arrived");
            foreach (var (path, body, sig) in box.Got) Eq(Signed.For(path, body), sig, path + " signed as it arrived");
            True(JsonNode.Parse(box.Got[1].Body)!["id"] is JsonValue id && ((string)id).Length == 32, "a crash report has its own number, so one sent twice counts once");

            Signed.Instead = (null, null);
            File.Delete(ff); box.Got.Clear(); fb = new Feedback(ff, box, () => Noon);
            var r = fb.SendAsync("https://hub.example/feedback", FeedbackKind.Bug, "Glow flickers", "It flickers on my second screen.", "1.24", "10.0", false, null).Result;
            Eq(Feedback.OwnBuild, r.Error, "someone's own build says why it can't"); Eq(0, box.Got.Count, "and sends nothing"); Eq(TimeSpan.Zero, fb.Wait, "nor counts it as sent");
            string home = Environment.GetEnvironmentVariable("ISOLA_HOME"); Environment.SetEnvironmentVariable("ISOLA_HOME", null);
            try { Eq(null, Paths.CrashHub, "its crashes go nowhere"); } finally { Environment.SetEnvironmentVariable("ISOLA_HOME", home); }
            using var rig = new SettingsRig(new Hub { Feedback = fb });
            rig.W.GoTo("Feedback"); rig.Frames(10); rig.ScrollShot(200, "settings-feedback-own-build"); False(rig.Has("fb:send"), "no button that can't work");
            rig.W.GoTo("About"); rig.Frames(10); False(rig.Has("t:crashes"), "nor a setting for reports it can't send");
        }
        finally { Signed.Instead = was; File.Delete(file); File.Delete(ff); }
    }

    [Scenario("the key a build gets is made for its version alone, isn't in one piece in its source, and no key means no file")]
    public static void BuildsGetAKeyOfTheirOwn()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-key-" + Guid.NewGuid().ToString("N")[..6]); Directory.CreateDirectory(dir);
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "tools", "report-key.ps1"))) root = root.Parent;
        string script = Path.Combine(root!.FullName, "tools", "report-key.ps1");
        string key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        (int code, string said) Make(string k)
        {
            var p = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-Version", "1.24.1", "-Root", dir }) p.ArgumentList.Add(a);
            p.Environment["REPORT_KEY"] = k;
            using var run = Process.Start(p); var err = run.StandardError.ReadToEndAsync(); string all = run.StandardOutput.ReadToEnd(); run.WaitForExit();
            return (run.ExitCode, all + err.Result);
        }
        try
        {
            var (code, said) = Make(key); Eq(0, code, "made: " + said);
            string cs = File.ReadAllText(Path.Combine(dir, "obj", "Signed.key.cs"));
            var halves = System.Text.RegularExpressions.Regex.Matches(cs, @"\{ ([\d, ]+) \}").Select(m => m.Groups[1].Value.Split(", ").Select(byte.Parse).ToArray()).ToArray();
            Eq(2, halves.Length, "two halves");
            var own = HMACSHA256.HashData(Convert.FromHexString(key), Encoding.UTF8.GetBytes("1.24.1"));
            Eq(Convert.ToHexString(own), Convert.ToHexString(halves[0].Zip(halves[1], (x, y) => (byte)(x ^ y)).ToArray()), "the version's own key, as the hub works it out");
            True(cs.Contains("\"1.24.1\"") && !halves.Any(h => h.SequenceEqual(own)), "neither half is it");
            foreach (var secret in new[] { key, Convert.ToHexStringLower(own) }) False((said + cs).Contains(secret, StringComparison.OrdinalIgnoreCase), "never printed");
            var bad = Make("not a key"); True(bad.code != 0 && !File.Exists(Path.Combine(dir, "obj", "Signed.key.cs")), "a mistyped one stops the build, and the last build's isn't used again");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Scenario("a crash report made offline goes as soon as the internet is back, and is tried for as long as Isola runs; a busy hub is waited for")]
    public static void CrashReportsGoWhenTheInternetIsBack()
    {
        Feedback.HardwareOverride = TestMachine;
        string file = Temp("cr"); var box = new Postbox { Offline = true }; int told = 0; bool on = true;
        Crashes New(params double[] again) { var n = new Crashes(file, box, () => Noon) { Patience = 0, Settle = TimeSpan.FromMilliseconds(30), Again = again.Select(TimeSpan.FromMilliseconds).ToArray() }; n.Sent += _ => Interlocked.Increment(ref told); return n; }
        try
        {
            var c = New(3_600_000); True(c.Report(Crashed(), "log", null, "1.24", false), "a crash");
            var going = c.Deliver(CrashUrl, () => on); Thread.Sleep(100); False(going.IsCompleted, "offline: waits"); int before = box.Asks;
            box.Offline = false; for (int i = 0; i < 4; i++) c.Online();
            True(going.Wait(5000) && box.Got.Count == 1 && told == 1 && c.Waiting == 0, "the internet's back: sent, once, without waiting out the hour"); Eq(before + 1, box.Asks, "Windows saying it four times is one try");

            // far more tries than there are waits listed
            File.Delete(file); box.Offline = true; c = New(1, 5); c.Report(Crashed("B"), "log", null, "1.24", false); before = box.Asks;
            going = c.Deliver(CrashUrl, () => on); var also = c.Deliver(CrashUrl, () => on); True(also.Wait(5000), "one keeps trying, not two");
            True(SpinWait.SpinUntil(() => box.Asks > before + 8, 8000), "it goes on trying"); False(going.IsCompleted, "for as long as it takes");
            box.Offline = false; box.Code = HttpStatusCode.TooManyRequests; box.Answer = "{\"message\":\"Slow down.\"}"; int mid = box.Asks;
            True(SpinWait.SpinUntil(() => box.Asks > mid + 3, 8000), "a hub with too much going on"); Eq(1, c.Waiting, "is waited for: that wasn't about this computer");
            on = false; True(going.Wait(5000), "the setting turned off stops it");
        }
        finally { on = false; File.Delete(file); }
    }

    [Scenario("Sea glass has no more of an outline than the other island styles, resting and open")]
    public static void SeaGlassEdgeIsAsFaint()
    {
        var was = SeaGlass.Effects; SeaGlass.Effects = () => true;
        try
        {
            string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
            (float rest, float open) Edge(string theme)
            {
                var (isl, _, clock) = NewIsland(new Config { Style = "pill", Theme = theme, Glow = false });
                using var off = new Offscreen(1000, 420);
                void Step(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
                // how much light the edge itself adds: it's white, on black or on the glass's tint of black
                float Lit() { float most = 0; for (int x = (int)isl.Shape.X - 1; x <= (int)isl.Shape.X + 3; x++) { var (r, g, b) = off.Pixel(x, (int)isl.Shape.CY); most = Math.Max(most, (r + g + b) / 765f); } return most; }
                Step(1.5); float rest = Lit();
                if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, $"edge-{theme}-rest.png"));
                isl.Expand(isl.P.Dashboard.TabIndex("notes")); Step(1.5);
                if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, $"edge-{theme}.png"));
                return (rest, Lit());
            }
            var plain = Edge("aurora"); var glass = Edge("glass");
            True(plain.rest > 0.01f && plain.open > 0.01f, $"there is an edge to measure ({plain})");
            True(glass.rest <= plain.rest + 0.02f && glass.open <= plain.open + 0.02f, $"as faint on glass ({glass}) as elsewhere ({plain})");
        }
        finally { SeaGlass.Effects = was; }
    }

    [Scenario("Shift+click in the clipboard panel pastes and stays: the rows keep their places though what's pasted goes to the top, until something else is copied or searched")]
    public static void ClipPanelPastesAndStays()
    {
        using var r = new ClipRig();
        Box Row(int n) => r.View.Ux.Find("row:" + n).Box;
        void Click(Box b) { r.View.PointerMoved(b.X + 60, b.CY); r.Step(0.05); r.View.Ux.Down(b.X + 60, b.CY); r.View.Ux.Up(b.X + 60, b.CY); r.Step(0.05); }
        string Order() => string.Join(",", r.View.RowsForTest.Where(x => x.Item != null).Select(x => x.Item.Id));
        void ToTop(string id) { var i = r.History.Items.Single(x => x.Id == id); r.History.Items.Remove(i); r.History.Items.Insert(0, i); }
        string was = Order(); r.View.StayClick = () => true; r.View.ShiftHeld(true);
        Click(Row(1)); ToTop("l1"); r.Step(0.02); r.Shot("stay"); r.Step(0.3);
        Eq(was, Order(), "pasted, so first in the list now; not under the pointer");
        Click(Row(1)); Click(Row(0)); ToTop("t1"); r.Step(0.1); Click(Row(3));
        Eq("l1,l1,t1,c1", string.Join(",", r.Stayed), "each click pastes what it's on, the same one as often as wanted"); Eq(was, Order(), "still in place"); Eq(0, r.Closed, "and it's still open");
        r.History.Items.Insert(0, new ClipItem { Id = "n1", Kind = "text", Text = "Copied elsewhere", At = DateTime.Now }); r.Step(0.05);
        True(Order().StartsWith("n1,t1,l1,"), "something new copied: the list as it is, " + Order());
        Click(Row(2)); ToTop("l1"); r.Type("example"); Eq("l1", Order(), "a search is a new list");
        r.View.ShiftHeld(false); r.View.StayClick = () => false; r.View.Open(); r.Step(0.2); True(Order().StartsWith("l1,n1,t1"), "opened again, in order: " + Order());
        r.Key(0x70); r.Step(0.4); r.Shot("stay-keys"); True(r.View.HelpForTest, "it's in the list of keys");
    }

    [Scenario("pastes asked for quickly go one at a time in order, each after the window has had time to read the last; a flood of clicks stops with the clicking; Shift still held is pressed again")]
    public static void PastesTakeTurns()
    {
        var later = new Queue<Action>(); var did = new List<string>(); var line = new PasteLine((s, then) => { Eq(PasteLine.Between, s, "a moment between"); later.Enqueue(then); });
        Action finish = null;
        line.Ask(done => { did.Add("a"); finish = done; }); line.Ask(done => { did.Add("b"); done(); }); line.Ask(done => { did.Add("c"); done(); });
        Eq("a", string.Join("", did), "the first at once, the others wait for it"); Eq(0, later.Count, "as long as it takes");
        finish(); Eq("a", string.Join("", did), "and a moment more"); later.Dequeue()(); Eq("ab", string.Join("", did), "then the next"); later.Dequeue()(); Eq("abc", string.Join("", did), "and the next"); later.Dequeue()();
        did.Clear(); for (int i = 0; i < 40; i++) { int n = i; line.Ask(done => { did.Add(n + ""); done(); }); }
        while (later.TryDequeue(out var go)) go();
        Eq("0 1 2 3 4 5", string.Join(" ", did), "forty clicks at once: a few, not forty over the next seconds");
        did.Clear(); line.Ask(done => { did.Add("z"); done(); }); Eq("z", did.Single(), "and it goes on after");

        string P(bool ins, params int[] held) => string.Join(" ", PasteKeys.For(ins, held.Contains, again: true).Select(k => (k.up ? "-" : "+") + k.vk.ToString("X")));
        Eq("-A0 +A2 +56 -56 -A2 +A0", P(false, 0xA0), "Shift let go for the paste and held again after: the next click is a Shift+click too");
        Eq("+A2 +56 -56 -A2", P(false), "not held: not pressed, or it would stay down"); True(P(true, 0xA1).EndsWith("-A0 +A1"), "with Shift+Insert as well: " + P(true, 0xA1));
    }

    [Scenario("a paste goes out at once when its window is in front, also of what was on the clipboard already (nothing changes there to wait for); behind another window it waits, a second at most")]
    public static void PasteGoesAtOnce()
    {
        double now = 0; bool front = true, enter = false; var did = new List<string>(); var later = new Queue<Action>();
        void Go() { now = 0; did.Clear(); ClipPanel.PasteWhen(() => front, () => enter, () => now, (s, then) => { now += s; later.Enqueue(then); }, w => did.Add($"sent {w * 1000:0}"), did.Add); }
        void Run(int most) { while (most-- > 0 && later.TryDequeue(out var a)) a(); }
        Go(); Eq("sent 0", string.Join(",", did), "no wait"); Eq(0, later.Count, "and nothing after it");
        front = false; Go(); Run(5); Eq(0, did.Count, "its window isn't back yet"); front = true; Run(5); Eq("sent 60", string.Join(",", did), "it is: at once");
        enter = true; Go(); Run(3); Eq(0, did.Count, "Enter still held"); enter = false; Run(3); Eq("sent 40", string.Join(",", did), "let go");
        front = false; Go(); Run(1000); Eq("another window came forward", string.Join(",", did), "never into another window"); True(now < 1.1, "after a second");
    }

    [Scenario("the Sound tab: a double-click on a device opens its properties and switches nothing; a tap switches a moment later, and only then does the dot move; the keyboard waits for nothing")]
    public static void SoundDeviceProperties()
    {
        using var r = new LevelRig(); var ux = r.Isl.Ux; var did = new List<string>(); string Did() { string s = string.Join(",", did); did.Clear(); return s; }
        var page = r.Isl.P.Dashboard; page.DoubleTap = () => 0.5; page.DeviceProperties = d => did.Add("props " + d.Id); bool moves = false; void InUse(string id) { foreach (var o in r.Au.Outputs) o.Default = o.Id == id; } r.Au.Switch = d => { did.Add("use " + d.Id); if (moves) InUse(d.Id); return true; };
        // the dot's middle, white on the chosen one
        bool Dot(string id) { var b = ux.Find(id).Box; var px = r.Off.Pixels(600); int i = ((int)b.CY * r.Off.PxW + (int)(b.X + 9)) * 4; return px[i] > 200 && px[i + 1] > 200 && px[i + 2] > 200; }
        True(Dot("out:o1") && !Dot("out:o2"), "the dot is on the one in use");
        foreach (var id in new[] { "out:o2", "in:m2", "out:o1", "in:m1" })
        {
            ux.Find(id).Click(); r.Run(0.2); True(Dot("out:o1") && Dot("in:m1") && !Dot("out:o2") && !Dot("in:m2"), "the first click of two leaves the dot: " + id); ux.Find(id).Click(); r.Run(1); Eq("props " + id.Split(':')[1], Did(), "double-click: " + id);
        }
        False(r.Isl.Cfg.MicLevel, "nor was the microphone's level turned on");
        moves = true; ux.Find("out:o2").Click(); r.Run(0.1); Eq("", Did(), "a tap waits for a second one"); r.Shot("sound-tapped"); r.Run(0.4); Eq("use o2", Did(), "none came"); True(Dot("out:o2") && !Dot("out:o1"), "and the dot goes with it"); moves = false; InUse("o1");
        r.Run(1); ux.Find("out:o2").Click(); r.Run(0.1); ux.Find("in:m2").Click(); r.Run(1); Eq("use m2", Did(), "two devices quickly isn't a double-click: the last one");
        ux.Find("in:m2").Click(); r.Run(0.7); ux.Find("in:m2").Click(); r.Run(0.7); Eq("use m2,use m2", Did(), "too slow for one");
        ux.Find("out:o2").Enter(); Eq("use o2", Did(), "Enter: at once"); ux.Find("out:o2").Hold(); Eq("props o2", Did(), "the menu key, or a finger held: its properties");

        const string dev = "{0.0.0.00000000}.{11111111-2222-3333-4444-555555555555}";
        Eq(("rundll32.exe", "shell32.dll,Control_RunDLL mmsys.cpl,," + dev + ",general"), AudioService.PropertiesOf(dev), "its own window, not a page in Settings");
    }

    [Scenario("Shift and the wheel move a slider in Settings by its own steps; the wheel alone leaves it, one that's greyed out stays, and one under a popup isn't reached")]
    public static void SettingsSlidersByWheel()
    {
        using var rig = new SettingsRig(new Hub(), new Config { Theme = "halo", GlowDriftSpeed = 1 }); var ux = rig.W.UxForTest; rig.W.GoTo("Appearance"); rig.Frames(40);
        for (int k = 0; k < 40 && ux.Find("s:scale") is not { Box.Bottom: < 600, Box.Y: > 60 }; k++) { rig.W.ScrollForTest(60 * k); rig.Frames(20); }
        double was = rig.Cfg.Scale; var b = ux.Find("s:scale").Box;
        False(ux.WheelAt(b.CX, b.CY, 120, false), "the wheel alone is the page's"); rig.Frames(3); Near(was, rig.Cfg.Scale, 1e-6, "and changes nothing"); Eq(null, ux.Find("s:scale").Tooltip, "nothing to explain");
        True(ux.WheelAt(b.CX, b.CY, 120, false, shift: true), "with Shift"); rig.Frames(3); double up = rig.Cfg.Scale; True(up > was + 0.005 && up < was + 0.1, $"a step up ({was} to {up})");
        ux.WheelAt(b.CX, b.CY, -120, false, shift: true); rig.Frames(3); Near(was, rig.Cfg.Scale, 1e-3, "and back");

        var u = new Island.Ux(); int moved = 0, popup = 0; using var off = new Offscreen(300, 100);
        void Draw(bool over, bool grey) => off.Draw(c => { u.BeginFrame(c); u.Slider("a", new Box(20, 40, 200, 12), 0.5f, (_, _) => moved++, Col.White, wheelStep: 0.1f); if (grey) u.Inert(0); if (over) u.Add("away", new Box(0, 0, 300, 100), () => { }).Wheel = (_, _) => popup++; u.EndFrame(); });
        Draw(false, false); u.WheelAt(100, 46, 120, false, 1, true); Eq(1, moved, "free: it moves"); Draw(true, false); u.WheelAt(100, 46, 120, false, 5, true); Eq((1, 1), (moved, popup), "under a popup: the popup's"); Draw(false, true); u.WheelAt(100, 46, 120, false, 9, true); Eq(1, moved, "greyed out: nothing");
    }

    [Scenario("a muted slider keeps its volume: a step with the keys, the wheel or a drag starts from where it was, not from 0; a microphone stays muted")]
    public static void MutedKeepsItsVolume()
    {
        using var r = new LevelRig(); var ux = r.Isl.Ux; r.Mic.Volume = 1; r.Mic.Muted = true; r.Au.Outputs[0].Muted = true; r.Au.Apps[1].Muted = true; r.Tick(0.3); r.Shot("sound-muted");
        ux.Find("invol:m1").Adjust(-1); Near(0.98, r.Mic.Volume, 0.001, "100%, one step down"); r.Tick(0.1); ux.Find("invol:m1").Adjust(1); Near(1, r.Mic.Volume, 0.001, "and up"); True(r.Mic.Muted, "still muted"); Eq("", r.Log, "nobody unmuted it");
        ux.Find("outvol:o1").Wheel(120, false); Near(0.62, r.Au.Outputs[0].Volume, 0.001, "a speaker, with the wheel"); ux.Find("appvol:Browser").Adjust(-1); Near(0.98, r.Au.Apps[1].Volume, 0.001, "an app");

        // the Controls tab's own volume (with the Sound tab hidden): turned up it's heard again, as with the volume keys
        using var c = new LevelRig(new Config { HiddenTabs = new() { "sound" } }); c.Isl.Svc.Switches = new FakeSwitches(); c.Au.SetVolume(0.5f); c.Au.ToggleMute(); c.Isl.CloseToRest("test"); c.Tick(1); c.Isl.Expand(c.Isl.P.Dashboard.TabIndex("controls")); c.Tick(1);
        Island.Ux.Zone Vol() => c.Isl.Ux.Find("ctl:vol"); c.Shot("controls-muted");
        Vol().Adjust(-1); Near(0.48, c.Au.Volume, 0.001, "Controls: down from where it was"); True(c.Au.Muted, "and still muted"); c.Tick(0.2);
        Vol().Adjust(1); Near(0.5, c.Au.Volume, 0.001, "up"); False(c.Au.Muted, "and heard");
    }

    [Scenario("keyboard: on a slider, Left and Right go to what's beside it and change nothing; with Shift they change it, and it says so until they have")]
    public static void ArrowsPassSliders()
    {
        using var r = new LevelRig(); var ux = r.Isl.Ux; const int left = 0x25, right = 0x27; void Key(int vk, bool shift = false) { ux.FocusKey(vk, false, shift); r.Tick(0.3); }
        ux.FocusOn("outvol:o1"); r.Tick(0.2); True(ux.Find("outvol:o1").Tooltip?.Contains("Shift") == true, "it says how"); r.Shot("sound-key-hint");
        Key(left); Eq("out:o1", ux.Focused, "to its name, to pick it"); Key(right); Eq("outvol:o1", ux.Focused, "back"); Key(right); Eq("outmute:o1", ux.Focused, "to its mute"); Key(left); Near(0.6, r.Au.Outputs[0].Volume, 0.0001, "nothing changed on the way");
        Key(right, shift: true); Near(0.62, r.Au.Outputs[0].Volume, 0.001, "Shift: louder"); Key(left, shift: true); Key(left, shift: true); Near(0.58, r.Au.Outputs[0].Volume, 0.001, "and quieter"); Eq("outvol:o1", ux.Focused, "staying on it");
        Eq(null, ux.Find("outvol:o1").Tooltip, "known now: no more said"); Key(0xBB); Near(0.6, r.Au.Outputs[0].Volume, 0.001, "+ works without Shift"); Key(0x22); Near(0.5, r.Au.Outputs[0].Volume, 0.001, "Page Down by more");
    }

    [Scenario("the tip that says to hold Shift stays while the pointer is on the slider, and is over once it leaves: coming back shows nothing instead of a tip for a moment")]
    public static void ShiftTipLeavesWithThePointer()
    {
        var (isl, _, clock) = NewIsland(); isl.Svc.Switches = new FakeSwitches(); using var off = new Offscreen(1000, 520);
        void Step(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
        isl.Expand(isl.P.Dashboard.TabIndex("controls")); Step(0.6);
        void To(string id) { var b = isl.Ux.Find(id).Box; isl.MouseMove(b.CX, b.CY); } string Tip() => isl.Ux.Tip(clock.Now)?.zone.Tooltip; void Wheel(bool shift = false) { var b = isl.Ux.Find("ctl:bright").Box; isl.Wheel(b.CX, b.CY, 120, false, shift: shift); }
        To("ctl:bright"); Step(1); Eq(null, Tip(), "hovering says nothing"); Wheel(); Step(1); True(Tip()?.Contains("Shift") == true, "the wheel alone: it says how"); Step(5); True(Tip()?.Contains("Shift") == true, "for as long as the pointer rests there");
        To("ctl:focus"); Step(0.6); False(Tip()?.Contains("Shift") == true, "elsewhere: over"); To("ctl:bright"); for (int i = 0; i < 40; i++) { Step(0.05); Eq(null, Tip(), "back on it, only hovering: nothing, not even for a moment"); }
        Wheel(); Step(1); True(Tip() != null, "tried again: said again"); Wheel(shift: true); Step(0.1); Eq(null, Tip(), "done with Shift: known");
    }

    [Scenario("a device whose volume can't be changed: its slider doesn't move with a drag, the wheel or the keys, and says why; it can still be muted, and the keyboard goes past it")]
    public static void FixedVolume()
    {
        True(AudioService.NoRange(-128, -128), "no range"); False(AudioService.NoRange(-96, 0), "a speaker's"); False(AudioService.NoRange(-17, 30), "a microphone's");
        using var r = new LevelRig(); var ux = r.Isl.Ux; var mic = r.Au.Inputs[1]; mic.Fixed = true; mic.Volume = 1; r.Tick(0.3);
        var z = ux.Find("invol:m2"); True(z.Drag == null && z.Adjust == null && z.Wheel == null, "nothing to change it with"); r.Isl.Wheel(z.Box.CX, z.Box.CY, -120, false, shift: true); Eq(1f, mic.Volume, "Shift and the wheel: still 100%");
        r.Isl.MouseMove(z.Box.CX, z.Box.CY); r.Tick(1); Eq("This microphone has a fixed volume", ux.Tip(r.Clock.Now)?.zone.Tooltip, "it says why"); r.Shot("sound-fixed");
        ux.FocusOn("in:m2"); r.Tick(0.2); ux.FocusKey(0x27, false, false); r.Tick(0.3); Eq("inmute:m2", ux.Focused, "Right: past it, to its mute"); ux.Find("inmute:m2").Click(); True(mic.Muted, "which works");
        True(ux.Find("invol:m1").Drag != null, "the other one's as ever");

        // speakers and headphones the same: in the Sound tab, in Controls, and scrolling over the resting island
        r.Au.SetVolume(1); r.Au.Outputs[0].Volume = 1; r.Au.Outputs[0].Fixed = r.Au.Fixed = true; r.Tick(0.3);
        Eq("This device has a fixed volume", ux.Find("outvol:o1").Tooltip, "an output"); r.Au.SetDeviceVolume(r.Au.Outputs[0], 0.5f); Eq(1f, r.Au.Outputs[0].Volume, "not set either");
        r.Isl.CloseToRest("test"); r.Isl.MouseLeave(); r.Tick(1.5); r.Isl.Wheel(r.Isl.Shape.CX, r.Isl.Shape.CY, -120, false); r.Tick(0.1); Eq((Island.Mode.Hud, 1f, 1f), (r.Isl.Mode, r.Isl.CurrentHud.value, r.Au.Volume), "over the island: the bar shows it's still at 100%");
        using var c = new LevelRig(new Config { HiddenTabs = new() { "sound" } }); c.Isl.Svc.Switches = new FakeSwitches(); c.Au.SetVolume(1); c.Au.Fixed = true; c.Isl.CloseToRest("test"); c.Tick(1); c.Isl.Expand(c.Isl.P.Dashboard.TabIndex("controls")); c.Tick(1);
        var v = c.Isl.Ux.Find("ctl:vol"); True(v.Drag == null && v.Adjust == null && v.Wheel == null, "the Controls tab's"); Eq("This device has a fixed volume", v.Tooltip, "with the reason"); True(c.Isl.Ux.Find("ctl:bright").Drag != null, "the brightness as ever");
    }
}
