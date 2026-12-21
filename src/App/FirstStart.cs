using Isola.Island;
using Microsoft.Win32;

namespace Isola.App;

/// <summary>What Windows' own region settings say: the clock and the temperature a first start begins with.</summary>
public static class Region
{
    const string Key = @"Control Panel\International";
    /// <summary>A value under that key (tests answer for their own PC).</summary>
    internal static Func<string, string, string> Read = (sub, name) =>
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(sub == null ? Key : Key + "\\" + sub); return k?.GetValue(name) as string; }
        catch { return null; }
    };

    /// <summary>Windows writes the time with 24 hours (its short time has an H, not an h). Read from the settings themselves: Isola runs without .NET's own table of cultures.</summary>
    public static bool Uses24Hour()
    {
        var f = Read(null, "sShortTime") ?? "";
        // words inside quotes aren't part of the pattern ("H 'h' mm")
        bool quoted = false;
        foreach (char ch in f) { if (ch == '\'') quoted = !quoted; else if (!quoted && ch == 'H') return true; else if (!quoted && ch == 'h') return false; }
        return false;
    }

    /// <summary>Windows writes the day before the month (its long date, or else its short one, has a d before the M;
    /// dddd and ddd are the weekday, not the day).</summary>
    public static bool DayFirst()
    {
        foreach (var f in new[] { Read(null, "sLongDate"), Read(null, "sShortDate") })
        {
            if (string.IsNullOrEmpty(f)) continue;
            bool quoted = false;
            for (int i = 0; i < f.Length; i++)
            {
                char ch = f[i];
                if (ch == '\'') { quoted = !quoted; continue; }
                if (quoted) continue;
                if (ch == 'M') return false;
                if (ch == 'd')
                {
                    int run = 1; while (i + run < f.Length && f[i + run] == 'd') run++;
                    if (run <= 2) return true;
                    i += run - 1;
                }
            }
        }
        return false;
    }

    static readonly HashSet<string> fahrenheit = new(StringComparer.OrdinalIgnoreCase) { "US", "PR", "GU", "VI", "AS", "MP", "UM", "BS", "BZ", "KY", "PW", "FM", "MH", "LR" };
    /// <summary>The country Windows is set to measures the weather in Fahrenheit.</summary>
    public static bool UsesFahrenheit() => fahrenheit.Contains(Read("Geo", "Name") ?? "");
}

/// <summary>
/// The two things a first start says once, then never again: that notifications now show on the island (with one press
/// to have Windows' popups back), and, from the second day, that it can show the weather, which needs a city. Nothing
/// has to be answered or set up; both wait for a quiet moment.
/// </summary>
public static class Introductions
{
    public const string Notifications = "notifications", Weather = "weather";

    /// <summary>Says the next one that's due. True when one was shown (the settings changed and want saving).</summary>
    public static bool Tick(Island.Island isl, Config c, DateTime now, bool notificationsOn, bool weatherSetUp, Action windowsPopups, Action setCity)
    {
        if (c.Introduce.Count == 0 || isl == null) return false;
        if (isl.Mode is not (Mode.Rest or Mode.Hidden) || isl.Focused || !isl.CanShowAlerts || isl.StripInGame) return false;
        if (c.Introduce.Contains(Notifications))
        {
            if (!c.Notifications || !c.HideWindowsBanners) { c.Introduce.Remove(Notifications); return true; }   // chosen otherwise already
            if (!notificationsOn) return false;   // Windows is still asking, or said no: nothing to say yet
            c.Introduce.Remove(Notifications);
            isl.Alert(Alerts.NotificationsHere(windowsPopups));
            return true;
        }
        if (c.Introduce.Contains(Weather) && c.FirstRun is { } first && now.Date > first.Date)
        {
            c.Introduce.Remove(Weather);
            if (c.Weather && !weatherSetUp) isl.Alert(Alerts.WeatherOffer(setCity));
            return true;
        }
        return false;
    }
}
