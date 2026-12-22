using Isola.App;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace Isola.Services;

/// <summary>
/// Says when a Bluetooth or Wi-Fi adapter comes or goes: a USB one plugged in, a laptop's own put back after sleep. They
/// were looked for once, as Isola started, so one that came later never showed and one that had been replaced didn't answer.
/// </summary>
static class RadioWatch
{
    static DeviceWatcher watcher;
    static long timer;
    /// <summary>The adapters aren't the ones there were (on the UI thread).</summary>
    public static event Action Changed;

    public static void Start()
    {
        if (watcher != null) return;
        try
        {
            watcher = DeviceInformation.CreateWatcher(Radio.GetDeviceSelector());
            bool listed = false;   // the ones already there come first, and are no news
            watcher.Added += (_, _) => { if (Volatile.Read(ref listed)) Ui.Post(Soon); };
            watcher.Removed += (_, _) => Ui.Post(Soon);
            watcher.Updated += (_, _) => { };   // Windows only goes on telling a watcher that listens for all three
            watcher.EnumerationCompleted += (_, _) => Volatile.Write(ref listed, true);
            watcher.Start();
        }
        catch (Exception ex) { Log.D("radio", "can't watch for adapters: " + ex.Message); }
    }

    /// <summary>Once for a burst (one adapter is several devices), when it has had a moment to start.</summary>
    static void Soon()
    {
        Ui.Cancel(ref timer);
        timer = Ui.After(1.5, () => { timer = 0; Log.I("radio", "a wireless adapter came or went"); Changed?.Invoke(); });
    }
}
