using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;

namespace Isola.Tests;

/// <summary>What a full pass over every feature and setting turned up (December 2026).</summary>
public static partial class Scenarios
{
    [Scenario("no setting's title or subtitle is cut off with \"...\", whatever is on, off or picked (Glow colors lost the end of its sentence)")]
    public static void SettingsTextFits()
    {
        var cut = new HashSet<string>();
        void Look(Config cfg)
        {
            using var rig = new SettingsRig(new Hub(), cfg);
            rig.W.CutForTest = cut;
            foreach (var (name, _) in SettingsWindow.Sections) { rig.W.GoTo(name); rig.Frames(2); }
        }
        var on = new Config(); var off = new Config();
        foreach (var p in typeof(Config).GetProperties().Where(p => p.PropertyType == typeof(bool) && p.CanWrite)) { p.SetValue(on, true); p.SetValue(off, false); }
        on.ReduceMotion = false;
        Look(new Config()); Look(on); Look(off);
        foreach (var theme in new[] { "glass", "halo", "tinted", "graphite", "ink" }) Look(new Config { Theme = theme, ReduceMotion = theme == "glass" });
        Look(new Config { IdleFace = "clock", GlowColors = "custom", WeatherSource = "homeassistant", RecordQuality = "best", RecordFps = 60 });
        Look(new Config { IdleFace = "none", WeatherSource = "openmeteo", RecordQuality = "smaller", AutoHideMinutes = 0 });
        foreach (var codec in new[] { "h265", "vp9", "av1", "any" }) Look(new Config { DownloadCodec = codec, DownloadContainer = codec == "vp9" ? "webm" : "mkv", DownloadAudioFormat = "flac", DownloadTo = "shelf" });
        True(cut.Count == 0, "cut off: " + string.Join("\n    ", cut));
    }

    [Scenario("a tab switched off says so by the name its switch has: Reminders, not the \"Notes\" they used to be")]
    public static void TabReasonsNameTheirSwitch()
    {
        string why = IslandTabs.Unready("notes", new Config { Notes = false }, false, false);
        Eq("Reminders are off below", why, "the Reminders tab");
    }

    /// <summary>A tab drawn for two seconds of the island's own time, saved for eyeballing; whether a placeholder or spinner is still up at the end.</summary>
    static bool StillLoading(string tab, string shot, Action<Island.Island, FakeClock> give, Config cfg = null)
    {
        var (isl, _, clock) = NewIsland(cfg ?? new Config());
        give(isl, clock);
        using var off = new Offscreen(1000, 520);
        isl.Expand(isl.P.Dashboard.TabIndex(tab));
        for (int f = 0; f < 120; f++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); if (f % 20 == 0) Thread.Sleep(5); }
        Eq(tab, isl.P.Dashboard.CurrentIdForTest, "the tab shown");
        if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir) off.SavePng(Path.Combine(dir, shot + ".png"));
        return off.Canvas.LoaderDrawn;
    }

    [Scenario("a PC with nothing to list says so instead of loading forever: Clipboard with Windows' history off (as Windows comes), Sound with no output, Devices with no Bluetooth or nothing paired")]
    public static void EmptyTabsSaySo()
    {
        False(StillLoading("clipboard", "empty-clipboard", (isl, _) => { isl.Svc.Clipboard = new ClipboardHistory(); isl.Svc.Clipboard.Refresh(); }), "Clipboard: still loading after 2 s with Windows' history off");
        False(StillLoading("sound", "empty-sound", (isl, _) => isl.Svc.Audio = new AudioService()), "Sound: still loading after 2 s with no output");
        // no adapter at all: no Devices tab, and no Bluetooth switch on Controls that does nothing
        var (pc, _, pcClock) = NewIsland(new Config());
        True(pc.P.Dashboard.TabIds.Contains("devices"), "Devices is there until Windows has answered");
        pc.Svc.Bluetooth = new BluetoothService(pcClock) { Enumerated = true };
        False(pc.P.Dashboard.TabIds.Contains("devices"), "no Bluetooth on this PC: no Devices tab");
        True(StillLoading("devices", "loading-devices", (isl, clock) => isl.Svc.Bluetooth = new BluetoothService(clock)), "Devices: still being listed, so rows in their shape");
    }

    [Scenario("a notice with nothing under its title has it in the middle, beside its icon (it sat at the top, over an empty line)")]
    public static void LoneTitleIsCentered()
    {
        var (isl, _, clock) = NewIsland(new Config { Glow = false });
        using var off = new Offscreen(1000, 300);
        (float top, float bottom) Ink(string sub)
        {
            isl.Alert(new Alert { Key = "t" + sub, Kind = "info", Title = "HHHH", Subtitle = sub, Accent = Col.Hex(0x34c759), Seconds = 5 });
            for (int i = 0; i < 60; i++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
            var z = isl.Shape; int y0 = -1, y1 = -1;
            for (int y = (int)z.Y + 2; y < z.Bottom - 6; y++)
                for (int x = (int)z.X + 66; x < z.X + 110; x++) { var p = off.Pixel(x, y); if (p.r > 130 && p.g > 130 && p.b > 130) { if (y0 < 0) y0 = y; y1 = y; } }
            return (y0 - z.CY, y1 - z.CY);
        }
        var (a, b) = Ink("");
        True(a < 0 && b > 0 && Math.Abs(a + b) <= 4, $"the title from {a} to {b} of the middle");
    }

    [Scenario("a reply its app didn't take (its handler won't start) isn't lost with the notice: told so, before the app opens")]
    public static void ReplyRefused()
    {
        var launch = ToastActions.Launch; string app = "isola.test." + Guid.NewGuid().ToString("N");
        try
        {
            string opened = null, order = ""; ToastActions.Launch = a => { order += "open"; opened = a; };
            ToastActions.ActivatorForTest(app, Guid.NewGuid());   // registered nowhere: it can't start
            var t = new ToastInfo { Inputs = { new ToastInput { Id = "r", Type = "text" } } };
            Eq(ToastRoute.Activator, ToastActions.Run(t, new ToastButton { Label = "Send", Arguments = "send", InputId = "r" }, app, null, null, ToastActions.Inputs(t, "r", "Yes"), refused: () => order += "refused,"), "through its handler");
            Until(() => opened != null, "the app opened instead");
            Eq(app, opened, "that app"); Eq("refused,open", order, "told first");
            var a = Alerts.ReplyNotSent("Discord"); Eq("Reply not sent", a.Title, "says so"); True(a.Subtitle.Contains("Discord"), "and where to paste it");
        }
        finally { ToastActions.Launch = launch; }
    }

    [Scenario("a click on the summary of many notifications opens Recent, and what's listed there doesn't come up again afterwards")]
    public static void SummaryOpensRecent()
    {
        var (isl, _, clock) = NewIsland(new Config());
        using var off = new Offscreen(1000, 600);
        for (int i = 1; i <= 9; i++) isl.Alert(Message("m" + i));
        for (int i = 0; i < 400 && isl.CurrentAlert?.Kind != "summary"; i++) clock.Advance(0.05, isl);
        Eq("summary", isl.CurrentAlert?.Kind, "the summary shows");
        clock.Advance(0.5, isl); off.Draw(c => isl.Render(c));
        var b = isl.Shape; isl.MouseMove(b.CX, b.CY); isl.MouseDown(b.CX, b.CY); isl.MouseUp(b.CX, b.CY); clock.Advance(0.5, isl);
        Eq(Mode.Expanded, isl.Mode, "opened"); Eq("recent", isl.P.Dashboard.CurrentTabId, "on Recent");
        isl.CloseToRest("test"); clock.Advance(3, isl);
        Eq(Mode.Rest, isl.Mode, "closed: nothing seen there comes up again");
    }

    [Scenario("an app's first notification, taken off Windows' screen because the island has it, stays on the island for its full time (it closed there too, a second later); one you dismiss in Windows leaves at once")]
    public static void FirstNotificationStays()
    {
        var (isl, _, clock) = NewIsland(new Config { AlertSeconds = 5 });
        var tookOff = new HashSet<uint> { 7 };
        isl.Alert(Alerts.Notification("7", "Messages", "Sam", "Lunch at noon?", null, 5));
        clock.Advance(1, isl);
        Isola.App.App.NotificationLeft(isl, tookOff, new NotificationItem { Id = 7, App = "Messages" });   // Windows reports the island's own removal
        clock.Advance(2.5, isl);
        Eq(Mode.Alert, isl.Mode, "3.5 s in: still showing");
        clock.Advance(4, isl);
        Eq(Mode.Rest, isl.Mode, "gone when its time is up");

        isl.Alert(Alerts.Notification("8", "Messages", "Sam", "Or one?", null, 5));
        clock.Advance(1, isl);
        Isola.App.App.NotificationLeft(isl, tookOff, new NotificationItem { Id = 8, App = "Messages" });
        clock.Advance(0.5, isl);
        Eq(Mode.Rest, isl.Mode, "dismissed in Windows: gone from the island");
    }

    static Alert Message(string id, string text = "On my way") => Alerts.Notification(id, "Messages", "Sam", text, null, 5);
    static Alert WaitsForAnswer(string key = "reminder:1") => new() { Key = key, Kind = "reminder", Title = "Call the dentist", Priority = 2, Sticky = true, MaxSeconds = 600, Seconds = 30, Sound = Sounds.Notice };

    [Scenario("a reminder waiting for an answer makes way for the messages that come meanwhile, then comes back silently for the time it had left (they waited up to ten minutes behind it, unseen): the notice, the open island and the line under the strip")]
    public static void WaitingNoticeMakesWay()
    {
        // the notice
        var (isl, _, clock) = NewIsland(new Config());
        var sounds = new List<string>(); isl.SoundOn = a => sounds.Add(a.Key);
        isl.Alert(WaitsForAnswer());
        clock.Advance(1, isl);
        isl.Alert(Message("1")); isl.Alert(Message("2"));
        clock.Advance(1, isl);
        Eq("reminder:1", isl.CurrentAlert?.Key, "2 s in: the reminder has its moment first");
        clock.Advance(2.5, isl);
        Eq("notif:1", isl.CurrentAlert?.Key, "then the first message");
        clock.Advance(1, isl); isl.Alert(Message("2b")); clock.Advance(0.5, isl);
        Eq("notif:1", isl.CurrentAlert?.Key, "another one arriving doesn't bring the reminder back over it");
        clock.Advance(2.5, isl);
        Eq("notif:2", isl.CurrentAlert?.Key, "then the second");
        clock.Advance(10, isl);
        Eq("reminder:1", isl.CurrentAlert?.Key, "and the reminder is back");
        Eq("reminder:1,notif:1,notif:2,notif:2b", string.Join(",", sounds), "heard once each: the reminder doesn't chime again");
        clock.Advance(500, isl);
        Eq("reminder:1", isl.CurrentAlert?.Key, "still waiting for an answer");
        clock.Advance(100, isl);
        True(isl.CurrentAlert == null, "over at its ten minutes, not ten more from when it came back");

        // a call never makes way
        isl.Alert(new Alert { Key = "call:1", Kind = "call", Title = "Mom", Priority = 3, Sticky = true, MaxSeconds = 75 });
        isl.Alert(Message("3")); clock.Advance(10, isl);
        Eq("call:1", isl.CurrentAlert?.Key, "a ringing call stays");
        isl.DismissAlert("call:1"); clock.Advance(10, isl);

        // answered while a message has its turn: it doesn't come back
        isl.Alert(WaitsForAnswer("reminder:2")); isl.Alert(Message("4")); clock.Advance(4.5, isl);
        Eq("notif:4", isl.CurrentAlert?.Key, "its turn");
        isl.DismissAlert("reminder:2"); clock.Advance(10, isl);
        True(isl.CurrentAlert == null && isl.Mode is Mode.Rest or Mode.Hidden, $"gone for good ({isl.CurrentAlert?.Key}, {isl.Mode})");

        // a second reminder due while the first waits: seen after its moment, and the first is back once it's answered
        isl.Alert(WaitsForAnswer("reminder:a")); isl.Alert(WaitsForAnswer("reminder:b")); clock.Advance(2, isl);
        Eq("reminder:a", isl.CurrentAlert?.Key, "two due: the first");
        clock.Advance(3, isl); Eq("reminder:b", isl.CurrentAlert?.Key, "then the second");
        clock.Advance(60, isl); Eq("reminder:b", isl.CurrentAlert?.Key, "and no turning back and forth");
        isl.DismissAlert("reminder:b"); clock.Advance(1, isl); Eq("reminder:a", isl.CurrentAlert?.Key, "answered: the first again");
        isl.DismissAlert("reminder:a"); clock.Advance(10, isl);

        // the island open
        isl.Expand(0); clock.Advance(1, isl);
        using (var off = new Offscreen(1000, 560)) off.Draw(c => isl.Render(c));
        isl.MouseMove(500, 200); clock.Advance(0.1, isl);
        isl.Alert(WaitsForAnswer("reminder:3")); clock.Advance(0.5, isl);
        isl.Alert(Message("5")); clock.Advance(1, isl);
        Eq("reminder:3", isl.InlineAlert?.Key, "open: the reminder first");
        clock.Advance(3, isl);
        Eq("notif:5", isl.InlineAlert?.Key, "open: then the message");
        clock.Advance(6, isl);
        Eq("reminder:3", isl.InlineAlert?.Key, "open: and the reminder is back");

        // under the game strip
        var (game, _, gclock) = NewIsland(new Config());
        game.Svc.Perf = new PerfService(new FakePerf());
        game.SetStrip(true, true, "Some Game"); gclock.Advance(0.5, game);
        game.Alert(WaitsForAnswer("reminder:4")); game.Alert(Message("6")); gclock.Advance(3, game);
        Eq("reminder:4", game.UnderAlert?.Key, "strip: the reminder first");
        gclock.Advance(1.5, game);
        Eq("notif:6", game.UnderAlert?.Key, "strip: then the message");
        gclock.Advance(6, game);
        Eq("reminder:4", game.UnderAlert?.Key, "strip: and the reminder is back");
    }

    [Scenario("a notification's lines stay apart (an email's subject ran into its message), one with no words says so instead of its app's name twice, and an app's registered picture replaces the bell")]
    public static void NotificationTextAndIcon()
    {
        var mail = new NotificationItem { App = "Mail" };
        NotificationFeed.Shape(mail, new() { "Morgan Lee", "Quarterly plan", "Hi all, the draft is attached." }, null);
        Eq("Morgan Lee", mail.Title, "the title");
        Eq("Quarterly plan\nHi all, the draft is attached.", mail.Body, "each line on its own");
        var none = new NotificationItem { App = "Mail" };
        NotificationFeed.Shape(none, new(), null);
        Eq("New notification", none.Title, "no words");
        Eq("Quarterly plan · Hi all, the draft is attached.", Alerts.OneLine(mail.Body), "in one line: told apart");
        Eq("Done. See you there 12 34", Alerts.OneLine("Done.\r\n\nSee you   there\t12  34\n"), "its own punctuation is enough; tabs and gaps are one space");
        Eq("482913", OneTimeCode.Find("Example Bank", "Sign-in\nYour verification code is 482913"), "a code on a later line is still found");

        string dir = Path.Combine(Path.GetTempPath(), "isola-icon-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(dir);
        try
        {
            string png = Path.Combine(dir, "app icon.png"); File.WriteAllBytes(png, new byte[] { 1, 2, 3 });
            Eq(3, NotificationFeed.RegisteredIcon("some.app", _ => png)?.Length ?? 0, "a plain path");
            Eq(3, NotificationFeed.RegisteredIcon("some.app", _ => new Uri(png).AbsoluteUri)?.Length ?? 0, "a file address");
            True(NotificationFeed.RegisteredIcon("some.app", _ => null) == null, "nothing registered");
            True(NotificationFeed.RegisteredIcon("some.app", _ => Path.Combine(dir, "gone.png")) == null, "a picture that's gone");
            True(NotificationFeed.RegisteredIcon("some.app", _ => @"\\server\share\icon.png") == null, "never over the network");
            True(NotificationFeed.RegisteredIcon("some.app", _ => "ms-appx:///icon.png") == null, "an address that isn't a file");
        }
        finally { Directory.Delete(dir, true); }
    }

    [System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, uint revision, out nint sd, out uint size);

    [Scenario("only one island runs, whichever version it is: the second start finds the first, one started as administrator included (its lock can't be opened, which was read as free), and a restart takes over once the old one has gone")]
    public static void OnlyOneIsland()
    {
        string name = "Local\\Isola-test-" + Guid.NewGuid().ToString("N");
        True(OneIsland.Claim(name, 0, out nint first), "the first start has it");
        bool? second = null, restarted = null;
        // another process, as far as a mutex is concerned: another thread
        void Other(Action a) { var t = new Thread(() => a()); t.Start(); t.Join(); }
        Other(() => second = OneIsland.Claim(name, 0, out _));
        False(second.Value, "the second start finds it taken");
        var leaving = new Thread(() => { }); leaving.Start(); leaving.Join();
        string gone = name + "-gone";
        Other(() => OneIsland.Claim(gone, 0, out _));   // its thread ends holding it, as a process that quit does
        restarted = OneIsland.Claim(gone, 2000, out _);
        True(restarted.Value, "a restart takes over once the old one is gone");

        // one whose lock this start may not open, as an administrator's
        string admin = name + "-admin";
        True(ConvertStringSecurityDescriptorToSecurityDescriptorW("D:(D;;GA;;;WD)", 1, out nint sd, out _), "a lock closed to everyone");
        unsafe
        {
            nint* attr = stackalloc nint[3];   // SECURITY_ATTRIBUTES: length, descriptor, inherit
            attr[0] = 24; attr[1] = sd; attr[2] = 0;
            True(Isola.Native.Win32.CreateMutexW((nint)attr, true, admin) != 0, "held");
        }
        False(OneIsland.Claim(admin, 0, out _), "refused is taken, not free");
    }

    [Scenario("started again while running, the island opens to show where it is and closes by itself when nobody comes (it stayed open over everything); with the pointer on it, it stays")]
    public static void SecondLaunchCloses()
    {
        var (isl, _, clock) = NewIsland(new Config());
        isl.SecondLaunch(); clock.Advance(1, isl);
        Eq(Mode.Expanded, isl.Mode, "open");
        clock.Advance(30, isl);
        True(isl.Mode is Mode.Rest or Mode.Hidden, $"closed by itself ({isl.Mode})");
        isl.SecondLaunch(); clock.Advance(1, isl);
        isl.MouseMove(450, 40); clock.Advance(30, isl);
        Eq(Mode.Expanded, isl.Mode, "being looked at, it stays");
    }

    [Scenario("an app whose notifications are left to Windows shows none of them on the island too (its plain ones came up in both places)")]
    public static void LeftToWindowsShowsOnce()
    {
        var cfg = new Config { LiveNotificationApps = new() { "some.updater" } };
        True(Isola.App.App.WindowsShows(cfg, new NotificationItem { AppId = "Some.Updater" }, true), "left to Windows");
        False(Isola.App.App.WindowsShows(cfg, new NotificationItem { AppId = "some.chat" }, true), "any other app: the island's");
        False(Isola.App.App.WindowsShows(cfg, new NotificationItem { AppId = "some.updater" }, false), "Windows' banners on for all: the island shows it as it does every app's");
        False(Isola.App.App.WindowsShows(cfg, new NotificationItem { AppId = "" }, true), "no app known");
    }

    [Scenario("an app left to Windows comes back to the island once it has a handler (one installed while Isola ran was left there for good)")]
    public static void BackFromWindowsOnceHandled()
    {
        var cfg = new Config { LiveNotificationApps = new() { "Some.Chat", "some.updater" } };
        False(Isola.App.App.BackFromWindows(cfg, "some.chat", null), "no handler: Windows keeps it");
        False(Isola.App.App.BackFromWindows(cfg, "some.chat", Guid.Empty), "nor an empty one");
        False(Isola.App.App.BackFromWindows(cfg, "some.mail", Guid.NewGuid()), "never left to Windows");
        True(Isola.App.App.BackFromWindows(cfg, "some.chat", Guid.NewGuid()), "it has one now");
        Eq("some.updater", string.Join(",", cfg.LiveNotificationApps), "only that one leaves the list");
        False(Isola.App.App.WindowsShows(cfg, new NotificationItem { AppId = "some.chat" }, true), "and the island shows it");
    }

    [Scenario("Settings and the setup wizard open inside the screen's free area at any size and scale: on a 1080p laptop at 150% Settings was as tall as the screen, its bottom behind the taskbar")]
    public static void WindowsFitTheScreen()
    {
        foreach (var (sw, sh, scale) in new[] { (1920, 1080, 1f), (1920, 1080, 1.5f), (1366, 768, 1f), (1366, 768, 1.25f), (1280, 800, 1.5f), (3840, 2160, 2.5f), (1024, 768, 1f), (1920, 1080, 2.25f) })
        {
            string on = $"{sw} x {sh} at {scale * 100:0}%";
            var free = new Isola.Native.RECT(-sw, 0, 0, sh - (int)(48 * scale));   // a screen to the left of the main one, the taskbar under it
            var at = SettingsWindow.Place(free, scale);
            True(at.Left >= free.Left && at.Top >= free.Top && at.Right <= free.Right && at.Bottom <= free.Bottom, $"{on}: Settings at {at.Left},{at.Top} {at.Width} x {at.Height}");
            var (w, h) = SettingsWindow.Smallest(free, scale);
            True(w <= free.Width && h <= free.Height, $"{on}: its smallest size fits too");
            float k = SetupWizard.Fits(free, scale);
            True(720 * k <= free.Width + 0.5f && 560 * k <= free.Height + 0.5f, $"{on}: the wizard at {k * 100:0}%");
        }
        var roomy = SettingsWindow.Place(new(0, 0, 1920, 1032), 1);
        Eq((920, 720), (roomy.Width, roomy.Height), "its usual size where there's room");
        Eq(1.25f, SetupWizard.Fits(new(0, 0, 1920, 1032), 1.25f), "and Windows' own scale");
    }

    [Scenario("typed in a Settings box and closed right away, it's saved: the window closing threw away what was typed in its last half second")]
    public static void TypedThenClosed()
    {
        var cfg = new Config();
        using var rig = new SettingsRig(new Hub(), cfg);
        rig.W.GoTo("Widgets"); rig.W.EditCity(); rig.Frames(30);
        Eq("city", rig.W.FocusForTest, "the cursor is in the city's box");
        rig.W.TypeForTest("Oslo");
        rig.W.CloseForTest();
        Eq("Oslo", rig.Cfg.City, "saved as it closed");
    }

    [Scenario("Now Playing turned off and on again keeps one watch on Windows' media, not two")]
    public static void MediaStartsOnce()
    {
        var m = new MediaService(new FakeClock(), null);
        True(m.Begin(), "the first start"); False(m.Begin(), "turned on again: already watching");
    }

    [Scenario("a setting changed elsewhere while Settings is open stays (the style from the tray menu, an app pinned in the launcher): the next thing changed in Settings put it back")]
    public static void SettingsKeepsOthersChanges()
    {
        var cfg = new Config();
        SettingsWindow win = null;
        win = new SettingsWindow(null, new Hub(), () => cfg, c => { cfg = c; win.ChangedElsewhere(cfg); });
        win.OpenForTest();
        cfg.Style = "pill"; cfg.PinnedApps.Add("Notes|C:\\Apps\\notes.exe"); win.ChangedElsewhere(cfg);
        win.WorkForTest.AlertSeconds = 9; win.ChangedForTest();
        Eq(9, cfg.AlertSeconds, "changed in Settings");
        Eq("pill", cfg.Style, "changed from the tray: kept");
        Eq(1, cfg.PinnedApps.Count, "the pin too");
        // a drag under way isn't lost to it either
        win.WorkForTest.GlowIntensity = 0.3;
        cfg.Style = "notch"; win.ChangedElsewhere(cfg);
        win.ChangedForTest();
        Near(0.3, cfg.GlowIntensity, 0.001, "the drag's value");
        Eq("notch", cfg.Style, "and the tray's");
    }

    [Scenario("settings held by another program for a moment at start (an antivirus, a backup) are waited for: refused once, Isola ran on defaults and saved them over the real ones")]
    public static void SettingsFileInUse()
    {
        string file = Path.Combine(Path.GetTempPath(), "isola-inuse-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            new Config { AlertSeconds = 11 }.Save(file);
            var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
            var let = new Thread(() => { Thread.Sleep(350); held.Dispose(); }); let.Start();
            var c = Config.Load(file); let.Join();
            True(c.LoadError == null, "read: " + c.LoadError);
            Eq(11, c.AlertSeconds, "the real settings");
            // and saving while it's being read
            held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            let = new Thread(() => { Thread.Sleep(50); held.Dispose(); }); let.Start();
            c.AlertSeconds = 12; c.Save(file); let.Join();
            Eq(12, Config.Load(file).AlertSeconds, "saved");
        }
        finally { File.Delete(file); File.Delete(file + ".broken"); }
    }
}
