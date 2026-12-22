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
}
