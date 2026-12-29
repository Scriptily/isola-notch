using System.Numerics;
using Isola.App;
using Isola.Render;
using Isola.Services;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>All the pages, created once.</summary>
public sealed class Pages
{
    public readonly HelloPage Hello = new();
    public readonly IdlePage Idle = new();
    public readonly CompactPage Compact = new();
    public readonly PeekPage Peek = new();
    public readonly AlertPage AlertPage = new(), AlertPage2 = new();
    public readonly HudPage Hud = new();
    public readonly DashboardPage Dashboard;
    public readonly SearchPage Search = new();
    public Pages(Island isl) { Dashboard = new DashboardPage(isl); }
}

/// <summary>Shared drawing bits.</summary>
public static class Paint
{
    /// <summary>Room a list gives up for its scroll bar, only while it scrolls (so nothing sits under the bar).</summary>
    public const float ScrollLane = 12;

    /// <summary>Whether content this tall needs a scroll bar in a view this tall.</summary>
    public static bool Scrolls(float content, float view) => content > view + 0.5f;

    /// <summary>
    /// A thin scroll bar down the right edge of <paramref name="view"/>, so it's plain at a glance that there's more.
    /// None when everything fits. Dimmed while the pointer is elsewhere; it wakes (brighter, a little wider) when
    /// the pointer comes into the list or the list is scrolling, and dims again a moment after.
    /// </summary>
    /// <param name="set">moves the list (the bar is dragged, or its track pressed); null for a bar only to look at</param>
    /// <param name="springKey">the list's scroll spring, put straight where the bar is dragged so the list keeps up</param>
    static string grabbing; static float grabAt;

    public static void ScrollBar(Canvas c, Ux ux, string id, Box view, float scroll, float target, float content, float t, Action<float> set = null, string springKey = null)
    {
        if (!Scrolls(content, view.H)) return;
        bool scrolling = Math.Abs(scroll - target) > 0.5f;
        c.MovingText = scrolling;   // its text glides with it (unsnapped) until the list is drawn
        string zid = "sbar:" + id + ":drag";
        bool held = ux.Dragging == zid;
        bool awake = ux.PointerIn(view) || scrolling || held;
        float wake = ux.Anim("sbar:" + id, awake ? 1 : 0, awake ? SpringSpec.Snappy : SpringSpec.Slow);
        float w = 3 + 1.5f * wake + (held ? 1 : 0), track = view.H - 8;
        float len = Math.Max(24, track * view.H / content);
        float pos = Math.Clamp(scroll / Math.Max(1, content - view.H), 0, 1) * (track - len);
        if (set != null)
        {
            // a real control: drag the thumb, or press the track to jump there. Taking the press, it also keeps the
            // island from reading a drag on the bar as a drag on itself (which moved the island)
            var lane = new Box(view.Right - 16, view.Y, 16, view.H);
            var z = ux.Add(zid, lane, null, 6, CursorKind.Arrow); z.MouseOnly = true;
            float max = content - view.H, l = len, tr = track, top = view.Y + 4, thumbTop = view.Y + 4 + pos;
            z.Drag = (x, y, fin) =>
            {
                // the press: on the thumb it holds where it was grabbed (it jumped to center the thumb on the
                // pointer); on the track the thumb's middle goes there
                if (grabbing != zid) { grabbing = zid; grabAt = y >= thumbTop && y <= thumbTop + l ? y - thumbTop : l / 2; }
                float v = Math.Clamp((y - top - grabAt) / Math.Max(1, tr - l), 0, 1) * max;
                set(v);
                if (springKey != null) ux.Snap(springKey, v);
                if (fin) grabbing = null;
            };
        }
        var bar = new Box(view.Right - 4 - w, view.Y + 4 + pos, w, len);
        c.Fill(bar, Col.White.A((0.16f + 0.34f * wake) * t), w / 2);
    }

    static readonly Dictionary<string, (ID2D1Bitmap1 bmp, int gen)> images = new();

    /// <summary>GPU bitmap for encoded bytes, cached by key for the device's lifetime.</summary>
    public static ID2D1Bitmap1 Image(Canvas c, string key, byte[] data)
    {
        if (data == null || string.IsNullOrEmpty(key)) return null;
        if (images.TryGetValue(key, out var e) && e.gen == Gfx.Generation) return e.bmp;
        var b = Canvas.Decode(c.C, data);
        if (images.Count > 48) { foreach (var kv in images.Take(16).ToList()) { kv.Value.bmp?.Dispose(); images.Remove(kv.Key); } }
        images[key] = (b, Gfx.Generation);
        return b;
    }

    static readonly Dictionary<string, (ID2D1Bitmap1 bmp, int gen, DateTime written, (byte[] px, int w, int h)? fresh)> pictures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A picture's small copy for a tile or a row, opened in the background (<see cref="Services.PictureLoader"/>):
    /// null until it's here, or when it can't be opened. A file changed since is opened again, the old one shown
    /// meanwhile. <paramref name="data"/>: one already in memory, under the name <paramref name="key"/>.
    /// </summary>
    public static ID2D1Bitmap1 Small(Canvas c, string key, byte[] data = null)
    {
        if (string.IsNullOrEmpty(key)) return null;
        // the clipboard panel's copy of a picture isn't the island's: each is on its own graphics device
        string path = key; if (Gfx.On is { } lane) key += "\n" + lane;
        Services.PictureLoader.Delivered ??= (k, r) =>
        {
            if (pictures.TryGetValue(k, out var had)) pictures[k] = had with { fresh = r ?? (null, 0, 0) };
            Services.FileFacts.Changed?.Invoke();
        };
        var written = data != null ? default : Services.FileFacts.Of(path).Written;
        if (!pictures.TryGetValue(key, out var e))
        {
            if (pictures.Count > 60) foreach (var kv in pictures.Take(20).ToList()) { kv.Value.bmp?.Dispose(); pictures.Remove(kv.Key); }
            pictures[key] = e = (null, Gfx.Generation, written, null);
            Services.PictureLoader.Request(key, path, data);
        }
        if (e.fresh is { } got)
        {
            e.bmp?.Dispose();
            pictures[key] = e = (got.px == null ? null : Canvas.FromBgra(c.C, got.px, got.w, got.h), Gfx.Generation, written, null);
        }
        else if (e.gen != Gfx.Generation || written != e.written && written != default)
        {
            // the graphics device was made anew (its pictures went with the old one), or the file changed
            if (e.gen != Gfx.Generation) { e.bmp?.Dispose(); e.bmp = null; }
            pictures[key] = e = (e.bmp, Gfx.Generation, written, null);
            Services.PictureLoader.Request(key, path, data);
        }
        return e.bmp;
    }

    public static void Art(Canvas c, MediaInfo m, Box b, float radius, float alpha = 1)
    {
        var bmp = m == null ? null : Image(c, "art:" + m.ArtKey, m.Art);
        if (bmp != null) { c.Image(bmp, b, alpha, radius); return; }
        // no artwork: a gradient tile in the session's colors with a note glyph
        var p = m?.Palette is { Length: > 0 } ? m.Palette : Island.PaletteFor("aurora");
        using var br = c.Linear(new Vector2(b.X, b.Y), new Vector2(b.Right, b.Bottom), (0, p[0].A(alpha)), (1, p[^1].A(alpha * 0.8f)));
        c.Fill(b, br, radius);
        c.Icon(m?.IsVideo == true ? Glyph.Tv : Glyph.Music, b.CX, b.CY, b.H * 0.42f, Col.White.A(0.9f * alpha));
    }

    public static string Time(double s)
    {
        if (double.IsNaN(s) || s < 0) s = 0;
        var t = TimeSpan.FromSeconds(Math.Floor(s));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    public static string Clock(DateTime t, bool h24) => h24 ? t.ToString("HH:mm") : t.ToString("h:mm");
    /// <summary>"AM" or "PM" on a 12-hour clock, nothing on a 24-hour one (3:00 alone could be either).</summary>
    public static string Meridiem(DateTime t, bool h24) => h24 ? "" : t.ToString("tt", System.Globalization.CultureInfo.InvariantCulture);
    /// <summary>The time with its AM or PM: "3:00 PM", or "15:00".</summary>
    public static string TimeText(DateTime t, bool h24) => h24 ? Clock(t, true) : Clock(t, false) + " " + Meridiem(t, false);

    /// <summary>The status row's height: the time and date on the left, the battery on the right.</summary>
    public const float StatusRowH = 18;
    /// <summary>Whether the open island and the song's hover card carry the status row.</summary>
    public static bool StatusRowOn(Island isl) => isl.Cfg.StatusRow;

    /// <summary>
    /// The time zone in words, for the time's tooltip: the name Windows gives it right now (its summer name in summer)
    /// and its offset, "Central European Summer Time, UTC+02:00". Windows' own names, so they read as in its settings.
    /// </summary>
    public static string ZoneText(TimeZoneInfo tz, DateTime wall)
    {
        bool summer = tz.IsDaylightSavingTime(wall);
        var off = tz.GetUtcOffset(wall);
        string sign = off < TimeSpan.Zero ? "-" : "+";
        string name = summer ? tz.DaylightName : tz.StandardName;
        string utc = off == TimeSpan.Zero ? "UTC" : $"UTC{sign}{off.Duration().Hours:00}:{off.Duration().Minutes:00}";
        return string.IsNullOrWhiteSpace(name) || name == utc ? utc : $"{name}, {utc}";
    }

    /// <summary>
    /// A phone's status bar in the island: the time and the date on the left, the battery's level and a small battery
    /// on the right (only on a computer with one). Hovering the time names the time zone; hovering the battery, how
    /// long it has left or that it's charging.
    /// </summary>
    public static void StatusRow(Island isl, Canvas c, Ux ux, Box row, float t, string ids)
    {
        if (t <= 0.01f) return;
        var w = isl.Clock.Wall;
        string time = TimeText(w, isl.Cfg.Use24Hour), date = Dates.WithWeekday(w);
        float tw = c.Measure(time, 12, FontWeight.SemiBold).w, dw = c.Measure(date, 12, FontWeight.Medium).w;
        c.Text(time, new Box(row.X, row.Y, tw + 4, row.H), 12, Col.White.A(0.92f * t), FontWeight.SemiBold);
        c.Text(date, new Box(row.X + tw + 7, row.Y, dw + 4, row.H), 12, Col.White.A(0.55f * t), FontWeight.Medium);
        ux.Add(ids + ":time", new Box(row.X - 4, row.Y - 2, tw + dw + 15, row.H + 4), () => { }, 6, CursorKind.Arrow).Tooltip = ZoneText(TimeZoneInfo.Local, w);
        var bat = isl.Svc?.Battery;
        if (bat == null || !bat.Present || bat.Percent < 0) return;
        bool low = !bat.OnAc && bat.Percent <= bat.LowThreshold();
        float right = MiniBattery(c, row.Right, row.CY, bat, t, fromLeft: false) - 5;
        string pct = bat.Percent + "%";
        float pw = c.Measure(pct, 12, FontWeight.SemiBold).w;
        c.Text(pct, new Box(right - pw - 2, row.Y, pw + 2, row.H), 12, (low ? Col.Hex(0xff453a) : Col.White).A(0.92f * t), FontWeight.SemiBold, HAlign.Right);
        ux.Add(ids + ":battery", new Box(right - pw - 6, row.Y - 2, row.Right - right + pw + 8, row.H + 4), () => { }, 6, CursorKind.Arrow).Tooltip =
            PeekPage.BatteryCaption(bat.Charging, bat.PluggedIn, bat.SecondsLeft);
    }

    /// <summary>
    /// A small battery (the body, its cap, the charge inside: green while charging, red when low on battery) with a
    /// bolt on the side of its number while it charges. Drawn from x toward the number (fromLeft: x is its left edge,
    /// else its right edge); returns the edge on the number's side.
    /// </summary>
    public static float MiniBattery(Canvas c, float x, float cy, BatteryService bat, float t, bool fromLeft, float bw = 23, float bh = 11.5f)
    {
        bool low = !bat.OnAc && bat.Percent <= bat.LowThreshold();
        var green = Col.Hex(0x34c759);
        const float Cap = 2.6f, BoltGap = 13;
        // on the charger: green, with a bolt while it charges and a plug while it's held there without charging (full,
        // or a charge limit keeping it at 80%). Only charging used to count, so a laptop at its limit looked unplugged.
        bool onPower = bat.Charging || bat.PluggedIn;
        float bx = fromLeft ? x + (onPower ? BoltGap : 0) : x - Cap - bw, by = cy - bh / 2;
        c.Stroke(new Box(bx, by, bw, bh), Col.White.A(0.42f * t), bh * 0.3f, 1.1f);
        c.Fill(new Box(bx + bw + 1, cy - bh * 0.17f, 1.6f, bh * 0.35f), Col.White.A(0.42f * t), 0.8f);
        float lvl = Math.Clamp(bat.Percent / 100f, 0, 1);
        var fill = onPower ? green : low ? Col.Hex(0xff453a) : Col.White.A(0.9f);
        if (lvl > 0) c.Fill(new Box(bx + 2, by + 2, Math.Max(2, (bw - 4) * lvl), bh - 4), fill.A(fill.A * t), 1.6f);
        float ix = fromLeft ? x + 4 : bx - 10;
        if (bat.Charging) c.BoltShape(ix, cy, bh * 0.95f, green.A(t));
        else if (onPower) PlugShape(c, ix, cy, bh * 1.05f, green.A(t));
        if (fromLeft) return bx + bw + Cap;
        return onPower ? bx - 13 : bx;
    }

    /// <summary>A plug standing upright, prongs up and its cord down, h tall: drawn, since the icon font's plug is a
    /// battery with a plug in it, unreadable this small.</summary>
    public static void PlugShape(Canvas c, float cx, float cy, float h, Color4 col)
    {
        float u = h / 10f, top = cy - h / 2;
        c.Fill(new Box(cx - 2.4f * u, top, 1.3f * u, 3f * u), col, 0.5f * u);   // prongs
        c.Fill(new Box(cx + 1.1f * u, top, 1.3f * u, 3f * u), col, 0.5f * u);
        c.Fill(new Box(cx - 3.6f * u, top + 2.6f * u, 7.2f * u, 4.4f * u), col, 1.6f * u);   // body, narrowing into the cord
        c.Fill(new Box(cx - 0.75f * u, top + 6.6f * u, 1.5f * u, 3.4f * u), col, 0.6f * u);   // cord
    }

    /// <summary>The island's accent: the song's (or the theme's, see <see cref="Island.Hues"/>), made legible.</summary>
    public static Color4 Accent(Island isl) => MediaAccent(isl, isl.Svc?.Media?.Current);

    public static Color4 MediaAccent(Island isl, MediaInfo m) => isl.Hues(m?.Palette) is { } p ? Col.Legible(p[0]) : Col.Hex(0x7aa2ff);

    /// <summary>
    /// A weather icon made from Fluent glyphs: a cloud with rain strokes, snow
    /// dots or a bolt; a sun or moon alone or peeking over a cloud; fog bars.
    /// White, with the sun and the bolt warm.
    /// </summary>
    public static void Weather(Canvas c, string kind, float cx, float cy, float size, float alpha = 1)
    {
        var white = Col.White.A(0.92f * alpha);
        var warm = Col.Hex(0xffd60a).A(alpha);
        const char Cloud = '\uE753', Sun = '\uE706', Moon = '\uE708', Bolt = '\uE945';
        float s = size;
        switch (kind)
        {
            case "sun": c.Icon(Sun, cx, cy, s, warm); return;
            case "moon": c.Icon(Moon, cx, cy, s * 0.9f, white); return;
            case "partly-day": c.Icon(Sun, cx + s * 0.22f, cy - s * 0.2f, s * 0.7f, warm); c.Icon(Cloud, cx - s * 0.06f, cy + s * 0.1f, s * 0.86f, white); return;
            case "partly-night": c.Icon(Moon, cx + s * 0.24f, cy - s * 0.22f, s * 0.58f, white.A(0.75f * alpha)); c.Icon(Cloud, cx - s * 0.06f, cy + s * 0.1f, s * 0.86f, white); return;
            case "fog":
                for (int i = 0; i < 3; i++) c.Fill(new Box(cx - s * 0.42f + (i == 1 ? s * 0.1f : 0), cy - s * 0.24f + i * s * 0.24f, s * (i == 1 ? 0.74f : 0.84f), Math.Max(1.5f, s * 0.08f)), white, s * 0.04f);
                return;
            case "wind":
                for (int i = 0; i < 3; i++) c.Fill(new Box(cx - s * 0.44f, cy - s * 0.22f + i * s * 0.22f, s * (0.88f - i * 0.18f), Math.Max(1.5f, s * 0.08f)), white, s * 0.04f);
                return;
            case "alert": c.Icon('\uE7BA', cx, cy, s * 0.9f, Col.Hex(0xff9f0a).A(alpha)); return;
        }
        // a cloud, raised to make room for what falls from it
        float up = kind is "rain" or "pour" or "snow" or "thunder" ? s * 0.16f : 0;
        c.Icon(Cloud, cx, cy - up, s, white);
        float baseY = cy - up + s * 0.34f, w = Math.Max(1.4f, s * 0.07f);
        switch (kind)
        {
            case "rain":
            case "pour":
                int n = kind == "pour" ? 4 : 3;
                for (int i = 0; i < n; i++)
                {
                    float x = cx - s * 0.24f + i * s * (0.48f / (n - 1));
                    c.Fill(new Box(x - w / 2, baseY + (i % 2) * s * 0.06f, w, s * 0.2f), white, w / 2);
                }
                break;
            case "snow":
                for (int i = 0; i < 3; i++) c.Circle(cx - s * 0.22f + i * s * 0.22f, baseY + s * 0.1f + (i % 2) * s * 0.07f, Math.Max(1.4f, s * 0.06f), white);
                break;
            case "thunder":
                c.Icon(Bolt, cx + s * 0.02f, baseY + s * 0.12f, s * 0.42f, warm);
                break;
        }
    }

    /// <summary>Battery ring with a percentage inside (AirPods style).</summary>
    public static void BatteryRing(Canvas c, float cx, float cy, float r, int pct, bool charging, float alpha = 1, bool plugged = false, Color4? normal = null)
    {
        var col = pct < 0 ? Col.Gray(0.5f) : charging ? Col.Hex(0x34c759) : pct <= 20 && !plugged ? Col.Hex(0xff453a) : normal ?? Col.Hex(0x34c759);
        c.Ring(cx, cy, r, Col.White.A(0.16f * alpha), 3);
        if (pct > 0) c.Arc(cx, cy, r, 0, MathF.PI * 2 * pct / 100f, col.A(alpha), 3);
        c.Text(pct < 0 ? "–" : pct.ToString(), Box.Centered(cx, cy, r * 2.4f, r * 2), r * 0.72f, Col.White.A(0.92f * alpha), FontWeight.SemiBold, HAlign.Center);
        // Charging: a bolt badge on the ring's shoulder, as on the iPhone. It
        // used to replace the number, so a charging AirPods case showed no level.
        // Plugged in but not charging (full, or at a charge limit): a plug badge.
        if (charging || plugged)
        {
            float bx = cx + r * 0.78f, by = cy - r * 0.78f, br = r * 0.5f;
            c.Circle(bx, by, br + 1.2f, Col.Black.A(alpha));
            c.Circle(bx, by, br, (charging ? col : Col.Gray(0.82f)).A(alpha));
            if (charging) c.Icon(Glyph.Charging, bx, by, br * 1.3f, Col.Black.A(alpha));
            else
            {
                // a plug, drawn: the icon font's "plug" is a battery with a plug, unreadable this small
                var ink = Col.Black.A(alpha);
                float u = br / 6f;
                c.Fill(new Box(bx - 2.2f * u, by - 4.2f * u, 1.1f * u, 2.4f * u), ink, 0.4f * u);   // prongs
                c.Fill(new Box(bx + 1.1f * u, by - 4.2f * u, 1.1f * u, 2.4f * u), ink, 0.4f * u);
                c.Fill(new Box(bx - 3.2f * u, by - 2.0f * u, 6.4f * u, 3.6f * u), ink, 1.2f * u);   // body
                c.Fill(new Box(bx - 0.6f * u, by + 1.4f * u, 1.2f * u, 2.8f * u), ink);             // cord
            }
        }
    }

    /// <summary>
    /// A block's <paramref name="line"/>th line (0 the first) as the block comes in: each line follows the one before,
    /// so a title and its subline arrive one after the other instead of as one slab (and leave in the reverse order).
    /// </summary>
    public static float Trail(float t, int line) => line <= 0 ? t : Math.Clamp((t - 0.22f * line) / (1 - 0.22f * line), 0, 1);

    /// <summary>
    /// A loading placeholder in the shape of what is coming: a soft block with
    /// a highlight sweeping across it (all skeletons share one sweep, so a
    /// column of them shimmers together).
    /// </summary>
    public static void Skeleton(Canvas c, Box b, float radius, double now, float alpha = 1)
    {
        if (alpha <= 0.003f || b.W <= 0 || b.H <= 0) return;
        c.LoaderFrame = c.Frame;
        c.Fill(b, Col.White.A(0.075f * alpha), radius);
        float phase = (float)(now / 1.6 % 1.0);
        float sweepX = -400 + phase * 1800;            // in window space, so blocks line up
        // wide and feathered: the highlight eases in and out over 200 px each side, never a hard bright band
        using var hi = c.Linear(new Vector2(sweepX - 200, 0), new Vector2(sweepX + 200, 0),
            (0, Col.White.A(0)), (0.25f, Col.White.A(0.025f * alpha)), (0.5f, Col.White.A(0.075f * alpha)), (0.75f, Col.White.A(0.025f * alpha)), (1, Col.White.A(0)));
        c.Fill(b, hi, radius);
    }

    /// <summary>
    /// The iOS activity indicator: eight rounded spokes, the brightest stepping
    /// round once every 0.8 s. For a wait with no shape to preview - an action
    /// in flight, a connection being made. Content on its way gets a skeleton
    /// in its own shape instead, so the layout doesn't jump when it lands.
    /// </summary>
    public static void Spinner(Canvas c, float cx, float cy, float size, Color4 color, double now, float alpha = 1)
    {
        if (alpha <= 0.003f) return;
        c.LoaderFrame = c.Frame;
        const int n = 8;
        int head = (int)(now / 0.8 * n) % n;
        float w = Math.Max(1.4f, size * 0.12f), r0 = size * 0.25f + w / 2, r1 = size * 0.5f - w / 2;
        for (int k = 0; k < n; k++)
        {
            float a = k * MathF.PI * 2 / n, sx = MathF.Sin(a), sy = -MathF.Cos(a);
            int age = (head - k + n) % n;                  // 0 = the bright one, then trailing
            c.Line(cx + sx * r0, cy + sy * r0, cx + sx * r1, cy + sy * r1, color.A(alpha * (1 - age * 0.105f)), w, c.RoundCap);
        }
    }

    /// <summary>A skeleton list row: an icon block and two text bars.</summary>
    public static void SkeletonRow(Canvas c, Box row, double now, float alpha = 1, int seed = 0)
    {
        Skeleton(c, Box.Centered(row.X + 22, row.CY, 26, 26), 7, now, alpha);
        float w1 = 0.38f + 0.18f * ((seed * 37) % 7) / 7f, w2 = 0.55f + 0.2f * ((seed * 53) % 5) / 5f;
        Skeleton(c, new Box(row.X + 44, row.Y + 9, (row.W - 60) * w1, 10), 5, now, alpha);
        Skeleton(c, new Box(row.X + 44, row.Y + 25, (row.W - 60) * w2, 8), 4, now, alpha * 0.8f);
    }

    /// <summary>
    /// Equalizer bars: with the media's spectrum, each bar is a range of frequencies, bass on the left and
    /// treble on the right, so a kick lifts the first bars and a cymbal the last; without it (its sound
    /// can't be captured), they move with its loudness.
    /// </summary>
    /// <param name="alive">0 still dots, 1 moving: eased by the caller, so playing and pausing blend instead of cutting</param>
    public static void Waveform(Canvas c, Box b, float level, float alive, double now, Color4 color, int bars = 5, float[] spectrum = null)
    {
        float gap = b.W / (bars * 2 - 1);
        for (int i = 0; i < bars; i++)
        {
            float still = BarHeight(b, i, bars, 0, false, now);
            float moving = spectrum != null ? SpectrumBarHeight(b, SpectrumAnalyzer.Bar(spectrum, i, bars)) : BarHeight(b, i, bars, level, true, now);
            float h = still + (moving - still) * Math.Clamp(alive, 0, 1);
            c.Fill(new Box(b.X + i * gap * 2, b.CY - h / 2, gap, h), color, gap / 2);
        }
    }

    /// <summary>Height of a bar showing <paramref name="v"/> (0..1) of its frequencies: a dot at silence, the box at full.</summary>
    internal static float SpectrumBarHeight(Box b, float v)
    {
        float gap = b.W / 9;
        return Math.Max(gap, b.H * (0.14f + 0.86f * Math.Clamp(v, 0, 1)));
    }

    /// <summary>Height of one waveform bar, in the same units as the box.</summary>
    internal static float BarHeight(Box b, int i, int bars, float level, bool playing, double now)
    {
        float gap = b.W / (bars * 2 - 1);
        double ph = i * 1.7 + (i % 2) * 0.9;
        // two out-of-step oscillators per bar, so it never looks like a loop
        float wob = (float)(0.5 + 0.3 * Math.Sin(now * (5.1 + i * 1.3) + ph) + 0.2 * Math.Sin(now * (8.3 - i * 0.7) + ph * 2.1));
        float shape = 1 - Math.Abs(i - (bars - 1) / 2f) / bars * 0.9f;
        // Alive while sound plays, taller with the real loudness; still dots when
        // paused or silent (callers pass playing=false then: Spotify "playing" at
        // 0% in its own app sends nothing, and the bars used to dance anyway).
        // The old formula leaned on the level: at level 0 the middle bar swung
        // 1.7 DIP, less than its own 2.4 DIP width: five still dots.
        float lv = playing ? Math.Clamp(0.22f + 0.38f * wob * shape + level * 1.3f * wob * shape, 0.15f, 1f) : 0.14f;
        return Math.Max(gap, b.H * lv);
    }
}

// ============================================================================
// Hello
// ============================================================================

public sealed class HelloPage : Page
{
    double start;
    public override string Key => "hello";
    public override (float, float, float) Size(Island isl) => (264, 50, 25);
    public override void Shown(Island isl) => start = isl.Clock.Now;
    public override bool WantsContinuousFrames(Island isl) => isl.Clock.Now - start < 3.2;

    public override void Draw(Island isl, Canvas c, Ux ux, Box a, float t)
    {
        double el = isl.Clock.Now - start;
        // "hello" written in, left to right, in the aurora colors; the reveal
        // edge is soft so it reads as ink going down rather than a wipe.
        float reveal = (float)Ease.InOutSine(Ease.Range(el, 0.35, 1.9));
        var pal = Island.PaletteFor(isl.Cfg.GlowColors == "auto" ? "aurora" : isl.Cfg.GlowColors, isl.Cfg.GlowCustom);
        var tb = new Box(a.X + 78, a.Y + 1, a.W - 98, a.H - 2);
        var (tw, _) = c.Measure("hello", 30, FontWeight.Normal, 1000, false, "Segoe Script");
        float x0 = tb.X + (tb.W - tw) / 2;
        // lifted toward white so it reads over any glow (media colors included)
        using var ink = c.Linear(new Vector2(x0, 0), new Vector2(x0 + tw, 0), (0, Col.Mix(pal[0], Col.White, 0.35f)), (0.5f, Col.Mix(pal[1], Col.White, 0.45f)), (1, Col.Mix(pal[2], Col.White, 0.35f)));
        using var mask = c.Linear(new Vector2(x0 + tw * reveal - 14, 0), new Vector2(x0 + tw * reveal + 4, 0), (0, Col.White), (1, Col.White.A(0)));
        c.Push(null, 1, mask);
        var fmt = c.Format(30, FontWeight.Normal, "Segoe Script", false, HAlign.Left, false, false);
        var lay = c.Layout("hello", fmt, 1000, 120);
        c.C.DrawTextLayout(new Vector2(x0, a.CY - Canvas.InkCenter(lay)), lay, ink, DrawTextOptions.EnableColorFont);
        c.Pop();
        float eyesIn = (float)Ease.OutCubic(Ease.Range(el, 0.05, 0.3));
        var (look, pose) = Eyes(el, isl.Cfg.ReduceMotion);
        Face.Eyes(c, a.X + 46, a.CY, eyesIn, look.X, look.Y, 1, 1, pose);
    }

    /// <summary>
    /// The eyes, this far into the hello: they open, follow the word as it's written, look up at you, and wink, once.
    /// Then they stay open, as the resting eyes they turn into. (They shut one eye like a blink and, a moment later,
    /// squeezed both into a smile until the end: a blink, then closed eyes.)
    /// </summary>
    internal static (Vector2 look, Face.Pose pose) Eyes(double el, bool still)
    {
        // awake: open a little too wide, then settle
        float wake = (float)Ease.OutCubic(Ease.Range(el, 0.12, 0.5)), wide = still ? 0 : (float)Math.Sin(Ease.Range(el, 0.3, 0.75) * Math.PI);
        // along the word, a little down at it; then up and back to you
        float at = (float)Ease.InOutSine(Ease.Range(el, 0.35, 1.9)), on = (float)(Ease.InOutSine(Ease.Range(el, 0.3, 0.6)) * (1 - Ease.InOutSine(Ease.Range(el, 1.9, 2.15))));
        // the wink: quick to shut, held long enough to be seen as one, easier to open; it hops a little with it
        float wink = (float)(Ease.OutCubic(Ease.Range(el, 2.25, 2.4)) * (1 - Ease.InOutSine(Ease.Range(el, 2.72, 2.95)))), hop = still ? 0 : (float)Math.Sin(Ease.Range(el, 2.22, 2.62) * Math.PI);
        var look = still ? default : new Vector2((1.2f + 2.6f * at) * on, 0.9f * on - 1.3f * hop);
        return (look, new Face.Pose(OpenL: wake, OpenR: wake, SizeL: 1 + 0.08f * wide + 0.07f * wink, SizeR: 1 + 0.08f * wide, SmileR: wink, Blush: 0.7f * wink));
    }
}

// ============================================================================
// Idle: the pill at rest. Eyes that blink, look at the cursor, doze, and wake.
// ============================================================================

public sealed partial class IdlePage : Page
{
    /// <summary>The eyes: what they feel, and where they look.</summary>
    public readonly Face Face = new();
    public override string Key => "idle";
    // as wide as the face in the middle and the slots either side need (the clock with the date and the weather, the
    // eyes alone); the notch a little wider, its corners flaring into the edge
    public override (float, float, float) Size(Island isl) =>
        isl.Cfg.Style == "notch" ? (RestWidth(isl) + 14, 32, 12) : (RestWidth(isl), 34, 17);

    // Eyes look at the cursor while it's near and moving. Their direction comes
    // straight from the pointer's position, so a pointer resting near the top of
    // the screen (over browser tabs, say) needs no frames at all; asking for
    // them whenever it was merely near redrew at the display's full rate, 17%
    // of a core, for as long as it sat there. The app polls the pointer cheaply
    // (CursorPollInterval) so movement is still noticed without drawing.
    double cursorX = double.NaN, cursorY, cursorMovedAt = -10;
    const double LookTail = 0.6;    // keep drawing while the gaze settles after the pointer stops

    public override bool WantsContinuousFrames(Island isl)
    {
        if (isl.Cfg.IdleFace != "eyes" || !isl.Cfg.EyesFollowCursor) return false;
        var (x, y, _) = isl.Host.Cursor();
        if (x != cursorX || y != cursorY) { cursorX = x; cursorY = y; cursorMovedAt = isl.Clock.Now; }
        return isl.Clock.Now - cursorMovedAt < LookTail && Near(isl, out _, out _);
    }

    /// <summary>How often the app should look at the pointer for these eyes: often when it's near, now and then otherwise.</summary>
    public double CursorPoll(Island isl) =>
        isl.Cfg.IdleFace != "eyes" || !isl.Cfg.EyesFollowCursor ? double.PositiveInfinity : Near(isl, out _, out _) ? 1 / 30.0 : 0.15;
    public override double AmbientInterval(Island isl)
    {
        // the clock, and the slots' time and readings, once a second
        if (isl.Cfg.IdleFace == "clock" || (SlotsMove(isl) && isl.Cfg.IdleFace != "eyes")) return 1.0;
        if (isl.Cfg.IdleFace != "eyes") return 0;
        double now = isl.Clock.Now;
        // nothing to draw until its next moment
        return Math.Clamp(Face.Next(now) - now, 1 / 45.0, SlotsMove(isl) ? 1.0 : 8);
    }

    // "Near" was 520 DIP either side and 420 below: the eyes turned and woke
    // whenever the pointer worked anywhere around the top of the screen.
    internal const float NearX = 300, NearY = 220, WakeRadius = 140;

    bool Near(Island isl, out float dx, out float dy)
    {
        var (x, y, on) = isl.Host.Cursor();
        var s = isl.Shape;
        dx = x - s.CX; dy = y - s.CY;
        return on && Math.Abs(dx) < NearX && dy < NearY;
    }

    /// <summary>
    /// The time with AM/PM (smaller, dimmer) in the middle; the slots either side (the date and the weather unless
    /// chosen otherwise) make it a lock screen at a glance. It was the time alone, which said little.
    /// </summary>
    static void ClockFace(Island isl, Canvas c, Box a, float t)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var w = isl.Clock.Wall;
        bool h24 = isl.Cfg.Use24Hour;
        string time = Paint.Clock(w, h24), ampm = h24 ? null : w.ToString("tt", inv);
        float tw = c.Measure(time, 15, FontWeight.SemiBold).w, aw = ampm == null ? 0 : c.Measure(ampm, 10, FontWeight.Bold).w;
        float x0 = a.CX - (tw + (ampm == null ? 0 : 3 + aw)) / 2;
        c.Text(time, new Box(x0, a.Y, tw + 2, a.H), 15, Col.White.A(0.95f * t), FontWeight.SemiBold);
        // AM/PM sits on the time's baseline, a size down
        if (ampm != null) c.Text(ampm, new Box(x0 + tw + 3, a.Y + 1.5f, aw + 2, a.H), 10, Col.White.A(0.5f * t), FontWeight.Bold);
    }

    public override void Draw(Island isl, Canvas c, Ux ux, Box a, float t)
    {
        double now = isl.Clock.Now;
        DrawSlot(isl, c, a, Slot(isl, true), true, t);
        DrawSlot(isl, c, a, Slot(isl, false), false, t);
        if (isl.Cfg.IdleFace == "none") return;
        if (isl.Cfg.IdleFace == "clock") { ClockFace(isl, c, a, t); return; }
        var (_, _, on) = isl.Host.Cursor();
        bool near = Near(isl, out float dx, out float dy);
        var b = isl.Svc?.Battery;
        bool worn = b is { Present: true, Percent: >= 0, OnAc: false } && b.Percent <= b.LowThreshold();
        var s = isl.Shape;
        bool over = on && Math.Abs(dx) < s.W / 2 && Math.Abs(dy) < s.H / 2 + 3;
        Face.Stroked = isl.GiveALittle;
        var (look, pose) = Face.Step(now, new Face.Senses(on, near, over, over && isl.PressedOnIt, near && !isl.PressedOnIt && isl.Host.MouseButtonDown, dx, dy, cursorMovedAt, isl.Clock.Wall.Hour, isl.Cfg.EyesFollowCursor, worn, isl.Cfg.ReduceMotion || isl.GameOnScreen));
        Face.Draw(isl, c, ux, a.CX, a.CY + 0.5f, t, look, pose);
    }
}

// ============================================================================
// Compact: the live activity at rest (media, timer, call)
// ============================================================================

public sealed class CompactPage : Page
{
    public override string Key => "compact:" + kind;
    string kind = "media";
    /// <summary>What the pill is showing: media, timer, download, update or tools.</summary>
    public string Kind => kind;

    public bool HasActivity(Island isl)
    {
        kind = Pick(isl);
        return kind != null;
    }

    internal static string Pick(Island isl)
    {
        var s = isl.Svc;
        if (s == null) return null;
        if (isl.StripOn && s.Perf != null) return "perf";
        // a song stays in the pill whatever else is on: a call, the timer or a download goes in the pill under it
        var m = s.Media?.Current;
        if (isl.Cfg.Media && MediaShown.Showing(m, isl.Clock.Now)) return "media";
        return Running(isl).FirstOrDefault();
    }

    /// <summary>The pill's size for what it shows, as when it's alone (the strip's pill under it uses it too).</summary>
    public static (float w, float h, float r) SizeFor(string kind) => kind switch
    {
        "timer" or "download" => (250, 34, 17),
        "call" or "agent" => (270, 34, 17),
        "meeting" => (300, 34, 17),
        "update" or "tools" => (270, 34, 17),
        "alert" => (360, 34, 17),
        "hud" => (250, 34, 17),
        _ => (318, 34, 17),
    };

    /// <summary>
    /// What's on besides the strip (a song, the timer, a download), drawn in its own pill under it exactly as the
    /// pill would draw it alone: the song's waveform, its pause and end signs, the timer's ring.
    /// </summary>
    public void DrawUnder(Island isl, Canvas c, Ux ux, Box a, float t, string under)
    {
        double now = isl.Clock.Now;
        // over a game it's drawn still (its waveform held, its signs set): every frame Isola draws over a game can
        // make a G-Sync screen flicker, and the song's pill redrew 40 times a second
        // over a game the song's waveform isn't there at all (held still, it read as stopped)
        if (under == "media")
        {
            if (isl.Svc.Media?.Current is not { } m) return;
            // a new song: the old one rises out as the new one rises in, as in the pill
            if (m.TrackKey != underRowFor) { if (underRowFor != null && underRowLast != null) { underRowOld = underRowLast; ux.Forget("under:swap"); } underRowFor = m.TrackKey; underRowLast = m.Snapshot(); }
            float sw = underRowOld == null ? 1 : ux.AnimFrom("under:swap", 0, 1, SpringSpec.Content);
            if (underRowOld != null && sw < 0.985f)
            {
                c.Push(null, (1 - sw) * t);
                MediaRow(isl, c, ux, a.Offset(0, -6 * sw), 1, underRowOld, now, false, signs: false, wave: false, current: false);
                c.Pop();
            }
            else underRowOld = null;
            if (sw < 0.985f) c.Push(null, sw);
            MediaRow(isl, c, ux, a.Offset(0, 6 * (1 - sw)), t, m, now, !isl.StripInGame, signs: true, wave: !isl.StripInGame);
            if (sw < 0.985f) c.Pop();
        }
        else if (under == "alert")
        {
            // the last one is still drawn as its pill goes (its words went in a frame, and an empty pill faded after them);
            // one after another, the old rises out as the new rises in
            if (isl.UnderAlert is { } al && al != alertRow)
            {
                bool follows = alertRow != null && now - alertRowAt < 0.3 && al.Key != alertRow.Key;
                alertRowOld = follows ? alertRow : null; if (follows) ux.Forget("under:alertswap");
                alertRow = al;
            }
            if (alertRow == null) return;
            alertRowAt = now;
            float sw = alertRowOld == null ? 1 : ux.AnimFrom("under:alertswap", 0, 1, SpringSpec.Content);
            if (sw >= 0.985f) { alertRowOld = null; AlertLine(isl, c, alertRow, a, t, now); return; }
            c.Push(null, (1 - sw) * t); AlertLine(isl, c, alertRowOld, a.Offset(0, -6 * sw), 1, now); c.Pop();
            c.Push(null, sw); AlertLine(isl, c, alertRow, a.Offset(0, 6 * (1 - sw)), t, now); c.Pop();
        }
        else if (under == "hud") HudLine(isl, c, a, t);
        else Activity(isl, c, under, a, t, now);
    }

    Alert alertRow, alertRowOld; double alertRowAt = double.NegativeInfinity;
    (HudKind, float, string)? hudRow;

    /// <summary>A notification over a game, in one line: its picture, who or what it's from, and its message.</summary>
    static void AlertLine(Island isl, Canvas c, Alert al, Box a, float t, double now)
    {
        // just the line: nothing on the island takes a click while the strip is up (a call is answered on the phone,
        // or once the strip has gone)
        float right = a.Right - 8;
        var ib = Box.Centered(a.X + 19, a.CY, 22, 22);
        var img = Paint.Image(c, "under:" + al.Key + al.Created, al.Image);
        if (img != null) c.Image(img, ib, t, al.Kind == "call" || al.ImageRound ? 11 : 6);
        else
        {
            var badge = Col.Legible(al.Accent, 0.22f);
            c.Fill(ib, badge.A(t), 6);
            c.Icon(al.Glyph == '\0' ? Glyph.Bell : al.Glyph, ib.CX, ib.CY, 11, Col.InkOn(badge).A(t));
        }
        string text = string.IsNullOrEmpty(al.Detail) ? al.Subtitle : App.Alerts.OneLine(al.Detail);
        var line = new Box(a.X + 38, a.Y, right - 8 - (a.X + 38), a.H);
        text = Fitting(c, al.Title, text, line.W + Canvas.LongestLine);
        float over = c.Marquee(al.Title, line, 12.5f, Col.White.A(0.92f * t), FontWeight.SemiBold, now,
            tail: string.IsNullOrEmpty(text) ? null : "  " + text, tailColor: Col.White.A(0.55f * t), once: !al.Sticky,
            // a message reads its own way, whatever letters its sender's name is in
            fromRight: string.IsNullOrEmpty(text) ? null : Canvas.IsRtl(text));
        if (over > 0 && !al.Sticky) isl.Reading(al, Canvas.LineSeconds(over) + 0.3);   // (the pill opens first)
    }

    /// <summary>The message, cut at a word with an ellipsis if there's more of it than can go past while it shows.</summary>
    internal static string Fitting(Canvas c, string title, string text, float width)
    {
        if (string.IsNullOrEmpty(text)) return text;
        float room = width - c.Measure(title, 12.5f, FontWeight.SemiBold).w, has = c.Measure("  " + text, 12.5f, FontWeight.SemiBold, 100_000).w;
        if (has <= room) return text;
        int n = Math.Clamp((int)(text.Length * Math.Max(0, room - 24) / has), 0, text.Length - 1);
        int word = text.LastIndexOf(' ', Math.Max(0, n));
        if (word > n * 0.8) n = word;
        if (n > 0 && char.IsHighSurrogate(text[n - 1])) n--;
        return text[..n].TrimEnd() + "\u2026";
    }

    /// <summary>The volume, Caps Lock or microphone, in one line under the strip.</summary>
    void HudLine(Island isl, Canvas c, Box a, float t)
    {
        if (isl.UnderHud != null) hudRow = isl.UnderHud;
        if (hudRow is not { } hud) return;   // (the last one, as its pill goes)
        var (k, v, label) = hud;
        string text; char g; var col = Col.White;
        switch (k)
        {
            case HudKind.CapsLock: text = v > 0.5f ? "Caps Lock On" : "Caps Lock Off"; g = Glyph.CapsLock; col = v > 0.5f ? Col.Hex(0x34c759) : Col.White; break;
            case HudKind.Layout: text = label ?? ""; g = Glyph.Keyboard; break;
            case HudKind.Mic: text = v > 0.5f ? "Microphone on" : "Microphone muted"; g = v > 0.5f ? Glyph.Mic : Glyph.MicOff; col = v > 0.5f ? Col.Hex(0x34c759) : Col.Hex(0xff453a); break;
            case HudKind.Mute: text = "Muted"; g = Glyph.Mute; break;
            case HudKind.Brightness: text = $"Brightness {Math.Round(v * 100)}%"; g = Glyph.Brightness; break;
            default: text = $"Volume {Math.Round(v * 100)}%"; g = v <= 0.001f ? Glyph.Mute : v < 0.34f ? Glyph.Volume1 : v < 0.67f ? Glyph.Volume2 : Glyph.Volume3; break;
        }
        c.Icon(g, a.X + 20, a.CY, 13, col.A(t));
        c.Text(text, new Box(a.X + 38, a.Y, a.W - 50, a.H), 12.5f, Col.White.A(0.9f * t), FontWeight.SemiBold);
        if (k is HudKind.Volume or HudKind.Brightness)
        {
            var track = new Box(a.Right - 74, a.CY - 2, 58, 4);
            c.Fill(track, Col.White.A(0.18f * t), 2);
            c.Fill(new Box(track.X, track.Y, Math.Max(4, track.W * v), 4), Col.White.A(t), 2);
        }
    }

    public override (float, float, float) Size(Island isl) => WithUnder(isl, kind switch
    {
        "timer" or "download" => (250, 34, 17),
        "call" or "agent" => (270, 34, 17),
        "meeting" => (300, 34, 17),
        "perf" => (PerfStrip.Width(isl), PerfStrip.H, PerfStrip.H / 2),
        "update" or "tools" => (270, 34, 17),
        _ => (318, 34, 17),
    });

    /// <summary>With a song in its own pill under it, the pill above is at least as wide (it looked like a pyramid).</summary>
    static (float, float, float) WithUnder(Island isl, (float w, float h, float r) s)
    {
        // (the strip with one or two readings is narrower than a song or a notification: it hung from nothing)
        if (s.w <= 0 || isl.UnderKind is not string kind) return s;
        // in the notch style the pill under hangs from this one by its ears (10 each side), which have to meet a flat
        // bottom, inside this one's rounded corners; in the pill style they're two pills, this one at least as wide
        float under = SizeFor(kind).w;
        return (Math.Max(s.w, isl.Cfg.Style == "notch" ? under + 2 * (Island.UnderEar + s.r) : under), s.h, s.r);
    }
    // the play sign fades on a clock, not a spring: frames until it's gone
    public override bool WantsContinuousFrames(Island isl) => isl.Clock.Now - isl.PlaySignAt < PlaySignFor + 0.1;
    public override double AmbientInterval(Island isl)
    {
        if (kind is "timer" or "call") return 0.5;
        if (kind == "perf")
        {
            // the strip itself is drawn when a sample comes (once a second); the pill under it as it would be alone
            string under = PerfStrip.Stacked(isl);
            if (isl.StripInGame) return under is "timer" or "media" ? 1.0 : 0;   // once a second over a game (see DrawUnder)
            if (under == "media") { var sm = isl.Svc?.Media?.Current; return sm != null && sm.Playing && isl.Cfg.MediaWaveform ? 1 / 30.0 : 0; }
            return under == "timer" ? 0.5 : under is "download" or "update" or "tools" ? 1 / 30.0 : 0;
        }
        if (kind is "download" or "update" or "tools") return 1 / 30.0;
        var m = isl.Svc?.Media?.Current;
        return m != null && m.Playing ? (isl.Cfg.MediaWaveform ? 1 / 30.0 : 1.0) : 0;   // the waveform, or the fill's progress
    }

    public override void Draw(Island isl, Canvas c, Ux ux, Box a, float t)
    {
        double now = isl.Clock.Now;
        if (kind == "perf") { PerfStrip.Draw(isl, c, a, t); return; }
        if (kind != "media") { Activity(isl, c, kind, a, t, now); return; }
        var m = isl.Svc.Media.Current;
        if (m == null) return;
        // another app's media crossfades in: the old row drifts up and out as the new one rises in
        // a new song or another app: the old row fades as the new one rises in (a song change just swapped the text)
        if (m.TrackKey != rowFor) { if (rowFor != null && rowLast != null) { rowOld = rowLast; ux.Forget("compact:swap"); } rowFor = m.TrackKey; rowLast = m.Snapshot(); }
        float sw = rowOld == null ? 1 : ux.AnimFrom("compact:swap", 0, 1, SpringSpec.Content);
        if (rowOld != null && sw < 0.985f)
        {
            c.Push(null, (1 - sw) * t);
            MediaRow(isl, c, ux, a.Offset(0, -6 * sw), 1, rowOld, now, false, current: false);
            c.Pop();
        }
        else rowOld = null;
        if (sw < 0.985f) c.Push(null, sw);
        MediaRow(isl, c, ux, a.Offset(0, 6 * (1 - sw)), t, m, now, true);
        if (sw < 0.985f) c.Pop();
    }

    /// <summary>
    /// What's running besides the media, in the order the pill would pick them: a timer, an update, downloads,
    /// tools being fetched. The hover card and the open island list them under what they show.
    /// </summary>
    /// <summary>The timer's pill is up: a countdown (a timer, a focus session or a break) or the stopwatch.</summary>
    public static bool TimerOn(Services.Hub s) => s.Timer?.Running == true || s.Stopwatch?.Running == true;

    public static List<string> Running(Island isl)
    {
        var s = isl.Svc; var l = new List<string>();
        if (s == null) return l;
        if (isl.Cfg.AppCalls && s.Calls?.Current != null) l.Add("call");
        // the timer was just asked for; the meeting has notices of its own (a timer set minutes before one was out of sight)
        if (TimerOn(s)) l.Add("timer");
        if (isl.Cfg.Calendar && s.Calendar?.Soon(isl.Clock.Wall) != null) l.Add("meeting");
        if (isl.Cfg.AgentNotices && s.Agents?.WorkingCount(isl.Clock.Now) > 0) l.Add("agent");
        if (s.Updates?.Phase != null) l.Add("update");
        if ((isl.Cfg.Downloads || isl.Cfg.BrowserDownloads) && s.Downloads?.ActiveCount > 0) l.Add("download");
        if (isl.Cfg.Downloads && s.Tools?.Fetching != null) l.Add("tools");
        return l;
    }

    /// <summary>The stopwatch as the pill's row: its icon (there's no end for a ring to fill towards), its time, pause and reset.</summary>
    static void StopwatchRow(Island isl, Canvas c, Box a, float t, double now, Ux ux, Services.LapTimer sw)
    {
        double el = sw.Elapsed(now);
        var col = sw.Paused ? Col.White.A(0.55f) : Col.Hex(0x64d2ff);
        c.Icon(Glyph.Timer, a.X + 19, a.CY, 16, col.A(t));
        c.Text(sw.Paused ? "Paused" : "Stopwatch", new Box(a.X + 36, a.Y, 90, a.H), 12.5f, Col.White.A(0.75f * t), FontWeight.SemiBold);
        float timeRight = a.Right - 14;
        if (ux != null)
        {
            var stop = Box.Centered(a.Right - 18, a.CY, 26, 26);
            var pp = Box.Centered(a.Right - 18 - ux.Apart(32), a.CY, 26, 26);
            ux.Add("act:sw:pp", pp.Inset(-5), () => { sw.PauseResume(); isl.Host.RequestFrame(); }, 18).Tooltip = sw.Paused ? "Resume" : "Pause";
            ux.Add("act:sw:stop", stop.Inset(-5), () => { sw.Reset(); isl.ActivityChanged(); }, 18).Tooltip = "Reset the stopwatch";
            float hp = ux.HoverT("act:sw:pp"), hs = ux.HoverT("act:sw:stop");
            c.Fill(pp, Col.White.A((0.1f + 0.1f * hp) * t), 13);
            c.Fill(stop, Col.White.A((0.1f + 0.1f * hs) * t), 13);
            var ic = Col.White.A(0.9f * t);
            if (sw.Paused) c.PlayShape(pp.CX + 0.5f, pp.CY, 10, ic);
            else { c.Fill(new Box(pp.CX - 3.8f, pp.CY - 5, 2.8f, 10), ic, 1.4f); c.Fill(new Box(pp.CX + 1, pp.CY - 5, 2.8f, 10), ic, 1.4f); }
            c.Icon(Glyph.Close, stop.CX, stop.CY, 9, ic);
            timeRight = pp.X - 10;
        }
        c.Text(Services.LapTimer.Format(el, false), new Box(timeRight - 78, a.Y, 78, a.H), 14, col.A(t), FontWeight.SemiBold, HAlign.Right);
    }

    /// <summary>One running thing as a row: a ring that fills or empties (a spinner while it waits), its name, and how far along.</summary>
    /// <param name="ux">given where its buttons can be used (the rows under the open or hovered island)</param>
    public static void Activity(Island isl, Canvas c, string kind, Box a, float t, double now, Ux ux = null)
    {
        if (kind == "call") { CallRow(isl, c, a, t, now, ux); return; }
        if (kind == "timer" && isl.Svc.Timer?.Running != true && isl.Svc.Stopwatch is { Running: true } sw) { StopwatchRow(isl, c, a, t, now, ux, sw); return; }
        if (kind == "timer")
        {
            var tm = isl.Svc.Timer;
            float left = 1 - (float)tm.Fraction(now);
            var col = tm.Paused ? Col.White.A(0.55f) : tm.Phase == "focus" ? Alerts.FocusColor : tm.Phase == "break" ? Alerts.BreakColor : Col.Hex(0xff9f0a);
            // the ring empties as the time runs down, as in the Timer tab
            c.Ring(a.X + 19, a.CY, 9, col.A(0.25f * t), 2.6f);
            c.Arc(a.X + 19, a.CY, 9, 0, MathF.PI * 2 * Math.Max(0.001f, left), col.A(t), 2.6f);
            string what = tm.Phase switch { "focus" => "Focus", "break" => "Break", _ => "Timer" };
            c.Text(tm.Paused ? "Paused" : what, new Box(a.X + 36, a.Y, 80, a.H), 12.5f, Col.White.A(0.75f * t), FontWeight.SemiBold);
            float timeRight = a.Right - 14;
            if (ux != null)
            {
                // pause or resume, and cancel, right on the row: no trip to the Timer tab
                var stop = Box.Centered(a.Right - 18, a.CY, 26, 26);
                var pp = Box.Centered(a.Right - 18 - ux.Apart(32), a.CY, 26, 26);
                ux.Add("act:timer:pp", pp.Inset(-5), () => { tm.PauseResume(); isl.Host.RequestFrame(); }, 18).Tooltip = tm.Paused ? "Resume" : "Pause";
                ux.Add("act:timer:stop", stop.Inset(-5), () => { tm.Cancel(); isl.ActivityChanged(); }, 18).Tooltip = "Cancel the timer";
                float hp = ux.HoverT("act:timer:pp"), hs = ux.HoverT("act:timer:stop");
                c.Fill(pp, Col.White.A((0.1f + 0.1f * hp) * t), 13);
                c.Fill(stop, Col.White.A((0.1f + 0.1f * hs) * t), 13);
                var ic = Col.White.A(0.9f * t);
                if (tm.Paused) c.PlayShape(pp.CX + 0.5f, pp.CY, 10, ic);
                else { c.Fill(new Box(pp.CX - 3.8f, pp.CY - 5, 2.8f, 10), ic, 1.4f); c.Fill(new Box(pp.CX + 1, pp.CY - 5, 2.8f, 10), ic, 1.4f); }
                c.Icon(Glyph.Close, stop.CX, stop.CY, 9, ic);
                timeRight = pp.X - 10;
            }
            c.Text(Paint.Time(tm.Remaining(now)), new Box(timeRight - 78, a.Y, 78, a.H), 14, col.A(t), FontWeight.SemiBold, HAlign.Right);
            return;
        }
        if (kind == "meeting" && isl.Svc.Calendar?.Soon(isl.Clock.Wall) is { } mt)
        {
            // a meeting about to start, or just started: its name, how soon, and Join when it has a link
            var col = DashboardPage.CalendarColor;
            var wall = isl.Clock.Wall;
            c.Icon(Glyph.Calendar, a.X + 19, a.CY, 13, col.A(t));
            double mins = (mt.Start - wall).TotalMinutes;
            string when = mins > 0.5 ? $"in {Math.Ceiling(mins - 0.01):0} min" : "now";
            float right = a.Right - 14;
            if (ux != null && mt.Join != null)
            {
                var jb = new Box(a.Right - 62, a.CY - 11, 54, 22);
                ux.Pill("act:meeting:join", jb, "Join", () => isl.Join(mt.Join), col, '\0', mins <= 0.5, 11);
                right = jb.X - 8;
            }
            float ww = c.Measure(when, 12.5f, FontWeight.SemiBold).w;
            c.Text(when, new Box(right - ww, a.Y, ww, a.H), 12.5f, (mins <= 0.5 ? col : Col.White).A((mins <= 0.5 ? 1f : 0.6f) * t), FontWeight.SemiBold, HAlign.Right);
            c.Text(mt.Title, new Box(a.X + 36, a.Y, right - ww - 10 - (a.X + 36), a.H), 12.5f, Col.White.A(0.8f * t), FontWeight.SemiBold);
            return;
        }
        if (kind == "agent")
        {
            var working = isl.Svc.Agents.Working(now);
            if (working.Count == 0) return;
            var first = working[0];
            // something AI at work: its sparkle drifts through the hues instead of a spinner
            float ph = (float)(now / 2.5 % Alerts.AgentHues.Length);
            int h0 = (int)ph % Alerts.AgentHues.Length;   // float rounding can land on the length itself
            var col = Col.Mix(Alerts.AgentHues[h0], Alerts.AgentHues[(h0 + 1) % Alerts.AgentHues.Length], (float)Ease.InOutSine(ph - h0));
            float pulse = 0.5f + 0.5f * MathF.Sin((float)now * 2.4f);
            c.Fill(Box.Centered(a.X + 19, a.CY, 22, 22), col.A((0.10f + 0.08f * pulse) * t), 11);
            c.Icon(Glyph.Sparkle, a.X + 19, a.CY, 13, col.A(t));
            string label = working.Count > 1 ? $"{working.Count} agents working"
                : first.Agent + (string.IsNullOrEmpty(first.Project) ? "" : " \u00b7 " + first.Project);
            c.Text(label, new Box(a.X + 36, a.Y, a.W - 36 - 64, a.H), 12.5f, Col.White.A(0.75f * t), FontWeight.SemiBold);
            c.Text(Paint.Time(now - first.Since), new Box(a.Right - 64, a.Y, 50, a.H), 14, Col.White.A(0.6f * t), FontWeight.SemiBold, HAlign.Right);
            return;
        }
        if (kind is "update" or "tools")
        {
            // an update or a tool on its way down: a ring that fills, then a spinner while it installs
            var green = Col.Hex(0x34c759);
            string label; double prog;
            if (kind == "update")
            {
                var u = isl.Svc.Updates;
                string v = u.Incoming == null ? "" : " v" + Services.Updater.Short(u.Incoming);
                label = u.Phase == "installing" ? "Installing" + v : "Updating to" + v;
                prog = u.Phase == "installing" ? -1 : u.Progress;
            }
            else
            {
                var tl = isl.Svc.Tools;
                label = (tl.FetchingUpdate ? "Updating " : "Getting ") + tl.Fetching;
                prog = tl.Progress;
            }
            float pr = isl.Ux.Anim("compact:" + kind, Math.Max(0, prog), SpringSpec.Smooth);
            if (prog <= 0.001) Paint.Spinner(c, a.X + 19, a.CY, 18, Col.White.A(0.8f), now, t);
            else
            {
                c.Ring(a.X + 19, a.CY, 9, green.A(0.25f * t), 2.6f);
                c.Arc(a.X + 19, a.CY, 9, 0, MathF.PI * 2 * Math.Max(0.001f, pr), green.A(t), 2.6f);
            }
            c.Text(label, new Box(a.X + 36, a.Y, a.W - 36 - 56, a.H), 12.5f, Col.White.A(0.75f * t), FontWeight.SemiBold);
            if (prog > 0.001) c.Text($"{pr * 100:0}%", new Box(a.Right - 62, a.Y, 48, a.H), 14, green.A(t), FontWeight.SemiBold, HAlign.Right);
            return;
        }
        if (kind == "download")
        {
            var dl = isl.Svc.Downloads;
            var j = dl.Current;
            var blue = Col.Hex(0x0a84ff);
            float pr = isl.Ux.Anim("compact:dl", dl.Overall, SpringSpec.Smooth);
            bool waiting = j == null || j.State != "running" || j.Progress <= 0.001;
            // a ring that fills as it downloads, like the timer's that empties
            if (waiting) Paint.Spinner(c, a.X + 19, a.CY, 18, Col.White.A(0.8f), now, t);
            else
            {
                c.Ring(a.X + 19, a.CY, 9, blue.A(0.25f * t), 2.6f);
                c.Arc(a.X + 19, a.CY, 9, 0, MathF.PI * 2 * Math.Max(0.001f, pr), blue.A(t), 2.6f);
            }
            // what it's doing, not just "Downloading": the step while it gets ready, then the size and speed
            double speed = dl.ShownSpeed;   // all of them together; steady: a few seconds' average, changed once a second
            string label = DownloadLabel(j, dl.ActiveCount, speed);
            c.Text(label, new Box(a.X + 36, a.Y, a.W - 36 - (waiting ? 14 : 60), a.H), 12.5f, Col.White.A(0.75f * t), FontWeight.SemiBold);
            if (!waiting) c.Text($"{pr * 100:0}%", new Box(a.Right - 62, a.Y, 48, a.H), 14, blue.A(t), FontWeight.SemiBold, HAlign.Right);
            return;
        }
    }

    /// <summary>
    /// A call in an app: the microphone (green while it hears you, red and crossed out when muted), the app, and how
    /// long the call has gone. Where buttons can be used, the microphone is one: it mutes every app at once.
    /// </summary>
    /// <summary>
    /// The download pill's words: the step while it gets ready ("Opening TikTok", "Starting 1080p"), then what's
    /// coming down and how fast ("1080p · 4.2 MB/s", "Audio · 300 KB/s"), then the finishing steps ("Merging"); with
    /// more than one going, how many first.
    /// </summary>
    internal static string DownloadLabel(DownloadJob j, int active, double speed)
    {
        string s;
        if (j == null) s = "Starting";
        // a browser's: its name and how fast (its whole size isn't known, so there's no percentage)
        else if (j.Kind == "browser") s = speed >= 1000 ? $"{j.Title} · {DashboardPage.Size((long)speed)}/s" : j.Title;
        else if (j.State != "running" || j.Progress <= 0.001 || !j.Stage.StartsWith("Downloading", StringComparison.Ordinal)) s = j.Stage;
        else
        {
            string what = j.Kind == "audio" || j.Stage == "Downloading audio" ? "Audio" : j.Height > 0 ? $"{j.Height}p" : "Video";
            s = speed >= 1000 ? $"{what} · {DashboardPage.Size((long)speed)}/s" : what;
        }
        return active > 1 ? $"{active} · {s}" : s;
    }

    /// <summary>The call row's microphone pressed: muted or back on for every app, and shown at once.</summary>
    internal static void ToggleCallMute(Island isl)
    {
        var calls = isl.Svc.Calls;
        if (calls == null) return;
        bool want = !calls.MicMuted;
        if (isl.Svc.MuteMic?.Invoke(want) == true) calls.SetMutedNow(want);
        isl.Host.RequestFrame();
    }

    static void CallRow(Island isl, Canvas c, Box a, float t, double now, Ux ux)
    {
        var call = isl.Svc.Calls.Current ?? isl.Svc.Calls.Last;   // just ended: still drawn as it slides away
        if (call == null) return;
        bool muted = isl.Svc.Calls.MicMuted;
        var col = muted ? Col.Hex(0xff453a) : Col.Hex(0x34c759);
        var mic = Box.Centered(a.X + 19, a.CY, 26, 26);
        if (ux != null)
        {
            ux.Add("act:call:mute", mic.Inset(-6), () => ToggleCallMute(isl), 18).Tooltip = muted ? "Unmute the microphone" : "Mute the microphone";
            float hv = ux.HoverT("act:call:mute"), pr = ux.PressT("act:call:mute");
            mic = mic.Scale(1 - 0.03f * pr);
            c.Fill(mic, col.A((0.18f + 0.1f * hv) * t), mic.H / 2);
        }
        else c.Fill(mic, col.A(0.18f * t), mic.H / 2);
        c.Icon(muted ? Glyph.MicOff : Glyph.Mic, mic.CX, mic.CY, 12, col.A(t));
        string label = muted ? "Muted" : call.App;
        c.Text(label, new Box(a.X + 38, a.Y, a.W - 38 - 70, a.H), 12.5f, (muted ? col : Col.White).A(0.8f * t), FontWeight.SemiBold);
        c.Text(Paint.Time(now - call.Started), new Box(a.Right - 82, a.Y, 68, a.H), 14, Col.White.A(0.9f * t), FontWeight.SemiBold, HAlign.Right);
    }

    /// <summary>Running things as rows under a card, each in a soft lozenge.</summary>
    public static void ActivityRows(Island isl, Canvas c, Ux ux, IReadOnlyList<string> kinds, Box area, float t)
    {
        float y = area.Y;
        foreach (var k in kinds)
        {
            var row = new Box(area.X, y, area.W, ActivityRowH - 6);
            c.Fill(row, Col.White.A(0.06f * t), row.H / 2);
            Activity(isl, c, k, row.Inset(2, 0), t, isl.Clock.Now, ux);
            y += ActivityRowH;
        }
    }
    public const float ActivityRowH = 40;

    string rowFor; MediaInfo rowLast, rowOld;
    string underRowFor; MediaInfo underRowLast, underRowOld;

    string fillFor; double fillSince, fillStamp;
    // the fill as last drawn: where the song was (fillPrev, at fillPrevAt) and where the fill stood (fillShown); a
    // seek eases from there (fillOff, the gap closing), a restart fades the old fill out where it stood (fillGhost)
    float fillPrev = -1, fillShown, fillOff, fillGhost = -1; double fillPrevAt;

    /// <summary>
    /// What the progress fill shows this frame: where the song is, except that a seek slides there (the gap closes
    /// on a spring) instead of jumping, and a new song or a restart fades in from the start (the old fill fading out
    /// where it stood) instead of sweeping back across the island. Playing on, it follows the song exactly, so it
    /// asks for no frames of its own. Over a game with transitions off, Ux snaps every spring: it jumps.
    /// </summary>
    internal (float at, float alpha, float ghost, float ghostAlpha) FillMotion(Ux ux, MediaInfo m, float f, double now)
    {
        if (m.TrackKey != fillFor)
        {
            // a new song: its fill fades in from the start, once its own position has come (until then the
            // session still reports the last song's)
            bool first = fillFor == null;
            // (the first song seen has nothing before it to be confused with)
            fillFor = m.TrackKey; fillSince = now; fillStamp = first ? double.MinValue : m.PositionStamp;
            fillPrev = -1; fillOff = 0; ux.Forget("fill:off"); ux.Forget("fill:ghost"); fillGhost = -1;
            if (!first) ux.Forget("fill:in");
        }
        bool fresh = m.PositionStamp > fillStamp || m.Position < 3 || now - fillSince > 2;
        if (!fresh) { fillPrev = -1; return (0, 0, -1, 0); }
        if (fillPrev >= 0)
        {
            float expect = m.Playing ? (float)((now - fillPrevAt) / m.Duration) : 0;
            float jump = f - fillPrev - expect;
            if (Math.Abs(jump) > Math.Max(0.004f, 0.75f / (float)m.Duration))
            {
                if (f < 0.03f && fillShown > 0.06f)
                {
                    // back to the start (restart, or the next play of the same song): no sweep back
                    fillGhost = fillShown; ux.Forget("fill:ghost"); ux.Forget("fill:in");
                    fillOff = 0; ux.Forget("fill:off");
                }
                else { fillOff = fillShown - f; ux.Forget("fill:off"); }
            }
        }
        fillPrev = f; fillPrevAt = now;
        float off = fillOff == 0 ? 0 : ux.AnimFrom("fill:off", fillOff, 0, SpringSpec.Content);
        if (Math.Abs(off) < 0.0005f) fillOff = 0;
        fillShown = Math.Clamp(f + off, 0, 1);
        float alpha = ux.AnimFrom("fill:in", 0, 1, SpringSpec.Content);
        float ga = 0;
        if (fillGhost >= 0) { ga = ux.AnimFrom("fill:ghost", 1, 0, SpringSpec.Content); if (ga < 0.01f) fillGhost = -1; }
        return (fillShown, alpha, fillGhost, ga);
    }

    /// <summary>
    /// How far along the song is, as a wash of its cover's color across the shape: faint at the start, strongest just
    /// behind where it's got to, then feathered out over a few dozen pixels. A flat block with a hard edge read as the
    /// island half filled and half left black, as if something had broken.
    /// </summary>
    internal static void ProgressFill(Canvas c, Box s, Box a, float f, Color4 tint, float t)
    {
        float x0 = s.X - 1, w = s.W + 2, head = x0 + w * f;
        float feather = Math.Min(44, w * 0.16f);
        float end = Math.Min(head + feather / 2, x0 + w + feather / 2), span = end - x0;
        float full = Math.Clamp((head - feather / 2 - x0) / span, 0, 1);
        using var br = c.Linear(new System.Numerics.Vector2(x0, 0), new System.Numerics.Vector2(end, 0),
            (0, tint.A(0.11f * t)), (full, tint.A(0.19f * t)), (1, tint.A(0)));
        c.Fill(new Box(x0, Math.Min(s.Y, a.Y) - 40, span, Math.Max(s.H, a.H) + 80), br);
    }
    void MediaRow(Island isl, Canvas c, Ux ux, Box a, float t, MediaInfo m, double now, bool live, bool signs = false, bool wave = true, bool current = true)
    {
        // how far along it is: a faint fill in the cover's own color from the left, behind everything (the island's
        // shape clips it, so it follows the notch's or the pill's corners)
        if (m.Duration > 1)
        {
            float f = (float)Math.Clamp(m.LivePosition(now) / m.Duration, 0, 1);
            var tint = Paint.MediaAccent(isl, m);
            // edge to edge of the shape (its ears too), however much of it the row's own box covers
            var s = isl.RowShape.W > 1 ? isl.RowShape : a;
            // the last song's row, rising out as the new one comes in, keeps its own fill as it was
            if (!current) { if (f > 0.002f) ProgressFill(c, s, a, f, tint, t); }
            else
            {
                var (at, alpha, ghost, ga) = FillMotion(ux, m, f, now);
                if (ghost > 0.002f && ga > 0.01f) ProgressFill(c, s, a, ghost, tint, t * ga);
                if (at > 0.002f && alpha > 0.01f) ProgressFill(c, s, a, at, tint, t * alpha);
            }
        }
        // a track change gives the artwork a little hop
        float bump = isl.Ux.Anim("trackbump", 0, SpringSpec.Wobbly);
        var art = Box.Centered(a.X + 19, a.CY, 22, 22).Scale(1 + 0.25f * bump);
        Paint.Art(c, m, art, 6, t);
        var accent = Paint.MediaAccent(isl, m);
        string artist = MediaInfo.MainArtist(m.Artist);
        c.Marquee(m.Title, new Box(a.X + 38, a.Y, a.W - 38 - (wave ? 48 : 16), a.H), 12.5f, Col.White.A(0.9f * t), FontWeight.Medium, now,
            tail: string.IsNullOrEmpty(artist) ? null : " - " + artist, tailColor: Col.White.A(0.48f * t));
        if (!wave) { if (live || signs) PlaybackSign(isl, c, ux, a, m, t, now); return; }
        var md = isl.Svc.Media;
        float lvl = live ? md.Loudness : 0;   // read first: it notes whether sound is flowing (against the song's own peak)
        float alive = live ? ux.Anim("wave:compact", m.Playing && md.Sounding ? 1 : 0, SpringSpec.Smooth) : 0;
        Paint.Waveform(c, new Box(a.Right - 38, a.CY - 8, 22, 16), lvl, alive, now, accent.A(t), 5, live ? md.Spectrum : null);
        if (live || signs) PlaybackSign(isl, c, ux, a, m, t, now);
    }

    // ---- paused, playing again, ended: a faint sign over the pill ----
    /// <summary>How long the play sign shows when the media plays again: it holds a beat, then fades.</summary>
    internal const double PlaySignFor = 1.1;

    /// <summary>
    /// Which sign the pill shows: pause while paused part way, a check once it has ended, and for a moment after
    /// it plays again (<paramref name="playedAt"/>) a play sign that holds, then fades. 0 to 1 each.
    /// </summary>
    internal static (float pause, float play, float end) Signs(MediaInfo m, double now, double playedAt)
    {
        if (m == null) return (0, 0, 0);
        bool ended = m.Ended && !m.Playing;
        double since = now - playedAt;
        float play = m.Playing && since < PlaySignFor ? 1 - (float)Ease.InOutSine(Ease.Range(since, 0.35, PlaySignFor)) : 0;
        return (!m.Playing && !ended ? 1 : 0, play, ended ? 1 : 0);
    }

    /// <summary>
    /// Paused, the pill dims and a faint pause sign sits over it; played again, a play sign shows and fades;
    /// ended, a check stays until the island lets the media go. The signs ease in and out and blur into each
    /// other as they swap.
    /// </summary>
    void PlaybackSign(Island isl, Canvas c, Ux ux, Box a, MediaInfo m, float t, double now)
    {
        var (pause, play, end) = Signs(m, now, isl.PlaySignAt);
        // the row coming back (after a notification, say): the song first, then its sign eases in over it, as when it's
        // paused. The sign came in whole with the row and looked slapped on. With transitions off, all in one frame
        bool eases = !c.StillText;
        if (eases && t < 0.75f && float.IsNaN(ux.AnimValue("sign:pause"))) return;
        float From(string key, float to) => eases ? ux.AnimFrom(key, 0, to, SpringSpec.Smooth) : ux.Anim(key, to, SpringSpec.Smooth);
        float PauseSign = From("sign:pause", pause), EndSign = From("sign:end", end), PlaySign = play;
        float dim = Math.Max(Math.Max(PauseSign, EndSign), PlaySign * 0.75f);
        if (dim < 0.01f) return;
        // the pill dims, all of it (its shape clips the dimming: a rounded box of its own left the edges and the
        // notch's ears lit around it), and a soft dark disc keeps the sign apart from the title under it
        var s = isl.RowShape.W > 1 ? isl.RowShape : a;
        c.Fill(new Box(s.X - 1, Math.Min(s.Y, a.Y) - 40, s.W + 2, Math.Max(s.H, a.H) + 80), Col.Black.A(0.55f * dim * t));
        c.Blurred(6, () => c.Fill(Box.Centered(a.CX, a.CY, 30, 30), Col.Black.A(0.55f * dim * t), 15));
        var grey = Col.Hex(0xd1d1d6).A(0.8f * t);
        float cx = a.CX, cy = a.CY;
        // playing again takes over from the pause sign at once (it waited for the pause sign to fade, and never showed)
        float pauseK = PauseSign * (1 - PlaySign) * (1 - EndSign), playK = PlaySign, endK = EndSign;
        void Sign(float k, Action draw) { if (k >= 0.01f) c.Blurred(4 * (1 - k), draw, k); }
        Sign(pauseK, () => { c.Fill(new Box(cx - 5, cy - 6.5f, 3.6f, 13), grey, 1.8f); c.Fill(new Box(cx + 1.4f, cy - 6.5f, 3.6f, 13), grey, 1.8f); });
        Sign(playK, () => c.PlayShape(cx + 0.5f, cy, 13, grey));
        Sign(endK, () => c.Icon(Glyph.Check, cx, cy, 14, grey));
    }
}

// ============================================================================
// Peek: hovering. Media with controls, or a glance at the time and weather.
// ============================================================================

public sealed class PeekPage : Page
{
    public override string Key => "peek:" + (HasMedia(null) ? "media" : "glance");
    Island last;
    readonly LyricsView peekLyrics = new("lyr:peek");
    bool peekShowing;
    /// <summary>The lyrics' room under the card, with the visualizer's below them when nothing runs underneath.</summary>
    float PeekLyricsRoom(Island isl) { float h = peekLyrics.Target(isl, isl.Svc.Media.Current, false); return h > 0 ? h + (CompactPage.Running(isl).Count == 0 && isl.VisualizerRoom ? LyricsView.BarsPad : 0) : 0; }
    public override bool WantsContinuousFrames(Island isl) => HasMedia(isl) && LyricsView.Moving(isl, isl.Svc.Media.Current);
    bool HasMedia(Island isl)
    {
        isl ??= last;
        var m = isl?.Svc?.Media?.Current;
        return isl != null && isl.Cfg.Media && m != null && !string.IsNullOrEmpty(m.Title);
    }
    /// <summary>The media card's height in the hover view: the cover, a gap, the seek bar, the buttons.</summary>
    internal const float CardH = 194;

    public override (float, float, float) Size(Island isl)
    {
        last = isl;
        float rows = CompactPage.Running(isl).Count * CompactPage.ActivityRowH;   // what's running, under the card
        return HasMedia(isl) ? (440, CardH + StatusRoom(isl) + rows + PeekLyricsRoom(isl), 40) : (380, 96 + (GlanceInsight(isl) != null ? InsightH : 0) + rows, 34);
    }
    /// <summary>The status row above the song's card (none over the glance: its big clock, date and battery say it).</summary>
    float StatusRoom(Island isl) => HasMedia(isl) && Paint.StatusRowOn(isl) ? Paint.StatusRowH : 0;
    public override double AmbientInterval(Island isl) => CompactPage.Running(isl).Count > 0 ? 1 / 30.0 : HasMedia(isl) ? (isl.Svc.Media.Current.Playing ? 1 / 30.0 : 0.5) : 1.0;

    public override void Draw(Island isl, Canvas c, Ux ux, Box a, float t)
    {
        last = isl;
        // a download, timer, update or tools running shows here too, under the song (it was only in the pill)
        var running = CompactPage.Running(isl);
        float rows = running.Count * CompactPage.ActivityRowH;
        // the card at its natural height (CardH less what's around it right now); the lyrics get the rest above the rows
        float lyrT = HasMedia(isl) ? PeekLyricsRoom(isl) : 0;
        // (around it as laid out, at the island's target: against its moving height the card shrank as the island did,
        // and the buttons rose and came back down on every skip to a song without lyrics)
        float sr = StatusRoom(isl);
        if (sr > 0) Paint.StatusRow(isl, c, ux, new Box(a.X + 26, a.Y + 10, a.W - 52, sr), Paint.Trail(t, 0), "peek:status");
        float topH = HasMedia(isl) ? CardH - (isl.CurrentHeight + isl.HeightToGo - a.H) : a.H - rows;
        float lyrH = HasMedia(isl) && (lyrT > 0 || peekShowing) ? Math.Max(0, a.H - isl.HeightToGo - rows - topH - sr) : 0;
        peekShowing = lyrH > 1;
        var top = new Box(a.X, a.Y + sr, a.W, Math.Min(a.H - rows - sr, HasMedia(isl) ? topH : a.H - rows));
        if (HasMedia(isl)) MediaCard(isl, c, ux, top, t, false);
        else Glance(isl, c, ux, top, t);
        // the lyrics under the card's buttons, above what's running
        float pad = lyrT > 0 && running.Count == 0 && isl.VisualizerRoom ? LyricsView.BarsPad : 0;
        if (HasMedia(isl)) peekLyrics.Draw(isl, c, ux, new Box(a.X + 24, top.Bottom - 8, a.W - 48, Math.Max(0, lyrH - 4 - pad)), isl.Svc.Media.Current, t, false);
        if (rows > 0) CompactPage.ActivityRows(isl, c, ux, running, new Box(a.X + 16, top.Bottom - 4 + lyrH, a.W - 32, rows), t);
    }

    const float InsightH = 26;

    /// <summary>
    /// On Auto, the computer struggling (an app taking most of the processor, memory or the Windows drive nearly full,
    /// a card running hot) says so under the glance, in the System tab's words: the most pressing thing only.
    /// </summary>
    internal static (string text, string kind)? GlanceInsight(Island isl)
    {
        if (isl?.Cfg.HoverShows != "auto" || isl.Svc?.Perf is not { Level: not PerfLevel.Off, Now: { } s }) return null;
        var said = DashboardPage.Insights(s);
        return said.Count > 0 ? said[0] : null;
    }

    /// <summary>"System": how busy the processor, memory and graphics card are, as rings where the weather would be.</summary>
    static void SystemGlance(Island isl, Canvas c, Box a, PerfSample s, float t)
    {
        var rings = new List<(string label, double v, Color4 col)> { ("CPU", s.Cpu, DashboardPage.CpuColor), ("RAM", s.Ram, DashboardPage.RamColor) };
        if (!double.IsNaN(s.Gpu)) rings.Add(("GPU", s.Gpu, DashboardPage.GpuColor));
        const float R = 15, Step = 54;
        float cx = a.Right - 24 - R - 4 - (rings.Count - 1) * Step;
        foreach (var (label, v, col) in rings)
        {
            c.Ring(cx, a.Y + 38, R, Col.White.A(0.16f * t), 3);
            if (v > 0) c.Arc(cx, a.Y + 38, R, 0, MathF.PI * 2 * (float)Math.Clamp(v, 0, 1), col.A(t), 3);
            c.Text(double.IsNaN(v) ? "--" : $"{v * 100:0}", Box.Centered(cx, a.Y + 38, R * 2.4f, R * 2), R * 0.72f, Col.White.A(0.92f * t), FontWeight.SemiBold, HAlign.Center);
            c.Text(label, Box.Centered(cx, a.Y + 66, 40, 16), 10.5f, Col.White.A(0.5f * t), FontWeight.Medium, HAlign.Center);
            cx += Step;
        }
    }

    static void Glance(Island isl, Canvas c, Ux ux, Box a, float t)
    {
        var w = isl.Clock.Wall;
        string date = Dates.WithWeekday(w, false, false);
        string clock = Paint.Clock(w, isl.Cfg.Use24Hour), mer = Paint.Meridiem(w, isl.Cfg.Use24Hour);
        c.Text(clock, new Box(a.X + 24, a.Y + 14, 150, 44), 34, Col.White.A(t), FontWeight.SemiBold, HAlign.Left, VAlign.Top);
        // AM or PM beside the digits on a 12-hour clock, smaller and dimmer, on their baseline
        float clockW = c.Measure(clock, 34, FontWeight.SemiBold).w, mw = mer.Length > 0 ? c.Measure(mer, 15, FontWeight.SemiBold).w + 5 : 0;
        if (mer.Length > 0) c.Text(mer, new Box(a.X + 24 + clockW + 5, a.Y + 14 + 34 * 0.95f - 15 * 0.95f, 60, 20), 15, Col.White.A(0.6f * t), FontWeight.SemiBold, HAlign.Left, VAlign.Top);
        // the time zone on hovering the clock or the date, as in the status row
        ux.Add("peek:time", new Box(a.X + 20, a.Y + 14, Math.Max(clockW + mw, c.Measure(date, 12.5f, FontWeight.Medium).w) + 12, 64), () => { }, 8, CursorKind.Arrow).Tooltip =
            Paint.ZoneText(TimeZoneInfo.Local, w);
        c.Text(date, new Box(a.X + 26, a.Y + 56 + 4 * (1 - Paint.Trail(t, 1)), 200, 20), 12.5f, Col.White.A(0.6f * Paint.Trail(t, 1)), FontWeight.Medium);
        // the computer struggling (Auto): one line under the clock, its dot in the reading's color, trailing in last
        if (GlanceInsight(isl) is { } line)
        {
            float lt = Paint.Trail(t, 2);
            var row = new Box(a.X + 26, a.Y + 86 + 4 * (1 - lt), a.W - 52, 18);
            c.Circle(row.X + 3, row.CY, 3, DashboardPage.KindColor(line.kind).A(lt));
            c.Text(line.text, new Box(row.X + 13, row.Y, row.W - 13, row.H), 12, Col.White.A(0.8f * lt), FontWeight.Medium);
        }
        if (isl.Cfg.HoverShows == "system" && isl.Svc?.Perf?.Now is { } ps) { SystemGlance(isl, c, a, ps, t); return; }
        // The weather mirrors the clock: the temperature on the clock's line at
        // the same inset from the right, the condition on the date's line flush
        // with it, and the icon just before the temperature. It used to float at
        // its own sizes and heights, with the icon well away to the left.
        var wx = isl.Svc?.Weather?.Shown(isl.Cfg);
        float weatherLeft = a.Right;
        if (wx != null)
        {
            string temp = $"{wx.Temp:0}°";
            float right = a.Right - 24;
            float tw = c.Measure(temp, 30, FontWeight.SemiBold).w;
            c.Text(temp, new Box(right - tw - 4, a.Y + 16, tw + 4, 40), 30, Col.White.A(t), FontWeight.SemiBold, HAlign.Right, VAlign.Top);
            float iconX = right - tw - 18;
            Paint.Weather(c, wx.Icon, iconX, a.Y + 36, 24, t);
            string cond = wx.Condition ?? "";
            float cw = Math.Min(150, c.Measure(cond, 12.5f, FontWeight.Medium).w);
            c.Text(cond, new Box(right - 150, a.Y + 56, 150, 20), 12.5f, Col.White.A(0.6f * t), FontWeight.Medium, HAlign.Right);
            weatherLeft = Math.Min(iconX - 13, right - cw);
        }
        // A desktop has no battery: nothing is drawn for it.
        var bat = isl.Svc?.Battery;
        if (bat != null && bat.Present && bat.Percent >= 0)
        {
            // A ring, as the iPhone's battery widget, centered in the gap between
            // the date and the weather. It was a bare "93%" tucked after the date,
            // green on the charger whether it charged or not.
            string cap = BatteryCaption(bat.Charging, bat.PluggedIn, bat.SecondsLeft);
            float capW = c.Measure(cap, 10.5f, FontWeight.Medium).w;
            float left = a.X + 26 + c.Measure(date, 12.5f, FontWeight.Medium).w + 10;
            float right = wx != null ? weatherLeft - 10 : a.Right - 20;
            float half = Math.Max(16, capW / 2);
            float cx = Math.Clamp((left + right) / 2, left + half, Math.Max(left + half, right - half));
            var green = Col.Hex(0x34c759);
            Paint.BatteryRing(c, cx, a.Y + 38, 15, bat.Percent, bat.Charging, t, bat.PluggedIn, Col.White.A(0.85f));
            c.Text(cap, Box.Centered(cx, a.Y + 66, capW + 8, 16), 10.5f, (bat.Charging ? green : Col.White).A((bat.Charging ? 0.85f : 0.5f) * t), FontWeight.Medium, HAlign.Center);
        }
    }

    internal static string BatteryCaption(bool charging, bool plugged, int secondsLeft)
    {
        if (charging) return "Charging";
        if (plugged) return "Plugged in";
        if (secondsLeft <= 0) return "On battery";
        var ts = TimeSpan.FromSeconds(secondsLeft);
        return ts.TotalHours >= 1 ? $"{(int)ts.TotalHours} h {ts.Minutes} min left" : $"{Math.Max(1, ts.Minutes)} min left";
    }

    /// <summary>The media card, shared by Peek and the dashboard's Now Playing tab.</summary>
    public static void MediaCard(Island isl, Canvas c, Ux ux, Box a, float t, bool large, MediaInfo show = null)
    {
        var media = isl.Svc.Media;
        var m = show ?? media.Current;
        double now = isl.Clock.Now;
        var accent = Paint.MediaAccent(isl, m);
        float pad = 24;   // the same on every side
        float artS = large ? 92 : 64;
        float bump = isl.Ux.Anim("trackbump", 0, SpringSpec.Wobbly);
        var art = new Box(a.X + pad, a.Y + pad, artS, artS);
        // the artwork casts its own colored glow, like Apple Music's backdrop
        if (m.Palette is { Length: > 0 })
        {
            // the artwork's glow breathes with the music
            float lv = m.Playing ? Math.Clamp(media.Loudness, 0, 1) : 0;
            float grow = isl.Ux.Anim("art:breath", lv, SpringSpec.Snappy) * 9;
            c.Blurred(14 + grow, () => c.Fill(art.Inset(4 - grow).Offset(0, 5), accent.A(0.45f + 0.35f * lv), 14), t * 0.9f);
        }
        Paint.Art(c, m, art.Scale(1 + 0.12f * bump), large ? 16 : 13, t);
        float tx = art.Right + 16, tw = a.Right - pad - tx - 34;   // leave the waveform its corner
        // the title, artist and the app (with the album) as one block, centered against the cover in both sizes: in
        // Now Playing it sat at the cover's top with a gap under the album; with no app to name, the two lines center
        string artist = string.IsNullOrEmpty(m.Artist) ? m.AppName : m.Artist;
        string third = string.IsNullOrEmpty(m.Artist) ? m.Album ?? "" : (m.AppName ?? "") + (string.IsNullOrEmpty(m.Album) ? "" : "  ·  " + m.Album);
        third = third.Trim().Trim('·').Trim();
        float s1 = large ? 24 : 21, s2 = large ? 22 : 19, blockH = s1 + (third.Length > 0 ? s2 : 0) + 18;
        float ty = art.Y + (artS - blockH) / 2;
        c.Marquee(m.Title, new Box(tx, ty, tw, 22), large ? 17 : 15, Col.White.A(t), FontWeight.SemiBold, isl.Clock.Now, VAlign.Top);
        c.Marquee(artist, new Box(tx, ty + s1, tw, 20), large ? 13.5f : 12.5f, Col.White.A(0.6f * t), FontWeight.Medium, isl.Clock.Now, VAlign.Top);
        // a long album slides like the title instead of ending in "..." (keyed by its width, so while the card grows
        // or shrinks it rests at the start, and only slides once the card has settled)
        if (third.Length > 0) c.Marquee(third, new Box(tx, ty + s1 + s2, tw, 18), large ? 11.5f : 11, Col.White.A(0.38f * t), FontWeight.Medium, isl.Clock.Now, VAlign.Top);
        {
            // only a picture of the sound: it used to light up on hover like a
            // button, and read as a "more" menu
            var wb = new Box(a.Right - pad - 30, art.Y - 2, 38, 30);
            float wl = media.Loudness;
            float wAlive = ux.Anim("wave:np", m.Playing && media.Sounding ? 1 : 0, SpringSpec.Smooth);
            Paint.Waveform(c, new Box(wb.CX - 9, wb.CY - 7, 18, 14), wl, wAlive, now, accent.A(t), 4, media.Spectrum);
        }

        // scrubber: drag to seek; shows the drag position while held
        // (in the hover card it sat 7 px under the cover: it read as stuck to it)
        float by = art.Bottom + (large ? 28 : 24);
        float timeW = m.Duration >= 36000 ? 56 : 44;   // "-10:00:00" lost its end to an ellipsis on a ten-hour video
        var track = new Box(a.X + pad + timeW + 2, by - 6, a.W - 2 * pad - 2 * timeW - 4, 12);
        double pos = m.LivePosition(now);
        float frac = m.Duration > 0 ? (float)(pos / m.Duration) : 0;
        if (scrubbing != null && ux.Dragging == "seek") frac = scrubbing.Value;
        if (m.Duration > 0 && m.CanSeek)
            ux.Slider("seek", track, frac, (v, fin) => { scrubbing = v; if (fin) { media.Seek(v * m.Duration); scrubbing = null; } }, Col.White.A(0.9f * t), 4.5f);
        else ux.Slider("seek-ro", track, frac, (v, f) => { }, Col.White.A(0.55f * t), 4.5f);
        c.Text(Paint.Time(scrubbing.HasValue && ux.Dragging == "seek" ? scrubbing.Value * m.Duration : pos), new Box(a.X + pad, by - 9, timeW, 18), 11, Col.White.A(0.55f * t), FontWeight.Medium, HAlign.Left);
        c.Text(m.Duration > 0 ? "-" + Paint.Time(m.Duration - pos) : "LIVE", new Box(a.Right - pad - timeW, by - 9, timeW, 18), 11, Col.White.A(0.55f * t), FontWeight.Medium, HAlign.Right);

        // transport
        float btn = large ? 50 : 44;
        // transport: centered between the seekbar and the bottom, with the same
        // margin below the buttons as the card has on its sides
        float cy = large ? (by + 8 + a.Bottom) / 2 : a.Bottom - pad - btn / 2;
        float cx = a.CX;
        float gap = large ? 62 : 56;
        if (large && m.Shuffle.HasValue) ux.IconButton("shuffle", cx - gap * 2.1f, cy, 30, Glyph.Shuffle, media.ToggleShuffle, null, 13, true, m.Shuffle == true ? accent : null);
        ux.IconButton("prev", cx - gap, cy, large ? 40 : 36, Glyph.Prev, media.Previous, null, large ? 18 : 16, m.CanPrev);
        ux.IconButton("play", cx, cy, large ? 50 : 44, m.Playing ? Glyph.Pause : Glyph.Play, () => { media.PlayPause(); isl.Ux.Kick("press:play", 0); }, accent, large ? 22 : 20);
        ux.IconButton("next", cx + gap, cy, large ? 40 : 36, Glyph.Next, media.Next, null, large ? 18 : 16, m.CanNext);
        if (large && m.Repeat >= 0) ux.IconButton("repeat", cx + gap * 2.1f, cy, 30, m.Repeat == 1 ? '' /*repeat one*/ : Glyph.Repeat, media.CycleRepeat, null, 13, true, m.Repeat > 0 ? accent : null);
    }
    static float? scrubbing;
}

// ============================================================================
// Alerts
// ============================================================================

public sealed partial class AlertPage : Page
{
    public override string Key => "alert:" + (cur?.Key ?? "") + ":" + (cur?.Created ?? 0);
    Alert cur, wheelOn;
    float? wheelAt;
    internal static float ScrolledForTest;
    public override (float, float, float) Size(Island isl)
    {
        cur = isl.CurrentAlert;
        if (cur == null) return (300, 40, 20);
        if (cur.Kind == "call") return (440, 80, 40);
        if (cur.Batteries.Count > 0) return (400, 70, 35);
        // a notification's own buttons: a row under the text, as on Windows' banner
        if (cur.ButtonRow || cur.Reply != null || cur.Progress >= 0)
            return (440, (string.IsNullOrEmpty(cur.Detail) ? 62 : 70 + 16 * DetailLines(cur.Detail)) + Under(cur), 32);
        if (!string.IsNullOrEmpty(cur.Detail)) return (440, 70 + 16 * DetailLines(cur.Detail, cur.Actions.Count), 32);
        // each button past the first takes 54 DIP from the text beside it, so it's added back
        return (Math.Clamp(140 + 54 * Math.Max(0, cur.Actions.Count - 1) + Math.Max(TextW(cur.Title, 14), TextW(cur.Subtitle, 12)), 290, 440), 62, 31);
    }
    static float TextW(string s, float px) => string.IsNullOrEmpty(s) ? 0 : s.Length * px * 0.55f;

    // The message wraps to up to three lines (it was one, cut off). The popup
    // is sized before it is drawn, so the line count is estimated from the
    // text's length at the width it gets; the text itself wraps exactly.
    internal const float DetailWidth = 340;
    /// <summary>The row a notification's own buttons take under its text: 32 DIP buttons, 14 from the bottom edge.</summary>
    internal const float RowH = 44;
    /// <summary>A progress bar's room under the text: its status line and the bar.</summary>
    internal const float ProgressH = 40;

    /// <summary>What sits under a notification's text: its progress bar, its reply's box, its buttons' rows.</summary>
    internal static float Under(Alert a) =>
        (a.Progress >= 0 ? ProgressH : 0) + (a.Reply != null ? RowH : 0) + (a.ButtonRow ? RowH * ButtonRows(a.Actions, 440 - 27).Count : 0);
    // each action button to the right of the text takes 54 DIP of its width
    // Once drawn, the wrapped text's real line count is known and the popup re-sizes to it: the estimate counted
    // two lines for a text that wrapped to three, and its last line (the code) was cut off. More than
    // three scroll up inside the box (Canvas.MarqueeV).
    internal static readonly Dictionary<string, int> Measured = new();
    internal static int DetailLines(string s, int actions = 0)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        if (Measured.TryGetValue(actions + "|" + s, out int n)) return Math.Clamp(n, 1, 3);
        int lines = 0;   // each of its own lines takes at least one
        foreach (var line in s.AsSpan().EnumerateLines()) if ((lines += Math.Max(1, (int)Math.Ceiling(line.Length * 12 * 0.55f / (DetailWidth - 54 * actions)))) >= 3) break;
        return Math.Clamp(lines, 1, 3);
    }

    public override void Draw(Island isl, Canvas c, Ux ux, Box a, float t)
    {
        var al = cur ?? isl.CurrentAlert;   // its own notice: fading out, it keeps showing the old one
        if (al == null) return;
        // the buttons' row along the bottom; the rest sits above it
        var full = a;
        var rows = al.ButtonRow ? ButtonRows(al.Actions, a.W - 27) : null;
        float under = Under(al);
        if (under > 0) a = new Box(a.X, a.Y, a.W, a.H - under + 6);
        float bump = isl.Ux.Anim("alertbump", 0, SpringSpec.Wobbly);
        float iconS = al.Kind == "call" ? 48 : 40;
        var ib = new Box(a.X + 13, a.CY - iconS / 2, iconS, iconS).Scale(1 + 0.15f * bump);
        // icon: image if we have one, else a tinted glyph tile
        var img = Paint.Image(c, "alert:" + al.Key + al.Created, al.Image);
        if (img != null) c.Image(img, ib, t, al.Kind == "call" || al.ImageRound ? ib.H / 2 : 10);
        else
        {
            var la = Col.Legible(al.Accent, 0.22f);
            using var br = c.Linear(new Vector2(ib.X, ib.Y), new Vector2(ib.Right, ib.Bottom), (0, la.A(t)), (1, la.A(0.7f * t)));
            c.Fill(ib, br, al.Kind == "call" ? ib.H / 2 : 11);
            // a caller or a texter without a picture: their initials, as the phone shows them
            if (App.Alerts.Monogram(al) is { } ini)
                c.Text(ini, ib, (ini.Length > 1 ? 17 : 19) * iconS / 48, Col.White.A(t), FontWeight.SemiBold, HAlign.Center);
            else c.Icon(al.Glyph == '\0' ? Glyph.Bell : al.Glyph, ib.CX, ib.CY, iconS * 0.45f, Col.White.A(t));
        }
        float tx = ib.Right + 12;
        float right = a.Right - 14;
        // accessory: battery rings (AirPods), or action buttons (calls)
        if (al.Batteries.Count > 0)
        {
            float rx = right - 16;
            for (int i = al.Batteries.Count - 1; i >= 0; i--)
            {
                var (label, pct, chg) = al.Batteries[i];
                Paint.BatteryRing(c, rx, a.CY - 5, 12.5f, pct, chg, t);
                c.Text(label, Box.Centered(rx, a.CY + 18, 40, 12), 9.5f, Col.White.A(0.55f * t), FontWeight.SemiBold, HAlign.Center);
                rx -= 40;
            }
            right = rx + 16;
        }
        float y = a.Bottom - 6, said = right;   // under the text: the progress bar, the reply's box, then the buttons
        if (al.Progress >= 0) { DrawProgress(c, al, new Box(full.X + 13, y, full.W - 27, ProgressH), t); y += ProgressH; }
        if (al.ButtonRow || al.Reply != null) ux.Strip("alert:strip", new Box(full.X, y - 4, full.W, full.Bottom - y + 4));
        if (al.Reply != null) { DrawReply(isl, c, ux, al, new Box(full.X + 13, y, full.W - 27, 32), t, "alert:reply"); y += RowH; }
        if (al.ButtonRow) DrawButtonRows(c, ux, al, rows, new Box(full.X + 13, y, full.W - 27, RowH * (rows.Count - 1) + 32), t,
            act => { Ui.Guard("alert action", act.Run); isl.EndTransient("action"); }, "alert:row");
        else if (al.Actions.Count > 0)
        {
            float bx = right - 22, first = bx - 54 * (al.Actions.Count - 1) - 22;
            ux.Strip("alert:strip", new Box(first - 6, a.CY - 28, full.Right - first + 6, 56));
            for (int i = al.Actions.Count - 1; i >= 0; i--)
            {
                var act = al.Actions[i];
                // an icon alone says little ("what is that pin?"): its name shows on hover
                ux.IconButton("alert:act" + i, bx, a.CY, 44, act.Glyph, () => { Ui.Guard("alert action", act.Run); isl.EndTransient("action"); }, act.Tint, 18, true, tooltip: act.Label);
                bx -= 54;
            }
            right = bx + 22;
        }
        // the notice itself, for the keyboard: Enter does what a click on it does, Delete puts it away. A call's is its buttons
        var opens = isl.ClickOpens(al);
        var body = ux.Add("alert:body", new Box(full.X + 6, a.Y + 6, (al.ButtonRow ? said : right) - full.X - 6, a.H - 12), () => { isl.EndTransient("dismissed"); opens?.Invoke(); }, Math.Min(20, (a.H - 12) / 2));
        body.KeysOnly = body.Keyed = true; body.First = opens != null || al.Actions.Count == 0 && al.Reply == null; body.Delete = () => isl.EndTransient("dismissed");
        int dl = al.Kind == "call" ? 0 : DetailLines(al.Detail, al.ButtonRow ? 0 : al.Actions.Count);
        // a title on its own sits in the middle, beside its icon
        float subH = string.IsNullOrEmpty(al.Subtitle) ? 0 : 17;
        float textH = 20 + subH + (dl > 0 ? 16 * dl + 2 : 0);
        float ty = a.CY - textH / 2;
        // Text runs to 16 DIP from the edge when nothing sits to its right, about
        // the icon's inset on the left; 22 plus the ellipsis' slack looked lopsided.
        float tw = right - tx - (right >= a.Right - 14.5f ? 2 : 8);
        c.Marquee(al.Title, new Box(tx, ty, tw, 20), 14, Col.White.A(t), FontWeight.SemiBold, isl.Clock.Now);
        float sub = Paint.Trail(t, 1);   // the message trails its title in
        c.Marquee(al.Subtitle, new Box(tx, ty + 19 + 4 * (1 - sub), tw, 18), 12, (al.Kind == "call" ? Col.Hex(0x34c759) : Col.White).A(0.62f * sub), FontWeight.Medium, isl.Clock.Now);
        if (dl > 0)
        {
            string mk = (al.ButtonRow ? 0 : al.Actions.Count) + "|" + al.Detail;
            int real = (int)Math.Ceiling(c.Measure(al.Detail, 12, FontWeight.Normal, tw, true).h / 16f - 0.1f);
            if (!Measured.TryGetValue(mk, out int was) || was != real) { if (Measured.Count > 200) Measured.Clear(); Measured[mk] = real; }
            // longer than three lines: it scrolls up through the rest, and the notice stays until it's been read; the
            // wheel over it takes it from there, up and down
            if (wheelOn != al) { wheelOn = al; wheelAt = null; }
            var msg = new Box(tx, ty + 20 + subH, tw, 16 * dl + 2);
            float? put = wheelAt is { } to ? ux.Anim("alert:wheel", to, SpringSpec.Snappy, 0.05) : null;
            var (over, off) = c.MarqueeV(al.Detail, msg, 12, Col.White.A(0.8f * t), FontWeight.Normal, isl.Clock.Now, loop: false, at: put);
            ScrolledForTest = off;
            if (over > 0 && real > 3)
            {
                isl.Reading(al, Canvas.ReadSeconds(over));
                var z = ux.Add("alert:text", new Box(tx, ty, tw, a.Bottom - ty), null, 0, CursorKind.Arrow);
                z.Wheel = (d, _) =>
                {
                    if (wheelAt == null) { ux.Forget("alert:wheel"); ux.Anim("alert:wheel", off, SpringSpec.Snappy, 0.05); }
                    wheelAt = Math.Clamp((wheelAt ?? off) - d / 120f * 32, 0, over);
                    isl.Host.RequestFrame();
                };
            }
        }
    }
}

public sealed partial class AlertPage
{
    /// <summary>
    /// How a notification's buttons (Windows allows up to five) lie: all in one row when their words fit, as on
    /// Windows' banner, else in two (the first one taking the extra one); the counts per row. Estimated from the
    /// words' length, so a notice is sized before it's drawn.
    /// </summary>
    internal static List<int> ButtonRows(IReadOnlyList<AlertAction> acts, float width)
    {
        int n = acts?.Count ?? 0;
        if (n == 0) return new List<int>();
        float need = acts.Sum(a => TextW(a.Label, 12.5f) + 28) + 8 * (n - 1);
        return need <= width || n == 1 ? new List<int> { n } : new List<int> { (n + 1) / 2, n / 2 };
    }

    /// <summary>
    /// A notification's own buttons ("Dismiss", "Stop reminders"), side by side across the bottom as on Windows'
    /// banner, in the rows <see cref="ButtonRows"/> gives: each does what it does there; the rest of the notice still
    /// opens the notification itself. Shared by the notice and the one at the bottom of the open island.
    /// </summary>
    /// <summary>A notification's progress bar (a download, an install): its status line and the bar.</summary>
    internal static void DrawProgress(Canvas c, Alert al, Box area, float t)
    {
        if (!string.IsNullOrEmpty(al.ProgressStatus))
            c.Text(al.ProgressStatus, new Box(area.X, area.Y + 4, area.W, 16), 11.5f, Col.White.A(0.6f * t), FontWeight.Medium);
        var bar = new Box(area.X, area.Y + 24, area.W, 4);
        c.Fill(bar, Col.White.A(0.15f * t), 2);
        if (al.Progress > 0) c.Fill(new Box(bar.X, bar.Y, Math.Max(4, bar.W * Math.Clamp(al.Progress, 0, 1)), bar.H), Col.Hex(0x0a84ff).A(t), 2);
    }

    /// <summary>
    /// A reply's box and its Send, as on Windows' banner: a click on the box takes the keyboard, Enter or Send sends
    /// what's typed to the app, Escape stops typing (the notice stays).
    /// </summary>
    internal static void DrawReply(Island isl, Canvas c, Ux ux, Alert al, Box row, float t, string ids)
    {
        string send = string.IsNullOrEmpty(al.Reply.SendLabel) ? "Send" : al.Reply.SendLabel;
        float bw = Math.Max(64, TextW(send, 12.5f) + 30);
        var field = new Box(row.X, row.Y, row.W - bw - 8, row.H);
        bool mine = isl.ReplyFocused && ReferenceEquals(isl.ReplyFocusedOn, al);
        c.Fill(field, Col.White.A((mine ? 0.14f : 0.08f) * t), field.H / 2);
        if (mine) c.Stroke(field, Col.Hex(0x0a84ff).A(0.7f * t), field.H / 2, 1.2f);
        if (mine || isl.ReplyText(al).Length > 0) isl.ReplyBox.Draw(c, field.Inset(14, 0), 13, mine, isl.Clock.Now, Col.Hex(0x0a84ff));
        else TextBox.DrawHint(c, al.Reply.Placeholder, field.Inset(14, 0), 13, t);
        ux.Add(ids + ":box", field, () => isl.FocusReply(al), field.H / 2, CursorKind.IBeam);
        var sb = new Box(field.Right + 8, row.Y, bw, row.H);
        bool can = isl.ReplyText(al).Trim().Length > 0;
        ux.Add(ids + ":send", sb, () => { if (!ReferenceEquals(isl.ReplyFocusedOn, al)) isl.FocusReply(al); isl.SendReply(); }, sb.H / 2);
        float hv = ux.HoverT(ids + ":send"), p = ux.PressT(ids + ":send");
        var bb = sb.Scale(1 - 0.03f * p);
        c.Fill(bb, Col.Hex(0x0a84ff).A((can ? 0.85f + 0.15f * hv : 0.3f) * t), bb.H / 2);
        c.Text(send, bb, 12.5f, Col.White.A((can ? 0.95f : 0.6f) * t), FontWeight.SemiBold, HAlign.Center, VAlign.Middle);
    }

    internal static void DrawButtonRows(Canvas c, Ux ux, Alert al, List<int> rows, Box area, float t, Action<AlertAction> press, string ids)
    {
        const float gap = 8, bh = 32;
        int k = 0;
        for (int r = 0; r < rows.Count; r++)
        {
            int n = rows[r];
            float w = (area.W - gap * (n - 1)) / n;
            for (int i = 0; i < n; i++, k++)
            {
                var act = al.Actions[k];
                var b = new Box(area.X + i * (w + gap), area.Y + r * RowH, w, bh);
                string id = ids + k;
                ux.Add(id, b, () => press(act), b.H / 2);
                float hv = ux.HoverT(id), p = ux.PressT(id);
                var bb = b.Scale(1 - 0.03f * p);   // pressed, it gives a little (0.97)
                var fill = act.Primary ? Col.Legible(act.Tint.A > 0 ? act.Tint : Col.Hex(0x0a84ff), 0.2f).A((0.85f + 0.15f * hv) * t) : Col.White.A((0.12f + 0.08f * hv) * t);
                c.Fill(bb, fill, bb.H / 2);
                c.Text(act.Label, bb.Inset(10, 0), 12.5f, Col.White.A(0.95f * t), FontWeight.SemiBold, HAlign.Center, VAlign.Middle);
            }
        }
    }
}

// ============================================================================
// HUD (volume, brightness, caps lock, keyboard layout)
// ============================================================================

public sealed class HudPage : Page
{
    public override string Key => "hud:" + kind;
    HudKind kind;
    public override (float, float, float) Size(Island isl)
    {
        kind = isl.CurrentHud.kind;
        return kind is HudKind.CapsLock or HudKind.Layout or HudKind.Mic ? (250, 34, 17) : (300, 34, 17);
    }
    public override void Draw(Island isl, Canvas c, Ux ux, Box a, float t)
    {
        var (k, v, label) = isl.CurrentHud;
        var accent = Col.White;
        if (k is HudKind.CapsLock)
        {
            bool on = v > 0.5f;
            c.Icon(Glyph.CapsLock, a.X + 20, a.CY, 15, (on ? Col.Hex(0x34c759) : Col.White).A(t));
            c.Text(on ? "Caps Lock On" : "Caps Lock Off", new Box(a.X + 36, a.Y, a.W - 50, a.H), 13, Col.White.A(0.9f * t), FontWeight.SemiBold, HAlign.Left);
            c.Circle(a.Right - 18, a.CY, 4, (on ? Col.Hex(0x34c759) : Col.Gray(0.35f)).A(t));
            return;
        }
        if (k is HudKind.Mic)
        {
            bool on = v > 0.5f;
            var col = on ? Col.Hex(0x34c759) : Col.Hex(0xff453a);
            c.Icon(on ? Glyph.Mic : Glyph.MicOff, a.X + 20, a.CY, 15, col.A(t));
            c.Text(on ? "Microphone on" : "Microphone muted", new Box(a.X + 36, a.Y, a.W - 50, a.H), 13, Col.White.A(0.9f * t), FontWeight.SemiBold, HAlign.Left);
            c.Circle(a.Right - 18, a.CY, 4, col.A(t));
            return;
        }
        if (k is HudKind.Layout)
        {
            c.Icon(Glyph.Keyboard, a.X + 20, a.CY, 15, Col.White.A(t));
            c.Text(label ?? "", new Box(a.X + 36, a.Y, a.W - 50, a.H), 13, Col.White.A(0.9f * t), FontWeight.SemiBold);
            return;
        }
        // muted: the crossed-out speaker and "0" (the word "Muted" didn't fit where the number goes)
        char g = k switch
        {
            HudKind.Brightness => Glyph.Brightness,
            HudKind.Mute => Glyph.Mute,
            _ => v <= 0.001f ? Glyph.Mute : v < 0.34f ? Glyph.Volume1 : v < 0.67f ? Glyph.Volume2 : Glyph.Volume3,
        };
        float shown = isl.Ux.Anim("hud:val", k == HudKind.Mute ? 0 : v, SpringSpec.Snappy);
        c.Icon(g, a.X + 20, a.CY, 14, Col.White.A(t));
        var track = new Box(a.X + 38, a.CY - 3, a.W - 38 - 50, 6);
        c.Fill(track, Col.White.A(0.18f * t), 3);
        c.Fill(new Box(track.X, track.Y, Math.Max(6, track.W * shown), 6), (k == HudKind.Mute ? Col.Gray(0.5f) : accent).A(t), 3);
        c.Text(k == HudKind.Mute ? "0" : $"{Math.Round(v * 100)}", new Box(a.Right - 46, a.Y, 34, a.H), 12, Col.White.A(0.8f * t), FontWeight.SemiBold, HAlign.Right);
    }
}
