using System.Runtime.InteropServices.WindowsRuntime;
using Isola.App;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;

namespace Isola.Services;

/// <summary>
/// A mirror in the island: the camera's picture, flipped like a mirror, while the Mirror tab is on screen, and the
/// camera off the moment it isn't. Whoever draws the tab calls <see cref="Want"/> every frame; when the calls stop
/// (the tab left, the island closed) the camera is let go within a moment, so nothing can leave it on.
/// </summary>
public sealed class CameraMirror
{
    public enum State { Off, Starting, On, NoCamera, Blocked, Failed }

    /// <summary>How long the tab has to stay on screen before the camera starts: swiping past it doesn't light the camera.</summary>
    public const double StartAfter = 0.3;
    /// <summary>How long after the last <see cref="Want"/> the camera is let go.</summary>
    public const double StopAfter = 0.5;
    /// <summary>A gap between draws longer than this means the tab was left (it's drawn 30 times a second while shown).</summary>
    const double Gap = 0.15;
    /// <summary>The widest picture kept: the island shows it a few hundred pixels wide.</summary>
    public const int MaxWidth = 960;

    /// <summary>Opens the camera and sends its frames (BGRA, with their row stride) until the handle is disposed;
    /// null when there's no camera. Throws <see cref="UnauthorizedAccessException"/> when Windows' privacy settings block it.</summary>
    public Func<Action<int, int, int, byte[]>, Task<IDisposable>> Open = OpenCamera;
    public Func<double> Now = () => 0;

    public State Current { get; private set; } = State.Off;
    /// <summary>Raised on the UI thread when a frame arrives or the state changes.</summary>
    public event Action Changed;

    readonly object gate = new();
    (int w, int h, byte[] px) frame;
    int frameNo, framePosted;
    IDisposable handle;
    int session;   // a start that finishes after a stop (or a newer start) closes what it opened
    double wantedSince = double.NaN, lastWant;
    long startTimer, stopTimer;

    /// <summary>The latest frame (mirrored, opaque BGRA) and its number, which changes with every new frame.</summary>
    public (int w, int h, byte[] px, int no) Frame { get { lock (gate) return (frame.w, frame.h, frame.px, frameNo); } }

    /// <summary>The tab is on screen this frame.</summary>
    public void Want()
    {
        double now = Now();
        if (double.IsNaN(wantedSince) || now - lastWant > Gap) wantedSince = now;
        lastWant = now;
        Ui.Cancel(ref stopTimer);
        stopTimer = Ui.After(StopAfter, StopIfLeft);
        if (Current is State.Off && startTimer == 0)
            startTimer = Ui.After(Math.Max(0.01, StartAfter - (now - wantedSince)), () => { startTimer = 0; if (Now() - lastWant <= Gap && Now() - wantedSince >= StartAfter - 0.01) _ = Start(); });
    }

    void StopIfLeft()
    {
        stopTimer = 0;
        if (Now() - lastWant >= StopAfter - 0.01) Stop();
        else stopTimer = Ui.After(StopAfter, StopIfLeft);
    }

    /// <summary>Let the camera go now (the island closed).</summary>
    public void Stop()
    {
        Ui.Cancel(ref startTimer); Ui.Cancel(ref stopTimer);
        wantedSince = double.NaN;
        IDisposable h;
        lock (gate) { session++; h = handle; handle = null; frame = default; }
        if (h != null) { try { h.Dispose(); } catch (Exception ex) { Log.E("mirror", "closing the camera failed", ex); } Log.D("mirror", "camera off"); }
        // an error stays to be read the next time the tab opens; it's tried again then
        if (Current is State.On or State.Starting or State.NoCamera or State.Blocked or State.Failed) Set(State.Off);
    }

    async Task Start()
    {
        int mine;
        lock (gate) mine = ++session;
        Set(State.Starting);
        Log.D("mirror", "camera on");
        try
        {
            var h = await Open((w, h, stride, px) => OnFrame(mine, w, h, stride, px));
            if (h == null) { Ui.Run(() => { if (mine == session) Set(State.NoCamera); }); return; }
            // kept only if it's still wanted: checked and stored together, so a Stop on the UI thread can't slip
            // between them and leave the camera on
            bool keep;
            lock (gate) { keep = mine == session; if (keep) handle = h; }
            if (!keep) { h.Dispose(); Log.D("mirror", "left before the camera opened: closed again"); }
        }
        catch (UnauthorizedAccessException) { Ui.Run(() => { if (mine == session) Set(State.Blocked); }); Log.D("mirror", "camera blocked by privacy settings"); }
        catch (Exception ex) { Ui.Run(() => { if (mine == session) Set(State.Failed); }); Log.E("mirror", "opening the camera failed", ex); }
    }

    void OnFrame(int mine, int w, int h, int stride, byte[] px)
    {
        if (mine != session) return;
        var (ow, oh, o) = Mirror(w, h, stride, px);
        lock (gate) { frame = (ow, oh, o); frameNo++; }
        // one wake-up per batch of frames: a slow draw doesn't queue up a backlog
        if (Interlocked.Exchange(ref framePosted, 1) == 0)
            Ui.Post(() => { framePosted = 0; if (mine != session) return; if (Current != State.On) Set(State.On); else Changed?.Invoke(); });
    }

    void Set(State s) { if (Current == s) return; Current = s; Changed?.Invoke(); }

    /// <summary>
    /// A camera frame as a mirror shows it: flipped left to right, made opaque (some cameras leave alpha at 0), and
    /// halved until it's no wider than <see cref="MaxWidth"/>.
    /// </summary>
    public static (int w, int h, byte[] px) Mirror(int w, int h, int stride, byte[] src)
    {
        int step = 1;
        while (w / step > MaxWidth) step *= 2;
        int ow = w / step, oh = h / step;
        var o = new byte[ow * oh * 4];
        for (int y = 0; y < oh; y++)
        {
            int si = y * step * stride, di = y * ow * 4;
            for (int x = 0; x < ow; x++)
            {
                int s = si + (w - 1 - x * step) * 4, d = di + x * 4;
                o[d] = src[s]; o[d + 1] = src[s + 1]; o[d + 2] = src[s + 2]; o[d + 3] = 255;
            }
        }
        return (ow, oh, o);
    }

    // ---- the real camera ---------------------------------------------------

    static async Task<IDisposable> OpenCamera(Action<int, int, int, byte[]> onFrame)
    {
        var (group, info) = await PickCamera();
        if (group == null) return null;
        Log.First("mirror", "opening the camera");
        var mc = new MediaCapture();
        var settings = new MediaCaptureInitializationSettings
        {
            SourceGroup = group, StreamingCaptureMode = StreamingCaptureMode.Video,
            MemoryPreference = MediaCaptureMemoryPreference.Cpu, SharingMode = MediaCaptureSharingMode.ExclusiveControl,
        };
        bool shared = false;
        try { await mc.InitializeAsync(settings); }
        catch (UnauthorizedAccessException) { mc.Dispose(); throw; }
        catch (Exception ex) when ((uint)ex.HResult == 0x80070005) { mc.Dispose(); throw new UnauthorizedAccessException(ex.Message); }
        catch (Exception ex)
        {
            // in a call already (Teams, a browser): look through it read-only instead of taking it over
            Log.D("mirror", $"camera busy ({ex.HResult:X8}), opening it shared");
            mc.Dispose();
            mc = new MediaCapture();
            settings.SharingMode = MediaCaptureSharingMode.SharedReadOnly;
            shared = true;
            try { await mc.InitializeAsync(settings); } catch { mc.Dispose(); throw; }
        }
        try
        {
            var source = mc.FrameSources[info.Id];
            if (!shared)
            {
                // the smallest format that's still sharp in the island (the camera's full size is wasted work)
                var fmt = source.SupportedFormats
                    .Where(f => f.VideoFormat.Width >= 480 && f.FrameRate.Denominator > 0 && f.FrameRate.Numerator / (double)f.FrameRate.Denominator >= 24)
                    .OrderBy(f => f.VideoFormat.Width).ThenByDescending(f => f.FrameRate.Numerator / (double)f.FrameRate.Denominator).FirstOrDefault();
                if (fmt != null) try { await source.SetFormatAsync(fmt); } catch (Exception ex) { Log.D("mirror", "couldn't pick a smaller format: " + ex.Message); }
            }
            var reader = await mc.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
            reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            var buffer = new Windows.Storage.Streams.Buffer(0);
            reader.FrameArrived += (r, _) =>
            {
                try
                {
                    using var f = r.TryAcquireLatestFrame();
                    var sb = f?.VideoMediaFrame?.SoftwareBitmap;
                    if (sb == null) return;
                    using var bgra = sb.BitmapPixelFormat == BitmapPixelFormat.Bgra8 ? null : SoftwareBitmap.Convert(sb, BitmapPixelFormat.Bgra8);
                    var b = bgra ?? sb;
                    uint need = (uint)(b.PixelWidth * b.PixelHeight * 4);
                    if (buffer.Capacity < need) buffer = new Windows.Storage.Streams.Buffer(need);
                    b.CopyToBuffer(buffer);
                    var px = new byte[need];
                    buffer.CopyTo(0, px, 0, (int)need);
                    onFrame(b.PixelWidth, b.PixelHeight, b.PixelWidth * 4, px);
                }
                catch (Exception ex) { Log.D("mirror", "frame skipped: " + ex.Message); }
            };
            var status = await reader.StartAsync();
            if (status != MediaFrameReaderStartStatus.Success) throw new InvalidOperationException("the camera didn't start: " + status);
            Log.D("mirror", $"camera open{(shared ? " (shared)" : "")}");
            return new Handle(mc, reader);
        }
        catch { mc.Dispose(); throw; }
    }

    static async Task<(MediaFrameSourceGroup, MediaFrameSourceInfo)> PickCamera()
    {
        var groups = await MediaFrameSourceGroup.FindAllAsync();
        // a color camera, the one facing you first (a laptop's front camera over a rear or an IR one)
        var found = groups.SelectMany(g => g.SourceInfos.Select(i => (g, i)))
            .Where(p => p.i.SourceKind == MediaFrameSourceKind.Color && p.i.MediaStreamType is MediaStreamType.VideoPreview or MediaStreamType.VideoRecord)
            .OrderBy(p => p.i.DeviceInformation?.EnclosureLocation?.Panel == Panel.Front ? 0 : p.i.DeviceInformation?.EnclosureLocation == null ? 1 : 2)
            .ThenBy(p => p.i.MediaStreamType == MediaStreamType.VideoPreview ? 0 : 1)
            .FirstOrDefault();
        return (found.g, found.i);
    }

    sealed class Handle(MediaCapture mc, MediaFrameReader reader) : IDisposable
    {
        public void Dispose()
        {
            // stopped off the UI thread: a camera driver can take a while to let go
            Task.Run(async () =>
            {
                try { await reader.StopAsync(); } catch { }
                reader.Dispose();
                mc.Dispose();
            });
        }
    }
}

/// <summary>
/// Whether Windows' privacy settings keep Isola from the camera, read from where Windows keeps that consent (no
/// camera is touched to find out): an administrator's policy, the switch for the whole PC, yours, and the one for
/// desktop apps (or, from the Store, Isola's own).
/// </summary>
public static partial class CameraPrivacy
{
    const string Consent = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam";

    /// <summary>Reads a registry value: hive ("HKLM" or "HKCU"), key, name. Tests stand in for it.</summary>
    public static Func<string, string, string, object> Read = RealRead;
    /// <summary>The package's family name in the Store version (its own camera switch is under that), else null.</summary>
    public static string PackageFamily = Family();

    static (string why, double at)? cache;

    /// <summary>Why the camera is blocked, or null when it isn't; read again at most every few seconds.</summary>
    public static string Blocked(double now)
    {
        if (cache is { } c && now - c.at < 3 && now >= c.at) return c.why;
        string why = BlockedNow();
        cache = (why, now);
        return why;
    }

    public static void Forget() => cache = null;

    public static string BlockedNow()
    {
        static bool Deny(object v) => v is string s && s.Equals("Deny", StringComparison.OrdinalIgnoreCase);
        // 2: "force deny", set by an organization
        if (Read("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessCamera") is int p && p == 2) return "Your organization blocks the camera";
        if (Deny(Read("HKLM", Consent, "Value"))) return "Camera access is off for this PC in Windows";
        if (Deny(Read("HKCU", Consent, "Value"))) return "Camera access is off in Windows";
        if (PackageFamily == null ? Deny(Read("HKCU", Consent + @"\NonPackaged", "Value")) : Deny(Read("HKCU", Consent + "\\" + PackageFamily, "Value")))
            return PackageFamily == null ? "Desktop apps can't use the camera in Windows" : "Isola can't use the camera in Windows";
        return null;
    }

    static object RealRead(string hive, string key, string name)
    {
        try
        {
            using var k = (hive == "HKLM" ? Microsoft.Win32.Registry.LocalMachine : Microsoft.Win32.Registry.CurrentUser).OpenSubKey(key);
            return k?.GetValue(name);
        }
        catch { return null; }
    }

    [System.Runtime.InteropServices.LibraryImport("kernel32.dll", StringMarshalling = System.Runtime.InteropServices.StringMarshalling.Utf16)]
    private static partial int GetCurrentPackageFamilyName(ref int length, [System.Runtime.InteropServices.Out] char[] name);

    static string Family()
    {
        try
        {
            int len = 0;
            if (GetCurrentPackageFamilyName(ref len, null) == 15700) return null;   // not packaged
            var buf = new char[len];
            return GetCurrentPackageFamilyName(ref len, buf) == 0 ? new string(buf, 0, Math.Max(0, len - 1)) : null;
        }
        catch { return null; }
    }
}
