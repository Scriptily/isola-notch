using System.Numerics;
using Isola.Render;
using Vortice;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using Box = Isola.Render.Box;

namespace Isola.Island;

/// <summary>
/// What's deleted from a list crumbles: the row breaks into grains, from where it was pressed outward, and they drift off
/// and fade while the rows under it close up. Only the drawing lingers. The thing itself is gone at once, so nothing waits
/// for this, and a second delete never has to.
///
/// A list draws its rows through <see cref="Row"/>, which remembers how each was drawn until the next frame; whatever
/// deletes one calls <see cref="Blow(string)"/> first. The row is drawn once more into a picture, and its grains are parts
/// of that picture, sent to the graphics card in one call however many there are.
/// </summary>
public sealed class Dust
{
    /// <summary>How long the crumbling takes to cross a row, and a grain to fade: the shortest, and what chance adds.</summary>
    internal const double Sweep = 0.22, Life = 0.28, Vary = 0.22;
    /// <summary>Several at once go one after another, the last one this much later at most.</summary>
    internal const double Between = 0.045, Most = 0.24;
    /// <summary>The rows under it wait for it to come apart, then close up.</summary>
    internal const double Hold = 0.1, Close = 0.28;
    /// <summary>And the island, where it fits its list, keeps its size this long before it follows the rows.</summary>
    internal const double HoldRoom = 0.2;
    /// <summary>Grains in all; more rows make them bigger, not more. Fewer without a graphics card.</summary>
    const int Grains = 14000, GrainsInSoftware = 2500;

    readonly record struct Seen(Box Box, Box View, Action Draw, string List, float At, float Height);
    sealed class Cloud
    {
        public Seen Was; public ID2D1Bitmap1 Picture; public int Generation;
        public Vector2 At, From; public float Cell; public int Columns, Rows; public double Age; public uint Seed;
    }
    sealed class Gap { public string List; public float At, Height; public double Age; }

    readonly Ux ux;
    readonly Dictionary<string, Seen> seen = new();
    readonly List<Cloud> clouds = new();
    readonly List<Gap> gaps = new();
    uint seed = 1;

    public Dust(Ux ux) => this.ux = ux;

    public bool Alive => clouds.Count > 0 || gaps.Count > 0 || KeepsRoom;
    double since = double.PositiveInfinity;
    /// <summary>What was just deleted is still coming apart: what's under it waits.</summary>
    internal bool Waits => since < Hold;
    /// <summary>The same for the room it took.</summary>
    internal bool KeepsRoom => since < HoldRoom + lastStarts;
    double lastStarts;   // several go one after another: counted from the last
    /// <summary>How many times something was deleted.</summary>
    internal int Blows { get; private set; }
    internal int CloudsForTest => clouds.Count;
    internal int GrainsDrawnForTest;

    internal void Begin() => seen.Clear();

    /// <summary>Draws a row, and remembers how.</summary>
    /// <param name="view">the list it's in: what's scrolled past its ends doesn't crumble</param>
    /// <param name="list">the list's name, its place in it and the room it takes there, for the rows under it to close up</param>
    public void Row(string key, Box b, Box view, Action draw, string list = null, float at = 0, float height = 0)
    {
        seen[key] = new(b, view, draw, list, at, height);
        draw();
    }

    /// <summary>The row <paramref name="key"/> is about to be deleted.</summary>
    public void Blow(string key) => Blow(k => k == key);

    /// <summary>These rows are about to be deleted: from the top one down.</summary>
    public void Blow(Func<string, bool> which)
    {
        if (ux.ReduceMotion) return;
        var go = seen.Where(s => which(s.Key)).Select(s => s.Value).OrderBy(s => s.Box.Y).ThenBy(s => s.Box.X).ToList();
        if (go.Count == 0) return;
        float area = go.Sum(s => s.Box.W * s.Box.H);
        float cell = MathF.Max(2.2f, MathF.Sqrt(area / (Gfx.Software ? GrainsInSoftware : Grains)));
        double step = Math.Min(Between, Most / Math.Max(1, go.Count - 1));
        for (int i = 0; i < go.Count; i++)
        {
            var s = go[i];
            // it starts at what was pressed: the row's own button, or its nearest edge to a button further off
            var from = ux.MouseInside ? new Vector2(Math.Clamp(ux.MouseX, s.Box.X, s.Box.Right), Math.Clamp(ux.MouseY, s.Box.Y, s.Box.Bottom)) : new Vector2(s.Box.Right, s.Box.CY);
            clouds.Add(new Cloud { Was = s, Cell = cell, From = from, Age = -i * step, Seed = seed += 7919 });
            if (s.List != null && s.Height > 0) gaps.Add(new Gap { List = s.List, At = s.At, Height = s.Height, Age = 0 });
        }
        seen.Clear();
        since = 0; lastStarts = (go.Count - 1) * step; Blows++;
        ux.RequestFrame();
    }

    /// <summary>What was deleted is back.</summary>
    public void Drop()
    {
        foreach (var c in clouds) c.Picture?.Dispose();
        clouds.Clear(); gaps.Clear(); since = double.PositiveInfinity;
    }

    /// <summary>How much of what takes the rows' place shows: a list's "nothing here" comes as the last of the dust goes.</summary>
    public float After
    {
        get
        {
            if (clouds.Count == 0) return 1;
            double left = clouds.Max(c => Sweep + Life + Vary - c.Age), all = Sweep + Life + Vary;
            return (float)Ease.Smooth(Math.Clamp(1 - left / (0.75 * all), 0, 1));
        }
    }

    /// <summary>How far down a row still is from where it belongs, having been under one that's gone.</summary>
    /// <param name="at">where it belongs, in its list</param>
    public float Under(string list, float at)
    {
        if (gaps.Count == 0) return 0;
        float was = at, off = 0;
        foreach (var g in gaps.Where(g => g.List == list).OrderBy(g => g.At))
        {
            if (g.At > was + 0.5f) continue;
            was += g.Height;
            off += g.Height * (1 - (float)Ease.Smooth(Math.Clamp((g.Age - Hold) / Close, 0, 1)));
        }
        return off;
    }

    /// <returns>true while anything of it is left</returns>
    internal bool Step(double dt)
    {
        if (!Alive) return false;
        since += dt;
        foreach (var c in clouds) c.Age += dt;
        foreach (var g in gaps) g.Age += dt;
        gaps.RemoveAll(g => g.Age > Hold + Close);
        for (int i = clouds.Count - 1; i >= 0; i--)
            if (clouds[i].Age > Sweep + Life + Vary) { clouds[i].Picture?.Dispose(); clouds.RemoveAt(i); }
        // one frame more, without the last of it
        return true;
    }

    // ---- drawing -----------------------------------------------------------------------------------------------

    RawRectF[] to = []; RawRect[] of = []; Color4[] ink = [];

    /// <summary>One grain's moment: how far it has come, 0 (still in place) to 1 (gone).</summary>
    /// <param name="away">how far it is from where the crumbling starts, 0 to 1</param>
    internal static float Gone(double age, float away, float chance) =>
        (float)Math.Clamp((age - Sweep * (0.85 * away + 0.15 * chance)) / (Life + Vary * chance), 0, 1);

    /// <summary>Draws what's crumbling, over the list it was in.</summary>
    public void Paint(Canvas c)
    {
        GrainsDrawnForTest = 0;
        if (clouds.Count == 0) return;
        float s = c.Scale;
        var where = c.C.Transform;
        for (int i = clouds.Count - 1; i >= 0; i--)
        {
            var d = clouds[i];
            if (d.Picture != null && d.Generation == Gfx.Generation) continue;
            if (d.Picture != null || !Take(c, d, s, where)) { d.Picture?.Dispose(); clouds.RemoveAt(i); }   // the graphics card was reset, or it can't be drawn so: it's just gone
        }
        int most = clouds.Sum(d => d.Columns * d.Rows), n = 0;
        if (most == 0) return;
        if (to.Length < most) { to = new RawRectF[most]; of = new RawRect[most]; ink = new Color4[most]; }
        var parts = new List<(ID2D1Bitmap picture, int from, int count)>();
        foreach (var d in clouds)
        {
            int first = n, cell = Math.Max(1, (int)MathF.Round(d.Cell * s));
            var px = d.Picture.PixelSize; float w = d.Was.Box.W;
            for (int y = 0; y < d.Rows; y++)
                for (int x = 0; x < d.Columns; x++)
                {
                    uint h = (uint)(x * 374761393 + y * 668265263) ^ d.Seed; h = (h ^ (h >> 13)) * 1274126177; h ^= h >> 16;
                    float r1 = (h & 1023) / 1023f, r2 = ((h >> 10) & 1023) / 1023f, r3 = ((h >> 20) & 1023) / 1023f;
                    int l = x * cell, t = y * cell, r = Math.Min(px.Width, l + cell), b = Math.Min(px.Height, t + cell);
                    float gx = d.At.X + l / s, gy = d.At.Y + t / s;
                    float mid = gy + cell / s / 2;
                    if (mid < d.Was.View.Y || mid > d.Was.View.Bottom) continue;
                    float q = Gone(d.Age, Math.Min(1, Vector2.Distance(new(gx, gy), d.From) / w), r1);
                    if (q >= 1) continue;
                    var box = new RawRectF(gx, gy, gx + (r - l) / s, gy + (b - t) / s);
                    if (q > 0)
                    {
                        // off up and to the side it came apart from, each its own way, along a curve
                        float side = gx > d.From.X + 1 ? -0.6f : 1;
                        float dx = side * (10 + 44 * r2) * MathF.Pow(q, 1.6f) + 5 * MathF.Sin(q * 5 + r3 * 6.3f) * q;
                        float dy = -(6 + 34 * r3) * MathF.Pow(q, 1.35f) + 4 * MathF.Sin(q * 4 + r2 * 6.3f) * q;
                        float k = (1 - 0.5f * q) / 2, cx = (box.Left + box.Right) / 2 + dx, cy = (box.Top + box.Bottom) / 2 + dy, bw = box.Right - box.Left, bh = box.Bottom - box.Top;
                        box = new RawRectF(cx - bw * k, cy - bh * k, cx + bw * k, cy + bh * k);
                    }
                    to[n] = box; of[n] = new RawRect(l, t, r, b);
                    ink[n++] = new Color4(1, 1, 1, MathF.Pow(1 - q, 1.25f));
                }
            if (n > first) parts.Add((d.Picture, first, n - first));
        }
        GrainsDrawnForTest = n;
        if (n > 0 && !c.Grains(to, of, ink, n, parts)) Drop();
    }

    /// <summary>The row drawn once more, into a picture on the screen's own pixels, so it takes the row's place unseen.</summary>
    bool Take(Canvas c, Cloud d, float s, Matrix3x2 where)
    {
        var b = d.Was.Box;
        d.At = new(MathF.Floor((b.X + where.M31) * s) / s - where.M31, MathF.Floor((b.Y + where.M32) * s) / s - where.M32);
        int cell = Math.Max(1, (int)MathF.Round(d.Cell * s));
        int w = (int)MathF.Ceiling((b.Right - d.At.X) * s), h = (int)MathF.Ceiling((b.Bottom - d.At.Y) * s);
        int mark = ux.ZoneCount;
        d.Picture = c.Picture(w, h, d.At, d.Was.Draw);
        ux.DropZonesFrom(mark);   // it answers nothing any more
        d.Generation = Gfx.Generation; d.Columns = (w + cell - 1) / cell; d.Rows = (h + cell - 1) / cell;
        return d.Picture != null;
    }
}
