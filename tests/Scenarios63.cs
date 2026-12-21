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
            foreach (var w in new[] { "Optional", "paid", "third-party", "10% steps", "Not affiliated", "earn nothing" })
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
            True(App.SettingsWindow.EverythingGetNote.Contains("Optional") && App.SettingsWindow.EverythingGetNote.Contains("third-party") && App.SettingsWindow.EverythingGetNote.Contains("Without it, Isola searches"), "optional, third-party, Isola works without it");
            rig.Frames(30); rig.Shot("search-not-installed");
            there = true; rig.Frame(3.5); rig.Frames(4);
            True(rig.Has("t:useev"), "installed: a switch to use it");
            True(App.SettingsWindow.EverythingUseNote.Contains("Optional third-party") && App.SettingsWindow.EverythingUseNote.Contains("Isola searches your main folders"), "the switch says the same");
            True(App.SettingsWindow.MagicPodsUseNote.Contains("Optional third-party"), "and MagicPods' switch");
            rig.Frames(30); rig.Shot("search-installed");
            rig.W.UxForTest.Find("t:useev").Click(); rig.Frames(3);
            False(rig.W.WorkForTest.UseEverything, "switched off");
            False(rig.Has("b:everything"), "no Start Everything once it's off");
        }
        finally { SettingsWindow.EverythingThere = was; }
    }
}

public static partial class Scenarios
{
    [Scenario("a download's speed and time left as shown: the average of the last few seconds, changed at most once a second, not every frame and every burst")]
    public static void SteadyDownloadSpeed()
    {
        var was = Ui.Clock; var clock = new FakeClock(); Ui.Clock = clock;
        try
        {
            var j = new DownloadJob { State = "running" };
            // bursts, as a file's size came in: 0, 40, 0, 40 MB/s ...
            var shown = new List<double>();
            for (int f = 0; f < 600; f++)   // ten seconds at 60 fps, a new reading every 0.25 s
            {
                if (f % 15 == 0) j.Speed = (f / 15) % 2 == 0 ? 0 : 40_000_000;
                clock.Now += 1 / 60.0;
                shown.Add(j.ShownSpeed);
            }
            int changes = shown.Zip(shown.Skip(1)).Count(p => p.First != p.Second);
            True(changes <= 11, $"changed at most once a second ({changes} times in 10 s)");
            var late = shown.Skip(300).ToList();
            True(late.All(v => v > 14_000_000 && v < 26_000_000), $"near the true average of 20 MB/s, not swinging between 0 and 40 ({late.Min():0} to {late.Max():0})");
            j.Eta = 90; clock.Now += 1.1; double e1 = j.ShownEta;
            j.Eta = 30; clock.Now += 0.2;
            Eq(e1, j.ShownEta, "time left holds for a second too");
            j.Eta = -1;
            Eq(-1.0, j.ShownEta, "unknown again: not shown");
        }
        finally { Ui.Clock = was; }
    }

    [Scenario("a browser's download named by the browser writing it while the file has no name yet; a file open elsewhere is measured and isn't taken for a browser's")]
    public static void BrowserFileSizeExact()
    {
        string f = Path.Combine(Path.GetTempPath(), "isola-size-" + Guid.NewGuid().ToString("N")[..6] + ".crdownload");
        try
        {
            using (var w = new FileStream(f, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            {
                w.Write(new byte[123_456]); w.Flush();
                Eq(123_456L, BrowserDownloads.SizeOf(f), "while it's open for writing elsewhere");
                Eq(null, BrowserDownloads.BrowserOf(f), "a file this test has open: not a browser's");
            }
            // a real program holding a file open (cmd writing it, as a browser would): Windows names it
            string held = f + ".held";
            var cmd = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c ping -n 6 127.0.0.1 > \"{held}\"") { CreateNoWindow = true, UseShellExecute = false });
            try
            {
                List<string> who = new();
                for (int i = 0; i < 100 && !who.Contains("cmd") && !who.Contains("PING"); i++) { Thread.Sleep(20); who = BrowserDownloads.HoldersOf(held); }
                True(who.Any(n => n.Equals("cmd", StringComparison.OrdinalIgnoreCase) || n.Equals("ping", StringComparison.OrdinalIgnoreCase)), "the program writing it: " + string.Join(", ", who));
            }
            finally { try { cmd.Kill(true); cmd.WaitForExit(2000); } catch { } try { File.Delete(held); } catch { } }
            Eq("Chrome", BrowserDownloads.BrowserName("chrome"), "chrome.exe"); Eq("Edge", BrowserDownloads.BrowserName("msedge"), "msedge.exe"); Eq(null, BrowserDownloads.BrowserName("notepad"), "not a browser");
            Eq("Chrome download", BrowserDownloads.Title(Path.Combine("x", "Unconfirmed 1.crdownload"), "Chrome"), "unnamed, from Chrome");
            Eq("Browser download", BrowserDownloads.Title(Path.Combine("x", "Unconfirmed 1.crdownload"), null), "unnamed, browser unknown");
            Eq("a.iso", BrowserDownloads.Title(Path.Combine("x", "a.iso.crdownload"), "Chrome"), "named: its name");
        }
        finally { File.Delete(f); }
    }
}

public static partial class Scenarios
{
    [Scenario("the log keeps three days: a file for each earlier day (isola.log.2026-12-20), older ones pruned; a chatty day or a full folder gives up its oldest first; a report takes yesterday's end too when today's file is short")]
    public static void LogKeepsThreeDays()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-logs-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "isola.log");
        var (now, maxB, maxT) = (Log.Now, Log.MaxBytes, Log.MaxTotal);
        string was = Log.UseFileForTest(file);
        try
        {
            var today = new DateTime(2026, 12, 21, 10, 0, 0);
            Log.Now = () => today;
            // an older install's size-based files, and earlier days
            void Old(string name, int daysAgo, int kb) { var f = Path.Combine(dir, name); File.WriteAllText(f, new string('x', kb * 1024) + "\n"); File.SetLastWriteTime(f, today.AddDays(-daysAgo)); }
            Old("isola.log.3", 6, 10); Old("isola.log.2", 4, 10); Old("isola.log.1", 2, 10);

            // yesterday's file, still the current one when the first line of today comes
            File.WriteAllText(file, "2026-12-20 23:58:00.000 INF [test      ] the night before\n");
            File.SetLastWriteTime(file, today.AddDays(-1).Date.AddHours(23.97));
            Log.I("test", "first line today"); Log.Flush();
            True(File.Exists(Path.Combine(dir, "isola.log.2026-12-20")), "yesterday set aside under its date");
            True(File.ReadAllText(Path.Combine(dir, "isola.log.2026-12-20")).Contains("the night before"), "with its lines");
            var cur = File.ReadAllText(file);
            True(cur.Contains("first line today") && !cur.Contains("the night before"), "today's file starts fresh");
            False(File.Exists(Path.Combine(dir, "isola.log.3")), "six days old: pruned");
            False(File.Exists(Path.Combine(dir, "isola.log.2")), "four days old: pruned");
            True(File.Exists(Path.Combine(dir, "isola.log.1")), "two days old: kept");

            // a report just after midnight: today's few lines and the end of yesterday's
            string tail = Log.Tail(2000);
            True(tail.Contains("the night before") && tail.Contains("first line today"), "a report reaches back into yesterday");
            True(tail.IndexOf("the night before") < tail.IndexOf("first line today"), "in order");
            True(Log.Tail(30).Length <= 30, "never more than asked");

            // a chatty day: past the day's size, a second file for the same day
            Log.MaxBytes = 4096;
            int setAside = Directory.GetFiles(dir, "isola.log.*").Length;
            for (int i = 0; i < 80; i++) { Log.I("test", "busy " + i + new string('y', 60)); if (i % 10 == 9) Log.Flush(); }
            Log.Flush();
            True(Directory.GetFiles(dir, "isola.log.*").Length > setAside, "the day's first part set aside");
            True(new FileInfo(file).Length <= 4096 + 2000, "the current file stays within a batch of its limit");

            // everything together past the total: the oldest go first
            Log.MaxTotal = 12 * 1024;
            for (int i = 0; i < 80; i++) { Log.I("test", "busier " + i + new string('z', 60)); if (i % 10 == 9) Log.Flush(); }
            Log.Flush();
            long total = Directory.GetFiles(dir, "isola.log*").Sum(f => new FileInfo(f).Length);
            True(total <= Log.MaxTotal + 2000, $"all of them within the limit ({total} bytes)");
            False(File.Exists(Path.Combine(dir, "isola.log.1")), "the oldest gone first");
        }
        finally
        {
            Log.UseFileForTest(was); (Log.Now, Log.MaxBytes, Log.MaxTotal) = (now, maxB, maxT);
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
