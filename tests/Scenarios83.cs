using Isola.App;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Box = Isola.Render.Box;

namespace Isola.Tests;

/// <summary>What's deleted crumbles, passwords are covered, and a shortcut someone else has is refused.</summary>
public static partial class Scenarios
{
    // ---- passwords and keys ------------------------------------------------------------------------------------

    /// <summary>Made up, and put together here, so no scanner takes them for somebody's.</summary>
    static string Junk(int n, string of = "aK7dQ2mZx9RtB4vLs8WfYc3HpN6uJgE5") => string.Concat(Enumerable.Range(0, n).Select(i => of[(i * 7 + i / of.Length) % of.Length]));

    [Scenario("copied text that looks like a password, a key or token, a card or a recovery phrase is told from everything else people copy: addresses, code, file names, order numbers, hashes of a commit, sentences about passwords")]
    public static void SecretsTold()
    {
        var secret = new (string what, string text)[]
        {
            ("password", "Tr0ub4dor&3"), ("password", "Vk7!pqLz2#Rm"), ("password", "Summer2031!"), ("password", "x9KfQ2mLt7Bz"), ("password", "  Tr0ub4dor&3\r\n"),
            ("password", "password: letmein"), ("password", "Password = hunter42"), ("password", "the wifi password is maple-7731"), ("password", "\"db_password\": \"s3a-otter\","), ("password", "DB_PASSWORD=otter-9-lamp"),
            ("password", "sam@example.com\nTr0ub4dor&3"), ("password", "postgres://app:" + "otter9lamp@db.example.com:5432/shop"),
            ("key", "gh" + "p_" + Junk(36)), ("key", "sk" + "-" + Junk(40)), ("key", "AK" + "IA" + "QWERTYUIOPASDFGH"), ("key", "api_key=" + Junk(24)), ("key", "Authorization: Bearer " + Junk(40)),
            ("key", "ey" + "J" + Junk(20) + ".ey" + "J" + Junk(30) + "." + Junk(30)), ("key", "-----BEGIN OPENSSH " + "PRIVATE KEY-----\nabc\n"), ("key", "https://example.com/reset?token=" + Junk(24)),
            ("key", "QWERT-12345-ASDFG-67890-ZXCVB"), ("key", Junk(64, "0123456789abcdef")), ("key", Junk(44)), ("password", "qX7/Rk2pLm9T"), ("key", "aK7/" + Junk(40)), ("key", "111111-222222-333333-444444-555555-666666-777777-888888"),
            ("card", "4111 1111 1111 1111"), ("card", "4111111111111111"), ("card", "Card: 5555-5555-5555-4444 exp 04/31"), ("card", "3782 822463 10005"),
            ("phrase", "maple river candle orbit sugar velvet tunnel copper lemon ribbon cactus window"),
        };
        foreach (var (what, text) in secret) Eq(what, Sensitive.What(text), "covered: " + text.Replace("\n", " / "));
        var plain = new[]
        {
            "Thursday works. I'll book the room for ten and send the agenda tonight.", "https://www.example.com/docs/getting-started?tab=windows", "https://www.youtube.com/watch?v=aB3dE5gH7jK", "#14D4C4", "Invoice 2041", "12 Maple Street", "report.pdf",
            "SELECT name FROM parts WHERE stock < 5", "two soups, one bread", "    public static int Add(int a, int b)\r\n    {\r\n        return a + b;\r\n    }", "sam.taylor@example.com", "+1 (415) 555-0132", "C:\\Users\\Sam\\Documents\\Plan2031 v2.docx", "/usr/local/bin/python3",
            "getElementById", "Win32Exception", "ConvertToInt32", "IMG_20310412_101455.jpg", "v1.22.3-beta.1", "2031-04-12T10:14:55Z", "3f2504e0-4f89-41d3-9a0c-0305e82c3301", "9fceb02d0ae598e95dc970b74767f19372d61af8", "9fceb02", "1Z999AA10123456784", "AB-20418-X",
            "I forgot my password, can you reset it?", "The password is incorrect", "Password: required", "Enter your password", "password: string;", "const token = getToken();", "token: options.token,", "var password = input.value;", "api_key = \"your_api_key_here\"", "PASSWORD=${DB_PASSWORD}", "password=********",
            "The secret is to add the butter slowly.", "pass: the salt please", "4111 1111 1111 1112", "1234567890123", "Order 2041 8831 7720 1193 shipped", "1,250,000.00", "50% off today!", "@media (max-width: 600px)", "npm install --save-dev typescript@5.9.2", "dotnet build -c Release", "border-radius:12px;", "H2O", "Q3 2031",
            "Can't wait! See you at 7:30?", "https://example.com/a/b?utm_source=mail&utm_medium=link", "ISBN 978-3-16-148410-0", "204183177201193/Lampsprint", "Lampsprint/204183177201193", "/games/204183177201193/Grow-Lampsprint-RP", "204183177201193-Lampsprint", "the quick brown fox jumps over the lazy dog and then sleeps", "\u05e9\u05dc\u05d5\u05dd \u05e2\u05d5\u05dc\u05dd", "Hello", "",
        };
        foreach (var text in plain) Eq(null, Sensitive.What(text), "as it is: " + text.Replace("\n", " / "));
        // a whole book of it, and one endless word, don't hold up the panel
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (string big in new[] { Junk(400_000), string.Concat(Enumerable.Repeat("a1_", 50_000)), string.Concat(Enumerable.Repeat("token password = ", 20_000)), new string('4', 60_000), string.Concat(Enumerable.Repeat("The room is booked for ten. ", 10_000)) }) Sensitive.Is(big);
        True(sw.ElapsedMilliseconds < 1500, $"quick, however long: {sw.ElapsedMilliseconds} ms for five");
    }

    /// <summary>How sharp what's drawn there is (at 200%): the biggest step from one pixel to the next.</summary>
    static float Sharp(Offscreen off, Box b)
    {
        var l = off.Luma(new Box(b.X * 2, b.Y * 2, b.W * 2, b.H * 2)); float most = 0;
        for (int y = 0; y < l.GetLength(0); y++) for (int x = 1; x < l.GetLength(1); x++) most = Math.Max(most, Math.Abs(l[y, x] - l[y, x - 1]));
        return most;
    }

    static ClipItem[] WithSecret() => new ClipItem[]
    {
        new() { Id = "a", Kind = "text", Text = "Thursday works for me", At = DateTime.Now.AddMinutes(-1) }, new() { Id = "p", Kind = "text", Text = "Tr0ub4dor&3", At = DateTime.Now.AddMinutes(-2) },
        new() { Id = "b", Kind = "text", Text = "Invoice 2041", At = DateTime.Now.AddMinutes(-3) }, new() { Id = "k", Kind = "text", Text = "api_key=" + Junk(60), At = DateTime.Now.AddMinutes(-4) },
    };

    [Scenario("the clipboard panel covers a password until it's rested on for a second, with the pointer or the keys, and again once it's left; opened on one, it stays covered; the whole of it shows when asked; turned off, nothing is covered")]
    public static void PanelCoversSecrets()
    {
        using var r = new ClipRig(WithSecret()); bool covers = true; r.View.Covers = () => covers;
        var ux = r.View.Ux; Box Words(int n) => ux.Find("row:" + n).Box is var b ? new Box(b.X + 38, b.Y + 8, 120, b.H - 16) : default;
        void To(Box b) { r.View.PointerMoved(b.X + 60, b.CY); }
        r.Step(0.3); r.Shot("covered");
        // no side of the blur is cut: from one pixel to the next it only ever changes a little
        void Soft(Box b, string where) { float s = Sharp(r.Off, b); True(s < 5, $"{where}, the blur fades out on every side: {s:0.0}"); }
        Soft(new Box(Words(1).X - 2, Words(1).Y + 1, 150, Words(1).H - 2), "in the list");
        float plain = Sharp(r.Off, Words(0)), hidden = Sharp(r.Off, Words(1));
        True(plain > 60 && hidden < plain * 0.35f, $"one is sharp, the other isn't: {plain:0} and {hidden:0}");
        To(ux.Find("row:1").Box); r.Step(0.6); True(Sharp(r.Off, Words(1)) < plain * 0.35f, "passing over it isn't enough"); r.Shot("resting");
        r.Step(0.9); r.Shot("rested"); True(Sharp(r.Off, Words(1)) > plain * 0.8f, $"rested on for a second it can be read: {Sharp(r.Off, Words(1)):0}");
        True(Sharp(r.Off, Words(3)) < plain * 0.35f, "the other one stays covered");
        To(ux.Find("row:2").Box); r.Step(0.4); True(Sharp(r.Off, Words(1)) < plain * 0.35f, "left: covered again");
        To(ux.Find("row:1").Box); r.Step(0.3); True(Sharp(r.Off, Words(1)) < plain * 0.35f, "and it takes the whole second the next time too");
        // the keys: the row they rest on, and not where the pointer was left
        r.Key(0x28); r.Key(0x28); Eq("k", r.Sel, "the key's row"); r.Step(1.6); True(Sharp(r.Off, Words(3)) > plain * 0.8f, "rested on with the arrows"); True(Sharp(r.Off, Words(1)) < plain * 0.35f, "the pointer still lies on this one: covered");
        r.Key(0x26); r.Step(0.3); True(Sharp(r.Off, Words(3)) < plain * 0.35f, "moved on: covered");
        // the whole of it
        r.Key(0x28); r.Key(0x27); r.Step(0.4); True(r.View.LookForTest, "all of it"); var v = new Box(r.Panel.X + 16, r.Panel.Y + 56, 120, 16);
        True(Sharp(r.Off, v) < plain * 0.35f, "covered there too"); True(ux.Find("look:words:show") != null, "with a way to show it"); r.Shot("look-covered"); Soft(new Box(v.X - 15, v.Y - 6, 60, 40), "on its own page");
        r.Key(0x27); r.Step(0.5); True(Sharp(r.Off, v) > plain * 0.8f, "Right again shows it at once"); r.Shot("look-shown");
        r.Key(0x25); r.Step(0.3); r.Key(0x27); r.Step(0.3); True(Sharp(r.Off, v) < plain * 0.35f, "opened again, covered again");
        ux.Find("look:words:show").Click(); r.Step(0.4); True(Sharp(r.Off, v) > plain * 0.8f, "so does the button");
        // the same words another way
        r.Key('E', ctrl: true); r.Step(0.5); if (r.View.OtherForTest) { var f = ux.Find("form:0").Box; True(Sharp(r.Off, new Box(f.X + 14, f.Y + 24, 120, 14)) < plain * 0.35f, "covered in the other forms"); r.Shot("forms-covered"); r.Key(0x1B); } r.Key(0x1B);
        // copied last, it's selected as the panel opens: that's not resting on it
        r.History.Showcase(WithSecret().Skip(1)); ux.MouseInside = false; r.View.Open(); ux.Leave(); r.Step(2.5); Eq("p", r.Sel, "selected"); True(Sharp(r.Off, Words(0)) < plain * 0.35f, "still covered");
        covers = false; r.Step(0.3); True(Sharp(r.Off, Words(0)) > plain * 0.8f, "turned off: nothing is covered");
        True(!ux.Step(0), "and nothing keeps it drawing");
    }

    [Scenario("the island's Clipboard tab and the shelf cover a password and a key the same way, on hover and with the setting off; a finger's menu shows it")]
    public static void TabsCoverSecrets()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-cover-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
            var (isl, host, clock) = NewIsland();
            var shelf = new ShelfStore(Path.Combine(dir, "shelf.json")); shelf.AddText("Tr0ub4dor&3"); shelf.AddText("two soups, one bread"); shelf.AddText("https://example.com/reset?token=" + Junk(24));
            isl.Svc.Shelf = shelf; isl.Svc.Clipboard = new ClipboardHistory(); isl.Svc.Clipboard.Showcase(WithSecret());
            using var off = new Offscreen(1000, 700, 2);
            void Step(double t) { for (double d = 0; d < t; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            void Shot(string n) { if (Environment.GetEnvironmentVariable("ISOLA_TEST_SHOTS") is { Length: > 0 } s) off.SavePng(Path.Combine(s, n + ".png")); }
            isl.Expand(isl.P.Dashboard.TabIndex("clipboard")); Step(1);
            Box Row(string id) { var b = isl.Ux.Find("clip:" + id).Box; return new Box(b.X + 36, b.Y + 8, 100, b.H - 16); }
            Shot("cover-tab"); float plain = Sharp(off, Row("a")); True(plain > 60 && Sharp(off, Row("p")) < plain * 0.35f, $"the tab covers it: {plain:0}, {Sharp(off, Row("p")):0}");
            isl.MouseMove(Row("p").CX, Row("p").CY); Step(0.5); True(Sharp(off, Row("p")) < plain * 0.35f, "not yet"); Step(1); Shot("cover-tab-seen"); True(Sharp(off, Row("p")) > plain * 0.8f, "rested on");
            isl.MouseMove(Row("b").CX, Row("b").CY); Step(0.5); True(Sharp(off, Row("p")) < plain * 0.35f, "left");
            isl.Ux.Find("clip:p").Hold(); Step(0.2); True(isl.MenuItems.Any(m => m.Label == "Show it"), "held with a finger, its menu can show it"); isl.MenuItems.First(m => m.Label == "Show it").Run(); isl.CloseMenu(); Step(0.6); True(Sharp(off, Row("p")) > plain * 0.8f, "shown"); Step(6.5); True(Sharp(off, Row("p")) < plain * 0.35f, "for a few seconds");
            isl.Expand(isl.P.Dashboard.TabIndex("shelf")); Step(1);
            Box Tile(int n) { var b = isl.Ux.Find(shelf.Items[n].TileId).Box; return new Box(b.X + 14, b.Y + 10, b.W - 28, 16); }
            float note = Sharp(off, Tile(1)); True(note > 40 && Sharp(off, Tile(2)) < note * 0.45f && Sharp(off, Tile(0)) < note * 0.45f, $"the shelf covers both: {note:0}, {Sharp(off, Tile(2)):0}, {Sharp(off, Tile(0)):0}"); Shot("cover-shelf");
            isl.MouseMove(Tile(2).CX, Tile(2).Bottom + 20); Step(1.6); True(Sharp(off, Tile(2)) > note * 0.7f, "rested on"); Shot("cover-shelf-seen");
            isl.Cfg.BlurSensitive = false; isl.MouseMove(Tile(1).CX, Tile(1).CY); Step(0.4); True(Sharp(off, Tile(2)) > note * 0.7f, "off: not covered");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("a covered password moves exactly with its row while the list scrolls and closes up, and isn't readable for a single frame while the panel opens, the island opens and closes, or its tabs change")]
    public static void CoversHoldInMotion()
    {
        static ClipItem[] Many() => Enumerable.Range(0, 20).Select(i => new ClipItem { Id = "s" + i, Kind = "text", Text = $"Tr0ub4{i:00}dor&3", At = DateTime.Now.AddMinutes(-i) }).ToArray();
        // where the ink is in a row, from its own top
        static float Middle(float[,] l) { float all = 0, at = 0; for (int y = 0; y < l.GetLength(0); y++) for (int x = 0; x < l.GetLength(1); x++) { float v = Math.Max(0, l[y, x] - 44); all += v; at += v * y; } return all > 0 ? at / all : -1; }
        float worst = 0, away = 0, plain = 0; int frames = 0;
        foreach (bool covers in new[] { false, true })
        {
            using var r = new ClipRig(Many()); r.View.Covers = () => covers; var ux = r.View.Ux;
            Box Part(Box b) => new((b.X + 42) * 2, (b.Y + 4) * 2, 150, (b.H - 8) * 2);
            r.Step(0.3); float rest = Middle(r.Off.Luma(Part(ux.Find("row:2").Box))); True(rest > 0, "ink in the row");
            void Look(int n) { for (int i = 0; i < n; i++) { r.Step(0.001); foreach (var z in ux.LiveForTest.Where(z => z.Id.StartsWith("row:") && z.Id.Count(c => c == ':') == 1 && z.Box.Y > r.Panel.Y + 140 && z.Box.Bottom < r.Panel.Bottom - 60).ToList())
            { if (ux.Dust.Alive && z.Id == "row:0") continue; /* the dust drifts over it */ float s = Sharp(r.Off, new Box(z.Box.X + 44, z.Box.Y + 6, 60, z.Box.H - 12)); if (covers) { worst = Math.Max(worst, s); away = Math.Max(away, Math.Abs(Middle(r.Off.Luma(Part(z.Box))) - rest)); frames++; } else plain = Math.Max(plain, s); } } }
            r.View.Open(); Look(20); r.View.Key(new PanelKey(0x23, false, false, null)); Look(25); r.View.Key(new PanelKey(0x24, false, false, null)); Look(25); r.View.Key(new PanelKey(0x2E, false, false, null)); Look(30);
        }
        True(frames > 200, $"looked at {frames}"); True(plain > 60 && worst < plain * 0.35f, $"never readable: {plain:0} uncovered, {worst:0} at most"); True(away < 2.5f, $"always in the same place in its row: {away / 2:0.00} px off at most");

        var (isl, host, clock) = NewIsland(); isl.Cfg.Glow = false; isl.Svc.Clipboard = new ClipboardHistory(); isl.Svc.Clipboard.Showcase(Many());
        using var off = new Offscreen(1000, 700, 2); float most = 0;
        float Read(bool covers) { isl.Cfg.BlurSensitive = covers; most = 0; int tab = isl.P.Dashboard.TabIndex("clipboard"), timer = isl.P.Dashboard.TabIndex("timer"); void F(int n) { for (int i = 0; i < n; i++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); if (isl.Ux.Find("clip:s1") is { } z) most = Math.Max(most, Sharp(off, new Box(z.Box.X + 44, z.Box.Y + 4, 60, z.Box.H * 2))); } } isl.Expand(tab); F(30); isl.Expand(timer); F(20); isl.Expand(tab); F(30); isl.CloseToRest("test"); F(20); F(20); return most; }
        float bare = Read(false), kept = Read(true); True(bare > 60 && kept < bare * 0.35f, $"nor in the island: {bare:0} uncovered, {kept:0} at most");
    }

    // ---- dust --------------------------------------------------------------------------------------------------

    [Scenario("Clear all in the clipboard panel: everything is gone at once and its rows crumble to dust from the top down, under a second, then nothing is drawn any more; Ctrl+Z brings the list back whole; with motion reduced there's no dust")]
    public static void PanelCrumbles()
    {
        using var r = new ClipRig(); var ux = r.View.Ux; r.Step(0.3); int rows = ux.LiveForTest.Count(z => z.Id.StartsWith("row:") && z.Id.Count(ch => ch == ':') == 1); float before = r.Off.Luma(new Box(r.Panel.X * 2, r.Panel.Y * 2, r.Panel.W * 2, r.Panel.H * 2)).Cast<float>().Sum();
        ux.Find("clearall").Click(); Eq(0, r.View.RowsForTest.Count(x => x.Item != null), "gone at once"); True(ux.Dust.CloudsForTest >= rows - 1 && rows >= 4, $"{ux.Dust.CloudsForTest} rows crumble of {rows}");
        r.Step(0.001); int first = ux.Dust.GrainsDrawnForTest; r.Shot("dust-0"); True(first is > 1500 and < 20000, $"in {first} grains"); r.Shot("dust-0");
        for (int i = 1; i <= 8; i++) { r.Step(0.09); r.Shot("dust-" + i); }
        True(ux.Dust.GrainsDrawnForTest < first / 3, $"most of it has blown away after 0.7 s: {ux.Dust.GrainsDrawnForTest}"); r.Step(0.5); False(ux.Dust.Alive, "all of it"); r.Step(6); False(ux.Step(0), "and nothing is drawn for it any more"); r.Shot("dust-after");
        r.Key('Z', ctrl: true); True(r.View.RowsForTest.Count(x => x.Item != null) == 10, "back"); 
        ux.Find("clearall").Click(); r.Step(0.2); r.Key('Z', ctrl: true); False(ux.Dust.Alive, "taken back halfway: the dust is gone, not the items"); r.Step(0.6); Near(before, r.Off.Luma(new Box(r.Panel.X * 2, r.Panel.Y * 2, r.Panel.W * 2, r.Panel.H * 2)).Cast<float>().Sum(), before * 0.02f, "as it was");
        r.View.Open(); r.Step(0.3, animate: false); ux.Find("clearall").Click(); False(ux.Dust.Alive, "motion reduced: just gone");
    }

    [Scenario("one item deleted from the clipboard panel crumbles where it was while the ones under it wait, then close up over it and end exactly in their places; deleting quickly one after another, and the last one, work too")]
    public static void PanelRowsCloseUp()
    {
        using var r = new ClipRig(ClipRig.Some().Where(i => i.Kind == "text")); var ux = r.View.Ux; r.Step(0.3); r.Key(0x28);
        float Y(string id) => ux.Find("row:" + r.View.RowsForTest.Where(x => x.Item != null).ToList().FindIndex(x => x.Item.Id == id)).Box.Y;
        float gone = Y("l1"), under = Y("c1"); r.Key(0x2E); r.Step(0.02); Near(under, Y("c1"), 1, "the one under it hasn't moved yet"); r.Step(0.05); r.Shot("dust-one");
        r.Step(0.12); float mid = Y("c1"); True(mid < under - 3 && mid > gone + 3, $"on its way: {under:0} to {gone:0}, at {mid:0}"); r.Shot("dust-one-mid");
        r.Step(0.5); Near(gone, Y("c1"), 0.5f, "in its place"); Eq("c1", r.Sel, "and selected");
        for (int i = 0; i < 3; i++) r.Key(0x2E); r.Step(0.08); r.Shot("dust-three"); r.Step(1); var left = r.View.RowsForTest.Where(x => x.Item != null).ToList(); float want = ux.Find("row:0").Box.Bottom + 6; Near(want, ux.Find("row:1").Box.Y, 0.6f, "three in a row: no gap left");
        while (r.View.RowsForTest.Any(x => x.Item != null)) r.Key(0x2E); True(ux.Dust.Alive, "the last one too"); r.Step(1.2); False(ux.Dust.Alive, "done"); r.Shot("dust-none");
        // marked ones, together; and one deleted from its own page
        r.View.Open(); r.Step(0.3); r.Key(0x28, shift: true); r.Key(0x28, shift: true); r.Key(0x2E); Eq(3, ux.Dust.CloudsForTest, "three marked: three crumble"); r.Step(1.2);
        r.Key(0x27); r.Step(0.5); r.Key(0x2E); Eq(1, ux.Dust.CloudsForTest, "from its own page: its words do"); r.Step(0.15); r.Shot("dust-look"); r.Step(1.2); False(ux.Dust.Alive, "done");
    }

    [Scenario("what's deleted crumbles in the island too: a note, the done ones, the clipboard's history, the shelf's tiles, downloads, files to convert and Recent; what stays closes up, and the island stops drawing after it")]
    public static void TabsCrumble()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-dust-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
            var (isl, host, clock) = NewIsland(); isl.Cfg.Glow = false;
            var notes = new NotesStore(Path.Combine(dir, "notes.json")); foreach (var (n, i) in new[] { "Pick up the parcel", "Call the garage", "Water the plants", "Send the invoice" }.Select((n, i) => (n, i))) { notes.Add(n); notes.Items[0].Created = DateTime.Now.AddMinutes(-9 * i - 1); }
            var shelf = new ShelfStore(Path.Combine(dir, "shelf.json")); foreach (var s in new[] { "two soups, one bread", "https://example.com/tickets", "Meet at the station", "Gate 14", "Seat 22A", "Bring the charger" }) shelf.AddText(s);
            isl.Svc.Notes = notes; isl.Svc.Shelf = shelf; isl.Svc.Clipboard = new ClipboardHistory(); isl.Svc.Clipboard.Showcase(ClipRig.Some());
            using var off = new Offscreen(1000, 700, 2); var ux = isl.Ux;
            void Step(double t) { for (double d = 0; d < t; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            void Shot(string n) { if (Environment.GetEnvironmentVariable("ISOLA_TEST_SHOTS") is { Length: > 0 } s) off.SavePng(Path.Combine(s, "dust-" + n + ".png")); }
            void Tab(string id) { isl.Expand(isl.P.Dashboard.TabIndex(id)); Step(1.2); }
            void Crumbles(int n, string what) { True(ux.Dust.CloudsForTest >= n, $"{what}: {ux.Dust.CloudsForTest} crumble"); Step(0.17); True(ux.Dust.GrainsDrawnForTest > 200, what + ": drawn"); Shot(what); Step(1.3); False(ux.Dust.Alive, what + ": done"); Shot(what + "-after"); }
            Tab("notes"); string Note(int i) => "note:" + notes.Items[i].Created.Ticks;
            var row = ux.Find(Note(1)).Box; string third = Note(2); isl.MouseMove(row.CX, row.CY); Step(0.5); ux.Find(Note(1) + ":del").Click(); Eq(3, notes.Items.Count, "gone at once"); Crumbles(1, "note"); Near(row.Y, ux.Find(third).Box.Y, 0.6f, "the next one took its place");
            notes.Toggle(notes.Items[0]); notes.Toggle(notes.Items[2]); Step(0.4); ux.Find("notes:clear").Click(); Eq(1, notes.Items.Count, "the done ones"); Crumbles(2, "done");
            Tab("clipboard"); var first = isl.Svc.Clipboard.Items[0]; row = ux.Find("clip:t1").Box; isl.MouseMove(row.CX, row.CY); Step(0.5); ux.Find("clip:t1:del").Click(); Crumbles(1, "clip"); Near(row.Y, ux.Find("clip:l1").Box.Y, 0.6f, "closed up");
            ux.Find("clip:more").Click(); Step(0.3); isl.MenuItems.First(m => m.Label == "Clear the history").Run(); isl.CloseMenu(); Eq(0, isl.Svc.Clipboard.Items.Count, "cleared"); Crumbles(3, "clips");
            Tab("shelf"); string Tile(int i) => shelf.Items[i].TileId; var at = ux.Find(Tile(1)).Box; string next = Tile(2); ux.Find(Tile(1)).Delete(); Eq(5, shelf.Items.Count, "off the shelf"); Crumbles(1, "tile"); Near(at.X, ux.Find(next).Box.X, 0.6f, "the next tile glided into its place");
            ux.Find("shelf:more").Click(); Step(0.3); isl.MenuItems.First(m => m.Label == "Clear the shelf").Run(); isl.CloseMenu(); True(ux.Dust.CloudsForTest >= 4, "all of it"); Step(0.15); Shot("shelf"); shelf.Undo(); Step(1.5); Eq(5, shelf.Items.Count, "Undo"); Eq(5, shelf.Items.Count(i => ux.Find(i.TileId) != null), "all back"); Shot("shelf-undone");
            isl.Cfg.ReduceMotion = true; isl.Ux.ReduceMotion = true; ux.Find(Tile(0)).Delete(); False(ux.Dust.Alive, "motion reduced: just gone");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("settings: a Home Assistant entity taken off the island's list crumbles, the page under the list closes up without a jump, and the last one leaves its note")]
    public static void SettingsCrumble()
    {
        using var rig = KeySettings(); var ux = rig.W.UxForTest; rig.HubForTest.Ha = new HomeAssistant(rig.Clock, new FakeHa()) { BaseUrl = () => "", Token = () => "", Wanted = () => rig.Cfg.HaEntities }; rig.W.GoTo("Home Assistant"); rig.Frames(40);
        float third = ux.Find("harm:light.c").Box.Y, second = ux.Find("harm:light.b").Box.Y;
        ux.Find("harm:light.b").Click(); Eq(2, rig.Cfg.HaEntities.Count, "gone at once"); Eq(1, ux.Dust.CloudsForTest, "crumbling"); rig.Frames(10); True(ux.Dust.GrainsDrawnForTest > 200, "drawn"); rig.Shot("dust-settings");
        rig.Frames(60); False(ux.Dust.Alive, "done"); Near(second, ux.Find("harm:light.c").Box.Y, 0.6f, $"closed up from {third:0}");
        ux.Find("harm:light.a").Click(); ux.Find("harm:light.c").Click(); rig.Frames(80); Eq(0, rig.Cfg.HaEntities.Count, "none left"); False(ux.Dust.Alive, "and still"); rig.Shot("dust-settings-none");
    }

    // ---- shortcuts someone has ---------------------------------------------------------------------------------

    [Scenario("whose a shortcut is, without pressing it: Windows' own and the ones every app needs, an AutoHotkey script's (with what it includes), and the PowerToys that are on; Isola's own defaults are nobody's")]
    public static void OthersShortcuts()
    {
        string W(string keys) { Hotkey.TryParse(keys, out uint m, out uint k); True(k != 0, keys + " reads"); return OtherKeys.Windows(m, k); }
        foreach (string k in new[] { "Win+V", "Win+.", "Win+E", "Win+L", "Win+Shift+S", "Win+3", "Win+Left", "Win+Ctrl+Right", "Win+Ctrl+D", "Win+Alt+R", "Alt+Tab", "Alt+F4", "Ctrl+Esc", "Ctrl+Shift+Esc", "Ctrl+Alt+Delete", "Win+Tab", "Win+Space" }) True(W(k)?.StartsWith("Windows uses " + k) == true, $"{k}: {W(k)}");
        foreach (string k in new[] { "Ctrl+C", "Ctrl+V", "Ctrl+Z", "Ctrl+S", "Ctrl+Left", "Ctrl+Shift+Left", "Ctrl+Backspace", "Shift+J", "Shift+Right", "Shift+Space" }) True(W(k) != null, k + ": every app needs it");
        foreach (string k in new[] { "Alt+Space", "Ctrl+Alt+J", "Ctrl+Shift+X", "Win+Alt+V", "Win+Alt+.", "Ctrl+Alt+F1", "F13", "PrintScreen", "Shift+F5", "Win+Alt+I", "Ctrl+Alt+Shift+C" }) Eq(null, W(k), k + " is free");
        var c = new Config(); foreach (string k in new[] { c.SearchHotkey, c.ToggleHotkey, c.IslandHotkey, c.MuteHotkey, c.ClipboardHotkey, c.EmojiHotkey, c.StripHotkey, c.CaptureHotkey, c.RecordHotkey, c.TextHotkey, c.ColorHotkey }) Eq(null, W(k), "Isola's own: " + k);

        string dir = Path.Combine(Path.GetTempPath(), "isola-keys-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Path.Combine(dir, "lib"));
        try
        {
            File.WriteAllText(Path.Combine(dir, "lib", "more.ahk"), "#+f8::Run \"notepad\"\r\n");
            string main = Path.Combine(dir, "main.ahk");
            File.WriteAllText(main, "; ^!q::no\r\n#Requires AutoHotkey v2.0\r\n#Include lib\\more.ahk\r\n/*\r\n^!w::no\r\n*/\r\n^!j::MsgBox \"hi\"\r\n~$^+k up::\r\n{\r\n}\r\n*#n::Send \"x\"\r\n::btw::by the way\r\nLAlt & x::return\r\n!vk41::return\r\nHotkey \"^!m\", Mute\r\nHotkey(\"^!u\", Mute)\r\n#HotIf WinActive(\"ahk_exe a.exe\")\r\n!Numpad5::return\r\n^!Space::return\r\n");
            var l = new List<OtherKeys.Taken>(); OtherKeys.Ahk(main, l, new(StringComparer.OrdinalIgnoreCase));
            Eq("Win+Shift+F8 Ctrl+Alt+J Ctrl+Shift+K Win+N Alt+A Ctrl+Alt+U Alt+Num5 Ctrl+Alt+Space", string.Join(" ", l.Select(t => Hotkey.Format(t.Mods, t.Vk))), "the script's hotkeys");
            Directory.CreateDirectory(Path.Combine(dir, "ColorPicker")); Directory.CreateDirectory(Path.Combine(dir, "Peek"));
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"enabled\":{\"ColorPicker\":true,\"Peek\":false,\"Missing\":true}}");
            File.WriteAllText(Path.Combine(dir, "ColorPicker", "settings.json"), "{\"properties\":{\"DefaultActivationShortcut\":{\"win\":true,\"ctrl\":false,\"alt\":false,\"shift\":true,\"code\":67,\"key\":\"\"},\"ActivationShortcut\":{\"value\":{\"win\":false,\"ctrl\":true,\"alt\":true,\"shift\":false,\"code\":80,\"key\":\"\"}},\"none\":{\"win\":false,\"ctrl\":false,\"alt\":false,\"shift\":false,\"code\":0,\"key\":\"\"}}}");
            File.WriteAllText(Path.Combine(dir, "Peek", "settings.json"), "{\"properties\":{\"ActivationShortcut\":{\"win\":false,\"ctrl\":true,\"alt\":false,\"shift\":false,\"code\":32,\"key\":\"\"}}}");
            var p = new List<OtherKeys.Taken>(); OtherKeys.PowerToys(dir, p); Eq("Ctrl+Alt+P", string.Join(" ", p.Select(t => Hotkey.Format(t.Mods, t.Vk))), "the one that's on, as it's set");
            var was = OtherKeys.Read;
            try { OtherKeys.Read = () => l.Concat(p).ToList(); OtherKeys.Look(-1); Eq("An AutoHotkey script", OtherKeys.Whose(CtrlAlt, 'J', 2000), "asked"); Eq("PowerToys", OtherKeys.Whose(CtrlAlt, 'P'), "asked"); Eq(null, OtherKeys.Whose(CtrlAlt, 'Q'), "free"); Eq("An AutoHotkey script", OtherKeys.Whose(Win32.MOD_WIN | Win32.MOD_SHIFT, 'N'), "a * one, with Shift as well"); OtherKeys.Read = () => new(); OtherKeys.Look(-1); OtherKeys.Whose(0, 0, 2000); }
            finally { OtherKeys.Read = was; }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("a shortcut box refuses keys that are Isola's, Windows', another program's or a script's: it turns red and shakes, says whose they are, shows the keys that were pressed and keeps the old ones; other keys then are taken")]
    public static void ShortcutTakenShakes()
    {
        using var rig = new SettingsRig(new Hub(), new Config()); var was = OtherKeys.Read;
        try
        {
            OtherKeys.Read = () => new() { new("An AutoHotkey script", CtrlAlt, 'J') }; OtherKeys.Look(-1);
            rig.W.KeysUsed = (m, k) => m == CtrlAlt && k == 'P';
            rig.W.GoTo("Search & Keys"); rig.Frames(40); var ux = rig.W.UxForTest; var box = ux.Find("key:hkt").Box;
            void Press(uint mods, int vk, int frames) { rig.W.KeyCaught(mods, vk); rig.Frames(frames); }
            (float r, float g, float b) Edge() { var px = rig.Off.Pixels(720); int x = (int)box.CX, y = (int)(box.Y + 32); (float, float, float) best = default; for (int d = -3; d < 5; d++) { int i = ((y + d) * 920 + x) * 4; if (Math.Abs(px[i + 2] - px[i]) > Math.Abs(best.Item1 - best.Item3)) best = (px[i + 2], px[i + 1], px[i]); } return best; }
            ux.Find("key:hkt").Click(); rig.Frames(20); rig.Shot("keys-blue"); var (r0, g0, b0) = Edge(); True(b0 > r0 + 60, $"blue while it listens: {r0},{g0},{b0}"); rig.Shot("keys-blue");
            Press(CtrlAlt, 'M', 5); rig.Shot("keys-red-shaking"); True(rig.W.KeySaysForTest.Contains("Mute the microphone"), rig.W.KeySaysForTest); float moved = ux.Find("key:hkt").Box.X - box.X; True(Math.Abs(moved) > 2, $"it shakes: {moved:0.0} px over");
            rig.Frames(40); Near(box.X, ux.Find("key:hkt").Box.X, 0.01f, "and comes to rest"); var (r1, g1, b1) = Edge(); True(r1 > b1 + 60 && r1 > g1 + 60, $"red: {r1},{g1},{b1}"); rig.Shot("keys-red");
            Eq("hkt", rig.W.KeyFieldForTest, "still listening"); Eq("Ctrl+Alt+I", rig.Cfg.ToggleHotkey, "the old ones kept");
            foreach (var (m, vk, says) in new (uint, int, string)[] { (Win32.MOD_WIN, 'E', "Windows uses Win+E for File Explorer"), (Win32.MOD_WIN, 'V', "Win+V already opens Isola's clipboard panel"), (CtrlAlt, 'P', "Ctrl+Alt+P is already used by another app"), (CtrlAlt, 'J', "An AutoHotkey script uses Ctrl+Alt+J"), (Win32.MOD_CONTROL, 'C', "Every app uses Ctrl+C for copying"), (0, 'K', "Add Ctrl, Alt or Win to it") })
            { Press(m, vk, 5); Eq(says, rig.W.KeySaysForTest, "said"); True(Math.Abs(ux.Find("key:hkt").Box.X - box.X) > 1, "it shakes each time"); Eq("Ctrl+Alt+I", rig.Cfg.ToggleHotkey, "kept"); rig.Frames(30); rig.Shot("keys-no-" + vk); }
            // the switcher's own key is the one above Tab, whatever this keyboard has there (a German one: ^, where a US one's code is another key)
            var above = Shell.SwitchKeys.AppVk; rig.W.WorkForTest.AltTab = true;
            try
            {
                Shell.SwitchKeys.AppVk = () => 0xDC; Press(Win32.MOD_ALT, 0xDC, 5); True(rig.W.KeySaysForTest.EndsWith("is Isola's window switcher's"), "the key above Tab: " + rig.W.KeySaysForTest); rig.Frames(30);
                Press(Win32.MOD_ALT, 0xC0, 30); Eq("Alt+`", rig.Cfg.ToggleHotkey, "the US code is some other key there: free");
                ux.Find("key:hkt").Click(); rig.Frames(20);
            }
            finally { Shell.SwitchKeys.AppVk = above; }
            Press(CtrlAlt, 'Q', 30); Eq("Ctrl+Alt+Q", rig.Cfg.ToggleHotkey, "free ones are taken"); Eq(null, rig.W.KeyFieldForTest, "and it stops"); var (r2, _, b2) = Edge(); True(r2 < b2 + 30, "not red any more"); rig.Shot("keys-taken");
            Eq(0f, SettingsWindow.Shake(1), "at rest"); True(Enumerable.Range(0, 37).Max(i => Math.Abs(SettingsWindow.Shake(i / 100.0))) is > 9 and <= 10, "10 px at most");
        }
        finally { OtherKeys.Read = () => new(); OtherKeys.Look(-1); OtherKeys.Whose(0, 0, 1000); OtherKeys.Read = was; }
    }

    [Scenario("while a shortcut is being chosen its keys are picked out before anyone acts on them, Win+E included, and only while Settings is in front; the modifiers go on to everyone, and afterwards every key does")]
    public static void KeysCaughtForSettings()
    {
        var down = new HashSet<int>(); int masked = 0; nint front = 7; var got = new List<string>();
        using var k = new PanelKeys { IsDown = down.Contains, Mask = () => masked++, Post = a => a(), Front = () => front };
        bool Key(int vk, bool d) { if (d) down.Add(vk); else down.Remove(vk); return k.OnKey(vk, 0, d, 0, 1000); }
        k.CatchFor = 7; k.Catch = (m, vk) => got.Add(Hotkey.Format(m, (uint)vk));
        False(Key(0x5B, true), "the Windows key goes on"); True(Key('E', true), "E doesn't: no folder opens"); True(Key('E', true), "nor its repeats"); True(Key('E', false), "nor its release"); Eq(1, masked, "and letting the Windows key go opens no Start"); False(Key(0x5B, false), "it's let go of");
        Eq("Win+E", string.Join(" ", got), "told once");
        front = 9; False(Key('J', true), "another window in front: its keys are its own"); Key('J', false); front = 7;
        k.Catch = null; False(Key('J', true), "done: everyone's again");
    }
}
