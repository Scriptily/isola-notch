using Isola.App;
using Isola.Native;
using Microsoft.Win32;

namespace Isola.Services;

/// <summary>Per-app "Show notification banners" values (ShowBanner under each app's notification settings key).</summary>
public interface IBannerStore
{
    IReadOnlyList<string> Apps();
    int? Get(string app);
    void Set(string app, int value);
    void Delete(string app);
    /// <summary>The app's notification sound (SoundFile): null = Windows' default, "" = silent.</summary>
    string GetSound(string app);
    void SetSound(string app, string value);
    void DeleteSound(string app);
    /// <summary>Makes the changes so far real; false if they couldn't be (nothing is assumed done then).</summary>
    bool Commit() => true;
    /// <summary>What was asked for and not made real yet isn't wanted any more.</summary>
    void Forget() { }
    /// <summary>
    /// Done once what was committed is on the disk itself, true if it is. Windows writes the registry there when it gets
    /// round to it: a PC that lost power just after the banners were put back had them off again, with nothing left to
    /// say they weren't the user's own choice.
    /// </summary>
    Task<bool> Settle() => Task.FromResult(true);
}

/// <summary>
/// The Store version's banner settings: read directly, written by Isola's copy outside the package (see
/// <see cref="OutsidePackage"/>), all of a round's changes in one run of it.
/// </summary>
public sealed class HelperBanners : IBannerStore
{
    readonly IBannerStore reads;
    readonly List<string> pending = new();
    /// <summary>Runs the helper with the batch; true when it did all of it.</summary>
    public Func<IReadOnlyList<string>, bool> Run = lines => OutsidePackage.Run("--banner-apply", lines);

    public HelperBanners(IBannerStore reads = null) { this.reads = reads ?? new RegistryBanners(); }

    public IReadOnlyList<string> Apps() => reads.Apps();
    public int? Get(string app) => reads.Get(app);
    public string GetSound(string app) => reads.GetSound(app);
    void Add(string line) { lock (pending) pending.Add(line); }
    public void Set(string app, int value) => Add($"Set\t{app}\t{value}");
    public void Delete(string app) => Add($"Delete\t{app}");
    public void SetSound(string app, string value) => Add($"SetSound\t{app}\t{value}");
    public void DeleteSound(string app) => Add($"DeleteSound\t{app}");

    public void Forget() { lock (pending) pending.Clear(); }

    public bool Commit()
    {
        List<string> batch;
        lock (pending) { if (pending.Count == 0) return true; batch = pending.ToList(); pending.Clear(); }
        return Run(batch);
    }

    /// <summary>The helper's side: applies a batch to the real registry. Returns how many lines failed.</summary>
    public static int Apply(IBannerStore store, IEnumerable<string> lines)
    {
        int failed = 0;
        foreach (var line in lines)
        {
            var p = line.Split('\t');
            if (p.Length < 2 || p[1].Length == 0) continue;
            try
            {
                switch (p[0])
                {
                    case "Set" when p.Length >= 3 && int.TryParse(p[2], out int v): store.Set(p[1], v); break;
                    case "Delete": store.Delete(p[1]); break;
                    case "SetSound" when p.Length >= 3: store.SetSound(p[1], p[2]); break;
                    case "DeleteSound": store.DeleteSound(p[1]); break;
                    default: failed++; break;
                }
            }
            catch { failed++; }
        }
        // here, not in the Store version itself: its own registry isn't quite Windows'
        try { store.Settle().Wait(5000); } catch { }
        return failed;
    }
}

public sealed partial class RegistryBanners : IBannerStore
{
    [System.Runtime.InteropServices.LibraryImport("advapi32.dll")] private static partial int RegFlushKey(Microsoft.Win32.SafeHandles.SafeRegistryHandle key);
    public Task<bool> Settle() => Task.Run(() =>
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(Root); return k == null || RegFlushKey(k.Handle) == 0; }
        catch { return false; }
    });
    /// <summary>Windows' per-app notification settings; tests point it at a key of their own (ISOLA_BANNER_ROOT).</summary>
    static string Root => Environment.GetEnvironmentVariable("ISOLA_BANNER_ROOT") is { Length: > 0 } r ? r : @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";
    public IReadOnlyList<string> Apps()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Root);
        if (k == null) return Array.Empty<string>();
        return LeafApps(path =>
        {
            using var s = path.Length == 0 ? Registry.CurrentUser.OpenSubKey(Root) : Registry.CurrentUser.OpenSubKey(Root + "\\" + path);
            return s == null ? (Array.Empty<string>(), false) : (s.GetSubKeyNames(), s.ValueCount > 0);
        });
    }

    /// <summary>
    /// Every app's settings key, however deep. An app id with backslashes (a
    /// desktop program's, like PowerShell's "{GUID}\WindowsPowerShell\v1.0\powershell.exe")
    /// is stored as nested keys, and only the innermost holds its settings. Only
    /// the first level used to be read, so such apps got their value written to
    /// an empty parent and kept their banner and chime.
    /// </summary>
    internal static List<string> LeafApps(Func<string, (string[] subkeys, bool hasValues)> open, int maxDepth = 6)
    {
        var apps = new List<string>();
        void Walk(string path, int depth)
        {
            var (subs, values) = open(path);
            if (path.Length > 0 && values) apps.Add(path);
            if (depth >= maxDepth) return;
            foreach (var s in subs) Walk(path.Length == 0 ? s : path + "\\" + s, depth + 1);
        }
        Walk("", 0);
        return apps;
    }
    public int? Get(string app)
    {
        using var k = Registry.CurrentUser.OpenSubKey(Root + "\\" + app);
        return k?.GetValue("ShowBanner") is int v ? v : null;
    }
    public void Set(string app, int value)
    {
        using var k = Registry.CurrentUser.OpenSubKey(Root + "\\" + app, true);
        k?.SetValue("ShowBanner", value, RegistryValueKind.DWord);
    }
    public void Delete(string app)
    {
        using var k = Registry.CurrentUser.OpenSubKey(Root + "\\" + app, true);
        k?.DeleteValue("ShowBanner", false);
    }
    public string GetSound(string app)
    {
        using var k = Registry.CurrentUser.OpenSubKey(Root + "\\" + app);
        return k?.GetValue("SoundFile") as string;
    }
    public void SetSound(string app, string value)
    {
        using var k = Registry.CurrentUser.OpenSubKey(Root + "\\" + app, true);
        k?.SetValue("SoundFile", value, RegistryValueKind.String);
    }
    public void DeleteSound(string app)
    {
        using var k = Registry.CurrentUser.OpenSubKey(Root + "\\" + app, true);
        k?.DeleteValue("SoundFile", false);
    }
}

/// <summary>
/// Windows' own notification banners and their chime, switched off while the
/// island shows notifications (with its own sounds), so each one comes once.
/// The banner going off left the chime: Windows played it with the island's
/// popup. Each app's sound is its SoundFile value; blank silences it at once
/// and removing it brings the default back (both measured).
///
/// Windows' main "Notifications" switch can't be used: written directly it
/// does nothing (measured), and switched off it would also stop notifications
/// reaching the notification center, which is where the island reads them.
/// Each app's "Show notification banners" (ShowBanner = 0) takes effect at
/// once, and notifications still land in the center.
///
/// It must never stay off when the island can't show them. Before anything is
/// changed, the original values go to a journal; they come back when the
/// setting goes off, when the island can't show alerts (its screen is off, a
/// fullscreen app), on quit and sign-out; a small watcher process puts them
/// back if the island crashes or is killed; and whatever a journal still holds
/// is restored at the next start and by the uninstaller. An app whose banners
/// were already off is never touched, and one the user changes in the
/// meantime keeps the user's choice.
/// </summary>
public sealed class WindowsBanners
{
    readonly IBannerStore store;
    readonly string journal;
    readonly Dictionary<string, Taken> taken = new(StringComparer.OrdinalIgnoreCase);
    internal record struct Taken(bool HadBanner, int Banner, bool HadSound, string Sound);
    public bool Active { get; private set; }
    /// <summary>Apps left alone: Phone Link's calls (the island presses buttons on that popup) and apps whose notifications only they can act on.</summary>
    public Func<string, bool> Exempt = DefaultExempt;

    public static bool DefaultExempt(string app) => app.Contains("YourPhoneCalling", StringComparison.OrdinalIgnoreCase);

    public WindowsBanners(IBannerStore s, string journalPath) { store = s; journal = journalPath; }

    /// <summary>When writing last failed (the Store version's helper couldn't run): no new try for a while, rather than every second.</summary>
    double failedAt = double.NegativeInfinity;
    public const double RetryAfter = 300;

    public int Count => taken.Count;

    /// <summary>Banners off for every app not yet handled (again later: new apps appear). Idempotent.</summary>
    public void Suppress() { if (Ui.Clock.Now - failedAt >= RetryAfter) Suppress(false, Read(store, new(taken.Keys, StringComparer.OrdinalIgnoreCase))); }

    /// <summary>
    /// The same without holding the island up: going through every app's settings is hundreds of reads of the registry, 30 to
    /// 150 ms, taken every minute and right in the middle of an animation. They're read on another thread, and when there are
    /// many to write, that waits for the island to be still (not for ever).
    /// </summary>
    /// <param name="only">Just these (the apps turned off on the island), while Windows shows the others'.</param>
    public void SuppressSoon(Func<bool> wanted, Func<bool> moving, Func<string, bool> only = null)
    {
        if (looking || busy || Ui.Clock.Now - failedAt < RetryAfter) return;
        looking = true;
        var known = new HashSet<string>(taken.Keys, StringComparer.OrdinalIgnoreCase);
        Task.Run(() =>
        {
            List<Found> found = null;
            try { found = Read(store, known); } catch (Exception ex) { Log.D("banners", "couldn't read the apps' settings: " + ex.Message); }
            Ui.Post(() => { if (found == null) looking = false; else Then(Ui.Clock.Now + 5); });
            void Then(double latest)
            {
                if (found.Count > Few && moving() && Ui.Clock.Now < latest) { Ui.After(0.2, () => Then(latest)); return; }
                looking = false;
                if (wanted() && !busy) Suppress(true, found, only);
            }
        });
    }
    bool looking;
    /// <summary>So many apps' settings are written in a millisecond or two.</summary>
    const int Few = 3;

    readonly record struct Found(string App, int? Banner, string Sound);

    /// <summary>The apps whose banners are on and that aren't handled yet. On any thread: it only reads.</summary>
    static List<Found> Read(IBannerStore store, HashSet<string> known)
    {
        var found = new List<Found>();
        foreach (var app in store.Apps())
        {
            if (known.Contains(app)) continue;
            int? cur;
            try { cur = store.Get(app); } catch { continue; }
            if (cur == 0) continue;                         // already off, by the user: not ours
            string snd = null;
            try { snd = store.GetSound(app); } catch { }
            found.Add(new(app, cur, snd));
        }
        return found;
    }

    void Suppress(bool soon, List<Found> found, Func<string, bool> only = null)
    {
        var add = new List<string>();
        foreach (var (app, cur, snd) in found)
        {
            if (taken.ContainsKey(app)) continue;
            if (Exempt(app) || only?.Invoke(app) == false) continue;
            taken[app] = new Taken(cur.HasValue, cur ?? 1, snd != null, snd ?? "");
            add.Add(app);
        }
        if (add.Count == 0) { Active |= only == null; return; }
        bool before = Active; if (soon) Active |= only == null;      // from here on there's something to put back
        // the journal first: a crash part-way can still be undone
        var lines = Lines(); int mine = round + 1;
        Round(soon, () => Write(lines, mine), add, app => { if (taken.ContainsKey(app)) TurnOff(app); }, done => Off(add, before, done, only == null));
    }

    void TurnOff(string app)
    {
        try { store.Set(app, 0); store.SetSound(app, ""); } catch (Exception ex) { Log.D("banners", $"{app}: {ex.Message}"); }
    }

    void Off(List<string> add, bool before, bool done, bool all)
    {
        if (!done)
        {
            // nothing was changed: forget them (Windows keeps showing its banners, as before)
            foreach (var app in add) taken.Remove(app);
            Active = before; Save();
            failedAt = Ui.Clock.Now;
            Log.W("banners", $"couldn't turn Windows' banners off; trying again in {RetryAfter / 60:0} minutes");
            return;
        }
        if (!Active || add.Count > 0) Log.I("banners", $"Windows banners off for {add.Count} app(s) ({taken.Count} in all)");
        Active |= all;
    }

    // ---- many at once --------------------------------------------------------------------------------------------

    /// <summary>
    /// A PC used for years has settings for some 2,000 apps, and writing them all in one go held the island up for a tenth
    /// of a second, off as it came back and on just as a game came up. So a round goes in slices: this long at a time, in ms.
    /// </summary>
    internal const double Slice = 2;
    int round; bool busy; Task<bool> committing = Task.FromResult(true);

    /// <summary>
    /// First, then each app, then made real. Soon: with the first and the last on another thread and the apps a few at a
    /// time; a newer round takes its place wherever it is (what was written is told by the values themselves, see Put).
    /// Otherwise all of it before this returns.
    /// </summary>
    void Round(bool soon, Action first, IReadOnlyList<string> apps, Action<string> each, Action<bool> done)
    {
        int mine = ++round; busy = false;
        store.Forget();   // a round that's cut short leaves nothing behind to be written with this one
        if (!soon)
        {
            // one that's being made real is let finish, or it would be after this one
            try { committing.Wait(35_000); } catch { }
            first(); foreach (var a in apps) each(a); done(store.Commit()); return;
        }
        busy = true;
        void Then(Task t, Action next) => t.ContinueWith(_ => Ui.Post(() => { if (mine == round) next(); }), TaskScheduler.Default);
        void Some(int i)
        {
            if (mine != round) return;
            long from = System.Diagnostics.Stopwatch.GetTimestamp();
            while (i < apps.Count && System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds < Slice) each(apps[i++]);
            if (i < apps.Count) { Ui.After(0, () => Some(i)); return; }
            var made = committing = Task.Run(() => { try { return store.Commit(); } catch { return false; } });
            Then(made, () => { busy = false; done(made.Result); });
        }
        Then(committing, () => Then(Task.Run(first), () => Some(0)));
    }

    /// <summary>
    /// Windows is showing its own banner for this app's notification: banners are being kept off, but this app's
    /// weren't yet (its first notification ever: Windows makes an app's settings only as it first notifies), and
    /// the user hasn't turned them off themselves.
    /// </summary>
    public bool WouldShow(string app)
    {
        if (!Active || taken.ContainsKey(app) || Exempt(app)) return false;
        try { return (store.Get(app) ?? 1) != 0; } catch { return false; }
    }

    /// <summary>
    /// The apps turned off on the island changed. One turned on again gets its banners back where Windows is to show
    /// them: an app left to Windows, or any while the island can't show notifications.
    /// </summary>
    public void OffChanged(Func<string, bool> off)
    {
        if (busy) { Ui.After(0.3, () => OffChanged(off)); return; }
        foreach (var app in taken.Keys.Where(a => Exempt(a) || !Active && !off(a)).ToList()) Release(app);
    }

    /// <summary>Gives one app its banners back (it became exempt: only it can act on its notifications).</summary>
    public void Release(string app)
    {
        if (busy) { Ui.After(0.3, () => Release(app)); return; }
        if (!taken.Remove(app, out var e)) return;
        Put(store, app, e);
        if (!store.Commit()) { taken[app] = e; Log.W("banners", $"couldn't give {app} its banners back; kept for the next restore"); return; }
        Save();
    }

    /// <summary>All of them back before this returns: Isola is closing.</summary>
    public void Restore(string why) => Restore(why, false, null);
    /// <summary>The same without holding the island up, over the next moments.</summary>
    /// <param name="keep">These stay off: the apps turned off on the island don't pop up in Windows while it steps aside either.</param>
    public void RestoreSoon(string why, Func<string, bool> keep = null) => Restore(why, true, keep);
    /// <summary>Settings are being written, over a few moments.</summary>
    public bool Busy => busy;

    void Restore(string why, bool soon, Func<string, bool> keep)
    {
        var back = taken.Keys.Where(a => keep?.Invoke(a) != true).ToList();
        if (back.Count > 0) Log.I("banners", $"Windows banners back for {back.Count} app(s) ({why}){(taken.Count > back.Count ? $", {taken.Count - back.Count} turned off by you" : "")}");
        Active = false;
        // one that's to stay off may not be off yet, when this comes in the middle of turning them off
        var stay = busy ? taken.Keys.Except(back).ToHashSet() : null;
        // (what's taken stays known until it's all back, for closing in the middle of it)
        Round(soon, () => { }, stay == null ? back : back.Concat(stay).ToList(), app => { if (stay?.Contains(app) == true) TurnOff(app); else if (taken.TryGetValue(app, out var e)) Put(store, app, e); }, done => Back(done, soon, back));
    }

    void Back(bool done, bool soon, List<string> back)
    {
        // couldn't be written: the journal stays, for the watcher or the next start
        if (!done) { Log.W("banners", "couldn't put Windows' banners back now; the journal keeps them"); foreach (var a in back) taken.Remove(a); return; }
        foreach (var a in back) taken.Remove(a);
        var kept = taken.Count > 0 ? Lines() : null;
        // the journal goes once Windows has it all on the disk, and only if nothing's been put in it since
        int at = ++written;
        void Drop(Task<bool> t) { lock (saving) if (t.IsCompletedSuccessfully && t.Result && written == at) try { if (kept != null) Isola.Shared.Vault.WriteLines(journal, kept); else File.Delete(journal); } catch { } }
        var settle = store.Settle();
        if (settle.IsCompleted && !soon) { Drop(settle); Settled = Task.CompletedTask; }
        else Settled = settle.ContinueWith(Drop, TaskScheduler.Default);
    }
    int written; readonly object saving = new();
    /// <summary>The last <see cref="Restore"/> is on the disk (Isola is closing: worth a moment's wait; the next start has the journal otherwise).</summary>
    public Task Settled { get; private set; } = Task.CompletedTask;

    static void Put(IBannerStore store, string app, Taken e)
    {
        try
        {
            // each value only if it is still what we set: a change since is the user's choice
            if (store.Get(app) == 0) { if (e.HadBanner) store.Set(app, e.Banner); else store.Delete(app); }
            if (store.GetSound(app) == "") { if (e.HadSound) store.SetSound(app, e.Sound); else store.DeleteSound(app); }
        }
        catch (Exception ex) { Log.D("banners", $"restoring {app}: {ex.Message}"); }
    }

    void Save()
    {
        Write(Lines(), round);
    }
    List<string> Lines() => taken.Select(kv => $"{kv.Key}\t{(kv.Value.HadBanner ? 1 : 0)}\t{kv.Value.Banner}\t{(kv.Value.HadSound ? 1 : 0)}\t{kv.Value.Sound}").ToList();
    void Write(List<string> lines, int of)
    {
        // one app per line, "app<TAB>hadBanner<TAB>banner<TAB>hadSound<TAB>sound":
        // nothing a reflection-free build can't read (a sound path has no tabs)
        lock (saving)
        {
            if (of != round) return;   // another round began while this waited for its thread
            written++;
            Isola.Shared.Vault.WriteLines(journal, lines);
        }
    }

    /// <summary>Restores whatever a journal holds (a previous run that never got to). Returns how many apps.</summary>
    public static int RestoreJournal(IBannerStore store, string path)
    {
        if (!File.Exists(path)) return 0;
        int n = 0;
        try
        {
            foreach (var line in Isola.Shared.Vault.ReadLines(path))
            {
                var p = line.Split('\t');
                if (p.Length < 3 || !int.TryParse(p[2], out int v)) continue;
                // three fields: a journal from before sounds were handled
                Put(store, p[0], new Taken(p[1] == "1", v, p.Length >= 5 && p[3] == "1", p.Length >= 5 ? p[4] : "")); n++;
            }
            if (!store.Commit()) { Log.W("banners", "couldn't restore the journal now; kept for next time"); return 0; }
            if (store.Settle() is var settle && settle.Wait(5000) && settle.Result) File.Delete(path);
        }
        catch (Exception ex) { Log.W("banners", "journal restore failed: " + ex.Message); }
        if (n > 0) Log.I("banners", $"Windows banners back for {n} app(s) left over from a previous run");
        return n;
    }

    /// <summary>
    /// The watcher: a second copy of the island, started with --banner-guard,
    /// that waits for the island's process to end however it ends (a crash, Task
    /// Manager) and then restores the journal. After a normal quit the journal
    /// is already gone and it simply exits.
    /// </summary>
    /// <summary>The watcher's command line from what its launcher was given (a path with spaces stays one argument).</summary>
    public static string GuardArgs(IEnumerable<string> rest) => "--banner-guard " + string.Join(" ", rest.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));

    public static int Guard(int pid, string path, bool store = false)
    {
        uint code = 0;
        nint h = Win32.OpenProcess(0x00100000 /*SYNCHRONIZE*/ | 0x1000 /*QUERY_LIMITED_INFORMATION*/, false, (uint)pid);
        if (h != 0) { Win32.WaitForSingleObject(h, 0xFFFFFFFF); Win32.GetExitCodeProcess(h, out code); Win32.CloseHandle(h); }
        // how it ended, for the next start to tell a crash from being ended (Crashes)
        Crashes.Saw(Path.GetDirectoryName(path)!, pid, code, DateTime.UtcNow);
        RestoreJournal(new RegistryBanners(), path);
        new Isola.Arrange.NativeSnap().Sync(false);
        // A crash brings the island back (a quit, Task Manager or setup ending it doesn't)
        if (Crashed(code) && Environment.ProcessPath is { } exe && AllowRestart(Path.Combine(Path.GetDirectoryName(path)!, "restarts.txt"), DateTime.Now))
            try
            {
                // the Store version's watcher is a copy outside the package: it starts the packaged app, never itself
                if (store) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{Isola.Shared.Switchover.StoreFamily}!Isola") { UseShellExecute = false });
                else System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, $"--after-crash 0x{code:X8}") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
            }
            catch { }
        return 0;
    }

    /// <summary>
    /// An exit code that means the process failed rather than was ended: a
    /// Windows exception (0xC...: access violation, fail-fast) or .NET's
    /// unhandled exception. Not 0 (quit), 1 (Task Manager, taskkill),
    /// 0xFFFFFFFF (a program ending it, as setup does during an update) or
    /// Ctrl+C. Nor an antivirus ending it (STATUS_VIRUS_INFECTED, _DELETED): on
    /// 2026-12-11 the watcher started the island again the moment Microsoft
    /// Defender stopped it, which is just what malware does.
    /// </summary>
    internal static bool Crashed(uint code) => Crashes.IsCrash(code);

    /// <summary>At most three crash restarts in ten minutes: a crash at startup mustn't loop forever.</summary>
    internal static bool AllowRestart(string file, DateTime now)
    {
        try
        {
            var recent = Isola.Shared.Vault.ReadLines(file)
                .Select(l => DateTime.TryParse(l, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t : DateTime.MinValue)
                .Where(t => now - t < TimeSpan.FromMinutes(10)).ToList();
            if (recent.Count >= 3) return false;
            recent.Add(now);
            Isola.Shared.Vault.WriteLines(file, recent.Select(t => t.ToString("o", System.Globalization.CultureInfo.InvariantCulture)));
            return true;
        }
        catch { return false; }
    }
}
