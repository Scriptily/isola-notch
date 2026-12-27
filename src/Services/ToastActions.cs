using System.Runtime.InteropServices;
using System.Xml.Linq;
using Isola.App;
using Isola.Native;

namespace Isola.Services;

/// <summary>A button on a Windows notification ("Dismiss", "Stop reminders", "Yes").</summary>
public sealed class ToastButton
{
    public string Label = "", Arguments = "";
    /// <summary>foreground, background, protocol or system (Windows' own Dismiss and Snooze).</summary>
    public string Activation = "foreground";
    /// <summary>The input it sends (hint-inputId): a reply's Send sits beside its box.</summary>
    public string InputId = "";
    /// <summary>Success (green) or Critical (red), as the app styled it (hint-buttonStyle); empty for plain.</summary>
    public string Style = "";
    /// <summary>The app changes the notification after this button instead of ending it (afterActivationBehavior="pendingUpdate").</summary>
    public bool Stays;
}

/// <summary>A box to type in, or a list to pick from, on a Windows notification (a reply, a snooze time).</summary>
public sealed class ToastInput
{
    public string Id = "", Type = "text", Placeholder = "", Title = "", Default = "";
    public List<(string id, string content)> Choices = new();
}

/// <summary>What a Windows notification does when it's clicked, and its buttons.</summary>
public sealed class ToastInfo
{
    /// <summary>The notification's own arguments (its "launch"): a link for protocol activation.</summary>
    public string Launch = "";
    public string Activation = "foreground";
    public List<ToastButton> Buttons = new();
    public List<ToastInput> Inputs = new();
    /// <summary>reminder, alarm, incomingCall or urgent: Windows keeps the first two on screen until they're dealt with.</summary>
    public string Scenario = "";
    /// <summary>duration="long": Windows shows it for 25 s instead of about 7.</summary>
    public bool Long;
    /// <summary>The app asked for no sound.</summary>
    public bool Silent;
    /// <summary>The small line saying where it came from ("via a website").</summary>
    public string Attribution = "";
    /// <summary>The picture in place of the app's icon (often the sender's), and whether it's cut to a circle.</summary>
    public string Logo = "";
    public bool LogoCircle;
    /// <summary>A progress bar's fill (0..1) and its status line; null when it has none (or it's bound to data Windows fills in).</summary>
    public double? Progress;
    public string ProgressStatus = "";
}

/// <summary>How a click reaches the app.</summary>
public enum ToastRoute
{
    /// <summary>A link or an app's address: opened as Windows would.</summary>
    Protocol,
    /// <summary>The app registered a handler with Windows: it's called with the arguments, exactly as Windows does.</summary>
    Activator,
    /// <summary>A Store app: it's started with the arguments.</summary>
    Packaged,
    /// <summary>Windows' own buttons (Dismiss): handled by Isola.</summary>
    System,
    /// <summary>Only the process that showed it can take the click (Git's updater waits on its own toast): nothing outside can.</summary>
    Live,
    /// <summary>Nothing to do but open the app.</summary>
    OpenApp,
}

/// <summary>
/// Makes a click on a notification in the island do what a click on Windows' own banner does. Windows doesn't hand
/// other apps a notification's actions (UserNotificationListener has its text and icon only), but keeps each one,
/// whole, in its notification database: read-only, by the same id, the notification's arguments and its buttons
/// come from there when it arrives. A click then goes the way Windows sends it: a link is opened; an app that
/// registered a handler (its toast activator) has it called with the arguments; a Store app is started with them.
/// </summary>
public static partial class ToastActions
{
    // ---- what the notification says ------------------------------------------------------------------------

    /// <summary>The click and the buttons from a toast's XML; null when it isn't one.</summary>
    internal static ToastInfo Parse(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;
        try
        {
            var toast = XDocument.Parse(xml).Root;
            if (toast == null || toast.Name.LocalName != "toast") return null;
            var info = new ToastInfo
            {
                Launch = (string)toast.Attribute("launch") ?? "",
                Activation = ((string)toast.Attribute("activationType") ?? "foreground").ToLowerInvariant(),
                Scenario = ((string)toast.Attribute("scenario") ?? "").Trim(),
                Long = ((string)toast.Attribute("duration") ?? "") == "long",
            };
            var all = toast.Descendants().ToList();
            info.Silent = all.Any(e => e.Name.LocalName == "audio" && ((string)e.Attribute("silent") ?? "") == "true");
            info.Attribution = all.FirstOrDefault(e => e.Name.LocalName == "text" && ((string)e.Attribute("placement") ?? "") == "attribution")?.Value.Trim() ?? "";
            var logo = all.FirstOrDefault(e => e.Name.LocalName == "image" && ((string)e.Attribute("placement") ?? "") == "appLogoOverride");
            if (logo != null) { info.Logo = (string)logo.Attribute("src") ?? ""; info.LogoCircle = ((string)logo.Attribute("hint-crop") ?? "") == "circle"; }
            var progress = all.FirstOrDefault(e => e.Name.LocalName == "progress");
            if (progress != null && double.TryParse((string)progress.Attribute("value"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pv))
            {
                info.Progress = Math.Clamp(pv, 0, 1);
                info.ProgressStatus = ((string)progress.Attribute("valueStringOverride") ?? (string)progress.Attribute("status") ?? "").Trim();
                if (info.ProgressStatus.StartsWith('{')) info.ProgressStatus = "";   // bound to data the app fills in later
            }
            foreach (var i in all.Where(e => e.Name.LocalName == "input"))
            {
                var input = new ToastInput
                {
                    Id = (string)i.Attribute("id") ?? "", Type = ((string)i.Attribute("type") ?? "text").ToLowerInvariant(),
                    Placeholder = ((string)i.Attribute("placeHolderContent") ?? "").Trim(), Title = ((string)i.Attribute("title") ?? "").Trim(),
                    Default = (string)i.Attribute("defaultInput") ?? "",
                };
                foreach (var c in i.Elements().Where(e => e.Name.LocalName == "selection"))
                    input.Choices.Add(((string)c.Attribute("id") ?? "", ((string)c.Attribute("content") ?? "").Trim()));
                if (input.Id.Length > 0) info.Inputs.Add(input);
            }
            foreach (var a in toast.Descendants().Where(e => e.Name.LocalName == "action"))
            {
                // buttons placed in a right-click menu aren't on the banner
                if (((string)a.Attribute("placement") ?? "") == "contextMenu") continue;
                string label = ((string)a.Attribute("content") ?? "").Trim();
                string args = (string)a.Attribute("arguments") ?? "";
                string act = ((string)a.Attribute("activationType") ?? "foreground").ToLowerInvariant();
                // Windows' own Snooze can't be passed on (nothing outside Windows can bring another app's notification
                // back later); its own Dismiss has no words until Windows supplies them
                if (act == "system" && args != "dismiss") continue;
                if (act == "system" && label.Length == 0) label = "Dismiss";
                if (label.Length == 0) continue;
                info.Buttons.Add(new ToastButton { Label = label, Arguments = args, Activation = act,
                    InputId = (string)a.Attribute("hint-inputId") ?? "", Style = (string)a.Attribute("hint-buttonStyle") ?? "",
                    Stays = ((string)a.Attribute("afterActivationBehavior") ?? "").Equals("pendingUpdate", StringComparison.OrdinalIgnoreCase) });
            }
            return info;
        }
        catch (Exception ex) { Log.D("toast", "unreadable toast: " + ex.Message); return null; }
    }

    /// <summary>
    /// How a click with these arguments reaches the app. <paramref name="activator"/> is the app's registered
    /// handler, if it has one; a Store app's id has a '!' (its family name and the app in it).
    /// </summary>
    internal static ToastRoute RouteFor(string activation, string args, string aumid, Guid? activator)
    {
        if (activation == "system") return ToastRoute.System;
        if (activation == "protocol") return Uri.TryCreate(args, UriKind.Absolute, out _) ? ToastRoute.Protocol : ToastRoute.OpenApp;
        if (activator is { } g && g != Guid.Empty) return ToastRoute.Activator;
        if (!string.IsNullOrEmpty(aumid) && aumid.Contains('!')) return ToastRoute.Packaged;
        // Windows' own notices (AutoPlay's "Choose what to do with this disc", a device to set up) aren't an app's:
        // the shell takes their click itself, and there's no app to open, so only Windows' own notification can
        // answer it, as with an app still waiting for its click
        if (aumid != null && aumid.StartsWith("Windows.SystemToast.", StringComparison.OrdinalIgnoreCase)) return ToastRoute.Live;
        // a desktop app with no handler: only its own process, while it's still waiting, can take a click that
        // carries something (arguments, a button); one that carries nothing just opens the app
        return string.IsNullOrEmpty(args) ? ToastRoute.OpenApp : ToastRoute.Live;
    }

    /// <summary>
    /// Whether this app's notifications can only be answered by the app itself, while it waits (Git's updater
    /// gives its toast 15 s): neither the click nor any of its buttons can be passed on from outside. Their
    /// banners are left to Windows, so a click on the real one gets there in time.
    /// </summary>
    internal static bool LiveOnly(ToastInfo t, string aumid, Guid? activator)
    {
        if (t == null) return false;
        bool body = RouteFor(t.Activation, t.Launch, aumid, activator) == ToastRoute.Live;
        bool anyButtonLive = t.Buttons.Any(b => RouteFor(b.Activation, b.Arguments, aumid, activator) == ToastRoute.Live);
        return body || anyButtonLive;
    }

    // ---- reading it from Windows' notification database -------------------------------------------------------

    static string DbPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Notifications", "wpndatabase.db");

    /// <summary>The notification with this id (UserNotification.Id), from Windows' notification database; null if it's gone or unreadable.</summary>
    /// <summary>The ids of the notifications Windows has now, straight from its store; null when it can't be read.</summary>
    internal static HashSet<uint> Ids()
    {
        nint db = 0, st = 0;
        try
        {
            if (!File.Exists(DbPath) || sqlite3_open_v2(DbPath, out db, 1 /* read-only */, 0) != 0) return null;
            sqlite3_busy_timeout(db, 100);
            if (sqlite3_prepare_v2(db, "SELECT Id FROM Notification WHERE Type = 'toast'", -1, out st, 0) != 0) return null;
            var ids = new HashSet<uint>();
            int r;
            while ((r = sqlite3_step(st)) == 100 /* SQLITE_ROW */) ids.Add((uint)sqlite3_column_int64(st, 0));
            return r == 101 /* SQLITE_DONE */ ? ids : null;   // half a list would look like the rest had gone
        }
        catch { return null; }
        finally
        {
            if (st != 0) sqlite3_finalize(st);
            if (db != 0) sqlite3_close_v2(db);
        }
    }

    public static ToastInfo Read(uint id)
    {
        nint db = 0, st = 0;
        try
        {
            if (!File.Exists(DbPath)) return null;
            // read-only: Isola never writes there; Windows keeps it in WAL mode, which lets a reader in alongside it
            if (sqlite3_open_v2(DbPath, out db, 1 /* SQLITE_OPEN_READONLY */, 0) != 0) return null;
            sqlite3_busy_timeout(db, 250);
            if (sqlite3_prepare_v2(db, "SELECT Payload FROM Notification WHERE Id = ?1 AND Type = 'toast'", -1, out st, 0) != 0) return null;
            sqlite3_bind_int64(st, 1, id);
            if (sqlite3_step(st) != 100 /* SQLITE_ROW */) return null;
            int n = sqlite3_column_bytes(st, 0);
            nint p = sqlite3_column_blob(st, 0);
            if (p == 0 || n <= 0 || n > 1_000_000) return null;
            var bytes = new byte[n];
            Marshal.Copy(p, bytes, 0, n);
            return Parse(System.Text.Encoding.UTF8.GetString(bytes).TrimEnd('\0'));
        }
        catch (Exception ex) { Log.D("toast", "couldn't read the notification's actions: " + ex.Message); return null; }
        finally
        {
            if (st != 0) sqlite3_finalize(st);
            if (db != 0) sqlite3_close_v2(db);
        }
    }

    // winsqlite3 is part of Windows (10 and later): no SQLite to ship
    [LibraryImport("winsqlite3.dll", StringMarshalling = StringMarshalling.Utf8)] private static partial int sqlite3_open_v2(string filename, out nint db, int flags, nint vfs);
    [LibraryImport("winsqlite3.dll")] private static partial int sqlite3_busy_timeout(nint db, int ms);
    [LibraryImport("winsqlite3.dll", StringMarshalling = StringMarshalling.Utf8)] private static partial int sqlite3_prepare_v2(nint db, string sql, int bytes, out nint stmt, nint tail);
    [LibraryImport("winsqlite3.dll")] private static partial int sqlite3_bind_int64(nint stmt, int index, long value);
    [LibraryImport("winsqlite3.dll")] private static partial int sqlite3_step(nint stmt);
    [LibraryImport("winsqlite3.dll")] private static partial nint sqlite3_column_blob(nint stmt, int col);
    [LibraryImport("winsqlite3.dll")] private static partial long sqlite3_column_int64(nint stmt, int col);
    [LibraryImport("winsqlite3.dll")] private static partial int sqlite3_column_bytes(nint stmt, int col);
    [LibraryImport("winsqlite3.dll")] private static partial int sqlite3_finalize(nint stmt);
    [LibraryImport("winsqlite3.dll")] private static partial int sqlite3_close_v2(nint db);

    // ---- the app's handler ---------------------------------------------------------------------------------------

    static readonly Dictionary<string, Guid?> activators = new();
    static Dictionary<string, Guid> shortcuts;          // app id -> activator, from the Start menu's shortcuts
    static double shortcutsAt = double.NegativeInfinity;
    static int scanning;

    /// <summary>Whether the Start menu's shortcuts have been read (until then, no app is taken for live-only).</summary>
    public static bool Ready => Volatile.Read(ref shortcuts) != null;

    /// <summary>
    /// The toast activator the app registered with Windows (a COM class Windows calls with a notification's
    /// arguments): in the registry for most (Windows' own, Spotify, PowerToys), on its Start menu shortcut for
    /// others (Chrome, Edge, Discord). Null when it has none, or while the shortcuts are still being read.
    /// </summary>
    internal static void ActivatorForTest(string aumid, Guid g) { lock (activators) activators[aumid] = g; }
    public static Guid? ActivatorFor(string aumid)
    {
        if (string.IsNullOrEmpty(aumid)) return null;
        lock (activators)
            // "none" is asked again every few minutes: an app's update may add one
            if (activators.TryGetValue(aumid, out var known) && (known != null || Ui.Clock.Now - shortcutsAt <= 300)) return known;
        Guid? found = null;
        foreach (var hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
        {
            try
            {
                using var k = hive.OpenSubKey(@"SOFTWARE\Classes\AppUserModelId\" + aumid);
                if (k?.GetValue("CustomActivator") is string s && Guid.TryParse(s, out var g) && g != Guid.Empty) { found = g; break; }
            }
            catch { }
        }
        var map = Volatile.Read(ref shortcuts);
        if (found == null && map != null && map.TryGetValue(aumid, out var viaShortcut)) found = viaShortcut;
        if (found == null && map == null) { WarmShortcuts(); return null; }   // not known yet: asked again later
        // an app installed since the shortcuts were read: read them again (in the background), at most every few minutes
        if (found == null && Ui.Clock.Now - shortcutsAt > 300) WarmShortcuts(force: true);
        lock (activators) activators[aumid] = found;
        return found;
    }

    /// <summary>Reads the Start menu's shortcuts for their apps' toast activators, in the background (once, or again when forced), then <paramref name="done"/> there.</summary>
    public static void WarmShortcuts(bool force = false, Action done = null)
    {
        if ((!force && shortcuts != null) || Interlocked.Exchange(ref scanning, 1) == 1) return;
        OnComThread(() =>
        {
            try
            {
                var map = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
                foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Programs), Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms) })
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (var lnk in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories))
                        if (ShortcutActivator(lnk) is var (id, clsid)) map.TryAdd(id, clsid);
                }
                Volatile.Write(ref shortcuts, map);
                shortcutsAt = Ui.Clock.Now;
                lock (activators) foreach (var k in activators.Where(kv => kv.Value == null).Select(kv => kv.Key).ToList()) activators.Remove(k);
                Log.D("toast", $"{map.Count} app(s) with a notification handler on their shortcut");
            }
            finally { Volatile.Write(ref scanning, 0); }
            done?.Invoke();
        });
    }

    // System.AppUserModel.ID (5) and System.AppUserModel.ToastActivatorCLSID (26)
    static readonly Guid IID_IShellItem2 = new("7e9fb0d3-919f-4307-ab2e-9b1860310c93");
    static readonly Guid PKEY_AppUserModel = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

    /// <summary>A shortcut's app id and toast activator, when it has both.</summary>
    static unsafe (string, Guid)? ShortcutActivator(string lnk)
    {
        nint item = 0;
        try
        {
            if (Win32.SHCreateItemFromParsingName(lnk, 0, IID_IShellItem2, out item) < 0 || item == 0) return null;
            var vt = *(nint**)item;
            // IShellItem2: GetCLSID is its 15th method, GetString its 18th (after IUnknown's 3 and IShellItem's 5)
            var getClsid = (delegate* unmanaged[Stdcall]<nint, PropertyKey*, Guid*, int>)vt[14];
            var getString = (delegate* unmanaged[Stdcall]<nint, PropertyKey*, char**, int>)vt[17];
            var kClsid = new PropertyKey { Fmtid = PKEY_AppUserModel, Pid = 26 };
            Guid clsid;
            if (getClsid(item, &kClsid, &clsid) < 0 || clsid == Guid.Empty) return null;
            var kId = new PropertyKey { Fmtid = PKEY_AppUserModel, Pid = 5 };
            char* id = null;
            if (getString(item, &kId, &id) < 0 || id == null) return null;
            try { var s = new string(id); return s.Length > 0 ? (s, clsid) : null; }
            finally { Marshal.FreeCoTaskMem((nint)id); }
        }
        catch { return null; }
        finally { if (item != 0) Marshal.Release(item); }
    }

    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Fmtid; public uint Pid; }

    // ---- doing it ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Does what a click would: the whole notification when <paramref name="button"/> is null, else that button.
    /// <paramref name="dismiss"/> takes it off Windows' list, as a click on Windows' own popup does (it stayed in the
    /// notification center, opened or not), unless its app keeps it up to change it;
    /// <paramref name="whenLive"/> runs when only the app itself could have taken it (opens the notification
    /// center, where the real one still is); <paramref name="refused"/> when the app's handler didn't start or
    /// wouldn't have it (off the UI thread), before the app itself is opened instead. Returns how it went, for the log.
    /// </summary>
    public static ToastRoute Run(ToastInfo t, ToastButton button, string aumid, Action dismiss, Action whenLive, IReadOnlyDictionary<string, string> inputs = null, Action refused = null, bool cleared = false)
    {
        string activation = button?.Activation ?? t?.Activation ?? "foreground";
        string args = button?.Arguments ?? t?.Launch ?? "";
        var activator = ActivatorFor(aumid);
        var route = t == null ? ToastRoute.OpenApp : RouteFor(activation, args, aumid, activator);
        // a notification whose buttons only its app can take: a click on it is the app's to take too
        if (route == ToastRoute.OpenApp && button == null && Ready && LiveOnly(t, aumid, activator)) route = ToastRoute.Live;
        // shortcuts not read yet: a handler may still be there, so it isn't given up on as live-only
        if (route == ToastRoute.Live && !Ready) route = ToastRoute.OpenApp;
        // cleared from Windows since, and clicked in Recent: there's no real one left to press (it opened an empty
        // notification center), so its app opens
        if (route == ToastRoute.Live && cleared) route = ToastRoute.OpenApp;
        Log.I("toast", $"{(button == null ? "notification" : "button")} clicked: {route}");
        // what it opens may come to the front (a click on the island is what asked for it)
        Win32.AllowSetForegroundWindow(-1);
        var done = button?.Stays == true ? null : dismiss;
        switch (route)
        {
            case ToastRoute.Protocol: Services.Shell.Open(args); done?.Invoke(); break;
            case ToastRoute.System: if (args == "dismiss" || args.Length == 0) dismiss?.Invoke(); break;
            // (a reply that wasn't taken leaves it there, to be answered again)
            case ToastRoute.Activator: OnComThread(() => { if (CallActivator(activator!.Value, aumid, args, inputs)) { done?.Invoke(); return; } if (refused == null) done?.Invoke(); refused?.Invoke(); Launch(aumid); }); break;
            case ToastRoute.Packaged: OnComThread(() => { if (!StartPackaged(aumid, args)) OpenApp(aumid); done?.Invoke(); }); break;
            case ToastRoute.Live: whenLive?.Invoke(); break;
            case ToastRoute.OpenApp: Launch(aumid); done?.Invoke(); break;
        }
        return route;
    }

    /// <summary>Opens the app when its handler won't act; tests watch it.</summary>
    internal static Action<string> Launch = OpenApp;

    static void OpenApp(string aumid) => Services.Shell.OpenApp(aumid);

    // COM on a thread of its own: starting the app's handler can take seconds, never the UI's
    static void OnComThread(Action work)
    {
        var th = new Thread(() =>
        {
            int hr = CoInitializeEx(0, 0 /* COINIT_MULTITHREADED */);
            try { work(); }
            catch (Exception ex) { Log.W("toast", "activating failed: " + ex.Message); }
            finally { if (hr >= 0) CoUninitialize(); }
        }) { IsBackground = true, Name = "toast activation" };
        th.Start();
    }

    static readonly Guid IID_INotificationActivationCallback = new("53E31837-6600-4A81-9395-75CFFE746F94");

    /// <summary>The last activation's result (HRESULT), for the log and checks.</summary>
    internal static int LastResult;

    /// <summary>What was typed or picked (a reply), and their defaults: every input the notification has, by its id.</summary>
    public static Dictionary<string, string> Inputs(ToastInfo t, string inputId = null, string typed = null)
    {
        var d = new Dictionary<string, string>();
        foreach (var i in t?.Inputs ?? new())
            d[i.Id] = i.Id == inputId && typed != null ? typed : i.Type == "selection" ? (i.Default.Length > 0 ? i.Default : i.Choices.FirstOrDefault().id ?? "") : i.Default;
        return d;
    }

    /// <summary>Whether a reply typed in the island can reach the app: only through a handler it registered (Windows passes the text to it).</summary>
    public static bool CanReply(string aumid) => ActivatorFor(aumid) != null;

    /// <summary>Calls the app's toast activator as Windows does: its INotificationActivationCallback::Activate, with the arguments.</summary>
    internal static unsafe bool CallActivator(Guid clsid, string aumid, string args, IReadOnlyDictionary<string, string> inputs = null)
    {
        nint obj = 0;
        // NOTIFICATION_USER_INPUT_DATA: a key and a value, both strings, for each of the notification's inputs
        var strings = new List<nint>();
        nint data = 0; int count = inputs?.Count ?? 0;
        try
        {
            if (count > 0)
            {
                data = Marshal.AllocCoTaskMem(count * 2 * IntPtr.Size);
                int k = 0;
                foreach (var (key, value) in inputs!)
                {
                    nint kp = Marshal.StringToCoTaskMemUni(key), vp = Marshal.StringToCoTaskMemUni(value ?? "");
                    strings.Add(kp); strings.Add(vp);
                    Marshal.WriteIntPtr(data, (2 * k) * IntPtr.Size, kp);
                    Marshal.WriteIntPtr(data, (2 * k + 1) * IntPtr.Size, vp);
                    k++;
                }
            }
            // an app's handler is a program of its own (Chrome's notification_helper, Spotify, Discord); Windows' own are
            // libraries its shell loads (Windows Security's reminders, Security and Maintenance): either is taken, as
            // Windows takes them (out-of-process only, Windows' own all answered "class not registered")
            int hr = CoCreateInstance(clsid, 0, 0x5 /* CLSCTX_INPROC_SERVER | CLSCTX_LOCAL_SERVER */, IID_INotificationActivationCallback, out obj);
            LastResult = hr;
            if (hr < 0 || obj == 0) { Log.D("toast", $"the app's handler didn't start (0x{hr:x8})"); return false; }
            var activate = (delegate* unmanaged[Stdcall]<nint, char*, char*, nint, uint, int>)(*(nint**)obj)[3];
            fixed (char* id = aumid ?? "") fixed (char* a = args ?? "")
                hr = activate(obj, id, a, data, (uint)count);
            LastResult = hr;
            if (hr < 0) Log.D("toast", $"the app's handler declined it (0x{hr:x8})");
            return hr >= 0;
        }
        finally
        {
            if (obj != 0) Marshal.Release(obj);
            foreach (var p in strings) Marshal.FreeCoTaskMem(p);
            if (data != 0) Marshal.FreeCoTaskMem(data);
        }
    }

    /// <summary>
    /// The picture a notification shows in place of the app's icon (a sender's avatar), read from where the app put
    /// it on this computer: a file, or the app's own data folder (ms-appdata). Never fetched from the internet.
    /// </summary>
    public static byte[] LogoBytes(ToastInfo t, string aumid)
    {
        try { return LogoPath(t, aumid) is { } path && File.Exists(path) && new FileInfo(path).Length <= 4_000_000 ? File.ReadAllBytes(path) : null; }
        catch { return null; }
    }

    /// <summary>Where that picture is on this computer; null for one that isn't.</summary>
    internal static string LogoPath(ToastInfo t, string aumid)
    {
        if (t == null || string.IsNullOrWhiteSpace(t.Logo)) return null;
        try
        {
            string src = t.Logo.Trim(), path = null;
            if (src.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) path = new Uri(src).LocalPath;
            else if (src.StartsWith("ms-appdata:///", StringComparison.OrdinalIgnoreCase) && aumid?.Contains('!') == true)
            {
                string rest = Uri.UnescapeDataString(src["ms-appdata:///".Length..]).Replace('/', '\\');
                string family = aumid[..aumid.IndexOf('!')];
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", family);
                int slash = rest.IndexOf('\\');
                if (slash > 0)
                {
                    string folder = rest[..slash].ToLowerInvariant() switch { "local" => "LocalState", "roaming" => "RoamingState", "temp" => "TempState", _ => null };
                    if (folder != null) path = Path.Combine(root, folder, rest[(slash + 1)..]);
                }
            }
            else if (Path.IsPathRooted(src)) path = src;
            // (nor from another computer: a path on one makes Windows sign in there with this account)
            return path == null || path.StartsWith(@"\\") || path.StartsWith("//") ? null : path;
        }
        catch { return null; }
    }

    static readonly Guid CLSID_ApplicationActivationManager = new("45BA127D-10A8-46EA-8AB7-56EA9078943C");
    static readonly Guid IID_IApplicationActivationManager = new("2e941141-7f97-4756-ba1d-9decde894a3d");

    /// <summary>Starts a Store app with the notification's arguments (as its launch arguments).</summary>
    static unsafe bool StartPackaged(string aumid, string args)
    {
        nint obj = 0;
        try
        {
            if (CoCreateInstance(CLSID_ApplicationActivationManager, 0, 0x17 /* CLSCTX_ALL */, IID_IApplicationActivationManager, out obj) < 0 || obj == 0) return false;
            var activate = (delegate* unmanaged[Stdcall]<nint, char*, char*, int, uint*, int>)(*(nint**)obj)[3];
            uint pid;
            int hr;
            fixed (char* id = aumid) fixed (char* a = args ?? "")
                hr = activate(obj, id, a, 0, &pid);
            return hr >= 0;
        }
        finally { if (obj != 0) Marshal.Release(obj); }
    }

    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(in Guid clsid, nint outer, uint ctx, in Guid iid, out nint obj);
    [LibraryImport("ole32.dll")] private static partial int CoInitializeEx(nint reserved, uint coinit);
    [LibraryImport("ole32.dll")] private static partial void CoUninitialize();
}
