using System.Numerics;
using Isola.App;
using Isola.Native;
using Isola.Render;
using Isola.Shell;
using Tool = Isola.App.Annotations.Tool;
using Monitor = Isola.Shell.Monitor;

namespace Isola.Tests;

/// <summary>Screen capture's drawing tools, the picture they end up in, and the overlay on one screen at its own scale.</summary>
public static partial class Scenarios
{
    static Annotations Drawn(Tool t, float scale = 1) => new() { Current = t, Scale = scale };

    static void Stroke(Annotations a, params (float x, float y)[] pts)
    {
        a.Down(new Vector2(pts[0].x, pts[0].y));
        foreach (var (x, y) in pts.Skip(1)) a.Move(new Vector2(x, y), false);
        a.Up();
    }

    [Scenario("capture tools: a click with a drawing tool leaves nothing (so a double-click to capture doesn't scribble); a drag leaves its mark")]
    public static void ClickLeavesNoMark()
    {
        foreach (var t in new[] { Tool.Pen, Tool.Arrow, Tool.Rect, Tool.Ellipse, Tool.Blur })
        {
            var a = Drawn(t);
            Stroke(a, (100, 100), (101, 101));
            Eq(0, a.Marks.Count, t + ": a click leaves nothing");
            Stroke(a, (100, 100), (160, 130), (200, 180));
            Eq(1, a.Marks.Count, t + ": a drag leaves one mark");
            Eq(t, a.Marks[0].Kind, t + ": of its kind");
        }
        var r = Drawn(Tool.Region);
        Stroke(r, (100, 100), (300, 300));
        Eq(0, r.Marks.Count, "the area tool draws nothing");
    }

    [Scenario("capture tools: the pen keeps its path, the others keep where the drag began and ended; Shift squares a box and snaps an arrow to 45 degrees")]
    public static void ToolShapes()
    {
        var pen = Drawn(Tool.Pen);
        Stroke(pen, (10, 10), (20, 15), (20, 15.4f), (30, 30), (40, 25));
        Eq(4, pen.Marks[0].Points.Count, "the pen's points, a sub-pixel twitch left out");

        var box = Drawn(Tool.Rect);
        box.Down(new Vector2(100, 100)); box.Move(new Vector2(160, 300), true); box.Up();
        var s = box.Marks[0].Span;
        Eq((200f, 200f), (s.Width, s.Height), "Shift: a square, the longer side's size");

        var arrow = Drawn(Tool.Arrow);
        arrow.Down(new Vector2(0, 0)); arrow.Move(new Vector2(100, 10), true); arrow.Up();
        var b = arrow.Marks[0].B;
        True(Math.Abs(b.Y) < 0.01f && Math.Abs(b.X - 100.5f) < 0.1f, $"Shift: the arrow snaps level ({b.X:0.##}, {b.Y:0.##})");

        var e = Drawn(Tool.Ellipse);
        Stroke(e, (300, 200), (200, 100));
        Eq((200f, 100f, 100f, 100f), (e.Marks[0].Span.X, e.Marks[0].Span.Y, e.Marks[0].Span.Width, e.Marks[0].Span.Height), "dragged up and left: the same ellipse");
    }

    [Scenario("capture tools: strokes and text grow with the screen's scale, so they look the same at 100% and 200%")]
    public static void ToolsFollowScale()
    {
        var a = Drawn(Tool.Pen, 2);
        Stroke(a, (0, 0), (50, 50), (90, 60));
        Eq(Annotations.PenWidth * 2, a.Marks[0].Size, "the pen at 200%");
        var t = Drawn(Tool.Text, 1.5f);
        t.Down(new Vector2(10, 10)); t.Char('x', false); t.CommitText();
        Eq(Annotations.TextSize * 1.5f, t.Marks[0].Size, "text at 150%");
    }

    [Scenario("capture tools: text is typed where you click; Backspace, Shift+Enter for a new line, Enter to finish; an empty one is dropped")]
    public static void TextTyping()
    {
        var a = Drawn(Tool.Text);
        a.Down(new Vector2(50, 60));
        foreach (var ch in "Hellp") a.Char(ch, false);
        a.Char('\b', false); a.Char('o', false);
        a.Char('\r', true);
        foreach (var ch in "two") a.Char(ch, false);
        True(a.Typing != null, "still typing");
        a.Char('\r', false);
        True(a.Typing == null, "Enter finished it");
        Eq("Hello\ntwo", a.Marks[0].Text, "the text, on two lines");
        Eq(new Vector2(50, 60), a.Marks[0].A, "where it was clicked");
        a.Char('z', false);
        Eq("Hello\ntwo", a.Marks[0].Text, "typing after it's finished goes nowhere");

        a.Down(new Vector2(200, 200));
        a.Down(new Vector2(300, 300));   // clicked elsewhere without typing: the first is dropped
        a.CommitText();
        Eq(1, a.Marks.Count, "empty texts are dropped");
        a.Down(new Vector2(10, 10)); a.Char('a', false);
        a.Current = Tool.Pen;
        Stroke(a, (0, 0), (40, 40), (80, 10));
        Eq(3, a.Marks.Count, "starting another mark finishes the text being typed");
        True(a.Typing == null, "no longer typing");
    }

    [Scenario("capture tools: undo and redo go back and forth through what was drawn and removed; a right-click finds the topmost mark under the pointer")]
    public static void UndoAndHit()
    {
        var a = Drawn(Tool.Rect);
        Stroke(a, (100, 100), (300, 300));
        a.Current = Tool.Ellipse;
        Stroke(a, (150, 150), (250, 250));
        // hollow shapes are picked by their outline (so drawing inside a box doesn't grab the box)
        Eq(Tool.Ellipse, a.At(new Vector2(250, 200))?.Kind, "on the ellipse's line, inside the box: the ellipse, on top");
        Eq(Tool.Rect, a.At(new Vector2(102, 290))?.Kind, "on the box's line: the box");
        True(a.At(new Vector2(200, 200)) == null, "inside both, on neither line: nothing");
        True(a.At(new Vector2(600, 600)) == null, "nothing there");
        Eq(Tool.Ellipse, a.Undo()?.Kind, "undo takes the ellipse");
        Eq(Tool.Rect, a.Marks.Single().Kind, "the ellipse went");
        True(a.Delete(a.At(new Vector2(102, 110))), "right-click removes the box");
        Eq(0, a.Marks.Count, "removed with a right-click");
        // undo goes back through what was done: the box comes back, then the box's own drawing goes
        Eq(Tool.Rect, a.Undo()?.Kind, "undo brings back the removed box");
        Eq(1, a.Marks.Count, "it's back");
        Eq(Tool.Rect, a.Undo()?.Kind, "then undoes drawing it");
        True(a.Undo() == null, "nothing left to undo");
        // redo replays them in order (the ellipse's undo was followed by the box's removal, so it isn't among them)
        Eq(Tool.Rect, a.Redo()?.Kind, "redo: the box drawn");
        Eq(1, a.Marks.Count, "the box is back");
        Eq(Tool.Rect, a.Redo()?.Kind, "redo: the box removed");
        Eq(0, a.Marks.Count, "removed again");
        True(a.Redo() == null, "nothing more to redo");
        // two drawings undone, both redone, in their order
        a.Current = Tool.Rect; Stroke(a, (100, 100), (300, 300));
        a.Current = Tool.Ellipse; Stroke(a, (150, 150), (250, 250));
        a.Undo(); a.Undo();
        Eq(0, a.Marks.Count, "both undone");
        a.Redo(); a.Redo();
        Eq(2, a.Marks.Count, "both redone");
        Eq(Tool.Ellipse, a.Marks[1].Kind, "the ellipse on top, where it was");
        // something new after an undo drops what could be redone
        a.Undo();
        True(a.CanRedo, "the ellipse can be redone");
        a.Current = Tool.Arrow; Stroke(a, (10, 10), (90, 90));
        False(a.CanRedo, "drawing something new ends the redo");
        // text being typed: undo drops it whole
        a.Current = Tool.Text; a.Down(new Vector2(400, 400)); a.Char('h', false); a.Char('i', false);
        int n = a.Marks.Count;
        Eq(Tool.Text, a.Undo()?.Kind, "undo while typing drops the text");
        Eq(n - 1, a.Marks.Count, "gone");
    }

    [Scenario("capture tools: a blur averages each cell, counted from its own corner, and leaves every pixel outside it alone")]
    public static void PixelateCells()
    {
        int w = 40, h = 20;
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { int i = (y * w + x) * 4; px[i] = (byte)(x * 6); px[i + 1] = (byte)(y * 10); px[i + 2] = 50; px[i + 3] = 255; }
        var before = (byte[])px.Clone();
        // the picture starts at (-20, 100) on the desktop: a screen left of the main one
        Annotations.Pixelate(px, w, h, -20, 100, new RECT(-15, 102, -5, 112), 5);
        int At(int dx, int dy) => ((dy - 100) * w + (dx + 20)) * 4;
        Eq(px[At(-15, 102)], px[At(-11, 106)], "one cell: one color");
        Eq((byte)((before[At(-15, 102)] + before[At(-11, 102)]) / 2), px[At(-15, 102)], "the cell's average (blue rises evenly across it)");
        True(px[At(-10, 102)] != px[At(-11, 102)], "the next cell is its own");
        Eq(before[At(-16, 102)], px[At(-16, 102)], "left of the blur: untouched");
        Eq(before[At(-5, 112)], px[At(-5, 112)], "past its corner: untouched");
        Annotations.Pixelate(px, w, h, -20, 100, new RECT(10, 115, 40, 130), 6);   // hangs off the picture's corner
        True(true, "a blur partly off the picture doesn't throw");
    }

    static Shot Flat(int x, int y, int w, int h, byte b, byte g, byte r)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = 255; }
        return new Shot(x, y, w, h, px);
    }

    [Scenario("capture: the picture taken has the marks painted in at full resolution, cut to the area, and blurs in it")]
    public static void ComposeMarks()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true);
        var src = Flat(-300, 0, 300, 200, 40, 40, 40);
        var a = Drawn(Tool.Rect);
        Stroke(a, (-250, 50), (-200, 120), (-150, 150));   // a box from (-250,50) to (-150,150), 4 px red
        a.Current = Tool.Pen;
        Stroke(a, (-50, 10), (-20, 20), (200, 30));        // runs off the area and the picture: cut, not a crash
        var area = new RECT(-280, 20, -100, 180);
        var shot = CaptureOverlay.Compose(src, area, a);
        Eq("-280,20,180,160", $"{shot.X},{shot.Y},{shot.W},{shot.H}", "exactly the area");
        var edge = shot.At(-250, 100);
        True(edge.r > 200 && edge.g < 90, $"the box's left edge is red: {edge}");
        Eq(((byte)40, (byte)40, (byte)40), shot.At(-200, 100), "inside the box: the picture as it was");
        Eq(((byte)40, (byte)40, (byte)40), shot.At(-270, 30), "away from every mark: as it was");

        var plain = CaptureOverlay.Compose(src, area, Drawn(Tool.Pen));
        Eq(((byte)40, (byte)40, (byte)40), plain.At(-250, 100), "no marks: the crop as it is");
        True(CaptureOverlay.Compose(src, new RECT(500, 500, 600, 600), a) == null, "an area off the picture: nothing");
    }

    [Scenario("capture: on a 200% screen left of the main one, the overlay draws the frozen screen, dims around the area, and the blur shows as it'll be taken")]
    public static void OverlayOnScaledScreen()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true);
        var mon = new Monitor(0, "TEST", new RECT(-1600, 0, 0, 900), 192);
        var desk = Flat(-1600, 0, 1600, 900, 200, 200, 200);
        for (int y = 400; y < 500; y++) for (int x = 600; x < 700; x++) { int i = (y * 1600 + x) * 4; desk.Bgra[i] = (byte)(x % 2 * 255); desk.Bgra[i + 1] = 0; desk.Bgra[i + 2] = 0; }
        var o = CaptureOverlay.ForTest(CaptureOverlay.Kind.Screenshot, mon, desk, new());
        o.Editor.Down(new POINT(-1200, 300)); o.Editor.MoveTo(new POINT(-500, 700)); o.Editor.Up(new POINT(-500, 700));
        o.Marks.Current = Tool.Blur;
        o.Marks.Down(new Vector2(-1000, 400)); o.Marks.Move(new Vector2(-900, 500), false); o.Marks.Up();
        o.Blurred();
        Eq(2f, o.Marks.Scale, "drawing at the screen's 200%");
        var blurred = o.View.At(-990, 410);
        True(blurred.b > 60 && blurred.b < 200, $"the striped patch is averaged in what's shown and taken ({blurred})");
        Eq(desk.At(-1100, 410), o.View.At(-1100, 410), "beside the blur: untouched");

        using var off = new Offscreen(1600, 900);
        off.Ctx.BeginDraw(); o.Render(off.Ctx); off.Ctx.EndDraw();
        var inside = off.Pixel(1600 - 800, 600);   // (-800, 600): inside the area
        var outside = off.Pixel(1600 - 100, 850);  // (-100, 850): outside it
        Eq((200, 200, 200), inside, "inside the area: the frozen screen as it is");
        True(outside.r < 150, $"outside it: dimmed ({outside})");
        var bar = off.Pixel(800, 40);
        True(bar.r < 60, $"the toolbar along the top, centered, sized for 200% ({bar})");

        o.Editor.DoubleClick(new POINT(-800, 500));
        Eq(RegionEditor.Outcome.Capture, o.Editor.Result, "a double-click inside the area takes it");
        var taken = o.Taken();
        Eq("-1200,300,701,401", $"{taken.X},{taken.Y},{taken.W},{taken.H}", "taken: the area, in the screen's own pixels");
    }

    [Scenario("capture: reading text has no drawing tools, and takes the area as it is")]
    public static void TextCaptureHasNoTools()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true);
        var mon = new Monitor(0, "TEST", new RECT(0, 0, 800, 600), 96);
        var o = CaptureOverlay.ForTest(CaptureOverlay.Kind.Text, mon, Flat(0, 0, 800, 600, 220, 220, 220), new());
        o.Editor.Down(new POINT(100, 100)); o.Editor.MoveTo(new POINT(300, 200)); o.Editor.Up(new POINT(300, 200));
        using var off = new Offscreen(800, 600);
        off.Ctx.BeginDraw(); o.Render(off.Ctx); off.Ctx.EndDraw();
        True(off.Pixel(400, 4).r > 100, "no toolbar along the top edge, only the dimmed screen");
        o.Editor.DoubleClick(new POINT(150, 150));
        Eq("100,100,201,101", $"{o.Taken().X},{o.Taken().Y},{o.Taken().W},{o.Taken().H}", "the area");
    }
}
