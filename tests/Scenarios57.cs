using Isola.App;
using Isola.Island;

namespace Isola.Tests;

public static partial class Scenarios
{
    [Scenario("the island's tabs sit together in their own track, set apart from search on the left and the bell and settings on the right; with every tab on, they scroll inside it instead of crowding the buttons")]
    public static void TabRowGrouped()
    {
        string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
        foreach (bool many in new[] { false, true })
        {
            var cfg = many
                ? new Config { Calendar = true, CalendarLinks = new() { "https://calendar.example.com/a.ics" }, Mirror = true, Media = true, Weather = true, City = "Lisbon", BluetoothAlerts = true }
                : new Config { HiddenTabs = new() { "system", "controls", "devices", "clipboard", "shelf" } };
            var (isl, _, clock) = NewIsland(cfg);
            using var off = new Offscreen(1000, 420);
            isl.Expand(isl.P.Dashboard.TabIndex("notes"));
            for (int i = 0; i < 40; i++) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); }
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, many ? "tabs-many.png" : "tabs-few.png"));

            var search = isl.Ux.Find("dash:search").Box; var bell = isl.Ux.Find("dash:recent").Box;
            float searchEdge = search.CX + 16, bellEdge = bell.CX - 16;   // the buttons' drawn circles (their targets are bigger)
            var tabs = isl.P.Dashboard.TabIds.Where(id => id != "recent").Select(id => isl.Ux.Find("tab:" + id)?.Box).Where(b => b != null).Select(b => b.Value).ToList();
            float trackL = many ? searchEdge + DashboardPage.TrackGap - DashboardPage.TrackPad : tabs.Min(b => b.X) - DashboardPage.TrackPad;
            float trackR = many ? bellEdge - DashboardPage.TrackGap + DashboardPage.TrackPad : tabs.Max(b => b.Right) + DashboardPage.TrackPad;
            float y = tabs[0].CY;
            if (!many)
            {
                float left = trackL - searchEdge, right = bellEdge - trackR;
                True(left >= 12 && right >= 12, $"room between the track and the buttons: {left:0} px from search, {right:0} from the bell");
                True(Math.Abs(left - right) <= 2, "the same on both sides: the tabs centered between them");
            }
            // the track is there: in the gap after the chosen tab, lighter than the island itself (just below the row)
            var notes = isl.Ux.Find("tab:notes").Box;
            var inside = off.Pixel((int)notes.Right + 2, (int)y); var island = off.Pixel((int)searchEdge + 6, (int)(y + 30));
            True(inside.r > island.r + 6, $"{(many ? "many" : "a few")} tabs: the track shows ({inside.r} in it, {island.r} the island)");
            // and the bell is outside it, a button of its own
            True(bellEdge > trackR + 8, "the bell stands apart from the last tab");
            if (many)
            {
                True(tabs.Count < isl.P.Dashboard.TabIds.Count - 1 || tabs.Any(b => b.W < 37), $"every tab on: more than fits, so some are out of view ({tabs.Count} of {isl.P.Dashboard.TabIds.Count - 1} in it)");
                // right beside the buttons is the island itself, not tabs: the scrolling row stops short of them
                var nearSearch = off.Pixel((int)searchEdge + 6, (int)y); var nearBell = off.Pixel((int)bellEdge - 6, (int)y);
                True(Math.Abs(nearSearch.r - island.r) <= 2 && Math.Abs(nearBell.r - island.r) <= 2, $"room kept by the buttons: the island there, not the track ({nearSearch.r}, {nearBell.r} vs {island.r})");
            }
            if (many)
            {
                // tabs hidden on both sides (Now Playing first, Devices last): a chevron at each end, stepping a tab over
                True(isl.Ux.Find("tab:more-left") != null && isl.Ux.Find("tab:more-right") != null, "chevrons show there are more tabs either side");
                // the arrows sit in room of their own, and no tab, in view or scrolled out, takes clicks under them or
                // under the buttons beside the track
                var arrows = new[] { isl.Ux.Find("tab:more-left").Box, isl.Ux.Find("tab:more-right").Box };
                var buttons = new[] { isl.Ux.Find("dash:search").Box, isl.Ux.Find("dash:recent").Box, isl.Ux.Find("dash:settings").Box };
                foreach (var tb in tabs)
                {
                    foreach (var ar in arrows) True(Math.Abs(tb.CX - ar.CX) > 20, $"no tab under an arrow (tab at {tb.CX:0}, arrow at {ar.CX:0})");
                    foreach (var bt in buttons) True(tb.Right <= bt.CX - 10 || tb.X >= bt.CX + 10, $"no tab's click area over a button (tab {tb.X:0}-{tb.Right:0}, button at {bt.CX:0})");
                }
            }
            else True(isl.Ux.Find("tab:more-left") == null && isl.Ux.Find("tab:more-right") == null, "a few tabs: all in view, no chevrons");
            var chosen = isl.Ux.Find("tab:notes").Box;
            True(chosen.X >= trackL - 1 && chosen.Right <= trackR + 1, "the chosen tab is in view inside the track");
            if (many)
            {
                isl.Ux.Find("tab:more-left").Click();
                Eq("controls", isl.P.Dashboard.TabIds[isl.Tab], "the left chevron steps to the tab before");
                isl.Ux.Find("tab:more-right").Click();
                Eq("notes", isl.P.Dashboard.TabIds[isl.Tab], "and the right one back");
            }
        }
    }
}
