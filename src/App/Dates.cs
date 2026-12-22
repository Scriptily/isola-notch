using System.Globalization;

namespace Isola.App;

/// <summary>
/// Dates in Isola's English, in the order the region puts them: "Monday, December 21" in the US, "Monday 21 December"
/// in the UK and most of the world. Every date was written the American way, whatever Windows was set to.
/// </summary>
public static class Dates
{
    static bool? dayFirst;
    /// <summary>The region writes the day before the month (read once from Windows; tests set it).</summary>
    public static bool DayFirst { get => dayFirst ??= Region.DayFirst(); set { dayFirst = value; Dates.set = true; } }

    /// <summary>Read it again next time (the region was changed in Windows).</summary>
    internal static void Forget() { if (!set) dayFirst = null; }
    static bool set;

    static readonly CultureInfo En = CultureInfo.InvariantCulture;

    /// <summary>"Dec 21" / "21 Dec", "December 21, 2026" / "21 December 2026".</summary>
    public static string MonthDay(DateTime d, bool shortMonth = true, bool year = false)
    {
        string m = d.ToString(shortMonth ? "MMM" : "MMMM", En), day = d.Day.ToString(En);
        return DayFirst ? $"{day} {m}" + (year ? $" {d.Year}" : "") : $"{m} {day}" + (year ? $", {d.Year}" : "");
    }

    /// <summary>"Mon, Dec 21" / "Mon 21 Dec", "Monday, December 21, 2026" / "Monday 21 December 2026".</summary>
    public static string WithWeekday(DateTime d, bool shortDay = true, bool shortMonth = true, bool year = false)
    {
        string w = d.ToString(shortDay ? "ddd" : "dddd", En);
        return (DayFirst ? w + " " : w + ", ") + MonthDay(d, shortMonth, year);
    }
}
