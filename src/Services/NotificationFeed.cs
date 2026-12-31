using Isola.App;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using WinRT;

namespace Isola.Services;

public sealed class NotificationItem
{
    public uint Id;
    public string App = "", AppId = "", Title = "", Body = "";
    /// <summary>"Phone Link" when App is a phone app relayed by it; otherwise empty.</summary>
    public string Via = "";
    /// <summary>The phone app's bundle id, for its icon.</summary>
    public string Bundle;
    public byte[] Icon;
    public DateTime At;
    public bool IsCall;
    /// <summary>The notification's lines as Windows gave them (Title and Body join them).</summary>
    public List<string> Lines = new();
    /// <summary>Who's calling, when it's a call: the line that isn't "Incoming call".</summary>
    public string Caller = "";
    /// <summary>What a click on it does, and its buttons, from Windows' notification database (null if unknown).</summary>
    public ToastInfo Toast;
    /// <summary>The notification's own picture (a sender's avatar), when it has one on this computer.</summary>
    public byte[] Avatar;
}

/// <summary>
/// Windows notifications (toasts) - including Phone Link's, so iPhone messages
/// and calls arrive here - through UserNotificationListener.
///
/// Unpackaged apps may read the notification list but cannot subscribe to its
/// change event (it throws without package identity), so while the setting is
/// on the list is polled every 1.5 s and diffed. Off, it costs nothing.
///
/// Waiting for the next poll put every notification up to 1.5 s late, sound
/// and all. Windows writes each one to its notification store as it arrives,
/// so a change there polls at once (<see cref="StoreChanged"/>); the timer
/// stays as the fallback.
/// </summary>
public sealed partial class NotificationFeed
{
    readonly IClock clock;
    UserNotificationListener listener;

    /// <summary>
    /// Takes a notification off Windows' screen and out of its notification center. Not on the caller's thread: it's
    /// Windows' time (a frame or so, more on a busy computer), and the island is opening for the same notification.
    /// </summary>
    public void Remove(uint id)
    {
        var take = TakeAway ?? (i => listener?.RemoveNotification(i));
        Task.Run(() => { try { take(id); } catch (Exception ex) { Log.D("notify", "couldn't remove one: " + ex.Message); } });
    }
    /// <summary>Tests: Windows' part of <see cref="Remove"/>.</summary>
    internal Action<uint> TakeAway;
    readonly Dictionary<uint, NotificationItem> seen = new();
    /// <summary>Still in Windows' notification center, as of the last look.</summary>
    public bool Has(uint id) => seen.ContainsKey(id);
    readonly Dictionary<string, byte[]> icons = new();
    public readonly List<NotificationItem> Recent = new();
    public event Action<NotificationItem> Arrived;     // UI thread
    /// <summary>Ones not seen before, those already in the notification center at the start too; before <see cref="Arrived"/>. UI thread.</summary>
    public event Action<IReadOnlyCollection<NotificationItem>> Listed;
    /// <summary>What's in the notification center, as last read.</summary>
    public IReadOnlyCollection<NotificationItem> Known => seen.Values;
    public event Action<NotificationItem> Removed;     // UI thread
    public string Status { get; private set; } = "Off";
    /// <summary>Windows lets Isola read notifications, and it is reading them.</summary>
    public bool Reading => running && allowed;
    bool allowed;
    long timer;
    bool primed, busy, running;

    public NotificationFeed(IClock c) { clock = c; ReadOne = OneOf; ReadAll = AllOf; }

    public async Task StartAsync()
    {
        if (running) return;
        running = true;
        try
        {
            listener = UserNotificationListener.Current;
            var access = await listener.RequestAccessAsync().AsTask().ConfigureAwait(false);
            if (access != UserNotificationListenerAccessStatus.Allowed)
            {
                Status = "Windows denied notification access (Settings -> Privacy -> Notifications)";
                Log.W("notify", Status);
                Ui.Post(Denied); return;
            }
            Status = "On"; allowed = true;
            Log.I("notify", "notification access allowed; polling");
            Ui.Post(() => { Watch(); Schedule(0.1); });
        }
        catch (Exception ex) { Status = "Unavailable: " + ex.Message; Log.E("notify", "notification listener unavailable", ex); running = false; }
    }

    /// <summary>
    /// Not allowed (yet): Windows' answer is looked at now and then, without asking again, so allowing it later in
    /// Windows' settings is all it takes. Taken back while running, the feed stops counting as reading, which gives
    /// Windows its own popups back.
    /// </summary>
    void Denied()
    {
        allowed = false; Ui.Cancel(ref timer);
        if (running) timer = Ui.After(20, () =>
        {
            timer = 0;
            if (!running) return;
            if (Access() == UserNotificationListenerAccessStatus.Allowed) { running = false; _ = StartAsync(); }
            else Denied();
        });
    }
    static UserNotificationListenerAccessStatus Access()
    {
        try { return UserNotificationListener.Current.GetAccessStatus(); } catch { return UserNotificationListenerAccessStatus.Unspecified; }
    }
    double accessAt;

    public void Stop() { running = false; allowed = false; Ui.Cancel(ref timer); Unwatch(); Status = "Off"; primed = trusted = false; seen.Clear(); }

    /// <summary>A notification may be arriving (the store changed), before it's been read: UI thread.</summary>
    public event Action Stirring;
    FileSystemWatcher watch;
    double ownUntil;   // the store's changes until then are this feed's own reading of it
    bool again;        // a poll the store asked for that found nothing yet: one more look

    /// <summary>The folder Windows keeps the notification store in (tests point it at their own).</summary>
    internal static string StoreFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Notifications");

    internal void Watch()
    {
        if (watch != null) return;
        try
        {
            watch = new FileSystemWatcher(StoreFolder, "wpndatabase.db*") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size };
            watch.Changed += (_, _) => { if (Interlocked.Exchange(ref posted, 1) == 0) Ui.Post(() => { posted = 0; StoreChanged(); }); };
            watch.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Log.D("notify", "the store can't be watched, so only the timer looks: " + ex.Message); Unwatch(); }
    }
    int posted;
    void Unwatch() { try { watch?.Dispose(); } catch { } watch = null; }

    /// <summary>The store changed. Reading it changes it too (Windows notes the reads), so nothing counts during a poll and just after.</summary>
    internal bool StoreChanged()
    {
        if (!running || busy || clock.Now < ownUntil) return false;
        ownUntil = clock.Now + 0.25;
        again = true;
        Stirring?.Invoke();
        Schedule(0.03);   // the write that woke this is one of a few; the list has it by then
        return true;
    }
    /// <summary>For tests: on, without asking Windows.</summary>
    internal void Pretend() => running = allowed = true;
    /// <summary>When the next look is due after one that ended now: soon when the store asked and it found nothing new.</summary>
    internal double NextLook(bool found)
    {
        ownUntil = clock.Now + 0.12;
        bool soon = again && !found || pending;
        again = pending = false;
        return soon ? 0.2 : 1.5;
    }

    void Schedule(double s) { Ui.Cancel(ref timer); if (running) timer = Ui.After(s, () => _ = Poll()); }

    async Task Poll()
    {
        if (busy || listener == null) { Schedule(1.5); return; }
        if (clock.Now - accessAt > 20)
        {
            accessAt = clock.Now;
            if (Access() != UserNotificationListenerAccessStatus.Allowed)
            {
                Status = "Windows denied notification access (Settings -> Privacy -> Notifications)";
                Log.W("notify", "notification access was taken back"); Denied(); return;
            }
        }
        busy = true;
        bool found = false;
        try
        {
            long asked = Environment.TickCount64;
            var known = new Dictionary<uint, NotificationItem>(seen);
            bool all = !primed || !trusted || clock.Now - allAt > AllEvery;
            if (all) allAt = clock.Now;
            var items = await Task.Run(() => Look(known, all)).ConfigureAwait(false);
            found = items?.Any(i => !known.ContainsKey(i.Id)) == true;
            if (found && primed) Log.D("notify", $"a new one, read in {Environment.TickCount64 - asked} ms{(all ? " with the whole list" : "")}");
            if (items != null) Ui.Post(() => Apply(items));
        }
        catch (Exception ex) { Log.D("notify", "poll failed: " + ex.Message); }
        finally { busy = false; Ui.Post(() => Schedule(NextLook(found))); }
    }

    // ---- finding what's new, quickly --------------------------------------------------------------------------
    // Windows takes about 40 ms over each notification still in its list to hand the list over (half a second with
    // ten of them, measured), and a new one waited for all that before it showed and sounded. It was also asked every
    // second and a half with nothing changed. Which ones there are stands in Windows' store, read in a millisecond or
    // two, so only the new one is asked for. The whole list is still read now and then, and every time if the store
    // can't be read or doesn't agree with it.

    /// <summary>How often the whole list is read anyway, seconds.</summary>
    internal const double AllEvery = 60;
    double allAt = double.NegativeInfinity;
    volatile bool trusted;
    internal bool Trusted => trusted;
    /// <summary>One stands in the store that Windows didn't hand over yet: looked at again right away, not in 1.5 s.</summary>
    volatile bool pending;
    /// <summary>In the store, but Windows doesn't hand it over: asked for this many times, then left alone until the whole list is next read.</summary>
    const int Tries = 3;
    Dictionary<uint, int> refused = new();

    /// <summary>The ids in Windows' store, or null when it can't be read (tests put their own in, as for the next two).</summary>
    internal Func<HashSet<uint>> StoreIds = ToastActions.Ids;
    internal Func<uint, Task<NotificationItem>> ReadOne;
    internal Func<Dictionary<uint, NotificationItem>, Task<List<NotificationItem>>> ReadAll;

    /// <summary>What's in Windows' list now, or null if nothing changed since <paramref name="known"/>.</summary>
    internal async Task<List<NotificationItem>> Look(Dictionary<uint, NotificationItem> known, bool all)
    {
        if (!all && StoreIds() is { } ids)
        {
            var fresh = ids.Where(i => !known.ContainsKey(i) && refused.GetValueOrDefault(i) < Tries).ToList();
            if (fresh.Count == 0 && known.Keys.All(ids.Contains)) return null;
            var items = known.Values.Where(k => ids.Contains(k.Id)).ToList();
            bool left = false;
            foreach (var id in fresh)
            {
                var it = await ReadOne(id).ConfigureAwait(false);
                if (it != null) { items.Add(it); refused.Remove(id); }
                else left |= (refused[id] = refused.GetValueOrDefault(id) + 1) < Tries;
            }
            pending = left;
            return items;
        }
        var list = await ReadAll(known).ConfigureAwait(false);
        var now = StoreIds();
        // one in the list the store doesn't know would be taken for gone: the list is read every time then, as before
        trusted = now != null && list.All(i => now.Contains(i.Id));
        refused = now == null ? new() : now.Where(i => list.All(l => l.Id != i)).ToDictionary(i => i, _ => Tries);
        return list;
    }

    async Task<NotificationItem> OneOf(uint id)
    {
        UserNotification n = null;
        try { n = listener?.GetNotification(id); } catch { }   // gone again already, or not ready yet
        return n == null ? null : await Shaped(n).ConfigureAwait(false);
    }

    async Task<List<NotificationItem>> AllOf(Dictionary<uint, NotificationItem> known)
    {
        var items = new List<NotificationItem>();
        foreach (var n in await listener.GetNotificationsAsync(NotificationKinds.Toast).AsTask().ConfigureAwait(false))
            items.Add(known.TryGetValue(n.Id, out var had) ? had : await Shaped(n).ConfigureAwait(false));
        return items;
    }

    async Task<NotificationItem> Shaped(UserNotification n)
    {
        var it = new NotificationItem { Id = n.Id, At = n.CreationTime.LocalDateTime };
        try
        {
            it.App = n.AppInfo?.DisplayInfo?.DisplayName ?? "";
            it.AppId = n.AppInfo?.AppUserModelId ?? "";
        }
        catch { }
        try
        {
            var b = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            var texts = b?.GetTextElements().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList() ?? new();
            string bundle = PhoneLink.Is(it.AppId) && texts.Count >= 2 ? await PhoneLink.BundleForAsync(texts[0], clock.Now).ConfigureAwait(false) : null;
            Shape(it, texts, bundle);
        }
        catch { }
        it.Toast = ToastActions.Read(n.Id);
        it.Caller = CallerOf(it) ?? "";
        it.Avatar = ToastActions.LogoBytes(it.Toast, it.AppId);
        it.IsCall = it.Caller.Length > 0;
        // relayed phone apps all share Phone Link's id: their icons are keyed by app
        string iconKey = it.Bundle != null ? "phone:" + it.Bundle : it.AppId;
        if (!string.IsNullOrEmpty(iconKey) && !icons.ContainsKey(iconKey))
            // an app relayed from the phone: its own icon or none (Phone Link's logo says nothing about it)
            icons[iconKey] = it.Bundle != null ? PhoneLink.Icon(it.Bundle) : await Logo(n).ConfigureAwait(false);
        it.Icon = icons.GetValueOrDefault(iconKey);
        return it;
    }

    /// <summary>
    /// Title and message from the notification's lines. For a phone app relayed
    /// by Phone Link (<paramref name="phoneBundle"/> known), the first line is the
    /// app's name, not the title: it becomes the app, and the title and message
    /// follow it. Anything else, or a Phone Link notification whose first line
    /// isn't a known phone app (calls, messages), reads the ordinary way.
    /// </summary>
    internal static void Shape(NotificationItem it, List<string> texts, string phoneBundle)
    {
        it.Lines = texts.ToList();
        // one with no words at all says it's a notification; its app's name stood there twice
        it.Title = texts.Count > 0 ? texts[0] : "New notification";
        // each on its own line, as Windows shows them: an email's subject ran into its first sentence
        it.Body = string.Join("\n", texts.Skip(1));
        if (phoneBundle == null || texts.Count < 2) return;
        it.App = PhoneLink.Clean(texts[0]);
        it.Via = "Phone Link";
        it.Bundle = phoneBundle;
        it.Title = texts[1];
        it.Body = string.Join("\n", texts.Skip(2));
    }

    /// <summary>
    /// Whether a notification is a phone call ringing. Only Phone Link's own
    /// call notification counts: one of its first lines is exactly "Incoming
    /// call" (or "Calling…"), and the caller is the line beside it. Phone Link
    /// puts the caller (a name or a number) first and "Incoming call" under it;
    /// 1.4.0 looked only at the first line and missed every real call. Matching
    /// "is calling" anywhere made an app's message ("Your cart is calling",
    /// relayed from the phone) ring like a call, so a phone app relayed by
    /// Phone Link never counts, and the words must be a whole line, not part of
    /// a sentence.
    /// </summary>
    internal static bool IsPhoneCall(NotificationItem it) => CallerOf(it) != null;

    /// <summary>Who's calling if it's a call (the line that isn't "Incoming call"), else null.</summary>
    internal static string CallerOf(NotificationItem it)
    {
        bool fromPhoneLink = it.AppId.Contains("YourPhone", StringComparison.OrdinalIgnoreCase) || it.App.Equals("Phone Link", StringComparison.OrdinalIgnoreCase);
        if (!fromPhoneLink || it.Bundle != null || it.Via.Length > 0) return null;
        var lines = it.Lines.Count > 0 ? it.Lines : new List<string> { it.Title };
        for (int i = 0; i < Math.Min(3, lines.Count); i++)
        {
            if (!CallLine.IsMatch(lines[i].Trim())) continue;
            // the caller is the first other line with something in it; a call with no name says so
            string caller = lines.Where((l, j) => j != i && !string.IsNullOrWhiteSpace(l) && !CallLine.IsMatch(l.Trim())).FirstOrDefault()?.Trim();
            return string.IsNullOrEmpty(caller) ? "Unknown caller" : caller;
        }
        // Windows in another language: the words are different, but a call's notification is still marked as one, and
        // the caller still comes first
        if (it.Toast?.Scenario.Equals("incomingCall", StringComparison.OrdinalIgnoreCase) == true)
            return lines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l))?.Trim() ?? "Unknown caller";
        return null;
    }
    /// <summary>Who's calling when an app of its own has a call come in (WhatsApp, Teams), here or relayed from the phone; "" when it doesn't say, null when it isn't one.</summary>
    internal static string Ringing(NotificationItem it)
    {
        var lines = (it.Lines.Count > 0 ? it.Lines : new List<string> { it.Title, it.Body }).Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).ToList();
        if (it.Toast?.Scenario.Equals("incomingCall", StringComparison.OrdinalIgnoreCase) != true && !lines.Any(CallLine.IsMatch)) return null;
        // a relayed one has its app's name among its lines
        return lines.FirstOrDefault(l => !CallLine.IsMatch(l) && !l.Equals(it.App, StringComparison.OrdinalIgnoreCase)) ?? "";
    }
    static readonly System.Text.RegularExpressions.Regex CallLine = new(@"^(incoming (voice |video |audio )?call|calling(…|\.\.\.)?)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// The app's own icon. GetLogo gives one only for packaged apps; desktop apps
    /// (Discord, PowerShell, Spotify) came back empty and showed a generic bell.
    /// shell:AppsFolder\{app id} is where the Start menu takes every app's icon
    /// from, packaged or not, so that comes first; GetLogo is the fallback.
    /// </summary>
    static async Task<byte[]> Logo(UserNotification n)
    {
        string aumid = n.AppInfo?.AppUserModelId;
        if (!string.IsNullOrEmpty(aumid))
        {
            var png = await Task.Run(() => StaIcon(aumid) ?? RegisteredIcon(aumid)).ConfigureAwait(false);
            if (png != null) return png;
        }
        try
        {
            var r = n.AppInfo?.DisplayInfo?.GetLogo(new Windows.Foundation.Size(64, 64));
            if (r == null) return null;
            using var s = await r.OpenReadAsync().AsTask().ConfigureAwait(false);
            using var ns = s.AsStreamForRead(); using var ms = new MemoryStream();
            await ns.CopyToAsync(ms).ConfigureAwait(false);
            return ms.ToArray();
        }
        catch { return null; }
    }

    /// <summary>
    /// The picture a desktop app with no Start menu entry registered for its notifications (its key under
    /// AppUserModelId, where Windows' banner takes it from). It showed a bell here.
    /// </summary>
    internal static byte[] RegisteredIcon(string aumid, Func<string, string> read = null)
    {
        try
        {
            read ??= id =>
            {
                foreach (var hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
                {
                    using var k = hive.OpenSubKey(@"Software\Classes\AppUserModelId\" + id);
                    if (k?.GetValue("IconUri") is string { Length: > 0 } v) return v;
                }
                return null;
            };
            string path = read(aumid);
            if (path == null) return null;
            if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) path = new Uri(path).LocalPath;
            path = Environment.ExpandEnvironmentVariables(path);
            // a file on this PC only: a network path could hang, or give the PC away
            if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\")) return null;
            var f = new FileInfo(path);
            return f.Exists && f.Length is > 0 and < 4_000_000 ? File.ReadAllBytes(path) : null;
        }
        catch (Exception ex) { Log.D("notify", $"registered icon for {aumid}: {ex.Message}"); return null; }
    }

    // The shell's icon handlers want a single-threaded apartment; give the
    // lookup one of its own for the moment it takes (once per app: cached).
    internal static byte[] StaIcon(string aumid)
    {
        byte[] png = null;
        var t = new Thread(() =>
        {
            try
            {
                var icon = Shell.Icon(@"shell:AppsFolder\" + aumid, 64);
                if (icon is { } i && i.w > 0) png = Png.Encode(i.px, i.w, i.h);
            }
            catch (Exception ex) { Log.D("notify", $"icon for {aumid}: {ex.Message}"); }
        }) { IsBackground = true, Name = "notify icon" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join(3000);
        return png;
    }

    internal void Apply(List<NotificationItem> items)
    {
        var ids = items.Select(i => i.Id).ToHashSet();
        // removals first, so a call that ended and the next one ringing, seen in
        // the same poll, hand over in that order; then arrivals oldest first
        foreach (var id in seen.Keys.Where(k => !ids.Contains(k)).ToList())
        {
            var gone = seen[id]; seen.Remove(id);
            if (primed) Removed?.Invoke(gone);
        }
        if (items.Where(i => !seen.ContainsKey(i.Id)).ToList() is { Count: > 0 } fresh) Listed?.Invoke(fresh);
        foreach (var it in items.OrderBy(i => i.At))
        {
            if (seen.ContainsKey(it.Id)) continue;
            seen[it.Id] = it;
            // the first poll only learns what is already in Action Center
            if (!primed) continue;
            if ((DateTime.Now - it.At).TotalMinutes > 2) continue;
            Recent.Insert(0, it); if (Recent.Count > 30) Recent.RemoveAt(Recent.Count - 1);
            // the app only: titles are people's names and messages, and logs get shared
            Log.I("notify", $"from {it.App}{(it.IsCall ? " (a call)" : "")}");
            Arrived?.Invoke(it);
        }
        primed = true;
    }
}
