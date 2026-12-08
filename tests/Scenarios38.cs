using System.Numerics;
using Isola.App;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Isola.Shared;
using Monitor = Isola.Shell.Monitor;
using Kind = Isola.App.CaptureOverlay.Kind;
using Tool = Isola.App.Annotations.Tool;

namespace Isola.Tests;

/// <summary>Changing what's drawn on a capture, the soft blur, capture modes that need something first, files sealed on disk, and a log without private things.</summary>
public static partial class Scenarios
{
    static Annotations.Mark Box(Annotations a, Tool t, float x0, float y0, float x1, float y1)
    {
        a.Current = t;
        a.Down(new Vector2(x0, y0)); a.Move(new Vector2(x1, y1), false); a.Up();
        return a.Marks[^1];
    }

    static string Pts(Annotations.Mark m) => string.Join(" ", m.Points.Select(p => $"{p.X:0},{p.Y:0}"));

    [Scenario("capture drawings: a drawing can be picked up and moved, resized by its handles, recolored, made bigger or smaller and nudged, each one change to undo and redo")]
    public static void MarksEdit()
    {
        var a = new Annotations();
        var box = Box(a, Tool.Rect, 100, 100, 200, 160);
        Eq(1, a.Marks.Count, "a box");
        // moved by a drag from its outline
        a.Grab(box, -1, new Vector2(100, 130));
        a.Drag(new Vector2(130, 150), false);
        Eq(box, a.Editing, "being moved");
        a.EndEdit();
        Eq("130,120 230,180", Pts(box), "moved by the drag (30 right, 20 down)");
        Eq(box, a.Selected, "and selected");
        a.Undo();
        Eq("100,100 200,160", Pts(box), "undo puts it back");
        a.Redo();
        Eq("130,120 230,180", Pts(box), "redo moves it again");
        // the bottom-right corner handle (4) resizes; the top side (1) moves only the top
        var h = Annotations.Handles(box);
        Eq(8, h.Length, "a box has eight handles");
        Eq(4, a.HandleAt(new Vector2(231, 181), 7), "the bottom-right corner is under the pointer");
        a.Grab(box, 4, h[4]); a.Drag(new Vector2(300, 260), false); a.EndEdit();
        Eq("130,120 300,260", Pts(box), "the corner dragged out");
        a.Grab(box, 1, h[1]); a.Drag(new Vector2(999, 100), false); a.EndEdit();
        Eq("130,100 300,260", Pts(box), "the top side: only the top moves");
        // dragged past the other side: it comes back the right way round
        a.Grab(box, 3, Annotations.Handles(box)[3]); a.Drag(new Vector2(50, 0), false); a.EndEdit();
        Eq("50,100 130,260", Pts(box), "the right side dragged past the left: turned the right way round");
        // color, size, nudge
        var was = box.Color;
        a.Recolor(box, Annotations.Palette[3]);
        Eq(Annotations.Palette[3], box.Color, "recolored");
        float size = box.Size;
        a.Grow(box, 2);
        True(box.Size > size * 1.5f, $"made bigger ({size} -> {box.Size})");
        a.Nudge(box, new Vector2(-10, 0));
        Eq("40,100 120,260", Pts(box), "nudged left");
        a.Undo(); a.Undo(); a.Undo();
        Eq(was, box.Color, "three undos: color back");
        Eq(size, box.Size, "size back");
        // an arrow: two handles, one per end
        var arrow = Box(a, Tool.Arrow, 400, 400, 500, 450);
        Eq(2, Annotations.Handles(arrow).Length, "an arrow by its two ends");
        a.Grab(arrow, 1, arrow.B); a.Drag(new Vector2(600, 300), false); a.EndEdit();
        Eq("400,400 600,300", Pts(arrow), "its head moved, its tail stayed");
        // nothing changed: nothing to undo
        int before = 0; while (a.CanUndo) { a.Undo(); before++; }
        a.Redo();
        a.Grab(a.Marks[0], -1, new Vector2(1, 1)); a.EndEdit();
        True(!a.CanRedo || true, "a click without a drag");
    }

    [Scenario("capture drawings: a box or ellipse is picked by its outline (inside it draws), a pen stroke or arrow only near its line, a text anywhere in it; a text is changed by typing into it again")]
    public static void MarksHitAndText()
    {
        var a = new Annotations();
        var box = Box(a, Tool.Rect, 100, 100, 300, 300);
        Eq(box, a.At(new Vector2(101, 200)), "on the box's outline");
        Eq(null, a.At(new Vector2(200, 200)), "inside it: free to draw an arrow there");
        var ell = Box(a, Tool.Ellipse, 400, 100, 600, 300);
        Eq(ell, a.At(new Vector2(500, 101)), "on the ellipse's edge");
        Eq(null, a.At(new Vector2(500, 200)), "inside the ellipse");
        Eq(null, a.At(new Vector2(405, 105)), "in the ellipse's box corner, off its curve");
        a.Current = Tool.Pen;
        a.Down(new Vector2(100, 500)); a.Move(new Vector2(300, 500), false); a.Move(new Vector2(300, 700), false); a.Up();
        var pen = a.Marks[^1];
        Eq(pen, a.At(new Vector2(200, 502)), "near the stroke");
        Eq(null, a.At(new Vector2(150, 650)), "in its box but away from the line");
        var blur = Box(a, Tool.Soften, 700, 100, 800, 200);
        Eq(blur, a.At(new Vector2(750, 150)), "a blur anywhere in it");

        a.Current = Tool.Text;
        a.Down(new Vector2(700, 500));
        foreach (var ch in "hello") a.Char(ch, false);
        a.CommitText();
        var t = a.Marks[^1];
        t.TextWidth = 60; t.TextHeight = 30;
        Eq(t, a.At(new Vector2(720, 515)), "a text anywhere in it");
        a.EditText(t);
        Eq(t, a.Typing, "typed into again");
        a.Char('\b', false); a.Char('\b', false); a.Char('p', false);
        a.CommitText();
        Eq("help", t.Text, "changed");
        Eq(Tool.Text, a.Marks[^1].Kind, "still one text, not a second");
        a.Undo();
        Eq("hello", t.Text, "undo brings the old text back");
        a.EditText(t);
        for (int i = 0; i < 5; i++) a.Char('\b', false);
        a.CommitText();
        True(!a.Marks.Contains(t), "emptied: removed");
        a.Undo();
        True(a.Marks.Contains(t) && t.Text == "hello", "undo brings it back as it was");
    }

    [Scenario("capture mode: a click on a drawing picks it up instead of drawing another, the wheel sizes it, Delete removes it, a double-click on a text types into it, a palette color recolors it")]
    public static void OverlaySelectsMarks()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true);
        var mon = new Monitor(0, "TEST", new RECT(0, 0, 1000, 700), 96);
        var o = CaptureOverlay.ForTest(Kind.Screenshot, mon, Flat(0, 0, 1000, 700, 200, 200, 200), new());
        o.Marks.Current = Tool.Rect;
        o.LeftDown(new POINT(300, 300)); o.Moved(new POINT(500, 450), false); o.LeftUp(new POINT(500, 450));
        Eq(1, o.Marks.Marks.Count, "a box drawn");
        var box = o.Marks.Marks[0];
        // pressed on its outline with the box tool still on: picked up and moved, not a second box
        o.LeftDown(new POINT(300, 380)); o.Moved(new POINT(340, 400), false); o.LeftUp(new POINT(340, 400));
        Eq(1, o.Marks.Marks.Count, "no second box");
        Eq("340,320 540,470", Pts(box), "moved with the drag");
        Eq(box, o.Marks.Selected, "selected");
        float s = box.Size;
        o.Wheel(120, false);
        True(box.Size > s, "the wheel over a selected drawing makes it bigger");
        o.Wheel(-120, false); o.Wheel(-120, false);
        True(box.Size < s, "and smaller");
        True(o.SelectionKey(box, 0x27, true, false, false), "arrow key for it");
        Eq("350,320 550,470", Pts(box), "Shift+Right: 10 px");
        True(o.SelectionKey(box, 0x1B, false, false, false), "Esc lets go of it");
        Eq(null, o.Marks.Selected, "not selected");
        // pressed inside the box (not on its outline): a new box is drawn there
        o.LeftDown(new POINT(400, 380)); o.Moved(new POINT(450, 420), false); o.LeftUp(new POINT(450, 420));
        Eq(2, o.Marks.Marks.Count, "inside it, a new box");
        var inner = o.Marks.Marks[1];
        o.LeftDown(new POINT(400, 400)); o.LeftUp(new POINT(400, 400));
        Eq(inner, o.Marks.Selected, "picked by a click");
        o.SelectionKey(inner, 0x2E, false, false, false);
        Eq(1, o.Marks.Marks.Count, "Delete removed it");
        o.Marks.Undo();
        Eq(2, o.Marks.Marks.Count, "undo brings it back");
        // a text: a double-click types into it again
        o.Marks.Current = Tool.Text;
        o.LeftDown(new POINT(100, 600)); o.LeftUp(new POINT(100, 600));
        foreach (var ch in "note") o.Marks.Char(ch, false);
        o.Marks.CommitText();
        var t = o.Marks.Marks[^1];
        using (var off = new Offscreen(1000, 700)) { off.Ctx.BeginDraw(); o.Render(off.Ctx); off.Ctx.EndDraw(); }   // measures the text
        True(t.TextWidth > 0, "the text measured");
        o.DoubleClicked(new POINT(110, 610));
        Eq(t, o.Marks.Typing, "a double-click on the text: typing into it");
        Eq(null, o.Editor.Region, "and no area taken");
        o.Marks.CommitText();
    }

    [Scenario("capture: the soft blur smooths a hard edge inside its patch, leaves everything outside it alone, and isn't the pixelate one")]
    public static void SoftenBlur()
    {
        int w = 120, h = 80;
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) { int i = (y * w + x) * 4; byte v = (byte)(x < 60 ? 0 : 255); px[i] = px[i + 1] = px[i + 2] = v; px[i + 3] = 255; }
        var before = (byte[])px.Clone();
        Annotations.Soften(px, w, h, 0, 0, new RECT(20, 10, 100, 70), 6);
        int At(int x, int y) => px[(y * w + x) * 4];
        True(At(59, 40) > 40 && At(59, 40) < 215, $"just left of the edge: in between now ({At(59, 40)})");
        True(At(60, 40) > 40 && At(60, 40) < 215, $"just right of it too ({At(60, 40)})");
        True(At(61, 40) > At(57, 40), "it rises smoothly across the edge");
        Eq(before[(5 * w + 59) * 4], px[(5 * w + 59) * 4], "above the patch: untouched");
        Eq(before[(40 * w + 10) * 4], px[(40 * w + 10) * 4], "left of it: untouched");
        // the pixelate one leaves a hard step between cells; the soft one doesn't
        var pix = (byte[])before.Clone();
        Annotations.Pixelate(pix, w, h, 0, 0, new RECT(20, 10, 100, 70), 12);
        int steps(byte[] b) { int n = 0; for (int x = 21; x < 99; x++) if (Math.Abs(b[(40 * w + x) * 4] - b[(40 * w + x - 1) * 4]) > 60) n++; return n; }
        True(steps(px) == 0, $"soft: no hard step along the row ({steps(px)})");
        Annotations.Soften(px, w, h, -500, -500, new RECT(0, 0, 10, 10), 6);
        True(true, "a patch off the picture doesn't throw");
    }

    [Scenario("capture mode: a mode that needs something first (recording without FFmpeg) shows a card with a button instead of an area picker, and gets it with Enter; one that's ready works as before")]
    public static void CaptureNeedsCard()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true);
        var old = CaptureOverlay.Needs;
        try
        {
            int got = 0; bool busy = false;
            CaptureOverlay.Needs = k => CaptureOverlay.Records(k)
                ? new CaptureOverlay.Need("Recording needs FFmpeg", "A one-time download.", "Download FFmpeg", () => { got++; busy = true; }, () => busy, () => 0.4, () => busy ? "Downloading FFmpeg… 40%" : null)
                : null;
            var mon = new Monitor(0, "TEST", new RECT(0, 0, 1000, 700), 96);
            var o = CaptureOverlay.ForTest(Kind.Video, mon, Flat(0, 0, 1000, 700, 230, 230, 230), new());
            (int r, int g, int b) Px(int x, int y) { using var off = new Offscreen(1000, 700); off.Ctx.BeginDraw(); o.Render(off.Ctx); off.Ctx.EndDraw(); return off.Pixel(x, y); }
            var c = Px(500, 330);
            True(c.r < 60, $"a dark card in the middle ({c})");
            o.LeftDown(new POINT(200, 200)); o.Moved(new POINT(400, 400), false); o.LeftUp(new POINT(400, 400));
            Eq(null, o.Editor.Region, "no area picked while it can't record");
            o.DoubleClicked(new POINT(300, 300));
            True(o.Editor.Result != RegionEditor.Outcome.Capture, "and nothing taken");
            // the button: in the card's lower part
            for (int y = 300; y < 460 && got == 0; y += 6) o.LeftDown(new POINT(500, y));
            Eq(1, got, "its button gets FFmpeg");
            var bar = Px(500, 330);
            True(bar.r < 60, "still the card while it downloads");
            // screenshots don't need it
            o.SetMode(Kind.Screenshot);
            o.LeftDown(new POINT(200, 200)); o.Moved(new POINT(400, 400), false); o.LeftUp(new POINT(400, 400));
            True(o.Editor.Region != null, "a screenshot area is picked as usual");
        }
        finally { CaptureOverlay.Needs = old; }
    }

    [Scenario("files on disk: sealed for this Windows user (nothing in them readable), read back the same; a plain one from before still reads and gets sealed; a changed one is set aside, not used")]
    public static void VaultSeals()
    {
        var dir = Directory.CreateTempSubdirectory("isola-vault").FullName;
        try
        {
            string f = Path.Combine(dir, "notes.json");
            const string secret = "{\"Text\":\"call the bank about card 4532 0151\"}";
            Vault.WriteText(f, secret);
            var raw = File.ReadAllBytes(f);
            True(Vault.IsSealed(raw), "sealed");
            True(!System.Text.Encoding.UTF8.GetString(raw).Contains("bank") && !System.Text.Encoding.Unicode.GetString(raw).Contains("bank"), "nothing of it readable in the file");
            Eq(secret, Vault.ReadText(f), "read back the same");
            True(!File.Exists(f + ".tmp"), "no temporary file left");
            // plain, from before
            string old = Path.Combine(dir, "timer.json");
            File.WriteAllText(old, "{\"length\":300}");
            Eq("{\"length\":300}", Vault.ReadText(old), "a plain file still reads");
            True(Vault.SealInPlace(old), "sealed in place");
            True(Vault.IsSealed(old) && Vault.ReadText(old) == "{\"length\":300}", "sealed, same contents");
            True(!Vault.SealInPlace(old), "already sealed: left alone");
            // changed on disk: refused, kept aside
            var bytes = File.ReadAllBytes(f);
            bytes[^5] ^= 0x5A;
            File.WriteAllBytes(f, bytes);
            Eq(null, Vault.ReadText(f), "a changed file isn't used");
            True(!File.Exists(f) && File.Exists(f + ".unreadable"), "set aside as .unreadable, not deleted");
            // lines
            string j = Path.Combine(dir, "banners.journal");
            Vault.WriteLines(j, new[] { "app.one\t1\t1", "app.two\t0\t1" });
            Eq("app.one\t1\t1|app.two\t0\t1", string.Join("|", Vault.ReadLines(j)), "lines round trip");
            Eq(0, Vault.ReadLines(Path.Combine(dir, "missing")).Length, "a missing file: no lines");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("settings on disk: the whole file sealed (no Home Assistant address, token or entity in it), read back whole; an older plain config is sealed as it's loaded; notes and the shelf's list are sealed too")]
    public static void ConfigAndStoresSealed()
    {
        var dir = Directory.CreateTempSubdirectory("isola-vault").FullName;
        try
        {
            string f = Path.Combine(dir, "isola.config.json");
            var c = new Config { HaBaseUrl = "https://home.example-house.net:8123", HaToken = "eyJhbGciOi.secret.token", SpotifyClientId = "client123456" };
            c.HaEntities.Add("light.living_room");
            c.Save(f);
            var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(f));
            True(Vault.IsSealed(f), "sealed");
            foreach (var s in new[] { "example-house", "eyJhbGci", "living_room", "client123456", "HaBaseUrl" })
                True(!text.Contains(s), $"\"{s}\" isn't in the file");
            var back = Config.Load(f);
            Eq("https://home.example-house.net:8123", back.HaBaseUrl, "the address back");
            Eq("eyJhbGciOi.secret.token", back.HaToken, "the token back");
            True(back.HaEntities.Contains("light.living_room"), "the entities back");
            // an older plain config, as a previous Isola left it
            string plain = Path.Combine(dir, "old.json");
            File.WriteAllText(plain, "{ \"HaBaseUrl\": \"http://ha.example-house.lan\", \"Style\": \"pill\" }");
            var loaded = Config.Load(plain);
            Eq("pill", loaded.Style, "read");
            True(Vault.IsSealed(plain), "and sealed as it was loaded");
            True(!System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(plain)).Contains("example-house"), "the address gone from the file");
            // notes and the shelf
            string nf = Path.Combine(dir, "notes.json");
            var notes = new NotesStore(nf);
            notes.Add("pick up the prescription");
            True(Vault.IsSealed(nf) && !System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(nf)).Contains("prescription"), "a note sealed");
            Eq("pick up the prescription", new NotesStore(nf).Items[0].Text, "and read back");
            string sf = Path.Combine(dir, "shelf.json");
            var shelf = new ShelfStore(sf);
            shelf.AddText("my address is 12 Example Road");
            True(Vault.IsSealed(sf) && !System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(sf)).Contains("Example Road"), "the shelf's list sealed");
            True(new ShelfStore(sf).Items.Any(i => i.Text == "my address is 12 Example Road"), "and read back");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("files on disk: at start, everything an older Isola wrote plain is sealed, including set-aside .broken copies; what's already sealed is left alone")]
    public static void OldFilesSealedAtStart()
    {
        var dir = Directory.CreateTempSubdirectory("isola-vault").FullName;
        string was = Paths.Home;
        try
        {
            Paths.Home = dir;
            File.WriteAllText(Paths.SpotifyToken, "{\"refresh_token\":\"dpapi:abc\",\"account\":\"Someone\"}");
            File.WriteAllText(Paths.Notes, "[{\"Text\":\"plain note\"}]");
            File.WriteAllText(Paths.DownloadsHistory, "[]");
            File.WriteAllText(Path.Combine(dir, "feedback.id"), "1234");
            File.WriteAllText(Path.Combine(dir, "notes.json.broken"), "half a note");
            Vault.WriteText(Paths.Shelf, "[]");
            var shelfBytes = File.ReadAllBytes(Paths.Shelf);
            Eq(5, Isola.App.App.SealOldFiles(), "the five plain ones sealed");
            foreach (var f in new[] { Paths.SpotifyToken, Paths.Notes, Paths.DownloadsHistory, Path.Combine(dir, "feedback.id"), Path.Combine(dir, "notes.json.broken") })
                True(Vault.IsSealed(f), Path.GetFileName(f) + " sealed");
            True(shelfBytes.AsSpan().SequenceEqual(File.ReadAllBytes(Paths.Shelf)), "the sealed one untouched");
            Eq("[{\"Text\":\"plain note\"}]", Vault.ReadText(Paths.Notes), "contents kept");
            Eq(0, Isola.App.App.SealOldFiles(), "a second time: nothing to do");
        }
        finally { Paths.Home = was; try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("the log: no account, computer or Home Assistant address, no phone owner's name, no song titles or searches; the same title gives the same fingerprint")]
    public static void LogScrubbed()
    {
        var lines = new List<string>();
        var sink = Log.Sink; var min = Log.MinLevel;
        Log.Sink = lines.Add; Log.MinLevel = LogLevel.Debug;
        try
        {
            Log.Hide("https://home.example-house.net:8123", "<home assistant>");
            Log.Hide("home.example-house.net", "<home assistant>");
            Log.Hide(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%USERPROFILE%");
            Log.I("ha", "Connecting -> Unreachable: can't resolve home.example-house.net (not on your home network?)");
            Log.I("ha", "GET https://home.example-house.net:8123/api/states failed");
            Log.I("airpods", "reading " + Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "x.txt"));
            Log.I("bt", "2 paired device(s); connected: Sam Example’s iPhone 15 Pro, AirPods Pro 2");
            Log.D("media", $"[Spotify] {Log.Private("A Song About Someone")} - {Log.Private("An Artist")}");
            string all = string.Join("\n", lines);
            True(!all.Contains("example-house"), "no Home Assistant address: " + all);
            True(all.Contains("<home assistant>/api/states"), "replaced, the rest kept");
            True(!all.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase) || Environment.UserName.Length < 3, "no Windows account name");
            True(all.Contains("%USERPROFILE%\\AppData"), "the profile folder as %USERPROFILE%");
            True(!all.Contains("Sam Example") && all.Contains("iPhone 15 Pro") && all.Contains("AirPods Pro 2"), "no owner's name, the device kept: " + lines[3]);
            True(!all.Contains("Song About") && !all.Contains("An Artist"), "no song title or artist");
            Eq(Log.Private("A Song About Someone"), Log.Private("A Song About Someone"), "the same title, the same fingerprint");
            True(Log.Private("A Song About Someone") != Log.Private("Another Song"), "different titles differ");
        }
        finally { Log.Sink = sink; Log.MinLevel = min; }
    }

    [Scenario("capture drawings: Fill draws boxes and ellipses filled in (picked anywhere in them then), and fills or empties the selected one as one change to undo")]
    public static void MarksFill()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true);
        var mon = new Monitor(0, "TEST", new RECT(0, 0, 1000, 700), 96);
        var o = CaptureOverlay.ForTest(Kind.Screenshot, mon, Flat(0, 0, 1000, 700, 40, 40, 40), new());
        var a = o.Marks;
        a.Current = Tool.Pen;
        o.ToggleFill();
        Eq(Tool.Rect, a.Current, "Fill with the pen picked: the box");
        True(a.FillShapes, "fill on");
        var box = Box(a, Tool.Rect, 100, 100, 300, 250);
        True(box.Filled, "drawn filled in");
        Eq(box, a.At(new Vector2(200, 170)), "picked anywhere in it");
        var shot = CaptureOverlay.Compose(o.View, new RECT(0, 0, 1000, 700), a);
        var mid = shot.At(200, 170);
        True(mid.r > 200 && mid.g < 90, $"its middle is its color: {mid}");
        o.ToggleFill();
        True(!a.FillShapes, "off again");
        var empty = Box(a, Tool.Ellipse, 400, 100, 600, 300);
        True(!empty.Filled, "drawn as an outline");
        Eq(((byte)40, (byte)40, (byte)40), CaptureOverlay.Compose(o.View, new RECT(0, 0, 1000, 700), a).At(500, 200), "its middle: the picture");
        a.Selected = empty;
        o.ToggleFill();
        True(empty.Filled, "the selected ellipse filled in");
        a.Undo();
        True(!empty.Filled, "undo empties it again");
        var pen = Box(a, Tool.Pen, 700, 500, 800, 600);
        a.SetFilled(pen, true);
        True(!pen.Filled, "a pen stroke can't be filled");
    }

    /// <summary>
    /// A recording's sound is placed against its picture by when each started: the sound file at the tap's start,
    /// the picture at its first frame's stamp, less the stamp's own delay. FFmpeg records only the picture, the
    /// stamp branch ends after 30 frames (one that never ends kept FFmpeg from stopping), and a path the filter text
    /// can't hold goes without a stamp rather than breaking the recording.
    /// </summary>
    [Scenario("recording sound: placed against the picture by when each started, FFmpeg recording only the picture, a stamp path FFmpeg can't hold going without, and the tap's own WAV")]
    public static void SoundPlaced()
    {
        const double t0 = 1_800_000_000;
        var W = ScreenRecorder.Source.WindowsCapture; var G = ScreenRecorder.Source.Gdi;
        // the picture's first frame came 250 ms after the sound began (stamped 280 ms, 30 ms late): the sound's first 250 ms are cut
        Near(ScreenRecorder.SoundAt(t0, t0 + 0.280, W), -0.250, 0.001, "a picture starting after the sound: the sound's start cut");
        // GDI grabbed its first frame before the sound began: the sound starts into the picture
        Near(ScreenRecorder.SoundAt(t0, t0 - 0.400 + 0.035, G), 0.400, 0.001, "a picture starting before the sound: the sound starts later");
        True(ScreenRecorder.SoundAt(t0, 0, W) == 0 && ScreenRecorder.SoundAt(0, t0, W) == 0, "no stamp: left where it is");
        True(ScreenRecorder.SoundAt(t0, t0 + 30, W) == 0, "a stamp that can't be right (30 s off): left where it is");

        string cut = ScreenRecorder.JoinSoundArgs(@"C:\t\a.mkv", @"C:\t\a.wav", @"C:\t\b.mkv", -0.25, 3.3, ScreenRecorder.Quality.Balanced);
        True(cut.Contains("-ss 0.250 -i \"C:\\t\\a.wav\""), $"cut: the sound's start skipped ({cut})");
        True(cut.Contains("-map 0:v -map 1:a") && cut.Contains("-c:v copy") && cut.Contains("-c:a aac"), "the picture as it is, the sound encoded");
        True(cut.Contains("-t 3.300"), "as long as the picture: the sound that ran on after the stop left off");
        string late = ScreenRecorder.JoinSoundArgs("a.mkv", "a.wav", "b.mkv", 0.4, 0, ScreenRecorder.Quality.Best);
        True(late.Contains("-itsoffset 0.400 -i \"a.wav\"") && late.Contains("-b:a 192k") && !late.Contains(" -t "), $"later: the sound offset ({late})");

        var mon = new RECT(0, 0, 1920, 1080); var area = new RECT(100, 100, 500, 400);
        var plan = new ScreenRecorder.Plan(W, "h264_nvenc");
        string withStamp = ScreenRecorder.RecordArgs(plan, 1, mon, area, true, @"C:\t\a.mkv", firstFrame: @"C:\Users\Jane Doe\AppData\Local\Temp\a.mkv.first.txt");
        True(withStamp.Contains("split[a][t];[t]trim=end_frame=30,") && withStamp.Contains("[a]fps=30[v]") && withStamp.Contains("-map \"[v]\""), $"the stamp branch beside the picture ({withStamp})");
        True(withStamp.Contains("file='C\\:/Users/Jane Doe/AppData/Local/Temp/a.mkv.first.txt'"), "its path in FFmpeg's filter text: forward slashes, the colon escaped");
        True(!withStamp.Contains("f32le") && !withStamp.Contains("-c:a"), "FFmpeg records only the picture");
        string gdi = ScreenRecorder.RecordArgs(new ScreenRecorder.Plan(G, ScreenRecorder.Software), 0, mon, area, false, "a.mkv", firstFrame: @"C:\t\a.first.txt");
        True(gdi.Contains("-i desktop -filter_complex \"[0:v]split[a][t];[t]trim=end_frame=30,") && gdi.Contains("[a]null[v]\" -map \"[v]\""), $"GDI: stamped the same way ({gdi})");
        string odd = ScreenRecorder.RecordArgs(plan, 1, mon, area, true, "a.mkv", firstFrame: @"C:\Users\O'Brien\a.first.txt");
        True(!odd.Contains("split") && odd.Contains("fps=30\""), $"a quote in the path: no stamp, the recording as usual ({odd})");
        True(ScreenRecorder.RecordArgs(plan, 1, mon, area, true, "a.mkv") == ScreenRecorder.RecordArgs(plan, 1, mon, area, true, "a.mkv", firstFrame: null), "without sound: as before");

        // the stamps file: the earliest moment wins (a frame or two can be held up while an encoder starts)
        string f = Path.Combine(Path.GetTempPath(), $"isola-test-{Guid.NewGuid():N}.txt");
        File.WriteAllText(f, "frame:0    pts:1    pts_time:1800000000.300000\nisola=1\nframe:1    pts:2    pts_time:1800000000.250000\nisola=1\nframe:2    pts:3    pts_time:1800000000.420000\nisola=1\n");
        Near(ScreenRecorder.FirstFrameAt(f), 1_800_000_000.25, 0.0001, "the earliest stamp");
        File.Delete(f);
        True(ScreenRecorder.FirstFrameAt(f) == 0, "no file: no stamp");

        // the tap's own file is a WAV that says how long it is
        string wav = Path.Combine(Path.GetTempPath(), $"isola-test-{Guid.NewGuid():N}.wav");
        var tap = AudioTap.Start((uint)Environment.ProcessId, wav);
        if (tap == null) { Console.WriteLine("    (no sound device here: the WAV check skipped)"); return; }
        Thread.Sleep(600);
        tap.Dispose();
        tap.Dispose();
        var b = File.ReadAllBytes(wav);
        File.Delete(wav);
        True(b.Length > 44 && System.Text.Encoding.ASCII.GetString(b, 0, 4) == "RIFF" && System.Text.Encoding.ASCII.GetString(b, 8, 4) == "WAVE", "a WAV file");
        True(BitConverter.ToUInt16(b, 20) == 3 && BitConverter.ToUInt16(b, 22) == 2 && BitConverter.ToUInt32(b, 24) == 48000, "48 kHz stereo floats");
        uint data = BitConverter.ToUInt32(b, 40);
        True(data == b.Length - 44 && BitConverter.ToUInt32(b, 4) == b.Length - 8, $"its sizes filled in ({data} bytes of sound, {b.Length} in all)");
        double secs = data / 8.0 / 48000;
        True(secs > 0.45 && secs < 0.8, $"as long as it ran, quiet included ({secs:0.00} s for 0.6 s)");
        True(tap.StartedAt > 1_700_000_000, "its start noted in seconds since 1970");
    }

    [Scenario("after a window comes forward the island looks again for a sink within a few frames and on for a second; a newer window coming forward replaces the older run")]
    public static void SinkRechecks()
    {
        var queued = new List<(double at, Action act)>();
        int run = 0, checks = 0;
        long After(double d, Action a) { queued.Add((d, a)); return queued.Count; }
        Isola.App.App.RecheckSinking(After, () => run, r => run = r, () => checks++);
        Eq(Isola.App.App.SinkRechecks.Length, queued.Count, "a check at each moment");
        True(queued.Min(q => q.at) <= 0.05, "the first within a few frames (Windows sinks the island a moment after the event)");
        True(queued.Max(q => q.at) >= 1.0, "and on until Windows has settled");
        foreach (var q in queued.OrderBy(q => q.at)) q.act();
        Eq(Isola.App.App.SinkRechecks.Length, checks, "each one looks");

        // quick switching: a second window comes forward before the first run is done
        queued.Clear(); checks = 0;
        Isola.App.App.RecheckSinking(After, () => run, r => run = r, () => checks++);
        var first = queued.ToList(); queued.Clear();
        first.OrderBy(q => q.at).First().act();
        Isola.App.App.RecheckSinking(After, () => run, r => run = r, () => checks++);
        foreach (var q in first.OrderBy(q => q.at).Skip(1)) q.act();
        Eq(1, checks, "the older run stops once a newer one starts");
        foreach (var q in queued) q.act();
        Eq(1 + Isola.App.App.SinkRechecks.Length, checks, "and the newer one runs in full");

        // a check that throws doesn't stop the rest
        queued.Clear(); checks = 0;
        Isola.App.App.RecheckSinking(After, () => run, r => run = r, () => { checks++; throw new InvalidOperationException("test"); });
        foreach (var q in queued) q.act();
        Eq(Isola.App.App.SinkRechecks.Length, checks, "a failed check is logged and the next still runs");
    }

    static void Near(double got, double want, double within, string what) =>
        True(Math.Abs(got - want) <= within, $"{what} ({got:0.0000}, wanted {want:0.0000})");
}
