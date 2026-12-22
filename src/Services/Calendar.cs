using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Isola.App;

namespace Isola.Services;

/// <summary>One meeting or event, in the computer's own time: when, what, where, and its Join link if it has one.</summary>
public sealed record CalEvent(string Uid, string Title, DateTime Start, DateTime End, bool AllDay, string Location, string Join)
{
    /// <summary>This occurrence of it (a repeating meeting's each time has its own).</summary>
    public string Key => Uid + "|" + Start.Ticks;
}

/// <summary>
/// Reads an iCalendar feed (the "secret address in iCal format" Google Calendar gives, Outlook's published calendar,
/// any .ics link) into the events of a window of time. It follows the feed's own time zones, so a meeting set in
/// another zone lands at the right hour here, including across daylight saving; repeating meetings (daily, weekly on
/// some days, the second Tuesday of the month, yearly) with their skipped and moved times; and cancellations.
/// </summary>
public static partial class ICal
{
    sealed class Prop { public string Name, Value; public Dictionary<string, string> P = new(); public string Param(string k) => P.GetValueOrDefault(k); }

    sealed class Comp
    {
        public string Name; public List<Prop> Props = new(); public List<Comp> Kids = new();
        public Prop Get(string n) => Props.FirstOrDefault(p => p.Name == n);
        public string Val(string n) => Get(n)?.Value;
        public IEnumerable<Prop> All(string n) => Props.Where(p => p.Name == n);
    }

    static Comp Read(string text)
    {
        // lines folded onto the next one (a space or tab first) are joined back, all of a line's parts at once: added on
        // one at a time, a picture attached to an event (a megabyte in 75-letter lines) copied itself over and over
        var lines = new List<string>(); var line = new StringBuilder(); bool any = false;
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t') && any) { line.Append(raw, 1, raw.Length - 1); continue; }
            if (any) lines.Add(line.ToString());
            line.Clear().Append(raw); any = true;
        }
        if (any) lines.Add(line.ToString());
        var root = new Comp { Name = "ROOT" };
        var stack = new Stack<Comp>(); stack.Push(root);
        foreach (var l in lines)
        {
            int colon = Unquoted(l, ':');
            if (colon <= 0) continue;
            var parts = Split(l[..colon], ';');
            string name = parts[0].Trim().ToUpperInvariant(), value = l[(colon + 1)..];
            if (name == "BEGIN") { var k = new Comp { Name = value.Trim().ToUpperInvariant() }; stack.Peek().Kids.Add(k); stack.Push(k); continue; }
            if (name == "END") { if (stack.Count > 1) stack.Pop(); continue; }
            var p = new Prop { Name = name, Value = value };
            foreach (var kv in parts.Skip(1)) { int eq = kv.IndexOf('='); if (eq > 0) p.P[kv[..eq].Trim().ToUpperInvariant()] = kv[(eq + 1)..].Trim('"'); }
            stack.Peek().Props.Add(p);
        }
        return root;
    }

    static int Unquoted(string s, char c)
    {
        bool q = false;
        for (int i = 0; i < s.Length; i++) { if (s[i] == '"') q = !q; else if (s[i] == c && !q) return i; }
        return -1;
    }

    static List<string> Split(string s, char c)
    {
        var l = new List<string>(); bool q = false; int from = 0;
        for (int i = 0; i < s.Length; i++) { if (s[i] == '"') q = !q; else if (s[i] == c && !q) { l.Add(s[from..i]); from = i + 1; } }
        l.Add(s[from..]);
        return l;
    }

    static string Text(string v) => v == null ? null : v.Replace("\\n", " ").Replace("\\N", " ").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\").Trim();

    // ---- times ---------------------------------------------------------------------------------------

    /// <summary>A time as written: its wall-clock value, and whether it's UTC, a date (all day), or in a zone.</summary>
    readonly record struct Stamp(DateTime Wall, bool Utc, bool Date, string Zone);

    static Stamp? ParseStamp(string v, string tzid)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        v = v.Trim();
        if (v.Length == 8 && DateTime.TryParseExact(v, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return new Stamp(d, false, true, null);
        bool utc = v.EndsWith('Z');
        if (DateTime.TryParseExact(v.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return new Stamp(t, utc, false, utc ? null : tzid);
        return null;
    }

    static Stamp? ParseStamp(Prop p) => p == null ? null : ParseStamp(p.Value.Split(',')[0], p.Param("TZID"));

    /// <summary>A zone as the feed defines it (VTIMEZONE): when its standard and daylight times begin each year.</summary>
    sealed class Zone
    {
        public readonly List<(TimeSpan from, TimeSpan to, DateTime start, Dictionary<string, string> rule, List<DateTime> rdates)> Parts = new();

        IEnumerable<DateTime> Onsets(int pi, int year)
        {
            var (_, _, start, rule, rdates) = Parts[pi];
            if (rule == null)
            {
                yield return start;
                foreach (var r in rdates) yield return r;
                yield break;
            }
            DateTime? until = rule.TryGetValue("UNTIL", out var u) ? ParseStamp(u, null)?.Wall : null;
            for (int y = Math.Max(start.Year, year - 1); y <= year; y++)
            {
                int month = rule.TryGetValue("BYMONTH", out var bm) && int.TryParse(bm.Split(',')[0], out int m) ? m : start.Month;
                DateTime? day = null;
                if (rule.TryGetValue("BYDAY", out var bd) && ByDay(bd.Split(',')[0]) is var (ord, dow) && ord != 0) day = NthWeekday(y, month, dow, ord);
                else if (rule.TryGetValue("BYMONTHDAY", out var md) && int.TryParse(md.Split(',')[0], out int mdn)) day = MonthDay(y, month, mdn);
                else day = MonthDay(y, month, start.Day);
                if (day is not DateTime dd) continue;
                var at = dd + start.TimeOfDay;
                if (at < start || (until != null && at - Parts[pi].from > until)) continue;
                yield return at;
            }
        }

        /// <summary>Its offset from UTC at a moment.</summary>
        public TimeSpan OffsetAtUtc(DateTime utc)
        {
            if (Parts.Count == 0) return TimeSpan.Zero;
            TimeSpan best = Parts.OrderBy(p => p.start).First().from;
            DateTime bestAt = DateTime.MinValue;
            for (int i = 0; i < Parts.Count; i++)
                foreach (var onset in Onsets(i, utc.Year))
                {
                    var at = onset - Parts[i].from;   // onsets are written in the time before the change
                    if (at <= utc && at > bestAt) { bestAt = at; best = Parts[i].to; }
                }
            return best;
        }

        public DateTime ToUtc(DateTime wall)
        {
            var utc = wall - OffsetAtUtc(wall);
            return wall - OffsetAtUtc(utc);
        }
    }

    static TimeSpan Offset(string v)
    {
        v = v?.Trim() ?? "";
        if (v.Length < 5) return TimeSpan.Zero;
        int sign = v[0] == '-' ? -1 : 1;
        int h = int.Parse(v.Substring(1, 2), CultureInfo.InvariantCulture), m = int.Parse(v.Substring(3, 2), CultureInfo.InvariantCulture);
        return TimeSpan.FromMinutes(sign * (h * 60 + m));
    }

    static Dictionary<string, string> Rule(string v)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (v == null) return null;
        foreach (var part in v.Split(';')) { int eq = part.IndexOf('='); if (eq > 0) d[part[..eq].Trim().ToUpperInvariant()] = part[(eq + 1)..].Trim().ToUpperInvariant(); }
        return d;
    }

    static readonly string[] Days = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };

    /// <summary>"2TU" is (2, Tuesday), "-1FR" the last Friday, "MO" (0, Monday): every Monday.</summary>
    static (int ord, DayOfWeek dow)? ByDay(string s)
    {
        s = s.Trim();
        if (s.Length < 2) return null;
        int i = Array.IndexOf(Days, s[^2..]);
        if (i < 0) return null;
        string n = s[..^2];
        return (n.Length == 0 ? 0 : int.TryParse(n, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int o) ? o : 0, (DayOfWeek)i);
    }

    static DateTime? NthWeekday(int y, int m, DayOfWeek dow, int ord)
    {
        if (m < 1 || m > 12) return null;
        int days = DateTime.DaysInMonth(y, m);
        if (ord > 0)
        {
            var first = new DateTime(y, m, 1);
            var d = first.AddDays(((int)dow - (int)first.DayOfWeek + 7) % 7 + 7 * (ord - 1));
            return d.Month == m ? d : null;
        }
        var last = new DateTime(y, m, days);
        var dl = last.AddDays(-(((int)last.DayOfWeek - (int)dow + 7) % 7) + 7 * (ord + 1));
        return dl.Month == m ? dl : null;
    }

    static DateTime? MonthDay(int y, int m, int day)
    {
        if (m < 1 || m > 12) return null;
        int days = DateTime.DaysInMonth(y, m);
        int d = day > 0 ? day : days + day + 1;
        return d >= 1 && d <= days ? new DateTime(y, m, d) : null;
    }

    /// <summary>
    /// A repeating event's times, in its own wall clock, from its first up to <paramref name="endWall"/> (or its
    /// UNTIL or COUNT). <paramref name="skipBefore"/> lets a long-running daily or weekly one start near the window
    /// instead of walking every day since it began (only when it has no COUNT, which counts from the first).
    /// </summary>
    static IEnumerable<DateTime> Expand(DateTime start, Dictionary<string, string> r, DateTime endWall, DateTime skipBefore, Func<DateTime, DateTime> toUtc, DateTime? untilUtc)
    {
        string freq = r.GetValueOrDefault("FREQ");
        int interval = r.TryGetValue("INTERVAL", out var iv) && int.TryParse(iv, out int ivn) && ivn > 0 ? ivn : 1;
        int? count = r.TryGetValue("COUNT", out var cs) && int.TryParse(cs, out int cn) ? cn : null;
        var byday = r.TryGetValue("BYDAY", out var bd) ? bd.Split(',').Select(ByDay).Where(x => x != null).Select(x => x.Value).ToList() : new();
        var bymd = r.TryGetValue("BYMONTHDAY", out var bmd) ? bmd.Split(',').Select(x => int.TryParse(x, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v) ? v : 0).Where(v => v != 0).ToList() : new();
        var bymonth = r.TryGetValue("BYMONTH", out var bm) ? bm.Split(',').Select(x => int.TryParse(x, out int v) ? v : 0).Where(v => v is >= 1 and <= 12).ToList() : new();
        // which of a period's days ("MO,TU,WE,TH,FR" with -1 is the month's last weekday); without it, every one was taken
        var setpos = r.TryGetValue("BYSETPOS", out var bsp) ? bsp.Split(',').Select(x => int.TryParse(x, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v) ? v : 0).Where(v => v != 0).ToList() : new();
        var tod = start.TimeOfDay;
        int first = 0;
        if (count == null && skipBefore > start)
        {
            double days = (skipBefore - start).TotalDays;
            if (freq == "DAILY") first = Math.Max(0, (int)(days / interval) - 1);
            else if (freq == "WEEKLY") first = Math.Max(0, (int)(days / (7.0 * interval)) - 1);
        }
        int emitted = 0;
        bool OnDay(DateTime d) => byday.Count == 0 || byday.Any(b => b.dow == d.DayOfWeek);
        var mondayOfStart = start.Date.AddDays(-(((int)start.DayOfWeek + 6) % 7));
        for (int period = first; period < first + 20000; period++)
        {
            var cands = new List<DateTime>();
            DateTime periodStart;
            switch (freq)
            {
                case "DAILY":
                {
                    var d = start.AddDays((double)period * interval);
                    periodStart = d;
                    if ((bymonth.Count == 0 || bymonth.Contains(d.Month)) && (byday.Count == 0 || byday.Any(b => b.dow == d.DayOfWeek))) cands.Add(d);
                    break;
                }
                case "WEEKLY":
                {
                    var wk = mondayOfStart.AddDays(7.0 * period * interval);
                    periodStart = wk;
                    var dows = byday.Count > 0 ? byday.Select(b => b.dow).Distinct() : new[] { start.DayOfWeek };
                    foreach (var dow in dows) cands.Add(wk.AddDays(((int)dow + 6) % 7) + tod);
                    break;
                }
                case "MONTHLY":
                {
                    var m = new DateTime(start.Year, start.Month, 1).AddMonths(period * interval);
                    periodStart = m;
                    if (bymonth.Count > 0 && !bymonth.Contains(m.Month)) break;
                    if (bymd.Count > 0) foreach (var md in bymd) { if (MonthDay(m.Year, m.Month, md) is DateTime d && OnDay(d)) cands.Add(d + tod); }
                    else if (byday.Count > 0)
                        foreach (var (ord, dow) in byday)
                        {
                            if (ord != 0) { if (NthWeekday(m.Year, m.Month, dow, ord) is DateTime d) cands.Add(d + tod); }
                            else for (var d = m; d.Month == m.Month; d = d.AddDays(1)) if (d.DayOfWeek == dow) cands.Add(d + tod);
                        }
                    else if (MonthDay(m.Year, m.Month, start.Day) is DateTime d0) cands.Add(d0 + tod);
                    break;
                }
                case "YEARLY":
                {
                    int y = start.Year + period * interval;
                    periodStart = new DateTime(Math.Min(y, 9998), 1, 1);
                    if (y > 9998) yield break;
                    bool everyWeekday = byday.Count > 0 && bymd.Count == 0 && byday.All(b => b.ord == 0);
                    foreach (int mo in bymonth.Count > 0 ? bymonth : everyWeekday ? Enumerable.Range(1, 12).ToList() : new List<int> { start.Month })
                    {
                        if (everyWeekday) { for (var d = new DateTime(y, mo, 1); d.Month == mo; d = d.AddDays(1)) if (OnDay(d)) cands.Add(d + tod); }
                        else if (byday.Count > 0 && byday.Any(b => b.ord != 0)) { foreach (var (ord, dow) in byday) if (NthWeekday(y, mo, dow, ord) is DateTime d) cands.Add(d + tod); }
                        else if (bymd.Count > 0) { foreach (var md in bymd) if (MonthDay(y, mo, md) is DateTime d && OnDay(d)) cands.Add(d + tod); }
                        else if (MonthDay(y, mo, start.Day) is DateTime d0) cands.Add(d0 + tod);
                    }
                    break;
                }
                default: yield break;
            }
            if (periodStart > endWall) yield break;
            cands = cands.Distinct().Order().ToList();
            if (setpos.Count > 0)
                cands = setpos.Select(p => p > 0 ? p - 1 : cands.Count + p).Where(i => i >= 0 && i < cands.Count).Distinct().Order().Select(i => cands[i]).ToList();
            foreach (var c in cands)
            {
                if (c < start) continue;
                if (untilUtc != null && toUtc(c) > untilUtc) yield break;
                emitted++;
                if (count != null && emitted > count) yield break;
                if (c > endWall) yield break;
                yield return c;
            }
        }
    }

    // ---- events -------------------------------------------------------------------------------------

    [GeneratedRegex(@"https://[^\s""<>\\]+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRx();

    static readonly string[] JoinHosts = { "meet.google.com", "teams.microsoft.com", "teams.live.com", "zoom.us", "zoomgov.com", "webex.com", "whereby.com", "gotomeeting.com", "meet.goto.com", "chime.aws", "meet.jit.si", "bluejeans.com", "around.co", "discord.gg", "slack.com/huddle" };

    /// <summary>The meeting's video-call link, from its conference data, its URL, where it is, or its description.</summary>
    static string JoinLink(Comp e)
    {
        foreach (var name in new[] { "X-GOOGLE-CONFERENCE", "X-MICROSOFT-SKYPETEAMSMEETINGURL", "X-MICROSOFT-ONLINEMEETINGEXTERNALLINK", "URL", "LOCATION", "DESCRIPTION" })
            foreach (var p in e.All(name))
                foreach (Match m in UrlRx().Matches(p.Value.Replace("\\n", " ").Replace("\\,", ",").Replace("\\;", ";")))
                {
                    string u = m.Value.TrimEnd('.', ',', ')', ';', '>');
                    if (Uri.TryCreate(u, UriKind.Absolute, out var uri) && JoinHosts.Any(h => (uri.Host + uri.AbsolutePath).Contains(h, StringComparison.OrdinalIgnoreCase)))
                        return u;
                }
        return null;
    }

    static TimeSpan? Duration(string v)
    {
        // P1DT2H30M, PT45M, P1W, -PT15M
        var m = Regex.Match(v ?? "", @"^([+-])?P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?$");
        if (!m.Success) return null;
        int N(int g) => m.Groups[g].Success ? int.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture) : 0;
        var d = new TimeSpan(N(2) * 7 + N(3), N(4), N(5), N(6));
        return m.Groups[1].Value == "-" ? -d : d;
    }

    /// <summary>
    /// The feed's events that overlap [<paramref name="from"/>, <paramref name="to"/>) (both in <paramref name="view"/>'s
    /// time), in that time, soonest first.
    /// </summary>
    public static List<CalEvent> Parse(string text, DateTime from, DateTime to, TimeZoneInfo view)
    {
        var root = Read(text ?? "");
        var cal = root.Kids.FirstOrDefault(k => k.Name == "VCALENDAR") ?? root;
        var zones = new Dictionary<string, Zone>(StringComparer.OrdinalIgnoreCase);
        foreach (var tz in cal.Kids.Where(k => k.Name == "VTIMEZONE"))
        {
            var z = new Zone();
            try
            {
            foreach (var part in tz.Kids.Where(k => k.Name is "STANDARD" or "DAYLIGHT"))
            {
                if (ParseStamp(part.Get("DTSTART")) is not Stamp st) continue;
                var rd = part.All("RDATE").SelectMany(p => p.Value.Split(',')).Select(v => ParseStamp(v, null)?.Wall).Where(x => x != null).Select(x => x.Value).ToList();
                z.Parts.Add((Offset(part.Val("TZOFFSETFROM")), Offset(part.Val("TZOFFSETTO")), st.Wall, Rule(part.Val("RRULE")), rd));
            }
            }
            catch (FormatException) { continue; }   // an offset it can't read: the zone is looked up by its name instead
            if (tz.Val("TZID") is { } id && z.Parts.Count > 0) zones[id.Trim()] = z;
        }

        // a time of day the clocks skipped over as summer time began is an hour later; asked for as it is, Windows' zones
        // refuse it, and one meeting at 2:30 that night lost the whole calendar
        static DateTime ToUtc(DateTime wall, TimeZoneInfo zone)
        {
            wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
            return TimeZoneInfo.ConvertTimeToUtc(zone.IsInvalidTime(wall) ? wall.AddHours(1) : wall, zone);
        }
        // a stamp's moment (UTC); a date's or a floating time's is read as this computer's own
        DateTime Utc(Stamp s)
        {
            if (s.Utc) return DateTime.SpecifyKind(s.Wall, DateTimeKind.Utc);
            if (s.Date || s.Zone == null) return ToUtc(s.Wall, view);
            if (zones.TryGetValue(s.Zone, out var z)) return DateTime.SpecifyKind(z.ToUtc(s.Wall), DateTimeKind.Utc);
            if (SystemZone(s.Zone) is { } tzi) return ToUtc(s.Wall, tzi);
            return ToUtc(s.Wall, view);
        }
        DateTime View(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), view);

        var events = cal.Kids.Where(k => k.Name == "VEVENT").ToList();

        // moved or changed single times of a repeating one, by the time they replace
        var moved = new Dictionary<(string, DateTime), Comp>();
        foreach (var e in events)
            if (e.Get("RECURRENCE-ID") is { } rid && ParseStamp(rid) is Stamp rs)
                moved[(e.Val("UID")?.Trim() ?? "", rs.Date ? rs.Wall : Utc(rs))] = e;

        var list = new List<CalEvent>();
        void Add(Comp e, Stamp start, TimeSpan length)
        {
            if (string.Equals(e.Val("STATUS")?.Trim(), "CANCELLED", StringComparison.OrdinalIgnoreCase)) return;
            DateTime s, en;
            if (start.Date) { s = start.Wall.Date; en = s + (length > TimeSpan.Zero ? length : TimeSpan.FromDays(1)); }
            else { s = View(Utc(start)); en = s + (length > TimeSpan.Zero ? length : TimeSpan.Zero); }
            if (en <= from && !(en == s && s >= from) || s >= to) return;
            list.Add(new CalEvent(e.Val("UID")?.Trim() ?? "", Text(e.Val("SUMMARY")) is { Length: > 0 } t ? t : "Busy", s, en, start.Date,
                Text(e.Val("LOCATION")), JoinLink(e)));
        }

        void Event(Comp e)
        {
            if (e.Get("RECURRENCE-ID") != null) { if (ParseStamp(e.Get("DTSTART")) is Stamp ms) Add(e, ms, Length(e, ms)); return; }
            if (ParseStamp(e.Get("DTSTART")) is not Stamp st) return;
            var len = Length(e, st);
            string uid = e.Val("UID")?.Trim() ?? "";
            var rule = Rule(e.Val("RRULE"));
            if (rule == null || !rule.ContainsKey("FREQ"))
            {
                Add(e, st, len);
                foreach (var rd in e.All("RDATE").SelectMany(p => p.Value.Split(',').Select(v => ParseStamp(v, p.Param("TZID") ?? st.Zone))))
                    if (rd is Stamp rds) Add(e, rds with { Date = st.Date }, len);
                return;
            }
            var skipped = new HashSet<DateTime>();
            foreach (var ex in e.All("EXDATE"))
                foreach (var v in ex.Value.Split(','))
                    if (ParseStamp(v, ex.Param("TZID") ?? st.Zone) is Stamp xs) skipped.Add(st.Date ? xs.Wall.Date : Utc(xs.Date ? xs with { Wall = xs.Wall.Date + st.Wall.TimeOfDay, Date = false, Zone = st.Zone, Utc = st.Utc } : xs));
            DateTime? until = null;
            if (rule.TryGetValue("UNTIL", out var u) && ParseStamp(u, st.Zone) is Stamp us)
                until = us.Date ? Utc(us with { Wall = us.Wall.Date.AddDays(1).AddTicks(-1), Date = false, Zone = st.Zone, Utc = st.Utc }) : Utc(us);
            // the window in the event's own wall clock, a day wider each side for the zones' difference
            var endWall = to.AddDays(2) - len;
            var skipBefore = from.AddDays(-2) - len;
            foreach (var w in Expand(st.Wall, rule, endWall.AddDays(len.TotalDays + 2), skipBefore, w => st.Date ? w : Utc(st with { Wall = w }), until))
            {
                var occ = st with { Wall = w };
                var key = st.Date ? w.Date : Utc(occ);
                if (skipped.Contains(key) || moved.ContainsKey((uid, key))) continue;
                Add(e, occ, len);
            }
        }
        // one it can't make sense of is left out, not the calendar with it
        foreach (var e in events) try { Event(e); } catch (Exception ex) { Log.D("calendar", "an event left out: " + ex.GetType().Name); }
        return list.OrderBy(e => e.Start).ThenBy(e => e.Title, StringComparer.Ordinal).ToList();
    }

    static TimeSpan Length(Comp e, Stamp st)
    {
        if (ParseStamp(e.Get("DTEND")) is Stamp en)
        {
            if (st.Date) return en.Wall.Date - st.Wall.Date;
            // feeds write the end in the start's zone; one written otherwise is off by the zones' difference at most
            return en.Wall - st.Wall;
        }
        if (Duration(e.Val("DURATION")) is TimeSpan d) return d;
        return st.Date ? TimeSpan.FromDays(1) : TimeSpan.Zero;
    }

    /// <summary>Windows' own zone by id (Outlook writes Windows ids, "Pacific Standard Time"), or a few common IANA ones.</summary>
    static TimeZoneInfo SystemZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { }
        if (Iana.TryGetValue(id, out var win)) try { return TimeZoneInfo.FindSystemTimeZoneById(win); } catch { }
        return null;
    }

    // Isola runs without the ICU data that maps IANA names; feeds nearly always define their zones themselves, so
    // this only catches the common ones written without a definition
    static readonly Dictionary<string, string> Iana = new(StringComparer.OrdinalIgnoreCase)
    {
        ["UTC"] = "UTC", ["Etc/UTC"] = "UTC", ["GMT"] = "GMT Standard Time", ["Europe/London"] = "GMT Standard Time",
        ["Europe/Dublin"] = "GMT Standard Time", ["Europe/Lisbon"] = "GMT Standard Time",
        ["Europe/Paris"] = "Romance Standard Time", ["Europe/Brussels"] = "Romance Standard Time", ["Europe/Madrid"] = "Romance Standard Time",
        ["Europe/Berlin"] = "W. Europe Standard Time", ["Europe/Amsterdam"] = "W. Europe Standard Time", ["Europe/Rome"] = "W. Europe Standard Time",
        ["Europe/Vienna"] = "W. Europe Standard Time", ["Europe/Stockholm"] = "W. Europe Standard Time", ["Europe/Zurich"] = "W. Europe Standard Time",
        ["Europe/Warsaw"] = "Central European Standard Time", ["Europe/Prague"] = "Central Europe Standard Time",
        ["Europe/Athens"] = "GTB Standard Time", ["Europe/Helsinki"] = "FLE Standard Time", ["Europe/Kiev"] = "FLE Standard Time", ["Europe/Kyiv"] = "FLE Standard Time",
        ["Europe/Istanbul"] = "Turkey Standard Time", ["Europe/Moscow"] = "Russian Standard Time",
        ["America/New_York"] = "Eastern Standard Time", ["America/Toronto"] = "Eastern Standard Time", ["America/Chicago"] = "Central Standard Time",
        ["America/Denver"] = "Mountain Standard Time", ["America/Phoenix"] = "US Mountain Standard Time", ["America/Los_Angeles"] = "Pacific Standard Time",
        ["America/Vancouver"] = "Pacific Standard Time", ["America/Anchorage"] = "Alaskan Standard Time", ["Pacific/Honolulu"] = "Hawaiian Standard Time",
        ["America/Sao_Paulo"] = "E. South America Standard Time", ["America/Mexico_City"] = "Central Standard Time (Mexico)",
        ["America/Bogota"] = "SA Pacific Standard Time", ["America/Argentina/Buenos_Aires"] = "Argentina Standard Time",
        ["Asia/Dubai"] = "Arabian Standard Time", ["Asia/Riyadh"] = "Arab Standard Time", ["Asia/Kolkata"] = "India Standard Time", ["Asia/Calcutta"] = "India Standard Time",
        ["Asia/Singapore"] = "Singapore Standard Time", ["Asia/Hong_Kong"] = "China Standard Time", ["Asia/Shanghai"] = "China Standard Time",
        ["Asia/Tokyo"] = "Tokyo Standard Time", ["Asia/Seoul"] = "Korea Standard Time", ["Asia/Jakarta"] = "SE Asia Standard Time",
        ["Australia/Sydney"] = "AUS Eastern Standard Time", ["Australia/Melbourne"] = "AUS Eastern Standard Time", ["Australia/Brisbane"] = "E. Australia Standard Time",
        ["Australia/Perth"] = "W. Australia Standard Time", ["Pacific/Auckland"] = "New Zealand Standard Time",
        ["Africa/Cairo"] = "Egypt Standard Time", ["Africa/Johannesburg"] = "South Africa Standard Time", ["Africa/Lagos"] = "W. Central Africa Standard Time",
    };
}

/// <summary>
/// Your calendar on the island (Settings -> Widgets -> Calendar, off by default): the iCal links you gave, read
/// again every ten minutes, a week ahead. It says when a meeting is about to start (and when it starts, if it has a
/// Join link), once each.
/// </summary>
public sealed class CalendarService
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(10);
    /// <summary>After a link that couldn't be read (signed in before the Wi-Fi was up): sooner than <see cref="Every"/>.</summary>
    public static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(1);
    public Func<string, Task<string>> Fetch;
    public Func<DateTime> Wall = () => DateTime.Now;
    TimeZoneInfo zone;
    /// <summary>This computer's time zone, as it is now (it can change while Isola runs); tests set their own.</summary>
    public TimeZoneInfo Zone { get => zone ?? TimeZoneInfo.Local; set => zone = value; }
    public List<string> Links = new();
    /// <summary>How long before a meeting to say so; 0: only when it starts.</summary>
    public int LeadMinutes = 5;

    public IReadOnlyList<CalEvent> Events { get; private set; } = Array.Empty<CalEvent>();
    public string Status { get; private set; } = "";
    public DateTime? Updated { get; private set; }
    public bool Loading { get; private set; }
    public event Action Changed;
    /// <summary>A meeting about to start (false), or starting now (true); on the UI thread.</summary>
    public event Action<CalEvent, bool> Due;

    readonly HashSet<string> said = new();
    long timer, refreshTimer;
    bool running;
    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public CalendarService() { Fetch = url => http.GetStringAsync(url); }

    /// <summary>webcal:// is the same address over https; anything else that isn't http(s) is left out.</summary>
    public static string Normalize(string link)
    {
        link = link?.Trim() ?? "";
        if (link.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) link = "https://" + link[9..];
        return Uri.TryCreate(link, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http") ? u.ToString() : null;
    }

    public static List<string> Split(string text) => (text ?? "").Split(new[] { ' ', ',', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(Normalize).Where(l => l != null).Distinct().ToList();

    public bool On => running;
    public void Start() { running = true; _ = Refresh(); Arm(); }
    public void Stop() { running = false; reading++; Loading = false; Ui.Cancel(ref timer); Ui.Cancel(ref refreshTimer); Events = Array.Empty<CalEvent>(); Status = ""; Changed?.Invoke(); }

    /// <summary>Reads every link again, and keeps what it had for one that fails this time.</summary>
    public async Task Refresh()
    {
        int mine = ++reading;
        Ui.Cancel(ref refreshTimer);
        if (Links.Count == 0) { Events = Array.Empty<CalEvent>(); Status = "Add your calendar's iCal link"; Changed?.Invoke(); return; }
        Loading = true; Changed?.Invoke();
        var now = Wall(); var zoneNow = Zone;
        var from = now.Date.AddDays(-1); var to = now.Date.AddDays(8);
        var all = new List<CalEvent>(); int failed = 0; string why = null;
        foreach (var link in Links.ToList())
        {
            try
            {
                string text = await Fetch(link).ConfigureAwait(false);
                if (!text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase)) { failed++; why = "isn't a calendar"; continue; }
                all.AddRange(ICal.Parse(text, from, to, zoneNow));
            }
            catch (Exception e) { failed++; why = e is TaskCanceledException ? "didn't answer" : "couldn't be read"; Log.W("calendar", "a link failed: " + e.GetType().Name); }
        }
        // read and worked out on whatever thread the answer came on (a big one takes a while), shown on the UI thread:
        // all of it ran there, timers and notices too, which are the UI thread's alone
        Ui.Run(() => { if (mine == reading) Show(all, failed, why, now); });
    }
    int reading;   // the newest look at the links; an older one's answer, or one from before it was turned off, is dropped

    void Show(List<CalEvent> all, int failed, string why, DateTime now)
    {
        Loading = false;
        if (failed == Links.Count && Events.Count > 0) Status = $"Couldn't update: the link {why}";
        else
        {
            Events = all.GroupBy(e => e.Key).Select(g => g.First()).OrderBy(e => e.Start).ToList();
            Updated = now;
            Status = failed > 0 ? (Links.Count == 1 ? $"The link {why}" : $"{failed} of {Links.Count} links {(failed == 1 ? "fails" : "fail")}") : "";
            Log.I("calendar", $"{Events.Count} events this week from {Links.Count - failed} calendar{(Links.Count - failed == 1 ? "" : "s")}");
        }
        Changed?.Invoke();
        if (running) refreshTimer = Ui.After((failed > 0 ? RetryEvery : Every).TotalSeconds, () => _ = Refresh());
        Check();
    }

    /// <summary>Today's and the week's events from now on: the ones not over yet, soonest first.</summary>
    public IEnumerable<CalEvent> Upcoming(DateTime now) => Events.Where(e => e.End > now || (e.End == e.Start && e.Start >= now.AddMinutes(-5)));

    /// <summary>The next meeting with a time (not an all-day one), under way or to come.</summary>
    public CalEvent Next(DateTime now) => Upcoming(now).FirstOrDefault(e => !e.AllDay);

    /// <summary>A meeting about to start, or under way for its first minutes: the island's pill shows it.</summary>
    public CalEvent Soon(DateTime now) => Events.FirstOrDefault(e => !e.AllDay && now >= e.Start.AddMinutes(-Math.Max(LeadMinutes, 1)) && now < e.Start.AddMinutes(5) && now < (e.End > e.Start ? e.End : e.Start.AddMinutes(5)));

    void Arm()
    {
        Ui.Cancel(ref timer);
        if (!running) return;
        // checked at least every 30 s: a sleep or a changed clock is caught up quickly
        var now = Wall();
        double secs = 30;
        foreach (var e in Events.Where(e => !e.AllDay))
            foreach (var at in new[] { e.Start.AddMinutes(-LeadMinutes), e.Start })
                if (at > now) secs = Math.Min(secs, (at - now).TotalSeconds);
        timer = Ui.After(Math.Max(0.5, secs), Check);
    }

    /// <summary>Says what's due, each once: "in 5 min", then "now" for one with a Join link.</summary>
    public void Check()
    {
        var now = Wall();
        foreach (var e in Events.Where(e => !e.AllDay))
        {
            // already started a while ago (Isola just opened, or woke up): nothing to say
            if (now > e.Start.AddMinutes(2)) continue;
            if (now >= e.Start)
            {
                if (e.Join != null && said.Add(e.Key + ":now")) { said.Add(e.Key + ":soon"); Due?.Invoke(e, true); }
            }
            else if (LeadMinutes > 0 && now >= e.Start.AddMinutes(-LeadMinutes) && said.Add(e.Key + ":soon")) Due?.Invoke(e, false);
        }
        Changed?.Invoke();
        Arm();
    }

    /// <summary>Recordings and screenshots: a made-up day, never the real calendar.</summary>
    public void Showcase(IEnumerable<CalEvent> events) { Events = events.OrderBy(e => e.Start).ToList(); Updated = Wall(); Status = ""; Changed?.Invoke(); }
}
