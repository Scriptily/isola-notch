using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;
using Isola.Shell;

namespace Isola.Tests;

public static partial class Scenarios
{
    [Scenario("sent off by hand, the island goes quiet too: its chime, its ringing and the voice stop, a notice is dismissed, a call stays to be answered without ringing again; making room for typing stops nothing")]
    public static void AsideGoesQuiet()
    {
        using var r = new DeskRig(); var on = new List<string>(); var off = new List<string>(); int quiet = 0; var away = new List<string>();
        r.Isl.SoundOn = a => on.Add(a.Kind); r.Isl.SoundOff = a => off.Add(a.Kind); r.Isl.SentAway = () => quiet++; r.Isl.PutAway = k => away.Add(k);
        r.Isl.Alert(Msg("q1", 6)); r.Step(0.5); r.OnIsland(); r.Step(0.2); Eq(0, quiet, "nothing yet"); r.TapCtrl();
        True(r.Isl.IsAside && quiet == 1 && off.Contains("notification"), "a notification being read out: quiet at once"); r.Step(0.5); r.Away(); r.Step(1);
        True(r.Out && r.Isl.Mode == Mode.Rest && r.Isl.CurrentAlert == null, $"and it isn't back with the island ({r.Isl.Mode})"); True(away.Count == 1, "it counts as dismissed");
        r.OnIsland(); r.Shake(160); True(r.Isl.IsAside && quiet == 2, "a shake as well, with nothing showing: the voice may still be on one that has left"); r.Away(); r.Step(1.5);

        on.Clear(); off.Clear(); r.Isl.Alert(Alerts.Call("c1", "Sam", null, () => { }, () => { }, null)); r.Step(0.5); r.OnIsland(); r.Step(0.1); r.TapCtrl(); r.Step(0.3);
        True(off.Contains("call") && quiet == 3, "a call stops ringing"); r.Away(); r.Step(1.2); True(r.Out && r.Isl.CurrentAlert?.Kind == "call", "and is back to be answered");
        r.Isl.SetStrip(true, false, ""); r.Step(1); r.Isl.SetStrip(false, false, ""); r.Step(1); Eq(1, on.Count(k => k == "call"), "without ringing again, wherever it moves"); r.Isl.EndTransient("declined"); r.Isl.DismissAlert("c1"); r.Step(1);

        r.Isl.SetStrip(true, false, ""); r.Step(1); r.Isl.Alert(Msg("q2", 6)); r.Step(0.5); True(r.Isl.UnderAlert != null, "a notification under the strip"); off.Clear(); r.OnIsland(); r.Step(0.1); r.TapCtrl(); True(off.Contains("notification") && quiet == 4, "quiet too"); r.Away(); r.Step(1.2); True(r.Out && r.Isl.UnderAlert == null, "and gone"); r.Isl.SetStrip(false, false, ""); r.Step(1);

        off.Clear(); r.Isl.Alert(Msg("q3", 6)); r.Step(0.3); r.Isl.CaretAt(new Box(330, 16, 1, 18), 10); r.Step(1); True(quiet == 4 && off.Count == 0, "typing near it stops nothing");
    }

    [Scenario("what was copied says which app it's from: matched by when, kept with the history and the pins, not lost when Isola puts it back, and never a guess")]
    public static void ClipFromApp()
    {
        ClipFrom chrome = new("Google Chrome", @"C:\Apps\chrome.exe"), notes = new("Notes", @"C:\Apps\notes.exe");
        // whose window it was
        string Path(uint p) => p switch { 4 => @"C:\Apps\WindowsTerminal.exe", 1 => @"C:\Apps\sample.exe", 2 => @"C:\Windows\System32\svchost.exe", 3 => @"C:\Windows\System32\RuntimeBroker.exe", _ => null };
        Eq("sample", ClipSources.Of(1, Path, () => 9)?.Name, "the app that has the clipboard"); Eq(null, ClipSources.Of(2, Path, () => 1), "Windows putting one back"); Eq("sample", ClipSources.Of(3, Path, () => 1)?.Name, "a Store app's helper: the app in front");
        Eq("WindowsTerminal", ClipSources.Of(0, Path, () => 4)?.Name, "a tool with no window, run in a terminal"); Eq(null, ClipSources.Of(0, Path, () => 1), "one in the background, not put down to the app in front"); Eq(null, ClipSources.Of(0, Path, () => 0), "a picture with no window"); Eq(null, ClipSources.Of(7, Path, () => 1), "one that can't be looked into isn't guessed at"); True(ClipSources.Own == ClipSources.Of((uint)Environment.ProcessId, Path, () => 1), "Isola");
        Eq("File Explorer", ClipSources.Tidy("Windows Explorer"), "as it's called now"); Eq("Notepad", ClipSources.Tidy("Notepad.exe"), "no .exe");
        // by when
        var t = new DateTime(2026, 5, 4, 10, 0, 0); var s = new ClipSources(); s.Note(t, chrome); s.Note(t.AddSeconds(0.8), notes); s.Note(t.AddSeconds(20), null);
        Eq(chrome, s.At(t.AddSeconds(0.1)), "the first"); Eq(notes, s.At(t.AddSeconds(0.9)), "the next, right after"); Eq(null, s.At(t.AddSeconds(10)), "before Isola was there to see"); Eq(null, s.At(t.AddSeconds(20.1)), "one that couldn't be told");

        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "isola-from-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(dir);
        try
        {
            uint seq = 1; string clip = ""; ClipFrom by = chrome; var now = t;
            ClipboardHistory New() => new() { Sequence = () => seq, Reader = () => clip, TextWriter = x => { clip = x; seq++; return true; }, Copier = () => by, Today = () => now };
            var clock = new FakeClock(); var was = Ui.Clock; Ui.Clock = clock;
            try
            {
                var h = New(); void Copy(string x, ClipFrom f) { now = now.AddSeconds(30); clip = x; by = f; seq++; h.OnUpdate(); for (int i = 0; i < 30; i++) { clock.Advance(0.02); Ui.RunTimers(); Ui.Drain(); } }
                Copy("one", chrome); Copy("two", notes); Copy("three", null);
                Eq("three:,two:Notes,one:Google Chrome", string.Join(',', h.Items.Select(i => i.Text + ":" + i.From?.Name)), "each its own");
                var pins = new ClipPins(System.IO.Path.Combine(dir, "pins.json")); pins.Toggle(h.Items[2]); h.PinFrom = i => pins.Find(i)?.From;
                Eq(chrome, ClipPins.AsItem(new ClipPins(System.IO.Path.Combine(dir, "pins.json")).Items[0]).From, "a pin, read again");
                Copy("two", ClipSources.Own); Eq("Notes", h.Items[0].From?.Name, "put back by Isola: still from Notes"); h.Items.Clear(); Copy("one", ClipSources.Own); Eq("Google Chrome", h.Items[0].From?.Name, "a pin put back"); Copy("shot", ClipSources.Own); Eq("Isola", h.Items[0].From?.Name, "made in Isola");
                Copy("one", notes); Eq("Notes", h.Items[0].From?.Name, "copied again somewhere else: from there now");

                var kept = new ClipKept(System.IO.Path.Combine(dir, "kept")); kept.Save(h.Items); kept.Flush(3000); var back = kept.Read(); Eq(notes, back[0].From, "kept through a restart");
                var fresh = new ClipItem { Id = "w1", Kind = "text", Text = "one", At = now }; Eq(notes, h.Merge(new() { fresh }, back, null)[0].From, "Windows' list, read anew, is told");
            }
            finally { Ui.Clock = was; }
        }
        finally { Directory.Delete(dir, true); }

        using var r = new ClipRig(new ClipItem[] { new() { Id = "a", Kind = "text", Text = "Thursday works. I'll book the room for ten.", At = DateTime.Now.AddMinutes(-3), From = chrome }, new() { Id = "b", Kind = "image", Text = "Image", Image = ClipRig.Picture(640, 360, 0x24507a, 0xf2c14e), At = DateTime.Now.AddMinutes(-9), From = new("An Application With A Very Long Name Indeed, Professional Edition", null) }, new() { Id = "c", Kind = "text", Text = "Invoice 2041", At = DateTime.Now.AddHours(-1) } });
        string asked = null; r.View.AppIcon = (c, p) => { asked = p; return null; };
        r.Key(0x27); r.Step(0.5); Eq(chrome.Path, asked, "its details show the app"); r.Shot("from"); r.Key(0x25); r.Step(0.5); asked = null; r.Key(0x28); r.Key(0x27); r.Step(0.5); r.Shot("from-long"); Eq(null, asked, "a name alone"); r.Key(0x25); r.Key(0x28); r.Key(0x27); r.Step(0.5); r.Shot("from-none"); Eq(null, asked, "nothing where it isn't known");
    }

    [Scenario("a window kept to its screen draws once a refresh, however many messages come by meanwhile; with no refresh told of, when its swap chain can take a frame")]
    public static void OnceARefresh()
    {
        var p = new ScreenPace(); True(p.May(1, () => true), "just moving: at once"); int n = 0;
        for (int i = 0; i < 100; i++) { double at = 2 + i / 144.0; p.Refreshed(at); for (int m = 0; m < 5; m++) if (p.May(at + m * 0.001, () => true)) n++; } Eq(100, n, "a hundred refreshes, five looks at each");
        False(p.May(2 + 99 / 144.0 + 0.04, () => true), "the next refresh is on its way"); True(p.May(3.5, () => true), "none told of lately: the swap chain's word"); False(p.May(3.6, () => false), "which can be no"); p.Ready(); True(p.May(3.7, () => false), "its own signal was waited for");
    }

    [Scenario("the frame log: pauses between keys aren't missed refreshes, real gaps while moving are, and each key's wait counts from the key")]
    public static void FrameLogCounts()
    {
        var f = new FrameLog("test"); double p = 1 / 60.0;
        for (int i = 0; i < 10; i++) { f.Asked(1 + i * 0.07); f.Drew(1 + i * 0.07 + 0.004, p, 2); f.Still(1 + i * 0.07 + 0.01); }
        Eq((10, 0, 0), (f.ForTest.Frames, f.ForTest.Gaps, f.ForTest.Late), "ten keys, one frame each"); Near(0.006, f.ForTest.Longest, 0.0005, "drawn 6 ms after each");
        for (int i = 0; i < 5; i++) f.Drew(2 + i * p, p, 2); f.Drew(2 + 7 * p, p, 2); Eq((16, 5, 1), (f.ForTest.Frames, f.ForTest.Gaps, f.ForTest.Late), "moving: one gap too long");
    }

    [Scenario("scrolling the clipboard panel and a full window switcher: each notch glides to its place and never swings past it, and the arrow keys go at once")]
    public static void ScrollsGlide()
    {
        var many = Enumerable.Range(0, 24).Select(i => new ClipItem { Id = "n" + i, Kind = "text", Text = "Item " + i, At = DateTime.Now.AddMinutes(-i) });
        using var r = new ClipRig(many); var p = r.Panel; float last = 0; int moves = 0;
        void Wheel(int d) { r.View.Ux.Move(p.CX, p.Bottom - 120); r.View.Ux.WheelAt(p.CX, p.Bottom - 120, d, false, r.Clock.Now); }
        for (int k = 0; k < 3; k++) { Wheel(-120); for (int i = 0; i < 4; i++) { r.Step(0.016); float v = r.View.Ux.AnimValue("scroll"); True(v >= last - 0.01f, "always on its way down"); if (v > last + 0.5f) moves++; last = v; } }
        True(moves >= 10, $"a little every frame ({moves})"); float most = 0; for (int i = 0; i < 60; i++) { r.Step(0.016); most = Math.Max(most, r.View.Ux.AnimValue("scroll")); } Near(3 * ClipView.Notch, most, 0.6, "three notches, not a pixel past");

        using var s = new SwitchRig(70, scale: 1); var y = s.View.TopForTest; Eq(0f, y.drawn, "at the top");
        s.View.Ux.Move(s.Panel.CX, s.Panel.CY); s.View.Ux.WheelAt(s.Panel.CX, s.Panel.CY, -120, false, s.Clock.Now); s.Step(0.016); y = s.View.TopForTest; True(y.drawn > 0.5f && y.drawn < y.to - 5, $"on its way, not there in one jump ({y.drawn} of {y.to})");
        for (int i = 0; i < 60; i++) { s.Step(0.016); True(s.View.TopForTest.drawn <= y.to + 0.1f, "not past it"); } Near(y.to, s.View.TopForTest.drawn, 0.1, "there");
        s.View.Key(new PanelKey(0x23, false, false, null)); s.Step(0.016); y = s.View.TopForTest; Near(y.to, s.View.TopForTest.drawn, 0.1, "End: at once"); True(y.to > 100, "far down");
    }
}
