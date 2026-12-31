using System.Runtime.InteropServices;
using Isola.Arrange;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Microsoft.Win32;

namespace Isola.App;

/// <summary>Wires the windows, the services and the island together, and runs the loop.</summary>
public sealed unsafe partial class App
{
    public const uint WM_SHOW_EXISTING = Win32.WM_APP + 2;
    /// <summary>Posted by the installer/updater: save and exit cleanly.</summary>
    public const uint WM_QUIT_ISLAND = Win32.WM_APP + 9;
    const uint WM_TRAY = Win32.WM_APP + 3;
    const uint WM_APPBAR = Win32.WM_APP + 4;
    const int HK_SEARCH = 1, HK_TOGGLE = 2, HK_MUTE = 3, HK_STRIP = 4, HK_CAPTURE = 5, HK_TEXT = 6, HK_COLOR = 7, HK_RECORD = 8, HK_CLIP = 9, HK_EMOJI = 10, HK_OPEN = 11;

    readonly string[] args;
    Config cfg;
    Host host;
    Island.Island island;
    readonly Canvas canvas = new();
    readonly Hub svc = new();
    DisplayWatcher displays;
    /// <summary>
    /// The computer, as feedback with the log attached describes it (SystemInfo). The screens are read afresh as it's
    /// sent: the watcher's own lists only change when a screen comes or goes, so a scaling changed since read stale.
    /// </summary>
    internal string SystemDetails()
    {
        var now = new RealDisplays();
        return SystemInfo.Describe(now.ActivePaths(), now.Monitors());
    }
    FullscreenDetector fullscreen;
    readonly IClock clock = Ui.Clock;
    bool quit;
    bool hotkeysOn;
    string hotkeyProblem = "";
    long fsTimer, fsPoll;
    nint[] hooks = Array.Empty<nint>();
    static App current;
    double lastFrame, nextAmbient;
    readonly RevealIntent reveal = new();
    nint lastLayout;
    bool rawOn;
    SettingsWindow settings;
    /// <summary>Test harness only: where windows write their click targets (see Ux.DumpFile).</summary>
    public static readonly string ZoneDir = Environment.GetEnvironmentVariable("ISOLA_ZONES") is { Length: > 0 } z ? Directory.CreateDirectory(z).FullName : null;
    FileSystemWatcher cfgWatch;
    double ignoreCfgUntil;

    public App(string[] a) { args = a; current = this; }

    /// <summary>
    /// Everything Isola keeps that an older version wrote plain (settings, the Spotify sign-in, notes, the shelf's
    /// list, downloads, the timer, the notification and volume journals, feedback state), sealed for this Windows
    /// user now, not whenever each is next saved, which for some is never. Copies set aside as .broken too.
    /// </summary>
    internal static int SealOldFiles()
    {
        var files = new List<string>
        {
            Paths.Config, Paths.Notes, Paths.Shelf, Paths.SpotifyToken, Paths.TimerFile, Paths.BannerJournal, Paths.State,
            Paths.FeedbackState, Paths.CrashState, Paths.ReviewState, Paths.DownloadsHistory,
            Path.Combine(Paths.Home, "feedback.id"), Path.Combine(Paths.Home, "ducked.txt"), Path.Combine(Paths.Home, "restarts.txt"),
        };
        try { files.AddRange(Directory.GetFiles(Paths.Home, "*.broken")); } catch { }
        int n = 0;
        foreach (var f in files) if (Isola.Shared.Vault.SealInPlace(f)) n++;
        if (n > 0) Log.I("vault", $"encrypted {n} file(s) an older Isola saved unencrypted");
        return n;
    }

    static string OwnVersion => Updater.Short(typeof(App).Assembly.GetName().Version ?? new Version(1, 0, 0));
    /// <summary>What a report's log mustn't hold, as Settings has it now.</summary>
    static string[] Secrets(Config c) => new[] { c.HaBaseUrl, c.HaToken, c.SpotifyClientId, c.City };

    /// <summary>
    /// How the last run ended, and a report on its way if it crashed (Crashes). In the background, as Windows' event
    /// log can take a moment. After a crash in the first seconds this start may go the same way, so there it's given
    /// a few seconds to get out first: a version that can't start still says why.
    /// </summary>
    void LookBack()
    {
        var left = Crashes.Begin(Paths.Home, OwnVersion, DateTime.UtcNow);
        if (!Log.Echo) Crashes.Listen(Paths.Home);   // --console has somewhere to print
        var crashes = svc.Crashes = new Crashes(Paths.CrashState);
        if (!cfg.CrashReports) { crashes.Forget(); return; }
        if (string.IsNullOrEmpty(Paths.CrashHub)) return;
        crashes.Given = id => Ui.Post(() => svc.Feedback?.Given(id));
        crashes.Sent += kind => Ui.Post(() => Ui.After(6, () => TellOfReport(kind)));
        string log = left == null ? null : Log.Tail(Feedback.LogMaxChars);
        var c = cfg;
        var first = Task.Run(() =>
        {
            if (left != null) crashes.Report(left, log, SystemDetails, OwnVersion, Packaging.IsStore, Secrets(c));
            return crashes.SendAsync(Paths.CrashHub);
        });
        first.ContinueWith(t =>
        {
            if (t.IsFaulted) Log.E("crash", "couldn't report the last run", t.Exception);
            else if (!t.Result) _ = crashes.Deliver(Paths.CrashHub, () => cfg.CrashReports);
        });
        if (left != null && (left.Noted != null || left.Code is { } code && WindowsBanners.Crashed(code)) && left.Ran(left.Noted?.At) is { } ran && ran < TimeSpan.FromSeconds(30))
            try { first.Wait(4000); } catch { }
    }

    /// <summary>The first report that goes is mentioned, with where to turn them off; the ones after go quietly.</summary>
    void TellOfReport(string kind)
    {
        if (svc.Crashes.Told || !cfg.CrashReports) return;
        svc.Crashes.SetTold();
        island.Alert(Alerts.CrashSent(kind == "blocked", () => OpenSettings("About")));
    }

    /// <summary>An antivirus took the setup of an update before it could start.</summary>
    void UpdateBlocked(string name)
    {
        if (!cfg.CrashReports || string.IsNullOrEmpty(Paths.CrashHub) || svc.Crashes == null) return;
        string log = Log.Tail(Feedback.LogMaxChars);
        if (svc.Crashes.Blocked(name, log, SystemDetails, OwnVersion, Packaging.IsStore, Secrets(cfg)))
            _ = svc.Crashes.Deliver(Paths.CrashHub, () => cfg.CrashReports);
    }

    [LibraryImport("uxtheme.dll", EntryPoint = "#135")] private static partial int SetPreferredAppMode(int mode);
    [LibraryImport("uxtheme.dll", EntryPoint = "#136")] private static partial void FlushMenuThemes();

    public int Run()
    {
        Isola.Shared.Vault.Warn = m => Log.W("vault", m);
        cfg = Config.Load(Paths.Config);
        HideFromLog(cfg);
        // before this run's first line: what's in the log now is the last run's
        LookBack();
        // always the full log: a report about a glitch is only useful with what the island decided along the way
        Log.MinLevel = LogLevel.Debug;
        Log.I("app", $"Isola {typeof(App).Assembly.GetName().Version} starting · home {Paths.Home} · {Environment.OSVersion.VersionString} · .NET {Environment.Version}");
        // started again by the watcher: how the last run ended, so a kill taken for a crash shows
        { int ci = Array.IndexOf(args, "--after-crash"); if (ci >= 0) Log.W("app", "started again after the last run crashed" + (ci + 1 < args.Length ? $" (exit {args[ci + 1]})" : "")); }
        // menus (the tray's) follow Windows' dark mode, as Windows' own do; they were always light
        try { SetPreferredAppMode(1 /*AllowDark*/); FlushMenuThemes(); } catch { }
        if (cfg.LoadError != null) Log.W("config", "config file was unreadable, running on defaults (kept as .broken): " + cfg.LoadError);
        // Write it back normalized, so every setting (including ones added in a
        // newer version) is in the file.
        if (cfg.LoadError == null) { try { bool had = File.Exists(Paths.Config); cfg.Save(Paths.Config); if (!had) Log.I("config", "wrote default config to " + Paths.Config); } catch (Exception ex) { Log.W("config", "couldn't write config: " + ex.Message); } }
        SealOldFiles();

        Win32.OleInitialize(0);
        Gfx.Init(args.Contains("--warp"));
        // Windows 10 has no Segoe Fluent Icons and the Store version no setup to add it: Isola fetches its own copy,
        // drawing with Windows 10's Segoe MDL2 Assets until it's here
        Isola.Render.Canvas.PrivateIconFontFile = Paths.IconFontFile;
        Isola.Render.Canvas.IconFontMissing = () => Task.Run(() =>
        {
            var (ok, detail) = SetupChecks.DownloadIconFont(Paths.IconFontFile);
            if (!ok) { Log.W("gfx", "couldn't download the icon font: " + detail); return; }
            Log.I("gfx", "downloaded the icon font");
            Ui.Post(() => { Isola.Render.Canvas.ForgetIconFamily(); host?.RequestFrame(); settings?.Invalidate(); });
        });

        host = new Host();
        host.Create();
        Ui.Init(host.Input);
        host.SystemMessage = OnSystemMessage;
        host.OpenSettingsRequested = OpenSettings;
        host.ContextMenuRequested = (x, y) => Menu(x, y);

        island = new Island.Island(cfg, host, clock) { Svc = svc };
        // Windows' transparency or the energy saver switched: Sea glass comes or goes, and Settings says so
        Isola.Render.SeaGlass.EffectsChanged += () => Ui.Post(() => { host.RequestFrame(); settings?.Invalidate(); });
        island.SaveConfig = SaveConfig;
        if (ZoneDir != null) { island.Ux.DumpFile = Path.Combine(ZoneDir, "island.txt"); island.Ux.Origin = () => (host.Left, host.Top, host.Scale); }
        host.Island = island;
        island.SettingsChanged = SaveConfig;

        fullscreen = new FullscreenDetector(new RealWindows());
        fullscreen.Ours.Add(host.Visual); fullscreen.Ours.Add(host.Input);

        StartServices();

        displays = new DisplayWatcher(new RealDisplays()) { ShowOn = () => cfg.ShowOn };
        displays.LaptopChanged += OnLaptopChanged;
        displays.DisplayChanged += OnDisplayChanged;
        displays.Refresh("startup");
        OnLaptopChanged();

        HookWindows();
        RegisterAppBar();
        // running as administrator, Windows would keep Explorer's message from it
        Win32.ChangeWindowMessageFilterEx(host.Input, TaskbarCreated, 1 /*MSGFLT_ALLOW*/, 0);
        // running as administrator, the setup's request to close is let through too: it runs as the plain user, and
        // Windows drops what it sends otherwise
        Win32.ChangeWindowMessageFilterEx(host.Input, WM_QUIT_ISLAND, 1, 0);
        Tray(true);
        SyncAutostart();
        WatchConfig();
        UpdateHotkeys();
        RegisterGameKeys();
        UpdateRawInput();
        Win32.AddClipboardFormatListener(host.Input);
        Win32.WTSRegisterSessionNotification(host.Input, 0);
        EvaluateFullscreen("startup");

        island.Start();
        // the computer, in the detailed log, for diagnosing (off the UI thread: it reads DXGI and the registry)
        ThreadPool.QueueUserWorkItem(_ => { try { Log.D("app", "\n" + SystemDetails()); } catch (Exception ex) { Log.W("app", "couldn't describe the computer: " + ex.Message); } });
        // --settings [section]: open Settings at start (a shortcut, or for screenshots)
        int si = Array.IndexOf(args, "--settings");
        if (si >= 0) { string sec = si + 1 < args.Length && !args[si + 1].StartsWith("--") ? args[si + 1] : null; Ui.After(1.5, () => host.OpenSettings(sec)); }
        if (Environment.GetEnvironmentVariable("ISOLA_SHOWCASE") is { Length: > 0 } show)
            Ui.After(2.5, () =>
            {
                // "popups" for all of them, "popups:0,11,13" for some, by their place in the list
                // "a;b@4;c@9": a now, then b at 4 s and c at 9 s (a recording that moves between states)
                if (show.Contains(';'))
                {
                    foreach (var part in show.Split(';'))
                    {
                        int at = part.LastIndexOf('@');
                        double when = at > 0 && double.TryParse(part[(at + 1)..], System.Globalization.CultureInfo.InvariantCulture, out var w) ? w : 0;
                        string st = at > 0 ? part[..at] : part;
                        Ui.After(when, () => island.Showcase(st));
                    }
                    return;
                }
                if (!show.StartsWith("popups")) { island.Showcase(show); return; }
                var all = Alerts.Samples(key => island.DismissAlert(key), null, Col.Hex(0x8b5cf6));
                var pick = show.Contains(':') ? show[7..].Split(',').Select(int.Parse).Where(i => i < all.Count).Select(i => all[i]) : all;
                foreach (var a in pick) island.Alert(a);
            });
        if (args.Contains("--updated")) Ui.After(3.8, () => island.Alert(Alerts.Updated(Updater.Short(svc.Updates.Current))));
        diagTimer = Ui.After(30, Diagnostics);
        Log.I("app", "ready");
        Loop();
        Shutdown();
        return 0;
    }

    // ======================================================================
    // services
    // ======================================================================

    void StartServices()
    {
        svc.Audio = new AudioService();
        svc.Audio.Start();
        svc.Audio.Listener.Open = svc.Audio.ListenTo; svc.Audio.Listener.Now = () => clock.Now;
        svc.Audio.Listener.Changed = () => host.RequestFrame();
        ducker = new Ducker(() => svc.Media?.Current is { } dm ? svc.Audio.DuckSessionsOf(dm.SessionId, dm.AppName) : new(), Path.Combine(Paths.Home, "ducked.txt"));
        // a run that ended while the media was turned down (a crash) put back first
        Task.Run(() => { var all = svc.Audio.AllDuckSessions(); Ui.Post(() => Ducker.RestoreLeftovers(Path.Combine(Paths.Home, "ducked.txt"), all)); });
        Sounds.OutputIsBluetooth = () => AudioService.IsBluetoothOutput(svc.Audio.Bus, svc.Audio.ContainerId, svc.Audio.DeviceName, svc.Bluetooth?.Devices);
        Sounds.OutputAwake = () => svc.Audio.PeakNow() > 0.0005f;
        Sounds.KeepOutputOpen = SoundOut.Hold;
        Sounds.Direct = SoundOut.Play; Sounds.DirectStop = SoundOut.Stop;
        svc.Audio.VolumeChanged += (m, v) => { if (cfg.VolumeHud) island.Hud(m ? HudKind.Mute : HudKind.Volume, v); };
        svc.Audio.OutputChanged += name => { island.Alert(Alerts.Output(name)); settings?.Invalidate(); };

        // recordings for the README and the Store (development only): real tracks shown, nothing played
        if (Environment.GetEnvironmentVariable("ISOLA_SHOWCASE_MEDIA") is { Length: > 0 } list && File.Exists(list))
        {
            var show = new ShowcaseMedia(list, clock);
            svc.Media = show;
            show.Changed += () => { island.ActivityChanged(); island.UpdateGlowColors(); };
            show.TrackChanged += (o, n) => island.TrackChanged(o, n);
        }
        else
        {
            var media = new MediaService(clock, svc.Audio) { Ignored = () => cfg.MediaIgnoredApps, SpotifyVolume = () => svc.Spotify?.Volume, PollSpotify = () => svc.Spotify?.Poll(), WarmSpotify = () => { if (cfg.SpotifyVolume) svc.Spotify?.Warm(); }, Ducked = () => ducker.Factor };
            svc.Media = media;
            media.Changed += () => { island.ActivityChanged(); island.UpdateGlowColors(); };
            media.TrackChanged += (o, n) => island.TrackChanged(o, n);
            if (cfg.Media) _ = media.StartAsync();
        }

        svc.Timer = new CountdownTimer(clock) { File = Paths.TimerFile };
        svc.Timer.Changed += () => island.ActivityChanged();
        svc.Timer.Finished += TimerDone;
        svc.Timer.Nearly += () => { if (cfg.Sounds && cfg.TimerSound) Sounds.Expect(3); };
        svc.Timer.Load();
        svc.Stopwatch = new LapTimer(clock) { File = Paths.StopwatchFile };
        svc.Stopwatch.Changed += () => island.ActivityChanged();
        svc.Stopwatch.Load();

        // the game strip: the counters read on a worker, once a second, only while needed
        // the README's pictures: a made-up laptop, with a minute of history already, never this one's apps or hardware
        bool showcasePerf = Environment.GetEnvironmentVariable("ISOLA_SHOWCASE_PERF") == "1";
        IPerfSource perfSource = showcasePerf ? new ShowcasePerf() : new RealPerf();
        svc.Perf = new PerfService(perfSource, background: true) { FramesNow = () => games.Front != 0 ? FrameCounter.Rate(games.Front) : double.NaN };
        if (showcasePerf) { perfSource.WantApps = true; for (int i = 0; i < PerfService.HistoryLength; i++) svc.Perf.Apply(perfSource.Read()); }
        svc.Perf.Sampled += () => { LookForGame(); if (island.StripOn) host.RequestFrame(); CheckPerfAlerts(); };
        svc.Perf.Want("history", SystemHistory(cfg));
        svc.Perf.Want("rest", RestReadings(cfg));
        UpdateScriptChannel();
        UpdateAgentChannel();
        island.ShowcaseStrip = () =>
        {
            stripByKey = true;
            // the README's recording has no game in front to count: a made-up frame rate, like its sample songs
            if (double.TryParse(Environment.GetEnvironmentVariable("ISOLA_SHOWCASE_FPS"), out double fps))
            { var rng = new Random(7); svc.Perf.FramesNow = () => fps - rng.Next(0, 5); }
            LookForGame();
        };

        // calls in any app: what's recording from a microphone, read on a worker like the camera-and-microphone notices
        svc.MuteMic = muted => svc.Audio.SetMicMuted(muted);
        svc.Calls = new CallWatch(clock, () => CallWatch.Live(() => svc.Audio.RecordingPids()), () => svc.Audio.MicMuted(), background: true);
        svc.Calls.Changed += () => island.ActivityChanged();
        if (cfg.AppCalls) svc.Calls.Start();

        // the README's pictures: a made-up battery too, not this laptop's
        svc.Battery = new BatteryService(showcasePerf ? new ShowcasePower() : null) { LowThreshold = () => cfg.LowBatteryPercent };
        svc.Battery.Refresh();
        svc.Battery.Event += e => { if (cfg.BatteryAlerts) BatteryAlert(e); };
        svc.Battery.Changed += () => host.RequestFrame();
        // the level as it drops: Windows' power-status message comes for the charger, not for each percent, so the
        // island stayed at the level it was unplugged at. Windows says when the percentage changes; a read once a
        // minute covers a machine where it doesn't
        Win32.RegisterPowerSettingNotification(host.Input, BatteryPercentGuid, 0 /*DEVICE_NOTIFY_WINDOW_HANDLE*/);
        void PollBattery() { svc.Battery.Refresh(); Ui.After(60, PollBattery); }
        Ui.After(60, PollBattery);

        svc.Notes = new NotesStore(Paths.Notes);
        if (!Showcasing) island.P.Dashboard.KeepDraft(Paths.NoteDraft);
        svc.Shelf = new ShelfStore(Paths.Shelf) { Failed = why => island.Alert(Alerts.NotKept(why)) };
        svc.Shelf.Changed += () => host.RequestFrame();
        svc.Notes.Changed += () => host.RequestFrame();
        svc.ReminderClock = new ReminderClock(svc.Notes) { Wall = () => clock.Wall };
        svc.ReminderClock.Due += n =>
        {
            string key = "reminder:" + n.Created.Ticks;
            island.Alert(Alerts.Reminder(n, clock.Wall, cfg.Use24Hour,
                snooze: () => { island.DismissAlert(key); svc.ReminderClock.Snooze(n); },
                done: () => { island.DismissAlert(key); svc.ReminderClock.Done(n); },
                open: () => { svc.ReminderClock.Seen(n); island.Expand(island.P.Dashboard.TabIndex("notes")); }));
        };
        svc.ReminderClock.Start();
        svc.Calendar = new CalendarService { Wall = () => clock.Wall };
        svc.Calendar.Changed += () => { island.ActivityChanged(); host.RequestFrame(); };
        svc.Calendar.Due += (e, starting) =>
            island.Alert(Alerts.Meeting(e, clock.Wall, starting, cfg.Use24Hour, e.Join == null ? null : () => { island.DismissAlert("meeting:" + e.Key); island.Join(e.Join); }));
        UpdateCalendar(null);
        svc.Mirror = new CameraMirror { Now = () => clock.Now };
        svc.Mirror.Changed += () => host.RequestFrame();
        svc.Clipboard = new ClipboardHistory { Max = cfg.ClipboardHistory };
        svc.ClipPins = new ClipPins(Paths.ClipPins);
        svc.Clipboard.PinFrom = i => svc.ClipPins.Find(i)?.From;
        Ui.After(30, () => Task.Run(() => { ShelfStore.SweepTemp(); Isola.Shared.SafeFile.Sweep(Path.Combine(Paths.Home, "shelf")); Isola.Shared.SafeFile.Sweep(Paths.Captures); }));
        if (!Showcasing) Ui.After(30, SettleCaptures);
        if (!Showcasing) { var left = ScreenRecorder.Left(Paths.RecordingNotes); if (left.Count > 0) Ui.After(6, () => FinishRecordings(left)); }
        svc.ClipPins.Changed += () => host.RequestFrame();
        // recordings (development only): a made-up clipboard history from a file; Windows' own is never read then
        if (Environment.GetEnvironmentVariable("ISOLA_SHOWCASE_CLIPBOARD") is { Length: > 0 } clipFile && File.Exists(clipFile))
        {
            var items = new List<ClipItem>();
            try
            {
                if (System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(clipFile)) is System.Text.Json.Nodes.JsonArray arr)
                    for (int i = 0; i < arr.Count; i++)
                        items.Add(new ClipItem { Id = "showcase" + i, Kind = (string)arr[i]?["Kind"] ?? "text", Text = (string)arr[i]?["Text"] ?? "", At = DateTime.Now.AddMinutes(-(i * 7 + 2)) });
            }
            catch (Exception ex) { Log.W("clip", "showcase clipboard unreadable: " + ex.Message); }
            svc.Clipboard.Showcase(items);
        }
        else if (cfg.ClipboardOn) svc.Clipboard.Start();
        svc.Clipboard.Changed += () => host.RequestFrame();
        KeepClips();
        MakeClipPanel();
        MakeSwitcher();
        MakeArranger();

        svc.Ha = new HomeAssistant(clock) { BaseUrl = () => HomeAssistant.CleanUrl(cfg.HaBaseUrl), Token = () => cfg.HaToken, Wanted = () => cfg.HaEntities };
        svc.Ha.Changed += () => { host.RequestFrame(); island.ActivityChanged(); };   // its tab can appear, its tiles change the height

        svc.Spotify = new SpotifyService(clock) { ClientId = () => cfg.SpotifyClientId, TokenFile = Paths.SpotifyToken };
        svc.Spotify.Load();
        svc.Spotify.Changed += () => { host.RequestFrame(); settings?.Invalidate(); };
        svc.Weather = new WeatherService(clock, svc.Ha) { Cfg = () => cfg };
        svc.Weather.Changed += () => host.RequestFrame();
        if (cfg.Weather) svc.Weather.Start();

        svc.Search = new FileSearch { HideNote = Showcasing };
        svc.Search.Files = () => cfg.SearchFiles;
        svc.Search.Learn = () => cfg.SearchLearn;
        svc.Search.Memory = new SearchMemory(Paths.SearchMemory);
        Log.I("search", cfg.SearchFiles ? "search: apps and your folders" : "search: apps only");
        // built ahead of the first search, after startup has settled
        Ui.After(20, () => svc.Search.Warm());

        svc.Bluetooth = new BluetoothService(clock);
        svc.Bluetooth.RadioChanged += on => { if (cfg.BluetoothAlerts) island.Alert(Alerts.BluetoothRadio(on)); };
        svc.Bluetooth.DeviceChanged += OnBtDevice;
        svc.Bluetooth.Changed += () => host.RequestFrame();
        svc.Switches = new QuickSwitches();
        svc.Switches.Changed += () => host.RequestFrame();
        // Windows' Focus is do not disturb: the island holds its notices too, however Focus was started
        svc.Switches.FocusChanged += on => island.SetWindowsFocus(on);
        if (Showcasing) svc.Switches.Showcase(); else _ = svc.Switches.StartAsync();
        // recordings (development only): made-up devices, so a take never shows anyone's own
        bool showDevices = Environment.GetEnvironmentVariable("ISOLA_SHOWCASE_DEVICES") == "1";
        if (showDevices)
            svc.Bluetooth.Showcase(new[]
            {
                new BtDevice { Id = "showcase-pods", Name = "AirPods Pro 2", Kind = "headphones", Connected = true },
                new BtDevice { Id = "showcase-mouse", Name = "Wireless Mouse", Kind = "mouse", Connected = true, Battery = 72 },
                new BtDevice { Id = "showcase-keys", Name = "Keyboard", Kind = "keyboard", Connected = true, Battery = 58 },
                new BtDevice { Id = "showcase-speaker", Name = "Bluetooth Speaker", Kind = "speaker", Connected = false },
            });
        else _ = svc.Bluetooth.StartAsync();

        svc.AirPods = new AirPodsService(clock)
        {
            AirPodsConnected = () => svc.Bluetooth.Devices.Any(d => d.IsAirPods && d.Connected),
        };
        svc.AirPods.Changed += () => host.RequestFrame();
        svc.Bluetooth.Changed += () => { if (cfg.AirPods) svc.AirPods.DevicesChanged(); };
        if (showDevices)
        {
            var ps = svc.AirPods.State;
            ps.Name = "AirPods Pro 2"; ps.Left = 80; ps.Right = 80; ps.Case = 60; ps.CaseCharging = true;
            ps.LeftInEar = true; ps.RightInEar = true; ps.Connected = true; ps.Source = "BLE"; ps.UpdatedAt = clock.Now;
        }
        else if (cfg.AirPods) svc.AirPods.Start();

        svc.Updates = new Updater(clock) { Cfg = () => cfg };
        svc.Feedback = new Feedback(Paths.FeedbackState);
        // news of the person's own feedback: looked for a minute after launch, then every few hours, and again as
        // soon as a change still settling will have stood long enough (Feedback.Settle)
        Ui.After(Feedback.NewsFirst, CheckFeedbackNews);
        svc.Releases = new ReleaseNotes(clock);
        svc.Lyrics = new LyricsService(clock);
        svc.Lyrics.Changed += () => { island.Retarget(); island.Host.RequestFrame(); };
        svc.Releases.Changed += () => settings?.Invalidate();
        svc.Web = new WebAnswers();
        sensors = new SensorActivity();
        privacy = new PrivacyWatch(clock, () => PrivacyWatch.Live(() => svc.Audio.RecordingPids(), () => sensors.Now), background: true);
        privacy.Changed += (device, app, on) => { if (cfg.DeviceUseNotices) island.Alert(Alerts.DeviceUse(device, app, on)); };
        if (cfg.DeviceUseNotices) { sensors.Start(svc.Audio.Wrappers); privacy.Start(); }
        privacyOn = cfg.DeviceUseNotices;
        svc.Tools = new DownloadTools(Paths.DownloadTools, clock) { Enabled = () => cfg.Downloads, AutoUpdate = () => cfg.AutoUpdate, RemovedNote = Paths.ToolsRemoved, Metered = DownloadTools.OnMetered };
        svc.Downloads = new Downloads(Paths.DownloadsHistory, svc.Tools) { Cfg = () => cfg, Shelf = svc.Shelf };
        int downloading = 0;
        if (!Showcasing) Ui.After(4, svc.Downloads.Resume);   // what an update, a restart or a power cut interrupted
        svc.Downloads.Changed += () =>
        {
            island.Host.RequestFrame();
            KeepAwake(svc.Downloads.Working);
            // a download starting or the last one ending changes the island's live activity
            int now = svc.Downloads.ActiveCount;
            if ((now > 0) != (downloading > 0)) island.ActivityChanged();
            downloading = now;
        };
        svc.Tools.Changed += () => { island.Host.RequestFrame(); settings?.Invalidate(); CaptureOverlay.Redraw(); };
        // capture mode's modes that need something first: recording needs Isola's own FFmpeg, copying text a language
        // Windows can read. Until it's there the mode shows what's missing and a button that gets it, instead of an
        // area picker that would only fail at the end
        CaptureOverlay.Needs = k =>
        {
            if (CaptureOverlay.Records(k) && !svc.Tools.Has(DownloadTools.All.First(t => t.Id == "ffmpeg")))
                return new CaptureOverlay.Need("Recording needs FFmpeg",
                    "Isola downloads its own copy once, about 100 MB from FFmpeg's builds on GitHub, and records only with that one. Screenshots, text and colors work without it.",
                    "Download FFmpeg", () => { _ = svc.Tools.EnsureAsync("ffmpeg"); CaptureOverlay.Redraw(); },
                    () => svc.Tools.Busy, () => svc.Tools.Progress,
                    () => svc.Tools.Busy ? svc.Tools.Status : svc.Tools.Status.StartsWith("Couldn't") ? svc.Tools.Status : null);
            if (k == CaptureOverlay.Kind.Text && !TextRecognition.CanRead)
                return new CaptureOverlay.Need("Windows can't read text yet",
                    "Copying text uses Windows' own text recognition, which comes with a language. Add one in Settings -> Time & language -> Language & region, with its optional features.",
                    "Open language settings", () => Services.Shell.Open("ms-settings:regionlanguage"));
            return null;
        };
        svc.Downloads.Finished += job => island.Alert(job.State == "done"
            ? Alerts.DownloadDone(job, () => Services.Shell.Open(job.Output), () => Services.Shell.RevealInExplorer(job.Output))
            : Alerts.DownloadFailed(job, () => svc.Downloads.Retry(job)));
        FileFacts.Changed = () => { island.Host.RequestFrame(); switcher?.View.PictureCame(); };
        svc.Downloads.BatchFinished += jobs => island.Alert(Alerts.BatchDone(jobs,
            () => { if (jobs.FirstOrDefault(j => j.State == "done") is { } j) Services.Shell.RevealInExplorer(j.Output); },
            () => { foreach (var j in jobs.Where(j => j.State == "failed").ToList()) svc.Downloads.Retry(j); }));
        if (!Showcasing) svc.Tools.Start();
        browserDownloads = new BrowserDownloads(svc.Downloads, KnownFolders.Downloads, () => cfg.BrowserDownloads);
        if (!Showcasing) browserDownloads.Start();
        // "is available, downloading" only for a download that's taking a while: a quick one finished and restarted
        // Isola within seconds, so it and "Updated to" after the restart read as the same notice twice
        svc.Updates.Found += v => Ui.After(Alerts.AnnounceUpdateAfter, () => { if (Alerts.AnnounceFound(svc.Updates.Phase, svc.Updates.Incoming, v, CompactPage.Pick(island))) island.Alert(Alerts.UpdateFound(Updater.Short(v))); });
        bool updating = false, fetching = false;
        // starting or finishing changes the island's live activity (a redraw alone kept the song on it)
        svc.Updates.Changed += () => { island.Host.RequestFrame(); if ((svc.Updates.Phase != null) != updating) { updating = !updating; island.ActivityChanged(); } };
        svc.Tools.Changed += () => { if ((svc.Tools.Fetching != null) != fetching) { fetching = !fetching; island.ActivityChanged(); } };
        svc.Tools.Fetched += got => { if (cfg.Downloads) island.Alert(Alerts.ToolsFetched(got)); };
        svc.Tools.Removed += freed => island.Alert(Alerts.ToolsRemoved(freed));
        // a moment of "Installing v..." on the island first (the setup waits for Isola to close anyway)
        svc.Updates.Blocked += UpdateBlocked;
        svc.Updates.Installing += v => { Log.I("update", "handing over to the installer"); island.Host.RequestFrame(); Ui.After(Updater.ShowInstallingFor, () => { Log.Flush(); quit = true; }); };
        // never in the middle of something its few seconds away would spoil
        svc.Updates.WaitsFor = () => recorder is { Recording: true } or { Starting: true } ? "the recording ends" : CaptureOverlay.Active ? "the capture is done"
            : svc.Calls?.Current != null ? "the call ends" : island.Prompting ? "the teleprompter closes" : island.Mode is Mode.Expanded or Mode.Search ? "the island closes" : null;
        svc.Updates.Start();
        if (Packaging.IsStore) Log.D("app", $"started again by Windows after a Store update: 0x{Win32.RegisterApplicationRestart("--restarted", AfterUpdateOnly):x}");
        // the Store version asks for a review once a month (the GitHub version never does)
        if (Packaging.IsStore && !Showcasing && Shared.Switchover.GitHubInstalled())
            Ui.After(6, () => island.Alert(Alerts.GitHubCopy(() =>
            {
                Log.I("app", "bringing the GitHub install's settings over");
                Win32.StartDetached(Environment.ProcessPath, "--replace-github");
                Log.Flush(); quit = true;
            })));
        if (!Showcasing && cfg.Introduce.Count > 0)
        {
            void Introduce()
            {
                if (cfg.Introduce.Count == 0) return;
                Ui.After(30, Introduce);
                if (Introductions.Tick(island, cfg, clock.Wall, svc.Notifications.Reading, WeatherService.SetUp(cfg, svc.Ha?.Configured == true),
                    () => { cfg.Notifications = false; SaveConfig(); island.ApplyConfig(cfg); if (!FeedWanted(cfg)) svc.Notifications.Stop(); },
                    () => { OpenSettings("Widgets"); settings?.EditCity(); })) SaveConfig();
            }
            Ui.After(25, Introduce);   // after its hello
        }
        if (Packaging.IsStore)
        {
            // the Store updates this version itself, when it gets round to it: say when an update is waiting there
            svc.StoreUpdates = new StoreUpdates(svc.Updates.Current);
            void CheckStore()
            {
                Ui.After(Updater.CheckEvery, CheckStore);
                _ = svc.StoreUpdates.CheckAsync().ContinueWith(t => Ui.Post(() =>
                {
                    settings?.Invalidate();
                    if (t.Result) TellOfUpdate();
                }));
            }
            // both notices wait for someone to be at the PC, and not in a call or recording the screen
            bool There() => Win32.IdleMilliseconds() < 60_000 && svc.Calls?.Current == null && recorder is not ({ Recording: true } or { Starting: true }) && !CaptureOverlay.Active;
            long tellTimer = 0;
            void TellOfUpdate()
            {
                Ui.Cancel(ref tellTimer);
                if (!svc.StoreUpdates.Tell(island, There(), () => Services.Shell.Open(StoreUpdates.ProductPage)) && svc.StoreUpdates.Untold) tellTimer = Ui.After(15, TellOfUpdate);
            }
            Ui.After(45, CheckStore);
            var review = new ReviewAsk(Paths.ReviewState);
            // a click opens the Store's rating form; it says whether a review was sent (see ReviewAsk)
            void OpenReview() => _ = ReviewAsk.StoreForm(host.Input).ContinueWith(t => Ui.Post(() =>
                review.Clicked(t.Result, () => Services.Shell.Open(ReviewAsk.StoreReview))));
            void AskForReview() { if (review.Done.Length > 0) return; Ui.After(60, AskForReview); review.Tick(island, clock.Wall, OpenReview, There()); }
            Ui.After(60, AskForReview);
        }

        // a previous run that never put Windows' banners back (power loss, both
        // it and its watcher killed): put them back before anything else
        // the Store version writes Windows' settings through its copy outside the package (OutsidePackage)
        IBannerStore bannerStore = Packaging.IsPackaged ? new HelperBanners() : new RegistryBanners();
        // moved from the Store version to this one: its copy has no use here (still in use: its watcher is finishing; next time)
        if (!Packaging.IsPackaged && Directory.Exists(OutsidePackage.Dir)) try { Directory.Delete(OutsidePackage.Dir, true); } catch { }
        WindowsBanners.RestoreJournal(bannerStore, Paths.BannerJournal);
        banners = new WindowsBanners(bannerStore, Paths.BannerJournal) { Exempt = a => WindowsBanners.DefaultExempt(a) || bannerExempt.Contains(a) && !AppOff(a) };
        foreach (var app in cfg.LiveNotificationApps) bannerExempt.Add(app);   // their banners stay Windows' (OnNotification)
        Ui.After(1.0, BannerTick);
        // the watcher runs always: it also brings the island back after a crash
        Ui.After(2.0, StartBannerGuard);

        svc.Notifications = new NotificationFeed(clock);
        svc.Notifications.Listed += LearnApps;   // before it's shown: an app that starts turned off is off for its first one
        svc.Notifications.Arrived += OnNotification;
        // one is on its way: the output wakes while it's being read, so its chime doesn't wait for that after
        svc.Notifications.Stirring += () => { if (cfg.Sounds && cfg.NotificationSound) Sounds.Expect(2); announcer?.Near(); };
        ToastActions.WarmShortcuts();   // which apps take a notification's click through a handler on their shortcut
        svc.Notifications.Removed += n => NotificationLeft(island, tookOff, n);
        island.StartCapture = k => StartCapture(k switch
        {
            "text" => CaptureOverlay.Kind.Text, "color" => CaptureOverlay.Kind.Color, "video" or "record" => CaptureOverlay.Kind.Video,
            "gif" => CaptureOverlay.Kind.Gif, _ => CaptureOverlay.Kind.Screenshot,
        }, true);
        island.Recording = () => recorder?.Recording == true;
        island.PreviewPopups = PreviewPopups;
        // the chosen sounds, built in the background now so the first one plays without a wait
        WatchSinking();
        { var c0 = cfg; Task.Run(() => { foreach (var k in Sounds.All) Sounds.Warm(k, ToneFor(c0, k)); foreach (var m in Sounds.CaptureMoments) Sounds.Warm(Sounds.Capture, m); }); }
        var sounds = new AlertSounds(() => cfg, () => svc.Media?.Current is { Playing: true },
            () => svc.Media is MediaService ms ? ms.HeardWithin(MediaService.SilentAfter) : svc.Media?.Sounding ?? false, ducker);
        // while you play (the strip over a game) the island makes no sound, whatever the setting for while media
        // plays says: a chime or a ringtone over a game's own sound
        sounds.Silenced = () => island.StripInGame;
        svc.Voices = new Services.Voice.VoicePack(Paths.Voices);
        svc.Voices.Changed += () => settings?.Invalidate();
        svc.Voice = new Services.Voice.VoiceClient(Paths.Voices) { Failing = MendVoices };
        announcer = new Announcer(() => cfg, svc.Voices.Has, svc.Voice, () => svc.Media?.Current is { Playing: true } && (svc.Media is MediaService mv ? mv.HeardWithin(MediaService.SilentAfter) : svc.Media.Sounding), ducker)
        {
            InGame = () => island.StripInGame || island.Exclusive,
            // the calls the island watches, or, with that turned off, whatever is using the microphone now
            InCall = () => svc.Calls?.Current != null || !cfg.AppCalls && CallWatch.Live(() => svc.Audio.RecordingPids()).Count > 0,
            Locked = () => locked, Headphones = () => AudioService.Private(svc.Audio.Heard(), cfg.OutputKinds),
        };
        island.PutAway = announcer.Dismissed;
        island.ReadOut = announcer.Reads;
        // a download that didn't finish last time (offline, the PC turned off) goes on, once things are quiet
        if (!Showcasing) Ui.After(12, GetVoices);
        island.SoundOn = a => announcer.On(a, sounds.On);
        island.SoundOff = sounds.Off;
        island.SentAway = () => { sounds.Quiet(); announcer.Quiet("the island was sent away"); };
        island.TellAside = () => island.Alert(Alerts.InTheWay(cfg.AsideCtrl, cfg.AsideShake));
        island.TipsChanged = SaveConfig;
        island.SoundNear = sounds.Near;
        if (FeedWanted(cfg)) _ = svc.Notifications.StartAsync();
    }

    /// <summary>
    /// Phone Link calls arrive as notifications, so the feed runs for either
    /// switch. It used to start only for "Notifications", which is off by
    /// default: with just "Phone calls" on, no call ever reached the island.
    /// </summary>
    internal static bool FeedWanted(Config c) => c.Notifications || c.Calls;

    // ---- Windows' own banners ------------------------------------------------
    WindowsBanners banners;
    /// <summary>
    /// The clock or the time zone was changed (a flight, "Set time zone automatically"). .NET reads the zone once and
    /// keeps it: every time on the island, and every reminder and meeting, stayed in the old one until Isola restarted.
    /// </summary>
    void TimeChanged()
    {
        var was = TimeZoneInfo.Local;
        TimeZoneInfo.ClearCachedData();
        bool moved = !was.Equals(TimeZoneInfo.Local);
        Log.I("app", moved ? "the time zone changed" : "the clock was set");
        svc.ReminderClock?.Check();
        if (svc.Calendar.On) { if (moved) _ = svc.Calendar.Refresh(); else svc.Calendar.Check(); }
        island.ActivityChanged(); host.RequestFrame();
    }

    bool ending;   // Windows is signing out or shutting down
    /// <summary>WM_ENDSESSION for this app alone (ENDSESSION_CLOSEAPP), not the whole sign-in.</summary>
    internal static bool OnlyIsola(nint lParam) => (lParam & 1) != 0;
    /// <summary>
    /// How Windows starts the Store version again after updating it while it ran; without this the island stayed gone
    /// until the next sign-in. Not after a crash or a hang (the watcher does that) nor a reboot (the startup task does).
    /// </summary>
    internal const uint AfterUpdateOnly = 1 | 2 | 8;
    readonly HashSet<string> bannerExempt = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Apps turned off on the island whose key in Windows' settings isn't the one in the list (a browser's second
    /// profile, a name typed before there was a list), by that key.
    /// </summary>
    readonly Dictionary<string, NotificationItem> offKeys = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Turned off in Settings -> Notifications -> Apps: it pops up nowhere, on the island or from Windows, and only waits in the notification center.</summary>
    bool AppOff(string key) => NotificationApps.IsOff(cfg, key) || offKeys.TryGetValue(key, out var n) && !NotificationApps.Shows(cfg, n);
    bool bannerRescan, guardStarted;
    double bannerWantSince = -1, bannerScannedAt;

    static IEnumerable<string> BannerKeys(NotificationItem n)
    {
        if (!string.IsNullOrEmpty(n.AppId)) yield return n.AppId;
        if (n.Bundle != null) yield return PhoneLink.Package + "!YourPhoneNotifications_" + n.Bundle;
    }

    // The Store version can't change Windows' real notification settings: its
    // registry writes go to a private copy (Microsoft didn't grant the capability
    // that turns that off), so Settings sends people to Windows' own page instead.
    // Only once Windows lets Isola read notifications: they're on by default, and someone who says no to Windows'
    // question would otherwise have had no popups at all.
    internal static bool BannersWanted(Config c, bool islandCanShow, bool reading) => c.Notifications && islandCanShow && reading;

    /// <summary>
    /// Every second: banners off only while the island can show notifications.
    /// Back on at once when it can't; off again only after it has been able to
    /// for 2 s, so a flickering fullscreen state doesn't churn the registry.
    /// </summary>
    void BannerTick()
    {
        try
        {
            bool want = !ending && BannersWanted(cfg, island.CanShowAlerts, svc.Notifications.Reading);
            double now = clock.Now;
            // the apps turned off stay off while the island steps aside (a fullscreen app), when Windows shows the others'
            bool keep = !ending && cfg.Notifications && svc.Notifications.Reading;
            if (!want)
            {
                bannerWantSince = -1;
                if (banners.Active || !keep && banners.Count > 0 && !banners.Busy) banners.RestoreSoon(!island.CanShowAlerts ? "the island can't show alerts right now" : svc.Notifications.Reading ? "setting off" : "Windows doesn't let Isola read notifications", keep ? AppOff : null);
                else if (keep && (bannerRescan || bannerScannedAt == 0))
                {
                    StartBannerGuard();
                    banners.SuppressSoon(() => bannerWantSince < 0 && !ending, () => movedLast, AppOff);
                    bannerScannedAt = now; bannerRescan = false;
                }
            }
            else
            {
                if (bannerWantSince < 0) bannerWantSince = now;
                bool scan = !banners.Active ? now - bannerWantSince >= 2 : bannerRescan || now - bannerScannedAt > 60;
                if (scan)
                {
                    StartBannerGuard();
                    banners.SuppressSoon(() => bannerWantSince >= 0, () => movedLast);
                    bannerScannedAt = now; bannerRescan = false;
                }
            }
        }
        catch (Exception ex) { Log.E("banners", "banner update failed", ex); }
        Ui.After(1.0, BannerTick);
    }

    void StartBannerGuard()
    {
        if (guardStarted || Environment.ProcessPath == null) return;
        guardStarted = true;
        // the Store version's watcher is its copy outside the package: there its writes reach Windows, and it
        // outlives the package being closed or uninstalled; it's told where the journal really is
        string exe = OutsidePackage.Helper();
        if (exe == null) { Log.W("banners", "couldn't start the watcher; the next start restores anything left"); return; }
        string extra = Packaging.IsPackaged ? $" --store --journal \"{Path.Combine(OutsidePackage.RealPath(Paths.Home), Path.GetFileName(Paths.BannerJournal))}\"" : "";
        // Two hops: a launcher that starts the watcher and exits at once, so the
        // watcher has no living parent and "End process tree" on the island
        // can't reach it. Each hop leaves the island's job object where allowed:
        // a tool that ended the island's job took the watcher with it, and the
        // banners stayed off until the next start restored them.
        uint pid = Win32.StartDetached(exe, $"--banner-guard-launch {Environment.ProcessId}{extra}");
        if (pid != 0) Log.I("banners", "watcher started: Windows' popups come back and a crash restarts the island");
        else Log.W("banners", "couldn't start the watcher; the next start restores anything left");
    }

    void BatteryAlert(string e)
    {
        if (e is "plugged" or "unplugged" or "low" or "full") island.Alert(Alerts.Battery(e, svc.Battery.Percent));
    }

    void OnBtDevice(BtDevice d, bool connected)
    {
        if (!cfg.BluetoothAlerts) return;
        island.Alert(Alerts.Device(d.Id, d.Name, d.Glyph, connected, d.Battery, d.IsAirPods && cfg.AirPods ? svc.AirPods?.State : null));
    }

    void OnNotification(NotificationItem n)
    {
        if (BackFromWindows(cfg, n.AppId, ToastActions.Ready ? ToastActions.ActivatorFor(n.AppId) : null))
        {
            Log.I("toast", $"{n.App}: it can be handed its clicks now; its notifications come to the island again");
            SaveConfig(); bannerExempt.Remove(n.AppId); bannerRescan = true;
        }
        // an app whose notifications Windows shows (only it can act on them, below): this one too. A plain one from it
        // came up in both places, as its banners are on again
        if (!n.IsCall && WindowsShows(cfg, n, banners is { Active: true })) return;
        if (n.IsCall && cfg.Calls)
        {
            // Phone Link's own icon says nothing about who's calling (and only showed when its lookup worked,
            // the phone glyph otherwise): a call shows the caller's initials, as the iPhone does, unless a phone
            // app relayed it (a WhatsApp call keeps WhatsApp's icon)
            island.Alert(Alerts.Call(n.Id.ToString(), n.Caller.Length > 0 ? n.Caller : n.Title, n.Bundle != null ? n.Icon : null, () => CallButton(n, false), () => CallButton(n, true), () => Services.Shell.Open("ms-phone:")));
            return;
        }
        if (!cfg.Notifications) return;
        if (!NotificationApps.Shows(cfg, n))
        {
            // off is off: Windows' popup for it stays off too. (A phone app's key in Windows is told from its place in
            // the list; Phone Link's own is everyone's on the phone)
            if (NotificationApps.Of(n) is not { phone: true } && !string.IsNullOrEmpty(n.AppId) && !AppOff(n.AppId)) { offKeys[n.AppId] = n; bannerRescan = true; }
            if (BannerKeys(n).Any(k => banners?.WouldShow(k) == true)) bannerRescan = true;
            return;
        }
        // An app whose notifications only it can act on, while it waits (Git's updater gives its Yes and No 15 s):
        // nothing passed on from the island would reach it, so its banners stay Windows' own, where a click does.
        // Its first one was already off Windows' screen: it shows here, and a click opens the notification center.
        // (only once the Start menu's shortcuts are read: before, Chrome's handler, on its shortcut, isn't known yet)
        bool live = ToastActions.Ready && ToastActions.LiveOnly(n.Toast, n.AppId, n.Toast != null ? ToastActions.ActivatorFor(n.AppId) : null);
        if (live && !string.IsNullOrEmpty(n.AppId))
        {
            // kept for good, so it's checked against the shortcuts as they are now: one installed since they were read
            // (Discord, set up while Isola runs) has a handler not known yet, and was left to Windows for ever
            ToastActions.WarmShortcuts(force: true, () => Ui.Post(() =>
            {
                if (!ToastActions.LiveOnly(n.Toast, n.AppId, ToastActions.ActivatorFor(n.AppId))) return;
                if (!cfg.LiveNotificationApps.Contains(n.AppId, StringComparer.OrdinalIgnoreCase))
                {
                    cfg.LiveNotificationApps.Add(n.AppId); SaveConfig();
                    Log.I("toast", $"{n.App}: only the app itself can act on its notifications; its banners stay Windows' own");
                }
                bannerExempt.Add(n.AppId); banners?.Release(n.AppId);
            }));
        }
        // an app Windows hadn't seen before has a settings key only now
        if (banners is { Active: true } && BannerKeys(n).Any(k => !banners.Exempt(k))) bannerRescan = true;
        // Phone Link's own notification with no phone app behind it is a text (a relayed app has its name)
        var alert = NotificationApps.IsText(n)
            ? Alerts.Text(n.Id.ToString(), n.Title, cfg.NotificationPreviews ? n.Body : "", cfg.AlertSeconds)
            : Alerts.Notification(n.Id.ToString(), n.Via.Length > 0 ? $"{n.App} · {n.Via}" : n.App, n.Title, cfg.NotificationPreviews ? n.Body : "", n.Icon, cfg.AlertSeconds);
        Aloud(cfg, n, alert);
        // a click does what Windows' banner would, and its buttons come along (Dismiss, Stop reminders, Yes)
        alert.Opens = () => ActivateToast(n, null);
        Alerts.FromToast(alert, n.Toast, n.Avatar, ToastActions.CanReply(n.AppId),
            button => ActivateToast(n, button), (button, typed) => ActivateToast(n, button, typed));
        island.Alert(Alerts.OfferCode(alert, OneTimeCode.Find(n.Title, n.Body), cfg.NotificationPreviews, CopyCode));
        // an app's first notification ever: its banner couldn't be turned off beforehand (Windows makes an app's
        // settings only as it first notifies), so Windows showed it too. The island has it (and Recent keeps it):
        // it's taken off Windows' screen, and the app's banners are off from now on.
        // (never one only its app can act on: taking it away is what its app hears as "ignored")
        if (!live && banners is { Active: true } && BannerKeys(n).Any(k => banners.WouldShow(k)))
        {
            Log.I("banners", $"{n.App}: its first notification showed in Windows too; taken off Windows' screen");
            tookOff.Add(n.Id);
            svc.Notifications.Remove(n.Id);
        }
    }

    /// <summary>What's read out for a notification: nothing for an app that's turned off for it in Settings.</summary>
    internal static void Aloud(Config cfg, NotificationItem n, Alert alert)
    {
        if (alert.Unsaid = !NotificationApps.Announces(cfg, n)) return;
        alert.Spoken = (NotificationApps.IsText(n) ? "Messages" : n.App, n.Title, cfg.NotificationPreviews ? n.Body : "");
        if (NotificationFeed.Ringing(n) is { } ringing) alert.Says = new("call", ringing, 0, n.App);   // WhatsApp's or Teams' own call
        else if (n.Toast?.Scenario is "reminder" or "alarm") alert.Says = new("plain");                 // a calendar's: its title is no sender
    }
    /// <summary>The apps these are from join the list in Settings -> Notifications.</summary>
    void LearnApps(IReadOnlyCollection<NotificationItem> items)
    {
        if (cfg.Notifications && NotificationApps.Learn(cfg, items)) SaveConfig();
    }
    static string OffApps(Config c) => string.Join('\n', c.NotificationApps.Where(a => !a.Show).Select(a => a.Key));

    /// <summary>An app left to Windows that has registered a handler since: it's taken off that list. True when it was on it.</summary>
    internal static bool BackFromWindows(Config cfg, string aumid, Guid? activator) =>
        activator is { } g && g != Guid.Empty && cfg.LiveNotificationApps.RemoveAll(a => a.Equals(aumid, StringComparison.OrdinalIgnoreCase)) > 0;

    /// <summary>Its app's banners are left to Windows while the others' are off, so Windows is showing this one.</summary>
    internal static bool WindowsShows(Config cfg, NotificationItem n, bool bannersOff) =>
        bannersOff && !string.IsNullOrEmpty(n.AppId) && cfg.LiveNotificationApps.Contains(n.AppId, StringComparer.OrdinalIgnoreCase);

    readonly HashSet<uint> tookOff = new();

    /// <summary>
    /// A notification left Windows' notification center. Dismissed there, or the call ended: gone from the island too,
    /// queued or showing, its buttons with it. One Isola took off Windows' screen itself (an app's first, which Windows
    /// showed as well) stays for its full time: closing it here took it from both screens after a second, or before it
    /// was ever shown when another was up.
    /// </summary>
    internal static void NotificationLeft(Island.Island island, HashSet<uint> tookOff, NotificationItem n)
    {
        if (!tookOff.Remove(n.Id)) island.NotificationGone((n.IsCall ? "call:" : "notif:") + n.Id);
    }

    /// <summary>A click on a notification (or one of its buttons) does what it would on Windows' own banner.</summary>
    void ActivateToast(NotificationItem n, ToastButton button, string typed = null) =>
        ToastActions.Run(n.Toast, button, n.AppId,
            dismiss: () => svc.Notifications.Remove(n.Id),
            // only the app can take it, from Windows' own notification while it waits: press the same button there (in
            // the banner, or in the notification center, opened for it); it opened the center and left the rest to you
            whenLive: () => Task.Run(() =>
            {
                string label = button?.Label;
                if (PhoneLink.PressToast(n.Title, label)) return;
                Services.Shell.Open("ms-actioncenter:");
                for (int i = 0; i < 8; i++) { Thread.Sleep(250); if (PhoneLink.PressToast(n.Title, label)) return; }
                Log.W("toast", $"couldn't find \"{label ?? n.Title}\" on Windows' notification: left the notification center open");
            }),
            inputs: ToastActions.Inputs(n.Toast, button?.InputId, typed), cleared: !svc.Notifications.Has(n.Id),
            // a reply the app didn't take: its words aren't lost with the notice
            refused: typed == null ? null : () => Ui.Post(() => { Win32.SetClipboardText(typed); island.Alert(Alerts.ReplyNotSent(n.App)); }));

    /// <summary>Copies a one-time code, kept out of clipboard history (Isola's and Windows') and cloud sync.</summary>
    void CopyCode(string code)
    {
        Win32.SetClipboardSecret(code);
        island.Alert(Alerts.Copied());
    }

    /// <summary>
    /// Phone Link owns the call. Answer/Decline press the matching button on its
    /// incoming-call notification through UI Automation; if that window cannot
    /// be found, Phone Link is brought forward instead.
    /// </summary>
    static void CallButton(NotificationItem n, bool answer) => Task.Run(() =>   // looking through windows takes a moment
    {
        string label = PhoneLink.CallButton(n.Toast, answer);
        if (label != null && PhoneLink.PressToast(n.Lines.Count > 0 ? n.Lines[0] : n.Title, label)) return;
        if (!PhoneLink.PressCallButton(answer, label)) Services.Shell.Open("ms-phone:");
    });

    // ======================================================================
    // displays and fullscreen
    // ======================================================================

    void OnLaptopChanged()
    {
        var lap = displays.Laptop;
        host.Place(lap, cfg.Scale);
        island.SetLaptopPresent(lap != null);
        EvaluateFullscreen("display change");
    }

    void OnDisplayChanged(DisplayPath p, bool connected)
    {
        if (!cfg.DisplayAlerts) return;
        string name = string.IsNullOrEmpty(p.FriendlyName) ? p.Connector + " display" : p.FriendlyName;
        string detail = p.Width > 0 ? $"{p.Connector} · {p.Width}×{p.Height}{(p.Hz > 0 ? $" @ {p.Hz:0} Hz" : "")}" : p.Connector;
        island.Alert(Alerts.Display(name, detail, connected));
    }

    void HookWindows()
    {
        // Out-of-context WinEvents arrive as messages on this thread: no DLL is
        // injected anywhere, and nothing here can slow other apps down.
        var ranges = new (uint, uint)[]
        {
            (Win32.EVENT_SYSTEM_FOREGROUND, Win32.EVENT_SYSTEM_FOREGROUND),
            (Win32.EVENT_SYSTEM_MOVESIZEEND, Win32.EVENT_SYSTEM_MOVESIZEEND),
            (Win32.EVENT_SYSTEM_MINIMIZESTART, Win32.EVENT_SYSTEM_MINIMIZEEND),
            (Win32.EVENT_OBJECT_CLOAKED, Win32.EVENT_OBJECT_UNCLOAKED),
            (Win32.EVENT_OBJECT_SHOW, Win32.EVENT_OBJECT_HIDE),
        };
        var list = new List<nint>();
        foreach (var (a, b) in ranges)
        {
            nint h = Win32.SetWinEventHook(a, b, 0, &WinEvent, 0, 0, Win32.WINEVENT_OUTOFCONTEXT | Win32.WINEVENT_SKIPOWNPROCESS);
            if (h != 0) list.Add(h); else Log.W("app", $"WinEvent hook {a:X} failed");
        }
        hooks = list.ToArray();
        WatchMoves(Win32.GetForegroundWindow());   // the one in front already: no event tells of it until another comes
    }

    [UnmanagedCallersOnly]
    static void WinEvent(nint hook, uint ev, nint hwnd, int obj, int child, uint thread, uint time)
    {
        if (obj != Win32.OBJID_WINDOW || child != 0 || hwnd == 0) return;
        var app = current;
        if (app == null) return;
        if (ev is Win32.EVENT_OBJECT_SHOW or Win32.EVENT_OBJECT_HIDE)
        {
            // show/hide fire for every control; only top-level windows matter
            if (Win32.GetAncestor(hwnd, 2 /*GA_ROOT*/) != hwnd) return;
        }
        try { app.OnWinEvent(ev, hwnd); } catch (Exception ex) { Log.E("app", "WinEvent handler failed", ex); }
    }

    void OnWinEvent(uint ev, nint hwnd)
    {
        if (ev == Win32.EVENT_OBJECT_LOCATIONCHANGE)
        {
            if (hwnd == Win32.GetForegroundWindow())
            {
                LookOverFullscreen(hwnd);
                if (lastFront != (hwnd, Win32.IsZoomed(hwnd))) { lastFront = (hwnd, Win32.IsZoomed(hwnd)); LookMaximized(); }
            }
            // the window in front moved or changed size: maximizing Photos put it above the island (2026-12-08),
            // with no foreground change to look again after. A drag sends this every frame, so it starts a run of
            // checks at most every tenth of a second; the last run carries on past the end of the drag
            if (hwnd != Win32.GetForegroundWindow() || Ui.Clock.Now - lastMoveCheck < 0.1) return;
            lastMoveCheck = Ui.Clock.Now;
            RecheckSinking((s, a) => Ui.After(s, a), () => burst, b => burst = b, () => host.Resurface());
            return;
        }
        if (ev == Win32.EVENT_SYSTEM_FOREGROUND)
        {
            LookForExclusive();   // before anything goes on top of it
            // something else came forward: only if it went above the island (a topmost window over it), step back in
            // front of it; otherwise the island's windows are left exactly as they are
            if (cfg.KeepOnTop && hwnd != host.Input) host.Reassert(hwnd);
            // which window comes forward, for the log: on 2026-12-07 a game came forward by itself a moment after
            // the island put itself back on top, and nothing said which window, or why
            double since = Ui.Clock.Now - host.LastRepinned;
            if (since < 3) Log.I("focus", $"{Win32.ClassName(hwnd)} (pid {Pid(hwnd)}) came forward {since * 1000:0} ms after the island put itself back on top");
            else Log.D("focus", $"{Win32.ClassName(hwnd)} (pid {Pid(hwnd)}) in front");
            host.Resurface();
            // Windows puts the window it hands the focus to above every always-on-top window now and then, a moment
            // after this event (seen on 2026-12-08 with Chrome after Photos closed, with Photos, and with Roblox; a
            // plain always-on-top test window sank the same way, so it isn't the island's doing). The check above is
            // too early for it and the two-second one too late (the island was gone for up to two seconds), so it's
            // looked at again over the next second
            RecheckSinking((s, a) => Ui.After(s, a), () => burst, b => burst = b, () => host.Resurface());
            // listened to first, then looked at: a game tabbed back into fullscreen takes the screen as this comes, and a
            // move between the two would be missed
            WatchMoves(hwnd);
            LookOverFullscreen(hwnd);
            lastFront = (hwnd, Win32.IsZoomed(hwnd)); LookMaximized();
            switcher?.Windows.Came(hwnd);
            if (cfg.Arrange && arranger != null && !fullscreen.Ours.Contains(hwnd))
            {
                if (drag.Now != null) { if (!FullscreenDetector.Switching(Win32.ClassName(hwnd)) && exclusive.State() != 3) drag.CameForward(); }
                else arranger.Came(hwnd);
            }
            if (FullscreenDetector.Switching(Win32.ClassName(hwnd))) switcher?.WindowsCame(); else JudgeFront();
            UpdateHotkeys();
            UpdateRawInput();
            CheckLayout();
        }
        // coalesce bursts (a window opening fires several events) into one check
        if (fsTimer == 0) fsTimer = Ui.After(0.12, () => { fsTimer = 0; EvaluateFullscreen("window event"); });
    }

    void RegisterAppBar()
    {
        // An app bar is told by the shell when a fullscreen app opens or closes
        // (ABN_FULLSCREENAPP) - the same signal the taskbar uses to get out of
        // the way. It is a hint; the Z-order check decides.
        var abd = new APPBARDATA { cbSize = (uint)sizeof(APPBARDATA), hWnd = host.Input, uCallbackMessage = WM_APPBAR };
        Win32.SHAppBarMessage(Win32.ABM_NEW, ref abd);
    }

    static readonly bool Showcasing = Environment.GetEnvironmentVariable("ISOLA_SHOWCASE") is { Length: > 0 };

    void EvaluateFullscreen(string why)
    {
        // the island's screen: its own, or the game's while the strip follows a game there
        var lap = host.Monitor ?? displays?.Laptop;
        if (lap == null) return;
        nint front = Win32.GetForegroundWindow();
        fullscreen.Front(front, Win32.ClassName(front));
        nint fs = Playing(lap.Bounds);
        bool on = fs != 0;
        // told every time (it waits a moment before stepping aside, and one that ends meanwhile must call that off)
        if (on != island.Fullscreen || !on)
        {
            string what = on ? $"{Win32.ClassName(fs)} '{Trim(Win32.WindowText(fs))}' (pid {Pid(fs)})" : why;
            island.RequestFullscreen(on, what);
        }
        LookForExclusive();
        LookForGame();
        JudgeFront();   // now that it's known whether it's a game
        // a game switching to borderless or fullscreen re-creates or re-places its window, often in the topmost band,
        // without coming forward (no event for it): over the island's screen, the strip goes back above it
        // (not while it's still unknown whether the game is taking the screen for itself)
        if (on && KeepStripOver(cfg, island.StripOn) && alone == ExclusiveScreen.Answer.No) host.Reassert(fs);
        WatchCover(on ? fs : 0);
        // a game or a video fullscreen on any screen counts as being focused (notices can wait for it)
        // (a recording looks at its own screen only: a video fullscreen on another screen held its notices)
        island.SetAnyFullscreen(on || (!Showcasing && displays.Monitors.Any(m => Playing(m.Bounds) != 0)));
        // a slow safety net for transitions no event announces (F11 in some apps)
        Ui.Cancel(ref fsPoll);
        fsPoll = Ui.After(on ? 1.5 : 2.5, () => EvaluateFullscreen("poll"));
    }

    /// <summary>What's fullscreen on a screen, unless it's a game you've left for another program.</summary>
    nint Playing(RECT screen)
    {
        nint w = fullscreen.FullscreenOn(screen);
        return fullscreen.Left(w, gameWindows.ContainsValue(w)) ? 0 : w;
    }

    /// <summary>
    /// While the strip is over a fullscreen game, a quick look ten times a second at whether the game went back above
    /// it: some put themselves on top again on every click (Doom: The Dark Ages, borderless), with no event to say so,
    /// and the strip blinked out until the next check, every 1.5 s. A look is a walk over the few windows above the
    /// island; nothing moves unless the game really is over it.
    /// </summary>
    void WatchCover(nint fs)
    {
        Ui.Cancel(ref coverTimer);
        if (fs == 0 || !KeepStripOver(cfg, island.StripOn)) return;
        coverTimer = Ui.After(0.1, () =>
        {
            coverTimer = 0;
            if (!Win32.IsWindow(fs) || !island.StripOn) return;
            if (alone == ExclusiveScreen.Answer.No) host.Reassert(fs);
            WatchCover(fs);
        });
    }
    readonly OverFullscreen overFullscreen = new();

    readonly ExclusiveScreen exclusive = new();
    ExclusiveScreen.Answer alone; long aloneTimer; nint aloneGame; double aloneLeft;
    /// <summary>
    /// Whether the game in front has its screen to itself, and Isola off it if so. While anything of the island is over a
    /// fullscreen window it's asked ten times a second: a game can take the screen at any moment, with no event for it.
    /// </summary>
    void LookForExclusive()
    {
        if (displays == null) return;
        nint fg = Win32.GetForegroundWindow();
        if (fg == aloneGame) aloneLeft = clock.Now;
        if (ExclusiveScreen.Leaving(alone == ExclusiveScreen.Answer.Yes, fg, aloneGame, Win32.IsWindowVisible(aloneGame) && !Win32.IsIconic(aloneGame), clock.Now - aloneLeft))
        {
            // on its way out, between two windows, or as the screen changes mode: not the moment to come back over the game
            Ui.Cancel(ref aloneTimer); aloneTimer = Ui.After(0.1, () => { aloneTimer = 0; LookForExclusive(); if (alone != ExclusiveScreen.Answer.Yes) EvaluateFullscreen("the game let go of the screen"); });
            return;
        }
        // (OpenGL games never have it: the driver puts their frames on the screen another way, see OverFullscreen)
        bool could = fg != 0 && !fullscreen.Ours.Contains(fg) && !OverFullscreen.Knows(Win32.ClassName(fg));
        bool full = could && fullscreen.ForegroundFullscreen(h => Win32.MonitorRect(Win32.MonitorFromWindow(h, Win32.MONITOR_DEFAULTTONEAREST)));
        uint pid = could ? Pid(fg) : 0;

        alone = exclusive.Look(could ? Win32.ProcessPath(pid) ?? $"pid {pid}" : null, full, clock.Now);
        bool here = alone == ExclusiveScreen.Answer.Yes && SameScreen(MonitorOf(fg), host.Monitor ?? displays.Laptop);
        if (alone == ExclusiveScreen.Answer.Yes) { aloneGame = fg; aloneLeft = clock.Now; }
        bool wasShown = host.Shown;
        host.KeepOff(here);
        island.SetExclusive(here);
        // the picture its windows come back with is an empty one, not the island as it was
        if (here && wasShown) Frame();
        Ui.Cancel(ref aloneTimer);
        if (full && (host.Shown || alone == ExclusiveScreen.Answer.Unsure))
            aloneTimer = Ui.After(0.1, () => { aloneTimer = 0; var before = alone; LookForExclusive(); if (alone != before) LookForGame(); });
        JudgeFront();
    }
    /// <summary>
    /// Whether the window in front is an OpenGL game the strip is for, taking its screen (see <see cref="OverFullscreen"/>).
    /// Called as its window moves or comes forward, not only when the game is next looked at: it has to be before the
    /// game's next frame.
    /// </summary>
    void LookOverFullscreen(nint front)
    {
        nint held = overFullscreen.Held;
        if (held != 0 && front != held && Win32.IsWindow(held) && cfg.GameStrip && cfg.StripOverFullscreen) { overFullscreen.Away(); return; }
        uint pid = Pid(front);
        var mon = Win32.MonitorFromWindow(front, Win32.MONITOR_DEFAULTTONEAREST);
        bool strip = false; var on = Win32.MonitorRect(mon);
        if (cfg.StripOverFullscreen && games.Known.Contains(pid) && OverFullscreen.Knows(Win32.ClassName(front)) && displays != null)
        {
            bool here = cfg.StripFollowsGame || SameScreen(MonitorOf(front), displays.Laptop);
            strip = StaysOver(overFullscreen.Holds(front, on), here, cfg.GameStrip, StripWanted(stripByKey, stripKeyGame, pid, here, cfg.GameStrip));
        }
        overFullscreen.Look(strip ? front : 0, strip ? on : default, () => FrameCounter.Stats.Direct(pid), clock.Now);
    }
    /// <summary>
    /// Whether a fullscreen game's window is (or stays) a pixel taller. Not only while the strip shows: its key hides and
    /// shows it mid-game, and the window changing with it turned the screen black each time. So it's ready from the start
    /// where the strip is on, and once done it stays until the game leaves fullscreen.
    /// </summary>
    internal static bool StaysOver(bool held, bool here, bool setting, bool wanted) => held || setting && here || wanted;
    long coverTimer;

    int burst;
    double lastMoveCheck = double.NegativeInfinity;
    nint moveHook;
    uint moveHookPid;

    /// <summary>
    /// Hears when the window in front moves or changes size. The hook is for that window's process only and moves
    /// with the focus: a system-wide one would wake the island for every window and every move of the pointer.
    /// </summary>
    void WatchMoves(nint front)
    {
        uint pid = Pid(front);
        if (pid == moveHookPid || pid == (uint)Environment.ProcessId) return;
        if (moveHook != 0) Win32.UnhookWinEvent(moveHook);
        moveHook = Win32.SetWinEventHook(Win32.EVENT_OBJECT_LOCATIONCHANGE, Win32.EVENT_OBJECT_LOCATIONCHANGE, 0, &WinEvent, pid, 0,
            Win32.WINEVENT_OUTOFCONTEXT | Win32.WINEVENT_SKIPOWNPROCESS);
        moveHookPid = moveHook != 0 ? pid : 0;
    }

    /// <summary>When the island looks again after a window comes forward: soon enough that a sink shows for a frame or
    /// two at most, and on until Windows has settled.</summary>
    internal static readonly double[] SinkRechecks = { 0.03, 0.08, 0.16, 0.32, 0.64, 1.2 };

    /// <summary>
    /// Schedules <paramref name="check"/> at each of <see cref="SinkRechecks"/>. A window coming forward again
    /// starts a new run and the older one stops, so quick switching never stacks up checks.
    /// </summary>
    internal static void RecheckSinking(Func<double, Action, long> after, Func<int> current, Action<int> set, Action check)
    {
        int run = current() + 1;
        set(run);
        foreach (var d in SinkRechecks)
            after(d, () =>
            {
                if (current() != run) return;
                try { check(); } catch (Exception ex) { Log.E("host", "checking the window order failed", ex); }
            });
    }

    /// <summary>Every two seconds, whether the island sank under an app's window (see Host.Resurface).</summary>
    void WatchSinking()
    {
        Ui.After(2, () => { try { host.Resurface(); LookMaximized(); } catch (Exception ex) { Log.E("host", "checking the window order failed", ex); } WatchSinking(); });
    }

    static string Trim(string s) => s.Length > 40 ? s[..40] + "…" : s;
    static uint Pid(nint h) { Win32.GetWindowThreadProcessId(h, out uint p); return p; }

    // ======================================================================
    // hotkeys, raw keyboard (caps lock), layout
    // ======================================================================

    readonly HashSet<string> keysTaken = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Whether another app has these keys, so Windows refused them to Isola.</summary>
    public bool KeysTaken(string combo) => keysTaken.Contains(combo);

    /// <summary>Registers a shortcut; false when another app has it. One with no keys is left out.</summary>
    readonly KeyPresses presses = new();
    bool Claim(int id, string combo)
    {
        if (string.IsNullOrWhiteSpace(combo) || !Hotkey.TryParse(combo, out uint m, out uint k)) return true;
        if (Win32.RegisterHotKey(host.Input, id, m | Win32.MOD_NOREPEAT, k)) { keysTaken.Remove(combo); return true; }
        keysTaken.Add(combo);
        return false;
    }

    const int HK_TRY = 99;
    /// <summary>
    /// Whether a program has registered these keys with Windows. They're asked for and let go of at once: Windows says no
    /// when someone has them, and nothing is pressed or set off. (Isola's own are to be let go of first.)
    /// </summary>
    public bool KeysUsed(uint mods, uint vk)
    {
        if (!Win32.RegisterHotKey(host.Input, HK_TRY, mods | Win32.MOD_NOREPEAT, vk)) return true;
        Win32.UnregisterHotKey(host.Input, HK_TRY);
        return false;
    }

    bool hotkeysPaused;
    /// <summary>
    /// While Settings waits for a shortcut's keys, none of Isola's act on them, and nobody else's do either: the keys are
    /// picked out before they reach anyone (<see cref="PanelKeys.Catch"/>), so trying Win+E opens no folder.
    /// </summary>
    /// <param name="caught">a key pressed, with the modifiers held</param>
    public void PauseHotkeys(bool on, Action<uint, int> caught = null, nint window = 0)
    {
        if (clip != null) { clip.Keys.CatchFor = window; clip.Keys.Catch = on ? caught : null; }
        if (hotkeysPaused == on) return;
        hotkeysPaused = on;
        if (!on) { ReloadHotkeys(); return; }
        LetGoOfHotkeys();
    }

    void LetGoOfHotkeys()
    {
        foreach (int id in new[] { HK_SEARCH, HK_TOGGLE, HK_MUTE, HK_STRIP, HK_CAPTURE, HK_RECORD, HK_TEXT, HK_COLOR, HK_CLIP, HK_EMOJI, HK_OPEN }) Win32.UnregisterHotKey(host.Input, id);
        if (clip != null) clip.Keys.WinV = clip.Keys.WinDot = clip.Keys.Switch.On = false;
        hotkeysOn = false;
    }

    void UpdateHotkeys()
    {
        if (hotkeysPaused) return;
        // the launcher and the island have no place over a fullscreen game, and their keys (Alt+Space) may be the game's
        bool fsFg = fullscreen.ForegroundFullscreen(h => Win32.MonitorRect(Win32.MonitorFromWindow(h, Win32.MONITOR_DEFAULTTONEAREST)));
        bool want = !fsFg;
        if (want == hotkeysOn) return;
        if (want)
        {
            var problems = new List<string>();
            if (cfg.Search && !Claim(HK_SEARCH, cfg.SearchHotkey))
                problems.Add($"{cfg.SearchHotkey} is already used by another app");
            if (!Claim(HK_TOGGLE, cfg.ToggleHotkey))
                problems.Add($"{cfg.ToggleHotkey} is already used by another app");
            if (!Claim(HK_OPEN, cfg.IslandHotkey))
                problems.Add($"{cfg.IslandHotkey} is already used by another app");
            hotkeyProblem = string.Join("; ", problems);
            if (problems.Count > 0) Log.W("keys", hotkeyProblem);
            else Log.D("keys", $"hotkeys on: search {cfg.SearchHotkey}, toggle {cfg.ToggleHotkey}, open {cfg.IslandHotkey}");
        }
        else
        {
            Win32.UnregisterHotKey(host.Input, HK_SEARCH); Win32.UnregisterHotKey(host.Input, HK_TOGGLE); Win32.UnregisterHotKey(host.Input, HK_OPEN);
            Log.D("keys", "fullscreen app in front: hotkeys released so the game/video gets every key");
        }
        hotkeysOn = want;
    }

    public void ReloadHotkeys()
    {
        // all of them before any is claimed: keys moved from one shortcut to another (Reset to defaults) were still held
        // by the old one, and Settings said another app had them
        LetGoOfHotkeys(); keysTaken.Clear();
        UpdateHotkeys();
        RegisterGameKeys();
    }

    string gameKeyProblem = "";

    /// <summary>
    /// The keys that stay registered while a game is fullscreen (the others are let go so the game gets them): the
    /// microphone's mute, which matters most mid-game on a call.
    /// </summary>
    void RegisterGameKeys()
    {
        if (hotkeysPaused) return;
        Win32.UnregisterHotKey(host.Input, HK_MUTE);
        gameKeyProblem = "";
        if (!Claim(HK_MUTE, cfg.MuteHotkey))
            gameKeyProblem = $"{cfg.MuteHotkey} is already used by another app";
        Win32.UnregisterHotKey(host.Input, HK_STRIP);
        if (!Claim(HK_STRIP, cfg.StripHotkey))
            gameKeyProblem = (gameKeyProblem.Length > 0 ? gameKeyProblem + "; " : "") + $"{cfg.StripHotkey} is already used by another app";
        if (clip != null) { var (_, _, winV, winDot) = ClipPanel.KeysFor(cfg); clip.Keys.WinV = winV; clip.Keys.WinDot = winDot; }
        var panel = ClipPanel.KeysFor(cfg, clip?.Keys.Refused == true);
        // the capture keys stay too: a screenshot of a game is one of the main things they're for
        foreach (var (id, key) in new[] { (HK_CAPTURE, cfg.CaptureHotkey), (HK_RECORD, cfg.RecordHotkey), (HK_TEXT, cfg.TextHotkey), (HK_COLOR, cfg.ColorHotkey), (HK_CLIP, panel.Clip), (HK_EMOJI, panel.Emoji) })
        {
            Win32.UnregisterHotKey(host.Input, id);
            if (!Claim(id, key))
                gameKeyProblem = (gameKeyProblem.Length > 0 ? gameKeyProblem + "; " : "") + $"{key} is already used by another app";
        }
        if (gameKeyProblem.Length > 0) Log.W("keys", gameKeyProblem);
        if (clip != null)
        {
            clip.Keys.Shortcuts = new[] { panel.Clip, panel.Emoji }.Select(s => Hotkey.TryParse(s, out uint m, out uint k) ? (m, k) : default).ToArray();
            if (cfg.ClipboardPanel) Glyphs.Warm(); else clip.Close("turned off");
            if (!cfg.AltTab) switcher?.Mended();
            bool alt = cfg.AltTab && !Showcasing && switcher?.Broken != true;
            if (alt && !clip.Keys.Switch.On) JudgeFront();
            clip.Keys.Switch.AppKey = cfg.AltTabSameApp;
            clip.Keys.Switch.Stay = cfg.AltTabStays;
            clip.Keys.Switch.On = alt;
            if (!alt) switcher?.Close("turned off", now: true);
        }
        SyncArranging();
    }

    // ---- the window switcher ------------------------------------------------------------------------------------

    WindowSwitcher switcher;

    void MakeSwitcher()
    {
        Overlays.Behind = h => Overlays.Through(h, (clip?.Hwnd ?? 0, clip?.Target ?? 0), (switcher?.Stage ?? 0, switcher?.From ?? 0), (host.Input, host.prevForeground));
        // the three over each other, and over a capture: one thing answers a key or a click, the topmost
        CaptureOverlay.Covered = () => clip.Open || switcher.Open || host.HasKeyboard;
        CaptureOverlay.Uncover = why =>
        {
            if (clip.Open) clip.Close(why);
            else if (switcher.Open) switcher.Close(why);
            else island.CloseToRest(why);
        };
        CaptureOverlay.KeysTaken = () => clip.Keys.Open;
        CaptureOverlay.PanelFrom = () => clip.OpenedFrom;
        TextCursor.Own = h => h == CaptureOverlay.Window ? CaptureOverlay.Caret
            : h == host.Input ? canvas.Caret is { } b ? TextCursor.OnScreen(host.Visual, b, host.Scale) : null
            : h == settings?.Window ? settings.Caret : null;
        switcher = new WindowSwitcher(clip.Keys, () => cfg, clock)
        {
            RefreshOf = RefreshPeriodOf,
            Beneath = () => CaptureOverlay.Window, Share = ShareScreen,
            ScreenState = () => exclusive.State(), ScreenTaken = () => exclusive.State() == 3, Monitors = () => displays?.Monitors ?? [], IsGame = games.Known.Contains, GameWindow = IsGameWindow,
            Covered = () => clip.Open, KeysTaken = () => clip.Keys.Open, Uncover = (why, now) => { if (clip.Open) clip.Close(why, now); }, Accent = () => Paint.Accent(island),
            Window = (h, on) => { if (on) fullscreen.Ours.Add(h); else fullscreen.Ours.Remove(h); },
            GaveUp = () => { clip.Keys.Switch.On = false; Ui.Post(() => { switcher.Close("it doesn't work here", now: true); island.Alert(Alerts.SwitcherOff()); }); },
        };
    }

    // ---- arranging windows ---------------------------------------------------------------------------------------

    WindowDrag drag; Arranger arranger; ArrangePace arrangePace;
    volatile uint[] gamePids = [];   // for the drag's thread

    void MakeArranger()
    {
        drag = new WindowDrag(clock) { May = Arrangeable };
        var desk = new RealDesk(drag, () => displays?.Monitors ?? []);
        void Ours(nint h, bool on) { if (on) fullscreen.Ours.Add(h); else fullscreen.Ours.Remove(h); }
        // (the one in the hand is in front now, whatever it's dragged over)
        bool Solid(RECT at) => !cfg.GlassOverGames && GlassArea.Game(GlassArea.Windows(), games.Known, cfg.GameStrip, at);
        arranger = new Arranger(desk, drag.Before, () => cfg, clock)
        {
            Now = () => drag.Now, Aimed = on => drag.Run.Aimed = on, GroupsChanged = g => drag.Groups = g, Sizing = () => drag.Sizes,
            MakeGlass = () => GlassSheet.Make(Ours, Solid), MakePicker = () => new PickerWindow(() => cfg, () => Paint.Accent(island), Ours, Solid),
            Covered = () => switcher?.Open == true, Follow = RealDesk.Follow, Lowest = RealDesk.Lowest,
            IslandOn = s => host.Shown && host.Monitor is { } m && m.Handle == s.Handle ? Math.Clamp(island.Lowest, 0, s.Bounds.Height / s.Scale * 0.6f) : 0,
            Round = Environment.OSVersion.Version.Build >= 22000 ? 8 : 0,
        };
        arranger.Places.Room = OfferRoom;
        arrangePace = new ArrangePace(arranger);
        drag.Taken = n => { Log.D("arrange", $"in the hand, {n.Frame.Width}x{n.Frame.Height}"); clip.Keys.Arrange.Held = !n.Start.Theirs; Try(() => arranger.Taken(n)); };
        drag.Dropped = (n, slides) => { Log.D("arrange", $"let go{(slides ? ", sliding" : "")}: {arranger.Meant}{(drag.Run.Crossed is > 0 and var x ? $"; {x} times to a screen with another scale" : "")}"); clip.Keys.Arrange.Held = false; Try(() => arranger.Dropped(n, slides)); };
        drag.Over = h => { clip.Keys.Arrange.Held = false; Try(() => arranger.Over(h)); };
        drag.Rested = (h, r, p) => Try(() => arranger.Rested(h, r, p));
        drag.Arrived = (h, r) => Try(() => arranger.Arrived(h, r));
        drag.MovedItself = h => Try(() => arranger.MovedItself(h));
        drag.Resized = at => Try(() => arranger.Resized(at));
        drag.SizingBegan = () => Try(() => arranger.Resized(new Dictionary<nint, RECT>()));
        var keys = clip.Keys.Arrange;
        keys.Theirs = switcher.IsTheirs;
        keys.GivenUp = () => { Log.D("arrange", "Esc: back to where it was"); drag.GiveUp(); };
        keys.Pressed = k =>
        {
            if (switcher.Open) switcher.Close("a window is arranged");
            nint h = OpenWindows.Root(Win32.GetForegroundWindow());
            if (drag.Now != null) return;
            if (!OpenWindows.Arrangeable(h)) h = 0;
            Log.D("arrange", $"Win+{k}: {(h == 0 ? "no window" : Win32.ClassName(h))}"); Try(() => arranger.Key(k, h));
        };
        // whatever goes wrong with it, the island and every window go on
        void Try(Action a) { try { a(); } catch (Exception ex) { Log.E("arrange", "arranging a window failed", ex); arranger.Clear(); } }
    }

    readonly NativeSnap snap = NativeSnap.Here;
    /// <summary>Windows' own snapping stands aside while Isola arranges. With the Slick Window Arrangement mod on, dragging is the mod's, and Windows' edges stay.</summary>
    void SyncSnap() { if (quit || ending) return; snap.Sync(cfg.Arrange && !Showcasing && !Slick.On); LookMaximized(); }
    /// <summary>With Windows' snapping aside, a maximized window is only pulled out of that by Isola.</summary>
    void LookMaximized() { if (cfg.Arrange) drag?.Look(games.Front != 0); }
    (nint h, bool max) lastFront;
    void SyncArranging()
    {
        if (arranger == null) return;
        bool on = cfg.Arrange && !Showcasing;
        SyncSnap();
        arranger.Places.Gap = cfg.ArrangeGap; arranger.Places.Match = cfg.ArrangeMatch;
        clip.Keys.Arrange.On = on && cfg.ArrangeKeys;
        drag.Set = on ? new DragSettings(cfg.ArrangeDistance, cfg.ArrangeFree == "alt" ? 0x12 : 0x11, cfg.ArrangeSlide, !cfg.ReduceMotion, cfg.ArrangeGap) : null;
        if (!on) { clip.Keys.Arrange.Held = false; arranger.Places.Reset(); }
        arranger.Clear();
        if (on) JudgeFront();
    }

    /// <summary>On the drag's thread: not a game's window, nor an administrator's, which Windows lets nobody else move.</summary>
    bool Arrangeable(nint h)
    {
        Win32.GetWindowThreadProcessId(h, out uint pid);
        return pid != 0 && !gamePids.Contains(pid) && (pid == Environment.ProcessId || !Isola.Shared.AsYourself.Outranks(pid));
    }

    /// <summary>Windows marked in the switcher go to their places the way a dragged one does. A game's or an administrator's isn't one of them, and is only put into its part.</summary>
    bool ShareScreen(nint on, List<nint> windows)
    {
        if (!cfg.Arrange || Showcasing || arranger?.Places.On(on) is not { } s) return false;
        foreach (var (h, at, sent) in arranger.Places.Share(s, windows, h => OpenWindows.Arrangeable(h) && Arrangeable(h))) if (!sent) WindowSwitcher.Settle(h, at);
        return true;
    }

    /// <summary>Room is left beside a window that was just arranged: the other windows are offered for it, once it has arrived.</summary>
    void OfferRoom(nint h, Screen s, List<Cell> free, Cell[] layout)
    {
        if (!cfg.ArrangeAssist || free.Count == 0 || guarded == true) return;
        Ui.Cancel(ref offering);
        offering = Ui.After(DragRun.Way + 0.04, () =>
        {
            offering = 0;
            if (drag.Now != null || clip.Open || !Win32.IsWindow(h)) return;
            var place = arranger.Places.For(s, free[0], layout);
            switcher.Offer(s.Handle, place.At, h, w => w.Hwnd != h && !OpenWindows.Dialog(w.Hwnd) && arranger.Places.CellOf(w.Hwnd) == null && OpenWindows.Arrangeable(w.Hwnd) && Arrangeable(w.Hwnd),
                w => arranger.Places.Put(w.Hwnd, s, free[0], layout));
        });
    }
    long offering;

    uint guardedPid; bool? guarded; double guardedAt;
    /// <summary>
    /// Whether Alt+Tab is Isola's over the window in front (see <see cref="WindowSwitcher.Judge"/>). Looking for an
    /// anti-cheat goes through every program running, so it's done aside, and until it's known Alt+Tab is Windows'.
    /// </summary>
    void JudgeFront()
    {
        gamePids = games.Known.ToArray();
        if (switcher == null || !cfg.AltTab && !cfg.Arrange || displays == null) return;
        if (cfg.Arrange) SyncSnap();   // that mod may have been turned on or off since
        nint fg = Win32.GetForegroundWindow();
        // (a capture fills its screen as a game does, and is only Isola's)
        if (fg != 0 && fg == CaptureOverlay.Window) { switcher.Judge(fg, null); return; }
        if (fg == 0 || fullscreen.Ours.Contains(fg) || FullscreenDetector.Switching(Win32.ClassName(fg))) return;
        uint pid = Pid(fg);
        bool full = fullscreen.ForegroundFullscreen(h => Win32.MonitorRect(Win32.MonitorFromWindow(h, Win32.MONITOR_DEFAULTTONEAREST)));
        bool known = games.Front != 0 && games.Front == pid;
        if (!known && (!full || ExclusiveScreen.Browser(Win32.ProcessPath(pid)))) { switcher.Judge(fg, null); return; }
        var on = Win32.MonitorRect(Win32.MonitorFromWindow(fg, Win32.MONITOR_DEFAULTTONEAREST));
        bool drawn = full && OverFullscreen.Knows(Win32.ClassName(fg)) && !overFullscreen.Holds(fg, on);
        if (pid != guardedPid || clock.Now - guardedAt > 20 && guarded != null)
        {
            if (pid != guardedPid) guarded = null;
            guardedPid = pid; guardedAt = clock.Now;
            Task.Run(() => { bool g = AntiCheat.Running(); Ui.Post(() => { if (guardedPid == pid) { guarded = g; JudgeFront(); } }); });
        }
        switcher.Judge(fg, WindowSwitcher.TheirsWhy(new PanelMoment(alone, drawn, true, guarded == true, false)) ?? (guarded == null ? "looking whether an anti-cheat is running" : null));
    }

    // ---- the clipboard panel ------------------------------------------------------------------------------------

    ClipPanel clip;

    void MakeClipPanel()
    {
        clip = new ClipPanel(svc.Clipboard, svc.ClipPins, new RecentGlyphs(Paths.RecentGlyphs), () => cfg, clock)
        {
            RefreshOf = RefreshPeriodOf,
            Under = () => CaptureOverlay.Window, Front = host.Front, HandedBack = w => w == host.Input && !host.HasKeyboard, Hold = () => games.Front != 0, Moment = PanelMomentOf, IsGame = IsGameWindow, ScreenTaken = () => exclusive.State() == 3,
            Window = (h, on) => { if (on) fullscreen.Ours.Add(h); else fullscreen.Ours.Remove(h); },
            Accent = () => Paint.Accent(island), KeepsKeyboard = h => h == host.Input || h == switcher?.Stage, Beside = at => switcher?.ClickedAt(at),
            SetTone = t => { cfg.EmojiTone = t; SaveConfig(); },
        };
        clip.Keys.Seen = (vk, up) => { if (NoticesWanted) KeySeen(vk, up); };
        clip.Keys.RunningChanged = UpdateRawInput;
        clip.Keys.Asked = emoji =>
        {
            if (!presses.Real(emoji ? HK_EMOJI : HK_CLIP, Environment.TickCount)) return;
            Log.D("keys", emoji ? "Win+." : "Win+V"); clip.Toggle(emoji ? Glyphs.Emoji : ClipView.Clip);
        };
        if (cfg.ClipboardPanel) Glyphs.Warm();
    }

    /// <summary>The clipboard history kept through a restart, or not (then what was kept goes, also with the file edited by hand).</summary>
    void KeepClips()
    {
        if (Showcasing || Environment.GetEnvironmentVariable("ISOLA_SHOWCASE_CLIPBOARD") is { Length: > 0 }) return;
        svc.Clipboard.KeepDays = cfg.ClipboardKeepDays;
        if (cfg.ClipboardSaves) { if (!svc.Clipboard.Kept) svc.Clipboard.Keep(new ClipKept(Paths.ClipKept)); }
        else if (svc.Clipboard.Kept) svc.Clipboard.Keep(null);
        else if (Directory.Exists(Paths.ClipKept)) new ClipKept(Paths.ClipKept).Wipe();
    }

    /// <summary>A game's window. Games are only looked for with the performance strip on; without it, one that fills its screen and isn't a browser is taken for one.</summary>
    bool IsGameWindow(nint h)
    {
        uint pid = Pid(h);
        if (pid == 0 || pid == Environment.ProcessId) return false;
        return games.Known.Contains(pid) || !cfg.GameStrip && h == Win32.GetForegroundWindow() && !ExclusiveScreen.Browser(Win32.ProcessPath(pid))
            && fullscreen.ForegroundFullscreen(w => Win32.MonitorRect(Win32.MonitorFromWindow(w, Win32.MONITOR_DEFAULTTONEAREST)));
    }

    PanelMoment PanelMomentOf(nint front)
    {
        LookForExclusive();
        uint pid = Pid(front);
        if (pid == Environment.ProcessId) return new PanelMoment(alone, false, false, false, false);   // a capture fills its screen as a game does
        var on = Win32.MonitorRect(Win32.MonitorFromWindow(front, Win32.MONITOR_DEFAULTTONEAREST));
        bool full = fullscreen.ForegroundFullscreen(h => Win32.MonitorRect(Win32.MonitorFromWindow(h, Win32.MONITOR_DEFAULTTONEAREST)));
        bool known = games.Front != 0 && games.Front == pid;
        return new PanelMoment(alone, full && OverFullscreen.Knows(Win32.ClassName(front)) && !overFullscreen.Holds(front, on),
            known || full, (known || full) && AntiCheat.Running(), pid != Environment.ProcessId && Isola.Shared.AsYourself.Outranks(pid));
    }

    // ---- the game strip ----------------------------------------------------------------------------------------

    readonly GameWatch games = new();
    uint fpsFor;
    /// <summary>Each running game's window, as last seen in front (to know whether it's on the island's screen).</summary>
    readonly Dictionary<uint, nint> gameWindows = new();
    uint framesTriedFor, framesFor; double framesAt; bool countingFrames;
    /// <summary>The strip's key: true shows it anywhere, false hides it for this game; null follows the setting.</summary>
    bool? stripByKey;
    uint stripKeyGame;

    /// <summary>The screen a window is on, as one of the screens Isola knows.</summary>
    Isola.Shell.Monitor MonitorOf(nint hwnd)
    {
        nint m = Win32.MonitorFromWindow(hwnd, Win32.MONITOR_DEFAULTTONEAREST);
        return displays.Monitors.FirstOrDefault(x => x.Handle == m) ?? displays.Monitors.FirstOrDefault(x => x.Bounds.Equals(Win32.MonitorRect(m)));
    }

    static bool SameScreen(Isola.Shell.Monitor a, Isola.Shell.Monitor b) => a != null && b != null && a.Bounds.Equals(b.Bounds);

    /// <summary>
    /// Is a game in front, and where? Games are told from videos, browsers and tools by <see cref="GameWatch"/>, and
    /// stay known while they run: coming back to one shows the strip at once. The strip shows while the game is in
    /// front on the island's screen; on another screen, the island stays itself there, unless the strip is set to
    /// follow the game, when the island moves to the game's screen for as long as it's in front, and comes back after.
    /// The counters run while a game runs or a program in front is being judged; frames are counted then too.
    /// </summary>
    void LookForGame()
    {
        if (svc.Perf == null || displays == null) return;
        nint fg = Win32.GetForegroundWindow();
        string front = Win32.ClassName(fg);
        if (island.StripInGame && FullscreenDetector.Switching(front)) return;   // Alt+Tab: until a window is picked
        fullscreen.Front(fg, front);
        uint pid = 0; string path = null;
        if (cfg.GameStrip && fg != 0 && !fullscreen.Ours.Contains(fg))
        {
            Win32.GetWindowThreadProcessId(fg, out pid);
            path = pid == Win32.GetCurrentProcessId() ? null : Win32.ProcessPath(pid);
        }
        if (path == null) pid = 0;
        bool fs = pid != 0 && fullscreen.ForegroundFullscreen(h => Win32.MonitorRect(Win32.MonitorFromWindow(h, Win32.MONITOR_DEFAULTTONEAREST)));
        double fps = pid != 0 && countingFrames ? FrameCounter.Rate(pid) : double.NaN;
        games.Look(pid, path, fs, svc.Perf.Now?.GpuByPid, fps, p => Win32.ProcessPath(p) != null, clock.Now, pid != 0 ? Win32.WindowText(fg) : null);
        uint game = games.Front;
        if (game != 0) gameWindows[game] = fg;
        // the FPS column is per game: shown once this game's frames have been counted
        if (game != 0 && game != fpsFor) { fpsFor = game; svc.Perf.SeenFps = false; }
        foreach (var gone in gameWindows.Keys.Where(p => !games.Known.Contains(p)).ToList()) gameWindows.Remove(gone);
        var islandScreen = host.Monitor ?? displays.Laptop;
        island.GameOnScreen = gameWindows.Values.Any(h => Win32.IsWindow(h) && Win32.IsWindowVisible(h) && !Win32.IsIconic(h) && SameScreen(MonitorOf(h), islandScreen));
        island.GameInFront = game != 0 && SameScreen(MonitorOf(fg), islandScreen);
        // the key's choice lasts for the game it was pressed in, until it closes (pressed outside a game, until it's
        // pressed again); it showed the strip everywhere after the game had closed
        if (stripKeyGame != 0 && !games.Known.Contains(stripKeyGame)) { stripByKey = null; stripKeyGame = 0; }
        var gameScreen = game != 0 ? MonitorOf(fg) : null;
        bool here = game != 0 && SameScreen(gameScreen, displays.Laptop);
        bool inGame = game != 0 && (here || cfg.StripFollowsGame);
        bool on = StripWanted(stripByKey, stripKeyGame, game, inGame, cfg.GameStrip) && (game == 0 || exclusive.Room(alone, island.StripInGame));
        // following the game: the island slides off its screen and down onto the game's, as the strip; going back,
        // it slides off there and down on its own screen (it jumped, showing the notch for a moment on the way)
        var home = displays.Laptop;
        var wantScreen = on && inGame && !here && gameScreen != null ? gameScreen : home;
        // the strip comes on (or goes) once the island has arrived on the other screen: switched before the slide,
        // it showed on the laptop for a moment as the island left for the TV
        // (left for another program, its screen is the island's again first: the strip becomes the island in place, where
        // it went away and slid back in)
        if (game == 0 && island.Fullscreen && (host.Monitor ?? displays.Laptop) is { } at && Playing(at.Bounds) == 0) island.RequestFullscreen(false, "the game was left");
        void Apply() => island.SetStrip(on, on && inGame, inGame ? games.Name : "");
        if (wantScreen != null && !SameScreen(host.Monitor, wantScreen) && !island.Traveling)
        {
            if (!SameScreen(wantScreen, home)) Log.I("perf", $"the strip follows {games.Name} to {wantScreen.GdiName}");
            var to = wantScreen;
            island.Travel(() => { host.Place(to, cfg.Scale); Apply(); EvaluateFullscreen("the island moved"); });
        }
        else if (!island.Traveling) Apply();
        // an OpenGL game in fullscreen draws past everything on the desktop, the strip included (see OverFullscreen)
        LookOverFullscreen(fg);
        // frames: for the game in front, and for a program being judged (its frame rate tells a game in a window)
        // counted for as long as a game runs. Windows' frame events only for a game that's kept from the plain numbers:
        // turning them on hitches the game for a frame (so not with every look away and back either)
        bool count = cfg.GameStrip && alone != ExclusiveScreen.Answer.Yes && (games.Known.Count > 0 || (games.Watching && pid != 0));
        uint countFor = game != 0 ? game : games.Known.FirstOrDefault() is var k && k != 0 ? k : pid;
        if (count)
        {
            if (!countingFrames || countFor != framesFor || !double.IsNaN(fps) || game == 0) { framesFor = countFor; framesAt = clock.Now; }
            bool refused = FrameCounter.Stats.Refused(countFor);
            if (refused && game != 0 && !FrameCounter.GameHidden) { FrameCounter.GameHidden = true; Log.I("frames", "Windows keeps this game's frame count to itself (it runs as administrator, or is guarded)"); }
            if (!FrameCounter.Running && framesTriedFor != countFor && FrameCounter.NeedsEvents(refused, clock.Now - framesAt)) { framesTriedFor = countFor; FrameCounter.Start(); }
        }
        else { framesTriedFor = 0; if (FrameCounter.Running) FrameCounter.Stop(); if (countingFrames) FrameCounter.Stats.Clear(); }
        countingFrames = count;
        settings?.SetGameRunning(games.Known.Count > 0);
        // the strip out of other apps' captures, and only the strip: the island on the desktop is in them as ever, though
        // a game still runs behind (it was left out of every capture until the game closed)
        if (stripShown.Look(on, clock.Now)) Ui.After(StripShown.Linger + 0.1, UpdateCaptureExclusion);
        UpdateCaptureExclusion();
        svc.Perf.Counting = count && game != 0;
        bool sample = cfg.GameStrip && (on || games.Watching || games.Known.Count > 0) || on;
        // said every time rather than only when nothing samples: the System tab or the hour's history running the
        // counters kept the strip from ever asking, and closing the tab then stopped them under a game
        svc.Perf.Want("strip", sample ? PerfLevel.Full : PerfLevel.Off);
        UpdateRawInput();
    }

    /// <summary>The strip's key: hides it (or shows it), for the game in front until it closes, or anywhere outside one.</summary>
    void ToggleStrip()
    {
        stripByKey = !island.StripOn; stripKeyGame = games.Front;
        // over a fullscreen game: with the look at whether it goes back above the strip started at once
        if (island.Fullscreen) EvaluateFullscreen("strip key"); else LookForGame();
    }

    /// <summary>
    /// Whether the strip shows: as its key last said (for the game it was pressed in, while that game is in front;
    /// pressed outside a game, anywhere), otherwise in a game when the setting is on.
    /// </summary>
    internal static bool StripWanted(bool? byKey, uint keyGame, uint front, bool inGame, bool setting)
    {
        // pressed in a game: for that game; pressed outside one: outside games only (hiding it on the laptop hid
        // the game's own strip too)
        bool keyApplies = byKey != null && keyGame == front;
        return keyApplies ? byKey.Value : setting && inGame;
    }

    /// <summary>The mute key: the microphone muted or back on for every app, with a notice saying which.</summary>
    // ---- capture: an area, its text, a color ---------------------------------------------------------------

    /// <summary>
    /// The island (and the strip) out of screen captures: always while Isola's own capture is open or recording,
    /// whatever the strip's setting (that setting is about other apps' recordings of a game), and while the strip
    /// shows unless it's wanted in recordings. Windows applies it to the very next grab.
    /// </summary>
    void UpdateCaptureExclusion() => host.ExcludeFromCapture(HideFromCaptures(
        CaptureOverlay.Active || capturing, recorder?.Recording == true || recorder?.Starting == true,
        stripShown.Counts(clock.Now), cfg.StripInCaptures, cfg.HideFromSharing));

    /// <summary>
    /// The strip still counts as showing for a moment after it goes: a screenshot tool comes in front of the game to take
    /// its picture, which is still a picture of the game.
    /// </summary>
    internal sealed class StripShown
    {
        public const double Linger = 1;
        bool up; double seen = double.NegativeInfinity;
        /// <returns>whether it has just gone (looks can be a second apart, so its moment starts here, not at the last look)</returns>
        public bool Look(bool on, double now) { bool gone = up && !on; if (up || on) seen = now; up = on; return gone; }
        public bool Counts(double now) => up || now - seen < Linger;
    }
    readonly StripShown stripShown = new();

    /// <summary>
    /// Whether Windows leaves the island out of every capture. While Isola itself is capturing or recording it always
    /// does: "Show the strip in recordings and screenshots" is about other apps' recordings of a game, and the island
    /// was never meant to end up in its own pictures. Otherwise only as the strip, unless that setting asks for it,
    /// or always when "Hide from screen sharing" is on (a meeting, a stream: you see the island, they don't).
    /// </summary>
    internal static bool HideFromCaptures(bool captureOpen, bool recording, bool stripUp, bool stripInCaptures, bool always = false) =>
        always || captureOpen || recording || (stripUp && !stripInCaptures);
    /// <summary>From the key until the overlay is up: the island is already out of the picture being taken.</summary>
    bool capturing;

    ScreenRecorder recorder;
    RecordingControls controls;

    /// <summary>
    /// Opens capture mode in <paramref name="kind"/>; the record key while recording stops it instead. The island is
    /// left out of the frozen picture by Windows, so nothing has to wait for it to close first.
    /// </summary>
    public void StartCapture(CaptureOverlay.Kind kind, bool fromIsland = false)
    {
        if (CaptureOverlay.Active) { CaptureOverlay.SwitchTo(kind); return; }
        // the record key while recording stops it; a screenshot or a color can still be taken meanwhile
        if (recorder?.Recording == true && CaptureOverlay.Records(kind)) { StopRecording(false); return; }
        if (recorder?.Starting == true) return;
        void Go()
        {
            if (CaptureOverlay.Active) return;
            capturing = true;
            UpdateCaptureExclusion();
            var mons = displays.Monitors.Count > 0 ? displays.Monitors : new[] { new Isola.Shell.Monitor(Win32.MonitorFromWindow(0, 1), "", Win32.MonitorRect(Win32.MonitorFromWindow(0, 1)), 96, true) };
            ExpectCaptureSound();
            bool open = CaptureOverlay.Start(kind, mons, r => Captured(r?.Kind ?? kind, r));
            capturing = false;
            UpdateCaptureExclusion();
            if (!open)
                island.Alert(new Alert { Key = "capture", Kind = "error", Title = "Couldn't read the screen", Subtitle = "Windows didn't allow it just now", Glyph = Glyph.Warning, Accent = Col.Hex(0xff9f0a), Seconds = 3, Sound = Sounds.Notice });
            // which encoders this PC has, found while the area is picked, so recording starts at once
            else if (svc.Tools?.Has(DownloadTools.All.First(t => t.Id == "ffmpeg")) == true) _ = ScreenRecorder.ProbeAsync(svc.Tools.PathOf("ffmpeg"));
        }
        // from the island: its menu or search closes first (out of the picture anyway, but out of the way of the pointer)
        if (fromIsland) Ui.After(0.15, Go); else Go();
    }

    /// <summary>Starts recording the area picked, getting Isola's own FFmpeg first if it isn't there yet.</summary>
    void StartRecording(CaptureOverlay.Result r)
    {
        var fmt = r.Kind == CaptureOverlay.Kind.Gif ? ScreenRecorder.Format.Gif : ScreenRecorder.Format.Video;
        recorder ??= NewRecorder();
        if (recorder.Recording || recorder.Starting)
        {
            island.Alert(new Alert { Key = "capture", Kind = "info", Title = "Already recording", Subtitle = "Stop it first, from its controls or " + (cfg.RecordHotkey.Length > 0 ? cfg.RecordHotkey : "the tray"), Glyph = Glyph.Video, Accent = Col.Hex(0xff3b30), Seconds = 3, Sound = Sounds.Notice });
            return;
        }
        if (svc.Tools.Has(DownloadTools.All.First(t => t.Id == "ffmpeg"))) { BeginRecording(r, fmt); return; }
        island.Alert(new Alert { Key = "capture", Kind = "info", Title = "Getting FFmpeg", Subtitle = "Recording needs it once; it starts by itself", Glyph = Glyph.Download, Accent = Col.Hex(0x0a84ff), Seconds = 30, Sound = Sounds.Notice });
        svc.Tools.EnsureAsync("ffmpeg").ContinueWith(t => Ui.Post(() =>
        {
            if (!(t.IsCompletedSuccessfully && t.Result))
            {
                island.Alert(new Alert { Key = "capture", Kind = "error", Title = "Couldn't get FFmpeg", Subtitle = svc.Tools.Status, Glyph = Glyph.Warning, Accent = Col.Hex(0xff9f0a), Seconds = 5, Sound = Sounds.Notice });
                return;
            }
            island.DismissAlert("capture");
            BeginRecording(r, fmt);
        }));
    }

    void BeginRecording(CaptureOverlay.Result r, ScreenRecorder.Format fmt)
    {
        var m = r.Screen;
        // the tone answers the double-click at once; it waited for FFmpeg to be going and the controls to be up, half
        // a second and more. Isola's own sounds are left out of a recording's sound, so it never ends up in it.
        CaptureSound(Sounds.RecordStart);
        recorder.Look = ScreenRecorder.ParseQuality(cfg.RecordQuality);
        recorder.FrameRate = cfg.RecordFps >= 60 ? 60 : ScreenRecorder.Fps;
        recorder.Sound = cfg.RecordSound;
        var go = recorder.StartAsync(m.Handle, m.Bounds, r.Area, fmt, cfg.RecordPointer, CaptureFiles.Recordings(cfg));
        UpdateCaptureExclusion();
        go.ContinueWith(t => Ui.Post(() =>
        {
            UpdateCaptureExclusion();
            if (!(t.IsCompletedSuccessfully && t.Result))
            {
                if (t.Exception != null) Log.E("record", "starting failed", t.Exception);
                island.Alert(new Alert { Key = "capture", Kind = "error", Title = "Couldn't start recording", Subtitle = "FFmpeg didn't start; the log says why", Glyph = Glyph.Warning, Accent = Col.Hex(0xff9f0a), Seconds = 5, Sound = Sounds.Notice });
                return;
            }
            controls = new RecordingControls(recorder.Area, m.Bounds, m.Dpi, fmt == ScreenRecorder.Format.Gif ? "GIF" : "Video", () => recorder.Elapsed,
                () => StopRecording(false), () => StopRecording(true), PauseRecording, () => recorder?.Paused == true);
            controls.Show();
        }));
    }

    /// <summary>Recordings an earlier run was in the middle of (a crash, a power cut, Isola closed) made into what they were to be.</summary>
    void FinishRecordings(List<string> left) => Task.Run(() =>
    {
        foreach (var notes in left)
        {
            string wanted = CaptureFiles.Recordings(cfg), file = ScreenRecorder.FinishLeft(notes, svc.Tools.PathOf("ffmpeg"), wanted, Paths.Captures);
            if (file == null) continue;
            long size = 0; try { size = new FileInfo(file).Length; } catch { }
            Log.I("record", $"recovered {Path.GetFileName(file)} ({size / 1024} KB)");
            var still = new ScreenRecorder(() => svc.Tools.PathOf("ffmpeg")).Still(file);
            Ui.Post(() =>
            {
                // nothing was asked for just now: the clipboard is left as it is
                var a = Alerts.Recorded(file, size, false, still, () => { svc.Shelf?.Add(new[] { file }); island.ShowKept(); }, wanted);
                a.Key = "recovered:" + file; a.Title = file.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) ? "GIF recovered" : "Recording recovered"; a.Seconds = 20;   // the desktop may still be loading: 10 were easy to miss
                island.Alert(a);
            });
        }
    });

    /// <summary>
    /// Captures in Isola's own folder go where they belong (see CaptureFiles.MoveOut), and what a crash left
    /// half-written there is cleared.
    /// </summary>
    void SettleCaptures()
    {
        string from = Paths.Captures, shots = CaptureFiles.Screenshots(cfg), recs = CaptureFiles.Recordings(cfg);
        Task.Run(() =>
        {
            foreach (var d in new[] { shots, recs }.Distinct()) Isola.Shared.SafeFile.Sweep(d, deep: false);
            var moved = CaptureFiles.MoveOut(from, shots, recs, f => svc.Downloads?.Uses(f) == true);
            Ui.Post(() =>
            {
                svc.Shelf?.Follow(from, moved, shots, recs);
                if (moved.Count > 0) island.Alert(Alerts.CapturesMoved(moved.Values));
            });
        });
    }

    ScreenRecorder NewRecorder()
    {
        var rec = new ScreenRecorder(() => svc.Tools.PathOf("ffmpeg")) { NotesFolder = Paths.RecordingNotes, Spare = Paths.Captures };
        rec.Finished += (file, why) =>
        {
            controls?.Close(); controls = null;
            UpdateCaptureExclusion();
            if (file == null)
            {
                if (why != null) island.Alert(new Alert { Key = "capture", Kind = "error", Title = why, Subtitle = "The log has FFmpeg's reason", Glyph = Glyph.Warning, Accent = Col.Hex(0xff9f0a), Seconds = 5, Sound = Sounds.Notice });
                else island.DismissAlert("capture");
                return;
            }
            Task.Run(() => rec.Still(file)).ContinueWith(t => Ui.Post(() =>
            {
                bool copied = Win32.SetClipboardFiles(new[] { file });
                long size = 0; try { size = new FileInfo(file).Length; } catch { }
                Log.I("record", $"saved {Path.GetFileName(file)} ({size / 1024} KB){(copied ? ", copied" : "")}");
                island.Alert(Quiet(Alerts.Recorded(file, size, copied, t.Result, () => { svc.Shelf?.Add(new[] { file }); island.ShowKept(); }, CaptureFiles.Recordings(cfg))));
            }));
        };
        rec.Began += () => Ui.Post(UpdateCaptureExclusion);
        rec.PauseChanged += () => controls?.Refresh();
        return rec;
    }

    /// <summary>While something's being picked its sound is a click away, so the output is kept awake for it (two minutes at most).</summary>
    void ExpectCaptureSound(int more = 24)
    {
        if (!cfg.CaptureSounds) return;
        Sounds.Expect(6);
        if (more > 0) Ui.After(5, () => { if (CaptureOverlay.Active) ExpectCaptureSound(more - 1); });
    }

    /// <summary>
    /// Capture's sound for a moment, with Capture sounds on. It answers something just done, so it plays at the
    /// sounds' own level whether or not music is playing ("Sounds while media plays" is about notifications, which
    /// interrupt), and over a game too: the recordings are video only.
    /// </summary>
    void CaptureSound(string moment)
    {
        if (cfg.CaptureSounds) Sounds.Play(Sounds.Capture, SoundVolumeOf(cfg), moment);
    }

    /// <summary>The capture notice without its own chime when capture's sound already answered it (one sound, not two).</summary>
    Alert Quiet(Alert a)
    {
        if (cfg.CaptureSounds) a.Sound = null;
        return a;
    }

    /// <summary>Pauses the recording, or goes on with it (its controls, or the tray).</summary>
    void PauseRecording()
    {
        if (recorder == null) return;
        if (recorder.Paused) recorder.Resume(); else recorder.Pause();
        controls?.Refresh();
    }

    void StopRecording(bool discard)
    {
        if (recorder?.Recording != true) return;
        controls?.Close(); controls = null;
        CaptureSound(Sounds.RecordStop);
        recorder.Stop(discard);
        if (!discard && recorder.Kind == ScreenRecorder.Format.Gif)
            island.Alert(new Alert { Key = "capture", Kind = "info", Title = "Making the GIF", Subtitle = "A moment", Glyph = Glyph.Clock, Accent = Col.Hex(0x0a84ff), Seconds = 60 });
    }

    void Captured(CaptureOverlay.Kind kind, CaptureOverlay.Result r)
    {
        UpdateCaptureExclusion();
        if (r == null) return;
        switch (kind)
        {
            case CaptureOverlay.Kind.Video:
            case CaptureOverlay.Kind.Gif:
                StartRecording(r);
                break;
            case CaptureOverlay.Kind.Color:
            {
                var (cr, cg, cb) = r.Color;
                string hex = $"#{cr:X2}{cg:X2}{cb:X2}", rgb = $"rgb({cr}, {cg}, {cb})";
                Win32.SetClipboardText(hex);
                CaptureSound(Sounds.ColorPicked);
                island.Alert(Quiet(Alerts.ColorPicked(hex, rgb, new Vortice.Mathematics.Color4(cr / 255f, cg / 255f, cb / 255f, 1))));
                break;
            }
            case CaptureOverlay.Kind.Screenshot:
            {
                var shot = r.Shot;
                bool save = cfg.SaveScreenshots; string folder = CaptureFiles.Screenshots(cfg);
                CaptureSound(Sounds.Shutter);
                Task.Run(() =>
                {
                    byte[] png = null, thumb = null; string file = null, unsaved = null;
                    try
                    {
                        png = ScreenGrab.Png(shot);
                        thumb = ScreenGrab.Png(ScreenGrab.Thumbnail(shot, 240));
                        if (save) file = SaveScreenshot(png, out unsaved, folder, spare: Paths.Captures);
                    }
                    catch (Exception ex) { Log.E("capture", "saving the screenshot failed", ex); }
                    Ui.Post(() =>
                    {
                        bool copied = png != null && ScreenGrab.ToClipboard(shot, png);
                        Log.I("capture", $"screenshot {shot.W}x{shot.H}: {(copied ? "copied" : "not copied")}{(file != null ? ", saved" : "")}");
                        island.Alert(Quiet(Alerts.Screenshot(shot.W, shot.H, copied, file, thumb, png == null ? null : () => { if (svc.Shelf?.AddImage(png) == true) island.ShowKept(); }, unsaved, folder)));
                    });
                });
                break;
            }
            case CaptureOverlay.Kind.Text:
            {
                var shot = r.Shot;
                Task.Run(() => TextRecognition.TryReadAsync(shot.W, shot.H, shot.Bgra)).ContinueWith(t => Ui.Post(() =>
                {
                    string text = t.Result;
                    if (!string.IsNullOrEmpty(text)) { Win32.SetClipboardText(text); CaptureSound(Sounds.TextCopied); }
                    Log.I("ocr", text == null ? "no reader" : $"{text.Length} chars in {text.Split('\n').Length} line(s)");
                    var a = Alerts.TextCopied(text, TextRecognition.Unavailable, text is { Length: > 0 } ? () => { svc.Shelf?.AddText(text); island.ShowKept(); } : null);
                    island.Alert(string.IsNullOrEmpty(text) ? a : Quiet(a));
                }));
                break;
            }
        }
    }

    /// <summary>Writes a screenshot into the folder, or into <paramref name="spare"/> when it can't be saved there; its path, or null.</summary>
    internal static string SaveScreenshot(byte[] png, string folder, DateTime? when = null) => SaveScreenshot(png, out _, folder, when);
    internal static string SaveScreenshot(byte[] png, out string unsaved, string folder, DateTime? when = null, string spare = null)
    {
        unsaved = null;
        try
        {
            Directory.CreateDirectory(folder);
            string stem = Path.Combine(folder, $"Screenshot {when ?? DateTime.Now:yyyy-MM-dd HH-mm-ss}");
            string f = stem + ".png";
            for (int n = 2; File.Exists(f); n++) f = $"{stem} ({n}).png";   // two in the same second
            WholeFile.Write(f, png);
            return f;
        }
        catch (Exception ex) { Log.W("capture", "couldn't save the screenshot: " + WholeFile.InWords(ex)); unsaved = WholeFile.InWords(ex); return spare == null || spare == folder ? null : SaveScreenshot(png, out unsaved, spare, when); }
    }

    void ToggleMic()
    {
        bool? now = svc.Audio.MicMuted();
        if (now is not bool muted) { island.Alert(Alerts.NoMicrophone()); return; }
        if (!svc.MuteMic(!muted)) return;
        svc.Calls?.SetMutedNow(!muted);
        island.Hud(HudKind.Mic, muted ? 1 : 0);
    }

    bool NoticesWanted => (cfg.CapsLockHud || cfg.KeyboardLayoutHud) && !(island?.Fullscreen ?? false) && games.Front == 0;

    void UpdateRawInput()
    {
        // Caps Lock / layout HUDs need to see keystrokes. Raw input is async
        // (never delays a key, unlike a keyboard hook) and is switched off
        // entirely while a fullscreen app is in front.
        // off while the island's own screen has a fullscreen app or a game is in front; a video fullscreen on another
        // screen (the TV) doesn't stop it: Caps Lock pressed there still shows (it showed only on the island's screen)
        // (while the keyboard's hook is there, the keys come from it instead: see PanelKeys.Seen)
        bool want = NoticesWanted && clip?.Keys.Running != true;
        if (want == rawOn) return;
        var dev = new RAWINPUTDEVICE { usUsagePage = 1, usUsage = 6, dwFlags = want ? Win32.RIDEV_INPUTSINK : Win32.RIDEV_REMOVE, hwndTarget = want ? host.Input : 0 };
        if (Win32.RegisterRawInputDevices(&dev, 1, (uint)sizeof(RAWINPUTDEVICE))) rawOn = want;
    }

    void OnRawInput(nint l)
    {
        uint size = 0;
        Win32.GetRawInputData(l, Win32.RID_INPUT, null, ref size, (uint)sizeof(RAWINPUTHEADER));
        if (size == 0 || size > 256) return;
        byte* buf = stackalloc byte[(int)size];
        if (Win32.GetRawInputData(l, Win32.RID_INPUT, buf, ref size, (uint)sizeof(RAWINPUTHEADER)) != size) return;
        var hdr = (RAWINPUTHEADER*)buf;
        if (hdr->dwType != Win32.RIM_TYPEKEYBOARD) return;
        var kb = (RAWKEYBOARD*)(buf + sizeof(RAWINPUTHEADER));
        KeySeen(kb->VKey, (kb->Flags & 1) != 0);
    }

    void KeySeen(int vk, bool up)
    {
        if (vk == 0x14 && !up && cfg.CapsLockHud)
        {
            // the toggle state flips after the key is processed
            Ui.After(0.05, () => island.Hud(HudKind.CapsLock, (Win32.GetKeyState(0x14) & 1) != 0 ? 1 : 0));
        }
        if (up && cfg.KeyboardLayoutHud && (vk is 0x20 or 0x10 or 0xA0 or 0xA1 or 0x12 or 0xA4 or 0xA5 or 0x5B or 0x5C)) Ui.After(0.25, CheckLayout);
    }

    void CheckLayout()
    {
        if (!cfg.KeyboardLayoutHud) return;
        nint fg = Win32.GetForegroundWindow();
        nint hkl = Win32.GetKeyboardLayout(Win32.GetWindowThreadProcessId(fg, out _));
        if (hkl == 0) return;
        if (lastLayout == 0) { lastLayout = hkl; return; }
        if (hkl == lastLayout) return;
        // switching apps can show a different per-app layout; only announce real switches
        bool changedLang = ((long)hkl & 0xFFFF) != ((long)lastLayout & 0xFFFF);
        lastLayout = hkl;
        if (changedLang) island.Hud(HudKind.Layout, 0, LayoutName(hkl));
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int LCIDToLocaleName(uint lcid, char* name, int len, uint flags);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int GetLocaleInfoEx(string locale, uint type, char* data, int len);

    static string LayoutName(nint hkl)
    {
        uint lcid = (uint)((long)hkl & 0xFFFF);
        char* name = stackalloc char[85];
        if (LCIDToLocaleName(lcid, name, 85, 0) <= 0) return "Keyboard layout changed";
        string loc = new(name);
        char* disp = stackalloc char[128];
        int n = GetLocaleInfoEx(loc, 0x00000002 /*LOCALE_SLOCALIZEDDISPLAYNAME*/, disp, 128);
        return n > 1 ? new string(disp, 0, n - 1) : loc;
    }

    // ======================================================================
    // system messages
    // ======================================================================

    /// <summary>What Explorer sends every window once its taskbar is there: after a crash or a restart of it, and at a
    /// sign-in where Isola was up first.</summary>
    static readonly uint TaskbarCreated = Win32.RegisterWindowMessageW("TaskbarCreated");

    void OnSystemMessage(uint m, nint w, nint l)
    {
        if (m == TaskbarCreated && m != 0)
        {
            // the new taskbar knows nothing of Isola: its tray icon was gone until Isola restarted, and the shell no
            // longer told it of fullscreen apps
            Log.I("tray", "a new taskbar: the tray icon is put back");
            RegisterAppBar();
            Tray(false); Tray(true);
            return;
        }
        switch (m)
        {
            case Win32.WM_HOTKEY:
                if (!presses.Real((int)w, Win32.GetMessageTime())) { Log.D("keys", "the key registered twice: the second one doesn't count"); break; }
                if (w == HK_SEARCH) { Log.D("keys", "search hotkey"); island.OpenSearch(); }
                else if (w == HK_TOGGLE) { Log.D("keys", "toggle hotkey"); island.Toggle(); }
                else if (w == HK_OPEN) { Log.D("keys", "open with keys hotkey"); island.OpenWithKeys(); }
                else if (w == HK_MUTE) { Log.D("keys", "mute hotkey"); ToggleMic(); }
                else if (w == HK_STRIP) { Log.D("keys", "strip hotkey"); ToggleStrip(); }
                else if (w == HK_CAPTURE) { Log.D("keys", "capture hotkey"); StartCapture(CaptureOverlay.Kind.Screenshot); }
                else if (w == HK_RECORD) { Log.D("keys", "record hotkey"); StartCapture(CaptureOverlay.Kind.Video); }
                else if (w == HK_TEXT) { Log.D("keys", "text capture hotkey"); StartCapture(CaptureOverlay.Kind.Text); }
                else if (w == HK_COLOR) { Log.D("keys", "color picker hotkey"); StartCapture(CaptureOverlay.Kind.Color); }
                else if (w == HK_CLIP) { Log.D("keys", "clipboard hotkey"); clip?.Toggle(ClipView.Clip); }
                else if (w == HK_EMOJI) { Log.D("keys", "emoji hotkey"); clip?.Toggle(Glyphs.Emoji); }
                break;
            case Win32.WM_DISPLAYCHANGE:
            case Win32.WM_DPICHANGED:
                clip?.Close("the screens changed", now: true);
                switcher?.Close("the screens changed", now: true);
                Ui.After(0.3, () => { displays.Refresh(m == Win32.WM_DPICHANGED ? "dpi change" : "display change"); RefreshTrayIcon(); });
                break;
            case Win32.WM_TIMECHANGE:
                Ui.After(0.3, TimeChanged);
                break;
            case Win32.WM_SETTINGCHANGE:
                Dates.Forget();   // the region may be what changed
                // switched on by hand, or by a watcher a moment late: it's saved as the user's, and stands aside again
                if (w == NativeSnap.Changed && arranger != null) Ui.After(0.3, SyncSnap);
                Ui.After(0.5, () => { displays.Refresh("setting change"); RefreshTrayIcon(); });
                break;
            case Win32.WM_POWERBROADCAST:
                if (w == (nint)Win32.PBT_APMPOWERSTATUSCHANGE || w == (nint)Win32.PBT_POWERSETTINGCHANGE) svc.Battery.Refresh();
                else if (w == (nint)Win32.PBT_APMRESUMEAUTOMATIC) { Log.I("app", "resumed from sleep"); Ui.After(1.5, () => { displays.Refresh("resume"); svc.Battery.Refresh(); svc.ReminderClock?.Check(); host.RequestFrame(); });
                    // by the time the network is back
                    Ui.After(8, () => { if (svc.Calendar.On) _ = svc.Calendar.Refresh(); });
                }
                else if (w == (nint)Win32.PBT_APMSUSPEND) Log.I("app", "going to sleep");
                break;
            case Win32.WM_INPUT:
                OnRawInput(l);
                break;
            case Win32.WM_CLIPBOARDUPDATE:
                if (cfg.ClipboardOn) svc.Clipboard.OnUpdate();
                break;
            case WM_APPBAR:
                if (w == (nint)Win32.ABN_FULLSCREENAPP) { Log.D("app", $"shell: fullscreen app {(l != 0 ? "opened" : "closed")}"); EvaluateFullscreen("shell notice"); }
                break;
            case WM_TRAY:
                int ev = Win32.LoWord(l);
                if (ev == 0x205 /*RBUTTONUP*/ || ev == 0x7B) { Win32.GetCursorPos(out var p); Menu(p.X, p.Y); }
                else if (ev == 0x202 /*LBUTTONUP*/) { if (island.OutOfSight) island.Reveal("tray"); else island.Expand(); }
                break;
            case WM_QUIT_ISLAND:
                Log.I("app", "asked to quit (installer or updater)");
                quit = true;
                break;
            case WM_SHOW_EXISTING:
                island.SecondLaunch();
                break;
            case Win32.WM_WTSSESSION_CHANGE:
                if (w == (nint)Win32.WTS_SESSION_LOCK) { locked = true; announcer?.Quiet("the PC was locked"); }
                else if (w == (nint)Win32.WTS_SESSION_UNLOCK) locked = false;
                if (w == (nint)Win32.WTS_SESSION_UNLOCK)
                {
                    Log.I("app", "session unlocked");
                    // a moment later, once the desktop is really there to see it on
                    Ui.After(0.8, () => { displays.Refresh("unlock"); host.RequestFrame(); island.Welcome(); });
                }
                break;
            case Win32.WM_ENDSESSION:
                if (w != 0)
                {
                    // Windows may end Isola any time from here: what mustn't be left as it is, now. A recording is
                    // finished off so it plays, and nothing turns Windows' banners off again in the meantime
                    ending = true;
                    Crashes.End(Paths.Home);   // ended by Windows from here on, however it looks
                    Log.I("app", "Windows is shutting down");
                    banners?.Restore("signing out");
                    snap.Sync(false);
                    ducker?.RestoreAll("signing out");
                    recorder?.StopForExit();
                    banners?.Settled.Wait(1500);
                    svc?.Downloads?.Close();
                    island?.P?.Dashboard?.SaveDraft();
                    LaterFile.Flush(); svc?.Clipboard?.FlushKept(1000);
                    Log.Flush();
                    // only Isola is to close, for its own package to be updated or removed: gone at once. It stayed until
                    // Windows ended it 30 seconds later, with no island on screen and no other one able to start
                    if (OnlyIsola(l)) quit = true;
                }
                break;
        }
    }

    // ======================================================================
    // tray, menu, settings, autostart
    // ======================================================================

    bool awake;
    /// <summary>
    /// The PC doesn't go to sleep on its own in the middle of a download or a conversion (the screen still turns off),
    /// as browsers do: a long one left going was found stopped at 30%.
    /// </summary>
    void KeepAwake(bool on)
    {
        if (on == awake) return;
        awake = on;
        Win32.SetThreadExecutionState(on ? 0x80000001 /* CONTINUOUS | SYSTEM_REQUIRED */ : 0x80000000);
    }

    void Tray(bool add)
    {
        var nid = new NOTIFYICONDATAW { cbSize = (uint)sizeof(NOTIFYICONDATAW), hWnd = host.Input, uID = 1, uFlags = Win32.NIF_MESSAGE | Win32.NIF_ICON | Win32.NIF_TIP | Win32.NIF_SHOWTIP, uCallbackMessage = WM_TRAY };
        if (add)
        {
            int size = TraySize(PrimaryDpi());
            if (trayIcon == 0 || size != traySize)
            {
                if (trayIcon != 0) Win32.DestroyIcon(trayIcon);
                trayIcon = TrayIcon(traySize = size);
            }
            nid.hIcon = trayIcon;
            string tip = "Isola";
            for (int i = 0; i < tip.Length; i++) nid.szTip[i] = tip[i];
            if (!Win32.Shell_NotifyIconW(Win32.NIM_ADD, &nid)) Log.D("tray", "no taskbar to put the icon in yet");
            nid.uVersion = 4; Win32.Shell_NotifyIconW(Win32.NIM_SETVERSION, &nid);
        }
        else Win32.Shell_NotifyIconW(Win32.NIM_DELETE, &nid);
    }

    nint trayIcon; int traySize;

    /// <summary>The tray draws its icons at the small-icon size of the primary screen's scale (16 px at 100%, 28 at
    /// 175%, 32 at 200%). Loaded at a fixed 16, Windows stretched it on a scaled screen and it went soft.</summary>
    internal static int TraySize(uint dpi) => Win32.GetSystemMetricsForDpi(49 /*SM_CXSMICON*/, dpi);

    static uint PrimaryDpi()
    {
        nint mon = Win32.MonitorFromPoint(default, 1 /*MONITOR_DEFAULTTOPRIMARY*/);
        return mon != 0 && Win32.GetDpiForMonitor(mon, 0, out uint dpi, out _) == 0 ? dpi : Win32.GetDpiForSystem();
    }

    /// <summary>The icon at exactly this size: the file's own image for it (sizes up to 32 are drawn without the glow,
    /// which bleeds into the letter there), else the exe's copy.</summary>
    internal static nint TrayIcon(int size, string ico = null)
    {
        ico ??= Path.Combine(AppContext.BaseDirectory, "assets", "island.ico");
        nint h = File.Exists(ico) ? Win32.LoadImageW(0, ico, 1, size, size, 0x10 /*LR_LOADFROMFILE*/) : 0;
        return h != 0 ? h : Win32.LoadImageW(Win32.GetModuleHandleW(null), "#32512", 1, size, size, 0);
    }

    /// <summary>After a scale change the tray wants another size: swap the icon in place.</summary>
    void RefreshTrayIcon()
    {
        int size = TraySize(PrimaryDpi());
        if (size == traySize || trayIcon == 0) return;
        nint old = trayIcon;
        var nid = new NOTIFYICONDATAW { cbSize = (uint)sizeof(NOTIFYICONDATAW), hWnd = host.Input, uID = 1, uFlags = Win32.NIF_ICON };
        nid.hIcon = trayIcon = TrayIcon(size);
        traySize = size;
        Win32.Shell_NotifyIconW(Win32.NIM_MODIFY, &nid);
        Win32.DestroyIcon(old);
        Log.I("tray", $"icon now {size} px");
    }

    void Menu(int x, int y)
    {
        nint m = Win32.CreatePopupMenu();
        Win32.AppendMenuW(m, 0, 1, island.OutOfSight ? "Show island" : "Hide island");
        Win32.AppendMenuW(m, 0, 2, "Settings…");
        Win32.AppendMenuW(m, 0, 3, "Search\t" + cfg.SearchHotkey);
        if (recorder?.Recording == true)
        {
            Win32.AppendMenuW(m, 0, 11, recorder.Paused ? "Resume recording" : "Pause recording");
            Win32.AppendMenuW(m, 0, 10, "Stop recording" + (cfg.RecordHotkey.Length > 0 ? "\t" + cfg.RecordHotkey : ""));
        }
        else Win32.AppendMenuW(m, CaptureOverlay.Active ? 1u /*MF_GRAYED*/ : 0u, 9, "Capture\u2026" + (cfg.CaptureHotkey.Length > 0 ? "\t" + cfg.CaptureHotkey : ""));
        Win32.AppendMenuW(m, 0x800, 0, null);
        Win32.AppendMenuW(m, cfg.Style == "pill" ? 8u : 0u, 4, "Style: Island (pill)");
        Win32.AppendMenuW(m, cfg.Style == "notch" ? 8u : 0u, 5, "Style: Notch");
        Win32.AppendMenuW(m, 0x800, 0, null);
        Win32.AppendMenuW(m, 0, 6, "Open log");
        Win32.AppendMenuW(m, 0, 7, "Restart");
        Win32.AppendMenuW(m, 0, 8, "Quit");
        nint before = Shell.Overlays.Behind(Win32.GetForegroundWindow());
        if (before != 0 && before != host.Input) host.prevForeground = before;   // Alt+Tab from the menu, given up, goes back there
        Win32.SetForegroundWindow(host.Input);
        int cmd = Ui.Modal(() => Win32.TrackPopupMenuEx(m, 0x100 | 0x2, x, y, host.Input, 0));
        Win32.DestroyMenu(m);
        host.ReturnKeyboard();   // closed with Esc, it left the keyboard with a window nobody can see
        switch (cmd)
        {
            case 1: island.Toggle(); break;
            case 2: OpenSettings(null); break;
            case 3: island.OpenSearch(); break;
            // after the menu has gone, so it isn't in the picture
            case 9: Ui.After(0.12, () => StartCapture(CaptureOverlay.Kind.Screenshot)); break;
            case 10: StopRecording(false); break;
            case 11: PauseRecording(); break;
            case 4: case 5: cfg.Style = cmd == 4 ? "pill" : "notch"; SaveConfig(); island.ApplyConfig(cfg); break;
            case 6: Log.Flush(); Services.Shell.Open(Paths.LogFile); break;
            case 7: Restart(); break;
            case 8: quit = true; break;
        }
    }

    /// <summary>
    /// Stops Isola for this session, as the tray menu's Quit does: a clean exit,
    /// so the watcher doesn't bring it back, and autostart is left as it is.
    /// </summary>
    public void Quit(string why)
    {
        Log.I("app", "quitting: " + why);
        quit = true;
        Win32.PostMessageW(host.Input, 0, 0, 0);   // wake the loop if it's waiting
    }

    void Restart()
    {
        Log.I("app", "restarting");
        quit = true;
        restart = true;
    }
    bool restart;

    int feedbackNewsRound;

    /// <summary>Asks the hub what became of the reports sent from here and tells of any change that has settled.</summary>
    void CheckFeedbackNews()
    {
        int round = ++feedbackNewsRound;   // a later look replaces the one scheduled before it
        var fb = svc.Feedback;
        if (fb == null || !fb.HasSent) { Ui.After(Feedback.NewsEvery, () => { if (round == feedbackNewsRound) CheckFeedbackNews(); }); return; }
        _ = fb.RefreshHistoryAsync(Feedback.Endpoint).ContinueWith(t => Ui.Post(() =>
        {
            settings?.Invalidate();
            ShowFeedbackNews(fb.TakeNews());
            Ui.After(fb.NextLook(t.IsCompletedSuccessfully && t.Result), () => { if (round == feedbackNewsRound) CheckFeedbackNews(); });
        }));
    }

    /// <summary>Tells of reports whose status changed and settled: one notice for the lot, opening Settings -> Feedback.</summary>
    void ShowFeedbackNews(List<Feedback.Mine> news)
    {
        if (news.Count == 0) return;
        Log.I("feedback", $"news of {news.Count} report(s): " + string.Join(", ", news.Select(n => $"#{n.Number} {n.State.Split('|')[0]}")));
        island.Alert(Alerts.FeedbackNews(news, () => OpenSettings("Feedback")));
    }

    void OpenSettings(string section)
    {
        long asked = System.Diagnostics.Stopwatch.GetTimestamp();
        if (settings == null || !settings.Alive)
        {
            settings = new SettingsWindow(this, svc, () => cfg, ApplySettings, PreviewSettings);
            Log.D("perf", $"settings window made in {System.Diagnostics.Stopwatch.GetElapsedTime(asked).TotalMilliseconds:0} ms");
            settings.OpenAsked = asked;
            island.SettingsComing = true;
            settings.FirstShown = () => Ui.Post(island.SettingsShown);
        }
        // every sound ready before it's picked, so its preview plays at once
        Task.Run(Sounds.WarmAll);
        if (section != null) settings.GoTo(section);
        settings.Show(displays.Laptop);
    }

    /// <summary>The Home Assistant address (and its host alone), never written into the log as it is.</summary>
    static void HideFromLog(Config c)
    {
        Log.Hide(c.HaBaseUrl?.TrimEnd('/'), "<home assistant>");
        if (Uri.TryCreate(c.HaBaseUrl, UriKind.Absolute, out var u)) Log.Hide(u.Host, "<home assistant>");
    }

    /// <summary>A Settings drag in motion (a glow color, the island's size, the glow's strength): only the island
    /// shows it. The drag's end applies and saves it all once.</summary>
    void PreviewSettings(Config c)
    {
        previewAt = clock.Now;
        bool rescale = island.Cfg.Scale != c.Scale;
        island.ApplyConfig(c);
        if (rescale) host.Place(displays.Laptop, c.Scale);
    }

    double previewAt = double.NegativeInfinity;

    /// <summary>The island counts as resting for the stuck-animation watch: not while a Settings drag is moving its
    /// glow (each step a new color to drift to), which looked like a spring that never settles and turned on a stack
    /// trace for every frame asked for, mid-drag.</summary>
    internal static bool AtRestForPerf(Mode m, double now, double previewAt) => m is Mode.Rest or Mode.Hidden && now - previewAt > 1;

    /// <summary>
    /// The System tab's last hour: a light reading every few seconds while the tab is on the island, so the hour is
    /// there when it's opened. Hidden, nothing runs for it.
    /// </summary>
    internal static PerfLevel SystemHistory(Config c) => c.HiddenTabs.Contains("system") ? PerfLevel.Off : PerfLevel.Light;

    /// <summary>
    /// The resting island's readings (a slot showing the processor, memory, graphics or network) and the hover card's
    /// (System, or Auto's line when the computer struggles): the same light reading every few seconds.
    /// </summary>
    internal static PerfLevel RestReadings(Config c) =>
        IdlePage.SlotNeedsPerf(c.RestLeft) || IdlePage.SlotNeedsPerf(c.RestRight) || c.HoverShows != "clock" || c.PerfAlerts ? PerfLevel.Light : PerfLevel.Off;

    readonly PerfAlerts perfAlerts = new();

    ScriptChannel scripts;
    /// <summary>Listens for scripts' notices while the setting is on; off, the pipe doesn't exist at all.</summary>
    void UpdateScriptChannel()
    {
        if (cfg.ScriptNotices && scripts == null)
        {
            scripts = new ScriptChannel(n => island.Alert(Alerts.Script(n)));
            scripts.Start();
            Log.I("script", "listening for scripts' notices");
        }
        else if (!cfg.ScriptNotices && scripts != null) { scripts.Dispose(); scripts = null; Log.I("script", "stopped listening"); }
    }

    AgentChannel agents;
    AgentDesk agentDesk;

    /// <summary>The calendar read while it's on and has a link; read again at once when the links change.</summary>
    void UpdateCalendar((bool on, string links, int lead)? was)
    {
        var cal = svc.Calendar;
        if (cal == null) return;
        foreach (var l in cfg.CalendarLinks) Log.Hide(l, "<calendar link>");
        cal.LeadMinutes = cfg.CalendarLead;
        bool want = cfg.Calendar && cfg.CalendarLinks.Count > 0;
        if (Environment.GetEnvironmentVariable("ISOLA_SHOWCASE_CALENDAR") is { Length: > 0 })
        {
            // recordings: a made-up day, never a real calendar. The next meeting is a few minutes off (so its pill
            // shows); the rest fall on round times, as real meetings do
            var d = clock.Wall;
            DateTime At(double m) => d.AddMinutes(m).AddSeconds(-d.Second);
            DateTime lunch = d.Date.AddHours(12.5) is var l && l > At(60) ? l : At(150);
            cal.Showcase(new[]
            {
                new CalEvent("s1", "Design review", At(4), At(34), false, null, "https://meet.google.com/abc-defg-hij"),
                new CalEvent("s2", "Lunch with Priya", lunch, lunch.AddHours(1), false, "Corner Bistro", null),
                new CalEvent("s3", "Sprint planning", d.Date.AddDays(1).AddHours(10), d.Date.AddDays(1).AddHours(11), false, null, "https://teams.microsoft.com/l/meetup-join/example"),
                new CalEvent("s4", "Team offsite", d.Date.AddDays(2), d.Date.AddDays(3), true, null, null),
            });
            return;
        }
        var now = (cfg.Calendar, string.Join(" ", cfg.CalendarLinks), cfg.CalendarLead);
        if (was == now) return;
        cal.Links = cfg.CalendarLinks.ToList();
        Ui.Cancel(ref calendarSoon);
        if (!want) { if (was?.on == true) cal.Stop(); return; }
        // the links typed a key at a time: read once the typing stops, not at every letter
        if (was is { on: true } w && w.links != now.Item2) calendarSoon = Ui.After(1.5, cal.Start);
        else cal.Start();
    }
    long calendarSoon;

    /// <summary>Listens for the AI coding agents while the setting is on; off, the pipe doesn't exist.</summary>
    void UpdateAgentChannel()
    {
        if (cfg.AgentNotices && agents == null)
        {
            agentDesk ??= new AgentDesk(island, svc.Agents, () => clock.Now);
            agents = new AgentChannel(agentDesk.On);
            agents.Withdrawn += agentDesk.Withdraw;
            agents.Start();
            Log.I("agents", "listening for AI coding agents");
        }
        else if (!cfg.AgentNotices && agents != null)
        {
            agents.Dispose(); agents = null;
            svc.Agents.Clear();
            island.ActivityChanged();
            Log.I("agents", "stopped listening");
        }
    }

    /// <summary>The exe the agents' hooks run: Isola itself, or for the Store version its copy outside the package
    /// (an app's own exe inside WindowsApps can't be started by path from another program).</summary>
    internal static string AgentExe() => (Packaging.IsStore ? OutsidePackage.Helper() : null) ?? Environment.ProcessPath;

    /// <summary>
    /// The computer struggling for a minute: a notice that opens the System tab (when turned on). Not while a game is
    /// in front: the strip shows its numbers, and a notice over the game is the last thing wanted.
    /// </summary>
    void CheckPerfAlerts()
    {
        if (!cfg.PerfAlerts || svc.Perf?.Now is not { } s || games.Front != 0) return;
        if (perfAlerts.Feed(DashboardPage.Insights(s), clock.Now) is not { } said) return;
        Log.I("perf", "alert: " + said.text);
        island.Alert(Alerts.PerfAlert(said, () => island.Expand(island.P.Dashboard.TabIndex("system"))));
    }

    public void ApplySettings(Config c)
    {
        HideFromLog(c);
        bool announceWas = cfg.Announce; string voicesWas = string.Join(" ", cfg.AnnounceVoices);
        bool mediaWas = cfg.Media, feedWas = FeedWanted(cfg), weatherWas = cfg.Weather, fahrenheitWas = cfg.Fahrenheit, agentsWas = cfg.AgentNotices;
        var calendarWas = (cfg.Calendar, string.Join(" ", cfg.CalendarLinks), cfg.CalendarLead);
        string showWas = cfg.ShowOn, offWas = OffApps(cfg);
        bool notifWas = cfg.Notifications;
        c.Introduce = cfg.Introduce; c.FirstRun = cfg.FirstRun; c.AsideTips = cfg.AsideTips;   // not Settings' to change: its copy may be from before the last one was said
        cfg = c;
        SaveConfig();
        if (!cfg.CrashReports) svc.Crashes?.Forget();
        island.ApplyConfig(cfg);
        if (!cfg.DuckMedia || !cfg.Sounds && !cfg.Announce) ducker?.RestoreAll("turned off");
        if (announceWas && !(cfg.Announce && cfg.Notifications)) { announcer?.Quiet("turned off"); svc.Voice?.Close(); svc.Voices?.Stop(); }
        else if (cfg.Announce && !announceWas) GetVoices(true);
        // voices are tried one after another in their list: only the one that's left picked is worth downloading
        else if (cfg.Announce && voicesWas != string.Join(" ", cfg.AnnounceVoices)) { Ui.Cancel(ref voicePicked); voicePicked = Ui.After(3, () => { voicePicked = 0; GetVoices(true); }); }
        if (cfg.DeviceUseNotices) { if (!privacyOn) { sensors.Start(svc.Audio.Wrappers); privacy.Start(); } } else { privacy.Stop(); sensors.Dispose(); }
        if (cfg.AppCalls) svc.Calls?.Start(); else svc.Calls?.Stop();
        LookForGame();
        svc.Perf?.Want("history", SystemHistory(cfg));
        svc.Perf?.Want("rest", RestReadings(cfg));
        UpdateScriptChannel();
        UpdateAgentChannel();
        UpdateCalendar(calendarWas);
        // turned off: the agents' hooks come out of their settings too, so nothing calls an Isola that won't answer
        if (agentsWas && !cfg.AgentNotices) foreach (var k in AgentSetup.Agents) if (AgentSetup.Connected(k)) AgentSetup.Disconnect(k);
        privacyOn = cfg.DeviceUseNotices;
        if (cfg.ShowOn != showWas) displays.Refresh("screen setting"); else host.Place(displays.Laptop, cfg.Scale);
        svc.Clipboard.Max = cfg.ClipboardHistory;
        KeepClips();
        // turned on after a launch with it off, it never started until the next launch
        if (cfg.ClipboardOn && Environment.GetEnvironmentVariable("ISOLA_SHOWCASE_CLIPBOARD") is not { Length: > 0 }) svc.Clipboard.Start();
        if (cfg.Media && !mediaWas) _ = ((MediaService)svc.Media).StartAsync();
        if (FeedWanted(cfg) && !feedWas) _ = svc.Notifications.StartAsync();
        if (!FeedWanted(cfg) && feedWas) svc.Notifications.Stop();
        if (cfg.Notifications && !notifWas) LearnApps(svc.Notifications.Known);   // read for calls alone until now
        if (offWas != OffApps(cfg)) { banners?.OffChanged(AppOff); bannerRescan = true; }
        if (cfg.Weather && !weatherWas) svc.Weather.Start();
        else if (cfg.Weather && cfg.Fahrenheit != fahrenheitWas) svc.Weather.UnitsChanged(cfg.Fahrenheit);
        svc.Search?.Warm();   // files back on: the index is ready by the next search
        ReloadHotkeys();
        UpdateRawInput();
        SyncAutostart();
        island.UpdateGlowColors();
        Log.I("config", "settings applied");
    }

    /// <summary>
    /// A timer ran out: a popup that interrupts anything (like a call) and the
    /// alarm, until it's dismissed or a minute has passed. One that ran out
    /// while the island wasn't running is reported quietly.
    /// </summary>
    void TimerDone(double length, bool whileClosed)
    {
        if (FocusFollowUp(svc.Timer, () => island.DismissAlert("timer"), whileClosed) is { } next) { island.Alert(next); return; }
        island.Alert(Alerts.Timer(length, whileClosed,
            again: () => { island.DismissAlert("timer"); svc.Timer.Start(length); },
            stop: () => island.DismissAlert("timer"),
            ended: null));
    }

    /// <summary>
    /// Focus sessions run on: a finished one starts its break and says so; a finished break asks before the next
    /// session. Null for a plain timer (it rings as before). One that ended while Isola was closed asks first (its
    /// break used to be offered as a plain "Again" timer, which ended the run of sessions).
    /// </summary>
    internal static Alert FocusFollowUp(CountdownTimer tm, Action dismiss, bool whileClosed = false)
    {
        if (tm.Phase == "focus")
        {
            if (whileClosed) return Alerts.FocusMissed(tm.Round, rest: () => { dismiss(); tm.StartBreak(); }, stop: () => { dismiss(); tm.EndFocus(); });
            tm.StartBreak();
            return Alerts.FocusDone(tm.Round, tm.Length,
                skip: () => { dismiss(); tm.StartFocus(); },
                stop: () => { dismiss(); tm.EndFocus(); });
        }
        if (tm.Phase == "break")
            return Alerts.BreakOver(tm.Round,
                next: () => { dismiss(); tm.StartFocus(); },
                stop: () => { dismiss(); tm.EndFocus(); });
        return null;
    }

    /// <summary>Settings -> Sounds -> Preview popups: one of each kind, in turn.</summary>
    public void PreviewPopups()
    {
        var m = svc.Media?.Current;
        var accent = island.Hues(m?.Palette)?[0] ?? Col.Hex(0x8b5cf6);
        Log.I("alert", "previewing every kind of popup");
        foreach (var a in Alerts.Samples(key => island.DismissAlert(key), m?.Art, accent)) island.Alert(a);
    }

    /// <summary>The chosen sound for a kind.</summary>
    internal static string ToneFor(Config c, string kind) => kind switch
    {
        Sounds.Notification => c.NotificationTone,
        Sounds.Call => c.Ringtone,
        Sounds.Timer => c.TimerTone,
        Sounds.Charge => c.ChargeTone,
        Sounds.Low => c.LowTone,
        Sounds.Notice => c.NoticeTone,
        _ => c.DeviceTone,   // connecting and disconnecting
    };

    /// <summary>Settings: hear a sound as it's picked (a looping one plays a few seconds).</summary>
    public void PreviewSound(string kind, string variant) => Sounds.Preview(kind, SoundVolumeOf(cfg), variant);

    /// <summary>
    /// The level sounds play at: 100% in Settings is the level they were tuned
    /// at (0.6 of full scale); 50% to 150% scale it. At 150% the loudest peak
    /// is still under full scale (0.9 x 0.9), so nothing ever clips.
    /// </summary>
    internal const double BaseSoundVolume = 0.6;
    internal static float SoundVolumeOf(Config c) => (float)(BaseSoundVolume * c.SoundLevel);
    /// <summary>
    /// The announcing voice's, by a slider of its own that goes by how loud it's heard: ten decibels are twice as loud, so
    /// 150% is about 6 dB more and 50% is 10 less. Half as much again in the signal itself is hardly noticed (3.5 dB).
    /// </summary>
    internal static float VoiceVolumeOf(Config c) => SoundVolumeOf(c) * (float)Math.Pow(c.AnnounceLevel, 1 / (2 * Math.Log10(2)));

    /// <summary>
    /// How loud a sound plays while media does (Settings -> Sounds -> While media plays): full,
    /// quieter (about 9 dB down) or not at all. A timer you set always rings at full.
    /// </summary>
    internal static float WhilePlayingScale(Config c, string sound, bool playing) =>
        !playing || sound == Sounds.Timer ? 1 : c.SoundsWhilePlaying switch { "quiet" => 0.35f, "mute" => 0, _ => 1 };

    Ducker ducker;
    Announcer announcer; bool locked; long voicePicked;

    /// <summary>The announcing voices picked, downloaded if they aren't here yet. Never over a connection that's paid by the megabyte, unless asked for just now.</summary>
    void GetVoices() => GetVoices(false);
    internal void GetVoices(bool asked)
    {
        if (!cfg.Announce || !asked && DownloadTools.OnMetered()) return;
        _ = svc.Voices.Get(Services.Voice.Voices.Picked(cfg.AnnounceVoices));
    }
    bool mended;
    /// <summary>The voice couldn't speak: its files are checked, and any that's damaged or gone is downloaded again. Once a run, or an antivirus that keeps taking one would have it fetched for ever.</summary>
    void MendVoices()
    {
        if (mended || !cfg.Announce || svc.Voices.Busy) return;
        mended = true;
        svc.Voice.Close();   // it holds them open
        _ = svc.Voices.Check(Services.Voice.Voices.Picked(cfg.AnnounceVoices)).ContinueWith(t => { if (t.IsCompletedSuccessfully && t.Result) Ui.Post(GetVoices); });
    }
    /// <summary>Settings: a voice says hello.</summary>
    internal void HearVoice(string key) => announcer?.Hear(key);
    internal string HearingVoice => announcer?.Hearing;
    /// <summary>Settings: the downloaded voices removed, all but the ones in use.</summary>
    internal long RemoveVoices()
    {
        announcer.Quiet("the voices are being removed"); svc.Voice.Close();
        return svc.Voices.Keep(cfg.Announce ? Services.Voice.Voices.Picked(cfg.AnnounceVoices) : new List<Services.Voice.VoiceInfo>());
    }
    PrivacyWatch privacy; SensorActivity sensors; bool privacyOn = true;

    /// <summary>Whether the media dips under a sound: the setting, and the media really being heard (paused, or at 0, there's nothing to lower).</summary>
    internal static bool DuckFor(Config c, bool mediaHeard) => c.DuckMedia && mediaHeard;

    /// <summary>Whether an alert's sound plays, by the settings for its kind.</summary>
    internal static bool SoundAllowed(Config c, Alert a) => c.Sounds && a?.Sound != null && a.Sound switch
    {
        Sounds.Timer => c.TimerSound,
        Sounds.Call => c.CallRingtone,
        Sounds.Notification => c.NotificationSound,
        Sounds.Notice => c.NoticeSound,
        _ => ToneFor(c, a.Sound) != "off",   // devices and the charger: each kind's picker has its own Off
    };

    /// <summary>
    /// Whether the strip steps back above a game that covered it. Always, while it's up: "stay on top of other
    /// always-on-top windows" is about the island and someone's own pinned windows, and with it off the strip went
    /// behind every borderless game and stayed there.
    /// </summary>
    internal static bool KeepStripOver(Config c, bool stripOn) => stripOn;

    BrowserDownloads browserDownloads;

    void SaveConfig()
    {
        ignoreCfgUntil = clock.Now + 1.5;
        try { cfg.Save(Paths.Config); } catch (Exception ex) { Log.E("config", "couldn't save settings", ex); }
        settings?.ChangedElsewhere(cfg);
    }

    void WatchConfig()
    {
        // hand edits to the JSON apply live
        try
        {
            cfgWatch = new FileSystemWatcher(Paths.Home, Path.GetFileName(Paths.Config)) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size, EnableRaisingEvents = true };
            long t = 0;
            cfgWatch.Changed += (_, _) => Ui.Post(() =>
            {
                if (clock.Now < ignoreCfgUntil) return;
                Ui.Cancel(ref t);
                t = Ui.After(0.4, () => { var c = Config.Load(Paths.Config); if (c.LoadError == null) { Log.I("config", "config file edited: reloading"); ApplySettings(c); } else Log.W("config", "edited config is invalid, keeping current settings: " + c.LoadError); });
            });
        }
        catch (Exception ex) { Log.W("config", "can't watch the config file: " + ex.Message); }
    }

    bool? autostartWas;

    void SyncAutostart()
    {
        // A sign-in task, or the Run key where it can't be had (see Shared.Autostart).
        // A build running from the project folder never touches either: only
        // the installed copy should start with Windows.
        if (IsDevBuild()) { Log.D("app", "development build: leaving autostart alone"); return; }
        bool want = cfg.StartWithWindows;
        if (autostartWas == want) return;
        autostartWas = want;
        // the Store version starts through its package's startup task instead
        if (Packaging.IsStore) { _ = Task.Run(() => Packaging.SyncStartupTaskAsync(want)); return; }
        string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Isola.exe");
        // schtasks takes a moment: off the UI thread
        Task.Run(() =>
        {
            try
            {
                if (!want) { Shared.Autostart.Disable(m => Log.W("app", m)); Log.I("app", "start with Windows: off"); return; }
                // already in place (every launch but the first): nothing is written, so nothing is re-registered
                bool task = Shared.Autostart.Enable(exe, m => Log.W("app", m));
                Log.I("app", task ? "start with Windows: on, as a sign-in task (" + exe + ")" : "start with Windows: on, Run entry only");
            }
            catch (Exception ex) { Log.W("app", "couldn't update autostart: " + ex.Message); }
        });
    }

    /// <summary>Choices for Settings -> Screen: built-in, primary, then every external display by name.</summary>
    public List<(string label, string value)> DisplayChoices()
    {
        var l = new List<(string, string)> { ("Built-in", "laptop"), ("Primary", "primary") };
        l.AddRange(DisplayWatcher.Named(displays?.Paths ?? Array.Empty<DisplayPath>()));
        return l;
    }

    static bool IsDevBuild()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Isola.csproj"))) return true;
        return false;
    }

    // ======================================================================
    // the loop
    // ======================================================================

    /// <summary>
    /// The thread everything moves on goes before ordinary work. A frame takes it 1 to 3 ms, but while a program kept every
    /// core busy (a build, a video being made) Windows let it wait its turn for up to 100 ms, and the island opened in jerks:
    /// it's never the program in front, which is the one Windows helps. Over a game it waits like anyone else.
    /// </summary>
    internal static ThreadPriority Rank(bool overGame) => overGame ? ThreadPriority.Normal : ThreadPriority.AboveNormal;
    ThreadPriority ranked = ThreadPriority.Normal;

    void Loop()
    {
        Ui.Turn = Turn;
        lastFrame = clock.Now;
        while (!quit)
        {
            Lap(Part.Waiting);
            var rank = Rank(island.StripInGame);
            if (rank != ranked) try { Thread.CurrentThread.Priority = ranked = rank; } catch { ranked = rank; }
            while (Win32.PeekMessageW(out var msg, 0, 0, 0, Win32.PM_REMOVE))
            {
                if (msg.message == Win32.WM_QUIT) { quit = true; break; }
                Win32.TranslateMessage(msg);
                long sent = System.Diagnostics.Stopwatch.GetTimestamp(); uint number = msg.message;
                Win32.DispatchMessageW(msg);
                Ui.Took(System.Diagnostics.Stopwatch.GetElapsedTime(sent).TotalSeconds, () => $"message 0x{number:X}");
            }
            if (quit) break;
            Lap(Part.Input);
            Ui.Drain();
            Ui.RunTimers();
            Lap(Part.Work);
            settings?.Tick();
            clip?.Tick();
            switcher?.Tick();
            arrangePace?.Tick();
            Lap(Part.Windows);
            PollCursor();
            Lap(Part.Pointer);

            double now = clock.Now;
            bool req = host.FrameRequested, cont = island.NeedsContinuousFrames, anim = AnythingMoving();
            bool moving = host.Shown && (req || cont || anim);
            // over a game, at most two frames a second unless the island is changing (a transition): every frame drawn
            // over a G-Sync game can make it flicker, and something asked for a frame on every pass
            if (moving && island.ClicksPassThrough && !island.Transitioning && now - lastGameFrame < 0.5) moving = false;
            double amb = island.AmbientInterval;
            bool ambientDue = host.Shown && amb > 0 && now >= nextAmbient;
            if (moving || ambientDue)
            {
                // counted only while it rests: a window that began with the island open (dragging a slider in it)
                // was reported as animating at rest once it closed
                if (AtRestForPerf(island.Mode, clock.Now, previewAt)) { if (req) fReq++; if (cont) fCont++; if (anim) fAnim++; if (ambientDue && !moving) fAmb++; }
                // who keeps asking for frames is traced only once the island looks stuck animating at rest: tracing
                // takes a stack trace per request, too much to run all the time now the full log always is
                if (fAnim > 120 && !host.TraceRequests && island.Mode is Mode.Rest or Mode.Hidden) host.TraceRequests = true;
                // Only report the failure this counter exists for: something still
                // animating for most of ten seconds while the island sits at rest
                // (a spring that never settles burns a core). Normal use is silent.
                if (now - fSince > 10)
                {
                    if (fAnim > 400 && island.Mode is Mode.Rest or Mode.Hidden)
                        Log.W("perf", $"still animating at rest: {fAnim} frames in {now - fSince:0}s ({island.MovingWhat()}); requested {fReq}, continuous {fCont}, ambient {fAmb}" + (host.TraceRequests ? $"; asked by {host.TopRequesters()}" : ""));
                    else if (host.TraceRequests) host.TopRequesters();
                    host.TraceRequests = false;
                    fReq = fCont = fAnim = fAmb = 0; fSince = now;
                }
                // pace to the display: wait on the swap chain, but wake for input (where Present waits for the
                // refresh itself, it keeps the time: see Surface.PresentWaits)
                nint h = host.Surface.FrameWaitHandle;
                var beside = Beside; bool settingsMoving = beside != null && ReferenceEquals(beside, settings);
                if (!ReferenceEquals(beside, pacedFor)) { settingsPace.Clear(); pacedFor = beside; }
                // the refresh of the island's own screen (or of the window beside it that's moving too: one wait per pass)
                if (beside != null ? beside.WaitForScreenRefresh() : turn.Wait(host.Surface.WaitForScreenRefresh, () => clock.Now)) { if (beside != null) { beside.VsyncTaken(); settingsPace.Known = RefreshPeriodOf(beside.Hwnd); settingsPace.Refreshed(clock.Now); } }
                else if (beside != null && !settingsMoving && !beside.PresentWaits)
                {
                    nint bh = beside.FrameWait;
                    uint r = bh == 0 ? 0 : Win32.MsgWaitForMultipleObjectsEx(1, &bh, 100, Win32.QS_ALLINPUT, Win32.MWMO_INPUTAVAILABLE);
                    if (r == 1) continue;
                    if (r == 0) beside.VsyncTaken();
                }
                Lap(Part.Refresh);
                // the window being used first, right after the refresh, and the island in the time that's left
                if (beside != null && !settingsMoving) beside.Tick();
                else if (h != 0 && !host.Surface.PresentWaits && beside == null)   // Settings moving: its Present keeps the time
                {
                    uint r = Win32.MsgWaitForMultipleObjectsEx(1, &h, 100, Win32.QS_ALLINPUT, Win32.MWMO_INPUTAVAILABLE);
                    if (r == 1) { Lap(Part.Waiting); continue; }   // input first; render on the next pass, for this same refresh (RefreshTurn)
                }
                Lap(Part.Waiting);
                turn.Drawn();
                if (moving)
                {
                    // one line per quiet-to-active transition: says what woke the island
                    if (trimmed) Log.D("perf", $"active again: requested={req} continuous={cont} animating={anim} ({island.MovingWhat()}), mode {island.Mode}, page {island.CurrentPage?.Key}");
                    lastActive = clock.Now; trimmed = false;   // blinks and the waveform don't count as activity
                }
                if (beside == null) { settingsPace.Clear(); islandEased = false; }
                // Settings (or the panel, or the switcher) is moving and missing refreshes (a slower computer, or two screens at different rates): a
                // resting island draws every other refresh so the window being used keeps up. Hovered, opening or
                // changing, it's full rate again; on a computer that keeps up, it never changes.
                bool ease = beside != null && settingsPace.Behind && island.Mode is Mode.Rest or Mode.Hidden && !island.Transitioning;
                if (ease != islandEased)
                {
                    islandEased = ease;
                    Log.D("perf", ease ? $"island at half its rate while {(settingsMoving ? "Settings" : "the window beside it")} catches up ({settingsPace.Missed} of the last refreshes missed)" : "island back to its full rate");
                }
                if (ease && clock.Now - lastIslandFrame < 1.75 * settingsPace.Period) continue;
                Frame();
                lastIslandFrame = clock.Now;
                lastGameFrame = clock.Now;
                if (amb > 0) nextAmbient = clock.Now + island.AmbientInterval;
                continue;
            }
            // the island is still but a window beside it is moving (a scroll, a popup): wait on that window's own vsync,
            // so its frames come with the display's refresh
            if (Beside is { } moves)
            {
                if (moves.WaitForScreenRefresh()) { moves.VsyncTaken(); continue; }   // its own screen's refresh
                if (moves.PresentWaits) continue;   // its Present keeps the time
                nint sw = moves.FrameWait;
                double untilAmbient = amb > 0 ? nextAmbient - now : double.PositiveInfinity;
                uint cap = (uint)Math.Clamp(Math.Min(Math.Min(Ui.NextDue(), untilAmbient), 0.1) * 1000, 0, 100);
                if (sw != 0 && Win32.MsgWaitForMultipleObjectsEx(1, &sw, cap, Win32.QS_ALLINPUT, Win32.MWMO_INPUTAVAILABLE) == 0) moves.VsyncTaken();
                continue;
            }
            // idle: sleep until a message, a timer, ambient work or the cursor poll
            MaybeTrim(now);
            double wait = Math.Min(Ui.NextDue(), amb > 0 ? nextAmbient - now : double.PositiveInfinity);
            if (!trimmed) wait = Math.Min(wait, lastActive + 4.05 - now);
            if (settings?.Alive == true) wait = Math.Min(wait, settings.NextWake());
            if (clip?.Alive == true) wait = Math.Min(wait, clip.NextWake());
            if (switcher?.Alive == true) wait = Math.Min(wait, switcher.NextWake());
            if (arranger != null) wait = Math.Min(wait, arranger.NextWake);
            wait = Math.Min(wait, CursorPollInterval());
            uint ms = double.IsInfinity(wait) ? Win32.INFINITE : (uint)Math.Clamp(wait * 1000, 0, 60_000);
            Win32.MsgWaitForMultipleObjectsEx(0, null, ms, Win32.QS_ALLINPUT, Win32.MWMO_INPUTAVAILABLE);
        }
    }

    /// <summary>What a pass of the loop does, for when Windows runs one of its own (see <see cref="Ui.Turn"/>).</summary>
    void Turn()
    {
        Ui.Drain();
        Ui.RunTimers();
        settings?.Tick();
        clip?.Tick();
        switcher?.Tick();
        arrangePace?.Tick();
        if (!host.Shown || !(host.FrameRequested || island.NeedsContinuousFrames || AnythingMoving())) return;
        if (island.ClicksPassThrough && !island.Transitioning && clock.Now - lastGameFrame < 0.5) return;
        Frame();
        lastIslandFrame = lastGameFrame = clock.Now;
    }

    bool AnythingMoving() => island.Step(0) || false;
    readonly RefreshWatch settingsPace = new(); IMoving pacedFor;
    /// <summary>The window beside the island that's moving now, whose screen's refresh keeps the time; null when none is.</summary>
    IMoving Beside => settings?.FrameWait is not (0 or null) ? settings : clip?.FrameWait is not (0 or null) ? clip : switcher?.FrameWait is not (0 or null) ? switcher : arranger?.Moving == true ? arrangePace : null;
    /// <summary>GUID_BATTERY_PERCENTAGE_REMAINING: Windows tells the window each time the battery's percentage changes.</summary>
    static readonly Guid BatteryPercentGuid = new("A7AD8041-B45A-4CAE-87A3-EECBB468A9E1");

    /// <summary>One refresh of the screen a window is on, in seconds, as Windows reports its rate; 0 if it doesn't.</summary>
    double RefreshPeriodOf(nint hwnd)
    {
        nint mon = Win32.MonitorFromWindow(hwnd, 2);
        var m = displays.Monitors.FirstOrDefault(x => x.Handle == mon);
        double hz = m == null ? 0 : displays.RateOf(m.GdiName, clock.Now);
        return hz > 1 ? 1 / hz : 0;
    }
    bool islandEased;
    double lastIslandFrame;

    // ---- staying small ------------------------------------------------------
    double lastActive;
    int fReq, fCont, fAnim, fAmb; double fSince;
    bool trimmed = true;
    long diagTimer;

    /// <summary>
    /// After a few still seconds, give memory back: a full GC, DXGI's Trim (the
    /// documented "app is going idle" call that releases the driver's scratch
    /// allocations), and a working-set trim. Costs nothing while idle; the next
    /// animation simply pages back what it needs.
    /// </summary>
    void MaybeTrim(double now)
    {
        if (switcher?.Open == true || arranger?.Moving == true) lastActive = now;
        // nor while the clipboard panel is open: given back in the middle of a scroll, all of it had to be read in again.
        // What it used goes a few seconds after it closes
        if (clip?.Alive == true) { lastActive = now; trimmed = false; }
        if (trimmed || now - lastActive < 4) return;
        trimmed = true;
        switcher?.Rehearse();
        long before = Environment.WorkingSet;
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
        GC.WaitForPendingFinalizers();
        Gfx.Trim();
        Win32.SetProcessWorkingSetSizeEx(Win32.GetCurrentProcess(), -1, -1, 0);
        Log.D("perf", $"idle trim: working set {before / 1048576.0:0} -> {Environment.WorkingSet / 1048576.0:0} MB");
    }

    void Diagnostics()
    {
        var p = System.Diagnostics.Process.GetCurrentProcess();
        Log.I("perf", $"memory: working set {p.WorkingSet64 / 1048576.0:0} MB, private {p.PrivateMemorySize64 / 1048576.0:0} MB, GC heap {GC.GetTotalMemory(false) / 1048576.0:0.0} MB, " +
            $"CPU total {p.TotalProcessorTime.TotalSeconds:0.0} s, threads {p.Threads.Count}, handles {p.HandleCount}");
        Ui.Cancel(ref diagTimer);
        diagTimer = Ui.After(600, Diagnostics);
    }

    double lastGameFrame = double.NegativeInfinity;

    Isola.Render.SeaGlass glass;
    bool glassFailed;
    /// <summary>
    /// Sea glass follows the pill: Windows' blur under the island's window, clipped to the shape this frame drew. Made
    /// the first time it's wanted, let go when it's turned off; if Windows can't give it, the island stays solid.
    /// </summary>
    void PlaceGlass()
    {
        if (island.Glass is { } g)
        {
            if (glass == null && !glassFailed) { glass = Isola.Render.SeaGlass.For(host.Visual); glassFailed = glass == null; }
            float s = host.Scale;
            void On(Isola.Render.SeaGlass.Pane pane, (Box Box, float R, float A, bool Notch) g, bool top)
            {
                if (g.Notch)
                    // the notch's own outline, ears and all, in the window's pixels (made again only when it changes)
                    pane.PlaceShape(() =>
                    {
                        using var shape = Island.Island.NotchGeometry(g.Box, g.R, top);
                        return Gfx.D2DFactory.CreateTransformedGeometry(shape, System.Numerics.Matrix3x2.CreateScale(s));
                    }, FormattableString.Invariant($"{g.Box.X:0.0},{g.Box.Y:0.0},{g.Box.W:0.0},{g.Box.H:0.0},{g.R:0.0},{s}"), g.A);
                // half a pixel in, under the body's soft edge, so no frosted rim shows past it
                else pane.Place(g.Box.X * s + 0.5f, g.Box.Y * s + 0.5f, g.Box.W * s - 1, g.Box.H * s - 1, Math.Max(0, g.R * s - 0.5f), g.A);
            }
            if (glass != null) On(glass.First, g, true);
            if (glass != null && island.GlassUnder is { } u) On(glass.Second, u, false); else glass?.NoSecond();
            if (glassFailed) island.GlassUnavailable();
        }
        else if (glass != null)
        {
            // another theme, Windows' effects off, or a game in front: Windows' backdrop let go altogether, not
            // just hidden (asking for it makes Windows compose what's under the window, a game included)
            if (!island.GlassWanted) { glass.Dispose(); glass = null; Log.I("glass", "off"); }
            else { glass.Place(0, 0, 0, 0, 0, 0); glass.NoSecond(); }
        }
    }

    void Frame()
    {
        // over a game the strip takes no input at all: every click is the game's
        host.SetPassThrough(island.ClicksPassThrough);
        double now = clock.Now;
        double since = Math.Clamp(now - lastFrame, 0, 0.1), dt = FirstStep(since, movedLast, frameGap);
        bool wasMoving = movedLast;
        lastFrame = now;
        host.FrameRequested = false;
        bool moving = movedLast = island.Step(dt, since);
        long ft0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var ctx = host.Surface.Begin();
        canvas.Begin(ctx);
        try { island.Render(canvas); }
        catch (Exception ex) { Log.E("render", "frame failed", ex); }
        PlaceGlass();
        // while Settings is moving, the island's frame goes out only if that doesn't wait for the display: two
        // waiting Presents in one pass took two refreshes, and a scroll in Settings missed one each time the
        // island drew (its eyes, its waveform). A dropped island frame is redrawn on the next pass.
        host.Surface.End(noWait: Beside is { PresentWaits: true } && host.Surface.PresentWaits);
        if (moving) host.RequestFrame();
        Lap(Part.Drawing);
        frameCost += System.Diagnostics.Stopwatch.GetElapsedTime(ft0).TotalMilliseconds; frameEnd += host.Surface.LastEndDrawMs; framePresent += host.Surface.LastPresentMs; frameCostN++;
        // how evenly frames came during a burst of motion, for the verbose log
        if (now - frameBurstLast < 0.1) { frameBurstN++; frameBurstSum += now - frameBurstLast; frameBurstMax = Math.Max(frameBurstMax, now - frameBurstLast); if (now - frameBurstLast > 1.5 / Math.Max(60, Win32.CompositorHz())) frameBurstLong++; }
        else FlushFrameBurst();
        // the same for the frames of a movement alone: with music on it draws 30 calm ones a second in between
        if (wasMoving) motion.Frame(now - frameBurstLast, laps);
        if (!moving && motion.Line(island.Mode.ToString()) is { } line) Log.D("perf", line);
        if (wasMoving && moving && since is > 0.004 and < 0.03) frameGap += (since - frameGap) * 0.1;
        Array.Clear(laps); Lap(Part.Drawing);
        frameBurstLast = now;
    }

    bool movedLast; double frameGap = 1 / 120.0;
    /// <summary>
    /// How far a movement goes in this frame. One that begins after a rest begins now: counted from the last frame drawn, up
    /// to a tenth of a second ago, it had done a third of its way before it was first seen, and sliding off looked like
    /// being gone.
    /// </summary>
    internal static double FirstStep(double since, bool moving, double frame) => moving ? since : Math.Min(since, frame);

    /// <summary>Where the main thread's time goes between two of the island's frames, for the log.</summary>
    /// <remarks>Refresh: the screen's own. Waiting: for Windows to take the frame before, or, at rest, for something to do.</remarks>
    enum Part { Waiting, Input, Work, Windows, Pointer, Refresh, Drawing }
    readonly RefreshTurn turn = new();
    readonly double[] laps = new double[7]; long lapAt; readonly MotionLog motion = new(Enum.GetNames<Part>());
    void Lap(Part p) { long t = System.Diagnostics.Stopwatch.GetTimestamp(); if (lapAt != 0) laps[(int)p] += (t - lapAt) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; lapAt = t; }
    int frameBurstN, frameBurstLong, frameCostN; double frameBurstSum, frameBurstMax, frameBurstLast, frameCost, frameEnd, framePresent;
    void FlushFrameBurst()
    {
        if (frameBurstN >= 30) Log.D("perf", $"island drew {frameBurstN} frames {frameBurstSum / frameBurstN * 1000:0.0} ms apart on average (longest {frameBurstMax * 1000:0.0} ms, {frameBurstLong} missed a refresh; screen at {Win32.CompositorHz():0} Hz; each in {frameCost / Math.Max(1, frameCostN):0.0} ms, EndDraw {frameEnd / Math.Max(1, frameCostN):0.0}, Present {framePresent / Math.Max(1, frameCostN):0.0})");
        frameBurstN = frameBurstLong = 0; frameBurstSum = frameBurstMax = 0; frameCost = frameEnd = framePresent = 0; frameCostN = 0;
    }

    double CursorPollInterval()
    {
        if (island == null || !host.Shown && island.Mode != Mode.Hidden) return double.PositiveInfinity;
        // hidden: watch for the pointer approaching the top edge; resting: the eyes follow it;
        // open: make sure a leave isn't missed (see PollCursor)
        if (island.Mode == Mode.Hidden) return 0.08;
        double every = island.Hovering && island.Mode is Mode.Peek or Mode.Expanded ? 0.1 : island.CursorPollInterval;
        var (x, y, on) = host.Cursor();
        return Math.Min(every, island.AsidePoll(x, y, on, clock.Now - pointerMovedAt < 0.3));
    }

    // ---- out of the way of what's under it (see Island.Watch) ----
    double pointerMovedAt = -10, caretReadAt = -10, caretAgain = double.NaN, caretEvery = CaretFar;
    float pointerX, pointerY; uint inputSeen; nint caretFor; bool caretReading, ctrlSeen, watchButton;
    /// <summary>Seconds between two reads of the text cursor while keys go to it: near the island, and anywhere else.</summary>
    const double CaretNear = 0.3, CaretFar = 1.0;

    void WatchAside()
    {
        if (displays.Laptop == null || !cfg.AsideTyping && !cfg.AsideCtrl && !cfg.AsideShake) return;
        double now = clock.Now;
        var (x, y, on) = host.Cursor();
        if (x != pointerX || y != pointerY) { pointerX = x; pointerY = y; pointerMovedAt = now; }
        nint front = Win32.GetForegroundWindow();
        bool button = host.MouseButtonDown, ctrl = Win32.GetAsyncKeyState(0x11) < 0, pressed = button && !watchButton;
        watchButton = button;
        // the first look with Ctrl down clears what was pressed before it
        bool other = ctrl && AnyOtherKey(sinceLast: ctrlSeen);
        ctrlSeen = ctrl;
        island.Watch(new Island.Island.Look(x, y, on, button, ctrl, other, pressed && host.PointerOverText(), front));
        if (cfg.AsideTyping) ReadCaret(now, front, pressed);
    }

    static bool AnyOtherKey(bool sinceLast)
    {
        bool any = false;
        for (int k = 0x08; k < 0xFF; k++)
        {
            if (k is 0x11 or 0xA2 or 0xA3) continue;
            short s = Win32.GetAsyncKeyState(k);
            any |= s < 0 || sinceLast && (s & 1) != 0;
        }
        return any;
    }

    /// <summary>
    /// Where the text cursor is, looked up only once something was typed or clicked, and only while the window in front
    /// reaches under the island. On another thread: an app that's slow to answer never holds the island up.
    /// </summary>
    void ReadCaret(double now, nint front, bool pressed)
    {
        if (caretReading || island.StripInGame || island.Blocked || island.Mode is Mode.Hidden or Mode.Off or Mode.Expanded or Mode.Search or Mode.Hello) return;
        var li = new LASTINPUTINFO { cbSize = 8 };
        if (!Win32.GetLastInputInfo(ref li)) return;
        if (pressed || front != caretFor) { caretFor = front; caretReadAt = -10; }
        // (not for a pointer that's only moving; the look after a click is taken again, as a box takes the keyboard a little later)
        bool due = li.dwTime != inputSeen && (island.IsAside || pressed || now - pointerMovedAt > 0.1) && now - caretReadAt >= caretEvery;
        if (!due && !(now >= caretAgain)) return;
        caretAgain = due ? now + 0.25 : double.NaN;
        inputSeen = li.dwTime; caretReadAt = now;
        var spot = island.Spot;
        if (front == 0 || front == host.Input || !Win32.GetWindowRect(front, out var wr) || host.ToDip(wr) is var w && (w.Y >= spot.Bottom || w.Right <= spot.X || w.X >= spot.Right)) { island.CaretAt(null, front); return; }
        Win32.GetWindowThreadProcessId(front, out uint pid);
        if (pid == Environment.ProcessId) { Take(TextCursor.Find(front)); return; }   // Isola's own answers on this thread
        caretReading = true;
        System.Threading.Tasks.Task.Run(() => TextCursor.Find(front, deep: false)).ContinueWith(t => Ui.Post(() =>
        {
            caretReading = false;
            if (Win32.GetForegroundWindow() == front) Take(t.IsCompletedSuccessfully ? t.Result : null);
        }));
        void Take(RECT? r)
        {
            Box? at = r is { } q ? host.ToDip(q) : null;
            caretEvery = at is { } b && b.Y < island.Spot.Bottom + 40 ? CaretNear : CaretFar;
            island.CaretAt(at, front);
        }
    }

    double lastPoll;
    bool buttonWasDown;

    double dragUpAt = -1;
    void PollCursor()
    {
        WatchAside();
        // a click near the top of the screen, beside the island, means someone is working up there:
        // hovering leaves the island alone for a moment instead of opening it over what they clicked
        bool buttonDown = host.MouseButtonDown;
        if (buttonDown && !buttonWasDown)
        {
            var (cx, cy, onLaptop) = host.Cursor();
            if (onLaptop && cy < 80 && !host.PointerOverIsland()) island.WorkingNearby();
        }
        buttonWasDown = buttonDown;
        // Windows' leave notice can go missing (tracking is dropped when another
        // window activates, as Settings does when opened from the gear): the
        // island then stayed open over the settings window for seconds. While
        // it's open and thinks it's hovered, check where the pointer really is.
        if (island.Hovering && island.Mode is Mode.Peek or Mode.Expanded && island.Ux.Dragging == null && !island.Ux.FingerDown && !host.PointerOverIsland())
        {
            Log.D("island", "pointer left (noticed by polling)");
            island.MouseLeave();
        }
        if (island.Mode != Mode.Hidden || displays.Laptop == null) { reveal.Reset(); dragUpAt = -1; return; }
        double now = clock.Now;
        if (now - lastPoll < 0.07) return;
        lastPoll = now;
        // reveal when the pointer rests near the top center of the laptop panel
        var (x, y, on) = host.Cursor();
        float half = cfg.RevealZoneWidth / 2f;
        bool inZone = on && Math.Abs(x - host.WindowWidth / 2) <= half && y <= cfg.RevealZoneHeight;
        // something being dragged up here is meant for the island: it comes out to take it. (Only its sliver took
        // drops while it was hidden, a few pixels to hit.)
        if (inZone && DragOut.InProgress()) { if (dragUpAt < 0) dragUpAt = now; else if (now - dragUpAt >= 0.12) { dragUpAt = -1; island.Reveal("something dragged to the top"); } return; }
        dragUpAt = -1;
        if (!inZone)
        {
            reveal.Reset();
            if (island.RevealSuppressed) { island.RevealSuppressed = false; Log.D("island", "pointer left the top strip: reveal re-armed"); }
            return;
        }
        if (island.RevealSuppressed) return;   // just hidden from up here: wait for the pointer to leave first
        bool button = (Win32.GetAsyncKeyState(0x01) & 0x8000) != 0 || (Win32.GetAsyncKeyState(0x02) & 0x8000) != 0;
        if (reveal.Update(now, x, y, button)) island.Reveal("pointer resting at the top");
    }

    void Shutdown()
    {
        Log.I("app", "shutting down");
        controls?.Close();
        recorder?.StopForExit();
        svc.Downloads?.Close();
        svc.Shelf?.Close();
        island.P.Dashboard.SaveDraft();
        LaterFile.Flush(); svc.Clipboard?.FlushKept();
        FrameCounter.Stop();
        overFullscreen.Release();
        ducker?.RestoreAll("quitting");
        svc.Voices?.Stop(); svc.Voice?.Close();
        banners?.Restore("quitting");
        snap.Sync(false);
        banners?.Settled.Wait(1500);
        foreach (var h in hooks) Win32.UnhookWinEvent(h);
        if (moveHook != 0) { Win32.UnhookWinEvent(moveHook); moveHook = 0; }
        var abd = new APPBARDATA { cbSize = (uint)sizeof(APPBARDATA), hWnd = host.Input };
        Win32.SHAppBarMessage(Win32.ABM_REMOVE, ref abd);
        Tray(false);
        Win32.RemoveClipboardFormatListener(host.Input);
        Win32.UnregisterHotKey(host.Input, HK_SEARCH); Win32.UnregisterHotKey(host.Input, HK_TOGGLE); Win32.UnregisterHotKey(host.Input, HK_MUTE);
        Win32.RevokeDragDrop(host.Input);
        settings?.Close();
        arranger?.Dispose(); drag?.Dispose();
        switcher?.Dispose();
        clip?.Dispose();
        Win32.DestroyWindow(host.Input); Win32.DestroyWindow(host.Visual);
        if (restart && Environment.ProcessPath != null)
        {
            Log.Flush();
            // the mutex is released when we exit; the new copy waits for it via the launcher arg
            Win32.ShellExecute(Environment.ProcessPath, "--restarted");
        }
    }
}

/// <summary>
/// One press of a shortcut acts once. A worn or bouncing key registers twice, a few hundredths of a second apart (18 to
/// 108 ms, measured), and the performance strip came down and went straight back up; the microphone would have been muted
/// and unmuted. Nobody presses a three-key shortcut again that soon on purpose.
/// </summary>
public sealed class KeyPresses
{
    internal const int Apart = 200;
    readonly Dictionary<int, int> last = new();
    /// <param name="time">when Windows got the press, in milliseconds (not when it's handled: a busy moment bunches them up)</param>
    public bool Real(int key, int time)
    {
        if (last.TryGetValue(key, out int before) && unchecked((uint)(time - before)) < Apart) return false;
        last[key] = time;
        return true;
    }
}

public static class Hotkey
{
    // the keys that have a name; letters, digits and F1 to F24 go by their own
    static readonly (string name, uint vk, string[] also)[] Named =
    {
        ("Space", 0x20, new string[0]), ("Enter", 0x0D, new[] { "return" }), ("Tab", 0x09, new string[0]), ("Esc", 0x1B, new[] { "escape" }), ("Backspace", 0x08, new string[0]),
        ("Up", 0x26, new string[0]), ("Down", 0x28, new string[0]), ("Left", 0x25, new string[0]), ("Right", 0x27, new string[0]), ("Home", 0x24, new string[0]), ("End", 0x23, new string[0]),
        ("PageUp", 0x21, new[] { "pgup" }), ("PageDown", 0x22, new[] { "pgdn" }), ("Insert", 0x2D, new[] { "ins" }), ("Delete", 0x2E, new[] { "del" }),
        ("PrintScreen", 0x2C, new[] { "prtsc", "prtscn", "print", "prtscr" }), ("Pause", 0x13, new[] { "break" }), ("ScrollLock", 0x91, new string[0]),
        ("`", 0xC0, new[] { "grave" }), ("/", 0xBF, new string[0]), ("\\", 0xDC, new string[0]), (";", 0xBA, new string[0]), (".", 0xBE, new string[0]), (",", 0xBC, new string[0]),
        ("-", 0xBD, new[] { "minus" }), ("=", 0xBB, new[] { "equals" }), ("[", 0xDB, new string[0]), ("]", 0xDD, new string[0]), ("'", 0xDE, new string[0]),
        ("Num0", 0x60, new string[0]), ("Num1", 0x61, new string[0]), ("Num2", 0x62, new string[0]), ("Num3", 0x63, new string[0]), ("Num4", 0x64, new string[0]),
        ("Num5", 0x65, new string[0]), ("Num6", 0x66, new string[0]), ("Num7", 0x67, new string[0]), ("Num8", 0x68, new string[0]), ("Num9", 0x69, new string[0]),
        ("Num*", 0x6A, new string[0]), ("NumPlus", 0x6B, new string[0]), ("Num-", 0x6D, new string[0]), ("Num.", 0x6E, new string[0]), ("Num/", 0x6F, new string[0]),
    };

    /// <summary>Keys nothing else needs on their own: a macro key or PrintScreen makes a shortcut without Ctrl, Alt, Shift or Win.</summary>
    static bool Alone(uint vk) => vk is >= 0x7C and <= 0x87 or 0x2C or 0x13 or 0x91;

    /// <summary>The modifier a key is (Ctrl, Alt, Shift, Win; either side), or 0.</summary>
    public static uint ModifierOf(int vk) => vk switch
    {
        0x11 or 0xA2 or 0xA3 => Win32.MOD_CONTROL, 0x12 or 0xA4 or 0xA5 => Win32.MOD_ALT,
        0x10 or 0xA0 or 0xA1 => Win32.MOD_SHIFT, 0x5B or 0x5C => Win32.MOD_WIN, _ => 0,
    };

    /// <summary>A shortcut's keys by name, in the order Windows writes them; <paramref name="vk"/> 0 for the modifiers alone.</summary>
    public static string[] Names(uint mods, uint vk)
    {
        var l = new List<string>();
        if ((mods & Win32.MOD_WIN) != 0) l.Add("Win");
        if ((mods & Win32.MOD_CONTROL) != 0) l.Add("Ctrl");
        if ((mods & Win32.MOD_ALT) != 0) l.Add("Alt");
        if ((mods & Win32.MOD_SHIFT) != 0) l.Add("Shift");
        if (vk == 0) return l.ToArray();
        string key = vk is >= 'A' and <= 'Z' or >= '0' and <= '9' ? ((char)vk).ToString()
            : vk is >= 0x70 and <= 0x87 ? "F" + (vk - 0x6F)
            : Named.FirstOrDefault(n => n.vk == vk).name;
        if (key == null) return null;
        l.Add(key);
        return l.ToArray();
    }

    /// <summary>"Ctrl+Alt+F1" for those keys, or null for a key with no name here.</summary>
    public static string Format(uint mods, uint vk) => Names(mods, vk) is { } n ? string.Join("+", n) : null;

    /// <summary>The same keys, however they're written: Win+Alt+V is Alt+Win+V.</summary>
    public static bool Same(string a, string b) => TryParse(a, out uint m, out uint k) && TryParse(b, out uint n, out uint l) && m == n && k == l;

    /// <summary>One key by its name ("f5", "space", "j"), or 0.</summary>
    internal static uint KeyOf(string p) => p.Length == 1 && char.IsAsciiLetterOrDigit(p[0]) ? char.ToUpperInvariant(p[0])
        : p.Length >= 2 && p[0] is 'f' or 'F' && int.TryParse(p[1..], out int f) && f is >= 1 and <= 24 ? (uint)(0x6F + f)
        : Named.FirstOrDefault(n => n.name.Equals(p, StringComparison.OrdinalIgnoreCase) || n.also.Contains(p)) is { name: not null } k ? k.vk : 0;

    /// <summary>"Ctrl+Alt+Space" → modifiers + virtual key.</summary>
    public static bool TryParse(string s, out uint mods, out uint vk)
    {
        mods = 0; vk = 0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        foreach (var raw in s.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string p = raw.ToLowerInvariant();
            switch (p)
            {
                case "ctrl": case "control": mods |= Win32.MOD_CONTROL; continue;
                case "alt": mods |= Win32.MOD_ALT; continue;
                case "shift": mods |= Win32.MOD_SHIFT; continue;
                case "win": case "windows": mods |= Win32.MOD_WIN; continue;
            }
            vk = KeyOf(p);
            if (vk == 0) return false;
        }
        return vk != 0 && (mods != 0 || Alone(vk));
    }
}
