using System.Text.Json.Nodes;

namespace Isola.App;

/// <summary>
/// The Microsoft Store version asks for a review once a month, at a random moment in the month: a notice
/// on the island that opens the Store's own rating form when clicked. Never in the first days after Isola is
/// first run, and never in the GitHub version (it isn't in the Store). Remembered in review.json in the data
/// folder, so a restart doesn't ask again.
///
/// Once a review is sent it never asks again. The form says whether one was sent; nothing in Windows tells an
/// app about reviews left some other way, so a click that had to fall back to Isola's Store page (the form
/// couldn't open) counts as done too, rather than asking someone who may well have reviewed there every month.
/// Closing the form without sending anything, or having no internet for it, leaves next month's ask in place.
/// </summary>
public sealed class ReviewAsk
{
    public const string StoreId = "9NW22R7PVDQT";
    /// <summary>Opens Isola's page in the Store with its review form.</summary>
    public const string StoreReview = "ms-windows-store://review/?ProductId=" + StoreId;
    /// <summary>How long the notice stays, whatever "Keep alerts on screen for" is set to.</summary>
    public const double ShowFor = 15;
    /// <summary>No asking this soon after Isola first ran.</summary>
    public static readonly TimeSpan NewFor = TimeSpan.FromDays(3);

    /// <summary>At least this long between two asks: a late moment in one month and an early one in the next were a day apart.</summary>
    public static readonly TimeSpan Apart = TimeSpan.FromDays(20);

    /// <summary>What came of a click on the notice.</summary>
    public enum Outcome { Reviewed, Declined, Offline, Unavailable }

    readonly string file;
    readonly Random rng;
    DateTime firstSeen, at, askedAt;
    string askedMonth = "", done = "";
    bool loaded;

    public ReviewAsk(string file, Random rng = null) { this.file = file; this.rng = rng ?? new Random(); }

    /// <summary>When this month's ask is due (local time); default before <see cref="Due"/> first runs.</summary>
    public DateTime At => at;

    /// <summary>Never asks again: "reviewed" (the form said so) or "opened" (the Store page, unconfirmed); empty while it still asks.</summary>
    public string Done { get { Load(); return done; } }

    static string Month(DateTime t) => t.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Whether it's time to ask (<paramref name="now"/> is local time). Picks this month's moment the first
    /// time it's asked in a month: anywhere from now (or the end of the first days) to the month's end. A
    /// moment missed while the PC was off is caught up when it's next on, in the same month.
    /// </summary>
    public bool Due(DateTime now)
    {
        Load();
        if (firstSeen == default || firstSeen > now) { firstSeen = now; Save(); }   // (later than now: the PC's clock was wrong then)
        if (done.Length > 0) return false;
        string month = Month(now);
        if (askedMonth == month) return false;
        if (at == default || Month(at) != month)
        {
            var from = now > firstSeen + NewFor ? now : firstSeen + NewFor;
            var last = askedAt != default ? askedAt : askedMonth.Length > 0 ? at : default;   // (an older file has only its moment)
            if (last != default && last <= now && last + Apart > from) from = last + Apart;
            var end = new DateTime(now.Year, now.Month, 1).AddMonths(1);
            // the first days run past the month's end: next month picks its own moment
            if (from >= end) return false;
            at = from + TimeSpan.FromSeconds(rng.NextDouble() * (end - from).TotalSeconds);
            Save();
        }
        return now >= at && now >= firstSeen + NewFor;
    }

    /// <summary>
    /// Asks when it's due and the moment is <see cref="Quiet"/>. Otherwise it waits for one (checked every minute).
    /// True when it asked.
    /// </summary>
    public bool Tick(Isola.Island.Island isl, DateTime now, Action open, bool there = true)
    {
        if (!Packaging.IsStore || !Quiet(isl, there)) return false;
        if (!Due(now)) return false;
        Asked(now);
        Log.I("review", "asking for a review in the Store");
        isl.Alert(Alerts.Review(open));
        return true;
    }

    /// <summary>
    /// A moment for the Store's notices, which come once and have nothing urgent to say: someone is
    /// <paramref name="there"/> (one shown to an empty chair was gone for the month), and the island is resting or
    /// tucked away with no game or video fullscreen and nothing held while you're focused.
    /// </summary>
    internal static bool Quiet(Isola.Island.Island isl, bool there) =>
        there && isl is { Focused: false, CanShowAlerts: true, AnyFullscreen: false, StripInGame: false } && isl.Mode is Isola.Island.Mode.Rest or Isola.Island.Mode.Hidden;

    /// <summary>Asked this month: not again until next month.</summary>
    public void Asked(DateTime now) { askedMonth = Month(now); askedAt = now; Save(); }

    /// <summary>
    /// The notice was clicked and the form closed with <paramref name="o"/>. A review sent: never again. The form
    /// unavailable: <paramref name="storePage"/> opens Isola's page instead, and that counts as done. No internet: the
    /// page too (it says so itself), but no review can have come of it. That, or declined: next month.
    /// </summary>
    public void Clicked(Outcome o, Action storePage)
    {
        Load();
        switch (o)
        {
            case Outcome.Reviewed: done = "reviewed"; Save(); Log.I("review", "a review was sent: not asking again"); break;
            case Outcome.Declined: Log.I("review", "the review form was closed without a review: asking again next month"); break;
            case Outcome.Offline: storePage?.Invoke(); Log.I("review", "no internet for the review form: asking again next month"); break;
            default: storePage?.Invoke(); done = "opened"; Save(); Log.I("review", "the review form couldn't open: opened the Store page instead, not asking again"); break;
        }
    }

    /// <summary>
    /// The Store's rating form, over <paramref name="owner"/> (a desktop app has to name its window). Needs the
    /// Store install's package identity; anything that goes wrong comes back as <see cref="Outcome.Unavailable"/>.
    /// </summary>
    public static async Task<Outcome> StoreForm(nint owner)
    {
        try
        {
            var ctx = Windows.Services.Store.StoreContext.GetDefault();
            WinRT.Interop.InitializeWithWindow.Initialize(ctx, owner);
            var r = await ctx.RequestRateAndReviewAppAsync();
            Log.I("review", $"the review form closed: {r.Status}{(r.WasUpdated && r.Status == Windows.Services.Store.StoreRateAndReviewStatus.Succeeded ? " (an earlier review updated)" : "")}");
            return r.Status switch
            {
                Windows.Services.Store.StoreRateAndReviewStatus.Succeeded => Outcome.Reviewed,
                Windows.Services.Store.StoreRateAndReviewStatus.CanceledByUser => Outcome.Declined,
                Windows.Services.Store.StoreRateAndReviewStatus.NetworkError => Outcome.Offline,
                _ => Outcome.Unavailable,
            };
        }
        catch (Exception ex) { Log.W("review", "couldn't open the review form: " + ex.Message); return Outcome.Unavailable; }
    }

    void Load()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            if (Isola.Shared.Vault.ReadText(file) is not { } text) return;
            var o = JsonNode.Parse(text);
            firstSeen = DateTime.TryParse((string)o?["firstSeen"], null, System.Globalization.DateTimeStyles.RoundtripKind, out var f) ? f : default;
            at = DateTime.TryParse((string)o?["at"], null, System.Globalization.DateTimeStyles.RoundtripKind, out var a) ? a : default;
            askedAt = DateTime.TryParse((string)o?["askedAt"], null, System.Globalization.DateTimeStyles.RoundtripKind, out var q) ? q : default;
            askedMonth = (string)o?["askedMonth"] ?? "";
            done = (string)o?["done"] ?? "";
        }
        catch (Exception ex) { Log.W("review", "couldn't read review.json: " + ex.Message); }
    }

    void Save()
    {
        try
        {
            var o = new JsonObject { ["firstSeen"] = firstSeen.ToString("o"), ["at"] = at.ToString("o"), ["askedMonth"] = askedMonth, ["askedAt"] = askedAt.ToString("o"), ["done"] = done };
            Isola.Shared.Vault.WriteText(file, o.ToJsonString());
        }
        catch (Exception ex) { Log.W("review", "couldn't save review.json: " + ex.Message); }
    }
}
