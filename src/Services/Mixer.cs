using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Isola.App;

namespace Isola.Services;

[GeneratedComInterface, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
public partial interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out uint n);
    [PreserveSig] int Item(uint i, out IMMDevice dev);
}

[GeneratedComInterface, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
public partial interface IAudioSessionManager2
{
    [PreserveSig] int GetAudioSessionControl(nint guid, uint flags, out nint ctl);
    [PreserveSig] int GetSimpleAudioVolume(nint guid, uint flags, out nint vol);
    [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e);
}

[GeneratedComInterface, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
public partial interface IAudioSessionEnumerator
{
    [PreserveSig] int GetCount(out int n);
    [PreserveSig] int GetSession(int i, out IAudioSessionControl2 s);
}

/// <summary>IAudioSessionControl and IAudioSessionControl2, flattened in vtable order.</summary>
[GeneratedComInterface, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d")]
public partial interface IAudioSessionControl2
{
    [PreserveSig] int GetState(out int state);
    [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
    [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, in Guid ctx);
    [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
    [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, in Guid ctx);
    [PreserveSig] int GetGroupingParam(out Guid g);
    [PreserveSig] int SetGroupingParam(in Guid g, in Guid ctx);
    [PreserveSig] int RegisterAudioSessionNotification(nint cb);
    [PreserveSig] int UnregisterAudioSessionNotification(nint cb);
    [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetProcessId(out uint pid);
    [PreserveSig] int IsSystemSoundsSession();
}

/// <summary>A session's per-channel volumes, which the Volume mixer doesn't show.</summary>
[GeneratedComInterface, Guid("1C158861-B533-4B30-B1CF-E853E51C59B8")]
public partial interface IChannelAudioVolume
{
    [PreserveSig] int GetChannelCount(out uint n);
    [PreserveSig] int SetChannelVolume(uint i, float v, in Guid ctx);
    [PreserveSig] int GetChannelVolume(uint i, out float v);
}

[GeneratedComInterface, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
public partial interface ISimpleAudioVolume
{
    [PreserveSig] int SetMasterVolume(float v, in Guid ctx);
    [PreserveSig] int GetMasterVolume(out float v);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, in Guid ctx);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

/// <summary>
/// IPolicyConfig: how every audio switcher (EarTrumpet, SoundSwitch, the
/// Windows sound panel itself) sets the default device. It is not a
/// documented interface - the one exception in this project - so it is used
/// only for "make this the default output", and if it ever stops working the
/// island opens Sound settings instead.
/// </summary>
[GeneratedComInterface, Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
public partial interface IPolicyConfig
{
    [PreserveSig] int GetMixFormat(nint a, nint b);
    [PreserveSig] int GetDeviceFormat(nint a, int b, nint c);
    [PreserveSig] int ResetDeviceFormat(nint a);
    [PreserveSig] int SetDeviceFormat(nint a, nint b, nint c);
    [PreserveSig] int GetProcessingPeriod(nint a, int b, nint c, nint d);
    [PreserveSig] int SetProcessingPeriod(nint a, nint b);
    [PreserveSig] int GetShareMode(nint a, nint b);
    [PreserveSig] int SetShareMode(nint a, nint b);
    [PreserveSig] int GetPropertyValue(nint a, int b, nint c, nint d);
    [PreserveSig] int SetPropertyValue(nint a, int b, nint c, nint d);
    [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
}

/// <summary>A sound device: speakers and headphones, or a microphone.</summary>
public sealed class OutputDevice
{
    public string Id = "", Name = ""; public bool Default; public float Volume; public bool Muted; internal IAudioEndpointVolume Vol;
    /// <summary>A microphone, and whether an app other than Isola is recording from it.</summary>
    public bool Input, InUse;
    /// <summary>
    /// Its volume can't be changed: the device gives Windows a range with nothing in it (some USB microphones: -128 dB to
    /// -128 dB). Windows takes a new volume without a word, and it's back at 100% a moment later.
    /// </summary>
    public bool Fixed;
    internal string Bus = ""; internal Guid Container; internal uint Form;
    /// <summary>How loud it is right now, 0 to 1 (a microphone's reads 0 while nothing listens to it).</summary>
    internal Func<float> Peak = () => 0;
}
public sealed class AppSession
{
    public string Key = "", Name = "", ExePath = ""; public uint Pid; public float Volume; public bool Muted; public bool Active;
    /// <summary>Every stream of the app (a call and its ringtone, a game and its launcher): they move together.</summary>
    internal readonly List<ISimpleAudioVolume> Vols = new();
    internal readonly List<Func<float>> Peaks = new();
    /// <summary>The loudest of its streams right now, 0 to 1, before its own volume; 0 when it's muted.</summary>
    public float Peak { get { float p = 0; if (!Muted) foreach (var f in Peaks) p = Math.Max(p, f()); return p; } }
}

public sealed partial class AudioService
{
    static readonly Guid CLSID_PolicyConfig = new("870af99c-171d-4f9e-af0d-e63df40c2bc9");
    public List<OutputDevice> Outputs { get; private set; } = new();
    public List<AppSession> Apps { get; private set; } = new();
    readonly Dictionary<uint, (string name, string exe)> procCache = new();

    int mixerBusy;
    /// <summary>The outputs have been read once, so none listed means this PC has none (and not "still reading").</summary>
    public bool MixerRead { get; internal set; }

    /// <summary>
    /// Re-read devices and app sessions on a worker thread (Core Audio objects
    /// are free-threaded), then swap the lists in on the UI thread. Enumerating
    /// endpoints and sessions and reading every app's version info took long
    /// enough on the UI thread to freeze the tab transition.
    /// </summary>
    public void RefreshMixerAsync(Action done)
    {
        if (Interlocked.Exchange(ref mixerBusy, 1) == 1) return;
        Task.Run(() =>
        {
            try { RefreshMixer(); }
            finally { MixerRead = true; Interlocked.Exchange(ref mixerBusy, 0); }
            Ui.Post(done);
        });
    }

    /// <summary>Re-read devices and app sessions. Builds new lists and swaps them in, so readers never see a half-built one.</summary>
    public void RefreshMixer()
    {
        if (enumr == null) return;
        try
        {
            Outputs = Devices(false, out var def);
            Inputs = Devices(true, out _);

            var apps = new Dictionary<string, AppSession>();
            if (def != null && def.Activate(typeof(IAudioSessionManager2).GUID, 23, 0, out nint pm) >= 0)
            {
                var mgr = (IAudioSessionManager2)cw.GetOrCreateObjectForComInstance(pm, CreateObjectFlags.None); Marshal.Release(pm);
                if (mgr.GetSessionEnumerator(out var en) >= 0 && en != null)
                {
                    en.GetCount(out int n);
                    for (int i = 0; i < n; i++)
                    {
                        if (en.GetSession(i, out var s) < 0 || s == null) continue;
                        if (s.IsSystemSoundsSession() == 0) continue;     // S_OK means it *is* system sounds
                        s.GetState(out int state);
                        if (state == 2) continue;                          // expired
                        s.GetProcessId(out uint pid);
                        if (pid == 0) continue;
                        var vol = s as ISimpleAudioVolume;
                        if (vol == null) continue;
                        var (name, exe) = ProcName(pid);
                        if (name.Length == 0) continue;                    // its app has exited
                        s.GetDisplayName(out string dn);
                        if (!string.IsNullOrWhiteSpace(dn) && !dn.StartsWith('@')) name = dn;
                        // one row per app: several sessions (Chrome tabs) share the exe
                        string key = string.IsNullOrEmpty(exe) ? "pid:" + pid : exe.ToLowerInvariant();
                        vol.GetMasterVolume(out float v); vol.GetMute(out bool mu);
                        Join(apps, new AppSession { Key = key, Name = name, ExePath = exe, Pid = pid, Volume = v, Muted = mu, Active = state == 1, Vols = { vol }, Peaks = { PeakOf(s as IAudioMeterInformation) } });
                    }
                }
            }
            Apps = apps.Values.OrderByDescending(a => a.Active).ThenBy(a => a.Name).ToList();
        }
        catch (Exception ex) { Log.W("audio", "mixer refresh failed: " + ex.Message); }
    }

    static bool NoRange(IAudioEndpointVolume v) => v.GetVolumeRange(out float lo, out float hi, out _) >= 0 && NoRange(lo, hi);
    internal static bool NoRange(float min, float max) => max - min < 0.001f;

    static Func<float> PeakOf(IAudioMeterInformation m) => m == null ? () => 0 : () => { try { return m.GetPeakValue(out float p) >= 0 ? p : 0; } catch { return 0; } };

    /// <summary>The outputs, or the microphones, that are plugged in and on: the default one first.</summary>
    List<OutputDevice> Devices(bool input, out IMMDevice def)
    {
        int flow = input ? 1 : 0;
        string defId = null;
        // a microphone's default is the one for everything (role 0), as its mute is; an output's is the one for media
        if (enumr.GetDefaultAudioEndpoint(flow, input ? 0 : 1, out def) >= 0 && def != null) def.GetId(out defId); else def = null;
        var list = new List<OutputDevice>();
        if (enumr.EnumAudioEndpoints(flow, 1, out nint pc) >= 0 && pc != 0)
        {
            var col = (IMMDeviceCollection)cw.GetOrCreateObjectForComInstance(pc, CreateObjectFlags.None); Marshal.Release(pc);
            col.GetCount(out uint n);
            for (uint i = 0; i < n; i++)
            {
                if (col.Item(i, out var d) < 0 || d == null) continue;
                d.GetId(out string id);
                var od = new OutputDevice { Id = id, Name = FriendlyName(d) ?? (input ? "Microphone" : "Output"), Default = id == defId, Input = input };
                if (d.Activate(typeof(IAudioEndpointVolume).GUID, 23, 0, out nint pv) >= 0)
                {
                    od.Vol = (IAudioEndpointVolume)cw.GetOrCreateObjectForComInstance(pv, CreateObjectFlags.None); Marshal.Release(pv);
                    od.Vol.GetMasterVolumeLevelScalar(out od.Volume); od.Vol.GetMute(out od.Muted);
                    od.Fixed = NoRange(od.Vol);
                }
                if (od.Default && d.Activate(typeof(IAudioMeterInformation).GUID, 23, 0, out nint pm) >= 0)
                {
                    od.Peak = PeakOf((IAudioMeterInformation)cw.GetOrCreateObjectForComInstance(pm, CreateObjectFlags.None)); Marshal.Release(pm);
                }
                if (input && od.Default) { od.Bus = FriendlyName(d, PKEY_EnumeratorName) ?? ""; od.Container = Container(d); od.Form = FormOf(d); od.InUse = RecordingFrom(d).Any(); }
                list.Add(od);
            }
        }
        return list.OrderByDescending(o => o.Default).ThenBy(o => o.Name).ToList();
    }

    /// <summary>One row for an app's several streams, showing the volume of one that's playing.</summary>
    internal static void Join(Dictionary<string, AppSession> apps, AppSession s)
    {
        if (!apps.TryGetValue(s.Key, out var have)) { apps[s.Key] = s; return; }
        have.Vols.AddRange(s.Vols); have.Peaks.AddRange(s.Peaks);
        if (s.Active && !have.Active) { have.Active = true; have.Volume = s.Volume; have.Muted = s.Muted; }
    }

    (string, string) ProcName(uint pid)
    {
        lock (procCache) return ProcNameLocked(pid);   // the mixer and the app meters both read it on workers
    }

    (string, string) ProcNameLocked(uint pid)
    {
        if (procCache.TryGetValue(pid, out var c)) return c;
        string exe = Native.Win32.ProcessPath(pid) ?? "", desc = "";
        try { if (exe.Length > 0) desc = FileVersionInfo.GetVersionInfo(exe).FileDescription; } catch { }
        string name = NameFor(exe, desc, () => { try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; } catch { return null; } });
        // a process that's gone isn't cached: its number can come back as another app
        return name.Length == 0 ? (name, exe) : procCache[pid] = (name, exe);
    }

    /// <summary>
    /// An app's name in the mixer: its description, else its file name, else (a process whose path can't be read: an
    /// elevated or protected one) the name Windows lists it under. Empty for a process that has exited, whose session
    /// lingers until Windows lets it go: it's left out. It showed as "PID 17228".
    /// </summary>
    internal static string NameFor(string exe, string description, Func<string> liveName)
    {
        string name = !string.IsNullOrWhiteSpace(description) ? description : exe.Length > 0 ? Path.GetFileNameWithoutExtension(exe) : liveName() ?? "";
        name = name.Trim();
        return name.Length > 28 ? name[..28].Trim() : name;
    }

    public void SetDeviceVolume(OutputDevice d, float v) { if (d.Fixed) return; try { d.Vol?.SetMasterVolumeLevelScalar(Math.Clamp(v, 0, 1), volCb.Ours); d.Volume = v; if (d.Default && !d.Input) Volume = v; } catch { } }
    public void ToggleDeviceMute(OutputDevice d) { try { d.Vol?.SetMute(!d.Muted, volCb.Ours); d.Muted = !d.Muted; if (d.Default && !d.Input) Muted = d.Muted; } catch { } }
    public void SetAppVolume(AppSession a, float v) 
    {
        v = Math.Clamp(v, 0, 1); a.Volume = v;
        foreach (var s in a.Vols) try { s.SetMasterVolume(v, Guid.Empty); } catch { }   // one that has ended doesn't stop the rest
    }
    public void ToggleAppMute(AppSession a)
    {
        a.Muted = !a.Muted;
        // every stream of that app, as the Volume mixer does: only its first was, so a call went on in a "muted" app
        foreach (var s in a.Vols) try { s.SetMute(a.Muted, Guid.Empty); } catch { }
        Log.I("audio", $"{a.Name} {(a.Muted ? "muted" : "unmuted")}");
    }

    /// <summary>
    /// A device's own Properties window (General, Levels, Enhancements, Advanced, Spatial sound), without the Sound window
    /// it's usually reached from. Not Windows 11's page in Settings: that one leaves some of it to this window.
    /// </summary>
    internal static (string what, string args) PropertiesOf(string id) => ("rundll32.exe", "shell32.dll,Control_RunDLL mmsys.cpl,," + id + ",general");

    internal Func<OutputDevice, bool> Switch;   // tests stand in for Windows

    /// <summary>Makes an output, or a microphone, the one Windows uses for everything.</summary>
    public bool SetDefault(OutputDevice d)
    {
        if (Switch != null) return Switch(d);
        try
        {
            int hr = CoCreateInstance(CLSID_PolicyConfig, 0, 1 /*INPROC*/, typeof(IPolicyConfig).GUID, out nint p);
            if (hr < 0) throw new COMException("PolicyConfig", hr);
            var pc = (IPolicyConfig)cw.GetOrCreateObjectForComInstance(p, CreateObjectFlags.None); Marshal.Release(p);
            Log.First("audio", "changing the default " + (d.Input ? "microphone" : "output"));
            for (int role = 0; role <= 2; role++) pc.SetDefaultEndpoint(d.Id, role);
            Log.I("audio", $"default {(d.Input ? "microphone" : "output")} set to {d.Name}");
            return true;
        }
        catch (Exception ex)
        {
            Log.W("audio", "couldn't set the default device (" + ex.Message + "); opening Sound settings");
            Services.Shell.Open("ms-settings:sound");
            return false;
        }
    }
}
