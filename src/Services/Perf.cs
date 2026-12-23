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

    // ---- the System tab's readings (NaN, empty or null when unknown) ----

    /// <summary>Each logical processor's use, 0..1, in Windows' order.</summary>
    public double[] Cores = System.Array.Empty<double>();
    /// <summary>The processor's clock right now, MHz: its rated speed times how hard Windows says it's pushed.</summary>
    public double CpuMhz = double.NaN;
    /// <summary>Memory, bytes: in use and installed, committed and the commit limit, and Windows' file cache.</summary>
    public double RamUsed = double.NaN, RamTotal = double.NaN, Committed = double.NaN, CommitLimit = double.NaN, Cached = double.NaN;
    /// <summary>Every graphics card, the busiest first.</summary>
    public List<GpuUse> Gpus = new();
    /// <summary>Every physical disk, and the busiest's use (0..1) for the graphs.</summary>
    public List<DiskUse> Disks = new();
    public double Disk = double.NaN;
    /// <summary>Each fixed drive's space (refreshed every few seconds).</summary>
    public List<DriveSpace> Drives = new();
    /// <summary>Each network adapter with traffic, the busiest first.</summary>
    public List<NetUse> Adapters = new();
    /// <summary>Wi-Fi signal bars, 0..5 (-1: not on Wi-Fi).</summary>
    public int WifiBars = -1;
    /// <summary>The battery (null without one).</summary>
    public BatteryReading Battery;
    /// <summary>How long Windows has been running.</summary>
    public TimeSpan Uptime;
    /// <summary>The busiest apps by processor and by memory (null unless asked for, see <see cref="IPerfSource.WantApps"/>).</summary>
    public List<AppUse> TopCpu, TopMemory;
}

/// <summary>How often something needs the counters: once a second (the strip, a game, the System tab) or every few seconds (a reading on the closed island, the hour's history).</summary>
public enum PerfLevel { Off, Light, Full }

/// <summary>Where samples come from: Windows' performance counters for real, made up in tests.</summary>
public interface IPerfSource : IDisposable
{
    PerfSample Read();
    /// <summary>Whether reads also list the busiest apps (only while the System tab shows them: it costs more).</summary>
    bool WantApps { get => false; set { } }
}

/// <summary>
/// How hard the computer is working, for the game strip, the System tab and a reading on the closed island: CPU,
/// graphics card (its use and temperature), memory, disks, network, battery, and the game's frames a second when
/// they can be counted. Each of them asks for the level it needs (<see cref="Want"/>): once a second, or every five
/// seconds; with nothing asking it doesn't sample at all. It keeps the last minute a sample at a time, and the last
/// hour a minute at a time (each minute's average, NaN for a minute nothing sampled).
/// </summary>
public sealed class PerfService
{
    public const int HistoryLength = 60;
    public const double FullEvery = 1, LightEvery = 5;
    readonly IPerfSource source;
    readonly bool background;
    long timer; bool reading;
    readonly Dictionary<string, PerfLevel> wants = new();
    /// <summary>The newest sample (null before the first).</summary>
    public PerfSample Now { get; private set; }
    /// <summary>The last minute, oldest first: CPU, GPU, RAM, the busiest disk (0..1), FPS, and download and upload (bytes a second).</summary>
    public readonly List<double> Cpu = new(), Gpu = new(), Ram = new(), Fps = new(), Disk = new(), Down = new(), Up = new();
    /// <summary>The last hour a minute at a time, oldest first, the same readings (NaN: a minute nothing sampled).</summary>
    public readonly PerfHour Hour = new();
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

    /// <summary>The game strip's sampling (once a second).</summary>
    public void Start() => Want("strip", PerfLevel.Full);
    public void Stop() => Want("strip", PerfLevel.Off);

    /// <summary>The most anything asks for.</summary>
    public PerfLevel Level => wants.Count == 0 ? PerfLevel.Off : wants.Values.Max();
    public double Every => Level == PerfLevel.Full ? FullEvery : LightEvery;

    /// <summary>
    /// <paramref name="who"/> needs the counters this often (Off: no longer). Asking for more than is running takes a
    /// sample at once, so an opened System tab has fresh numbers rather than ones up to five seconds old.
    /// </summary>
    public void Want(string who, PerfLevel level)
    {
        var was = Level;
        if (level == PerfLevel.Off) wants.Remove(who); else wants[who] = level;
        var now = Level;
        if (now == was && (timer != 0 || now == PerfLevel.Off)) return;
        if (now == PerfLevel.Off) { Ui.Cancel(ref timer); return; }
        if (timer == 0 || now > was) { Ui.Cancel(ref timer); Poll(); }
    }

    /// <summary>The System tab lists the busiest apps while it's open (reading every process costs more than the counters).</summary>
    public bool WantApps { get => source.WantApps; set => source.WantApps = value; }

    internal void Poll()
    {
        timer = Ui.After(Every, Poll);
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
        Push(Disk, s.Disk); Push(Down, s.Down); Push(Up, s.Up);
        Hour.Add(Ui.Clock.Now, s);
        Sampled?.Invoke();
    }

    static void Push(List<double> l, double v) { l.Add(v); if (l.Count > HistoryLength) l.RemoveAt(0); }
}

/// <summary>
/// The last hour, a minute at a time: each finished minute's average of its samples, oldest first, 60 at most. A
/// minute nothing sampled in (the counters off) is NaN, so a graph shows the gap instead of joining across it.
/// </summary>
public sealed class PerfHour
{
    public const int Minutes = 60;
    public readonly List<double> Cpu = new(), Gpu = new(), Ram = new(), Disk = new(), Down = new(), Up = new();
    readonly double[] sum = new double[6]; readonly int[] n = new int[6];
    long minute = long.MinValue;

    /// <summary>The minute in progress (not yet in the lists), and how many samples it has.</summary>
    public long Current => minute;

    public void Add(double now, PerfSample s)
    {
        long m = (long)Math.Floor(now / 60);
        if (minute == long.MinValue) minute = m;
        if (m > minute)
        {
            Close();
            // minutes with no sample at all: gaps (an hour of them at most)
            for (long k = minute + 1; k < m && k < minute + 1 + Minutes; k++) PushAll(double.NaN);
            minute = m;
        }
        Take(0, s.Cpu); Take(1, s.Gpu); Take(2, s.Ram); Take(3, s.Disk); Take(4, s.Down); Take(5, s.Up);
    }

    void Take(int i, double v) { if (!double.IsNaN(v)) { sum[i] += v; n[i]++; } }

    void Close()
    {
        var lists = Lists();
        for (int i = 0; i < 6; i++) { Push(lists[i], n[i] > 0 ? sum[i] / n[i] : double.NaN); sum[i] = 0; n[i] = 0; }
    }

    void PushAll(double v) { foreach (var l in Lists()) Push(l, v); }
    List<double>[] Lists() => new[] { Cpu, Gpu, Ram, Disk, Down, Up };
    static void Push(List<double> l, double v) { l.Add(v); if (l.Count > Minutes) l.RemoveAt(0); }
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
/// The processor's temperature from the computer's thermal zones: the hottest of them. Many desktops report a zone that
/// isn't measured at all, the same 28 degrees for ever, which read as an impossibly cool processor: a zone counts once
/// its reading has moved.
/// </summary>
public sealed class ThermalZones
{
    readonly Dictionary<string, double> first = new();
    readonly HashSet<string> moves = new();

    public double Hottest(IEnumerable<(string zone, double celsius)> readings)
    {
        double hot = double.NaN;
        foreach (var (z, c) in readings)
        {
            if (c is not (> 5 and < 125)) continue;
            if (!first.TryAdd(z, c) && Math.Abs(first[z] - c) > 0.05) moves.Add(z);
            if (moves.Contains(z) && !(hot >= c)) hot = c;
        }
        return hot;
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
    nint query, cpu, gpu, down, up, zones, cores, perfPct, freq, decode, vram, diskIdle, diskRead, diskWrite;
    bool primed;
    readonly ThermalZones heat = new();
    Dictionary<string, (string name, double vram)> adapters; long adaptersAt = Environment.TickCount64, collectedAt;
    readonly Dictionary<string, (double temp, long at)> felt = new();

    /// <summary>
    /// The card at work: the busiest of the real ones. Windows counts its software renderer as one more, which has no
    /// temperature: taken for the busiest, the strip showed its use with a dash beside it. (With no other, it's the one.)
    /// </summary>
    internal static KeyValuePair<string, double> Busiest(Dictionary<string, double> used, ICollection<string> real)
    {
        var known = used.Where(u => real.Contains(u.Key, StringComparer.OrdinalIgnoreCase)).ToList();
        return (known.Count > 0 ? known : used.ToList()).MaxBy(u => u.Value);
    }

    /// <summary>A temperature as read, or the last one of that sensor for a few seconds when it skips a reading: the number flickered to a dash and back.</summary>
    internal double Steady(string sensor, double read, long at)
    {
        if (!double.IsNaN(read)) { felt[sensor] = (read, at); return read; }
        if (!felt.TryGetValue(sensor, out var last)) return read;
        if (at - last.at <= 10_000) return last.temp;
        felt.Remove(sensor); Log.D("perf", $"no temperature from {(sensor == "cpu" ? "the processor" : adapters.TryGetValue(sensor, out var a) ? a.name : "a graphics card")} for ten seconds");
        return read;
    }
    readonly PerfExtras.Apps apps = new();
    // what changes slowly is read now and then, not every second
    long slowAt, wearAt;
    List<DriveSpace> drives = new();
    int wifi = -1;
    (double health, int cycles) wear = (double.NaN, -1);

    public bool WantApps { get; set; }

    public RealPerf()
    {
        adapters = PerfExtras.Adapters();
        if (PdhOpenQueryW(null, 0, out query) != 0) { query = 0; return; }
        PdhAddEnglishCounterW(query, @"\Processor Information(_Total)\% Processor Utility", 0, out cpu);
        PdhAddEnglishCounterW(query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", 0, out gpu);
        PdhAddEnglishCounterW(query, @"\Network Interface(*)\Bytes Received/sec", 0, out down);
        PdhAddEnglishCounterW(query, @"\Network Interface(*)\Bytes Sent/sec", 0, out up);
        // the computer's thermal zones (tenths of a kelvin): the hottest is the processor's on most computers
        PdhAddEnglishCounterW(query, @"\Thermal Zone Information(*)\High Precision Temperature", 0, out zones);
        PdhAddEnglishCounterW(query, @"\Processor Information(*)\% Processor Utility", 0, out cores);
        PdhAddEnglishCounterW(query, @"\Processor Information(_Total)\% Processor Performance", 0, out perfPct);
        PdhAddEnglishCounterW(query, @"\Processor Information(_Total)\Processor Frequency", 0, out freq);
        PdhAddEnglishCounterW(query, @"\GPU Engine(*engtype_VideoDecode)\Utilization Percentage", 0, out decode);
        PdhAddEnglishCounterW(query, @"\GPU Adapter Memory(*)\Dedicated Usage", 0, out vram);
        PdhAddEnglishCounterW(query, @"\PhysicalDisk(*)\% Idle Time", 0, out diskIdle);
        PdhAddEnglishCounterW(query, @"\PhysicalDisk(*)\Disk Read Bytes/sec", 0, out diskRead);
        PdhAddEnglishCounterW(query, @"\PhysicalDisk(*)\Disk Write Bytes/sec", 0, out diskWrite);
    }

    /// <summary>What each adapter was last seen doing, by its LUID (the test runner's --gpu-watch).</summary>
    internal Dictionary<string, double> LastUsed = new();
    internal IEnumerable<string> AdaptersForTest => adapters.Select(a => $"{a.Key} {a.Value.name}");

    public PerfSample Read()
    {
        var s = new PerfSample();
        var ms = new MEMORYSTATUSEX { dwLength = (uint)sizeof(MEMORYSTATUSEX) };
        if (GlobalMemoryStatusEx(ref ms))
        {
            s.Ram = ms.dwMemoryLoad / 100.0;
            s.RamTotal = ms.ullTotalPhys; s.RamUsed = ms.ullTotalPhys - ms.ullAvailPhys;
        }
        var pi = new PERFORMANCE_INFORMATION { cb = (uint)sizeof(PERFORMANCE_INFORMATION) };
        if (K32GetPerformanceInfo(ref pi, pi.cb))
        {
            double page = (double)pi.PageSize;
            s.Committed = pi.CommitTotal * page; s.CommitLimit = pi.CommitLimit * page; s.Cached = pi.SystemCache * page;
        }
        s.Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        long tick = Environment.TickCount64;
        if (tick - wearAt > 600_000 || wearAt == 0) { wearAt = tick; wear = PerfExtras.Wear(); }
        s.Battery = PerfExtras.Battery(wear);
        if (tick - slowAt > 10_000 || slowAt == 0) { slowAt = tick; drives = PerfExtras.Drives(); wifi = PerfExtras.WifiBars(); }
        s.Drives = drives; s.WifiBars = wifi;
        if (WantApps) { var (c, m) = apps.Read(8); s.TopCpu = c; s.TopMemory = m; }
        if (query == 0) return s;
        // asked again within a moment (the strip coming on as the System tab opens): the last numbers stand. Over so short a
        // stretch the counters say anything at all, 5% or 53% for a card that's at 30%
        long at = Environment.TickCount64;
        if (!primed || at - collectedAt >= 250) { collectedAt = at; PdhCollectQueryData(query); }
        // rates need two collections: the first only primes them
        if (!primed) { primed = true; return s; }
        if (cpu != 0 && PdhGetFormattedCounterValue(cpu, PDH_FMT_DOUBLE, out _, out var cv) == 0 && cv.CStatus == 0) s.Cpu = Math.Clamp(cv.doubleValue / 100, 0, 1);
        var used = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, v) in Array(gpu))
        {
            // "pid_1234_luid_0x00000000_0x0000D1B5_phys_0_eng_0_engtype_3D"
            string luid = Between(name, "luid_", "_phys");
            if (luid.Length > 0) used[luid] = used.GetValueOrDefault(luid) + v / 100;
            if (uint.TryParse(Between(name, "pid_", "_luid"), out uint pid)) s.GpuByPid[pid] = s.GpuByPid.GetValueOrDefault(pid) + v / 100;
        }
        LastUsed = used;
        var decoding = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, v) in Array(decode))
        {
            string luid = Between(name, "luid_", "_phys");
            if (luid.Length > 0) decoding[luid] = Math.Max(decoding.GetValueOrDefault(luid), v / 100);
        }
        var memory = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, v) in Array(vram))
        {
            // "luid_0x00000000_0x0000D1B5_phys_0"
            string luid = Between(name, "luid_", "_phys");
            if (luid.Length > 0) memory[luid] = memory.GetValueOrDefault(luid) + v;
        }
        if (used.Count > 0)
        {
            // (a card that came with a dock, or whose driver restarted, isn't in the list yet)
            if (!used.Keys.Any(adapters.ContainsKey) && at - adaptersAt > 30_000) { adaptersAt = at; adapters = PerfExtras.Adapters(); }
            var busiest = Busiest(used, adapters.Keys);
            s.Gpu = Math.Clamp(busiest.Value, 0, 1);
            s.GpuTemp = Steady(busiest.Key, Temperature(busiest.Key), at);
        }
        // every card Windows knows (one with no counters yet still shows, idle), the busiest first
        foreach (var luid in used.Keys.Union(adapters.Keys, StringComparer.OrdinalIgnoreCase).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!adapters.TryGetValue(luid, out var a)) continue;   // the counters' software adapters
            double u = Math.Clamp(used.GetValueOrDefault(luid), 0, 1);
            s.Gpus.Add(new GpuUse(luid, a.name, u, Math.Clamp(decoding.GetValueOrDefault(luid), 0, 1), memory.TryGetValue(luid, out var m) ? m : double.NaN, a.vram,
                used.Count > 0 && luid.Equals(Busiest(used, adapters.Keys).Key, StringComparison.OrdinalIgnoreCase) ? s.GpuTemp : double.NaN));
        }
        s.Gpus = s.Gpus.OrderByDescending(g => g.Use).ToList();
        // each logical processor ("0,3"), not the totals ("_Total", "0,_Total")
        s.Cores = Array(cores).Where(c => !c.name.Contains('_')).OrderBy(c => CoreOrder(c.name)).Select(c => Math.Clamp(c.value / 100, 0, 1)).ToArray();
        if (perfPct != 0 && freq != 0 && PdhGetFormattedCounterValue(perfPct, PDH_FMT_DOUBLE, out _, out var pv) == 0 && pv.CStatus == 0
            && PdhGetFormattedCounterValue(freq, PDH_FMT_DOUBLE, out _, out var fv) == 0 && fv.CStatus == 0 && fv.doubleValue > 0)
            s.CpuMhz = fv.doubleValue * pv.doubleValue / 100;
        // disks: "0 C: D:" (the total, "_Total", left out)
        Dictionary<string, double> ByDisk(nint counter) { var by = new Dictionary<string, double>(); foreach (var (n, v) in Array(counter)) if (n != "_Total") by[n] = v; return by; }
        Dictionary<string, double> idle = ByDisk(diskIdle), reads = ByDisk(diskRead), writes = ByDisk(diskWrite);
        foreach (var (name, i) in idle)
        {
            string letters = name.Contains(' ') ? name[(name.IndexOf(' ') + 1)..].Trim() : name;
            s.Disks.Add(new DiskUse(letters, Math.Clamp(1 - i / 100, 0, 1), reads.GetValueOrDefault(name), writes.GetValueOrDefault(name)));
        }
        if (s.Disks.Count > 0) s.Disk = s.Disks.Max(d => d.Busy);
        s.CpuTemp = Steady("cpu", heat.Hottest(Array(zones).Select(z => (z.name, z.value / 10 - 273.15))), at);
        var downs = Array(down); var ups = Array(up);
        s.Down = downs.Sum(x => x.value);
        s.Up = ups.Sum(x => x.value);
        var upBy = ups.GroupBy(u => u.name).ToDictionary(g => g.Key, g => g.Sum(x => x.value));
        s.Adapters = downs.GroupBy(d => d.name).Select(g => new NetUse(g.Key, g.Sum(x => x.value), upBy.GetValueOrDefault(g.Key)))
            .Where(a => a.Down + a.Up > 0).OrderByDescending(a => a.Down + a.Up).ToList();
        return s;
    }

    /// <summary>"1,10" sorts after "1,9" and "0,15": by group, then by number.</summary>
    static long CoreOrder(string name)
    {
        var p = name.Split(',');
        return p.Length == 2 && int.TryParse(p[0], out int g) && int.TryParse(p[1], out int c) ? g * 10000L + c : long.MaxValue;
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
    [StructLayout(LayoutKind.Sequential)]
    struct PERFORMANCE_INFORMATION
    {
        public uint cb; public nuint CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
        public uint HandleCount, ProcessCount, ThreadCount;
    }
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
    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool K32GetPerformanceInfo(ref PERFORMANCE_INFORMATION p, uint size);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTOpenAdapterFromLuid(ref D3DKMT_OPENADAPTERFROMLUID a);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTCloseAdapter(ref D3DKMT_CLOSEADAPTER a);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTQueryAdapterInfo(ref D3DKMT_QUERYADAPTERINFO q);
}
