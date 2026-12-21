using System.Runtime.InteropServices;
using Isola.Native;

namespace Isola.App;

/// <summary>
/// One island per sign-in, whichever version it is: the GitHub install, the Microsoft Store one and a copy run by hand
/// all claim the same name. Two at once would draw over each other, answer the same keys and write the same settings.
/// </summary>
static class OneIsland
{
    /// <summary>Per sign-in session (Local\), so someone else signed in on the same PC has their own island.</summary>
    public static string Name => "Local\\Isola-" + Environment.UserName;

    const int ERROR_ACCESS_DENIED = 5, ERROR_ALREADY_EXISTS = 183;

    /// <summary>
    /// Claims the name for this process: true when no other island has it. The handle is held for as long as the
    /// process lives. <paramref name="waitMs"/>: how long to wait for one that's on its way out (a restart, an update).
    /// </summary>
    public static bool Claim(string name, int waitMs, out nint mutex)
    {
        mutex = Win32.CreateMutexW(0, true, name);
        int err = Marshal.GetLastPInvokeError();
        // Refused is taken, not free: an island started as administrator holds a name a normal start may not even open.
        // That came back as "no other island", and a second one started over the first.
        if (mutex == 0) return err != ERROR_ACCESS_DENIED;
        if (err != ERROR_ALREADY_EXISTS) return true;
        // the copy we replace is on its way out: wait for it, then carry on
        return waitMs > 0 && Win32.WaitForSingleObject(mutex, (uint)waitMs) is 0 or 0x80 /*WAIT_ABANDONED*/;
    }
}
