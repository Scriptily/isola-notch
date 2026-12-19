using Isola.App;
using Isola.Native;
using Isola.Render;
using Isola.Shell;
using Monitor = Isola.Shell.Monitor;
using Tool = Isola.App.Annotations.Tool;

namespace Isola.Tests;

/// <summary>
/// The frames of the README's capture-mode animation: a real capture overlay over a made-up desktop, driven through
/// its own mouse handlers (moves, clicks on its bars, drags, typing) the way a person would, one frame every 50 ms,
/// and never shown. tools/readme-media/capture.py draws the desktop, adds the pointer, and makes the WebP.
/// </summary>
static partial class CaptureShots
{
    // 20 for the README's WebP; the Store trailer (store/trailer) asks for 60
    static readonly int Fps = int.TryParse(Environment.GetEnvironmentVariable("CAPTURE_FPS"), out var f) && f > 0 ? f : 20;

    sealed class Layout
    {
        public int W, H;
        public uint Dpi;
        public string Backdrop;
        public int[] Window, Area, Chart, Para, Email, Note, Swatch, Start;
        public bool Trailer;

        public static Layout Read(string file)
        {
            var j = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            int[] A(string k) => j[k]!.AsArray().Select(v => (int)v!).ToArray();
            return new Layout
            {
                W = (int)j["W"]!, H = (int)j["H"]!, Dpi = (uint)(int)j["Dpi"]!, Backdrop = (string)j["Backdrop"]!,
                Window = A("Window"), Area = A("Area"), Chart = A("Chart"), Para = A("Para"), Email = A("Email"),
                Note = A("Note"), Swatch = A("Swatch"), Start = A("Start"), Trailer = j["Trailer"] is { } tr && (bool)tr,
            };
        }
    }

    public static void Reel(string dir, string layoutFile)
    {
        SetProcessDpiAwarenessContext(-4);
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(dir, "f*.png")) File.Delete(f);
        Gfx.Init(false);
        var L = Layout.Read(layoutFile);
        int W = L.W, H = L.H;
        var desk = new Shot(0, 0, W, H, File.ReadAllBytes(L.Backdrop));
        var m = new Monitor(0, @"\\.\DISPLAY1", new RECT(0, 0, W, H), L.Dpi, true);
        float k = L.Dpi / 96f;
        static RECT R(int[] a) => new(a[0], a[1], a[2], a[3]);
        static POINT Mid(int[] a) => new((a[0] + a[2]) / 2, (a[1] + a[3]) / 2);
        var windows = new List<RECT> { R(L.Window) };

        var log = new List<string>();
        int frame = 0;
        POINT cur = new(L.Start[0], L.Start[1]);
        CaptureOverlay o = null;
        string click = "";

        // one frame: the overlay drawn (or the plain desktop while it's closed), and where the pointer is and which
        void Snap(string phase = null)
        {
            int cursor = 32512;   // IDC_ARROW
            if (o != null && phase == null)
            {
                Save(o, W, H, Path.Combine(dir, $"f{frame:D4}.png"));
                cursor = o.CursorId();
            }
            log.Add($"{frame} {cur.X} {cur.Y} {cursor} {(click.Length > 0 ? click : "-")} {phase ?? "overlay"}");
            click = "";
            frame++;
        }
        void Hold(double s, string phase = null) { for (int i = 0; i < (int)Math.Round(s * Fps); i++) Snap(phase); }
        // slow in, slow out, along a slight arc, the way a hand moves a mouse
        void Glide(POINT to, double s, string phase = null)
        {
            var from = cur;
            float dx = to.X - from.X, dy = to.Y - from.Y, len = MathF.Sqrt(dx * dx + dy * dy);
            // an unhurried hand: about half the screen's width a second, so the eye can follow each move
            s = Math.Max(s, len / (W * (L.Trailer ? 1.9 : 0.55)));
            int n = Math.Max(1, (int)Math.Round(s * Fps));
            float bow = Math.Min(40, len * 0.12f);
            for (int i = 1; i <= n; i++)
            {
                float t = i / (float)n, e = t < 0.5f ? 4 * t * t * t : 1 - MathF.Pow(-2 * t + 2, 3) / 2;
                float arc = MathF.Sin(MathF.PI * e) * bow;
                float nx = len > 0 ? -dy / len : 0, ny = len > 0 ? dx / len : 0;
                cur = new POINT((int)MathF.Round(from.X + dx * e + nx * arc), (int)MathF.Round(from.Y + dy * e + ny * arc));
                o?.Moved(cur, false);
                Snap(phase);
            }
        }
        // a drag is a straighter line, at an even pace with eased ends
        void Drag(POINT from, POINT to, double s)
        {
            Glide(from, L.Trailer ? 0.17 : 0.5);
            Hold(L.Trailer ? 0.05 : 0.15);
            o.LeftDown(cur); click = "down";
            Snap();
            float ddx = to.X - from.X, ddy = to.Y - from.Y;
            s = Math.Max(s, MathF.Sqrt(ddx * ddx + ddy * ddy) / (W * (L.Trailer ? 1.3 : 0.45)));
            int n = Math.Max(1, (int)Math.Round(s * Fps));
            for (int i = 1; i <= n; i++)
            {
                float t = i / (float)n, e = t < 0.5f ? 2 * t * t : 1 - MathF.Pow(-2 * t + 2, 2) / 2;
                cur = new POINT((int)MathF.Round(from.X + (to.X - from.X) * e), (int)MathF.Round(from.Y + (to.Y - from.Y) * e));
                o.Moved(cur, false);
                Snap();
            }
            o.LeftUp(cur);
            Hold(L.Trailer ? 0.05 : 0.25);
        }
        void ClickButton(string id, double glide = 0.6)
        {
            Snap();   // drawn once, so the bars' boxes are known
            var b = o.ButtonRect(id) ?? throw new Exception("no button " + id);
            Glide(new POINT((b.Left + b.Right) / 2, (b.Top + b.Bottom) / 2), glide);
            Hold(L.Trailer ? 0.04 : 0.18);
            o.LeftDown(cur); o.LeftUp(cur); click = "click";
            o.Moved(cur, false);
            Hold(L.Trailer ? 0.05 : 0.35);
        }
        void Open(CaptureOverlay.Kind kind)
        {
            o = CaptureOverlay.ForTest(kind, m, desk, windows);
            o.IsDown = _ => false;
            o.Moved(cur, false);
        }
        void Close() => o = null;

        // the trailer's recording: the frame around the area and the bar under it, as RecordingControls places and
        // draws them, its clock a second on at the end; the pointer wanders inside, then presses Stop
        void Recording(RECT area, double seconds, double stopAt, int from)
        {
            int line = Math.Max(2, (int)MathF.Round(2 * k));
            var all = new RECT(0, 0, W, H);
            var frameAround = RecordingControls.Edges(area, line, 1, all);
            var (bw, bh) = RecordingControls.PillSize(k);
            var bar = RecordingControls.PlacePill(area, all, bw, bh, (int)(10 * k));
            for (int s = 0; s <= 3; s++)
            {
                var rc = RecordingControls.ForTest(L.Dpi, "Video", TimeSpan.FromSeconds(6 + s));
                File.WriteAllBytes(Path.Combine(dir, $"pill{s}.bgra"), Pixels(ctx => { ctx.Clear(new Vortice.Mathematics.Color4(0, 0, 0, 0)); rc.Render(ctx); }, bw, bh, true));
            }
            string Phase() => "rec:" + Math.Min(3, (frame - from + Fps / 2) / Fps);
            void To(POINT p, double s)
            {
                var a = cur; int n = (int)(s * Fps);
                for (int i = 1; i <= n; i++) { float t = i / (float)n, e = t * t * (3 - 2 * t); cur = new POINT((int)(a.X + (p.X - a.X) * e), (int)(a.Y + (p.Y - a.Y) * e - 40 * MathF.Sin(MathF.PI * e))); Snap(Phase()); }
            }
            To(new POINT(L.Swatch[0] + 30, L.Swatch[1] - 30), 0.7);
            Hold(0.1, Phase());
            To(new POINT(bar.Left + (int)(bw * 0.74), bar.Top + bh / 2), stopAt - 0.9);
            Hold(0.1, Phase());
            click = "click"; Snap(Phase());
            Hold(seconds - stopAt, "plain");
            File.WriteAllLines(Path.Combine(dir, "frames.txt"), log);
            string A(RECT r) => $"[{r.Left},{r.Top},{r.Right},{r.Bottom}]";
            File.WriteAllText(Path.Combine(dir, "rec.json"), $"{{\"fps\":{Fps},\"from\":{from},\"edges\":[{string.Join(",", frameAround.Select(A))}],\"pill\":{A(bar)}}}");
            Console.WriteLine($"{from} frames ({from / (double)Fps:0.00} s), then {frame - from} recording -> {dir}");
        }

        if (L.Trailer)
        {
            // the Store trailer's few seconds: the window's inside dragged out, a few words typed, an arrow from
            // them to the chart, the address blurred, copied; then the same area being recorded, stopped with a click
            int gap = (int)(6 * k);
            Hold(0.12, "plain");
            Open(CaptureOverlay.Kind.Screenshot);
            Drag(new POINT(L.Area[0], L.Area[1]), new POINT(L.Area[2], L.Area[3]), 0.45);
            ClickButton("tool:" + Tool.Text, 0.28);
            Glide(new POINT(L.Note[0], L.Note[1] - (int)(7 * k)), 0.25);
            o.LeftDown(cur); o.LeftUp(cur); click = "click";
            Snap();
            foreach (char ch in "Best week yet") { o.Marks.Char(ch, false); Hold(0.025); }
            Hold(0.05);
            ClickButton("tool:" + Tool.Arrow, 0.28);
            Drag(new POINT(L.Note[0] + (int)(175 * k), L.Note[1] - (int)(2 * k)), new POINT(L.Chart[0] - (int)(12 * k), L.Chart[1] + (int)(42 * k)), 0.34);
            ClickButton("tool:" + Tool.Soften, 0.28);
            Drag(new POINT(L.Email[0] - gap, L.Email[1] - gap), new POINT(L.Email[2] + gap, L.Email[3] + gap), 0.3);
            Glide(new POINT((L.Area[0] + L.Area[2]) / 2 - (int)(60 * k), (L.Area[1] + L.Area[3]) / 2 + (int)(60 * k)), 0.25);
            // on the beat (0.4644 s): copied on the tenth, recording from the eleventh
            if (frame > 278) Console.WriteLine($"late for the copy: frame {frame}, 278 wanted");
            while (frame < 278) Snap();
            click = "double"; Snap();
            Close();
            Hold(0.1, "flash");
            while (frame < 307) Snap("plain");
            int recordedFrom = frame;
            cur = new POINT(L.Swatch[0] - (int)(120 * k), L.Swatch[3] - (int)(40 * k));
            Recording(new RECT(L.Area[0], L.Area[1], L.Area[2], L.Area[3]), 2.32, 2.04, recordedFrom);
            return;
        }

        // 1. A screenshot: the window under the pointer, an area dragged out, drawn on, a drawing moved and recolored
        Hold(0.4, "plain");
        Open(CaptureOverlay.Kind.Screenshot);
        Glide(Mid(L.Chart), 0.55);
        Hold(0.35);
        Drag(new POINT(L.Area[0], L.Area[1]), new POINT(L.Area[2], L.Area[3]), 0.7);
        Hold(0.2);
        ClickButton("tool:" + Tool.Rect);
        int pad = (int)(8 * k);
        Drag(new POINT(L.Chart[0] - pad, L.Chart[1] - pad), new POINT(L.Chart[2] + pad, L.Chart[3] + pad), 0.5);
        Hold(0.1);
        ClickButton("tool:" + Tool.Text);
        Glide(new POINT(L.Note[0] - (int)(60 * k), L.Note[1] + (int)(8 * k)), 0.3);
        o.LeftDown(cur); o.LeftUp(cur); click = "click";
        Snap();
        foreach (char ch in "Best week yet")
        {
            o.Marks.Char(ch, false);
            Hold(0.08);
        }
        Hold(0.2);
        ClickButton("tool:" + Tool.Blur);
        Drag(new POINT(L.Email[0] - 4, L.Email[1] - 4), new POINT(L.Email[2] + 4, L.Email[3] + 4), 0.4);
        Hold(0.15);
        // the box picked up by its line and nudged, then recolored
        var line = new POINT(L.Chart[0] - pad, (L.Chart[1] + L.Chart[3]) / 2);
        Drag(line, new POINT(line.X - (int)(10 * k), line.Y + (int)(6 * k)), 0.3);
        Hold(0.1);
        ClickButton("color:4");
        Hold(0.35);
        Glide(new POINT((L.Area[0] + L.Area[2]) / 2 + 30, (L.Area[1] + L.Area[3]) / 2 + 60), 0.35);
        Hold(0.1);
        click = "double"; Snap();
        Close();
        Hold(0.1, "flash");
        Hold(0.5, "plain");

        // 2. Text: the mode bar, an area over the paragraph, its text copied
        Open(CaptureOverlay.Kind.Screenshot);
        ClickButton("mode:" + CaptureOverlay.Kind.Text);
        Drag(new POINT(L.Para[0] - 6, L.Para[1] - 6), new POINT(L.Para[2] + 6, L.Para[3] + 6), 0.55);
        Hold(0.15);
        Glide(Mid(L.Para), 0.25);
        click = "double"; Snap();
        Close();
        Hold(0.5, "plain");

        // 3. A color: the magnifier over a bar of the chart, clicked
        Open(CaptureOverlay.Kind.Screenshot);
        ClickButton("mode:" + CaptureOverlay.Kind.Color);
        Glide(Mid(L.Swatch), 0.6);
        Hold(0.4);
        click = "click"; Snap();
        Close();
        Hold(0.5, "plain");

        // 4. A video: an area, a double-click, then recording with its frame and bar, and Stop
        Open(CaptureOverlay.Kind.Screenshot);
        ClickButton("mode:" + CaptureOverlay.Kind.Video);
        var va = new RECT(L.Window[0] + (int)(16 * k), L.Window[1] + (int)(40 * k), L.Window[2] - (int)(16 * k), L.Window[3] - (int)(16 * k));
        Drag(new POINT(va.Left, va.Top), new POINT(va.Right, va.Bottom), 0.6);
        Hold(0.15);
        Glide(new POINT((va.Left + va.Right) / 2, (va.Top + va.Bottom) / 2 + 40), 0.3);
        click = "double"; Snap();
        Close();

        // the recording: drawn by capture.py from these (the frame's strips and the bar, as RecordingControls places them)
        int t = Math.Max(2, (int)MathF.Round(2 * k));
        var screen = new RECT(0, 0, W, H);
        var edges = RecordingControls.Edges(va, t, 1, screen);
        var (pw, ph) = RecordingControls.PillSize(k);
        var pill = RecordingControls.PlacePill(va, screen, pw, ph, (int)(10 * k));
        for (int s = 0; s <= 4; s++)
        {
            var rc = RecordingControls.ForTest(L.Dpi, "Video", TimeSpan.FromSeconds(s));
            // its window is see-through around the rounded bar, so its corners are kept transparent
            File.WriteAllBytes(Path.Combine(dir, $"pill{s}.bgra"), Pixels(ctx => { ctx.Clear(new Vortice.Mathematics.Color4(0, 0, 0, 0)); rc.Render(ctx); }, pw, ph, true));
        }
        // Stop is the bar's second-to-last button, right of center
        var stop = new POINT(pill.Left + (int)(pw * 0.74), pill.Top + ph / 2);
        for (int s = 0; s < 3; s++)
        {
            if (s == 1) { Glide(stop, 0.55, "rec:" + s); Hold(0.45, "rec:" + s); }
            else Hold(1, "rec:" + s);
        }
        click = "click"; Snap("rec:2");
        Hold(0.8, "plain");

        File.WriteAllLines(Path.Combine(dir, "frames.txt"), log);
        static string Arr(RECT r) => $"[{r.Left},{r.Top},{r.Right},{r.Bottom}]";
        File.WriteAllText(Path.Combine(dir, "rec.json"),
            $"{{\"edges\":[{string.Join(",", edges.Select(Arr))}],\"pill\":{Arr(pill)},\"fps\":{Fps}}}");
        Console.WriteLine($"{frame} frames ({frame / (double)Fps:0.0} s) -> {dir}");
    }
}
