using System.Globalization;
using System.Text.RegularExpressions;
using Isola.App;

namespace Isola.Services;

/// <summary>A reminder read from what was typed: what to do, when, and how it repeats ("", daily, weekdays, weekly).</summary>
public sealed record ReminderAsk(string What, DateTime Due, string Repeat);

/// <summary>
/// Reminders: notes with a time. "remind me to call Sam at 5", "stretch in 20 min", "water the plants every day at
/// 8am", "standup every weekday at 9:30", "pay rent on friday". Read the way people say them, and turned into a
/// time on the wall clock.
/// </summary>
public static class Reminders
{
    public static readonly TimeSpan Snooze = TimeSpan.FromMinutes(10);
    static readonly string[] Days = { "sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday" };
    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    static readonly Regex Prefix = new(@"^\s*(?:remind\s+me\s+(?:to\s+)?|remind\s+(?:to\s+)?|reminder:?\s+)", O);
    static readonly Regex In = new(@"\bin\s+((?:\d+(?:\.\d+)?\s*(?:hours?|hrs?|h|minutes?|mins?|m|seconds?|secs?|s)\b\s*(?:and\s+)?)+)", O);
    static readonly Regex Repeat = new(@"\b(?:every\s+(day|morning|evening|night|weekday|week|monday|tuesday|wednesday|thursday|friday|saturday|sunday|mon|tue|tues|wed|thu|thur|thurs|fri|sat|sun)|(daily|weekdays|weekly))\b", O);
    static readonly Regex Day = new(@"\b(?:(?:on|this|next|on\s+next|on\s+this)\s+)?(today|tonight|tomorrow|tmrw|tmr|monday|tuesday|wednesday|thursday|friday|saturday|sunday|mon|tue|tues|wed|thu|thur|thurs|fri|sat|sun)\b", O);
    // a time needs "at", am/pm or a colon, so "buy 2 eggs" keeps its 2
    static readonly Regex Time = new(@"\b(?:at\s+(\d{1,2})(?:[:.](\d{2}))?\s*(a\.?m\.?|p\.?m\.?)?|(\d{1,2})(?::(\d{2}))?\s*(a\.?m\.?|p\.?m\.?)|(\d{1,2}):(\d{2}))(?![\w:])|\b(?:at\s+)?(noon|midnight)\b", O);
    // dates: "dec 20", "December 20th, 2027", "20 dec", "the 20th of December", "on 12/20" (or 20/12 where days come
    // first), "2026-12-20", "the 20th"; and "in 3 days", "in 2 weeks", "next week", "next month"
    const string Mon = @"(jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)\.?";
    static readonly Regex DateMonthFirst = new(@"\b(?:on\s+)?(?:the\s+)?" + Mon + @"\s+(\d{1,2})(?:st|nd|rd|th)?(?:,?\s+(\d{4}))?\b", O);
    static readonly Regex DateDayFirst = new(@"\b(?:on\s+)?(?:the\s+)?(\d{1,2})(?:st|nd|rd|th)?\s+(?:of\s+)?" + Mon + @"(?:,?\s+(\d{4}))?\b", O);
    static readonly Regex DateIso = new(@"\b(?:on\s+)?(\d{4})-(\d{1,2})-(\d{1,2})\b", O);
    // numbers alone: with "on" in front, a year, or a part over 12 that can't be a month ("1/2 cup" stays a note)
    static readonly Regex DateNumeric = new(@"(?<!\bat\s+)\b(on\s+)?(\d{1,2})[/.](\d{1,2})(?:[/.](\d{2}|\d{4}))?(?![\w/.])", O);
    static readonly Regex DateOrdinal = new(@"\b(?:on\s+)?the\s+(\d{1,2})(?:st|nd|rd|th)\b", O);
    static readonly Regex InDays = new(@"\bin\s+(\d{1,3}|a|an|one|two|three|four|five|six|seven|eight|nine|ten)\s+(days?|weeks?|months?)\b", O);
    static readonly Regex NextPeriod = new(@"\bnext\s+(week|month|year)\b", O);

    /// <summary>Whether a date in numbers is read day first (20/12) or month first (12/20): as Windows writes dates.</summary>
    public static bool DayFirst { get => Dates.DayFirst; set => Dates.DayFirst = value; }
    static int? MonthOf(string w)
    {
        w = w.ToLowerInvariant().TrimEnd('.');
        string[] names = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };
        for (int k = 0; k < 12; k++) if (w.StartsWith(names[k], StringComparison.Ordinal)) return k + 1;
        return null;
    }
    static int Count(string w) => w.ToLowerInvariant() switch
    {
        "a" or "an" or "one" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6, "seven" => 7,
        "eight" => 8, "nine" => 9, "ten" => 10, _ => int.Parse(w, CultureInfo.InvariantCulture),
    };

    /// <summary>
    /// A date said in the text, and the text without it: the year if given, else -1 (the next such date).
    /// Null if there's none, or it isn't a real date (Feb 30).
    /// </summary>
    static (int y, int m, int d, bool dayOnly, Match match)? FindDate(string s)
    {
        Match mt;
        if ((mt = DateIso.Match(s)).Success) return Real(int.Parse(mt.Groups[1].Value), int.Parse(mt.Groups[2].Value), int.Parse(mt.Groups[3].Value), false, mt);
        if ((mt = DateMonthFirst.Match(s)).Success && MonthOf(mt.Groups[1].Value) is int m1)
            return Real(mt.Groups[3].Success ? int.Parse(mt.Groups[3].Value) : -1, m1, int.Parse(mt.Groups[2].Value), false, mt);
        if ((mt = DateDayFirst.Match(s)).Success && MonthOf(mt.Groups[2].Value) is int m2)
            return Real(mt.Groups[3].Success ? int.Parse(mt.Groups[3].Value) : -1, m2, int.Parse(mt.Groups[1].Value), false, mt);
        foreach (Match n in DateNumeric.Matches(s))
        {
            int a = int.Parse(n.Groups[2].Value), b = int.Parse(n.Groups[3].Value);
            bool year = n.Groups[4].Success, on = n.Groups[1].Success;
            // which is the month: Windows' order, unless only the other order makes a date (12/20 where days come first)
            int mo = DayFirst ? b : a, dd = DayFirst ? a : b;
            if (mo > 12 && dd <= 12) (mo, dd) = (dd, mo);
            if (!on && !year && Math.Max(a, b) <= 12) continue;   // "1/2 cup": could be anything
            if (!on && !year && n.Value.Contains('.')) continue;   // "version 3.14", "at 5.30": a dot alone isn't a date
            int y = year ? int.Parse(n.Groups[4].Value) : -1;
            if (y is >= 0 and < 100) y += 2000;
            if (Real(y, mo, dd, false, n) is { } r) return r;
        }
        if ((mt = DateOrdinal.Match(s)).Success) return Real(-1, 0, int.Parse(mt.Groups[1].Value), true, mt);
        return null;
    }
    static (int, int, int, bool, Match)? Real(int y, int m, int d, bool dayOnly, Match mt)
    {
        if (d < 1 || d > 31 || !dayOnly && (m < 1 || m > 12)) return null;
        if (!dayOnly && d > DateTime.DaysInMonth(y > 0 ? y : 2024, m)) return null;   // 2024: Feb 29 is a date some years
        return (y, m, d, dayOnly, mt);
    }

    /// <summary>Is this asking for a reminder (it starts with "remind")?</summary>
    public static bool Asks(string text) => Prefix.IsMatch(text ?? "");

    /// <summary>
    /// Does this sound like a reminder without being asked: a time in it ("call Sam at 5", "stretch in 20 min",
    /// "standup every weekday at 9:30") or a day said as when ("call Sarah on saturday", "pay rent next friday",
    /// "dentist tomorrow")? A weekday that only names something ("Monday meeting notes") stays a note, and a bare
    /// number isn't a time ("buy 2 eggs"). The Reminders tab shows what it read before it's added, to be undone with
    /// a click.
    /// </summary>
    public static bool Sounds(string text)
    {
        text ??= "";
        return Asks(text) || Time.IsMatch(text) || Repeat.IsMatch(text) || DaySaid.IsMatch(text) || FindDate(text) != null
            || InDays.IsMatch(text) || NextPeriod.IsMatch(text)
            || In.Match(text) is { Success: true } m && CountdownTimer.Parse(m.Groups[1].Value) is double;
    }
    /// <summary>Does it say a time of day or a wait ("at 5", "17:30", "in 20 min")? Surer than a day alone.</summary>
    public static bool Timed(string text) => Time.IsMatch(text ?? "") || In.Match(text ?? "") is { Success: true } m && CountdownTimer.Parse(m.Groups[1].Value) is double;
    static readonly Regex DaySaid = new(@"\b(?:today|tonight|tomorrow|tmrw|tmr)\b|\b(?:on|this|next)\s+(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday|mon|tue|tues|wed|thu|thur|thurs|fri|sat|sun)\b", O);

    /// <summary>
    /// Reads a reminder. Null if there's no time in it or nothing left to be reminded of. Without "remind" in front
    /// it still reads one (the launcher's "remind" command passes what follows).
    /// </summary>
    public static ReminderAsk Parse(string text, DateTime now)
    {
        string s = Prefix.Replace(text ?? "", "", 1);
        DateTime? due = null; string repeat = ""; int? hour = null, minute = null; bool? pm = null; string day = null; bool timeSaid = false;

        string Cut(Match m) { var r = s.Remove(m.Index, m.Length); return r; }

        var mi = In.Match(s);
        if (mi.Success && CountdownTimer.Parse(mi.Groups[1].Value) is double secs) { due = now.AddSeconds(secs); s = Cut(mi); }

        var mr = Repeat.Match(s);
        if (mr.Success)
        {
            string w = (mr.Groups[1].Success ? mr.Groups[1].Value : mr.Groups[2].Value).ToLowerInvariant();
            repeat = w switch { "day" or "daily" or "morning" or "evening" or "night" => "daily", "weekday" or "weekdays" => "weekdays", _ => "weekly" };
            if (w is "morning") hour = 9; else if (w is "evening") hour = 18; else if (w is "night") hour = 21;
            if (DayIndex(w) is int) day = w;
            s = Cut(mr);
        }
        // a date: "dec 20", "12/20", "the 20th"; or "in 3 days", "next week"
        DateTime? dated = null; bool yearSaid = false, dayOnly = false;
        if (FindDate(s) is { } fd)
        {
            int y = fd.y > 0 ? fd.y : now.Year;
            yearSaid = fd.y > 0; dayOnly = fd.dayOnly;
            if (fd.dayOnly)
            {
                // the 20th: this month's, or next month's once it's gone (or this month hasn't one: the 31st)
                var first = new DateTime(now.Year, now.Month, 1);
                for (int k = 0; k < 13 && dated == null; k++)
                {
                    var mo = first.AddMonths(k);
                    if (fd.d <= DateTime.DaysInMonth(mo.Year, mo.Month) && mo.AddDays(fd.d - 1) >= now.Date) dated = mo.AddDays(fd.d - 1);
                }
            }
            else
            {
                // February 29 without a year: the next year that has one
                while (fd.y <= 0 && fd.d > DateTime.DaysInMonth(y, fd.m)) y++;
                if (fd.d <= DateTime.DaysInMonth(y, fd.m)) dated = new DateTime(y, fd.m, fd.d);
            }
            s = Cut(fd.match);
        }
        else if (InDays.Match(s) is { Success: true } mdays)
        {
            int k = Count(mdays.Groups[1].Value);
            string u = mdays.Groups[2].Value.ToLowerInvariant();
            dated = u.StartsWith("day") ? now.Date.AddDays(k) : u.StartsWith("week") ? now.Date.AddDays(7 * k) : now.Date.AddMonths(k);
            s = Cut(mdays);
        }
        else if (NextPeriod.Match(s) is { Success: true } mnext)
        {
            // next week: its Monday; next month: its 1st; next year: January 1st
            string u = mnext.Groups[1].Value.ToLowerInvariant();
            dated = u == "week" ? now.Date.AddDays(((int)DayOfWeek.Monday - (int)now.DayOfWeek + 7) % 7 is 0 ? 7 : ((int)DayOfWeek.Monday - (int)now.DayOfWeek + 7) % 7)
                : u == "month" ? new DateTime(now.Year, now.Month, 1).AddMonths(1) : new DateTime(now.Year + 1, 1, 1);
            s = Cut(mnext);
        }
        var mt = Time.Match(s);
        if (mt.Success)
        {
            var g = mt.Groups;
            if (g[9].Success) { hour = g[9].Value.ToLowerInvariant() == "noon" ? 12 : 0; minute = 0; pm = null; }
            else
            {
                int hi = g[1].Success ? 1 : g[4].Success ? 4 : 7;
                hour = int.Parse(g[hi].Value, CultureInfo.InvariantCulture);
                minute = g[hi + 1].Success ? int.Parse(g[hi + 1].Value, CultureInfo.InvariantCulture) : 0;
                if (hi != 7 && g[hi + 2].Success) pm = g[hi + 2].Value.StartsWith("p", StringComparison.OrdinalIgnoreCase);
            }
            if (hour > 23 || minute > 59 || (pm != null && (hour < 1 || hour > 12))) return null;
            timeSaid = true;
            if (pm == true && hour < 12) hour += 12; else if (pm == false && hour == 12) hour = 0;
            s = Cut(mt);
        }
        if (day == null && dated == null)
        {
            var md = Day.Match(s);
            if (md.Success) { day = md.Groups[1].Value.ToLowerInvariant(); s = Cut(md); }
        }
        string what = Regex.Replace(s, @"\s+", " ").Trim().Trim(',', '.', '-', ':').Trim();
        what = Regex.Replace(what, @"^(?:to|that)\s+", "", O).Trim();
        if (what.Length == 0) return null;
        if (due != null) return new ReminderAsk(what, due.Value, repeat);
        if (dated is DateTime dd0)
        {
            // on a date: at the time said (an hour from 1 to 6 without am or pm is the afternoon), or 9 in the morning
            int hh = hour ?? 9;
            if (timeSaid && pm == null && hour is >= 1 and <= 6) hh += 12;
            var on = dd0.AddHours(hh).AddMinutes(minute ?? 0);
            if (on <= now)
            {
                if (yearSaid) return null;   // a day that's gone: nothing to remind of
                if (dayOnly) on = on.AddMonths(1);
                else if (dd0.Date < now.Date) { var next = dd0.AddYears(1); on = next.AddHours(hh).AddMinutes(minute ?? 0); }
            }
            if (repeat != "") repeat = "";   // "every" with a date: the date wins
            return new ReminderAsk(what, on, repeat);
        }
        if (hour == null && day == null && repeat == "") return null;

        // a day: today, tonight (8 pm unless said), tomorrow, or the next such weekday
        DateTime date = now.Date;
        if (day is "tomorrow" or "tmrw" or "tmr") date = date.AddDays(1);
        else if (day == "tonight") hour ??= 20;
        else if (day != null && day != "today" && DayIndex(day) is int wd)
        {
            int ahead = (wd - (int)now.DayOfWeek + 7) % 7;
            date = date.AddDays(ahead);
        }
        int h = hour ?? 9, mm = minute ?? 0;
        var at = date.AddHours(h).AddMinutes(mm);
        // an hour said without am or pm: today, the next of the two ("at 8" said at 3 pm is 8 pm); otherwise 1 to 6
        // are afternoons ("tomorrow at 5", "every day at 5") and 7 to 11 mornings
        if (timeSaid && pm == null && hour is >= 1 and <= 11)
        {
            if (repeat == "" && day is null or "today" && at <= now && at.AddHours(12) > now) at = at.AddHours(12);
            else if (hour <= 6 && !(repeat == "" && day is null or "today" && at > now)) at = at.AddHours(12);
        }
        if (at <= now)
        {
            if (day is null or "today" or "tonight") at = repeat == "" ? at.AddDays(1) : at;
            else if (DayIndex(day) is int) at = at.AddDays(7);
        }
        if (repeat == "weekdays") while (at.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || at <= now) at = at.AddDays(1);
        else if (repeat != "") while (at <= now) at = at.AddDays(repeat == "weekly" ? 7 : 1);
        return new ReminderAsk(what, at, repeat);
    }

    static int? DayIndex(string w)
    {
        if (w == null) return null;
        for (int i = 0; i < 7; i++) if (Days[i].StartsWith(w.Length >= 3 ? w[..3] : w, StringComparison.Ordinal) && w.Length >= 3) return i;
        return null;
    }

    /// <summary>The next time a repeating reminder is due after <paramref name="now"/>.</summary>
    public static DateTime Next(DateTime due, string repeat, DateTime now)
    {
        var at = due;
        do
        {
            at = repeat switch { "weekly" => at.AddDays(7), _ => at.AddDays(1) };
            if (repeat == "weekdays") while (at.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) at = at.AddDays(1);
        } while (at <= now);
        return at;
    }

    /// <summary>When it's due, as short as reads well: "5:00 PM", "Tomorrow 9:00 AM", "Yesterday 9:00 AM", "Fri 9:00 AM", "Jan 5 9:00 AM", "Daily 8:00 AM".</summary>
    public static string When(DateTime due, string repeat, DateTime now, bool h24)
    {
        var inv = CultureInfo.InvariantCulture;
        string t = due.ToString(h24 ? "HH:mm" : "h:mm tt", inv);
        if (repeat == "daily") return "Daily " + t;
        if (repeat == "weekdays") return "Weekdays " + t;
        if (repeat == "weekly") return due.ToString("ddd", inv) + "s " + t;
        if (due.Date == now.Date) return t;
        if (due.Date == now.Date.AddDays(1)) return "Tomorrow " + t;
        if (due.Date == now.Date.AddDays(-1)) return "Yesterday " + t;
        if (due.Date < now.Date.AddDays(7) && due.Date > now.Date) return due.ToString("ddd", inv) + " " + t;
        return Dates.MonthDay(due, year: due.Year != now.Year) + " " + t;
    }
}

/// <summary>
/// Calls reminders when they're due: one timer to the next, checked again at least every minute (a sleeping PC
/// stops the clock timers run on, not the wall clock), so one that came due while the PC slept or Isola wasn't
/// running is called as soon as it can be. Each is called once per time it's due.
/// </summary>
public sealed class ReminderClock
{
    readonly NotesStore notes;
    public Func<DateTime> Wall = () => DateTime.Now;
    /// <summary>A reminder is due (on the UI thread).</summary>
    public event Action<Note> Due;
    readonly HashSet<string> called = new();
    long timer;

    public ReminderClock(NotesStore n) { notes = n; }

    public void Start() { notes.Changed += Arm; Arm(); }

    static string Key(Note n) => n.Created.Ticks + ":" + n.Due?.Ticks;

    /// <summary>The reminders waiting, soonest first.</summary>
    public IEnumerable<Note> Waiting => notes.Items.Where(n => !n.Done && n.Due != null).OrderBy(n => n.Due);

    void Arm()
    {
        Ui.Cancel(ref timer);
        DateTime? next = Waiting.Select(NextCall).Where(t => t != null).Min();
        if (next == null) return;
        double secs = (next.Value - Wall()).TotalSeconds;
        timer = Ui.After(Math.Clamp(secs, 0, 60), Check);
    }

    bool Told(Note n) => called.Contains(Key(n)) || n.Seen == n.Due;
    /// <summary>When it's to be called: when it's due, or once told, a repeating one's next time.</summary>
    DateTime? NextCall(Note n) => !Told(n) ? n.Due : n.Repeat != "" ? Reminders.Next(n.Due.Value, n.Repeat, n.Due.Value) : null;

    /// <summary>Its notice was clicked away: it stays on the list, but isn't called again for this time.</summary>
    public void Seen(Note n) => notes.MarkSeen(n);

    /// <summary>Calls what's due now and sets the timer for the next.</summary>
    public void Check()
    {
        var now = Wall();
        foreach (var n in Waiting.Where(n => NextCall(n) <= now).ToList())
        {
            // a repeating one left unanswered is called at its next time all the same, for the latest one that's passed
            // (it was called once and then never again until Isola restarted)
            if (n.Repeat != "")
            {
                var at = n.Due.Value;
                while (Reminders.Next(at, n.Repeat, at) is var later && later <= now) at = later;
                called.Add(Key(n));   // setting the time comes back here through Changed
                if (at != n.Due) { called.Add(n.Created.Ticks + ":" + at.Ticks); notes.SetDue(n, at); }
            }
            called.Add(Key(n));
            Log.I("remind", $"due ({(now - n.Due.Value).TotalMinutes:0} min late)");
            Due?.Invoke(n);
        }
        Arm();
    }

    /// <summary>Again in ten minutes.</summary>
    public void Snooze(Note n) => notes.SetDue(n, Wall() + Reminders.Snooze);

    /// <summary>Done: a repeating one moves on to its next time; any other is ticked off.</summary>
    public void Done(Note n)
    {
        if (n.Repeat != "" && n.Due is DateTime d) notes.SetDue(n, Reminders.Next(d, n.Repeat, Wall()));
        else notes.MarkDone(n);
    }
}
