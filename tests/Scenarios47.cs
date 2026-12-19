using System.Diagnostics;
using Isola.App;
using Isola.Services;

namespace Isola.Tests;

/// <summary>The performance sampler behind the System tab, the closed island's reading and the game strip.</summary>
public static partial class Scenarios
{
    sealed class CountingPerf : IPerfSource
    {
        public int Reads;
        public double Cpu = 0.5;
        public bool WantApps { get; set; }
        public PerfSample Read() { Reads++; return new PerfSample { Cpu = Cpu, Gpu = 0.2, Ram = 0.4, Disk = 0.1, Down = 1000, Up = 100 }; }
        public void Dispose() { }
    }

    [Scenario("the sampler runs as often as the most demanding user asks: every 5 s for a light reading, every second for the strip or the System tab, not at all with nobody asking; asking for more samples at once")]
    public static void PerfLevelsByDemand()
    {
        Ui.Reset(); var clock = new FakeClock(); Ui.Clock = clock;
        var src = new CountingPerf();
        var perf = new PerfService(src);
        Eq(PerfLevel.Off, perf.Level, "nobody asks");
        clock.Advance(10);
        Eq(0, src.Reads, "nothing sampled");

        perf.Want("slot", PerfLevel.Light);
        Eq(1, src.Reads, "a first sample at once");
        clock.Advance(20.3);   // each next sample is timed from when the last fired: a frame late at most
        Eq(5, src.Reads, $"then one every 5 s ({src.Reads})");

        perf.Want("tab", PerfLevel.Full);
        Eq(6, src.Reads, "the System tab opening samples at once");
        clock.Advance(10.3);
        Eq(16, src.Reads, $"then every second ({src.Reads})");

        perf.Want("tab", PerfLevel.Off);
        int at = src.Reads;
        clock.Advance(10.01);
        True(src.Reads - at is 2 or 3, $"back to every 5 s once it closes ({src.Reads - at} in 10 s)");

        perf.Start();   // the game strip
        Eq(PerfLevel.Full, perf.Level, "the strip asks for every second");
        perf.Stop(); perf.Want("slot", PerfLevel.Off);
        Eq(PerfLevel.Off, perf.Level, "nobody left");
        at = src.Reads; clock.Advance(30);
        Eq(at, src.Reads, "stopped");
        False(perf.Running, "no timer left");

        perf.WantApps = true;
        True(src.WantApps, "the System tab's app list is passed on to the counters");
    }

    [Scenario("the hour's history keeps each minute's average, a gap for a minute nothing sampled, and an hour at most; the minute keeps every sample")]
    public static void PerfHourHistory()
    {
        var h = new PerfHour();
        PerfSample S(double cpu) => new() { Cpu = cpu, Gpu = 0.1, Ram = 0.3, Disk = double.NaN, Down = 10, Up = 1 };
        double m0 = 600 * 60;   // a minute's start
        // a minute at 20%, then one with 40%, 60% x57 and 80%
        for (int k = 0; k < 60; k++) h.Add(m0 + k, S(0.2));
        h.Add(m0 + 60, S(0.4));
        for (int k = 1; k <= 57; k++) h.Add(m0 + 60 + k, S(0.6));
        h.Add(m0 + 118.5, S(0.8));
        Eq(1, h.Cpu.Count, "the minute in progress isn't in the list yet");
        h.Add(m0 + 120, S(0.2));
        Eq(2, h.Cpu.Count, "two finished minutes");
        True(Math.Abs(h.Cpu[0] - 0.2) < 1e-9, $"the first minute's average ({h.Cpu[0]:0.000})");
        True(Math.Abs((0.4 + 57 * 0.6 + 0.8) / 59 - h.Cpu[1]) < 1e-9, $"the second minute's average ({h.Cpu[1]:0.000})");
        True(double.IsNaN(h.Disk[0]), "a reading never taken stays unknown, not 0");
        // nothing sampled for three minutes: three gaps, not joined across
        h.Add(m0 + 6 * 60 + 5, S(0.5));
        True(h.Cpu.Count == 6 && h.Cpu.Skip(3).Take(3).All(double.IsNaN), "the minutes nothing sampled are gaps: " + string.Join(" ", h.Cpu.Select(v => v.ToString("0.00"))));
        // a day later: an hour at most
        for (int k = 0; k < 200; k++) h.Add(m0 + 24 * 3600 + k * 30, S(0.7));
        Eq(PerfHour.Minutes, h.Cpu.Count, "an hour at most");
        True(h.Cpu.Skip(PerfHour.Minutes - 90 / 1).All(v => !double.IsNaN(v)), "its recent minutes all sampled");

        // the service feeds it, and keeps the minute a sample at a time
        Ui.Reset(); var clock = new FakeClock(); Ui.Clock = clock;
        var perf = new PerfService(new CountingPerf());
        perf.Want("tab", PerfLevel.Full);
        clock.Advance(150);
        True(perf.Hour.Cpu.Count >= 2 && perf.Hour.Cpu.All(v => Math.Abs(v - 0.5) < 1e-9), "the service's minutes: " + string.Join(" ", perf.Hour.Cpu));
        Eq(60, perf.Cpu.Count, "the minute holds 60 samples");
        True(perf.Disk.Count == 60 && perf.Down.Count == 60 && perf.Up.Count == 60, "disk and network too");
    }

    [Scenario("the busiest apps: every process read in one call, grouped by program with their processes and memory added up; End ends one app's processes and never Isola or Windows' core")]
    public static void PerfBusiestApps()
    {
        // a program of our own to end: a copy of ping with a name nothing else has
        string exe = Path.Combine(Path.GetTempPath(), $"isola-endtest-{Guid.NewGuid():N}.exe"[..30] + ".exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe);
        var started = new List<Process>();
        try
        {
            for (int i = 0; i < 2; i++)
                started.Add(Process.Start(new ProcessStartInfo(exe, "-n 120 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!);
            var apps = new PerfExtras.Apps();
            var (c0, m0) = apps.Read(500);
            True(c0.Count == 0 && m0.Count == 0, "the first look only primes (shares need two)");
            Thread.Sleep(300);
            var (byCpu, byMemory) = apps.Read(500);
            True(byMemory.Count > 10, $"apps listed ({byMemory.Count})");
            True(byMemory.Zip(byMemory.Skip(1)).All(p => p.First.Memory >= p.Second.Memory), "by memory, most first");
            True(byCpu.Zip(byCpu.Skip(1)).All(p => p.First.Cpu >= p.Second.Cpu), "by processor, most first");
            True(byCpu.Sum(a => a.Cpu) <= 1.05, $"shares of the whole machine ({byCpu.Sum(a => a.Cpu):0.00})");
            var ours = byMemory.FirstOrDefault(a => a.Exe.Equals(Path.GetFileName(exe), StringComparison.OrdinalIgnoreCase));
            True(ours != null && ours.Processes == 2, $"our program's two processes are one app ({ours?.Processes})");
            True(ours.Name == "TCP/IP Ping Command", $"named by its description ({ours.Name})");
            True(byMemory.Any(a => a.Exe.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) && a.Processes > 5), "svchost's many processes grouped");

            // End
            False(PerfExtras.CanEnd("Isola.exe") || PerfExtras.CanEnd("svchost.exe") || PerfExtras.CanEnd("dwm.exe") || PerfExtras.CanEnd("csrss.exe"), "never Isola or Windows' core");
            Eq(0, PerfExtras.End("svchost.exe"), "refused");
            True(PerfExtras.CanEnd(Path.GetFileName(exe)), "an ordinary app can be ended");
            Eq(2, PerfExtras.End(Path.GetFileName(exe)), "both its processes ended");
            foreach (var p in started) True(p.WaitForExit(3000), "gone");
        }
        finally
        {
            foreach (var p in started) { try { if (!p.HasExited) p.Kill(); } catch { } p.Dispose(); }
            for (int i = 0; i < 20 && File.Exists(exe); i++) { try { File.Delete(exe); } catch { Thread.Sleep(100); } }
        }
    }

    [Scenario("the real counters on this PC: per core, clock, memory details, every graphics card by name, disks, drives, battery and uptime")]
    public static void PerfRealReadings()
    {
        using var perf = new RealPerf();
        perf.Read(); Thread.Sleep(600);
        var s = perf.Read();
        True(s.Cores.Length == Environment.ProcessorCount, $"a reading per logical processor ({s.Cores.Length} of {Environment.ProcessorCount})");
        True(s.CpuMhz is > 200 and < 9000, $"the clock ({s.CpuMhz:0} MHz)");
        True(s.RamTotal > 1e9 && s.RamUsed > 0 && s.RamUsed < s.RamTotal, "memory in use of installed");
        True(s.Committed > 0 && s.CommitLimit >= s.Committed, "committed under its limit");
        // Windows' software renderer, all a build machine without a graphics card has, has no memory of its own
        True(s.Gpus.Count > 0 && s.Gpus.All(g => g.Name.Length > 0 && (g.VramTotal > 0 || g.Name == "Microsoft Basic Render Driver")), "every graphics card named, with its memory: " + string.Join(", ", s.Gpus.Select(g => g.Name)));
        True(s.Disks.Count > 0 && s.Drives.Any(d => d.Windows && d.Total > d.Free), "disks and Windows' drive");
        True(s.Uptime > TimeSpan.Zero, "uptime");
        if (s.Battery is { } b) True(b.Percent is >= 0 and <= 100, $"battery {b.Percent}%");
    }
}

public static partial class Scenarios
{
    [Scenario("Fahrenheit: Home Assistant's weather in °C shows in °F, mph and inches (the setting did nothing for it), and switching the setting changes the reading on screen at once")]
    public static void WeatherFahrenheitFromHa()
    {
        var fake = new FakeHa();
        fake.Entity("weather.home", "sunny", "Home", "\"temperature\":20,\"temperature_unit\":\"°C\",\"wind_speed\":36,\"wind_speed_unit\":\"km/h\",\"precipitation_unit\":\"mm\",\"apparent_temperature\":-40");
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); listener.Start();
        try
        {
            Ui.Reset();
            var clock = new FakeClock(); Ui.Clock = clock;
            string url = $"http://127.0.0.1:{((System.Net.IPEndPoint)listener.LocalEndpoint).Port}";
            var cfg = new Config { Weather = true, WeatherSource = "homeassistant", HaBaseUrl = url, HaToken = "t", Fahrenheit = true };
            var ha = new HomeAssistant(clock, fake) { BaseUrl = () => url, Token = () => "t", Wanted = () => new List<string>() };
            var wx = new WeatherService(clock, ha) { Cfg = () => cfg };
            wx.RefreshAsync().Wait(); Ui.Drain();
            True(wx.Now != null, "a reading: " + wx.Status);
            Eq("°F", wx.Now.Unit, "in °F");
            True(Math.Abs(wx.Now.Temp - 68) < 1e-9 && Math.Abs(wx.Now.FeelsLike + 40) < 1e-9, $"20°C is 68°F, -40 is -40 ({wx.Now.Temp}, {wx.Now.FeelsLike})");
            True(wx.Now.WindUnit == "mph" && Math.Abs(wx.Now.Wind - 22.37) < 0.01, $"36 km/h is 22.4 mph ({wx.Now.Wind:0.00} {wx.Now.WindUnit})");
            Eq("in", wx.Now.PrecipUnit, "inches");

            int changed = 0; wx.Changed += () => changed++;
            cfg.Fahrenheit = false; wx.UnitsChanged(false);
            True(changed > 0 && wx.Now.Unit == "°C" && Math.Abs(wx.Now.Temp - 20) < 1e-9, $"back to °C at once ({wx.Now.Temp}{wx.Now.Unit})");
            True(wx.Now.WindUnit == "km/h" && Math.Abs(wx.Now.Wind - 36) < 1e-9, "and km/h");
        }
        finally { listener.Stop(); }

        // Open-Meteo already answers in the unit asked for: left as it is; an unknown unit is left alone too
        var w = new WeatherNow { Temp = 70, Unit = "°F", Wind = 10, WindUnit = "mph", PrecipUnit = "in" };
        WeatherService.ToUnits(w, true);
        True(w.Temp == 70 && w.Wind == 10, "already in °F and mph: unchanged");
        var odd = new WeatherNow { Temp = 300, Unit = "K" };
        WeatherService.ToUnits(odd, true);
        True(odd.Temp == 300 && odd.Unit == "K", "a unit it doesn't know stays as it came");
        var ms = new WeatherNow { Temp = 10, Unit = "°C", Wind = 10, WindUnit = "m/s" };
        WeatherService.ToUnits(ms, false);
        True(Math.Abs(ms.Wind - 36) < 1e-9 && ms.WindUnit == "km/h", "m/s is shown as km/h");
    }
}
