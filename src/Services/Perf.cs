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
    /// <summary>The processor's temperature, °C, from the hottest of the computer's thermal zones (NaN when it has none).</summary>
    public double CpuTemp = double.NaN;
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
    /// <summary>Frames are being counted for the game in front (the strip keeps its FPS column while the first count comes).</summary>
    public bool Counting;
    /// <summary>
    /// A temperature (or the frames) has been read at least once: its column stays from then on. A sensor that skips
    /// a reading dropped the column and widened the strip again on the next, an animation over the game every few
    /// seconds.
    /// </summary>
    public bool SeenCpuTemp, SeenGpuTemp, SeenFps;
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
        SeenCpuTemp |= !double.IsNaN(s.CpuTemp); SeenGpuTemp |= !double.IsNaN(s.GpuTemp); SeenFps |= !double.IsNaN(s.Fps);
        Push(Cpu, s.Cpu); Push(Gpu, s.Gpu); Push(Ram, s.Ram); Push(Fps, s.Fps);
        Sampled?.Invoke();
    }

    static void Push(List<double> l, double v) { l.Add(v); if (l.Count > HistoryLength) l.RemoveAt(0); }
}

/// <summary>
/// Which program is a game, and whether one is in front. A game is told from everything else that runs fullscreen
/// (a video, a slideshow, a remote desktop) or in a window by what it does: it keeps the graphics card's 3D engine
/// busy, fullscreen, for a few seconds; or, in a window, it also draws a steady 30 frames a second or more; or it's
/// a known game (Roblox, Minecraft) or in a game library's folder (Steam, Epic, Xbox, Riot) and draws at all. A
/// folder alone isn't enough: Steam also ships ShareX, Wallpaper Engine and OBS. Browsers, video players, creative
/// tools and launchers never count.
///
/// Once known, a game stays known while it runs, so coming back to it is instant (it isn't judged again).
/// </summary>
public sealed class GameWatch
{
    public const double GpuFloor = 0.08, WindowGpuFloor = 0.05, KnownGpuFloor = 0.03, WindowFps = 30, KnownFps = 20, Hold = 3, KnownHold = 1;
    readonly Dictionary<uint, string> known = new();
    uint candidate; double busySince = double.NaN;
    /// <summary>The game in front (its process), or 0.</summary>
    public uint Front { get; private set; }
    public string Name => Front != 0 && known.TryGetValue(Front, out var n) ? n : "";
    /// <summary>A program in front is being judged (the counters and the frame count keep running for it).</summary>
    public bool Watching { get; private set; }
    /// <summary>Games running now, in front or not.</summary>
    public IReadOnlyCollection<uint> Known => known.Keys;

    internal static readonly string[] Libraries =
    {
        @"\steamapps\common\", @"\epic games\", @"\xboxgames\", @"\riot games\", @"\battle.net\", @"\blizzard\",
        @"\gog galaxy\games\", @"\gog games\", @"\ea games\", @"\ubisoft game launcher\games\", @"\rockstar games\",
        @"\itch\apps\", @"\roblox\versions\", @"\bloxstrap\versions\", @"\fishstrap\versions\", @"minecraft",
    };

    /// <summary>Games known by their window's title (they run on Java, from wherever their launcher keeps it).</summary>
    internal static readonly string[] KnownTitles = { "Minecraft" };

    internal static readonly HashSet<string> NeverGames = new(StringComparer.OrdinalIgnoreCase)
    {
        // browsers and players
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "zen", "iexplore",
        "vlc", "mpc-hc64", "mpc-hc", "mpc-be64", "mpv", "potplayermini64", "potplayer", "wmplayer", "video.ui",
        "microsoft.media.player", "netflix", "spotify", "kodi", "plex", "plex htpc", "plexamp", "stremio", "wwahost",
        "jellyfin media player", "jellyfinmediaplayer", "emby theater", "disney+", "primevideo", "hulu", "crunchyroll", "twitch", "youtube",
        // tools that live in a game library's folder or keep the GPU busy
        "sharex", "wallpaper32", "wallpaper64", "wallpaperengine", "obs32", "obs64", "streamlabs obs", "medal", "nvidia share",
        "steam", "steamwebhelper", "epicgameslauncher", "battle.net", "riotclientservices", "riotclientux", "galaxyclient",
        "eadesktop", "upc", "ubisoftconnect", "playnite.desktopapp", "playnite.fullscreenapp", "robloxstudiobeta",
        "blender", "unity", "unrealeditor", "photoshop", "afterfx", "adobe premiere pro", "resolve", "davinci resolve",
        "obs", "discord", "slack", "ms-teams", "teams", "zoom", "code", "devenv", "rider64", "idea64",
        // Windows and remote screens
        "powerpnt", "acrord32", "acrobat", "mstsc", "msrdc", "vmconnect", "vmware", "virtualbox", "explorer",
        "applicationframehost", "isola", "photos", "microsoft.photos", "dwm", "searchhost", "startmenuexperiencehost",
    };

    /// <summary>
    /// One look at the program in front: its process and program (0 and null for none or one of Isola's), whether its
    /// window is fullscreen, each process's 3D use, its frames a second (NaN when not counted), and which processes are
    /// still running (games that ended are forgotten).
    /// </summary>
    /// <returns>whether the game in front changed</returns>
    public bool Look(uint fgPid, string exePath, bool fullscreen, IReadOnlyDictionary<uint, double> gpuByPid, double fps, Func<uint, bool> alive, double now, string title = null)
    {
        uint was = Front;
        foreach (var gone in known.Keys.Where(p => alive != null && !alive(p)).ToList()) { Log.D("perf", $"{known[gone]} ended"); known.Remove(gone); }
        Watching = false;
        if (fgPid == 0) { Front = 0; candidate = 0; return was != 0; }
        if (known.ContainsKey(fgPid)) { Front = fgPid; return Front != was; }
        Front = 0;
        if (fgPid != candidate) { candidate = fgPid; busySince = double.NaN; }
        string path = (exePath ?? "").ToLowerInvariant();
        string exe = Path.GetFileNameWithoutExtension(path);
        if (exe.Length == 0 || NeverGames.Contains(exe)) return was != 0;
        // a game on Java runs as java(w).exe from wherever its launcher keeps Java: its window's title says what it is
        bool java = exe is "java" or "javaw";
        string titled = KnownTitles.FirstOrDefault(k => (title ?? "").StartsWith(k, StringComparison.OrdinalIgnoreCase));
        bool library = Libraries.Any(l => path.Contains(l)) || (java && titled != null);
        double gpu = gpuByPid != null && gpuByPid.TryGetValue(fgPid, out var g) ? g : 0;
        bool frames = !double.IsNaN(fps);
        bool busy = library ? gpu >= KnownGpuFloor || (frames && fps >= KnownFps)
                  : fullscreen ? gpu >= GpuFloor
                  : gpu >= WindowGpuFloor && frames && fps >= WindowFps;
        Watching = library || fullscreen || gpu >= WindowGpuFloor;
        if (busy) { if (double.IsNaN(busySince)) busySince = now; }
        else busySince = double.NaN;
        // a library's game fullscreen and drawing is a game at once (it took seconds while it loaded)
        if (!double.IsNaN(busySince) && now - busySince >= (library ? (fullscreen ? 0 : KnownHold) : Hold))
        {
            string name = java && titled != null ? titled : PrivacyWatch.NameOf((exePath ?? "").Replace('\\', '#'), true);
            known[fgPid] = name; Front = fgPid; Watching = false;
            Log.I("perf", $"a game: {name}" + (library ? " (a known game or library)" : fullscreen ? $" (fullscreen, the GPU {gpu * 100:0}% busy)" : $" (in a window, {fps:0} frames a second)"));
        }
        return Front != was;
    }
}

/// <summary>
/// The real counters: Windows' performance counters (no administrator needed) for the CPU, each process's use of
/// each graphics card and the network, the memory from Windows directly, and the graphics card's temperature from
/// its driver (the number Task Manager shows; not every driver gives one). The CPU's temperature isn't readable
/// without a driver of its own, so it isn't shown.
/// </summary>
public sealed unsafe partial class RealPerf : IPerfSource
{
    nint query, cpu, gpu, down, up, zones;
    bool primed;

    public RealPerf()
    {
        if (PdhOpenQueryW(null, 0, out query) != 0) { query = 0; return; }
        PdhAddEnglishCounterW(query, @"\Processor Information(_Total)\% Processor Utility", 0, out cpu);
        PdhAddEnglishCounterW(query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", 0, out gpu);
        PdhAddEnglishCounterW(query, @"\Network Interface(*)\Bytes Received/sec", 0, out down);
        PdhAddEnglishCounterW(query, @"\Network Interface(*)\Bytes Sent/sec", 0, out up);
        // the computer's thermal zones (tenths of a kelvin): the hottest is the processor's on most computers
        PdhAddEnglishCounterW(query, @"\Thermal Zone Information(*)\High Precision Temperature", 0, out zones);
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
        var hot = Array(zones).Select(z => z.value / 10 - 273.15).Where(c => c is > 5 and < 125).DefaultIfEmpty(double.NaN).Max();
        s.CpuTemp = hot;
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
