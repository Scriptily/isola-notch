using Isola.App;
using Isola.Island;
using Isola.Services;
using Isola.Render;

namespace Isola.Tests;

/// <summary>A notification's buttons: one to five, in rows; previews never folded; taps and drags kept apart.</summary>
public static partial class Scenarios
{
    static Alert WithButtonsAlert(string id, params string[] labels) =>
        Alerts.WithButtons(Alerts.Notification(id, "Some App", "Something happened", "A line about it", null, 6), labels);

    [Scenario("one button gets a row, a few short ones share it, five long ones wrap to two rows; the notices grow by exactly the rows")]
    public static void ButtonRowsFit()
    {
        Eq(1, AlertPage.ButtonRows(WithButtonsAlert("a", "OK").Actions, 413).Count, "one button: one row");
        Eq(3, AlertPage.ButtonRows(WithButtonsAlert("b", "Yes", "No", "Later").Actions, 413)[0], "three short ones side by side");
        var five = AlertPage.ButtonRows(WithButtonsAlert("c", "Open the download", "Show in folder", "Stop reminders", "Turn on", "Remind me tomorrow").Actions, 413);
        Eq(2, five.Count, "five long ones: two rows");
        Eq(3, five[0], "the first row takes the extra one");
        Eq(5, five.Sum(), "every one of them");

        var (isl, host, clock) = NewIsland(new Config());
        isl.Alert(WithButtonsAlert("one", "OK"));
        clock.Advance(0.6, isl);
        var (_, hOne, _) = new AlertPage().Size(isl);
        isl.DismissAlert("notif:one"); clock.Advance(0.6, isl);
        isl.Alert(WithButtonsAlert("five", "Open the download", "Show in folder", "Stop reminders", "Turn on", "Remind me tomorrow"));
        clock.Advance(0.6, isl);
        var (_, hFive, _) = new AlertPage().Size(isl);
        Eq(AlertPage.RowH, hFive - hOne, "a second row of buttons, a row's height more");
        isl.DismissAlert("notif:five"); clock.Advance(0.6, isl);

        // the same at the bottom of the open island
        isl.Expand(); clock.Advance(0.6, isl);
        double before = isl.TargetHeight;
        isl.Alert(WithButtonsAlert("inline", "OK"));
        clock.Advance(0.6, isl);
        True(Math.Abs(isl.TargetHeight - before - (Island.Island.InlineH + AlertPage.RowH)) < 0.5, $"the open island grows by the notice and its row of buttons ({before} -> {isl.TargetHeight})");
    }

    [Scenario("Preview popups shows every sample as itself: the one with buttons isn't folded into a summary for waiting its turn")]
    public static void PreviewNeverFolds()
    {
        var (isl, host, clock) = NewIsland(new Config());
        // something holds the island for over a minute (on screen, the samples' own turns and transitions add up to it)
        isl.Alert(new Alert { Key = "call:hold", Kind = "call", Title = "A caller", Priority = 3, Sticky = true, MaxSeconds = 200 });
        clock.Advance(0.5, isl);
        var sample = Alerts.Samples(key => isl.DismissAlert(key), null, Col.Hex(0x8b5cf6)).First(a => a.Title == "A scan is recommended");
        isl.Alert(sample);
        for (int i = 0; i < 280; i++) clock.Advance(0.25, isl);   // 70 s: long past "stale"
        isl.Alert(Alerts.Notification("late", "Some App", "Something new", "", null, 4));   // a new one arrives: stale ones fold now
        isl.DismissAlert("call:hold");
        // what comes on screen (the session history keeps every notice as it arrives, folded or not)
        var shown = new HashSet<string>();
        for (int i = 0; i < 80; i++) { clock.Advance(0.25, isl); if (isl.Mode == Mode.Alert && isl.CurrentAlert != null) shown.Add(isl.CurrentAlert.Key); }
        True(shown.Contains(sample.Key), "the sample with buttons showed as itself");
        True(!shown.Contains("notif:summary"), "and wasn't folded away");
    }

    [Scenario("touch: a tap on a notice opens it, a swipe up sends it away without opening it, a drag let go near where it began springs back")]
    public static void NoticeTouch()
    {
        var (isl, host, clock) = NewIsland(new Config());
        int opened = 0;
        var touch = new TouchInput(isl);
        Alert Show(string id) { var a = WithButtonsAlert(id, "OK"); a.Opens = () => opened++; isl.Alert(a); clock.Advance(0.6, isl); return a; }

        Show("tap");
        touch.Down(450, 30, clock.Now); touch.Up(452, 31, clock.Now + 0.1); clock.Advance(0.3, isl);
        Eq(1, opened, "a tap opens what it's about");
        True(isl.Mode != Mode.Alert, "and the notice goes");

        Show("swipe");
        touch.Down(450, 40, clock.Now);
        for (int i = 1; i <= 6; i++) touch.Move(450, 40 - 12 * i, clock.Now + 0.02 * i);
        touch.Up(450, 40 - 72, clock.Now + 0.14); clock.Advance(0.3, isl);
        Eq(1, opened, "a swipe up didn't open it");
        True(isl.Mode != Mode.Alert, "it sent it away");

        Show("back");
        touch.Down(450, 40, clock.Now);
        for (int i = 1; i <= 4; i++) touch.Move(450, 40 + 8 * i, clock.Now + 0.03 * i);
        touch.Move(450, 42, clock.Now + 0.2);
        touch.Up(450, 42, clock.Now + 0.35); clock.Advance(0.3, isl);
        Eq(1, opened, "a drag isn't a tap, even let go near where it began");
        Eq(Mode.Alert, isl.Mode, "and the notice stays");
    }
}
