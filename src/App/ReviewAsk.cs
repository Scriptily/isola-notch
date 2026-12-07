using System.Text.Json.Nodes;

namespace Isola.App;

/// <summary>
/// The Microsoft Store version asks for a review once a month, at a random moment in the month: a notice
/// on the island that opens Isola's Store page when clicked. Never in the first days after Isola is first
/// run, and never in the GitHub version (it isn't in the Store). Remembered in review.json in the data
/// folder, so a restart doesn't ask again.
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

    readonly string file;
    readonly Random rng;
    DateTime firstSeen, at;
    string askedMonth = "";
    bool loaded;

    public ReviewAsk(string file, Random rng = null) { this.file = file; this.rng = rng ?? new Random(); }

    /// <summary>When this month's ask is due (local time); default before <see cref="Due"/> first runs.</summary>
    public DateTime At => at;

    static string Month(DateTime t) => t.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Whether it's time to ask (<paramref name="now"/> is local time). Picks this month's moment the first
    /// time it's asked in a month: anywhere from now (or the end of the first days) to the month's end. A
    /// moment missed while the PC was off is caught up when it's next on, in the same month.
    /// </summary>
    public bool Due(DateTime now)
    {
        Load();
        if (firstSeen == default) { firstSeen = now; Save(); }
        string month = Month(now);
        if (askedMonth == month) return false;
        if (at == default || Month(at) != month)
        {
            var from = now > firstSeen + NewFor ? now : firstSeen + NewFor;
            var end = new DateTime(now.Year, now.Month, 1).AddMonths(1);
            // the first days run past the month's end: next month picks its own moment
            if (from >= end) return false;
            at = from + TimeSpan.FromSeconds(rng.NextDouble() * (end - from).TotalSeconds);
            Save();
        }
        return now >= at && now >= firstSeen + NewFor;
    }

    /// <summary>
    /// Asks when it's due and the moment is quiet: the island resting or tucked away, not showing something
    /// else, not holding notices while you're focused, not turned off. Otherwise it waits for one (checked
    /// every minute). True when it asked.
    /// </summary>
    public bool Tick(Isola.Island.Island isl, DateTime now, Action open)
    {
        if (!Packaging.IsStore || isl == null) return false;
        if (isl.Mode is not (Isola.Island.Mode.Rest or Isola.Island.Mode.Hidden) || isl.Focused || !isl.CanShowAlerts) return false;
        if (!Due(now)) return false;
        Asked(now);
        Log.I("review", "asking for a review in the Store");
        isl.Alert(Alerts.Review(open));
        return true;
    }

    /// <summary>Asked this month: not again until next month.</summary>
    public void Asked(DateTime now) { askedMonth = Month(now); Save(); }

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
            askedMonth = (string)o?["askedMonth"] ?? "";
        }
        catch (Exception ex) { Log.W("review", "couldn't read review.json: " + ex.Message); }
    }

    void Save()
    {
        try
        {
            var o = new JsonObject { ["firstSeen"] = firstSeen.ToString("o"), ["at"] = at.ToString("o"), ["askedMonth"] = askedMonth };
            Isola.Shared.Vault.WriteText(file, o.ToJsonString());
        }
        catch (Exception ex) { Log.W("review", "couldn't save review.json: " + ex.Message); }
    }
}
