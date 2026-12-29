using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Isola.App;
using Isola.Render;
using Isola.Services;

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
}
