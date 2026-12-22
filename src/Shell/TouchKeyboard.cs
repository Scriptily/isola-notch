using Isola.App;
using Isola.Native;
using Microsoft.Win32;
using Windows.UI.ViewManagement;

namespace Isola.Shell;

/// <summary>
/// Windows' touch keyboard, for a text box tapped with a finger. Windows brings it up by itself only for boxes it
/// knows; Isola draws its own, so on a tablet there was nothing to type with.
/// </summary>
public static class TouchKeyboard
{
    static nint shownFor;

    /// <summary>A box of <paramref name="hwnd"/> has the caret after a tap (or no longer has it).</summary>
    public static void Want(nint hwnd, bool on)
    {
        if (on ? !Wanted(TapSetting(), OldSetting(), Win32.PowerDeterminePlatformRoleEx(2) == 1, Win32.GetSystemMetrics(0x2003 /*SM_CONVERTIBLESLATEMODE*/) == 0) : shownFor != hwnd) return;
        try
        {
            var pane = InputPaneInterop.GetForWindow(hwnd);
            bool ok = on ? pane.TryShow() : pane.TryHide();
            shownFor = on ? hwnd : 0;
            Log.D("touch", (on ? "touch keyboard shown" : "touch keyboard hidden") + (ok ? "" : ": Windows declined"));
        }
        catch (Exception ex) { Log.W("touch", "no touch keyboard: " + ex.Message); }
    }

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
