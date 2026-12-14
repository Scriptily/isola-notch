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
    static readonly Regex Day = new(@"\b(?:on\s+)?(today|tonight|tomorrow|tmrw|tmr|monday|tuesday|wednesday|thursday|friday|saturday|sunday|mon|tue|tues|wed|thu|thur|thurs|fri|sat|sun)\b", O);
    // a time needs "at", am/pm or a colon, so "buy 2 eggs" keeps its 2
    static readonly Regex Time = new(@"\b(?:at\s+(\d{1,2})(?::(\d{2}))?\s*(a\.?m\.?|p\.?m\.?)?|(\d{1,2})(?::(\d{2}))?\s*(a\.?m\.?|p\.?m\.?)|(\d{1,2}):(\d{2}))(?![\w:])|\b(?:at\s+)?(noon|midnight)\b", O);

    /// <summary>Is this asking for a reminder (it starts with "remind")?</summary>
    public static bool Asks(string text) => Prefix.IsMatch(text ?? "");

    /// <summary>
    /// Does this sound like a reminder without being asked: a time in it ("call Sam at 5", "stretch in 20 min",
    /// "standup every weekday at 9:30")? A day alone doesn't count ("Monday's meeting notes" stays a note), and a bare
    /// number isn't a time ("buy 2 eggs"). The Reminders tab shows what it read before it's added, to be undone with a click.
    /// </summary>
    public static bool Sounds(string text)
    {
        text ??= "";
        return Asks(text) || Time.IsMatch(text) || Repeat.IsMatch(text) || In.Match(text) is { Success: true } m && CountdownTimer.Parse(m.Groups[1].Value) is double;
    }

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
        if (day == null)
        {
            var md = Day.Match(s);
            if (md.Success) { day = md.Groups[1].Value.ToLowerInvariant(); s = Cut(md); }
        }
        string what = Regex.Replace(s, @"\s+", " ").Trim().Trim(',', '.', '-', ':').Trim();
        what = Regex.Replace(what, @"^(?:to|that)\s+", "", O).Trim();
        if (what.Length == 0) return null;
        if (due != null) return new ReminderAsk(what, due.Value, repeat);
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

    /// <summary>When it's due, as short as reads well: "5:00 PM", "Tomorrow 9:00 AM", "Fri 9:00 AM", "Jan 5 9:00 AM", "Daily 8:00 AM".</summary>
    public static string When(DateTime due, string repeat, DateTime now, bool h24)
    {
        var inv = CultureInfo.InvariantCulture;
        string t = due.ToString(h24 ? "HH:mm" : "h:mm tt", inv);
        if (repeat == "daily") return "Daily " + t;
        if (repeat == "weekdays") return "Weekdays " + t;
        if (repeat == "weekly") return due.ToString("ddd", inv) + "s " + t;
        if (due.Date == now.Date) return t;
        if (due.Date == now.Date.AddDays(1)) return "Tomorrow " + t;
        if (due.Date < now.Date.AddDays(7) && due.Date > now.Date) return due.ToString("ddd", inv) + " " + t;
        return due.ToString("MMM d", inv) + " " + t;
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
        var next = Waiting.FirstOrDefault(n => !called.Contains(Key(n)));
        if (next == null) return;
        double secs = (next.Due.Value - Wall()).TotalSeconds;
        timer = Ui.After(Math.Clamp(secs, 0, 60), Check);
    }

    /// <summary>Calls what's due now and sets the timer for the next.</summary>
    public void Check()
    {
        var now = Wall();
        foreach (var n in Waiting.Where(n => n.Due <= now && !called.Contains(Key(n))).ToList())
        {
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
