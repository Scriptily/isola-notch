using Isola.App;

namespace Isola.Services;

/// <summary>
/// The Microsoft Store version can't update itself (the Store does that, on its own schedule), so it asks the Store
/// whether an update for Isola is waiting there and says so once, with a click that opens Isola's Store page. It asks
/// the Store, not GitHub: a release is on GitHub days before the Store has certified it, and a notice pointing at a
/// Store page with nothing new on it would only confuse.
/// </summary>
public sealed class StoreUpdates
{
    /// <summary>Isola's page in the Store app, where its Update button is.</summary>
    public const string ProductPage = "ms-windows-store://pdp/?ProductId=" + ReviewAsk.StoreId;

    readonly Version current;
    readonly Func<Task<(bool found, Version version)>> source;
    Version announced;
    bool announcedUnknown;

    /// <param name="source">What the Store has for this package: whether there's an update, and its version when known (tests pass their own).</param>
    public StoreUpdates(Version current, Func<Task<(bool found, Version version)>> source = null)
    {
        this.current = current;
        this.source = source ?? FromStore;
    }

    /// <summary>An update is waiting in the Store (its version, or null when the Store didn't say which).</summary>
    public bool Available { get; private set; }
    public Version AvailableVersion { get; private set; }

    /// <summary>Asks the Store. True when there's an update not yet announced this run (the caller shows the notice). Never throws.</summary>
    public async Task<bool> CheckAsync()
    {
        try
        {
            var (found, v) = await Task.Run(source).ConfigureAwait(false);
            if (!found) { Available = Untold = false; AvailableVersion = null; Log.D("update", "the Store has no update for Isola"); return false; }
            // the Store said there's an update; its version is only trusted when it's newer than this one
            if (v != null && v <= current) v = null;
            Available = true; AvailableVersion = v;
            bool news = News(v);
            if (news) Untold = true;
            Log.I("update", $"the Store has an update for Isola ({(v != null ? "v" + Updater.Short(v) : "version not given")}, running v{Updater.Short(current)})");
            return news;
        }
        catch (Exception ex) { Log.D("update", "couldn't ask the Store about updates: " + ex.Message); return false; }
    }

    bool News(Version v)
    {
        if (v != null) { if (announced != null && v <= announced) return false; announced = v; return true; }
        if (announced != null || announcedUnknown) return false;
        announcedUnknown = true; return true;
    }

    /// <summary>Found, and its notice not shown yet.</summary>
    public bool Untold { get; private set; }

    /// <summary>
    /// Shows the notice, if there's one to show and it's a moment for it (<see cref="ReviewAsk.Quiet"/>). It was shown
    /// the second the Store answered: over a fullscreen game it was dropped, and never came again. True once shown.
    /// </summary>
    public bool Tell(Isola.Island.Island isl, bool there, Action open)
    {
        if (!Untold || !ReviewAsk.Quiet(isl, there)) return false;
        Untold = false;
        isl.Alert(Alerts.StoreUpdate(AvailableVersion is { } v ? Updater.Short(v) : null, open));
        return true;
    }

    /// <summary>What the Store has for this package. Needs the package identity: off the Store install it throws (caught above).</summary>
    static async Task<(bool, Version)> FromStore()
    {
        var ctx = Windows.Services.Store.StoreContext.GetDefault();
        var updates = await ctx.GetAppAndOptionalStorePackageUpdatesAsync();
        string me = Windows.ApplicationModel.Package.Current.Id.FamilyName;
        bool found = false; Version best = null;
        foreach (var u in updates)
        {
            var id = u.Package?.Id;
            if (id == null || !string.Equals(id.FamilyName, me, StringComparison.OrdinalIgnoreCase)) continue;
            found = true;
            var pv = id.Version;
            var v = new Version(pv.Major, pv.Minor, pv.Build);
            if (best == null || v > best) best = v;
        }
        return (found, best);
    }
}
