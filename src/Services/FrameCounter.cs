using System.Runtime.InteropServices;
using Isola.App;

namespace Isola.Services;

/// <summary>
/// The strip's frames a second. <see cref="Stats"/> gives them with nothing to allow; what follows is for the few games
/// Windows keeps from it (one running as administrator, or guarded by its anti-cheat).
///
/// Counts each program's frames from the events Windows records as it shows them (DXGI's and Direct3D 9's
/// "present" events, the ones PresentMon and the Xbox Game Bar count). Nothing is injected into the game and
/// nothing hooks it: anti-cheat sees no difference. Games that don't draw through DirectX (OpenGL, like Minecraft on
/// Java, and Vulkan) are counted from the graphics kernel's own record of each frame it puts up (a copy into the
/// window, a flip, a frame handed to the desktop), which every program's frames pass through.
///
/// Reading those events needs the account to be in Windows' "Performance Log Users" group (or Isola to run as
/// administrator, which it doesn't). <see cref="AllowAsync"/> adds it once, after one administrator prompt, the same
/// permission the Game Bar's counter asks for; it applies from the next sign-in. Without it, the strip simply
/// has no FPS column in those games.
/// </summary>
public static unsafe partial class FrameCounter
{
    // the test runner's probes use their own, so they run beside a running island without stopping its count
    internal static string Session = "Isola Frames";
    static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9"),
        DxgKrnl = new("802EC45A-1E99-4B83-9920-87C98277BA9D");
    const ushort DxgiPresentStart = 42, D3D9PresentStart = 1;
    /// <summary>
    /// The graphics kernel's frame events: Blit_Info (a frame copied into its window), Flip_Info (flipped onto the
    /// screen), PresentHistoryDetailed_Start (handed to the desktop to compose) and FlipMultiPlaneOverlay_Info. One
    /// frame can log two of them (a copy and its hand-over), so each is counted on its own and the busiest wins.
    /// </summary>
    internal static readonly ushort[] KernelFrames = { 166, 168, 215, 252 };
    const ulong KernelKeywords = 0x8000001;   // Base | Present

    static ulong session, trace = ulong.MaxValue;
    static Thread reader;
    /// <summary>Counting now.</summary>
    public static bool Running { get; private set; }
    /// <summary>The last start was refused: the account isn't allowed to read these events yet.</summary>
    public static bool Denied { get; private set; }

    internal static readonly FrameTally Tally = new();

    /// <summary>
    /// Real time, event records and raw timestamps: the performance counter's own ticks, as the session records them.
    /// Without the last, Windows turns them into the time of day, which never compared with the counter's "now", so a
    /// swap chain a game had stopped using (Doom re-makes its own on every display mode change) never counted as
    /// stopped, and its last rate stayed on the strip (29 while the game ran at 20).
    /// </summary>
    internal const uint TraceMode = 0x100 | 0x10000000 | 0x1000;

    /// <summary>Starts counting (once a game is in front). False when not allowed or it failed; never throws.</summary>
    /// <summary>
    /// The graphics kernel's events, for finding which mark a frame for games that don't draw through DirectX (OpenGL,
    /// Vulkan): every event of DXGI, Direct3D 9 and the kernel counted by program and number for a few seconds.
    /// Development only (the test runner's --frames-kernel-probe).
    /// </summary>
    public static Dictionary<(uint pid, string provider, ushort id), int> Probe(double seconds, ulong kernelKeywords)
    {
        probeCounts = new();
        probeKeywords = kernelKeywords;
        try
        {
            if (!Start()) return null;
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
            Stop();
            return probeCounts;
        }
        finally { probeCounts = null; }
    }
    static Dictionary<(uint, string, ushort), int> probeCounts;
    static ulong probeKeywords;

    public static bool Start()
    {
        if (Running) return true;
        try
        {
            StopSession();   // one left behind by a run that didn't end cleanly
            int size = 120 + 2 * (Session.Length + 1);
            byte* p = stackalloc byte[size];
            Props(p, size);
            ulong h;
            Log.First("fps", "starting the frame counter");
            uint r = StartTraceW(&h, Session, p);
            if (r == 5) { Denied = true; Log.I("frames", "not allowed to read frame events (Performance Log Users)"); return false; }
            if (r != 0) { Log.W("frames", $"couldn't start counting frames ({r})"); return false; }
            Denied = false;
            session = h;
            if (probeCounts != null)
            {
                foreach (var pv in new[] { Dxgi, D3D9 }) { var g = pv; EnableTraceEx2(session, &g, 1, 5, 0, 0, 0, null); }
                var k = DxgKrnl; EnableTraceEx2(session, &k, 1, 5, probeKeywords, 0, 0, null);
            }
            else
            {
                Enable(Dxgi, 0, DxgiPresentStart);
                Enable(D3D9, 0, D3D9PresentStart);
                Enable(DxgKrnl, KernelKeywords, KernelFrames);
            }
            var lf = stackalloc byte[448];
            fixed (char* name = Session)
            {
                *(char**)(lf + 8) = name;                                                       // LoggerName
                *(uint*)(lf + 28) = TraceMode;
                *(delegate* unmanaged<nint, void>*)(lf + 424) = &OnEvent;                       // EventRecordCallback
                trace = OpenTraceW(lf);
            }
            if (trace == ulong.MaxValue) { Log.W("frames", "couldn't open the frame events"); StopSession(); return false; }
            Running = true;
            Tally.Reset();
            reader = new Thread(() =>
            {
                ulong t = trace;
                try { ProcessTrace(&t, 1, 0, 0); } catch { }
                if (trace == t) Running = false;   // not when it was stopped and a new count has begun since
            }) { IsBackground = true, Name = "frame events" };
            reader.Start();
            Log.I("frames", "counting frames");
            return true;
        }
        catch (Exception ex) { Log.W("frames", "counting frames failed: " + ex.Message); return false; }
    }

    /// <summary>Stops counting (no game in front, or Isola closing): the session goes, nothing is left running.</summary>
    public static void Stop()
    {
        if (!Running && session == 0) return;
        try
        {
            if (trace != ulong.MaxValue) { CloseTrace(trace); trace = ulong.MaxValue; }
            StopSession();
        }
        catch { }
        Running = false; session = 0;
        Log.D("frames", "stopped counting frames");
    }

    /// <summary>The kernel's own numbers, open to any program: what's used unless a game is kept from them.</summary>
    public static readonly FrameStats Stats = new();
    /// <summary>A game was kept from <see cref="Stats"/> since Isola started: only then does Settings offer the permission.</summary>
    public static bool GameHidden;

    /// <summary>The program's frames a second (NaN when they can't be told).</summary>
    public static double Rate(uint pid)
    {
        double open = Stats.Rate(pid);
        if (open > 0 || !Running) return open;
        double events = FromEvents(pid);
        return double.IsNaN(events) ? open : events;
    }

    /// <summary>Whether Windows' frame events are needed: the game is kept from the numbers, or none has shown for a while.</summary>
    internal static bool NeedsEvents(bool refused, double sinceCounted) => refused || sinceCounted > 6;

    /// <summary>From the events: over the last second it drew (NaN when not counting).</summary>
    internal static double FromEvents(uint pid) => Running ? Tally.Rate(pid, System.Diagnostics.Stopwatch.GetTimestamp(), System.Diagnostics.Stopwatch.Frequency) : double.NaN;

    static void StopSession()
    {
        int size = 120 + 2 * (Session.Length + 1);
        byte* p = stackalloc byte[size];
        Props(p, size);
        ControlTraceW(0, Session, p, 1 /*stop*/);
    }

    /// <summary>EVENT_TRACE_PROPERTIES for a real-time session that flushes every second.</summary>
    static void Props(byte* p, int size)
    {
        new Span<byte>(p, size).Clear();
        *(uint*)(p + 0) = (uint)size;          // Wnode.BufferSize
        *(uint*)(p + 40) = 1;                  // Wnode.ClientContext: the performance counter's clock
        *(uint*)(p + 44) = 0x00020000;         // Wnode.Flags: WNODE_FLAG_TRACED_GUID
        *(uint*)(p + 48) = 64;                 // BufferSize, KB
        *(uint*)(p + 52) = 4;                  // MinimumBuffers
        *(uint*)(p + 56) = 16;                 // MaximumBuffers
        *(uint*)(p + 64) = 0x100;              // LogFileMode: real time
        *(uint*)(p + 68) = 1;                  // FlushTimer, s
        *(uint*)(p + 116) = 120;               // LoggerNameOffset
    }

    /// <summary>Turns a provider on for just its frame events (filtered by Windows, so the rest cost nothing).</summary>
    static void Enable(Guid provider, ulong keywords, params ushort[] eventIds)
    {
        int n = eventIds.Length, size = 4 + 2 * n;
        byte* ids = stackalloc byte[size];
        ids[0] = 1; ids[1] = 0; *(ushort*)(ids + 2) = (ushort)n;                           // EVENT_FILTER_EVENT_ID: in, n ids
        for (int i = 0; i < n; i++) *(ushort*)(ids + 4 + 2 * i) = eventIds[i];
        byte* desc = stackalloc byte[16];
        *(ulong*)desc = (ulong)ids; *(uint*)(desc + 8) = (uint)size; *(uint*)(desc + 12) = 0x80000200;   // EVENT_FILTER_TYPE_EVENT_ID
        byte* par = stackalloc byte[48];
        new Span<byte>(par, 48).Clear();
        *(uint*)par = 2;                        // ENABLE_TRACE_PARAMETERS_VERSION_2
        *(byte**)(par + 32) = desc; *(uint*)(par + 40) = 1;
        uint r = EnableTraceEx2(session, &provider, 1, 4, keywords, 0, 0, par);
        // an older Windows without the filter: DXGI and Direct3D 9 send little else, counted the same way; the
        // kernel sends thousands of other events a second, so it's left off there (OpenGL and Vulkan go uncounted)
        if (r != 0 && provider != DxgKrnl) r = EnableTraceEx2(session, &provider, 1, 4, keywords, 0, 0, null);
        // Windows lets only a few sessions watch one provider: with them taken (other apps' recorders), no frames come
        if (r != 0) Log.W("frames", $"couldn't turn on {(provider == Dxgi ? "DXGI" : provider == D3D9 ? "Direct3D 9" : "the graphics kernel")}'s frame events ({r})");
    }

    [UnmanagedCallersOnly]
    static void OnEvent(nint rec)
    {
        byte* e = (byte*)rec;
        uint pid = *(uint*)(e + 12);
        long ts = *(long*)(e + 16);                // when it happened (the performance counter), not when it arrived
        ushort id = *(ushort*)(e + 40);
        var provider = *(Guid*)(e + 24);
        if (probeCounts is { } pc)
        {
            string name = provider == Dxgi ? "dxgi" : provider == D3D9 ? "d3d9" : provider == DxgKrnl ? "dxgkrnl" : provider.ToString()[..8];
            lock (pc) pc[(pid, name, id)] = pc.GetValueOrDefault((pid, name, id)) + 1;
            return;
        }
        if (provider == DxgKrnl)
        {
            if (pid > 4 && Array.IndexOf(KernelFrames, id) >= 0) Tally.Add(pid, FrameTally.Kernel | id, ts);
            return;
        }
        bool dxgi = id == DxgiPresentStart && provider == Dxgi, d3d9 = id == D3D9PresentStart && provider == D3D9;
        if (!dxgi && !d3d9) return;
        // the swap chain it was for, and its flags: a "test" present (is the window visible?) draws nothing
        int ptr = (*(ushort*)(e + 4) & 0x20) != 0 ? 4 : 8;   // EVENT_HEADER_FLAG_32_BIT_HEADER: a 32-bit game
        byte* data = *(byte**)(e + 96); ushort len = *(ushort*)(e + 86);
        ulong chain = 0; uint flags = 0;
        if (data != null && len >= ptr + 4)
        {
            chain = ptr == 8 ? *(ulong*)data : *(uint*)data;
            flags = *(uint*)(data + ptr);
        }
        if (dxgi && (flags & 1) != 0) return;     // DXGI_PRESENT_TEST
        Tally.Add(pid, chain, ts);
    }

    // ---- the permission --------------------------------------------------------------------------------------

    /// <summary>Whether the account is in Performance Log Users now (as Windows' accounts record it; it applies from the next sign-in).</summary>
    public static bool Allowed()
    {
        try
        {
            if (NetUserGetLocalGroups(null, Environment.UserName, 0, 1 /*LG_INCLUDE_INDIRECT*/, out nint buf, uint.MaxValue, out uint n, out _) != 0) return false;
            try
            {
                string group = GroupName();
                for (int i = 0; i < n; i++)
                    if (string.Equals(Marshal.PtrToStringUni(*(nint*)(buf + i * IntPtr.Size)), group, StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
            finally { NetApiBufferFree(buf); }
        }
        catch { return false; }
    }

    static bool allowedCache; static double allowedAt = double.NegativeInfinity;
    /// <summary><see cref="Allowed"/>, looked up at most every few seconds (Settings asks on every frame it draws).</summary>
    public static bool AllowedNow
    {
        get
        {
            double now = Environment.TickCount64 / 1000.0;
            if (now - allowedAt > 3) { allowedCache = Look(); allowedAt = now; }
            return allowedCache;
        }
    }

    /// <summary>
    /// Allowed, but this sign-in started before that, so Windows still refuses. Read from the sign-in itself, not from a
    /// refused count: until a game had run there was none, and the row in Settings went away without a word about signing out.
    /// </summary>
    public static bool FromNextSignIn => AllowedNow && !(inSignIn ??= InSignIn());
    static bool? inSignIn;
    internal static Func<bool> InSignIn = () =>
    {
        try { using var me = System.Security.Principal.WindowsIdentity.GetCurrent(); return me.Groups?.Any(g => g.Value == "S-1-5-32-559") == true; }
        catch { return true; }   // can't tell: nothing to say
    };
    internal static void ForgetSignIn() => inSignIn = null;

    /// <summary>What asks, and what looks whether it's given; the tests have their own.</summary>
    internal static Func<bool> Ask = () => Native.Win32.ShellExecute(Environment.ProcessPath, AllowArgs(Environment.UserDomainName + "\\" + Environment.UserName), "runas");
    internal static Func<bool> Look = Allowed;
    static Task<bool> asking;

    /// <summary>
    /// Asks once (Windows' administrator prompt) to add this account to Performance Log Users, away from the caller's
    /// thread: the prompt holds up whoever asks until it's answered, and the whole island stood still meanwhile. Done
    /// once the account is in (or the prompt was refused), so Settings can say so at once; its row went on saying
    /// "Allow" until the pointer next moved.
    /// </summary>
    public static Task<bool> AllowAsync()
    {
        if (asking is { IsCompleted: false }) return asking;
        return asking = Task.Run(() =>
        {
            bool given = false;
            if (Ask()) for (int i = 0; i < 50 && !(given = Look()); i++) Thread.Sleep(100);
            allowedCache = given; allowedAt = Environment.TickCount64 / 1000.0;
            Log.I("frames", given ? "allowed to count frames from the next sign-in" : "not allowed to count frames");
            return given;
        });
    }

    /// <summary>The account goes in quotes: many have a space ("Sam Example"), and unquoted only the first word arrived.</summary>
    internal static string AllowArgs(string account) => "--allow-frame-counting " + Shared.AsYourself.Quoted(account);

    /// <summary>Run elevated by <see cref="AllowAsync"/>: adds the account to the group. 0 when done (or it was already in).</summary>
    public static int AddToGroup(string account)
    {
        string group = GroupName();
        if (group == null) return 2;
        fixed (char* a = account)
        {
            nint name = (nint)a;
            uint r = NetLocalGroupAddMembers(null, group, 3, &name, 1);
            return r is 0 or 1378 /*already a member*/ ? 0 : (int)r;
        }
    }

    /// <summary>The group's name in this Windows' language, from its fixed identity (S-1-5-32-559).</summary>
    static string GroupName()
    {
        byte* sid = stackalloc byte[16];
        sid[0] = 1; sid[1] = 2; sid[7] = 5;                         // revision 1, two parts, NT authority
        *(uint*)(sid + 8) = 32; *(uint*)(sid + 12) = 559;           // builtin, Performance Log Users
        char* name = stackalloc char[256]; char* dom = stackalloc char[256];
        uint nl = 256, dl = 256;
        return LookupAccountSidW(null, sid, name, &nl, dom, &dl, out _) ? new string(name) : null;
    }

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial uint StartTraceW(ulong* handle, string name, byte* props);
    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial uint ControlTraceW(ulong handle, string name, byte* props, uint code);
    [LibraryImport("advapi32.dll")] private static partial uint EnableTraceEx2(ulong handle, Guid* provider, uint code, byte level, ulong any, ulong all, uint timeout, byte* parameters);
    [LibraryImport("advapi32.dll")] private static partial ulong OpenTraceW(byte* logfile);
    [LibraryImport("advapi32.dll")] private static partial uint ProcessTrace(ulong* handles, uint count, nint start, nint end);
    [LibraryImport("advapi32.dll")] private static partial uint CloseTrace(ulong handle);
    [LibraryImport("netapi32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial uint NetUserGetLocalGroups(string server, string user, uint level, uint flags, out nint buf, uint max, out uint read, out uint total);
    [LibraryImport("netapi32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial uint NetLocalGroupAddMembers(string server, string group, uint level, nint* members, uint count);
    [LibraryImport("netapi32.dll")] private static partial uint NetApiBufferFree(nint buf);
    [LibraryImport("advapi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool LookupAccountSidW(char* system, byte* sid, char* name, uint* nameLen, char* domain, uint* domainLen, out int use);
}

/// <summary>
/// Each program's frames by when they happened (the event's own time, not when it arrived: Windows hands events
/// over about once a second, in batches, so counting arrivals swung between none and two seconds' worth: 80 to 300
/// for a game held at 140). A program drawing to more than one swap chain (a launcher's, an overlay's) is measured by
/// its busiest one. The graphics kernel's frame events count only for a program with no DirectX ones (an OpenGL or
/// Vulkan game): a DirectX game's kernel events would add its other swap chains' frames to the game's.
/// </summary>
public sealed class FrameTally
{
    /// <summary>Marks a "swap chain" that is one of the kernel's frame events (DXGI's are addresses, far below it).</summary>
    public const ulong Kernel = 1UL << 63;

    readonly Dictionary<uint, Dictionary<ulong, Queue<long>>> frames = new();
    long freq = System.Diagnostics.Stopwatch.Frequency;

    public void Reset() { lock (frames) frames.Clear(); }

    public void Add(uint pid, ulong chain, long ts)
    {
        lock (frames)
        {
            if (!frames.TryGetValue(pid, out var chains)) frames[pid] = chains = new();
            if (!chains.TryGetValue(chain, out var q)) chains[chain] = q = new();
            q.Enqueue(ts);
            while (q.Count > 0 && ts - q.Peek() > 2 * freq) q.Dequeue();   // two seconds kept
        }
    }

    /// <summary>
    /// The program's frames a second over the last second it drew (its busiest swap chain). 0 when it has drawn
    /// nothing for a few seconds (paused, minimized), NaN before it has drawn at all.
    /// </summary>
    public double Rate(uint pid, long now, long frequency)
    {
        freq = frequency;
        lock (frames)
        {
            if (!frames.TryGetValue(pid, out var chains) || chains.Count == 0) return double.NaN;
            double best = double.NaN, kernel = double.NaN;
            foreach (var (chain, q) in chains.ToList())
            {
                if (q.Count == 0) { chains.Remove(chain); continue; }
                long last = q.Last();
                if (now - last > 3 * frequency) { chains.Remove(chain); continue; }   // stopped drawing
                long from = last - frequency;
                int n = q.Count(t => t > from);
                double rate = n;                       // frames in the second up to its newest one
                if ((chain & Kernel) != 0) { if (double.IsNaN(kernel) || rate > kernel) kernel = rate; }
                else if (double.IsNaN(best) || rate > best) best = rate;
            }
            if (double.IsNaN(best)) best = kernel;
            return double.IsNaN(best) ? 0 : best;
        }
    }

    /// <summary>A program's swap chains (and kernel events) with each one's frames in its last second (the probe).</summary>
    public List<(ulong chain, int frames)> Chains(uint pid)
    {
        lock (frames)
        {
            if (!frames.TryGetValue(pid, out var chains)) return new();
            return chains.Where(c => c.Value.Count > 0).Select(c => (c.Key, c.Value.Count(t => t > c.Value.Last() - freq))).ToList();
        }
    }

    /// <summary>The newest frame's time kept, of any program (0: none yet).</summary>
    public long Newest() { lock (frames) return frames.Values.SelectMany(c => c.Values).Where(q => q.Count > 0).Select(q => q.Last()).DefaultIfEmpty(0).Max(); }

    /// <summary>Every program's frames kept now (the probe).</summary>
    public Dictionary<uint, int> Peek() { lock (frames) return frames.ToDictionary(f => f.Key, f => f.Value.Values.Sum(q => q.Count)); }
}
