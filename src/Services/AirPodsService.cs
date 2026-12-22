using Isola.App;
using Windows.Devices.Bluetooth.Advertisement;

namespace Isola.Services;

public sealed class AirPodsState
{
    public string Name = "AirPods";
    public int Left = -1, Right = -1, Case = -1;           // percent, -1 unknown
    public bool LeftCharging, RightCharging, CaseCharging;
    public bool? LeftInEar, RightInEar, LidOpen;
    public bool Connected;
    public double UpdatedAt = -1e9;
    public string Source = "";                             // "BLE" once read
    public int Lowest => new[] { Left, Right }.Where(v => v >= 0).DefaultIfEmpty(-1).Min();
}

/// <summary>
/// Live AirPods detail: per-bud and case battery, charging, in-ear and lid, decoded from Apple's BLE "proximity
/// pairing" broadcast - the same public advertisement the iPhone's battery popup reads. Batteries come in 10% steps,
/// as the broadcast has them. (It used to prefer MagicPods' log, a paid third-party app, for exact percentages;
/// that was dropped so Isola needs nothing else installed.)
/// </summary>
public sealed partial class AirPodsService
{
    readonly IClock clock;
    public AirPodsState State { get; } = new();
    public event Action Changed;                    // UI thread
    BluetoothLEAdvertisementWatcher ble;
    long pollTimer;
    public Func<bool> AirPodsConnected = () => false;

    public AirPodsService(IClock c) { clock = c; }

    public void Start()
    {
        Log.I("airpods", "reading the AirPods' own broadcasts");
        EnsureBle();
        SchedulePoll();
    }

    /// <summary>
    /// Bluetooth's device list changed (AirPods connected or left): decide now.
    /// The check used to wait for its next timer, two minutes when the AirPods
    /// weren't connected yet as the island started, so the island showed nothing
    /// for them for up to two minutes.
    /// </summary>
    public void DevicesChanged()
    {
        bool now = AirPodsConnected();
        if (now == connectedSeen) return;
        connectedSeen = now;
        EnsureBle();
        SchedulePoll();
    }
    bool connectedSeen;
    internal bool BleRunning => ble != null;

    void SchedulePoll()
    {
        Ui.Cancel(ref pollTimer);
        pollTimer = Ui.After(AirPodsConnected() ? 20 : 120, () => { EnsureBle(); SchedulePoll(); });
    }

    // ---- the broadcast ---------------------------------------------------------

    void EnsureBle()
    {
        bool want = AirPodsConnected();
        // Windows ends the watcher when Bluetooth goes off or the PC sleeps, and never starts it again
        if (ble?.Status == BluetoothLEAdvertisementWatcherStatus.Aborted) { ble = null; Log.I("airpods", "BLE watcher was ended by Windows"); }
        if (want && ble == null)
        {
            try
            {
                ble = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
                ble.SignalStrengthFilter.InRangeThresholdInDBm = -65;   // only our own, close by
                var f = new BluetoothLEManufacturerData { CompanyId = 0x004C };
                ble.AdvertisementFilter.Advertisement.ManufacturerData.Add(f);
                ble.Received += (_, a) =>
                {
                    foreach (var md in a.Advertisement.ManufacturerData)
                    {
                        if (md.CompanyId != 0x004C) continue;
                        var bytes = new byte[md.Data.Length];
                        using (var rd = Windows.Storage.Streams.DataReader.FromBuffer(md.Data)) rd.ReadBytes(bytes);
                        var d = Decode(bytes);
                        if (d != null) Ui.Post(() => Apply(d));
                    }
                };
                ble.Start();
                Log.I("airpods", "BLE watcher started");
            }
            catch (Exception ex) { Log.W("airpods", "BLE watcher failed: " + ex.Message); ble = null; }
        }
        else if (!want && ble != null) { try { ble.Stop(); } catch { } ble = null; Log.I("airpods", "BLE watcher stopped"); }
    }

    void Apply(AirPodsState d)
    {
        bool changed = d.Left != State.Left || d.Right != State.Right || d.Case != State.Case || d.LidOpen != State.LidOpen;
        State.Left = d.Left; State.Right = d.Right; if (d.Case >= 0) State.Case = d.Case;
        State.LeftCharging = d.LeftCharging; State.RightCharging = d.RightCharging; State.CaseCharging = d.CaseCharging;
        State.LeftInEar = d.LeftInEar; State.RightInEar = d.RightInEar; State.LidOpen = d.LidOpen;
        State.UpdatedAt = clock.Now; State.Source = "BLE";
        if (changed) { Log.D("airpods", $"from the broadcast: left {State.Left}% right {State.Right}% case {State.Case}%"); Changed?.Invoke(); }
    }

    /// <summary>
    /// Decode Apple's proximity-pairing manufacturer data (type 0x07, 25 bytes).
    /// Battery nibbles are 0-10 (x10%), 15 = unknown; which nibble is left
    /// depends on which bud is "primary" (status bit 0x20). Public for tests.
    /// </summary>
    public static AirPodsState Decode(byte[] d)
    {
        if (d == null || d.Length < 10 || d[0] != 0x07 || d[1] < 0x19 - 2) return null;
        byte status = d[5];
        bool flipped = (status & 0x20) == 0;
        int pods = d[6], hi = (pods >> 4) & 0xF, lo = pods & 0xF;
        int leftN = flipped ? lo : hi, rightN = flipped ? hi : lo;
        int caseN = d[7] & 0xF, chg = (d[7] >> 4) & 0xF;
        static int Pct(int n) => n <= 10 ? n * 10 : -1;
        var s = new AirPodsState
        {
            Left = Pct(leftN), Right = Pct(rightN), Case = Pct(caseN),
            LeftCharging = (chg & (flipped ? 0b10 : 0b01)) != 0, RightCharging = (chg & (flipped ? 0b01 : 0b10)) != 0, CaseCharging = (chg & 0b100) != 0,
            LidOpen = d.Length > 8 ? (d[8] & 0x08) == 0 : null,
            LeftInEar = (status & (flipped ? 0x08 : 0x02)) != 0, RightInEar = (status & (flipped ? 0x02 : 0x08)) != 0,
            Source = "BLE",
        };
        return s;
    }
}
