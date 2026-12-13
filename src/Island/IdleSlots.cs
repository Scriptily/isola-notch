using Isola.App;
using Isola.Render;
using Isola.Services;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>
/// What sits either side of the resting island's eyes or clock: a slot each, the user's choice of the date, the time,
/// the battery, the weather, or how busy the processor, memory, graphics card or network is. "Auto" shows what the face
/// already had (the date and the weather beside the clock) and the battery only when it needs saying: low, or charging.
/// </summary>
public sealed partial class IdlePage
{
    public static readonly string[] SlotKinds = { "auto", "none", "date", "time", "battery", "weather", "cpu", "ram", "gpu", "net" };
    public static readonly string[] SlotLabels = { "Auto", "Nothing", "Date", "Time", "Battery", "Weather", "Processor", "Memory", "Graphics", "Network" };

    /// <summary>The readings a slot needs from the performance counters (a light reading every few seconds).</summary>
    public static bool SlotNeedsPerf(string kind) => kind is "cpu" or "ram" or "gpu" or "net";

    /// <summary>What a side shows right now, or null for nothing: Auto resolved, and a choice with nothing to show (no battery, no weather) empty.</summary>
    public static string Slot(Island isl, bool left)
    {
        string want = left ? isl.Cfg.RestLeft : isl.Cfg.RestRight;
        bool clock = isl.Cfg.IdleFace == "clock";
        if (want == "auto")
        {
            if (left) want = clock ? "date" : "none";
            else
            {
                var b = isl.Svc?.Battery;
                bool matters = b != null && b.Present && b.Percent >= 0 && (b.Charging || (!b.OnAc && b.Percent <= b.LowThreshold()));
                want = matters ? "battery" : clock ? "weather" : "none";
            }
        }
        return want switch
        {
            "none" or null => null,
            "battery" => isl.Svc?.Battery is { Present: true, Percent: >= 0 } ? "battery" : null,
            "weather" => isl.Svc?.Weather?.Shown(isl.Cfg) != null ? "weather" : null,
            "cpu" or "ram" or "gpu" or "net" => isl.Svc?.Perf != null ? want : null,
            _ => want,
        };
    }

    /// <summary>
    /// A slot's room, fixed per kind (sized for its longest reading) so the island doesn't change width as a number
    /// goes from 9% to 10% or a rate from KB/s to MB/s.
    /// </summary>
    internal static float SlotW(Island isl, string kind) => kind switch
    {
        null => 0,
        "date" => 64,
        "time" => isl.Cfg.Use24Hour ? 38 : 58,
        "battery" => 52,
        "weather" => 46,
        "net" => 72,
        _ => 60,   // "CPU 100%"
    };

    /// <summary>The face's half width in the middle: the eyes, the time, or nothing.</summary>
    static float FaceHalf(Island isl) => isl.Cfg.IdleFace switch { "eyes" => 26, "clock" => isl.Cfg.Use24Hour ? 24 : 36, _ => 0 };
    const float SlotPad = 16, SlotGap = 12;

    /// <summary>
    /// The pill's width: the face in the middle and the wider of the two slots on both sides, so the face stays centered.
    /// Never narrower than the eyes' pill.
    /// </summary>
    internal static float RestWidth(Island isl)
    {
        float side = Math.Max(SlotW(isl, Slot(isl, true)), SlotW(isl, Slot(isl, false)));
        float face = FaceHalf(isl);
        float w = side > 0 ? 2 * (SlotPad + side + SlotGap + face) : 186;
        return Math.Max(186, w);
    }

    static void DrawSlot(Island isl, Canvas c, Box a, string kind, bool left, float t)
    {
        if (kind == null) return;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        float w = SlotW(isl, kind);
        var box = left ? new Box(a.X + SlotPad, a.Y, w, a.H) : new Box(a.Right - SlotPad - w, a.Y, w, a.H);
        var ha = left ? HAlign.Left : HAlign.Right;
        var dim = Col.White.A(0.55f * t);
        switch (kind)
        {
            case "date":
                c.Text(isl.Clock.Wall.ToString("ddd d MMM", inv), box, 11.5f, dim, FontWeight.SemiBold, ha);
                break;
            case "time":
            {
                var wall = isl.Clock.Wall;
                string time = Paint.Clock(wall, isl.Cfg.Use24Hour) + (isl.Cfg.Use24Hour ? "" : " " + wall.ToString("tt", inv));
                c.Text(time, box, 11.5f, Col.White.A(0.75f * t), FontWeight.SemiBold, ha);
                break;
            }
            case "weather":
            {
                var wx = isl.Svc.Weather.Shown(isl.Cfg);
                string temp = $"{wx.Temp:0}°";
                float pw = c.Measure(temp, 11.5f, FontWeight.SemiBold).w;
                float tx = left ? box.X + 20 : box.Right - pw;
                c.Text(temp, new Box(tx, a.Y, pw + 2, a.H), 11.5f, Col.White.A(0.75f * t), FontWeight.SemiBold);
                Paint.Weather(c, wx.Icon, left ? box.X + 8 : tx - 11, a.CY, 15, t);
                break;
            }
            case "battery":
            {
                var b = isl.Svc.Battery;
                string pct = b.Percent + "%";
                float pw = c.Measure(pct, 11.5f, FontWeight.SemiBold).w;
                bool low = !b.OnAc && b.Percent <= b.LowThreshold();
                var ink = (low ? Col.Hex(0xff453a) : Col.White).A((low ? 0.95f : 0.75f) * t);
                if (left)
                {
                    float x = Paint.MiniBattery(c, box.X, a.CY, b, t, fromLeft: true);
                    c.Text(pct, new Box(x + 5, a.Y, pw + 2, a.H), 11.5f, ink, FontWeight.SemiBold);
                }
                else
                {
                    float x = Paint.MiniBattery(c, box.Right, a.CY, b, t, fromLeft: false);
                    c.Text(pct, new Box(x - 5 - pw - 2, a.Y, pw + 2, a.H), 11.5f, ink, FontWeight.SemiBold, HAlign.Right);
                }
                break;
            }
            default:
            {
                // a small label and the reading: "CPU 12%", "RAM 44%", "GPU 22%", or the download rate
                var s = isl.Svc.Perf.Now;
                string label = kind switch { "cpu" => "CPU", "ram" => "RAM", "gpu" => "GPU", _ => "↓" };
                double v = s == null ? double.NaN : kind switch { "cpu" => s.Cpu, "ram" => s.Ram, "gpu" => s.Gpu, _ => s.Down };
                string value = kind == "net" ? DashboardPage.Rate(v) : double.IsNaN(v) ? "--" : $"{v * 100:0}%";
                float lw = c.Measure(label, 10, FontWeight.Bold).w, vw = c.Measure(value, 11.5f, FontWeight.SemiBold).w;
                float x = left ? box.X : box.Right - (lw + 4 + vw);
                c.Text(label, new Box(x, a.Y + 0.5f, lw + 2, a.H), 10, Col.White.A(0.45f * t), FontWeight.Bold);
                c.Text(value, new Box(x + lw + 4, a.Y, vw + 2, a.H), 11.5f, Col.White.A(0.8f * t), FontWeight.SemiBold);
                break;
            }
        }
    }

    /// <summary>The slots need a redraw now and then: the time and the readings move.</summary>
    static bool SlotsMove(Island isl) => Slot(isl, true) != null || Slot(isl, false) != null;
}
