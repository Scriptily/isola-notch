using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Text.Json.Nodes;
using Isola.App;
using Isola.Arrange;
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
/// The frames of the README's two animations of arranging windows: made-up windows on a made-up desktop, dragged by a
/// made-up hand. What the drag sticks to, where windows go, the glass, the layouts and the offered windows are Isola's
/// own code, drawn off screen: no window of this computer is looked at, nothing is shown and no input is sent.
/// tools/readme-media/arrange.py draws the windows and makes the WebPs. It runs this twice: first for the sizes every
/// window has on its way (a real one lays itself out anew at each), then with the pictures of them.
/// The Store trailer's scene of Isola's own takes on Windows' features comes from here too (the story "trailer",
/// store/trailer/windows_take.py): arranging, the switcher and the clipboard panel in one go, in 4K, each move on a beat.
/// </summary>
static class ArrangeReel
{
    const double Look = 0.004;   // how often the drag looks at the pointer

    sealed class Made { public OpenWindow W; public bool Video; public ID2D1Bitmap1 Icon; }
    /// <summary>The glass as it was last asked for.</summary>
    sealed class Sheet : IGlass
    {
        public List<Goo.Drop> Drops = new(); public List<RECT> Holes = new(); public float Round, Opacity; public ZonePane? Zone; public nint Below; public bool Shown;
        public void Show(IReadOnlyList<Goo.Drop> d, IEnumerable<RECT> h, float round, float scale, float opacity, ZonePane? zone, bool still) { Drops = d.ToList(); Holes = h.ToList(); Round = round; Opacity = opacity; Zone = zone; Shown = true; }
        public void Under(nint h) => Below = h; public void Hide() => Shown = false; public void Dispose() => Shown = false;
    }
    /// <summary>The panel with the layouts, moving as its window does.</summary>
    sealed class Panel : IPicker
    {
        readonly Animator anim = new(); readonly Spring shown; readonly Dictionary<(int, int), Spring> lit = new(); public PickerShape Shape; bool leaving;
        public Panel() => shown = anim.Make(0, new SpringSpec(0.24, 1), 0.004);
        Spring At(int i, int c) => lit.TryGetValue((i, c), out var s) ? s : lit[(i, c)] = anim.Make(0, new SpringSpec(0.13, 1));
        public void Show(PickerShape s, (int layout, int cell)? over)
        {
            if (s == null) { if (!leaving) { leaving = true; shown.To(0, new SpringSpec(0.15, 1)); } return; }
            Shape = s; leaving = false; shown.To(1, new SpringSpec(0.24, 1));
            for (int i = 0; i < s.All.Count; i++) for (int c = 0; c < s.All[i].Length; c++) At(i, c).To(over is { } o && o.layout == i && o.cell == c ? 1 : 0);
        }
        public bool Step(double dt) { bool m = anim.Step(dt); if (leaving && shown.Value < 0.02) { Shape = null; return false; } return m || leaving; }
        public void Dispose() => Shape = null;
        public void Draw(Canvas c, float k, Action<Canvas> behind)
        {
            if (Shape == null) return;
            float a = Math.Clamp((float)shown.Value, 0, 1); var r = Shape.On; var (b, s) = PickerWindow.Coming(new Box(r.Left / k, r.Top / k, Shape.W, Shape.H), a, true);
            PanelReel.Frosted(c, b, PickerShape.Radius * s, a, behind);
            PickerWindow.Paint(c, Shape, b, s, a, true, Accent, (i, n) => (float)At(i, n).Value);
        }
    }
    static readonly Vortice.Mathematics.Color4 Accent = Col.Hex(0x4aa3ff);

    public static int Run(string dir, string layoutFile)
    {
        var j = JsonNode.Parse(File.ReadAllText(layoutFile))!.AsObject();
        int W = (int)j["W"]!, H = (int)j["H"]!, fps = (int)j["Fps"]!; float k = (int)j["Dpi"]! / 96f; string story = (string)j["Story"]!, pics = (string)j["Pics"]!;
        bool dry = (bool)j["Dry"]!; var work = new RECT(0, 0, W, (int)j["Work"]!);
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(dir, "f*.png")) File.Delete(f);

        using var off = new Scenarios.Offscreen((int)MathF.Round(W / k), (int)MathF.Round(H / k), k);
        ID2D1Bitmap1 Pic(JsonNode p) => Canvas.FromBgra(off.Ctx, File.ReadAllBytes((string)p[0]!), (int)p[1]!, (int)p[2]!);
        var desk = Pic(j["Backdrop"]!); var arrow = Pic(j["Arrow"]!); var sizer = Pic(j["Sizer"]!);
        var made = new Dictionary<nint, Made>(); var order = new List<nint>(); var named = new Dictionary<string, nint>();
        foreach (var n in j["Windows"]!.AsArray())
        {
            var r = n["Rect"]!; nint h = 100 + made.Count;
            made[h] = new Made { Icon = Pic(n["Icon"]!), Video = (bool)n["Video"]!, W = new OpenWindow { Hwnd = h, App = (string)n["App"]!, Title = (string)n["Title"]!, Rect = new RECT((int)r[0]!, (int)r[1]!, (int)r[2]!, (int)r[3]!) } };
            order.Add(h); named[(string)n["App"]!] = h;
        }

        var away = new HashSet<nint>(); foreach (var n in j["Windows"]!.AsArray()) if ((bool?)n["Away"] == true) away.Add(named[(string)n["App"]!]);
        // ---- the windows, the hand, and Isola's own arranging -----------------------------------------------------
        var clock = new FakeClock(); var cfg = new Config { Arrange = true };
        var screens = new Scenarios.FakeScreens(made.Select(m => (m.Key, m.Value.W.Rect)).ToArray()); screens.All.Clear(); screens.All.Add(new Screen(1, new RECT(0, 0, W, H), work, k));
        var moved = new Scenarios.FakeDesk(); foreach (var (h, r) in screens.At) moved.At[h] = r;
        var a = new Arranger(screens, screens.Before, () => cfg, clock); screens.A = a.Places; a.Places.Gap = cfg.ArrangeGap;
        var sheets = new List<Sheet>(); Panel picker = null; bool sizing = false; POINT p = new((int)j["Pointer"]![0]!, (int)j["Pointer"]![1]!);
        a.MakeGlass = () => { var s = new Sheet(); sheets.Add(s); return s; }; a.MakePicker = () => picker = new Panel(); a.Sizing = () => sizing;
        a.Follow = (_, l) => { foreach (var h in l.Reverse()) { order.Remove(h); order.Insert(1, h); } }; a.Lowest = l => l.MaxBy(order.IndexOf);
        void Sync() { foreach (var (h, r) in moved.At) screens.At[h] = r; }
        var run = new DragRun(moved, new DragSettings(cfg.ArrangeDistance, 0x11, true, true, cfg.ArrangeGap)) { Taken = a.Taken, Dropped = a.Dropped, Rested = (h, r, l) => { Sync(); a.Rested(h, r, l); }, Arrived = (h, r) => { Sync(); a.Arrived(h, r); }, Over = a.Over };
        a.Now = () => run.Now; a.Aimed = on => run.Aimed = on;
        void Front(nint h) { away.Remove(h); order.Remove(h); order.Insert(0, h); a.Came(h); }

        // the island, as it is with nothing going on: the layouts come out under it
        var (isl, islClock) = Scenarios.IslandForReel(new Config(), W / k); islClock.Advance(3, isl);
        bool island = (bool?)j["Island"] != false; float lowest() => island ? isl.Lowest : 0; double still = (double?)j["Still"] ?? -1; bool taken = false;   // one picture of it, for the Store's screenshots
        a.IslandOn = _ => lowest();

        // the windows offered for the place that's left, in Isola's own switcher
        var view = new SwitchView(clock) { Pictured = _ => true, Icon = (_, w, _) => made[w.Hwnd].Icon, Accent = () => Accent }; bool open = false; Box rest = default; double offerAt = double.PositiveInfinity; Action offer = null;
        a.Places.Room = (h, s, free, layout) =>
        {
            if (free.Count == 0) return;
            offerAt = clock.Now + DragRun.Way + 0.04;
            offer = () =>
            {
                var place = a.Places.For(s, free[0], layout); var l = order.Where(o => o != h && a.Places.CellOf(o) == null).Select(o => { made[o].W.Rect = moved.At[o]; return made[o].W; }).ToList(); if (l.Count == 0) return;
                view.Chosen = w => { open = false; Front(w.Hwnd); a.Places.Put(w.Hwnd, s, free[0], layout); };
                view.Open(l, [], 0, true, false); view.One = true;
                var (vw, vh) = view.Size(place.At.Width / k, place.At.Height / k); var at = WindowSwitcher.Place(place.At, k, vw, vh);
                rest = new Box(at.Left / k, at.Top / k, vw, vh); open = true;
            };
        };

        // ---- the trailer's: a moving desktop, windows put away, the clipboard panel, and frames straight into a video -------
        bool rolling = true; double zero = 0, beat = (double?)j["Beat"] ?? 0.5; Process film = null, enc = null; var behind = new byte[W * H * 4];
        if (!dry && j["Film"] is { } reel) film = Process.Start(new ProcessStartInfo("ffmpeg", (string)reel!) { RedirectStandardOutput = true, UseShellExecute = false });
        if (!dry && j["Out"] is { } to) enc = Process.Start(new ProcessStartInfo("ffmpeg", $"-v error -y -f rawvideo -pix_fmt bgra -s {W}x{H} -r {fps} -i - {(string)j["Codec"]!} \"{(string)to!}\"") { RedirectStandardInput = true, UseShellExecute = false });
        ClipPanel clip = null; bool clipShown = false; Box clipAt = default; string typed = (string)j["Typed"] ?? ""; double typedAt = -9; Vector2 caret = default; nint letter = named.GetValueOrDefault("Letter");
        var leaving = typeof(ClipPanel).GetField("leaving", BindingFlags.NonPublic | BindingFlags.Instance)!; var corner = typeof(ClipPanel).GetField("from", BindingFlags.NonPublic | BindingFlags.Instance)!;

        // ---- time --------------------------------------------------------------------------------------------------
        int frame = 0; double shot = clock.Now; string[] held = ["Win"]; var need = new SortedSet<string>(); var kept = new Dictionary<string, ID2D1Bitmap1>(); var used = new List<(string key, int frame)>();
        string second = null; double pressedAt = -9, letGo = -9; (double at, bool down) click = (-9, false); bool edge = false;
        void Tick()
        {
            clock.Advance(Look); moved.Tick(); run.Step(clock.Now);
            foreach (var (h, r) in screens.On.ToList()) { run.Glide(h, r, clock.Now, work); screens.On.Remove(h); }
            Sync(); if (clock.Now >= offerAt) { offerAt = double.PositiveInfinity; offer(); }
            if (clock.Now + 1e-9 < shot) return;
            shot += 1.0 / fps; a.Tick(); view.Ux.Step(1.0 / fps); islClock.Advance(1.0 / fps, isl); clip?.View.Ux.Step(1.0 / fps); if (!rolling) return; Shoot(); frame++;
        }
        void Wait(double s) { for (double e = clock.Now + s; clock.Now < e;) Tick(); }
        /// <summary>A hand from here to there: it sets off, slows down and bends its way a little.</summary>
        void To(double x, double y, double s, float bend = 0, bool flick = false)
        {
            var from = p; double began = clock.Now, dx = x - from.X, dy = y - from.Y;
            while (clock.Now < began + s)
            {
                double u = Math.Clamp((clock.Now + Look - began) / s, 0, 1), v = flick ? u * u * (1.6 - 0.6 * u) : u < 0.5 ? 4 * u * u * u : 1 - Math.Pow(-2 * u + 2, 3) / 2, b = bend * Math.Sin(Math.PI * v);
                var was = p; p = new((int)Math.Round(from.X + dx * v - dy * b), (int)Math.Round(from.Y + dy * v + dx * b));
                if (!p.Equals(was)) { run.Move(p, clock.Now); moved.Pointer(p); if (open) view.Ux.Move(p.X / k, p.Y / k); }
                Tick();
            }
        }
        void Press(nint h)
        {
            Front(h); click = (clock.Now, true); moved.Press(h, p); var with = new Dictionary<nint, RECT>();
            foreach (var g in a.Places.Groups) if (g.At.ContainsKey(h)) foreach (var o in g.At.Keys) if (o != h) with[o] = moved.At[o];
            Magnet M(Func<nint, bool> also) => new(moved.At.Where(w => w.Key != h && !away.Contains(w.Key) && also(w.Key)).Select(w => (w.Key, w.Value)), [work], (int)MathF.Round(cfg.ArrangeGap * k));
            run.Begin(new DragStart(h, p, moved.At[h], screens.Before.TryGetValue(h, out var b) ? b : null, k, with, M(_ => true), M(o => !with.ContainsKey(o)), [work]));
        }
        void Up() { click = (clock.Now, false); run.Release(p, clock.Now); moved.Let(); }
        /// <summary>The side two windows share, pulled: its own program sizes the one, and the others follow as in the app.</summary>
        void Pull(nint h, Side side, double x, double s)
        {
            var at = a.Places.Groups.First(g => g.At.ContainsKey(h)).At.ToDictionary(g => g.Key, g => moved.At[g.Key]); var f0 = at[h]; int off0 = f0.Right - p.X; click = (clock.Now, true); sizing = true;
            var from = p; double began = clock.Now;
            while (clock.Now < began + s)
            {
                double u = Math.Clamp((clock.Now + Look - began) / s, 0, 1), v = u < 0.5 ? 4 * u * u * u : 1 - Math.Pow(-2 * u + 2, 3) / 2; p = new((int)Math.Round(from.X + (x - from.X) * v), from.Y);
                var f = f0; f.Right = p.X + off0; moved.At[h] = f;
                foreach (var (o, r) in Seams.Pull(at, h, side, f.Right, (int)MathF.Round(cfg.ArrangeGap * k), (int)(220 * k))) if (o != h) moved.At[o] = r;
                a.Resized(at.Keys.ToDictionary(o => o, o => moved.At[o])); Tick();
            }
            sizing = false; click = (clock.Now, false); a.Resized(at.Keys.ToDictionary(o => o, o => moved.At[o]));
        }
        void Key(ArrangeKey key, string cap) { second = cap; pressedAt = clock.Now; letGo = clock.Now + 0.9; a.Key(key, order[0]); }

        RECT Of(string app) => moved.At[named[app]];
        if (story == "join")
        {
            nint chat = named["Chat"]; var page = Of("Browser"); int title = (int)(19 * k);
            Wait(0.5); To(Of("Chat").Left + 150, Of("Chat").Top + title, 0.55, 0.06f); Wait(0.12);
            // near the other, slowly: the glass comes out of both and joins; let go, it moves up beside it, as tall
            Press(chat); int hold = Of("Chat").Right - p.X; To(page.Left - (int)(46 * k) - hold, p.Y - 26, 1.15, -0.03f); To(page.Left - (int)(30 * k) - hold, p.Y - 6, 0.55); Wait(0.25); Up(); Wait(1.05);
            // the side they share
            To(Of("Chat").Right + (int)(4 * k), 400, 0.5, 0.05f); edge = true; Wait(0.2); Pull(chat, Side.Right, p.X - 92, 0.75); Wait(0.1); Pull(chat, Side.Right, p.X + 92, 0.7); Wait(0.3); edge = false;
            // pulled away again, and thrown: it slides on to the side of the screen
            To(Of("Chat").Left + 170, Of("Chat").Top + title, 0.5, 0.05f); Wait(0.1); Press(chat); To(p.X - 46, p.Y + 30, 0.65); To(p.X - 30, p.Y + 20, 0.3); To(p.X - 210, p.Y + 36, 0.16, 0, true); Up(); Wait(1.7);
        }
        else if (story == "trailer") Trailer();
        else
        {
            nint page = named["Browser"];
            Wait(0.5); To(Of("Browser").Left + 300, Of("Browser").Top + 24, 0.5, 0.05f); Wait(0.12);
            // up to the island: the layouts; over them, and dropped into two thirds
            Press(page); To(W / 2 + 30, 66, 0.75, 0.05f); Wait(0.25); var first = Spot(3, 0); To(first.X, first.Y, 0.45); Wait(0.3); var two = Spot(1, 0); To(two.X, two.Y, 0.5); Wait(0.45); Up(); Wait(0.75);
            // the third that's left, for one of the others
            Pick("Chat"); Wait(0.9);
            // the keys: up to the upper half of it, and the last one under it
            Key(ArrangeKey.Up, "\u2191"); Wait(0.95); Pick("Player"); Wait(2.2);
        }
        Console.WriteLine($"{frame} frames at {fps} a second"); foreach (var (h, m) in made) Console.WriteLine($"{m.W.App} {moved.At[h].Left},{moved.At[h].Top} {moved.At[h].Width}x{moved.At[h].Height}");
        if (dry) File.WriteAllLines(Path.Combine(pics, "need.txt"), need);
        if (enc != null) { enc.StandardInput.Close(); enc.WaitForExit(); if (enc.ExitCode != 0) throw new InvalidOperationException("the video wasn't written"); }
        if (film != null) { try { film.Kill(); } catch (InvalidOperationException) { } }
        return 0;

        POINT Spot(int layout, int cell) { var tile = new PickerShape(screens.All[0], lowest() + 10); var b = tile.Place(layout, cell); var r = tile.On; return new((int)(r.Left + b.CX * k), (int)(r.Top + b.CY * k)); }

        // ---- the trailer's scene: beats are counted from its first ------------------------------------------------------
        void Until(double b) { while (clock.Now < zero + b * beat - 1e-6) Tick(); }
        void ToBy(double x, double y, double b, float bend = 0) => To(x, y, zero + b * beat - clock.Now, bend);
        void Cap(string[] with, string key, double lasts) { held = with; second = key; pressedAt = clock.Now; letGo = clock.Now + lasts; }
        void Trailer()
        {
            nint chat = named["Chat"], page = named["Browser"]; int D(double v) => (int)Math.Round(v * k); int title = D(19);
            // already on its way as the scene starts: let go on the drop into the quiet stretch, and it joins the page
            rolling = false; To(Of("Chat").Left + D(150), Of("Chat").Top + title, 0.3); Press(chat); int hold = Of("Chat").Right - p.X, near = Of("Browser").Left - hold; To(p.X + D(30), p.Y - D(4), 0.35);
            rolling = true; zero = shot = clock.Now;
            ToBy(near - D(44), p.Y - D(26), 1.15, -0.03f); ToBy(near - D(26), p.Y - D(4), 1.75); Until(2); Up();
            // the page up to the island: the layouts; dropped into two thirds on the next bar, and the chat picked for the rest
            Until(2.5); ToBy(Of("Browser").Left + D(230), Of("Browser").Top + title, 3.7, 0.05f); Until(4); Press(page);
            var two = Spot(1, 0); ToBy(two.X + D(60), D(island ? 52 : 38), 4.95, 0.05f); ToBy(two.X, two.Y, 5.6); Until(6); Up();
            Until(6.9); Pick("Chat", 8);
            // Alt+Tab on the bar, a window a beat, and the email comes forward
            ToBy(W * 0.80, H * 0.60, 9.6, 0.05f); Until(10); Cap(["Alt"], "Tab", 3 * beat); Switch(); Until(11); pressedAt = clock.Now; view.Step(false); Until(12); pressedAt = clock.Now; view.Step(false); Until(13); view.Go();
            // Win+V on the next one: found by typing, pasted on the beat
            Until(14); Cap(["Win"], "V", 1.1 * beat); Clip();
            foreach (var (ch, b) in new[] { ('f', 15.0), ('r', 15.25), ('i', 15.5) }) { Until(b); clip.View.Key(new PanelKey(0, false, false, ch.ToString())); }
            Until(17); Cap([], "Enter", 0.9 * beat); clip.View.Key(new PanelKey(0x0D, false, false, null));
            double w = 18; foreach (char ch in ". See you there!") { Until(w); typed += ch; typedAt = clock.Now; w += ch == ' ' ? 0.14 : 0.11; }
            Until((double)j["Beats"]!);
        }
        void Switch()
        {
            foreach (var h in order) made[h].W.Rect = moved.At[h];
            view.Chosen = w => { open = false; Front(w.Hwnd); };
            view.Open(order.Select(h => made[h].W).ToList(), [], order[0], false, false); var (vw, vh) = view.Size(W / k, H / k); var at = WindowSwitcher.Place(work, k, vw, vh);
            rest = new Box(at.Left / k, at.Top / k, vw, vh); open = true;
        }
        void Clip()
        {
            var now = DateTime.Now; var history = new ClipboardHistory();
            history.Showcase(new ClipItem[]
            {
                new() { Id = "1", Kind = "text", Text = "https://example.com/album/saturday", At = now.AddSeconds(-40) },
                new() { Id = "2", Kind = "image", Text = "Image", Image = File.ReadAllBytes((string)j["Picture"]!), At = now.AddMinutes(-4) },
                new() { Id = "3", Kind = "text", Text = "Table for four, Friday at 7:30", At = now.AddMinutes(-9) },
                new() { Id = "4", Kind = "text", Text = "#FF7A45", At = now.AddMinutes(-26) },
                new() { Id = "5", Kind = "text", Text = "Oat milk, coffee beans, lemons, basil", At = now.AddMinutes(-48) },
            });
            clip = new ClipPanel(history, new ClipPins(Path.Combine(dir, "pins.json")), new RecentGlyphs(Path.Combine(dir, "recent.dat")), () => new Config(), clock);
            clip.View.Chosen = (i, _, _, _) => { typed += i.Text; typedAt = clock.Now; leaving.SetValue(clip, true); };
            int x = (int)(caret.X * k), top = (int)(caret.Y * k), bottom = (int)((caret.Y + 21) * k); var at = ClipPanel.Place(work, new RECT(x, top, x + 1, bottom), k, ClipView.Width, ClipView.Height);
            clipAt = new Box(at.Left / k, at.Top / k, at.Width / k, at.Height / k); corner.SetValue(clip, new Vector2(x / k, Math.Clamp(bottom / k, clipAt.Y, clipAt.Bottom)));
            clip.View.Open(ClipView.Clip); clip.View.Ux.Forget("panel:"); leaving.SetValue(clip, false); clipShown = true;
        }

        void Pick(string app, double on = double.NaN)
        {
            if (!open) throw new InvalidOperationException("nothing is offered");
            var t = view.PictureOf(view.Panel(rest, true), made[named[app]].W); if (double.IsNaN(on)) { To(t.CX * k, t.CY * k, 0.5, 0.05f); Wait(0.3); } else { ToBy(t.CX * k, t.CY * k, on - 0.3, 0.05f); Until(on); }
            click = (clock.Now, true); Wait(0.06); click = (clock.Now, false); view.Chosen(made[named[app]].W);
        }

        // ---- drawing -----------------------------------------------------------------------------------------------
        ID2D1Bitmap1 Seen(nint h)
        {
            var r = moved.At[h]; string key = $"{made[h].W.App} {r.Width} {r.Height} {(made[h].Video ? (int)(clock.Now * 15) % 30 : 0)}";
            if (dry) { need.Add(key); return null; }
            if (!kept.TryGetValue(key, out var b))
            {
                if (kept.Count > (enc == null ? 60 : 24)) { foreach (var x in kept.Values) x.Dispose(); kept.Clear(); }
                int s = (int)(j["S"] ?? 1)!; kept[key] = b = Canvas.FromBgra(off.Ctx, File.ReadAllBytes(Path.Combine(pics, key.Replace(' ', '-') + ".bgra")), r.Width * s, r.Height * s);
            }
            return b;
        }
        /// <summary>The email's line being written, over its window: its text changes, the window's picture doesn't.</summary>
        void Written(Canvas c, Box b)
        {
            const float size = 16; var ink = Col.Hex(0xeceef2); var line = new Box(b.X + 34, b.Y + (float)j["Line"]!, b.W - 60, 28); c.Text(typed, line, size, ink);
            float w = c.Measure(typed.Replace(' ', '\u00a0') + "|", size).w - c.Measure("|", size).w; caret = new Vector2(line.X + w + 1, line.Y + 4);
            if ((clock.Now - typedAt) % 1.06 < 0.53) c.Fill(new Box(caret.X, caret.Y, 1.5f, 20), ink, 0);
        }
        Box Dips(RECT r) => new(r.Left / k, r.Top / k, r.Width / k, r.Height / k);
        void One(Canvas c, nint h)
        {
            var b = Dips(moved.At[h]);
            c.DropShadow(14, Col.Black.A(h == order[0] ? 0.42f : 0.30f), 6, () => c.Fill(b, Col.Black, 8));
            c.Image(Seen(h), b, 1, 8, true); if (h == letter) Written(c, b); c.Stroke(b.Inset(0.5f), (bool?)j["Lit"] == true ? Col.White.A(h == order[0] ? 0.24f : 0.13f) : Col.Black.A(0.22f), 7.5f, 1);   // on dark windows a light edge tells them apart
        }
        // what's behind a pane that's right under one window: the desktop and every window below that
        void Below(Canvas c, int from)
        {
            c.Image(desk, new Box(0, 0, W / k, H / k));
            for (int i = order.Count - 1; i >= from; i--) { if (away.Contains(order[i])) continue; foreach (var s in sheets) if (s.Shown && s.Below == order[i]) Glass(c, s, i + 1); One(c, order[i]); }
        }
        // the same as Windows draws of it (SeaGlass.Slab): a soft shade around, what's behind it blurred, a light tint and a line
        void Glass(Canvas c, Sheet s, int from)
        {
            if (s.Drops.Count > 0 && s.Opacity > 0.01f)
            {
                var goo = new Goo(); goo.Set(s.Drops);
                using var around = GlassSheet.Path(goo.Lines(MathF.Max(3, 3.5f * k)), default); using var inside = GlassSheet.Cut(around, s.Holes, default, s.Round * k);
                Slab(c, around, inside, s.Opacity, from);
            }
            if (s.Zone is { } z && z.Opacity > 0.01f)
            {
                using var g = Gfx.D2DFactory.CreateRoundedRectangleGeometry(new RoundedRectangle(new System.Drawing.RectangleF(z.L, z.T, z.R - z.L, z.B - z.T), z.Radius, z.Radius));
                Slab(c, g, g, z.Opacity, from);
            }
        }
        void Slab(Canvas c, ID2D1Geometry around, ID2D1Geometry inside, float opacity, int from)
        {
            using var o = Gfx.D2DFactory.CreateTransformedGeometry(around, Matrix3x2.CreateScale(1 / k)); using var n = Gfx.D2DFactory.CreateTransformedGeometry(inside, Matrix3x2.CreateScale(1 / k));
            foreach (var (w, v) in new[] { (11f, 12), (6.5f, 18), (3f, 26) }) Line(c, o, 0, v / 255f * opacity, w);
            c.Push(n, opacity); c.Blurred(22, () => Below(c, from)); c.Fill(new Box(0, 0, W / k, H / k), Col.White.A(46 / 255f), 0); c.Pop();
            Line(c, o, 1, 150 / 255f * opacity, 1);
        }
        void Line(Canvas c, ID2D1Geometry g, float v, float alpha, float w) { using var b = c.C.CreateSolidColorBrush(new Vortice.Mathematics.Color4(v, v, v, alpha)); c.C.DrawGeometry(g, b, w); }

        void Shoot()
        {
            if (still >= 0) { if (taken || clock.Now - zero < still) return; taken = true; }
            if (dry) { foreach (var h in made.Keys) if (!away.Contains(h) || open) Seen(h); return; }
            if (film != null) { film.StandardOutput.BaseStream.ReadExactly(behind); desk.Dispose(); desk = Canvas.FromBgra(off.Ctx, behind, W, H); }
            if (clipShown && (bool)leaving.GetValue(clip)! && clip.View.Ux.AnimValue("panel:in") < 0.02f) clipShown = false;
            off.Draw(c =>
            {
                void Windows(Canvas c) => Below(c, 0);
                Windows(c);
                if (open)
                {
                    var panel = view.Panel(rest, true); PanelReel.Frosted(c, panel, SwitchView.Radius, 1, Windows); view.DrawUnder(c, panel, true);
                    foreach (var q in view.Previews(panel, new RECT(0, 0, W, H), 1)) { c.ClipRect(q.Clip); c.Image(Seen(q.Of.Hwnd), q.At, q.Alpha, 0, true); c.Unclip(); }
                    view.DrawOver(c, panel, true);
                }
                if (clipShown)
                {
                    // as PanelReel draws it: the panel's own way in and out, over what's behind it, blurred
                    bool going = (bool)leaving.GetValue(clip)!; float v = Math.Clamp(clip.View.Ux.AnimFrom("panel:in", 0, going ? 0 : 1, going ? ClipPanel.Out : ClipPanel.In), 0, 1), s = 0.97f + 0.03f * v;
                    var scale = Matrix3x2.CreateScale(s, s, (Vector2)corner.GetValue(clip)!); var tl = Vector2.Transform(new Vector2(clipAt.X, clipAt.Y), scale);
                    PanelReel.Frosted(c, new Box(tl.X, tl.Y, clipAt.W * s, clipAt.H * s), ClipView.Radius * s, v, Windows);
                    var was = c.Transform; c.Transform = scale * was; c.Push(null, v); clip.View.Draw(c, clipAt, true, true); c.Pop(); c.Transform = was;
                }
                if (island) isl.Render(c); picker?.Draw(c, k, Windows);
                Caps(c, W / k / 2, (float?)j["CapsAt"] ?? (work.Bottom + H) / 2 / k);
                float held = (float)Math.Clamp((clock.Now - click.at) / 0.12, 0, 1); if (!click.down) held = 1 - held;
                var cur = edge ? sizer : arrow; var hot = j[edge ? "SizerHot" : "ArrowHot"]!; float size = ((float?)j["PointerSize"] ?? 32) * (1 - 0.08f * held);
                c.Image(cur, new Box(p.X / k - (float)hot[0]! * size, p.Y / k - (float)hot[1]! * size, size, size), 1, 0, true);
            });
            if (enc != null) enc.StandardInput.BaseStream.Write(off.Pixels(H)); else off.SavePng(Path.Combine(dir, $"f{frame:D4}.png"));
        }
        void Caps(Canvas c, float cx, float cy)
        {
            float al = second == null ? 0 : (float)Math.Clamp(Math.Min((clock.Now - pressedAt) / 0.12, 1 - (clock.Now - letGo) / 0.2), 0, 1); if (al <= 0) return;
            float Wide(string s) => Math.Max(34, c.Measure(s, 14, FontWeight.SemiBold).w + 24);
            var caps = held.Append(second).ToArray(); float x = cx - (caps.Sum(Wide) + 6) / 2;
            foreach (var s in caps)
            {
                var b = new Box(x, cy - 17, Wide(s), 34);
                c.Fill(b, Col.Hex(0x1c1c20, 0.82f * al), 8); c.Stroke(b.Inset(0.5f), Col.White.A(0.20f * al), 7.5f, 1);
                c.Text(s, b, 14, Col.White.A(al), FontWeight.SemiBold, HAlign.Center); x += b.W + 6;
            }
        }
    }
}
