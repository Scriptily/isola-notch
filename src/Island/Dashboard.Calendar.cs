using Isola.App;
using Isola.Render;
using Isola.Services;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

// The Calendar tab: the coming week from your calendar's iCal link, day by day, with Join on meetings that have a
// video-call link and the one under way marked.
public sealed partial class DashboardPage
{
    const float CalDayH = 26, CalRowH = 44;

    /// <summary>The calendar's color: OKLCH lightness 76%, like the island's other accents.</summary>
    public static readonly Color4 CalendarColor = Col.Hex(0xff8a7a);

    internal static string DayLabel(DateTime day, DateTime today) =>
        day == today ? "Today" : day == today.AddDays(1) ? "Tomorrow" : day.ToString("dddd, MMM d", System.Globalization.CultureInfo.InvariantCulture);

    internal static string Clock(DateTime t, bool h24) => t.ToString(h24 ? "HH:mm" : "h:mm tt", System.Globalization.CultureInfo.InvariantCulture);

    void CalendarTab(Canvas c, Ux ux, Box p, float t)
    {
        var cal = isl.Svc?.Calendar;
        if (cal == null) return;
        var now = isl.Clock.Wall;
        var items = cal.Upcoming(now).ToList();
        if (items.Count == 0)
        {
            if (cal.Loading || cal.Updated == null) { Paint.Spinner(c, p.CX, p.CY - 10, 22, Col.White.A(0.7f * t), isl.Clock.Now, t); return; }
            Empty(c, p, Glyph.Calendar, cal.Status is { Length: > 0 } st ? "Couldn't read your calendar" : "Nothing coming up", cal.Status is { Length: > 0 } s2 ? s2 : "The next seven days are clear.", t);
            return;
        }
        // rows: a day's name, then its events (all-day ones first)
        var rows = new List<(DateTime day, CalEvent e)>();
        foreach (var g in items.GroupBy(e => e.AllDay ? e.Start.Date : e.Start.Date < now.Date ? now.Date : e.Start.Date).OrderBy(g => g.Key))
        {
            rows.Add((g.Key, null));
            foreach (var e in g.OrderBy(e => e.AllDay ? 0 : 1).ThenBy(e => e.Start)) rows.Add((g.Key, e));
        }
        float content = rows.Sum(r => r.e == null ? CalDayH : CalRowH) + (cal.Status.Length > 0 ? 20 : 0);
        var list = p;
        float sc = ux.Anim("scroll:cal", scroll.GetValueOrDefault("cal"), ScrollSpring, 0.05);
        var area = ux.Add("cal:scroll", list, null, 0, CursorKind.Arrow);
        area.ScrollPx = 40;
        area.Wheel = (d, h) => { scroll["cal"] = Math.Clamp(scroll.GetValueOrDefault("cal") - d / 120f * 40, 0, Math.Max(0, content - list.H)); isl.Host.RequestFrame(); };
        Bar(c, ux, "cal", list, sc, content, t);
        if (Paint.Scrolls(content, list.H)) list = new Box(list.X, list.Y, list.W - Paint.ScrollLane, list.H);
        c.FadeScroll(list, sc, content - list.H);
        float y = list.Y - sc;
        bool h24 = isl.Cfg.Use24Hour;
        foreach (var (day, e) in rows)
        {
            if (e == null)
            {
                if (y + CalDayH >= list.Y && y <= list.Bottom)
                    c.Text(DayLabel(day, now.Date).ToUpperInvariant(), new Box(list.X + 4, y + 6, list.W, 16), 10.5f, Col.White.A((day == now.Date ? 0.7f : 0.45f) * t), FontWeight.Bold);
                y += CalDayH;
                continue;
            }
            var row = new Box(list.X, y, list.W, CalRowH - 4);
            if (row.Bottom >= list.Y && row.Y <= list.Bottom)
            {
                bool under = !e.AllDay && now >= e.Start && now < e.End;
                bool over = !e.AllDay && e.End <= now;
                string rid = "cal:" + e.Key;
                float hv = ux.HoverT(rid);
                c.Fill(row, Col.White.A(((under ? 0.1f : 0.05f) + 0.04f * hv) * t), 12);
                // a bar in the calendar's color down its left edge; full for the one under way
                c.Fill(new Box(row.X + 8, row.Y + 9, 3, row.H - 18), CalendarColor.A((under ? 1f : e.AllDay ? 0.45f : 0.75f) * t), 1.5f);
                string time = e.AllDay ? "All day" : Clock(e.Start, h24);
                float tx = row.X + 20, timeW = h24 ? 44 : 62;
                // alone in its column (an all-day event has no length under it): in the row's middle, not at its top
                c.Text(time, e.AllDay ? new Box(tx, row.CY - 8, timeW, 16) : new Box(tx, row.Y + 5, timeW, 16), 12, Col.White.A((over ? 0.4f : 0.85f) * t), FontWeight.SemiBold);
                if (!e.AllDay) c.Text(under ? "Now" : Length(e.End - e.Start), new Box(tx, row.Y + 21, timeW, 14), 10.5f, (under ? CalendarColor : Col.White).A((under ? 0.95f : 0.45f) * t), FontWeight.SemiBold);
                bool join = e.Join != null && !over;
                float textX = tx + timeW + 8, textR = row.Right - (join ? 82 : 12);
                string sub = e.AllDay ? (e.End - e.Start).TotalDays > 1 ? $"Until {e.End.AddDays(-1).ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture)}" : "" : $"{Clock(e.Start, h24)} – {Clock(e.End, h24)}";
                if (!string.IsNullOrEmpty(e.Location) && !(e.Join != null && e.Location.Contains("http", StringComparison.OrdinalIgnoreCase))) sub = sub.Length > 0 ? sub + " · " + e.Location : e.Location;
                // the title in the middle too when there's nothing under it
                c.Text(e.Title, new Box(textX, sub.Length > 0 ? row.Y + 5 : row.CY - 9, textR - textX, 18), 13, Col.White.A((over ? 0.45f : 0.95f) * t), FontWeight.Medium);
                if (sub.Length > 0) c.Text(sub, new Box(textX, row.Y + 22, textR - textX, 15), 11, Col.White.A(0.5f * t), FontWeight.Normal);
                var ee = e;
                ux.Add(rid, row, null, 12).Tooltip = e.AllDay ? e.Title : $"{e.Title}, {DayLabel(e.Start.Date, now.Date).ToLowerInvariant()} {Clock(e.Start, h24)} – {Clock(e.End, h24)}".Replace(", today", " today").Replace(", tomorrow", " tomorrow");
                if (join) ux.Pill(rid + ":join", new Box(row.Right - 74, row.CY - 13, 64, 26), "Join", () => isl.Join(ee.Join), under ? CalendarColor : Col.White, Glyph.Video, under, 11.5f);
            }
            y += CalRowH;
        }
        if (cal.Status.Length > 0) c.Text(cal.Status, new Box(list.X + 4, y + 2, list.W, 16), 11, Col.Hex(0xff9f0a).A(0.9f * t), FontWeight.SemiBold);
        c.Unfade();
    }

    static string Length(TimeSpan d) => d.TotalMinutes < 1 ? "" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min" : d.TotalMinutes % 60 == 0 ? $"{(int)d.TotalHours} h" : $"{(int)d.TotalHours} h {(int)d.TotalMinutes % 60}";
}
