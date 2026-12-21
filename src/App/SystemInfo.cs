using System.Runtime.InteropServices;
using System.Text;
using Isola.Native;
using Isola.Shell;
using Microsoft.Win32;
using Vortice.DXGI;

namespace Isola.App;

/// <summary>
/// The computer, for feedback with the log attached: Windows, the maker and model, the processor, graphics, memory,
/// drives, the screens (resolution, refresh rate, scaling, HDR) and power. What a problem often turns on, and what
/// a person can't be expected to look up. Nothing in it says who they are: no names, no account, no folders.
/// </summary>
public static partial class SystemInfo
{
    public static string Describe(IReadOnlyList<DisplayPath> paths, IReadOnlyList<Shell.Monitor> monitors)
    {
        var sb = new StringBuilder();
        sb.AppendLine("---- this computer ----");
        void Line(string label, Func<string> value)
        {
            string v;
            try { v = value(); } catch (Exception ex) { v = "unknown (" + ex.GetType().Name + ")"; }
            if (!string.IsNullOrWhiteSpace(v)) sb.AppendLine($"{label,-10} {v}");
        }
        Line("Windows", Windows);
        Line("Device", Device);
        Line("Processor", Processor);
        Line("Memory", Memory);
        foreach (var g in Graphics()) Line("Graphics", () => g);
        foreach (var d in Drives()) Line("Drive", () => d);
        foreach (var s in Screens(paths, monitors)) Line("Screen", () => s);
        Line("Power", Power);
        sb.AppendLine("------------------------");
        return sb.ToString();
    }

    static string Reg(string key, string name) => Registry.LocalMachine.OpenSubKey(key)?.GetValue(name)?.ToString()?.Trim() ?? "";

    internal static string Windows()
    {
        const string k = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        string build = Reg(k, "CurrentBuild"), ubr = Reg(k, "UBR"), product = Reg(k, "ProductName"), shown = Reg(k, "DisplayVersion");
        // Windows 11 still calls itself "Windows 10" here: its builds start at 22000
        if (int.TryParse(build, out int b) && b >= 22000) product = product.Replace("Windows 10", "Windows 11");
        return $"{product} {shown} (build {build}{(ubr.Length > 0 ? "." + ubr : "")}), {(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")}";
    }

    /// <summary>"Windows 11 Home 25H2, build 26300": for people (the setup wizard), not the log's full line.</summary>
    internal static string WindowsShort()
    {
        const string k = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        try { return ShortName(Reg(k, "ProductName"), Reg(k, "DisplayVersion"), Reg(k, "CurrentBuild")) ?? Environment.OSVersion.VersionString; }
        catch { return Environment.OSVersion.VersionString; }
    }

    internal static string ShortName(string product, string shown, string build)
    {
        if (string.IsNullOrWhiteSpace(product)) return null;
        // Windows 11 still calls itself "Windows 10" here: its builds start at 22000
        if (int.TryParse(build, out int b) && b >= 22000) product = product.Replace("Windows 10", "Windows 11");
        return product + (shown.Length > 0 ? " " + shown : "") + (build.Length > 0 ? ", build " + build : "");
    }

    internal static string Device()
    {
        const string k = @"HARDWARE\DESCRIPTION\System\BIOS";
        string maker = Reg(k, "SystemManufacturer"), model = Reg(k, "SystemProductName");
        return (maker + " " + model).Trim();
    }

    internal static string Processor()
    {
        string name = Reg(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString");
        int cores = PhysicalCores();
        return $"{name}, {(cores > 0 ? cores + " cores, " : "")}{Environment.ProcessorCount} threads";
    }

    static int PhysicalCores()
    {
        uint len = 0;
        GetLogicalProcessorInformationEx(0 /* RelationProcessorCore */, 0, ref len);
        if (len == 0) return 0;
        var buf = Marshal.AllocHGlobal((int)len);
        try
        {
            if (!GetLogicalProcessorInformationEx(0, buf, ref len)) return 0;
            int n = 0;
            for (uint off = 0; off < len;)
            {
                uint size = (uint)Marshal.ReadInt32(buf, (int)off + 4);   // Relationship (4 bytes), then Size
                if (size == 0) break;
                n++; off += size;
            }
            return n;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    internal static string Memory()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref m)) return "";
        return $"{Gb(m.ullTotalPhys)} ({Gb(m.ullAvailPhys)} free, {m.dwMemoryLoad}% in use)";
    }

    static string Gb(ulong bytes) => bytes >= 1UL << 40 ? $"{bytes / (double)(1UL << 40):0.#} TB" : $"{bytes / (double)(1UL << 30):0.#} GB";

    internal static IEnumerable<string> Graphics()
    {
        var list = new List<string>();
        using var f = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        for (uint i = 0; f.EnumAdapters1(i, out IDXGIAdapter1 a).Success; i++)
        {
            using (a)
            {
                var d = a.Description1;
                if ((d.Flags & AdapterFlags.Software) != 0) continue;
                int screens = 0;
                for (uint j = 0; a.EnumOutputs(j, out IDXGIOutput o).Success; j++) { o.Dispose(); screens++; }
                list.Add($"{d.Description}, {Gb((ulong)d.DedicatedVideoMemory)} dedicated{(screens > 0 ? $", drives {screens} screen(s)" : "")}");
            }
        }
        return list;
    }

    internal static IEnumerable<string> Drives() =>
        DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => $"{d.Name.TrimEnd('\\')} {Gb((ulong)d.TotalSize)}, {Gb((ulong)d.AvailableFreeSpace)} free ({d.DriveFormat})"
                         + (string.Equals(d.Name, Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase) ? ", Windows" : ""));

    /// <summary>Each screen: its name and connection, resolution and refresh rate, scaling, which is primary, HDR.</summary>
    internal static IEnumerable<string> Screens(IReadOnlyList<DisplayPath> paths, IReadOnlyList<Shell.Monitor> monitors)
    {
        var hdr = HdrByScreen();
        foreach (var p in paths ?? Array.Empty<DisplayPath>())
        {
            var m = monitors?.FirstOrDefault(x => string.Equals(x.GdiName, p.GdiName, StringComparison.OrdinalIgnoreCase));
            var s = new StringBuilder(DisplayWatcher.Describe(p));
            if (m != null)
            {
                s.Append($", scaled {m.Dpi * 100 / 96}%");
                if (m.Primary) s.Append(", primary");
            }
            if (hdr.TryGetValue(p.GdiName ?? "", out var h)) s.Append(", " + h);
            yield return s.ToString();
        }
    }

    /// <summary>HDR on or off and the bit depth, per screen (\\.\DISPLAYn), from DXGI's outputs.</summary>
    static Dictionary<string, string> HdrByScreen()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var f = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            for (uint i = 0; f.EnumAdapters1(i, out IDXGIAdapter1 a).Success; i++)
                using (a)
                    for (uint j = 0; a.EnumOutputs(j, out IDXGIOutput o).Success; j++)
                        using (o)
                        {
                            using var o6 = o.QueryInterfaceOrNull<IDXGIOutput6>();
                            if (o6 == null) continue;
                            var d = o6.Description1;
                            bool on = d.ColorSpace == ColorSpaceType.RgbFullG2084NoneP2020;
                            map[d.DeviceName] = $"HDR {(on ? "on" : "off")}, {d.BitsPerColor}-bit";
                        }
        }
        catch { }
        return map;
    }

    internal static string Power()
    {
        if (!Win32.GetSystemPowerStatus(out var s)) return "";
        bool battery = s.BatteryFlag != 128 && s.BatteryFlag != 255;   // 128: no battery; 255: unknown
        string line = s.ACLineStatus == 1 ? "plugged in" : s.ACLineStatus == 0 ? "on battery" : "power unknown";
        if (battery && s.BatteryLifePercent <= 100) line += $", battery {s.BatteryLifePercent}%";
        if (s.SystemStatusFlag == 1) line += ", battery saver on";
        return line;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }

    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetLogicalProcessorInformationEx(int relationship, nint buffer, ref uint length);
}
