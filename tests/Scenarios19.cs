using Isola.App;
using Isola.Island;
using Isola.Services;
using Isola.Render;

namespace Isola.Tests;

/// <summary>Codes from an iPhone (texts through Phone Link) and emails; the spectrum visualizer; the Store review notice; release notes.</summary>
public static partial class Scenarios
{
    static void False(bool b, string what) => True(!b, what);

    [Scenario("codes the way iPhone texts and emails write them: the code first, the word after it, or a subject and a body")]
    public static void FindsPhoneAndEmailCodes()
    {
        foreach (var (title, text, want) in new[]
        {
            ("+15550100", "8316 is your OTP. Do not share it with anyone.", "8316"),
            ("+15550100", "1938 is your OTP for sign in. It expires in 5 minutes.", "1938"),
            ("+15550100", "2047 is your verification code", "2047"),
            ("BANK", "OTP for your purchase of USD 125.00 at STORE is 482913. Don't share it.", "482913"),
            ("+15550100", "Your Apple Account code is: 739201. Don't share it with anyone.", "739201"),
            ("+15550100", "<#> 604117 is your login code. Never share it.\nxY7Tq1AbCd2", "604117"),
            ("+15550100", "Use 381-044 to verify your phone number.", "381044"),
            ("Microsoft account security code", "Please use the following security code for the Microsoft account ab***@example.com.\nSecurity code: 6170\nIf you don't recognize the account, you can click here to remove your email address from that account.", "6170"),
            ("Your verification code", "Hi Alex,\nYour code is 5520 41\nThis code expires in 10 minutes. Order AB1234567890 is unaffected.", null),
            ("Your sign-in code", "Hi Alex, enter this code to finish signing in: 902 187. It expires in 15 minutes.", "902187"),
            ("Verify your email", "Hi Alex,\n\nThanks for signing up. Your one-time code is\n\n4 7 1 2 9 3\n\nor 471293.\nThe team", "471293"),
        })
            Eq(want, OneTimeCode.Find(title, text), $"{title}: \"{text}\"");
    }

    [Scenario("a code-first text that only looks like a year still isn't one when nothing calls it a code")]
    public static void CodeFirstNeedsTheWord()
    {
        Eq(null, OneTimeCode.Find("Alex", "2019 is when we met, remember?"), "a year at the start of a chat");
        Eq(null, OneTimeCode.Find("Alex", "1990 is your year of birth on the form"), "a year with no talk of a code");
    }

    // sound at 48 kHz in 10 ms packets, as the capture hands it over, analyzed after each packet
    static float[] Listen(SpectrumAnalyzer a, Func<double, double> sound, double from = 0, double seconds = 1)
    {
        var bands = new float[SpectrumAnalyzer.Bands];
        int n = (int)(seconds * 48000), packet = 480;
        for (int i = 0; i < n; i += packet)
        {
            for (int j = 0; j < packet; j++) a.Push((float)sound(from + (i + j) / 48000.0));
            a.Analyze(bands, packet / 48000.0);
        }
        return bands;
    }

    [Scenario("the visualizer reads frequencies: a bass note lifts the left bars, a high one the right, silence none")]
    public static void SpectrumFollowsFrequencies()
    {
        var a = new SpectrumAnalyzer();
        var bass = Listen(a, t => 0.5 * Math.Sin(2 * Math.PI * 60 * t));
        float b0 = SpectrumAnalyzer.Bar(bass, 0, 5), b4 = SpectrumAnalyzer.Bar(bass, 4, 5);
        True(b0 > 0.6f && b4 < 0.1f, $"60 Hz: the first bar up ({b0:0.00}), the last down ({b4:0.00})");
        var treble = Listen(a, t => 0.2 * Math.Sin(2 * Math.PI * 9000 * t));
        float t0 = SpectrumAnalyzer.Bar(treble, 0, 5), t4 = SpectrumAnalyzer.Bar(treble, 4, 5);
        True(t4 > 0.6f && t0 < 0.1f, $"9 kHz: the last bar up ({t4:0.00}), the first down ({t0:0.00})");
        var mid = Listen(a, t => 0.3 * Math.Sin(2 * Math.PI * 800 * t));
        int top = Enumerable.Range(0, 5).OrderByDescending(i => SpectrumAnalyzer.Bar(mid, i, 5)).First();
        Eq(2, top, "800 Hz: the middle bar");
        var quiet = Listen(a, _ => 0, 0, 0.1);
        True(quiet.All(v => v == 0), "silence: every bar at rest");
    }

    [Scenario("the visualizer follows a beat: the kick moves the bass, the hi-hat the treble, each on its own")]
    public static void SpectrumFollowsABeat()
    {
        var a = new SpectrumAnalyzer();
        var rng = new Random(7);
        double Kick(double t) { double f = t % 0.5; return 0.8 * Math.Exp(-f * 18) * Math.Sin(2 * Math.PI * (55 + 60 * Math.Exp(-f * 30)) * f); }
        double Hat(double t) { double f = (t + 0.25) % 0.5; return 0.15 * Math.Exp(-f * 60) * (rng.NextDouble() * 2 - 1); }
        double Song(double t) => Kick(t) + Hat(t);
        Listen(a, Song, 0, 2);   // a couple of seconds in: the levels have settled
        var onKick = Listen(a, Song, 2.0, 0.03);
        var onHat = Listen(a, Song, 2.03, 0.25);
        float kickLow = SpectrumAnalyzer.Bar(onKick, 0, 5), kickHigh = SpectrumAnalyzer.Bar(onKick, 4, 5);
        float hatLow = SpectrumAnalyzer.Bar(onHat, 0, 5), hatHigh = SpectrumAnalyzer.Bar(onHat, 4, 5);
        True(kickLow > 0.6f, $"on the kick the bass bar is up ({kickLow:0.00})");
        True(hatHigh > 0.5f, $"on the hat the treble bar is up ({hatHigh:0.00})");
        True(hatLow < kickLow - 0.3f, $"and the bass has fallen back between kicks ({kickLow:0.00} then {hatLow:0.00})");
        True(kickHigh < hatHigh - 0.3f, $"the treble waits for the hat ({kickHigh:0.00} then {hatHigh:0.00})");
    }

    [Scenario("the media's spectrum is eased like a meter, kept its size under a chime, and gone while paused or uncaptured")]
    public static void MediaSpectrumEased()
    {
        var clock = new FakeClock();
        var song = Playing("Spotify", "Spotify.exe");
        var raw = new float[SpectrumAnalyzer.Bands];
        float duck = 1;
        var ms = new MediaService(clock, null) { AppPeak = _ => 0.5f, OutputPeak = () => 0.5f, AppSpectrum = _ => raw, Ducked = () => duck };
        ms.Current = song;
        Eq(0f, ms.Spectrum[0], "silent at first");
        raw[0] = 0.9f;
        clock.Now += 1 / 60.0;
        float rise = ms.Spectrum[0];
        True(rise > 0.3f && rise < 0.9f, $"rises quickly, not in one jump ({rise:0.00})");
        clock.Now += 0.2; float up = ms.Spectrum[0];
        True(up > 0.88f, $"and gets there ({up:0.00})");
        raw[0] = 0;
        clock.Now += 1 / 60.0; float fall = ms.Spectrum[0];
        True(fall > 0.7f, $"falls back slower than it rose ({fall:0.00})");
        clock.Now += 1; raw[0] = 0.5f; ms.Spectrum.ToString();
        clock.Now += 1;
        float plain = ms.Spectrum[0];
        duck = 0.3f; raw[0] = 0.5f - 20 * MathF.Log10(1 / 0.3f) / SpectrumAnalyzer.RangeDb;   // the chime turned it down 10 dB
        clock.Now += 1;
        float ducked = ms.Spectrum[0];
        True(Math.Abs(plain - ducked) < 0.02f, $"turned down under a chime it reads as it was ({plain:0.00} then {ducked:0.00})");
        song.Playing = false;
        Eq(null, ms.Spectrum, "paused: no spectrum (the bars lie still)");
        song.Playing = true; ms.AppSpectrum = _ => null;
        Eq(null, ms.Spectrum, "not captured: none, and the bars follow the loudness as before");
    }

    [Scenario("the waveform's bars stand for frequencies: bass on the left, treble on the right")]
    public static void WaveformBarsFromSpectrum()
    {
        var bands = new float[SpectrumAnalyzer.Bands];
        for (int k = 0; k < SpectrumAnalyzer.Bands / 5; k++) bands[k] = 1;   // only the bass (the first bar's bands)
        var box = new Box(0, 0, 22, 16);
        float left = Paint.SpectrumBarHeight(box, SpectrumAnalyzer.Bar(bands, 0, 5)), right = Paint.SpectrumBarHeight(box, SpectrumAnalyzer.Bar(bands, 4, 5));
        True(left > 15 && right < 4, $"the bass bar full ({left:0.0}), the treble a dot ({right:0.0})");
    }

    [Scenario("the Store version asks for a review once a month at a random moment, never in its first days, never in the GitHub version")]
    public static void ReviewAskedMonthly()
    {
        string file = Path.Combine(Path.GetTempPath(), $"isola-review-{Guid.NewGuid():N}.json");
        try
        {
            var start = new DateTime(2026, 11, 3, 10, 0, 0);
            var r = new ReviewAsk(file, new Random(1));
            False(r.Due(start), "not on the first day");
            False(r.Due(start.AddDays(2)), "nor in the first three");
            var at = r.At;
            True(at >= start + ReviewAsk.NewFor && at < new DateTime(2026, 12, 1), $"this month's moment is after the first days, within November ({at:u})");
            False(r.Due(at.AddSeconds(-1)), "not before its moment");
            True(r.Due(at.AddSeconds(1)), "due at its moment");
            True(r.Due(at.AddDays(2) < new DateTime(2026, 12, 1) ? at.AddDays(2) : at.AddSeconds(5)), "a moment missed while the PC was off is caught up later in the month");
            r.Asked(at);
            False(r.Due(at.AddSeconds(5)), "asked: not again this month");
            // a restart remembers it
            var again = new ReviewAsk(file, new Random(2));
            False(again.Due(at.AddMinutes(10)), "not after a restart either");
            // December picks its own moment, anywhere in the month
            var dec = new DateTime(2026, 12, 1, 9, 0, 0);
            again.Due(dec);
            True(again.At >= dec && again.At < new DateTime(2027, 1, 1), $"December's moment is in December ({again.At:u})");
            var moments = Enumerable.Range(0, 40).Select(seed =>
            {
                string f = file + seed; var x = new ReviewAsk(f, new Random(seed)); x.Due(new DateTime(2026, 10, 1)); x.Due(dec); var m = x.At; File.Delete(f); return m.Day;
            }).ToList();
            True(moments.Distinct().Count() > 10, $"random days, not the same one every month ({string.Join(",", moments.Distinct().OrderBy(d => d))})");
        }
        finally { File.Delete(file); }
    }

    [Scenario("the review notice: 15 s whatever the alert setting, a click opens the Store, it waits for a quiet moment, and only the Store version shows it")]
    public static void ReviewNotice()
    {
        string file = Path.Combine(Path.GetTempPath(), $"isola-review-{Guid.NewGuid():N}.json");
        try
        {
            var (isl, host, clock) = NewIsland(new Config { AlertSeconds = 2, HoldWhileFocused = true });
            var first = new DateTime(2026, 11, 1, 9, 0, 0);
            var r = new ReviewAsk(file, new Random(3));
            string opened = null;
            Packaging.Override = false;
            r.Due(first);   // first run
            var due = r.At.AddMinutes(1);
            False(r.Tick(isl, due, () => opened = "store"), "the GitHub version never asks");
            Packaging.Override = true;
            var media = Music(clock); isl.Svc.Media = media;
            False(r.Tick(isl, due, () => opened = "store"), "music playing with notices held: it waits");
            isl.Svc.Media = null; clock.Advance(0.5, isl);
            isl.Alert(new Alert { Key = "n1", Kind = "notification", Title = "Hi", Subtitle = "Messages", Seconds = 5 });
            clock.Advance(0.3, isl);
            False(r.Tick(isl, due, () => opened = "store"), "a notification on screen: it waits");
            clock.Advance(6, isl);
            True(r.Tick(isl, due.AddMinutes(1), () => opened = "store"), "a quiet moment: it asks");
            clock.Advance(0.3, isl);
            Eq("review", isl.CurrentAlert?.Key, "the notice is on screen");
            Eq("Enjoying Isola?", isl.CurrentAlert.Title, "asks");
            clock.Advance(13, isl);
            Eq("review", isl.CurrentAlert?.Key, "still there after 13 s, though alerts are set to 2 s");
            clock.Advance(3, isl);
            True(isl.Mode != Mode.Alert, "gone after 15 s");
            False(r.Tick(isl, due.AddMinutes(2), () => opened = "store"), "once a month");
            // a click opens the Store (next month's ask)
            var r2 = new ReviewAsk(file + "2", new Random(4));
            r2.Due(first); r2.Tick(isl, r2.At.AddMinutes(1), () => opened = "store");
            clock.Advance(0.3, isl);
            Eq("review", isl.CurrentAlert?.Key, "shown");
            isl.MouseDown(450, 30); isl.MouseUp(450, 30); clock.Advance(0.3, isl);
            Eq("store", opened, "a click opened the Store");
            True(isl.Mode != Mode.Alert, "and dismissed it");
            // other notices still only go away when clicked
            opened = null;
            isl.Alert(new Alert { Key = "n2", Kind = "notification", Title = "Hi", Subtitle = "Messages", Seconds = 5 });
            clock.Advance(0.3, isl);
            isl.MouseDown(450, 30); isl.MouseUp(450, 30); clock.Advance(0.3, isl);
            Eq(null, opened, "nothing else opens");
            Eq(ReviewAsk.StoreReview, "ms-windows-store://review/?ProductId=9NW22R7PVDQT", "Isola Notch's Store page");
        }
        finally { Packaging.Override = null; File.Delete(file); File.Delete(file + "2"); }
    }

    const string ReleaseBody = "### Added\r\n\r\n- A **what's new** popup in [About](https://example.com) with `code`\r\n  that wraps onto a second line.\r\n- Another one.\r\n\r\n### Fixed\r\n\r\n- A fix.\r\n\r\n### VirusTotal\r\n\r\n2 of 71 security vendors flagged `IsolaSetup.exe`. [Full report](https://www.virustotal.com/x)\r\n\r\n- Bkav: W32.Malware\r\n\r\n---\r\nDownload **IsolaSetup.exe** below.\r\n\r\nsha256: abc";

    static string ReleasesJson(params (string tag, string body, bool draft)[] r) =>
        new System.Text.Json.Nodes.JsonArray(r.Select(x => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
        {
            ["tag_name"] = x.tag, ["body"] = x.body, ["draft"] = x.draft, ["prerelease"] = false, ["published_at"] = "2026-11-21T12:00:00Z",
        }).ToArray()).ToJsonString();

    [Scenario("release notes: only the changelog of each GitHub release, as plain words (no VirusTotal, downloads or checksum), drafts left out")]
    public static void ReleaseNotesAreTheChangelog()
    {
        var list = ReleaseNotes.Parse(ReleasesJson(("v1.9.0", ReleaseBody, false), ("v1.8.9", "### Fixed\n\n- Hidden.", true), ("v1.8.2", "### Fixed\n\n- Older.", false)));
        Eq(2, list.Count, "the draft is left out");
        Eq("1.9.0", list[0].Version, "newest first, without the v");
        Eq(2, list[0].Sections.Count, "Added and Fixed, not VirusTotal");
        Eq("Added", list[0].Sections[0].Heading, "the first section");
        Eq("A what's new popup in About with code that wraps onto a second line.", list[0].Sections[0].Items[0], "links, bold and code marks taken out, the wrapped line joined");
        Eq(2, list[0].Sections[0].Items.Count, "two additions");
        Eq("A fix.", list[0].Sections[1].Items.Single(), "the fix");
        True(list.SelectMany(r => r.Sections).SelectMany(x => x.Items).All(t => !t.Contains("Bkav") && !t.Contains("sha256") && !t.Contains("Download")), "nothing from below the changelog");
        Eq(new DateTime(2026, 11, 21, 12, 0, 0), list[0].Date, "its date");
    }

    [Scenario("release notes load from GitHub when asked, once in ten minutes, and say so when GitHub can't be reached")]
    public static void ReleaseNotesLoad()
    {
        Ui.Reset();
        var clock = new FakeClock(); Ui.Clock = clock;
        var gh = new FakeGitHub { ReleasesJson = ReleasesJson(("v1.9.0", ReleaseBody, false)) };
        var notes = new ReleaseNotes(clock, gh);
        Eq(null, notes.Releases, "nothing fetched until asked");
        Eq(0, gh.Requests.Count, "no request in the background");
        notes.LoadAsync().Wait();
        Eq("1.9.0", notes.Releases?[0].Version, "loaded");
        True(gh.Requests.Single().StartsWith("/repos/Scriptily/isola-notch/releases"), "from the project's releases");
        notes.LoadAsync().Wait();
        Eq(1, gh.Requests.Count, "opened again a moment later: not fetched again");
        clock.Now += 601;
        notes.LoadAsync().Wait();
        Eq(2, gh.Requests.Count, "ten minutes on: fetched again (an edited note shows)");
        var down = new ReleaseNotes(clock, new FakeHa { Status = System.Net.HttpStatusCode.ServiceUnavailable });
        down.LoadAsync().Wait();
        True(down.Error != null && down.Releases == null, $"unreachable: says why ({down.Error})");
    }
}
