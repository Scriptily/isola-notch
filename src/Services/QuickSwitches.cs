using System.Runtime.InteropServices;
using Isola.App;
using Windows.Devices.Radios;

namespace Isola.Services;

/// <summary>
/// The Controls tab's switches: Wi-Fi, Windows' Focus (which turns on do not disturb), the power mode and the
/// built-in screen's brightness. Bluetooth and volume come from their own services. Each is read and set through
/// Windows' own interfaces: the radio API, Focus sessions, the power mode overlay and the display driver's
/// brightness; one Windows doesn't offer here is shown as unavailable rather than guessed at. Night light has no
/// interface apps may use, so the tab opens its settings page.
/// </summary>
public partial class QuickSwitches
{
    public static readonly Guid Efficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    public static readonly Guid Balanced = Guid.Empty;
    public static readonly Guid Performance = new("ded574b5-45a0-4f42-8737-46345c09c238");
    static readonly Guid BalancedPlan = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid[] PowerModes = { Efficiency, Balanced, Performance };
    public static readonly string[] PowerNames = { "Efficiency", "Balanced", "Performance" };

    /// <summary>Wi-Fi's radio: on, off, or null with no Wi-Fi adapter.</summary>
    public bool? WifiOn { get; protected set; }
    public bool WifiSwitching { get; protected set; }
    /// <summary>Windows 11's Focus can be started and stopped here.</summary>
    public bool FocusSupported { get; protected set; }
    public bool FocusOn { get; protected set; }
    /// <summary>The power mode (0 efficiency, 1 balanced, 2 performance), or -1: another power plan than Balanced
    /// decides (Windows greys the mode out then), or a mode this doesn't know.</summary>
    public int PowerMode { get; protected set; } = -1;
    public bool PowerAvailable { get; protected set; }
    /// <summary>The built-in screen's brightness, 0 to 100, or null with none Windows can set (a desktop's monitor).</summary>
    public int? Brightness { get; protected set; }

    /// <summary>Something changed (on the UI thread).</summary>
    public event Action Changed;
    /// <summary>Focus started or ended, from here or from Windows (on the UI thread).</summary>
    public event Action<bool> FocusChanged;
    protected void RaiseChanged() => Changed?.Invoke();
    protected void RaiseFocus(bool on) => FocusChanged?.Invoke(on);

    Radio wifi;
    Windows.UI.Shell.FocusSessionManager focus;
    bool showcase;

    /// <summary>Development only (recordings): made-up states, and switching them changes nothing real.</summary>
    public void Showcase()
    {
        showcase = true;
        WifiOn = true; FocusSupported = true; FocusOn = false; PowerAvailable = true; PowerMode = 1; Brightness = 70;
        Changed?.Invoke();
    }

    public virtual async Task StartAsync()
    {
        if (showcase) return;
        try
        {
            var radios = await Radio.GetRadiosAsync().AsTask().ConfigureAwait(false);
            wifi = radios.FirstOrDefault(r => r.Kind == RadioKind.WiFi);
            if (wifi != null)
            {
                bool on = wifi.State == RadioState.On;
                wifi.StateChanged += (r, _) => { bool now = r.State == RadioState.On; Ui.Post(() => { if (WifiOn == now) return; WifiOn = now; Log.I("switch", "wifi " + (now ? "on" : "off")); Changed?.Invoke(); }); };
                Ui.Post(() => { WifiOn = on; Changed?.Invoke(); });
            }
        }
        catch (Exception ex) { Log.W("switch", "wifi radio: " + ex.Message); }
        try
        {
            if (Windows.UI.Shell.FocusSessionManager.IsSupported)
            {
                focus = Windows.UI.Shell.FocusSessionManager.GetDefault();
                bool on = focus.IsFocusActive;
                focus.IsFocusActiveChanged += (m, _) =>
                {
                    bool now = m.IsFocusActive;
                    Ui.Post(() => { if (FocusOn == now) return; FocusOn = now; Log.I("switch", "focus " + (now ? "on" : "off")); FocusChanged?.Invoke(now); Changed?.Invoke(); });
                };
                Ui.Post(() => { FocusSupported = true; FocusOn = on; if (on) FocusChanged?.Invoke(true); Changed?.Invoke(); });
            }
        }
        catch (Exception ex) { Log.W("switch", "focus: " + ex.Message); }
        await Task.Run(Read).ConfigureAwait(false);
    }

    /// <summary>Reads the power mode and brightness again (they change from Windows too, with no event to say so).</summary>
    public virtual void Refresh() { if (!showcase) Task.Run(Read); }

    void Read()
    {
        int mode = -1; bool power = false; int? level = null;
        try
        {
            if (Native.PowerGetActiveScheme(0, out nint p) == 0)
            {
                power = Marshal.PtrToStructure<Guid>(p) == BalancedPlan;
                Native.LocalFree(p);
            }
            if (power && Native.PowerGetEffectiveOverlayScheme(out var g) == 0) mode = Array.IndexOf(PowerModes, g);
        }
        catch (Exception ex) { power = false; Log.D("switch", "power mode: " + ex.Message); }
        try { level = Native.ReadBrightness(); } catch (Exception ex) { Log.D("switch", "brightness: " + ex.Message); }
        Ui.Post(() =>
        {
            if (mode == PowerMode && power == PowerAvailable && level == Brightness) return;
            PowerMode = mode; PowerAvailable = power;
            if (!brightnessBusy) Brightness = level;
            Changed?.Invoke();
        });
    }

    public virtual async Task SetWifi(bool on)
    {
        if (showcase) { WifiOn = on; Changed?.Invoke(); return; }
        if (wifi == null) return;
        WifiSwitching = true; Changed?.Invoke();
        try
        {
            var access = await Radio.RequestAccessAsync().AsTask().ConfigureAwait(false);
            if (access != RadioAccessStatus.Allowed) { Log.W("switch", "radio access " + access); Win32Open("ms-settings:network-wifi"); return; }
            await wifi.SetStateAsync(on ? RadioState.On : RadioState.Off).AsTask().ConfigureAwait(false);
        }
        catch (Exception ex) { Log.W("switch", "wifi failed: " + ex.Message); }
        finally { Ui.Post(() => { WifiSwitching = false; Changed?.Invoke(); }); }
    }

    public virtual void SetFocus(bool on)
    {
        if (showcase || focus == null) { if (showcase) { FocusOn = on; FocusChanged?.Invoke(on); Changed?.Invoke(); } return; }
        try
        {
            if (on) focus.TryStartFocusSession(); else focus.DeactivateFocus();
            Log.I("switch", on ? "focus started" : "focus ended");
        }
        catch (Exception ex) { Log.W("switch", "focus failed: " + ex.Message); }
    }

    public virtual void SetPowerMode(int i)
    {
        if (i < 0 || i >= PowerModes.Length) return;
        PowerMode = i; Changed?.Invoke();
        if (showcase) return;
        var g = PowerModes[i];
        Task.Run(() =>
        {
            try { uint r = Native.PowerSetActiveOverlayScheme(g); Log.I("switch", $"power mode {PowerNames[i]}" + (r == 0 ? "" : $" failed ({r})")); }
            catch (Exception ex) { Log.W("switch", "power mode failed: " + ex.Message); }
            Read();
        });
    }

    // a drag sends a value a frame; one write at a time, the latest wins
    int wantBrightness = -1; bool brightnessBusy;

    public virtual void SetBrightness(int level)
    {
        level = Math.Clamp(level, 0, 100);
        Brightness = level; Changed?.Invoke();
        if (showcase) return;
        wantBrightness = level;
        if (brightnessBusy) return;
        brightnessBusy = true;
        Task.Run(() =>
        {
            int last = -1;
            while (true)
            {
                int w = Volatile.Read(ref wantBrightness);
                if (w == last) break;
                try { if (!Native.WriteBrightness(w)) Log.W("switch", "brightness wasn't taken"); } catch (Exception ex) { Log.W("switch", "brightness failed: " + ex.Message); break; }
                last = w;
            }
            Ui.Post(() => brightnessBusy = false);
        });
    }

    static void Win32Open(string uri) => Isola.Native.Win32.ShellExecute(uri);

    static partial class Native
    {
        [LibraryImport("powrprof.dll")] internal static partial uint PowerGetActiveScheme(nint root, out nint guid);
        [LibraryImport("powrprof.dll")] internal static partial uint PowerGetEffectiveOverlayScheme(out Guid g);
        [LibraryImport("powrprof.dll")] internal static partial uint PowerSetActiveOverlayScheme(in Guid g);
        [LibraryImport("kernel32.dll")] internal static partial nint LocalFree(nint p);
        [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        private static partial nint CreateFileW(string name, uint access, uint share, nint sa, uint disposition, uint flags, nint template);
        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool DeviceIoControl(nint h, uint code, void* inBuf, int inLen, void* outBuf, int outLen, out int returned, nint overlapped);
        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool CloseHandle(nint h);

        // the display driver's brightness (laptops' built-in screens): \\.\LCD, IOCTL_VIDEO_QUERY/SET_DISPLAY_BRIGHTNESS
        const uint Query = 0x230498, Set = 0x23049C;

        static nint Open() => CreateFileW(@"\\.\LCD", 0xC0000000, 3, 0, 3, 0, 0);

        internal static unsafe int? ReadBrightness()
        {
            nint h = Open();
            if (h == -1) return null;
            try
            {
                byte* b = stackalloc byte[3];
                if (!DeviceIoControl(h, Query, null, 0, b, 3, out int n, 0) || n < 3) return null;
                // the policy says which of the two (on power, on battery) is in use; both are kept the same here
                return b[0] == 2 ? b[2] : b[1];
            }
            finally { CloseHandle(h); }
        }

        internal static unsafe bool WriteBrightness(int level)
        {
            nint h = Open();
            if (h == -1) return false;
            try
            {
                // only the level in use now (on power or on battery), as Windows' own slider does: the other stays
                byte* b = stackalloc byte[3];
                if (!DeviceIoControl(h, Query, null, 0, b, 3, out int n, 0) || n < 3) return false;
                if (b[0] == 2) b[2] = (byte)level; else if (b[0] == 1) b[1] = (byte)level; else { b[1] = (byte)level; b[2] = (byte)level; }
                return DeviceIoControl(h, Set, b, 3, null, 0, out _, 0);
            }
            finally { CloseHandle(h); }
        }
    }
}
