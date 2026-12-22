using Isola.App;
using Isola.Island;
using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    // a made-up calendar in the shape Google Calendar's iCal export takes: its zone defined in the feed
    const string SampleFeed = """
        BEGIN:VCALENDAR
        VERSION:2.0
        PRODID:-//Example//Calendar//EN
        BEGIN:VTIMEZONE
        TZID:America/New_York
        BEGIN:DAYLIGHT
        TZOFFSETFROM:-0500
        TZOFFSETTO:-0400
        TZNAME:EDT
        DTSTART:19700308T020000
        RRULE:FREQ=YEARLY;BYMONTH=3;BYDAY=2SU
        END:DAYLIGHT
        BEGIN:STANDARD
        TZOFFSETFROM:-0400
        TZOFFSETTO:-0500
        TZNAME:EST
        DTSTART:19701101T020000
        RRULE:FREQ=YEARLY;BYMONTH=11;BYDAY=1SU
        END:STANDARD
        END:VTIMEZONE
        BEGIN:VEVENT
        UID:standup@example
        DTSTART;TZID=America/New_York:20261102T093000
        DTEND;TZID=America/New_York:20261102T094500
        RRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR
        EXDATE;TZID=America/New_York:20261216T093000
        SUMMARY:Stand
         up
        DESCRIPTION:Join: https://teams.microsoft.com/l/meetup-join/abc123\, or call in
        END:VEVENT
        BEGIN:VEVENT
        UID:standup@example
        RECURRENCE-ID;TZID=America/New_York:20261218T093000
        DTSTART;TZID=America/New_York:20261218T110000
        DTEND;TZID=America/New_York:20261218T111500
        SUMMARY:Standup (moved)
        END:VEVENT
        BEGIN:VEVENT
        UID:review@example
        DTSTART:20260908T150000Z
        DTEND:20260908T160000Z
        RRULE:FREQ=MONTHLY;BYDAY=2TU
        SUMMARY:Monthly review
        X-GOOGLE-CONFERENCE:https://meet.google.com/abc-defg-hij
        LOCATION:Room 4\, second floor
        END:VEVENT
        BEGIN:VEVENT
        UID:demo@example
        DTSTART:20260925T170000Z
        DURATION:PT30M
        RRULE:FREQ=MONTHLY;BYDAY=-1FR
        SUMMARY:Demo day
        URL:https://example.com/agenda
        END:VEVENT
        BEGIN:VEVENT
        UID:holiday@example
        DTSTART;VALUE=DATE:20261224
        DTEND;VALUE=DATE:20261226
        SUMMARY:Office closed
        END:VEVENT
        BEGIN:VEVENT
        UID:trial@example
        DTSTART:20261201T080000Z
        DTEND:20261201T083000Z
        RRULE:FREQ=DAILY;COUNT=3
        SUMMARY:Trial run
        END:VEVENT
        BEGIN:VEVENT
        UID:until@example
        DTSTART:20261130T120000Z
        DTEND:20261130T130000Z
        RRULE:FREQ=WEEKLY;UNTIL=20261210T000000Z
        SUMMARY:Short series
        END:VEVENT
        BEGIN:VEVENT
        UID:gone@example
        DTSTART:20261215T100000Z
        DTEND:20261215T110000Z
        STATUS:CANCELLED
        SUMMARY:Called off
        END:VEVENT
        BEGIN:VEVENT
        UID:pst@example
        DTSTART;TZID=Pacific Standard Time:20261210T090000
        DTEND;TZID=Pacific Standard Time:20261210T100000
        SUMMARY:West coast sync
        END:VEVENT
        BEGIN:VEVENT
        UID:retro@example
        DTSTART:20261123T160000Z
        DTEND:20261123T170000Z
        RRULE:FREQ=MONTHLY;BYDAY=-2MO
        SUMMARY:Retro
        END:VEVENT
        BEGIN:VEVENT
        UID:berlin@example
        DTSTART;TZID=Europe/Berlin:20261211T090000
        DTEND;TZID=Europe/Berlin:20261211T100000
        SUMMARY:Berlin call
        END:VEVENT
        BEGIN:VEVENT
        UID:early@example
        DTSTART;TZID=America/New_York:20270314T013000
        DTEND;TZID=America/New_York:20270314T014500
        SUMMARY:Before the change
        END:VEVENT
        BEGIN:VEVENT
        UID:late@example
        DTSTART;TZID=America/New_York:20270314T033000
        DTEND;TZID=America/New_York:20270314T034500
        SUMMARY:After the change
        END:VEVENT
        END:VCALENDAR
        """;

    [Scenario("calendar feeds read right: the feed's own zone across daylight saving, weekly on some days with a skipped and a moved time, the 2nd Tuesday and last Friday of the month, counts and end dates, all-day, cancelled, a Windows zone id, folded lines, Join links only for video calls")]
    public static void CalendarFeedParsing()
    {
        var utc = TimeZoneInfo.Utc;
        var dec = ICal.Parse(SampleFeed, new DateTime(2026, 12, 1), new DateTime(2027, 1, 1), utc);
        List<DateTime> Starts(string title) => dec.Where(e => e.Title == title).Select(e => e.Start).ToList();

        var standups = Starts("Standup");
        Eq(new DateTime(2026, 12, 14, 14, 30, 0), standups.First(d => d.Day == 14), "9:30 in New York in winter is 14:30 UTC");
        False(standups.Any(d => d.Day == 16), "the skipped Wednesday isn't there");
        False(standups.Any(d => d.Day == 18), "nor the moved Friday at its old time");
        Eq(new DateTime(2026, 12, 18, 16, 0, 0), Starts("Standup (moved)").Single(), "it's at its new time, with its new name");
        True(standups.All(d => d.DayOfWeek is DayOfWeek.Monday or DayOfWeek.Wednesday or DayOfWeek.Friday), "Mondays, Wednesdays and Fridays only");
        Eq(11, standups.Count, "every one in December (13) but the two");
        var su = dec.First(e => e.Title == "Standup");
        Eq("https://teams.microsoft.com/l/meetup-join/abc123", su.Join, "its Teams link, from the description");
        Eq(TimeSpan.FromMinutes(15), su.End - su.Start, "a quarter of an hour");

        Eq(new DateTime(2026, 12, 8, 15, 0, 0), Starts("Monthly review").Single(), "the 2nd Tuesday");
        var review = dec.First(e => e.Title == "Monthly review");
        Eq(("https://meet.google.com/abc-defg-hij", "Room 4, second floor"), (review.Join, review.Location), "its Meet link and where, unescaped");
        Eq(new DateTime(2026, 12, 25, 17, 0, 0), Starts("Demo day").Single(), "the last Friday");
        Eq(new DateTime(2026, 12, 21, 16, 0, 0), Starts("Retro").Single(), "the second-to-last Monday");
        Eq(new DateTime(2026, 12, 11, 8, 0, 0), Starts("Berlin call").Single(), "an IANA zone the feed doesn't define, without ICU");
        Eq(null, dec.First(e => e.Title == "Demo day").Join, "a link that isn't a video call isn't a Join");
        Eq(TimeSpan.FromMinutes(30), dec.First(e => e.Title == "Demo day").End - new DateTime(2026, 12, 25, 17, 0, 0), "its length from DURATION");

        var off = dec.Single(e => e.Title == "Office closed");
        True(off.AllDay && off.Start == new DateTime(2026, 12, 24) && off.End == new DateTime(2026, 12, 26), "two days, all day");
        Eq(3, Starts("Trial run").Count, "COUNT=3: three");
        Eq("12/07/2026 12:00:00", string.Join(";", Starts("Short series").Select(d => d.ToString("MM/dd/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture))), "until the 10th: the 30th of November is before the window, the 7th is in, the 14th is past its end");
        False(dec.Any(e => e.Title == "Called off"), "cancelled: gone");
        Eq(new DateTime(2026, 12, 10, 17, 0, 0), Starts("West coast sync").Single(), "Outlook's Windows zone name works too");
        True(dec.Zip(dec.Skip(1)).All(p => p.First.Start <= p.Second.Start), "soonest first");

        // across the change to daylight saving: the same 9:30 is an hour earlier in UTC
        var mar = ICal.Parse(SampleFeed, new DateTime(2027, 3, 8), new DateTime(2027, 3, 16), utc);
        var ms = mar.Where(e => e.Title == "Standup").Select(e => e.Start).ToList();
        Eq(new DateTime(2027, 3, 8, 14, 30, 0), ms.First(), "before the change: 14:30");
        Eq(new DateTime(2027, 3, 15, 13, 30, 0), ms.First(d => d.Day == 15), "after it: 13:30");
        Eq(new DateTime(2027, 3, 14, 6, 30, 0), mar.Single(e => e.Title == "Before the change").Start, "1:30 that night is still winter time");
        Eq(new DateTime(2027, 3, 14, 7, 30, 0), mar.Single(e => e.Title == "After the change").Start, "3:30 is summer time: an hour, not two, after it");

        // shown in the viewer's own zone
        var tokyo = TimeZoneInfo.FindSystemTimeZoneById("Tokyo Standard Time");
        var jp = ICal.Parse(SampleFeed, new DateTime(2026, 12, 8), new DateTime(2026, 12, 10), tokyo);
        Eq(new DateTime(2026, 12, 9, 0, 0, 0), jp.First(e => e.Title == "Monthly review").Start, "15:00 UTC is midnight in Tokyo");

        Eq(0, ICal.Parse("not a calendar", DateTime.MinValue.AddYears(1), DateTime.MaxValue.AddYears(-1), utc).Count, "junk: nothing");
        Eq("https://calendar.example.com/feed.ics", CalendarService.Normalize("webcal://calendar.example.com/feed.ics"), "webcal is https");
        Eq(null, CalendarService.Normalize("file:///C:/cal.ics"), "only web links");
        Eq(2, CalendarService.Split("https://a.example/x.ics  https://b.example/y.ics, https://a.example/x.ics").Count, "several links, each once");
    }

    [Scenario("the calendar on the island: read from its link, a notice before a meeting and when it starts with Join, each once; a pill with Join while it's about to start; the Calendar tab lists the week; a failing link keeps what was read")]
    public static void CalendarOnTheIsland()
    {
        var (isl, _, clock) = NewIsland();
        clock.Wall = new DateTime(2026, 12, 14, 9, 50, 0);
        isl.Cfg.Calendar = true;
        isl.Cfg.CalendarLinks = new() { "https://calendar.example.com/feed.ics" };
        var feed = """
            BEGIN:VCALENDAR
            BEGIN:VEVENT
            UID:sync@example
            DTSTART:20261214T100000
            DTEND:20261214T103000
            SUMMARY:Design sync
            LOCATION:https://zoom.us/j/123456789
            END:VEVENT
            BEGIN:VEVENT
            UID:lunch@example
            DTSTART:20261214T123000
            DTEND:20261214T133000
            SUMMARY:Lunch with Priya
            LOCATION:Corner Bistro
            END:VEVENT
            BEGIN:VEVENT
            UID:trip@example
            DTSTART;VALUE=DATE:20261216
            DTEND;VALUE=DATE:20261217
            SUMMARY:Trip to the coast
            END:VEVENT
            END:VCALENDAR
            """;
        int fetches = 0; bool fail = false;
        var cal = new CalendarService
        {
            Wall = () => clock.Wall, Zone = TimeZoneInfo.Local, LeadMinutes = 5,
            Links = isl.Cfg.CalendarLinks.ToList(),
            Fetch = _ => { fetches++; return fail ? Task.FromException<string>(new HttpRequestException("offline")) : Task.FromResult(feed); },
        };
        isl.Svc.Calendar = cal;
        cal.Changed += isl.ActivityChanged;   // as App wires it
        var due = new List<(string, bool)>();
        var opened = new List<string>();
        isl.OpenLink = opened.Add;
        cal.Due += (e, now) => { due.Add((e.Title, now)); isl.Alert(Alerts.Meeting(e, clock.Wall, now, false, e.Join == null ? null : () => isl.Join(e.Join))); };
        cal.Start();
        for (int i = 0; i < 50 && cal.Updated == null; i++) { Ui.Drain(); Thread.Sleep(5); }
        Eq(3, cal.Events.Count, "read: three");
        Eq("Design sync", cal.Next(clock.Wall)?.Title, "next up");
        Eq("https://zoom.us/j/123456789", cal.Next(clock.Wall).Join, "with its Zoom link");
        False(CompactPage.Running(isl).Contains("meeting"), "ten minutes out: no pill yet");
        Eq(0, due.Count, "and nothing said");

        using var off = new Offscreen(1000, 520);
        string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
        void Step(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
        void Wait(double s) { for (double k = 0; k < s; k += 1) clock.Advance(1, isl); }

        isl.Expand(isl.P.Dashboard.TabIndex("calendar")); Step(1);
        True(isl.Ux.Find("cal:sync@example|" + new DateTime(2026, 12, 14, 10, 0, 0).Ticks) != null, "the tab lists the meeting");
        True(isl.Ux.Find("cal:sync@example|" + new DateTime(2026, 12, 14, 10, 0, 0).Ticks + ":join") != null, "with Join");
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "calendar-tab.png"));
        // an all-day event's row has one line ("All day", its title): in the row's middle, not hanging at its top
        var trip = isl.Ux.Find("cal:trip@example|" + new DateTime(2026, 12, 16).Ticks).Box;
        int top = int.MaxValue, bottom = -1;
        for (int py = (int)trip.Y + 2; py < (int)trip.Bottom - 2; py++)
            for (int px = (int)trip.X + 18; px < (int)trip.Right - 12; px++)
                if (off.Pixel(px, py).r > 150) { top = Math.Min(top, py); bottom = Math.Max(bottom, py); }
        float above = top - trip.Y, below = trip.Bottom - 1 - bottom;
        True(Math.Abs(above - below) <= 3, $"the all-day row's text is centered: {above:0} px above, {below:0} below");
        isl.CloseToRest("test"); Step(0.5);

        Wait(5 * 60 + 2);
        Eq("Design sync,False", string.Join(";", due.Select(d => d.Item1 + "," + d.Item2)), "five minutes before: said once");
        True(CompactPage.Running(isl).Contains("meeting"), "and the pill is up");
        Step(0.8);
        Eq("Design sync in 5 min", isl.CurrentAlert?.Title, "the notice says how soon");
        True(isl.CurrentAlert.Actions.Any(a => a.Label == "Join"), "with Join");
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "calendar-soon.png"));
        isl.DismissAlert(isl.CurrentAlert.Key); Step(0.6);
        Eq("meeting", CompactPage.Pick(isl), "the pill shows it");
        isl.Svc.Timer = new CountdownTimer(clock); isl.Svc.Timer.Start(90);
        Eq("timer", CompactPage.Pick(isl), "a timer set meanwhile isn't hidden behind it");
        isl.Svc.Timer.Cancel();
        Eq(Mode.Rest, isl.Mode, "out where it can be seen, though the island had tucked itself away while nothing happened");
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "calendar-pill.png"));
        Wait(60);
        Eq(1, due.Count, "not again a minute later");
        Wait(4 * 60);
        Eq("Design sync,True", due.Last().Item1 + "," + due.Last().Item2, "at ten: it's starting");
        Step(0.8);
        Eq("Design sync is starting", isl.CurrentAlert?.Title, "says so");
        isl.CurrentAlert.Actions.First(a => a.Label == "Join").Run();
        Eq("https://zoom.us/j/123456789", opened.LastOrDefault(), "Join opens the meeting");
        Wait(6 * 60);
        False(CompactPage.Running(isl).Contains("meeting"), "a few minutes in, the pill goes");
        Eq(2, due.Count, "the lunch has no link and is hours off: nothing more yet");

        // the lunch: a notice before, no "starting" (nothing to join), and the pill only while Calendar is on
        clock.Advance((new DateTime(2026, 12, 14, 12, 26, 0) - clock.Wall).TotalSeconds, isl, 1);
        Eq("Lunch with Priya,False", due.Last().Item1 + "," + due.Last().Item2, "five minutes before lunch");
        True(CompactPage.Running(isl).Contains("meeting"), "its pill");
        isl.Cfg.Calendar = false;
        False(CompactPage.Running(isl).Contains("meeting"), "Calendar off: no pill");
        isl.Cfg.Calendar = true;
        clock.Advance(6 * 60, isl, 1);
        Eq(3, due.Count, "at its start, nothing: there's nothing to join");

        // the link failing later keeps what was read
        fail = true;
        _ = cal.Refresh();
        for (int i = 0; i < 50 && cal.Loading; i++) { Ui.Drain(); Thread.Sleep(5); }
        Eq(3, cal.Events.Count, "kept");
        True(cal.Status.StartsWith("Couldn't update"), "and says it couldn't update: " + cal.Status);
        int before = fetches;
        clock.Advance(CalendarService.Every.TotalSeconds + 1, isl);
        for (int i = 0; i < 50 && fetches == before; i++) { Ui.Drain(); Thread.Sleep(5); }
        True(fetches > before, "read again ten minutes later");

        // the setting decides the tab and the pill
        isl.Cfg.CalendarLinks = new();
        Eq("Shows once a calendar link is set below", IslandTabs.Unready("calendar", isl.Cfg, false, false), "no link: no tab");
        isl.Cfg.Calendar = false;
        Eq("The calendar is off below", IslandTabs.Unready("calendar", isl.Cfg, false, false), "off: no tab");
        Eq(false, new Config().Calendar, "off by default");
        var cfg = new Config { CalendarLinks = new() { "webcal://calendar.example.com/a.ics", "nonsense" }, CalendarLead = 7 }; cfg.Normalize();
        Eq(("https://calendar.example.com/a.ics", 1, 5), (cfg.CalendarLinks[0], cfg.CalendarLinks.Count, cfg.CalendarLead), "a config keeps real links, and a lead it offers");
    }

    [Scenario("Settings -> Widgets -> Calendar: the switch, the link (hidden until edited), how long before, and where to find the link")]
    public static void CalendarSettings()
    {
        using var rig = new SettingsRig(new Hub(), new Config { Calendar = true });
        rig.W.GoTo("Widgets"); rig.Frames(10);
        var row = rig.W.UxForTest.Find("t:cal");
        True(row != null, "the switch");
        rig.ScrollShot(row.Box.Y - 160, "settings-calendar");
        rig.W.SetFieldForTest("callinks", "webcal://calendar.example.com/feed.ics");
        rig.Frames(3);
    }
}

public static partial class Scenarios
{
    [Scenario("a pill starting brings back the island tucked away after inactivity (a timer, a meeting about to start), also under its notice; while it runs the island doesn't tuck away; once it ends it may again")]
    public static void PillsKeepTheIslandOut()
    {
        var (isl, _, clock) = NewIsland(new Config { AutoHideMinutes = 2 });
        isl.Svc.Timer = new CountdownTimer(clock);
        clock.Advance(130, isl);
        Eq(Mode.Hidden, isl.Mode, "tucked away after two quiet minutes");
        isl.Svc.Timer.Start(600); isl.ActivityChanged();
        clock.Advance(1, isl);
        Eq(Mode.Rest, isl.Mode, "a timer started: back, showing its pill");
        clock.Advance(300, isl);
        Eq(Mode.Rest, isl.Mode, "five minutes of the timer running: still out");
        isl.Svc.Timer.Cancel(); isl.ActivityChanged();
        clock.Advance(130, isl);
        Eq(Mode.Hidden, isl.Mode, "the timer gone: tucked away two minutes later");

        // something new while a notice is over the tucked-away island: out after the notice
        isl.Alert(new Alert { Key = "n", Title = "A notice", Seconds = 3 });
        clock.Advance(0.5, isl);
        isl.Svc.Timer.Start(300); isl.ActivityChanged();
        clock.Advance(5, isl);
        Eq(Mode.Rest, isl.Mode, "the timer started under a notice: the island stays out after it");
    }
}
