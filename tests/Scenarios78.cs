using Isola.App;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Vortice.Mathematics;
using Box = Isola.Render.Box;

namespace Isola.Tests;

/// <summary>The clipboard panel at the pointer: its keys, its list, where it goes, when it may, and its paste.</summary>
public static partial class Scenarios
{
    internal sealed class ClipRig : IDisposable
    {
        public readonly FakeClock Clock = new();
        public readonly ClipboardHistory History = new();
        public readonly ClipPins Pins;
        public readonly ClipView View;
        public readonly Offscreen Off;
        public readonly List<(string id, ClipUse how)> Chosen = new();
        /// <summary>The ones pasted with the panel staying.</summary>
        public readonly List<string> Stayed = new();
        public int Closed, Tone;
        public readonly RecentGlyphs Glyph;
        public readonly List<(string text, ClipUse how, bool stay)> Put = new();
        readonly string Off0;
        public string Dir => Off0;
        public float H = ClipView.Height;
        readonly string dir = Path.Combine(Path.GetTempPath(), "isola-clip-" + Guid.NewGuid().ToString("N"));
        public Box Panel => new(24, 24, ClipView.Width, H);

        public readonly EmojiTiles Tiles;
        /// <summary>Pictures kept between tests: drawing them is most of a test's time.</summary>
        static readonly string Cache = Path.Combine(Path.GetTempPath(), "isola-test-emoji");
        public ClipRig(IEnumerable<ClipItem> items = null, float scale = 2, bool atOnce = true, bool fresh = false)
        {
            Directory.CreateDirectory(dir);
            History.Showcase(items ?? Some());
            Pins = new ClipPins(Path.Combine(dir, "pins.json"));
            View = new ClipView(Clock) { History = History, Pins = Pins, Closed = () => Closed++, StayClick = () => false, CopyClick = () => false };
            Glyph = new RecentGlyphs(Path.Combine(dir, "recent.dat")); View.Recent = Glyph;
            View.Tone = () => Tone; View.SetTone = t => Tone = t; View.Insert = (t, how, stay) => Put.Add((t, how, stay));
            Off0 = dir;
            View.Chosen = (i, p, how, stay) => { Chosen.Add((i.Id, how)); if (stay) Stayed.Add(i.Id); }; View.ChosenText = (t, how) => Chosen.Add((t, how));
            Tiles = new EmojiTiles(fresh ? dir : Cache); View.Tiles = Tiles; EmojiTiles.AtOnce = atOnce;
            Off = new Offscreen((int)ClipView.Width + 48, (int)ClipView.Height + 48, scale); Off.Canvas.TextPicsKept = 260;
            Open();
        }
        public void Open(string tab = ClipView.Clip) { View.Open(tab); Step(0.5); }
        public void Step(double t, bool animate = true)
        {
            for (double d = 0; d < t; d += 1 / 60.0) { Clock.Advance(1 / 60.0); View.Ux.Step(1 / 60.0); Off.Draw(c => { c.Fill(new Box(0, 0, 2000, 2000), Col.Hex(0x3a4250), 0); View.Draw(c, Panel, false, animate); }); }
        }
        public void Key(int vk, bool ctrl = false, bool shift = false) { View.Key(new PanelKey(vk, ctrl, shift, null)); Step(0.02); }
        public void Type(string s) { foreach (char ch in s) View.Key(new PanelKey(0, false, false, ch.ToString())); Step(0.02); }
        public string Sel => View.Selected?.Id;
        public void Shot(string name) { if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } s) Off.SavePng(Path.Combine(s, "panel-" + name + ".png")); }
        public void Dispose() { Tiles.Dispose(); EmojiTiles.AtOnce = false; Off.Dispose(); try { Directory.Delete(dir, true); } catch { } }

        public static byte[] Picture(int w, int h, uint a, uint b)
        {
            string f = Path.Combine(Path.GetTempPath(), "isola-pic-" + Guid.NewGuid().ToString("N") + ".png");
            using (var o = new Offscreen(w, h)) { o.Draw(c => { c.Fill(new Box(0, 0, w, h), Col.Hex(a), 0); c.Fill(new Box(w * 0.1f, h * 0.2f, w * 0.5f, h * 0.5f), Col.Hex(b), 12); }); o.SavePng(f); }
            var by = File.ReadAllBytes(f); File.Delete(f); return by;
        }
        public static ClipItem[] Some()
        {
            var t = DateTime.Now;
            return new ClipItem[]
            {
                new() { Id = "t1", Kind = "text", Text = "Thursday works. I'll book the room for ten and send the agenda tonight.", At = t.AddSeconds(-20) },
                new() { Id = "l1", Kind = "text", Text = "https://www.example.com/docs/getting-started?tab=windows", At = t.AddMinutes(-3) },
                new() { Id = "i1", Kind = "image", Text = "Image", Image = Picture(640, 360, 0x24507a, 0xf2c14e), At = t.AddMinutes(-8) },
                new() { Id = "c1", Kind = "text", Text = "#14D4C4", At = t.AddMinutes(-12) },
                new() { Id = "t2", Kind = "text", Text = "    public static int Add(int a, int b)\r\n    {\r\n        return a + b;\r\n    }", At = t.AddMinutes(-25) },
                new() { Id = "t3", Kind = "text", Text = "Invoice 2041", At = t.AddMinutes(-40) },
                new() { Id = "f1", Kind = "files", Text = "report.pdf", At = t.AddHours(-1) },
                new() { Id = "t4", Kind = "text", Text = "12 Maple Street", At = t.AddHours(-2) },
                new() { Id = "t5", Kind = "text", Text = "SELECT name FROM parts WHERE stock < 5", At = t.AddHours(-3) },
                new() { Id = "t6", Kind = "text", Text = "two soups, one bread", At = t.AddHours(-5) },
            };
        }
    }

    [Scenario("the clipboard panel by keyboard: the last copy is selected on opening, arrows, pages, Home, End and Ctrl+J/K move, Enter, Shift+Enter, Ctrl+Enter, Ctrl+V, Ctrl+C and Ctrl+number choose, Esc clears and then closes")]
    public static void ClipPanelKeys()
    {
        using var r = new ClipRig();
        r.Shot("open");
        Eq("t1", r.Sel, "opened on the last thing copied");
        r.Key(0x28); Eq("l1", r.Sel, "down"); r.Key(0x26); r.Key(0x26); Eq("t6", r.Sel, "up from the first goes to the last");
        r.Step(0.4); r.Shot("last");
        True(r.View.TopForTest > 50, "and it's scrolled to");
        r.Key(0x28); Eq("t1", r.Sel, "and down again to the first"); Near(0, r.View.TopForTest, 0.01, "from the top");
        r.Key(0x23); Eq("t6", r.Sel, "End"); r.Key(0x24); Eq("t1", r.Sel, "Home");
        r.Key(0x22); True(r.Sel is not ("t1" or "l1"), "Page Down goes further than one"); r.Key(0x21); Eq("t1", r.Sel, "Page Up comes back");
        r.Key('J', ctrl: true); Eq("l1", r.Sel, "Ctrl+J"); r.Key('K', ctrl: true); Eq("t1", r.Sel, "Ctrl+K");
        r.Key(0x0D); Eq(("t1", ClipUse.Paste), r.Chosen[^1], "Enter pastes");
        r.Key(0x0D, shift: true); Eq(("t1", ClipUse.Plain), r.Chosen[^1], "Shift+Enter, its words alone");
        r.Key(0x0D, ctrl: true); Eq(("t1", ClipUse.Copy), r.Chosen[^1], "Ctrl+Enter only copies");
        r.Key('C', ctrl: true); Eq(("t1", ClipUse.Copy), r.Chosen[^1], "so does Ctrl+C");
        r.Key('V', ctrl: true); Eq(("t1", ClipUse.Paste), r.Chosen[^1], "Ctrl+V pastes");
        r.Key('V', ctrl: true, shift: true); Eq(("t1", ClipUse.Plain), r.Chosen[^1], "Ctrl+Shift+V, plain");
        r.Key('3', ctrl: true); Eq(("i1", ClipUse.Paste), r.Chosen[^1], "Ctrl+3 is the third");
        r.Key(0x62, ctrl: true); Eq(("l1", ClipUse.Paste), r.Chosen[^1], "from the number pad too");
        int n = r.Chosen.Count; r.Type("zzz"); r.Key(0x0D); r.Key('1', ctrl: true); r.Key(0x28); r.Key(0x27); r.Key(0x2E); Eq(n, r.Chosen.Count, "with nothing found, Enter does nothing");
        r.Step(0.4); r.Shot("nothing");
        r.Key(0x1B); Eq("", r.View.QueryForTest, "Esc clears the search"); Eq(0, r.Closed, "and stays open"); r.Key(0x1B); Eq(1, r.Closed, "and then closes");
        r.View.ControlHeld(true); r.Step(0.3); r.Shot("ctrl"); r.View.ControlHeld(false);
    }

    [Scenario("the clipboard panel's search and kinds: typing narrows it without case or accents and selects the first match, the caret keys work in what's typed, Tab goes round only the kinds there are")]
    public static void ClipPanelSearch()
    {
        using var r = new ClipRig();
        r.Key(0x28); r.Type("INV"); Eq("t3", r.Sel, "found, selected"); Eq(1, r.View.RowsForTest.Count(x => x.Item != null), "alone");
        r.Step(0.3); r.Shot("search");
        r.Key(0x25); r.Type("x"); Eq("INxV", r.View.QueryForTest, "Left moves in what's typed"); False(r.View.LookForTest, "and Right only opens the item from its end");
        r.Key(0x27); False(r.View.LookForTest, "not yet at the end"); Eq(0, r.View.RowsForTest.Count, "nothing has that in it");
        r.Key('A', ctrl: true); r.Key(0x08); Eq("", r.View.QueryForTest, "Ctrl+A and Backspace clear it");
        Eq("all,text,link,image,files", string.Join(",", r.View.KindsForTest), "the kinds that are there");
        r.Key(0x09); Eq(ClipRows.Text, r.View.KindForTest, "Tab"); r.Key(0x09); Eq("l1", r.Sel, "links"); r.Step(0.4); r.Shot("links");
        r.Key(0x09, shift: true); r.Key(0x09, shift: true); Eq(ClipRows.All, r.View.KindForTest, "Shift+Tab back"); r.Key(0x09, shift: true); Eq("f1", r.Sel, "and round to the last");
        using var one = new ClipRig(new[] { new ClipItem { Id = "a", Kind = "text", Text = "only this", At = DateTime.Now } });
        Eq(1, one.View.KindsForTest.Count, "one kind only: nothing to filter"); one.Shot("one"); one.Key(0x09); Eq("a", one.Sel, "and Tab does nothing");
    }

    [Scenario("several clips pasted as one: Shift and the arrows mark them and unmark on the way back, pictures and files are passed over, Ctrl+Space marks one, Enter pastes them in the order they're numbered, Delete deletes them at once, Esc unmarks")]
    public static void ClipPanelTogether()
    {
        using var r = new ClipRig();
        r.Key(0x28, shift: true); Eq("t1,l1", r.View.MarksForTest, "this one and the next"); r.Step(0.4); r.Shot("together");
        r.Key(0x28, shift: true); Eq("t1,l1", r.View.MarksForTest, "not a picture"); Eq("i1", r.Sel, "passed over"); Eq(null, r.View.SaidForTest, "without a word"); r.Key(0x28, shift: true); Eq("t1,l1,c1", r.View.MarksForTest, "the one after it"); r.Step(0.4); r.Shot("together-three");
        r.Key(0x26, shift: true); r.Key(0x26, shift: true); Eq("t1,l1,c1", r.View.MarksForTest, "back over the picture"); r.Key(0x28, shift: true); r.Key(0x28, shift: true); r.Key(0x26, shift: true); r.Key(0x26, shift: true); r.Key(0x26, shift: true); r.Key(0x1B); Eq("", r.View.MarksForTest, "Esc takes them off"); Eq(0, r.Closed, "and stays open");
        r.Key(0x24); r.Key(0x28, shift: true); r.Key(0x26, shift: true); Eq("t1", r.View.MarksForTest, "back over one takes it off again"); r.Key(0x1B);
        r.Key(0x23); r.Key(0x20, ctrl: true); Eq("t6", r.View.MarksForTest, "Ctrl+Space"); r.Type("maple"); r.Key(0x20, ctrl: true); Eq("t6,t4", r.View.MarksForTest, "one found by typing joins them"); r.Key(0x1B); Eq("t6,t4", r.View.MarksForTest, "clearing the search keeps them");
        r.Key(0x0D); Eq(("two soups, one bread\r\n12 Maple Street", ClipUse.Paste), r.Chosen[^1], "Enter: in the order they were marked, a line each"); r.Key(0x0D, ctrl: true); Eq(ClipUse.Copy, r.Chosen[^1].how, "Ctrl+Enter only copies them");
        string sel = r.Sel; r.Key(0x20, ctrl: true); False(r.View.MarksForTest.Split(',').Contains(sel) && sel is "t6" or "t4", "and off again"); r.Key(0x1B); Eq("", r.View.MarksForTest, "none");
        r.Key(0x24); r.Key(0x28, shift: true); r.Key(0x2E); Eq("2 deleted", r.View.SaidForTest, "Delete: all of them"); False(r.View.RowsForTest.Any(x => x.Item?.Id is "t1" or "l1"), "gone"); Eq("", r.View.MarksForTest, "with their marks"); r.Key('Z', ctrl: true); True(r.View.RowsForTest.Any(x => x.Item?.Id == "t1") && r.View.RowsForTest.Any(x => x.Item?.Id == "l1"), "and one Ctrl+Z brings both back");
        r.Key(0x24); r.Key(0x28, shift: true); r.History.Items.RemoveAll(i => i.Id == "t1"); r.Step(0.1); Eq("l1", r.View.MarksForTest, "one that's gone from the history isn't pasted");
        r.Open(); Eq("", r.View.MarksForTest, "opened again, nothing is marked");
        r.Key(0x28); r.Key(0x20, ctrl: true); Eq("Only text can be pasted together", r.View.SaidForTest, "a picture says why not");
    }

    [Scenario("Paste as, from the keyboard: Ctrl+E lists the other forms of what's selected, numbers and arrows choose, Esc goes back, a picture's words are read, and a late answer changes nothing")]
    public static void ClipPanelPasteAs()
    {
        using var r = new ClipRig(ClipRig.Some().Append(new ClipItem { Id = "u", Kind = "text", Text = "https://www.example.com/a?id=7&utm_source=news&fbclid=abc#top", At = DateTime.Now.AddHours(-9) }));
        r.Key('E', ctrl: true); True(r.View.OtherForTest, "Ctrl+E"); Eq("UPPERCASE,lowercase,Title Case", r.View.FormsForTest, "a sentence"); r.Step(0.5); r.Shot("as-text"); r.Key('2'); Eq((ClipRig.Some()[0].Text.ToLower(), ClipUse.Paste), r.Chosen[^1], "2 pastes the second");
        r.Key(0x28); r.Key(0x0D, ctrl: true); Eq((ClipRig.Some()[0].Text.ToLower(), ClipUse.Copy), r.Chosen[^1], "Ctrl+Enter copies the one the arrows are on"); r.Key(0x26); r.Key(0x26); Eq(2, r.View.FormForTest, "round from the first to the last"); r.Key(0x1B); False(r.View.OtherForTest, "Esc goes back"); Eq(0, r.Closed, "without closing");
        r.Key(0x23); r.Key('E', ctrl: true); Eq("Without tracking,Markdown link", r.View.FormsForTest, "a link"); r.Step(0.5); r.Shot("as-link"); r.Key(0x0D); Eq("https://www.example.com/a?id=7#top", r.Chosen[^1].id, "what it needs stays"); r.Type("maple"); False(r.View.OtherForTest, "typing searches"); Eq("t4", r.Sel, "and finds"); r.Key(0x1B);
        r.Type("#14"); r.Key('E', ctrl: true); Eq("RGB,HSL,OKLCH", r.View.FormsForTest, "a color"); r.Step(0.5); r.Shot("as-color"); r.Key(0x25); r.Type("d"); r.Key(0x1B);
        r.Key(0x24); r.Key(0x28, shift: true); r.Key('E', ctrl: true); True(r.View.FormsForTest.StartsWith("One line,Bulleted list"), "two together: " + r.View.FormsForTest); r.Step(0.5); r.Shot("as-two"); r.Key('1'); Eq(ClipRig.Some()[0].Text + " " + ClipRig.Some()[1].Text, r.Chosen[^1].id, "both, on one line"); r.Key(0x1B); r.Key(0x1B);
        Action<string> read = null; r.View.ReadPicture = (_, done) => read = done; r.Key(0x24); r.Key(0x28); r.Key(0x28); Eq("i1", r.Sel, "a picture"); r.Key('E', ctrl: true); r.Step(0.4); r.Shot("as-reading"); int n = r.Chosen.Count; r.Key(0x0D); Eq(n, r.Chosen.Count, "Enter waits for it to be read");
        read("Room 12\r\nTen o'clock"); r.Step(0.3); r.Shot("as-image"); True(r.View.FormsForTest.StartsWith("Text in the image,One line"), r.View.FormsForTest); r.Key(0x0D); Eq("Room 12\r\nTen o'clock", r.Chosen[^1].id, "its words");
        r.Key(0x1B); r.Key('E', ctrl: true); var late = read; r.Key(0x1B); late("too late"); False(r.View.OtherForTest, "an answer after going back changes nothing"); r.Key('E', ctrl: true); read(""); False(r.View.OtherForTest, "none in it"); Eq("No text in this image", r.View.SaidForTest, "and says so");
        r.Key('E', ctrl: true); read(null); Eq("Couldn't read this image", r.View.SaidForTest, "or that it couldn't");
        r.Type("report"); r.Key('E', ctrl: true); False(r.View.OtherForTest, "files have no other form"); r.Key(0x1B); r.Key(0x24); r.Key(0x27); r.Step(0.5); True(r.View.Ux.Find("do:as") != null, "a button for the mouse"); r.Shot("look-as");
    }

    [Scenario("the other forms of a text: only ones that change it, never more than the panel shows, JSON's numbers and a link's own parts untouched, colors that agree with each other")]
    public static void ClipFormsMade()
    {
        void Same(string want, string got, string what = "what was asked for") => Eq(want, got, what);
        string F(string t, string name) => ClipForms.Of(t).FirstOrDefault(f => f.Name == name)?.Text; string All(string t) => string.Join(",", ClipForms.Of(t).Select(f => f.Name));
        Same("", All("   \r\n "), "nothing"); Same("", All("2041"), "a number has no other form"); Same("Trimmed", All("  2041 ")); Same("UPPERCASE,Title Case", All("already lower"), "not the one it already is");
        Same("if (a)\r\n{\r\n    b();\r\n}", F("\r\n        if (a)\r\n        {\r\n            b();\r\n        }\r\n", "Without indentation"), "moved left together"); Same("if (a)\n{\n    b();\n}", F("if (a)\n        {\n            b();\n        }", "Without indentation"), "copied from the middle of its first line");
        Same("b\na\nb".Replace("\n", " "), F("b\na\nb", "One line")); Same("a\nb\nb", F("b\na\nb", "Sorted A to Z")); Same("b\na", F("b\na\nb", "No repeated lines")); Same("- b\n- a", F("* b\n\n\u2022 a", "Bulleted list"), "bullets there already aren't doubled"); True(ClipForms.Of("  b x\n  A y\n  b x").Count <= ClipForms.Most, "no more than fit");
        Same("{\r\n  \"id\": 12345678901234567890,\r\n  \"n\": 1.50,\r\n  \"s\": \"caf\u00e9 <b>\"\r\n}", F("{\"id\":12345678901234567890,\"n\":1.50,\"s\":\"caf\u00e9 <b>\"}", "Tidy JSON"), "JSON"); Same("{\"a\":[1,2]}", F("{ \"a\": [ 1, 2, ] }", "JSON on one line")); False(All("{ not json }").Contains("JSON"), "braces alone aren't"); False(All("{ \"a\": 1 /* why */ }").Contains("JSON"), "nor with a note that would be lost");
        foreach (var (from, to) in new[] { ("https://youtu.be/abc?si=XyZ&t=42", "https://youtu.be/abc?t=42"), ("https://x.com/a/status/1?s=20&t=abc", "https://x.com/a/status/1"), ("https://a.example.com/?q=utm&UTM_Medium=x", "https://a.example.com/?q=utm"), ("https://example.com/p?s=2&t=9", null), ("https://example.com/#a?utm_source=b", null) })
            Same(to, F(from, "Without tracking"), from);
        Same("[example.com](https://www.example.com/a_%28b%29)", F("www.example.com/a_(b)", "Markdown link"));
        Same("rgb(255, 0, 0)|hsl(0, 100%, 50%)|oklch(62.8% 0.258 29.2)", string.Join("|", ClipForms.Of("#f00").Skip(1).Select(f => f.Text)), "red"); Same("#8B5CF6", F("rgb(139, 92, 246)", "Hex")); Same("hsl(258, 90%, 66%)", F("#8B5CF6", "HSL")); Same("oklch(100% 0 0)", F("#fff", "OKLCH"), "white has no hue"); Same("", All("rgba(1, 2, 3, 0.5)"), "see-through ones are left alone");
        Same("a\r\nb", ClipForms.Together(new[] { "a\r\n", "\nb" })); Eq(0, ClipForms.Of(new string('a', ClipForms.Longest + 1)).Count, "a file's worth is left alone");
    }

    [Scenario("the clipboard panel deletes, takes it back and pins from the keyboard: Delete hides it at once and removes it only once the panel closes, Ctrl+Z brings it back, Ctrl+P pins and unpins, what can't be pinned says so")]
    public static void ClipPanelDeleteAndPin()
    {
        using var r = new ClipRig();
        r.Key(0x28); r.Key(0x2E);
        False(r.View.RowsForTest.Any(x => x.Item?.Id == "l1"), "gone from the list"); Eq("i1", r.Sel, "the next one is selected");
        True(r.History.Items.Any(i => i.Id == "l1"), "but not yet from the history"); r.Step(0.3); r.Shot("deleted");
        r.Key('Z', ctrl: true); Eq("l1", r.Sel, "Ctrl+Z brings it back, selected");
        r.Key(0x2E); r.View.Settle(); False(r.History.Items.Any(i => i.Id == "l1"), "closed, it's deleted");
        r.Open(); r.Key('P', ctrl: true); Eq(1, r.Pins.Items.Count, "Ctrl+P pins"); Eq("Pinned", r.View.SaidForTest, "and says so"); r.Step(0.3); r.Shot("pinned");
        Eq("pin:" + r.Pins.Items[0].Id, r.Sel, "still selected, among the pins"); r.Key('P', ctrl: true); Eq(0, r.Pins.Items.Count, "the same key undoes it"); Eq("t1", r.Sel, "back in its place"); r.Key('P', ctrl: true);
        Eq(ClipRows.Pinned, r.View.KindsForTest[1], "pins have their own filter");
        r.Open(); r.Key(0x09); True(r.Sel.StartsWith("pin:") || r.View.RowsForTest.Any(x => x.Pin != null), "listed there"); r.Key('P', ctrl: true); Eq(0, r.Pins.Items.Count, "and again unpins");
        r.Open(); int f = r.View.RowsForTest.FindIndex(x => x.Item?.Id == "f1"); for (int i = 0; i < f; i++) r.Key(0x28);
        r.Key('P', ctrl: true); Eq("Files can't be pinned", r.View.SaidForTest, "files say why not");
        r.Type("ab"); r.Key(0x25); r.Key(0x2E); Eq("a", r.View.QueryForTest, "Delete inside what's typed deletes a letter");
        r.Open(); r.Key(0x28); Eq("i1", r.Sel, "on the second");
        r.History.Showcase(ClipRig.Some().Prepend(new ClipItem { Id = "new", Kind = "text", Text = "copied meanwhile", At = DateTime.Now })); r.Step(0.1);
        Eq("i1", r.Sel, "something copied meanwhile doesn't move it to another"); r.Key(0x0D); Eq("i1", r.Chosen[^1].id, "so Enter pastes what was picked");
    }

    [Scenario("the clipboard panel shows the whole of an item from the keyboard: Right opens it, Up and Down go through items there, Page Down reads on, Left or Esc goes back, typing goes back to searching; F1 lists the keys")]
    public static void ClipPanelLook()
    {
        var items = ClipRig.Some().Append(new ClipItem { Id = "long", Kind = "text", Text = string.Join("\r\n", Enumerable.Range(1, 200).Select(n => $"Line {n} of the log")), At = DateTime.Now.AddHours(-9) });
        using var r = new ClipRig(items);
        r.Key(0x27); True(r.View.LookForTest, "Right"); r.Step(0.6); r.Shot("look");
        r.Key(0x28); r.Key(0x28); Eq("i1", r.Sel, "Down is the next one"); r.Step(0.6); r.Shot("look-image");
        r.Key(0x25); False(r.View.LookForTest, "Left goes back"); r.Key(0x5D); True(r.View.LookForTest, "the menu key opens it too"); r.Key(0x1B); False(r.View.LookForTest, "Esc goes back"); Eq(0, r.Closed, "without closing");
        r.Key(0x23); r.Key(0x27); r.Step(0.6); r.Key(0x22); r.Step(0.6); Eq("long", r.Sel, "Page Down scrolls it"); r.Shot("look-long");
        r.Type("maple"); False(r.View.LookForTest, "typing searches"); Eq("t4", r.Sel, "and finds");
        r.Key(0x70); True(r.View.HelpForTest, "F1"); r.Step(0.6); r.Shot("help"); r.Key(0x1B); False(r.View.HelpForTest, "Esc"); Eq("maple", r.View.QueryForTest, "leaves the search");
        Eq(("example.com", "/docs/a?b=1"), ClipView.Site("https://www.example.com/docs/a?b=1"), "a link's site first");
    }

    [Scenario("the clipboard panel by mouse and finger: a still pointer selects nothing, moving selects, a click pastes, with Shift it stays for more, Ctrl marks it, a held finger shows everything there is to do")]
    public static void ClipPanelMouse()
    {
        using var r = new ClipRig();
        var b = r.View.Ux.Find("row:1").Box;
        r.View.Ux.Move(b.CX, b.CY); r.Step(0.1); Eq("t1", r.Sel, "a list under a still pointer keeps its selection");
        r.View.PointerMoved(b.CX, b.CY + 1); Eq("l1", r.Sel, "moved, it selects"); r.Step(0.4); r.Shot("hover");
        // the last one in view shows only its top: pointing at it doesn't pull the list along under the pointer
        var part = Enumerable.Range(0, 10).Select(i => r.View.Ux.Find("row:" + i)).Last(z => z != null); float top = r.View.TopForTest;
        r.View.PointerMoved(part.Box.CX, part.Box.CY); r.Step(0.3); False(r.Sel == "l1", "that one is selected"); Eq(top, r.View.TopForTest, "and the list stays where it is");
        r.View.PointerMoved(b.CX, b.CY); r.Step(0.3);
        True(r.View.Ux.Find("row:1:pin") != null && r.View.Ux.Find("row:1:more") != null && r.View.Ux.Find("row:0:pin") == null, "the selected one has its buttons");
        void Click(float x, float y) { r.View.Ux.Down(x, y); r.View.Ux.Up(x, y); r.Step(0.02); }
        Click(b.CX, b.CY); Eq(("l1", ClipUse.Paste), r.Chosen[^1], "a click pastes");
        Eq(0, r.Stayed.Count, "and closes"); r.View.StayClick = () => true; Click(b.CX, b.CY); Eq(("l1", ClipUse.Paste), r.Chosen[^1], "Shift pastes too"); Eq("l1", string.Join(",", r.Stayed), "and stays for more"); r.View.StayClick = () => false;
        int said = r.Chosen.Count; r.View.CopyClick = () => true; Click(b.CX, b.CY); Eq("l1", r.View.MarksForTest, "Ctrl marks it"); r.View.CopyClick = () => false; r.Step(0.3); var first = r.View.Ux.Find("row:0").Box; Click(first.CX, first.CY); Eq("l1,t1", r.View.MarksForTest, "and then a click does"); r.Step(0.3);
        Click(b.CX, b.CY); Eq("t1", r.View.MarksForTest, "again, no longer"); Eq(said, r.Chosen.Count, "nothing pasted yet"); var go = r.View.Ux.Find("together").Box; Click(go.CX, go.CY); Eq(ClipUse.Paste, r.Chosen[^1].how, "the foot pastes them"); Click(first.CX, first.CY); r.Step(0.3); r.View.PointerMoved(b.CX, b.CY); r.Step(0.1);
        var more = r.View.Ux.Find("row:1:more").Box; int n = r.Chosen.Count; Click(more.CX, more.CY); Eq(n, r.Chosen.Count, "its buttons don't paste it too"); True(r.View.LookForTest, "it opens"); r.Step(0.6); var del = r.View.Ux.Find("do:del").Box; Click(del.CX, del.CY); False(r.View.RowsForTest.Any(x => x.Item?.Id == "l1"), "where it can be deleted"); r.Key(0x1B); r.Step(0.6);
        r.View.Ux.Find("row:0").Hold(); r.Step(0.6); True(r.View.LookForTest && r.View.Ux.Find("do:pin") != null && r.View.Ux.Find("do:del") != null, "a finger held on one gets them as words");
    }

    [Scenario("the clipboard panel's keys are picked out of what's typed: its own go to it, Windows' shortcuts, Alt+Tab, volume keys and its own shortcut go on, AltGr letters type, Alt+F4 closes the panel and never the window behind")]
    public static void ClipPanelTakesItsKeys()
    {
        (PanelKeys.Goes goes, PanelKey key) D(int vk, bool c = false, bool s = false, bool a = false, bool w = false, string t = "x") => PanelKeys.Decide(vk, c, s, a, w, new (uint, uint)[] { (Win32.MOD_CONTROL | Win32.MOD_ALT, 'H') }, () => t);
        foreach (int vk in new[] { 0x26, 0x28, 0x25, 0x27, 0x21, 0x22, 0x23, 0x24, 0x0D, 0x1B, 0x09, 0x08, 0x2E, 0x5D, 0x70 }) Eq(PanelKeys.Goes.ToPanel, D(vk).goes, $"its own: {vk:X}");
        Eq("x", D('A').key.Text, "letters type"); Eq(null, D('P', c: true).key.Text, "with Ctrl they don't"); True(D('P', c: true).key.Ctrl, "they work it");
        foreach (var (k, what) in new[] { (D('D', w: true), "Win+D"), (D(0x5B), "the Windows key"), (D(0x09, a: true), "Alt+Tab"), (D(0x1B, c: true), "Ctrl+Esc"), (D(0x1B, c: true, s: true), "the Task Manager"), (D(0xAF), "volume"), (D(0x2C), "Print Screen"), (D(0x10), "Shift"), (D(0x74), "F5"), (D('H', c: true, a: true), "its own shortcut") })
            Eq(PanelKeys.Goes.Through, k.goes, what + " goes on");
        Eq("\u20ac", D('E', c: true, a: true, t: "\u20ac").key.Text, "AltGr types"); False(D('E', c: true, a: true, t: "\u20ac").key.Ctrl, "and isn't Ctrl");
        Eq(PanelKeys.Goes.Through, D('J', c: true, a: true, t: null).goes, "Ctrl+Alt+J is someone's shortcut");
        Eq(0x1B, D(0x73, a: true).key.Vk, "Alt+F4 closes the panel");
    }

    [Scenario("the clipboard panel's hook: a key it kept is kept until it's let go, even after the panel closed; Win+V asks once however long it's held and never opens Start; its own paste passes; keys flow again when the panel doesn't answer")]
    public static void ClipPanelHook()
    {
        var down = new HashSet<int>(); var got = new List<PanelKey>(); var posted = new Queue<Action>(); int asked = 0, masks = 0, dots = 0;
        var k = new PanelKeys { Pressed = got.Add, Asked = e => { if (e) dots++; else asked++; } };
        k.IsDown = down.Contains; k.TextOf = (vk, _, _, _, _) => ((char)vk).ToString(); k.Mask = () => masks++; k.Post = posted.Enqueue;
        void Run() { while (posted.Count > 0) posted.Dequeue()(); }
        long t = 1000;
        False(k.OnKey('A', 0, true, 0, t), "closed: nothing is kept");
        typeof(PanelKeys).GetField("open", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(k, true);   // without a real hook
        True(k.OnKey('A', 0, true, 0, t), "open: kept"); Run(); Eq("A", got[^1].Text, "and given to the panel"); True(k.OnKey('A', 0, false, 0, t), "its release too");
        False(k.OnKey('B', 0, false, 0, t), "the release of a key pressed before it opened goes on");
        False(k.OnKey(0xA2, 0, true, Win32.OwnButton, t), "what Isola sends passes");
        True(k.OnKey(0x0D, 0, true, 0, t), "Enter"); Run();
        typeof(PanelKeys).GetField("open", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(k, false);
        int n = got.Count; True(k.OnKey(0x0D, 0, true, 0, t), "still held as the panel closed: the window behind gets no Enter"); True(k.OnKey(0x0D, 0, false, 0, t), "nor its release"); False(k.OnKey(0x0D, 0, true, 0, t), "pressed again, it's that window's"); Eq(n, got.Count, "the panel's closed");

        typeof(PanelKeys).GetField("winV", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(k, true);
        False(k.OnKey('V', 0, true, 0, t), "V alone types"); down.Add(0x5B);
        for (int i = 0; i < 5; i++) True(k.OnKey('V', 0, true, 0, t), "Win+V is kept"); Run(); Eq(1, asked, "asked once"); Eq(1, masks, "Start doesn't open"); True(k.OnKey('V', 0, false, 0, t), "let go");
        down.Add(0xA0); down.Add(0x10); False(k.OnKey('V', 0, true, 0, t), "Win+Shift+V isn't it"); down.Clear();
        down.Add(0x5B); False(k.OnKey(0xBE, 0, true, 0, t), "Win+. is Windows' until it's asked for");
        typeof(PanelKeys).GetField("winDot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(k, true);
        True(k.OnKey(0xBE, 0, true, 0, t), "Win+."); k.OnKey(0xBE, 0, false, 0, t); True(k.OnKey(0xBA, 0, true, 0, t), "and Win+;"); k.OnKey(0xBA, 0, false, 0, t); Run(); Eq((1, 2), (asked, dots), "open the emoji"); down.Clear();
        False(k.OnKey(0xBE, 0, true, 0, t), "a period types");

        typeof(PanelKeys).GetField("open", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(k, true);
        True(k.OnKey('C', 0, true, 0, t), "nobody answering yet"); True(k.OnKey('D', 0, true, 0, t + 900), "a busy moment"); False(k.OnKey('E', 0, true, 0, t + 1101), "a second: keys go on"); Run(); True(k.OnKey('F', 0, true, 0, t + 1200), "answered: its own again");
    }

    [Scenario("the clipboard panel's paste: the modifiers still held are let go first, Alt and the Windows key under Ctrl so no menu or Start opens; Git Bash and PuTTY get Shift+Insert")]
    public static void ClipPanelPaste()
    {
        string P(bool ins, params int[] held) => string.Join(" ", PasteKeys.For(ins, held.Contains).Select(k => (k.up ? "-" : "+") + k.vk.ToString("X")));
        Eq("+A2 +56 -56 -A2", P(false), "Ctrl+V");
        Eq("-A0 +A2 +56 -56 -A2", P(false, 0xA0), "Shift held: let go before Ctrl, or the two change the keyboard's language");
        Eq("+56 -56", P(false, 0xA2), "Ctrl held already, and left held");
        Eq("+A2 -A4 -5B +56 -56 -A2", P(false, 0xA4, 0x5B), "Alt and Windows let go under Ctrl");
        Eq("+A2 -A2 +A0 +2D -2D -A0", P(true), "Shift+Insert");
        True(PasteKeys.ShiftInsert("mintty") && !PasteKeys.ShiftInsert("Notepad"), "only for terminals that need it");
        Eq(("if (ready)", "start();"), ClipRows.Lines("\r\n        if (ready)\r\n        {\r\n            start();\r\n        }").Item1 is var a ? (a, ClipRows.Lines("\r\n        if (ready)\r\n        {\r\n            start();\r\n        }").Item2?.Trim()) : default, "a row shows two lines that say something");
    }

    [Scenario("a kaomoji is typed a character at a time (Notepad loses what comes faster than it reads), an emoji whole however many characters it's made of, with the keys held let go once at the start and pressed again once at the end")]
    public static void TypedInPieces()
    {
        string P(string text, bool again, params int[] held) => string.Join(" | ", PanelKeys.Pieces(text, held.Contains, again).Select(p => string.Join(" ", p.Select(k => k.vk != 0 ? (k.up ? "-" : "+") + k.vk.ToString("X") : (k.up ? "^" : "") + ((int)k.ch).ToString("x")))));
        Eq("28 ^28 | 3b ^3b | 29 ^29", P("(;)", false), "one at a time");
        Eq("-A0 28 ^28 | 29 ^29 +A0", P("()", true, 0xA0), "Shift let go first and pressed again last");
        Eq(1, PanelKeys.Pieces("\U0001F469\u200D\U0001F469\u200D\U0001F467", _ => false, false).Count, "a family is one emoji"); Eq(1, PanelKeys.Pieces("\U0001F44B\U0001F3FD", _ => false, false).Count, "so is a hand with its skin tone");
        foreach (var g in Glyphs.Groups) foreach (var i in g.Items) Eq(i.Text, string.Concat(PanelKeys.Pieces(i.Text, _ => false, false).SelectMany(p => p).Where(k => !k.up).Select(k => (char)k.ch)), "all of it: " + i.Text);
    }

    [Scenario("the clipboard is left alone for a moment after it changes, so the program copying finishes and a paste gets it first; changes in a row are read once, one that keeps changing still is, and what Isola put there itself never is")]
    public static void ClipboardLeftAlone()
    {
        var clock = new FakeClock(); var was = Ui.Clock; Ui.Clock = clock;
        try
        {
            uint seq = 1; string on = "one"; int reads = 0;
            var h = new ClipboardHistory { Sequence = () => seq, Reader = () => { reads++; return on; }, TextWriter = s => { on = s; seq++; return true; } };
            h.PlainWriter = h.TextWriter;
            void Wait(double t) { for (double d = 0; d < t; d += 0.01) { clock.Advance(0.01); Ui.RunTimers(); } }
            h.OnUpdate(); Eq(0, reads, "not as it changes"); Wait(0.1); Eq(0, reads, "nor a moment later"); Wait(0.1); Eq("one", h.Items.Single().Text, "then it's read");
            on = "two"; seq++; h.OnUpdate(); Wait(0.05); seq++; h.OnUpdate(); Wait(0.3); Eq(2, reads, "a copy that changes it twice is read once"); Eq("two", h.Items[0].Text, "and kept");
            for (int i = 0; i < 80; i++) { on = "n" + i; seq++; h.OnUpdate(); Wait(0.05); } Wait(0.3); True(h.Items.Count is > 5 and < 12, "a program that never stops is still read now and then: " + h.Items.Count);
            int n = reads; True(h.CopyText("two"), "copied from Isola"); h.OnUpdate(); Wait(0.5); Eq(n, reads, "its own copy isn't read back while something's pasting it");
            True(h.CopyPlain("three"), "plain"); h.OnUpdate(); Wait(0.5); Eq(n, reads, "nor its own plain one");
            on = "after"; seq++; h.OnUpdate(); Wait(0.3); Eq("after", h.Items[0].Text, "and the next copy is");
        }
        finally { Ui.Clock = was; }
    }

    [Scenario("the panel's tabs, as in Windows: emoji, kaomoji, symbols and the clipboard; Ctrl+Tab goes round them with the search kept")]
    public static void PanelTabs()
    {
        using var r = new ClipRig();
        foreach (var t in new[] { "emoji", "kaomoji", "symbol", "clip" }) { r.Key(0x09, ctrl: true); Eq(t, r.View.Tab, "Ctrl+Tab"); }
        r.Key(0x09, ctrl: true, shift: true); Eq("symbol", r.View.Tab, "and back with Shift"); r.Type("invoice"); r.Key(0x09, ctrl: true); Eq("t3", r.Sel, "what was typed searches the next one");
    }

    [Scenario("clearing the clipboard from the panel: everything but the pins goes, Ctrl+Z brings it all back until the panel closes")]
    public static void ClipPanelClear()
    {
        using var r = new ClipRig();
        r.Key('P', ctrl: true); int n = r.History.Items.Count;
        r.View.Ux.Find("clearall").Click(); r.Step(0.3); r.Shot("cleared");
        Eq(1, r.View.RowsForTest.Count(x => x.Item != null), "only the pin is left"); Eq(n, r.History.Items.Count, "nothing's deleted yet");
        r.Key('Z', ctrl: true); Eq(n, r.View.RowsForTest.Count(x => x.Item != null), "Ctrl+Z: all back");
        r.Key(0x2E, ctrl: true, shift: true); r.View.Settle(); Eq(0, r.History.Items.Count(i => i.Id != "t1"), "closed, it's gone"); Eq(1, r.Pins.Items.Count, "the pin stays");
        True(r.History.Items.Any(i => i.Id == "t1"), "and so does what was pinned, for when it's unpinned");
    }

    [Scenario("the panel's emoji by keyboard: a grid the arrows move in, sections a Tab apart, typing finds by any word, Enter inserts and closes, Shift+Enter stays, the last used come first next time, Ctrl+T changes the skin tone of those that have one")]
    public static void EmojiPanel()
    {
        using var r = new ClipRig();
        r.Open("emoji"); r.Shot("emoji"); True(r.View.CellsForTest > 1500, "all of them: " + r.View.CellsForTest);
        string At() => r.View.SelectedGlyph?.Text;
        Eq("\U0001F600", At(), "from the first"); r.Key(0x27); Eq("\U0001F603", At(), "Right"); r.Key(0x28); r.Key(0x25); r.Key(0x26); Eq("\U0001F600", At(), "Down, Left, Up");
        r.Key(0x25); True(r.View.TopForTest > 1000, "Left from the first is the last"); r.Key(0x24); Near(0, r.View.TopForTest, 0.01, "Home");
        r.Key(0x09); Eq("people", r.View.SectionForTest, "Tab: the next section"); Eq("\U0001F44B", At(), "its first"); r.Step(0.6); r.Shot("emoji-people");
        r.Key('T', ctrl: true); r.Key('T', ctrl: true); r.Key('T', ctrl: true); r.Step(0.4); r.Shot("emoji-tone"); r.Key(0x0D); Eq(("\U0001F44B\U0001F3FD", ClipUse.Paste, false), r.Put[^1], "Enter inserts it in the tone chosen, and closes");
        r.Key(0x09, shift: true); r.Key(0x0D, shift: true); Eq(("\U0001F600", ClipUse.Paste, true), r.Put[^1], "Shift+Enter stays; a face has no tone");
        r.Type("fire"); Eq("\U0001F525", At(), "found by name"); r.Step(0.3); r.Shot("emoji-search"); r.Key(0x0D, ctrl: true); Eq(("\U0001F525", ClipUse.Copy, false), r.Put[^1], "Ctrl+Enter copies");
        foreach (var (q, want) in new[] { ("lol", "\U0001F602"), ("thumbs up", "\U0001F44D"), ("red heart", "\u2764\uFE0F"), ("shrug", "\U0001F937"), ("piz", "\U0001F355"), ("tada", "\U0001F389"), ("PINA", "\U0001F34D") }) { r.Key(0x1B); r.Type(q); Eq(want, At(), q); }
        r.Key(0x1B); r.Type("qqq"); Eq(null, At(), "nothing"); r.Key(0x0D); r.Step(0.3); r.Shot("emoji-none");
        r.View.Settle(); r.Open("emoji"); r.Shot("emoji-recent"); Eq("\U0001F525", At(), "opened again on the last one used"); r.Key(0x27); Eq("\U0001F600", At(), "then the one before");
        r.View.ControlHeld(true); r.Key('2', ctrl: true); Eq("\U0001F600", r.Put[^1].text, "Ctrl+2"); r.Shot("emoji-ctrl"); r.View.ControlHeld(false);
        string text = LaterFile.Read(Path.Combine(r.Dir, "recent.dat")); True(text.Contains("\U0001F525"), "kept for next time"); Eq("\U0001F525", new RecentGlyphs(Path.Combine(r.Dir, "recent.dat")).Of("emoji")[0], "and read back");
        r.Key(0x70); r.Step(0.6); r.Shot("emoji-help");
    }

    [Scenario("the panel's emoji are never drawn on the island's thread: ones not ready are asked for and come in a moment later, scrolling past forgets them, what's drawn is kept in a file that a crash can cut short, and read back the next time")]
    public static void EmojiTilesAreDrawnElsewhere()
    {
        string file;
        using (var r = new ClipRig(atOnce: false, fresh: true))
        {
            int poked = 0; r.Tiles.Ready = () => Interlocked.Increment(ref poked);
            r.View.Open("emoji");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            r.Step(1 / 60.0); Eq(0, r.Tiles.ReadyCount, "the first frame has none of them"); r.Shot("emoji-waiting");
            True(SpinWait.SpinUntil(() => Volatile.Read(ref poked) >= 75, 20000), "drawn elsewhere: " + poked);
            Thread.Sleep(400);   // and any still to come, wanted or not
            r.Step(1 / 60.0); True(r.Tiles.ReadyCount >= 75, "taken in by the next frame: " + r.Tiles.ReadyCount); r.Step(0.3); r.Shot("emoji-arrived");
            int one = r.Tiles.DrawnForTest; Eq(r.Tiles.ReadyCount, Volatile.Read(ref poked), "each asked for once, though the first is also its section's icon");
            for (int i = 0; i < 20; i++) r.Key(0x22); r.Key(0x24); r.Step(0.5);   // through the whole list at once and back
            Thread.Sleep(300); True(r.Tiles.DrawnForTest < one + 400, "what was only passed isn't drawn: " + (r.Tiles.DrawnForTest - one));
            file = Directory.GetFiles(r.Dir, "emoji-*.bin").Single();
            int px = (int)MathF.Ceiling(EmojiTiles.Side * 2);
            var again = new EmojiStore(r.Dir, px); var bits = again.Read("\U0001F600"); True(bits != null && bits.Any(b => b != 0), "read back from the file");
            using (var s = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) s.SetLength(s.Length - 7);   // the power went as the last one was written
            var cut = new EmojiStore(r.Dir, px); True(cut.Has("\U0001F600"), "the others are still there");
            cut.Write("new", bits); True(new EmojiStore(r.Dir, px).Read("new")?.SequenceEqual(bits) == true, "and more can be added after them");
            File.WriteAllBytes(file, new byte[] { 255, 255, 1, 2, 3, 4, 5, 6, 7 }); Eq(null, new EmojiStore(r.Dir, px).Read("\U0001F600"), "nonsense in it: starts over");
        }
    }

    [Scenario("the panel's kaomoji and symbols: found by what they show, moved between by arrows whatever their widths, none missing a name, none twice")]
    public static void KaomojiAndSymbols()
    {
        using var r = new ClipRig();
        r.Open("kaomoji"); r.Shot("kaomoji");
        var ruler = new Canvas();
        foreach (var row in r.View.LaidOutForTest.GroupBy(c => c.at.Y))
            {
                float end = 0;
                foreach (var (text, at) in row) { True(at.X >= end, text + " is beside the one before"); end = at.Right; True(end <= ClipView.Width, text + " is in the panel"); if (row.Count() > 1) True(ruler.Measure(text, 13).w <= at.W, text + " has room for all of it"); }
            }
        r.Key(0x28); r.Key(0x28); r.Step(0.4); True(r.View.SelectedGlyph != null, "moved"); r.Type("shrug"); Eq("\u00af\\_(\u30c4)_/\u00af", r.View.SelectedGlyph.Text, "shrug"); r.Key(0x0D); Eq("\u00af\\_(\u30c4)_/\u00af", r.Put[^1].text, "typed whole");
        r.Key(0x1B); r.Type("table"); r.Step(0.4); r.Shot("kaomoji-search");
        // what people mean by an everyday word comes first ("poop" found the plunger, "sick" a syringe)
        foreach (var (word, emoji) in new[] { ("heart", "\u2764\uFE0F"), ("laugh", "\U0001F602"), ("poop", "\U0001F4A9"), ("sick", "\U0001F922"), ("wave", "\U0001F44B"), ("car", "\U0001F697"), ("moon", "\U0001F319"), ("money", "\U0001F4B0"), ("cake", "\U0001F382"), ("game", "\U0001F3AE"), ("ok", "\U0001F44C"), ("home", "\U0001F3E0"), ("sad", "\U0001F622"), ("fire", "\U0001F525"), ("cat", "\U0001F431"), ("yes", "\U0001F44D") })
            Eq(emoji, Glyphs.Find("emoji", word)[0].Text, word);
        r.Open("symbol"); r.Shot("symbol"); r.Type("arrow right"); Eq("\u2192", r.View.SelectedGlyph.Text, "an arrow"); r.Key(0x1B); r.Type("degree"); Eq("\u00b0", r.View.SelectedGlyph.Text, "a degree sign"); r.Key(0x1B); r.Type("em dash"); Eq("\u2014", r.View.SelectedGlyph.Text, "an em dash"); r.Key(0x1B); r.Type("omega"); Eq("\u03c9", r.View.SelectedGlyph.Text, "omega");
        foreach (var g in Glyphs.Groups) foreach (var i in g.Items) True(i.Name.Length > 0 && i.Text.Length > 0 && !i.Text.Contains('\t'), g.Id + ": " + i.Text);
        foreach (var l in Glyphs.Groups.GroupBy(g => g.List)) { var twice = l.SelectMany(g => g.Items).GroupBy(i => i.Text).Where(x => x.Count() > 1).Select(x => x.Key).ToList(); Eq(0, twice.Count, l.Key + " twice: " + string.Join(" ", twice)); }
        True(Glyphs.Groups.SelectMany(g => g.Items).Where(i => i.Toned.Length > 0).All(i => i.With(3).Contains("\U0001F3FD") && i.With(0) == i.Text), "tones");
        var one = PanelKeys.Typing("\U0001F600", vk => vk == 0xA0, true); Eq("-A0 d83d ^d83d de00 ^de00 +A0", string.Join(" ", one.Select(k => k.vk != 0 ? (k.up ? "-" : "+") + k.vk.ToString("X") : (k.up ? "^" : "") + ((int)k.ch).ToString("x"))), "typed with Shift let go, and pressed again for the next");
    }

    [Scenario("the clipboard panel opens at the pointer on any screen: its scale, under the pointer, flipped where there's no room, always wholly on that screen and off the taskbar, smaller than a tiny screen")]
    public static void ClipPanelPlace()
    {
        foreach (var (work, k) in new[] { (new RECT(0, 0, 2560, 1552), 1.5f), (new RECT(-3840, -200, 0, 1912), 3f), (new RECT(2560, 0, 4480, 1040), 1f), (new RECT(0, -1080, 1920, -48), 1.25f), (new RECT(0, 0, 1280, 672), 2f) })
            foreach (float fx in new[] { 0, 0.2f, 0.5f, 0.8f, 0.9999f }) foreach (float fy in new[] { 0, 0.3f, 0.6f, 0.9999f })
            {
                int x = work.Left + (int)(work.Width * fx), y = work.Top + (int)(work.Height * fy);
                var p = ClipPanel.Place(work, new RECT(x, y, x, y), k, ClipView.Width, 420);
                string at = $"{work.Width}x{work.Height} at {k}, from {fx},{fy}: {p.Left},{p.Top} {p.Width}x{p.Height}";
                bool covers = x >= p.Left && x < p.Right && y >= p.Top && y < p.Bottom;
                float room = 17 * k;   // the gap on both sides of it
                if (Math.Max(x - work.Left, work.Right - x) > p.Width + room || Math.Max(y - work.Top, work.Bottom - y) > p.Height + room) False(covers, "wherever there's room, the pointer stays clear of it: " + at);
                True(p.Left >= work.Left && p.Right <= work.Right && p.Top >= work.Top && p.Bottom <= work.Bottom, "on the screen: " + at);
                Eq(Math.Min((int)MathF.Round(ClipView.Width * k), work.Width - 2 * (int)MathF.Round(8 * k)), p.Width, "at the screen's own scale: " + at);
            }
        var w = new RECT(0, 0, 1920, 1040);
        Eq(new RECT(500, 308, 880, 728), ClipPanel.Place(w, new RECT(500, 300, 500, 300), 1, 380, 420), "under the pointer, a little below");
        Eq(new RECT(500, 472, 880, 892), ClipPanel.Place(w, new RECT(500, 900, 500, 900), 1, 380, 420), "above it near the bottom");
        Eq(new RECT(1412, 472, 1792, 892), ClipPanel.Place(w, new RECT(1800, 900, 1800, 900), 1, 380, 420) is var c ? new RECT(c.Left - 8, c.Top, c.Right - 8, c.Bottom) : default, "above and to its left in the bottom right corner");
        Eq(new RECT(508, 160, 888, 580), ClipPanel.Place(new RECT(0, 0, 1366, 640), new RECT(500, 300, 500, 300), 1, 380, 420), "beside it when there's room neither above nor below");
        Eq(new RECT(812, 160, 1192, 580), ClipPanel.Place(new RECT(0, 0, 1366, 640), new RECT(1200, 300, 1200, 300), 1, 380, 420), "on the side that has it");
        True(ClipPanel.Place(w, new RECT(1000, 1079, 1000, 1079), 1, 380, 420).Bottom <= 1040, "opened from the taskbar, it's above it");
        Eq(1800, ClipPanel.Place(w, new RECT(1800, 300, 1800, 300), 1, 380, 420).Right, "to its left near the right edge");
        Eq(new RECT(500, 328, 880, 748), ClipPanel.Place(w, new RECT(500, 300, 502, 320), 1, 380, 420), "at a text cursor, under its line");
        // the text cursor, wherever the pointer is; with none, the bottom right corner of the pointer's screen; or the pointer
        POINT p0 = new(700, 200); RECT line = new(3000, 400, 3002, 420);
        Eq(line, ClipPanel.OpensAt("caret", line, p0, w), "typing on another screen than the pointer's"); Eq(new RECT(700, 200, 700, 200), ClipPanel.OpensAt("pointer", null, p0, w), "the pointer, if that's chosen");
        foreach (var (work, k) in new[] { (w, 1f), (new RECT(-3840, -200, 0, 1912), 3f), (new RECT(2560, 0, 4480, 1040), 1.25f), (new RECT(0, 40, 1366, 768), 1f), (new RECT(0, 0, 1280, 672), 2f) })
        {
            var c1 = ClipPanel.Place(work, ClipPanel.OpensAt("caret", null, new POINT(work.Left + 9, work.Top + 9), work), k, ClipView.Width, ClipView.Height); int gap = (int)MathF.Round(8 * k);
            Eq((work.Right - gap, work.Bottom - gap), (c1.Right, c1.Bottom), $"no text cursor: the bottom right corner of {work.Width}x{work.Height}"); True(c1.Left >= work.Left && c1.Top >= work.Top, "and all of it there");
        }
        var win = new RECT(100, 100, 900, 700); True(TextCursor.Sensible(new RECT(200, 300, 202, 320), win), "in its window");
        foreach (var gone in new[] { new RECT(200, 60, 202, 80), new RECT(200, 700, 202, 720), new RECT(40, 300, 42, 320), new RECT(950, 300, 952, 320), new RECT(200, 300, 202, 300), new RECT(0, 0, 0, 0) }) False(TextCursor.Sensible(gone, win), $"scrolled out of sight, or nothing: {gone}");
    }

    [Scenario("the clipboard panel stays shut where a game has the screen to itself, or draws past it, and opens everywhere else")]
    public static void ClipPanelInGames()
    {
        True(ClipPanel.Refuses(new(ExclusiveScreen.Answer.Yes, false, true, false, false)) != null, "exclusive fullscreen: it would throw you out of the game");
        True(ClipPanel.Refuses(new(ExclusiveScreen.Answer.Unsure, false, true, false, false)) != null, "perhaps exclusive: not risked");
        True(ClipPanel.Refuses(new(ExclusiveScreen.Answer.No, true, true, false, false)) != null, "one that draws past it: it would take the keys unseen");
        Eq(null, ClipPanel.Refuses(new(ExclusiveScreen.Answer.No, false, true, true, false)), "borderless, with an anti-cheat: it opens");
        Eq(null, ClipPanel.Refuses(default), "and over any app");
        var was = AntiCheat.Processes;
        try
        {
            AntiCheat.Processes = () => new[] { "explorer", "beservice" }; True(AntiCheat.Running(), "BattlEye");
            AntiCheat.Processes = () => new[] { "explorer", "chrome" }; False(AntiCheat.Running(), "none");
            AntiCheat.Processes = () => throw new InvalidOperationException(); True(AntiCheat.Running(), "can't tell: nothing is typed");
        }
        finally { AntiCheat.Processes = was; }
    }
}
