using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;
using Box = Isola.Render.Box;

namespace Isola.Tests;

public static partial class Scenarios
{
    sealed class FakeCamera
    {
        public int Opens, Closes;
        public Action<int, int, int, byte[]> Send;
        public Func<Task<bool>> Gate;           // holds the open (a slow camera) until it completes
        public Exception Fails;
        public bool None;
        public bool Open => Opens > Closes;

        public async Task<IDisposable> OpenAsync(Action<int, int, int, byte[]> send)
        {
            Opens++;
            if (Gate != null) await Gate();
            if (Fails != null) { Closes++; throw Fails; }
            if (None) { Closes++; return null; }
            Send = send;
            return new Closer(() => { Closes++; Send = null; });
        }

        sealed class Closer(Action a) : IDisposable { public void Dispose() => a(); }

        /// <summary>A made-up picture: a soft gradient with a lighter disc in the middle, 640 x 360.</summary>
        public void Frame()
        {
            const int w = 640, h = 360;
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    double d = Math.Sqrt((x - 320.0) * (x - 320.0) + (y - 170.0) * (y - 170.0));
                    byte face = (byte)(d < 90 ? 70 : 0);
                    px[i] = (byte)Math.Min(255, 90 + x / 8 + face); px[i + 1] = (byte)Math.Min(255, 60 + y / 6 + face); px[i + 2] = (byte)Math.Min(255, 50 + face + x / 16);
                    px[i + 3] = 0;   // some cameras leave alpha empty
                }
            Send?.Invoke(w, h, w * 4, px);
        }
    }

    [Scenario("the mirror's picture: flipped left to right, made opaque, and halved until it's no wider than the island needs")]
    public static void MirrorFrames()
    {
        // 3 x 1: blue, green, red pixels (BGRA), alpha 0, with a padded stride
        var src = new byte[] { 255, 0, 0, 0, 0, 255, 0, 0, 0, 0, 255, 0, 9, 9, 9, 9 };
        var (w, h, px) = CameraMirror.Mirror(3, 1, 16, src);
        Eq((3, 1), (w, h), "the same size");
        Eq("0,0,255,255|0,255,0,255|255,0,0,255", string.Join("|", Enumerable.Range(0, 3).Select(i => string.Join(",", px.Skip(i * 4).Take(4)))), "right to left, opaque, padding left out");
        var hd = CameraMirror.Mirror(1920, 1080, 1920 * 4, new byte[1920 * 1080 * 4]);
        Eq((960, 540), (hd.w, hd.h), "a full-HD frame: halved");
        var big = CameraMirror.Mirror(2560, 1440, 2560 * 4, new byte[2560 * 1440 * 4]);
        Eq((640, 360), (big.w, big.h), "a 1440p one: a quarter, to come under 960 wide");
        var fit = CameraMirror.Mirror(960, 540, 960 * 4, new byte[960 * 540 * 4]);
        Eq((960, 540), (fit.w, fit.h), "960 wide is kept as it is");
    }

    [Scenario("the mirror tab: the camera stays off until asked, every time the tab is opened (a stray click or scroll onto it never shows the camera); asked, it starts only after the tab has been open a moment, shows its picture, and is let go when the tab or the island is left; swiping past doesn't start it; a blocked camera, none at all, and one that opens after you've left")]
    public static void MirrorTab()
    {
        var (isl, _, clock) = NewIsland(new Config { Mirror = true });
        // this computer's own camera privacy settings stay out of it
        var realRead = CameraPrivacy.Read;
        CameraPrivacy.Read = (_, _, _) => null; CameraPrivacy.Forget();
        using var restore = new Restore(() => { CameraPrivacy.Read = realRead; CameraPrivacy.Forget(); });
        var cam = new FakeCamera();
        isl.Svc.Mirror = new CameraMirror { Now = () => clock.Now, Open = cam.OpenAsync };
        isl.Svc.Mirror.Changed += () => isl.Host.RequestFrame();
        using var off = new Offscreen(1000, 420);
        string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
        void Step(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
        int mirror = isl.P.Dashboard.TabIndex("mirror");
        True(mirror >= 0, "the tab is there with the mirror on");
        int asks = 0;
        void Ask() { asks++; var z = isl.Ux.Find("mirror:start"); True(z != null, $"it asks first (ask {asks})"); z.Click(); }

        isl.Expand(mirror); Step(2);
        Eq(0, cam.Opens, "opened: the camera stays off");
        Eq(CameraMirror.State.Off, isl.Svc.Mirror.Current, "not even starting");
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "mirror-ask.png"));
        Ask(); Step(0.2);
        Eq(0, cam.Opens, "a fifth of a second in: the camera isn't on yet");
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "mirror-starting.png"));
        Step(0.3);
        Eq(1, cam.Opens, "then it is");
        cam.Frame(); Ui.Drain(); Step(0.5);
        Eq(CameraMirror.State.On, isl.Svc.Mirror.Current, "its picture is showing");
        True(isl.Svc.Mirror.Frame.px[3] == 255, "opaque");
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "mirror-on.png"));
        for (int i = 0; i < 20; i++) { cam.Frame(); Ui.Drain(); Step(1 / 30.0); }
        Eq(1, cam.Opens, "frames keep coming on the one camera");

        // another tab: the camera goes within half a second
        isl.P.Dashboard.Swipe(isl, 1); Step(0.7);
        Eq(1, cam.Closes, "left the tab: camera off");
        Eq(CameraMirror.State.Off, isl.Svc.Mirror.Current, "and the mirror off");
        // swiping past it: never on
        isl.P.Dashboard.Swipe(isl, -1); Step(0.1); isl.P.Dashboard.Swipe(isl, -1); Step(1);
        Eq(1, cam.Opens, "passing through the tab doesn't light the camera");

        // back, then the island closes: off at once
        isl.Expand(mirror); Step(1);
        Eq(1, cam.Opens, "back on the tab: it asks again rather than coming on");
        Ask(); Step(0.6);
        Eq(2, cam.Opens, "asked: on again");
        isl.CloseToRest("test");
        Eq(2, cam.Closes, "the island closed: off right away");
        Step(2);
        Eq(2, cam.Opens, "and stays off");

        // a camera slow to open, left before it did: closed the moment it opens
        var slow = new TaskCompletionSource<bool>();
        cam.Gate = () => slow.Task;
        isl.Expand(mirror); Step(0.5); Ask(); Step(0.5);
        Eq(3, cam.Opens, "asked for");
        isl.CloseToRest("test"); Step(0.2);
        slow.SetResult(true);
        for (int i = 0; i < 50 && cam.Open; i++) { Ui.Drain(); Thread.Sleep(5); }
        False(cam.Open, "it opened after the island closed: closed again, not left on");
        cam.Gate = null;

        // privacy settings block it
        cam.Fails = new UnauthorizedAccessException("blocked");
        isl.Expand(mirror); Step(0.5); Ask(); Step(0.8);
        Eq(CameraMirror.State.Blocked, isl.Svc.Mirror.Current, "blocked");
        True(isl.Ux.Find("mirror:privacy") != null, "with a way to the privacy settings");
        var opened = new List<string>(); isl.OpenLink = opened.Add;
        isl.Ux.Find("mirror:privacy").Click();
        Eq("ms-settings:privacy-webcam", opened.LastOrDefault(), "Windows' camera privacy page");
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "mirror-blocked.png"));
        Step(1);
        Eq(4, cam.Opens, "asked once, not over and over while the tab stays open");
        isl.CloseToRest("test"); Step(0.3);

        // no camera at all
        cam.Fails = null; cam.None = true;
        isl.Expand(mirror); Step(0.5); Ask(); Step(0.8);
        Eq(CameraMirror.State.NoCamera, isl.Svc.Mirror.Current, "no camera");
        isl.CloseToRest("test"); Step(0.3);

        // the setting
        isl.Cfg.Mirror = false;
        Eq("The mirror is off below", IslandTabs.Unready("mirror", isl.Cfg, false, false), "off: no tab");
        Eq(false, new Config().Mirror, "off by default");
        using var rig = new SettingsRig(new Hub(), new Config());
        rig.W.GoTo("Widgets"); rig.Frames(5);
        True(rig.W.UxForTest.Find("t:mirror") != null, "its switch under Settings -> Widgets -> Tools");
    }
}

public static partial class Scenarios
{
    [Scenario("a pill button's icon and label sit in its middle, with the same room on both sides, at its own width and at any wider one a caller gives it")]
    public static void PillsCenterTheirContent()
    {
        using var off = new Offscreen(520, 60);
        var ux = new Ux();
        foreach (var (label, glyph) in new[] { ("Privacy settings", Glyph.Settings), ("Join", Glyph.Video), ("Open", '\0'), ("Downloaded", Glyph.Download) })
        {
            float natural = 0;
            off.Draw(c => { ux.BeginFrame(c); natural = ux.PillWidth(label, glyph != '\0'); ux.EndFrame(); });
            foreach (float extra in new[] { -12f, 0f, 40f, 140f })
            {
                float w = natural + extra, x = 20;
                off.Draw(c => { ux.BeginFrame(c); ux.Pill("p", new Box(x, 15, w, 30), label, () => { }, Col.White, glyph); ux.EndFrame(); });
                int left = int.MaxValue, right = -1;
                for (int px = (int)x; px < (int)(x + w); px++)
                    for (int py = 18; py < 42; py++)
                        if (off.Pixel(px, py).r > 150) { left = Math.Min(left, px); right = Math.Max(right, px); }
                float gl = left - x, gr = x + w - 1 - right;
                True(Math.Abs(gl - gr) <= 3, $"\"{label}\" {w:0} wide: {gl:0} px before its content, {gr:0} after");
                if (extra == 0) True(gl >= 9 && gl <= 17, $"\"{label}\" at its own width: comfortable room ({gl:0} px)");
                // a tighter box than it asks for (callers that picked a width by hand): the padding gives, the label isn't cut
                float content = right - left + 1, full = natural - 2 * Ux.PillPad - 2;
                True(content >= full - 4, $"\"{label}\" {w:0} wide: all of it shows ({content:0} of {full:0} px)");
            }
        }
    }
}

public static partial class Scenarios
{
    sealed class Restore(Action a) : IDisposable { public void Dispose() => a(); }

    [Scenario("the mirror's switch is greyed out, and its tab gone, while Windows' privacy settings block the camera (for the PC, for you, for desktop apps, for the Store app, or by an organization's policy); read without touching the camera")]
    public static void MirrorBlockedByWindows()
    {
        var realRead = CameraPrivacy.Read; var realFamily = CameraPrivacy.PackageFamily;
        var reg = new Dictionary<string, object>();
        CameraPrivacy.Read = (hive, key, name) => reg.GetValueOrDefault(hive + "|" + key.Split('\\')[^1] + "|" + name);
        using var restore = new Restore(() => { CameraPrivacy.Read = realRead; CameraPrivacy.PackageFamily = realFamily; CameraPrivacy.Forget(); });
        CameraPrivacy.PackageFamily = null;
        string Why() => CameraPrivacy.BlockedNow();

        Eq(null, Why(), "nothing set: allowed");
        reg["HKCU|webcam|Value"] = "Allow"; reg["HKCU|NonPackaged|Value"] = "Allow";
        Eq(null, Why(), "allowed");
        reg["HKCU|NonPackaged|Value"] = "Deny";
        Eq("Desktop apps can't use the camera in Windows", Why(), "desktop apps switched off");
        CameraPrivacy.PackageFamily = "Example.Isola_abc123";
        Eq(null, Why(), "the Store app doesn't go by the desktop apps' switch");
        reg["HKCU|Example.Isola_abc123|Value"] = "Deny";
        Eq("Isola can't use the camera in Windows", Why(), "but by its own");
        reg["HKCU|webcam|Value"] = "Deny";
        Eq("Camera access is off in Windows", Why(), "camera off for you");
        reg["HKLM|webcam|Value"] = "Deny";
        Eq("Camera access is off for this PC in Windows", Why(), "off for the whole PC");
        reg["HKLM|AppPrivacy|LetAppsAccessCamera"] = 2;
        Eq("Your organization blocks the camera", Why(), "a policy");
        reg["HKLM|AppPrivacy|LetAppsAccessCamera"] = 1;
        Eq("Camera access is off for this PC in Windows", Why(), "a policy that allows it isn't a block");

        // blocked: the switch greyed and off, the tab gone; allowed again: back
        reg.Clear(); reg["HKCU|webcam|Value"] = "Deny"; CameraPrivacy.Forget();
        var cfg = new Config { Mirror = true };
        Eq("Camera access is off in Windows", IslandTabs.Unready("mirror", cfg, false, false), "no Mirror tab");
        using (var rig = new SettingsRig(new Hub(), new Config()))
        {
            rig.W.GoTo("Widgets"); rig.Frames(10);
            Eq(null, rig.W.UxForTest.Find("t:mirror").Click, "greyed out: the switch doesn't answer a click");
            Eq(false, rig.W.WorkForTest.Mirror, "and it reads off");
            rig.ScrollShot(rig.W.UxForTest.Find("t:timer").Box.Y - 200, "settings-mirror-blocked");
        }
        reg.Clear(); CameraPrivacy.Forget();
        Eq(null, IslandTabs.Unready("mirror", cfg, false, false), "allowed again: the tab is back");
        using (var rig = new SettingsRig(new Hub(), new Config()))
        {
            rig.W.GoTo("Widgets"); rig.Frames(10);
            rig.W.UxForTest.Find("t:mirror").Click(); rig.Frames(3);
            Eq(true, rig.W.WorkForTest.Mirror, "and the switch works");
        }
    }
}
