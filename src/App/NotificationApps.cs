using Isola.Services;

namespace Isola.App;

/// <summary>
/// An app that has sent a notification, and what's done with its next ones (Settings -> Notifications -> Apps).
/// </summary>
public sealed class NotificationApp
{
    /// <summary>Which app it is: its app id, "phone:" and its bundle id for one relayed by Phone Link, or <see cref="NotificationApps.Texts"/>.</summary>
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>It's on the phone, and comes through Phone Link.</summary>
    public bool Phone { get; set; }
    /// <summary>Its notifications come on the island; off, Windows shows them.</summary>
    public bool Show { get; set; } = true;
    /// <summary>They're read out, while Announce notifications is on.</summary>
    public bool Announce { get; set; } = true;
    /// <summary>The day its last one came: the list starts with the ones that notify now.</summary>
    public DateTime Last { get; set; }
}

/// <summary>
/// The list of apps grows by itself, one with each app's first notification, as Windows' own does. It took the place
/// of a box to type names in, where nobody knew what name an app goes by, a phone's app couldn't be told from the
/// PC's one of the same name, and part of a name was enough ("Mail" also turned "Gmail" off).
/// </summary>
internal static class NotificationApps
{
    /// <summary>The phone's text messages: Phone Link's own notifications, with no phone app behind them.</summary>
    public const string Texts = "phone-texts";
    const string OnPhone = "phone:";
    /// <summary>More than anyone has: a program that makes up a new id for every notification doesn't fill the settings.</summary>
    internal const int Most = 400;

    /// <summary>A text through Phone Link, not an app's notification: a relayed app has its bundle, and Phone Link's word about itself is one line.</summary>
    public static bool IsText(NotificationItem n) => PhoneLink.Is(n.AppId) && n.Bundle == null && n.Lines.Count >= 2;

    /// <summary>Which app a notification is from, or null when Windows doesn't say.</summary>
    public static (string key, string name, bool phone)? Of(NotificationItem n) =>
        n.Bundle != null ? (OnPhone + n.Bundle, n.App, true)
        : IsText(n) ? (Texts, "Messages", true)
        : !string.IsNullOrEmpty(n.AppId) ? (n.AppId, n.App.Length > 0 ? n.App : n.AppId, false)
        : n.App.Length > 0 ? ("name:" + n.App, n.App, false) : null;

    /// <summary>Its row in the list: by id, or an app that goes by the same name in the same place (a browser's second profile has an id of its own).</summary>
    public static NotificationApp Find(Config c, NotificationItem n) => Of(n) is not { } a ? null
        : c.NotificationApps.Find(x => x.Key.Equals(a.key, StringComparison.OrdinalIgnoreCase))
          ?? c.NotificationApps.Find(x => x.Phone == a.phone && x.Name.Equals(a.name, StringComparison.OrdinalIgnoreCase));

    /// <summary>One of the names typed before there was a list, matched as it was then: part of a name was enough, and "Phone Link" was every app on the phone.</summary>
    internal static bool Named(Config c, NotificationItem n) => c.NotificationMutedApps.Any(m => !string.IsNullOrWhiteSpace(m) &&
        (n.App.Contains(m, StringComparison.OrdinalIgnoreCase) || n.Via.Contains(m, StringComparison.OrdinalIgnoreCase)));

    public static bool Shows(Config c, NotificationItem n) => Find(c, n)?.Show ?? (c.NewAppsShow && !Named(c, n));
    public static bool Announces(Config c, NotificationItem n) => Find(c, n)?.Announce ?? c.NewAppsAnnounce;

    /// <summary>Adds the apps these are from. True when there's something to save: a new app, a new name, or an app's first one today.</summary>
    public static bool Learn(Config c, IEnumerable<NotificationItem> items)
    {
        bool changed = false;
        // (a call has its own switch: "Phone calls")
        foreach (var n in items.Where(n => !n.IsCall))
        {
            if (Of(n) is not { } a) continue;
            var day = n.At.Date;
            if (Find(c, n) is { } had)
            {
                if (had.Last < day) { had.Last = day; changed = true; }
                if (had.Key.Equals(a.key, StringComparison.OrdinalIgnoreCase) && had.Name != a.name) { had.Name = a.name; changed = true; }
                continue;
            }
            if (c.NotificationApps.Count >= Most) continue;
            c.NotificationApps.Add(new NotificationApp { Key = a.key, Name = a.name, Phone = a.phone, Last = day, Show = c.NewAppsShow && !Named(c, n), Announce = c.NewAppsAnnounce });
            changed = true;
        }
        return changed;
    }

    /// <summary>The names typed before the list that stand for no app in it yet: they still count, so they're shown, to be turned back on.</summary>
    public static List<string> TypedOnly(Config c) => c.NotificationMutedApps.Where(m => !string.IsNullOrWhiteSpace(m) && !c.NotificationApps.Any(a => a.Name.Equals(m, StringComparison.OrdinalIgnoreCase))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Turned on or off in the list. On, a name typed for it goes too, or its twin on the phone would start turned off.</summary>
    public static void SetShow(Config c, NotificationApp a, bool on)
    {
        a.Show = on;
        if (on) c.NotificationMutedApps.RemoveAll(m => m.Equals(a.Name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Windows' own popups stay on for this settings key of Windows': it belongs to an app that's off on the island.</summary>
    public static bool LeftToWindows(Config c, string key) => c.NotificationApps.Any(a => !a.Show && IsKey(a, key));

    /// <summary>
    /// Windows keeps a phone app's settings apart from Phone Link's own and the others' ("…!YourPhoneNotifications_" and
    /// its bundle id), so one turned off gets its popups back without the rest coming twice.
    /// </summary>
    internal static bool IsKey(NotificationApp a, string key) =>
        a.Key == Texts ? key.StartsWith(PhoneLink.Package + "!YourPhoneMessages", StringComparison.OrdinalIgnoreCase)
        : a.Key.StartsWith(OnPhone, StringComparison.Ordinal) ? key.Equals(PhoneLink.Package + "!YourPhoneNotifications_" + a.Key[OnPhone.Length..], StringComparison.OrdinalIgnoreCase)
        : a.Key.Equals(key, StringComparison.OrdinalIgnoreCase);

    /// <summary>The list as Settings shows it: the ones that notified last first, then by name; narrowed to what's typed.</summary>
    public static List<NotificationApp> Sorted(Config c, string query = "")
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return c.NotificationApps.Where(a => words.All(w => a.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase) || a.Phone && "Phone Link".Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(a => a.Last).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Phone).ToList();
    }

    /// <summary>An app's icon as an image, or null: a phone app's from Phone Link's own copies, any other from where the Start menu takes it. Off the UI thread: it reads files and asks the shell.</summary>
    public static byte[] Icon(NotificationApp a) =>
        a.Key == Texts || a.Key.StartsWith("name:", StringComparison.Ordinal) ? null
        : a.Key.StartsWith(OnPhone, StringComparison.Ordinal) ? PhoneLink.Icon(a.Key[OnPhone.Length..])
        : NotificationFeed.StaIcon(a.Key) ?? NotificationFeed.RegisteredIcon(a.Key);
}
