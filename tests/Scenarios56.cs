using Isola.App;
using Isola.Island;
using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    const string SampleScript = """
        Good morning, everyone, and thanks for joining.

        Today I'll walk through the three changes we shipped this week: the faster search, the new calendar, and the quieter notices while you present.

        First, search. It now answers before you finish typing, and it remembers the apps you open most.

        Second, the calendar. Paste your calendar's link once, and the island tells you a few minutes before each meeting, with a button to join it.

        Third, the notices. While you read a script like this one, they wait, and come back together when you're done.

        That's it for today. Questions are welcome, and the notes are in the team folder.
        """;

    [Scenario("the teleprompter's pace: words a minute turned into the script's own scrolling speed")]
    public static void PrompterPace()
    {
        // 260 words over 10 lines of 34 px: 26 words a line; 130 a minute is 5 lines a minute
        True(Math.Abs(34 * 5 / 60.0 - DashboardPage.PxPerSecond(130, 260, 340, 34)) < 1e-9, "5 lines a minute");
        True(Math.Abs(2 * 34 * 5 / 60.0 - DashboardPage.PxPerSecond(260, 260, 340, 34)) < 1e-9, "twice the words, twice the speed");
        Eq(0.0, DashboardPage.PxPerSecond(130, 0, 0, 34), "nothing to read: still");
        var cfg = new Config { PrompterWpm = 999 }; cfg.Normalize();
        Eq(DashboardPage.WpmMax, cfg.PrompterWpm, "a pace from the file is kept in range");
        Eq(130, new Config().PrompterWpm, "130 words a minute to begin with");
    }

    [Scenario("the teleprompter: a 3-2-1, then the script scrolls up under the camera at its pace; Space pauses, arrows scroll and change the pace; it stays open with the pointer away, holds notices (and calls) until it's closed, stops at the end and starts over from there")]
    public static void Prompter()
    {
        var (isl, _, clock) = NewIsland();
        using var off = new Offscreen(1000, 380);
        string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
        void Step(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
        var d = isl.P.Dashboard;

        d.StartPrompter("   ");
        Step(0.6);
        True(d.Prompting && isl.Mode == Mode.Expanded, "open, though there's nothing to read");
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "prompter-empty.png"));
        isl.KeyDown(0x1B, false, false); Step(0.5);
        False(d.Prompting, "Esc closes it");
        Eq(Mode.Rest, isl.Mode, "and the island");

        d.StartPrompter("  " + SampleScript + "\n\n\n  ");   // stray spaces and blank lines at the ends: tidied away
        Step(1.2);
        Eq(0.0, d.PromptOffset, "counting down: still at the top");
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "prompter-countdown.png"));
        Step(1.9);
        True(d.PromptPlaying, "then it plays");
        double from = d.PromptOffset, t0 = clock.Now;
        Step(4);
        double moved = d.PromptOffset - from, want = d.PromptSpeed * (clock.Now - t0);
        True(want > 0 && Math.Abs(moved - want) <= want * 0.1, $"4 s at 130 a minute: {moved:0.0} px, its pace says {want:0.0}");
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "prompter.png"));

        // Space pauses and plays; Up and Down move by a line; Right and Left change the pace
        int tab = isl.Tab;
        isl.KeyDown(0x20, false, false); double at = d.PromptOffset; Step(2);
        Eq(at, d.PromptOffset, "paused: it stays put");
        isl.KeyDown(0x28, false, false);
        True(d.PromptOffset > at + 20, "Down: a line further");
        isl.KeyDown(0x26, false, false); isl.KeyDown(0x26, false, false);
        True(d.PromptOffset < at, "Up twice: back past where it was");
        isl.KeyDown(0x27, false, false); isl.KeyDown(0x27, false, false);
        Eq(150, isl.Cfg.PrompterWpm, "Right twice: 150 a minute");
        isl.CharIn('-');
        Eq(140, isl.Cfg.PrompterWpm, "minus: 140");
        isl.KeyDown(0x25, false, false); isl.KeyDown(0x25, false, false);
        Eq(120, isl.Cfg.PrompterWpm, "Left twice: 120");
        Eq(tab, isl.Tab, "the arrows didn't change tabs underneath");
        isl.KeyDown(0x20, false, false); Step(1);
        True(d.PromptPlaying, "Space: playing again");

        // reading, not pointing: the pointer leaving doesn't close it
        isl.MouseMove(500, 40); Step(0.2); isl.MouseLeave(); Step(3);
        True(d.Prompting && isl.Mode == Mode.Expanded, "the pointer went away: still open");

        // a message and a call wait; they come back once it's closed
        isl.Alert(new Alert { Key = "n1", Kind = "notification", Title = "Sam", Subtitle = "Messages", Detail = "lunch?", Sound = Sounds.Notification });
        isl.Alert(new Alert { Key = "call", Kind = "call", Title = "Alex", Priority = 3, Sticky = true, MaxSeconds = 30 });
        Step(1);
        Eq(Mode.Expanded, isl.Mode, "nothing comes over the script");
        Eq(2, isl.HeldAlerts.Count, "both waiting");

        // to the end: it stops there, and Space starts it over with a new countdown
        for (int i = 0; i < 200 && d.PromptPlaying; i++) isl.KeyDown(0x28, false, false);
        Step(1);
        False(d.PromptPlaying, "at the end: stopped");
        isl.KeyDown(0x20, false, false); Step(0.5);
        Eq(0.0, d.PromptOffset, "Space at the end: back to the top");
        Step(3);
        True(d.PromptPlaying, "and going again after its countdown");

        isl.KeyDown(0x1B, false, false); Step(2.5);
        False(d.Prompting, "closed");
        Eq(0, isl.HeldAlerts.Count, "what waited came back");
        True(isl.Mode == Mode.Alert, "as a notice");

        // closing the island any other way ends it too
        d.StartPrompter(SampleScript); Step(0.5);
        isl.CloseToRest("test"); Step(0.5);
        False(d.Prompting, "the island closed: the teleprompter with it");
    }
}
