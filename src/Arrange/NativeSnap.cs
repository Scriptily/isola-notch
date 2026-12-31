using System.Runtime.InteropServices;
using Isola.App;
using Microsoft.Win32;

namespace Isola.Arrange;

/// <summary>Windows' own "Snap windows" switch (Settings -> System -> Multitasking).</summary>
public interface ISnapSwitch
{
    /// <summary>Whether Windows snaps now. Setting it lasts until the user signs out; what they chose stays as it's saved.</summary>
    bool On { get; set; }
    /// <summary>What the user chose, as Windows saved it.</summary>
    bool Chosen { get; }
}

/// <summary>
/// Windows' snapping stands aside while Isola arranges the windows, or each drag to an edge would get two answers: its
/// edges and corners, the layouts at the top of the screen and over the maximize button, and Win with the arrows all hang
/// on one switch. That's turned off for this sign-in only and never saved. So what the user chose can't get lost, there's
/// no note to keep of it, and should everything here fail, signing in again brings it back.
/// </summary>
public sealed class NativeSnap
{
    readonly ISnapSwitch windows;
    public NativeSnap(ISnapSwitch windows = null) { this.windows = windows ?? new Real(); }

    /// <summary>Whether Windows snaps now, and so takes a maximized window out of that by itself.</summary>
    public bool Windows { get { try { return windows.On; } catch { return true; } } }

    /// <param name="ours">Isola arranges the windows now</param>
    public void Sync(bool ours)
    {
        try
        {
            bool on = windows.On, want = !ours && windows.Chosen;
            if (on == want || !ours && on) return;   // (never turned off for anyone but Isola)
            windows.On = want;
            Log.I("arrange", want ? "Windows' own snapping is back as it was" : "Windows' own snapping stands aside");
        }
        catch (Exception ex) { Log.E("arrange", "Windows' own snapping couldn't be switched", ex); }
    }

    /// <summary>What a WM_SETTINGCHANGE says when this switch was moved.</summary>
    public const int Changed = Set;
    const int Get = 0x82 /*SPI_GETWINARRANGING*/, Set = 0x83 /*SPI_SETWINARRANGING*/;

    sealed unsafe class Real : ISnapSwitch
    {
        public bool On
        {
            get { int v = 1; return SystemParametersInfoW(Get, 0, &v, 0) == 0 || v != 0; }
            set { if (SystemParametersInfoW(Set, value ? 1u : 0u, null, 2 /*SPIF_SENDCHANGE, and not SPIF_UPDATEINIFILE: it isn't saved*/) == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError()); }
        }
        public bool Chosen { get { using var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"); return k?.GetValue("WindowArrangementActive")?.ToString() != "0"; } }
    }
    [DllImport("user32.dll", SetLastError = true)] static extern unsafe int SystemParametersInfoW(uint action, uint param, void* v, uint how);
}
