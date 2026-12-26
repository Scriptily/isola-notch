using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Isola.App;
using Isola.Native;
using Microsoft.Win32;

namespace Isola.Services;

/// <summary>One of Windows' virtual desktops.</summary>
public sealed record DesktopInfo(Guid Id, string Name, string Wallpaper, bool Current);

/// <summary>
/// Windows' virtual desktops, by what Windows documents and nothing else: which desktop a window is on, and sending one of
/// Isola's own windows to a desktop. Going to one is bringing such a window forward there, and Windows follows it, on an
/// empty desktop too. The interfaces that do it directly change with every other Windows update and take an app down with
/// them. The list itself, in order and with names, is only in the registry.
/// </summary>
public static unsafe partial class Desktops
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";

    [GeneratedComInterface, Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b")]
    internal partial interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(nint h, out int on);
        [PreserveSig] int GetWindowDesktopId(nint h, out Guid id);
        [PreserveSig] int MoveWindowToDesktop(nint h, in Guid id);
    }

    static IVirtualDesktopManager manager; static bool refused;
    static IVirtualDesktopManager Manager
    {
        get
        {
            if (manager != null || refused) return manager;
            try
            {
                var clsid = new Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a"); var iid = typeof(IVirtualDesktopManager).GUID;
                int hr = CoCreateInstance(in clsid, 0, 1 | 4, in iid, out nint p);
                if (hr < 0) { refused = true; Log.W("desktops", $"Windows' desktops can't be asked about (0x{hr:X8})"); return null; }
                try { manager = (IVirtualDesktopManager)new StrategyBasedComWrappers().GetOrCreateObjectForComInstance(p, CreateObjectFlags.None); }
                finally { Marshal.Release(p); }
            }
            catch (Exception ex) { refused = true; Log.E("desktops", "Windows' desktops can't be asked about", ex); }
            return manager;
        }
    }

    /// <summary>The picture behind the desktop, for a desktop without its own; null when it's a color.</summary>
    public static string Wallpaper()
    {
        char* path = stackalloc char[520];
        return SystemParametersInfoW(0x73 /*SPI_GETDESKWALLPAPER*/, 520, path, 0) != 0 && new string(path) is { Length: > 0 } s ? s : null;
    }

    /// <summary>The desktop a window is on; empty when it's on none, or on all of them.</summary>
    public static Guid Of(nint h) => Manager?.GetWindowDesktopId(h, out var id) is >= 0 ? id : Guid.Empty;

    /// <summary>The registry's list: its ids are kept one after the other, 16 bytes each.</summary>
    internal static List<Guid> Ids(byte[] all)
    {
        var l = new List<Guid>();
        for (int i = 0; all != null && i + 16 <= all.Length; i += 16) l.Add(new Guid(all.AsSpan(i, 16)));
        return l;
    }

    /// <summary>A desktop's name: the one given to it, or Windows' own for one without.</summary>
    internal static string NameOf(string given, int n) => string.IsNullOrWhiteSpace(given) ? $"Desktop {n + 1}" : given.Trim();

    /// <summary>The desktops in their order. One (with no id) when Windows has only that, or won't say.</summary>
    public static List<DesktopInfo> List()
    {
        var list = new List<DesktopInfo>(); bool sure = true;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            var ids = Ids(k?.GetValue("VirtualDesktopIDs") as byte[]);
            Guid now = Current(k);
            for (int i = 0; i < ids.Count; i++)
            {
                using var d = k.OpenSubKey($@"Desktops\{ids[i]:B}");
                list.Add(new DesktopInfo(ids[i], NameOf(d?.GetValue("Name") as string, i), d?.GetValue("Wallpaper") as string, ids[i] == now));
            }
            // none of them marked: better no row of desktops than one that says you're somewhere you're not
            if (list.Count > 1 && list.All(d => !d.Current)) { list.Clear(); sure = false; }
        }
        catch (Exception ex) { Log.D("desktops", "the list: " + ex.Message); list.Clear(); sure = false; }
        // Windows lists none until a second one has been made: there's one, and it can still have company
        if (list.Count == 0) list.Add(new DesktopInfo(Guid.Empty, sure ? "Desktop 1" : null, null, true));
        return list;
    }

    static Guid Current(RegistryKey k)
    {
        if (k?.GetValue("CurrentVirtualDesktop") is byte[] { Length: 16 } b) return new Guid(b);
        // Windows 10 keeps it by session
        ProcessIdToSessionId((uint)Environment.ProcessId, out uint session);
        using var s = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\SessionInfo\{session}\VirtualDesktops");
        return s?.GetValue("CurrentVirtualDesktop") is byte[] { Length: 16 } c ? new Guid(c) : Guid.Empty;
    }

    /// <summary>
    /// Sends one of Isola's own windows to a desktop; brought forward there, Windows goes with it. It has to be showing
    /// (tried: a hidden one stays where it was).
    /// </summary>
    public static bool Send(nint ours, Guid to)
    {
        int hr = Manager?.MoveWindowToDesktop(ours, in to) ?? -1;
        if (hr < 0) Log.W("desktops", $"couldn't go to the desktop (0x{hr:X8})");
        return hr >= 0;
    }

    [LibraryImport("user32.dll")] private static partial int SystemParametersInfoW(uint action, uint size, char* value, uint how);
    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(in Guid clsid, nint outer, uint ctx, in Guid iid, out nint p);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ProcessIdToSessionId(uint pid, out uint session);
}
