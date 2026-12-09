using Isola.App;
using Isola.Services;

namespace Isola.Tests;

/// <summary>Settings drawn off screen: what its search lists, and the Feedback page's answer about whether it's open.</summary>
public static partial class Scenarios
{
    const float SetW = 920 - 220, SetH = 680;

    /// <summary>The real Settings page, drawn into a bitmap: no window, no App (the parts that need one draw a stand-in).</summary>
    sealed class SettingsRig : IDisposable
    {
        public readonly SettingsWindow W;
        public readonly Offscreen Off = new(920, 720);
        public readonly FakeClock Clock = new();
        public Config Cfg;
        public SettingsRig(Hub hub, Config cfg = null)
        {
            Ui.Reset(); Ui.Clock = Clock;
            Cfg = cfg ?? new Config();
            W = new SettingsWindow(null, hub, () => Cfg, c => Cfg = c);
            W.OpenForTest();
        }
        /// <summary>A frame: posted work runs (answers from the network), the page is drawn, its springs move on.</summary>
        public void Frame(double dt = 1 / 60.0)
        {
            Ui.Drain();
            Clock.Now += dt;
            Off.Draw(_ => W.DrawForTest(Off.Ctx, 920, SetH));
            W.UxForTest.Step(dt);
        }
        public void Frames(int n) { for (int i = 0; i < n; i++) Frame(); }
        public bool Has(string zone) => W.UxForTest.Find(zone) != null;
        /// <summary>For eyeballing a change: the page saved where ISOLA_SHOTS points (nothing otherwise).</summary>
        public void Shot(string name) { if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir) Off.SavePng(Path.Combine(dir, name + ".png")); }
        public void Dispose() => Off.Dispose();
    }

    [Scenario("the settings search lists only what can be set: no sponsor link, no tool versions or folders to open, nothing from the Feedback form; a page named like the search is offered to go to")]
    public static void SearchListsOnlySettings()
    {
        var (fbs, _, _, _, file) = NewFeedback();
        using var rig = new SettingsRig(new Hub { Feedback = fbs });
        for (int i = 0; i < 200 && fbs.Checking; i++) Thread.Sleep(5);
        try { SearchOnlySettings(rig); } finally { File.Delete(file); }
    }

    static void SearchOnlySettings(SettingsRig rig)
    {
        List<string> Hits(string q) { rig.W.TypeSearchForTest(q); rig.Frames(2); return rig.W.HitsForTest; }

        True(Hits("glow").Count > 0, "settings are still found");
        False(Hits("sponsor").Contains("sponsor"), "Support Isola is a link out, not a setting");
        False(Hits("support isola").Contains("sponsor"), "by its title either");
        var log = Hits("log file");
        False(log.Contains("log") || log.Contains("folder"), "files and folders to open aren't settings");
        False(Hits("captures folder").Contains("capfolder"), "nor the captures folder");
        False(Hits("preview popups").Contains("preview"), "nor a preview");
        False(Hits("entities filter").Contains("hafilter"), "nor the filter for Home Assistant's list");
        var fb = Hits("attach logs");
        False(fb.Contains("fblogs") || fb.Contains("fbkind") || fb.Contains("fbid"), "nor the Feedback form");
        Eq("Feedback", SettingsWindow.Sections[SettingsWindow.SearchPages("feedback")[0]].name, "\"feedback\" offers its page");
        Eq("Feedback", SettingsWindow.Sections[SettingsWindow.SearchPages("bug")[0]].name, "as does \"bug\"");
        True(SettingsWindow.SearchPages("logs").Select(i => SettingsWindow.Sections[i].name).Contains("About & Logs"), "\"logs\" offers About & Logs, where the log is");
        Hits("feedback"); rig.Shot("search-feedback");
        True(rig.Has("page:" + Array.FindIndex(SettingsWindow.Sections, s => s.name == "Feedback")), "the page is a link in the results");
    }

    [Scenario("Settings asks whether feedback is open every time it opens: paused or resumed while it was closed, the Feedback page knows, with a spinner (not the old answer) while it asks")]
    public static void FeedbackStatusAskedOnEveryOpen()
    {
        var (fb, relay, _, _, file) = NewFeedback();
        try
        {
            var hub = new Hub { Feedback = fb };
            using var rig = new SettingsRig(hub);
            rig.W.GoTo("Feedback");
            for (int i = 0; i < 200 && fb.Checking; i++) { Thread.Sleep(5); rig.Frame(); }
            rig.Frames(2);
            Eq(false, fb.Paused, "open");
            True(rig.Has("f:fbsub"), "the form shows");

            // paused while Settings was closed; it opens again, and the answer is slow to come
            relay.Paused = true;
            relay.Hold = new SemaphoreSlim(0);
            int asked = relay.StatusAsks;
            rig.W.OpenForTest();
            for (int i = 0; i < 200 && relay.StatusAsks == asked; i++) Thread.Sleep(5);
            Eq(asked + 1, relay.StatusAsks, "asked again on opening, though the last answer was seconds old");
            rig.Frames(2); rig.Shot("feedback-asking");
            False(rig.Has("f:fbsub"), "while it asks: not the form it had before");
            False(rig.Has("fb:recheck"), "nor a notice yet");
            relay.Hold.Release();
            for (int i = 0; i < 200 && fb.Checking; i++) { Thread.Sleep(5); rig.Frame(); }
            rig.Frames(2);
            Eq(true, fb.Paused, "paused");
            True(rig.Has("fb:recheck") && !rig.Has("f:fbsub"), "the paused notice, and no form");

            // resumed: the next open unlocks it
            relay.Paused = false; relay.Hold = null;
            rig.W.OpenForTest();
            for (int i = 0; i < 200 && (fb.Checking || fb.Paused == true); i++) { Thread.Sleep(5); rig.Frame(); }
            rig.Frames(2);
            True(rig.Has("f:fbsub") && !rig.Has("fb:recheck"), "resumed: the form again");

            // a search while it's paused: no slices of the notice, the page offered instead
            relay.Paused = true; rig.W.OpenForTest();
            for (int i = 0; i < 200 && (fb.Checking || fb.Paused != true); i++) { Thread.Sleep(5); rig.Frame(); }
            rig.W.TypeSearchForTest("feedback"); rig.Frames(2);
            Eq(0, rig.W.HitsForTest.Count, "nothing from the page listed as a setting");
            False(rig.Has("fb:recheck"), "and none of its notice drawn into the results");
        }
        finally { File.Delete(file); }
    }
}
