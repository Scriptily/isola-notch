using System.Text;
using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;

using Box = Isola.Render.Box;

namespace Isola.Tests;

public static partial class Scenarios
{
    static ClipItem Words(string text, double minutesAgo, bool windows = false) => new() { Id = Guid.NewGuid().ToString(), Kind = "text", Text = text, At = DateTime.Now.AddMinutes(-minutesAgo), WindowsHad = windows };
    static string[] Texts(ClipboardHistory h) => h.Items.Select(i => i.Text).ToArray();

    /// <summary>Time passes, on Isola's clock and for its other threads, with its timers in it.</summary>
    static void Pass(double seconds) { for (double t = 0; t < seconds; t += 0.02) { Thread.Sleep(20); ((FakeClock)Ui.Clock).Advance(0.02); Ui.RunTimers(); Ui.Drain(); } }

    /// <summary>A bitmap as Windows hands a screenshot out.</summary>
    static byte[] Screenshot(int w, int h, byte seed)
    {
        var b = new byte[54 + w * h * 4]; b[0] = (byte)'B'; b[1] = (byte)'M';
        BitConverter.GetBytes(b.Length).CopyTo(b, 2); BitConverter.GetBytes(54).CopyTo(b, 10); BitConverter.GetBytes(40).CopyTo(b, 14);
        BitConverter.GetBytes(w).CopyTo(b, 18); BitConverter.GetBytes(h).CopyTo(b, 22); b[26] = 1; b[28] = 32;
        for (int i = 54; i < b.Length; i += 4) { int px = (i - 54) / 4; b[i] = (byte)(px % w / 50 * 10 + seed); b[i + 1] = (byte)(px / w / 50 * 12); b[i + 2] = seed; b[i + 3] = 255; }
        return b;
    }

    [Scenario("clipboard history kept: after a crash it's back in order, pictures at full size; encrypted on the disk; what's deleted, cleared or turned off is gone from the disk")]
    public static void ClipKeptRestarts()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-kept-" + Guid.NewGuid().ToString("N"));
        var was = Ui.Clock; Ui.Clock = new FakeClock();
        ClipboardHistory Isola(bool on = true) { var h = new ClipboardHistory { Max = 10 }; if (on) { h.Keep(new ClipKept(dir)); bool done = false; h.Changed += () => done = true; Until(() => done, "what was kept is read"); } return h; }
        string clip = null; uint seq = 5;
        void Wire(ClipboardHistory h) { h.Sequence = () => seq; h.Reader = () => clip; h.TextWriter = _ => { seq++; return true; }; }
        void Copy(ClipboardHistory h, string s, bool kept = true) { int n = h.Items.Count; clip = s; seq++; h.OnUpdate(); Pass(0.35); if (kept) Eq(s, h.Items[0].Text, "it's in the list"); else Eq(n, h.Items.Count, "nothing more in it"); }
        try
        {
            var a = Isola(); Wire(a); Eq(0, a.Items.Count, "nothing at first");
            Copy(a, "Room 4 at noon"); Copy(a, "Gate B12");
            var pic = new ClipItem { Id = "pic", Kind = "image", Text = "Image", At = DateTime.Now };
            var bmp = Screenshot(900, 500, 40); ClipboardHistory.Slim(pic, bmp, () => Task.FromResult(bmp)); True(pic.Whole != null, "a big picture");
            a.Items.Insert(0, pic);
            Copy(a, null, kept: false);   // a password manager's: marked private, so never read
            Copy(a, "Last words"); True(a.FlushKept(5000), "written");
            // a crash: nothing is closed. The next Isola finds it all
            var b = Isola(); Wire(b);
            Eq("Last words,Image,Gate B12,Room 4 at noon", string.Join(",", Texts(b)), "all of it is back, newest first");
            (int, int) size = default; b.ImageAgain = (s, png) => { size = (s.W, s.H); seq++; return true; };
            var back = b.Items.First(i => i.Kind == "image"); bool? ok = null; b.Copy(back, null, x => ok = x); Until(() => ok != null, "opened"); True(ok == true, "the picture can be copied again"); Eq((900, 500), size, "whole");
            True(ReferenceEquals(back, b.Items[0]), "and it's the latest now"); Eq(4, b.Items.Count, "once in the list");
            True(b.FlushKept(5000), "that's written too, so nothing in the folder is on its way");
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                var bytes = File.ReadAllBytes(f);
                foreach (var enc in new[] { Encoding.UTF8, Encoding.Unicode }) True(bytes.AsSpan().IndexOf(enc.GetBytes("Gate B12")) < 0, Path.GetFileName(f) + " doesn't show what was copied");
                True(bytes.AsSpan().IndexOf("PNG"u8) != 1 && bytes[0] != 'B', Path.GetFileName(f) + " isn't an open picture");
            }
            // deleted here, gone there: no copy of it anywhere in the folder
            b.Delete(back); b.Delete(b.Items.First(i => i.Text == "Gate B12")); True(b.FlushKept(5000), "written");
            Eq(1, Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length, "the picture's file is gone, and there's no spare copy of the list");
            var c = Isola(); Wire(c); Eq("Last words,Room 4 at noon", string.Join(",", Texts(c)), "and they don't come back");
            c.Clear(); True(c.FlushKept(5000), "written"); Eq(0, Isola().Items.Count, "cleared is cleared");
            Copy(c, "Again"); True(c.FlushKept(5000), "written"); True(Directory.Exists(dir), "kept");
            c.Keep(null); Until(() => !Directory.Exists(dir), "turned off: off the disk"); Eq("Again", string.Join(",", Texts(c)), "still in the list until Isola closes");
            Copy(c, "After"); Pass(0.3); False(Directory.Exists(dir), "and nothing more is written");
        }
        finally { Ui.Clock = was; try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("clipboard history kept for so many days: older clips go at the start, as time passes and as fewer are chosen, from the disk too; one copied again counts anew; never, or not kept at all, nothing goes")]
    public static void ClipKeptDays()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-kept-" + Guid.NewGuid().ToString("N"));
        var was = Ui.Clock; Ui.Clock = new FakeClock(); var now = DateTime.Now; var made = new List<ClipboardHistory>();
        ClipItem Ago(string s, double days) => new() { Id = s, Kind = "text", Text = s, At = now.AddDays(-days) };
        ClipboardHistory Isola(int days) { var h = new ClipboardHistory { Max = 20, KeepDays = days, Today = () => now, TextWriter = _ => true, ImageAgain = (_, _) => true }; made.Add(h); h.Keep(new ClipKept(dir)); bool done = false; h.Changed += () => done = true; Until(() => done, "what was kept is read"); return h; }
        string List(ClipboardHistory h) => string.Join(",", Texts(h));
        string Disk(ClipboardHistory h) { True(h.FlushKept(5000), "written"); return string.Join(",", new ClipKept(dir).Read().Select(i => i.Text)); }
        void Later(double seconds) { ((FakeClock)Ui.Clock).Advance(seconds); Ui.RunTimers(); Ui.Drain(); }
        try
        {
            var pic = new ClipItem { Id = "pic", Kind = "image", Text = "Image", At = now.AddDays(-20) }; var bmp = Screenshot(900, 500, 40); ClipboardHistory.Slim(pic, bmp, () => Task.FromResult(bmp));
            var store = new ClipKept(dir); store.Save(new[] { Ago("hour", 0.04), Ago("two", 2.9), Ago("week", 6.9), Ago("ten", 10), pic, Ago("month", 29.9), Ago("older", 31) }); True(store.Flush(5000), "a history of a month and a day");
            var never = Isola(0); Eq("hour,two,week,ten,Image,month,older", List(never), "never: all of it"); never.Keep(null); Until(() => !Directory.Exists(dir), "(off the disk)");
            store.Save(never.Items); True(store.Flush(5000), "put back");

            var a = Isola(30); Eq("hour,two,week,ten,Image,month", List(a), "30 days, at the start"); Eq(List(a), Disk(a), "and on the disk");
            // Isola is left running: no copy, no restart, only time
            now = now.AddDays(0.2); Later(1800); Eq("hour,two,week,ten,Image,month", List(a), "not looked at every minute"); Later(1900); Eq("hour,two,week,ten,Image", List(a), "gone within the hour"); Eq(List(a), Disk(a), "from the disk too");
            now = now.AddDays(3); Later(3700); Eq(5, a.Items.Count, "and it goes on looking");
            // copied again: it's as new as any
            var again = a.Items.First(i => i.Kind == "image"); bool? ok = null; a.Copy(again, null, x => ok = x); Until(() => ok != null, "opened"); True(ok == true, "the picture again"); Eq("Image", a.Items[0].Text, "it's the latest");
            a.KeepDays = 14; Eq("Image,hour,two,week,ten", List(a), "two weeks: the picture stays"); a.KeepDays = 7; Eq("Image,hour,two", List(a), "a week, at once"); Eq(List(a), Disk(a), "from the disk too");
            a.KeepDays = 0; now = now.AddDays(400); Later(4000); Eq("Image,hour,two", List(a), "never: a year later they're there");
            a.KeepDays = 1; Eq(0, a.Items.Count, "1 day: nothing's left"); Eq("", Disk(a), "nor on the disk"); False(Directory.GetFiles(dir, "*.pic").Any(), "nor the picture's file");
            // not kept: Windows' and Isola's list as they are, however old
            var m = new ClipboardHistory { Max = 20, KeepDays = 3, Today = () => now }; m.Items.Add(Ago("old", 90)); Later(8000); m.KeepDays = 7; m.Delete(new ClipItem { Id = "x" }); Eq("old", List(m), "a list that isn't kept isn't cut");
            // a number that isn't one of these deletes nothing
            foreach (var (given, want) in new[] { (30, 30), (1, 1), (3, 7), (7, 7), (14, 14), (0, 0), (60, 0), (-5, 0) }) { var c = new Config { ClipboardKeepDays = given }; c.Normalize(); Eq(want, c.ClipboardKeepDays, given + " in the file"); }
        }
        finally { foreach (var h in made) h.FlushKept(5000); Ui.Clock = was; try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("clipboard history kept: cleared while the saved one is still being read, it stays cleared; a damaged file starts empty; one too long or not a clip isn't kept")]
    public static void ClipKeptEdges()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-kept-" + Guid.NewGuid().ToString("N"));
        var was = Ui.Clock; Ui.Clock = new FakeClock();
        try
        {
            var store = new ClipKept(dir);
            store.Save(new[] { Words("Old", 5), Words(new string('x', ClipKept.MaxOne + 1), 6), new ClipItem { Id = "f", Kind = "files", Text = "a.txt", At = DateTime.Now } }); True(store.Flush(5000), "written");
            Eq("Old", string.Join(",", new ClipKept(dir).Read().Select(i => i.Text)), "only what can be put back, and not a book");
            var h = new ClipboardHistory { Max = 10 }; h.Keep(new ClipKept(dir)); h.Clear();
            Pass(0.6);
            Eq(0, h.Items.Count, "cleared before the saved one was in"); True(h.FlushKept(5000), "written"); Eq(0, new ClipKept(dir).Read().Count, "on the disk too");
            store.Save(new[] { Words("Old", 5) }); store.Flush(5000);
            var f = Directory.GetFiles(dir).Single(); var bytes = File.ReadAllBytes(f); bytes[bytes.Length / 2] ^= 0xff; File.WriteAllBytes(f, bytes);
            Eq(0, new ClipKept(dir).Read().Count, "damaged: empty, and no crash");
            File.WriteAllText(f, "{\"Items\":[{\"Kind\":\"text\",\"Text\":\"planted\"}]}"); Eq(0, new ClipKept(dir).Read().Count, "one written by something else isn't believed");
        }
        finally { Ui.Clock = was; try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("clipboard history kept beside Windows' own: each clip once, older ones after a restart stay, and what was deleted from Win+V goes here too")]
    public static void ClipKeptWithWindows()
    {
        var h = new ClipboardHistory { Max = 30 };
        string J(List<ClipItem> l) => string.Join(",", l.Select(i => i.Text));
        var now = new List<ClipItem> { Words("C", 1, true), Words("A", 9, true) };
        Eq("C,B,A,old", J(h.Merge(now, new() { Words("B", 5), Words("A", 20), Words("old", 60) }, false)), "from before the restart: by age, and A once");
        Eq("C,A,old", J(h.Merge(now, new() { now[0], Words("gone", 4, true), now[1], Words("old", 60) }, false)), "deleted with Win+V: gone here");
        Eq("old", J(h.Merge(new(), new() { Words("gone", 4, true), Words("old", 60) }, false)), "cleared there");
        // a full list drops its oldest: that wasn't deleted by anyone
        var full = Enumerable.Range(0, 25).Select(i => Words("w" + i, i, true)).ToList();
        var m = h.Merge(full, new() { Words("fell off", 40, true), Words("deleted", 3.5, true) }, true);
        Eq(26, m.Count, "one more than Windows'"); Eq("fell off", m[^1].Text, "the one that fell off the end"); False(m[^1].WindowsHad, "Isola's own now");
        Eq("fell off", h.Merge(full.Take(20).ToList(), m.Skip(25).ToList(), false)[^1].Text, "so it stays when the list is shorter again");
        h.Max = 5; Eq(5, h.Merge(full, m, true).Count, "never more than asked for");
    }

    [Scenario("settings: the clipboard panel and its emoji go on and off together, its shortcuts stay as they were chosen (dimmed while Win+V or Win+. is used instead), and the island's tab and the saved history are their own")]
    public static void ClipSettings()
    {
        var c = new Config(); True(c.ClipboardPanel && c.ClipboardTab, "panel and tab are there as Isola comes"); False(c.ClipboardKeep, "nothing is saved as Isola comes");
        Eq(("", "", true, true), ClipPanel.KeysFor(c), "Win+V and Win+. open them as Isola comes, in place of the shortcuts");
        c.ClipboardWinV = c.EmojiWinDot = false; Eq(("Win+Alt+V", "Win+Alt+.", false, false), ClipPanel.KeysFor(c), "both off: its own keys");
        c.ClipboardWinV = true; Eq(("", "Win+Alt+.", true, false), ClipPanel.KeysFor(c), "Win+V in place of the shortcut, the emoji's as it was");
        c.EmojiWinDot = true; Eq(("", "", true, true), ClipPanel.KeysFor(c), "and Win+. in place of the emoji's");
        Eq(("Win+Alt+V", "Win+Alt+.", true, true), ClipPanel.KeysFor(c, refused: true), "Windows won't let Win+V be picked out: the shortcuts, or nothing would open it");
        c.ClipboardPanel = false; Eq(("", "", false, false), ClipPanel.KeysFor(c), "off: none of them, the emoji's neither"); True(c.ClipboardOn, "the tab still lists what's copied");
        c.ClipboardPanel = true; c.Clipboard = false; Eq(("", "", true, true), ClipPanel.KeysFor(c), "without the tab the panel is all there"); True(c.ClipboardOn, "and lists what's copied");
        c.ClipboardPanel = false; False(c.ClipboardOn, "neither: nothing is"); c.Clipboard = true; c.HiddenTabs.Add("clipboard"); False(c.ClipboardOn, "a tab hidden in the list of tabs is off too");

        using var rig = KeySettings(); var ux = rig.W.UxForTest;
        // found by typing, and Enter lands on it
        void Go(string words, string id) { rig.W.TypeForTest(words); rig.Frames(25); rig.Shot("clip-search-" + id[2..]); Press(rig, Enter, frames: 60); Eq(id, ux.Focused, words + " leads to it"); }
        void Flip(string id) { ux.FocusOn(id); Press(rig, Space, frames: 25); rig.W.TypeForTest(" "); rig.Frames(10); }
        bool Can(string id) => Pressable(ux).Contains(id);
        Go("clipboard panel", "t:clippanel"); rig.Shot("clip-panel-on");
        True(Can("t:clipwinv") && Can("t:emojidot") && Can("t:blur") && Can("t:clip") && Can("t:clipkeep"), "one page has it all"); False(Can("ch:clipdays"), "nothing saved, nothing to delete");
        // as it comes Win+V and Win+. do it, and their shortcuts are dimmed
        True(rig.Cfg.ClipboardWinV && rig.Cfg.EmojiWinDot, "on as Isola comes"); Flip("t:clipwinv"); Flip("t:emojidot");
        // Win+V instead of the shortcut, which is dimmed and says what it said
        Flip("t:clipwinv"); True(rig.Cfg.ClipboardWinV, "Win+V"); False(Can("key:hkclip"), "the shortcut is dimmed"); Eq("Win+Alt+V", rig.W.KeysShownForTest["hkclip"], "with the same keys in it"); True(Can("key:hkemoji"), "the emoji's isn't"); rig.Shot("clip-winv-on");
        Flip("t:emojidot"); False(Can("key:hkemoji"), "with Win+. it is too"); Eq("Win+Alt+.", rig.W.KeysShownForTest["hkemoji"], "and the same"); rig.Shot("clip-both-on");
        rig.W.GoTo("Search & Keys"); rig.Frames(30); ux.FocusOn("key:hkmute"); Press(rig, Enter); Eq("hkmute", rig.W.KeyFieldForTest, "listening"); rig.W.KeyMessageForTest(0x104, 'V', 0x8 | 0x1 /*Win and Alt*/); rig.Frames(5);
        True(rig.W.KeySaysForTest?.Contains("Clipboard shortcut") == true, $"its keys are still its own: {rig.W.KeySaysForTest}"); rig.W.KeyMessageForTest(0x100, 0x1B, 0); rig.Frames(5); False(Pressable(ux).Any(i => i.StartsWith("t:clip")), "nothing of the clipboard on this page");
        rig.W.GoTo("Clipboard & Emoji"); rig.Frames(30); Flip("t:clipwinv"); Flip("t:emojidot"); True(Can("key:hkclip") && Can("key:hkemoji"), "back again"); Eq(("Win+Alt+V", "Win+Alt+."), (rig.Cfg.ClipboardHotkey, rig.Cfg.EmojiHotkey), "with the same keys");
        // the panel is the parent: off, all of it is
        Flip("t:clippanel"); False(rig.Cfg.ClipboardPanel, "turned off"); rig.Shot("clip-panel-off");
        foreach (var id in new[] { "key:hkclip", "key:hkemoji", "t:clipwinv", "t:emojidot" }) False(Can(id), id + " is dimmed"); Eq("Win+Alt+V", rig.W.KeysShownForTest["hkclip"], "as it was");
        True(rig.Cfg.Clipboard && Can("t:clip") && Can("t:clipkeep"), "the tab and what's saved are their own");
        Flip("t:clip"); False(rig.Cfg.ClipboardOn, "neither"); False(Can("t:clipkeep"), "nothing to save"); rig.Shot("clip-all-off"); Flip("t:clippanel");
        True(rig.Cfg.ClipboardPanel && Can("t:clipkeep"), "the panel alone is enough"); Flip("t:clip");
        Go("save clipboard", "t:clipkeep"); rig.Shot("clip-keep-off"); Press(rig, Space, frames: 25); rig.W.TypeForTest(" "); True(rig.Cfg.ClipboardKeep, "saved"); rig.Shot("clip-keep-on");
        Eq(30, rig.Cfg.ClipboardKeepDays, "for a month, unless told otherwise"); True(Can("ch:clipdays"), "how long can be chosen"); ux.FocusOn("ch:clipdays"); Press(rig, Enter, frames: 25); rig.Shot("clip-days"); Press(rig, 0x28, frames: 5); Press(rig, Enter, frames: 25); Eq(0, rig.Cfg.ClipboardKeepDays, "never"); rig.Shot("clip-days-never");
        rig.W.GoTo("Widgets"); rig.Frames(60); True(Can("t:shelf"), "Widgets"); False(Pressable(ux).Any(i => i.StartsWith("t:clip")), "has none of it but the tab in its list");
    }

    [Scenario("settings: turning off what would delete the saved clipboard history asks first, says how much there is, and does nothing until told; with nothing saved, or something left to show it, there's nothing to ask")]
    public static void ClipSavedAsksFirst()
    {
        using var rig = KeySettings(); var ux = rig.W.UxForTest; var hub = rig.HubForTest;
        void Flip(string id) { ux.FocusOn(id); Press(rig, Space, frames: 25); rig.W.TypeForTest(" "); rig.Frames(10); }
        void Click(string id) { ux.Find(id).Click(); rig.Frames(30); }
        rig.W.GoTo("Clipboard & Emoji"); rig.Frames(30);
        var had = hub.Clipboard; hub.Clipboard = new ClipboardHistory();
        Flip("t:clipkeep"); True(rig.Cfg.ClipboardKeep, "on, without a question"); Flip("t:clipkeep"); False(rig.Cfg.ClipboardKeep, "nothing copied yet: off without one"); Flip("t:clipkeep");
        hub.Clipboard.Showcase(new List<ClipItem> { new() { Id = "a", Kind = "text", Text = "Meet at the station", At = DateTime.Now }, new() { Id = "b", Kind = "text", Text = "example.com/tickets", At = DateTime.Now } });
        Flip("t:clipkeep"); Eq("Delete the saved clipboard history?", rig.W.ConfirmTitleForTest, "asked"); True(rig.Cfg.ClipboardKeep, "still on"); rig.Shot("clip-ask-keep");
        Click("reset:cancel"); True(rig.W.ConfirmTitleForTest == null && rig.Cfg.ClipboardKeep, "Cancel: as it was");
        Flip("t:clippanel"); True(rig.W.ConfirmTitleForTest == null && !rig.Cfg.ClipboardPanel, "the tab still shows it: nothing's deleted, nothing's asked");
        Flip("t:clip"); Eq("Delete the saved clipboard history?", rig.W.ConfirmTitleForTest, "the last of the two is asked about"); True(rig.Cfg.Clipboard, "and still on"); rig.Shot("clip-ask-both"); Click("reset:cancel");
        rig.W.GoTo("Widgets"); rig.Frames(40); Click("tabcheck:clipboard"); Eq("Delete the saved clipboard history?", rig.W.ConfirmTitleForTest, "hiding the tab in the list is the same"); False(rig.Cfg.HiddenTabs.Contains("clipboard"), "not yet"); Click("reset:cancel");
        rig.W.GoTo("Clipboard & Emoji"); rig.Frames(30); Flip("t:clip"); Click("reset:yes"); True(!rig.Cfg.Clipboard && !rig.Cfg.ClipboardOn, "told to: off"); Flip("t:clip"); True(rig.Cfg.ClipboardTab, "on again, unasked");
        Flip("t:clipkeep"); Click("reset:yes"); False(rig.Cfg.ClipboardKeep, "Delete: off");
        // found by the search, from another page: the same switches ask in the same popup, over the results
        Flip("t:clipkeep"); True(rig.Cfg.ClipboardKeep, "on again"); rig.W.GoTo("Sounds"); rig.Frames(20);
        rig.W.TypeSearchForTest("save the clipboard history"); rig.Frames(30); True(rig.W.HitsForTest.Contains("clipkeep"), "the search finds it");
        Click("t:clipkeep"); Eq("Delete the saved clipboard history?", rig.W.ConfirmTitleForTest, "asked there too"); True(rig.Cfg.ClipboardKeep, "nothing done yet"); rig.Frames(20); True(rig.W.BodyBlurForTest > 6, "the results blur behind it"); rig.Shot("clip-ask-search");
        Click("reset:cancel"); True(rig.W.ConfirmTitleForTest == null && rig.Cfg.ClipboardKeep, "Cancel: as it was, the results still there"); True(rig.W.HitsForTest.Contains("clipkeep"), "with the row");
        Click("t:clipkeep"); rig.W.KeyForTest(0x1B); rig.Frames(20); True(rig.W.ConfirmTitleForTest == null && rig.Cfg.ClipboardKeep, "Esc too");
        Click("t:clipkeep"); rig.W.TypeSearchForTest("save the clipboard"); rig.Frames(5); Eq(null, rig.W.ConfirmTitleForTest, "another search takes the popup away"); rig.Frames(25);
        Click("t:clipkeep"); Click("reset:yes"); False(rig.Cfg.ClipboardKeep, "Delete from the results: off"); rig.Shot("clip-asked-search");
        // the tab's row in the list of tabs, and the tab's own switch
        Click("t:clipkeep"); True(rig.Cfg.ClipboardKeep, "on, unasked"); rig.W.TypeSearchForTest("clipboard tab"); rig.Frames(30); rig.Shot("clip-search-tab");
        Click("t:clip"); Eq("Delete the saved clipboard history?", rig.W.ConfirmTitleForTest, "the tab's switch asks from the results"); Click("reset:yes"); False(rig.Cfg.ClipboardOn, "off"); Click("t:clip"); True(rig.Cfg.ClipboardTab, "and on again");
        True(rig.W.HitsForTest.Contains("tab:clipboard"), "its row in the list is found as well"); Click("tabcheck:clipboard"); Eq("Delete the saved clipboard history?", rig.W.ConfirmTitleForTest, "and asks"); Click("reset:cancel"); True(rig.Cfg.ClipboardTab, "still there");
        hub.Clipboard = had;

        // a reset says the history stays, and can be put back
        var r = Config.Reset(new Config { ClipboardKeep = true, ClipboardKeepDays = 7, ClipboardWinV = false }); Eq((true, 7, true), (r.ClipboardKeep, r.ClipboardKeepDays, r.ClipboardWinV), "a reset leaves what's saved");
        // turned off before the panel there was: nothing copied was listed, and still isn't
        var file = Path.Combine(Path.GetTempPath(), "isola-clip-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Config From(string json) { File.WriteAllText(file, json); return Config.Load(file); }
            False(From("{\"Clipboard\":false}").ClipboardOn, "off in 1.22: off"); False(Config.Load(file).ClipboardOn, "and the next time, from the file Isola saved");
            True(From("{\"Clipboard\":true}") is { ClipboardPanel: true, Clipboard: true }, "on in 1.22: the panel comes on");
            True(From("{\"Clipboard\":false,\"ClipboardPanel\":true}").ClipboardPanel, "the tab off and the panel on, as chosen since: as it was");
        }
        finally { foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(file) + "*")) File.Delete(f); }
    }

    /// <summary>How far, in whole pixels, <paramref name="b"/>'s letters are from <paramref name="a"/>'s, and how much of them then still differs (0 to 1).</summary>
    static (int dx, int dy, float off) Moved(float[,] a, float[,] b)
    {
        int h = a.GetLength(0), w = a.GetLength(1); const int m = 4;
        // the letters alone: the field's own fill changes with focus
        static float[,] Ink(float[,] s) { float bg = s.Cast<float>().OrderBy(v => v).ElementAt(s.Length / 2); var o = new float[s.GetLength(0), s.GetLength(1)]; for (int y = 0; y < o.GetLength(0); y++) for (int x = 0; x < o.GetLength(1); x++) o[y, x] = Math.Max(0, s[y, x] - bg); return o; }
        a = Ink(a); b = Ink(b); (int, int, float) best = (0, 0, float.MaxValue);
        for (int dy = -m; dy <= m; dy++) for (int dx = -m; dx <= m; dx++)
        {
            float d = 0, all = 0;
            for (int y = m; y < h - m; y++) for (int x = m; x < w - m; x++) { d += Math.Abs(a[y, x] - b[y + dy, x + dx]); all += a[y, x]; }
            True(all > 100, "there are letters to compare"); if (d / all < best.Item3) best = (dx, dy, d / all);
        }
        return best;
    }

    [Scenario("a field's hint stays exactly where it is when the field is clicked and left: the search box of Settings and a notice's reply box")]
    public static void HintsStayPut()
    {
        using (var rig = KeySettings())
        {
            rig.Frames(40); var f = rig.W.UxForTest.Find("f:search").Box; var part = new Box(f.X + 34, f.Y + 32 + 4, 120, f.H - 8);   // past the caret (and under the title bar, which boxes leave out)
            var idle = rig.Off.Luma(part); rig.W.FocusSearchForTest(); rig.Frames(40); var on = rig.Off.Luma(part); rig.Shot("hint-search"); True(on[0, 0] > idle[0, 0] + 3, "this is the box: it lights up");
            var (dx, dy, off) = Moved(idle, on); True((dx, dy) == (0, 0) && off < 0.15f, $"Settings' search: moved by {dx}, {dy}, {off:0.00} of it different");
            rig.W.KeyForTest(0x1B); rig.Frames(40); (dx, dy, off) = Moved(idle, rig.Off.Luma(part)); True((dx, dy) == (0, 0) && off < 0.02f, $"and left: {dx}, {dy}, {off:0.00}");
        }
        {
            var (isl, _, clock) = NewIsland(new Config { Glow = false }); using var o = new Offscreen(1000, 420);
            void Step(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); o.Draw(c => isl.Render(c)); } }
            var a = Alerts.Notification("3", "Example Chat", "Sam", "Are we still on?", null, 60); a.Reply = new ReplySpec { Placeholder = "Type a reply", Send = _ => { } };
            isl.Alert(a); Step(2); var f = isl.Ux.Find("alert:reply:box").Box; var part = new Box(MathF.Round(f.X) + 18, MathF.Round(f.Y) + 4, 90, f.H - 8);
            var idle = o.Luma(part); isl.FocusReply(a); Step(1); var (dx, dy, off) = Moved(idle, o.Luma(part)); True(o.Luma(part)[0, 0] > idle[0, 0] + 3, "this is the box: it lights up"); if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir) o.SavePng(Path.Combine(dir, "hint-reply.png"));
            True((dx, dy) == (0, 0) && off < 0.15f, $"a reply: moved by {dx}, {dy}, {off:0.00} of it different");
        }
    }

    [Scenario("a title with line breaks (a whole post given as its video's title) is one line: nothing of it shows above or below in the pill, the card or a notice")]
    public static void TitlesAreOneLine()
    {
        const string post = "The new version is out.\r\n\r\nThe whole app is only 3 MB.\n\nQuestions and pictures are welcome!";
        const string line = "The new version is out. The whole app is only 3 MB. Questions and pictures are welcome!";
        Eq(line, MediaService.Name("  " + post + "\n"), "as the island gets it"); Eq("", MediaService.Name(null), "none");
        True(MediaService.Name(new string('a', 5000)).Length <= 241, "a very long one is cut");
        byte[] Pic(string title, Action<Canvas, string> draw)
        {
            string f = Path.Combine(Path.GetTempPath(), "isola-line-" + Guid.NewGuid().ToString("N") + ".png");
            using (var o = new Offscreen(360, 120)) { o.Draw(c => { c.Fill(new Box(0, 0, 360, 120), Col.Hex(0x101014), 0); draw(c, title); }); o.SavePng(f); }
            var b = File.ReadAllBytes(f); File.Delete(f); return b;
        }
        foreach (var (what, draw) in new (string, Action<Canvas, string>)[]
        {
            ("sliding", (c, t) => c.Marquee(t, new Box(40, 45, 220, 30), 12.5f, Col.White, Vortice.DirectWrite.FontWeight.Medium, 100, tail: " - Someone\nelse".Replace("\n", t == post ? "\n" : " "), tailColor: Col.Gray(0.6f))),
            ("held still", (c, t) => { c.StillText = true; c.Marquee(t, new Box(40, 45, 220, 30), 12.5f, Col.White, Vortice.DirectWrite.FontWeight.Medium, 100); }),
            ("cut off", (c, t) => c.Text(t, new Box(40, 45, 220, 22), 13, Col.White)),
        })
            True(Pic(post, draw).AsSpan().SequenceEqual(Pic(line, draw)), what + ": drawn as one line");
        False(Pic("One\nTwo", (c, t) => c.Text(t, new Box(40, 20, 220, 60), 13, Col.White)).AsSpan().SequenceEqual(Pic("One Two", (c, t) => c.Text(t, new Box(40, 20, 220, 60), 13, Col.White))), "where there's room for more lines, they're kept");
    }

    [Scenario("the clipboard panel comes in once: the frames after it (the text cursor's blink, a key) don't start its fade again")]
    public static void ClipPanelComesInOnce()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-in-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
            var clock = new FakeClock(); var history = new ClipboardHistory(); history.Showcase(new[] { Words("Train at 7:40", 1) });
            var panel = new ClipPanel(history, new ClipPins(Path.Combine(dir, "pins.json")), new RecentGlyphs(Path.Combine(dir, "recent.dat")), () => new Config(), clock);
            using var off = new Offscreen(400, 500); var box = new Box(10, 8, ClipView.Width, ClipView.Height);
            panel.View.Open(ClipView.Clip);
            float Shown(double dt) { clock.Advance(dt); panel.View.Ux.Step(Math.Min(dt, 0.05)); off.Draw(c => panel.Render(c, box)); return off.AlphaColumn(200)[300] / 255f; }
            float first = Shown(1 / 60.0); True(first < 0.5f, $"it fades in ({first:0.00})");
            float last = first; for (int i = 0; i < 60; i++) { float v = Shown(1 / 60.0); True(v >= last - 0.01f, $"only ever more of it: {last:0.00}, then {v:0.00} at frame {i}"); last = v; }
            for (int i = 0; i < 4; i++) { float v = Shown(0.5); True(v > 0.98f, $"the cursor's blink, half a second on: still all there ({v:0.00})"); }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
