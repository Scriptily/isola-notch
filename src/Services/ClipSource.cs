using Isola.Native;

namespace Isola.Services;

/// <summary>The app something was copied in: its name as people know it, and its program (for its icon).</summary>
public sealed record ClipFrom(string Name, string Path);

/// <summary>
/// Which app each copy came from. Windows' clipboard history doesn't say, so it's looked at as the clipboard changes (the
/// window that put it there), and matched to the history's item by when that was. Only the program: no window's title, no
/// page's address. Kept in memory, and with the item where the history or a pin is saved (encrypted, as they are).
/// </summary>
internal sealed class ClipSources
{
    /// <summary>Isola put it there itself: something it had before keeps the app it's from.</summary>
    public static readonly ClipFrom Own = new("Isola", null);
    /// <summary>How far apart the clipboard's change and the item's own time may be.</summary>
    internal const double Within = 2;
    const int Keep = 60;
    readonly List<(DateTime at, ClipFrom from)> seen = new();

    /// <summary>The clipboard changed; null when it can't be told by whom, which is known then too.</summary>
    public void Note(DateTime at, ClipFrom from) { if (seen.Count >= Keep) seen.RemoveAt(0); seen.Add((at, from)); }

    /// <summary>When the clipboard last changed.</summary>
    public DateTime Last => seen.Count == 0 ? DateTime.MinValue : seen[^1].at;

    /// <summary>The app of what was copied at <paramref name="at"/>: of the change nearest to it.</summary>
    public ClipFrom At(DateTime at)
    {
        (double off, ClipFrom from) best = (Within, null);
        foreach (var (t, f) in seen) if (Math.Abs((t - at).TotalSeconds) is var d && d <= best.off) best = (d, f);
        return best.from;
    }

    /// <summary>
    /// The app that has just put something on the clipboard. Command-line tools do it without giving a window: with a
    /// terminal in front, the text is from there. With anything else in front it isn't known (a script in the background
    /// copied, and it was put down to the browser that happened to be in front).
    /// </summary>
    public static ClipFrom Now()
    {
        nint owner = Win32.GetClipboardOwner(); uint pid = 0;
        if (owner != 0) Win32.GetWindowThreadProcessId(owner, out pid);
        return Of(pid, Win32.ProcessPath, () =>
        {
            if (!Win32.IsClipboardFormatAvailable(13 /*CF_UNICODETEXT*/)) return 0;
            Win32.GetWindowThreadProcessId(Win32.GetForegroundWindow(), out uint front); return front;
        });
    }

    internal static ClipFrom Of(uint owner, Func<uint, string> path, Func<uint> front)
    {
        if (owner == Environment.ProcessId) return Own;
        string p = owner == 0 ? null : path(owner);
        if (owner == 0 || Broker(p))
        {
            uint f = front(); if (f == 0 || f == Environment.ProcessId) return null;
            p = path(f); if (owner == 0 && !Terminal(p)) return null;
        }
        return string.IsNullOrEmpty(p) || Service(p) || Broker(p) ? null : new(Tidy(PrivacyWatch.NameOf(p.Replace('\\', '#'), true)), p);
    }

    static bool Is(string path, params string[] names) => path != null && names.Contains(System.IO.Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);
    static bool Terminal(string path) => Is(path, "WindowsTerminal.exe", "WindowsTerminalPreview.exe", "OpenConsole.exe", "conhost.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "mintty.exe", "alacritty.exe", "wezterm-gui.exe");
    /// <summary>Puts things there for a Store app.</summary>
    static bool Broker(string path) => Is(path, "RuntimeBroker.exe", "ApplicationFrameHost.exe");
    /// <summary>Windows' own clipboard: Win+V putting an item back, or one from another of your devices.</summary>
    static bool Service(string path) => Is(path, "svchost.exe", "TextInputHost.exe", "csrss.exe", "dwm.exe");

    internal static string Tidy(string name) => name.Equals("Windows Explorer", StringComparison.OrdinalIgnoreCase) ? "File Explorer"
        : name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
}
