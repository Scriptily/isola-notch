using Microsoft.Win32;

namespace Isola.Arrange;

/// <summary>Whether the Windhawk mod that arranges windows too is on: two programs moving one window end in a tug of war.</summary>
public static class Slick
{
    static long at = -10000; static bool on;
    public static bool On
    {
        get
        {
            if (Environment.TickCount64 - at < 2000) return on;
            at = Environment.TickCount64; return on = Read();
        }
    }
    internal static Func<bool> Read = () =>
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Windhawk\Engine\Mods\slick-window-arrangement");
            return k != null && k.GetValue("Disabled") is int off && off == 0;
        }
        catch { return false; }
    };
}
