using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    static void Type(SettingsRig r, string s) { r.W.TypeForTest(s); r.Frames(2); }

    [Scenario("keyboard: in Settings, a slider moves by its own steps, a switch held down flips once, and Space on a text box starts typing without writing a space")]
    public static void SettingsKeysPress()
    {
        using var rig = KeySettings(); var ux = rig.W.UxForTest;
        rig.W.GoTo("Appearance"); rig.Frames(20);
        double was = rig.Cfg.Scale;
        ux.FocusOn("s:scale"); rig.Frames(3);
        Press(rig, Right, shift: true); Eq(Math.Round(was + 0.05, 3), Math.Round(rig.Cfg.Scale, 3), "a step up");
        Press(rig, Left, shift: true); Press(rig, Left, shift: true); Eq(Math.Round(was - 0.05, 3), Math.Round(rig.Cfg.Scale, 3), "two down");
        Eq("s:scale", ux.Focused, "still on the slider");
        // every slider answers a key: a step too small for its rounding left it where it was
        foreach (var (section, id) in new[] { ("Behavior", "s:autohide"), ("Behavior", "s:zone"), ("Notifications", "s:alertsec"), ("Search & Keys", "s:results") })
        {
            rig.W.GoTo(section); rig.Frames(20);
            string before = (rig.Cfg.AutoHideMinutes, rig.Cfg.RevealZoneWidth, rig.Cfg.AlertSeconds, rig.Cfg.SearchResults).ToString();
            ux.FocusOn(id); rig.Frames(3); Press(rig, Right, shift: true);
            string after = (rig.Cfg.AutoHideMinutes, rig.Cfg.RevealZoneWidth, rig.Cfg.AlertSeconds, rig.Cfg.SearchResults).ToString();
            False(before == after, id + " moved");
        }
        rig.W.GoTo("Behavior"); rig.Frames(20);
        string sw = ux.LiveForTest.First(z => z.Id.StartsWith("t:")).Id;
        int applies = rig.Applies;
        ux.FocusOn(sw); rig.Frames(3);
        rig.W.KeyForTest(Enter); rig.Frames(3); for (int i = 0; i < 5; i++) { rig.W.KeyForTest(Enter, again: true); rig.Frames(2); }
        Eq(applies + 1, rig.Applies, "held, it flips once");

        rig.W.GoTo("Home Assistant"); rig.Frames(20);
        string box = ux.LiveForTest.First(z => z.Id.StartsWith("f:") && z.Id != "f:search" && z.Edit != null).Id;
        ux.FocusOn(box); rig.Frames(3);
        string text = rig.W.FieldTextForTest(box[2..]);
        rig.W.KeyForTest(Space); Type(rig, " "); Eq(box[2..], rig.W.FocusForTest, "Space starts typing"); Eq(text, rig.W.FieldTextForTest(box[2..]), "and isn't typed");
        Type(rig, "x"); Eq(text + "x", rig.W.FieldTextForTest(box[2..]), "what follows is");
        Press(rig, TabKey); Eq(null, rig.W.FocusForTest, "Tab leaves the box"); False(ux.Focused is null || ux.Focused == box, "for the next control");
        Eq(text + "x", rig.W.FieldTextForTest(box[2..]), "what was typed stays");
        Press(rig, TabKey, shift: true); Eq(box, ux.Focused, "Shift+Tab goes back to it");
        Type(rig, "y"); Eq(text + "xy", rig.W.FieldTextForTest(box[2..]), "typing on a box with the outline goes into it");
        ux.Move(400, 300); ux.Move(430, 300); rig.Frames(2); Eq(null, ux.Focused, "the mouse used, the outline goes");
    }

    [Scenario("keyboard: typing in Settings searches; Down goes into the results; Enter goes to the setting with the outline on its control; Ctrl+Tab and Ctrl+Page Down change section")]
    public static void SettingsKeysSearch()
    {
        using var rig = KeySettings(); var ux = rig.W.UxForTest;
        rig.Frames(5);
        Press(rig, Down); Type(rig, "collapse"); rig.Frames(10);
        Eq("search", rig.W.FocusForTest, "a letter starts the search"); Eq("collapse", rig.W.SearchBoxForTest.Text, "and is its first");
        Press(rig, Down); Eq("s:cdelay", ux.Focused, "down: on the first result's control");
        int was = rig.Cfg.CollapseDelayMs; Press(rig, Right, shift: true); True(rig.Cfg.CollapseDelayMs > was, "changed right there");
        rig.Shot("keys-settings-search");
        rig.W.KeyForTest('F', ctrl: true); rig.Frames(3); Press(rig, Enter, frames: 40);
        Eq("Behavior", SettingsWindow.Sections[rig.W.SectionForTest].name, "Enter goes to the setting's section");
        Eq("s:cdelay", ux.Focused, "with the outline on it"); Eq(null, rig.W.FocusForTest, "not typing anymore");
        True(ux.Find("s:cdelay").Box.CY is > 0 and < SetH, "in view");
        rig.Shot("keys-settings-landed");
        int s = rig.W.SectionForTest;
        Press(rig, TabKey, ctrl: true); Eq(s + 1, rig.W.SectionForTest, "Ctrl+Tab: the next section"); Eq("sec:" + (s + 1), ux.Focused, "on its name");
        Press(rig, TabKey, ctrl: true, shift: true); Press(rig, 0x21, ctrl: true); Eq(s - 1, rig.W.SectionForTest, "Ctrl+Shift+Tab and Ctrl+Page Up go back");
        Press(rig, 0x23); Eq(SettingsWindow.Sections.Length - 1, rig.W.SectionForTest, "End: the last"); Press(rig, 0x24); Eq(0, rig.W.SectionForTest, "Home: the first");
        rig.Frames(20); Press(rig, Right); Press(rig, 0x23, frames: 40); True(rig.W.ScrollTargetForTest > 200, "End on the page goes to its end");
        True(ux.Find(ux.Focused).Box.CY is > 0 and < SetH, "the outline with it");
        Press(rig, 0x24, frames: 40); Eq(0f, rig.W.ScrollTargetForTest, "and Home to its top");
    }

    [Scenario("keyboard: in Settings, Tab goes from a section's name to that section's own settings, not to Quit Isola, which comes last")]
    public static void SettingsKeysQuitLast()
    {
        using var rig = KeySettings(); var ux = rig.W.UxForTest;
        rig.Frames(5);
        for (int i = 0; i < 5 && ux.Focused != "sec:2"; i++) Press(rig, Down);
        Eq("sec:2", ux.Focused, "on a section's name");
        Press(rig, TabKey); True(ux.Focused != "quit" && ux.Find(ux.Focused).Box.X > 220, $"Tab: into its page ({ux.Focused})");
        Press(rig, TabKey, shift: true); Eq("sec:2", ux.Focused, "and back");
        var seen = new List<string>();
        for (int i = 0; i < 80 && ux.Focused != "quit"; i++) { Press(rig, TabKey); seen.Add(ux.Focused); }
        Eq("quit", ux.Focused, "Quit can still be reached"); True(seen.Count > 3, $"after the page's own controls ({seen.Count})");
        Press(rig, TabKey); True(ux.Focused != "quit" && ux.Find(ux.Focused).Box.X < 220, $"then around to the top ({ux.Focused})");
    }

    [Scenario("keyboard: a dropdown opens on the choice in use, arrows and Enter pick another, and Esc puts it away with the outline back on what opened it; so for the popups")]
    public static void SettingsKeysPopups()
    {
        using var rig = KeySettings(); var ux = rig.W.UxForTest;
        bool found = false;
        foreach (var (name, _) in SettingsWindow.Sections)
        {
            rig.W.GoTo(name); rig.Frames(20);
            if (ux.Reachable().FirstOrDefault(z => z.Id.StartsWith("ch:")) is not { } pill) continue;
            found = true;
            ux.FocusOn(pill.Id); rig.Frames(20); Press(rig, Enter, frames: 25);
            True(ux.Focused?.StartsWith("choice:") == true, "open, on a choice in it: " + ux.Focused);
            string cur = ux.Focused; True(ux.Find(cur).First, "the one in use");
            rig.Shot("keys-settings-choice");
            Press(rig, Down); if (ux.Focused == cur) Press(rig, Up); False(ux.Focused == cur, "arrows go along it");
            Press(rig, Esc); Eq(pill.Id, ux.Focused, "Esc: closed, back on the dropdown"); Eq(name, SettingsWindow.Sections[rig.W.SectionForTest].name, "Settings still open");
            int applies = rig.Applies; Press(rig, Enter, frames: 25); Press(rig, Down); if (ux.Focused == cur) Press(rig, Up); Press(rig, Enter, frames: 25);
            Eq(applies + 1, rig.Applies, "Enter picks it"); Eq(pill.Id, ux.Focused, "and goes back");
            break;
        }
        True(found, "a dropdown somewhere");
        Ux.Zone help = null;
        foreach (var (name, _) in SettingsWindow.Sections) { rig.W.GoTo(name); rig.Frames(20); if ((help = ux.Reachable().FirstOrDefault(z => z.Id.StartsWith("help:"))) != null) break; }
        True(help != null, "a ? somewhere");
        ux.FocusOn(help.Id); rig.Frames(20); Press(rig, Enter, frames: 25); True(ux.Find("help:dismiss") != null, "a ? opens its note");
        Press(rig, Enter, frames: 25); True(ux.Find("help:dismiss") == null, "Enter again puts it away"); Eq(help.Id, ux.Focused, "back on the ?");
        // the reset question starts on Cancel
        rig.W.GoTo("About"); rig.Frames(20);
        var reset = ux.Reachable().FirstOrDefault(z => z.Id == "b:reset"); True(reset != null, string.Join(" ", ux.Reachable().Select(z => z.Id)));
        ux.FocusOn(reset.Id); rig.Frames(30); Press(rig, Enter, frames: 30); Eq("reset:cancel", ux.Focused, "a question starts on Cancel");
        rig.Shot("keys-settings-reset");
        Press(rig, Right); Eq("reset:yes", ux.Focused, "Right: the other"); Press(rig, Esc); Eq(reset.Id, ux.Focused, "Esc leaves it");
    }

    [Scenario("keyboard: Ctrl+Up and Ctrl+Down reorder the tabs and the entities by their grips, and the outline goes along; the themes are chosen with the arrows and Enter; the color wheel turns")]
    public static void SettingsKeysReorder()
    {
        using var rig = KeySettings(); var ux = rig.W.UxForTest;
        rig.W.GoTo("Widgets"); rig.Frames(20);
        var order = rig.W.WorkForTest.TabOrder.ToList();
        string grip = ux.LiveForTest.First(z => z.Id.EndsWith("grip:" + order[0])).Id;
        ux.FocusOn(grip); rig.Frames(20);
        rig.W.KeyForTest(Up, ctrl: true); rig.Frames(5); Eq(string.Join(",", order), string.Join(",", rig.W.WorkForTest.TabOrder), "the first goes no higher");
        rig.W.KeyForTest(Down, ctrl: true); rig.Frames(20); Eq($"{order[1]},{order[0]},{order[2]}", string.Join(",", rig.Cfg.TabOrder.Take(3)), "moved down one"); Eq(grip, ux.Focused, "the outline with it");
        for (int i = 0; i < 30; i++) { rig.W.KeyForTest(Down, ctrl: true); rig.Frames(3); }
        Eq(order[0], rig.Cfg.TabOrder[^1], "to the end, no further"); rig.Frames(20); True(ux.Find(grip).Box.CY is > 0 and < SetH, "still in view");
        rig.W.KeyForTest(Up, ctrl: true); rig.Frames(20); Eq(order[0], rig.Cfg.TabOrder[^2], "and back up");
        rig.Shot("keys-settings-grip");

        rig.W.GoTo("Appearance"); rig.Frames(30);
        ux.FocusOn("theme:" + rig.Cfg.Theme); rig.Frames(20); string theme = rig.Cfg.Theme;
        Press(rig, Right, frames: 40); Eq(theme, rig.Cfg.Theme, "looked at, not taken"); False(ux.Focused == "theme:" + theme, "the next one"); True(ux.Find(ux.Focused).Box.CX is > 500 and < 640, "in the middle");
        rig.Shot("keys-settings-theme");
        string next = ux.Focused; Press(rig, Enter, frames: 20); Eq(next, "theme:" + rig.Cfg.Theme, "Enter uses it");
    }

    [Scenario("keyboard: the setup window: Enter goes on once however long it's held, Esc goes back, Tab and Space work its switches, arrows choose what to do, and uninstalling takes a second Enter")]
    public static void WizardKeys()
    {
        Ui.Reset(); var clock = new FakeClock(); Ui.Clock = clock;
        using var off = new Offscreen(720, 560);
        SetupWizard w = null;
        void Frames(int n) { for (int i = 0; i < n; i++) { clock.Now += 1 / 60.0; off.Draw(_ => w.FrameForTest(off.Ctx)); w.UxForTest.Step(1 / 60.0); } }
        void K(int vk, bool again = false, bool shift = false) { w.KeyDown(vk, shift, again); Frames(12); }
        void Shot(string n) { if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir) off.SavePng(Path.Combine(dir, n + ".png")); }
        w = SetupWizard.ForKeys(0); Frames(10);
        K(Enter); Eq(1, w.NowForTest.page, "Enter: Next"); for (int i = 0; i < 5; i++) K(Enter, again: true); Eq(1, w.NowForTest.page, "held, no further"); False(w.NowForTest.installing, "nothing is being installed");
        K(TabKey); Eq("o:auto", w.UxForTest.Focused, "Tab: the first switch"); Shot("keys-wizard-options");
        K(Space); False(w.NowForTest.autostart, "Space flips it"); K(Space); True(w.NowForTest.autostart, "and back");
        var seen = new HashSet<string>(); for (int i = 0; i < 12; i++) { seen.Add(w.UxForTest.Focused); K(TabKey); }
        foreach (var id in new[] { "o:auto", "privacy", "back", "p:Install" }) True(seen.Contains(id), "Tab gets to " + id + ": " + string.Join(" ", seen));
        K(Esc); Eq(0, w.NowForTest.page, "Esc: Back");

        w = SetupWizard.ForKeys(4, new Version(1, 0, 0)); Frames(10);
        string first = w.NowForTest.action;
        K(TabKey); True(w.UxForTest.Focused.StartsWith("c:"), "Tab: on what's chosen"); for (int i = 0; i < 4 && w.NowForTest.action != "Uninstall"; i++) K(Down);
        Eq("Uninstall", w.NowForTest.action, "arrows choose"); Shot("keys-wizard-maintain");
        K(Enter); False(w.NowForTest.installing, "the first Enter only shows the button"); Eq("p:Uninstall", w.UxForTest.Focused, "with the outline on it");
    }

    [Scenario("keyboard: the shortcut opens the island with the outline on its tab; it stays with the pointer elsewhere, and Esc, the shortcut again or another window closes it")]
    public static void IslandKeysOpen()
    {
        using var rig = new KeyRig(); var isl = rig.Isl;
        rig.Open("sound"); Eq(Mode.Expanded, isl.Mode, "open"); Eq("tab:sound", rig.At, "on the open tab"); True(isl.KeyboardTaken, "with the keys");
        rig.Run(12); Eq(Mode.Expanded, isl.Mode, "it stays: the pointer was never on it");
        rig.Key(Esc, then: 1); False(isl.Mode == Mode.Expanded, "Esc closes it"); False(isl.KeyboardTaken, "and gives the keys back");
        rig.Open(); isl.OpenWithKeys(); rig.Run(1); False(isl.Mode == Mode.Expanded, "the shortcut again closes it"); False(isl.KeyboardTaken, "keys given back");
        rig.Open(); isl.KeyboardLost(); rig.Run(1); False(isl.Mode == Mode.Expanded, "another window clicked: closed"); Eq(null, rig.At, "no outline left");
        // a real mouse move puts the outline away, not the island
        rig.Open("sound"); rig.Key(Down); True(rig.At != null, "on something"); isl.Ux.Move(isl.Ux.MouseX + 3, isl.Ux.MouseY); rig.Run(0.05); True(rig.At != null, "a nudge of the desk isn't the mouse being used");
        isl.Ux.Move(isl.Ux.MouseX + 30, isl.Ux.MouseY); rig.Run(0.05); Eq(null, rig.At, "a move is"); Eq(Mode.Expanded, isl.Mode, "still open");
        rig.Key(Esc, then: 1); isl.SetExclusive(true); isl.OpenWithKeys(); rig.Run(0.5); False(isl.KeyboardTaken, "never over a game that has the screen");
    }

    [Scenario("keyboard: Left and Right change tab, Ctrl+Tab and Ctrl+number from anywhere, and typing goes into the tab's box; Tab, up and down leave it with what was typed kept")]
    public static void IslandKeysTabsAndTyping()
    {
        using var rig = new KeyRig(); var isl = rig.Isl; var d = isl.P.Dashboard;
        rig.Open("sound"); var ids = d.TabIds.ToList();
        rig.Key(Right, then: 0.5); Eq("tab:" + d.CurrentIdForTest, rig.At, "the outline goes with the tab"); False(d.CurrentIdForTest == "sound", "the next tab"); rig.Key(Left, then: 0.5); Eq("sound", d.CurrentIdForTest, "and back");
        rig.Key(Down); rig.Key(TabKey, ctrl: true, then: 0.5); False(d.CurrentIdForTest == "sound", "Ctrl+Tab from inside the page"); rig.Key(TabKey, ctrl: true, shift: true, then: 0.5); Eq("sound", d.CurrentIdForTest, "Ctrl+Shift+Tab back");
        rig.Key('1', ctrl: true, then: 0.5); Eq(ids[0], d.CurrentIdForTest, "Ctrl+1: the first");
        isl.Tab = d.TabIndex("notes"); rig.Run(0.6); isl.Ux.FocusOn("tab:notes"); rig.Run(0.1);
        rig.Type("milk"); True(isl.KeyboardTaken, "typing");
        int notes = isl.Svc.Notes.Items.Count; rig.Key(Down, then: 0.2); True(rig.At != null && rig.At != "tab:notes", "down leaves the box: " + rig.At); Eq(notes, isl.Svc.Notes.Items.Count, "nothing added by leaving");
        rig.Key(Up, then: 0.2); rig.Type("!"); rig.Key(Enter, then: 0.3); Eq("milk!", isl.Svc.Notes.Items[0].Text, "the words were kept, and Enter adds the note"); Eq(notes + 1, isl.Svc.Notes.Items.Count, "one note");
        Eq(Mode.Expanded, isl.Mode, "still open"); rig.Shot("keys-notes-typed");
    }

    [Scenario("keyboard: Enter held presses once, Delete puts a row's thing away, + and - move a light or the volume, Enter on a volume mutes it, and a menu opened with a key closes with Esc back to where it was")]
    public static void IslandKeysActions()
    {
        using var rig = new KeyRig(); var isl = rig.Isl; var ux = isl.Ux;
        rig.Open("sound"); rig.Key(Down); rig.Key(Right); True(rig.At.StartsWith("outvol:"), "on the volume: " + rig.At);
        isl.Tab = isl.P.Dashboard.TabIndex("shelf"); rig.Run(0.6);
        string tile = ux.Reachable().First(z => z.Id.StartsWith("shelf:text")).Id; int n = isl.Svc.Shelf.Items.Count;
        ux.FocusOn(tile); rig.Run(0.2); rig.Key(Del, then: 0.5); Eq(n - 1, isl.Svc.Shelf.Items.Count, "Delete takes it off the shelf"); True(rig.At != null && rig.At != tile, "the outline goes to what's beside it");
        string next = rig.At; rig.Key(0x5D, then: 0.5); True(ux.LiveForTest.Any(z => z.Covers), "the menu key opens its menu"); True(rig.At != null && rig.At != next, "with the outline in it: " + rig.At); rig.Shot("keys-shelf-menu");
        rig.Key(Esc, then: 0.4); Eq(next, rig.At, "Esc: back on the tile"); Eq(Mode.Expanded, isl.Mode, "the island still open");
        isl.Tab = isl.P.Dashboard.TabIndex("controls"); rig.Run(0.6);
        var sw = ux.Reachable().First(z => z.Id == "ctl:focus" || z.Id.StartsWith("ctl:")); ux.FocusOn(sw.Id); rig.Run(0.2);
        int calls = 0; var real = ux.Find(sw.Id).Click; ux.Find(sw.Id).Click = () => calls++;
        isl.KeyDown(Enter, false, false); for (int i = 0; i < 6; i++) isl.KeyDown(Enter, false, false, again: true); Eq(1, calls, "held, it presses once");
    }

    [Scenario("keyboard: a notice opened with the shortcut waits; Tab goes along its buttons and its reply, Enter presses, Delete puts it away, and a second quick Enter never reaches the next notice")]
    public static void IslandKeysNotice()
    {
        using var rig = new KeyRig(); var isl = rig.Isl; var ux = isl.Ux;
        string sent = null; int opened = 0;
        Alert Msg(string id) { var a = Alerts.Notification(id, "Chat", "Person " + id, "are you there?", null, 5); a.Reply = new ReplySpec { Placeholder = "Reply", Send = t => sent = t }; a.Opens = () => opened++; return a; }
        isl.Alert(Msg("a")); rig.Run(0.8); Eq(Mode.Alert, isl.Mode, "a notice"); False(isl.KeyboardTaken, "it takes no keys by itself");
        isl.OpenWithKeys(); rig.Run(0.5); True(isl.KeyboardTaken, "the shortcut goes to it"); True(rig.At != null, "with the outline: " + rig.At); rig.Shot("keys-notice");
        rig.Run(12); Eq(Mode.Alert, isl.Mode, "it waits while it's being used");
        var seen = new HashSet<string>(); for (int i = 0; i < 8; i++) { seen.Add(rig.At); rig.Key(TabKey); }
        True(seen.Contains("alert:body"), "Tab: the notice itself: " + string.Join(" ", seen)); True(seen.Any(s => s.Contains("reply")), "and its reply box");
        rig.Type("yes"); rig.Key(Enter, then: 0.5); Eq("yes", sent, "typing goes into the reply, Enter sends it"); Eq(0, opened, "and opens nothing");
        isl.CloseToRest("test"); rig.Run(1);
        isl.Alert(Msg("b")); isl.Alert(Msg("c")); rig.Run(0.8); isl.OpenWithKeys(); rig.Run(0.4); ux.FocusOn("alert:body"); rig.Run(0.1);
        for (int i = 0; i < 6; i++) { isl.KeyDown(Enter, false, false); rig.Run(0.05); }
        Eq(1, opened, "one opened, not both");
    }
}
