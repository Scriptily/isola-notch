using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;

namespace Isola.Tests;

/// <summary>The island's menu, and how little each tab shows until it's asked.</summary>
public static partial class Scenarios
{
    [Scenario("the island's menu: whole and inside the window wherever it's opened, clickable past the island's edge, put away by a click anywhere else (which does nothing more), Esc, the wheel, another tab or the island closing; worked by the arrows and Enter too")]
    public static void MenuBehaves()
    {
        var (isl, host, clock, home, off, step, web) = FullIsland();
        try
        {
            var d = isl.P.Dashboard; var shelf = isl.Svc.Shelf;
            isl.Expand(d.TabIndex("shelf")); step(1);
            foreach (var it in shelf.Items.ToList())
            {
                var b = TileOf(isl, it);
                foreach (var (x, y) in new[] { (b.X + 4, b.Y + 4), (b.Right - 4, b.Bottom - 4) })
                {
                    isl.MouseMove(x, y); step(0.05); isl.Ux.Zones.First(z => z.Hold != null && z.Box.Contains(x, y)).Hold(); step(0.4);
                    var m = isl.MenuBox;
                    True(isl.MenuItems.Count >= 3, "it opened on " + it.Kind);
                    True(m.X >= 0 && m.Y >= 0 && m.Right <= host.WindowWidth && m.Bottom <= host.WindowHeight, $"all of it in the window: {m.X:0},{m.Y:0} to {m.Right:0},{m.Bottom:0}");
                    Eq(m, host.HitExtra, "every row of it takes a click, past the island's edge too");
                    foreach (var z in isl.Ux.Zones.Where(z => z.Id.StartsWith("menu:") && char.IsDigit(z.Id[5]))) Eq(z.Id, isl.Ux.HitTest(z.Box.CX, z.Box.CY)?.Id, "nothing over it");
                    isl.CloseMenu(); step(0.3); Eq(0f, host.HitExtra.W, "gone: no invisible corner taking clicks");
                }
            }
            // a click elsewhere: only puts it away
            var first = TileOf(isl, shelf.Items[0]); var second = TileOf(isl, shelf.Items[1]);
            int before = shelf.Items.Count; string tab = d.CurrentTabId;
            isl.MouseMove(first.CX, first.CY); step(0.4); Tap(isl, isl.Ux.Zones.First(z => z.Id.EndsWith(":more") && z.Id != "shelf:more").Id, step); step(0.3);
            var other = isl.Ux.Find("tab:notes").Box; isl.MouseMove(other.CX, other.CY); step(0.1); isl.MouseDown(other.CX, other.CY); isl.MouseUp(other.CX, other.CY); step(0.3);
            Eq(null, isl.MenuFor, "put away"); Eq(tab, d.CurrentTabId, "and the tab it was over wasn't pressed");
            // the arrows and Enter
            isl.MouseMove(first.CX, first.CY); step(0.4); Tap(isl, isl.Ux.Zones.First(z => z.Id.EndsWith(":more") && z.Id != "shelf:more").Id, step); step(0.3);
            int select = isl.MenuItems.ToList().FindIndex(m => m.Label == "Select");
            isl.MouseMove(isl.MenuBox.CX, isl.MenuBox.Y + 2); step(0.05);
            for (int i = 0; i <= select; i++) isl.KeyDown(0x28, false, false);
            step(0.05); isl.KeyDown(0x0D, false, false); step(0.2);
            Eq(1, d.ShelfPicked.Count, "down to Select, and Enter");
            d.CancelPickForTest(); step(0.2);
            // the wheel, another tab, closing
            void Open() { isl.MouseMove(first.CX, first.CY); step(0.4); Tap(isl, isl.Ux.Zones.First(z => z.Id.EndsWith(":more") && z.Id != "shelf:more").Id, step); step(0.3); True(isl.MenuFor != null, "open"); }
            Open(); isl.Wheel(first.CX, first.CY, -120, false); step(0.1); Eq(null, isl.MenuFor, "the wheel puts it away");
            Open(); isl.Expand(d.TabIndex("notes")); step(0.2); Eq(null, isl.MenuFor, "another tab");
            isl.Expand(d.TabIndex("shelf")); step(1);
            Open(); isl.CloseToRest("test"); step(0.6); Eq(null, isl.MenuFor, "the island closed"); Eq(0f, host.HitExtra.W, "with nothing left behind");
        }
        finally { off.Dispose(); web.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("no tab is crowded: at rest a shelf tile, a copied line and a finished download show one button at most, an output not in use no slider; what's running is stacked, a line each")]
    public static void TabsAtRest()
    {
        var (isl, host, clock, home, off, step, web) = FullIsland();
        try
        {
            var d = isl.P.Dashboard;
            void Go(string tab) { isl.MouseMove(500, 14); isl.Expand(d.TabIndex(tab)); step(1.2); Shot(off, "rest-" + tab); }
            int Small(string prefix) => isl.Ux.Zones.Count(z => z.Id.StartsWith(prefix) && z.Click != null && z.Box.W <= 40);
            Go("shelf"); foreach (var it in isl.Svc.Shelf.Items) Eq(0, Small("shelf:" + it.Kind + it.Path), "a tile at rest: nothing on it");
            Eq(2, isl.Ux.Zones.Count(z => z.Id is "shelf:more" or "shelf:capture" or "shelf:paste" or "shelf:clear"), "two buttons over them");
            Go("clipboard"); Eq(0, isl.Ux.Zones.Count(z => z.Id.EndsWith(":pin") || z.Id.EndsWith(":del")), "copied lines: nothing on them");
            Go("downloads"); var done = isl.Svc.Downloads.Jobs.First(j => !j.Active); Eq(1, isl.Ux.Zones.Count(z => z.Id.StartsWith("job:" + done.Id + ":")), "a finished one: its folder");
            Go("sound"); Eq(1, isl.Ux.Zones.Count(z => z.Id.StartsWith("outvol:")), "one output's slider: the one in use");
            // the timer and the download, one under the other
            var timer = isl.Ux.Find("act:timer:stop").Box; True(timer.Right > isl.Shape.Right - 50, "the timer has its line to itself");
            double two = isl.TargetHeight; isl.Svc.Timer.Cancel(); isl.ActivityChanged(); step(0.8);
            Near(two - CompactPage.ActivityRowH, isl.TargetHeight, 0.5, "a line shorter without it");
        }
        finally { off.Dispose(); web.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("a big copied picture is kept as a small one for its row; pinned, it's there at once and the whole of it follows, packed; copied again or read back, it's still that pin; a copy that fails says so instead of \"Copied\"")]
    public static void BigPicturesStaySmall()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-pins-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
            // a full HD screenshot as Windows hands it out: a bitmap, 8 MB
            const int W = 1920, H = 1080;
            var bmp = new byte[54 + W * H * 4]; bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
            BitConverter.GetBytes(bmp.Length).CopyTo(bmp, 2); BitConverter.GetBytes(54).CopyTo(bmp, 10); BitConverter.GetBytes(40).CopyTo(bmp, 14);
            BitConverter.GetBytes(W).CopyTo(bmp, 18); BitConverter.GetBytes(H).CopyTo(bmp, 22); bmp[26] = 1; bmp[28] = 32;
            for (int i = 54; i < bmp.Length; i += 4) { int px = (i - 54) / 4; bmp[i] = (byte)(px % W / 200 * 25); bmp[i + 1] = (byte)(px / W / 100 * 20); bmp[i + 2] = 90; }
            int reads = 0; var gate = new TaskCompletionSource();
            var (isl, _, clock) = NewIsland();
            var item = new ClipItem { Id = "big", Kind = "image", Text = "Image", At = DateTime.Now };
            ClipboardHistory.Slim(item, bmp, async () => { reads++; await gate.Task; return bmp; });
            True(item.Image.Length < ClipboardHistory.SmallPicture, $"kept small: {item.Image.Length / 1000} KB of {bmp.Length / 1000}");
            var small = new ClipItem { Id = "small", Kind = "image", Text = "Image" }; ClipboardHistory.Slim(small, new byte[] { 1, 2, 3 }, null);
            Eq(3, small.Image.Length, "a small one is kept as it is"); True(small.Whole == null, "with nothing more to read");
            var cb = new ClipboardHistory(); cb.Showcase(new[] { item, new ClipItem { Id = "words", Kind = "text", Text = "Room 4 at noon", At = DateTime.Now } });
            string file = Path.Combine(dir, "clip-pins.json"); var pins = new ClipPins(file);
            isl.Svc.Clipboard = cb; isl.Svc.ClipPins = pins;
            True(pins.Toggle(item), "pinned"); Eq(1, pins.Items.Count, "at once, before the whole of it was read"); True(pins.IsPinned(item), "and known as pinned");
            gate.SetResult(); Until(() => pins.Items[0].Image.Length > 0 && !ReferenceEquals(pins.Items[0].Image, item.Image), "the whole picture follows");
            Eq(1, reads, "read once"); True(pins.Items[0].Image.Length < bmp.Length / 4, "packed as PNG");
            (int w, int h) got = default;
            True(ClipPins.Copy(pins.Items[0], _ => true, (s, png) => { got = (s.W, s.H); return true; }), "put back"); Eq((W, H), got, "at its full size");
            LaterFile.Flush();
            var again = new ClipPins(file); True(again.IsPinned(new ClipItem { Kind = "image", PinKey = item.PinKey }), "after a restart, the same picture copied again is that pin");

            // another program holds the clipboard
            using var off = new Offscreen(1000, 700);
            void Step(double t) { for (double d = 0; d < t; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            isl.Expand(isl.P.Dashboard.TabIndex("clipboard")); Step(0.8);
            cb.TextWriter = _ => false;
            Tap(isl, "clip:words", Step);
            Eq("Couldn't copy it", isl.InlineAlert?.Title, "it says it couldn't");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("Isola's temporary folder: pasted pictures and dropped files from days ago go, today's stay, and nothing outside its two folders is touched")]
    public static void TempFolderTidied()
    {
        string root = Path.Combine(Path.GetTempPath(), "isola-temp-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            string F(string rel, double daysOld) { string f = Path.Combine(root, rel); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, "x"); File.SetCreationTime(f, DateTime.Now.AddDays(-daysOld)); File.SetLastWriteTime(f, DateTime.Now.AddDays(-daysOld)); return f; }
            string old1 = F("pasted/Pasted picture.png", 5), new1 = F("pasted/Now.png", 0.1), old2 = F(Path.Combine("dropped", "a1", "Invoice.pdf"), 9), other = F("downloads/part.mp4", 30);
            // a photo taken years ago, dropped today
            string photo = F("dropped/Photo.jpg", 0); File.SetLastWriteTime(photo, DateTime.Now.AddYears(-4));
            Isola.Services.ShelfStore.SweepTemp(root);
            False(File.Exists(old1) || File.Exists(old2), "the old ones are gone"); False(Directory.Exists(Path.GetDirectoryName(old2)), "with the empty folder");
            True(File.Exists(new1) && File.Exists(photo), "today's stay, however old the picture itself is"); True(File.Exists(other), "and everything else");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    /// <summary>A small color profile like the one in an iPhone's photos: Display P3's colors, a 2.2 curve.</summary>
    static byte[] P3Profile()
    {
        var tags = new List<(string sig, byte[] data)>();
        byte[] B32(int v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
        byte[] A(string s) => System.Text.Encoding.ASCII.GetBytes(s);
        byte[] Xyz(double x, double y, double z) => A("XYZ ").Concat(B32(0)).Concat(B32((int)(x * 65536))).Concat(B32((int)(y * 65536))).Concat(B32((int)(z * 65536))).ToArray();
        var name = A("Display P3\0");
        tags.Add(("desc", A("desc").Concat(B32(0)).Concat(B32(name.Length)).Concat(name).Concat(new byte[4 + 4 + 2 + 1 + 67]).ToArray()));
        tags.Add(("cprt", A("text").Concat(B32(0)).Concat(A("none\0")).ToArray()));
        tags.Add(("wtpt", Xyz(0.9642, 1, 0.8249)));
        tags.Add(("rXYZ", Xyz(0.5151, 0.2412, -0.0011))); tags.Add(("gXYZ", Xyz(0.2920, 0.6922, 0.0419))); tags.Add(("bXYZ", Xyz(0.1571, 0.0666, 0.7841)));
        var curve = A("curv").Concat(B32(0)).Concat(B32(1)).Concat(new byte[] { 0x02, 0x33 }).ToArray();
        foreach (var c in "rgb") tags.Add((c + "TRC", curve));
        var body = new List<byte>(); var table = new List<byte>(B32(tags.Count)); int at = 128 + 4 + tags.Count * 12;
        foreach (var (sig, data) in tags) { table.AddRange(A(sig)); table.AddRange(B32(at + body.Count)); table.AddRange(B32(data.Length)); body.AddRange(data); while (body.Count % 4 != 0) body.Add(0); }
        var head = new byte[128]; B32(at + body.Count).CopyTo(head, 0); head[8] = 2; head[9] = 0x10;
        A("mntrRGB XYZ ").CopyTo(head, 12); head[24 + 1] = 0; new byte[] { 0x07, 0xE6, 0, 1, 0, 1 }.CopyTo(head, 24); A("acsp").CopyTo(head, 36); B32(63190).CopyTo(head, 68); B32(65536).CopyTo(head, 72); B32(54061).CopyTo(head, 76);
        return head.Concat(table).Concat(body).ToArray();
    }

    [Scenario("several downloads: the pill speaks for one that's coming down, not one still being looked up; a link is named without its https:// and %20s; the notice counts the ones it doesn't name, and a click on it shows the files")]
    public static void DownloadsSpeakPlainly()
    {
        var clock = new FakeClock(); Ui.Clock = clock;
        var (dl, started, home, cfg) = JobsWorld(clock);
        try
        {
            Directory.CreateDirectory(cfg.DownloadFolder);
            var a = dl.Download("https://www.example.com/watch?v=one", audio: false); var b = dl.Download("https://files.example.com/My%20clip.mp4", audio: false);
            Eq("example.com/watch?v=one", a.Label, "a page"); Eq("My clip.mp4", b.Label, "a file");
            Until(() => a.State == "running" && b.State == "running", "both going");
            a.Progress = 0.4; b.Progress = 0;
            Eq(a, dl.Current, "the one coming down");
        }
        finally { dl.CancelAll(false); try { Directory.Delete(home, true); } catch { } }
        var four = Enumerable.Range(1, 4).Select(i => new DownloadJob { Title = "Clip " + i, State = "done", Batch = "b" }).ToList();
        bool shown = false;
        var n = Alerts.BatchDone(four, () => shown = true, () => { });
        Eq("Clip 1, Clip 2 and 2 more", n.Subtitle, "all four counted");
        Eq("Clip 1, Clip 2, Clip 3", Alerts.BatchDone(four.Take(3).ToList(), () => { }, () => { }).Subtitle, "three are named");
        n.Opens(); True(shown, "a click shows them");
    }

    [Scenario("a phone's photo keeps its colors: converted from its wider ones (Display P3) to the ones every app expects, not copied as they are and left dull; an ordinary picture's pixels don't change")]
    public static void PhotoColors()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-p3-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(dir);
        try
        {
            using var wic = new Vortice.WIC.IWICImagingFactory();
            string Make(string name, byte[] profile)
            {
                string f = Path.Combine(dir, name);
                var px = new byte[64 * 64 * 4]; for (int i = 0; i < px.Length; i += 4) { px[i] = 61; px[i + 1] = 74; px[i + 2] = 220; px[i + 3] = 255; }   // a strong red
                using var bmp = wic.CreateBitmapFromMemory(64, 64, Vortice.WIC.PixelFormat.Format32bppBGRA, px);
                using var s = wic.CreateStream(f, FileAccess.Write); using var enc = wic.CreateEncoder(Vortice.WIC.ContainerFormat.Png, s); using var fr = enc.CreateNewFrame(out var props);
                fr.Initialize(props); fr.SetSize(64, 64);
                if (profile != null) unsafe { using var ctx = wic.CreateColorContext(); fixed (byte* p = profile) ctx.InitializeFromMemory(p, (uint)profile.Length); fr.SetColorContexts(new[] { ctx }); }
                fr.WriteSource(bmp); fr.Commit(); enc.Commit();
                return f;
            }
            (int r, int g, int b) Pixel(string f) { var (px, w, h) = PictureLoader.Small(wic, f, null); int o = (h / 2 * w + w / 2) * 4; return (px[o + 2], px[o + 1], px[o]); }
            string phone = Make("phone.png", P3Profile()), plain = Make("plain.png", null), o1 = Path.Combine(dir, "o1.png"), o2 = Path.Combine(dir, "o2.png");
            Convertible.ConvertPicture(phone, o1, "png"); Convertible.ConvertPicture(plain, o2, "png");
            Eq((220, 74, 61), Pixel(o2), "an ordinary one: untouched");
            var (r, g, b) = Pixel(o1);
            True(r >= 236 && g < 66 && b < 56, $"the phone's: the same red, in standard numbers ({r}, {g}, {b})");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
