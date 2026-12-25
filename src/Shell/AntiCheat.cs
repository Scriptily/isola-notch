using System.Diagnostics;

namespace Isola.Shell;

/// <summary>
/// Whether a game's anti-cheat is running. Isola's paste is keys sent by a program, which is what a cheat's are too:
/// beside one of these it only copies, and Ctrl+V is yours to press.
/// </summary>
public static class AntiCheat
{
    // BattlEye (Rainbow Six Siege), Easy Anti-Cheat, EA's (Battlefield), Riot's Vanguard, FACEIT's, nProtect, XIGNCODE
    static readonly string[] Names = { "BEService", "BEService_x64", "EasyAntiCheat", "EasyAntiCheat_EOS", "EAAntiCheat.GameService", "vgc", "faceitclient", "FACEITService", "GameMon", "GameMon64", "xhunter1" };

    internal static Func<IEnumerable<string>> Processes = () => Process.GetProcesses().Select(p => { using (p) return p.ProcessName; });

    public static bool Running()
    {
        try { return Processes().Any(n => Names.Contains(n, StringComparer.OrdinalIgnoreCase)); }
        catch { return true; }   // can't tell: the careful way
    }
}
