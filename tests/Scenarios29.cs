using Isola.App;
using Isola.Island;
using Isola.Services;

namespace Isola.Tests;

/// <summary>Replies typed on a notice, and what else Windows notifications carry.</summary>
public static partial class Scenarios
{
    const string ReplyToast = """
        <toast launch="conversation=7" scenario="reminder" duration="long">
          <visual><binding template="ToastGeneric">
            <text>Sam</text><text>Are we still on for later?</text>
            <text placement="attribution">via Example Chat</text>
            <image placement="appLogoOverride" src="file:///C:/nowhere/avatar.png" hint-crop="circle"/>
            <progress value="0.4" status="Uploading" valueStringOverride="4 of 10 files"/>
          </binding></visual>
          <audio silent="true"/>
          <actions>
            <input id="reply" type="text" placeHolderContent="Message Sam"/>
            <input id="when" type="selection" defaultInput="later"><selection id="now" content="Now"/><selection id="later" content="Later"/></input>
            <action content="Send" arguments="send" hint-inputId="reply"/>
            <action content="Mark read" arguments="read" activationType="background" hint-buttonStyle="Success"/>
            <action content="Block" arguments="block" hint-buttonStyle="Critical"/>
          </actions>
        </toast>
        """;

    [Scenario("everything a Windows notification carries is read: its reply box and choices, picture, attribution, progress, sound, how long it stays")]
    public static void ToastExtrasRead()
    {
        var t = ToastActions.Parse(ReplyToast);
        Eq("reminder", t.Scenario, "a reminder"); True(t.Long, "long"); True(t.Silent, "silent");
        Eq("via Example Chat", t.Attribution, "attribution");
        Eq("file:///C:/nowhere/avatar.png", t.Logo, "its own picture"); True(t.LogoCircle, "round");
        Eq(0.4, t.Progress ?? -1, "progress"); Eq("4 of 10 files", t.ProgressStatus, "and its words");
        Eq(2, t.Inputs.Count, "a box and a list");
        Eq("Message Sam", t.Inputs[0].Placeholder, "the box's hint");
        Eq(2, t.Inputs[1].Choices.Count, "the list's choices");
        Eq("reply", t.Buttons[0].InputId, "Send sends the box");
        Eq("Success", t.Buttons[1].Style, "a green button");
        var inputs = ToastActions.Inputs(t, "reply", "Yes, 8pm");
        Eq("Yes, 8pm", inputs["reply"], "what was typed goes with it");
        Eq("later", inputs["when"], "and the list's choice, its default");
        Eq("", ToastActions.Inputs(t)["reply"], "nothing typed: empty");
        True(ToastActions.Parse("""<toast><visual/><progress value="{progressValue}"/></toast>""").Progress == null, "a bar bound to data the app fills in later: none");
        Eq("", ToastActions.Parse("""<toast><visual/><progress value="0.5" status="{progressStatus}"/></toast>""").ProgressStatus, "a status bound to data: no braces shown");
    }

    [Scenario("a notice gets a reply box beside its Send when the app can take the text, else a Reply button that opens the conversation")]
    public static void ToastBecomesNotice()
    {
        var t = ToastActions.Parse(ReplyToast);
        string sent = null; ToastButton pressed = null;
        var a = Alerts.Notification("1", "Example Chat", "Sam", "Are we still on for later?", null, 5);
        a.Sound = Sounds.Notification;
        Alerts.FromToast(a, t, new byte[] { 1, 2, 3 }, canReply: true, b => pressed = b, (b, text) => sent = b.Arguments + ":" + text);
        True(a.Reply != null, "a box to type in");
        Eq("Message Sam", a.Reply.Placeholder, "with the app's hint");
        Eq("Send", a.Reply.SendLabel, "and its Send");
        True(!a.Actions.Any(x => x.Label == "Send"), "Send isn't also a button of its own");
        Eq(2, a.Actions.Count, "the other buttons");
        True(a.Actions[0].Primary && a.Actions[1].Primary, "styled ones stand out");
        a.Reply.Send("on my way");
        Eq("send:on my way", sent, "the text goes with Send's own arguments");
        True(a.Image != null && a.ImageRound, "the sender's picture, round");
        True(a.Subtitle.EndsWith("via Example Chat"), a.Subtitle);
        True(a.Progress > 0.39f && a.ProgressStatus == "4 of 10 files", "the progress bar");
        True(a.Sound == null, "silent, as asked");
        True(a.Seconds >= 25, "a long one stays 25 s");
        True(a.Sticky, "a reminder stays until it's dealt with");

        var b = Alerts.Notification("2", "Messages · Phone Link", "Sam", "Hi", null, 5);
        Alerts.FromToast(b, t, null, canReply: false, x => pressed = x, (x, text) => sent = "should not");
        True(b.Reply == null, "no box that couldn't reach the app");
        Eq("Reply", b.Actions[0].Label, "Reply instead");
        pressed = new ToastButton();
        b.Actions[0].Run();
        True(pressed == null, "which opens the notification itself (the conversation)");
    }

    [Scenario("notices still waiting their turn as a fullscreen app comes up show once it's over (they waited for the next one to come), and so do those behind one the island was hidden on")]
    public static void WaitingNoticesComeBack()
    {
        var (isl, _, clock) = NewIsland(new Config { AlertsOverFullscreen = false });
        Alert N(string key) => Alerts.Notification(key, "Example Chat", "Sam", key, null, 5);
        isl.Alert(N("a")); isl.Alert(N("b")); isl.Alert(N("c"));
        clock.Advance(1, isl);
        isl.SetFullscreen(true, "a game");
        clock.Advance(20, isl);
        Eq(Mode.Off, isl.Mode, "nothing comes over the game");
        isl.SetFullscreen(false, "a game");
        clock.Advance(1, isl);
        Eq(Mode.Alert, isl.Mode, "the next one shows"); Eq("notif:b", isl.CurrentAlert.Key, "in its turn");
        isl.Toggle();   // hidden by its key while one shows
        var came = new List<string>();
        for (int i = 0; i < 100; i++) { clock.Advance(0.25, isl); if (isl.Mode == Mode.Alert && isl.CurrentAlert?.Key is { } k && !came.Contains(k)) came.Add(k); }
        Eq("notif:c, notif:a", string.Join(", ", came), "the last one still comes, then the one the game cut short");
        Eq(0, isl.QueuedAlerts.Count, "none left behind");
    }

    [Scenario("typing a reply on a notice: it takes the keys, waits past its time, Escape stops typing without closing it, Enter sends and closes")]
    public static void ReplyOnNotice()
    {
        var (isl, host, clock) = NewIsland(new Config());
        string got = null;
        var a = Alerts.Notification("3", "Example Chat", "Sam", "Are we still on?", null, 4);
        a.Reply = new ReplySpec { Send = text => got = text };
        isl.Alert(a);
        clock.Advance(0.6, isl);
        var (_, withReply, _) = new AlertPage().Size(isl);
        isl.FocusReply(a);
        True(isl.ReplyFocused, "the box has the keyboard");
        foreach (var ch in "on my way") isl.CharIn(ch);
        clock.Advance(8, isl);
        Eq(Mode.Alert, isl.Mode, "it waits while you type (it would have gone after 4 s)");
        isl.KeyDown(0x1B, false, false);
        True(!isl.ReplyFocused, "Escape stops typing");
        Eq(Mode.Alert, isl.Mode, "and the notice stays (with what's typed)");
        isl.FocusReply(a);
        Eq("on my way", isl.ReplyText(a), "what was typed is still there");
        isl.KeyDown(0x0D, false, false);
        Eq("on my way", got, "Enter sends it");
        clock.Advance(0.5, isl);
        True(isl.Mode != Mode.Alert, "and the notice goes");
        True(!isl.ReplyFocused, "the keyboard goes back");

        var first = Alerts.Notification("5", "Example Chat", "Sam", "Are we still on?", null, 4);
        first.Reply = new ReplySpec { Send = _ => got = "the old one" };
        isl.Alert(first); clock.Advance(0.6, isl);
        isl.FocusReply(first);
        foreach (var ch in "almost") isl.CharIn(ch);
        // the next message of the same chat updates the notice
        var next = Alerts.Notification("5", "Example Chat", "Sam", "Hello?", null, 4);
        next.Reply = new ReplySpec { Send = text => got = text };
        isl.Alert(next); clock.Advance(6, isl);
        Eq(Mode.Alert, isl.Mode, "still waiting for the reply");
        Eq("almost", isl.ReplyText(next), "what was typed stays");
        foreach (var ch in " there") isl.CharIn(ch);
        isl.KeyDown(0x0D, false, false);
        Eq("almost there", got, "and goes to the new one");
        clock.Advance(1, isl);

        var plain = Alerts.Notification("4", "Example Chat", "Sam", "Are we still on?", null, 4);
        isl.Alert(plain); clock.Advance(0.6, isl);
        var (_, without, _) = new AlertPage().Size(isl);
        Eq(AlertPage.RowH, withReply - without, "the reply's box has a row of its own");
    }
}
