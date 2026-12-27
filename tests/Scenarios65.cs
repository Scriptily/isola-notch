using Isola.Render;
using Isola.App;
using Isola.Island;
using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    [Scenario("the launcher learns from what you open: the pick for the same words leads next time, words starting the same way follow, it fades after a few weeks, and it never adds what doesn't match")]
    public static void SearchLearnsWhatYouOpen()
    {
        var apps = new List<SearchResult> { ShortcutApp("Camera"), ShortcutApp("Calendar"), ShortcutApp("Calculator"), ShortcutApp("Chrome"), ShortcutApp("Clock") };
        double t = 1_800_000_000;
        var mem = new SearchMemory { Now = () => t, Write = null };
        List<string> Top(string q, int max = 8) => LocalIndex.Match(apps, new List<SearchResult>(), q, max, r => mem.Boost(q, r)).Select(r => r.Display).ToList();

        var before = Top("ca");
        True(before[0] != "Calculator", "Calculator isn't first for 'ca' to begin with: " + string.Join(",", before));
        mem.Opened("ca", apps.First(a => a.Display == "Calculator"));
        Eq("Calculator", Top("ca").First(), "opened for 'ca': first for 'ca'");
        Eq("Calculator", Top("cal").First(), "and for 'cal', which starts the same way");
        Eq("Calculator", Top("c").First(), "and for 'c'");

        // the pick for exactly these words outweighs a closer name
        mem.Opened("cal", apps.First(a => a.Display == "Calendar"));
        Eq("Calendar", Top("cal").First(), "picked for 'cal': Calendar there");
        Eq("Calculator", Top("ca").First(), "while 'ca' still means Calculator");

        // cut to the first few after learning, not before: a habit could otherwise never reach a short list
        var shortList = Top("c", 2);
        True(shortList.Contains("Calculator"), "learned results make a short list: " + string.Join(",", shortList));

        Eq(0, Top("zz").Count, "learning adds nothing that doesn't match");

        double was = mem.Boost("ca", apps.First(a => a.Display == "Calculator"));
        t += 60 * 86400;
        double later = mem.Boost("ca", apps.First(a => a.Display == "Calculator"));
        True(later < was / 10, $"two months on it has faded ({was:0} then {later:0})");
        Eq(string.Join(",", before), string.Join(",", Top("ca")), "and the list is as it was");

        mem.Forget();
        Eq(0, mem.Count, "forgotten");
        Eq(0.0, mem.Boost("cal", apps.First(a => a.Display == "Calendar")), "no boost left");
    }

    [Scenario("what search learns is kept encrypted to this Windows account (no search or path readable in the file), read back on the next start, and Forget deletes the file; with learning off nothing is recorded")]
    public static void SearchMemoryKeptPrivately()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-mem-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "search-memory.dat");
        try
        {
            var file = new SearchResult { Name = "quarterly budget.xlsx", Folder = @"C:\Users\someone\Documents" };
            var mem = new SearchMemory(path);
            mem.Opened("budget", file);
            mem.Flush();
            True(File.Exists(path), "saved");
            True(Isola.Shared.Vault.IsSealed(path), "sealed");
            string raw = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path)) + System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(path));
            False(raw.Contains("budget") || raw.Contains("someone"), "neither the search nor the path is readable");

            var again = new SearchMemory(path);
            Eq(1, again.Count, "read back");
            True(again.Boost("budget", file) > 100, "with what it learned");
            again.Forget();
            False(File.Exists(path), "Forget deletes the file");

            bool learn = false;
            var fs = new FileSearch(new LocalIndex { Roots = Array.Empty<string>() }) { Memory = new SearchMemory { Write = null }, Learn = () => learn };
            fs.Opened("budget", file);
            Eq(0, fs.Memory.Count, "learning off: nothing recorded");
            learn = true;
            fs.Opened("budget", file);
            Eq(1, fs.Memory.Count, "on: recorded");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("opening a launcher result teaches it: Enter on the second result for 'budget' makes it the first the next time 'budget' is typed")]
    public static void LauncherLearnsFromEnter()
    {
        var root = Path.Combine(Path.GetTempPath(), "isola-learn-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "budget.txt"), "x");
        File.WriteAllText(Path.Combine(root, "budget review.txt"), "x");
        var launch = SearchPage.Launch;
        try
        {
            var opened = new List<string>();
            SearchPage.Launch = (p, _, _) => { opened.Add(p); return true; };
            var (isl, host, clock) = NewIsland(new Config());
            var idx = new LocalIndex { Roots = new[] { root }, IncludeApps = false };
            idx.BuildNow();
            isl.Svc.Search = new FileSearch(idx) { Memory = new SearchMemory { Write = null } };
            List<string> Results()
            {
                isl.OpenSearch(); clock.Advance(0.3, isl);
                isl.P.Search.Type("budget");
                for (int k = 0; k < 60; k++) { Thread.Sleep(5); clock.Advance(1 / 60.0, isl); }
                clock.Advance(0.3, isl);
                return isl.P.Search.Items.Where(x => x.File != null).Select(x => x.Title).ToList();
            }
            var first = Results();
            Eq("budget.txt", first.FirstOrDefault(), "the exact name first, to begin with");
            True(isl.P.Search.OnKey(isl, 0x28, false, false), "down to the second");
            True(isl.P.Search.OnKey(isl, 0x0D, false, false), "Enter");
            Eq(Path.Combine(root, "budget review.txt"), opened.LastOrDefault(), "opened");
            clock.Advance(1, isl);
            Eq("budget review.txt", Results().FirstOrDefault(), "next time it leads");
        }
        finally { SearchPage.Launch = launch; try { Directory.Delete(root, true); } catch { } }
    }

    [Scenario("Settings -> Search & Keys: a switch to learn from what you open, and Forget, which says how much it knows and empties it")]
    public static void SettingsForgetsSearchMemory()
    {
        var mem = new SearchMemory { Write = null };
        mem.Opened("ch", new SearchResult { Name = "Chrome.lnk", Folder = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs", IsApp = true });
        mem.Opened("notes", new SearchResult { Name = "notes.txt", Folder = @"C:\Users\someone\Documents" });
        using var rig = new SettingsRig(new Hub { Search = new FileSearch(new LocalIndex { Roots = Array.Empty<string>() }) { Memory = mem } });
        rig.W.GoTo("Search & Keys"); rig.Frames(30);
        True(rig.Has("t:learn"), "the switch");
        True(rig.Has("b:forget"), "and Forget, with something to forget");
        rig.Shot("search-learn"); rig.ScrollShot(420, "search-keys"); rig.W.ScrollForTest(0); rig.Frames(40);
        rig.W.UxForTest.Find("b:forget").Click(); rig.Frames(20);
        Eq("Forget what search has learned?", rig.W.ConfirmTitleForTest, "asked first, in the same popup as Reset");
        Eq(2, mem.Count, "nothing forgotten yet");
        True(rig.W.BodyBlurForTest > 6, $"the page's rows blur behind it, not only its title ({rig.W.BodyBlurForTest:0.0})");
        rig.Shot("search-forget-ask");
        rig.W.UxForTest.Find("reset:cancel").Click(); rig.Frames(20);
        Eq(2, mem.Count, "Cancel keeps it");
        rig.W.UxForTest.Find("b:forget").Click(); rig.Frames(20);
        rig.W.UxForTest.Find("reset:yes").Click(); rig.Frames(20);
        Eq(0, mem.Count, "Forget empties it");
        rig.Shot("search-forgotten");
        rig.W.UxForTest.Find("t:learn").Click(); rig.Frames(2);
        False(rig.W.WorkForTest.SearchLearn, "learning switched off");
    }

    [Scenario("dates follow the region's order in Isola's English: Monday 21 December in the UK, Monday, December 21 in the US; read from Windows' own date patterns")]
    public static void DatesFollowRegion()
    {
        var read = Region.Read;
        try
        {
            bool First(string longDate, string shortDate = null) { Region.Read = (sub, name) => name == "sLongDate" ? longDate : name == "sShortDate" ? shortDate : null; return Region.DayFirst(); }
            True(First("dd MMMM yyyy"), "the UK");
            False(First("dddd, MMMM d, yyyy"), "the US: dddd is the weekday, not the day");
            True(First("dddd, d. MMMM yyyy"), "Germany");
            False(First("yyyy'年'M'月'd'日'"), "Japan: year, month, day");
            True(First("'le' dd MMMM yyyy"), "words in quotes aren't the pattern");
            True(First(null, "dd/MM/yyyy"), "only a short date");
            False(First(null), "Windows won't say: as before");

            var d = new DateTime(2026, 12, 21);
            Dates.DayFirst = true;
            Eq("Monday 21 December", Dates.WithWeekday(d, false, false), "UK long");
            Eq("Mon 21 Dec", Dates.WithWeekday(d), "UK short");
            Eq("21 Dec 2026", Dates.MonthDay(d, year: true), "UK with the year");
            Eq("Reminder Mon 21 Dec at 18:30", Isola.Island.DashboardPage.On("Reminder", d.AddHours(18.5), d.AddDays(5), true), "and where the island writes it");
            Dates.DayFirst = false;
            Eq("Monday, December 21", Dates.WithWeekday(d, false, false), "US long");
            Eq("Mon, Dec 21", Dates.WithWeekday(d), "US short");
            Eq("December 21, 2026", Dates.MonthDay(d, false, true), "US with the year");
        }
        finally { Region.Read = read; Dates.DayFirst = false; }
    }

    [Scenario("the island's gear opens Settings and tucks the island away, so it doesn't sit over the window it opened")]
    public static void GearTucksIslandAway()
    {
        var (isl, host, clock) = NewIsland();
        using var off = new Offscreen(1000, 560);
        isl.Expand();
        for (int i = 0; i < 30; i++) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); }
        isl.MouseMove(isl.Ux.Find("dash:settings").Box.CX, isl.Ux.Find("dash:settings").Box.CY);   // the pointer still on the island, as after a click
        isl.Ux.Find("dash:settings").Click(); clock.Advance(0.6, isl);
        Eq(1, host.SettingsOpened, "Settings opened");
        Eq(Mode.Rest, isl.Mode, "and the island tucked away");
    }

    [Scenario("Settings search: Enter goes to the setting and the typed words fade then, not on the next click; Forget from the results asks first too")]
    public static void SettingsSearchEnterAndForget()
    {
        var mem = new SearchMemory { Write = null };
        mem.Opened("ch", new SearchResult { Name = "Chrome.lnk", Folder = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs", IsApp = true });
        using var rig = new SettingsRig(new Hub { Search = new FileSearch(new LocalIndex { Roots = Array.Empty<string>() }) { Memory = mem } });
        rig.Frames(10);
        rig.W.FocusSearchForTest(); rig.Frames(5);
        rig.W.TypeSearchForTest("forget"); rig.Frames(20);
        True(rig.Has("b:forget"), "Forget is in the results");

        // Forget from the results: the same popup, over the blurred results; the search stays as it was
        rig.W.UxForTest.Find("b:forget").Click(); rig.Frames(20);
        Eq("Forget what search has learned?", rig.W.ConfirmTitleForTest, "asked first from the results too");
        True(rig.W.BodyBlurForTest > 6, "the results blur behind it");
        rig.Shot("search-forget-results");
        rig.W.UxForTest.Find("reset:yes").Click(); rig.Frames(20);
        Eq(0, mem.Count, "forgotten");
        Eq(null, rig.W.ConfirmTitleForTest, "the popup closed");
        Eq("forget", rig.W.SearchBoxForTest.Text, "the search is still there");

        // Enter: off to the setting, the box cleared, its words fading right away
        rig.W.SubmitSearchForTest(); rig.Frames(3);
        Eq("", rig.W.SearchBoxForTest.Text, "cleared");
        Eq("forget", rig.W.SearchBoxForTest.Dissolving, "the words fade as it goes");
        rig.Frames(60);
        Eq(null, rig.W.SearchBoxForTest.Dissolving, "and are gone by the time it's clicked again");
        rig.W.FocusSearchForTest(); rig.Frames(3);
        Eq(null, rig.W.SearchBoxForTest.Dissolving, "clicking the box again replays nothing");
    }
}

public static partial class Scenarios
{
    [Scenario("Where Windows can't blur (its own display adapter: no graphics driver, a virtual machine, Remote Desktop) Settings and the setup wizard are solid, not a tint over the desktop showing through sharp, and Sea glass waits, saying why, with the island solid; a real GPU keeps the glass")]
    public static void NoBlurIsSolid()
    {
        bool was = Gfx.NoBlur;
        try
        {
            foreach (bool noBlur in new[] { false, true })
            {
                Gfx.NoBlur = noBlur;
                using (var rig = new SettingsRig(new Hub(), new Config { Style = "notch", Theme = "glass" }))
                {
                    rig.W.GoTo("Appearance"); rig.Frames(10);
                    rig.Shot(noBlur ? "noblur-settings" : "blur-settings");
                    // below the last row of the sidebar and beside the cards: only the window's own background
                    float side = rig.Off.AlphaRow(300)[3] / 255f, page = rig.Off.AlphaRow(300)[226] / 255f;
                    if (noBlur) { True(side > 0.99f && page > 0.99f, $"solid with no blur ({side:0.00}, {page:0.00})"); }
                    else True(side < 0.8f && page < 0.9f, $"a tint over Windows' blur ({side:0.00}, {page:0.00})");
                }
                Ui.Reset(); Ui.Clock = new FakeClock();
                using (var off = new Offscreen(706, 553))
                {
                    off.Draw(_ => SetupWizard.DrawForTest(off.Ctx, 1));
                    float a = off.AlphaRow(540)[3] / 255f;
                    True(noBlur ? a > 0.99f : a < 0.95f, $"the setup wizard {(noBlur ? "solid" : "a tint")} ({a:0.00})");
                }
            }
            Gfx.NoBlur = true;
            False(SeaGlass.Effects(), "no Sea glass where Windows can't blur");
            True(SeaGlass.Why()?.Contains("can't blur") == true, "and Settings says why: " + SeaGlass.Why());
            True(SeaGlass.Why(brief: true)?.Contains("can't blur") == true, "on the card too");
            var (isl, _, _) = NewIsland(new Config { Style = "notch", Theme = "glass" });
            False(isl.GlassWanted, "the island stays solid");
        }
        finally { Gfx.NoBlur = was; }
    }
}

public static partial class Scenarios
{
    [Scenario("Windows' Uninstall for Isola (Settings -> Apps, Control Panel) opens setup's wizard on Repair / Uninstall with Uninstall chosen, and its Modify on the same page with Repair or Update chosen, not a bare \"Uninstall Isola?\"; setup in the program folder hands over to a copy in the temporary folder first; a silent uninstall stays silent")]
    public static void WindowsUninstallOpensWizard()
    {
        string dir = @"C:\Users\Sam\AppData\Local\Programs\Isola";
        var entry = IsolaSetup.Maintenance.Entry(dir, "1.21").ToDictionary(e => e.name, e => e.value);
        Eq($"\"{dir}\\IsolaSetup.exe\" /uninstall", entry["UninstallString"], "Windows' Uninstall runs setup");
        Eq($"\"{dir}\\IsolaSetup.exe\" /maintain", entry["ModifyPath"], "and Modify too");
        False(entry.ContainsKey("NoModify"), "Modify isn't hidden");
        True(IsolaSetup.Maintenance.Dropped.Contains("NoModify"), "and an older install's NoModify is taken away");
        Eq($"\"{dir}\\IsolaSetup.exe\" /uninstall /silent", entry["QuietUninstallString"], "the quiet one stays quiet");

        Eq("uninstall", IsolaSetup.Maintenance.Mode(new[] { "uninstall" }, false), "Uninstall: the wizard");
        Eq("maintain", IsolaSetup.Maintenance.Mode(new[] { "maintain" }, false), "Modify: the wizard");
        Eq("uninstall", IsolaSetup.Maintenance.Mode(new[] { "uninstall", "relaunched" }, false), "the temporary copy too");
        Eq(null, IsolaSetup.Maintenance.Mode(new[] { "uninstall", "silent" }, true), "silent: the plain uninstall (the wizard's own button runs this)");
        Eq(null, IsolaSetup.Maintenance.Mode(new[] { "update", "wait", "42" }, true), "an update isn't maintenance");
        Eq(null, IsolaSetup.Maintenance.Mode(Array.Empty<string>(), false), "run by hand: the wizard's usual start");

        True(IsolaSetup.Maintenance.MustRelaunch(dir + @"\IsolaSetup.exe", dir), "from the program folder: hand over");
        True(IsolaSetup.Maintenance.MustRelaunch(dir.ToUpperInvariant() + @"\IsolaSetup.exe", dir + "\\"), "whatever the case or trailing slash");
        False(IsolaSetup.Maintenance.MustRelaunch(@"C:\Users\Sam\Downloads\IsolaSetup.exe", dir), "a download runs as it is");
        False(IsolaSetup.Maintenance.MustRelaunch(dir + @"-test\IsolaSetup.exe", dir), "a folder that only starts the same");

        Ui.Reset(); Ui.Clock = new FakeClock();
        foreach (var (mode, act) in new[] { ("uninstall", "Uninstall"), ("maintain", "Repair") })
        {
            using var off = new Offscreen(706, 553);
            (Ux ux, int page, string action) r = default;
            off.Draw(_ => r = SetupWizard.MaintainForTest(off.Ctx, mode, new Version(99, 0, 0)));
            if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } d) off.SavePng(Path.Combine(d, $"setup-from-windows-{mode}.png"));
            Eq(4, r.page, $"{mode}: straight to Repair / Uninstall");
            Eq(act, r.action, $"{mode}: {act} chosen");
            True(r.ux.Find("cancel") != null && r.ux.Find("back") == null, $"{mode}: Cancel, with no page behind it to go back to");
            if (mode == "uninstall") True(r.ux.Find("p:Uninstall") != null, "the Uninstall button ready");
        }
    }
}

public static partial class Scenarios
{
    [Scenario("the setup wizard names Windows the way people know it (\"Windows 11 Home 25H2, build 26300\"), not \"Microsoft Windows NT 10.0.26300.0\"; Windows 11 is called 11 though its registry still says 10")]
    public static void WizardNamesWindows()
    {
        Eq("Windows 11 Home 25H2, build 26300", SystemInfo.ShortName("Windows 10 Home", "25H2", "26300"), "Windows 11, from its build");
        Eq("Windows 10 Pro 22H2, build 19045", SystemInfo.ShortName("Windows 10 Pro", "22H2", "19045"), "Windows 10 stays 10");
        Eq("Windows 10 Home, build 19041", SystemInfo.ShortName("Windows 10 Home", "", "19041"), "no feature update name on early builds");
        Eq(null, SystemInfo.ShortName("", "", ""), "nothing to go on: the caller falls back");
        string row = SetupWizard.WindowsRowForTest;
        // GitHub's build machines run Windows Server
        True(System.Text.RegularExpressions.Regex.IsMatch(row, @"^Windows (1[01]|Server 20\d\d) .*build \d{5}") && !row.Contains(" NT "), "the wizard's row on this PC: " + row);
    }
}

public static partial class Scenarios
{
    [Scenario("the setup wizard's last page has one button, Done, and the island starts as the wizard closes, whichever way (Close beside Open left nothing running until the next sign-in); after an uninstall it only closes")]
    public static void WizardDoneStartsIsland()
    {
        Ui.Reset(); Ui.Clock = new FakeClock();
        using var off = new Offscreen(706, 553);
        (Ux ux, List<string> started) r = default;
        off.Draw(_ => r = SetupWizard.DoneForTest(off.Ctx, uninstall: false));
        if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } d) off.SavePng(Path.Combine(d, "setup-done.png"));
        True(r.ux.Find("p:Done") != null, "Done");
        True(r.ux.Find("close") == null && r.ux.Find("p:Open") == null, "and no Close beside an Open");
        Eq(1, r.started.Count, "closing starts the island, once");
        True(r.started[0].EndsWith(@"Programs\Isola\Isola.exe"), "the installed one: " + r.started[0]);

        off.Draw(_ => r = SetupWizard.DoneForTest(off.Ctx, uninstall: true));
        True(r.ux.Find("p:Close") != null, "after an uninstall: Close");
        Eq(0, r.started.Count, "and nothing starts");
    }
}

public static partial class Scenarios
{
    [Scenario("Windows' Focus is only asked for where it exists (Windows 11 22H2, build 22621, and later): on Windows 10 the class is missing and asking only logged a COM error on every start")]
    public static void FocusOnlyWhereItExists()
    {
        False(QuickSwitches.FocusApiExists(new Version(10, 0, 19045)), "Windows 10 22H2: not asked");
        False(QuickSwitches.FocusApiExists(new Version(10, 0, 22000)), "Windows 11 21H2: not yet");
        True(QuickSwitches.FocusApiExists(new Version(10, 0, 22621)), "Windows 11 22H2: asked");
        True(QuickSwitches.FocusApiExists(new Version(10, 0, 26300)), "and after");
    }

    [Scenario("setup's own message boxes show on Windows 10: TaskDialog's icon is MAKEINTRESOURCE(-1), 0xFFFF, where a 64-bit -1 crashed setup in ntdll (Uninstall from Control Panel did nothing); and setup declares Windows 10, so cancelling the wizard Windows' Uninstall opened doesn't bring up \"might not have uninstalled correctly\"")]
    public static void SetupDialogsOnWindows10()
    {
        foreach (var kind in new[] { "Warning", "Error", "Info", "Question" })
        {
            long icon = IsolaSetup.Maintenance.DialogIcon(kind);
            True(icon >= 0 && icon <= 0xFFFF, $"{kind}: a resource number (IS_INTRESOURCE), never a pointer-sized -1 ({icon:x})");
        }
        Eq((nint)0xFFFF, IsolaSetup.Maintenance.DialogIcon("Warning"), "TD_WARNING_ICON");
        Eq((nint)0xFFFE, IsolaSetup.Maintenance.DialogIcon("Error"), "TD_ERROR_ICON");
        Eq((nint)0xFFFD, IsolaSetup.Maintenance.DialogIcon("Info"), "TD_INFORMATION_ICON");
        Eq((nint)0, IsolaSetup.Maintenance.DialogIcon("Question"), "no icon for a question (TaskDialog's -4 is the administrator shield)");

        string dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "installer", "setup.manifest"))) dir = Path.GetDirectoryName(dir);
        True(dir != null, "setup's manifest found");
        var manifest = System.Xml.Linq.XDocument.Load(Path.Combine(dir, "installer", "setup.manifest"));
        True(manifest.Descendants().Any(e => e.Name.LocalName == "supportedOS" && (string)e.Attribute("Id") == "{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}"),
            "setup declares Windows 10 and 11, so Windows' compatibility assistant leaves it alone");
    }
}
