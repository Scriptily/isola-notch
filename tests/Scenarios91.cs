using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    /// <summary>The island with a hand on the mouse and one on the keyboard, looked at 60 times a second as the app does.</summary>
    sealed class DeskRig : IDisposable
    {
        public readonly Island.Island Isl; public readonly FakeHost Host; public readonly FakeClock Clock; public readonly FakeMedia Media;
        readonly Offscreen off = new(900, 560);
        public float X = 450, Y = 400; public bool Button, Ctrl, Other, IBeam; public nint Window = 10;
        /// <summary>Where a click would land: true for what's behind the island.</summary>
        public bool Through => Host.Hit.W <= 0 || !Host.Hit.Contains(X, Y);
        public bool Out => Isl.Shape.Bottom > 20 && !Isl.IsAside;
        bool over;

        public DeskRig(Config cfg = null, bool song = true)
        {
            (Isl, Host, Clock) = NewIsland(cfg ?? new Config()); Isl.Svc.Perf = new PerfService(new FakePerf()); Media = new FakeMedia(Clock); Isl.Svc.Media = Media;
            if (song) Song("Sample Song"); Step(1.2);
        }
        public void Song(string title) { Media.Current = title == null ? null : new MediaInfo { AppName = "Player", SessionId = "player.exe", Title = title, Artist = "Example Band", Playing = true }; Isl.ActivityChanged(); }

        public void Step(double s, Action<double> each = null)
        {
            int n = Math.Max(1, (int)Math.Round(s * 60));
            for (int i = 0; i < n; i++)
            {
                each?.Invoke((i + 1) / 60.0);
                Host.Pointer = (X, Y, true); Host.ButtonDown = Button; Host.Fg = Window;
                bool on = !Through;
                if (on) Isl.MouseMove(X, Y); else if (over) Isl.MouseLeave();
                over = on;
                Isl.Watch(new Island.Island.Look(X, Y, true, Button, Ctrl, Other, IBeam && Through, Window));
                Clock.Advance(1 / 60.0, Isl);
                off.Draw(c => Isl.Render(c));
            }
        }
        public void To(float x, float y, double s = 0.15) { float x0 = X, y0 = Y; Step(s, t => { float k = (float)Math.Min(1, t / s); X = x0 + (x - x0) * k; Y = y0 + (y - y0) * k; }); }
        public void OnIsland() => To(450, 24);
        public void Away() => To(450, 420);
        public void TapCtrl(double held = 0.09) { Ctrl = true; Step(held); Ctrl = false; Step(0.05); }
        /// <summary>Back and forth about the island's middle.</summary>
        public void Shake(float reach, int sweeps = 6, double each = 0.13) { for (int i = 0; i < sweeps && !Isl.IsAside; i++) To(450 + (i % 2 == 0 ? reach : -reach), 24, each); }
        public void Click(bool text) { IBeam = text; Button = true; Step(0.08); Button = false; Step(0.05); }
        public void Shot(string name) { if (Environment.GetEnvironmentVariable("ISOLA_TEST_SHOTS") is { Length: > 0 } dir) { Directory.CreateDirectory(dir); off.SavePng(Path.Combine(dir, name + ".png")); } }
        public void Dispose() => off.Dispose();
    }

    static Alert Msg(string id, double s = 4) => Alerts.Notification(id, "Example Chat", "Sam", "See you there", null, s);

    [Scenario("in the way: a tap of Ctrl on the island sends it off, the next click is for what's under it, and it's back once the pointer has left; Ctrl held, or with a click, a key or a scroll, does nothing")]
    public static void AsideWithCtrl()
    {
        using var r = new DeskRig(); r.OnIsland(); r.Step(0.1); True(r.Out && !r.Through, "in the way"); r.Shot("aside-before");
        r.Ctrl = true; r.Step(0.09); True(r.Out, "not yet, while it's down"); r.Isl.Watch(new Island.Island.Look(450, 24, true, false, false, false, false, 10)); True(r.Through, "before another frame is drawn"); r.Ctrl = false; r.Step(1 / 60.0);
        True(r.Isl.IsAside && r.Through, "let go: the very next click goes through"); r.Step(0.4); True(r.Isl.Shape.Bottom < 1, $"and it's out of sight ({r.Isl.Shape.Bottom})"); r.Shot("aside-away"); Eq(Mode.Rest, r.Isl.Mode, "not hidden");
        r.Click(false); r.Step(5); True(r.Isl.IsAside, "it stays away while the pointer's there"); r.Away(); r.Step(0.2); True(r.Isl.IsAside, "not at once"); r.Step(1); True(r.Out, "then it's back"); r.Shot("aside-back");

        foreach (var (what, act) in new (string, Action)[] {
            ("held", () => r.TapCtrl(0.8)), ("Ctrl+C", () => { r.Ctrl = true; r.Step(0.05); r.Other = true; r.Step(0.05); r.Other = false; r.Step(0.05); r.Ctrl = false; r.Step(0.05); }),
            ("Ctrl and a click", () => { r.Ctrl = true; r.Step(0.05); r.Button = true; r.Step(0.05); r.Button = false; r.Step(0.05); r.Ctrl = false; r.Step(0.05); }),
            ("Ctrl and the wheel", () => { r.Ctrl = true; r.Step(0.05); r.Isl.Wheel(450, 24, 120, false); r.Ctrl = false; r.Step(0.05); }) })
        { r.OnIsland(); act(); False(r.Isl.IsAside, what); r.Isl.CloseToRest("test"); r.Away(); r.Step(2.5); }
        r.TapCtrl(); False(r.Isl.IsAside, "elsewhere: not for it"); r.Ctrl = true; r.OnIsland(); r.Ctrl = false; r.Step(0.05); False(r.Isl.IsAside, "pressed before it got there: neither");

        r.OnIsland(); r.Step(1); Eq(Mode.Peek, r.Isl.Mode, "the hover card open"); r.TapCtrl(); True(r.Isl.IsAside, "that goes too"); r.Away(); r.Step(1.5); True(r.Out && r.Isl.Mode == Mode.Rest, "and it's the pill that's back");
        r.OnIsland(); r.Isl.Expand(); r.Step(0.5); r.TapCtrl(); Eq(Mode.Expanded, r.Isl.Mode, "opened, Ctrl is for what's in it");

        using var no = new DeskRig(new Config { AsideCtrl = false }); no.OnIsland(); no.TapCtrl(); False(no.Isl.IsAside, "turned off"); no.Shake(160); True(no.Isl.IsAside, "the shake still works");
    }

    [Scenario("in the way: a vigorous shake sends it off without opening it; crossing it, a slow wave, or a shake somewhere else doesn't")]
    public static void AsideWithShake()
    {
        using var r = new DeskRig(); r.OnIsland(); r.Shake(140); True(r.Isl.IsAside, "shaken off"); r.Away(); r.Step(1.5); True(r.Out, "and back");
        r.OnIsland(); r.Shake(140, 3); r.Away(); False(r.Isl.IsAside, "over it, back and over again"); r.Step(1);
        r.OnIsland(); r.Shake(80, 4, 0.2); True(r.Isl.IsAside, "four easy strokes are enough"); r.Away(); r.Step(1.5); r.OnIsland(); r.Shake(175, 3); True(r.Isl.IsAside, "or three firm ones"); r.Away(); r.Step(1.5);
        r.OnIsland(); r.Shake(80, 3, 0.2); r.Away(); False(r.Isl.IsAside, "three easy ones aren't"); r.Step(1);
        r.To(400, 24); for (int i = 0; i < 4; i++) r.To(i % 2 == 0 ? 500 : 385, 24, 0.17); True(r.Isl.IsAside, "off its middle"); r.Away(); r.Step(1.5);
        r.To(-300, 24); r.Step(0.5); r.To(1200, 24, 0.2); r.To(-300, 24, 0.2); False(r.Isl.IsAside, "flung across it and back"); r.Away(); r.Step(1); r.OnIsland(); r.Shake(140, 8, 0.5); False(r.Isl.IsAside, "slowly"); r.Isl.CloseToRest("test"); r.Away(); r.Step(2);
        r.To(450, 300); for (int i = 0; i < 8; i++) r.To(450 + (i % 2 == 0 ? 160 : -160), 300, 0.12); False(r.Isl.IsAside, "down the screen"); r.To(150, 24); for (int i = 0; i < 8; i++) r.To(150 + (i % 2 == 0 ? 100 : -100), 24, 0.12); False(r.Isl.IsAside, "beside it");
        r.Away(); r.OnIsland(); r.Button = true; r.Shake(140); False(r.Isl.IsAside, "dragging something"); r.Button = false; r.Isl.CloseToRest("test"); r.Away(); r.Step(1);
        r.OnIsland(); for (int i = 0; i < 6 && !r.Isl.IsAside; i++) r.To(450, i % 2 == 0 ? 100 : 2, 0.13); True(r.Isl.IsAside, "up and down works too");
        using var no = new DeskRig(new Config { AsideShake = false }); no.OnIsland(); no.Shake(160); False(no.Isl.IsAside, "turned off"); no.TapCtrl(); True(no.Isl.IsAside, "Ctrl still works");
    }

    [Scenario("the eyes: slow strokes that stay on the island pet them and it stays; a shake that goes past both its sides sends it off")]
    public static void AsideOrPetted()
    {
        using var r = new DeskRig(new Config { IdleFace = "eyes" }, song: false); r.Step(1); float half = r.Isl.Shape.W / 2;
        r.OnIsland(); bool petted = false;
        for (int i = 0; i < 16; i++) { r.To(450 + (i % 2 == 0 ? 1 : -1) * (half - 8), 24, 0.22); petted |= r.Isl.P.Idle.Face.Now is Feeling.Petted or Feeling.Tickled or Feeling.Adoring; False(r.Isl.IsAside, "stroked: it stays"); }
        True(petted, "and they like it"); Eq(Mode.Rest, r.Isl.Mode, "not opened"); r.Away(); r.Step(3);
        r.OnIsland(); r.Shake(half + 60); True(r.Isl.IsAside, "past both sides: off"); False(r.Isl.P.Idle.Face.Now is Feeling.Petted, "that isn't petting"); r.Away(); r.Step(1.5); True(r.Out, "back");
        r.OnIsland(); r.TapCtrl(); True(r.Isl.IsAside, "Ctrl as anywhere");
    }

    [Scenario("typing behind it: it steps aside for a text cursor in its row or a click on text there, stays away until that's over however the pointer moves, and leaves other text boxes alone")]
    public static void AsideWhileTyping()
    {
        Box caret = new(330, 16, 1, 18), below = new(330, 90, 1, 18), far = new(-100, 16, 1, 18);
        using var r = new DeskRig(); r.Away(); r.Isl.CaretAt(below, 10); r.Step(1); True(r.Out, "typing lower down"); r.Isl.CaretAt(far, 10); r.Step(1); True(r.Out, "in the same row, but far off"); r.Isl.CaretAt(new Box(330, r.Isl.Spot.Bottom + 10, 1, 17), 10); r.Step(1); True(r.Out, "an address bar, under a browser's tabs"); r.Isl.CaretAt(new Box(330, r.Isl.Spot.Bottom + 5, 1, 17), 10); r.Step(0.1); True(r.Isl.IsAside, "a box whose top edge it covers"); r.Isl.CaretAt(below, 10); r.Step(1);
        r.Isl.CaretAt(caret, 10); r.Step(0.05); True(r.Isl.IsAside, "typing behind it: off it goes"); r.Step(20); r.OnIsland(); r.Step(0.2); r.Away(); r.Step(3); True(r.Isl.IsAside, "for as long as it lasts, though the pointer came and went");
        r.Isl.CaretAt(null, 10); r.Step(1); True(r.Isl.IsAside, "one look without a cursor is a blink"); r.Isl.CaretAt(null, 10); r.Step(1); True(r.Out, "two: done typing");
        r.Isl.CaretAt(caret, 10); r.Step(0.5); r.Window = 11; r.Step(1); True(r.Out, "another window in front: done too"); r.Window = 10;

        // a browser goes on telling of a cursor in the box that was left
        r.Isl.CaretAt(caret, 10); r.Step(0.5); True(r.Isl.IsAside, "typing"); r.To(450, 300); r.Click(false); for (int i = 0; i < 5; i++) { r.Isl.CaretAt(caret, 10); r.Step(0.3); } True(r.Out, "clicked elsewhere: back, whatever it says");
        r.Isl.CaretAt(caret with { X = 341 }, 10); r.Step(0.3); True(r.Isl.IsAside, "it moves: typed in again"); r.Click(false); r.Step(1); r.Isl.CaretAt(null, 10); r.Isl.CaretAt(null, 10); r.Step(0.5); True(r.Out, "and over");

        // the two together, in an app that never says where its cursor is: sent off, clicked, typed in with the pointer away
        r.OnIsland(); r.TapCtrl(); r.Click(true); r.Away(); r.Step(30); True(r.Isl.IsAside, "Ctrl, click the search box, type: it doesn't come back over it");
        r.To(700, 24); r.Click(true); r.Step(2); True(r.Isl.IsAside, "a click further along the box"); r.To(450, 300); r.Click(false); r.Step(1); True(r.Out, "a result clicked: back");
        r.To(610, 24); r.Click(true); True(r.Isl.IsAside, "the box clicked where it sticks out beside the island: off without being asked"); r.To(450, 300); r.Click(false); r.Step(1); True(r.Out, "and back");
        r.OnIsland(); r.TapCtrl(); r.Click(false); r.Away(); r.Step(1); True(r.Out, "a button there isn't typing: back as the pointer leaves");

        // asked back in the middle of it
        r.Isl.CaretAt(caret, 10); r.Step(0.5); r.Isl.Toggle(); r.Step(3); True(r.Out, "the shortcut brings it back, and it stays"); r.Isl.CaretAt(null, 10); r.Isl.CaretAt(null, 10); r.Step(0.5); r.Isl.CaretAt(caret, 10); r.Step(0.5); True(r.Isl.IsAside, "until the next time");
        r.To(450, 2); r.Step(0.3); True(r.Isl.IsAside, "passing the top edge"); r.Step(0.6); True(r.Out, "resting there: back, to pause the song"); r.Away(); r.Step(1); True(r.Out, "and it stays");
        using var no = new DeskRig(new Config { AsideTyping = false }); no.Isl.CaretAt(caret, 10); no.Step(1); True(no.Out, "turned off"); no.To(610, 24); no.Click(true); no.Step(0.5); True(no.Out, "nor for a click");
        no.OnIsland(); no.TapCtrl(); no.Click(true); no.Away(); no.Step(1); True(no.Out, "sent off by hand it only waits for the pointer then");
    }

    [Scenario("stepped aside: a notification, a call or the volume still shows, and it goes away again after; a notice can be sent off itself, and a call that still rings is back")]
    public static void AsideAndNotices()
    {
        Box caret = new(330, 16, 1, 18); using var r = new DeskRig(new Config { ShowOnTrackChange = true });
        r.Isl.CaretAt(caret, 10); r.Step(0.6); r.Isl.Alert(Msg("n1", 3)); r.Step(0.5); True(r.Isl.Mode == Mode.Alert && r.Out, "a notification while typing shows"); r.Shot("aside-notice"); r.Step(6); True(r.Isl.IsAside && r.Isl.Shape.Bottom < 1, "then out of the way again, the typing not over");
        r.Isl.Hud(HudKind.Volume, 0.5f); r.Step(0.4); True(r.Out, "the volume"); r.Step(3); True(r.Isl.IsAside, "and off");
        var was = r.Media.Current; r.Song("Another Song"); r.Isl.TrackChanged(was, r.Media.Current); r.Step(1); True(r.Isl.IsAside, "a new song isn't worth it");
        r.Isl.Alert(Alerts.Call("c1", "Sam", null, () => { }, () => { }, null)); r.Step(0.5); True(r.Out && r.Isl.CurrentAlert?.Kind == "call", "a call rings over it"); r.Isl.EndTransient("declined"); r.Step(0.6); True(r.Isl.IsAside, "declined: off again");
        r.Isl.CaretAt(null, 10); r.Isl.CaretAt(null, 10); r.Step(1.5); True(r.Out, "typing over: the pill");

        // the notice itself is what's in the way
        r.Isl.Alert(Msg("n2", 4)); r.Step(0.5); r.OnIsland(); r.Step(0.2); r.TapCtrl(); True(r.Isl.IsAside && r.Through, "a notification sent off"); r.Isl.Alert(Msg("n3", 3)); r.Step(6.5); True(r.Out && r.Isl.CurrentAlert?.Key.Contains("n3") == true, "the next one shows when its turn comes"); r.Away(); r.Step(9); True(r.Out && r.Isl.Mode == Mode.Rest, "all over: the pill");
        r.Isl.Alert(Alerts.Call("c2", "Sam", null, () => { }, () => { }, null)); r.Step(0.5); r.OnIsland(); r.Step(0.1); r.TapCtrl(); r.Step(1); True(r.Isl.IsAside && r.Isl.CurrentAlert?.Kind == "call", "a ringing call sent off for a moment isn't declined"); r.Away(); r.Step(1); True(r.Out && r.Isl.Mode == Mode.Alert, "and it's back to be answered"); r.Isl.EndTransient("declined"); r.Step(1);

        // over a hidden island, what's sent off leaves it hidden
        r.Isl.SetMode(Mode.Hidden, "test"); r.Step(0.6); r.Isl.Hud(HudKind.Volume, 0.4f); r.Step(0.3); r.OnIsland(); r.Step(0.1); r.TapCtrl(); r.Away(); r.Step(1.5); Eq(Mode.Hidden, r.Isl.Mode, "the volume over a hidden island: hidden still");
    }

    [Scenario("stepped aside with two pills: the song under a timer or a download goes and comes back with it, and what's under either can be clicked")]
    public static void AsideTwoPills()
    {
        using var r = new DeskRig(); r.Isl.Svc.Timer = new CountdownTimer(r.Clock); r.Isl.Svc.Timer.Start(900); r.Isl.ActivityChanged(); r.Step(1); True(r.Isl.UnderBoxForTest.W > 0, "two pills"); r.Shot("aside-two");
        var under = r.Isl.UnderBoxForTest; r.To(under.CX, under.CY); r.TapCtrl(); True(r.Isl.IsAside && r.Through, "pointed at the lower one: both go"); r.Step(0.5); True(r.Isl.UnderBoxForTest.Bottom < 1 && r.Isl.Shape.Bottom < 1, $"out of sight ({r.Isl.UnderBoxForTest.Bottom})"); r.Shot("aside-two-away");
        r.Step(3); True(r.Isl.IsAside, "while the pointer's where the lower one was"); r.Away(); r.Step(1.5); True(r.Out && r.Isl.UnderBoxForTest.W > 0, "both back"); Near(under.Y, r.Isl.UnderBoxForTest.Y, 1, "in place");
        r.OnIsland(); r.TapCtrl(); r.Step(0.5); r.Isl.Svc.Timer.Cancel(); r.Isl.ActivityChanged(); r.Step(1); True(r.Isl.IsAside, "one of them over meanwhile"); r.Away(); r.Step(1.5); True(r.Out && r.Isl.UnderBoxForTest.W <= 0, "the song alone comes back");
        r.OnIsland(); r.TapCtrl(); r.Song(null); r.Step(0.5); r.Away(); r.Step(1.5); True(r.Out, "the song over meanwhile: the eyes come back");
    }

    [Scenario("the performance strip: turned on by its key it steps aside with the song under it, and a notice under it shows and goes; over a game nothing of this happens, Ctrl, a shake or typing")]
    public static void AsideWithStrip()
    {
        using var r = new DeskRig(); r.Isl.SetStrip(true, false, ""); r.Step(1); True(r.Isl.UnderBoxForTest.W > 0, "the song under the strip"); r.Shot("strip-1");
        r.OnIsland(); r.TapCtrl(); r.Step(0.5); True(r.Isl.IsAside && r.Through && r.Isl.UnderBoxForTest.Bottom < 1, "both off");
        r.Isl.Alert(Msg("s1", 3)); r.Step(0.6); True(r.Out && r.Isl.UnderAlert != null, "a notification comes under the strip"); r.Shot("aside-strip-notice"); r.Step(0.9); r.Shot("strip-2"); Eq(Mode.Rest, r.Isl.Mode, "and the hover card doesn't open over what the pointer is at"); r.Step(6); True(r.Isl.IsAside, "and it's all off again, the pointer still there");
        r.Isl.Alert(Alerts.Call("c1", "Sam", null, () => { }, () => { }, null)); r.Step(0.6); True(r.Out, "a call too"); r.TapCtrl(); r.Step(0.4); True(r.Isl.IsAside && r.Isl.UnderAlert != null, "sent off, still ringing"); r.Away(); r.Step(1.2); True(r.Out && r.Isl.UnderAlert != null, "and back to be answered");

        r.OnIsland(); r.TapCtrl(); r.Step(0.3); True(r.Isl.IsAside, "off once more"); r.Isl.SetStrip(true, true, "Some Game"); r.Step(0.6); True(r.Out, "a game comes to the front: its strip shows");
        r.Ctrl = true; r.Step(0.1); r.Ctrl = false; r.Step(0.1); r.Shake(160); r.Isl.CaretAt(new Box(330, 16, 1, 18), 10); r.Click(true); r.Step(0.5); True(!r.Isl.IsAside && r.Out, "crouching, looking around and chat leave it be");
        r.Isl.CaretAt(null, 10); r.Isl.CaretAt(null, 10); r.Away(); r.Click(false); r.Isl.SetStrip(false, false, ""); r.Step(1.5); True(r.Isl.Mode is Mode.Rest or Mode.Alert && r.Out, "after the game, as ever");
    }

    [Scenario("stepped aside and everything else: hidden by its shortcut or for a fullscreen app it's that and no more aside, opened it opens, inactivity waits, and it's never left out of sight")]
    public static void AsideAndTheRest()
    {
        using var r = new DeskRig(new Config { AutoHideMinutes = 1 }, song: false); void Off() { r.Away(); r.Step(2); r.OnIsland(); r.TapCtrl(); r.Step(0.3); True(r.Isl.IsAside, "aside"); }
        Off(); r.Step(80); True(r.Isl.IsAside, "a minute of nothing doesn't hide it for good meanwhile"); r.Away(); r.Step(1.2); True(r.Out, "back");
        Off(); r.Isl.Expand(); r.Step(0.5); True(r.Isl.Mode == Mode.Expanded && r.Isl.Shape.H > 100, "opened from the tray"); r.Isl.CloseToRest("test"); r.Away(); r.Step(1); True(r.Out, "closed: out, not aside");
        Off(); r.Isl.SetFullscreen(true, "a video"); r.Step(0.5); Eq(Mode.Off, r.Isl.Mode, "fullscreen"); r.Away(); r.Isl.SetFullscreen(false, "a video"); r.Step(1); True(r.Out, "after it");
        Off(); r.Isl.Toggle(); r.Step(0.6); True(r.Out, "its shortcut: back"); r.Isl.Toggle(); r.Step(0.6); Eq(Mode.Hidden, r.Isl.Mode, "again: hidden"); r.Isl.Toggle(); r.Step(0.6); True(r.Out, "and shown");
        Off(); True(r.Isl.AmbientInterval == 0 && !r.Isl.NeedsContinuousFrames, "nothing drawn while it's away"); r.Isl.ApplyConfig(new Config { AsideCtrl = false, AsideShake = false, AsideTyping = false }); r.Away(); r.Step(1.2); True(r.Out, "turned off in Settings while away: back all the same");
        True(double.IsInfinity(r.Isl.AsidePoll(450, 24, true, true)), "and then nothing is watched");
    }

    [Scenario("Settings -> Behavior: making room while typing, Ctrl and the shake each have their switch, found by searching for what bothers people")]
    public static void AsideSettings()
    {
        using var rig = KeySettings(); var ux = rig.W.UxForTest; rig.W.GoTo("Behavior"); rig.Frames(20); rig.Shot("settings-aside");
        void Tap(string id) { ux.Find(id).Click(); rig.Frames(3); } (bool, bool, bool) Now() => (rig.Cfg.AsideTyping, rig.Cfg.AsideCtrl, rig.Cfg.AsideShake);
        Eq((true, true, true), Now(), "on at first"); Tap("t:asidetype"); Eq((false, true, true), Now(), "typing"); Tap("chip:asideby:ctrl"); Eq((false, false, true), Now(), "Ctrl"); Tap("chip:asideby:shake"); Eq((false, false, false), Now(), "the shake"); Tap("chip:asideby:shake"); Eq((false, false, true), Now(), "and back");
        rig.Cfg.AsideTips = 0; Eq(0, Config.Reset(rig.Cfg).AsideTips, "a reset doesn't start telling again"); True(Config.Reset(rig.Cfg).AsideTyping && Config.Reset(rig.Cfg).AsideCtrl, "but turns them back on");
    }

    [Scenario("how to send it off is told when it was in the way: hidden and brought right back, or opening under the pointer again and again unused; three times at most, never once it's known")]
    public static void AsideIsTold()
    {
        int told = 0, saved = 0; DeskRig New(Config c = null) { var d = new DeskRig(c); d.Isl.TellAside = () => told++; d.Isl.TipsChanged = () => saved++; told = 0; return d; }
        using var r = New(); void HideAndBack(DeskRig d) { d.Isl.Toggle(); d.Step(3); d.Isl.Toggle(); d.Step(1); }
        HideAndBack(r); Eq((1, 1), (told, saved), "hidden and right back"); r.Isl.Toggle(); r.Step(200); r.Isl.Toggle(); r.Step(1); Eq(1, told, "hidden for minutes: meant"); HideAndBack(r); HideAndBack(r); HideAndBack(r); Eq(3, told, "three times at most");
        using var p = New(); void PeekAndLeave() { p.OnIsland(); p.Step(0.9); Eq(Mode.Peek, p.Isl.Mode, "it opened"); p.Away(); p.Step(1.2); }
        PeekAndLeave(); PeekAndLeave(); Eq(0, told, "twice says nothing"); PeekAndLeave(); Eq(1, told, "a third in a row"); p.Step(40); PeekAndLeave(); p.Step(30); PeekAndLeave(); p.Step(30); PeekAndLeave(); Eq(1, told, "now and then: looked at, not in the way");
        p.OnIsland(); p.TapCtrl(); Eq(0, p.Isl.Cfg.AsideTips, "used: known"); p.Away(); p.Step(2); HideAndBack(p); Eq((1, 0), (told, p.Isl.Cfg.AsideTips), "and never told again");
        using var n = New(new Config { AsideCtrl = false, AsideShake = false }); HideAndBack(n); Eq(0, told, "both turned off: nothing to tell");
        Eq("Point at it and tap Ctrl, or shake the mouse", Alerts.InTheWay(true, true).Subtitle, "the words"); Eq("Shake the mouse over it", Alerts.InTheWay(false, true).Subtitle, "without Ctrl");
        p.Isl.Alert(Alerts.InTheWay(true, true)); p.Step(1); p.Shot("aside-told");
    }
}
