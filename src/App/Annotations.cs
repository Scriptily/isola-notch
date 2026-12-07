using System.Numerics;
using RectangleF = System.Drawing.RectangleF;
using Isola.Native;
using Vortice.Mathematics;

namespace Isola.App;

/// <summary>
/// What's drawn on a screenshot before it's taken: pen strokes, arrows, boxes, ellipses, text and blurred patches,
/// in desktop pixels, kept apart from the window that shows them so each can be tested. The order they were drawn
/// is the order they're painted, except blurs, which go under everything (a box drawn around a blurred name stays
/// sharp).
/// </summary>
public sealed class Annotations
{
    public enum Tool { Region, Pen, Arrow, Rect, Ellipse, Text, Blur }

    public sealed class Mark
    {
        public Tool Kind;
        public Color4 Color;
        /// <summary>Stroke width, or the text's size, in pixels.</summary>
        public float Size;
        /// <summary>The pen's path; for the others, where the drag began and ended.</summary>
        public List<Vector2> Points = new();
        public string Text = "";

        public Vector2 A => Points[0];
        public Vector2 B => Points[^1];

        /// <summary>The box a drag spans (Shift kept it square, or round).</summary>
        public RectangleF Span
        {
            get
            {
                float x0 = Math.Min(A.X, B.X), y0 = Math.Min(A.Y, B.Y);
                return new RectangleF(x0, y0, Math.Abs(B.X - A.X), Math.Abs(B.Y - A.Y));
            }
        }

        /// <summary>Everything the mark covers, its stroke too, for hit tests.</summary>
        public RectangleF Bounds
        {
            get
            {
                if (Kind == Tool.Text) return new RectangleF(A.X, A.Y, Math.Max(Size, TextWidth), TextHeight);
                float x0 = Points.Min(p => p.X), y0 = Points.Min(p => p.Y), x1 = Points.Max(p => p.X), y1 = Points.Max(p => p.Y);
                float pad = Kind == Tool.Blur ? 0 : Size / 2 + (Kind == Tool.Arrow ? Size * 2 : 0);
                return new RectangleF(x0 - pad, y0 - pad, x1 - x0 + 2 * pad, y1 - y0 + 2 * pad);
            }
        }

        /// <summary>Set by whoever measures the text (the overlay, with DirectWrite).</summary>
        public float TextWidth, TextHeight;
    }

    public readonly List<Mark> Marks = new();
    public Tool Current = Tool.Region;

    // Undo and redo go through what was done, not just the list: a drawing added, or one removed with a right-click
    // (undo brings it back where it was). Anything new done after an undo drops what could be redone.
    readonly record struct Step(bool Added, Mark Mark, int Index);
    readonly List<Step> done = new(), undone = new();
    public bool CanUndo => done.Count > 0 || Typing != null;
    public bool CanRedo => undone.Count > 0 && Typing == null && Drawing == null;
    void Did(Step s) { done.Add(s); undone.Clear(); }
    public Color4 Color = Palette[0];
    /// <summary>A pixel's size in the picture: strokes and text grow with the screen's scale, so they read the same on every screen.</summary>
    public float Scale = 1;

    public static readonly Color4[] Palette =
    {
        new(1f, 0.231f, 0.188f, 1), new(1f, 0.584f, 0f, 1), new(1f, 0.8f, 0f, 1),
        new(0.204f, 0.78f, 0.349f, 1), new(0.039f, 0.518f, 1f, 1), new(1, 1, 1, 1), new(0, 0, 0, 1),
    };

    public const float PenWidth = 4, ShapeWidth = 4, TextSize = 26, BlurCell = 12;

    /// <summary>The mark being drawn, null between drags.</summary>
    public Mark Drawing { get; private set; }
    /// <summary>The text mark being typed into, null when none.</summary>
    public Mark Typing { get; private set; }

    public bool Draws => Current != Tool.Region;

    public void Down(Vector2 p)
    {
        if (Typing != null) CommitText();
        if (Current == Tool.Region) return;
        if (Current == Tool.Text)
        {
            Typing = new Mark { Kind = Tool.Text, Color = Color, Size = TextSize * Scale, Points = { p } };
            Marks.Add(Typing);
            return;
        }
        Drawing = new Mark
        {
            Kind = Current, Color = Color, Points = Current == Tool.Pen ? new() { p } : new() { p, p },
            Size = Current switch { Tool.Pen => PenWidth, Tool.Blur => BlurCell, _ => ShapeWidth } * Scale,
        };
        Marks.Add(Drawing);
    }

    public void Move(Vector2 p, bool shift)
    {
        if (Drawing == null) return;
        if (Drawing.Kind == Tool.Pen)
        {
            // a point only once the pen has moved a pixel: a held mouse doesn't pile up thousands
            if (Vector2.Distance(Drawing.Points[^1], p) >= 1) Drawing.Points.Add(p);
            return;
        }
        var a = Drawing.A;
        if (shift)
        {
            var d = p - a;
            if (Drawing.Kind == Tool.Arrow)
            {
                // Shift: the arrow snaps to the nearest 45 degrees
                float ang = MathF.Round(MathF.Atan2(d.Y, d.X) / (MathF.PI / 4)) * (MathF.PI / 4), len = d.Length();
                p = a + new Vector2(MathF.Cos(ang), MathF.Sin(ang)) * len;
            }
            else
            {
                float s = Math.Max(Math.Abs(d.X), Math.Abs(d.Y));
                p = a + new Vector2(d.X >= 0 ? s : -s, d.Y >= 0 ? s : -s);
            }
        }
        Drawing.Points[1] = p;
    }

    public void Up()
    {
        if (Drawing == null) return;
        var m = Drawing;
        Drawing = null;
        // a click with a drawing tool (the first half of a double-click, say) leaves nothing behind
        if (m.Kind == Tool.Pen ? m.Points.All(q => Vector2.Distance(q, m.A) < 3) : Vector2.Distance(m.A, m.B) < 4)
            Marks.Remove(m);
        else if (Marks.Contains(m)) Did(new Step(true, m, Marks.IndexOf(m)));
    }

    /// <summary>Text typed into the text mark being edited. Enter ends it (Shift+Enter is a new line).</summary>
    public void Char(char ch, bool shift)
    {
        if (Typing == null) return;
        if (ch == '\r') { if (shift) Typing.Text += "\n"; else CommitText(); return; }
        if (ch == '\b') { if (Typing.Text.Length > 0) Typing.Text = Typing.Text[..^1]; return; }
        if (ch >= ' ') Typing.Text += ch;
    }

    /// <summary>Ends typing; an empty text mark is dropped.</summary>
    public void CommitText()
    {
        if (Typing == null) return;
        if (Typing.Text.Trim().Length == 0) Marks.Remove(Typing);
        else if (Marks.Contains(Typing)) Did(new Step(true, Typing, Marks.IndexOf(Typing)));
        Typing = null;
    }

    /// <summary>Takes back the last thing done (Ctrl+Z); the mark it touched, or null if there was nothing.</summary>
    public Mark Undo()
    {
        if (Typing != null)
        {
            // text being typed goes as a whole, as a drawing would
            var t = Typing; Typing = null;
            Marks.Remove(t);
            return t;
        }
        if (done.Count == 0) return null;
        var s = done[^1]; done.RemoveAt(done.Count - 1);
        Apply(s, back: true);
        undone.Add(s);
        return s.Mark;
    }

    /// <summary>Does again what Undo took back (Ctrl+Y or Ctrl+Shift+Z); the mark it touched, or null.</summary>
    public Mark Redo()
    {
        if (!CanRedo) return null;
        var s = undone[^1]; undone.RemoveAt(undone.Count - 1);
        Apply(s, back: false);
        done.Add(s);
        return s.Mark;
    }

    void Apply(Step s, bool back)
    {
        bool add = s.Added != back;
        if (add) Marks.Insert(Math.Clamp(s.Index, 0, Marks.Count), s.Mark);
        else Marks.Remove(s.Mark);
    }

    /// <summary>A finished drawing removed by the user (a right-click on it): undo brings it back.</summary>
    public bool Delete(Mark m)
    {
        int i = Marks.IndexOf(m);
        if (i < 0) return false;
        Marks.RemoveAt(i);
        Did(new Step(false, m, i));
        return true;
    }

    /// <summary>The topmost mark under a point, or null.</summary>
    public Mark At(Vector2 p)
    {
        for (int i = Marks.Count - 1; i >= 0; i--)
        {
            var b = Marks[i].Bounds;
            if (p.X >= b.X - 4 && p.X <= b.Right + 4 && p.Y >= b.Y - 4 && p.Y <= b.Bottom + 4) return Marks[i];
        }
        return null;
    }

    public bool Remove(Mark m) => m != null && Marks.Remove(m);

    /// <summary>
    /// Blurs <paramref name="r"/> (desktop pixels) of a picture whose top-left sits at (<paramref name="ox"/>,
    /// <paramref name="oy"/>): each cell becomes the average of its pixels, cells counted from the patch's own
    /// corner, so the overlay's preview and the saved picture match pixel for pixel. Big enough cells can't be
    /// read back, the way a soft blur of text sometimes can.
    /// </summary>
    public static void Pixelate(byte[] bgra, int w, int h, int ox, int oy, RECT r, int cell)
    {
        cell = Math.Max(2, cell);
        for (int cy = r.Top; cy < r.Bottom; cy += cell)
            for (int cx = r.Left; cx < r.Right; cx += cell)
            {
                int x0 = Math.Max(cx, ox), y0 = Math.Max(cy, oy);
                int x1 = Math.Min(Math.Min(cx + cell, r.Right), ox + w), y1 = Math.Min(Math.Min(cy + cell, r.Bottom), oy + h);
                if (x1 <= x0 || y1 <= y0) continue;
                long b = 0, g = 0, rr = 0; int n = 0;
                for (int y = y0; y < y1; y++)
                    for (int x = x0, i = ((y - oy) * w + (x0 - ox)) * 4; x < x1; x++, i += 4) { b += bgra[i]; g += bgra[i + 1]; rr += bgra[i + 2]; n++; }
                byte B = (byte)(b / n), G = (byte)(g / n), R = (byte)(rr / n);
                for (int y = y0; y < y1; y++)
                    for (int x = x0, i = ((y - oy) * w + (x0 - ox)) * 4; x < x1; x++, i += 4) { bgra[i] = B; bgra[i + 1] = G; bgra[i + 2] = R; bgra[i + 3] = 255; }
            }
    }

    /// <summary>A blur mark's patch in whole pixels.</summary>
    public static RECT PatchOf(Mark m)
    {
        var s = m.Span;
        return new RECT((int)MathF.Floor(s.X), (int)MathF.Floor(s.Y), (int)MathF.Ceiling(s.Right), (int)MathF.Ceiling(s.Bottom));
    }
}
