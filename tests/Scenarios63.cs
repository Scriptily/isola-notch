using Isola.App;
using Isola.Render;
using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    [Scenario("icons show on Windows 10: without Segoe Fluent Icons (Windows 10 has none, and the Store version has no setup to add it) they're drawn with Segoe MDL2 Assets, not left blank")]
    public static void IconsWithoutFluentFont()
    {
        var was = Canvas.IconFonts;
        try
        {
            using var off = new Offscreen(64, 64);
            int[] Ink(params string[] fonts)
            {
                Canvas.IconFonts = fonts; Canvas.ForgetIconFamily();
                off.Draw(c => c.Icon(Glyph.Play, 32, 32, 28, Col.White));
                return Enumerable.Range(0, 64).SelectMany(x => off.AlphaColumn(x).Select(a => (int)a)).ToArray();
            }
            const string none = "Segoe Fluent Icons (not on Windows 10)";
            var mdl2 = Ink("Segoe MDL2 Assets");
            var missing = Ink(none);
            True(mdl2.Sum() > 64 * 255, "Segoe MDL2 Assets draws the play icon");
            True(mdl2.Zip(missing).Count(p => Math.Abs(p.First - p.Second) > 40) > 40, "a missing font draws something else (what Windows 10 got)");
            var win10 = Ink(none, "Segoe MDL2 Assets");
            Eq(0, win10.Zip(mdl2).Count(p => p.First != p.Second), "the icon font missing: drawn with Segoe MDL2 Assets");
            Eq("Segoe MDL2 Assets", Canvas.IconFamily, "and that's the one picked");
            Ink(was);
            Eq(Canvas.IconFont, Canvas.IconFamily, "Windows 11: Segoe Fluent Icons, as before");
        }
        finally { Canvas.IconFonts = was; Canvas.ForgetIconFamily(); }
    }

    [Scenario("Settings -> Feedback attaches the log unless it's switched off: on from the start, back on when the type turns to a bug, and on again for the next report once one is sent")]
    public static void FeedbackLogsOnByDefault()
    {
        var (fb, relay, _, _, file) = NewFeedback();
        try
        {
            using var rig = new SettingsRig(new Hub { Feedback = fb });
            rig.W.GoTo("Feedback");
            for (int i = 0; i < 200 && fb.Checking; i++) { Thread.Sleep(5); rig.Frame(); }
            rig.Frames(2);
            True(rig.W.FeedbackLogsForTest, "on when the page opens");
            rig.W.UxForTest.Find("t:fblogs").Click(); rig.Frames(2);
            False(rig.W.FeedbackLogsForTest, "switched off for an idea");
            rig.W.UxForTest.Find("seg:fbkind1").Click(); rig.Frames(2);
            True(rig.W.FeedbackLogsForTest, "the type turned to a bug: on again");
            rig.W.UxForTest.Find("t:fblogs").Click(); rig.W.UxForTest.Find("seg:fbkind0").Click(); rig.Frames(2);
            False(rig.W.FeedbackLogsForTest, "off, and back to an idea: it stays off");
            rig.W.UxForTest.Find("t:fblogs").Click(); rig.Frames(2);

            rig.W.SetFieldForTest("fbsub", "Icons are blank");
            rig.W.SetFieldForTest("fbtext", "After starting the island none of the icons show.");
            rig.Frames(2);
            rig.W.UxForTest.Find("fb:send").Click();
            for (int i = 0; i < 300 && fb.Reports.Count == 0; i++) { Thread.Sleep(5); rig.Frame(1 / 240.0); }
            rig.Frames(4);
            Eq(1, relay.Bodies.Count, "sent");
            True(relay.Bodies[0]["logs"]?.ToString() is { Length: > 0 }, "with the log");
            True(rig.W.FeedbackLogsForTest, "and on again for the next one (it went off after each report)");
        }
        finally { File.Delete(file); }
    }
}
