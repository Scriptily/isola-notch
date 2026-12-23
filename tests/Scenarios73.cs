using System.Numerics;
using Isola.App;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Isola.Shell;
using static Isola.App.Annotations;
using Monitor = Isola.Shell.Monitor;
using DashboardPage = Isola.Island.DashboardPage;

namespace Isola.Tests;

/// <summary>More of what the read-through before 1.21 turned up: capture mode, the timer, and lists of long texts.</summary>
public static partial class Scenarios
{
    /// <summary>Capture mode over a striped screen, with what it took kept in the returned list.</summary>
    static (CaptureOverlay o, List<CaptureOverlay.Result> took, Shot desk) StripedCapture()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true);
        var desk = Flat(0, 0, 800, 600, 0, 0, 0);
        for (int i = 0; i < desk.Bgra.Length; i += 8) desk.Bgra[i] = desk.Bgra[i + 1] = desk.Bgra[i + 2] = 255;   // black and white columns
        var o = CaptureOverlay.ForTest(CaptureOverlay.Kind.Screenshot, new Monitor(0, "TEST", new RECT(0, 0, 800, 600), 96), desk, new());
        o.IsDown = _ => false;
        var took = new List<CaptureOverlay.Result>();
        o.Done = took.Add;
        return (o, took, desk);
    }

    [Scenario("capture: a blur still held when Enter, a right-click, another mode or undo comes is put in where it is, never left out of the picture")]
    public static void HeldBlurIsInThePicture()
    {
        static bool Hidden(Shot s, int x, int y) { var p = s.At(x, y); return p.r is > 60 and < 200; }
        // drawn and still held: Enter takes the screen
        {
            var (o, took, _) = StripedCapture();
            o.Marks.Current = Tool.Blur;
            o.LeftDown(new POINT(200, 300)); o.Moved(new POINT(400, 400), false);
            o.Editor.Key(0x20, false, false, false); o.Settle(); Ui.Drain();
            True(took.Count == 1 && Hidden(took[0].Shot, 300, 350), "drawn, the button still down: what's under it is hidden in the picture");
        }
        // dragged elsewhere and still held
        {
            var (o, took, _) = StripedCapture();
            o.Marks.Current = Tool.Blur;
            o.LeftDown(new POINT(200, 300)); o.Moved(new POINT(400, 400), false); o.LeftUp(new POINT(400, 400));
            o.LeftDown(new POINT(300, 350)); o.Moved(new POINT(300, 450), false);
            o.Editor.Key(0x20, false, false, false); o.Settle(); Ui.Drain();
            True(took.Count == 1 && Hidden(took[0].Shot, 300, 480), "moved: hidden where it was moved to");
        }
        // a right-click ends the drag
        {
            var (o, _, _) = StripedCapture();
            o.Marks.Current = Tool.Blur;
            o.LeftDown(new POINT(200, 300)); o.Moved(new POINT(400, 400), false); o.LeftUp(new POINT(400, 400));
            o.LeftDown(new POINT(300, 350)); o.Moved(new POINT(300, 450), false);
            o.RightDown(new POINT(300, 450));
            True(Hidden(o.View, 300, 480), "after a right-click it's there again, not gone until the next change");
            o.LeftUp(new POINT(300, 450));
            Eq(1, o.Marks.Marks.Count, "still one");
        }
        // on to another mode with it held, and back
        {
            var (o, _, _) = StripedCapture();
            o.Marks.Current = Tool.Blur;
            o.LeftDown(new POINT(200, 300)); o.Moved(new POINT(400, 400), false);
            o.SetMode(CaptureOverlay.Kind.Color);
            True(o.Marks.Drawing == null && Hidden(o.View, 300, 350), "another mode: it's let go");
        }
        // undo with it held takes that one back, not the one before it
        {
            var (o, _, desk) = StripedCapture();
            o.Marks.Current = Tool.Blur;
            o.LeftDown(new POINT(20, 300)); o.Moved(new POINT(120, 400), false); o.LeftUp(new POINT(120, 400));
            o.LeftDown(new POINT(200, 300)); o.Moved(new POINT(400, 400), false);
            o.UndoRedo(false);
            True(Hidden(o.View, 70, 350) && o.View.At(300, 350) == desk.At(300, 350), "the held one is taken back, the first stays");
        }
    }

    [Scenario("capture: Enter while an area is still being drawn takes that area, not the window under the pointer")]
    public static void EnterTakesTheAreaBeingDrawn()
    {
        var ed = new RegionEditor(new RECT(0, 0, 800, 600), new[] { new RECT(0, 0, 800, 600) }, _ => new RECT(50, 50, 700, 500));
        ed.Down(new POINT(100, 100)); ed.MoveTo(new POINT(299, 199));
        ed.Key(0x0D, false, false, false);
        Eq("100,100,200,100", $"{ed.Captured.Left},{ed.Captured.Top},{ed.Captured.Width},{ed.Captured.Height}", "what was drawn");
        // Ctrl+C while drawing: that area as well, not every screen
        var (o, took, _) = StripedCapture();
        o.LeftDown(new POINT(100, 300)); o.Moved(new POINT(299, 399), false);
        o.Take(); o.Settle(); Ui.Drain();
        Eq("200x100", took.Count == 1 ? $"{took[0].Shot.W}x{took[0].Shot.H}" : "none", "copied: the area drawn so far");
    }

    [Scenario("capture: right-clicking a text that's being changed removes it, and undo brings it back as it was")]
    public static void DroppedTextComesBack()
    {
        var a = new Annotations { Current = Tool.Text };
        a.Down(new Vector2(100, 100)); foreach (char ch in "Total") a.Char(ch, false); a.CommitText();
        var t = a.Marks[0];
        a.EditText(t); a.Char('s', false);
        a.DropText();
        True(a.Marks.Count == 0 && a.Typing == null, "removed");
        a.Undo();
        Eq("Total", a.Marks.SingleOrDefault()?.Text, "back, with its words from before");
        // one just begun leaves nothing behind, not even a step to undo
        var b = new Annotations { Current = Tool.Text };
        b.Down(new Vector2(100, 100)); b.Char('x', false); b.DropText();
        True(b.Marks.Count == 0 && !b.CanUndo, "a new one is simply gone");
    }

    [Scenario("capture: softening a patch the size of a 4K screen gives the same picture whether the work is shared or not, and quickly")]
    public static void SoftenBigPatch()
    {
        // the same stripes in a small patch and in the corner of a big one: far from the edges they blur the same
        static byte[] Stripes(int w, int h) { var px = new byte[w * h * 4]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { byte v = (byte)(x / 5 % 2 * 200 + y / 7 % 2 * 50); int i = (y * w + x) * 4; px[i] = px[i + 1] = px[i + 2] = v; px[i + 3] = 255; } return px; }
        var small = Stripes(200, 200); Annotations.Soften(small, 200, 200, 0, 0, new RECT(0, 0, 200, 200), 9);
        var big = Stripes(3840, 2160);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Annotations.Soften(big, 3840, 2160, 0, 0, new RECT(0, 0, 3840, 2160), 9);
        Console.WriteLine($"    a whole 4K screen: {sw.ElapsedMilliseconds} ms");
        for (int y = 0; y < 150; y += 7) for (int x = 0; x < 150; x += 7)
            True(Math.Abs(small[(y * 200 + x) * 4] - big[(y * 3840 + x) * 4]) <= 1, $"the same at {x},{y}");
    }

    [Scenario("focus sessions: one that ends while Isola is closed still counts toward the long break")]
    public static void FocusEndsWhileClosed()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-focus-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file = Path.Combine(dir, "timer.json");
            var clock = new FakeClock(); var wall = new DateTime(2026, 12, 7, 9, 0, 0);
            var tm = new CountdownTimer(clock) { File = file, Wall = () => wall };
            tm.SetFocusLengths(25 * 60, 5 * 60); tm.StartFocus();
            wall = wall.AddHours(1);
            var back = new CountdownTimer(clock) { File = file, Wall = () => wall };
            back.Load();
            Eq("False/focus/1", $"{back.Running}/{back.Phase}/{back.Round}", "it ran out, and it's one done");
            var again = new CountdownTimer(clock) { File = file, Wall = () => wall };
            again.Load();
            Eq(1, again.Round, "counted once, however often Isola starts after that");
            // the notice then: a break to start when it suits, keeping the count, not a plain timer to run "Again"
            int gone = 0;
            var al = App.App.FocusFollowUp(back, () => gone++, whileClosed: true);
            Eq("1 focus session done", al.Title, "it says what was done"); False(back.Running, "nothing starts by itself");
            al.Actions.First(a => a.Label == "Take a break").Run();
            Eq("True/break/1/1", $"{back.Running}/{back.Phase}/{back.Round}/{gone}", "the break, and still one done");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("clipboard and shelf: a copied text of several megabytes costs no more to show than a short one, and is searched whole")]
    public static void HugeClipIsCheap()
    {
        string huge = "First words\r\n\tthen " + string.Concat(Enumerable.Repeat("lorem ipsum dolor\r\n", 400_000)) + "the Café at the end";
        var clip = new ClipItem { Id = "big", Text = huge };
        True(clip.Line.StartsWith("First words") && clip.Line.Length < 1000 && !clip.Line.Contains('\n'), "its row has the start, on one line");
        True(ReferenceEquals(clip.Line, clip.Line) && ReferenceEquals(clip.Folded, clip.Folded), "worked out once");
        True(clip.Folded.Contains("CAFE AT THE END"), "and all of it is searched");

        var shelf = new ShelfItem { Kind = "text", Text = "\r\n\r\n" + huge };
        Eq(81, shelf.Name.Length, "the shelf's name for it: 80 letters and an ellipsis, as ever");
        True(shelf.Name.StartsWith("First words  \tthen lorem ipsum dolor  lorem") && shelf.Name.EndsWith("…"), "from its first word");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 200; i++) _ = shelf.Name;
        True(sw.ElapsedMilliseconds < 200, $"200 frames of it: {sw.ElapsedMilliseconds} ms");
        Eq("short", new ShelfItem { Kind = "text", Text = " short\n" }.Name, "a short one");
    }

    [Scenario("lists: with rows taken away while scrolled to the end, what's left is in view and not an empty list, on Notes and the shelf")]
    public static void ListsStayInViewWhenTheyShrink()
    {
        var (isl, _, clock) = NewIsland();
        string dir = Path.Combine(Path.GetTempPath(), "isola-shrink-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            isl.Svc.Notes = new NotesStore(Path.Combine(dir, "notes.json"));
            isl.Svc.Shelf = new ShelfStore(Path.Combine(dir, "shelf.json"));
            for (int i = 0; i < 40; i++) { isl.Svc.Notes.Add("note " + i); isl.Svc.Shelf.AddText("text number " + i); }
            using var off = new Offscreen(1000, 700);
            void Steps(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(cv => isl.Render(cv)); } }
            void Check(string tab, string zone, Action shrink, int left)
            {
                isl.Expand(isl.P.Dashboard.TabIndex(tab)); isl.MouseMove(isl.Shape.CX, 200); Steps(1);
                var z = isl.Ux.LiveForTest.First(q => q.Id == tab + ":scroll");
                for (int k = 0; k < 60; k++) z.Wheel(-120, false);
                Steps(1.5);
                shrink(); Steps(1.5);
                int seen = isl.Ux.LiveForTest.Count(q => q.Id.StartsWith(zone) && q.Id.Count(ch => ch == ':') == 1);
                Eq(left, seen, $"{tab}: what's left is there to see");
            }
            Check("notes", "note:", () => { foreach (var n in isl.Svc.Notes.Items.Skip(3).ToList()) isl.Svc.Notes.Remove(n); }, 3);
            Check("shelf", "shelf:text", () => isl.Svc.Shelf.Remove(isl.Svc.Shelf.Items.Skip(3).ToList()), 3);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("text: cut short or clicked beside an emoji, it's never half of one")]
    public static void EmojiStaysWhole()
    {
        string s = new string('a', 159) + "\U0001F600 and more words after it";
        var al = Alerts.Notification("1", "Chat", s, s, null, 5);
        False(al.Title.Any(char.IsSurrogate), "the title ends before the one that doesn't fit");
        True(new ShelfItem { Kind = "text", Text = new string('b', 79) + "\U0001F600 tail" }.Name.EndsWith("b…"), "a note's name too");

        using var off = new Offscreen(400, 60);
        var tb = new Isola.Island.TextBox(); tb.Set("hi \U0001F600");
        off.Draw(c => tb.Draw(c, new Box(10, 10, 300, 30), 14, true, 1, Col.White));
        int at = tb.IndexAt(300, 25);
        Eq(5, at, "a click past the end lands after it, not inside it");
    }

    [Scenario("names: an artist whose own name has a comma keeps all of it; a notification's picture is never read from another computer")]
    public static void CommaArtistsAndFarPictures()
    {
        Eq("Tyler, The Creator", MediaInfo.MainArtist("Tyler, The Creator, Kali Uchis"), "one name with a comma, without the guest");
        Eq("Earth, Wind & Fire", MediaInfo.MainArtist("Earth, Wind & Fire"), "a band");
        Eq("mgk", MediaInfo.MainArtist("mgk, Avril Lavigne"), "others as before");
        string f = Path.Combine(Path.GetTempPath(), "isola-far-" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(f, new byte[] { 1, 2, 3 });
        try
        {
            Eq(3, ToastActions.LogoBytes(new ToastInfo { Logo = new Uri(f).AbsoluteUri }, null)?.Length ?? 0, "one on this disk is read");
            foreach (var src in new[] { @"\\server\share\a.png", "file://server/share/a.png", "//server/share/a.png", "https://example.com/a.png" })
                Eq(null, ToastActions.LogoPath(new ToastInfo { Logo = src }, null), "one elsewhere isn't");
        }
        finally { File.Delete(f); }
    }

    [Scenario("notices: with others waiting, a one-time code comes first and stays long enough to read, and Code copied answers the press at once")]
    public static void CodesAndAnswersGoFirst()
    {
        var (isl, _, clock) = NewIsland();
        for (int i = 0; i < 4; i++) isl.Alert(Alerts.Notification("n" + i, "Chat", "Message " + i, "hello", null, 10));
        Ui.Drain();
        Eq("Message 0", isl.CurrentAlert?.Title, "the first shows");
        string copied = null;
        isl.Alert(Alerts.OfferCode(Alerts.Text("c", "Bank", "Your code is 482913", 10), "482913", true, code => { copied = code; isl.Alert(Alerts.Copied()); }));
        clock.Advance(4, isl); Ui.Drain();
        Eq("Bank", isl.CurrentAlert?.Title, "the code is next, ahead of what came before it");
        clock.Advance(6, isl);
        Eq("Bank", isl.CurrentAlert?.Title, "still there after six seconds, with others waiting");
        isl.CurrentAlert.Actions[0].Run(); isl.EndTransient("action");
        clock.Advance(0.6, isl); Ui.Drain();
        Eq("482913/Code copied", $"{copied}/{isl.CurrentAlert?.Title}", "copied, and said at once");
        clock.Advance(3, isl);
        True(isl.CurrentAlert?.Title.StartsWith("Message") == true, "then the others go on");
    }

    [Scenario("capture with a finger: the area and the stroke start where it's put down, a double tap takes the area, a tap beside a button presses it, and a color is picked when it lifts")]
    public static void CaptureByFinger()
    {
        POINT P(int x, int y) => new(x, y);
        var (o, took, _) = StripedCapture();
        double t = 10;
        void Put(int x, int y, bool pen = false) => o.Contact(CaptureOverlay.Touch.Down, 5, P(x, y), pen, false, t += 1);
        void Go(int x, int y) => o.Contact(CaptureOverlay.Touch.Move, 5, P(x, y), false, false, t += 0.05);
        void Lift(int x, int y) => o.Contact(CaptureOverlay.Touch.Up, 5, P(x, y), false, false, t += 0.05);
        Put(200, 200); Go(230, 225); Go(500, 400);
        o.Contact(CaptureOverlay.Touch.Down, 6, P(700, 100), false, false, t); o.Contact(CaptureOverlay.Touch.Up, 6, P(700, 100), false, false, t);
        Lift(500, 400);
        var r = o.Editor.Region;
        True(r is { } a && a.Left == 200 && a.Top == 200 && a.Right >= 500, $"from where it was put down, a second finger ignored ({r?.Left},{r?.Top} {r?.Right},{r?.Bottom})");
        // the corner, from a fingertip away
        Put(512, 411); Go(560, 440); Lift(560, 440);
        True(o.Editor.Region is { } b && b.Left == 200 && b.Right is > 540 and < 565, $"its corner is easy to catch ({o.Editor.Region?.Right})");
        // a stroke, whole
        o.Marks.Current = Tool.Pen;
        Put(300, 300, true); Go(306, 303); Go(360, 340); Lift(360, 340);
        Near(300, o.Marks.Marks[^1].Points[0].X, 1, "the stroke starts where the pen touched");
        o.UndoRedo(false);
        o.Marks.Current = Tool.Region; o.Marks.Selected = null;
        // two taps
        o.Contact(CaptureOverlay.Touch.Down, 5, P(300, 300), false, false, 50); o.Contact(CaptureOverlay.Touch.Up, 5, P(300, 300), false, false, 50.05);
        o.Contact(CaptureOverlay.Touch.Down, 5, P(310, 306), false, false, 50.2);
        Eq(0, took.Count, "still under the finger: nothing's handed over yet");
        o.Contact(CaptureOverlay.Touch.Up, 5, P(310, 306), false, false, 50.25); Ui.Drain();
        Eq(1, took.Count, "a double tap takes the area, once it lifts");
        // a color: aimed, then taken
        (o, took, _) = StripedCapture();
        o.SetMode(CaptureOverlay.Kind.Color);
        Put(300, 300); Eq(0, took.Count, "a color isn't taken from under the fingertip");
        Go(301, 300); Lift(301, 300); Ui.Drain();
        Eq((byte)0, took.Single().Color.r, "it's the one it lifted on");
        // beside a button
        (o, took, _) = StripedCapture();
        using (var off = new Offscreen(800, 600)) { off.Ctx.BeginDraw(); o.Render(off.Ctx); off.Ctx.EndDraw(); }
        var x = o.ButtonRect("close").Value;
        Put(x.Right + 5, x.Top + 4); Lift(x.Right + 5, x.Top + 4); Ui.Drain();
        True(took.Count == 1 && took[0] == null, "a tap beside Cancel cancels");
    }

    [Scenario("capture: Undo clicked twice fast undoes twice, and the second of two quick strokes isn't lost")]
    public static void QuickClicksCount()
    {
        var (o, took, _) = StripedCapture();
        o.Marks.Current = Tool.Pen;
        for (int i = 0; i < 3; i++) { o.LeftDown(new POINT(100 + i * 100, 300)); o.Moved(new POINT(140 + i * 100, 340), false); o.LeftUp(new POINT(140 + i * 100, 340)); }
        o.DoubleClicked(new POINT(420, 420)); o.Moved(new POINT(470, 450), false); o.LeftUp(new POINT(470, 450));
        Eq(4, o.Marks.Marks.Count, "a stroke that came as a double-click");
        using (var off = new Offscreen(800, 600)) { off.Ctx.BeginDraw(); o.Render(off.Ctx); off.Ctx.EndDraw(); }
        var u = o.ButtonRect("undo").Value;
        var p = new POINT((u.Left + u.Right) / 2, (u.Top + u.Bottom) / 2);
        o.LeftDown(p); o.LeftUp(p); o.DoubleClicked(p); o.LeftUp(p);
        Eq(2, o.Marks.Marks.Count, "two quick clicks: two undone");
        Eq(0, took.Count, "and nothing captured");
    }

    [Scenario("a click on the notification of an app Windows has no entry for opens nothing, not an error box; a listed one opens")]
    public static void UnlistedAppOpensNothing()
    {
        var was = Isola.Services.Shell.Opener;
        var opened = new System.Collections.Concurrent.ConcurrentQueue<string>();
        try
        {
            Isola.Services.Shell.Opener = (file, _, _, _, _) => { opened.Enqueue(file); return true; };
            Isola.Services.Shell.OpenApp("isola.tests.nobody");
            Isola.Services.Shell.OpenApp("Microsoft.Windows.Explorer");
            Until(() => !opened.IsEmpty, "File Explorer opens");
            Thread.Sleep(300);
            Eq(@"shell:AppsFolder\Microsoft.Windows.Explorer", string.Join("|", opened), "and only it");
        }
        finally { Isola.Services.Shell.Opener = was; }
    }

    [Scenario("what went wrong on the way to a service is said in plain words, and weather that failed is asked for again soon, not in five minutes")]
    public static void OfflineInWords()
    {
        string Say(Exception e) => NetError.InWords(e, "GitHub");
        Eq("Couldn't reach GitHub. Check your connection", Say(new HttpRequestException("No such host is known. (api.github.com:443)", new System.Net.Sockets.SocketException(11001))), "no name");
        Eq("GitHub refused the connection. Is it running?", Say(new System.Net.Sockets.SocketException(10061)), "refused");
        Eq("GitHub had a problem (503)", Say(new HttpRequestException("x", null, System.Net.HttpStatusCode.ServiceUnavailable)), "its own trouble");
        Eq("GitHub took too long to answer", Say(new TaskCanceledException("x")), "too slow");
        Eq("Couldn't reach GitHub. Check your connection", Say(new HttpRequestException("The SSL connection could not be established", new IOException("eof"))), "cut off");
        Eq("GitHub sent something Isola couldn't read", Say(new System.Text.Json.JsonException("x")), "nonsense");
        int fails = 0;
        Eq("15 30 60 120 240 300 300", string.Join(" ", Enumerable.Range(0, 7).Select(_ => WeatherService.NextIn(false, true, ref fails))), "tries again");
        Eq("1200 0", $"{WeatherService.NextIn(true, false, ref fails)} {fails}", "a reading: the usual pace, and counting from the start");
    }

    [Scenario("a clear sky after dark is Clear, not Sunny beside a moon")]
    public static void ClearAtNight()
    {
        Eq("Clear moon", $"{WeatherService.WmoText(0, true)} {WeatherService.Icon("sunny", true)}", "at night");
        Eq("Sunny sun", $"{WeatherService.WmoText(0)} {WeatherService.Icon("sunny", false)}", "by day");
        var f = WeatherService.FromHaForecast(System.Text.Json.Nodes.JsonNode.Parse("[{\"datetime\":\"2026-12-22T02:00:00\",\"condition\":\"sunny\",\"temperature\":5}]") as System.Text.Json.Nodes.JsonArray,
            false, WeatherService.NightFrom(new DateTime(2026, 12, 22, 8, 0, 0), new DateTime(2026, 12, 22, 16, 0, 0)), true, new DateTime(2026, 12, 22, 1, 30, 0));
        Eq("Clear", string.Join(",", f.Select(x => x.Condition)), "in the hours ahead too");
    }

    [Scenario("a list that can't be written is kept and tried again, and a picture that couldn't be saved says so")]
    public static void FailedSavesAreKept()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-later-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(dir);
        int was = LaterFile.RetryAfter;
        try
        {
            string f = Path.Combine(dir, "notes.json");
            LaterFile.Write(f, "one"); LaterFile.Flush();
            LaterFile.RetryAfter = 100;
            using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                LaterFile.Write(f, "two");
                Thread.Sleep(400);   // it has failed by now, and been tried again
                Eq("two", LaterFile.Read(f), "still what was last saved");
            }
            Until(() => Isola.Shared.Vault.ReadText(f) == "two", "written once it can be");
            True(!File.Exists(f + ".tmp"), "nothing left beside it");
            LaterFile.RetryAfter = 60000;
            using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None)) { LaterFile.Write(f, "three"); Thread.Sleep(300); }
            True(LaterFile.Flush(), "closing"); Eq("three", Isola.Shared.Vault.ReadText(f), "closing tries once more");

            // the folder's name is taken by a file: nothing can be written in it
            string taken = Path.Combine(dir, "Captures"); File.WriteAllText(taken, "x");
            Eq(null, Isola.App.App.SaveScreenshot(new byte[] { 1 }, out string why, taken), "not saved");
            Eq("Not saved: " + why, Alerts.Screenshot(10, 10, true, null, null, null, why).Subtitle, "and it says so");
            Eq("the disk is full", WholeFile.InWords(new IOException("x", unchecked((int)0x80070070))), "in words");
            string told = null;
            File.WriteAllText(Path.Combine(dir, "shelf"), "x");
            var shelf = new ShelfStore(Path.Combine(dir, "shelf.json")) { Failed = w => told = w };
            True(!shelf.AddImage(new byte[] { 1 }) && told != null && shelf.Items.Count == 0, "the shelf too: " + told);
        }
        finally { LaterFile.RetryAfter = was; try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("a data folder that can't be made is replaced by a temporary one, not a crash at the start")]
    public static void DataFolderThatCantBe()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-home-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(dir);
        try
        {
            Eq(Path.Combine(dir, "a"), Paths.Usable(Path.Combine(dir, "a")), "one that can be made");
            File.WriteAllText(Path.Combine(dir, "b"), "x");
            string f = Paths.Usable(Path.Combine(dir, "b", "Isola"));
            True(Directory.Exists(f) && f.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase), f);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("very long text is kept on the shelf as a text file, not inside the list")]
    public static void LongTextIsAFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-long-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(dir);
        try
        {
            var shelf = new ShelfStore(Path.Combine(dir, "shelf.json"));
            shelf.AddText("a short one");
            Eq("text", shelf.Latest.Kind, "short text stays text");
            string log = string.Concat(Enumerable.Repeat("a line of a log\n", 20000));
            shelf.AddText(log);
            Eq("file", shelf.Latest.Kind, "long text");
            True(shelf.Latest.Path.EndsWith(".txt") && File.ReadAllText(shelf.Latest.Path) == log.Trim(), "all of it is in the file");
            string f = shelf.Latest.Path;
            shelf.Remove(shelf.Latest); shelf.AddText("another");
            LaterFile.Flush();
            True(new FileInfo(Path.Combine(dir, "shelf.json")).Length < 5000, "and the list stays small");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("setup finds what runs from a folder by its path, and says what to do when the island can't be closed")]
    public static void SetupSeesWhatRuns()
    {
        string me = Environment.ProcessPath, name = Path.GetFileNameWithoutExtension(me);
        True(IsolaSetup.Maintenance.RunningFrom(name, Path.GetDirectoryName(me)).Contains(Environment.ProcessId), "this very program, from its folder");
        Eq(0, IsolaSetup.Maintenance.RunningFrom(name, Path.Combine(Path.GetDirectoryName(me), "other")).Count, "not from another");
        Eq(IsolaSetup.Maintenance.StillRunningText, SetupWizard.SetupSaid(IsolaSetup.Maintenance.StillRunning), "the wizard says the same");
        Eq(null, SetupWizard.SetupSaid(1), "and other failures point at the log");
    }

    [Scenario("started as administrator, Isola hands over to a plain copy of itself, and stays where there's nothing plain to hand to")]
    public static void NeverAsAdministrator()
    {
        var (raised, plain, start) = (Isola.Shared.AsYourself.Raised, Isola.Shared.AsYourself.ShellIsPlain, Isola.Shared.AsYourself.Start);
        try
        {
            string started = null; bool admin = false, shell = true, works = true;
            Isola.Shared.AsYourself.Raised = () => admin; Isola.Shared.AsYourself.ShellIsPlain = () => shell;
            Isola.Shared.AsYourself.Start = (f, a) => { started = f + " " + a; return works; };
            bool Hand() { started = null; return Isola.Shared.AsYourself.Handed("C:/Isola.exe", new[] { "--updated", "C:/My files/a.txt" }, _ => { }); }

            True(!Hand() && started == null, "a normal start stays as it is");
            admin = true;
            True(Hand(), "as administrator: handed over");
            Eq("C:/Isola.exe --updated \"C:/My files/a.txt\"", started, "with what it was started with");
            shell = false;
            True(!Hand() && started == null, "everything runs as administrator (UAC off): it stays, or it would start itself forever");
            shell = true; works = false;
            True(!Hand(), "Explorer wouldn't: it stays");
            Isola.Shared.AsYourself.Raised = () => throw new InvalidOperationException("x");
            True(!Hand(), "and nothing here keeps it from starting");
        }
        finally { (Isola.Shared.AsYourself.Raised, Isola.Shared.AsYourself.ShellIsPlain, Isola.Shared.AsYourself.Start) = (raised, plain, start); }
    }

    [Scenario("the island's own sound stream: a new sound fades out the old one, a stop never clicks, a loop runs on without a gap, a quiet volume keeps its detail, and a new output is given time to wake")]
    public static void SoundStreamMix()
    {
        const int R = Sounds.Rate;
        static short[] Hold(int frames, short v) { var p = new short[frames * 2]; Array.Fill(p, v); return p; }
        static float Step(float[] o) { float m = 0; for (int i = 2; i < o.Length; i += 2) m = Math.Max(m, Math.Abs(o[i] - o[i - 2])); return m; }

        // replaced: the old one is still there a moment later, going down, and gone in under a tenth of a second
        var m = new SoundOut.Mixer();
        m.Play(Hold(R, 16384), 1, 0, false);
        var a = new float[960]; m.Fill(a);
        Near(0.5, a[500], 0.001, "a sound plays at its level");
        m.Play(Hold(R, 0), 1, 0, false);
        var b = new float[R / 5 * 2]; m.Fill(b);
        True(b[R / 50 * 2] > 0.3 && b[R / 20 * 2] is > 0.05f and < 0.45f, "the sound it replaces is on its way down, not cut");
        Eq(0f, b[R / 10 * 2], "and gone within 100 ms");
        True(Step(b) < 0.001, $"with no step on the way (largest {Step(b):0.0000})");

        // stopped
        m = new SoundOut.Mixer(); m.Play(Hold(R, 16384), 1, 0, true); m.Fill(new float[960]); m.Stop();
        var c = new float[R / 25 * 2]; m.Fill(c);
        True(Step(c) < 0.005 && c[^2] == 0, $"a ringtone stopped fades out without a click (largest step {Step(c):0.0000})");
        True(!m.Busy, "and is let go of");
        m = new SoundOut.Mixer(); m.Play(Hold(R, 16384), 1, 100, false); m.Stop(); m.Fill(c);
        True(c.All(v => v == 0), "stopped before it was heard: nothing is");

        // a loop's rounds follow on, whatever sizes the device asks for
        var ramp = new short[1000 * 2]; for (int i = 0; i < 1000; i++) ramp[i * 2] = ramp[i * 2 + 1] = (short)(i * 32);
        m = new SoundOut.Mixer(); m.Play(ramp, 1, 0, true);
        var all = new List<float>(); foreach (int n in new[] { 480, 7, 1333, 480, 1200 }) { var o = new float[n * 2]; m.Fill(o); all.AddRange(o); }
        for (int i = 0; i < all.Count / 2; i++) if (Math.Abs(all[i * 2] - i % 1000 * 32 / 32768f) > 1e-5) { True(false, $"the loop is off at frame {i}"); break; }

        // a tone 60 dB down, at a tenth of the volume: 16-bit samples would have three steps left of it
        var soft = new short[4800 * 2]; for (int i = 0; i < 4800; i++) soft[i * 2] = soft[i * 2 + 1] = (short)Math.Round(33 * Math.Sin(i * 0.05));
        m = new SoundOut.Mixer(); m.Play(soft, 0.1f, 0, false);
        var q = new float[4800 * 2]; m.Fill(q);
        True(q.Distinct().Count() > 40, $"a tail played quietly keeps its shape ({q.Distinct().Count()} levels)");

        // moved to headphones mid-ring: silence while they wake, then on from where it was
        m = new SoundOut.Mixer(); m.Play(ramp, 1, 0, true); m.Fill(new float[300 * 2]); m.Wait(500);
        var w = new float[600 * 2]; m.Fill(w);
        True(w.Take(1000).All(v => v == 0), "silent while the new output wakes");
        Near(300 * 32 / 32768.0, w[1000], 0.0001, "then it goes on from where it was");
    }

    [Scenario("Next in a browser's player: the song asked for shows at once instead of being held back as an ad; an ad after it, or with nothing asked for, still is")]
    public static void NextIsNoAd()
    {
        var ads = new AdBreaks();
        MediaInfo Shown(string t, double at) => new() { SessionId = "Edge", Title = t, Artist = "The Lanterns", Playing = true, Duration = 210, Position = 60, PositionStamp = at, Rate = 1 };
        Eq(AdBreaks.Verdict.Apply, ads.Props("Edge", new MediaInfo { SessionId = "Edge" }, "First Light", "The Lanterns", true, 0), "a song starts");
        ads.Asked("Edge", 60);
        Eq(AdBreaks.Verdict.Apply, ads.Props("Edge", Shown("First Light", 60), "Second Wind", "The Lanterns", true, 60.4), "Next: the next song shows");
        Eq(AdBreaks.Verdict.Hold, ads.Props("Edge", Shown("Second Wind", 62), "Fresh Every Morning", "Corner Bakery", true, 63), "an ad seconds after it is still held");
        ads.Asked("Edge", 65);
        Eq(AdBreaks.Verdict.Back, ads.Props("Edge", Shown("Second Wind", 62), "Third Rail", "The Lanterns", true, 65.5), "Next during an ad: what comes is shown");
        True(!ads.Holding("Edge"), "and nothing is held any more");
        Eq(AdBreaks.Verdict.Hold, ads.Props("Edge", Shown("Third Rail", 125), "Sky Racers Trailer", "Game Studio", true, 126), "nothing asked for, partway through: held, as before");
        // each song a session of its own
        ads = new AdBreaks();
        ads.Props("Edge", new MediaInfo { SessionId = "Edge" }, "First Light", "The Lanterns", true, 0);
        ads.Asked("Edge", 60);
        True(!ads.KeepGone("Edge", Shown("First Light", 60), true, 60.3), "its session closing after Next isn't an ad cutting in");
    }

    [Scenario("every note of the Harp ringtone is in tune, and the island's tones lose nothing on one speaker")]
    public static void SoundsInTuneOnOneSpeaker()
    {
        const int R = Sounds.Rate;
        // how strong one frequency is in a stretch of sound
        static double At(double[] x, int from, int n, double hz)
        {
            double re = 0, im = 0;
            for (int i = 0; i < n; i++) { double w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / n), a = 2 * Math.PI * hz * i / R; re += w * x[from + i] * Math.Cos(a); im += w * x[from + i] * Math.Sin(a); }
            return re * re + im * im;
        }
        var (l, r) = Sounds.Decode(Sounds.Render(Sounds.Call, 1, "harp"));
        var mono = l.Zip(r, (a, b) => (a + b) / 2).ToArray();
        int[] notes = { 3, 7, 10, 14, 17, 19, 22, 26 };   // C5 E5 G5 B5 D6 E6 G6 B6, semitones from A4
        for (int k = 0; k < notes.Length; k++)
        {
            double f = 440 * Math.Pow(2, notes[k] / 12.0), best = 0; int cents = 999;
            for (int c = -60; c <= 60; c += 2) { double p = At(mono, (int)((k * 0.075 + 0.02) * R), R / 2, f * Math.Pow(2, c / 1200.0)); if (p > best) { best = p; cents = c; } }
            True(Math.Abs(cents) <= 6, $"harp note {k + 1} ({f:0} Hz) is {cents} cents off");
        }

        foreach (var (kind, id) in new[] { (Sounds.Notification, "bloom"), (Sounds.Notification, "bubble"), (Sounds.Notification, "duo"), (Sounds.Call, "classic-warm"), (Sounds.Timer, "sweep-triple"), (Sounds.Connect, "bubble"), (Sounds.Low, "sink"), (Sounds.Notice, "drop") })
        {
            var (a, b) = Sounds.Decode(Sounds.Render(kind, 1, id));
            double aa = 0, bb = 0, mm = 0;
            for (int i = 0; i < a.Length; i++) { aa += a[i] * a[i]; bb += b[i] * b[i]; double m = (a[i] + b[i]) / 2; mm += m * m; }
            double onOne = 10 * Math.Log10(mm / ((aa + bb) / 2));
            True(onOne > -1.2, $"{kind}/{id}: on one speaker it loses {-onOne:0.0} dB");
        }
    }

    [Scenario("taking a notification off Windows' screen never holds up the island, however long Windows takes over it")]
    public static void TakingOneOffDoesntWait()
    {
        var feed = new NotificationFeed(new FakeClock());
        using var go = new ManualResetEventSlim(); using var done = new ManualResetEventSlim();
        uint taken = 0;
        feed.TakeAway = id => { go.Wait(5000); taken = id; done.Set(); };
        var t = System.Diagnostics.Stopwatch.StartNew();
        feed.Remove(41);
        True(t.ElapsedMilliseconds < 500 && taken == 0, "it returned while Windows was still busy");
        go.Set();
        True(done.Wait(5000) && taken == 41, "and the notification is taken off all the same");
        done.Reset(); feed.TakeAway = _ => { done.Set(); throw new InvalidOperationException("gone already"); };
        feed.Remove(42);
        True(done.Wait(5000), "one that's gone already is no trouble");
    }

    [Scenario("a new notification is read by itself: the ones already there aren't read again, and nothing is asked when nothing changed")]
    public static void OnlyTheNewOneIsRead()
    {
        var clock = new FakeClock();
        var feed = new NotificationFeed(clock);
        var store = new HashSet<uint> { 1, 2 };
        var asked = new List<uint>(); int whole = 0; bool ready = true;
        feed.StoreIds = () => store == null ? null : new(store);
        feed.ReadOne = id => { asked.Add(id); return Task.FromResult(ready ? new NotificationItem { Id = id, App = "Mail" } : null); };
        feed.ReadAll = _ => { whole++; return Task.FromResult(new List<NotificationItem> { new() { Id = 1 }, new() { Id = 2 } }); };
        List<NotificationItem> Look(bool all = false, params uint[] known) => feed.Look(known.ToDictionary(i => i, i => new NotificationItem { Id = i }), all).Result;

        Eq(2, Look(true).Count, "the first time, the whole list");
        True(feed.Trusted, "the store agrees with it");
        True(Look(false, 1, 2) == null && whole == 1 && asked.Count == 0, "nothing changed: Windows is asked nothing");
        store.Add(3);
        Eq("1,2,3", string.Join(",", Look(false, 1, 2).Select(i => i.Id)), "a new one joins them");
        True(whole == 1 && asked.SequenceEqual(new uint[] { 3 }), "and only it was asked for");
        store.Remove(1); asked.Clear();
        True(string.Join(",", Look(false, 1, 2, 3).Select(i => i.Id)) == "2,3" && asked.Count == 0, "one taken away goes, and nothing is asked for that");

        // in the store a moment before Windows hands it over
        store.Add(4); ready = false;
        True(Look(false, 2, 3).All(i => i.Id != 4), "not there yet");
        Near(feed.NextLook(false), 0.2, 0.001, "looked at again right away");
        ready = true;
        True(Look(false, 2, 3).Any(i => i.Id == 4), "then it comes");
        ready = false; store.Add(5); asked.Clear();
        for (int i = 0; i < 6; i++) { Look(false, 2, 3, 4); feed.NextLook(false); }
        Eq(3, asked.Count, "one Windows never hands over isn't asked for over and over");
        Near(feed.NextLook(false), 1.5, 0.001, "and the looks go back to their usual pace");

        // a store that can't be read, or that doesn't know what's in the list, is never relied on
        whole = 0; store = null;
        True(Look(false, 1, 2) != null && whole == 1 && !feed.Trusted, "it can't be read: the whole list, every time");
        store = new HashSet<uint> { 1 };
        Look(true); True(!feed.Trusted, "it lacks one that's in the list: not relied on either");
    }

    [Scenario("the mirror and a recording's microphone aren't announced: only other apps' use of the camera and microphone is")]
    public static void OwnCameraIsNoNews()
    {
        uint me = (uint)Environment.ProcessId;
        True(!PrivacyWatch.Live(() => new() { me }, () => new[] { new CameraUse(me, "Webcam", false) }).Any(), "Isola's own: nothing said");
        var other = PrivacyWatch.Live(() => new() { me, 4 }, () => new[] { new CameraUse(me, "Webcam", false), new CameraUse(4, "Webcam", true) }).ToList();
        Eq("microphone,camera", string.Join(",", other.Select(u => u.Device)), "another app's still is, also at the same time");
    }

    [Scenario("a pointer left lying on the island doesn't keep the notifications after the first one waiting, unseen and silent")]
    public static void PointerLeftOnTheIsland()
    {
        var (isl, host, clock) = NewIsland(new Config { Notifications = true });
        var heard = new List<string>(); isl.SoundOn = a => heard.Add(a.Title);
        Alert Note(string title) => new() { Key = "notif:" + title, Kind = "notification", Title = title, Subtitle = "Mail", Seconds = 5, Sound = Sounds.Notification };
        void Run(double s) { for (int i = 0; i < s * 20; i++) { clock.Advance(0.05, isl); if (isl.Hovering) isl.MouseMove(450, 8); } }   // Windows repeats the last move

        isl.MouseMove(450, 8); Run(20);
        isl.Alert(Note("one")); Run(3);
        isl.Alert(Note("two")); Run(12);
        Eq("one,two", string.Join(",", heard), "the pointer hasn't moved: the second gets its turn, with its sound");
        Run(20);
        Eq("two", isl.CurrentAlert?.Title, "nothing waits behind the last: it stays, for when you're back");

        // really pointed at, the first one stays for as long as it's read
        isl.Alert(Note("three")); 
        for (int i = 0; i < 100; i++) { isl.MouseMove(450 + i % 2 * 3, 8); clock.Advance(0.2, isl); }
        Eq("two", isl.CurrentAlert?.Title, "the pointer moves over it: it's being read");
        isl.MouseLeave(); clock.Advance(3, isl);
        Eq("three", isl.CurrentAlert?.Title, "left: the next one");
    }

    [Scenario("the Store's review ask: only with someone there, at least 20 days after the last one, and having no internet for it isn't a review")]
    public static void ReviewAskIsSeen()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"isola-review-{Guid.NewGuid():N}"); Directory.CreateDirectory(dir);
        try
        {
            Packaging.Override = true;
            var (isl, host, clock) = NewIsland(new Config { HoldWhileFocused = false });
            int n = 0; ReviewAsk Fresh(string name = null) => new(Path.Combine(dir, name ?? $"{n++}.json"), new Random(n));
            var first = new DateTime(2026, 11, 1, 9, 0, 0);
            var r = Fresh(); r.Due(first); var due = r.At.AddMinutes(1);
            False(r.Tick(isl, due, () => { }, there: false), "nobody at the PC: it waits, and the month isn't used up");
            isl.SetAnyFullscreen(true);
            False(r.Tick(isl, due, () => { }), "a film or a game fullscreen, held notices or not: it waits");
            isl.SetAnyFullscreen(false);
            True(r.Tick(isl, due, () => { }), "someone's back: it asks");

            // the last moment of November, then December's: never days apart, whatever the dice say
            for (int i = 0; i < 40; i++)
            {
                var x = Fresh(); x.Due(first); var asked = new DateTime(2026, 11, 30, 22, 0, 0); x.Asked(asked);
                x.Due(new DateTime(2026, 12, 1, 0, 1, 0));
                True(x.At >= asked + ReviewAsk.Apart && x.At < new DateTime(2027, 1, 1), $"December's is at least 20 days on ({x.At:u})");
            }
            // asked while the PC's clock was years ahead: it still asks once that's put right
            var ahead = Fresh(); ahead.Due(new DateTime(2031, 1, 1)); ahead.Asked(new DateTime(2031, 1, 20));
            ahead.Due(first); ahead.Due(first.AddDays(4));
            True(ahead.At < new DateTime(2026, 12, 1) && ahead.At > first, $"a wrong clock doesn't silence it for years ({ahead.At:u})");

            var off = Fresh("off.json"); off.Due(first); off.Asked(due); bool page = false;
            off.Clicked(ReviewAsk.Outcome.Offline, () => page = true);
            True(page && off.Done == "", "no internet for the form: the Store opens, and it isn't taken for a review");
            var next = Fresh("off.json"); next.Due(new DateTime(2026, 12, 1)); True(next.Due(next.At.AddSeconds(1)), "next month asks again");
        }
        finally { Packaging.Override = null; Directory.Delete(dir, true); }
    }

    [Scenario("the Store's update notice waits for a moment it can be seen in, instead of being dropped over a fullscreen game")]
    public static void StoreUpdateNoticeWaits()
    {
        var (isl, host, clock) = NewIsland(new Config { HideInFullscreen = true, AlertsOverFullscreen = false });
        var answer = (true, new Version(1, 21, 0));
        var su = new StoreUpdates(new Version(1, 20, 0), () => Task.FromResult(answer));
        string opened = null; bool Tell(bool there = true) => su.Tell(isl, there, () => opened = "store");
        False(Tell(), "nothing asked yet: nothing to tell");
        True(su.CheckAsync().Result && su.Untold, "found");
        isl.SetFullscreen(true, "game"); isl.SetAnyFullscreen(true); clock.Advance(0.5, isl);
        False(Tell(), "a fullscreen game: it waits");
        isl.SetFullscreen(false, ""); isl.SetAnyFullscreen(false); clock.Advance(1, isl);
        False(Tell(false), "nobody there: it waits");
        True(Tell(), "then it shows"); clock.Advance(0.3, isl);
        Eq("Isola 1.21 is ready", isl.CurrentAlert?.Title, "and says which version");
        isl.MouseDown(450, 30); isl.MouseUp(450, 30);
        Eq("store", opened, "a click opens Isola's Store page");
        False(su.CheckAsync().Result || Tell(), "tomorrow's check, the same version: not again");
        True(su.Available, "Settings still says so");
        answer = (false, null); _ = su.CheckAsync().Result;
        False(su.Available, "the update taken back: Settings doesn't promise it any more");
    }

    [Scenario("teleprompter: choosing from the shelf counts a script file's words once, and again when the file changes")]
    public static void ScriptWordsCountedOnce()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-words-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string f = Path.Combine(dir, "talk.md"); File.WriteAllText(f, "# Hello\n\nthree more words");
            var (isl, _, _) = NewIsland();
            var dash = new DashboardPage(isl);
            var item = new ShelfItem { Kind = "file", Path = f };
            for (int i = 0; i < 50; i++) Eq(4, dash.ScriptWords(item), "the words read out");
            Eq(1, dash.ScriptReads, "50 frames, one read");
            File.WriteAllText(f, "# Hello\n\nand now there are more words"); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddSeconds(5));
            Eq(7, dash.ScriptWords(item), "changed: counted again");
            File.Delete(f);
            Eq(0, dash.ScriptWords(item), "gone: none, and no crash");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("System tab: graphics names lose their (R) and (TM) but keep the model, and 128 cores still get their bars")]
    public static void SystemNamesAndManyCores()
    {
        Eq("Radeon", DashboardPage.ShortGpu("AMD Radeon(TM) Graphics"), "a Ryzen's built-in one");
        Eq("Iris Xe", DashboardPage.ShortGpu("Intel(R) Iris(R) Xe Graphics"), "an Intel laptop's");
        Eq("Arc A770", DashboardPage.ShortGpu("Intel(R) Arc(TM) A770 Graphics"), "an Arc");
        Eq("Radeon RX 7800", DashboardPage.ShortGpu("AMD Radeon RX 7800 XT"), "three words at most");
        foreach (int n in new[] { 1, 8, 24, 64, 128, 256 })
        {
            var (w, gap) = DashboardPage.CoreBars(250, n);
            True(w > 0.5f && gap >= 0 && n * w + (n - 1) * gap <= 250.5f, $"{n} cores: bars {w:0.0} wide, {gap:0.0} apart");
        }
        Eq(3f, DashboardPage.CoreBars(250, 16).gap, "an everyday processor's as before");
    }

    /// <summary>A data folder as the Store version has it: Isola sees it at one path, it's really at another.</summary>
    static void Redirected(Action<string, string> test)
    {
        string root = Path.Combine(Path.GetTempPath(), "isola-real-" + Guid.NewGuid().ToString("N"));
        string seen = Path.Combine(root, "Local", "Isola"), real = Path.Combine(root, "Package", "Isola");
        Directory.CreateDirectory(Path.Combine(seen, "tools")); Directory.CreateDirectory(Path.Combine(real, "tools"));
        var (was, folders) = (OutsidePackage.Real, OutsidePackage.Redirected);
        try
        {
            OutsidePackage.Redirected = new[] { Path.Combine(root, "Local") + @"\" };
            OutsidePackage.Real = p => p.StartsWith(seen, StringComparison.OrdinalIgnoreCase) ? real + p[seen.Length..] : p;
            test(seen, real);
        }
        finally { (OutsidePackage.Real, OutsidePackage.Redirected) = (was, folders); try { Directory.Delete(root, true); } catch { } }
    }

    [Scenario("the Store version: yt-dlp and FFmpeg are started, and given their files, by the paths they can really open")]
    public static void ToolsGetRealPaths() => Redirected((seen, real) =>
    {
        string exe = Path.Combine(seen, "tools", "yt-dlp.exe"); File.WriteAllText(exe, "");
        var psi = RealProcess.Info(exe, new[] { "--ffmpeg-location", Path.Combine(seen, "tools", "ffmpeg.exe"), "quickjs:" + exe, "-P", Path.Combine(seen, "download-temp", "ab12"), "-o", "%(title)s.%(ext)s", @"C:\Users\Public\clip.mp4", "https://example.com/watch?v=1" });
        Eq(Path.Combine(real, "tools", "yt-dlp.exe"), psi.FileName, "the tool itself: yt-dlp opens its own exe to unpack, and every download failed there");
        Eq(Path.Combine(real, "tools"), psi.WorkingDirectory, "and the folder it runs in");
        Eq(Path.Combine(real, "tools", "ffmpeg.exe"), psi.ArgumentList[1], "a file that isn't there yet goes by the folder it will be in");
        Eq("quickjs:" + Path.Combine(real, "tools", "yt-dlp.exe"), psi.ArgumentList[2], "a path after a name");
        Eq(Path.Combine(real, "download-temp", "ab12"), psi.ArgumentList[4], "folders still to be made");
        Eq("%(title)s.%(ext)s", psi.ArgumentList[6], "anything else as it was");
        Eq(@"C:\Users\Public\clip.mp4", psi.ArgumentList[7], "a file elsewhere too");
        Eq("https://example.com/watch?v=1", psi.ArgumentList[8], "and the link");

        string mp4 = Path.Combine(seen, "Captures", "Recording 1.mp4");
        var rec = ScreenRecorder.Info(Path.Combine(seen, "tools", "ffmpeg.exe"), ScreenRecorder.RemuxArgs(@"C:\Temp\piece.mkv", mp4));
        Eq(Path.Combine(real, "tools", "ffmpeg.exe"), rec.FileName, "the recorder's FFmpeg");
        True(rec.Arguments.Contains("\"" + Path.Combine(real, "Captures", "Recording 1.mp4") + "\"") && rec.Arguments.Contains("\"C:\\Temp\\piece.mkv\""), "it saves the recording where it is: " + rec.Arguments);
    });

    [Scenario("the Store version: files opened, copied and dragged out go by the paths other programs can open, and one dragged back isn't added twice")]
    public static void OtherProgramsGetRealPaths() => Redirected((seen, real) =>
    {
        string log = Path.Combine(seen, "isola.log"), shot = Path.Combine(seen, "tools", "shot.png"), shotReal = Path.Combine(real, "tools", "shot.png");
        foreach (var f in new[] { log, shot, shotReal }) File.WriteAllText(f, "x");
        var opener = Isola.Services.Shell.Opener; string opened = null; using var asked = new ManualResetEventSlim();
        Isola.Services.Shell.Opener = (f, _, _, _, _) => { opened = f; asked.Set(); return true; };
        try { Isola.Services.Shell.Open(log); True(asked.Wait(5000), "asked"); Eq(Path.Combine(real, "isola.log"), opened, "Notepad said it couldn't find the log"); }
        finally { Isola.Services.Shell.Opener = opener; }

        Eq(shotReal + "\0C:\\Users\\Public\\a.txt\0\0", Win32.FileList(new[] { shot, @"C:\Users\Public\a.txt" }), "copied files");
        nint data = DragOut.DataFor(new[] { shot });
        True(data != 0, "a drag's files");
        try { Eq(shotReal, string.Join("|", DropTarget.Files(data)), "what the drop gets"); } finally { System.Runtime.InteropServices.Marshal.Release(data); }

        var shelf = new ShelfStore(Path.Combine(seen, "shelf.json"));
        var passing = Isola.Services.ShelfStore.Passing; Isola.Services.ShelfStore.Passing = _ => false;
        try { shelf.Add(new[] { shot }); shelf.Add(new[] { shotReal }); Eq(1, shelf.Items.Count, "dragged out and dropped back: the same file"); }
        finally { Isola.Services.ShelfStore.Passing = passing; }
    });

    [Scenario("outside the Store's package every path stays as it is")]
    public static void PathsUnchangedOutsideThePackage()
    {
        string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Isola", "isola.log");
        Eq(f, OutsidePackage.Outside(f), "a path"); Eq($"-i \"{f}\"", OutsidePackage.OutsideIn($"-i \"{f}\""), "a command line");
        True(OutsidePackage.Outside(null) == null, "nothing"); Eq("", OutsidePackage.OutsideIn(""), "no arguments");
    }

    [Scenario("downloads: yt-dlp that can't start says so, and its own words reach the log")]
    public static void ToolThatCantStartSaysWhy()
    {
        string said = "[PYI-3236:ERROR] Could not load PyInstaller's embedded PKG archive from the executable (C:\\x\\yt-dlp.exe)";
        True(Downloads.IsStartError(said), "its starter's error, which looks like a status line");
        False(Downloads.IsStartError("[youtube] abc: Downloading webpage"), "a real status line");
        Eq("yt-dlp couldn't start. Isola's log says why.", Downloads.Explain(said), "said plainly");
    }

    [Scenario("downloads: a long title still fits under Windows' path limit in the Store version's deeper folder")]
    public static void LongTitlesFit()
    {
        const string rest = ".f137.mp4.part-Frag1000.part";
        Eq("150B", Downloads.TitleRoom(@"C:\Users\Someone\AppData\Local\Programs\Isola\data\download-temp\9cd43bffa9b1"[..60]), "room to spare: as before");
        foreach (string user in new[] { "Me", "Someone", "twenty-letters-long!" })
        {
            string work = $@"C:\Users\{user}\AppData\Local\Packages\Scriptily.IsolaNotch_wvq12cd32gztr\LocalCache\Local\Isola\download-temp\9cd43bffa9b1";
            string room = Downloads.TitleRoom(work);
            int n = int.Parse(room.TrimEnd('s', 'B')), whole = work.Length + 5 + n + rest.Length;
            True(room.EndsWith('s') && n >= 60 && whole < 260, $"{user}: {room} of the title, {whole} characters in all");
        }
    }

    [Scenario("the FPS counter's permission reaches an account with a space in its name")]
    public static void FramePermissionForNamesWithSpaces()
    {
        foreach (string account in new[] { @"PC\Sam", @"PC\Sam Example", @"AzureAD\Sam Q. Example" })
        {
            nint list = CommandLineToArgvW("Isola.exe " + FrameCounter.AllowArgs(account), out int n);
            var args = Enumerable.Range(0, n).Select(i => System.Runtime.InteropServices.Marshal.PtrToStringUni(System.Runtime.InteropServices.Marshal.ReadIntPtr(list, i * IntPtr.Size))).ToList();
            System.Runtime.InteropServices.Marshal.FreeHGlobal(list);
            Eq(account, args[args.IndexOf("--allow-frame-counting") + 1], "the account Windows is asked to add");
        }
    }

    [Scenario("allowing the FPS counter: Windows' prompt doesn't hold up the island, and Settings knows the answer at once")]
    public static void FramePermissionShowsAtOnce()
    {
        var (ask, look, signIn) = (FrameCounter.Ask, FrameCounter.Look, FrameCounter.InSignIn);
        try
        {
            bool member = false; int prompts = 0;
            using var answered = new ManualResetEventSlim();
            FrameCounter.Look = () => member; FrameCounter.InSignIn = () => false; FrameCounter.ForgetSignIn();
            False(Row(), "nothing to allow: no game was kept from the plain count");
            FrameCounter.GameHidden = true; True(Row(), "one was: the row offers it");
            _ = FrameCounter.AllowedNow;   // Settings has just drawn the row, "Allow"
            FrameCounter.Ask = () => { prompts++; answered.Wait(5000); Task.Delay(150).ContinueWith(_ => member = true); return true; };
            var said = FrameCounter.AllowAsync();
            False(said.IsCompleted, "the prompt is up and Isola goes on");
            FrameCounter.AllowAsync();   // a second click while it's up
            answered.Set();
            True(said.Wait(5000) && said.Result, "given");
            Eq(1, prompts, "one prompt");
            True(FrameCounter.AllowedNow, "the row says so now, not when the last look has aged");
            True(FrameCounter.FromNextSignIn, "and that it takes signing out, before any game has run");
            bool Row() { using var rig = new SettingsRig(new Hub(), new Config { GameStrip = true }); rig.W.TypeSearchForTest("count frames"); rig.Frames(3); if (FrameCounter.FromNextSignIn) rig.Shot("fps-row"); return rig.W.HitsForTest.Contains("fps"); }
            True(Row(), "so the row stays, to say it");
            FrameCounter.InSignIn = () => true; FrameCounter.ForgetSignIn(); False(FrameCounter.FromNextSignIn, "signed in again: nothing left to say"); False(Row(), "and no row");
            member = false; FrameCounter.Ask = () => false;
            var no = FrameCounter.AllowAsync();
            True(no.Wait(1000) && !no.Result, "refused: said at once");
            False(FrameCounter.AllowedNow, "still to be allowed");
        }
        finally { FrameCounter.Ask = ask; FrameCounter.Look = look; FrameCounter.InSignIn = signIn; FrameCounter.ForgetSignIn(); FrameCounter.GameHidden = false; }
    }
    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern nint CommandLineToArgvW(string line, out int count);
}
