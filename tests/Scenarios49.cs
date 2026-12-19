using System.Net;
using System.Text.Json.Nodes;
using Isola.Services;
using Isola.App;

namespace Isola.Tests;

/// <summary>What became of the reports sent from here: the list, and news of a change once it has stood a while.</summary>
public static partial class Scenarios
{
    static long Ms(DateTime t) => new DateTimeOffset(t).ToUnixTimeMilliseconds();

    static JsonObject HubReport(long n, DateTime sent, DateTime changed, string status = "open", string reason = null, string reply = null, bool planned = false, string subject = "Pomodoro mode for the timer") => new()
    {
        ["number"] = n, ["kind"] = "feature", ["subject"] = subject, ["status"] = status, ["created_at"] = Ms(sent),
        ["closed_at"] = status == "closed" ? Ms(changed) : null, ["reason"] = reason, ["reply"] = reply, ["planned"] = planned, ["changed_at"] = Ms(changed),
    };

    static List<Feedback.Mine> Refresh(Feedback fb)
    {
        True(fb.RefreshHistoryAsync(Url).GetAwaiter().GetResult(), "the list was read");
        return fb.TakeNews();
    }

    [Scenario("the About page reads Isola's memory use once a second, not on every frame (each read snapshots every process, about 7 ms, and a scroll down the page missed refreshes)")]
    public static void AboutMemoryReadOncePerSecond()
    {
        using var rig = new SettingsRig(new Hub());
        rig.W.GoTo("About");
        rig.Frames(2);
        int before = rig.W.MemReadsForTest;
        rig.Frames(30);   // half a second of scrolling at 60 frames a second
        Eq(before, rig.W.MemReadsForTest, "no new read within the second");
        rig.Frames(40);
        Eq(before + 1, rig.W.MemReadsForTest, "one more after it");
    }

    [Scenario("a report deleted on the hub leaves the list quietly: no notice, gone from Settings' list, and what was told of it forgotten, so a later report given the same number isn't news of a reopen")]
    public static void FeedbackDeletedQuietly()
    {
        var (fb, relay, clock, advance, file) = NewFeedback();
        try
        {
            fb.SendAsync(Url, FeedbackKind.Feature, "Pomodoro mode for the timer", "A 25/5 loop with a different bell for breaks.", "1.12", "10.0.26100", false, null).GetAwaiter().GetResult();
            long n = fb.Reports[^1];
            DateTime sent = clock();
            relay.Mine.Add(HubReport(n, sent, sent));
            relay.Mine.Add(HubReport(5101, sent.AddDays(-30), sent.AddDays(-20), "closed", "fixed", "Fixed in 1.10."));
            Eq(0, Refresh(fb).Count, "both as they were: no news");
            Eq(2, fb.History.Count, "both listed");

            // the old one deleted, ours closed with a reply
            relay.Mine.RemoveAt(1);
            relay.Mine[0] = HubReport(n, sent, clock(), "closed", "fixed", "Fixed, thanks.");
            advance((Feedback.Settle + TimeSpan.FromMinutes(1)).TotalHours);
            var news = Refresh(fb);
            Eq(1, news.Count, "one piece of news");
            Eq(n, news[0].Number, "ours, closed: nothing about the deleted one");
            False(fb.History.Any(r => r.Number == 5101), "the deleted one is off the list");
            False(fb.ToldForTest(5101), "and forgotten");

            // ours deleted too: an empty list, nothing said
            relay.Mine.Clear();
            advance(20 / 60.0);
            Eq(0, Refresh(fb).Count, "deleted: no news");
            Eq(0, fb.History.Count, "the list is empty");
            False(fb.ToldForTest(n), "and what was told of it forgotten");

            // a new report that happens to get the same number, open: not a reopen of the old one
            relay.Mine.Add(HubReport(n, clock(), clock()));
            advance((Feedback.Settle + TimeSpan.FromMinutes(1)).TotalHours);
            Eq(0, Refresh(fb).Count, "a new open report under the old number isn't news");
        }
        finally { File.Delete(file); }
    }

    [Scenario("feedback news: a status is told once it has stood ten minutes, only the latest of several, never a close undone within them, a reopen or a later reply is news, and what was told survives a restart")]
    public static void FeedbackStatusNews()
    {
        var (fb, relay, clock, advance, file) = NewFeedback();
        try
        {
            True(!fb.HasSent, "nothing sent, nothing to ask about");
            fb.SendAsync(Url, FeedbackKind.Feature, "Pomodoro mode for the timer", "A 25/5 loop with a different bell for breaks.", "1.12", "10.0.26100", false, null).GetAwaiter().GetResult();
            long n = fb.Reports[^1];
            True(fb.HasSent, "sent");
            DateTime sent = clock();
            relay.Mine.Add(HubReport(n, sent, sent));
            Eq(0, Refresh(fb).Count, "open, as sent: no news");
            Eq((string)relay.MineAsks[^1]["verifier"], Feedback.VerifierFrom(TestMachine), "asks with the verifier, never the machine's ID");
            Eq("isola", (string)relay.MineAsks[^1]["app"], "for this app");
            Eq("Pomodoro mode for the timer", fb.History[0].Subject, "the list has it");

            // closed by mistake and reopened a minute later (the X key on the hub): nothing, then or later
            advance(1);
            relay.Mine[0] = HubReport(n, sent, clock(), "closed", "done");
            Eq(0, Refresh(fb).Count, "just closed: not yet");
            True(fb.NextSettled() is DateTime due && Math.Abs((due - clock()).TotalMinutes - 10) < 0.01, "looks again when it will have stood ten minutes");
            advance(1 / 60.0);
            relay.Mine[0] = HubReport(n, sent, clock());
            Eq(0, Refresh(fb).Count, "reopened: not news");
            advance(1);
            Eq(0, Refresh(fb).Count, "and never: it ended where they last saw it");
            True(fb.NextSettled() == null, "nothing left to look again for");

            // closed, then the reason changed and a reply added within minutes: told once, as it ended up
            relay.Mine[0] = HubReport(n, sent, clock(), "closed", "done");
            advance(3 / 60.0);
            relay.Mine[0] = HubReport(n, sent, clock(), "closed", "fixed", "Thanks! This is fixed in the next update.");
            Eq(0, Refresh(fb).Count, "still settling");
            advance(9 / 60.0);
            Eq(0, Refresh(fb).Count, "nine minutes after the last change: still settling");
            advance(2 / 60.0);
            var news = Refresh(fb);
            Eq(1, news.Count, "told once it stood");
            Eq("Fixed", news[0].Label, "the latest reason");
            Eq("Thanks! This is fixed in the next update.", news[0].Reply, "with the reply");
            Eq(0, Refresh(fb).Count, "and only once");

            // a restart remembers what was told
            var again = new Feedback(file, relay, clock);
            Eq(0, Refresh(again).Count, "not told again after a restart");

            // the reply edited later is news; the same text again isn't
            advance(1);
            relay.Mine[0] = HubReport(n, sent, clock(), "closed", "fixed", "Fixed in 1.13, out today.");
            advance(11 / 60.0);
            news = Refresh(again);
            Eq(1, news.Count, "a new reply is news");
            relay.Mine[0] = HubReport(n, sent, clock(), "closed", "fixed", "Fixed in 1.13, out today.");
            advance(11 / 60.0);
            Eq(0, Refresh(again).Count, "the same reply, touched again, isn't");

            // reopened for real: told it's open again
            relay.Mine[0] = HubReport(n, sent, clock());
            advance(11 / 60.0);
            news = Refresh(again);
            Eq(1, news.Count, "reopened and left open is news");
            Eq("Open", news[0].Label, "as open");

            // planned is news, and so is it being closed afterwards as not planned
            relay.Mine[0] = HubReport(n, sent, clock(), planned: true);
            advance(11 / 60.0);
            news = Refresh(again);
            Eq("Planned", news.Single().Label, "planned");
            relay.Mine[0] = HubReport(n, sent, clock(), "closed", "not-planned", planned: true);
            advance(11 / 60.0);
            Eq("Not planned", Refresh(again).Single().Label, "closed wins over the planned tag");

            // the hub unreachable: the last list stays, nothing is said
            relay.Fail = true;
            True(!again.RefreshHistoryAsync(Url).GetAwaiter().GetResult(), "couldn't reach it");
            Eq(1, again.History.Count, "the last list kept");
            Eq(0, again.TakeNews().Count, "and no news from it");
        }
        finally { File.Delete(file); }
    }

    [Scenario("feedback news, first look: changes from long ago are taken as known, recent ones are told; nothing sent from here or a refusal from the hub means no news")]
    public static void FeedbackStatusFirstLook()
    {
        var (fb, relay, clock, advance, file) = NewFeedback();
        try
        {
            // a computer that sent reports before Isola could tell anyone (another install, an older version)
            DateTime now = clock();
            relay.Mine.Add(HubReport(301, now.AddDays(-40), now.AddDays(-30), "closed", "fixed"));
            relay.Mine.Add(HubReport(302, now.AddDays(-5), now.AddDays(-2), "closed", "duplicate", subject: "Show the weather in Fahrenheit"));
            relay.Mine.Add(HubReport(303, now.AddDays(-20), now.AddDays(-20)));
            var news = Refresh(fb);
            Eq(1, news.Count, "only the recent change");
            Eq(302L, news[0].Number, "the one closed two days ago");
            Eq("Duplicate", news[0].Label, "as a duplicate");
            Eq(3, fb.History.Count, "all three listed");
            Eq(0, Refresh(fb).Count, "told once");

            // once looked at (and after a restart), a report that turns up later (sent from another install) counts from open
            relay.Mine.Add(HubReport(304, now.AddDays(-60), now.AddDays(-50), "closed", "done"));
            Eq(304L, Refresh(new Feedback(file, relay, clock)).Single().Number, "after the first look, every change is news");

            // sending one before the list was ever read doesn't make the old ones news
            var (fb3, relay3, clock3, _, file3) = NewFeedback();
            fb3.SendAsync(Url, FeedbackKind.Bug, "Glow flickers on my second screen", "Moving the pointer between screens makes the glow flicker.", "1.12", "10.0.26100", false, null).GetAwaiter().GetResult();
            relay3.Mine.Add(HubReport(fb3.Reports[^1], clock3(), clock3(), subject: "Glow flickers on my second screen"));
            relay3.Mine.Add(HubReport(305, clock3().AddDays(-40), clock3().AddDays(-30), "closed", "fixed"));
            Eq(0, Refresh(fb3).Count, "the old report stays known after a send");
            File.Delete(file3);

            // the hub refusing (an old hub without the list): the list stays empty, no news, no crash
            var (fb2, relay2, _, _, file2) = NewFeedback();
            relay2.MineCode = HttpStatusCode.NotFound;
            True(!fb2.RefreshHistoryAsync(Url).GetAwaiter().GetResult(), "refused");
            True(fb2.History == null && fb2.TakeNews().Count == 0, "nothing listed, nothing told");
            File.Delete(file2);

            // the same machine's labels for the reasons, and an unknown one read as done
            Eq("Can't reproduce", Feedback.ReasonLabel("cant-reproduce"), "can't reproduce");
            Eq("Done", Feedback.ReasonLabel("someday-new"), "an unknown reason says done");
        }
        finally { File.Delete(file); }
    }
}

public static partial class Scenarios
{
    [Scenario("Settings -> Feedback: sending says thank you with a burst of confetti that's over in 0.7 s, and the list below shows each report's status and the developer's reply, marking what changed")]
    public static void FeedbackPageHistory()
    {
        var (fb, relay, clock, advance, file) = NewFeedback();
        try
        {
            using var rig = new SettingsRig(new Hub { Feedback = fb });
            rig.W.GoTo("Feedback");
            for (int i = 0; i < 200 && fb.Checking; i++) { Thread.Sleep(5); rig.Frame(); }
            rig.Frames(2);
            False(rig.Has("fb:all"), "nothing sent from here: no list");
            Eq(0, relay.MineAsks.Count, "and the hub isn't asked for one");

            // send one; the hub already has two older ones from this computer, one closed with a reply
            DateTime now = clock();
            relay.Mine.Add(HubReport(5101, now.AddDays(-3), now.AddDays(-1), "closed", "fixed", "Thanks! This is fixed in the next update: the timer keeps its place when the island sleeps."));
            relay.Mine.Add(HubReport(5102, now.AddDays(-9), now.AddDays(-8), planned: true, subject: "Show the weather in Fahrenheit"));
            rig.W.SetFieldForTest("fbsub", "Calendar events in the dashboard");
            rig.W.SetFieldForTest("fbtext", "A small next-meeting line under the clock would be great.");
            rig.Frames(2);
            // a slow send that fails: nothing to celebrate, neither while it's out nor once it's back
            relay.HoldSend = new SemaphoreSlim(0); relay.Code = System.Net.HttpStatusCode.InternalServerError;
            rig.W.UxForTest.Find("fb:send").Click();
            rig.Frames(90);
            Eq(0, rig.W.ConfettiForTest, "no confetti while it's still sending");
            relay.HoldSend.Release();
            for (int i = 0; i < 200 && !rig.Has("fb:send"); i++) { Thread.Sleep(5); rig.Frame(); }
            rig.Frames(90);
            True(rig.Has("fb:send"), "it failed: the button is back to try again");
            Eq(0, rig.W.ConfettiForTest, "and no confetti for it");
            relay.HoldSend = null; relay.Code = System.Net.HttpStatusCode.Created;

            rig.W.UxForTest.Find("fb:send").Click();
            for (int i = 0; i < 200 && fb.Reports.Count == 0; i++) { Thread.Sleep(5); rig.Frame(1 / 240.0); }
            relay.Mine.Insert(0, HubReport(fb.Reports[^1], clock(), clock(), subject: "Calendar events in the dashboard"));
            rig.Frames(27 + 10);   // the spinner's short minimum, then 0.15 s into the burst
            rig.Shot("feedback-sent");
            True(rig.W.ThanksFitForTest, "the thank-you fits beside the button");
            rig.Width = 760; rig.Frames(2);   // the narrowest the window goes
            True(rig.W.ThanksFitForTest, "and in the narrowest window, whole (it was cut off mid-word)");
            rig.Width = 920;
            for (int k = 1; k <= 3; k++) { rig.Frames(9); rig.Shot("feedback-sent-" + k); }   // 0.3, 0.45, 0.6 s
            for (int i = 0; i < 200 && (fb.Fetching || fb.History == null); i++) { Thread.Sleep(5); rig.Frame(1 / 240.0); }
            True(fb.History is { Count: 3 }, "the list read back with the new one");
            rig.Frames(40);   // past the burst
            int thrown = rig.W.ConfettiForTest;
            True(thrown > 0, "confetti once it was sent");
            rig.ScrollShot(420, "feedback-history");
            False(rig.Has("fb:all"), "three fit without a Show all");
            for (int i = 0; i < 4; i++) relay.Mine.Add(HubReport(5110 + i, now.AddDays(-20 - i), now.AddDays(-20 - i), subject: "Older idea " + (i + 1)));
            rig.Clock.Now += 61;   // the page reads it again once the last answer is a minute old
            rig.Frames(2);
            for (int i = 0; i < 200 && fb.Fetching; i++) { Thread.Sleep(5); rig.Frame(); }
            rig.Frames(2);
            True(rig.Has("fb:all"), "more than five: Show all");

            // paused: the notice covers the list too, not just the form, and nothing under it can be used or scrolled to
            void Asked() { for (int i = 0; i < 200 && fb.Checking; i++) { Thread.Sleep(5); rig.Frame(); } rig.Frames(2); }
            rig.ScrollShot(0, "feedback-open");
            relay.Paused = true; rig.W.OpenForTest(); Asked();
            rig.Frames(40); rig.Shot("feedback-paused");
            True(rig.Has("fb:paused") && rig.Has("fb:recheck"), "paused: the notice over the page");
            False(rig.Has("fb:all"), "the list is behind it");
            True(rig.W.ContentForTest <= 720, "and the page doesn't scroll to it");
            int read = relay.MineAsks.Count;
            rig.Clock.Now += 61; rig.Frames(2); Asked();
            Eq(read, relay.MineAsks.Count, "no news is read while it can't be seen: it would count as told");
            // asked again by hand: the notice stays up while the answer is on its way
            relay.Paused = false; relay.Hold = new SemaphoreSlim(0);
            rig.Frames(40);
            rig.W.UxForTest.Find("fb:recheck").Click(); rig.Frames(40);
            True(rig.Has("fb:paused") && !rig.Has("fb:recheck"), "checking: still there, its button busy");
            relay.Hold.Release(); Asked(); relay.Hold = null;
            rig.Frames(40);
            True(rig.Has("fb:all") && rig.Has("f:fbsub") && !rig.Has("fb:paused"), "resumed: the form and the list are back");
            // and the same when the answer is back at once, the form there before a burst timed from the press would end
            relay.Paused = true; rig.W.OpenForTest(); Asked(); rig.Frames(40);
            relay.Paused = false;
            rig.W.UxForTest.Find("fb:recheck").Click(); Asked(); rig.Frames(90);
            True(rig.Has("f:fbsub"), "resumed again");
            Eq(thrown, rig.W.ConfettiForTest, "resuming isn't sending: no confetti");

            rig.W.UxForTest.Find("fb:all").Click();
            rig.Frames(2);
            False(rig.Has("fb:all"), "all shown");
        }
        finally { File.Delete(file); }
    }
}

public static partial class Scenarios
{
    [Scenario("the island's feedback notice: one report by its new status in the sender's words, with the developer's reply; several as a count; a click opens Settings -> Feedback")]
    public static void FeedbackNewsNotice()
    {
        DateTime t = new(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc);
        Feedback.Mine M(string kind, string status, string reason = null, string reply = null, bool planned = false) =>
            new(5101, kind, "Pomodoro mode for the timer", status, reason, reply, planned, t.AddDays(-2), t);
        Eq("Fixed, thanks to your report", Alerts.FeedbackHeadline(M("bug", "closed", "fixed")), "fixed");
        Eq("Your report is done", Alerts.FeedbackHeadline(M("bug", "closed", "done")), "a bug, done");
        Eq("Your idea is done", Alerts.FeedbackHeadline(M("feature", "closed", null)), "an idea closed before reasons existed: done");
        Eq("Your idea isn't planned for now", Alerts.FeedbackHeadline(M("feature", "closed", "not-planned")), "not planned");
        Eq("Already on the list", Alerts.FeedbackHeadline(M("feature", "closed", "duplicate")), "a duplicate");
        Eq("We couldn't reproduce your report", Alerts.FeedbackHeadline(M("bug", "closed", "cant-reproduce")), "can't reproduce");
        Eq("Your idea is planned", Alerts.FeedbackHeadline(M("feature", "open", planned: true)), "planned");
        Eq("Your report is open again", Alerts.FeedbackHeadline(M("bug", "open")), "reopened");

        int opened = 0;
        var one = Alerts.FeedbackNews(new[] { M("bug", "closed", "fixed", "Fixed in the next update.") }, () => opened++);
        Eq("Pomodoro mode for the timer", one.Subtitle, "names the report");
        Eq("“Fixed in the next update.”", one.Detail, "with the reply");
        True(one.Opens != null && one.Sound != null && one.Seconds >= 8, "clickable, heard, and long enough to read the reply");
        one.Opens(); Eq(1, opened, "a click opens Settings");
        Eq("", Alerts.FeedbackNews(new[] { M("feature", "open", planned: true) }, () => { }).Detail, "no reply, no third line");
        var many = Alerts.FeedbackNews(new[] { M("bug", "closed", "fixed"), M("feature", "open", planned: true) }, () => opened++);
        Eq("2 updates on your feedback", many.Title, "several at once: a count");
        Eq(one.Key, many.Key, "one notice at a time: a newer one replaces it");

        var (isl, _, clock) = NewIsland();
        using var off = new Offscreen(1000, 400);
        void Step(double s) { for (double d = 0; d < s; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        Step(0.5);
        isl.Alert(one); Step(0.8);
        if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir) off.SavePng(Path.Combine(dir, "feedback-notice.png"));
        isl.Alert(many); Step(0.8);
        if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir2) off.SavePng(Path.Combine(dir2, "feedback-notice-many.png"));
    }
}
