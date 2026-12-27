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
    public enum Tool { Region, Pen, Arrow, Rect, Ellipse, Text, Blur, Soften }

    /// <summary>The two that hide what's under them: Blur pixelates, Soften is a soft (out of focus) blur. Both are baked into the picture.</summary>
    public static bool Hides(Tool t) => t is Tool.Blur or Tool.Soften;

    public sealed class Mark
    {
        public Tool Kind;
        public Color4 Color;
        /// <summary>Stroke width, or the text's size, in pixels.</summary>
        public float Size;
        /// <summary>The pen's path; for the others, where the drag began and ended.</summary>
        public List<Vector2> Points = new();
        public string Text = "";
        /// <summary>A box or ellipse filled in with its color, not just outlined.</summary>
        public bool Filled;

        /// <summary>Whether a drawing of this kind can be filled in.</summary>
        public static bool Fillable(Tool t) => t is Tool.Rect or Tool.Ellipse;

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
                float pad = Hides(Kind) ? 0 : Size / 2 + (Kind == Tool.Arrow ? Size * 2 : 0);
                return new RectangleF(x0 - pad, y0 - pad, x1 - x0 + 2 * pad, y1 - y0 + 2 * pad);
            }
        }

        /// <summary>How wide a text gets before it goes on in a new line, in pixels.</summary>
        public float Wrap = 4000;

        /// <summary>Set by whoever measures the text (the overlay, with DirectWrite).</summary>
        public float TextWidth, TextHeight;
    }

    public readonly List<Mark> Marks = new();
    public Tool Current = Tool.Region;

    // Undo and redo go through what was done, not just the list: a drawing added, one removed with a right-click
    // (undo brings it back where it was), or one changed (moved, resized, recolored, retyped: undo puts it back as it
    // was). Anything new done after an undo drops what could be redone.
    public sealed record State(Vector2[] Points, Color4 Color, float Size, string Text, bool Filled);
    static State Snap(Mark m) => new(m.Points.ToArray(), m.Color, m.Size, m.Text, m.Filled);
    static void Restore(Mark m, State s) { m.Points = s.Points.ToList(); m.Color = s.Color; m.Size = s.Size; m.Text = s.Text; m.Filled = s.Filled; }
    static bool Same(State a, State b) => a.Color == b.Color && a.Size == b.Size && a.Text == b.Text && a.Filled == b.Filled && a.Points.SequenceEqual(b.Points);

    /// <summary>Whether boxes and ellipses are drawn filled in (the toolbar's Fill, or F), as in ShareX.</summary>
    public bool FillShapes;

    /// <summary>Fills in a box or ellipse, or takes its fill away; one change to undo.</summary>
    public void SetFilled(Mark m, bool on) { if (m != null && Mark.Fillable(m.Kind)) Change(m, x => x.Filled = on); }
    readonly record struct Step(bool Added, Mark Mark, int Index, State Before = null, State After = null);
    readonly List<Step> done = new(), undone = new();

    /// <summary>The drawing picked to change (clicked on): it shows handles, and the color, size and arrow keys go to it.</summary>
    public Mark Selected;
    /// <summary>The drawing being moved or resized by a drag, null otherwise.</summary>
    public Mark Editing { get; private set; }
    int editHandle; Vector2 editFrom; State editBefore;
    /// <summary>The text mark being typed into was already there (double-clicked to change it): its old text, else null.</summary>
    State typingBefore;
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

    public const float PenWidth = 4, ShapeWidth = 4, TextSize = 26, BlurCell = 12, SoftRadius = 9;

    /// <summary>The size for new drawings, as a step: Small, Medium, Large, Huge (the toolbar's size button).</summary>
    public int SizeStep = 1;
    public static readonly (string name, float factor)[] Sizes = { ("Small", 0.6f), ("Medium", 1), ("Large", 1.6f), ("Huge", 2.5f) };
    float Base(Tool t) => t switch { Tool.Pen => PenWidth, Tool.Blur => BlurCell, Tool.Soften => SoftRadius, Tool.Text => TextSize, _ => ShapeWidth } * Scale;
    float NewSize(Tool t) => Base(t) * Sizes[Math.Clamp(SizeStep, 0, Sizes.Length - 1)].factor;
    /// <summary>The smallest and largest a drawing of this kind can be made.</summary>
    (float lo, float hi) Limits(Tool t) => (Base(t) * 0.35f, Base(t) * 5);

    /// <summary>The mark being drawn, null between drags.</summary>
    public Mark Drawing { get; private set; }
    /// <summary>The text mark being typed into, null when none.</summary>
    public Mark Typing
    {
        get => typing;
        private set
        {
            typing = value; Box = null;
            if (value == null) return;
            Box = new Island.TextBox { Multiline = true };
            Box.Set(value.Text);
            var box = Box; Box.Changed = () => value.Text = box.Text;
        }
    }
    Mark typing;
    /// <summary>The text being typed as a text box: its caret, what's selected, and all the keys of one. Null when none is.</summary>
    public Island.TextBox Box { get; private set; }
    /// <summary>The right edge of the screen, where a text goes on in a new line instead of off it; 0 for none.</summary>
    public float Edge;

    public bool Draws => Current != Tool.Region;

    public void Down(Vector2 p)
    {
        if (Typing != null) CommitText();
        if (Current == Tool.Region) return;
        Selected = null;
        if (Current == Tool.Text) { BeginText(p); return; }
        Drawing = new Mark
        {
            Kind = Current, Color = Color, Points = Current == Tool.Pen ? new() { p } : new() { p, p },
            Size = NewSize(Current), Filled = FillShapes && Mark.Fillable(Current),
        };
        Marks.Add(Drawing);
    }

    /// <summary>A new text at a point, typed into at once.</summary>
    public void BeginText(Vector2 p)
    {
        CommitText();
        Selected = null; typingBefore = null;
        float size = NewSize(Tool.Text);
        Typing = new Mark { Kind = Tool.Text, Color = Color, Size = size, Points = { p }, Wrap = Edge > 0 ? Math.Max(8 * size, Edge - p.X - 12 * Scale) : 4000 };
        Marks.Add(Typing);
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
        if (ch == '\r' && !shift) { CommitText(); return; }
        double now = Ui.Clock.Now;
        if (ch is '\r' or '\b') Box.Key(ch == '\r' ? 0x0D : 0x08, false, false, now); else Box.Char(ch, now);
    }

    /// <summary>Ends typing; an empty text mark is dropped. Text that was already there and was changed is one change to undo.</summary>
    public void CommitText()
    {
        if (Typing == null) return;
        var t = Typing; var before = typingBefore;
        Typing = null; typingBefore = null;
        int i = Marks.IndexOf(t);
        if (before != null)
        {
            // an existing text: emptied, it's removed (undo brings it back as it was); else the change is kept
            if (t.Text.Trim().Length == 0) { if (i >= 0) { Marks.RemoveAt(i); Restore(t, before); Did(new Step(false, t, i)); } if (Selected == t) Selected = null; }
            else if (!Same(before, Snap(t))) Did(new Step(false, t, i, before, Snap(t)));
            return;
        }
        if (t.Text.Trim().Length == 0) Marks.Remove(t);
        else if (i >= 0) Did(new Step(true, t, i));
    }

    /// <summary>
    /// Takes away the text being typed (a right-click on it). One that was on the picture before is removed as it was,
    /// so undo brings it back.
    /// </summary>
    public void DropText()
    {
        if (Typing is not { } t) return;
        var was = typingBefore;
        Typing = null; typingBefore = null;
        if (was != null) { Restore(t, was); Delete(t); } else Marks.Remove(t);
    }

    /// <summary>Types into a text already on the picture (it was double-clicked); Enter or a click elsewhere ends it.</summary>
    public void EditText(Mark m)
    {
        if (m == null || m.Kind != Tool.Text || !Marks.Contains(m)) return;
        CommitText();
        typingBefore = Snap(m);
        Typing = m;
        Selected = null;
    }

    // ---- changing a drawing that's there ----------------------------------------------------------------------

    /// <summary>
    /// The handles a drawing can be resized by, in order: a box, ellipse or blur by its corners and sides (top-left,
    /// top, top-right, right, bottom-right, bottom, bottom-left, left); an arrow by its two ends. A pen stroke and a
    /// text only move (a text's size comes from the size button or the wheel).
    /// </summary>
    public static Vector2[] Handles(Mark m)
    {
        if (m.Kind == Tool.Arrow) return new[] { m.A, m.B };
        if (m.Kind is Tool.Rect or Tool.Ellipse or Tool.Blur or Tool.Soften)
        {
            var s = m.Span;
            float x0 = s.X, y0 = s.Y, x1 = s.Right, y1 = s.Bottom, cx = (x0 + x1) / 2, cy = (y0 + y1) / 2;
            return new[] { new Vector2(x0, y0), new(cx, y0), new(x1, y0), new(x1, cy), new(x1, y1), new(cx, y1), new(x0, y1), new(x0, cy) };
        }
        return Array.Empty<Vector2>();
    }

    /// <summary>The handle of the selected drawing under a point (within <paramref name="reach"/> pixels), or -1.</summary>
    public int HandleAt(Vector2 p, float reach)
    {
        if (Selected == null) return -1;
        var h = Handles(Selected);
        for (int i = 0; i < h.Length; i++) if (Vector2.Distance(h[i], p) <= reach) return i;
        return -1;
    }

    /// <summary>Starts moving (<paramref name="handle"/> -1) or resizing a drawing by a drag from <paramref name="p"/>; it becomes the selected one.</summary>
    public void Grab(Mark m, int handle, Vector2 p)
    {
        if (m == null || !Marks.Contains(m)) return;
        CommitText();
        Selected = m; Editing = m; editHandle = handle; editFrom = p; editBefore = Snap(m);
    }

    /// <summary>The drag goes on: the drawing follows, from where it was when the drag began. Shift keeps a box square.</summary>
    public void Drag(Vector2 p, bool shift)
    {
        var m = Editing;
        if (m == null) return;
        var pts = editBefore.Points;
        if (editHandle < 0)
        {
            var d = p - editFrom;
            m.Points = pts.Select(q => q + d).ToList();
            return;
        }
        if (m.Kind == Tool.Arrow)
        {
            m.Points = pts.ToList();
            m.Points[editHandle == 0 ? 0 : m.Points.Count - 1] = p;
            return;
        }
        // a side moves one edge, a corner two; the box can turn inside out and comes back the right way round
        float x0 = Math.Min(pts[0].X, pts[^1].X), y0 = Math.Min(pts[0].Y, pts[^1].Y), x1 = Math.Max(pts[0].X, pts[^1].X), y1 = Math.Max(pts[0].Y, pts[^1].Y);
        switch (editHandle)
        {
            case 0: x0 = p.X; y0 = p.Y; break;
            case 1: y0 = p.Y; break;
            case 2: x1 = p.X; y0 = p.Y; break;
            case 3: x1 = p.X; break;
            case 4: x1 = p.X; y1 = p.Y; break;
            case 5: y1 = p.Y; break;
            case 6: x0 = p.X; y1 = p.Y; break;
            case 7: x0 = p.X; break;
        }
        if (shift && editHandle % 2 == 0)
        {
            float side = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
            if (editHandle is 0 or 6) x0 = x1 - side * Math.Sign(x1 - x0 == 0 ? 1 : x1 - x0); else x1 = x0 + side * Math.Sign(x1 - x0 == 0 ? 1 : x1 - x0);
            if (editHandle is 0 or 2) y0 = y1 - side * Math.Sign(y1 - y0 == 0 ? 1 : y1 - y0); else y1 = y0 + side * Math.Sign(y1 - y0 == 0 ? 1 : y1 - y0);
        }
        m.Points = new() { new(Math.Min(x0, x1), Math.Min(y0, y1)), new(Math.Max(x0, x1), Math.Max(y0, y1)) };
    }

    /// <summary>Ends the drag: a drawing that changed is one change to undo. The drawing, or null if none was dragged.</summary>
    public Mark EndEdit()
    {
        var m = Editing;
        if (m == null) return null;
        Editing = null;
        var now = Snap(m);
        if (!Same(editBefore, now)) Did(new Step(false, m, Marks.IndexOf(m), editBefore, now));
        return m;
    }

    /// <summary>One change to a drawing that's there, as one step to undo.</summary>
    void Change(Mark m, Action<Mark> how)
    {
        if (m == null || !Marks.Contains(m)) return;
        var before = Snap(m);
        how(m);
        var now = Snap(m);
        if (!Same(before, now)) Did(new Step(false, m, Marks.IndexOf(m), before, now));
    }

    public void Recolor(Mark m, Color4 c) => Change(m, x => x.Color = c);
    /// <summary>A drawing made bigger (steps &gt; 0) or smaller, a quarter each step, within reason.</summary>
    public void Grow(Mark m, int steps) => Change(m, x =>
    {
        var (lo, hi) = Limits(x.Kind);
        x.Size = Math.Clamp(x.Size * MathF.Pow(1.25f, steps), lo, hi);
    });
    /// <summary>A drawing set to one of the size steps.</summary>
    public void SetSize(Mark m, int step) => Change(m, x => x.Size = Base(x.Kind) * Sizes[Math.Clamp(step, 0, Sizes.Length - 1)].factor);
    public void Nudge(Mark m, Vector2 by) => Change(m, x => x.Points = x.Points.Select(q => q + by).ToList());

    /// <summary>Takes back the last thing done (Ctrl+Z); the mark it touched, or null if there was nothing.</summary>
    public Mark Undo()
    {
        if (Typing != null)
        {
            // text being typed goes as a whole, as a drawing would
            // (one that was there before, being changed, goes back to how it was: it vanished for good)
            var t = Typing; var was = typingBefore; Typing = null; typingBefore = null;
            if (was != null) Restore(t, was); else Marks.Remove(t);
            return t;
        }
        if (done.Count == 0) return null;
        var s = done[^1]; done.RemoveAt(done.Count - 1);
        Apply(s, back: true);
        undone.Add(s);
        if (Selected != null && !Marks.Contains(Selected)) Selected = null;
        return s.Mark;
    }

    /// <summary>Does again what Undo took back (Ctrl+Y or Ctrl+Shift+Z); the mark it touched, or null.</summary>
    public Mark Redo()
    {
        if (!CanRedo) return null;
        var s = undone[^1]; undone.RemoveAt(undone.Count - 1);
        Apply(s, back: false);
        done.Add(s);
        if (Selected != null && !Marks.Contains(Selected)) Selected = null;
        return s.Mark;
    }

    void Apply(Step s, bool back)
    {
        if (s.Before != null) { Restore(s.Mark, back ? s.Before : s.After); return; }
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
        if (Selected == m) Selected = null;
        return true;
    }

    /// <summary>
    /// The topmost mark under a point, or null. A pen stroke or an arrow counts only near its line (its box would
    /// catch clicks well away from it); a box, ellipse, blur or text anywhere in its box, as in ShareX.
    /// </summary>
    public Mark At(Vector2 p)
    {
        for (int i = Marks.Count - 1; i >= 0; i--)
        {
            var m = Marks[i];
            var b = m.Bounds;
            if (p.X < b.X - 4 || p.X > b.Right + 4 || p.Y < b.Y - 4 || p.Y > b.Bottom + 4) continue;
            if (m.Kind is Tool.Rect or Tool.Ellipse && !m.Filled)
            {
                // by its outline: an arrow or a second box started inside one draws, instead of picking it up
                float reach = Math.Max(6 * Scale, m.Size);
                var s = m.Span;
                float dist;
                if (m.Kind == Tool.Rect)
                {
                    bool inside = p.X > s.X + reach && p.X < s.Right - reach && p.Y > s.Y + reach && p.Y < s.Bottom - reach;
                    dist = inside ? float.MaxValue : 0;
                }
                else
                {
                    float rx = Math.Max(1, s.Width / 2), ry = Math.Max(1, s.Height / 2);
                    float nx = (p.X - (s.X + rx)) / rx, ny = (p.Y - (s.Y + ry)) / ry;
                    dist = MathF.Abs(MathF.Sqrt(nx * nx + ny * ny) - 1) * Math.Min(rx, ry);
                }
                if (dist > reach) continue;
            }
            if (m.Kind is Tool.Pen or Tool.Arrow)
            {
                float reach = Math.Max(6 * Scale, m.Size * (m.Kind == Tool.Arrow ? 2.5f : 1));
                bool near = m.Points.Count == 1 ? Vector2.Distance(p, m.A) <= reach : false;
                for (int j = 1; j < m.Points.Count && !near; j++) near = SegmentDistance(p, m.Points[j - 1], m.Points[j]) <= reach;
                if (!near) continue;
            }
            return m;
        }
        return null;
    }

    static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float len2 = ab.LengthSquared();
        float t = len2 < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(p - a, ab) / len2, 0, 1);
        return Vector2.Distance(p, a + ab * t);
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

    /// <summary>
    /// A soft, out-of-focus blur of <paramref name="r"/> (desktop pixels), as three box blurs one after another (close
    /// to a Gaussian), each pixel reaching <paramref name="radius"/> pixels around it. Only pixels inside the patch are
    /// read, so nothing from outside bleeds in, and the overlay and the saved picture match.
    /// </summary>
    public static void Soften(byte[] bgra, int w, int h, int ox, int oy, RECT r, int radius)
    {
        int x0 = Math.Max(r.Left, ox) - ox, y0 = Math.Max(r.Top, oy) - oy, x1 = Math.Min(r.Right, ox + w) - ox, y1 = Math.Min(r.Bottom, oy + h) - oy;
        int pw = x1 - x0, ph = y1 - y0;
        radius = Math.Max(1, radius);
        if (pw < 2 || ph < 2) return;
        var a = new float[pw * ph * 3];
        for (int y = 0; y < ph; y++)
            for (int x = 0, i = ((y + y0) * w + x0) * 4, j = y * pw * 3; x < pw; x++, i += 4, j += 3) { a[j] = bgra[i]; a[j + 1] = bgra[i + 1]; a[j + 2] = bgra[i + 2]; }
        var tmp = new float[a.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            BoxPass(a, tmp, pw, ph, radius, horizontal: true);
            BoxPass(tmp, a, pw, ph, radius, horizontal: false);
        }
        for (int y = 0; y < ph; y++)
            for (int x = 0, i = ((y + y0) * w + x0) * 4, j = y * pw * 3; x < pw; x++, i += 4, j += 3)
            { bgra[i] = (byte)Math.Clamp(a[j] + 0.5f, 0, 255); bgra[i + 1] = (byte)Math.Clamp(a[j + 1] + 0.5f, 0, 255); bgra[i + 2] = (byte)Math.Clamp(a[j + 2] + 0.5f, 0, 255); bgra[i + 3] = 255; }
    }

    /// <summary>One box blur along rows or columns, with a running sum, edges held at the patch's own last pixel.</summary>
    static void BoxPass(float[] src, float[] dst, int w, int h, int rad, bool horizontal)
    {
        int n = horizontal ? w : h, lines = horizontal ? h : w;
        float inv = 1f / (2 * rad + 1);
        // a patch the size of a 4K screen took seconds on one core, with the screen frozen under it
        if ((long)w * h > 100_000) Parallel.For(0, lines, Line); else for (int line = 0; line < lines; line++) Line(line);
        void Line(int line)
        {
            int At(int t) => horizontal ? (line * w + Math.Clamp(t, 0, n - 1)) * 3 : (Math.Clamp(t, 0, n - 1) * w + line) * 3;
            for (int c = 0; c < 3; c++)
            {
                float sum = 0;
                for (int t = -rad; t <= rad; t++) sum += src[At(t) + c];
                for (int t = 0; t < n; t++)
                {
                    dst[At(t) + c] = sum * inv;
                    sum += src[At(t + rad + 1) + c] - src[At(t - rad) + c];
                }
            }
        }
    }

    /// <summary>A blur mark's patch in whole pixels.</summary>
    public static RECT PatchOf(Mark m)
    {
        var s = m.Span;
        return new RECT((int)MathF.Floor(s.X), (int)MathF.Floor(s.Y), (int)MathF.Ceiling(s.Right), (int)MathF.Ceiling(s.Bottom));
    }
}
