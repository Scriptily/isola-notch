using System.Runtime.InteropServices;

namespace IsolaSetup;

/// <summary>
/// Telling Explorer the installed files changed, so it draws their new icon.
///
/// Explorer caches each file's icon by its path. An update replaces Isola.exe
/// at the same path, so after the 1.12 update (a new icon) the taskbar went on
/// showing the old one: Windows 11 gives a window the icon of its Start menu
/// shortcut, read from that cache. Each changed item is reported, then the
/// association change that makes Explorer drop its cached icons.
/// </summary>
public static partial class ShellIcons
{
    public const uint SHCNE_UPDATEITEM = 0x00002000, SHCNE_ASSOCCHANGED = 0x08000000;
    public const uint SHCNF_IDLIST = 0x0000, SHCNF_PATHW = 0x0005, SHCNF_FLUSH = 0x1000;

    /// <summary>Reports each path as changed, then the icons as stale. notify stands in for SHChangeNotify in tests.</summary>
    public static void Refresh(IEnumerable<string> paths, Action<uint, uint, string> notify = null)
    {
        notify ??= Notify;
        foreach (var p in paths)
            if (!string.IsNullOrEmpty(p)) notify(SHCNE_UPDATEITEM, SHCNF_PATHW | SHCNF_FLUSH, p);
        notify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST | SHCNF_FLUSH, null);
    }

    static void Notify(uint eventId, uint flags, string path)
    {
        nint p = path == null ? 0 : Marshal.StringToHGlobalUni(path);
        try { SHChangeNotify(eventId, flags, p, 0); }
        catch { }   // only the icon's freshness depends on it
        finally { if (p != 0) Marshal.FreeHGlobal(p); }
    }

    [LibraryImport("shell32.dll")] private static partial void SHChangeNotify(uint eventId, uint flags, nint item1, nint item2);
}
