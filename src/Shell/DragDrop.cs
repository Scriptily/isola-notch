using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Isola.App;
using Isola.Native;

namespace Isola.Shell;

[StructLayout(LayoutKind.Sequential)] public struct POINTL { public int x, y; }
[StructLayout(LayoutKind.Sequential)] public struct FORMATETC { public ushort cfFormat; public nint ptd; public uint dwAspect; public int lindex; public uint tymed; }
[StructLayout(LayoutKind.Sequential)] public struct STGMEDIUM { public uint tymed; public nint handle; public nint pUnkForRelease; }

[GeneratedComInterface, Guid("00000122-0000-0000-C000-000000000046")]
public partial interface IDropTarget
{
    [PreserveSig] int DragEnter(nint dataObj, uint keys, POINTL pt, ref uint effect);
    [PreserveSig] int DragOver(uint keys, POINTL pt, ref uint effect);
    [PreserveSig] int DragLeave();
    [PreserveSig] int Drop(nint dataObj, uint keys, POINTL pt, ref uint effect);
}

[GeneratedComInterface, Guid("00000121-0000-0000-C000-000000000046")]
public partial interface IDropSource
{
    [PreserveSig] int QueryContinueDrag([MarshalAs(UnmanagedType.Bool)] bool escape, uint keys);
    [PreserveSig] int GiveFeedback(uint effect);
}

/// <summary>What was dropped on the island.</summary>
public sealed class DropPayload
{
    public List<string> Files = new();
    public string Text, Url, UrlTitle;
    public byte[] Png;
    public bool Any => Files.Count > 0 || !string.IsNullOrWhiteSpace(Text) || !string.IsNullOrWhiteSpace(Url) || Png != null;
}

/// <summary>Anything dragged onto the island: files, highlighted text, links, images.</summary>
[GeneratedComClass]
public sealed partial class DropTarget : IDropTarget
{
    /// <summary>Something droppable came over the island (true when it includes files), moved, or left.</summary>
    public Action<bool> Enter;
    public Action Over, Leave;
    public Action<DropPayload> Dropped;
    bool accept;
    const uint DROPEFFECT_COPY = 1, DROPEFFECT_LINK = 4;
    static readonly ushort CF_URLW = (ushort)Win32.RegisterClipboardFormatW("UniformResourceLocatorW");
    static readonly ushort CF_PNG = (ushort)Win32.RegisterClipboardFormatW("PNG");
    static readonly ushort CF_DESCRIPTOR = (ushort)Win32.RegisterClipboardFormatW("FileGroupDescriptorW"), CF_CONTENTS = (ushort)Win32.RegisterClipboardFormatW("FileContents");

    public int DragEnter(nint dataObj, uint keys, POINTL pt, ref uint effect)
    {
        accept = Has(dataObj, (ushort)Win32.CF_HDROP) || Has(dataObj, 13) || Has(dataObj, CF_URLW) || Has(dataObj, CF_PNG) || Has(dataObj, CF_DESCRIPTOR);
        // the shelf keeps a reference or a copy; it never moves the source
        effect = !accept ? 0 : (effect & DROPEFFECT_COPY) != 0 ? DROPEFFECT_COPY : DROPEFFECT_LINK;
        if (accept) Enter?.Invoke(Has(dataObj, (ushort)Win32.CF_HDROP) || Has(dataObj, CF_DESCRIPTOR) && Handed(dataObj).Count > 0);
        Ghost(3, dataObj, pt, effect);
        return 0;
    }

    // ---- the picture of what's dragged ----
    // Windows draws it under the pointer only over windows that ask for it: over the island, the file someone was
    // holding vanished until it was let go
    /// <summary>The window the picture is drawn over.</summary>
    public nint Window;
    nint ghost; bool noGhost;
    /// <summary>Tells Windows' drag picture where the drag is: 3 came in, 4 left, 5 moved, 6 let go (IDropTargetHelper's own places).</summary>
    unsafe void Ghost(int what, nint data = 0, POINTL pt = default, uint effect = 0)
    {
        if (ghost == 0)
        {
            if (noGhost || what != 3) return;
            if (Win32.CoCreateInstance(new Guid("4657278A-411B-11D2-839A-00C04FD918D0"), 0, 1, new Guid("4657278B-411B-11D2-839A-00C04FD918D0"), out ghost) < 0 || ghost == 0) { noGhost = true; ghost = 0; return; }
        }
        var v = *(void***)ghost;
        switch (what)
        {
            case 3: ((delegate* unmanaged[Stdcall]<nint, nint, nint, POINTL*, uint, int>)v[3])(ghost, Window, data, &pt, effect); break;
            case 4: ((delegate* unmanaged[Stdcall]<nint, int>)v[4])(ghost); break;
            case 5: ((delegate* unmanaged[Stdcall]<nint, POINTL*, uint, int>)v[5])(ghost, &pt, effect); break;
            case 6: ((delegate* unmanaged[Stdcall]<nint, nint, POINTL*, uint, int>)v[6])(ghost, data, &pt, effect); break;
        }
    }
    public int DragOver(uint keys, POINTL pt, ref uint effect) { effect = !accept ? 0 : (effect & DROPEFFECT_COPY) != 0 ? DROPEFFECT_COPY : DROPEFFECT_LINK; if (accept) Over?.Invoke(); Ghost(5, 0, pt, effect); return 0; }
    public int DragLeave() { Ghost(4); if (accept) Leave?.Invoke(); accept = false; return 0; }
    public int Drop(nint dataObj, uint keys, POINTL pt, ref uint effect)
    {
        Ghost(6, dataObj, pt, effect);
        var p = new DropPayload { Files = Files(dataObj) };
        if (p.Files.Count == 0) p.Files = Unpack(dataObj, Isola.Services.ShelfStore.DropFolder);
        if (p.Files.Count == 0)
        {
            p.Url = Read(dataObj, CF_URLW);
            p.Text = Read(dataObj, 13);
            if (p.Url == null) p.Png = ReadBytes(dataObj, CF_PNG);
            if (p.Url != null && p.Text != null && p.Text.Trim() != p.Url.Trim()) p.UrlTitle = p.Text.Trim();
        }
        effect = p.Any ? DROPEFFECT_COPY : 0;
        accept = false;
        if (p.Any) Dropped?.Invoke(p); else Leave?.Invoke();
        return 0;
    }

    // ---- files that aren't on the disk yet ----
    // A picture dragged out of a web page, an attachment out of an email, a file out of a ZIP: the program hands over
    // names (FileGroupDescriptorW) and, for each, its contents. Without these, a picture from a page was only kept as
    // its link, and an attachment wasn't taken at all.

    const int DescriptorSize = 592, NameAt = 72, AttributesAt = 36;
    /// <summary>No more than this is taken from another program in one go, so a drop can't fill the disk or hold the island.</summary>
    internal const long MostHanded = 300_000_000;

    /// <summary>The files offered: each one's place in the list and a name that's safe to use. A link's own shortcut (.url) isn't one: the link is taken as a link.</summary>
    static unsafe List<(int index, string name)> Handed(nint obj)
    {
        var list = new List<(int, string)>();
        var bytes = ReadBytes(obj, CF_DESCRIPTOR);
        if (bytes == null || bytes.Length < 4) return list;
        int n = Math.Min(BitConverter.ToInt32(bytes, 0), (bytes.Length - 4) / DescriptorSize);
        for (int i = 0; i < Math.Min(n, 200); i++)
        {
            var d = bytes.AsSpan(4 + i * DescriptorSize, DescriptorSize);
            if ((BitConverter.ToUInt32(d[AttributesAt..]) & 0x10) != 0 && (BitConverter.ToUInt32(d) & 4) != 0) continue;   // a folder
            string name = new string(MemoryMarshal.Cast<byte, char>(d[NameAt..])).Split('\0')[0];
            name = SafeName(name);
            if (name != null && !name.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) list.Add((i, name));
        }
        return list;
    }

    /// <summary>A file's name from another program, with nothing in it that could put the file somewhere else; null when nothing's left.</summary>
    internal static string SafeName(string name)
    {
        name = (name ?? "")[((name ?? "").LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
        name = string.Concat(name.Select(ch => ch < 32 || "<>:\"|?*".Contains(ch) ? '_' : ch)).Trim(' ', '.');
        if (name.Length > 150) { string ext = Path.GetExtension(name); name = name[..(150 - Math.Min(20, ext.Length))].TrimEnd(' ', '.') + (ext.Length <= 20 ? ext : ""); }
        return name.Length == 0 ? null : name;
    }

    internal static unsafe List<string> Unpack(nint obj, string folder)
    {
        var made = new List<string>();
        if (!Has(obj, CF_DESCRIPTOR)) return made;
        long left = MostHanded;
        foreach (var (i, name) in Handed(obj))
        {
            try
            {
                Directory.CreateDirectory(folder);
                string to = Isola.Services.Downloads.Unique(folder, Path.GetFileNameWithoutExtension(name), Path.GetExtension(name));
                long got = 0;
                using (var f = File.Create(to)) got = Contents(obj, i, f, left);
                if (got <= 0) { File.Delete(to); if (got < 0) Log.W("shelf", "a dropped file is too big to take"); continue; }
                left -= got; made.Add(to);
            }
            catch (Exception ex) { Log.W("shelf", "couldn't take a dropped file: " + ex.Message); }
        }
        return made;
    }

    /// <summary>One offered file's contents written out: how many bytes, or -1 when it's more than <paramref name="most"/>.</summary>
    static unsafe long Contents(nint obj, int index, Stream to, long most)
    {
        var fmt = new FORMATETC { cfFormat = CF_CONTENTS, dwAspect = 1, lindex = index, tymed = 4 | 1 /*ISTREAM | HGLOBAL*/ };
        var med = new STGMEDIUM();
        var getData = (delegate* unmanaged[Stdcall]<nint, FORMATETC*, STGMEDIUM*, int>)(*(*(void***)obj + 3));
        if (getData(obj, &fmt, &med) < 0 || med.handle == 0) return 0;
        try
        {
            if (med.tymed == 1)
            {
                nint p = Win32.GlobalLock(med.handle); if (p == 0) return 0;
                try { long n = (long)Win32.GlobalSize(med.handle); if (n > most) return -1; to.Write(new ReadOnlySpan<byte>((void*)p, (int)n)); return n; }
                finally { Win32.GlobalUnlock(med.handle); }
            }
            if (med.tymed != 4) return 0;
            // IStream slots: 3 = Read, 5 = Seek (some programs hand it over standing at its end)
            void** v = *(void***)med.handle;
            var read = (delegate* unmanaged[Stdcall]<nint, byte*, uint, uint*, int>)v[3];
            var seek = (delegate* unmanaged[Stdcall]<nint, long, uint, ulong*, int>)v[5];
            seek(med.handle, 0, 0, null);
            var buf = new byte[64 * 1024]; long total = 0;
            fixed (byte* b = buf)
                while (true)
                {
                    uint n = 0; int hr = read(med.handle, b, (uint)buf.Length, &n);
                    if (n == 0) return total;
                    if ((total += n) > most) return -1;
                    to.Write(buf, 0, (int)n);
                    if (hr < 0) return total;
                }
        }
        finally { Win32.ReleaseStgMedium(&med); }
    }

    // IDataObject slots, called directly: 3 = GetData, 5 = QueryGetData
    static unsafe int GetData(nint obj, ushort cf, STGMEDIUM* med)
    {
        var fmt = new FORMATETC { cfFormat = cf, dwAspect = 1, lindex = -1, tymed = 1 /*HGLOBAL*/ };
        var getData = (delegate* unmanaged[Stdcall]<nint, FORMATETC*, STGMEDIUM*, int>)(*(*(void***)obj + 3));
        return getData(obj, &fmt, med);
    }

    static unsafe bool Has(nint obj, ushort cf)
    {
        if (obj == 0 || cf == 0) return false;
        var fmt = new FORMATETC { cfFormat = cf, dwAspect = 1, lindex = -1, tymed = 1 };
        var query = (delegate* unmanaged[Stdcall]<nint, FORMATETC*, int>)(*(*(void***)obj + 5));
        return query(obj, &fmt) == 0;
    }

    static unsafe string Read(nint obj, ushort cf)
    {
        if (!Has(obj, cf)) return null;
        var med = new STGMEDIUM();
        if (GetData(obj, cf, &med) < 0 || med.handle == 0) return null;
        try
        {
            nint p = Win32.GlobalLock(med.handle);
            if (p == 0) return null;
            try
            {
                int max = (int)Math.Min((long)Win32.GlobalSize(med.handle) / 2, 200_000);
                var s = new string((char*)p, 0, max);
                int z = s.IndexOf('\0');
                return z >= 0 ? s[..z] : s;
            }
            finally { Win32.GlobalUnlock(med.handle); }
        }
        finally { Win32.ReleaseStgMedium(&med); }
    }

    static unsafe byte[] ReadBytes(nint obj, ushort cf)
    {
        if (!Has(obj, cf)) return null;
        var med = new STGMEDIUM();
        if (GetData(obj, cf, &med) < 0 || med.handle == 0) return null;
        try
        {
            nint p = Win32.GlobalLock(med.handle); if (p == 0) return null;
            try { int n = (int)Math.Min((long)Win32.GlobalSize(med.handle), 50_000_000); var b = new byte[n]; Marshal.Copy(p, b, 0, n); return b; }
            finally { Win32.GlobalUnlock(med.handle); }
        }
        finally { Win32.ReleaseStgMedium(&med); }
    }

    /// <summary>CF_HDROP file list out of an IDataObject.</summary>
    public static unsafe List<string> Files(nint dataObj)
    {
        var list = new List<string>();
        if (dataObj == 0 || !Has(dataObj, (ushort)Win32.CF_HDROP)) return list;
        var med = new STGMEDIUM();
        if (GetData(dataObj, (ushort)Win32.CF_HDROP, &med) < 0 || med.handle == 0) return list;
        try
        {
            uint n = Win32.DragQueryFileW(med.handle, 0xFFFFFFFF, null, 0);
            char* buf = stackalloc char[32768];
            for (uint i = 0; i < n; i++)
            {
                uint len = Win32.DragQueryFileW(med.handle, i, buf, 32768);
                if (len > 0) list.Add(new string(buf, 0, (int)len));
            }
        }
        finally { Win32.ReleaseStgMedium(&med); }
        return list;
    }
}

[GeneratedComClass]
public sealed partial class DropSource : IDropSource
{
    public int QueryContinueDrag(bool escape, uint keys)
    {
        if (escape) return 0x40101;            // DRAGDROP_S_CANCEL
        if ((keys & 1) == 0) return 0x40100;   // left button up: DRAGDROP_S_DROP
        return 0;
    }
    public int GiveFeedback(uint effect) => 0x40102;   // DRAGDROP_S_USEDEFAULTCURSORS
}

public static unsafe class DragOut
{
    static readonly StrategyBasedComWrappers cw = new();
    /// <summary>The island's window, for the picture of what's dragged.</summary>
    internal static nint Window;

    /// <summary>Drag a stored text snippet or link out into any app.</summary>
    public static void Text(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            if (Win32.SHCreateDataObject(0, 0, null, 0, new Guid("0000010e-0000-0000-C000-000000000046"), out nint data) != 0 || data == 0) return;
            nuint bytes = (nuint)((text.Length + 1) * 2);
            nint mem = Win32.GlobalAlloc(Win32.GMEM_MOVEABLE, bytes);
            char* p = (char*)Win32.GlobalLock(mem);
            fixed (char* src = text) Buffer.MemoryCopy(src, p, (long)bytes, text.Length * 2);
            p[text.Length] = '\0'; Win32.GlobalUnlock(mem);
            var fmt = new FORMATETC { cfFormat = 13, dwAspect = 1, lindex = -1, tymed = 1 };
            var med = new STGMEDIUM { tymed = 1, handle = mem };
            var setData = (delegate* unmanaged[Stdcall]<nint, FORMATETC*, STGMEDIUM*, int, int>)(*(*(void***)data + 7));   // IDataObject::SetData
            setData(data, &fmt, &med, 1);   // the data object owns mem now
            var src2 = new DropSource();
            nint unk = cw.GetOrCreateComInterfaceForObject(src2, CreateComInterfaceFlags.None);
            Marshal.QueryInterface(unk, typeof(IDropSource).GUID, out nint ds);
            try { int hr = App.Ui.Modal(() => Win32.SHDoDragDrop(Window, data, ds, 1, out _)); Log.I("shelf", $"drag out text -> 0x{hr:X8}"); }
            finally { Marshal.Release(ds); Marshal.Release(unk); Marshal.Release(data); }
        }
        catch (Exception ex) { Log.W("shelf", "drag out text failed: " + ex.Message); }
    }

    /// <summary>Start an OLE drag of files from the shelf into any app or folder (copy/link, never move).</summary>
    public static void Files(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        try
        {
            nint data = DataFor(paths);
            if (data == 0) return;
            var src = new DropSource();
            nint unk = cw.GetOrCreateComInterfaceForObject(src, CreateComInterfaceFlags.None);
            Marshal.QueryInterface(unk, typeof(IDropSource).GUID, out nint ds);
            try
            {
                uint eff = 0;
                int hr = App.Ui.Modal(() => Win32.SHDoDragDrop(Window, data, ds, 1 | 4, out eff));
                Log.I("shelf", $"drag out {paths.Count} item(s) -> 0x{hr:X8} effect {eff}");
            }
            finally { Marshal.Release(ds); Marshal.Release(unk); Marshal.Release(data); }
        }
        catch (Exception ex) { Log.W("shelf", "drag out failed: " + ex.Message); }
    }

    /// <summary>
    /// The shell's own data object for files (0 when none can be found). Each file from its own folder: they were all
    /// taken to be in the first one's, so files from two folders dragged together came out as files that don't exist.
    /// </summary>
    internal static nint DataFor(IReadOnlyList<string> paths)
    {
        nint array = 0; var full = new List<nint>();
        try
        {
            foreach (var p in paths)
                if (Win32.SHParseDisplayName(Services.OutsidePackage.Outside(p), 0, out nint pidl, 0, out _) == 0 && pidl != 0) full.Add(pidl);
            if (full.Count == 0) return 0;
            fixed (nint* items = full.ToArray())
                if (Win32.SHCreateShellItemArrayFromIDLists((uint)full.Count, items, out array) != 0 || array == 0) return 0;
            // IShellItemArray slot 3 = BindToHandler, asked for the items' data object
            Guid handler = new("B8C0BD9F-ED24-455c-83E6-D5390C4FE8C4"), wanted = new("0000010e-0000-0000-C000-000000000046"); nint data = 0;
            var bind = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, Guid*, nint*, int>)(*(*(void***)array + 3));
            return bind(array, 0, &handler, &wanted, &data) == 0 ? data : 0;
        }
        finally
        {
            if (array != 0) Marshal.Release(array);
            foreach (var f in full) Win32.CoTaskMemFree(f);
        }
    }

    /// <summary>Something is being dragged on this PC right now: Windows' own picture of it is following the pointer.</summary>
    public static bool InProgress() { nint w = Win32.FindWindowW("SysDragImage", null); return w != 0 && Win32.IsWindowVisible(w) && (Win32.GetAsyncKeyState(0x01) & 0x8000) != 0; }
}
