using Isola.App;
using Isola.Island;
using Isola.Services;

namespace Isola.Tests;

/// <summary>Notifications do what Windows' own banner does when clicked, and bring their buttons.</summary>
public static partial class Scenarios
{
    static readonly Guid SomeActivator = new("11111111-2222-3333-4444-555555555555");

    [Scenario("a notification's click and its buttons are read from its toast: Windows' Snooze and right-click buttons left out")]
    public static void ToastIsRead()
    {
        var t = ToastActions.Parse("""
            <toast launch="action=open&amp;id=7" activationType="foreground">
              <visual><binding template="ToastGeneric"><text>Scan due</text></binding></visual>
              <actions>
                <action content="Scan now" arguments="scan" />
                <action content="Stop reminders" arguments="stop" activationType="background" />
                <action content="" arguments="dismiss" activationType="system" />
                <action content="Snooze" arguments="snooze" activationType="system" />
                <action content="Pin" arguments="pin" placement="contextMenu" />
              </actions>
            </toast>
            """);
        True(t != null, "read");
        Eq("action=open&id=7", t.Launch, "the click's arguments");
        Eq("foreground", t.Activation, "and how");
        Eq(3, t.Buttons.Count, "Scan now, Stop reminders, Dismiss: no Snooze, no right-click Pin");
        Eq("Stop reminders", t.Buttons[1].Label, "in order");
        Eq("background", t.Buttons[1].Activation, "each with its own activation");
        Eq("Dismiss", t.Buttons[2].Label, "Windows' own Dismiss gets its word");
        Eq("protocol", ToastActions.Parse("""<toast launch="https://example.com/a" activationType="protocol"><visual/></toast>""").Activation, "a link");
        True(ToastActions.Parse("not xml") == null && ToastActions.Parse("<tile/>") == null, "anything else isn't a toast");
    }

    [Scenario("a click reaches the app the way Windows sends it: a link opened, a handler called, a Store app started, Dismiss handled here")]
    public static void ToastRoutes()
    {
        Eq(ToastRoute.Protocol, ToastActions.RouteFor("protocol", "https://example.com/a", "Some.App", null), "a link opens");
        Eq(ToastRoute.Protocol, ToastActions.RouteFor("protocol", "ms-settings:windowsdefender", "Windows.SystemToast.SecurityAndMaintenance", SomeActivator), "an app's address opens, handler or not");
        Eq(ToastRoute.OpenApp, ToastActions.RouteFor("protocol", "not a link", "Some.App", null), "a protocol click with no address opens the app");
        Eq(ToastRoute.Activator, ToastActions.RouteFor("foreground", "action=open", "Windows.SystemToast.SecurityAndMaintenance", SomeActivator), "a registered handler is called");
        Eq(ToastRoute.Activator, ToastActions.RouteFor("background", "stop", "Some.App", SomeActivator), "background buttons too");
        Eq(ToastRoute.Packaged, ToastActions.RouteFor("foreground", "conv=3", "Microsoft.YourPhone_8wekyb3d8bbwe!App", null), "a Store app is started with it");
        Eq(ToastRoute.System, ToastActions.RouteFor("system", "dismiss", "Some.App", null), "Windows' own Dismiss is done here");
        Eq(ToastRoute.Live, ToastActions.RouteFor("foreground", "yes", "GitForWindows.Updater", null), "a desktop app with no handler: only it can take it");
        Eq(ToastRoute.OpenApp, ToastActions.RouteFor("foreground", "", "Some.Desktop.App", null), "nothing to pass on: the app opens");
        Eq(ToastRoute.Live, ToastActions.RouteFor("foreground", "", "Windows.SystemToast.AutoPlay", null), "AutoPlay's disc notice: only Windows' own notification answers it, there's no app to open");
        True(ToastActions.LiveOnly(ToastActions.Parse("<toast><visual><binding template=\"ToastText02\"><text id=\"1\">DVD Drive (E:) DISC</text><text id=\"2\">Choose what to do with this disc.</text></binding></visual></toast>"),
            "Windows.SystemToast.AutoPlay", null), "so its banners stay Windows', where the choice is offered");
    }

    [Scenario("an app whose buttons only it can act on (Git's updater) is told apart from one with a handler")]
    public static void LiveOnlyApps()
    {
        var git = ToastActions.Parse("""<toast><visual/><actions><action content="Yes" arguments="0"/><action content="No" arguments="1"/></actions></toast>""");
        True(ToastActions.LiveOnly(git, "GitForWindows.Updater", null), "Yes and No reach only the waiting updater");
        True(!ToastActions.LiveOnly(git, "Some.App", SomeActivator), "the same buttons with a handler are passed on");
        True(!ToastActions.LiveOnly(git, "Some.Store.App_abc!App", null), "or by a Store app");
        var plain = ToastActions.Parse("""<toast><visual/></toast>""");
        True(!ToastActions.LiveOnly(plain, "Some.Desktop.App", null), "nothing to pass on: just opens the app");
        var link = ToastActions.Parse("""<toast launch="https://example.com" activationType="protocol"><visual/><actions><action content="" arguments="dismiss" activationType="system"/></actions></toast>""");
        True(!ToastActions.LiveOnly(link, "Some.Desktop.App", null), "a link and Windows' Dismiss need nothing from the app");
        True(!ToastActions.LiveOnly(null, "Some.App", null), "unknown: treated as usual");
    }

    [Scenario("a notification with buttons shows them in a row under its text, and a click on it does what Windows' banner would")]
    public static void NotificationButtonsShow()
    {
        var (isl, host, clock) = NewIsland(new Config());
        int opened = 0, stopped = 0;
        var a = Alerts.Notification("9", "Windows Security", "Scan due", "It's been a while", null, 6);
        a.Opens = () => opened++;
        a.Actions.Add(new Services.AlertAction { Label = "Scan now", Run = () => { } });
        a.Actions.Add(new Services.AlertAction { Label = "Stop reminders", Run = () => stopped++ });
        a.ButtonRow = true;
        isl.Alert(a);
        clock.Advance(0.6, isl);
        Eq(Mode.Alert, isl.Mode, "shown");
        var (_, hRow, _) = new AlertPage().Size(isl);
        // (a button is a drawn control: the tests have no canvas, so it's pressed as the notice's own code does)
        isl.CurrentAlert.Actions[1].Run(); isl.EndTransient("action"); clock.Advance(0.3, isl);
        Eq(1, stopped, "a button does its own thing");
        Eq(0, opened, "and not the notification's");
        True(isl.Mode != Mode.Alert, "and the notice goes");
        var b = Alerts.Notification("10", "Windows Security", "Scan due", "It's been a while", null, 6);
        b.Opens = () => opened++;
        isl.Alert(b);
        clock.Advance(0.6, isl);
        var (_, hPlain, _) = new AlertPage().Size(isl);
        Eq(AlertPage.RowH, hRow - hPlain, "the buttons get a row of their own");
        isl.MouseDown(450, 30); isl.MouseUp(450, 30); clock.Advance(0.3, isl);
        Eq(1, opened, "a click on the notice does what the notification does");
    }
}
