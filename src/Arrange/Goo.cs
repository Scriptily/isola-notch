using System.Numerics;
using Isola.Native;

namespace Isola.Arrange;

/// <summary>
/// The outline of the glass around windows. Each has a rim of it, and where two come near each other the rims reach out,
/// touch and run together, as drops do: the outline is where the distance to all of them, blended smoothly, is nothing.
/// Far from each other it's a rounded rectangle around each; near, both bulge along the length they face each other;
/// nearer, a neck joins them; and beside each other, one line runs around both.
///
/// Computed anew for every frame, so it looks only at the places the line can be: a block of the screen further from every
/// window than it is wide has none of it.
/// </summary>
public sealed class Goo
{
    /// <summary>One window: its frame, how round its corners are, and how far its rim comes out of it, all in pixels.</summary>
    /// <param name="Reach">how much it blends with the ones before it: 0, not at all. The glass between two reaches across half of it</param>
    public readonly record struct Drop(float L, float T, float R, float B, float Round, float Rim, float Reach)
    {
        public Drop(RECT r, float round, float rim, float reach) : this(r.Left, r.Top, r.Right, r.Bottom, round, rim, reach) { }

        /// <summary>The distance to its rim's edge; negative inside.</summary>
        public float Away(float x, float y)
        {
            float qx = MathF.Abs(x - (L + R) / 2) - (R - L) / 2 + Round, qy = MathF.Abs(y - (T + B) / 2) - (B - T) / 2 + Round;
            float ox = MathF.Max(qx, 0), oy = MathF.Max(qy, 0);
            return MathF.Sqrt(ox * ox + oy * oy) + MathF.Min(MathF.Max(qx, qy), 0) - Round - Rim;
        }
    }

    readonly List<Drop> drops = new();
    float reach;

    public void Set(IEnumerable<Drop> l) { drops.Clear(); drops.AddRange(l); reach = drops.Count == 0 ? 0 : drops.Max(d => d.Reach); }

    static float Blend(float a, float b, float k)
    {
        if (k <= 0) return MathF.Min(a, b);
        float h = MathF.Max(k - MathF.Abs(a - b), 0) / k;
        return MathF.Min(a, b) - h * h * k * 0.25f;
    }

    public float Away(float x, float y)
    {
        float d = drops[0].Away(x, y);
        for (int i = 1; i < drops.Count; i++) d = Blend(d, drops[i].Away(x, y), drops[i].Reach);
        return d;
    }

    /// <summary>How far apart two windows may be and still have the glass between them in one piece.</summary>
    public static float Bridges(float rim, float reach) => 2 * rim + reach / 2;

    const int Per = 8;   // cells to a block
    readonly Dictionary<long, (long a, long b)> next = new();
    readonly Dictionary<long, Vector2> at = new();

    /// <summary>The outline as closed lines, in pixels. More than one when there are pieces apart, or a hole between them.</summary>
    /// <param name="cell">how fine it's looked at; corners are this much of a straight line at most</param>
    public List<Vector2[]> Lines(float cell = 4)
    {
        var lines = new List<Vector2[]>();
        if (drops.Count == 0) return lines;
        next.Clear(); at.Clear();
        float pad = drops.Max(d => d.Rim) + reach / 4 + cell * 2;
        float x0 = drops.Min(d => d.L) - pad, y0 = drops.Min(d => d.T) - pad, x1 = drops.Max(d => d.R) + pad, y1 = drops.Max(d => d.B) + pad;
        float block = cell * Per, half = block * 0.7072f + reach / 4 + 1;
        int nx = (int)MathF.Ceiling((x1 - x0) / block), ny = (int)MathF.Ceiling((y1 - y0) / block);
        Span<float> v = stackalloc float[(Per + 1) * (Per + 1)];
        for (int by = 0; by < ny; by++)
            for (int bx = 0; bx < nx; bx++)
            {
                float ox = x0 + bx * block, oy = y0 + by * block;
                if (MathF.Abs(Away(ox + block / 2, oy + block / 2)) > half) continue;
                for (int j = 0; j <= Per; j++) for (int i = 0; i <= Per; i++) { float d = Away(ox + i * cell, oy + j * cell); v[j * (Per + 1) + i] = d == 0 ? 1e-4f : d; }
                for (int j = 0; j < Per; j++)
                    for (int i = 0; i < Per; i++)
                    {
                        float a = v[j * (Per + 1) + i], b = v[j * (Per + 1) + i + 1], c = v[(j + 1) * (Per + 1) + i + 1], d = v[(j + 1) * (Per + 1) + i];
                        int kind = (a < 0 ? 1 : 0) | (b < 0 ? 2 : 0) | (c < 0 ? 4 : 0) | (d < 0 ? 8 : 0);
                        if (kind is 0 or 15) continue;
                        long gx = bx * Per + i, gy = by * Per + j;
                        float x = ox + i * cell, y = oy + j * cell;
                        // the cell's four sides, each known by its place so that the next cell finds the same point
                        long top = Key(gx, gy, 0), left = Key(gx, gy, 1), bottom = Key(gx, gy + 1, 0), right = Key(gx + 1, gy, 1);
                        if (a < 0 != b < 0) at[top] = new(x + cell * a / (a - b), y);
                        if (a < 0 != d < 0) at[left] = new(x, y + cell * a / (a - d));
                        if (d < 0 != c < 0) at[bottom] = new(x + cell * d / (d - c), y + cell);
                        if (b < 0 != c < 0) at[right] = new(x + cell, y + cell * b / (b - c));
                        switch (kind)
                        {
                            case 1 or 14: Link(left, top); break;
                            case 2 or 13: Link(top, right); break;
                            case 4 or 11: Link(right, bottom); break;
                            case 8 or 7: Link(bottom, left); break;
                            case 3 or 12: Link(left, right); break;
                            case 6 or 9: Link(top, bottom); break;
                            // two corners across from each other: joined if the middle is inside
                            case 5: if (Away(x + cell / 2, y + cell / 2) < 0) { Link(left, bottom); Link(top, right); } else { Link(left, top); Link(right, bottom); } break;
                            case 10: if (Away(x + cell / 2, y + cell / 2) < 0) { Link(left, top); Link(right, bottom); } else { Link(top, right); Link(left, bottom); } break;
                        }
                    }
            }
        var line = new List<Vector2>();
        while (next.Count > 0)
        {
            line.Clear();
            long start = next.Keys.First(), from = 0, now = start;
            while (next.Remove(now, out var n))
            {
                line.Add(at[now]);
                long to = n.a != from ? n.a : n.b;
                from = now; now = to;
                if (now == 0) break;
            }
            if (line.Count > 3) lines.Add(Straight(line));
        }
        return lines;
    }

    static long Key(long x, long y, int way) => ((y + 1) << 32 | (x + 1) << 1 | (uint)way) + 1;
    void Link(long a, long b) { Add(a, b); Add(b, a); }
    void Add(long a, long b) => next[a] = next.TryGetValue(a, out var n) ? (n.a, b) : (b, 0);

    /// <summary>Without the points a straight line has no use for: a window's sides are most of it.</summary>
    static Vector2[] Straight(List<Vector2> l)
    {
        var kept = new List<Vector2>(); int n = l.Count;
        for (int i = 0; i < n; i++)
        {
            var p = kept.Count > 0 ? kept[^1] : l[(i + n - 1) % n]; var q = l[i]; var r = l[(i + 1) % n];
            var u = q - p; var w = r - q;
            float cross = u.X * w.Y - u.Y * w.X;
            if (MathF.Abs(cross) <= 0.012f * u.Length() * w.Length() && Vector2.Dot(u, w) > 0) continue;
            kept.Add(q);
        }
        return kept.Count > 2 ? kept.ToArray() : l.ToArray();
    }
}
