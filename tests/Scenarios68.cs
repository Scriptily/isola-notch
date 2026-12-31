using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;

namespace Isola.Tests;

/// <summary>Fingers: a touchscreen laptop or a tablet, with nothing to hover (December 2026).</summary>
public static partial class Scenarios
{
    /// <summary>An island with something in every tab, all made up.</summary>
    static (Island.Island isl, FakeHost host, FakeClock clock, string home, Offscreen off, Action<double> step, IDisposable web) FullIsland(Config cfg = null)
    {
        var (ha, fake, _, listener) = Ha("light.desk", "climate.ac", "switch.fan", "media_player.tv", "cover.blinds");
        fake.Entity("light.desk", "on", "Desk lamp", "\"brightness\":200");
        fake.Entity("climate.ac", "cool", "Air conditioner", "\"current_temperature\":24,\"temperature\":22,\"hvac_modes\":[\"off\",\"cool\",\"heat\"]");
        fake.Entity("switch.fan", "on", "Fan"); fake.Entity("media_player.tv", "playing", "TV", "\"volume_level\":0.4"); fake.Entity("cover.blinds", "open", "Blinds", "\"current_position\":60");
        ha.RefreshAsync().Wait();
        cfg ??= new Config();
        cfg.HaEntities = new() { "light.desk", "climate.ac", "switch.fan", "media_player.tv", "cover.blinds" };
        var (isl, host, clock) = NewIsland(cfg);
        var (dl, started, home, _) = JobsWorld(clock);
        var s = isl.Svc;
        s.Ha = ha; s.Downloads = dl; s.Switches = new FakeSwitches(); s.Perf = new PerfService(new FakePerf());
        s.Media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Player", SessionId = "p", Title = "A song", Artist = "A band", Playing = true, Duration = 200, Position = 60 } };
        s.Weather = new WeatherService(clock, null) { Now = new WeatherNow { Temp = 18, Condition = "Cloudy", Icon = "cloud" } };
        s.Timer = new CountdownTimer(clock); s.Timer.Start(300); s.Stopwatch = new LapTimer(clock);
        s.Notes = new NotesStore(Path.Combine(home, "notes.json")); s.Notes.Add("Buy lamps"); s.Notes.Add("Water the plants"); s.Notes.AddReminder(new ReminderAsk("Call Sam", clock.Wall.AddHours(2), ""));
        var cb = new ClipboardHistory(); cb.Showcase(Enumerable.Range(0, 6).Select(i => new ClipItem { Id = "c" + i, Kind = "text", Text = "Copied line " + i, At = DateTime.Now.AddMinutes(-i) }));
        s.Clipboard = cb; s.ClipPins = new ClipPins(Path.Combine(home, "pins.json")); s.ClipPins.Toggle(cb.Items[3]);
        s.Bluetooth = new BluetoothService(clock) { Enumerated = true }; s.Bluetooth.TestAdd("h", "Headphones", true, true, "c1"); s.Bluetooth.TestAdd("m", "Mouse", false, true, "c2");
        s.Audio = new AudioService();
        for (int i = 0; i < 2; i++) s.Audio.Outputs.Add(new OutputDevice { Id = "out" + i, Name = "Speakers " + (i + 1), Default = i == 0, Volume = 0.5f });
        for (int i = 0; i < 2; i++) s.Audio.Apps.Add(new AppSession { Key = "app" + i, Name = "App " + (i + 1), Volume = 0.8f, Active = true });
        // the shelf: a picture, a video, a script, a note, a link
        s.Shelf = new ShelfStore(Path.Combine(home, "shelf.json"));
        string pic = Path.Combine(home, "Beach.png"), mp4 = Path.Combine(home, "Clip.mp4"), txt = Path.Combine(home, "Speech.txt");
        HalfClearPng(pic, 400, 240); File.WriteAllText(mp4, "v"); File.WriteAllText(txt, "Good evening everyone");
        s.Shelf.AddLink("https://example.com/page", "A page"); s.Shelf.AddText("Pack the blue bag"); s.Shelf.Add(new[] { txt, mp4, pic });
        var a = dl.Download("https://example.com/a", false); var b = dl.Download("https://example.com/b", false);
        Until(() => started.Count == 2, "two going"); Wrote(dl, a, started[0], "A.mp4"); Until(() => !a.Active, "one done");
        var off = new Offscreen(1000, 700);
        void Step(double t) { for (double d = 0; d < t; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        return (isl, host, clock, home, off, Step, listener);
    }

    /// <summary>Two small buttons whose middles are closer than a fingertip: a tap between them is a coin toss.</summary>
    /// <summary>Small buttons whose hit areas (36 across) would share more than a hair: a fingertip between them hits either.</summary>
    static List<string> TooClose(Ux ux, string where, float apart)
    {
        // (the tab row scrolls under a finger and brings the one tapped at its edge into view)
        var small = ux.Zones.Where(z => !z.Id.StartsWith("tab:") && (z.Click != null || z.Drag != null) && z.Box.W <= 48 && z.Box.H <= 48).ToList();
        var bad = new List<string>();
        for (int i = 0; i < small.Count; i++)
            for (int j = i + 1; j < small.Count; j++)
            {
                float d = MathF.Sqrt(MathF.Pow(small[i].Box.CX - small[j].Box.CX, 2) + MathF.Pow(small[i].Box.CY - small[j].Box.CY, 2));
                if (d < apart) bad.Add($"{where}: {small[i].Id} and {small[j].Id}, {d:0} apart");
            }
        return bad;
    }

    [Scenario("under a finger, no two buttons of the island are closer than a fingertip, on any tab (the shelf's Remove everything sat 30 from Capture, under one finger)")]
    public static void ButtonsAFingerApart()
    {
        var (isl, host, clock, home, off, step, web) = FullIsland();
        try
        {
            isl.Ux.TouchMode = true;
            var bad = new List<string>();
            var tabs = isl.P.Dashboard.TabIds.ToList();
            Console.WriteLine("        tabs: " + string.Join(" ", tabs));
            foreach (var tab in tabs)
            {
                isl.Expand(isl.P.Dashboard.TabIndex(tab)); isl.Ux.TouchMode = true; step(1);
                bad.AddRange(TooClose(isl.Ux, tab, 35.5f));
                Shot(off, "touch-" + tab);
            }
            isl.ShowConvert(new[] { Path.Combine(home, "Clip.mp4") });
            isl.Expand(isl.P.Dashboard.TabIndex("convert")); step(1); bad.AddRange(TooClose(isl.Ux, "convert, a file chosen", 35.5f)); Shot(off, "touch-convert2");
            True(bad.Count == 0, "too close:\n    " + string.Join("\n    ", bad.Distinct()));
        }
        finally { off.Dispose(); web.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }

    /// <summary>Chooses from the open menu, by its words, with a click where the row is drawn.</summary>
    static void Pick(Island.Island isl, string label, Action<double> step)
    {
        int i = isl.MenuItems.ToList().FindIndex(m => m.Label == label);
        True(i >= 0, $"the menu has \"{label}\": {string.Join(" | ", isl.MenuItems.Select(m => m.Label))}");
        Tap(isl, "menu:" + i, step);
    }

    static Box TileOf(Island.Island isl, ShelfItem i) => isl.Ux.Zones.First(z => z.Id.StartsWith("shelf:" + i.Kind + i.Path + i.Text.GetHashCode()) && z.Hold != null).Box;

    [Scenario("the shelf under a finger: a tap opens, a press and hold opens its menu, Select there and taps pick several, and the line above says what can be done with them; no tiny buttons to hit by mistake; what's removed can be put back")]
    public static void ShelfByFinger()
    {
        var (isl, host, clock, home, off, step, web) = FullIsland();
        var (files, words) = (DashboardPage.CopyFiles, DashboardPage.CopyWords);
        try
        {
            List<string> copied = null; string said = null;
            DashboardPage.CopyFiles = f => { copied = f.ToList(); return true; }; DashboardPage.CopyWords = w => { said = w; return true; };
            var shelf = isl.Svc.Shelf; var d = isl.P.Dashboard;
            isl.Expand(d.TabIndex("shelf")); isl.Ux.TouchMode = true; step(1);
            True(!isl.Ux.Zones.Any(z => z.Id.StartsWith("shelf:") && z.Id.EndsWith(":more") && z.Id != "shelf:more"), "no buttons on the tiles");
            var note = shelf.Items.First(i => i.Kind == "text"); var pic = shelf.Items.First(i => i.Name == "Beach.png"); var mp4 = shelf.Items.First(i => i.Name == "Clip.mp4");
            var touch = new TouchInput(isl);
            void Press(Box b, double hold) { touch.Down(b.CX, b.CY, clock.Now); step(hold); touch.Up(b.CX, b.CY, clock.Now); step(0.3); }
            Press(TileOf(isl, pic), 0.6);
            Eq("Convert or compress|Copy the text in it|Copy|Show in folder|Select|Remove", string.Join("|", isl.MenuItems.Select(m => m.Label)), "held: what a picture can do");
            True(isl.Ux.Find("menu:0").Box.H >= 42, "rows a finger can hit"); Shot(off, "shelf-menu-touch");
            Pick(isl, "Select", step);
            Eq("Beach.png", string.Join(",", d.ShelfPicked.Select(i => i.Name)), "held: picked, not opened");
            Shot(off, "shelf-picked-1");
            foreach (var b in new[] { "conv", "copy", "remove", "done" }) True(isl.Ux.Find("shelf:sel:" + b) != null, "what's picked can: " + b);
            Eq(0, TooClose(isl.Ux, "", 35.5f).Count, "nothing crowded");
            Press(TileOf(isl, mp4), 0.1);
            Eq(2, d.ShelfPicked.Count, "a tap picks another");
            Shot(off, "shelf-picked-2");
            Press(isl.Ux.Find("shelf:sel:copy").Box, 0.1);
            Eq("Beach.png,Clip.mp4", string.Join(",", copied.Select(Path.GetFileName)), "both copied, as files");
            Eq(0, d.ShelfPicked.Count, "and done picking");
            Press(TileOf(isl, note), 0.1);
            Eq(0, d.ShelfPicked.Count, "a tap on its own opens or copies as ever");

            // held and pulled: a drag
            var at = TileOf(isl, pic);
            touch.Down(at.CX, at.CY, clock.Now); step(0.6); touch.Move(at.CX, at.CY + 40, clock.Now); step(0.1); touch.Up(at.CX, at.CY + 40, clock.Now); step(0.2);
            Eq(pic.Path, host.DraggedFiles.LastOrDefault(), "held, then pulled down: it comes along"); Eq(null, isl.MenuFor, "and its menu is put away");
            // up or down without holding still scrolls
            isl.P.Dashboard.CancelPickForTest(); step(0.1);
            touch.Down(at.CX, at.CY, clock.Now); step(0.05); touch.Move(at.CX, at.CY - 60, clock.Now); step(0.6); touch.Up(at.CX, at.CY - 60, clock.Now); step(0.3);
            Eq(0, d.ShelfPicked.Count, "a scroll isn't a hold");

            // remove everything, and back
            int n = shelf.Items.Count; var order = string.Join("|", shelf.Items.Select(i => i.Name));
            Press(isl.Ux.Find("shelf:more").Box, 0.05); Pick(isl, "Clear the shelf", step);
            Eq(0, shelf.Items.Count, "all gone"); step(0.6); Shot(off, "shelf-undo-empty");
            Press(isl.Ux.Find("shelf:undo").Box, 0.05);
            Eq(order, string.Join("|", shelf.Items.Select(i => i.Name)), $"all {n} back, in their places");
            True(isl.Ux.Find("shelf:undo") == null, "nothing left to undo");
        }
        finally { (DashboardPage.CopyFiles, DashboardPage.CopyWords) = (files, words); off.Dispose(); web.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("a click on the Shelf, Convert or Downloads tab takes the keys: Ctrl+V pastes there and not into the window behind, Ctrl+A, Ctrl+C, Delete, Ctrl+Z and Escape work as in a folder; the island still closes as the pointer leaves, and gives the keys back; other tabs, a finger and a game leave them alone")]
    public static void TabsTakeKeys()
    {
        var (isl, host, clock, home, off, step, web) = FullIsland();
        var (files, png, text, copy) = (DashboardPage.ClipboardFiles, DashboardPage.ClipboardPng, DashboardPage.ClipboardText, DashboardPage.CopyFiles);
        try
        {
            string clip = "Buy milk and bread"; List<string> copied = null;
            DashboardPage.ClipboardFiles = () => new(); DashboardPage.ClipboardHasPicture = () => false; DashboardPage.ClipboardText = () => clip;
            DashboardPage.CopyFiles = f => { copied = f.ToList(); return true; };
            var shelf = isl.Svc.Shelf; var d = isl.P.Dashboard;
            isl.Expand(d.TabIndex("notes")); step(0.8);
            var side = isl.Ux.Find("tab:shelf").Box;
            void Click(float x, float y) { isl.MouseMove(x, y); isl.MouseDown(x, y); isl.MouseUp(x, y); step(0.2); }
            True(!host.Keyboard, "open: the keys stay where they were");
            Click(side.CX, side.CY); step(0.5);
            Eq("shelf", d.CurrentTabId, "on the shelf"); True(host.Keyboard && isl.KeysLent, "its tab clicked: the keys come along");
            int n = shelf.Items.Count;
            isl.KeyDown(0x56, true, false); step(0.2);
            Eq(n + 1, shelf.Items.Count, "Ctrl+V: on the shelf"); True(shelf.Items.Any(i => i.Text == clip), "the words copied");
            isl.KeyDown(0x41, true, false); step(0.2); Eq(n + 1, d.ShelfPicked.Count, "Ctrl+A: everything"); step(0.6); Shot(off, "shelf-keys");
            // the ring is as thick on every side: the first row's top and the first column's left were cut in half
            var ring = TileOf(isl, shelf.Items[0]);
            double Side(float x, float y, int dx, int dy) { double s = 0; for (int k = -3; k <= 3; k++) { var q = off.Pixel((int)MathF.Round(x) + k * dx, (int)MathF.Round(y) + k * dy); s += Math.Max(0, q.b - 90); } return s; }
            float low = ring.Y + ring.H * 0.72f;
            double left = Side(ring.X, low, 1, 0), right = Side(ring.Right, low, 1, 0), top = Side(ring.X + 30, ring.Y, 0, 1), bottom = Side(ring.X + 30, ring.Bottom, 0, 1);
            double thin = new[] { left, right, top, bottom }.Min(), thick = new[] { left, right, top, bottom }.Max();
            True(thin > 100 && thin > thick * 0.8, $"the ring is whole: left {left:0}, right {right:0}, top {top:0}, bottom {bottom:0}");
            isl.KeyDown(0x43, true, false); True(copied is { Count: > 0 }, "Ctrl+C: copied"); Eq(0, d.ShelfPicked.Count, "and done");
            isl.KeyDown(0x41, true, false); isl.KeyDown(0x1B, false, false); step(0.1);
            Eq(0, d.ShelfPicked.Count, "Escape lets go of them"); Eq(Mode.Expanded, isl.Mode, "before it closes the island");
            isl.KeyDown(0x41, true, false); isl.KeyDown(0x2E, false, false); step(0.2); Eq(0, shelf.Items.Count, "Delete");
            isl.KeyDown(0x5A, true, false); step(0.2); Eq(n + 1, shelf.Items.Count, "Ctrl+Z: back");
            isl.MouseLeave(); step(3);
            Eq(Mode.Rest, isl.Mode, "the pointer gone, it closes"); True(!host.Keyboard, "the keys back where they were");

            // the Downloads tab: into the link's box; a caret there keeps the island open, as before
            isl.Expand(d.TabIndex("downloads")); step(0.8); clip = "https://example.com/clip.mp4";
            var body = isl.Shape; isl.Ux.Find("tab:downloads"); Click(body.X + 40, body.Bottom - 12);
            True(isl.KeysLent, "a click on the tab's own room"); isl.KeyDown(0x56, true, false); step(0.2);
            True(d.AnyFieldFocused && !isl.KeysLent, "the link is in the box, with the caret"); Shot(off, "downloads-keys");
            isl.CloseToRest("test"); step(1);

            isl.Expand(d.TabIndex("notes")); step(0.8); Click(isl.Shape.X + 40, isl.Shape.Bottom - 12); True(!host.Keyboard, "nothing to paste onto there: the keys stay put");
            isl.CloseToRest("test"); step(1); isl.Ux.TouchMode = true;
            isl.Expand(d.TabIndex("shelf")); step(0.8); isl.Ux.TouchMode = true; Click(isl.Shape.X + 40, isl.Shape.Bottom - 12); True(!isl.KeysLent, "nor for a finger");
        }
        finally { DashboardPage.ClipboardHasPicture = Isola.Native.Win32.ClipboardHasPicture; (DashboardPage.ClipboardFiles, DashboardPage.ClipboardPng, DashboardPage.ClipboardText, DashboardPage.CopyFiles) = (files, png, text, copy); off.Dispose(); web.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("a download or conversion that ends with its own tab open isn't told a second time under the list; on another tab it is, and its sound plays either way")]
    public static void ListedNotTwice()
    {
        var (isl, host, clock, home, off, step, web) = FullIsland();
        try
        {
            int sounds = 0; isl.SoundOn = _ => sounds++; var d = isl.P.Dashboard;
            var job = new DownloadJob { Id = "t1", Output = @"C:\x\a.mp4", State = "done" };
            isl.Expand(d.TabIndex("downloads")); step(0.8);
            isl.Alert(Alerts.DownloadDone(job, () => { }, () => { })); step(0.3);
            True(isl.InlineAlert == null, "its row says it"); Eq(1, sounds, "heard");
            isl.Alert(Alerts.DownloadFailed(job, () => { })); step(0.3); True(isl.InlineAlert == null, "nor a failure");
            isl.Expand(d.TabIndex("shelf")); step(0.8);
            isl.Alert(Alerts.DownloadDone(job, () => { }, () => { })); step(0.3);
            Eq("download:t1", isl.InlineAlert?.Key, "on another tab: told");
        }
        finally { off.Dispose(); web.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("several on the shelf with a mouse: Ctrl+click and Shift+click pick, a drag takes them all, whatever folders they're from; a plain click opens")]
    public static void ShelfSeveralAtOnce()
    {
        var (isl, host, clock, home, off, step, web) = FullIsland();
        var held = DashboardPage.KeyHeld; int key = 0;
        try
        {
            DashboardPage.KeyHeld = vk => vk == key;
            string other = Path.Combine(home, "Other"); Directory.CreateDirectory(other); File.WriteAllText(Path.Combine(other, "Plan.pdf"), "p");
            var shelf = isl.Svc.Shelf; shelf.Add(new[] { Path.Combine(other, "Plan.pdf") });
            var d = isl.P.Dashboard;
            isl.Expand(d.TabIndex("shelf")); step(1);
            void Click(ShelfItem i, int k) { key = k; var b = TileOf(isl, i); isl.MouseMove(b.CX, b.CY + 40); step(0.05); isl.MouseDown(b.CX, b.CY + 40); isl.MouseUp(b.CX, b.CY + 40); step(0.3); key = 0; }
            Click(shelf.Items[0], 0x11); Click(shelf.Items[2], 0x10);
            Eq(3, d.ShelfPicked.Count, "from the first to the third");
            Click(shelf.Items[1], 0x11);
            Eq(2, d.ShelfPicked.Count, "one taken out again");
            Shot(off, "shelf-picked-mouse");
            var a = TileOf(isl, shelf.Items[0]);
            isl.MouseMove(a.CX, a.CY + 40); isl.MouseDown(a.CX, a.CY + 40); isl.MouseMove(a.CX + 30, a.CY + 60); step(0.1); isl.MouseUp(a.CX + 30, a.CY + 60);
            Eq("Plan.pdf,Clip.mp4", string.Join(",", host.DraggedFiles.Select(Path.GetFileName)), "dragged together");
            // as another program gets them
            nint data = Isola.Shell.DragOut.DataFor(host.DraggedFiles);
            try { Eq(string.Join(",", host.DraggedFiles), string.Join(",", Isola.Shell.DropTarget.Files(data)), "each at its own path"); }
            finally { System.Runtime.InteropServices.Marshal.Release(data); }
            Tap(isl, "shelf:sel:remove", step);
            Eq("Beach.png", shelf.Items[0].Name, "both removed");
            Tap(isl, "shelf:undo", step);
            Eq("Plan.pdf,Beach.png,Clip.mp4", string.Join(",", shelf.Items.Take(3).Select(i => i.Name)), "and back between the others");
        }
        finally { DashboardPage.KeyHeld = held; off.Dispose(); web.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("what the shelf keeps on the disk: your own files are only pointed at and never deleted; its own pictures go once Undo has run out, or at closing; a file from the temporary folder is kept as a copy")]
    public static void ShelfFilesOnDisk()
    {
        Ui.Reset(); var clock = new FakeClock(); Ui.Clock = clock;
        string home = Path.Combine(Path.GetTempPath(), "isola-shelf-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(home);
        var (recycle, passing) = (Isola.Services.ShelfStore.Recycle, Isola.Services.ShelfStore.Passing);
        try
        {
            var binned = new List<string>(); Isola.Services.ShelfStore.Recycle = f => { lock (binned) binned.Add(Path.GetFileName(f)); File.Delete(f); };
            var s = new ShelfStore(Path.Combine(home, "shelf.json"));
            string mine = Path.Combine(home, "Mine.txt"); File.WriteAllText(mine, "m");
            s.Add(new[] { mine }); s.AddImage(new byte[] { 0x89, 0x50, 0x4E, 0x47 });
            string kept = s.Items[0].Path;
            s.Clear();
            clock.Advance(5); True(File.Exists(kept), "Undo is still offered: the picture's file is there");
            s.Undo(); Eq(2, s.Items.Count, "back"); True(s.Items[0].Exists, "and it opens");
            s.Clear(); clock.Advance(Isola.Services.ShelfStore.UndoFor + 0.5);
            Eq(0, s.Gone.Count, "too late");
            Until(() => !File.Exists(kept), "its own picture went");
            True(File.Exists(mine), "your file didn't");
            s.AddImage(new byte[] { 0x89, 0x50, 0x4E, 0x47 }); kept = s.Items[0].Path; s.Remove(s.Items[0]); s.Close();
            False(File.Exists(kept), "closing doesn't leave it behind");
            // an archive's file, there only while it's dropped
            Isola.Services.ShelfStore.Passing = p => p.Contains("passing");
            string brief = Path.Combine(home, "passing"); Directory.CreateDirectory(brief); brief = Path.Combine(brief, "Invoice.pdf"); File.WriteAllText(brief, "inv");
            s.Add(new[] { brief }); File.Delete(brief);
            Eq("inv", File.ReadAllText(s.Items[0].Path), "kept, though the original has gone");
            Eq("Invoice.pdf", s.Items[0].Name, "under its name");
        }
        finally { (Isola.Services.ShelfStore.Recycle, Isola.Services.ShelfStore.Passing) = (recycle, passing); try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("something dragged over the island and away again: it closes; dropped, it shows where it went and then closes; an island that was already open stays")]
    public static void DragOverAndAway()
    {
        var (isl, host, clock, home, off, step, web) = FullIsland();
        try
        {
            step(1);
            isl.DragEnter(true); step(0.5); Eq(Mode.Expanded, isl.Mode, "opens to take it");
            isl.DragLeave(); step(0.2); isl.DragEnter(true); step(1.5); Eq(Mode.Expanded, isl.Mode, "back over it: still open");
            isl.DragLeave(); step(1.5); True(isl.Mode != Mode.Expanded, "gone elsewhere: it closes");
            isl.DragEnter(true); step(0.5); string f = Path.Combine(home, "New.txt"); File.WriteAllText(f, "n");
            isl.Drop(new Isola.Shell.DropPayload { Files = { f } }); step(1); Eq(Mode.Expanded, isl.Mode, "dropped: there it is");
            Shot(off, "shelf-dropped");
            step(3); True(isl.Mode != Mode.Expanded, "then out of the way");
            isl.Expand(isl.P.Dashboard.TabIndex("shelf")); step(0.5); isl.DragEnter(true); step(0.3); isl.DragLeave(); step(3);
            Eq(Mode.Expanded, isl.Mode, "opened by hand: the drag passing doesn't close it");
        }
        finally { off.Dispose(); web.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("a name from another program can't put a dropped file anywhere but where it belongs")]
    public static void HandedNamesAreSafe()
    {
        string N(string s) => Isola.Shell.DropTarget.SafeName(s);
        Eq("photo.png", N("photo.png"), "as it is");
        Eq("evil.exe", N("..\\..\\Start Menu\\evil.exe"), "no folders"); Eq("b.txt", N("C:/a/b.txt"), "of either kind");
        Eq("a_b_.png", N("a:b?.png"), "nothing Windows refuses"); Eq(null, N(".."), "nothing left"); Eq(null, N(null), "nothing at all");
        True(N(new string('x', 400) + ".jpeg") is { Length: <= 150 } n && n.EndsWith(".jpeg"), "not too long, its type kept");
    }

    [Scenario("Settings under a finger: no two small buttons share a fingertip on any page")]
    public static void SettingsAFingerApart()
    {
        var cfg = new Config { AgentNotices = true, Calendar = true, GlowColors = "custom", ScriptNotices = true, WebAnswers = true, HaBaseUrl = "http://ha.example:8123", HaToken = "x" };
        using var rig = new SettingsRig(new Hub(), cfg);
        var ux = rig.W.UxForTest; ux.TouchMode = true;
        var bad = new List<string>();
        foreach (var (name, _) in SettingsWindow.Sections)
        {
            rig.W.GoTo(name); rig.Frames(60);
            for (float y = 0; y < rig.W.ContentForTest; y += 500) { rig.ScrollShot(y, "touchset"); bad.AddRange(TooClose(ux, name, 35.5f)); }
        }
        True(bad.Count == 0, "too close:\n    " + string.Join("\n    ", bad.Distinct()));
    }

    [Scenario("a text box tapped with a finger brings Windows' touch keyboard, where Windows is set to show it; a click doesn't; the teleprompter doesn't")]
    public static void TouchKeyboardForTaps()
    {
        var (isl, host, clock, home, off, step, web) = FullIsland();
        try
        {
            isl.Expand(isl.P.Dashboard.TabIndex("clipboard")); step(0.6);
            Tap(isl, "clip:field", step); False(host.TouchKeys, "clicked: there's a keyboard");
            isl.P.Dashboard.BlurFields(); isl.Ux.TouchMode = true; step(0.1);
            var b = isl.Ux.Find("clip:field").Box; var touch = new TouchInput(isl);
            touch.Down(b.CX, b.CY, clock.Now); step(0.05); touch.Up(b.CX, b.CY, clock.Now); step(0.1);
            True(host.TouchKeys, "tapped"); isl.P.Dashboard.BlurFields(); False(host.TouchKeys, "and away when it's done with");
            isl.P.Dashboard.StartPrompter("Good evening everyone"); step(0.2); False(host.TouchKeys, "nothing to type in the teleprompter");
            bool W(int? tap, int? old, bool desktop, bool slate) => Isola.Shell.TouchKeyboard.Wanted(tap, old, desktop, slate);
            True(W(null, null, false, true), "a tablet, or a laptop folded back"); False(W(null, null, false, false), "a laptop with its keyboard");
            False(W(null, null, true, true), "a desktop PC (Windows says 'slate' for them all)"); False(W(0, 1, false, true), "never means never");
            True(W(2, null, true, false), "always means always"); True(W(null, 1, false, false), "Windows 10's own switch");
        }
        finally { off.Dispose(); web.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }
}
