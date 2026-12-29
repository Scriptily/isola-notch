using System.Runtime.InteropServices;

namespace Isola.Native;

/// <summary>Windows' own event logs, read only: what Windows wrote down when a program crashed, and what Microsoft Defender did.</summary>
public static unsafe partial class EventLogs
{
    [LibraryImport("wevtapi.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint EvtQuery(nint session, string path, string query, uint flags);
    [LibraryImport("wevtapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EvtNext(nint results, uint size, nint* events, uint timeout, uint flags, out uint returned);
    [LibraryImport("wevtapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EvtRender(nint context, nint item, uint flags, uint size, void* buffer, out uint used, out uint properties);
    [LibraryImport("wevtapi.dll")]
    private static partial int EvtClose(nint handle);

    const uint ChannelPath = 0x1, NewestFirst = 0x200, AsXml = 1;

    /// <summary>The newest events of a log that match, as XML; none when the log can't be read (it's gone, or Windows refuses).</summary>
    public static List<string> Read(string log, string query, int most = 20)
    {
        var found = new List<string>();
        nint set = EvtQuery(0, log, query, ChannelPath | NewestFirst);
        if (set == 0) return found;
        try
        {
            nint one;
            while (found.Count < most && EvtNext(set, 1, &one, 2000, 0, out uint n) && n == 1)
            {
                try
                {
                    EvtRender(0, one, AsXml, 0, null, out uint bytes, out _);
                    if (bytes == 0 || bytes > 1 << 20) continue;
                    var text = new char[bytes / 2 + 1];
                    fixed (char* p = text)
                        if (EvtRender(0, one, AsXml, bytes, p, out _, out _)) found.Add(new string(p));
                }
                finally { EvtClose(one); }
            }
        }
        finally { EvtClose(set); }
        return found;
    }
}
