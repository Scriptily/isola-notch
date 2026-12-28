using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text.RegularExpressions;
using Isola.App;

namespace Isola.Services;

/// <summary>
/// Keeps a microphone awake while the Sound tab shows its level. Windows' own meter reads a microphone only while
/// something listens to it, so with no app using it Isola has to: it opens the microphone the way the Recording tab
/// of Windows' Sound panel does, throws away what comes in without looking at it, and reads the loudness from
/// Windows' meter. Whoever draws the tab calls <see cref="Want"/> every frame; when the calls stop, however that
/// happens, the microphone is let go within a moment.
/// </summary>
public sealed class MicListener
{
    public enum State { Off, Starting, On, Blocked, Failed }

    /// <summary>How long the tab has to stay on screen first: passing over it doesn't light Windows' microphone sign.</summary>
    public const double StartAfter = 0.3;
    /// <summary>How long after the last <see cref="Want"/> it's let go.</summary>
    public const double StopAfter = 0.6;
    const double Gap = 0.3;   // a longer gap between draws means the tab was left (it's drawn ten times a second at least)

    /// <summary>Opens a microphone by its id until the handle is disposed. Throws <see cref="UnauthorizedAccessException"/>
    /// when Windows' privacy settings block it. None: never listens.</summary>
    public Func<string, IDisposable> Open;
    public Func<double> Now = () => 0;
    public Action Changed = () => { };
    public State Current { get; private set; } = State.Off;

    readonly object gate = new();
    IDisposable handle;
    string wanted;
    int session;   // an opening that finishes after a stop (or for another microphone) closes what it opened
    double since = double.NaN, last;
    long startTimer, stopTimer;

    /// <summary>The level of this microphone is on screen this frame.</summary>
    public void Want(string id)
    {
        if (Open == null || string.IsNullOrEmpty(id)) return;
        double now = Now();
        if (id != wanted) { Stop(); wanted = id; }
        if (double.IsNaN(since) || now - last > Gap) since = now;
        last = now;
        if (stopTimer == 0) stopTimer = Ui.After(StopAfter, StopIfLeft);
        if (Current is State.Off && startTimer == 0)
            startTimer = Ui.After(Math.Max(0.01, StartAfter - (now - since)), () => { startTimer = 0; if (Now() - last <= Gap && Now() - since >= StartAfter - 0.01) Start(); });
    }

    void StopIfLeft()
    {
        stopTimer = 0;
        double left = StopAfter - (Now() - last);
        if (left <= 0.01) Stop(); else stopTimer = Ui.After(left, StopIfLeft);
    }

    /// <summary>Let go now (the island closed, the level turned off).</summary>
    public void Stop()
    {
        Ui.Cancel(ref startTimer); Ui.Cancel(ref stopTimer);
        since = double.NaN; wanted = null;
        IDisposable h;
        lock (gate) { session++; h = handle; handle = null; }
        if (h != null) Task.Run(() => Close(h));
        Set(State.Off);   // one that was blocked is tried again the next time the tab opens
    }

    static void Close(IDisposable h)
    {
        try { h.Dispose(); Log.D("audio", "microphone let go"); } catch (Exception ex) { Log.W("audio", "letting the microphone go: " + ex.Message); }
    }

    void Start()
    {
        int mine; string id = wanted;
        lock (gate) mine = ++session;
        Set(State.Starting);
        Task.Run(() =>
        {
            var end = State.On;
            try
            {
                var h = Open(id);
                bool keep;
                // kept only if it's still wanted: checked and stored together, so a Stop can't slip in between and
                // leave the microphone on
                lock (gate) { keep = mine == session; if (keep) handle = h; }
                if (!keep) { Close(h); return; }
                Log.D("audio", "microphone on, for its level in the Sound tab");
            }
            catch (UnauthorizedAccessException) { end = State.Blocked; Log.D("audio", "microphone blocked by Windows' privacy settings"); }
            catch (Exception ex) { end = State.Failed; Log.W("audio", "couldn't listen to the microphone: " + ex.Message); }
            Ui.Post(() => { if (mine == session) Set(end); });
        });
    }

    void Set(State s) { if (Current == s) return; Current = s; Changed(); }
}

public sealed partial class AudioService
{
    /// <summary>The microphones, the one in use first.</summary>
    public List<OutputDevice> Inputs { get; private set; } = new();
    /// <summary>Keeps the microphone awake for its level (see <see cref="MicListener"/>).</summary>
    public MicListener Listener { get; } = new();

    // Bluetooth transmitters that show up as plain USB sound cards
    [GeneratedRegex(@"\bBT-W\d|\bBTD ?\d|\bJabra Link\b|\bAvantree\b|\bPoly BT\d|\bBluetooth\b|Hands-Free", RegexOptions.IgnoreCase)]
    private static partial Regex Wireless();

    /// <summary>
    /// Whether listening to a microphone would spoil what's playing: Bluetooth earbuds and headsets drop to phone-call
    /// sound the moment their microphone opens. One that might is taken for one that does.
    /// </summary>
    internal static bool DropsQuality(OutputDevice mic, IEnumerable<BtDevice> paired) =>
        Wireless().IsMatch(mic.Name) || IsBluetoothOutput(mic.Bus, mic.Container, mic.Name, paired)
        || mic.Form == FormHeadset && mic.Bus is not ("USB" or "HDAUDIO" or "");

    /// <summary>Opens a microphone and drops what comes in, unread, until the handle is disposed.</summary>
    internal IDisposable ListenTo(string id) => new Drain(cw, id, 0);

    internal sealed class Drain : IDisposable
    {
        readonly IAudioClient client; readonly IAudioCaptureClient capture; readonly Thread thread; volatile bool alive = true;

        public Drain(StrategyBasedComWrappers cw, string id, uint flags)
        {
            var en = NewEnumerator(cw) ?? throw new COMException("no audio service");
            Check(en.GetDevice(id, out var dev));
            Check(dev.Activate(typeof(IAudioClient).GUID, 23, 0, out nint pc));
            client = (IAudioClient)cw.GetOrCreateObjectForComInstance(pc, CreateObjectFlags.UniqueInstance); Marshal.Release(pc);
            nint format = 0;
            try
            {
                Check(client.GetMixFormat(out format));
                Check(client.Initialize(0 /* shared */, flags, 5_000_000 /* half a second */, 0, format, 0));
                Check(client.GetService(typeof(IAudioCaptureClient).GUID, out nint ps));
                capture = (IAudioCaptureClient)cw.GetOrCreateObjectForComInstance(ps, CreateObjectFlags.UniqueInstance); Marshal.Release(ps);
                Check(client.Start());
            }
            catch { Free(); throw; }
            finally { if (format != 0) Marshal.FreeCoTaskMem(format); }
            thread = new Thread(Run) { IsBackground = true, Name = "microphone level", Priority = ThreadPriority.BelowNormal };
            thread.Start();
        }

        static void Check(int hr)
        {
            if (hr == unchecked((int)0x80070005)) throw new UnauthorizedAccessException();
            if (hr < 0) throw new COMException($"0x{hr:X8}", hr);
        }

        void Run()
        {
            try
            {
                while (alive)
                {
                    while (alive && capture.GetNextPacketSize(out uint n) >= 0 && n > 0)
                        if (capture.GetBuffer(out _, out uint frames, out _, out _, out _) < 0 || capture.ReleaseBuffer(frames) < 0) return;   // unplugged
                    Thread.Sleep(50);
                }
            }
            catch { }
        }

        // released now, not whenever the garbage collector gets to it: Windows shows the microphone in use until then
        void Free() { ((ComObject)(object)capture)?.FinalRelease(); ((ComObject)(object)client)?.FinalRelease(); }

        public void Dispose()
        {
            alive = false;
            thread.Join(1000);
            client.Stop();
            Free();
        }
    }
}
