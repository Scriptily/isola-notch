using System.Runtime.InteropServices;
using Isola.App;
using Isola.Native;

namespace Isola.Services;

/// <summary>
/// Presses a button on Windows' own notification, for the apps that can only take a click there while they wait
/// (Git's updater asking whether to install): their banner stays Windows' own, and the island's button presses the
/// same button on it through UI Automation (the accessibility API screen readers use), in the banner while it's on
/// screen, or else in the notification center. It looks for the notification by its title, then the button with
/// that label after it, so another notification's "Yes" is never pressed. No keys or clicks are sent.
/// </summary>
public static unsafe partial class PhoneLink
{
    /// <summary>
    /// Presses <paramref name="label"/> on the notification titled <paramref name="title"/> (null: the notification
    /// itself, as a click on it). True when it was found and pressed.
    /// </summary>
    public static bool PressToast(string title, string label)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;
        nint uia = 0;
        try
        {
            if (CoCreateInstance(CLSID_CUIAutomation, 0, 1, IID_IUIAutomation, out uia) < 0 || uia == 0) return false;
            // Windows' notification windows: the banner and the notification center (found by their process, not
            // their names, which are in the user's language)
            var wins = new List<nint>();
            nint h = 0;
            while ((h = Win32.FindWindowExW(0, h, null, null)) != 0)
            {
                if (!Win32.IsWindowVisible(h)) continue;
                Win32.GetWindowThreadProcessId(h, out uint pid);
                string exe = Path.GetFileName(Win32.ProcessPath(pid) ?? "").ToLowerInvariant();
                if (exe is "shellexperiencehost.exe" or "explorer.exe" && Win32.ClassName(h) == "Windows.UI.Core.CoreWindow") wins.Add(h);
            }
            foreach (var w in wins)
                if (PressAfter(uia, w, title, label)) { Log.I("toast", $"pressed \"{label ?? "the notification"}\" on Windows' own notification"); return true; }
            return false;
        }
        catch (Exception ex) { Log.W("toast", "UI Automation failed: " + ex.Message); return false; }
        finally { if (uia != 0) Marshal.Release(uia); }
    }

    /// <summary>The first element after one named like <paramref name="title"/> that's named <paramref name="label"/> and can be pressed.</summary>
    static bool PressAfter(nint uia, nint hwnd, string title, string label)
    {
        nint el = 0, cond = 0, arr = 0;
        try
        {
            if (((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)V(uia)[6])(uia, hwnd, &el) < 0 || el == 0) return false;     // ElementFromHandle
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)V(uia)[21])(uia, &cond) < 0) return false;                          // CreateTrueCondition
            if (((delegate* unmanaged[Stdcall]<nint, int, nint, nint*, int>)V(el)[6])(el, 4 /*Descendants*/, cond, &arr) < 0 || arr == 0) return false;   // FindAll
            int len = 0;
            ((delegate* unmanaged[Stdcall]<nint, int*, int>)V(arr)[3])(arr, &len);
            bool found = false;
            for (int i = 0; i < Math.Min(len, 600); i++)
            {
                nint e = 0;
                if (((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)V(arr)[4])(arr, i, &e) < 0 || e == 0) continue;
                try
                {
                    nint bstr = 0;
                    ((delegate* unmanaged[Stdcall]<nint, nint*, int>)V(e)[23])(e, &bstr);     // get_CurrentName
                    string name = bstr == 0 ? "" : Marshal.PtrToStringBSTR(bstr);
                    if (bstr != 0) SysFreeString(bstr);
                    bool isTitle = name.Contains(title, StringComparison.OrdinalIgnoreCase);
                    if (!found) { if (!isTitle) continue; found = true; if (label != null) continue; }
                    else if (label == null || !name.Trim().Equals(label.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                    if (Invoke(e)) return true;
                }
                finally { Marshal.Release(e); }
            }
            return false;
        }
        finally { if (arr != 0) Marshal.Release(arr); if (cond != 0) Marshal.Release(cond); if (el != 0) Marshal.Release(el); }
    }

    static bool Invoke(nint e)
    {
        nint pat = 0;
        if (((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)V(e)[16])(e, 10000 /*Invoke*/, &pat) < 0 || pat == 0) return false;   // GetCurrentPattern
        try
        {
            Marshal.QueryInterface(pat, IID_Invoke, out nint inv);
            if (inv == 0) return false;
            int hr = ((delegate* unmanaged[Stdcall]<nint, int>)V(inv)[3])(inv);   // Invoke
            Marshal.Release(inv);
            return hr >= 0;
        }
        finally { Marshal.Release(pat); }
    }
}
