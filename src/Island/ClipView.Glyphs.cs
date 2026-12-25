using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>The panel's emoji, kaomoji and symbols: a grid in sections, the ones used last first, searched by typing.</summary>
public sealed partial class ClipView
{
    public RecentGlyphs Recent;
    /// <summary>The emoji's pictures, drawn on other threads (null: drawn here, for a test that looks at them).</summary>
    public EmojiTiles Tiles;
    void DrawEmoji(Canvas c, string text, float cx, float cy, float size, float alpha = 1)
    {
        if (Tiles == null) c.Emoji(text, cx, cy, size, alpha); else Tiles.Draw(c, text, cx, cy, size, alpha);
    }
    /// <summary>Every emoji as it would be typed now.</summary>
    public IEnumerable<string> EveryEmoji() { int t = Tone(); return Glyphs.Groups.Where(g => g.List == Glyphs.Emoji).SelectMany(g => g.Items).Select(i => i.With(t)).ToList(); }
    /// <summary>The skin tone hands and people have: 0 for none (yellow), 1 light to 5 dark.</summary>
    public Func<int> Tone = () => 0;
    public Action<int> SetTone = _ => { };
    /// <summary>One chosen: type it (staying open for more), or only copy it.</summary>
    public Action<string, ClipUse, bool> Insert = (_, _, _) => { };

    sealed record Cell(GlyphItem Item, Box At, int Section);
    sealed record Section(string Id, string Name, string Icon, float Y, int First);
    sealed record Grid(string Key, List<Cell> Cells, List<Section> Sections, float Height);

    Grid layout;
    readonly List<(string list, string text)> used = new();   // moved to the front once the panel closes: moving them under the pointer would put another in their place
    readonly Canvas ruler = new();
    int lookedAt = -1;   // the section a chip or Tab went to, until the list is moved
    const float GridW = Width - 2 * Pad - 9, SectionH = 28;

    internal GlyphItem SelectedGlyph => tab == Clip ? null : layout?.Cells.ElementAtOrDefault(sel)?.Item;
    internal List<(string text, Box at)> LaidOutForTest => layout.Cells.Select(c => (c.Item.Text, c.At)).ToList();
    internal int CellsForTest => layout?.Cells.Count ?? 0;
    internal string SectionForTest => layout?.Sections.ElementAtOrDefault(CurrentSection)?.Id;

    /// <summary>Lays the grid out again when what's in it changed.</summary>
    void Arrange()
    {
        string q = box.Text.Trim(), key = tab + "|" + q;
        if (layout?.Key != key)
        {
            var cells = new List<Cell>(); var sections = new List<Section>(); float y = 1;
            void Add(string id, string name, string icon, IEnumerable<GlyphItem> items)
            {
                var l = items.ToList(); if (l.Count == 0) return;
                sections.Add(new(id, name, icon, y, cells.Count));
                if (name != null) y += SectionH;
                y = tab == Glyphs.Kaomoji ? Flow(cells, l, sections.Count - 1, y) : Squares(cells, l, sections.Count - 1, y);
                y += 8;
            }
            if (q.Length > 0) Add("found", null, null, Glyphs.Find(tab, q));
            else
            {
                var last = (Recent?.Of(tab) ?? new()).Select(Glyphs.Of).Where(i => i != null).Take(tab == Glyphs.Kaomoji ? 6 : 18);
                Add("recent", "Recent", null, last);
                foreach (var g in Glyphs.Groups) if (g.List == tab) Add(g.Id, g.Name, g.Icon, g.Items);
            }
            layout = new(key, cells, sections, y);
        }
        sel = Math.Clamp(sel, 0, Math.Max(0, layout.Cells.Count - 1));
    }

    static float Squares(List<Cell> cells, List<GlyphItem> items, int section, float y)
    {
        const int across = 9; float w = GridW / across, h = 40;
        for (int i = 0; i < items.Count; i++) cells.Add(new(items[i], new Box(1 + i % across * w, y + i / across * h, w, h), section));
        return y + (items.Count + across - 1) / across * h;
    }

    /// <summary>Three to a row, a long one as wide as it needs; the last in a row reaches its end.</summary>
    float Flow(List<Cell> cells, List<GlyphItem> items, int section, float y)
    {
        const int across = 3; float unit = (GridW - (across - 1) * Gap) / across, h = 38; int col = 0;
        foreach (var i in items)
        {
            float w = ruler.Measure(i.Text, 13).w + 22;
            int span = Math.Clamp((int)MathF.Ceiling((w + Gap) / (unit + Gap)), 1, across);
            if (col + span > across)
            {
                var p = cells[^1]; cells[^1] = p with { At = new Box(p.At.X, p.At.Y, 1 + GridW - p.At.X, p.At.H) };
                col = 0; y += h + Gap;
            }
            cells.Add(new(i, new Box(1 + col * (unit + Gap), y, span * unit + (span - 1) * Gap, h), section));
            col += span;
        }
        return y + h;
    }

    int CurrentSection
    {
        get
        {
            if (layout == null) return 0;
            if (lookedAt >= 0 && lookedAt < layout.Sections.Count) return lookedAt;
            int at = 0;
            for (int i = 0; i < layout.Sections.Count; i++) if (layout.Sections[i].Y <= top + SectionH) at = i;
            return at;
        }
    }

    void Pick(int i, bool reveal = true)
    {
        if (layout.Cells.Count == 0) return;
        sel = Math.Clamp(i, 0, layout.Cells.Count - 1);
        if (reveal)
        {
            lookedAt = -1;
            var c = layout.Cells[sel]; var s = layout.Sections[c.Section];
            // the first row of a section brings its heading along
            float lo = c.At.Y <= s.Y + SectionH + 2 ? s.Y - 1 : c.At.Y - 14, hi = c.At.Bottom + 14 - listH;
            if (top > lo) top = lo; else if (top < hi) top = hi;
            top = Math.Clamp(top, 0, Math.Max(0, layout.Height - listH));
        }
        Redraw();
    }

    /// <summary>A row up or down: the one nearest straight above or below.</summary>
    void Vertical(int by)
    {
        if (layout.Cells.Count == 0) return;
        var from = layout.Cells[sel].At; float y = from.Y;
        while (by != 0)
        {
            var rest = layout.Cells.Where(c => by > 0 ? c.At.Y > y + 1 : c.At.Y < y - 1).ToList();
            if (rest.Count == 0) break;
            y = by > 0 ? rest.Min(c => c.At.Y) : rest.Max(c => c.At.Y);
            by -= Math.Sign(by);
        }
        int best = sel; float d = float.MaxValue;
        for (int i = 0; i < layout.Cells.Count; i++)
        {
            var c = layout.Cells[i].At;
            if (Math.Abs(c.Y - y) > 1) continue;
            float off = from.CX >= c.X && from.CX <= c.Right ? 0 : Math.Min(Math.Abs(c.X - from.CX), Math.Abs(c.Right - from.CX));
            if (off < d - 0.01f) { d = off; best = i; }
        }
        Pick(best);
    }

    void GoToSection(int i)
    {
        if (box.Text.Length > 0) { box.Set(""); Arrange(); }
        int n = layout.Sections.Count; if (n == 0) return;
        i = (i % n + n) % n;
        sel = layout.Sections[i].First; top = Math.Clamp(layout.Sections[i].Y - 1, 0, Math.Max(0, layout.Height - listH)); lookedAt = i;
        Redraw();
    }

    void GlyphKey(PanelKey k)
    {
        int count = layout.Cells.Count;
        if (k.Ctrl)
        {
            int n = k.Vk is >= '1' and <= '9' ? k.Vk - '1' : k.Vk is >= 0x61 and <= 0x69 ? k.Vk - 0x61 : -1;
            if (n >= 0) { UseGlyph(n, ClipUse.Paste, k.Shift); return; }
            switch (k.Vk)
            {
                case 'C': case 0x2D: case 0x0D: UseGlyph(sel, ClipUse.Copy, false); return;
                case 'V': UseGlyph(sel, ClipUse.Paste, k.Shift); return;
                case 'T' when tab == Glyphs.Emoji: NextTone(); return;
                case 'F': box.Set(box.Text, true); return;
            }
        }
        else switch (k.Vk)
        {
            case 0x70: help = true; return;
            case 0x1B: if (box.Text.Length > 0) box.Set(""); else Closed(); return;
            case 0x0D: UseGlyph(sel, ClipUse.Paste, k.Shift); return;
            case 0x25 when !k.Shift: Pick(sel == 0 ? count - 1 : sel - 1); return;
            case 0x27 when !k.Shift: Pick(sel == count - 1 ? 0 : sel + 1); return;
            case 0x26: Vertical(-1); return;
            case 0x28: Vertical(1); return;
            case 0x21: Vertical(-Math.Max(1, (int)(listH / 44) - 1)); return;
            case 0x22: Vertical(Math.Max(1, (int)(listH / 44) - 1)); return;
            case 0x24 when !k.Shift: Pick(0); return;
            case 0x23 when !k.Shift: Pick(count - 1); return;
            case 0x09: GoToSection(CurrentSection + (k.Shift ? -1 : 1)); return;
        }
        if (k.Text != null) foreach (char ch in k.Text) box.Char(ch, clock.Now);
        else if (k.Ctrl || k.Vk is 0x08 or 0x2E or >= 0x23 and <= 0x27) box.Key(k.Vk, k.Ctrl, k.Shift, clock.Now);
        List();
    }

    void NextTone() { int t = (Tone() + 1) % 6; SetTone(t); Say(ToneNames[t], 1.5); }
    static readonly string[] ToneNames = { "No skin tone", "Light skin tone", "Medium-light skin tone", "Medium skin tone", "Medium-dark skin tone", "Dark skin tone" };

    void UseGlyph(int i, ClipUse how, bool stay)
    {
        if (layout.Cells.ElementAtOrDefault(i) is not { } c) return;
        used.RemoveAll(u => u.text == c.Item.Text); used.Add((tab, c.Item.Text));
        Insert(c.Item.With(Tone()), how, stay);
    }

    /// <summary>The pointer really moved: what's under it is selected.</summary>
    void GlyphHover()
    {
        if (Ux.Hot is { } h && h.StartsWith("cell:") && int.TryParse(h[5..], out int i) && i != sel) Pick(i, reveal: false);
    }

    /// <summary>The emoji were looked at since the panel opened.</summary>
    public bool EmojiSeen { get; private set; }

    void GlyphPage(Canvas c, Box under, Box list, Color4 accent)
    {
        EmojiSeen |= tab == Glyphs.Emoji;
        SectionChips(c, under);
        if (layout.Cells.Count == 0)
        {
            c.Icon(Glyph.Search, list.CX, list.CY - 30, 24, Col.White.A(0.3f));
            c.Text(tab switch { Glyphs.Emoji => "No emoji called that", Glyphs.Kaomoji => "No kaomoji called that", _ => "No symbol called that" }, new Box(list.X, list.CY - 6, list.W, 20), 13, Col.White.A(0.6f), FontWeight.Medium, HAlign.Center);
            return;
        }
        float was = top, sc = Scroll(c, list, layout.Height), dy = list.Y - sc;
        int tone = Tone();
        for (int i = 0; i < layout.Sections.Count; i++)
            if (layout.Sections[i] is { Name: not null } s && s.Y + dy + SectionH > list.Y && s.Y + dy < list.Bottom)
                c.Text(s.Name, new Box(list.X + 6, s.Y + dy, 240, SectionH - 2), 12, Col.White.A(0.55f), FontWeight.SemiBold);
        for (int i = 0; i < layout.Cells.Count; i++)
        {
            var cell = layout.Cells[i]; var b = cell.At.Offset(list.X, dy);
            if (b.Bottom < list.Y || b.Y > list.Bottom) continue;
            bool on = i == sel, kao = tab == Glyphs.Kaomoji; string id = "cell:" + i;
            var hit = new Box(b.X, Math.Max(b.Y, list.Y), b.W, Math.Min(b.Bottom, list.Bottom) - Math.Max(b.Y, list.Y));
            // a click puts it in and stays, as Windows' own does: often more than one is wanted
            if (hit.H > 4) { int at = i; Ux.Add(id, hit, () => UseGlyph(at, CopyClick() ? ClipUse.Copy : ClipUse.Paste, true), Radius - Pad); }
            float p = on ? 1 - 0.06f * Ux.PressT(id) : 1;
            if (kao || on) Surface(c, kao ? b : b.Inset(1), on);
            string text = cell.Item.With(tone);
            if (tab == Glyphs.Emoji) DrawEmoji(c, text, b.CX, b.CY, 23 * p);
            else
            {
                float size = kao ? 13 : 18, w = c.Measure(text, size).w;
                if (w > b.W - 12) size *= (b.W - 12) / w;
                c.Text(text, b, size * p, Col.White.A(on ? 1 : 0.9f), FontWeight.Normal, HAlign.Center);
            }
            if (ctrl && i < 9) Cap(c, (i + 1).ToString(), b.Right + 1, b.Y + 8, 1, right: true, over: true);
        }
        c.Unfade();
        if (Math.Abs(top - was) > 0.5f) lookedAt = -1;
    }

    /// <summary>The sections, a press or a Tab away; hands in the skin tone at the end of the emoji's.</summary>
    void SectionChips(Canvas c, Box b)
    {
        var sections = layout.Sections; bool searching = box.Text.Trim().Length > 0;
        if (tab == Glyphs.Emoji)
        {
            var t = new Box(b.Right - 34, b.CY - 15, 34, 30);
            Ux.Add("tone", t.Inset(0, -4), NextTone, 9);
            float hv = Ux.HoverT("tone");
            if (hv > 0.01f) c.Fill(t, Col.White.A(0.09f * hv), 9);
            DrawEmoji(c, new GlyphItem("\u270b", "\u270b*", "", "").With(Tone()), t.CX, t.CY, 17 * (1 - 0.06f * Ux.PressT("tone")));
        }
        if (searching)
        {
            int n = layout.Cells.Count;
            if (n > 0) c.Text(n == 1 ? "1 found" : $"{n} found", new Box(b.X + 6, b.Y, 200, b.H), 12, Col.White.A(0.55f), FontWeight.SemiBold);
            return;
        }
        int at = CurrentSection;
        if (tab == Glyphs.Kaomoji) { Chips(c, b, sections.Select(s => (s.Id, s.Name)).ToList(), at, GoToSection); return; }
        float room = b.W - (tab == Glyphs.Emoji ? 40 : 0), w = Math.Min(40, room / Math.Max(1, sections.Count));
        float mx = Ux.Anim("chip:x", b.X + at * w, SpringSpec.Snappy, 0.05);
        c.Fill(new Box(mx + 1, b.CY - 15, w - 2, 30), Col.White.A(0.13f), 9);
        for (int i = 0; i < sections.Count; i++)
        {
            int to = i; string id = "kind:" + sections[i].Id; var s = new Box(b.X + i * w, b.CY - 15, w, 30);
            Ux.Add(id, s.Inset(0, -4), () => GoToSection(to), 9);
            float a = i == at ? 1 : 0.6f + 0.4f * Ux.HoverT(id);
            if (sections[i].Icon == null) c.Icon('\ue81c', s.CX, s.CY, 14, Col.White.A(a));
            else if (tab == Glyphs.Emoji) DrawEmoji(c, sections[i].Icon, s.CX, s.CY, 16, a);
            else c.Text(sections[i].Icon, s, 15, Col.White.A(a), FontWeight.Medium, HAlign.Center);
        }
    }

    /// <summary>What the selected one is called; its picture alone is small, and a few look alike.</summary>
    void GlyphFoot(Canvas c, Box b, Action<string, string> hint)
    {
        if (SelectedGlyph is not { } g) return;
        hint("Enter", CopyOnly ? "Copy" : "Insert");
        string name = Ux.Hot is { } h && h.StartsWith("kind:") && layout.Sections.FirstOrDefault(s => "kind:" + s.Id == h) is { } over ? over.Name : Ux.Hot == "tone" ? ToneNames[Tone()] : g.Name;
        if (name.Length > 0) name = char.ToUpperInvariant(name[0]) + name[1..];
        c.Text(name, new Box(b.X + 110, b.Y, b.W - 110 - 78, b.H), 12, Col.White.A(0.85f), FontWeight.Medium, HAlign.Center);
    }

    internal static readonly (string[] keys, string what)[] GlyphHelp =
    {
        (new[] { "Enter" }, "Insert, and close"), (new[] { "Shift", "Enter" }, "Insert, and stay for more"), (new[] { "Ctrl", "Enter" }, "Copy instead"),
        (new[] { "Ctrl", "1-9" }, "Insert one of the first nine"), (new[] { "Tab" }, "Next section"), (new[] { "Ctrl", "T" }, "Skin tone"),
        (new[] { "Ctrl", "Tab" }, "Next tab: symbols, clipboard"), (new[] { "Esc" }, "Clear the search, then close"),
    };
}
