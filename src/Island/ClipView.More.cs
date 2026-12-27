using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Box = Isola.Render.Box;

namespace Isola.Island;

/// <summary>
/// The clipboard panel's two extras: several clips pasted as one (marked with Shift and the arrows, Ctrl+Space or
/// Ctrl+click, in the order they're numbered), and "Paste as" (Ctrl+E): the same text, link, color or picture in another
/// form.
/// </summary>
public sealed partial class ClipView
{
    /// <summary>Words that aren't a clip as it is (several together, or one in another form): paste them, or only copy them.</summary>
    public Action<string, ClipUse> ChosenText = (_, _) => { };
    /// <summary>Reads the words in a picture, and says them ("" when there are none, null when it can't be read).</summary>
    public Action<ClipItem, Action<string>> ReadPicture = (_, done) => done(null);

    // ---- several at once ---------------------------------------------------------------------------------------

    readonly List<(ClipItem item, PinnedClip pin)> marks = new();
    internal string MarksForTest => string.Join(",", marks.Select(m => m.item.Id));
    int MarkOf(ClipItem i) => marks.FindIndex(m => m.item.Id == i.Id);
    static bool CanMark(ClipItem i) => i.Kind == "text";

    void Unmark(ClipItem i) { int at = MarkOf(i); if (at >= 0) marks.RemoveAt(at); }
    bool Mark(ClipRow r)
    {
        if (r?.Item == null || MarkOf(r.Item) >= 0) return false;
        if (!CanMark(r.Item)) { Say("Only text can be pasted together"); return false; }
        marks.Add((r.Item, r.Pin)); return true;
    }
    void ToggleMark(ClipRow r) { if (r?.Item == null) return; if (MarkOf(r.Item) >= 0) Unmark(r.Item); else Mark(r); Redraw(); }

    /// <summary>Shift and an arrow: this one and the next, and back over them takes the last one off again.</summary>
    void Extend(int by)
    {
        var from = Row(sel); int to = sel + by;
        if (from?.Item == null) return;
        if (to < 0 || to >= Items().Count) { Mark(from); return; }
        var next = Row(to);
        if (MarkOf(next.Item) >= 0) { if (MarkOf(from.Item) == marks.Count - 1) Unmark(from.Item); }
        else { if (CanMark(from.Item)) Mark(from); if (CanMark(next.Item)) Mark(next); }
        Select(to);
    }

    /// <summary>What Enter, "Paste as" and copying act on: the marked ones together, or the one you're on.</summary>
    string Words => marks.Count > 0 && !look ? ClipForms.Together(marks.Select(m => m.item.Text)) : Row(sel)?.Item is { Kind: "text" } i ? i.Text : null;

    void UseHere(ClipUse how) { if (marks.Count > 0 && !look) ChosenText(Words, how); else Use(Row(sel), how); }

    void DeleteMarked()
    {
        var l = marks.ToList(); marks.Clear();
        var ids = l.Select(m => "row:" + m.item.Id).ToHashSet();
        Ux.Dust.Blow(ids.Contains);
        gone.Add(l); moved = false;
        Say($"{l.Count} deleted", 4); undo = true;
        List();
        top = Math.Clamp(top, 0, Math.Max(0, Total - listH));
    }

    // ---- paste as ----------------------------------------------------------------------------------------------

    bool other, reading, formsCovered; int form, asked; string formOf = ""; List<ClipForm> forms = new();
    internal bool OtherForTest => other;
    internal string FormsForTest => string.Join(",", forms.Select(f => f.Name));
    internal int FormForTest => form;

    void PasteAs()
    {
        var it = Row(sel)?.Item; int ask = ++asked;
        formsCovered = Covers() && Words is { } w && Sensitive.Is(w);
        formOf = marks.Count > 1 && !look ? $"{marks.Count} items together" : it == null ? "" : ClipRows.KindOf(it) switch { ClipRows.Image => "Image", ClipRows.Link => "Link", _ => ClipRows.IsColor(it, out _) ? "Color" : "Text" };
        if (Words is { } s) { forms = ClipForms.Of(s); reading = false; }
        else if (it?.Kind == "image")
        {
            forms = new(); reading = true; form = 0; other = true; look = false;
            ReadPicture(it, t =>
            {
                if (ask != asked || !other) return;
                reading = false; Redraw();
                if (string.IsNullOrWhiteSpace(t)) { other = false; Say(t == null ? "Couldn't read this image" : "No text in this image", 3); return; }
                formsCovered = Covers() && Sensitive.Is(t);
                forms = ClipForms.Of(t); forms.Insert(0, new("Text in the image", t));
                if (forms.Count > ClipForms.Most) forms.RemoveRange(ClipForms.Most, forms.Count - ClipForms.Most);
            });
            return;
        }
        else forms = new();
        if (forms.Count == 0) { if (it != null) Say(it.Kind == "text" ? "No other way to paste this" : "Only text, links and images", 2.5); return; }
        form = 0; other = true; look = false;
    }

    void UseForm(int n, ClipUse how) { if (n >= 0 && n < forms.Count) ChosenText(forms[n].Text, how); }

    /// <summary>A key while the other forms are listed; false when it's for the search, which goes back to the list.</summary>
    bool FormKey(PanelKey k)
    {
        int n = k.Vk is >= '1' and <= '9' && !k.Shift ? k.Vk - '1' : k.Vk is >= 0x61 and <= 0x69 ? k.Vk - 0x61 : -1;
        if (n >= 0) { UseForm(n, ClipUse.Paste); return true; }
        switch (k.Vk)
        {
            case 0x26: if (forms.Count > 0) form = (form + forms.Count - 1) % forms.Count; return true;
            case 0x28: if (forms.Count > 0) form = (form + 1) % forms.Count; return true;
            case 0x24: case 0x21: form = 0; return true;
            case 0x23: case 0x22: form = Math.Max(0, forms.Count - 1); return true;
            case 0x0D: UseForm(form, k.Ctrl ? ClipUse.Copy : ClipUse.Paste); return true;
            case 'C' when k.Ctrl: case 0x2D when k.Ctrl: UseForm(form, ClipUse.Copy); return true;
            case 'V' when k.Ctrl: case 0x2D when k.Shift: UseForm(form, ClipUse.Paste); return true;
            case 0x1B: case 0x25: case 0x08: case 'E' when k.Ctrl: other = false; return true;
            case 0x70: help = true; return true;
        }
        if (k.Text == null) return true;
        other = false; return false;
    }

    void OtherPage(Canvas c, Box b)
    {
        Ux.IconButton("back", b.X + 24, b.Y + 25, 28, Glyph.Back, () => { other = false; Redraw(); }, null, 12);
        c.Text(CopyOnly ? "Copy as" : "Paste as", new Box(b.X + 46, b.Y + 8, b.W - 60, 18), 13, Col.White, FontWeight.SemiBold);
        c.Text(formOf, new Box(b.X + 46, b.Y + 25, b.W - 60, 16), 11, Col.White.A(0.5f), FontWeight.Medium);
        float y = b.Y + 52; const float h = 44;
        if (reading) { for (int k = 0; k < 3; k++) Paint.SkeletonRow(c, new Box(b.X + Pad, y + k * (h + 4), b.W - 2 * Pad, h), clock.Now, 1 - 0.2f * k, k); return; }
        for (int n = 0; n < forms.Count; n++, y += h + 4)
        {
            int at = n; var f = forms[n]; string id = "form:" + n; bool on = n == form;
            var r = new Box(b.X + Pad + 1, y, b.W - 2 * Pad - 2, h);
            Ux.Add(id, r, () => UseForm(at, CopyClick() ? ClipUse.Copy : ClipUse.Paste), Radius - Pad);
            Surface(c, r, on, Ux.HoverT(id));
            c.Text(f.Name, new Box(r.X + 14, r.Y + 5, r.W - 60, 17), 12.5f, Col.White.A(on ? 1 : 0.9f), FontWeight.SemiBold);
            void Words() => c.Text(Line(f), new Box(r.X + 14, r.Y + 22, r.W - 60, 16), 12, Col.White.A(on ? 0.7f : 0.5f));
            // (on the form's own name, so what it does to the text is still told)
            if (formsCovered) Ux.Covered("coverform:" + n, Ux.Over(id), new Box(r.X + 8, r.Y + 22, r.W - 50, r.H - 24), Words); else Words();
            Cap(c, (n + 1).ToString(), r.Right - 12, r.CY, 1, right: true);
        }
    }

    /// <summary>What it would paste, on one line, with where its lines end shown.</summary>
    static string Line(ClipForm f) => string.Join(" \u23ce ", (f.Text.Length > 300 ? f.Text[..300] : f.Text).Replace("\r\n", "\n").Split('\n').Select(x => x.Replace("\t", "  ")));

    // ---- a card's mark -----------------------------------------------------------------------------------------

    /// <summary>With something marked every card has a circle at its start: numbered in the order they'll be pasted, or empty.</summary>
    void MarkRing(Canvas c, ClipRow r, string id, Box b, float t)
    {
        if (!CanMark(r.Item)) return;
        int n = MarkOf(r.Item); float on = Ux.Anim("mark:" + r.Item.Id, n >= 0 ? 1 : 0, SpringSpec.Snappy);
        var d = Box.Centered(b.X + 8 + 13 * t, b.CY, 20, 20);
        c.Stroke(d.Inset(0.75f), Col.White.A(0.35f * t * (1 - on)), 9.25f, 1.5f);
        if (n < 0) return;
        float k = 0.9f + 0.1f * on; var f = Box.Centered(d.CX, d.CY, 20 * k, 20 * k);
        c.Fill(f, Col.White.A(on * t), 10 * k);
        c.Text((n + 1).ToString(), f, 11.5f, Col.Hex(0x1c1c20, on * t), FontWeight.Bold, HAlign.Center);
    }
}
