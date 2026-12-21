using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Tests;

/// <summary>The motion details: rolling digits, dissolving clears, swaps, trailing lines, reveals, menus from their button.</summary>
public static partial class Scenarios
{
    [Scenario("a number that changes rolls only the digits that changed; the ones that stay don't move, and the roll ends")]
    public static void RollingDigitsOnlyTheChanged()
    {
        using var off = new Offscreen(200, 60);
        var ux = new Ux(); double now = 10; ux.Now = () => now;
        string text = "1:05";
        byte[] Frame() { off.Draw(c => { ux.BeginFrame(c); ux.RollingText("t", text, new Box(0, 10, 200, 40), 30, Col.White, FontWeight.SemiBold); ux.EndFrame(); }); return off.Pixels(60); }
        Frame();
        text = "1:06"; Frame();            // the change lands at this moment
        now += 0.08; var mid = Frame();
        now += 1; var end = Frame();
        // the columns left of the last digit are the same mid-roll as at rest; the last digit's aren't
        float total = 0, lastLeft = 0;
        off.Draw(c => { total = c.Measure("1:06", 30, FontWeight.SemiBold).w; lastLeft = c.Measure("1:0", 30, FontWeight.SemiBold).w; });
        int split = (int)(100 - total / 2 + lastLeft) - 3;
        bool SameLeft(byte[] a, byte[] b) { for (int y = 0; y < 60; y++) for (int x = 0; x < split; x++) for (int k = 0; k < 4; k++) if (a[(y * 200 + x) * 4 + k] != b[(y * 200 + x) * 4 + k]) return false; return true; }
        True(SameLeft(mid, end), "1, : and 0 stay put while the last digit rolls");
        True(!mid.SequenceEqual(end), "the last digit is mid-roll");
        True(Ux.RollT(1, 0.02) < Ux.RollT(0, 0.02), "a second changed digit starts after the first (staggered left to right)");
        Eq(1f, Ux.RollT(0, Ux.RollTime + 0.01), "and each finishes");
    }

    [Scenario("a cleared box's words dissolve one after another while the placeholder comes back, and a later empty box never replays it")]
    public static void ClearDissolves()
    {
        using var off = new Offscreen(300, 40);
        var tb = new TextBox { Placeholder = "" };
        tb.Set("Landing page ideas");
        tb.Set("");
        Eq("Landing page ideas", tb.Dissolving, "the cleared words are kept to dissolve");
        int Ink(double now) { off.Draw(c => tb.Draw(c, new Box(10, 5, 280, 30), 13, false, now, Col.White)); return off.Pixels(40).Where((b, i) => i % 4 == 3).Count(a => a > 40); }
        int start = Ink(100), mid = Ink(100.12), gone = Ink(101);
        True(start > 0, "at first the words are still there");
        True(mid < start, $"they fade as they go ({start} -> {mid} inked pixels)");
        Eq(0, gone, "then they're gone");
        Eq(null, tb.Dissolving, "and forgotten");
        True(Ux.RollT(0, 0) == 0 && TextBox.DissolveT(1, TextBox.DissolveWordGap / 2) == 0 && TextBox.DissolveT(0, TextBox.DissolveWordGap / 2) > 0, "word by word: the second waits for the first");

        tb.Set("draft"); tb.Set("");
        tb.Char('x', 200); Ink(200);
        tb.Key(0x08, false, false, 200);   // backspace back to empty
        Eq(0, Ink(200.01), "typed into again, the old clear doesn't come back");

        // cleared while off screen (drawn before, then not for a while): nothing to replay when it's next drawn
        tb.Set("budget"); Ink(300);
        tb.Set("");
        Eq(0, Ink(305), "a clear nobody saw doesn't play the next time the box shows");
        Eq(null, tb.Dissolving, "and is dropped");
    }

    [Scenario("a swapped icon grows in from 0.9 as it crossfades; a block's second line trails the first; a menu scales out of the corner it hangs from")]
    public static void SwapTrailAndGrowFrom()
    {
        Eq(0.9f, Ux.SwapInScale(0), "the incoming icon starts at 0.9");
        Eq(1f, Ux.SwapInScale(1), "and ends at its size");
        True(Paint.Trail(0.5f, 1) < 0.5f && Paint.Trail(0.5f, 0) == 0.5f, "the second line is behind the first");
        Eq(1f, Paint.Trail(1, 1), "and arrives all the way");
        Eq(0f, Paint.Trail(0.2f, 1), "it hasn't started while the first is just beginning");
        var b = SettingsWindow.ScaleFrom(new Box(100, 50, 200, 100), 0.97f, 300, 50);
        True(Math.Abs(b.Right - 300) < 0.01f && Math.Abs(b.Y - 50) < 0.01f, "scaled about the button's corner, that corner stays on the button");
    }

    [Scenario("the weather sharpens out of its skeleton when it loads; a reading that's already there when the tab opens just shows")]
    public static void WeatherRevealsFromSkeleton()
    {
        using var off = new Offscreen(900, 600);
        // the island moved on and drawn, a frame at a time
        void Run(Island.Island i, FakeClock ck, double s) { for (double e = 0; e < s - 1e-9; e += 1 / 60.0) { ck.Advance(1 / 60.0, i); off.Draw(c => i.Render(c)); } }
        var (isl, _, clock) = NewIsland(new Config { City = "Springfield" });
        var ws = new WeatherService(clock, null);
        isl.Svc.Weather = ws;
        isl.Expand(isl.P.Dashboard.TabIndex("weather")); Run(isl, clock, 1.5);
        Eq("weather", isl.P.Dashboard.CurrentTabId, "on the Weather tab, loading");
        ws.Now = new WeatherNow { Temp = 18, Condition = "Cloudy", Icon = "cloud" };
        Run(isl, clock, 0.05);
        True(isl.Ux.IsMoving("wx:reveal"), "the reading comes into focus: " + isl.Ux.MovingKeys());
        True(off.Canvas.LoaderDrawn, "over its skeleton, which fades as the reading sharpens");
        Run(isl, clock, 1);
        True(!isl.Ux.IsMoving("wx:reveal"), "and settles");
        True(!off.Canvas.LoaderDrawn, "with the skeleton gone");

        var (isl2, _, clock2) = NewIsland(new Config { City = "Springfield" });
        isl2.Svc.Weather = new WeatherService(clock2, null) { Now = new WeatherNow { Temp = 18, Condition = "Cloudy", Icon = "cloud" } };
        isl2.Expand(isl2.P.Dashboard.TabIndex("weather")); Run(isl2, clock2, 0.05);
        True(!isl2.Ux.IsMoving("wx:reveal"), "already loaded: nothing to reveal");
    }
}
