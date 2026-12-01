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
    public const float H = 30, Pad = 16, Gap = 14;

    /// <summary>The columns shown, left to right, and how wide each is.</summary>
    static List<(string id, float w)> Columns(Island isl)
    {
        var cols = new List<(string, float)>();
        var calls = isl.Svc?.Calls;
        if (isl.Cfg.AppCalls && calls?.Current != null) cols.Add(("mic", 16));
        var s = isl.Svc?.Perf?.Now;
        if (s != null && !double.IsNaN(s.Fps)) cols.Add(("fps", 54));
        cols.Add(("cpu", 64));
        cols.Add(("gpu", s != null && !double.IsNaN(s.GpuTemp) ? 92 : 64));
        cols.Add(("ram", 66));
        cols.Add(("down", 76));
        cols.Add(("up", 76));
        cols.Add(("time", isl.Cfg.Use24Hour ? 38 : 34));
        return cols;
    }

    public static float Width(Island isl) => Pad * 2 + Columns(isl).Sum(c => c.w) + Gap * (Columns(isl).Count - 1);

    static readonly Color4 Amber = Col.Hex(0xff9f0a), Red = Col.Hex(0xff453a), Green = Col.Hex(0x34c759);

    /// <summary>A use's color: white, amber from 80%, red from 95%.</summary>
    static Color4 Load(double v) => double.IsNaN(v) || v < 0.8 ? Col.White : v < 0.95 ? Amber : Red;
    /// <summary>Frames' color: green from 60, amber from 30, red below.</summary>
    static Color4 Frames(double f) => f >= 60 ? Green : f >= 30 ? Amber : Red;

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
        float x = a.X + Pad;
        var label = Col.White.A(0.5f * t);
        foreach (var (id, w) in Columns(isl))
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
                    Cell(c, col, "FPS", $"{Math.Round(s.Fps):0}", Frames(s.Fps), label, t);
                    break;
                case "cpu":
                    Graph(isl, c, col, perf?.Cpu, 0, 1, Load(s?.Cpu ?? double.NaN), t);
                    Cell(c, col, "CPU", Pct(s?.Cpu ?? double.NaN), Load(s?.Cpu ?? double.NaN), label, t);
                    break;
                case "gpu":
                    Graph(isl, c, col, perf?.Gpu, 0, 1, Load(s?.Gpu ?? double.NaN), t);
                    string g = Pct(s?.Gpu ?? double.NaN) + (s != null && !double.IsNaN(s.GpuTemp) ? $" {Math.Round(s.GpuTemp):0}°" : "");
                    Cell(c, col, "GPU", g, Load(s?.Gpu ?? double.NaN), label, t);
                    break;
                case "ram":
                    Graph(isl, c, col, perf?.Ram, 0, 1, Load(s?.Ram ?? double.NaN), t);
                    Cell(c, col, "RAM", Pct(s?.Ram ?? double.NaN), Load(s?.Ram ?? double.NaN), label, t);
                    break;
                case "down":
                    c.Icon('', col.X + 5, col.CY, 10, label);   // arrow down (the chevron read as a letter)
                    c.Text(Rate(s?.Down ?? double.NaN), new Box(col.X + 14, col.Y, col.W - 14, col.H), 12, Col.White.A(0.92f * t), FontWeight.SemiBold);
                    break;
                case "up":
                    c.Icon('', col.X + 5, col.CY, 10, label);   // arrow up
                    c.Text(Rate(s?.Up ?? double.NaN), new Box(col.X + 14, col.Y, col.W - 14, col.H), 12, Col.White.A(0.92f * t), FontWeight.SemiBold);
                    break;
                case "time":
                    c.Text(Paint.Clock(isl.Clock.Wall, isl.Cfg.Use24Hour), col, 12, Col.White.A(0.92f * t), FontWeight.SemiBold, HAlign.Right);
                    break;
            }
            x += w + Gap;
        }
    }

    /// <summary>A label, then its number: "CPU 34%".</summary>
    static void Cell(Canvas c, Box col, string name, string value, Color4 tint, Color4 label, float t)
    {
        c.Text(name, new Box(col.X, col.Y, 30, col.H), 11, label, FontWeight.Medium);
        c.Text(value, new Box(col.X + 29, col.Y, col.W - 29, col.H), 12, tint.A(0.95f * t), FontWeight.SemiBold);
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
