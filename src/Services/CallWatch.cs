using Isola.App;
using Isola.Island;

namespace Isola.Services;

/// <summary>A call in an app on this computer (Discord, Teams, Zoom, a meeting in a browser), as the island shows it.</summary>
public sealed class CallInfo
{
    /// <summary>The app as people know it ("Discord", "Microsoft Teams", "Chrome").</summary>
    public string App = "";
    /// <summary>Its program, without ".exe", lowercase.</summary>
    public string Exe = "";
    public uint Pid;
    /// <summary>When the call was first seen (the island's clock).</summary>
    public double Started;
    /// <summary>A browser: a call on a website (Meet, a Teams or Zoom web call), named after the browser.</summary>
    public bool InBrowser;
}

/// <summary>
/// Sees calls in any app, not just Phone Link's: an app known for calls recording from a microphone is on a call.
/// It reads the same thing the camera-and-microphone notices do (an active session on a capture device, once a
/// second), so there's no new permission and nothing hooked into the apps.
///
/// A start counts once it has held a moment (a browser's a little longer: a site asking for the microphone for a
/// voice search isn't a call), and an end once the microphone has been let go for a few seconds, so a call app
/// reopening its microphone mid-call (switching devices) doesn't end and restart the timer.
/// </summary>
public sealed class CallWatch
{
    readonly IClock clock;
    readonly Func<List<(uint pid, string exe)>> read;
    readonly Func<bool?> micMuted;
    readonly bool background;
    /// <summary>A call started or ended (Current says which), or the microphone was muted or unmuted.</summary>
    public event Action Changed;
    /// <summary>The call going on now, or null.</summary>
    public CallInfo Current { get; private set; }
    /// <summary>The call that just ended (its line slides away showing it).</summary>
    public CallInfo Last { get; private set; }
    /// <summary>The microphone is muted (for every app: Windows' own mute on the default microphone).</summary>
    public bool MicMuted { get; private set; }

    public const double StartHold = 2, BrowserStartHold = 6, StopHold = 4;

    /// <summary>Apps for calls, by program name, with the name people know.</summary>
    internal static readonly Dictionary<string, string> CallApps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["discord"] = "Discord", ["discordptb"] = "Discord", ["discordcanary"] = "Discord",
        ["ms-teams"] = "Microsoft Teams", ["teams"] = "Microsoft Teams", ["msteams"] = "Microsoft Teams",
        ["zoom"] = "Zoom", ["slack"] = "Slack", ["skype"] = "Skype",
        ["whatsapp"] = "WhatsApp", ["whatsapp.root"] = "WhatsApp",
        ["telegram"] = "Telegram", ["signal"] = "Signal", ["viber"] = "Viber", ["element"] = "Element",
        ["webex"] = "Webex", ["ciscocollabhost"] = "Webex", ["webexhost"] = "Webex",
        ["ringcentral"] = "RingCentral", ["gotomeeting"] = "GoTo Meeting", ["g2mcomm"] = "GoTo Meeting",
        ["phoneexperiencehost"] = "Phone Link", ["mumble"] = "Mumble", ["teamspeak"] = "TeamSpeak", ["ts3client_win64"] = "TeamSpeak",
    };

    /// <summary>Browsers: a call on a website (Google Meet, Teams or Zoom on the web).</summary>
    internal static readonly Dictionary<string, string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Chrome", ["msedge"] = "Edge", ["firefox"] = "Firefox", ["brave"] = "Brave",
        ["opera"] = "Opera", ["vivaldi"] = "Vivaldi", ["arc"] = "Arc", ["zen"] = "Zen",
    };

    CallInfo candidate; double candidateSince, goneSince = double.NaN;
    long timer; bool reading;

    /// <param name="read">what's recording from a microphone now: each process and its program name</param>
    /// <param name="micMuted">whether the default microphone is muted (null: unknown)</param>
    /// <param name="background">read on a worker (it talks to Windows' audio service)</param>
    public CallWatch(IClock clock, Func<List<(uint pid, string exe)>> read, Func<bool?> micMuted = null, bool background = false)
    {
        this.clock = clock; this.read = read; this.micMuted = micMuted; this.background = background;
    }

    /// <summary>What's recording now, read for real: the sessions on capture devices and their programs.</summary>
    public static List<(uint pid, string exe)> Live(Func<List<uint>> recordingPids) =>
        (recordingPids?.Invoke() ?? new()).Select(p => (p, Path.GetFileNameWithoutExtension(Native.Win32.ProcessPath(p) ?? ""))).ToList();

    public void Start() { Ui.Cancel(ref timer); Poll(); }
    public void Stop()
    {
        Ui.Cancel(ref timer);
        candidate = null;
        if (Current != null) { Current = null; Changed?.Invoke(); }
    }

    /// <summary>A made-up call for recordings (ISOLA_SHOWCASE): nothing is watched or recorded.</summary>
    public void Showcase(string app, bool muted, double started)
    {
        Ui.Cancel(ref timer);
        Current = new CallInfo { App = app, Exe = app.ToLowerInvariant(), Started = started };
        MicMuted = muted;
        Changed?.Invoke();
    }

    /// <summary>Muted or unmuted from here (the island's button, the shortcut): shown at once, not on the next look.</summary>
    public void SetMutedNow(bool muted) { mutes++; if (MicMuted != muted) { MicMuted = muted; Changed?.Invoke(); } }

    int mutes;   // a look begun before the button was pressed would show the microphone as it was

    internal void Poll()
    {
        timer = Ui.After(1.0, Poll);
        if (!background) { var (r, m) = Read(); Apply(r, m); return; }
        if (reading) return;
        reading = true; int then = mutes;
        Task.Run(() => { var (r, m) = Read(); Ui.Post(() => { reading = false; Apply(r, then == mutes ? m : null); }); });
    }

    (List<(uint, string)>, bool?) Read()
    {
        List<(uint, string)> r = null; bool? m = null;
        try { r = read?.Invoke(); } catch (Exception ex) { Log.D("call", "couldn't see what's recording: " + ex.Message); }
        try { m = micMuted?.Invoke(); } catch { }
        return (r, m);
    }

    /// <summary>The call among what's recording, the first one found (a call app before a browser).</summary>
    internal static CallInfo Find(List<(uint pid, string exe)> recording)
    {
        CallInfo browser = null;
        foreach (var (pid, exeName) in recording ?? new())
        {
            string exe = (exeName ?? "").ToLowerInvariant();
            if (CallApps.TryGetValue(exe, out var name)) return new CallInfo { App = name, Exe = exe, Pid = pid };
            if (browser == null && Browsers.TryGetValue(exe, out var b)) browser = new CallInfo { App = b, Exe = exe, Pid = pid, InBrowser = true };
        }
        return browser;
    }

    internal void Apply(List<(uint pid, string exe)> recording, bool? muted)
    {
        double now = clock.Now;
        if (muted is bool mm && mm != MicMuted) { MicMuted = mm; if (Current != null) Changed?.Invoke(); }
        if (recording == null) return;
        var seen = Find(recording);
        if (Current != null)
        {
            // the same app still on the microphone: the call goes on
            if (seen != null && seen.Exe == Current.Exe) { goneSince = double.NaN; Current.Pid = seen.Pid; return; }
            if (double.IsNaN(goneSince)) goneSince = now;
            if (now - goneSince < StopHold) return;
            Log.I("call", $"{Current.App}'s call ended after {Paint.Time(now - Current.Started)}");
            Last = Current; Current = null; goneSince = double.NaN;
            Changed?.Invoke();
            // another app's call already going: it's picked up on the next look
            return;
        }
        if (seen == null) { candidate = null; return; }
        if (candidate == null || candidate.Exe != seen.Exe) { candidate = seen; candidateSince = now; }
        if (now - candidateSince < (seen.InBrowser ? BrowserStartHold : StartHold)) return;
        seen.Started = candidateSince;
        Current = seen; candidate = null; goneSince = double.NaN;
        Log.I("call", $"a call in {seen.App}");
        Changed?.Invoke();
    }
}
