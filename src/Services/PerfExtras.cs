using System.Diagnostics;
using System.Runtime.InteropServices;
using Isola.App;

namespace Isola.Services;

/// <summary>One graphics card: its use (the 3D engine and the video decoder, 0..1), its own memory (bytes) and temperature (°C).</summary>
public sealed record GpuUse(string Luid, string Name, double Use, double Decode, double VramUsed, double VramTotal, double Temp);

/// <summary>One physical disk ("0 C: D:"): how busy it is (0..1) and how fast it reads and writes (bytes a second).</summary>
public sealed record DiskUse(string Letters, double Busy, double Read, double Write);

/// <summary>One drive letter's space, bytes.</summary>
public sealed record DriveSpace(string Letter, double Free, double Total, bool Windows);

/// <summary>One network adapter's traffic, bytes a second.</summary>
public sealed record NetUse(string Name, double Down, double Up);

/// <summary>
/// The battery: charge (0..100), whether it's charging and plugged in, how fast it charges or drains (watts, positive
/// charging), the time left on battery (seconds, NaN unknown), and its wear: how much of what it held new it still
/// holds when full (0..1, NaN unknown) and its charge cycles (-1 unknown).
/// </summary>
public sealed record BatteryReading(double Percent, bool Charging, bool OnAc, double RateW, double SecondsLeft, double Health, int Cycles);

/// <summary>An app's share of the processor (0..1 of the whole machine) and its own memory (private working set, bytes), its processes added up.</summary>
public sealed record AppUse(string Name, string Exe, double Cpu, double Memory, int Processes, uint Pid);

/// <summary>
/// The readings that change slowly or cost more to take, for the System tab: the battery's wear, the drives' space,
/// the Wi-Fi signal, the graphics cards' names and memory, and which apps are busiest. None of it needs an
/// administrator or a driver.
/// </summary>
public static unsafe partial class PerfExtras
{
    // ---- graphics cards: names and their own memory, from DXGI (read once) ----------------

    /// <summary>Each graphics card by its LUID as the counters write it ("0x00000000_0x0000D1B5"): its name and dedicated memory.</summary>
    public static Dictionary<string, (string name, double vram)> Adapters()
    {
        var map = new Dictionary<string, (string, double)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var f = Vortice.DXGI.DXGI.CreateDXGIFactory1<Vortice.DXGI.IDXGIFactory1>();
            for (uint i = 0; f.EnumAdapters1(i, out Vortice.DXGI.IDXGIAdapter1 a).Success; i++)
                using (a)
                {
                    var d = a.Description1;
                    if ((d.Flags & Vortice.DXGI.AdapterFlags.Software) != 0) continue;
                    map[LuidKey(d.Luid.HighPart, d.Luid.LowPart)] = (d.Description.Trim(), (double)(ulong)d.DedicatedVideoMemory);
                }
        }
        catch (Exception ex) { Log.D("perf", "couldn't list the graphics cards: " + ex.Message); }
        return map;
    }

    internal static string LuidKey(int high, uint low) => $"0x{(uint)high:X8}_0x{low:X8}";

    // ---- drives ----------------------------------------------------------------------------

    /// <summary>Each fixed drive's free and total space, Windows' own first.</summary>
    public static List<DriveSpace> Drives()
    {
        var list = new List<DriveSpace>();
        string win = Path.GetPathRoot(Environment.SystemDirectory) ?? "";
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    list.Add(new DriveSpace(d.Name.TrimEnd('\\'), d.AvailableFreeSpace, d.TotalSize, string.Equals(d.Name, win, StringComparison.OrdinalIgnoreCase)));
                }
                catch { }
            }
        }
        catch (Exception ex) { Log.D("perf", "couldn't read the drives: " + ex.Message); }
        return list.OrderByDescending(d => d.Windows).ThenBy(d => d.Letter).ToList();
    }

    // ---- Wi-Fi -----------------------------------------------------------------------------

    /// <summary>The Wi-Fi signal in bars (0..4) when the internet goes over Wi-Fi; -1 otherwise. Windows' own bars, no location permission needed.</summary>
    public static int WifiBars()
    {
        try
        {
            var p = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
            if (p == null || !p.IsWlanConnectionProfile) return -1;
            return p.GetSignalBars() is byte b ? IconBars(b) : -1;
        }
        catch { return -1; }
    }

    /// <summary>
    /// The bars Windows' own icon shows. Windows reports 0 to 5 but draws four: a signal it reports as 4 (a strong one, at
    /// 86%) fills its icon, and "4 of 5 bars" beside a full icon read as a weaker connection than there is.
    /// </summary>
    internal static int IconBars(int reported) => Math.Clamp(reported, 0, 4);

    // ---- the battery -----------------------------------------------------------------------

    /// <summary>The battery now (null without one): charge and power from Windows, wear from the battery itself (see <see cref="Wear"/>).</summary>
    public static BatteryReading Battery((double health, int cycles) wear)
    {
        if (!GetSystemPowerStatus(out var ps) || (ps.BatteryFlag & 128) != 0 || ps.BatteryFlag == 255 && ps.BatteryLifePercent == 255) return null;
        double pct = ps.BatteryLifePercent <= 100 ? ps.BatteryLifePercent : double.NaN;
        bool ac = ps.ACLineStatus == 1, charging = (ps.BatteryFlag & 8) != 0;
        double rate = double.NaN, left = ps.BatteryLifeTime != uint.MaxValue && !ac ? ps.BatteryLifeTime : double.NaN;
        var st = new SYSTEM_BATTERY_STATE();
        if (CallNtPowerInformation(5 /*SystemBatteryState*/, 0, 0, (nint)(&st), (uint)sizeof(SYSTEM_BATTERY_STATE)) == 0 && st.BatteryPresent != 0)
        {
            // milliwatts, negative while it drains; "unknown" is 0x80000000
            if (st.Rate != int.MinValue) rate = st.Rate / 1000.0;
            if (st.Charging != 0) charging = true;
            if (double.IsNaN(left) && st.Discharging != 0 && st.EstimatedTime is > 0 and < 0xFFFFFFFF) left = st.EstimatedTime;
        }
        return new BatteryReading(pct, charging, ac, rate, left, wear.health, wear.cycles);
    }

    /// <summary>
    /// The battery's wear: what it holds when full against what it held new (0..1), and its charge cycles, read from the
    /// battery's own driver (the numbers powercfg's battery report shows). NaN and -1 when it won't say.
    /// </summary>
    public static (double health, int cycles) Wear()
    {
        var guid = new Guid("72631e54-78a4-11d0-bcf7-00aa00b7b32a");   // GUID_DEVCLASS_BATTERY
        nint set = SetupDiGetClassDevsW(ref guid, 0, 0, 0x2 | 0x10 /*DIGCF_PRESENT | DIGCF_DEVICEINTERFACE*/);
        if (set == -1) return (double.NaN, -1);
        try
        {
            var di = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)sizeof(SP_DEVICE_INTERFACE_DATA) };
            if (!SetupDiEnumDeviceInterfaces(set, 0, ref guid, 0, ref di)) return (double.NaN, -1);
            SetupDiGetDeviceInterfaceDetailW(set, ref di, 0, 0, out uint need, 0);
            if (need == 0) return (double.NaN, -1);
            nint detail = Marshal.AllocHGlobal((int)need);
            try
            {
                Marshal.WriteInt32(detail, 8);   // SP_DEVICE_INTERFACE_DETAIL_DATA_W.cbSize on 64-bit
                if (!SetupDiGetDeviceInterfaceDetailW(set, ref di, detail, need, out _, 0)) return (double.NaN, -1);
                string path = Marshal.PtrToStringUni(detail + 4) ?? "";
                using var h = CreateFileW(path, 0x80000000 | 0x40000000, 1 | 2, 0, 3, 0x80, 0);
                if (h.IsInvalid) return (double.NaN, -1);
                uint wait = 0, tag = 0;
                if (!DeviceIoControl(h, 0x294040 /*IOCTL_BATTERY_QUERY_TAG*/, (nint)(&wait), 4, (nint)(&tag), 4, out _, 0) || tag == 0) return (double.NaN, -1);
                var q = new BATTERY_QUERY_INFORMATION { BatteryTag = tag, InformationLevel = 0 /*BatteryInformation*/ };
                var info = new BATTERY_INFORMATION();
                if (!DeviceIoControl(h, 0x294044 /*IOCTL_BATTERY_QUERY_INFORMATION*/, (nint)(&q), (uint)sizeof(BATTERY_QUERY_INFORMATION), (nint)(&info), (uint)sizeof(BATTERY_INFORMATION), out _, 0)) return (double.NaN, -1);
                double health = info.DesignedCapacity > 0 && info.FullChargedCapacity > 0 && info.FullChargedCapacity != uint.MaxValue
                    ? Math.Clamp(info.FullChargedCapacity / (double)info.DesignedCapacity, 0, 1.2) : double.NaN;
                return (health, info.CycleCount > 0 && info.CycleCount < 100000 ? (int)info.CycleCount : -1);
            }
            finally { Marshal.FreeHGlobal(detail); }
        }
        catch (Exception ex) { Log.D("perf", "couldn't read the battery's wear: " + ex.Message); return (double.NaN, -1); }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    // ---- the busiest apps ------------------------------------------------------------------

    /// <summary>
    /// Every process's processor time and own memory in one call (what Task Manager reads), turned into each app's
    /// share since the last look, its processes added up by program. Only read while the System tab shows them.
    /// </summary>
    public sealed class Apps
    {
        readonly Dictionary<uint, (long cpu, string name)> last = new();
        long lastAt;
        static readonly Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The <paramref name="count"/> busiest apps, by processor or by memory; empty on the first look (shares need two).</summary>
        public (List<AppUse> byCpu, List<AppUse> byMemory) Read(int count)
        {
            var procs = Snapshot();
            long now = Stopwatch.GetTimestamp();
            double elapsed100ns = lastAt == 0 ? 0 : (now - lastAt) * 1e7 / Stopwatch.Frequency;
            var groups = new Dictionary<string, (double cpu, double mem, int n, uint pid, long top)>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in procs)
            {
                if (p.pid == 0) continue;   // the idle process
                long d = last.TryGetValue(p.pid, out var was) && was.name == p.name ? Math.Max(0, p.cpu - was.cpu) : 0;
                var g = groups.GetValueOrDefault(p.name);
                // the group is named after its busiest process (the one whose path names it)
                bool lead = g.n == 0 || p.mem > g.top;
                groups[p.name] = (g.cpu + d, g.mem + p.mem, g.n + 1, lead ? p.pid : g.pid, lead ? (long)p.mem : g.top);
            }
            last.Clear();
            foreach (var p in procs) last[p.pid] = (p.cpu, p.name);
            bool first = lastAt == 0;
            lastAt = now;
            if (first) return (new(), new());
            double share = elapsed100ns * Environment.ProcessorCount;
            // named only once they make a list: looking up every program's description cost a third of a second
            var all = groups.Select(g => new AppUse(g.Key, g.Key, share > 0 ? Math.Clamp(g.Value.cpu / share, 0, 1) : 0, g.Value.mem, g.Value.n, g.Value.pid)).ToList();
            List<AppUse> Named(IEnumerable<AppUse> l) => l.Take(count).Select(a => a with { Name = Friendly(a.Exe, a.Pid) }).ToList();
            return (Named(all.OrderByDescending(a => a.Cpu)), Named(all.OrderByDescending(a => a.Memory)));
        }

        /// <summary>"chrome.exe" is "Google Chrome": the program's own description, once per program.</summary>
        static string Friendly(string exe, uint pid)
        {
            lock (names) if (names.TryGetValue(exe, out var n)) return n;
            string name = Path.GetFileNameWithoutExtension(exe);
            if (exe is "System" or "Registry" or "Memory Compression" or "Secure System") name = exe;
            else
            {
                try
                {
                    string path = Isola.Native.Win32.ProcessPath(pid);
                    if (path != null && FileVersionInfo.GetVersionInfo(path).FileDescription is { Length: > 0 } d) name = d.Trim();
                }
                catch { }
            }
            // a process we can't open (another user's, or protected) keeps its file name: asked again next time
            lock (names) if (name != Path.GetFileNameWithoutExtension(exe) || exe.Length == 0) names[exe] = name;
            return name;
        }

        static List<(uint pid, string name, long cpu, double mem)> Snapshot()
        {
            var list = new List<(uint, string, long, double)>();
            int size = 1 << 20;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                nint buf = Marshal.AllocHGlobal(size);
                try
                {
                    uint st = NtQuerySystemInformation(5 /*SystemProcessInformation*/, buf, (uint)size, out uint need);
                    if (st == 0xC0000004 /*STATUS_INFO_LENGTH_MISMATCH*/) { size = (int)Math.Max(need + 65536, (uint)size * 2); continue; }
                    if (st != 0) return list;
                    for (nint p = buf; ;)
                    {
                        // SYSTEM_PROCESS_INFORMATION, 64-bit: WorkingSetPrivateSize at 8, UserTime 40, KernelTime 48,
                        // ImageName 56 (length, then the buffer at 64), UniqueProcessId 80
                        long priv = *(long*)(p + 8), user = *(long*)(p + 40), kernel = *(long*)(p + 48);
                        ushort len = *(ushort*)(p + 56);
                        nint text = *(nint*)(p + 64);
                        uint pid = (uint)*(nint*)(p + 80);
                        string name = len > 0 && text != 0 ? new string((char*)text, 0, len / 2) : pid == 0 ? "Idle" : "System";
                        list.Add((pid, name, user + kernel, priv));
                        uint next = *(uint*)p;
                        if (next == 0) break;
                        p += (nint)next;
                    }
                    return list;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            return list;
        }
    }

    /// <summary>
    /// Ends every process of an app (by its program file), the way Task Manager's End task does. Only processes this
    /// user may end (no administrator): a protected or another user's process is skipped. Never Isola itself or the
    /// parts of Windows it can't run without. Returns how many ended.
    /// </summary>
    public static int End(string exe)
    {
        if (string.IsNullOrEmpty(exe) || !CanEnd(exe)) return 0;
        int ended = 0;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
        {
            using (p)
            {
                try { if (p.Id == Environment.ProcessId) continue; p.Kill(); ended++; }
                catch (Exception ex) { Log.D("perf", $"couldn't end {exe} ({p.Id}): {ex.Message}"); }
            }
        }
        Log.I("perf", $"ended {exe}: {ended} process(es)");
        return ended;
    }

    /// <summary>Whether an app may be offered an End button: not Isola, not Windows' own core.</summary>
    public static bool CanEnd(string exe) => !NeverEnd.Contains(exe ?? "");

    internal static readonly HashSet<string> NeverEnd = new(StringComparer.OrdinalIgnoreCase)
    {
        "Isola.exe", "explorer.exe", "Idle", "System", "Registry", "Memory Compression", "Secure System", "smss.exe", "csrss.exe", "wininit.exe",
        "winlogon.exe", "services.exe", "lsass.exe", "svchost.exe", "dwm.exe", "fontdrvhost.exe", "LsaIso.exe", "MsMpEng.exe",
        "sihost.exe", "ctfmon.exe", "audiodg.exe", "spoolsv.exe", "WUDFHost.exe", "conhost.exe",
    };

    // ---- native ----------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)] struct SYSTEM_POWER_STATUS { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public uint BatteryLifeTime, BatteryFullLifeTime; }
    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_BATTERY_STATE
    {
        public byte AcOnLine, BatteryPresent, Charging, Discharging, Spare1, Spare2, Spare3, Tag;
        public uint MaxCapacity, RemainingCapacity; public int Rate; public uint EstimatedTime, DefaultAlert1, DefaultAlert2;
    }
    [StructLayout(LayoutKind.Sequential)] struct SP_DEVICE_INTERFACE_DATA { public uint cbSize; public Guid InterfaceClassGuid; public uint Flags; public nint Reserved; }
    [StructLayout(LayoutKind.Sequential)] struct BATTERY_QUERY_INFORMATION { public uint BatteryTag; public int InformationLevel; public int AtRate; }
    [StructLayout(LayoutKind.Sequential)]
    struct BATTERY_INFORMATION
    {
        public uint Capabilities; public byte Technology, R1, R2, R3; public uint Chemistry;
        public uint DesignedCapacity, FullChargedCapacity, DefaultAlert1, DefaultAlert2, CriticalBias, CycleCount;
    }

    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);
    [LibraryImport("powrprof.dll")] private static partial uint CallNtPowerInformation(int level, nint input, uint inputLength, nint output, uint outputLength);
    [LibraryImport("ntdll.dll")] private static partial uint NtQuerySystemInformation(int cls, nint buffer, uint length, out uint returned);
    [LibraryImport("setupapi.dll")] private static partial nint SetupDiGetClassDevsW(ref Guid cls, nint enumerator, nint parent, uint flags);
    [LibraryImport("setupapi.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetupDiEnumDeviceInterfaces(nint set, nint devInfo, ref Guid cls, uint index, ref SP_DEVICE_INTERFACE_DATA data);
    [LibraryImport("setupapi.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetupDiGetDeviceInterfaceDetailW(nint set, ref SP_DEVICE_INTERFACE_DATA data, nint detail, uint size, out uint required, nint devInfo);
    [LibraryImport("setupapi.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetupDiDestroyDeviceInfoList(nint set);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, nint input, uint inputSize, nint output, uint outputSize, out uint returned, nint overlapped);
}
