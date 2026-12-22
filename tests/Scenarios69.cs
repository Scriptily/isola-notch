using System.Numerics;
using Isola.App;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Mode = Isola.Island.Mode;
using Tool = Isola.App.Annotations.Tool;

namespace Isola.Tests;

public static partial class Scenarios
{
    static (Island.Island isl, FakeClock clock, FileSearch search, List<string> opened, Action<string> type) LauncherWorld()
    {
        var (isl, host, clock) = NewIsland(new Config { WebAnswers = false, PinnedApps = new() });
        var idx = new LocalIndex { Roots = Array.Empty<string>(), IncludeApps = false };
        SearchResult App(string n) => new() { Name = n + ".lnk", Folder = @"C:\Menu", IsApp = true };
        SearchResult Doc(string n) => new() { Name = n, Folder = @"C:\Docs", Modified = DateTime.Now.AddDays(-2) };
        idx.SetForTest(new() { App("Paint Studio"), App("Panorama"), App("Panda Player") }, new() { Doc("Paint colors.txt"), Doc("Painting course.pdf"), Doc("Pan recipes.docx") });
        isl.Svc.Search = new FileSearch(idx);
        var opened = new List<string>();
        SearchPage.Launch = (p, _, _) => { opened.Add(Path.GetFileName(p)); return true; };
        void Type(string s) { foreach (char ch in s) isl.CharIn(ch); }
        return (isl, clock, isl.Svc.Search, opened, Type);
    }

    [Scenario("the launcher reads what people type: percents as a calculator does, 3x4, decimal commas; a reminder without the word; an app with one letter wrong, only when nothing matches as typed")]
    public static void LauncherReadsPeople()
    {
        foreach (var (q, a) in new[] { ("12*7.5+3%", "= 92.7"), ("200-15%", "= 170"), ("50%*80", "= 40"), ("17%5", "= 2"), ("(100+20%)*2", "= 240"), ("3x4", "= 12"), ("6 × 7 =", "= 42"),
            ("1,5+1", "= 2.5"), ("1,250+1", "= 1,251"), ("1,250,000/2", "= 625,000"), ("-2^2", "= -4"), ("2^-1", "= 0.5"), ("2^3^2", "= 512"), ("15% of 80", "= 12") })
            Eq(a, SearchPage.Calc(q), q);
        foreach (var q in new[] { "0x10", "5%", "--", "1920x1080p", "12/", "3x" }) if (q != "5%") Eq(null, SearchPage.Calc(q), q + " isn't math");

        SearchResult App(string n) => new() { Name = n + ".lnk", Folder = @"C:\Menu", IsApp = true };
        var apps = new[] { App("Notepad"), App("Google Chrome"), App("Spotify"), App("Word"), App("Steam") };
        string Found(string q, params SearchResult[] files) => string.Join(",", LocalIndex.Match(apps, files, q, 10).Select(r => r.Display));
        foreach (var (q, a) in new[] { ("notepda", "Notepad"), ("chorme", "Google Chrome"), ("spotfy", "Spotify"), ("spottify", "Spotify"), ("notrpad", "Notepad"), ("notep", "Notepad"), ("work", ""), ("stream", "Steam"), ("notebook", "") })
            Eq(a, Found(q), q);
        Eq("stream list.txt", Found("stream", new SearchResult { Name = "stream list.txt", Folder = @"C:\Docs" }), "a real match, and no guesses beside it");

        var (isl, _, _, _, _) = LauncherWorld();
        isl.Svc.Notes = new NotesStore(Path.Combine(Path.GetTempPath(), "isola-tests-" + Guid.NewGuid().ToString("N"), "notes.json"));
        string Rem(string q) => Launcher.Answers(q, isl).FirstOrDefault(x => x.Tag == "Reminder")?.Title;
        Eq("Remind me: call mom", Rem("call mom in 2 min"), "no word for it needed");
        Eq("Remind me: stand up", Rem("stand up at 17:30"), "a time of day");
        foreach (var q in new[] { "timer 5 min", "time in london at 5pm", "what's on at 8pm", "notes", "monday meeting", "5pm", "yt news at 9" }) Eq(null, Rem(q), q);
        // a Windows app that's also a command is listed once
        var (two, clock, _, _, type) = LauncherWorld();
        two.Svc.Search.Local.SetForTest(new() { App("Notepad") }, new());
        two.OpenSearch(); type("notepad");
        Until(() => { clock.Advance(0.05, two); return two.P.Search.Items.Any(x => x.Tag == "App"); }, "Notepad found");
        Eq(1, two.P.Search.Items.Count(x => x.Title == "Notepad"), "once, as the app");
    }

    [Scenario("the log holds none of the person's words: a search, what it opened, a reminder, a meeting, a downloaded file, text copied off the screen, a script's message (it's attached to reports, and the privacy policy says so)")]
    public static void LogKeepsWordsOut()
    {
        var launch = SearchPage.Launch; var sink = Log.Sink; var lines = new System.Collections.Concurrent.ConcurrentQueue<string>();
        try
        {
            Log.Sink = l => { sink?.Invoke(l); lines.Enqueue(l); };
            var (isl, clock, _, opened, type) = LauncherWorld();
            isl.OpenSearch(); type("paint"); isl.KeyDown(0x0D, false, false);
            Until(() => { clock.Advance(0.02, isl); return opened.Count > 0; }, "something opened");
            isl.OpenSearch(); type("shelf zebra plan"); isl.Svc.Shelf = new Isola.Services.ShelfStore(Path.Combine(Path.GetTempPath(), "isola-tests-" + Guid.NewGuid().ToString("N"), "shelf.json")); clock.Advance(1, isl);
            isl.KeyDown(0x0D, false, false); clock.Advance(0.5, isl);
            isl.Alert(Alerts.Reminder(new Note { Text = "zebra visit", Due = clock.Wall }, clock.Wall, false, () => { }, () => { }));
            isl.Alert(Alerts.Script(new ScriptNotice("zebra built", "all zebra tests pass", null, 5)));
            foreach (var kind in new[] { "download", "meeting", "track", "copied", "info", "error" }) isl.Alert(new Alert { Key = kind + ":zebra", Kind = kind, Title = "zebra.mp4", Subtitle = "zebra", Detail = "zebra" });
            isl.Alert(Alerts.Notification("9", "Messages", "Zebra", "zebra at noon?", null, 5));
            clock.Advance(2, isl);
        }
        finally { Log.Sink = sink; SearchPage.Launch = launch; }
        True(lines.Count > 10, "the log was listened to");
        // (other tests may log at the same time: only these words are this one's)
        foreach (var word in new[] { "zebra", "'paint'", "Paint Studio" }) Eq(null, lines.FirstOrDefault(l => l.Contains(word, StringComparison.OrdinalIgnoreCase)), $"\"{word}\" in the log");
    }

    [Scenario("the launcher, typed fast: Enter right after the last letter opens the app meant, not a web search; the choice made with the arrows stays on its row as more results land, and starts at the top again when more is typed; one click opens, a right-click picks")]
    public static void LauncherKeepsUp()
    {
        var launch = SearchPage.Launch;
        try
        {
            var (isl, clock, search, opened, type) = LauncherWorld();
            using var off = new Offscreen(1000, 700);
            void Step(double t) { for (double d = 0; d < t; d += 1 / 60.0) { Thread.Sleep(1); clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            var page = isl.P.Search;
            string Sel() => page.SelectedForTest?.Title;

            isl.OpenSearch(); Step(0.4);
            type("paint"); isl.KeyDown(0x0D, false, false);
            Until(() => { clock.Advance(0.01, isl); return opened.Count > 0; }, "something opened");
            Eq("Paint Studio.lnk", string.Join(",", opened), "the app, though it wasn't listed yet when Enter was pressed");
            Step(0.5); opened.Clear();

            // two down, then more typed: from the top again
            isl.OpenSearch(); Step(0.4); type("pa"); Step(0.5);
            Eq(page.Items[0].Title, Sel(), "the best one first"); string second = page.Items[1].Title;
            isl.KeyDown(0x28, false, false); Step(0.1); Eq(second, Sel(), "one down");
            // the rows change under it (Home Assistant's list, a web answer): still on what was chosen
            page.AnswersForTest(new LItem { Title = "Something new", Tag = "Home", Score = 9999, Run = () => { } }); Step(0.1);
            Eq(second, Sel(), "still what was chosen"); Eq("Something new", page.Items[0].Title, "with a new one above");
            type("n"); Step(0.5);
            Eq(page.Items[0].Title, Sel(), "typing on starts from the top");

            // one click
            var r1 = isl.Ux.Find("sr:1").Box; isl.MouseMove(r1.X + 90, r1.CY); Step(0.4); Shot(off, "launcher-more"); Tap(isl, "sr:1:more", Step); Eq(page.Items[1].Title, Sel(), "its ... picks it"); Eq(0, opened.Count, "without opening it");
            int row = page.Items.ToList().FindIndex(2, x => x.File != null); True(row > 0, "a made-up app or file to click"); string other = page.Items[row].File?.Name;
            Tap(isl, "sr:" + row, Step);
            Eq(other, string.Join(",", opened), "one click opens another");
            Step(0.5); opened.Clear();

            // Esc, or typing on, forgets the Enter that was waiting
            isl.OpenSearch(); Step(0.4); type("paint"); isl.KeyDown(0x0D, false, false); isl.KeyDown(0x1B, false, false); Step(0.6);
            Eq(0, opened.Count, "closed: nothing opens afterwards");
        }
        finally { SearchPage.Launch = launch; }
    }

    [Scenario("the search index: a refresh keeps the full list until the new one is whole, says nothing about indexing, and two searches at once don't mix their scores")]
    public static void IndexRefreshedBehind()
    {
        Ui.Reset(); Ui.Clock = new FakeClock();
        string root = Path.Combine(Path.GetTempPath(), "isola-idx-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            for (int d = 0; d < 6; d++) { Directory.CreateDirectory(Path.Combine(root, "d" + d)); for (int i = 0; i < 1000; i++) File.WriteAllBytes(Path.Combine(root, "d" + d, $"file {d} {i}.txt"), Array.Empty<byte>()); }
            var idx = new LocalIndex { Roots = new[] { root }, IncludeApps = false };
            var fs = new FileSearch(idx);
            fs.Warm(); True(fs.Note != null, "the first time it says it's indexing");
            Until(() => !idx.Building, "built"); int all = idx.Count; True(all >= 6000, "all of them");
            Eq(null, fs.Note, "done");
            idx.RefreshAfter = TimeSpan.Zero;
            int least = int.MaxValue; string note = null; int looks = 0;
            fs.Warm();
            while (idx.Building) { least = Math.Min(least, idx.Count); note ??= fs.Note; looks++; }
            True(looks > 0, "looked while it was refreshed");
            True(least >= all, $"never fewer than before ({least} of {all})"); Eq(null, note, "and nothing said about it");

            // the same file found by two searches keeps each one's score
            var shared = new SearchResult { Name = "Report.txt", Folder = @"C:\D", Modified = DateTime.Now };
            var a = LocalIndex.Match(Array.Empty<SearchResult>(), new[] { shared }, "report", 5)[0]; double was = a.Score;
            LocalIndex.Match(Array.Empty<SearchResult>(), new[] { shared }, "t", 5);
            Eq(was, a.Score, "a later search doesn't change an earlier one's");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Scenario("text boxes: Backspace and the arrows take an emoji or an accented letter whole; a paste longer than fits keeps what fits; Ctrl+Y does again what Ctrl+Z undid")]
    public static void TextBoxesByCharacter()
    {
        var t = new TextBox(); double now = 0;
        void Key(int vk, bool ctrl = false, bool shift = false) => t.Key(vk, ctrl, shift, now += 2);
        string flag = "\U0001F1EF\U0001F1F5", family = "\U0001F468\u200D\U0001F469\u200D\U0001F467", e = "e\u0301";
        foreach (var one in new[] { "\U0001F600", flag, family, e })
        {
            t.Set("a" + one); Key(0x08); Eq("a", t.Text, "Backspace takes it whole");
            t.Set("a" + one); Key(0x24); Key(0x27); Key(0x2E); Eq("a", t.Text, "so does Delete");
            t.Set("a" + one + "b"); Key(0x25); Key(0x25); Eq(1, t.Caret, "and the arrows step over it");
        }
        t.Set(new string('x', 500) + "\U0001F600"); Key(0x08); Eq(500, t.Text.Length, "in a long text too");
        var p = new TextBox { MaxLength = 10 }; p.Set("12345");
        p.InsertForTest("abc\U0001F600defgh"); Eq("12345abc\U0001F600", p.Text, "what fits, no half emoji");
        t.Set(""); foreach (var w in new[] { "one ", "two ", "three" }) { now += 2; t.InsertForTest(w, now); }
        Key(0x5A, true); Key(0x5A, true); Eq("one ", t.Text, "undone twice");
        Key(0x59, true); Eq("one two ", t.Text, "Ctrl+Y"); Key(0x5A, true, true); Eq("one two three", t.Text, "Ctrl+Shift+Z");
        Key(0x5A, true); now += 2; t.InsertForTest("four", now); Key(0x59, true); Eq("one two four", t.Text, "something new typed: nothing to do again");
    }

    [Scenario("capture mode without a keyboard: every mode has a button to go and one to close; the check takes the whole screen when no area is picked, not the window behind it; undoing a text being changed puts it back")]
    public static void CaptureByButtons()
    {
        Ui.Reset(); Ui.Clock = new FakeClock();
        var screen = new RECT(0, 0, 1600, 900);
        var m = new Isola.Shell.Monitor(1, "S", screen, 96, true);
        var behind = new RECT(300, 0, 1300, 500);
        using var off = new Offscreen(1600, 900);
        CaptureOverlay New(CaptureOverlay.Kind k, Action<CaptureOverlay.Result> done)
        {
            var o = CaptureOverlay.ForTest(k, m, new Shot(0, 0, 1600, 900, new byte[1600 * 900 * 4]), new() { behind });
            o.Done = done; o.IsDown = _ => false; off.Draw(_ => o.Render(off.Ctx)); return o;
        }
        void Press(CaptureOverlay o, string id)
        {
            var r = o.ButtonRect(id) ?? throw new Exception("no button: " + id); var at = new POINT((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
            o.Moved(at, false); o.LeftDown(at); if (!o.Over) o.Settle(); Ui.Drain();
        }
        foreach (var (kind, name, _) in CaptureOverlay.Modes)
        {
            CaptureOverlay.Result got = null; bool closed = false;
            var o = New(kind, r => { got = r; closed = true; });
            Shot(off, "capture-" + name);
            Press(o, "close"); True(closed && got == null, name + ": closed by its button");
            if (kind == CaptureOverlay.Kind.Color) continue;
            o = New(kind, r => got = r); Press(o, "take");
            Eq((0, 0, 1600, 900), got.Shot != null ? (got.Shot.X, got.Shot.Y, got.Shot.W, got.Shot.H) : (got.Area.Left, got.Area.Top, got.Area.Width, got.Area.Height), name + ": the whole screen");
            got = null; o = New(kind, r => got = r);
            o.LeftDown(new POINT(400, 400)); o.Moved(new POINT(700, 600), false); o.LeftUp(new POINT(700, 600)); off.Draw(_ => o.Render(off.Ctx));
            Shot(off, "capture-area-" + name);
            Press(o, "take");
            Eq((400, 400), got.Shot != null ? (got.Shot.X, got.Shot.Y) : (got.Area.Left, got.Area.Top), name + ": the area");
        }
        var a = new Annotations { Current = Tool.Text };
        a.Down(new Vector2(10, 10)); foreach (char ch in "Hi \U0001F600") a.Char(ch, false); a.CommitText();
        var mark = a.Marks[0]; a.EditText(mark); a.Char('\b', false); Eq("Hi ", mark.Text, "Backspace takes an emoji whole");
        a.Undo(); Eq(1, a.Marks.Count, "still there"); Eq("Hi \U0001F600", mark.Text, "as it was");
    }
}
