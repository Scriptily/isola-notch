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

    [Scenario("Settings -> Feedback attaches the log unless it's switched off: on each time the page opens; switching the type or sending doesn't turn it back on (opt-out, not forced)")]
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
            False(rig.W.FeedbackLogsForTest, "switched off");
            rig.W.UxForTest.Find("seg:fbkind1").Click(); rig.Frames(2);
            False(rig.W.FeedbackLogsForTest, "the type turned to a bug: still off, as the person left it");
            rig.W.UxForTest.Find("seg:fbkind0").Click(); rig.Frames(2);
            False(rig.W.FeedbackLogsForTest, "and back to an idea: still off");

            rig.W.SetFieldForTest("fbsub", "Icons are blank");
            rig.W.SetFieldForTest("fbtext", "After starting the island none of the icons show.");
            rig.Frames(2);
            rig.W.UxForTest.Find("fb:send").Click();
            for (int i = 0; i < 300 && fb.Reports.Count == 0; i++) { Thread.Sleep(5); rig.Frame(1 / 240.0); }
            rig.Frames(4);
            Eq(1, relay.Bodies.Count, "sent");
            True(relay.Bodies[0]["logs"] == null || relay.Bodies[0]["logs"].ToString().Length == 0, "without the log, as asked");
            False(rig.W.FeedbackLogsForTest, "sending doesn't turn it back on either");

            rig.W.GoTo("About"); rig.Frames(2); rig.W.GoTo("Feedback"); rig.Frames(2);
            True(rig.W.FeedbackLogsForTest, "the page opened again: on by default again");
            rig.W.UxForTest.Find("t:fblogs").Click(); rig.Frames(2);
            rig.W.OpenForTest(); rig.Frames(2);
            True(rig.W.FeedbackLogsForTest, "and when Settings opens again on this page");
        }
        finally { File.Delete(file); }
    }
}

public static partial class Scenarios
{
    [Scenario("Windows 10 gets the real icons too: with no Segoe Fluent Icons, Isola draws with Segoe MDL2 Assets, asks once for its own copy, and once that's saved draws every icon from it (the Store version can't add a font to Windows)")]
    public static void OwnIconFontCopy()
    {
        var (was, wasFile, wasAsk) = (Canvas.IconFonts, Canvas.PrivateIconFontFile, Canvas.IconFontMissing);
        string dir = Path.Combine(Path.GetTempPath(), "isola-font-" + Guid.NewGuid().ToString("N")[..6]), copy = Path.Combine(dir, "SegoeIcons.ttf");
        try
        {
            using var off = new Offscreen(64, 64);
            int[] Ink()
            {
                off.Draw(c => c.Icon(Glyph.Bell, 32, 32, 28, Col.White));
                return Enumerable.Range(0, 64).SelectMany(x => off.AlphaColumn(x).Select(a => (int)a)).ToArray();
            }
            int Diff(int[] a, int[] b) => a.Zip(b).Count(p => p.First != p.Second);
            Canvas.IconFonts = new[] { Canvas.IconFont }; Canvas.ForgetIconFamily(true);
            var fluent = Ink();
            Canvas.IconFonts = new[] { "Segoe MDL2 Assets" }; Canvas.ForgetIconFamily(true);
            var mdl2 = Ink();
            True(Diff(fluent, mdl2) > 20, "the two fonts draw the bell differently");

            // Windows 10: no Segoe Fluent Icons, and no copy yet
            Canvas.IconFonts = new[] { "Segoe Fluent Icons (not on Windows 10)", "Segoe MDL2 Assets" };
            Canvas.PrivateIconFontFile = copy;
            int asked = 0;
            Canvas.IconFontMissing = () => asked++;
            Canvas.ForgetIconFamily(true);
            Eq(0, Diff(Ink(), mdl2), "until the copy is here: Segoe MDL2 Assets");
            Ink(); Canvas.ForgetIconFamily(); Ink();
            Eq(1, asked, "asked for a copy once, not on every look");

            // the copy arrives (here: Windows 11's own file)
            Directory.CreateDirectory(dir);
            File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "SegoeIcons.ttf"), copy);
            Canvas.ForgetIconFamily();
            Eq(0, Diff(Ink(), fluent), "then drawn from Isola's own copy, as on Windows 11");
            Eq(Canvas.IconFont, Canvas.IconFamily, "named as the real font");

            // a damaged copy: back to Windows 10's font, nothing thrown
            string bad = Path.Combine(dir, "damaged.ttf");
            File.WriteAllText(bad, "not a font");
            Canvas.PrivateIconFontFile = bad;
            Canvas.ForgetIconFamily();
            Eq(0, Diff(Ink(), mdl2), "a copy that isn't a font: Segoe MDL2 Assets again");
        }
        finally
        {
            Canvas.IconFonts = was; Canvas.PrivateIconFontFile = wasFile; Canvas.IconFontMissing = wasAsk; Canvas.ForgetIconFamily(true);
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Scenario("Settings -> Search offers Everything when search isn't going through it, as the GitHub setup does: Get Everything installs it (a spinner meanwhile, off the window's thread), Start Everything when it's there but not running, its page in the browser without winget")]
    public static void SettingsGetsEverything()
    {
        var (there, winget, get, start) = (SettingsWindow.EverythingThere, SettingsWindow.WingetThere, SettingsWindow.EverythingGet, SettingsWindow.EverythingStart);
        try
        {
            bool installed = false; int ui = Environment.CurrentManagedThreadId, on = 0, started = 0;
            using var hold = new SemaphoreSlim(0);
            SettingsWindow.EverythingThere = () => installed;
            SettingsWindow.WingetThere = () => true;
            SettingsWindow.EverythingGet = () => { on = Environment.CurrentManagedThreadId; hold.Wait(3000); installed = true; return (true, "Installed and running"); };
            SettingsWindow.EverythingStart = () => { started++; return true; };
            using var rig = new SettingsRig(new Hub());
            rig.W.GoTo("Search & Keys"); rig.Frames(4);
            True(rig.Has("b:everything"), "offered under Search");
            rig.W.UxForTest.Find("b:everything").Click(); rig.Frames(3);
            False(rig.Has("b:everything"), "a spinner while it installs, not a second button");
            rig.Shot("everything-installing");
            hold.Release();
            for (int i = 0; i < 300 && rig.W.EverythingNoteForTest == null; i++) { Thread.Sleep(5); rig.Frame(); }
            rig.Frames(3);
            True(on != 0 && on != ui, "installed away from the window's thread");
            Eq("Installed and running: search goes through it now", rig.W.EverythingNoteForTest, "says so");
            rig.W.UxForTest.Find("b:everything").Click();
            for (int i = 0; i < 300 && started == 0; i++) { Thread.Sleep(5); rig.Frame(); }
            Eq(1, started, "installed but not running: started, not installed again");
        }
        finally { (SettingsWindow.EverythingThere, SettingsWindow.WingetThere, SettingsWindow.EverythingGet, SettingsWindow.EverythingStart) = (there, winget, get, start); }
    }
}

public static partial class Scenarios
{
    [Scenario("Settings -> Live Activities shows MagicPods where it isn't installed: says it's paid, that Isola reads the battery without it, and that Isola isn't affiliated and earns nothing; View in Store opens its Store page. Once it's installed the row is the toggle instead. About's credit says no commissions too")]
    public static void SettingsRecommendsMagicPods()
    {
        var was = Services.Shell.Opener;
        try
        {
            var opened = new System.Collections.Concurrent.ConcurrentQueue<string>();
            Services.Shell.Opener = (file, _, _, _, _) => { opened.Enqueue(file); return true; };
            var pods = new AirPodsService(new FakeClock());
            using var rig = new SettingsRig(new Hub { AirPods = pods });
            rig.W.GoTo("Live Activities"); rig.Frames(4);
            True(rig.Has("b:getmagic"), "offered where MagicPods isn't installed");
            False(rig.Has("t:magic"), "and no toggle for an app that isn't there");
            foreach (var w in new[] { "paid", "battery without it", "Not affiliated", "earn nothing" })
                True(App.SettingsWindow.MagicPodsNote.Contains(w), $"the row says \"{w}\"");
            rig.Shot("magicpods-row");
            rig.W.UxForTest.Find("b:getmagic").Click();
            for (int i = 0; i < 200 && opened.IsEmpty; i++) Thread.Sleep(5);
            Eq("ms-windows-store://pdp/?productid=9P6SKKFKSHKM", opened.FirstOrDefault(), "its Store page");

            pods.TestSetMagicPodsFound(true); rig.W.Invalidate(); rig.Frames(4);
            False(rig.Has("b:getmagic"), "installed: no longer recommended");
            True(rig.Has("t:magic"), "its toggle instead");
            True(App.SettingsWindow.CreditsEnd.Contains("not affiliated") && App.SettingsWindow.CreditsEnd.Contains("earn nothing"), "About: not affiliated, no commissions");
        }
        finally { Services.Shell.Opener = was; }
    }
}

public static partial class Scenarios
{
    [Scenario("the launcher stays on with file search off (apps only, folders not walked); Everything is used only while wanted and running, Isola's index otherwise; the launcher mentions Everything only to someone who has it and turned it on")]
    public static void LauncherApartFromFileSearch()
    {
        Ui.Reset(); var clock = new FakeClock(); Ui.Clock = clock;
        var root = TempTree();
        try
        {
            var idx = new LocalIndex { Roots = new[] { root }, IncludeApps = false };
            idx.BuildNow();
            bool up = true, files = true, want = true, installed = false;
            var fs = new FileSearch(null, idx, () => up) { Files = () => files, WantEverything = () => want, EverythingInstalled = () => installed };
            List<SearchResult> Ask(string q)
            {
                List<SearchResult> got = null;
                fs.Query(q, 10, r => got = r);
                for (int i = 0; i < 200 && got == null; i++) { Thread.Sleep(5); clock.Advance(0.01); }
                return got;
            }
            True(fs.UsingEverything, "wanted and running: Everything");
            want = false;
            False(fs.UsingEverything, "switched off in Settings: not used even while it runs");
            Eq("Quarterly Report.xlsx", Ask("quarterly")?.FirstOrDefault()?.Name, "Isola's own index finds the file");
            Eq(null, fs.Note, "and says nothing about Everything");

            files = false;
            False(fs.UsingEverything, "apps only: Everything isn't asked");
            Eq(0, Ask("quarterly")?.Count ?? -1, "no files");
            Eq(0, idx.Count, "and the folders' list let go");
            files = true; want = true; up = false;
            fs.Warm();   // what applying Settings does
            for (int i = 0; i < 400 && (idx.Building || idx.Count == 0); i++) Thread.Sleep(5);
            Eq("Quarterly Report.xlsx", Ask("quarterly")?.FirstOrDefault()?.Name, "files back on: walked again, found");

            Eq(null, fs.Note, "Everything not installed: no note, the index is just how search works");
            installed = true;
            var fs2 = new FileSearch(null, idx, () => false) { Files = () => true, WantEverything = () => true, EverythingInstalled = () => true };
            True(fs2.Note?.Contains("Everything isn't running") == true, "installed and wanted but not running: said so");
        }
        finally { Directory.Delete(root, true); }

        var was = SettingsWindow.EverythingThere;
        try
        {
            bool there = false;
            SettingsWindow.EverythingThere = () => there;
            using var rig = new SettingsRig(new Hub());
            rig.W.GoTo("Search & Keys"); rig.Frames(4);
            True(rig.Has("t:search") && rig.Has("t:files"), "the launcher and its files, two switches");
            rig.W.UxForTest.Find("t:files").Click(); rig.Frames(2);
            False(rig.W.WorkForTest.SearchFiles, "files off");
            True(rig.W.WorkForTest.Search, "the launcher still on");
            rig.W.UxForTest.Find("t:files").Click(); rig.Frames(2);
            True(rig.Has("b:everything") && !rig.Has("t:useev"), "not installed: offered, no switch");
            True(App.SettingsWindow.EverythingGetNote.Contains("Optional") && App.SettingsWindow.EverythingGetNote.Contains("third-party") && App.SettingsWindow.EverythingGetNote.Contains("without it"), "optional, third-party, Isola works without it");
            rig.Frames(30); rig.Shot("search-not-installed");
            there = true; rig.Frame(3.5); rig.Frames(4);
            True(rig.Has("t:useev"), "installed: a switch to use it");
            True(App.SettingsWindow.EverythingUseNote.Contains("Optional third-party") && App.SettingsWindow.EverythingUseNote.Contains("Isola searches your folders itself"), "the switch says the same");
            True(App.SettingsWindow.MagicPodsUseNote.Contains("Optional third-party"), "and MagicPods' switch");
            rig.Frames(30); rig.Shot("search-installed");
            rig.W.UxForTest.Find("t:useev").Click(); rig.Frames(3);
            False(rig.W.WorkForTest.UseEverything, "switched off");
            False(rig.Has("b:everything"), "no Start Everything once it's off");
        }
        finally { SettingsWindow.EverythingThere = was; }
    }
}
