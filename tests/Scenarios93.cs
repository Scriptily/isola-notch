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

    [Scenario("Sea glass under the strip's song or notice too, in the notch style and the pill: in its shape, coming and going with it, its body as see-through as the strip's, no darker line where they meet; solid without the glass")]
    public static void GlassUnderStrip()
    {
        var was = SeaGlass.Effects; SeaGlass.Effects = () => true;
        try
        {
            foreach (var style in new[] { "notch", "pill" })
            {
                var (isl, host, clock) = NewIsland(new Config { Theme = "glass", Style = style, GlassOverGames = true, Glow = false, StripItems = new() { "time" } }); isl.Svc.Perf = new PerfService(new FakePerf());
                using var off = new Offscreen(900, 220, 2); void Step(double s) { for (double t = 0; t < s; t += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
                byte Alpha(float x, float y) => off.Pixels(220)[((int)(y * 2) * 1800 + (int)(x * 2)) * 4 + 3];
                Step(1); isl.GameOnScreen = isl.GameInFront = true; isl.SetStrip(true, true, "Sample Game"); Step(1.5); Eq(null, isl.GlassUnder, style + ": nothing under it, no glass there");
                isl.Alert(new Alert { Key = "n", Kind = "notification", Title = "Sam", Subtitle = "Ready when you are", Seconds = 8 });
                int seen = 0; bool grew = false; float last = 0;
                for (int i = 0; i < 90; i++)
                {
                    Step(1 / 60.0); if (isl.GlassUnder is not { } g) continue; var u = isl.UnderBoxForTest; seen++;
                    True(Math.Abs(g.Box.X - u.X) < 0.1 && Math.Abs(g.Box.W - u.W) < 0.1 && Math.Abs(g.Box.Y - u.Y) < 0.1, $"{style}: with it, frame {i}"); Eq(style == "notch", g.Notch, style + ": its shape");
                    float now = style == "notch" ? g.Box.H : g.A; grew |= last > 0 && now > last + 0.001f; last = now;
                }
                True(seen > 40 && grew, $"{style}: comes in with it ({seen})"); True(isl.GlassUnder is { A: > 0.98f } h && Math.Abs(h.Box.H - isl.UnderBoxForTest.H) < 1, style + ": there");
                var b = isl.UnderBoxForTest; var strip = isl.Shape; Shot61(isl, "glass-under-" + style, 900, 130);
                byte under = Alpha(b.Right - 14, b.CY), over = Alpha(strip.X + 24, strip.CY); True(over is > 100 and < 190, $"the strip is see-through ({over})"); True(Math.Abs(under - over) < 12, $"{style}: and so is what's under it ({under}, the strip {over})");
                if (style == "notch") for (float y = strip.Bottom - 2; y < strip.Bottom + 3; y += 0.5f) True(Alpha(b.X + 40, y) < over + 14, $"no darker line where they meet (at {y - strip.Bottom:0.0}: {Alpha(b.X + 40, y)}, {over})");
                isl.Cfg.GlassOverGames = false; isl.ApplyConfig(isl.Cfg); Step(1); Eq(null, isl.GlassUnder, style + ": turned off: none"); if (isl.UnderBoxForTest.W > 0) True(Alpha(isl.UnderBoxForTest.Right - 14, isl.UnderBoxForTest.CY) > 250, style + ": and solid");
            }
        }
        finally { SeaGlass.Effects = was; }
    }

    [Scenario("Settings opened from the island: it closes once Settings has drawn its first page, not while that's being made, and all the same if that never comes; opened again while it's there, at once")]
    public static void SettingsThenClose()
    {
        var (isl, host, clock) = NewIsland(); isl.Expand(); clock.Advance(1, isl); host.OnSettings = () => isl.SettingsComing = true;
        isl.OpenSettings(); clock.Advance(0.1, isl); Eq(1, host.SettingsOpened, "asked for at once"); Eq(Mode.Expanded, isl.Mode, "its page is being drawn: the island holds still"); isl.SettingsShown(); Eq(Mode.Rest, isl.Mode, "it's there: closes");
        isl.SettingsShown(); isl.Expand(); clock.Advance(1, isl); isl.SettingsShown(); Eq(Mode.Expanded, isl.Mode, "another's first frame has nothing to do with it");
        isl.OpenSettings(); clock.Advance(0.6, isl); Eq(Mode.Rest, isl.Mode, "never told: closes all the same");
        host.OnSettings = () => { }; isl.Expand(); clock.Advance(1, isl); isl.OpenSettings(); Eq(Mode.Rest, isl.Mode, "Settings is there already: at once");
    }

    [Scenario("pinning in the switcher: up to three, first in the order they were pinned and the rest by last use; Alt+Tab starts on the window you were in before, wherever it's listed; a fourth is refused saying why; a pin goes with its window, and is there the next time it opens")]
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
        Again(3, 0, 1, 2, 4, 5, 6); Eq("Mail Editor Chat Notes Browser Files Player", Order(), "still first"); Eq("Notes", r.Sel, "the one before, though it's not pinned");
        Again(0, 5, 3, 1, 2, 4, 6); Eq("Mail", r.Sel, "also when that one is pinned"); v.Step(false); Eq("Editor", r.Sel, "Tab goes on along the list"); r.Key('1'); Eq("go Mail", r.Last, "1 is the first pinned");
        True(r.Off.Pixels(1).Length > 0, "drawn"); var pin = v.Ux.Find("win:103").Box; r.Step(0.3);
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

    /// <summary>A desk where Alt+Tab is pressed as a person does: the switcher's own list, order and choice, and its own record of what was used when.</summary>
    sealed class AltTabbing : IDisposable
    {
        public readonly SwitchRig R; readonly OpenWindows used = new(); readonly int count; nint on;
        public AltTabbing(int windows, params int[] pinned)
        {
            R = new SwitchRig(count = windows);
            for (int i = windows; i-- > 0;) used.Came(100 + i);
            on = 100; foreach (int p in pinned) { Open(); int left = 50; while (R.View.Selected.Hwnd != 100 + p && left-- > 0) R.View.Step(false); R.Key(0x50, ctrl: true); R.View.Back(); }
            R.Clock.Advance(5);
        }
        public string On => SwitchRig.Win((int)on - 100).App;
        public string List => string.Join(' ', R.View.Shown.Select(w => w.App));
        void Open(bool back = false)
        {
            used.Came(on); R.Windows = OpenWindows.InOrder(Enumerable.Range(0, count).Select(i => SwitchRig.Win(i)), used.RecentForTest, w => w.Hwnd, _ => false);
            R.View.Open(R.Windows, R.Desks, on, false, back); R.View.Size(1280, 760);
        }
        /// <summary>Alt+Tab, <paramref name="tabs"/> more with Alt held, and let go; <paramref name="after"/> seconds since the last.</summary>
        public string Press(double after, int tabs = 0, bool back = false, double held = 0.1)
        {
            R.Clock.Advance(after); Open(back); for (int i = 0; i < tabs; i++) R.View.Step(back); R.Clock.Advance(held);
            var w = R.View.Selected; R.View.Go(); Eq("go " + w.App, R.Last, "gone to"); used.Went(w.Hwnd, R.View.Before); used.Came(w.Hwnd); on = w.Hwnd; return On;
        }
        /// <summary>Another window clicked, on the desktop itself.</summary>
        public void Click(int i) { R.Clock.Advance(3); on = 100 + i; used.Came(on); }
        public string Presses(int n, double after) => string.Join(' ', Enumerable.Range(0, n).Select(_ => Press(after)));
        public void Dispose() => R.Dispose();
    }

    const double Tapping = 0.35, Working = 6;

    [Scenario("Alt+Tab, pinned or not: one press goes back to the window before and the next one returns; pressed quickly in a row with windows pinned it goes along the list card by card, all of them, and the cards stay put; without, there and back as ever")]
    public static void SwitchPinsRound()
    {
        void Is(string expected, string got, string why) { Console.WriteLine($"    {why}: {got}"); Eq(expected, got, why); }
        using (var a = new AltTabbing(6)) { Is("Browser Notes Browser Notes", a.Presses(4, Working), "6 windows, none pinned, now and then"); Is("Browser Notes Browser Notes", a.Presses(4, Tapping), "6 windows, none pinned, quickly"); Is("Editor", a.Press(Working, 2), "held, two more Tabs"); Is("Notes Editor", a.Presses(2, Working), "then now and then"); }
        using (var a = new AltTabbing(6, 5, 3))
        {
            a.Press(Working); Is("Mail Editor Notes Browser Files Player", a.List, "6 windows, Mail and Editor pinned: the list");
            Is("Notes Browser Notes Browser", a.Presses(4, Working), "now and then"); a.Click(5); a.Click(3); Is("Mail Editor Mail", a.Presses(3, Working), "between the two pinned, now and then"); a.Click(0); a.Click(5);
            a.Click(3); Is("Mail Editor Notes Browser Files Player Mail Editor", a.Presses(8, Tapping), "quickly, from Editor"); Is("Mail Editor", a.Presses(2, Working), "and then now and then");
        }
        using (var a = new AltTabbing(3, 0, 1)) { a.Click(1); a.Click(0); Is("Browser Files Notes Browser Files Notes", a.Presses(6, Tapping), "3 windows, two pinned, quickly"); }
        using (var a = new AltTabbing(2, 1)) { Is("Browser Notes Browser Notes", a.Presses(4, Tapping), "2 windows, one pinned, quickly"); Is("Browser Notes", a.Presses(2, Working), "now and then"); }
        using (var a = new AltTabbing(1)) Is("Notes Notes", a.Presses(2, Tapping), "one window");
        using (var a = new AltTabbing(6, 5, 3, 4))
        {
            a.Click(5); a.Click(0); Is("Mail", a.Press(Working), "three pinned, from Notes"); Is("Editor Player Notes", a.Presses(3, Tapping), "and quickly on"); Is("Notes", a.On, "round to where it began");
            a.Click(5); a.Click(0); a.Press(Working); a.Presses(2, Tapping); Is("Player", a.On, "stopped at the third"); Is("Notes Player", a.Presses(2, Working), "now and then: back to where the row began, not to one passed through");
            a.Click(0); a.Click(5); a.Press(Working, 2); Is("Mail", a.Press(Tapping), "one picked by hand, pressed again at once: back, not on");
            a.Click(5); a.Click(0); a.Presses(3, Tapping); Is("Player", a.On, "forward"); Is("Editor Mail", a.Press(Tapping, back: true) + " " + a.Press(Tapping, back: true), "with Shift, back along the list");
        }
    }

    [Scenario("Alt+Tab with 2 to 12 windows and none to three pinned, thousands of presses quick and slow, held, with Shift and with clicks between: always where the rules say, and never a window that can't be reached")]
    public static void SwitchSimulated()
    {
        int presses = 0;
        foreach (int n in new[] { 2, 3, 5, 8, 12 })
            foreach (int p in new[] { 0, 1, 2, 3 })
            {
                if (p > n) continue; string at = $"{n} windows, {p} pinned"; var pins = Enumerable.Range(0, p).Select(i => n - 1 - i).ToArray(); string App(int i) => SwitchRig.Win(i).App;
                using (var a = new AltTabbing(n, pins))
                {
                    // quickly: every window once, in the order they're listed, and the list doesn't change
                    a.Press(Working); string list = a.List, from = a.On; var l = list.Split(' ').ToList(); Eq(string.Join(' ', pins.Select(App)), string.Join(' ', l.Take(p)), at + ": pinned ones first");
                    for (int i = 1; i <= n; i++)
                    {
                        string went = a.Press(Tapping); presses++;
                        if (p > 0) { Eq(l[(l.IndexOf(from) + i) % n], went, $"{at}: quick press {i} is one card along"); Eq(list, a.List, at + ": the cards stay"); }
                        else Eq(i % 2 == 0 ? from : App(0), went, at + ": there and back");
                    }
                }
                using (var a = new AltTabbing(n, pins))
                {
                    // anything, against the rules written down once more: what was used, last first
                    var rnd = new Random(n * 10 + p); var used = Enumerable.Range(0, n).Select(App).ToList(); var pinned = pins.Select(App).ToList(); List<string> held = null; bool row = false;
                    for (int i = 0; i < 400; i++)
                    {
                        if (rnd.Next(6) == 0) { int k = rnd.Next(n); a.Click(k); used.Remove(App(k)); used.Insert(0, App(k)); row = false; continue; }
                        bool quick = rnd.Next(2) == 0, back = rnd.Next(5) == 0; int tabs = rnd.Next(3) == 0 ? rnd.Next(1, n + 1) : 0; presses++;
                        bool on = row && quick && p > 0; if (!on) held = used.ToList();
                        var list = pinned.Concat(held.Where(x => !pinned.Contains(x))).ToList(); int step = back ? -1 : 1;
                        int start = on ? list.IndexOf(used[0]) + step : back ? n - 1 : list.IndexOf(used[1]);
                        string expected = list[((start + tabs * step) % n + n) % n];
                        Eq(expected, a.Press(quick ? Tapping : Working, tabs, back), $"{at}, press {i}: {(on ? "in a row" : "from rest")}, {tabs} more Tabs{(back ? ", Shift" : "")}, list {string.Join(' ', list)}");
                        used = held.Where(x => x != expected).Prepend(expected).ToList(); row = tabs == 0;
                    }
                }
            }
        True(presses > 5000, $"{presses} presses");
    }

    [Scenario("over a fullscreen video, another app's small popup, a video kept in a corner or Chrome a pixel short while Alt+Tab has the keyboard don't make it any less fullscreen; a small window being used there does, and so does a window that only nearly fills the screen")]
    public static void FullscreenUnderPopup()
    {
        var lap = FakeDisplays.LaptopRect; var w = new FakeWindows(); var f = new Shell.FullscreenDetector(w);
        var video = FakeWindows.Win(1, lap, caption: false); var popup = FakeWindows.Win(2, new Native.RECT(1320, 1649, 1560, 1724), caption: false);
        w.Stack.Add(popup with { Topmost = true }); w.Stack.Add(video); w.Fg = 1;
        True(f.FullscreenOn(lap) == 1, "a popup kept on top"); w.Fg = 0; True(f.FullscreenOn(lap) == 1, "with nothing in front for a moment");
        w.Fg = 2; True(f.FullscreenOn(lap) == 0, "the small one is what's being used"); w.Fg = 1;
        w.Stack[0] = popup; True(f.FullscreenOn(lap) == 0, "an ordinary window over it");
        var shorter = lap; shorter.Bottom -= 1; w.Stack.Clear(); w.Stack.Add(FakeWindows.Win(1, shorter, caption: false)); True(f.FullscreenOn(lap) == 1, "Chrome without the keyboard");
        w.Stack[0] = FakeWindows.Win(1, shorter, max: true, caption: false); True(f.FullscreenOn(lap) == 0, "maximized over a taskbar that hides itself");
        shorter.Bottom -= 1; w.Stack[0] = FakeWindows.Win(1, shorter, caption: false); True(f.FullscreenOn(lap) == 0, "two short");
    }

    [Scenario("the strip stays while you play: the island resting before the game was about to tuck itself away, and that doesn't take the strip along; after the game it's tucked away in its usual time, and not before")]
    public static void StripOutlastsTuck()
    {
        var (isl, host, clock) = NewIsland(new Config { AutoHideMinutes = 2 }); isl.Svc.Perf = new PerfService(new FakePerf());
        void Pass(double s) { for (int i = 0; i < s * 2; i++) clock.Advance(0.5, isl); }
        isl.MarkActive(); Pass(109); Eq(Mode.Rest, isl.Mode, "at rest");
        isl.SetStrip(true, true, "Some Game"); Pass(600); True(isl.Mode == Mode.Rest && isl.StripOn, "ten minutes of playing: " + isl.Mode);
        isl.SetStrip(false, false, ""); Pass(110); Eq(Mode.Rest, isl.Mode, "just back from the game"); Pass(15); Eq(Mode.Hidden, isl.Mode, "nothing for two minutes");
    }

    [Scenario("a program that stops answering is one window in Alt+Tab, not two: its own, by its place in the list, said not to respond; Windows' stand-in over it is what's closed; it's an ordinary one again when it answers")]
    public static void SwitchNotResponding()
    {
        const uint POPUP = 0x80000000, APP = 0x40000, NOACT = 0x08000000; var (ghostWas, hungWas) = (Services.OpenWindows.GhostOf, Services.OpenWindows.HungOf);
        nint Make(string title) { nint h = Native.Win32.CreateWindowExW(APP | NOACT, "Static", title, POPUP, -4000, -4000, 90, 60, 0, 0, 0, 0); Native.Win32.ShowWindow(h, Native.Win32.SW_SHOWNA); return h; }
        nint game = Make("QA game"), other = Make("QA other"), ghost = Make("QA game");
        try
        {
            var mine = new[] { game, other, ghost }; var w = new Services.OpenWindows(); List<Services.OpenWindow> Listed() => w.List().Where(x => mine.Contains(x.Hwnd)).ToList();
            w.Came(game); w.Came(other); Eq(3, Listed().Count, "three ordinary windows");
            Services.OpenWindows.GhostOf = h => h == game ? ghost : 0; Services.OpenWindows.HungOf = h => h == ghost ? game : 0;
            var l = Listed(); Eq(2, l.Count, "the game once"); True(l[0].Hwnd == other && l[1].Hwnd == game, "its own window, where it was in the list");
            True(l[1].Hung && l[1].Name == "QA game (Not Responding)" && !l[0].Hung && l[0].Name == "QA other", "said so: " + l[1].Name);
            w.Came(ghost); Eq(game, w.RecentForTest[0], "the stand-in in front is the game in front"); Eq(game, Listed()[0].Hwnd, "and first"); Eq(game, Services.OpenWindows.Root(ghost), "where the list starts from");
            Eq(ghost, Services.OpenWindows.Shown(game), "its picture"); Eq(other, Services.OpenWindows.Shown(other), "another's is its own");
            nint asked = 0; while (Native.Win32.PeekMessageW(out var m, 0, 0x112, 0x112, 1)) { }
            Services.OpenWindows.Close(game); while (Native.Win32.PeekMessageW(out var m, 0, 0x112, 0x112, 1)) asked = m.hwnd; Eq(ghost, asked, "the X that works");
            Services.OpenWindows.GhostOf = _ => 0; Services.OpenWindows.HungOf = _ => 0; Native.Win32.DestroyWindow(ghost);
            l = Listed(); True(l.Count == 2 && l[0].Hwnd == game && !l[0].Hung && l[0].Name == "QA game", "it answers again");
        }
        finally { (Services.OpenWindows.GhostOf, Services.OpenWindows.HungOf) = (ghostWas, hungWas); foreach (var h in new[] { game, other, ghost }) Native.Win32.DestroyWindow(h); }
    }

    [Scenario("the log's line on a movement: a stop with nothing to draw is told apart from a frame that came late")]
    public static void MotionPause()
    {
        var m = new App.MotionLog(["Waiting", "Drawing"]); for (int i = 0; i < 9; i++) m.Frame(1 / 120.0, [7, 1]);
        m.Frame(0.208, [8.7, 1]); m.Frame(0.030, [28, 1]);
        string s = m.Line("Rest"); True(s.Contains("10 frames") && s.Contains(", 1 late") && s.Contains("the longest 30.0 ms") && s.EndsWith("stopped 1 time in between"), s);
        for (int i = 0; i < 9; i++) m.Frame(1 / 120.0, [7, 1]); False(m.Line("Rest").Contains("stopped"), "begun anew");
    }

    /// <summary>2,000 apps' settings, each write taking a moment, as the registry's do; made real only when asked.</summary>
    sealed class ManyBanners : Services.IBannerStore
    {
        public readonly Dictionary<string, int?> Real = new(); readonly List<(string app, int? v)> asked = new(); public bool Outside; public int Committed, On; public TimeSpan CommitTakes;
        public ManyBanners(int n) { for (int i = 0; i < n; i++) Real["App" + i] = i % 3 == 0 ? null : 1; }
        public IReadOnlyList<string> Apps() => Real.Keys.ToList(); public int? Get(string app) => Real[app];
        void Put(string app, int? v) { long t = System.Diagnostics.Stopwatch.GetTimestamp(); while (System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds < 0.04) { } if (Outside) lock (asked) asked.Add((app, v)); else Real[app] = v; }
        public void Set(string app, int v) => Put(app, v); public void Delete(string app) => Put(app, null);
        public string GetSound(string app) => null; public void SetSound(string app, string v) { } public void DeleteSound(string app) { }
        public void Forget() { lock (asked) asked.Clear(); }
        public bool Commit() { On = Environment.CurrentManagedThreadId; List<(string app, int? v)> l; lock (asked) { l = asked.ToList(); asked.Clear(); } Thread.Sleep(CommitTakes); foreach (var (a, v) in l) Real[a] = v; Committed++; return true; }
        public int Off => Real.Count(x => x.Value == 0);
    }

    [Scenario("Windows' banners off or back for 2,000 apps: a few at a time, never more than a frame of the island's; a game that comes up in the middle gets them all back, and so does closing Isola then, with nothing left off and no journal; the Store version's too")]
    public static void BannersSliced()
    {
        Log.I("banners", "Windows banners off for 1 app(s) (1 in all)");   // the first line a program logs gets the log ready, which takes 15 ms
        foreach (bool store in new[] { false, true })
        {
            var clock = new FakeClock(); Ui.Clock = clock; string at = store ? "the Store version" : "the registry"; int me = Environment.CurrentManagedThreadId;
            string journal = Path.Combine(Path.GetTempPath(), "isola-banners-" + Guid.NewGuid().ToString("N"));
            var s = new ManyBanners(800) { Outside = store, CommitTakes = TimeSpan.FromMilliseconds(store ? 60 : 0) }; var was = s.Real.ToDictionary(x => x.Key, x => x.Value); var b = new Services.WindowsBanners(s, journal);
            var turns = new List<double>(); void Turn() { long t = System.Diagnostics.Stopwatch.GetTimestamp(); Ui.Drain(); Ui.RunTimers(); turns.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds); Thread.Sleep(1); }
            void Until(Func<bool> f, string what) { for (int i = 0; i < 3000 && !f(); i++) Turn(); True(f(), at + ": " + what); }
            bool Back() => s.Real.All(x => x.Value == was[x.Key]);
            b.SuppressSoon(() => true, () => false); Until(() => s.Off == 800, "off"); Until(() => b.Active && s.Committed == 1, "made real"); True(s.On != me, at + ": on another thread"); True(File.Exists(journal), "in the journal");
            for (int i = 0; i < 12; i++) Turn();
            b.RestoreSoon("a game"); False(b.Active, "said at once"); Until(Back, "all back as they were"); Until(() => !File.Exists(journal), "and the journal gone");
            turns.Sort(); True(turns.Count > 15 && turns[(int)(turns.Count * 0.98)] < 8, $"{at}: no turn holds the island up ({turns[(int)(turns.Count * 0.98)]:0.0} ms, {turns.Count} turns)");

            // in the middle of it: a game, and then Isola closing in the middle of that
            foreach (int after in new[] { 0, 3, 9 })
            {
                b.SuppressSoon(() => true, () => false); Until(() => b.Active, "begun"); for (int i = 0; i < after; i++) Turn();
                b.RestoreSoon("a game"); Until(() => Back() && !File.Exists(journal) && !b.Busy, $"cut short after {after}: all back");   // (cut short before anything was written it looks the same as all back)
                for (int i = 0; i < 12; i++) Turn(); True(Back(), at + ": and they stay");
                b.SuppressSoon(() => true, () => false); Until(() => b.Active, "begun again"); for (int i = 0; i < after; i++) Turn();
                b.RestoreSoon("a game"); for (int i = 0; i < 4; i++) Turn(); b.Restore("quitting"); True(Back(), $"{at}: closing in the middle: back before it's closed ({s.Off} off)"); b.Settled.Wait(2000); Thread.Sleep(80); False(File.Exists(journal), at + ": no journal left"); for (int i = 0; i < 12; i++) Turn(); True(Back() && !File.Exists(journal), at + ": nothing comes after");
            }
            // one app muted meanwhile keeps its own
            b.SuppressSoon(() => true, () => false); Until(() => b.Active, "off once more"); b.Release("App1"); Until(() => s.Off == 799 || clock.Now > 60 || Later(), "all but that one"); Eq(1, s.Real["App1"], at + ": the muted app's are on");
            bool Later() { clock.Advance(0.05); return false; }
            b.Restore("test"); True(Back(), "and back");
        }
    }

    [Scenario("shaken off, the island slides away just as it does when it tucks itself away, though what's under it takes clicks from the start; a movement that begins after a rest begins at its beginning")]
    public static void SlidesAway()
    {
        using var r = new DeskRig(); r.OnIsland(); float full = r.Isl.Shape.Bottom; var at = new List<float>(); r.Ctrl = true; r.Step(0.09); r.Ctrl = false; r.Step(0.7, _ => { if (r.Isl.IsAside) True(r.Through, "clicks go through"); at.Add(r.Isl.Shape.Bottom); });
        True(at[^1] < 1, "and gone");
        // by itself, from the same place: the same way, frame by frame
        using var o = new DeskRig(); o.OnIsland(); var by = new List<float>(); o.Isl.SetMode(Mode.Hidden, "test"); o.Step(0.7, _ => by.Add(o.Isl.Shape.Bottom));
        List<float> Way(List<float> l) => l.SkipWhile(y => y > full - 1).TakeWhile(y => y > 1).ToList();
        var (asked, itself) = (Way(at), Way(by)); True(itself.Count >= 4, $"seen going: {itself.Count}"); Eq(itself.Count, asked.Count, "as long on its way");
        for (int i = 0; i < asked.Count; i++) True(Math.Abs(asked[i] - itself[i]) < 1.5, $"frame {i}: at {asked[i]:0.0}, by itself {itself[i]:0.0}");
        Eq(0.008, App.App.FirstStep(0.1, false, 0.008), "after a rest: one frame, not the tenth of a second it rested"); Eq(0.03, App.App.FirstStep(0.03, true, 0.008), "on its way, a late frame catches up"); Eq(0.004, App.App.FirstStep(0.004, false, 0.008), "never more than has passed");
        var (isl, _, clock) = NewIsland(new Config { Glow = true }); clock.Advance(2, isl); var x = isl.DriftClockForTest; isl.Step(0.008, 0.033); True(Math.Abs(isl.DriftClockForTest - x - 0.033 * isl.Cfg.GlowDriftSpeed) < 1e-6, "the glow drifts by the clock all the same");
    }

    [Scenario("the log tells how evenly the island moved and what held the late frames up; nothing for a movement too short to tell, and each one by itself")]
    public static void MotionTold()
    {
        var m = new App.MotionLog(["Waiting", "Drawing"]); for (int i = 0; i < 9; i++) m.Frame(1 / 120.0, [7, 1]); m.Frame(0.025, [23.9, 1.1]);
        Eq("moved to Rest: 10 frames 10.0 ms apart, 1 late (waiting 23.9, drawing 1.1 ms each), the longest 25.0 ms (waiting 23.9, drawing 1.1)", m.Line("Rest"), "a late one"); Eq(null, m.Line("Rest"), "told once");
        for (int i = 0; i < 9; i++) m.Frame(1 / 120.0, [7, 1]); True(m.Line("Peek").Contains(" 0 late, "), "none"); for (int i = 0; i < 5; i++) m.Frame(0.05, [7, 1]); Eq(null, m.Line("Peek"), "too short");
    }

    sealed class SlowOut : Services.IAudioClient, Services.IAudioRenderClient
    {
        public volatile bool Slow; readonly nint to = System.Runtime.InteropServices.Marshal.AllocHGlobal(48000 * 8);
        public readonly ManualResetEventSlim Inside = new();
        int Answer() { Inside.Set(); for (int i = 0; i < 100 && Slow; i++) Thread.Sleep(10); return 0; }
        public int GetCurrentPadding(out uint p) { p = 0; return Answer(); }
        public int GetBuffer(uint n, out nint data) { data = to; return Answer(); }
        public int ReleaseBuffer(uint n, uint flags) => Answer();
        public int Start() => 0; public int Stop() => 0; public int Reset() => 0;
        public int Initialize(int shareMode, uint flags, long bufferDuration, long periodicity, nint format, nint session) => 0;
        public int GetBufferSize(out uint n) { n = 4800; return 0; }
        public int GetStreamLatency(out long l) { l = 0; return 0; }
        public int IsFormatSupported(int mode, nint f, out nint closest) { closest = 0; return 0; }
        public int GetMixFormat(out nint f) { f = 0; return 0; }
        public int GetDevicePeriod(out long d, out long m) { d = m = 0; return 0; }
        public int SetEventHandle(nint h) => 0;
        public int GetService(in Guid iid, out nint o) { o = 0; return 0; }
    }

    [Scenario("headphones that take a second to answer hold up only the sound's own thread: the island adds a sound, or takes one away, at once")]
    public static void SlowOutput()
    {
        var o = new SlowOut { Slow = true };
        var t = Services.SoundOut.Pretend(o, o, 0.5);
        True(o.Inside.Wait(3000), "the output is asked");
        long at = Environment.TickCount64;
        Services.SoundOut.Speak(new short[480], 0, 0); Services.SoundOut.Hush(); Services.SoundOut.Hold(0.5); Services.SoundOut.Stop();
        long took = Environment.TickCount64 - at; o.Slow = false;
        True(took < 200, $"the island stood still for {took} ms");
        Services.SoundOut.Moved(0); True(t.Join(5000), "and the stream ends");
    }

    [Scenario("the voice's program is started away from the island's thread, what was asked for meanwhile isn't lost, and one that can't start says so")]
    public static void VoiceStartsAside()
    {
        using var go = new ManualResetEventSlim();
        var c = new Services.Voice.VoiceClient(Path.GetTempPath()) { Launch = () => { go.Wait(5000); throw new IOException("no"); } };
        var over = new List<bool>();
        long at = Environment.TickCount64;
        c.Make("en", "a", "one", null, over.Add); c.Make("en", "a", "two", null, over.Add); int three = c.Make("en", "a", "three", null, over.Add); c.Cancel(three);
        True(Environment.TickCount64 - at < 1000, "asking returns at once");
        Ui.Drain(); Eq(0, over.Count, "both wait for it");
        go.Set();
        for (int i = 0; i < 200 && over.Count < 2; i++) { Thread.Sleep(10); Ui.Drain(); }
        Eq(2, over.Count, "both told, the canceled one not"); False(over[0] || over[1], "that it didn't work");
        // closed while it starts: nothing comes of it, and those waiting are told right then
        go.Reset(); over.Clear(); c.Make("en", "a", "four", null, over.Add); c.Close(); Eq(1, over.Count, "told"); go.Set(); Thread.Sleep(100); Ui.Drain(); Eq(1, over.Count, "once");
        // and a program that did start by then is ended, not left behind
        System.Diagnostics.Process made = null;
        c.Launch = () => { go.Wait(5000); return made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/q /k") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true }); };
        go.Reset(); c.Make("en", "a", "five", null, over.Add); c.Close(); go.Set();
        for (int i = 0; i < 300 && made is not { HasExited: true }; i++) { Thread.Sleep(10); Ui.Drain(); }
        bool ended = made is { HasExited: true }; if (!ended) made?.Kill();
        True(ended, "ended"); False(c.Running, "and not taken for the voice");
    }

    sealed class SlowBannerReads : Services.IBannerStore
    {
        public readonly Dictionary<string, int?> On = new(); public readonly ManualResetEventSlim Go = new(); public int ReadBy, Writes;
        public IReadOnlyList<string> Apps() { ReadBy = Environment.CurrentManagedThreadId; Go.Wait(5000); return On.Keys.ToList(); }
        public int? Get(string app) => On[app]; public void Set(string app, int value) { Writes++; On[app] = value; } public void Delete(string app) => On[app] = null;
        public string GetSound(string app) => null; public void SetSound(string app, string value) { } public void DeleteSound(string app) { }
    }

    [Scenario("the look at every app's banners is taken away from the island's thread, and turning many off waits while the island moves, but not for ever")]
    public static void BannersAside()
    {
        var clock = new FakeClock(); Ui.Clock = clock;
        var s = new SlowBannerReads(); for (int i = 0; i < 10; i++) s.On["App" + i] = 1;
        var b = new Services.WindowsBanners(s, Path.Combine(Path.GetTempPath(), "isola-banners-" + Guid.NewGuid().ToString("N")));
        bool moving = true, wanted = true; long at = Environment.TickCount64;
        void Turn() { for (int i = 0; i < 12; i++) { Thread.Sleep(10); Ui.Drain(); Ui.RunTimers(); } }
        b.SuppressSoon(() => wanted, () => moving); b.SuppressSoon(() => wanted, () => moving);
        True(Environment.TickCount64 - at < 1000, "the island goes on"); s.Go.Set(); Turn();
        True(s.ReadBy != Environment.CurrentManagedThreadId, "read on another thread"); Eq(0, s.Writes, "moving: not yet"); False(b.Active, "nor told so");
        clock.Advance(0.3); Turn(); Eq(0, s.Writes, "still moving"); moving = false; clock.Advance(0.3); Turn(); Eq(10, s.Writes, "still: off, once"); True(b.Active, "and it knows");
        // one new app's is quick, so it doesn't wait
        moving = true; s.On["New"] = 1; b.SuppressSoon(() => wanted, () => moving); Turn(); Eq(11, s.Writes, "a new one's at once");
        b.Restore("test"); s.Writes = 0; b.SuppressSoon(() => wanted, () => moving); Turn(); Eq(0, s.Writes, "moving"); clock.Advance(6); Turn(); Eq(11, s.Writes, "always moving: all the same");
        // a game came up while they were read: they stay on
        b.Restore("test"); s.Writes = 0; moving = false; wanted = false; b.SuppressSoon(() => wanted, () => moving); Turn(); Eq(0, s.Writes, "not wanted any more"); False(b.Active, "and left alone");
    }

    [Scenario("while the pointer moves, a frame Windows takes a little late isn't a whole refresh later: the refresh waited for is kept, but not an old one")]
    public static void RefreshKept()
    {
        double now = 0.001; const double period = 1 / 120.0; int waits = 0;
        bool Refresh() { waits++; now = (Math.Floor(now / period + 1e-6) + 1) * period; return true; }
        var turn = new App.RefreshTurn(); int drawn = 0;
        for (int pass = 0; now < 1; pass++)
        {
            double before = now; turn.Wait(Refresh, () => now);
            // every other frame Windows takes the one before 2 ms after the refresh, and until then there's always input
            double taken = Math.Floor(now / period + 1e-6) * period + (drawn % 2 == 0 ? 0.002 : 0);
            if (now < taken - 1e-9) { now += 0.0005; continue; }
            turn.Drawn(); drawn++; now += 0.003;
        }
        True(drawn >= 118, $"a frame for every refresh: {drawn} of 120"); Eq(drawn, waits, "each waited for once");
        // input and then nothing to draw for a while: the next frame waits for a refresh of its own
        waits = 0; turn.Wait(Refresh, () => now); now += 0.05; turn.Wait(Refresh, () => now); Eq(2, waits, "an old one isn't kept");
        turn.Drawn(); False(turn.Wait(() => false, () => now), "a screen that isn't this GPU's"); False(turn.Wait(() => false, () => now), "asked again");
    }

    [Scenario("a key Windows takes for held is let go: an Alt+Tab left to Windows stays Windows' while it's held down, and a release Windows waits for is never kept, or Ctrl would seem to be pressed with Tab from then on")]
    public static void NoKeyLeftHeld()
    {
        var down = new HashSet<int>(); bool theirs = false; int began = 0; const int Alt = 0xA4, Tab = 0x09;
        using var k = new PanelKeys { Mask = () => { }, Post = a => a() }; k.IsDown = vk => vk == 0x12 ? down.Contains(Alt) : down.Contains(vk); k.Switch.On = true; k.Switch.Theirs = () => theirs; k.Switch.Began = a => { began++; k.Switch.Ended(a.Round); };
        // Windows notes a key down or up only when the hook lets it through
        bool Key(int vk, bool d) { bool kept = k.OnKey(vk, 0, d, 0, 1000); if (!kept) { if (d) down.Add(vk); else down.Remove(vk); } return kept; }
        Key(Alt, true); True(Key(Tab, true) && Key(Tab, false), "Isola's: press and release"); Key(Alt, false); Eq(1, began, "opened"); Eq(0, down.Count, "nothing held");
        // a game may have the screen as it's pressed, and a repeat later it's known that it hasn't
        theirs = true; Key(Alt, true); False(Key(Tab, true), "Windows'"); theirs = false; False(Key(Tab, true), "its repeats too: not half of two switchers"); Eq(1, began, "Isola's stays away");
        False(Key(Tab, false), "and the release"); Key(Alt, false); Eq(0, down.Count, "nothing held"); Key(Alt, true); True(Key(Tab, true), "the next one is Isola's again"); Key(Tab, false); Key(Alt, false); Eq(2, began, "opened");
        // the hook answered too late: Windows let the press through all the same
        Key(Alt, true); True(Key(Tab, true), "kept, as far as Isola knows"); down.Add(Tab); False(Key(Tab, false), "Windows saw it go down, so it sees it come up"); Key(Alt, false); Eq(0, down.Count, "nothing held");
        k.Open = true; True(Key(0x0D, true), "the panel's Enter"); down.Add(0x0D); False(Key(0x0D, false), "the same with its keys"); Eq(0, down.Count, "nothing held");
    }

    [Scenario("a song's bars don't stay behind on the strip: they fade a little with every frame, and over a game there's one a second")]
    public static void NoBarsLeftOnStrip()
    {
        foreach (string theme in new[] { "aurora", "ink" })
        {
            var (isl, host, clock) = NewIsland(new Config { Glow = true, Theme = theme, StripItems = new() { "fps", "cpu", "gpu", "ram" } }); isl.Svc.Perf = new PerfService(new FakePerf());
            isl.Svc.Media = new FakeMedia(clock) { Level = 0.5f, Spectrum = Enumerable.Repeat(0.8f, SpectrumAnalyzer.Bands).ToArray(), Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Sample Song", Artist = "Example Band", Playing = true, Duration = 200 } };
            using var off = new Offscreen(900, 160, 2); void Step(double s) { for (double t = 0; t < s; t += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            isl.ActivityChanged(); Step(3); True(isl.BeatNow > 0.1, $"{theme}: the bars move with the song ({isl.BeatNow:0.00})");
            isl.SetStrip(true, true, "Sample Game"); clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); Eq(0f, isl.BeatNow, $"{theme}: none in the strip's first frame");
            Shot(off, "strip-nobars-" + theme); isl.SetStrip(false, false, ""); Step(3); True(isl.BeatNow > 0.1, $"{theme}: and they're back after the game");
        }
    }

    [Scenario("the frosted panel over a white page: its small grey words stand out from it, and a wallpaper still shows through")]
    public static void FrostedReadable()
    {
        static double Lin(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        var back = ClipView.Back(true); True(back.A < 0.8f, "see-through"); Eq(1f, ClipView.Back(false).A, "solid without the glass");
        double over = back.G * back.A + (1 - back.A), word = over + 0.5 * (1 - over);   // half white: the times, and what each key does
        double contrast = (Lin(word) + 0.05) / (Lin(over) + 0.05); True(contrast >= 3, $"over white: {contrast:0.0} to 1");
    }
}
