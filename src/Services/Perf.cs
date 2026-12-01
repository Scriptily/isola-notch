using System.Runtime.InteropServices;
using Isola.App;

namespace Isola.Services;

/// <summary>One look at how hard the computer is working.</summary>
public sealed class PerfSample
{
    /// <summary>Use, 0..1 (NaN when unknown).</summary>
    public double Cpu = double.NaN, Gpu = double.NaN, Ram = double.NaN;
    /// <summary>The busiest graphics card's temperature, °C (NaN when the driver doesn't say).</summary>
    public double GpuTemp = double.NaN;
    /// <summary>Bytes a second, all network adapters together.</summary>
    public double Down = double.NaN, Up = double.NaN;
    /// <summary>Frames a second of the game in front (NaN when not counted).</summary>
    public double Fps = double.NaN;
    /// <summary>Each process's use of the graphics cards' 3D engines, 0..1 (how a game is told from a video).</summary>
    public Dictionary<uint, double> GpuByPid = new();
}

/// <summary>Where samples come from: Windows' performance counters for real, made up in tests.</summary>
public interface IPerfSource : IDisposable
{
    PerfSample Read();
}

/// <summary>
/// How hard the computer is working, for the game strip and its graph: CPU, graphics card (its use and
/// temperature), memory, network, and the game's frames a second when they can be counted. It samples once a
/// second only while something shows it or a fullscreen app is being looked at, and keeps the last minute for
/// the graph.
/// </summary>
public sealed class PerfService
{
    public const int HistoryLength = 60;
    readonly IPerfSource source;
    readonly bool background;
    long timer; bool reading;
    /// <summary>The newest sample (null before the first).</summary>
    public PerfSample Now { get; private set; }
    /// <summary>The last minute, oldest first: CPU, GPU, RAM (0..1) and FPS.</summary>
    public readonly List<double> Cpu = new(), Gpu = new(), Ram = new(), Fps = new();
    /// <summary>Frames a second for the game in front, from <see cref="FrameCounter"/> (null: not counted).</summary>
    public Func<double> FramesNow;
    public event Action Sampled;
    public bool Running => timer != 0;

    public PerfService(IPerfSource source, bool background = false) { this.source = source; this.background = background; }

    public void Start() { if (timer == 0) Poll(); }
    public void Stop() { Ui.Cancel(ref timer); }

    internal void Poll()
    {
        timer = Ui.After(1.0, Poll);
        if (!background) { Apply(Read()); return; }
        if (reading) return;
        reading = true;
        Task.Run(() => { var s = Read(); Ui.Post(() => { reading = false; if (timer != 0) Apply(s); }); });
    }

    PerfSample Read()
    {
        try { return source.Read(); } catch (Exception ex) { Log.D("perf", "couldn't read the counters: " + ex.Message); return null; }
    }

    internal void Apply(PerfSample s)
    {
        if (s == null) return;
        if (FramesNow != null) { try { s.Fps = FramesNow(); } catch { } }
        Now = s;
        Push(Cpu, s.Cpu); Push(Gpu, s.Gpu); Push(Ram, s.Ram); Push(Fps, s.Fps);
        Sampled?.Invoke();
    }

    static void Push(List<double> l, double v) { l.Add(v); if (l.Count > HistoryLength) l.RemoveAt(0); }
}

/// <summary>
/// Tells a game from everything else that runs fullscreen (a video, a slideshow, a remote desktop): a program in
/// a game library's folder (Steam, Epic, Xbox, Riot, Battle.net, GOG, EA, Ubisoft), or one that keeps the
/// graphics card's 3D engine busy for a few seconds. Browsers and video players never count, however busy.
/// </summary>
public sealed class GameDetector
{
    /// <summary>A program's 3D use counts from this much, once it has lasted <see cref="Hold"/> seconds.</summary>
    public const double GpuFloor = 0.08, Hold = 3;
    uint pid; double busySince = double.NaN;
    /// <summary>The game in front (its process), or 0.</summary>
    public uint Game { get; private set; }
    public string GameName { get; private set; } = "";

    static readonly string[] Libraries =
    {
        @"\steamapps\common\", @"\epic games\", @"\xboxgames\", @"\riot games\", @"\battle.net\", @"\blizzard\",
        @"\gog galaxy\games\", @"\gog games\", @"\ea games\", @"\ubisoft game launcher\games\", @"\rockstar games\",
        @"\windowsapps\microsoft.minecraft", @"\minecraft launcher\", @"\itch\apps\", @"\games\",
    };

    static readonly HashSet<string> NeverGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "zen", "iexplore",
        "vlc", "mpc-hc64", "mpc-hc", "mpc-be64", "mpv", "potplayermini64", "potplayer", "wmplayer", "video.ui",
        "microsoft.media.player", "netflix", "spotify", "kodi", "plex", "stremio", "powerpnt", "acrord32", "acrobat",
        "mstsc", "msrdc", "vmconnect", "vmware", "virtualbox", "explorer", "applicationframehost", "isola",
        "obs64", "photos", "microsoft.photos", "dwm", "plex htpc", "plexamp", "wwahost", "jellyfin media player",
        "jellyfinmediaplayer", "emby theater", "disney+", "primevideo", "hulu", "crunchyroll", "twitch", "youtube",
    };

    /// <summary>A fullscreen window in front is being watched (its 3D use decides whether it's a game).</summary>
    public bool Watching { get; private set; }

    /// <summary>
    /// One look at the window in front: its process and program (0 and null for none or one of Isola's), whether it's
    /// fullscreen, and each process's 3D use. A game in a library's folder counts at once, fullscreen or windowed;
    /// anything else only fullscreen, once its 3D use has held (a windowed 3D app, Blender say, isn't a game).
    /// </summary>
    /// <returns>whether the game changed</returns>
    public bool Look(uint fgPid, string exePath, bool fullscreen, IReadOnlyDictionary<uint, double> gpuByPid, double now)
    {
        uint was = Game;
        Watching = false;
        if (fgPid == 0) { Reset(); return was != 0; }
        if (fgPid != pid) { pid = fgPid; busySince = double.NaN; Game = 0; GameName = ""; }
        if (Game != 0) return false;
        string path = (exePath ?? "").ToLowerInvariant();
        string exe = Path.GetFileNameWithoutExtension(path);
        if (exe.Length == 0 || NeverGames.Contains(exe)) return was != 0;
        bool library = Libraries.Any(l => path.Contains(l));
        Watching = fullscreen && !library;
        double gpu = gpuByPid != null && gpuByPid.TryGetValue(fgPid, out var g) ? g : 0;
        if (fullscreen && gpu >= GpuFloor) { if (double.IsNaN(busySince)) busySince = now; }
        else busySince = double.NaN;
        if (library || (!double.IsNaN(busySince) && now - busySince >= Hold))
        {
            Game = fgPid; Watching = false;
            GameName = PrivacyWatch.NameOf(exePath.Replace('\\', '#'), true);
            Log.I("perf", $"a game in front: {GameName}" + (library ? " (in a game library)" : $" (the GPU {gpu * 100:0}% busy)"));
        }
        return Game != was;
    }

    public void Reset() { pid = 0; busySince = double.NaN; Game = 0; GameName = ""; }
}

/// <summary>
/// The real counters: Windows' performance counters (no administrator needed) for the CPU, each process's use of
/// each graphics card and the network, the memory from Windows directly, and the graphics card's temperature from
/// its driver (the number Task Manager shows; not every driver gives one). The CPU's temperature isn't readable
/// without a driver of its own, so it isn't shown.
/// </summary>
public sealed unsafe partial class RealPerf : IPerfSource
{
    nint query, cpu, gpu, down, up;
    bool primed;

    public RealPerf()
    {
        if (PdhOpenQueryW(null, 0, out query) != 0) { query = 0; return; }
        PdhAddEnglishCounterW(query, @"\Processor Information(_Total)\% Processor Utility", 0, out cpu);
        PdhAddEnglishCounterW(query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", 0, out gpu);
        PdhAddEnglishCounterW(query, @"\Network Interface(*)\Bytes Received/sec", 0, out down);
        PdhAddEnglishCounterW(query, @"\Network Interface(*)\Bytes Sent/sec", 0, out up);
    }

    public PerfSample Read()
    {
        var s = new PerfSample();
        var ms = new MEMORYSTATUSEX { dwLength = (uint)sizeof(MEMORYSTATUSEX) };
        if (GlobalMemoryStatusEx(ref ms)) s.Ram = ms.dwMemoryLoad / 100.0;
        if (query == 0) return s;
        PdhCollectQueryData(query);
        // rates need two collections: the first only primes them
        if (!primed) { primed = true; return s; }
        if (cpu != 0 && PdhGetFormattedCounterValue(cpu, PDH_FMT_DOUBLE, out _, out var cv) == 0 && cv.CStatus == 0) s.Cpu = Math.Clamp(cv.doubleValue / 100, 0, 1);
        var adapters = new Dictionary<string, double>();
        foreach (var (name, v) in Array(gpu))
        {
            // "pid_1234_luid_0x00000000_0x0000D1B5_phys_0_eng_0_engtype_3D"
            string luid = Between(name, "luid_", "_phys");
            if (luid.Length > 0) adapters[luid] = adapters.GetValueOrDefault(luid) + v / 100;
            if (uint.TryParse(Between(name, "pid_", "_luid"), out uint pid)) s.GpuByPid[pid] = s.GpuByPid.GetValueOrDefault(pid) + v / 100;
        }
        if (adapters.Count > 0)
        {
            var busiest = adapters.MaxBy(a => a.Value);
            s.Gpu = Math.Clamp(busiest.Value, 0, 1);
            s.GpuTemp = Temperature(busiest.Key);
        }
        s.Down = Array(down).Sum(x => x.value);
        s.Up = Array(up).Sum(x => x.value);
        return s;
    }

    static string Between(string s, string a, string b)
    {
        int i = s.IndexOf(a, StringComparison.Ordinal); if (i < 0) return "";
        i += a.Length; int j = s.IndexOf(b, i, StringComparison.Ordinal);
        return j < 0 ? "" : s[i..j];
    }

    List<(string name, double value)> Array(nint counter)
    {
        var list = new List<(string, double)>();
        if (counter == 0) return list;
        uint size = 0;
        uint r = PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref size, out uint n, 0);
        if (r != PDH_MORE_DATA || size == 0) return list;
        nint buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref size, out n, buf) != 0) return list;
            var items = (PDH_FMT_COUNTERVALUE_ITEM_W*)buf;
            for (int i = 0; i < n; i++)
                if (items[i].FmtValue.CStatus == 0) list.Add((new string(items[i].szName), items[i].FmtValue.doubleValue));
        }
        finally { Marshal.FreeHGlobal(buf); }
        return list;
    }

    /// <summary>The graphics card's temperature from its driver (WDDM 2.4 and later), °C; NaN when it says nothing.</summary>
    static double Temperature(string luid)
    {
        // "0x00000000_0x0000D1B5": high part, then low part
        var parts = luid.Split('_');
        if (parts.Length != 2) return double.NaN;
        try
        {
            var open = new D3DKMT_OPENADAPTERFROMLUID { HighPart = Convert.ToInt32(parts[0], 16), LowPart = Convert.ToUInt32(parts[1], 16) };
            if (D3DKMTOpenAdapterFromLuid(ref open) != 0) return double.NaN;
            try
            {
                var perf = new D3DKMT_ADAPTER_PERFDATA();
                var q = new D3DKMT_QUERYADAPTERINFO { hAdapter = open.hAdapter, Type = 62 /*KMTQAITYPE_ADAPTERPERFDATA*/, pPrivateDriverData = (nint)(&perf), PrivateDriverDataSize = (uint)sizeof(D3DKMT_ADAPTER_PERFDATA) };
                if (D3DKMTQueryAdapterInfo(ref q) != 0 || perf.Temperature == 0) return double.NaN;
                return perf.Temperature / 10.0;   // tenths of a degree
            }
            finally { var close = new D3DKMT_CLOSEADAPTER { hAdapter = open.hAdapter }; D3DKMTCloseAdapter(ref close); }
        }
        catch { return double.NaN; }
    }

    public void Dispose() { if (query != 0) { PdhCloseQuery(query); query = 0; } }

    const uint PDH_FMT_DOUBLE = 0x200, PDH_MORE_DATA = 0x800007D2;

    [StructLayout(LayoutKind.Sequential)] struct PDH_FMT_COUNTERVALUE { public uint CStatus; public double doubleValue; }
    [StructLayout(LayoutKind.Sequential)] struct PDH_FMT_COUNTERVALUE_ITEM_W { public char* szName; public PDH_FMT_COUNTERVALUE FmtValue; }
    [StructLayout(LayoutKind.Sequential)] struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
    [StructLayout(LayoutKind.Sequential)] struct D3DKMT_OPENADAPTERFROMLUID { public uint LowPart; public int HighPart; public uint hAdapter; }
    [StructLayout(LayoutKind.Sequential)] struct D3DKMT_CLOSEADAPTER { public uint hAdapter; }
    [StructLayout(LayoutKind.Sequential)] struct D3DKMT_QUERYADAPTERINFO { public uint hAdapter; public int Type; public nint pPrivateDriverData; public uint PrivateDriverDataSize; }
    [StructLayout(LayoutKind.Sequential)]
    struct D3DKMT_ADAPTER_PERFDATA
    {
        public uint PhysicalAdapterIndex;
        public ulong MemoryFrequency, MaxMemoryFrequency, MaxMemoryFrequencyOC, MemoryBandwidth, PCIEBandwidth;
        public uint FanRPM, Power, Temperature;
        public byte PowerStateOverride;
    }

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial uint PdhOpenQueryW(string dataSource, nint userData, out nint query);
    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial uint PdhAddEnglishCounterW(nint query, string path, nint userData, out nint counter);
    [LibraryImport("pdh.dll")] private static partial uint PdhCollectQueryData(nint query);
    [LibraryImport("pdh.dll")] private static partial uint PdhCloseQuery(nint query);
    [LibraryImport("pdh.dll")] private static partial uint PdhGetFormattedCounterValue(nint counter, uint format, out uint type, out PDH_FMT_COUNTERVALUE value);
    [LibraryImport("pdh.dll")] private static partial uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint size, out uint count, nint buffer);
    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTOpenAdapterFromLuid(ref D3DKMT_OPENADAPTERFROMLUID a);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTCloseAdapter(ref D3DKMT_CLOSEADAPTER a);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTQueryAdapterInfo(ref D3DKMT_QUERYADAPTERINFO q);
}
