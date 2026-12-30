using System.Text.Json.Nodes;
using Isola.App;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Box = Isola.Render.Box;

namespace Isola.Tests;

/// <summary>
/// The frames of the README's window switcher animation: made-up windows on a made-up desktop, with the real switcher
/// opened over them, driven by its own keys and drawn by its own code, off screen. No window of this computer is looked
/// at, nothing is shown and no input is sent. tools/readme-media/switcher.py draws the windows and makes the WebP.
/// </summary>
static class SwitchReel
{
    const int Fps = 30;

    /// <summary>One of the made-up windows: its pictures (more than one: a video, 15 a second), and one for half the screen.</summary>
    sealed class Made { public OpenWindow W; public ID2D1Bitmap1[] Pics; public ID2D1Bitmap1 Half, Icon; public bool Halved; public ID2D1Bitmap1 At(double t) => Halved && Half != null ? Half : Pics[(int)(t * 15) % Pics.Length]; }

    public static int Run(string dir, string layoutFile)
    {
        var j = JsonNode.Parse(File.ReadAllText(layoutFile))!.AsObject();
        int W = (int)j["W"]!, H = (int)j["H"]!; float k = (int)j["Dpi"]! / 96f;
        var work = new RECT(0, 0, W, (int)j["Work"]!); var screen = new RECT(0, 0, W, H);
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(dir, "f*.png")) File.Delete(f);

        using var off = new Scenarios.Offscreen((int)MathF.Round(W / k), (int)MathF.Round(H / k), k);
        ID2D1Bitmap1 Pic(JsonNode p) => Canvas.FromBgra(off.Ctx, File.ReadAllBytes((string)p[0]!), (int)p[1]!, (int)p[2]!);
        var desk = Pic(j["Backdrop"]!);
        var ids = new[] { new Guid(1, 0, 0, new byte[8]), new Guid(2, 0, 0, new byte[8]) };
        var desktops = new List<DesktopInfo> { new(ids[0], "Desktop 1", "wall", true), new(ids[1], "Work", "wall", false) };
        var made = new Dictionary<nint, Made>(); var order = new List<OpenWindow>();
        foreach (var n in j["Windows"]!.AsArray())
        {
            var r = n["Rect"]!;
            var w = new OpenWindow { Hwnd = 100 + made.Count, App = (string)n["App"]!, Title = (string)n["Title"]!, Desktop = ids[(int)n["Desk"]!], Rect = new RECT((int)r[0]!, (int)r[1]!, (int)r[2]!, (int)r[3]!) };
            made[w.Hwnd] = new Made { W = w, Pics = n["Pics"]!.AsArray().Select(p => Pic(p!)).ToArray(), Half = n["Half"] is { } half ? Pic(half) : null, Icon = Pic(n["Icon"]!) };
            order.Add(w);
        }

        var clock = new FakeClock(); double t = 0; bool open = false; RECT at = default; Box panel = default, rest = default;
        void Front(OpenWindow w) { order.Remove(w); order.Insert(0, w); open = false; }
        var view = new SwitchView(clock)
        {
            Pictured = _ => true,
            Icon = (_, w, _) => made[w.Hwnd].Icon, Wallpaper = (_, _) => desk, Chosen = Front,
            Together = (l, on) =>
            {
                var cells = OpenWindows.Shared(work, l.Count);
                for (int i = 0; i < l.Count; i++) { l[i].Rect = cells[i]; made[l[i].Hwnd].Halved = true; }
                foreach (var w in l.Where(w => w != on)) Front(w);
                Front(on);
            },
        };

        // the keys, as caps: Alt while it's held, and the one pressed with it
        string second = "Tab"; double pressedAt = -9, heldFrom = -9, letGo = -9;
        void Press(string cap) { second = cap; pressedAt = t; }
        void Hold()
        {
            heldFrom = t; letGo = double.MaxValue; Press("Tab");
            view.Open(order, desktops, order[0].Hwnd, false, false);
            var (w, h) = view.Size(work.Width / k, work.Height / k);
            at = WindowSwitcher.Place(work, k, w, h); panel = rest = new Box(at.Left / k, at.Top / k, w, h);
            open = true;
        }
        void Tab() { Press("Tab"); view.Step(false); }
        void Space() { Press("Space"); view.Space(false); }
        void Type(char c) { Press(char.ToUpperInvariant(c).ToString()); view.Key(new PanelKey(char.ToUpperInvariant(c), false, false, c.ToString())); }
        void LetGo() { letGo = t; view.Go(); }
        var steps = new List<(double at, Action go)>
        {
            // on to the video, live in its picture
            (0.80, Hold), (1.60, Tab), (2.15, Tab), (2.95, LetGo),
            // the page about Kyoto, by its name
            (4.20, Hold), (4.90, () => Type('k')), (5.10, () => Type('y')), (5.30, () => Type('o')), (6.10, LetGo),
            // and the plan beside it
            (7.40, Hold), (8.10, Tab), (8.80, Space), (9.90, LetGo),
        };
        const double end = 12.0;

        int frame = 0, next = 0;
        for (; t < end; frame++)
        {
            while (next < steps.Count && steps[next].at <= t) steps[next++].go();
            clock.Advance(1.0 / Fps); view.Ux.Step(1.0 / Fps);
            void Windows(Canvas c)
            {
                c.Image(desk, new Box(0, 0, W / k, H / k));
                foreach (var w in order.Where(w => w.Desktop == ids[0]).Reverse())
                {
                    var b = Dips(w.Rect, k); bool halved = made[w.Hwnd].Halved;
                    if (!halved) c.DropShadow(14, Col.Black.A(0.35f), 6, () => c.Fill(b, Col.Black, 8));
                    c.Image(made[w.Hwnd].At(t), b, 1, halved ? 0 : 8, true);
                    if (halved) c.Fill(new Box(b.X, b.Y, 1, b.H), Col.Hex(0x808080, 0.35f), 0);
                    else c.Stroke(b.Inset(0.5f), Col.Black.A(0.22f), 7.5f, 1);
                }
            }
            off.Draw(c =>
            {
                Windows(c);
                Caps(c, W / k / 2, (work.Bottom + H) / 2 / k);
                if (!open) return;
                panel = view.Panel(rest, true); PanelReel.Frosted(c, panel, SwitchView.Radius, 1, Windows); view.DrawUnder(c, panel, true);
                // what Windows draws in the real one
                foreach (var p in view.Previews(panel, screen, 1)) { c.ClipRect(p.Clip); c.Image(made[p.Of.Hwnd].At(t), p.At, p.Alpha, 0, true); c.Unclip(); }
                view.DrawOver(c, panel, true);
            });
            off.SavePng(Path.Combine(dir, $"f{frame:D4}.png"));
            t += 1.0 / Fps;
        }
        Console.WriteLine($"{frame} frames at {Fps} a second; panel at {at.Left},{at.Top}-{at.Right},{at.Bottom}");
        return 0;

        void Caps(Canvas c, float cx, float cy)
        {
            float a = (float)Math.Clamp(Math.Min((t - heldFrom) / 0.12, 1 - (t - letGo) / 0.2), 0, 1);
            if (a <= 0) return;
            float Wide(string s) => Math.Max(34, c.Measure(s, 14, FontWeight.SemiBold).w + 24);
            var caps = new[] { "Alt", second }; float x = cx - (caps.Sum(Wide) + 6) / 2;
            for (int i = 0; i < caps.Length; i++)
            {
                // Alt stays down; the other one lights up as it's pressed
                float lit = i == 0 ? 1 : (float)Math.Clamp(1 - (t - pressedAt - 0.12) / 0.25, 0, 1);
                var b = new Box(x, cy - 17, Wide(caps[i]), 34);
                c.Fill(b, Col.Hex(0x1c1c20, 0.82f * a), 8); c.Fill(b, Col.White.A(0.20f * lit * a), 8); c.Stroke(b.Inset(0.5f), Col.White.A(0.20f * a), 7.5f, 1);
                c.Text(caps[i], b, 14, Col.White.A((0.72f + 0.28f * lit) * a), FontWeight.SemiBold, HAlign.Center);
                x += b.W + 6;
            }
        }
    }

    static Box Dips(RECT r, float k) => new(r.Left / k, r.Top / k, r.Width / k, r.Height / k);
}
