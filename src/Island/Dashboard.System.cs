using System.Numerics;
using Isola.App;
using Isola.Render;
using Isola.Services;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>
/// The System tab: how hard the computer is working, at a glance. Four tiles (processor, graphics, memory, disk) with
/// the number, a line under it and the last minute as a graph; a tile opens in place into its details and the last
/// hour. Under them, a plain sentence when something stands out (an app hogging the processor, memory nearly full, a
/// drive nearly out of space), then the busiest apps, each of which can be ended (asked twice). Network and battery
/// along the bottom. The counters run once a second only while the tab is on screen (PerfService.Want).
/// </summary>
public sealed partial class DashboardPage
{
    // the four kinds, each in its own color: OKLCH lightness 80%, chroma 0.14, the hues apart
    internal static readonly Color4 CpuColor = Col.Hex(0x91bbff), GpuColor = Col.Hex(0x75d78d), RamColor = Col.Hex(0xd9a3ff), DiskColor = Col.Hex(0xffa659);
    const float SysTileH = 104, SysAppRowH = 32;
    internal const int SysApps = 4;

    string sysDetail;           // the tile opened into its details ("cpu", "gpu", "ram", "disk"), or null
    bool sysHour;               // the details' graph shows the last hour (else the last minute)
    bool sysByMemory;           // the busiest apps by memory (else by processor)
    string sysEnding; double sysEndingAt;   // the app whose End was pressed once, waiting for the second press
    double sysSeen = -1;        // when the tab was last drawn: the counters stop soon after it's gone
    bool sysAsking, sysHooked;
    /// <summary>Ends an app by its program file (tests put a stand-in here, so they never end a real one).</summary>
    internal static Func<string, int> EndApp = PerfExtras.End;

    /// <summary>The counters once a second, and the busiest apps, while the tab shows; they go back to whatever else wants them after.</summary>
    void SystemWant(PerfService perf)
    {
        if (perf == null) return;
        sysSeen = isl.Clock.Now;
        if (!sysHooked) { sysHooked = true; perf.Sampled += () => { if (sysAsking) isl.Host.RequestFrame(); }; }
        if (sysAsking) return;
        sysAsking = true;
        perf.WantApps = true;
        perf.Want("system", PerfLevel.Full);
        void Check()
        {
            if (isl.Clock.Now - sysSeen < 1.5) { Ui.After(1, Check); return; }
            sysAsking = false;
            perf.WantApps = false;
            perf.Want("system", PerfLevel.Off);
        }
        Ui.After(1, Check);
    }

    void SystemTab(Canvas c, Ux ux, Box p, float t)
    {
        var perf = isl.Svc?.Perf;
        SystemWant(perf);
        var s = perf?.Now;
        if (s == null)
        {
            SystemSkeleton(c, p, t);
            ux.Anim("sys:reveal", 0, SpringSpec.Content); ux.Snap("sys:reveal", 0);
            return;
        }
        // the first reading comes into focus out of its skeleton; later ones just update
        float rv = ux.Anim("sys:reveal", 1, SpringSpec.Content);
        if (rv < 0.995f)
        {
            SystemSkeleton(c, p, t * (1 - rv));
            c.Blurred(4 * (1 - rv), () => SystemBody(c, ux, p, t * rv, perf, s));
            return;
        }
        SystemBody(c, ux, p, t, perf, s);
    }

    void SystemSkeleton(Canvas c, Box p, float t)
    {
        double n = isl.Clock.Now;
        float tw = (p.W - 30) / 4;
        for (int i = 0; i < 4; i++) Paint.Skeleton(c, new Box(p.X + i * (tw + 10), p.Y, tw, SysTileH), 16, n, t);
        Paint.Skeleton(c, new Box(p.X + 2, p.Y + SysTileH + 18, 110, 10), 5, n, t * 0.8f);
        for (int i = 0; i < 3; i++) Paint.SkeletonRow(c, new Box(p.X, p.Y + SysTileH + 38 + i * SysAppRowH, p.W, SysAppRowH - 2), n, t * 0.8f, i);
    }

    void SystemBody(Canvas c, Ux ux, Box p, float t, PerfService perf, PerfSample s)
    {
        float footY = p.Bottom - 16;
        if (sysDetail != null) SystemDetail(c, ux, new Box(p.X, p.Y, p.W, footY - 10 - p.Y), t, perf, s);
        else
        {
            float tw = (p.W - 30) / 4;
            string[] kinds = { "cpu", "gpu", "ram", "disk" };
            for (int i = 0; i < 4; i++) SystemTile(c, ux, kinds[i], new Box(p.X + i * (tw + 10), p.Y, tw, SysTileH), t, perf, s);
            float y = p.Y + SysTileH + 12;
            // a plain sentence when something stands out; nothing when all is well. While the pointer is on the apps
            // below, their room holds: an app crossing 40% would add or drop a line each second and shift the list
            // under the pointer
            var said = Insights(s).Take(2).ToList();
            bool hold = SysHolding(ux);
            int room = hold ? sysInsightRoom : said.Count;
            sysInsightRoom = room;
            for (int k = 0; k < Math.Min(room, said.Count); k++)
            {
                var (text, kind) = said[k];
                float ly = y + k * 22;
                c.Circle(p.X + 7, ly + 9, 3, KindColor(kind).A(t));
                c.Text(text, new Box(p.X + 18, ly, p.W - 20, 18), 12.5f, Col.White.A(0.85f * t), FontWeight.Medium);
            }
            y += room * 22;
            SystemApps(c, ux, new Box(p.X, y + 4, p.W, footY - 8 - (y + 4)), t, s);
        }
        c.Text(Footer(s), new Box(p.X, footY, p.W, 16), 10.5f, Col.White.A(0.4f * t), FontWeight.Medium);
    }

    internal static Color4 KindColor(string kind) => kind switch { "gpu" => GpuColor, "ram" => RamColor, "disk" => DiskColor, "battery" => Col.Hex(0x75d78d), _ => CpuColor };
    static string KindName(string kind) => kind switch { "gpu" => "Graphics", "ram" => "Memory", "disk" => "Disk", _ => "Processor" };

    /// <summary>The tile's number and the line under it.</summary>
    internal static (string big, string sub) TileText(string kind, PerfSample s)
    {
        switch (kind)
        {
            case "cpu":
            {
                var bits = new List<string>();
                if (!double.IsNaN(s.CpuMhz)) bits.Add($"{s.CpuMhz / 1000:0.0} GHz");
                if (!double.IsNaN(s.CpuTemp)) bits.Add($"{s.CpuTemp:0}°C");
                return (Pct(s.Cpu), bits.Count > 0 ? string.Join(" · ", bits) : $"{s.Cores.Length} cores");
            }
            case "gpu":
            {
                var g = s.Gpus.FirstOrDefault();
                if (g == null && double.IsNaN(s.Gpu)) return ("--", "Not available");
                string sub = g == null ? "" : !double.IsNaN(g.Decode) && g.Decode >= 0.05 ? $"Video {g.Decode * 100:0}%" : ShortGpu(g.Name);
                if (g != null && !double.IsNaN(g.Temp) && sub.Length < 14) sub += $" · {g.Temp:0}°C";
                return (Pct(g?.Use ?? s.Gpu), sub);
            }
            case "ram":
                return (Pct(s.Ram), double.IsNaN(s.RamUsed) || double.IsNaN(s.RamTotal) ? "" : $"{Gb(s.RamUsed)} of {Gb(s.RamTotal)} GB");
            default:
            {
                var d = s.Disks.OrderByDescending(x => x.Busy).FirstOrDefault();
                string sub = d == null ? "" : d.Read + d.Write < 64 * 1024 ? "Idle" : $"{Rate(d.Read + d.Write)}";
                return (Pct(s.Disk), sub);
            }
        }
    }

    static string Pct(double v) => double.IsNaN(v) ? "--" : $"{Math.Clamp(v, 0, 1) * 100:0}%";
    static string Gb(double bytes) => $"{bytes / (1024.0 * 1024 * 1024):0.0}";

    /// <summary>"RTX 5050" from "NVIDIA GeForce RTX 5050 Laptop GPU", "Radeon 780M" from "AMD Radeon 780M Graphics".</summary>
    internal static string ShortGpu(string name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var words = name.Replace("(R)", " ").Replace("(TM)", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is not ("NVIDIA" or "GeForce" or "AMD" or "Intel" or "Laptop" or "GPU" or "Graphics" or "Microsoft")).ToList();
        return words.Count == 0 ? name : string.Join(' ', words.Take(3));
    }

    /// <summary>Bytes a second, short: "820 KB/s", "12 MB/s", "1.2 GB/s".</summary>
    internal static string Rate(double bps)
    {
        if (double.IsNaN(bps)) return "--";
        if (bps < 1024 * 1024) return $"{bps / 1024:0} KB/s";
        if (bps < 10.0 * 1024 * 1024) return $"{bps / (1024 * 1024):0.0} MB/s";
        if (bps < 1024.0 * 1024 * 1024) return $"{bps / (1024 * 1024):0} MB/s";
        return $"{bps / (1024.0 * 1024 * 1024):0.0} GB/s";
    }

    /// <summary>Bytes, short: "640 MB", "1.2 GB", "412 GB".</summary>
    internal static string Size(double b)
    {
        if (double.IsNaN(b)) return "--";
        double gb = b / (1024.0 * 1024 * 1024);
        if (gb < 1) return $"{b / (1024 * 1024):0} MB";
        return gb < 100 ? $"{gb:0.0} GB" : $"{gb:0} GB";
    }

    List<double> History(PerfService perf, string kind, bool hour) => kind switch
    {
        "gpu" => hour ? perf.Hour.Gpu : perf.Gpu,
        "ram" => hour ? perf.Hour.Ram : perf.Ram,
        "disk" => hour ? perf.Hour.Disk : perf.Disk,
        _ => hour ? perf.Hour.Cpu : perf.Cpu,
    };

    void SystemTile(Canvas c, Ux ux, string kind, Box b, float t, PerfService perf, PerfSample s)
    {
        string id = "sys:tile:" + kind;
        ux.Add(id, b, () => { sysDetail = kind; ux.Forget("sys:in"); isl.Retarget(); }, 16);
        float h = ux.HoverT(id), pr = ux.PressT(id);
        var tb = b.Scale(1 - 0.03f * pr);
        var col = KindColor(kind);
        c.Fill(tb, Col.White.A((0.05f + 0.03f * h) * t), 16);
        var (big, sub) = TileText(kind, s);
        c.Circle(tb.X + 17, tb.Y + 19, 3.5f, col.A(t));
        c.Text(KindName(kind), new Box(tb.X + 26, tb.Y + 10, tb.W - 30, 18), 11.5f, Col.White.A(0.6f * t), FontWeight.SemiBold);
        c.Text(big, new Box(tb.X + 13, tb.Y + 28, tb.W - 20, 32), 26, Col.White.A(t), FontWeight.SemiBold);
        c.Text(sub, new Box(tb.X + 14, tb.Y + 58, tb.W - 22, 16), 11, Col.White.A(0.5f * t), FontWeight.Medium);
        Spark(c, new Box(tb.X + 10, tb.Bottom - 26, tb.W - 20, 18), History(perf, kind, false), PerfService.HistoryLength, col, t);
    }

    /// <summary>
    /// A history as a line with a soft fill under it, newest at the right edge; 0..1 maps to the box's height. Gaps
    /// (NaN, the counters off) break the line instead of joining across.
    /// </summary>
    internal static void Spark(Canvas c, Box b, IReadOnlyList<double> hist, int slots, Color4 col, float t, float width = 1.5f)
    {
        if (hist == null || hist.Count < 2) return;
        float step = b.W / (slots - 1), x0 = b.Right - step * (hist.Count - 1);
        float Y(double v) => b.Bottom - b.H * (float)Math.Clamp(v, 0, 1);
        using var fill = c.Linear(new Vector2(0, b.Y), new Vector2(0, b.Bottom), (0, col.A(0.28f * t)), (1, col.A(0)));
        for (int i = 1; i < hist.Count; i++)
        {
            double v0 = hist[i - 1], v1 = hist[i];
            if (double.IsNaN(v0) || double.IsNaN(v1)) continue;
            float xa = x0 + step * (i - 1), xb = x0 + step * i, ya = Y(v0), yb = Y(v1);
            float top = Math.Min(ya, yb);
            c.Fill(new Box(xa, top, xb - xa + 0.6f, b.Bottom - top), fill);
            c.Line(xa, ya, xb, yb, col.A(0.95f * t), width, c.RoundCap);
        }
    }

    /// <summary>
    /// What stands out right now, in a sentence each, the most pressing first: an app hogging the processor, memory or
    /// Windows' memory limit nearly reached, a drive nearly full or flat out, a hot part. Empty when all is well, so
    /// the tab isn't a list of warnings on a quiet computer.
    /// </summary>
    internal static List<(string text, string kind)> Insights(PerfSample s)
    {
        var list = new List<(string, string, double)>();   // text, kind, how pressing
        var hog = s.TopCpu?.FirstOrDefault();
        if (hog != null && hog.Cpu >= 0.4) list.Add(($"{hog.Name} is using {hog.Cpu * 100:0}% of the processor", "cpu", hog.Cpu));
        else if (s.Cpu >= 0.9) list.Add(($"The processor is at {s.Cpu * 100:0}%", "cpu", s.Cpu));
        if (s.Ram >= 0.9)
        {
            var big = s.TopMemory?.FirstOrDefault();
            list.Add(($"Memory is nearly full ({s.Ram * 100:0}%)" + (big != null ? $"; {big.Name} uses the most, {Size(big.Memory)}" : ""), "ram", s.Ram + 0.05));
        }
        else if (!double.IsNaN(s.Committed) && s.CommitLimit > 0 && s.Committed / s.CommitLimit >= 0.92)
            list.Add(("Windows is close to its memory limit; closing an app will keep it from slowing down", "ram", s.Committed / s.CommitLimit));
        foreach (var d in s.Drives)
            if (d.Total > 0 && (d.Free / d.Total < 0.05 || d.Free < 5.0 * 1024 * 1024 * 1024))
                list.Add(($"{d.Letter} is nearly full: {Size(d.Free)} left", "disk", d.Windows ? 1.1 : 0.95));
        var busy = s.Disks.OrderByDescending(d => d.Busy).FirstOrDefault();
        if (busy != null && busy.Busy >= 0.95 && busy.Read + busy.Write > 1024 * 1024)
            list.Add(($"{(busy.Letters.Length > 0 ? busy.Letters : "A disk")} is flat out ({Rate(busy.Read + busy.Write)})", "disk", 0.8));
        var hotGpu = s.Gpus.FirstOrDefault(g => !double.IsNaN(g.Temp) && g.Temp >= 87);
        if (hotGpu != null) list.Add(($"The graphics card is running hot ({hotGpu.Temp:0}°C)", "gpu", 0.9));
        if (!double.IsNaN(s.CpuTemp) && s.CpuTemp >= 95) list.Add(($"The processor is running hot (about {s.CpuTemp:0}°C)", "cpu", 0.9));
        return list.OrderByDescending(x => x.Item3).Select(x => (x.Item1, x.Item2)).ToList();
    }

    /// <summary>Network, Wi-Fi, battery and uptime along the bottom, each only when there's something to say.</summary>
    internal static string Footer(PerfSample s)
    {
        var bits = new List<string>();
        if (!double.IsNaN(s.Down)) bits.Add($"↓ {Rate(s.Down)}  ↑ {Rate(s.Up)}");
        if (s.WifiBars >= 0) bits.Add(s.WifiBars >= 4 ? "Wi-Fi at full signal" : $"Wi-Fi {s.WifiBars} of 4 bars");
        if (s.Battery is { } bt)
        {
            string b = $"Battery {bt.Percent:0}%";
            if (bt.Charging && !double.IsNaN(bt.RateW) && bt.RateW > 0.5) b += $", charging at {bt.RateW:0} W";
            else if (bt.Charging) b += ", charging";
            else if (!bt.OnAc && !double.IsNaN(bt.SecondsLeft) && bt.SecondsLeft > 0) b += $", {Span(TimeSpan.FromSeconds(bt.SecondsLeft))} left";
            else if (bt.OnAc) b += ", plugged in";
            bits.Add(b);
        }
        if (s.Uptime > TimeSpan.Zero) bits.Add("Up " + Span(s.Uptime));
        return string.Join("  ·  ", bits);
    }

    /// <summary>"45 min", "3 h 20 min", "6 days".</summary>
    internal static string Span(TimeSpan d)
    {
        if (d.TotalHours < 1) return $"{Math.Max(1, (int)d.TotalMinutes)} min";
        if (d.TotalDays < 1) return d.Minutes == 0 ? $"{(int)d.TotalHours} h" : $"{(int)d.TotalHours} h {d.Minutes} min";
        int days = (int)d.TotalDays;
        return days == 1 ? "1 day" : $"{days} days";
    }

    // ---- the busiest apps -------------------------------------------------------------

    void SystemApps(Canvas c, Ux ux, Box area, float t, PerfSample s)
    {
        c.Text("Busiest apps", new Box(area.X + 2, area.Y, 200, 18), 11, Col.White.A(0.45f * t), FontWeight.SemiBold);
        ux.Pill("sys:bycpu", new Box(area.Right - 152, area.Y - 2, 76, 22), "Processor", () => sysByMemory = false, Col.White, '\0', !sysByMemory, 11);
        ux.Pill("sys:byram", new Box(area.Right - 72, area.Y - 2, 72, 22), "Memory", () => sysByMemory = true, Col.White, '\0', sysByMemory, 11);
        var apps = sysByMemory ? s.TopMemory : s.TopCpu;
        float y = area.Y + 26;
        int rows = Math.Max(0, Math.Min(SysApps, (int)((area.Bottom - y) / SysAppRowH)));
        apps = HeldApps(ux, apps, rows);
        if (apps == null)
        {
            // the list costs more to read than the counters: it comes a moment after them
            for (int i = 0; i < Math.Min(3, rows); i++) Paint.SkeletonRow(c, new Box(area.X, y + i * SysAppRowH, area.W, SysAppRowH - 2), isl.Clock.Now, t * 0.8f, i);
            return;
        }
        if (sysEnding != null && isl.Clock.Now - sysEndingAt > 4) sysEnding = null;   // a first press forgotten
        var col = sysByMemory ? RamColor : CpuColor;
        double top = apps.Count > 0 ? Math.Max(sysByMemory ? apps[0].Memory : apps[0].Cpu, 1e-9) : 1;
        for (int i = 0; i < Math.Min(rows, apps.Count); i++)
        {
            var a = apps[i];
            var row = new Box(area.X, y, area.W, SysAppRowH - 4);
            y += SysAppRowH;
            // keyed by the app, not the place: the hover and End stay with it
            string key = AppKey(a), rid = "sys:app:" + key;
            // hoverable (a zone with no action isn't): hovering the row brings up its End
            ux.Add(rid, row, () => { }, 10, CursorKind.Arrow);
            float h = ux.HoverT(rid);
            if (h > 0.01f) c.Fill(row, Col.White.A(0.05f * h * t), 10);
            // the app's initial in a tile, then its name, a bar of its share against the busiest, and the number
            var tile = Box.Centered(row.X + 16, row.CY, 22, 22);
            c.Fill(tile, col.A(0.18f * t), 6);
            c.Text(a.Name.Length > 0 ? a.Name[..1].ToUpperInvariant() : "?", tile, 11, col.A(t), FontWeight.SemiBold, HAlign.Center);
            string val = sysByMemory ? Size(a.Memory) : $"{a.Cpu * 100:0.#}%";
            string name = a.Processes > 1 ? $"{a.Name}  ({a.Processes})" : a.Name;
            float endW = 84, valX = row.Right - endW - 70;
            c.Text(name, new Box(row.X + 36, row.Y, valX - row.X - 150, row.H), 12.5f, Col.White.A(0.9f * t), FontWeight.Medium);
            var bar = new Box(valX - 106, row.CY - 2, 96, 4);
            c.Fill(bar, Col.White.A(0.08f * t), 2);
            c.Fill(new Box(bar.X, bar.Y, Math.Max(4, bar.W * (float)Math.Clamp((sysByMemory ? a.Memory : a.Cpu) / top, 0, 1)), bar.H), col.A(0.85f * t), 2);
            c.Text(val, new Box(valX, row.Y, 64, row.H), 12.5f, Col.White.A(0.85f * t), FontWeight.SemiBold, HAlign.Right);
            if (!PerfExtras.CanEnd(a.Exe)) continue;
            // End asks twice: the first press turns it red and says what it will do
            bool asking = sysEnding == a.Exe;
            var eb = new Box(row.Right - endW + 6, row.CY - 11, endW - 10, 22);
            float shown = asking ? 1 : Math.Max(h, ux.HoverT("sys:end:" + key));
            if (shown < 0.02f) continue;
            string exe = a.Exe, label = asking ? "End app?" : "End";
            c.Push(null, shown);
            ux.Pill("sys:end:" + key, eb, label, () =>
            {
                if (sysEnding != exe) { sysEnding = exe; sysEndingAt = isl.Clock.Now; return; }
                sysEnding = null;
                Log.I("perf", $"ending {exe} from the System tab");
                _ = Task.Run(() => EndApp(exe));
            }, asking ? Col.Hex(0xff6961) : Col.White, '\0', asking, 11);
            c.Pop();
        }
        if (apps.Count == 0) c.Text("Nothing busy right now", new Box(area.X + 2, y, area.W, 20), 12, Col.White.A(0.45f * t), FontWeight.Medium);
    }

    static string AppKey(AppUse a) => string.IsNullOrEmpty(a.Exe) ? a.Name : a.Exe;

    /// <summary>
    /// The list re-sorts with every reading (once a second), so the app under the pointer slid away mid-hover and its
    /// End went with it, or a row's End came and went as an app that can't be ended moved in. While the pointer is
    /// over the list, or an End waits for its second press, the order holds: each app keeps its row and its numbers
    /// update in place. An app that's gone (ended) leaves; a new one waits. It re-sorts a moment after the pointer
    /// leaves.
    /// </summary>
    List<AppUse> HeldApps(Ux ux, List<AppUse> fresh, int rows)
    {
        if (fresh == null) return null;
        bool hold = SysHolding(ux) && sysHeld != null && sysHeldByMemory == sysByMemory;
        if (!hold)
        {
            sysHeld = fresh.Take(rows).Select(AppKey).ToList(); sysHeldByMemory = sysByMemory;
            return fresh;
        }
        var byKey = fresh.GroupBy(AppKey).ToDictionary(g => g.Key, g => g.First());
        sysHeld.RemoveAll(k => !byKey.ContainsKey(k));
        return sysHeld.Select(k => byKey[k]).ToList();
    }
    /// <summary>Whether the pointer is on the apps (or was a moment ago), or an End waits for its second press.</summary>
    bool SysHolding(Ux ux)
    {
        string hot = ux.Hot;
        bool over = hot != null && (hot.StartsWith("sys:app:", StringComparison.Ordinal) || hot.StartsWith("sys:end:", StringComparison.Ordinal));
        if (over || sysEnding != null) sysOverAt = isl.Clock.Now;
        return isl.Clock.Now - sysOverAt < 0.4;
    }
    List<string> sysHeld; bool sysHeldByMemory; double sysOverAt = double.NegativeInfinity; int sysInsightRoom;
    /// <summary>The busiest apps' order as shown (tests).</summary>
    internal IReadOnlyList<string> SysHeldForTest => sysHeld;

    // ---- a tile opened up --------------------------------------------------------------

    void SystemDetail(Canvas c, Ux ux, Box card, float t, PerfService perf, PerfSample s)
    {
        string kind = sysDetail;
        var col = KindColor(kind);
        float a = ux.AnimFrom("sys:in", 0, 1, SpringSpec.Content);
        var b = card.Scale(0.97f + 0.03f * a);
        c.Push(null, a);
        c.Fill(b, Col.White.A(0.06f * t), 16);
        void Close() { sysDetail = null; isl.Retarget(); }
        ux.Add("sys:detail", b, null, 16, CursorKind.Arrow);
        ux.IconButton("sys:close", b.Right - 22, b.Y + 22, 26, Glyph.Close, Close, null, 10).Back = true;
        ux.Pill("sys:min", new Box(b.Right - 190, b.Y + 11, 70, 22), "Minute", () => sysHour = false, Col.White, '\0', !sysHour, 11);
        ux.Pill("sys:hour", new Box(b.Right - 116, b.Y + 11, 70, 22), "Hour", () => sysHour = true, Col.White, '\0', sysHour, 11);
        var (big, sub) = TileText(kind, s);
        c.Circle(b.X + 21, b.Y + 22, 4, col.A(t));
        c.Text(KindName(kind), new Box(b.X + 32, b.Y + 12, 200, 20), 13, Col.White.A(0.75f * t), FontWeight.SemiBold);
        c.Text(big, new Box(b.X + 16, b.Y + 34, 140, 40), 32, Col.White.A(t), FontWeight.SemiBold);
        c.Text(sub, new Box(b.X + 18, b.Y + 74, 220, 16), 11.5f, Col.White.A(0.55f * t), FontWeight.Medium);

        // the graph: the last minute or hour, with a faint line at half
        var g = new Box(b.X + 16, b.Y + 100, b.W * 0.5f - 16, b.Bottom - 34 - (b.Y + 100));
        c.Line(g.X, g.Y + g.H / 2, g.Right, g.Y + g.H / 2, Col.White.A(0.06f * t), 1);
        c.Line(g.X, g.Bottom, g.Right, g.Bottom, Col.White.A(0.1f * t), 1);
        var hist = History(perf, kind, sysHour);
        int slots = sysHour ? PerfHour.Minutes : PerfService.HistoryLength;
        Spark(c, g, hist, slots, col, t, 2);
        bool empty = hist.Count(v => !double.IsNaN(v)) < 2;
        if (empty) c.Text(sysHour ? "The hour fills in as Isola runs" : "Collecting...", g, 11.5f, Col.White.A(0.4f * t), FontWeight.Medium, HAlign.Center);
        c.Text(sysHour ? "1 hour ago" : "60 s ago", new Box(g.X, g.Bottom + 4, 100, 14), 10, Col.White.A(0.35f * t), FontWeight.Medium);
        c.Text("now", new Box(g.Right - 60, g.Bottom + 4, 60, 14), 10, Col.White.A(0.35f * t), FontWeight.Medium, HAlign.Right);

        // the details: label and value, down the right half
        var rows = DetailRows(kind, s);
        float rx = b.X + b.W * 0.5f + 16, rw = b.Right - 16 - rx, ry = b.Y + 46;
        foreach (var (k, v) in rows)
        {
            if (ry > b.Bottom - 24) break;
            c.Text(k, new Box(rx, ry, rw * 0.5f, 18), 11.5f, Col.White.A(0.5f * t), FontWeight.Medium);
            c.Text(v, new Box(rx + rw * 0.42f, ry, rw * 0.58f, 18), 12, Col.White.A(0.9f * t), FontWeight.SemiBold, HAlign.Right);
            ry += 22;
        }
        // the processor's cores, each a small bar, under the details
        if (kind == "cpu" && s.Cores.Length > 0 && ry < b.Bottom - 40)
        {
            int n = s.Cores.Length;
            var (cw, gap) = CoreBars(rw, n);
            float ch = Math.Min(40, b.Bottom - 20 - (ry + 8));
            for (int i = 0; i < n; i++)
            {
                var cb = new Box(rx + i * (cw + gap), ry + 8, cw, ch);
                c.Fill(cb, Col.White.A(0.07f * t), 3);
                float f = (float)Math.Clamp(s.Cores[i], 0, 1);
                if (f > 0.01f) c.Fill(new Box(cb.X, cb.Bottom - cb.H * f, cb.W, cb.H * f), col.A(0.85f * t), 3);
            }
        }
        c.Pop();
    }

    /// <summary>How wide each core's bar is and the gap between them: closer together the more there are, so 128 still fit.</summary>
    internal static (float w, float gap) CoreBars(float room, int n)
    {
        float gap = Math.Min(3, room / n * 0.25f);
        return (Math.Min(14, (room - (n - 1) * gap) / n), gap);
    }

    /// <summary>The opened tile's details, as label and value.</summary>
    internal static List<(string k, string v)> DetailRows(string kind, PerfSample s)
    {
        var rows = new List<(string, string)>();
        switch (kind)
        {
            case "cpu":
                if (!double.IsNaN(s.CpuMhz)) rows.Add(("Speed", $"{s.CpuMhz / 1000:0.00} GHz"));
                if (!double.IsNaN(s.CpuTemp)) rows.Add(("Temperature", $"about {s.CpuTemp:0}°C"));
                if (s.Cores.Length > 0) rows.Add(("Logical processors", $"{s.Cores.Length}"));
                if (s.Uptime > TimeSpan.Zero) rows.Add(("Up for", Span(s.Uptime)));
                break;
            case "gpu":
                foreach (var g in s.Gpus.Take(2))
                {
                    rows.Add((ShortGpu(g.Name), Pct(g.Use)));
                    if (!double.IsNaN(g.Decode)) rows.Add(("  Video", Pct(g.Decode)));
                    if (!double.IsNaN(g.VramTotal) && g.VramTotal > 0) rows.Add(("  Memory", $"{Size(g.VramUsed)} of {Size(g.VramTotal)}"));
                    if (!double.IsNaN(g.Temp)) rows.Add(("  Temperature", $"{g.Temp:0}°C"));
                }
                if (rows.Count == 0) rows.Add(("Graphics", "Not available"));
                break;
            case "ram":
                if (!double.IsNaN(s.RamUsed)) rows.Add(("In use", Size(s.RamUsed)));
                if (!double.IsNaN(s.RamTotal) && !double.IsNaN(s.RamUsed)) rows.Add(("Available", Size(s.RamTotal - s.RamUsed)));
                if (!double.IsNaN(s.Cached)) rows.Add(("Cached", Size(s.Cached)));
                if (!double.IsNaN(s.Committed) && !double.IsNaN(s.CommitLimit)) rows.Add(("Committed", $"{Size(s.Committed)} of {Size(s.CommitLimit)}"));
                if (!double.IsNaN(s.RamTotal)) rows.Add(("Installed", Size(s.RamTotal)));
                break;
            default:
                foreach (var d in s.Disks.Take(2))
                {
                    rows.Add((d.Letters.Length > 0 ? d.Letters : "Disk", Pct(d.Busy) + " busy"));
                    rows.Add(("  Read, write", $"{Rate(d.Read)}, {Rate(d.Write)}"));
                }
                foreach (var d in s.Drives.Take(3)) rows.Add(($"{d.Letter} free", $"{Size(d.Free)} of {Size(d.Total)}"));
                break;
        }
        return rows;
    }
}
