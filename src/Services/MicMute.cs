using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Isola.App;

namespace Isola.Services;

/// <summary>
/// The microphone's mute, for every app at once: Windows' own mute on the default microphone (and on the default
/// for calls, when that's another one), the same switch as in Sound settings. Each app keeps its own mute button
/// as well; this one is under all of them, so one key mutes Discord, Teams and a browser call alike.
/// </summary>
public sealed partial class AudioService
{
    /// <summary>The default microphones (for everything, and for calls), however many that is (0 to 2).</summary>
    List<IAudioEndpointVolume> Microphones()
    {
        var list = new List<IAudioEndpointVolume>();
        var ids = new HashSet<string>();
        if (enumr == null) return list;
        foreach (int role in new[] { 0 /*console*/, 2 /*communications*/ })
        {
            if (enumr.GetDefaultAudioEndpoint(1 /*capture*/, role, out var dev) < 0 || dev == null) continue;
            if (dev.GetId(out string id) < 0 || !ids.Add(id ?? "")) continue;
            if (dev.Activate(typeof(IAudioEndpointVolume).GUID, 23, 0, out nint pv) < 0 || pv == 0) continue;
            list.Add((IAudioEndpointVolume)cw.GetOrCreateObjectForComInstance(pv, CreateObjectFlags.None));
            Marshal.Release(pv);
        }
        return list;
    }

    /// <summary>Whether the microphone is muted (the default one); null when there's no microphone.</summary>
    public bool? MicMuted()
    {
        try
        {
            var mics = Microphones();
            if (mics.Count == 0) return null;
            return mics[0].GetMute(out bool m) >= 0 ? m : null;
        }
        catch { return null; }
    }

    /// <summary>Mutes or unmutes the microphone for every app. False when there's none or Windows said no.</summary>
    public bool SetMicMuted(bool muted)
    {
        try
        {
            var mics = Microphones();
            bool ok = mics.Count > 0;
            var ctx = Guid.Empty;
            foreach (var m in mics) ok &= m.SetMute(muted, in ctx) >= 0;
            Log.I("audio", (muted ? "microphone muted" : "microphone on") + (ok ? "" : " (not everywhere)"));
            return ok;
        }
        catch (Exception ex) { Log.W("audio", "couldn't change the microphone's mute: " + ex.Message); return false; }
    }
}
