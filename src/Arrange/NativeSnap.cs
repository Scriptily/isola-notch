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
    /// <summary>The part of it that snaps a dragged window at the edges and brings up the layouts there. Lasts until the user signs out too.</summary>
    bool Docking { get; set; }
    bool DockingChosen { get; }
    /// <summary>The same as <see cref="On"/>, without telling every program there is.</summary>
    void Quietly(bool on);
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
    /// <summary>The one this program goes by.</summary>
    public static readonly NativeSnap Here = new();
    readonly object gate = new(); bool finger;
    /// <summary>Isola arranges, and Windows' snapping is aside for it.</summary>
    public bool Ours { get; private set; }

    /// <summary>
    /// A finger can only pull a maximized window out of that when Windows does it, which it does with its snapping on:
    /// of a finger on a title bar nobody else is told. So on a computer with a touchscreen, while the mouse lies still,
    /// that much of it is on and the edges and the layouts at them off. At the mouse's next move it's all off again,
    /// before Windows' layouts over the maximize button could come.
    /// </summary>
    public void Finger(bool ready)
    {
        lock (gate)
        {
            if (!Ours || finger == ready) return;
            try { if (ready) { windows.Docking = false; windows.Quietly(true); } else { windows.Quietly(false); windows.Docking = windows.DockingChosen; } finger = ready; Log.D("arrange", ready ? "ready for a finger on a maximized window" : "no longer ready for a finger"); }
            catch (Exception ex) { Log.E("arrange", "Windows' snapping couldn't be readied for touch", ex); }
        }
    }

    /// <summary>Whether Windows snaps now, and so takes a maximized window out of that by itself.</summary>
    public bool Windows { get { try { return windows.On; } catch { return true; } } }

    /// <param name="ours">Isola arranges the windows now</param>
    public void Sync(bool ours)
    {
        lock (gate) try
        {
            Ours = ours;
            bool on = windows.On, want = !ours && windows.Chosen;
            if (ours && finger && on) return;
            // left ready for a finger, by this Isola or by one that was ended
            if (!ours && !windows.Docking && windows.DockingChosen) { if (on != want) windows.On = want; windows.Docking = true; finger = false; Log.I("arrange", "Windows' own snapping is back as it was"); return; }
            finger = false;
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
        static bool Saved(string name) { using var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"); return k?.GetValue(name)?.ToString() != "0"; }
        public bool Chosen => Saved("WindowArrangementActive");
        public bool DockingChosen => Saved("DockMoving");
        public bool Docking
        {
            get { int v = 1; return SystemParametersInfoW(0x90 /*SPI_GETDOCKMOVING*/, 0, &v, 0) == 0 || v != 0; }
            set { SystemParametersInfoW(0x91 /*SPI_SETDOCKMOVING*/, value ? 1u : 0u, null, 0); }
        }
        public void Quietly(bool on) => SystemParametersInfoW(Set, on ? 1u : 0u, null, 0);
    }
    [DllImport("user32.dll", SetLastError = true)] static extern unsafe int SystemParametersInfoW(uint action, uint param, void* v, uint how);
}
