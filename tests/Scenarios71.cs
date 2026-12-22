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
}
