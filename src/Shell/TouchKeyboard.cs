using Isola.App;
using Isola.Native;
using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace Isola.Shell;

/// <summary>
/// Windows' touch keyboard, for a text box tapped with a finger. Windows brings it up by itself only for boxes it
/// knows; Isola draws its own, so on a tablet there was nothing to type with.
/// </summary>
public static unsafe partial class TouchKeyboard
{
    static nint shownFor;

    /// <summary>A box of <paramref name="hwnd"/> has the caret after a tap (or no longer has it).</summary>
    public static void Want(nint hwnd, bool on)
    {
        if (on ? !Wanted(TapSetting(), OldSetting(), Win32.PowerDeterminePlatformRoleEx(2) == 1, Win32.GetSystemMetrics(0x2003 /*SM_CONVERTIBLESLATEMODE*/) == 0) : shownFor != hwnd) return;
        try
        {
            bool ok = Pane(hwnd, on);
            shownFor = on ? hwnd : 0;
            Log.D("touch", (on ? "touch keyboard shown" : "touch keyboard hidden") + (ok ? "" : ": Windows declined"));
        }
        catch (Exception ex) { Log.W("touch", "no touch keyboard: " + ex.Message); }
    }

    /// <summary>
    /// Shows or hides Windows' input pane for a window, through its own interfaces: the projected class can't be cast
    /// to the one with TryShow in a native build, so the keyboard never came.
    /// </summary>
    internal static bool Pane(nint hwnd, bool show)
    {
        const string name = "Windows.UI.ViewManagement.InputPane";
        nint cls = 0, factory = 0, pane = 0;
        try
        {
            Marshal.ThrowExceptionForHR(WindowsCreateString(name, (uint)name.Length, out cls));
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(cls, new Guid("75CF2C57-9195-4931-8332-F0B409E916AF"), out factory));   // IInputPaneInterop
            var pane2 = new Guid("8A6B3F26-7090-4793-944C-C3F2CDE26276");   // IInputPane2
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)(*(void***)factory)[6])(factory, hwnd, &pane2, &pane));
            byte done = 0;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, byte*, int>)(*(void***)pane)[show ? 6 : 7])(pane, &done));
            return done != 0;
        }
        finally
        {
            if (pane != 0) Marshal.Release(pane);
            if (factory != 0) Marshal.Release(factory);
            if (cls != 0) WindowsDeleteString(cls);
        }
    }
    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int WindowsCreateString(string s, uint length, out nint made);
    [LibraryImport("combase.dll")] private static partial int WindowsDeleteString(nint s);
    [LibraryImport("combase.dll")] private static partial int RoGetActivationFactory(nint cls, in Guid iid, out nint factory);

    /// <summary>
    /// What Windows' own setting asks for (Time &amp; language -> Typing -> Touch keyboard): never, when no keyboard is
    /// attached, always. A desktop PC always has one; a laptop hasn't while it's folded back or its keyboard is off.
    /// Windows 10 has a switch for "when not in tablet mode" instead.
    /// </summary>
    internal static bool Wanted(int? tap, int? old, bool desktop, bool slate) => tap switch
    {
        0 => false,
        2 => true,
        _ => old == 1 || !desktop && slate,
    };

    static int? TapSetting() => Read("TouchKeyboardTapInvoke");
    static int? OldSetting() => Read("EnableDesktopModeAutoInvoke");
    static int? Read(string name)
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\TabletTip\1.7", name, null) as int?; }
        catch { return null; }
    }
}
