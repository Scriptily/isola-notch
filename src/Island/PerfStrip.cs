using Isola.Render;
using Isola.Services;
using Color4 = Vortice.Mathematics.Color4;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>
/// The performance strip: one slim line at the top of the screen with the game's frames a second, the CPU, the
/// graphics card (with its temperature), memory, the network both ways and the time, each over a faint graph of
/// its last minute. Every column has a fixed width, so nothing shifts as the numbers change; a number turns amber
/// and then red as it gets high (or, for frames, low).
/// </summary>
public static class PerfStrip
{
    public const float H = 30, Pad = 16, Gap = 14, RowH = 36;

    /// <summary>Everything the strip can show, in its order.</summary>
    public static readonly string[] Items = { "fps", "cpu", "cputemp", "gpu", "gputemp", "vram", "ram", "disk", "down", "up", "battery", "time" };

    /// <summary>The columns shown, left to right, and how wide each is (sized for its widest value: "100% 100°C", "12.3 MB/s", "12:59 PM").</summary>
    internal static List<(string id, float w)> Columns(Island isl)
    {
        var cols = new List<(string, float)>();
        var want = isl.Cfg.StripItems ?? new();
        bool On(string id) => want.Contains(id);
        var calls = isl.Svc?.Calls;
        if (isl.Cfg.AppCalls && calls?.Current != null) cols.Add(("mic", 16));
        var s = isl.Svc?.Perf?.Now;
        // kept while frames are being counted, so the strip doesn't widen a second in, when the first count comes
        var perf = isl.Svc?.Perf;
        if (On("fps") && s != null && perf.SeenFps) cols.Add(("fps", 58));
        bool cpuTemp = On("cputemp") && perf != null && perf.SeenCpuTemp, gpuTemp = On("gputemp") && perf != null && perf.SeenGpuTemp;
        if (On("cpu") || cpuTemp) cols.Add(("cpu", 30 + (On("cpu") ? 36 : 0) + (cpuTemp ? 44 : 0)));
        if (On("gpu") || gpuTemp) cols.Add(("gpu", 30 + (On("gpu") ? 36 : 0) + (gpuTemp ? 44 : 0)));
        if (On("vram") && s?.Gpus.Count > 0) cols.Add(("vram", 86));
        if (On("ram")) cols.Add(("ram", 70));
        if (On("disk")) cols.Add(("disk", 72));
        if (On("down")) cols.Add(("down", 82));
        if (On("up")) cols.Add(("up", 82));
        if (On("battery") && s?.Battery != null) cols.Add(("battery", 104));
        if (On("time")) cols.Add(("time", isl.Cfg.Use24Hour ? 40 : 62));
        if (cols.Count == 0) cols.Add(("time", isl.Cfg.Use24Hour ? 40 : 62));   // nothing chosen: at least the time
        return cols;
    }

    public static float Width(Island isl) => Layout(isl).total;

    /// <summary>
    /// The columns, the gap between them, how large they're drawn and the strip's width. With everything on it's over
    /// a thousand wide: where the screen hasn't that much (a small or much enlarged one) the gaps close up first, then
    /// all of it is drawn a little smaller. It was cut off at both ends, the frames and the clock with it.
    /// </summary>
    internal static (List<(string id, float w)> cols, float gap, float scale, float total) Layout(Island isl)
    {
        var cols = Columns(isl);
        float sum = cols.Sum(c => c.w), most = (isl.Host?.WindowWidth ?? 10000) - 2 * (Island.UnderEar + 2);
        int gaps = cols.Count - 1;
        float gap = Gap, total = Pad * 2 + sum + gap * gaps;
        if (total <= most) return (cols, gap, 1, total);
        gap = gaps > 0 ? Math.Max(8, (most - Pad * 2 - sum) / gaps) : gap;
        total = Pad * 2 + sum + gap * gaps;
        return total <= most + 0.5f ? (cols, gap, 1, total) : (cols, gap, most / total, most);
    }

    /// <summary>What's stacked under the strip: a song or video, a call isn't (its microphone is in the strip), the timer, a download.</summary>
    public static string Stacked(Island isl)
    {
        var s = isl.Svc;
        if (s == null || !isl.Cfg.StripStacked) return null;
        if (isl.UnderHud != null) return "hud";
        if (isl.UnderAlert != null) return "alert";
        if (CompactPage.TimerOn(s)) return "timer";
        if (s.Updates?.Phase != null) return "update";
        if (isl.Cfg.Downloads && s.Downloads?.ActiveCount > 0) return "download";
        if (isl.Cfg.Media && MediaShown.Showing(s.Media?.Current, isl.Clock.Now)) return "media";
        return null;
    }

    static readonly Color4 Amber = Col.Hex(0xff9f0a), Red = Col.Hex(0xff453a), Green = Col.Hex(0x34c759);

    /// <summary>A use's color: white, amber from 80%, red from 95%.</summary>
    static Color4 Load(double v) => double.IsNaN(v) || v < 0.8 ? Col.White : v < 0.95 ? Amber : Red;
    /// <summary>Frames' color: green from 60, amber from 30, red below.</summary>
    static Color4 Frames(double f) => f >= 60 ? Green : f >= 30 ? Amber : Red;

    /// <summary>"10:30 PM", or "22:30" on a 24-hour clock.</summary>
    internal static string StripClock(DateTime t, bool h24) => h24 ? t.ToString("HH:mm") : t.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
    /// <summary>"68°C".</summary>
    internal static string Degrees(double c) => double.IsNaN(c) ? "–" : $"{Math.Round(c):0}°C";
    /// <summary>A temperature's color: white, amber from 80°C, red from 90°C.</summary>
    static Color4 Heat(double c) => double.IsNaN(c) || c < 80 ? Col.White : c < 90 ? Amber : Red;

    internal static string Pct(double v) => double.IsNaN(v) ? "–" : $"{Math.Round(v * 100):0}%";
    internal static string Rate(double bytes)
    {
        if (double.IsNaN(bytes)) return "–";
        double kb = bytes / 1024;
        return kb < 1000 ? $"{kb:0} KB/s" : kb < 10240 ? $"{kb / 1024:0.0} MB/s" : $"{kb / 1024:0} MB/s";
    }

    public static void Draw(Island isl, Canvas c, Box a, float t)
    {
        var perf = isl.Svc?.Perf;
        var s = perf?.Now;
        var (cols, gap, scale, total) = Layout(isl);
        // in the middle of the strip, which is wider than its readings with a song or a notification under it
        float x = a.CX - total / scale / 2 + Pad;
        var old = scale < 0.999f ? c.ScaleAbout(scale, a.CX, a.CY) : c.Transform;
        var label = Col.White.A(0.5f * t);
        foreach (var (id, w) in cols)
        {
            var col = new Box(x, a.Y, w, a.H);
            switch (id)
            {
                case "mic":
                    bool muted = isl.Svc.Calls.MicMuted;
                    c.Icon(muted ? Glyph.MicOff : Glyph.Mic, col.X + 7, col.CY, 11, (muted ? Red : Green).A(t));
                    break;
                case "fps":
                    Graph(isl, c, col, perf.Fps, 0, Math.Max(60, perf.Fps.Where(v => !double.IsNaN(v)).DefaultIfEmpty(60).Max()), Frames(s.Fps), t);
                    Cell(c, col, "FPS", double.IsNaN(s.Fps) ? "–" : $"{Math.Round(s.Fps):0}", double.IsNaN(s.Fps) ? Col.White : Frames(s.Fps), label, t);
                    break;
                case "cpu":
                case "gpu":
                {
                    bool cpu = id == "cpu";
                    double use = cpu ? s?.Cpu ?? double.NaN : s?.Gpu ?? double.NaN, temp = cpu ? s?.CpuTemp ?? double.NaN : s?.GpuTemp ?? double.NaN;
                    bool showUse = isl.Cfg.StripItems.Contains(id), showTemp = isl.Cfg.StripItems.Contains(id + "temp") && (cpu ? perf.SeenCpuTemp : perf.SeenGpuTemp);
                    var tint = showUse ? Load(use) : Heat(temp);
                    if (showUse) Graph(isl, c, col, cpu ? perf?.Cpu : perf?.Gpu, 0, 1, tint, t);
                    string v = string.Join(" ", new[] { showUse ? Pct(use) : null, showTemp ? Degrees(temp) : null }.Where(x => x != null));
                    Cell(c, col, cpu ? "CPU" : "GPU", v, tint, label, t);
                    break;
                }
                case "ram":
                    Graph(isl, c, col, perf?.Ram, 0, 1, Load(s?.Ram ?? double.NaN), t);
                    Cell(c, col, "RAM", Pct(s?.Ram ?? double.NaN), Load(s?.Ram ?? double.NaN), label, t);
                    break;
                case "vram":
                {
                    // the busiest card's own memory, used: games run out of it before they run out of memory
                    var g = s.Gpus[0];
                    double share = g.VramTotal > 0 ? g.VramUsed / g.VramTotal : double.NaN;
                    Cell(c, col, "VRAM", double.IsNaN(g.VramUsed) ? "\u2013" : DashboardPage.Size(g.VramUsed), Load(share), label, t, 40);
                    break;
                }
                case "disk":
                    Graph(isl, c, col, perf?.Disk, 0, 1, Load(s?.Disk ?? double.NaN), t);
                    Cell(c, col, "DISK", Pct(s?.Disk ?? double.NaN), Load(s?.Disk ?? double.NaN), label, t, 37);
                    break;
                case "battery":
                {
                    // the level, and what the game draws from it while unplugged
                    var b = s.Battery;
                    bool low = !b.OnAc && b.Percent <= 20;
                    string v = $"{b.Percent:0}%" + (!b.OnAc && b.RateW < -0.5 ? $" {-b.RateW:0} W" : "");
                    Cell(c, col, "BAT", v, low ? Red : b.Charging ? Green : Col.White, label, t);
                    // charging: a bolt after the level, as the status row has
                    if (b.Charging) c.BoltShape(col.X + 29 + c.Measure(v, 12, FontWeight.SemiBold).w + 7, col.CY, 10, Green.A(t));
                    break;
                }
                case "down":
                    c.Icon('', col.X + 5, col.CY, 10, label);   // arrow down (the chevron read as a letter)
                    c.Text(Rate(s?.Down ?? double.NaN), new Box(col.X + 14, col.Y, col.W - 14, col.H), 12, Col.White.A(0.92f * t), FontWeight.SemiBold);
                    break;
                case "up":
                    c.Icon('', col.X + 5, col.CY, 10, label);   // arrow up
                    c.Text(Rate(s?.Up ?? double.NaN), new Box(col.X + 14, col.Y, col.W - 14, col.H), 12, Col.White.A(0.92f * t), FontWeight.SemiBold);
                    break;
                case "time":
                    c.Text(StripClock(isl.Clock.Wall, isl.Cfg.Use24Hour), col, 12, Col.White.A(0.92f * t), FontWeight.SemiBold, HAlign.Right);
                    break;
            }
            x += w + gap;
        }
        c.Transform = old;
    }

    /// <summary>A label, then its number: "CPU 34%".</summary>
    static void Cell(Canvas c, Box col, string name, string value, Color4 tint, Color4 label, float t, float lw = 0)
    {
        if (lw <= 0) lw = name.Length == 3 && name != "RAM" ? 29 : 31;
        c.Text(name, new Box(col.X, col.Y, lw + 2, col.H), 11, label, FontWeight.Medium);
        c.Text(value, new Box(col.X + lw, col.Y, col.W - lw, col.H), 12, tint.A(0.95f * t), FontWeight.SemiBold);
    }

    /// <summary>The last minute of a number as a faint line along the bottom of its column.</summary>
    static void Graph(Island isl, Canvas c, Box col, List<double> hist, double lo, double hi, Color4 tint, float t)
    {
        if (!isl.Cfg.StripGraphs || hist == null || hist.Count < 2 || hi <= lo) return;
        float bottom = col.Bottom - 4, height = 7, step = col.W / (PerfService.HistoryLength - 1);
        float x0 = col.Right - step * (hist.Count - 1);
        for (int i = 1; i < hist.Count; i++)
        {
            double v0 = hist[i - 1], v1 = hist[i];
            if (double.IsNaN(v0) || double.IsNaN(v1)) continue;
            float y0 = bottom - height * (float)Math.Clamp((v0 - lo) / (hi - lo), 0, 1);
            float y1 = bottom - height * (float)Math.Clamp((v1 - lo) / (hi - lo), 0, 1);
            c.Line(x0 + step * (i - 1), y0, x0 + step * i, y1, tint.A(0.35f * t), 1.2f);
        }
    }
}
