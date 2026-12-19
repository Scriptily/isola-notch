using Isola.Native;

namespace Isola.Services;

/// <summary>The README's pictures' battery: 78% and on battery, with about four hours left.</summary>
public sealed class ShowcasePower : IPowerSource
{
    public SYSTEM_POWER_STATUS Read() => new() { ACLineStatus = 0, BatteryFlag = 0, BatteryLifePercent = 78, BatteryLifeTime = 4 * 3600 + 12 * 60 };
}

/// <summary>
/// A made-up fast PC with a battery, busy in a believable way, the readings moving a little each second: what the System tab shows in
/// the README's pictures (ISOLA_SHOWCASE_PERF) and in the tests, so neither shows this computer's apps or hardware.
/// </summary>
public sealed class ShowcasePerf : IPerfSource
{
    public int Reads;
    public bool WantApps { get; set; }
    public bool AppsAsked;
    public double RamUse = 14.2, CFree = 212, CpuBase = 0.22;
    public double ChromeCpu = 0.21;
    const double G = 1024.0 * 1024 * 1024, M = 1024.0 * 1024;
    const double Ram = 31.7;   // what Windows has to use of 32 GB, as on any PC: part is kept for the hardware
    public PerfSample Read()
    {
        int k = Reads++;
        AppsAsked |= WantApps;
        double cpu = Math.Clamp(CpuBase + 0.1 * Math.Sin(k / 4.0) + 0.04 * Math.Sin(k * 1.7), 0, 1);
        var s = new PerfSample
        {
            Cpu = cpu, Gpu = 0.3 + 0.08 * Math.Sin(k / 6.0), Ram = RamUse / ShowcasePerf.Ram, Disk = 0.08 + 0.06 * Math.Abs(Math.Sin(k / 3.0)),
            Down = 1.4 * M + 0.6 * M * Math.Sin(k / 5.0), Up = 96 * 1024,
            Cores = Enumerable.Range(0, 28).Select(i => Math.Clamp(cpu + 0.25 * Math.Sin(i * 1.3 + k / 3.0), 0.02, 1)).ToArray(),
            CpuMhz = 5290, CpuTemp = 58, GpuTemp = 61,
            RamUsed = RamUse * G, RamTotal = Ram * G, Committed = 18.4 * G, CommitLimit = 36.6 * G, Cached = 6.1 * G,
            Gpus = { new GpuUse("0x0_0x1", "NVIDIA GeForce RTX 5080", 0.3 + 0.08 * Math.Sin(k / 6.0), 0.02, 4.6 * G, 15.9 * G, 61),
                     new GpuUse("0x0_0x2", "Intel(R) UHD Graphics 770", 0.04, 0, 0.1 * G, 0.1 * G, double.NaN) },
            Disks = { new DiskUse("0 C:", 0.08 + 0.06 * Math.Abs(Math.Sin(k / 3.0)), 3.2 * M, 1.1 * M), new DiskUse("1 D:", 0.01, 0, 12 * 1024) },
            Drives = { new DriveSpace("C:", CFree * G, 952 * G, true), new DriveSpace("D:", 40 * G, 476 * G, false) },
            Adapters = { new NetUse("Wi-Fi", 1.4 * M, 96 * 1024) },
            WifiBars = 4,
            Battery = new BatteryReading(78, false, false, 34, 4 * 3600 + 12 * 60, 0.93, 212),
            Uptime = TimeSpan.FromHours(53.4),
        };
        if (WantApps)
        {
            s.TopCpu = new() { new("Chrome", "chrome.exe", ChromeCpu, 3.1 * G, 12, 4100), new("Visual Studio Code", "Code.exe", 0.06, 1.2 * G, 9, 4200),
                               new("Spotify", "Spotify.exe", 0.021, 0.42 * G, 5, 4300), new("Windows Explorer", "explorer.exe", 0.018, 0.2 * G, 1, 4500),
                               new("OBS Studio", "obs64.exe", 0.015, 0.33 * G, 1, 4400) };
            s.TopMemory = s.TopCpu.OrderByDescending(a => a.Memory).ToList();
        }
        return s;
    }
    public void Dispose() { }
}
