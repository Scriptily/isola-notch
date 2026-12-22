using System.Runtime.InteropServices;
using Isola.App;
using Windows.Devices.Radios;

namespace Isola.Services;

/// <summary>
/// The Controls tab's switches: Wi-Fi, Windows' Focus (which turns on do not disturb), the power mode and the
/// built-in screen's brightness. Bluetooth and volume come from their own services. Each is read and set through
/// Windows' own interfaces: the radio API, Focus sessions, the power mode overlay and the display driver's
/// brightness; one Windows doesn't offer here is shown as unavailable rather than guessed at. Night light has no
/// interface apps may use: Isola sets the state Windows keeps for it in the registry, which Windows follows; the Store
/// version can't (its registry writes go to the package's own copy), so its tile opens the settings page.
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
        WifiOn = true; FocusSupported = true; FocusOn = false; PowerAvailable = true; PowerMode = 1; Brightness = 70; NightLightOn = false;
        Changed?.Invoke();
    }

    public virtual async Task StartAsync()
    {
        if (showcase) return;
        RadioWatch.Changed += () => _ = FindWifi();
        RadioWatch.Start();
        await FindWifi().ConfigureAwait(false);
        await StartFocus().ConfigureAwait(false);
    }

    /// <summary>The PC's Wi-Fi adapter as it is now (one can be plugged in or out).</summary>
    async Task FindWifi()
    {
        try
        {
            var radios = await Radio.GetRadiosAsync().AsTask().ConfigureAwait(false);
            var found = radios.FirstOrDefault(r => r.Kind == RadioKind.WiFi);
            wifi = found;
            if (found == null) Ui.Post(() => { if (WifiOn == null) return; WifiOn = null; Changed?.Invoke(); });
            else
            {
                bool on = found.State == RadioState.On;
                found.StateChanged += (r, _) => { if (wifi != found) return; bool now = r.State == RadioState.On; Ui.Post(() => { if (WifiOn == now) return; WifiOn = now; Log.I("switch", "wifi " + (now ? "on" : "off")); Changed?.Invoke(); }); };
                Ui.Post(() => { WifiOn = on; Changed?.Invoke(); });
            }
        }
        catch (Exception ex) { Log.W("switch", "wifi radio: " + ex.Message); }
    }

    async Task StartFocus()
    {
        try
        {
            if (FocusApiExists(Environment.OSVersion.Version) && Windows.UI.Shell.FocusSessionManager.IsSupported)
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

    /// <summary>
    /// Windows' Focus sessions came with Windows 11 22H2 (build 22621). Before it the class isn't there at all, and
    /// asking only throws a COM error: a warning in every Windows 10 log for a tile that stays hidden anyway.
    /// </summary>
    internal static bool FocusApiExists(Version os) => os.Major > 10 || os.Major == 10 && os.Build >= 22621;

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
        var night = ReadNightLight();
        Ui.Post(() =>
        {
            if (mode == PowerMode && power == PowerAvailable && level == Brightness && night == NightLightOn) return;
            PowerMode = mode; PowerAvailable = power; NightLightOn = night;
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
            Log.First("switch", "turning Wi-Fi " + (on ? "on" : "off"));
            await wifi.SetStateAsync(on ? RadioState.On : RadioState.Off).AsTask().ConfigureAwait(false);
        }
        catch (Exception ex) { Log.W("switch", "wifi failed: " + ex.Message); }
        finally { Ui.Post(() => { WifiSwitching = false; Changed?.Invoke(); }); }
    }

    /// <summary>
    /// Windows wouldn't let Isola start or end Focus itself: its Focus interface is one Microsoft unlocks app by app,
    /// and it answers others "access denied". The tile then opens Windows' own Focus page, one click from a session,
    /// instead of doing nothing.
    /// </summary>
    public bool FocusOpens { get; protected set; }
    /// <summary>Starts or ends Focus through Windows (replaceable for tests).</summary>
    internal Action<bool> FocusCall;
    /// <summary>Opens a Settings page (replaceable for tests).</summary>
    internal Action<string> Open = Win32Open;
    public const string FocusPage = "ms-settings:quiethours";

    public virtual void SetFocus(bool on)
    {
        if (showcase) { FocusOn = on; FocusChanged?.Invoke(on); Changed?.Invoke(); return; }
        var call = FocusCall ?? (focus == null ? null : v => { if (v) focus.TryStartFocusSession(); else focus.DeactivateFocus(); });
        if (call == null || FocusOpens) { Open(FocusPage); return; }
        try
        {
            call(on);
            Log.I("switch", on ? "focus started" : "focus ended");
        }
        catch (Exception ex)
        {
            Log.W("switch", "focus failed: " + ex.Message + "; opening Windows' Focus page instead");
            if (ex is UnauthorizedAccessException || (uint)ex.HResult == 0x80070005) { FocusOpens = true; Changed?.Invoke(); }
            Open(FocusPage);
        }
    }

    // ---- night light -----------------------------------------------------------------------------------------
    const string NightKey = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";
    /// <summary>Night light on or off, or null when it can't be read or set here (the Store version: the tile opens
    /// its settings page).</summary>
    public bool? NightLightOn { get; protected set; }

    /// <summary>
    /// Whether the state Windows keeps says night light is on. The state is a small record: a header, when it was
    /// last changed, then an inner record whose flag (10 00) is there only while it's on, so the inner record's
    /// length (at 18) is 0x15 on and 0x13 off. A record never written (13 bytes) is off. Null for one it can't read.
    /// </summary>
    internal static bool? NightLightFrom(byte[] d)
    {
        if (d == null || d.Length < 4 || d[0] != 0x43 || d[1] != 0x42) return null;
        if (d.Length < 19) return false;
        if (d[15] != 0x2A || d[16] != 0x2B || d[17] != 0x0E) return null;
        return d[18] == 0x15 && d.Length > 24 && d[23] == 0x10 && d[24] == 0x00;
    }

    /// <summary>The state record for night light on or off, stamped now (Windows takes the newest).</summary>
    internal static byte[] NightLightRecord(bool on, DateTimeOffset now)
    {
        static void VarInt(List<byte> o, ulong v) { do { byte b = (byte)(v & 0x7F); v >>= 7; if (v != 0) b |= 0x80; o.Add(b); } while (v != 0); }
        var inner = new List<byte> { 0x43, 0x42, 0x01, 0x00 };
        if (on) { inner.Add(0x10); inner.Add(0x00); }
        inner.AddRange(new byte[] { 0xD0, 0x0A, 0x02, 0xC6, 0x14 });
        VarInt(inner, (ulong)now.ToUnixTimeMilliseconds());
        inner.AddRange(new byte[] { 0, 0, 0, 0 });
        var d = new List<byte> { 0x43, 0x42, 0x01, 0x00, 0x0A, 0x02, 0x01, 0x00, 0x2A, 0x06 };
        VarInt(d, (ulong)now.ToUnixTimeSeconds());
        d.AddRange(new byte[] { 0x2A, 0x2B, 0x0E, (byte)inner.Count });
        d.AddRange(inner);
        d.AddRange(new byte[] { 0, 0, 0 });
        return d.ToArray();
    }

    static bool? ReadNightLight()
    {
        if (Packaging.IsStore) return null;
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(NightKey);
            // never turned on: there's no record yet, and it's off
            return k == null ? false : NightLightFrom(k.GetValue("Data") as byte[]);
        }
        catch (Exception ex) { Log.D("switch", "night light: " + ex.Message); return null; }
    }

    /// <summary>Turns night light on or off; where it can't (the Store version, a record it doesn't know), opens its
    /// settings page instead.</summary>
    public virtual void SetNightLight(bool on)
    {
        if (showcase) { NightLightOn = on; Changed?.Invoke(); return; }
        if (NightLightOn == null) { Open("ms-settings:nightlight"); return; }
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(NightKey);
            k.SetValue("Data", NightLightRecord(on, DateTimeOffset.UtcNow), Microsoft.Win32.RegistryValueKind.Binary);
            NightLightOn = on; Changed?.Invoke();
            Log.I("switch", "night light " + (on ? "on" : "off"));
        }
        catch (Exception ex) { Log.W("switch", "night light failed: " + ex.Message + "; opening its settings"); Open("ms-settings:nightlight"); }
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
            Log.First("switch", $"changing the brightness, {Volatile.Read(ref wantBrightness)}% first");
            while (true)
            {
                int w = Volatile.Read(ref wantBrightness);
                if (w == last) break;
                try { if (!Native.WriteBrightness(w)) Log.W("switch", "brightness wasn't taken"); } catch (Exception ex) { Log.W("switch", "brightness failed: " + ex.Message); break; }
                last = w;
            }
            // moved again between the last look and here: that value still goes out (a drag could end on one never sent)
            Ui.Post(() => { brightnessBusy = false; if (last >= 0 && wantBrightness != last) SetBrightness(wantBrightness); });
        });
    }

    static void Win32Open(string uri) => Services.Shell.Open(uri);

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
