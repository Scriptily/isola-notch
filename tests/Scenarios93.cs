using Isola.Services.Voice;
using System.Numerics;
using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;
using Isola.Shell;

namespace Isola.Tests;

public static partial class Scenarios
{
    [Scenario("the clipboard panel and the switcher's two layers draw on graphics devices of their own, never the island's: of two windows on one, the second waits out most of a refresh")]
    public static void DevicesApart()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true);
        True(ClipPanel.Device != Gfx.Main && !ClipPanel.Device.Borrowed, "the panel beside the island");
        True(WindowSwitcher.LowDevice != Gfx.Main && WindowSwitcher.HighDevice != Gfx.Main, "the switcher beside the island");
        True(WindowSwitcher.LowDevice != WindowSwitcher.HighDevice, "and its two layers beside each other: a scroll draws both");
        Eq(null, Gfx.On, "the island's has no name to keep pictures by"); Gfx.Enter(ClipPanel.Device); Eq(Gfx.Beside, Gfx.On, "the others do"); Gfx.Leave();
    }

    [Scenario("one picture shown by the island and by the clipboard panel, each on its own graphics device: both have it, and drawing one doesn't throw the other's away")]
    public static void PicturesOnTwoDevices()
    {
        using var isl = new Offscreen(100, 100); Gfx.Enter(ClipPanel.Device); using var panel = new Offscreen(100, 100); Gfx.Leave();
        byte[] png = ClipRig.Picture(40, 30, 0x24507a, 0xf2c14e); Vortice.Direct2D1.ID2D1Bitmap1 a = null, b = null;
        void Both()
        {
            isl.Draw(c => { a = Paint.Small(c, "two:devices", png); if (a != null) c.Image(a, new Box(0, 0, 40, 30), 1, 0); });
            Gfx.Enter(ClipPanel.Device); try { panel.Draw(c => { b = Paint.Small(c, "two:devices", png); if (b != null) c.Image(b, new Box(0, 0, 40, 30), 1, 0); }); } finally { Gfx.Leave(); }
        }
        for (int i = 0; i < 200 && (a == null || b == null); i++) { Both(); Thread.Sleep(5); Ui.Drain(); }
        True(a != null && b != null && !ReferenceEquals(a, b), "one each");
        var (a1, b1) = (a, b); for (int i = 0; i < 5; i++) Both(); True(ReferenceEquals(a, a1) && ReferenceEquals(b, b1), "kept, whichever draws next");
    }

    [Scenario("the line under the clipboard panel's tab runs from its icon to the end of its name, on every tab")]
    public static void TabLineFits()
    {
        using var r = new ClipRig();
        foreach (var (id, name) in new[] { (Glyphs.Emoji, "Emoji"), (Glyphs.Kaomoji, "Kaomoji"), (Glyphs.Symbol, "Symbols"), (ClipView.Clip, "Clipboard") })
        {
            r.View.Show(id); r.Step(1); var tab = r.View.Ux.Find("tab:" + id).Box; float x = (float)r.View.Ux.AnimValue("tab:x"), w = (float)r.View.Ux.AnimValue("tab:w"), text = 0;
            r.Off.Draw(c => text = c.Measure(name, 13, Vortice.DirectWrite.FontWeight.SemiBold).w);
            Near(tab.X + 12, x, 0.5, name + ": from its icon"); Near(tab.X + 36 + text, x + w, 1, name + ": to the end of its name");
        }
    }

    [Scenario("a browser with a video over the whole screen never has the screen to itself: Alt+Tab and the clipboard panel are Isola's over it from the first moment; a game is still watched first")]
    public static void BrowserSharesTheScreen()
    {
        int windows = 5; var x = new ExclusiveScreen { State = () => windows };
        Eq(ExclusiveScreen.Answer.No, x.Look(@"C:\Program Files\Google\Chrome\Application\chrome.exe", true, 100), "a video just put in fullscreen");
        Eq(ExclusiveScreen.Answer.Unsure, x.Look(@"C:\Games\new.exe", true, 101), "a game nobody has seen yet");
        windows = 3; Eq(ExclusiveScreen.Answer.Yes, x.Look(@"C:\Program Files\Google\Chrome\Application\chrome.exe", true, 102), "though if Windows says it has it, it has");
    }

    [Scenario("shaking the pill off with the pointer in its middle: five short quick strokes do, or a few longer ones with a short one among them; four short ones, slow ones, or a trembling hand don't")]
    public static void AsideWithSmallShake()
    {
        using var r = new DeskRig(); r.OnIsland(); r.Shake(26, 6, 0.09); True(r.Isl.IsAside, "short and quick, never leaving it"); r.Away(); r.Step(1.5); True(r.Out, "and back");
        r.OnIsland(); r.Shake(26, 5, 0.09); r.Away(); False(r.Isl.IsAside, "four of those aren't yet"); r.Step(1);
        r.OnIsland(); r.Shake(26, 12, 0.3); False(r.Isl.IsAside, "nor any number of them, slowly"); r.Isl.CloseToRest("test"); r.Away(); r.Step(1);
        r.OnIsland(); r.Shake(12, 14, 0.06); False(r.Isl.IsAside, "a hand that trembles"); r.Isl.CloseToRest("test"); r.Away(); r.Step(1);
        r.OnIsland(); r.To(548, 24, 0.12); r.To(400, 24, 0.12); r.To(500, 24, 0.12); r.To(445, 24, 0.1); True(r.Isl.IsAside, "three easy ones and a short one"); r.Away(); r.Step(1.5);
        r.To(-300, 24); r.Step(0.5); r.To(450, 24, 0.25); r.To(420, 24, 0.12); r.To(455, 24, 0.15); r.Step(0.2); False(r.Isl.IsAside, "coming to it and settling on it");
    }

    [Scenario("a fullscreen game that minimizes as it loses the keyboard doesn't close the switcher that took it, once and right after it opened; its card then shows its icon, and any other window coming forward still closes it")]
    public static void SwitchGameGaveWay()
    {
        True(WindowSwitcher.GaveWay(true, true, false, 0.05), "the game went away by itself"); False(WindowSwitcher.GaveWay(true, false, false, 0.05), "it's still there: another window came forward");
        False(WindowSwitcher.GaveWay(false, true, false, 0.05), "it was minimized before"); False(WindowSwitcher.GaveWay(true, true, true, 0.1), "once: never a tug of war over the keyboard"); False(WindowSwitcher.GaveWay(true, true, false, 5), "nor long after");
        using var r = new SwitchRig(4, SwitchRig.Three()); var game = r.Windows[0]; var screen = new Isola.Native.RECT(0, 0, 1920, 1080);
        True(r.View.Previews(r.Panel, screen, 1).Any(p => p.Key[0] == 'd' && p.Of == game), "on its desktop's card"); string was = r.View.UnderKey(r.Panel, false, 1);
        r.View.NowAway(game.Hwnd); True(game.Minimized, "put away"); False(r.View.Previews(r.Panel, screen, 1).Any(p => p.Key[0] == 'd' && p.Of == game), "no more"); True(was != r.View.UnderKey(r.Panel, false, 1), "and the layer with its icon is drawn again");
        Eq(4, r.View.Shown.Count, "still one to go to");
    }

    [Scenario("the whole clipboard panel, every tab and an item's details, and the switcher's layers, drawn on their own graphics devices with the island drawing in between: nothing made on one is drawn on another")]
    public static void PanelsOnTheirDevices()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true);
        T On<T>(Gfx.Lane lane, Func<T> make) { Gfx.Enter(lane); try { return make(); } finally { Gfx.Leave(); } }
        void At(Gfx.Lane lane, Action act) => On(lane, () => { act(); return 0; });
        string exe = Path.Combine(Environment.SystemDirectory, "notepad.exe"); var items = ClipRig.Some(); foreach (var i in items) i.From = new ClipFrom("Notepad", exe);
        using var own = new ClipRig(items); using var r = On(ClipPanel.Device, () => new ClipRig(items));
        int layers = 0;
        for (int round = 0; round < 3; round++)
            foreach (var tab in new[] { Glyphs.Emoji, Glyphs.Kaomoji, Glyphs.Symbol, ClipView.Clip })
            {
                At(ClipPanel.Device, () => { r.View.Show(tab); r.Step(0.1); }); own.View.Show(tab); own.Step(0.1);   // (the island's own list has the same pictures and icons)
                if (tab == ClipView.Clip) foreach (int key in new[] { 0x27, 0x25 }) { At(ClipPanel.Device, () => { r.Key(key); r.Step(0.2); }); own.Key(key); own.Step(0.2); Thread.Sleep(20); Ui.Drain(); }
            }
        using var low = On(WindowSwitcher.LowDevice, () => new SwitchRig(6, SwitchRig.Three())); using var high = On(WindowSwitcher.HighDevice, () => new SwitchRig(6, SwitchRig.Three()));
        for (int i = 0; i < 5; i++) { At(WindowSwitcher.LowDevice, () => { low.Step(0.05); layers++; }); At(WindowSwitcher.HighDevice, () => { high.Step(0.05); layers++; }); own.Step(0.02); }
        Eq(10, layers, "every frame drawn"); True(Gfx.On == null, "and the island's device is the one in use again");
    }

    [Scenario("shaking the eyes off without leaving the island: it goes before they take it for petting, at any width, also in the middle of petting; strokes at a petting pace never do it, however many, nor does a stroke past both sides now and then")]
    public static void AsideFromTheEyes()
    {
        using var r = new DeskRig(new Config { IdleFace = "eyes" }, song: false); r.Step(1); float half = r.Isl.Shape.W / 2; var face = r.Isl.P.Idle.Face;
        bool Liked() => face.Now is Feeling.Petted or Feeling.Tickled or Feeling.Adoring;
        foreach (var (reach, each) in new[] { (26f, 0.07), (26f, 0.1), (26f, 0.14), (half - 8, 0.1), (half - 8, 0.14), (half + 10, 0.12) })
        {
            r.OnIsland(); r.Step(0.3); bool petted = false; int n = 0;
            for (; n < 7 && !r.Isl.IsAside; n++) { r.To(450 + (n % 2 == 0 ? reach : -reach), 24, each); petted |= Liked(); }
            True(r.Isl.IsAside, $"{reach:0} to each side, {each} s a stroke: off"); False(petted, "and not petted on the way"); r.Away(); r.Step(2); True(r.Out, "back");
        }
        foreach (var (reach, each) in new[] { (26f, 0.2), (half - 8, 0.2), (half - 8, 0.27), (26f, 0.34) })
        {
            r.OnIsland(); r.Step(0.3); bool petted = false;
            for (int i = 0; i < 24; i++) { r.To(450 + (i % 2 == 0 ? reach : -reach), 24, each); petted |= Liked(); False(r.Isl.IsAside, $"{reach:0} to each side, {each} s a stroke: it stays"); }
            True(petted, "they like it"); r.Away(); r.Step(3);
        }
        // petted, with a stroke past both sides now and then
        r.OnIsland(); for (int i = 0; i < 30; i++) { float w = i % 6 < 2 ? half + 12 : half - 8; r.To(450 + (i % 2 == 0 ? w : -w), 24, 0.24); False(r.Isl.IsAside, "a stroke that goes past it"); } r.Away(); r.Step(3);
        // petted, then shaken
        r.OnIsland(); for (int i = 0; i < 10; i++) r.To(450 + (i % 2 == 0 ? 40 : -40), 24, 0.24); True(Liked(), "petted"); r.Shake(30, 8, 0.1); True(r.Isl.IsAside, "then shaken: off"); r.Away(); r.Step(2);
        r.OnIsland(); r.Step(0.3); for (int i = 0; i < 20; i++) r.To(450 + (i % 2 == 0 ? 12 : -12), 24, 0.06); False(r.Isl.IsAside, "a hand that trembles"); r.Away(); r.Step(1);
        using var no = new DeskRig(new Config { IdleFace = "eyes", AsideShake = false }, song: false); no.Step(1); no.OnIsland(); no.Shake(30, 10, 0.1); False(no.Isl.IsAside, "turned off in Settings");
    }

    [Scenario("frosted glass over games: off at first, so the clipboard panel and the switcher are solid over a game on their screen and frosted anywhere else, and the island's Sea glass goes solid; turned on, all of them stay frosted there")]
    public static void GlassOverGames()
    {
        var c = new Config(); False(c.GlassOverGames, "off at first");
        True(ClipPanel.Solid(c, true, 5, 5), "over a game"); False(ClipPanel.Solid(c, true, 5, 6), "the game is on the other screen"); False(ClipPanel.Solid(c, false, 5, 5), "no game");
        c.GlassOverGames = true; False(ClipPanel.Solid(c, true, 5, 5), "turned on");

        var was = SeaGlass.Effects; SeaGlass.Effects = () => true;
        try
        {
            foreach (bool strip in new[] { false, true })
            {
                var (isl, host, clock) = NewIsland(new Config { Theme = "glass", IdleFace = "eyes" }); isl.Svc.Perf = new PerfService(new FakePerf());
                using var off = new Offscreen(900, 220, 2); void Step(double s) { for (double t = 0; t < s; t += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
                Step(1); isl.GameOnScreen = isl.GameInFront = true; if (strip) isl.SetStrip(true, true, "Sample Game"); Step(1.5); string at = strip ? "the strip" : "the island";
                False(isl.GlassWanted, at + ": let go"); Eq(null, isl.Glass, "and solid");
                isl.Cfg.GlassOverGames = true; isl.ApplyConfig(isl.Cfg); Step(1); True(isl.GlassWanted, at + ": turned on, kept"); True(isl.Glass is { A: > 0.98f } g && Math.Abs(g.Box.W - isl.Shape.W) < 2, "under all of it");
                isl.Cfg.GlassOverGames = false; isl.ApplyConfig(isl.Cfg); Step(1); Eq(null, isl.Glass, "off again in the middle of it: solid");
            }
        }
        finally { SeaGlass.Effects = was; }

        using var rig = new SettingsRig(new Hub(), new Config { GameStrip = false }); rig.W.GoTo("Games"); rig.Frames(10); var z = rig.W.UxForTest.Find("t:gameglass");
        True(z?.Click != null, "in Settings, with the strip off too"); z.Click(); rig.Frames(3); True(rig.W.WorkForTest.GlassOverGames, "turned on"); rig.ScrollShot(z.Box.Y - 300, "settings-gameglass");
    }

    [Scenario("pinning in the switcher: up to three, first in the order they were pinned and the rest by last use; a quick Alt+Tab still goes back to the window before; a fourth is refused saying why; a pin goes with its window, and is there the next time it opens")]
    public static void SwitchPins()
    {
        using var r = new SwitchRig(7); var v = r.View; string Order() => string.Join(' ', v.Shown.Select(w => w.App));
        void Pin(int i) { var id = "win:" + (100 + i); var z = v.Ux.Find(id).Box; v.Ux.Move(z.CX, z.CY); r.Step(0.3); z = v.Ux.Find(id + ":pin").Box; v.Ux.Move(z.CX, z.CY); r.Step(0.05); v.Ux.Down(z.CX, z.CY); v.Ux.Up(z.CX, z.CY); r.Step(0.05); }
        Eq("Notes Browser Files Editor Player Mail Chat", Order(), "by last use"); Eq("Browser", r.Sel, "the one before");
        False(v.Ux.Find("win:105:pin") != null, "no pin until it's pointed at");
        Vector2 At(int i) { var z = v.Ux.Find("win:" + (100 + i)).Box; return new(z.CX, z.CY); }
        var was = At(5); Pin(5); Eq("Mail Notes Browser Files Editor Player Chat", Order(), "first"); Eq("Browser", r.Sel, "still on the same window"); var on = At(5); r.Step(0.6); var there = At(5);
        True(Vector2.Distance(on, was) < Vector2.Distance(there, was) && Vector2.Distance(there, was) > 100, "it slides there"); Eq(null, r.Last, "nothing else was done"); r.Shot("pinned-hover");
        Pin(3); Pin(6); r.Step(0.6); Eq("Mail Editor Chat Notes Browser Files Player", Order(), "in the order they were pinned"); r.Shot("pinned");
        Pin(1); Eq("Mail Editor Chat Notes Browser Files Player", Order(), "a fourth: no"); r.Shot("pinned-full");

        // the next time: Editor in front, Notes before it
        void Again(params int[] order) { r.Windows = order.Select(i => SwitchRig.Win(i)).ToList(); v.Open(r.Windows, r.Desks, 100 + order[0], false, false); v.Size(1280, 760); v.Ux.Leave(); r.Step(0.3); }
        Again(3, 0, 1, 2, 4, 5, 6); Eq("Mail Editor Chat Notes Browser Files Player", Order(), "still first"); Eq("Notes", r.Sel, "and Alt+Tab goes back to the window before");
        Again(0, 5, 3, 1, 2, 4, 6); Eq("Mail", r.Sel, "also when that one is pinned"); v.Step(false); Eq("Editor", r.Sel, "Tab goes on along the list"); r.Key('1'); Eq("go Mail", r.Last, "1 is the first pinned");
        // unpinned with its key, back to its place
        Again(0, 5, 3, 1, 2, 4, 6); r.Key(0x50, ctrl: true); Eq("Editor Chat Notes Mail Browser Files Player", Order(), "Ctrl+P lets it go"); Eq("Mail", r.Sel, "on it still"); r.Key(0x50, ctrl: true); Eq("Editor Chat Mail Notes Browser Files Player", Order(), "and pins it again, last of them");
        // typing finds the best first, pinned or not
        r.Type("fi"); Eq("Files", v.Shown[0].App, "typed: the best answer first"); v.Back();
        // closed: its pin goes with it, also while the switcher is open, and a new window isn't it, even with its number
        v.Refresh(w => w.App != "Chat"); Eq("Editor Mail Notes Browser Files Player", Order(), "closed here");
        Again(0, 1, 2, 3, 4, 6); Eq("Editor Notes Browser Files Player Chat", Order(), "Mail closed meanwhile, Chat open again");
        Again(0, 1, 2, 3, 4, 5, 6); Eq("Editor Notes Browser Files Player Mail Chat", Order(), "Mail open again: a new window, not pinned");
        r.Windows = Enumerable.Range(0, 5).Select(i => SwitchRig.Win(i)).ToList(); r.Windows[3].Pid = 77; v.Open(r.Windows, r.Desks, 100, false, false); Eq("Notes Browser Files Editor Player", Order(), "another program's window with the same number");
    }

    [Scenario("announcing from social apps: a name by itself on TikTok is a message, a like, a post or a live there isn't, and on X or YouTube it's something new from them; a name from any other app is never its news")]
    public static void SpokenSocial()
    {
        var en = new[] { Voices.Of("serena") }; string W(string app, string title, string body = "", string read = "title", int turn = 0) => Wording.Of(app, title, body, read, en, turn).text;
        for (int i = 0; i < 6; i++) { string t = W("TikTok", "Sam", "", "title", i); True(t.Contains("messaged you on TikTok") || t.Contains("essage from Sam on TikTok"), t); t = W("Steam", "Nova", "", "title", i); Eq("From Steam: Nova.", t, "a name isn't news"); }
        Eq("Sam on TikTok says: see you at ten.", W("TikTok", "Sam", "see you at ten", "message"), "what it says"); True(W("TikTok", "Sam", "see you at ten").EndsWith("on TikTok."), "or only who");
        foreach (var body in new[] { "liked your video", "Started following you.", "is live now", "posted a new video" }) Eq("New from Sam on TikTok.", W("TikTok", "Sam", body), body);
        Eq("New from Sam on Instagram. liked your photo.", W("Instagram", "Sam", "liked your photo", "message"), "with what it was");
        Eq("New from Example Channel on YouTube.", W("YouTube", "Example Channel", "A new video about birds"), "a channel"); Eq("New from Sam on X.", W("X", "Sam", "hello"), "a post or a message: Isola can't tell");
        False(W("TikTok", "123456").Contains("number"), "a name in digits is no phone number"); True(W("Xbox", "Sam", "", "title", 0) == "From Xbox: Sam.", "Xbox isn't X"); Eq("From TikTok: Your weekly recap is here.", W("TikTok", "Your weekly recap is here"), "no name: its title");
        foreach (var l in Voices.Languages) { var p = Phrases.In(l.Id).New; True(p.Contains("{0}") && p.Contains("{1}"), l.Id); }
    }

    [Scenario("the thread everything moves on goes before ordinary work, so a busy processor doesn't make the island jerk, but not over a game")]
    public static void MovesBeforeWork() { Eq(ThreadPriority.AboveNormal, App.App.Rank(false), "as usual"); Eq(ThreadPriority.Normal, App.App.Rank(true), "the game comes first"); }
}
