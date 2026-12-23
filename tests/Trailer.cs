using System.Diagnostics;
using System.Net;
using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using Box = Isola.Render.Box;

namespace Isola.Tests;

/// <summary>
/// The Store trailer's island footage: the real island, drawn off screen at 4K (a 1920 x 1080 screen at 200%) on a
/// fixed 60 frames a second, while a pointer moves and clicks the way a hand does. Nothing is shown and no input is
/// sent: the pointer is fed to the island's own handlers. Each scene writes:
///   island.mkv  the island's window, premultiplied BGRA, lossless (FFV1)
///   glass.mkv   where Sea glass blurs the desktop behind it (grey, 0 to 255)
///   frames.tsv  per frame: the pointer (screen pixels), its cursor, a click, and the island's shape
/// store/trailer's compositor lays these over the wallpaper and does the blur Windows would.
/// </summary>
static partial class Trailer
{
    public const int Fps = 60;
    // pixels per DIP: 2 is a 4K screen; the trailer's takes use 4, so its close-ups (about 2x) stay sharp in 4K
    public static readonly float Scale = float.TryParse(Environment.GetEnvironmentVariable("TRAILER_SCALE"), System.Globalization.CultureInfo.InvariantCulture, out var k) ? k : 2;
    public const float ScreenW = 1920, ScreenH = 1080;
    // the island's window: wide and tall enough for the biggest tab, centered at the top of the screen
    public const float WinW = 1400, WinH = 760;
    public static float WinX => (ScreenW - WinW) / 2;

    sealed class Host : IIslandHost
    {
        public float WindowWidth => WinW;
        public float WindowHeight => WinH;
        public Box Hit; public float HitRadius;
        public CursorKind Cursor = CursorKind.Arrow;
        public (float x, float y, bool on) Pointer = (WinW / 2, WinH + 300, true);
        public bool Keyboard, ButtonDown;
        public bool MouseButtonDown => ButtonDown;
        public void RequestFrame() { }
        public void SetHitArea(Box island, float radius, Box extra = default) { Hit = island; HitRadius = radius; }
        public void SetShown(bool shown) { }
        public void BackOnTop() { }
        public void TouchTyping(bool on) { }
        public void TakeKeyboard(bool on) => Keyboard = on;
        public void SetCursor(CursorKind k) => Cursor = k;
        (float x, float y, bool onScreen) IIslandHost.Cursor() => Pointer;
        public void OpenSettings(string section = null) { }
        public void ShowContextMenu(float x, float y) { }
        public void StartFileDrag(IReadOnlyList<string> paths) { }
        public void StartTextDrag(string text) { }
    }

    /// <summary>LRCLIB through a cache beside the songs: looked up for real once, the same answer every take after.</summary>
    sealed class CachedLrcLib(string dir) : HttpMessageHandler
    {
        readonly HttpMessageInvoker real = new(new HttpClientHandler());
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            string key = System.Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(req.RequestUri!.AbsoluteUri)))[..16];
            string file = Path.Combine(dir, "lrclib-" + key + ".json");
            if (!File.Exists(file))
            {
                using var fresh = new HttpRequestMessage(req.Method, req.RequestUri);
                foreach (var h in req.Headers) fresh.Headers.TryAddWithoutValidation(h.Key, h.Value);
                using var r = await real.SendAsync(fresh, ct);
                File.WriteAllText(file, ((int)r.StatusCode) + "\n" + await r.Content.ReadAsStringAsync(ct));
            }
            var text = File.ReadAllText(file);
            int nl = text.IndexOf('\n');
            return new HttpResponseMessage((HttpStatusCode)int.Parse(text[..nl])) { Content = new StringContent(text[(nl + 1)..]) };
        }
    }

    // ---- the cut ------------------------------------------------------------------------------------------

    /// <summary>store/trailer/cut.json, shared with edit.py: the music's tempo, where its drop lands, and the beats each scene plays over.</summary>
    sealed class Cut
    {
        public readonly double Beat, SongStart;
        public readonly double From, To;
        public readonly float[] Song;

        public Cut(string scene)
        {
            string root = null;
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null && root == null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "store", "trailer", "cut.json"))) root = d.FullName;
            var j = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(root!, "store", "trailer", "cut.json")))!;
            Beat = 60 / (double)j["bpm"]!;
            SongStart = (double)j["drop"]! - (int)j["dropBeat"]! * Beat;
            if (j["scenes"]![scene] is { } span) { From = (double)span[0]!; To = (double)span[1]!; }
            else { From = 0; To = 1000; }
            // the music as raw samples, beside the mp3s: the visualizer moves to what the trailer plays
            string raw = Path.Combine(root!, ".work", "trailer", "music", (string)j["track"] + ".f32");
            if (File.Exists(raw)) Song = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(raw)).ToArray();
        }
    }

    // ---- one take -----------------------------------------------------------------------------------------

    sealed class Take : IDisposable
    {
        public readonly Island.Island Isl;
        public readonly FakeClock Clock;
        public readonly Host H = new();
        public readonly Random Rnd;
        readonly Scenarios.Offscreen island, glass;
        readonly Process enc, encGlass;
        readonly StreamWriter log;
        readonly int pw, ph;
        public int Frame;
        /// <summary>False while a scene gets to its starting point; its first frame written is the beat it starts on.</summary>
        public bool Rolling { get; private set; }
        public readonly Cut Cut;
        // the pointer, in screen DIPs
        public float X, Y;
        string click = "-";
        bool inside;

        public Take(string dir, Config cfg, Hub svc, int seed, string scene = "")
        {
            Directory.CreateDirectory(dir);
            Rnd = new Random(seed);
            Cut = new Cut(scene);
            Rolling = scene.Length == 0;
            Ui.Reset();
            Clock = new FakeClock { Wall = new DateTime(2026, 12, 18, 9, 41, 0) };
            Ui.Clock = Clock;
            Isola.Render.SeaGlass.Effects = () => true;
            Isl = new Island.Island(cfg, H, Clock) { Svc = svc };
            island = new Scenarios.Offscreen((int)WinW, (int)WinH, Scale);
            glass = new Scenarios.Offscreen((int)WinW, (int)WinH, Scale);
            pw = (int)(WinW * Scale); ph = (int)(WinH * Scale);
            enc = Ffmpeg($"-f rawvideo -pix_fmt bgra -s {pw}x{ph} -r {Fps} -i - -c:v ffv1 -level 3 -slicecrc 0 -pix_fmt bgra \"{Path.Combine(dir, "island.mkv")}\"");
            encGlass = Ffmpeg($"-f rawvideo -pix_fmt gray -s {pw}x{ph} -r {Fps} -i - -c:v ffv1 -level 3 -pix_fmt gray \"{Path.Combine(dir, "glass.mkv")}\"");
            log = new StreamWriter(Path.Combine(dir, "frames.tsv"));
            // where the pointer and the island's shape are, in screen DIPs; the videos are Scale pixels to the DIP
            File.WriteAllText(Path.Combine(dir, "take.json"), FormattableString.Invariant($"{{\"scale\": {Scale}, \"fps\": {Fps}, \"screen\": [{ScreenW}, {ScreenH}], \"window\": [{WinX}, 0, {WinW}, {WinH}], \"from\": {Cut.From}}}"));
            log.WriteLine("frame\tx\ty\tcursor\tclick\tshape_x\tshape_y\tshape_w\tshape_h\tmode\ttab");
            X = ScreenW / 2 + 240; Y = ScreenH + 40;
            Isl.Start();
        }

        static Process Ffmpeg(string args)
        {
            var p = Process.Start(new ProcessStartInfo("ffmpeg", "-v error -y " + args) { RedirectStandardInput = true, UseShellExecute = false });
            return p!;
        }

        /// <summary>One 60th of a second: the island steps, the pointer is fed to it, and the frame is written.</summary>
        /// <summary>Once a second of the take, as the app's own timers that run on real time (the performance sampler).</summary>
        public Action OnSecond;

        public void Step()
        {
            if (Rolling ? Frame % Fps == 0 : ++warm % Fps == 0) OnSecond?.Invoke();
            FeedPointer();
            Clock.Advance(1.0 / Fps, Isl, 1.0 / Fps);
            island.Draw(c => Isl.Render(c));
            if (!Rolling) return;
            var px = island.Pixels((int)(WinH * Scale));
            enc.StandardInput.BaseStream.Write(px);
            // the glass: the shape Windows would blur, as the app hands it over (App.PlaceGlass)
            glass.Draw(c =>
            {
                if (Isl.Glass is not { } g) return;
                var brush = c.Brush(new Color4(1, 1, 1, g.A));
                if (g.Notch) { using var shape = Island.Island.NotchGeometry(g.Box, g.R); c.C.FillGeometry(shape, brush); }
                else c.C.FillRoundedRectangle(new RoundedRectangle(new Box(g.Box.X + 0.25f, g.Box.Y + 0.25f, g.Box.W - 0.5f, g.Box.H - 0.5f).Raw, Math.Max(0, g.R - 0.25f), Math.Max(0, g.R - 0.25f)), brush);
            });
            var gp = glass.Pixels((int)(WinH * Scale));
            var gray = new byte[pw * ph];
            for (int i = 0; i < gray.Length; i++) gray[i] = gp[i * 4 + 3];
            encGlass.StandardInput.BaseStream.Write(gray);
            var s = Isl.Shape;
            log.WriteLine(FormattableString.Invariant($"{Frame}\t{X:0.00}\t{Y:0.00}\t{(inside ? H.Cursor : CursorKind.Arrow)}\t{click}\t{s.X + WinX:0.00}\t{s.Y:0.00}\t{s.W:0.00}\t{s.H:0.00}\t{Isl.Mode}\t{Isl.Tab}"));
            click = "-";
            Frame++;
        }

        int warm;

        /// <summary>From here it's written: the scene is where its first beat should find it.</summary>
        public void Roll() { Rolling = true; Frame = 0; click = "-"; }

        /// <summary>The beat it is now (as the trailer counts them).</summary>
        public double BeatNow => Cut.From + Frame / (Fps * Cut.Beat);
        /// <summary>Where in the music now is: in the trailer's time once rolling, just before it until then.</summary>
        public double SongNow => Cut.SongStart + Cut.From * Cut.Beat + (Rolling ? Frame / (double)Fps : warm % Fps / (double)Fps - 1);

        /// <summary>Waits for a beat; says so when the scene got there late (its moves need more room, or speed).</summary>
        public void Until(double beat)
        {
            int f = (int)Math.Round((beat - Cut.From) * Cut.Beat * Fps);
            if (Frame > f) Console.WriteLine($"  late for beat {beat}: {(Frame - f) / (Cut.Beat * Fps):0.00} beats");
            while (Frame < f) Step();
        }

        /// <summary>A click whose press lands on a beat: the pointer sets off in time and rests on the control until then.</summary>
        public void ClickOn(string id, double beat, double speed)
        {
            MoveTo(id, speed);
            Until(beat);
            Press();
        }

        // the island's window takes the pointer only over the island (the rest of the window lets it through)
        void FeedPointer()
        {
            float wx = X - WinX, wy = Y;
            H.Pointer = (wx, wy, true);
            var hit = H.Hit;
            bool over = hit.W > 0 && wx >= hit.X - 2 && wx <= hit.Right + 2 && wy >= hit.Y - 2 && wy <= hit.Bottom + 2;
            if (over) { Isl.MouseMove(wx, wy); inside = true; }
            else if (inside) { Isl.MouseLeave(); inside = false; }
        }

        public void Hold(double s) { int n = (int)Math.Round(s * Fps); for (int i = 0; i < n; i++) Step(); }

        /// <summary>
        /// The pointer to a point the way a hand moves it: a quick start and a soft landing (minimum jerk) along a
        /// slight curve, its time from the distance (Fitts), sometimes a little past the target and back, and a faint
        /// unsteadiness that never adds up.
        /// </summary>
        public void Move(float tx, float ty, double speed = 1)
        {
            float x0 = X, y0 = Y, dx = tx - x0, dy = ty - y0, d = MathF.Sqrt(dx * dx + dy * dy);
            if (d < 1) return;
            double T = (0.24 + 0.13 * Math.Log2(d / 18 + 1)) / speed;
            // the curve bows to one side, more on long moves
            float side = Rnd.Next(2) == 0 ? -1 : 1, bow = side * Math.Min(60f, d * (0.06f + 0.06f * (float)Rnd.NextDouble()));
            float nx = -dy / d, ny = dx / d;
            bool overshoot = d > 160 && Rnd.NextDouble() < 0.55;
            float ox = overshoot ? dx / d * (4 + 6 * (float)Rnd.NextDouble()) : 0, oy = overshoot ? dy / d * (3 + 4 * (float)Rnd.NextDouble()) : 0;
            float ex = tx + ox, ey = ty + oy;
            float cx = (x0 + ex) / 2 + nx * bow, cy = (y0 + ey) / 2 + ny * bow;
            int n = Math.Max(2, (int)Math.Round(T * Fps));
            double jx = 0, jy = 0;
            for (int i = 1; i <= n; i++)
            {
                double t = i / (double)n, s = t * t * t * (10 - 15 * t + 6 * t * t);
                float u = (float)s;
                // a quadratic curve through the bow
                X = (1 - u) * (1 - u) * x0 + 2 * (1 - u) * u * cx + u * u * ex;
                Y = (1 - u) * (1 - u) * y0 + 2 * (1 - u) * u * cy + u * u * ey;
                // unsteadiness: smoothed noise, gone by the end
                jx = jx * 0.8 + (Rnd.NextDouble() - 0.5) * 0.9; jy = jy * 0.8 + (Rnd.NextDouble() - 0.5) * 0.9;
                X += (float)(jx * (1 - t)); Y += (float)(jy * (1 - t));
                Step();
            }
            if (overshoot)
            {
                int m = 7 + Rnd.Next(5);
                float sx = X, sy = Y;
                for (int i = 1; i <= m; i++) { double t = i / (double)m, s = t * t * (3 - 2 * t); X = sx + (tx - sx) * (float)s; Y = sy + (ty - sy) * (float)s; Step(); }
            }
            X = tx; Y = ty;
        }

        /// <summary>To a control by its id, a little off its middle, as a person lands on it.</summary>
        public void MoveTo(string id, double speed = 1)
        {
            var z = Isl.Ux.Find(id) ?? throw new Exception($"no control \"{id}\" (there are: {string.Join(", ", Isl.Ux.LiveZones.Select(q => q.Id))})");
            var b = z.Box;
            float jx = (float)(Rnd.NextDouble() - 0.5) * Math.Min(10, b.W * 0.3f), jy = (float)(Rnd.NextDouble() - 0.5) * Math.Min(6, b.H * 0.3f);
            Move(b.CX + WinX + jx, b.CY + jy, speed);
        }

        /// <summary>A click where the pointer is: a short settle, the press (held about a tenth of a second), the release.</summary>
        public void Click()
        {
            Hold(0.06 + Rnd.NextDouble() * 0.08);
            Press();
        }

        /// <summary>The button down now, and up a moment later.</summary>
        public void Press()
        {
            float wx = X - WinX, wy = Y;
            H.ButtonDown = true; click = "down";
            Isl.MouseDown(wx, wy);
            Hold(0.07 + Rnd.NextDouble() * 0.05);
            H.ButtonDown = false; click = "up";
            Isl.MouseUp(wx, wy);
            Step();
        }

        public void ClickOn(string id, double speed = 1) { MoveTo(id, speed); Click(); }

        /// <summary>A key pressed and let go (Enter, Escape), a moment after the last one typed.</summary>
        public void Key(int vk) { Hold(0.12 + Rnd.NextDouble() * 0.1); Isl.KeyDown(vk, false, false); Step(); }

        public bool Has(string id) => Isl.Ux.Find(id) != null;

        /// <summary>Typed as a quick typist does: uneven, quicker inside a word, a moment longer at a space.</summary>
        public void Type(string text, double pace = 1)
        {
            double owed = 0;   // the gaps are shorter than a couple of frames: what rounding drops is carried on
            foreach (char ch in text)
            {
                Isl.CharIn(ch);
                owed += (0.032 + Rnd.NextDouble() * 0.04 + (ch == ' ' ? 0.02 + Rnd.NextDouble() * 0.03 : 0)) * pace * Fps;
                for (; owed >= 1; owed--) Step();
            }
        }

        public void Dispose()
        {
            enc.StandardInput.Close(); encGlass.StandardInput.Close();
            enc.WaitForExit(); encGlass.WaitForExit();
            log.Dispose(); island.Dispose(); glass.Dispose();
        }
    }

    // ---- the shared setup ------------------------------------------------------------------------------------

    static Config Look() => new()
    {
        Theme = "glass", Style = "notch", Glow = true, GlowColors = "auto", Lyrics = true, HelloOnLaunch = false,
    };

    static Hub Services(FakeClock clock, string media, Island.Island isl = null)
    {
        var svc = new Hub();
        return svc;
    }

    static ShowcaseMedia Songs(Take t, string list)
    {
        var show = new ShowcaseMedia(list, t.Clock);
        t.Isl.Svc.Media = show;
        if (t.Cut.Song != null) show.Hear(t.Cut.Song, () => t.SongNow);
        show.Changed += () => { t.Isl.ActivityChanged(); t.Isl.UpdateGlowColors(); };
        show.TrackChanged += (o, n) => t.Isl.TrackChanged(o, n);
        t.Isl.Svc.Lyrics = new LyricsService(t.Clock, new CachedLrcLib(Path.GetDirectoryName(Path.GetFullPath(list))!));
        return show;
    }

    /// <summary>Waits (in real time, the clock held) for the lyrics to come back, so a take never shows them loading.</summary>
    static void LyricsReady(Take t, int songs)
    {
        for (int k = 0; k < songs; k++)
        {
            var m = t.Isl.Svc.Media.Current;
            for (int i = 0; i < 500 && m != null && t.Isl.Svc.Lyrics.For(m).state == LyricsService.State.Loading; i++) Thread.Sleep(20);
        }
    }

    // ---- scenes ---------------------------------------------------------------------------------------------

    /// <summary>A song playing at rest, the pointer comes up, rests on the island, opens it, and the lyrics play.</summary>
    static void NowPlaying(string dir, string media)
    {
        using var t = new Take(dir, Look(), new Hub(), 3);
        Songs(t, Path.Combine(media, "tracks.json"));
        t.Hold(0.4);
        LyricsReady(t, 1);
        t.Hold(1.0);
        // up to the island and onto it
        var s = t.Isl.Shape;
        t.Move(s.CX + WinX + 30, s.CY + 4);
        t.Hold(0.7);
        t.Click();
        t.Hold(4.0);
    }
}
