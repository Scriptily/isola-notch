using System.Runtime.InteropServices;
using Isola.Native;

namespace Isola.Shell;

/// <summary>
/// The text cursor as UI Automation tells it, for the apps that keep it from Windows and from the older way of asking:
/// Windows' own Settings and Explorer, Windows Terminal, the console. Called on a thread that may be left behind, with
/// COM ready on it.
/// </summary>
public static unsafe partial class CaretReader
{
    const int TextPattern = 10014, TextPattern2 = 10024, EditType = 50004;
    static readonly Guid Client = new("ff48dba4-60ef-4201-aa87-54103eef594e"), IClient = new("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"),
        IText = new("32eba289-3583-42c9-9c59-3b6d9a1e9b6a"), IText2 = new("506a921a-fcc9-409f-b23b-37eb74106872");

    /// <summary>
    /// Browsers and the apps built on them answer the older way whenever there is a cursor. Asked this way, they turn on
    /// all they do for screen readers and stay slower for it.
    /// </summary>
    internal static bool Asks(string windowClass) => !windowClass.StartsWith("Chrome_") && !windowClass.StartsWith("Mozilla");

    static void* M(nint o, int slot) => (*(void***)o)[slot];
    static void Drop(ref nint o) { if (o != 0) Marshal.Release(o); o = 0; }

    /// <summary>Null when what has the keyboard isn't text.</summary>
    public static RECT? Read()
    {
        nint uia = 0, el = 0, text = 0, range = 0, list = 0;
        try
        {
            if (CoCreateInstance(Client, 0, 1 /*in this process*/, IClient, out uia) != 0 || uia == 0) return null;
            if (((delegate* unmanaged<nint, nint*, int>)M(uia, 8) /*GetFocusedElement*/)(uia, &el) != 0 || el == 0) return null;
            var as_ = (delegate* unmanaged<nint, int, Guid*, nint*, int>)M(el, 14); /*GetCurrentPatternAs*/
            Guid two = IText2, one = IText;
            if (as_(el, TextPattern2, &two, &text) == 0 && text != 0)
            {
                int active = 0;
                if (((delegate* unmanaged<nint, int*, nint*, int>)M(text, 10) /*GetCaretRange*/)(text, &active, &range) != 0) range = 0;
            }
            if (range == 0)
            {
                Drop(ref text);
                if (as_(el, TextPattern, &one, &text) != 0 || text == 0) return null;
                // nothing selected: an empty selection where the cursor is
                if (((delegate* unmanaged<nint, nint*, int>)M(text, 5) /*GetSelection*/)(text, &list) == 0 && list != 0)
                {
                    int n = 0;
                    if (((delegate* unmanaged<nint, int*, int>)M(list, 3))(list, &n) == 0 && n > 0) ((delegate* unmanaged<nint, int, nint*, int>)M(list, 4))(list, n - 1, &range);
                }
            }
            if (range != 0)
            {
                // between two characters there's no box: the next one's left edge is where it is
                if (Bounds(range) is { } r) return new RECT(r.Right, r.Top, r.Right + 1, r.Bottom);
                if (((delegate* unmanaged<nint, int, int>)M(range, 6) /*ExpandToEnclosingUnit*/)(range, 0 /*a character*/) == 0 && Bounds(range) is { } c) return new RECT(c.Left, c.Top, c.Left + 1, c.Bottom);
            }
            // a field with nothing in it: its beginning
            int type = 0; RECT box;
            if (((delegate* unmanaged<nint, int*, int>)M(el, 21))(el, &type) != 0 || type != EditType) return null;
            if (((delegate* unmanaged<nint, RECT*, int>)M(el, 43) /*CurrentBoundingRectangle*/)(el, &box) != 0 || box.Height is <= 0 or > 200) return null;
            return new RECT(box.Left, box.Top, box.Left + 1, box.Bottom);
        }
        finally { Drop(ref list); Drop(ref range); Drop(ref text); Drop(ref el); Drop(ref uia); }
    }

    /// <summary>The last line's box of a range (its four numbers are left, top, width, height), or null when it has none.</summary>
    static RECT? Bounds(nint range)
    {
        nint a = 0;
        if (((delegate* unmanaged<nint, nint*, int>)M(range, 10) /*GetBoundingRectangles*/)(range, &a) != 0 || a == 0) return null;
        try
        {
            if (SafeArrayGetUBound(a, 1, out int last) != 0 || last < 3 || SafeArrayAccessData(a, out double* d) != 0) return null;
            try { d += (last + 1) / 4 * 4 - 4; return d[3] > 0 ? new RECT((int)d[0], (int)d[1], (int)(d[0] + d[2]), (int)(d[1] + d[3])) : null; }
            finally { SafeArrayUnaccessData(a); }
        }
        finally { SafeArrayDestroy(a); }
    }

    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(in Guid cls, nint outer, uint where, in Guid iid, out nint o);
    [LibraryImport("oleaut32.dll")] private static partial int SafeArrayGetUBound(nint a, uint dim, out int last);
    [LibraryImport("oleaut32.dll")] private static partial int SafeArrayAccessData(nint a, out double* data);
    [LibraryImport("oleaut32.dll")] private static partial int SafeArrayUnaccessData(nint a);
    [LibraryImport("oleaut32.dll")] private static partial int SafeArrayDestroy(nint a);
}
