using Isola.App;
using Isola.Island;
using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    static SearchResult ShortcutApp(string name) => new() { Name = name + ".lnk", Folder = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs", IsApp = true, Modified = DateTime.MinValue };
    static SearchResult StoreApp(string title) => new() { Name = "Some.App_x!App", Title = title, Folder = "shell:AppsFolder", IsApp = true, Modified = DateTime.MinValue };
    static SearchResult FileAt(string name, bool folder = false) => new() { Name = name, Folder = @"C:\Users\someone\Documents", IsFolder = folder, Modified = DateTime.Now.AddDays(-3) };

    [Scenario("the launcher ranks by how well the name matches: a word's first letters (tm, ms store) find the app, two letters inside a word don't, and an app leads only with a real match")]
    public static void LauncherRanksByMatch()
    {
        Eq("windows power shell", string.Join(" ", SearchRank.Words("Windows PowerShell")), "a capital starts a word");
        True(SearchRank.NameMatch("Task Manager", "tm", true) >= SearchRank.Strong, "tm: Task Manager's first letters");
        True(SearchRank.NameMatch("Microsoft Store", "ms store", true) >= SearchRank.Strong, "ms store: each word shortened");
        True(SearchRank.NameMatch("Visual Studio Code", "vs code", true) >= SearchRank.Strong, "vs code");
        Eq(0.0, SearchRank.NameMatch("Sample UWP Apps", "ps", true), "two letters inside a word: no match");
        Eq(0.0, SearchRank.NameMatch("Task Manager", "tm", false), "first letters are for apps only");
        True(SearchRank.NameMatch("Notepad", "note", true) > SearchRank.NameMatch("Notepad++", "note", true), "the closer name first");

        var apps = new List<SearchResult> { ShortcutApp("Task Manager"), ShortcutApp("1Password"), StoreApp("Microsoft Store"), ShortcutApp("Sample UWP Apps"), ShortcutApp("Windows PowerShell") };
        var files = new List<SearchResult> { FileAt("wordmark.png"), FileAt("tmp", true) };
        Eq("Task Manager", LocalIndex.Match(apps, files, "tm", 8).FirstOrDefault()?.Display, "tm: Task Manager first");
        var ps = LocalIndex.Match(apps, files, "ps", 8);
        True(ps.Any(r => r.Display == "Windows PowerShell"), "ps: PowerShell");
        False(ps.Any(r => r.Display == "Sample UWP Apps"), "and not everything with 'ps' inside it");
        Eq("Microsoft Store", LocalIndex.Match(apps, files, "ms store", 8).FirstOrDefault()?.Display, "ms store: the Store");
        var word = LocalIndex.Match(apps, files, "word", 8);
        var pw = word.First(r => r.Display == "1Password");
        True(pw.Match < SearchRank.Strong, "1Password only has 'word' inside it: no app lead on the page");
        Eq("wordmark.png", word.FirstOrDefault()?.Name, "the file that starts with it comes first");
    }

    [Scenario("moving through results with the same buttons, the actions panel names the selected result and its buttons swap in visibly, so Open is plainly for that one")]
    public static void ActionPanelFollowsSelection()
    {
        var root = Path.Combine(Path.GetTempPath(), "isola-panel-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "budget plan.txt"), "x");
        File.WriteAllText(Path.Combine(root, "budget review.txt"), "x");
        try
        {
            var (isl, host, clock) = NewIsland(new Config());
            var idx = new LocalIndex { Roots = new[] { root }, IncludeApps = false };
            idx.BuildNow();
            isl.Svc.Search = new FileSearch(idx);
            using var off = new Offscreen(1100, 700);
            void Run(double sec) { for (double k = 0; k < sec - 1e-6; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            isl.OpenSearch(); Run(0.3);
            isl.P.Search.Type("budget");
            for (int k = 0; k < 60; k++) { Thread.Sleep(5); Run(1 / 60.0); }
            Run(0.3);
            var items = isl.P.Search.Items.Where(x => x.File != null).ToList();
            Eq(2, items.Count, "two files");
            Eq(string.Join("|", items[0].Actions.Select(a => a.label)), string.Join("|", items[1].Actions.Select(a => a.label)), "with the very same buttons");
            var first = isl.P.Search.PanelForTest(clock.Now);
            Eq(items[0].Title, first.name, "the panel names the first");
            True(isl.P.Search.OnKey(isl, 0x28, false, false), "down");
            Run(1 / 60.0);
            var moved = isl.P.Search.PanelForTest(clock.Now);
            Eq(items[1].Title, moved.name, "then the second");
            True(moved.swap < 0.9f, "its buttons swapping in");
            Run(0.3);
            Eq(1f, isl.P.Search.PanelForTest(clock.Now).swap, "and settled in a moment");
            Shot61(isl, "search-panel", 1100, 520);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
