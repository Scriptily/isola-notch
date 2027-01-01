using System.Diagnostics;
using System.Reflection;
using Isola.App;

namespace Isola.Tests;

/// <summary>
/// Runs every [Scenario] in the suite against the real island code and fakes.
/// Exit code is the number of failures. Pass a word to run only matching scenarios,
/// or --example-config PATH to regenerate isola.config.example.json, --perf-probe to print the real performance counters, or --frames-probe to try the frame counter.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        Services.ShelfStore.Recycle = File.Delete; Services.ShelfStore.Passing = _ => false;   // nothing of the tests' goes to this PC's Recycle Bin
        // a key of the tests' own: the real one is only in released builds
        Services.Signed.Instead = ("1.24", System.Security.Cryptography.HMACSHA256.HashData(Convert.FromHexString("00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff"), "1.24"u8));
        App.Dates.DayFirst = false;   // the tests read dates the American way, whatever this PC's region is
        // regenerate the shipped example from the real defaults
        if (args.Length == 2 && args[0] == "--example-config")
        {
            File.WriteAllText(args[1], System.Text.Json.JsonSerializer.Serialize(new App.Config(), App.ConfigJson.Default.Config) + Environment.NewLine);
            Console.WriteLine("wrote " + args[1]);
            return 0;
        }
        // the theme previews Settings shows, drawn by the real renderer (assets/themes)
        if (args.Length >= 2 && args[0] == "--theme-previews")
        {
            Scenarios.MakeThemePreviews(args[1], args.Length > 2 ? args[2] : null);
            Console.WriteLine("wrote " + args[1]);
            return 0;
        }
        // the real performance counters on this computer, a few samples (to check them against Task Manager)
        if (args.Length == 1 && args[0] == "--perf-probe")
        {
            using var perf = new Services.RealPerf();
            for (int i = 0; i < 4; i++)
            {
                var s = perf.Read();
                var rsw = System.Diagnostics.Stopwatch.StartNew(); var cpu0 = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
                perf.Read();
                Console.WriteLine($"  a read took {rsw.Elapsed.TotalMilliseconds:0.0} ms, {(System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalMilliseconds:0.0} ms of CPU");
                Thread.Sleep(1000);
                Console.WriteLine($"cpu {s.Cpu * 100:0.0}%  gpu {s.Gpu * 100:0.0}% {s.GpuTemp:0.0}C  ram {s.Ram * 100:0}%  down {s.Down / 1024:0} KB/s  up {s.Up / 1024:0} KB/s  gpu users {s.GpuByPid.Count(p => p.Value > 0.005)}");
                Console.WriteLine($"  cores {s.Cores.Length} [{string.Join(" ", s.Cores.Select(c => (c * 100).ToString("0")))}]  clock {s.CpuMhz:0} MHz  uptime {s.Uptime}");
                Console.WriteLine($"  ram {s.RamUsed / (1 << 30):0.0}/{s.RamTotal / (1 << 30):0.0} GB  committed {s.Committed / (1 << 30):0.0}/{s.CommitLimit / (1 << 30):0.0} GB  cached {s.Cached / (1 << 30):0.0} GB  disk {s.Disk * 100:0}%");
                foreach (var g in s.Gpus) Console.WriteLine($"  gpu {g.Name}: {g.Use * 100:0}%  decode {g.Decode * 100:0}%  vram {g.VramUsed / (1 << 20):0}/{g.VramTotal / (1 << 20):0} MB  {g.Temp:0}C");
                foreach (var d in s.Disks) Console.WriteLine($"  disk {d.Letters}: {d.Busy * 100:0}%  read {d.Read / 1024:0} KB/s  write {d.Write / 1024:0} KB/s");
                foreach (var d in s.Drives) Console.WriteLine($"  drive {d.Letter}: {d.Free / (1L << 30):0} GB free of {d.Total / (1L << 30):0}{(d.Windows ? " (Windows)" : "")}");
                Console.WriteLine($"  adapters {s.Adapters.Count}  wifi bars {s.WifiBars}");
                if (s.Battery is { } b) Console.WriteLine($"  battery {b.Percent}%  charging {b.Charging}  ac {b.OnAc}  rate {b.RateW:0.0} W  left {b.SecondsLeft / 60:0} min  health {b.Health * 100:0}%  cycles {b.Cycles}");
                if (i == 1) perf.WantApps = true;
                if (s.TopCpu != null) Console.WriteLine("  top cpu: " + string.Join(", ", s.TopCpu.Take(5).Select(a => $"{a.Name} {a.Cpu * 100:0.0}% ({a.Processes})")) + "\n  top mem: " + string.Join(", ", s.TopMemory.Take(5).Select(a => $"{a.Name} {a.Memory / (1 << 20):0} MB")));
                Thread.Sleep(1000);
            }
            return 0;
        }
        // which graphics adapter the sampler takes for the busiest, once a second: what each engine counter says
        if (args.Length == 2 && args[0] == "--gpu-watch")
        {
            using var perf = new Services.RealPerf();
            Console.WriteLine("adapters: " + string.Join(", ", perf.AdaptersForTest));
            for (int i = 0; i < int.Parse(args[1]); i++)
            {
                var s = perf.Read(); Thread.Sleep(1000);
                Console.WriteLine($"{DateTime.Now:HH:mm:ss} gpu {s.Gpu * 100:0}% {s.GpuTemp:0.0}C | " + string.Join("  ", perf.LastUsed.Select(u => $"{u.Key[^6..]} {u.Value * 100:0}%")));
            }
            return 0;
        }
        // the same read again after a very short time: what the counters say then
        if (args.Length == 1 && args[0] == "--gpu-quick")
        {
            using var perf = new Services.RealPerf(); perf.Read(); Thread.Sleep(1000); perf.Read();
            foreach (int gap in new[] { 0, 0, 1, 2, 5, 10, 20, 50, 100, 200, 400 })
                for (int k = 0; k < 3; k++)
                {
                    Thread.Sleep(700); perf.Read(); if (gap > 0) Thread.Sleep(gap);
                    var s = perf.Read();
                    Console.WriteLine($"after {gap} ms: gpu {s.Gpu * 100:0}% {s.GpuTemp:0.0}C cpu {s.Cpu * 100:0}% down {s.Down / 1024:0} | " + string.Join("  ", perf.LastUsed.Select(u => $"{u.Key[^6..]} {u.Value * 100:0}%")));
                }
            return 0;
        }
        // the frame counter on this computer: allowed?, and what starting it gives (5: not allowed yet)
        if (args.Length == 1 && args[0] == "--frames-probe")
        {
            Console.WriteLine($"in Performance Log Users: {Services.FrameCounter.Allowed()}");
            bool ok = Services.FrameCounter.Start();
            Console.WriteLine($"started: {ok}, denied: {Services.FrameCounter.Denied}");
            if (ok)
            {
                Thread.Sleep(3000);
                foreach (var (pid, n) in Services.FrameCounter.Tally.Peek().OrderByDescending(x => x.Value).Take(6))
                {
                    string name; try { name = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch { name = "?"; }
                    Console.WriteLine($"  {name} ({pid}): {n / 3.0:0.0} frames a second");
                }
            }
            Services.FrameCounter.Stop();
            return 0;
        }
        // the counter's clock against the performance counter's: the newest frame's time, now, and how many frames came
        if (args.Length >= 1 && args[0] == "--frames-clock")
        {
            Services.FrameCounter.Session = "Isola Frames Clock";
            if (!Services.FrameCounter.Start()) { Console.WriteLine("couldn't start"); return 1; }
            Thread.Sleep(2500);
            long newest = Services.FrameCounter.Tally.Newest(), now = System.Diagnostics.Stopwatch.GetTimestamp();
            Console.WriteLine($"frames kept {Services.FrameCounter.Tally.Peek().Values.Sum()}, newest {newest}, now {now}, freq {System.Diagnostics.Stopwatch.Frequency}, apart {(now - newest) / (double)System.Diagnostics.Stopwatch.Frequency:0.000} s");
            Services.FrameCounter.Stop();
            return 0;
        }
        // the real counter left running: each drawing program's frames a second, every two seconds, as the strip reads it
        // a real download through Isola's own code (a copy of the tools, a temp folder): each step and pill label as it changes
        if (args.Length >= 3 && args[0] == "--real-download")
        {
            string home = Path.Combine(Path.GetTempPath(), "isola-realdl-" + Guid.NewGuid().ToString("N")[..8]);
            string tdir = Path.Combine(home, "download-tools");
            Directory.CreateDirectory(tdir);
            foreach (var f in Directory.GetFiles(args[1])) File.Copy(f, Path.Combine(tdir, Path.GetFileName(f)));
            var cfg = new Isola.App.Config { DownloadTo = "folder", DownloadFolder = Path.Combine(home, "out"), DownloadQuality = "best", DownloadCodec = "h264" };
            var dl = new Isola.Services.Downloads(Path.Combine(home, "downloads.json"), new Isola.Services.DownloadTools(tdir, new Isola.App.RealClock())) { Cfg = () => cfg };
            var job = dl.Download(args[2], audio: false);
            var t0 = DateTime.Now; string lastLine = null;
            while (job.Active && (DateTime.Now - t0).TotalMinutes < 5)
            {
                string line = Isola.Island.CompactPage.DownloadLabel(job, dl.ActiveCount, job.Speed);
                if (line != lastLine) { Console.WriteLine($"{(DateTime.Now - t0).TotalSeconds,6:0.00}s  {line}"); lastLine = line; }
                Thread.Sleep(100);
            }
            Console.WriteLine($"{job.State}: {job.Error}{(File.Exists(job.Output) ? Path.GetFileName(job.Output) + " " + new FileInfo(job.Output).Length + " bytes" : "")}");
            try { Directory.Delete(home, true); } catch { }
            return 0;
        }
        if (args.Length >= 1 && args[0] == "--frames-watch")
        {
            Services.FrameCounter.Session = "Isola Frames Watch";
            int secs = args.Length > 1 ? int.Parse(args[1]) : 60;
            if (!Services.FrameCounter.Start()) { Console.WriteLine("couldn't start"); return 1; }
            var me = System.Diagnostics.Process.GetCurrentProcess();
            for (int s = 0; s < secs; s += 2)
            {
                Thread.Sleep(2000);
                var rows = Services.FrameCounter.Tally.Peek().Keys.Select(pid => (pid, rate: Services.FrameCounter.Rate(pid))).Where(r => r.rate > 0).OrderByDescending(r => r.rate).Take(5)
                    .Select(r => { string n; try { n = System.Diagnostics.Process.GetProcessById((int)r.pid).ProcessName; } catch { n = "?"; } return $"{n} {r.rate:0}"; });
                me.Refresh();
                Console.WriteLine($"{DateTime.Now:HH:mm:ss} cpu {me.TotalProcessorTime.TotalSeconds:0.00}s  " + string.Join(", ", rows));
                // a game's breakdown: each swap chain, and each kernel frame event, on its own
                if (args.Length > 2)
                    foreach (var pid in Services.FrameCounter.Tally.Peek().Keys)
                    {
                        string n; try { n = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch { continue; }
                        if (!n.Contains(args[2], StringComparison.OrdinalIgnoreCase)) continue;
                        Console.WriteLine("    " + string.Join(", ", Services.FrameCounter.Tally.Chains(pid).Select(c => ((c.chain & Services.FrameTally.Kernel) != 0 ? $"kernel#{c.chain & 0xffff}" : $"chain {c.chain:x}") + $"={c.frames}")));
                    }
            }
            Services.FrameCounter.Stop();
            return 0;
        }
        // the open count beside Windows' events (which need the permission), for one program: they should agree
        if (args.Length >= 2 && args[0] == "--frames-compare")
        {
            uint pid = uint.Parse(args[1]); int secs = args.Length > 2 ? int.Parse(args[2]) : 20;
            Services.FrameCounter.Session = "Isola Frames Compare";
            bool events = Services.FrameCounter.Start(); var both = new List<(double open, double ev)>();
            for (int i = 0; i < secs * 4; i++)
            {
                Thread.Sleep(250);
                both.Add((Services.FrameCounter.Stats.Rate(pid), Services.FrameCounter.FromEvents(pid)));
                if (i % 4 == 3) Console.WriteLine($"{(i + 1) / 4,3}s  open {both[^1].open,6:0.0}   events {both[^1].ev,6:0}");
            }
            if (events) Services.FrameCounter.Stop();
            var after = both.Skip(12).ToList();
            Console.WriteLine($"on average: open {after.Average(b => b.open):0.0}, events {after.Average(b => b.ev):0.0}; refused {Services.FrameCounter.Stats.Refused(pid)}");
            return 0;
        }
        // which graphics-kernel events mark frames: counts per program and event over a few seconds
        if (args.Length >= 1 && args[0] == "--frames-kernel-probe")
        {
            double secs = args.Length > 1 ? double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 5;
            ulong kw = args.Length > 2 ? Convert.ToUInt64(args[2], 16) : 0x8000001UL;
            var counts = Services.FrameCounter.Probe(secs, kw);
            if (counts == null) { Console.WriteLine("couldn't start (not allowed?)"); return 1; }
            foreach (var g in counts.GroupBy(c => c.Key.pid).OrderByDescending(g => g.Sum(x => x.Value)).Take(12))
            {
                string name; try { name = System.Diagnostics.Process.GetProcessById((int)g.Key).ProcessName; } catch { name = "?"; }
                Console.WriteLine($"{name} ({g.Key}): " + string.Join(", ", g.OrderByDescending(x => x.Value).Take(10).Select(x => $"{x.Key.provider}#{x.Key.id}={x.Value / secs:0.#}/s")));
            }
            return 0;
        }
        // the same, over and over for one program: its busiest frame-ish events every few seconds (to line up with a game's own counter while it's played)
        if (args.Length >= 2 && args[0] == "--frames-kernel-watch")
        {
            Services.FrameCounter.Session = "Isola Frames Probe";
            int rounds = args.Length > 2 ? int.Parse(args[2]) : 20;
            for (int r = 0; r < rounds; r++)
            {
                var counts = Services.FrameCounter.Probe(3, 0x8000001UL);
                if (counts == null) { Console.WriteLine("couldn't start (not allowed?)"); return 1; }
                var mine = counts.Where(c => { try { return System.Diagnostics.Process.GetProcessById((int)c.Key.pid).ProcessName.Contains(args[1], StringComparison.OrdinalIgnoreCase); } catch { return false; } });
                Console.WriteLine($"{DateTime.Now:HH:mm:ss} " + string.Join(", ", mine.Where(x => x.Key.provider != "dxgkrnl" || Services.FrameCounter.KernelFrames.Contains(x.Key.id)).OrderBy(x => x.Key.provider).ThenBy(x => x.Key.id).Select(x => $"{x.Key.provider}#{x.Key.id}={x.Value / 3.0:0.#}")));
            }
            return 0;
        }
        // a recording (raw 32-bit float, mono, 48 kHz) through the visualizer's analyzer and its easing, one row of
        // bands per 60th of a second, to judge the bars against the sound without playing it aloud
        // the capture overlay's states drawn off screen over a grab of the main screen, for a look without showing it
        // every kind of entity in a Home Assistant states dump drawn on the island's Home tab (the dump isn't kept here)
        if (args.Length >= 3 && args[0] == "--ha-gallery") { HaGallery.Run(args[1], args[2], args.Length > 3 ? args[3] : null); return 0; }
        // the Store trailer's island footage (store/trailer): one scene, its frames and the pointer's path
        if (args.Length == 4 && args[0] == "--trailer") return Trailer.Run(args[1], args[2], args[3]);
        if (args.Length == 2 && args[0] == "--capture-shots") { CaptureShots.Run(args[1]); return 0; }
        // the frames of the README's capture-mode animation (tools/readme-media/capture.py runs it)
        if (args.Length == 3 && args[0] == "--capture-reel") { CaptureShots.Reel(args[1], args[2]); return 0; }
        // and of its clipboard and emoji animation (tools/readme-media/panel.py)
        if (args.Length == 3 && args[0] == "--panel-reel") return PanelReel.Run(args[1], args[2]);
        // and of its window switcher animation (tools/readme-media/switcher.py)
        if (args.Length == 3 && args[0] == "--switch-reel") return SwitchReel.Run(args[1], args[2]);
        // and of the two of arranging windows (tools/readme-media/arrange.py)
        if (args.Length == 3 && args[0] == "--arrange-reel") return ArrangeReel.Run(args[1], args[2]);
        // and of its Announce notifications animation (tools/readme-media/announce.py)
        if (args.Length == 3 && args[0] == "--announce-reel") return AnnounceReel.Run(args[1], args[2]);
        // the Store listing's pictures of the clipboard panel and the window switcher (store/trailer/stills.py)
        if (args.Length == 3 && args[0] == "--store-shots") return StoreShots.Run(args[1], args[2]);
        // screen recording for real with Isola's FFmpeg: every way this PC has, the fallback, a GIF, a discard, and
        // a window left out of captures missing from the recording
        // what the clipboard and emoji panel costs to draw: --panel-perf [scale] [warp]
        // how evenly a window scrolls beside the island, on one graphics device and on one each
        if (args.Length == 1 && args[0] == "--pace-perf") return PacePerf.Run();
        if (args.Length == 1 && args[0] == "--crossing") { Isola.Native.Win32.SetThreadDpiAwarenessContext(-4); CrossingLive.Go(); return 0; }
        if (args.Length >= 1 && args[0] == "--apps-perf") return Scenarios.AppsPerf(args.Contains("warp"));
        if (args.Length >= 1 && args[0] == "--switch-perf") return PanelPerf.Switcher();
        if (args.Length >= 1 && args[0] == "--panel-perf") return PanelPerf.Run(args.Contains("warp"), args.Length > 1 && float.TryParse(args[1], System.Globalization.CultureInfo.InvariantCulture, out float ps) ? ps : 2, args.Contains("kept"));
        if (args.Length == 2 && args[0] == "--record-check") return RecordCheck.Run(args[1]);
        if (args.Length == 2 && args[0] == Isola.Services.Voice.VoiceHost.Verb) return Isola.Tests.FakeHelper.Run(args[1]);
        if (args.Length >= 3 && args[0] == "--voice-samples") return VoiceCheck.Samples(args[1], args[2], args.Length > 3 ? args[3] : null);
        if (args.Length == 3 && args[0] == "--voice-client") return VoiceCheck.Client(args[1], args[2]);
        if (args.Length == 4 && args[0] == "--voice-read") return VoiceCheck.Read(args[1], args[2], args[3]);
        if (args.Length == 6 && args[0] == "--voice-say") return VoiceCheck.Say(args[1], args[2], args[3], args[4], args[5]);
        if (args.Length == 3 && args[0] == "--spectrum-dump")
        {
            var raw = File.ReadAllBytes(args[1]);
            var samples = new float[raw.Length / 4];
            Buffer.BlockCopy(raw, 0, samples, 0, samples.Length * 4);
            var a = new Services.SpectrumAnalyzer();
            var clock = new FakeClock();
            var bands = new float[Services.SpectrumAnalyzer.Bands];
            var ms = new Services.MediaService(clock, null) { AppPeak = _ => 0.5f, OutputPeak = () => 0.5f, AppSpectrum = _ => bands, Ducked = () => 1 };
            ms.Current = new Services.MediaInfo { Title = "x", Playing = true, SessionId = "x" };
            using var w = new StreamWriter(args[2]);
            int step = 800;   // a 60th of a second
            for (int i = 0; i + step <= samples.Length; i += step)
            {
                a.Push(samples.AsSpan(i, step));
                a.Analyze(bands, step / 48000.0);
                clock.Now += step / 48000.0;
                var shown = ms.Spectrum;
                w.WriteLine(string.Join(",", bands.Select(v => v.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture))) + ";" +
                    string.Join(",", (shown ?? bands).Select(v => v.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture))));
            }
            Console.WriteLine("edges " + string.Join(" ", Services.SpectrumAnalyzer.Edges().Select(e => e.ToString("0"))));
            return 0;
        }
        // presses a button on Windows' own notification by its title (the live-only apps' route)
        if (args.Length == 3 && args[0] == "--press-toast")
        {
            Console.WriteLine($"pressed: {Services.PhoneLink.PressToast(args[1], args[2])}");
            return 0;
        }
        // every island sound exactly as Isola plays it, to listen to (and a page to play them)
        if (args.Length == 2 && args[0] == "--render-sounds")
        {
            var labels = new Dictionary<string, string> { [Services.Sounds.Notification] = "Notifications", [Services.Sounds.Call] = "Ringtones (they loop)", [Services.Sounds.Timer] = "Timer alarms (they loop)",
                [Services.Sounds.Connect] = "A device connects", [Services.Sounds.Disconnect] = "A device disconnects", [Services.Sounds.Charge] = "Charger plugged in", [Services.Sounds.Low] = "Low battery", [Services.Sounds.Notice] = "Notices (quieter)" };
            var html = new System.Text.StringBuilder("<!doctype html><meta charset=utf-8><title>Isola's sounds</title><style>body{background:#16161a;color:#eee;font:14px 'Segoe UI',sans-serif;max-width:720px;margin:30px auto;padding:0 16px}h2{font-size:12px;letter-spacing:.06em;text-transform:uppercase;color:#999;margin:26px 0 8px}div{display:flex;gap:12px;align-items:center;margin:6px 0}audio{height:32px}</style><h1>Isola's sounds, as it plays them</h1>");
            labels[Services.Sounds.Capture] = "Capture (a shutter, recording started and stopped, text, a color)";
            foreach (var kind in Services.Sounds.All.Append(Services.Sounds.Capture))
            {
                Directory.CreateDirectory(Path.Combine(args[1], kind));
                html.Append($"<h2>{labels[kind]}</h2>");
                foreach (var (id, label) in Services.Sounds.Choices(kind))
                {
                    var made = System.Diagnostics.Stopwatch.StartNew();
                    var wav = Services.Sounds.Render(kind, 1f, id);
                    Console.WriteLine($"{kind}/{id}: {made.ElapsedMilliseconds} ms to make");
                    File.WriteAllBytes(Path.Combine(args[1], kind, id + ".wav"), wav);
                    html.Append($"<div><audio controls {(Services.Sounds.Loops(kind) ? "loop" : "")} src=\"{kind}/{id}.wav\"></audio><span>{label}</span></div>");
                }
            }
            File.WriteAllText(Path.Combine(args[1], "index.html"), html.ToString());
            Console.WriteLine("wrote " + args[1]);
            return 0;
        }
        // the real thing, end to end, over the network: the tools from GitHub, a real video, every conversion
        //   dotnet run -c Release -- --try-downloads <folder> [link]
        if (args.Length >= 2 && args[0] == "--try-downloads") return TryDownloads(args[1], args.Length > 2 ? args[2] : "https://www.youtube.com/watch?v=jNQXAC9IVRw");
        // every conversion the Convert tab offers, run for real with an FFmpeg already on this PC (no network): sample
        // files made by FFmpeg itself, each turned into everything it can become, the results read back
        //   dotnet run -c Release -- --try-converts <folder> <folder with ffmpeg.exe and yt-dlp.exe>
        if (args.Length == 3 && args[0] == "--try-many") return TryMany.Run(args[1], args[2]);
        if (args.Length >= 3 && args[0] == "--try-converts") return TryConverts(args[1], args[2]);
        // a share of the scenarios, so several runs can go side by side: --shard 1/3, --shard 2/3, --shard 3/3
        int share = 0, shares = 1;
        if (args.Length == 2 && args[0] == "--shard") { var p = args[1].Split('/'); share = int.Parse(p[0]) - 1; shares = int.Parse(p[1]); args = Array.Empty<string>(); }
        string filter = args.Length > 0 ? args[0] : null;
        var all = typeof(Scenarios).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Select(m => (m, a: m.GetCustomAttribute<ScenarioAttribute>()))
            .Where(x => x.a != null && (filter == null || x.m.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            .Where((_, i) => i % shares == share)
            .ToList();
        // what the services log goes beside the test build, never into a real log
        string log = Path.Combine(AppContext.BaseDirectory, shares > 1 ? $"scenarios-{share + 1}.log" : "scenarios.log");
        try { File.Delete(log); } catch { }
        App.Log.Init(log);
        int failed = 0;
        var sw = Stopwatch.StartNew();
        foreach (var (m, a) in all)
        {
            try { m.Invoke(null, null); Console.WriteLine($"  pass  {a.Name}"); }
            catch (TargetInvocationException e)
            {
                failed++;
                var inner = e.InnerException!;
                Console.WriteLine($"  FAIL  {a.Name}\n        {m.Name}: {inner.Message}");
                if (inner is not Exception { Source: "Isola.Tests" } || inner.GetType() != typeof(Exception))
                    Console.WriteLine("        " + (inner.StackTrace ?? "").Split('\n').FirstOrDefault()?.Trim());
            }
        }
        App.Log.Flush();
        if (failed > 0) Console.WriteLine("        services' log: " + log);
        Console.WriteLine($"\n{all.Count - failed}/{all.Count} passed in {sw.Elapsed.TotalSeconds:0.0}s");
        return failed;
    }

    static int TryDownloads(string root, string link)
    {
        Directory.CreateDirectory(root);
        var clock = new RealClock(); Ui.Clock = clock;
        App.Log.Init(Path.Combine(root, "try.log"));
        var tools = new Services.DownloadTools(Path.Combine(root, "download-tools"), clock);
        var t0 = Stopwatch.StartNew();
        bool ready = Pump(tools.CheckAsync(true));
        Console.WriteLine($"tools: {(ready ? "ready" : "NOT ready")} in {t0.Elapsed.TotalSeconds:0}s: {tools.Status}, {tools.Bytes / 1_000_000} MB");
        if (!ready) return 1;
        var cfg = new App.Config { DownloadTo = "folder", DownloadFolder = Path.Combine(root, "out") };
        var dl = new Services.Downloads(Path.Combine(root, "downloads.json"), tools) { Cfg = () => cfg };
        int fails = 0;
        Services.DownloadJob Go(Func<Services.DownloadJob> make)
        {
            var sw = Stopwatch.StartNew();
            var j = make();
            string lastStage = "";
            while (j.Active && sw.Elapsed.TotalMinutes < 10) { Ui.Drain(); if (j.Stage != lastStage) { Console.WriteLine($"   {sw.Elapsed.TotalSeconds,5:0.0}s {j.Stage} ({j.Progress:P0})"); lastStage = j.Stage; } Thread.Sleep(50); }
            Ui.Drain();
            string probe = j.State == "done" ? Probe(tools.PathOf("ffmpeg"), j.Output) : "";
            bool ok = j.State == "done" && File.Exists(j.Output) && new FileInfo(j.Output).Length > 1000 && probe.Contains("Duration");
            if (!ok) fails++;
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {j.Kind} {j.Format}: {j.State} in {sw.Elapsed.TotalSeconds:0.0}s {(j.State == "done" ? Path.GetFileName(j.Output) + $" {new FileInfo(j.Output).Length / 1024} KB  {probe}" : j.Error)}");
            return j;
        }
        var video = Go(() => dl.Download(link, false));
        Go(() => dl.Download(link, true));
        cfg.DownloadAudioFormat = "m4a";
        Go(() => dl.Download(link, true));
        if (video.State == "done")
            foreach (var f in Services.Downloads.FormatsFor(video.Output)) Go(() => dl.Convert(video.Output, f));
        // a cancel mid-way leaves nothing behind
        var c = dl.Convert(video.Output, "webm");
        for (int i = 0; i < 40 && c.State != "running"; i++) { Thread.Sleep(50); Ui.Drain(); }
        dl.Cancel(c);
        Thread.Sleep(1500); Ui.Drain();
        bool clean = !Directory.EnumerateFiles(dl.TempDir, "*", SearchOption.AllDirectories).Any();
        Console.WriteLine($"{(c.State == "cancelled" && clean ? "ok  " : "FAIL")} cancel: {c.State}, work folder {(clean ? "empty" : "NOT empty")}");
        if (!(c.State == "cancelled" && clean)) fails++;
        var bad = Go(() => dl.Download("https://example.com/not-a-video", false));
        if (bad.State == "failed") { fails--; Console.WriteLine($"     (that failure was expected: \"{bad.Error}\")"); }
        Console.WriteLine(fails == 0 ? "all good" : $"{fails} FAILED");
        return fails;
    }

    static T Pump<T>(Task<T> t) { while (!t.IsCompleted) { Ui.Drain(); Thread.Sleep(50); } Ui.Drain(); return t.Result; }

    static int TryConverts(string root, string toolsFrom)
    {
        Directory.CreateDirectory(root);
        string tdir = Path.Combine(root, "download-tools");
        Directory.CreateDirectory(tdir);
        foreach (var f in Directory.EnumerateFiles(toolsFrom)) File.Copy(f, Path.Combine(tdir, Path.GetFileName(f)), true);
        var clock = new App.RealClock(); Ui.Clock = clock;
        App.Log.Init(Path.Combine(root, "try.log"));
        var tools = new Services.DownloadTools(tdir, clock);
        if (!tools.Ready) { Console.WriteLine("tools not there: " + tdir); return 1; }
        string ffmpeg = tools.PathOf("ffmpeg"), src = Path.Combine(root, "in");
        Directory.CreateDirectory(src);
        void Make(string name, params string[] a)
        {
            var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var x in new[] { "-hide_banner", "-y" }.Concat(a).Append(Path.Combine(src, name))) psi.ArgumentList.Add(x);
            using var pr = Process.Start(psi)!; pr.StandardError.ReadToEnd(); pr.WaitForExit();
        }
        // the GIF's sides are odd on purpose: GIFs often have them, and H.264 refuses them
        Make("Sample clip.mov", "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=30:duration=4", "-f", "lavfi", "-i", "sine=frequency=440:duration=4", "-c:v", "libx264", "-crf", "8", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest");
        Make("Sample song.flac", "-f", "lavfi", "-i", "sine=frequency=330:duration=6", "-c:a", "flac");
        Make("Sample loop.gif", "-f", "lavfi", "-i", "testsrc=size=321x241:rate=15:duration=2");
        // detailed, like a photo (a flat test card is smaller as a PNG than any JPG, so Compress rightly refuses it)
        Make("Sample photo.png", "-f", "lavfi", "-i", "mandelbrot=size=3200x2000", "-frames:v", "1");
        var cfg = new App.Config { DownloadTo = "folder", DownloadFolder = Path.Combine(root, "out") };
        var dl = new Services.Downloads(Path.Combine(root, "downloads.json"), tools) { Cfg = () => cfg };
        int fails = 0;
        foreach (var file in Directory.EnumerateFiles(src).OrderBy(f => f))
            foreach (var o in Services.Convertible.Options(Services.Convertible.KindOf(file), Path.GetExtension(file)))
            {
                var sw = Stopwatch.StartNew();
                var j = dl.Convert(file, o.Id);
                while (j.Active && sw.Elapsed.TotalMinutes < 3) { Ui.Drain(); Thread.Sleep(30); }
                Ui.Drain();
                string probe = j.State == "done" ? Probe(ffmpeg, j.Output) : "";
                bool ok = j.State == "done" && File.Exists(j.Output) && new FileInfo(j.Output).Length > 100 && (o.Id == "zip" || probe.Contains("Stream"));
                if (!ok) fails++;
                string size = j.State == "done" ? $"{new FileInfo(file).Length / 1024} KB -> {new FileInfo(j.Output).Length / 1024} KB" : j.Error;
                Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {Path.GetFileName(file),-18} -> {o.Id,-5} {sw.Elapsed.TotalSeconds,4:0.0}s  {(j.State == "done" ? Path.GetFileName(j.Output) : "")}  {size}  {probe}");
            }
        Console.WriteLine(fails == 0 ? "all good" : $"{fails} FAILED");
        return fails;
    }

    static string Probe(string ffmpeg, string file)
    {
        var psi = new ProcessStartInfo(ffmpeg) { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("-hide_banner"); psi.ArgumentList.Add("-i"); psi.ArgumentList.Add(file);
        using var p = Process.Start(psi)!;
        string err = p.StandardError.ReadToEnd(); p.WaitForExit();
        var lines = err.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("Duration") || l.StartsWith("Stream")).Select(l => l.Length > 70 ? l[..70] : l);
        return string.Join(" | ", lines);
    }
}
