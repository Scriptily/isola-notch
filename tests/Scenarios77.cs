using System.Net;
using Isola.App;
using Isola.Services;

namespace Isola.Tests;

/// <summary>The feedback hub down or out of reach, which isn't the same as paused: nothing is lost, nothing is claimed, and nobody waits a day for it.</summary>
public static partial class Scenarios
{
    const string CloudflarePage = "<!DOCTYPE html><html><head><title>Worker exceeded resource limits | Cloudflare</title></head><body>Error 1102</body></html>";
    static Feedback.Result SendIdea(Feedback fb) => fb.SendAsync(Url, FeedbackKind.Feature, "Calendar in the island", "Show my next meeting under the clock.", "1.21.1", "10.0.26100", false, null).GetAwaiter().GetResult();

    [Scenario("the feedback hub down: an error page, a quota refusal, a Wi-Fi sign-in page or no answer is never a report sent, never a day's wait and never \"paused\"; it can be sent as soon as the hub is back")]
    public static void FeedbackHubDown()
    {
        foreach (var (what, set) in new (string, Action<FakeRelay>)[]
        {
            ("offline", r => r.Fail = true),
            ("Cloudflare can't run the Worker", r => r.Instead = (HttpStatusCode.ServiceUnavailable, CloudflarePage)),
            ("over the day's quota (error 1027, a 429)", r => r.Instead = (HttpStatusCode.TooManyRequests, CloudflarePage)),
            ("flooded: the hub's own Slow down", r => r.Instead = (HttpStatusCode.TooManyRequests, "{\"message\":\"Slow down.\"}")),
            ("its database down", r => r.Instead = (HttpStatusCode.InternalServerError, "{\"message\":\"Something went wrong.\"}")),
            ("a sign-in page answering 200 to everything", r => r.Instead = (HttpStatusCode.OK, "<html>Welcome to the hotel</html>")),
            ("JSON that isn't the hub's", r => r.Instead = (HttpStatusCode.OK, "[1]")),
            ("a bare value", r => r.Instead = (HttpStatusCode.OK, "\"ok\"")),
        })
        {
            var (fb, relay, _, _, file) = NewFeedback();
            try
            {
                set(relay);
                True(fb.CheckPausedAsync(Url).Result, what + ": asked");
                Eq(false, fb.Paused, what + ": not paused");
                True(fb.Unreachable, what + ": unreachable");
                False(fb.CheckPausedAsync(Url).Result, what + ": not asked again on every frame");

                var r = SendIdea(fb);
                False(r.Ok, what + ": not sent");
                True(r.Error.Contains("feedback service") && !r.Error.Contains("tomorrow") && !r.Error.Contains("<"), what + ": says it's the service: " + r.Error);
                Eq(TimeSpan.Zero, fb.Wait, what + ": no day to wait");
                Eq(0, fb.Reports.Count, what + ": no report claimed");
                False(fb.HasSent, what + ": nothing counted as sent");
                Eq(null, fb.Problem("Calendar in the island", "Show my next meeting under the clock."), what + ": it can be tried again");
                False(fb.RefreshHistoryAsync(Url).Result, what + ": no list");
                Eq(null, fb.History, what + ": and not an empty one");

                relay.Fail = false; relay.Instead = null;
                True(SendIdea(fb).Ok, what + ": sent once it's back");
                False(fb.Unreachable, what + ": reached");
                Eq(1, fb.Reports.Count, what + ": one report");
            }
            finally { File.Delete(file); }
        }
    }

    [Scenario("the hub's own daily limit still waits, for as long as the hub says; its ceiling for everyone, or an answer that never comes, doesn't make a person wait a day")]
    public static void FeedbackHubLimits()
    {
        var (fb, relay, _, advance, file) = NewFeedback();
        try
        {
            relay.Code = HttpStatusCode.TooManyRequests; relay.Message = "Feedback is busy right now. Try again tomorrow.";
            Eq("Feedback is busy right now. Try again tomorrow.", SendIdea(fb).Error, "everyone's ceiling: the hub's words");
            Eq(TimeSpan.Zero, fb.Wait, "but nothing sent, so nothing to thank for or wait out");
            relay.Message = "Thanks, you sent feedback in the last day. Try again tomorrow."; relay.WaitMs = 3 * 3600_000;
            SendIdea(fb);
            Eq(3.0, Math.Round(fb.Wait.TotalHours, 3), "this person's: exactly what's left of their day");
            advance(3.01);
            Eq(TimeSpan.Zero, fb.Wait, "and over on time");
        }
        finally { File.Delete(file); }
    }

    [Scenario("the hub hanging: whether feedback is open is given up on in seconds, not the half minute a report may take")]
    public static void FeedbackStatusGivesUp()
    {
        True(Feedback.StatusWait <= TimeSpan.FromSeconds(8), "short: the page is waiting");
        var (fb, relay, _, _, file) = NewFeedback();
        try
        {
            relay.Hold = new SemaphoreSlim(0);
            var ask = fb.CheckPausedAsync(Url);
            True(ask.Wait(Feedback.StatusWait + TimeSpan.FromSeconds(3)), "given up on");
            True(fb.Unreachable && fb.Paused == false, "as unreachable");
        }
        finally { File.Delete(file); }
    }

    [Scenario("the hub answering something that isn't the list keeps what was told, so an outage isn't followed by old news; an outage is looked past in half an hour, not six")]
    public static void FeedbackNewsAcrossAnOutage()
    {
        var (fb, relay, clock, advance, file) = NewFeedback();
        try
        {
            SendIdea(fb);
            long n = fb.Reports[^1]; DateTime sent = clock();
            relay.Mine.Add(HubReport(n, sent, sent, "closed", "fixed", "Thanks!"));
            advance(1);
            Eq(1, Refresh(fb).Count, "told it's fixed");
            relay.Instead = (HttpStatusCode.OK, "{}");
            False(fb.RefreshHistoryAsync(Url).Result, "an answer without a list isn't an empty list");
            Eq(0, fb.TakeNews().Count, "no news in it"); True(fb.ToldForTest(n), "and what was told is remembered");
            Eq(1, fb.History.Count, "the last list stays");
            relay.Instead = null;
            Eq(0, Refresh(fb).Count, "back: not told again");
            Eq(Feedback.NewsAgain, fb.NextLook(false), "unreachable: again in half an hour");
            Eq(Feedback.NewsEvery, fb.NextLook(true), "reached: in a few hours");
        }
        finally { File.Delete(file); }
    }

    [Scenario("Settings -> Feedback with the hub down: it says so before anyone writes, apart from paused; the form works, a failed send keeps every word (also across a restart), and Try again clears the notice")]
    public static void FeedbackPageHubDown()
    {
        var (fb, relay, clock, advance, file) = NewFeedback();
        try
        {
            void Answered(SettingsRig g) { g.Frame(); for (int i = 0; i < 400 && (fb.Checking || fb.Fetching); i++) { Thread.Sleep(5); g.Frame(); } Thread.Sleep(20); g.Frames(3); }
            using (var rig = new SettingsRig(new Hub { Feedback = fb }))
            {
                relay.Instead = (HttpStatusCode.ServiceUnavailable, CloudflarePage);
                rig.W.OpenForTest(); rig.W.GoTo("Feedback"); Answered(rig); rig.Frames(30);
                True(rig.Has("fb:again"), "the page says it can't reach the service");
                False(rig.Has("fb:recheck") || rig.Has("fb:paused"), "which isn't the paused notice");
                True(rig.Has("f:fbsub") && rig.Has("f:fbtext"), "and the form is there to write in");
                rig.Shot("feedback-down");
                rig.W.SetFieldForTest("fbsub", "Calendar in the island");
                rig.W.SetFieldForTest("fbtext", "Show my next meeting under the clock.");

                // a minute into writing it asks again, slowly: the form doesn't turn into a spinner under the person's hands
                relay.Instead = null; relay.Hold = new SemaphoreSlim(0);
                int asks = relay.StatusAsks; advance(2 / 60.0);
                rig.Frames(3); for (int i = 0; i < 200 && relay.StatusAsks == asks; i++) { Thread.Sleep(5); rig.Frame(); }
                True(fb.Checking, "asking again");
                rig.Frames(10); True(rig.Has("f:fbtext"), "the form stays while it asks");
                relay.Hold.Release(); Answered(rig); relay.Hold = null;
                False(rig.Has("fb:again"), "it answers: the notice goes by itself");
                asks = relay.StatusAsks; rig.Frames(120); Eq(asks, relay.StatusAsks, "and it isn't asked on every frame");

                // down again as it's sent: the words stay, and nothing appears over the form to move it
                relay.Fail = true;
                rig.W.UxForTest.Find("fb:send").Click();
                for (int i = 0; i < 400 && !fb.Unreachable; i++) { Thread.Sleep(5); rig.Frame(); }
                rig.Frames(90); rig.Shot("feedback-send-failed");
                True(rig.Has("fb:send"), "it can be sent again");
                Eq(0, rig.W.ConfettiForTest, "nothing to celebrate");
                False(rig.Has("fb:again"), "no notice pushed in above what's being written");
            }

            // Isola restarted while it's still down: it's all there, and Try again brings the page back
            fb = new Feedback(file, relay, clock);
            using (var rig = new SettingsRig(new Hub { Feedback = fb }))
            {
                Eq(new Feedback.Written(FeedbackKind.Feature, "Calendar in the island", "Show my next meeting under the clock."), fb.Draft, "kept");
                rig.W.OpenForTest(); rig.W.GoTo("Feedback"); Answered(rig); rig.Frames(30);
                True(rig.Has("fb:again") && rig.Has("fb:send"), "the notice, and the button ready: the words are back in the form");
                rig.Shot("feedback-down-kept"); rig.Width = 760; rig.Frames(2); rig.Shot("feedback-down-narrow"); rig.Width = 920;
                relay.Fail = false;
                rig.W.UxForTest.Find("fb:again").Click(); Answered(rig); rig.Frames(90);
                False(rig.Has("fb:again"), "reached: the notice goes");
                rig.W.UxForTest.Find("fb:send").Click();
                for (int i = 0; i < 400 && fb.Reports.Count == 0; i++) { Thread.Sleep(5); rig.Frame(); }
                Eq("Show my next meeting under the clock.", (string)relay.Bodies[^1]["text"], "sent, every word");
                rig.Frames(5); rig.W.Close();
            }
            Eq(null, new Feedback(file, relay, clock).Draft, "and nothing kept once it's sent");
        }
        finally { File.Delete(file); }
    }
}
