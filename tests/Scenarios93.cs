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
}
