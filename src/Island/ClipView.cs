using System.Numerics;
using Isola.App;
using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>What to do with the clip chosen in the panel.</summary>
public enum ClipUse { Paste, Plain, Copy }

/// <summary>
/// The clipboard panel's list: what it shows and what its keys do. The window around it (<see cref="App.ClipPanel"/>)
/// only places it and hands it keys and the pointer, so all of this is tested without one.
///
/// It's made for the keyboard: opened, the last thing copied is selected; typing searches; the arrows, Page Up and Down,
/// Home and End move; Enter pastes. Nothing it does needs the mouse, and the mouse can do all of it. The selection moves
/// at once, with no animation: it's used too often to be watched.
/// </summary>
public sealed class ClipView
{
    public readonly Ux Ux = new();
    readonly TextBox box = new() { Placeholder = "Type to search", MaxLength = 200 };
    readonly Dictionary<string, ClipItem> views = new();
    readonly IClock clock;
    public ClipboardHistory History; public ClipPins Pins;
    public Func<Color4> Accent = () => Col.Hex(0x7aa2ff);
    public Func<bool> Hour24 = () => false;
    public Action Redraw = () => { };
    /// <summary>A clip chosen: paste it, paste its words alone, or only copy it.</summary>
    public Action<ClipItem, PinnedClip, ClipUse> Chosen = (_, _, _) => { };
    public Action Closed = () => { };
    public Action WindowsSettings = () => { };
    /// <summary>The search field was pressed: the panel takes the keyboard for real (a language typed through Windows' own input window needs that).</summary>
    public Action WantsKeyboard = () => { };
    /// <summary>Isola can't paste into the window in front, so Enter copies and the person pastes.</summary>
    public bool CopyOnly;

    public ClipView(IClock clock)
    {
        this.clock = clock;
        Ux.Now = () => clock.Now;
        Ux.RequestFrame = () => Redraw();
        box.Changed = () => { sel = 0; selId = null; moved = false; top = 0; };
    }

    // ---- what's listed -----------------------------------------------------------------------------------------

    string kind = ClipRows.All;
    int sel; string selId; bool moved;
    float top;              // how far the list is scrolled
    bool look, help, ctrl;
    float lookTop;
    string said; double saidUntil; bool undo;   // undo: what's said can be taken back with Ctrl+Z
    readonly List<(ClipItem item, PinnedClip pin)> gone = new();   // deleted here: really so once the panel closes, so Ctrl+Z can take it back
    List<ClipRow> rows = new();
    List<(string kind, string name)> kinds = new();

    internal ClipItem Selected => Items().ElementAtOrDefault(sel)?.Item;
    internal string KindForTest => kind;
    internal bool LookForTest => look;
    internal bool HelpForTest => help;
    internal string QueryForTest => box.Text;
    internal string SaidForTest => clock.Now < saidUntil ? said : null;
    internal List<ClipRow> RowsForTest => rows;
    internal List<string> KindsForTest => kinds.Select(k => k.kind).ToList();
    internal float TopForTest => top;
    List<ClipRow> Items() => rows.Where(r => r.Item != null).ToList();

    bool Gone(ClipItem i) => gone.Any(g => g.item.Id == i.Id);

    /// <summary>Opens anew: nothing typed, everything listed, the last thing copied selected.</summary>
    public void Open()
    {
        kind = ClipRows.All; look = help = ctrl = false; said = null; gone.Clear(); views.Clear(); lines.Clear();
        box.Set(""); Ux.Forget(""); Ux.ClearZones(); Ux.MouseInside = false;
        sel = 0; selId = null; moved = false; top = 0;
        List();
    }

    /// <summary>What's deleted is deleted: called once the panel has closed.</summary>
    public void Settle()
    {
        foreach (var (item, pin) in gone) { if (pin != null) Pins?.Remove(pin); else History?.Delete(item); }
        gone.Clear();
    }

    /// <summary>The list as it is now. Something copied meanwhile doesn't move the selection off what it was on.</summary>
    void List()
    {
        var all = ClipRows.Of(History, Pins, "", views, true, ClipRows.All, Gone);
        kinds = new() { (ClipRows.All, "All") };
        if (all.Any(r => r.Pin != null)) kinds.Add((ClipRows.Pinned, "Pinned"));
        foreach (var (k, name) in new[] { (ClipRows.Text, "Text"), (ClipRows.Link, "Links"), (ClipRows.Image, "Images"), (ClipRows.Files, "Files") })
            if (all.Any(r => r.Item != null && ClipRows.KindOf(r.Item) == k)) kinds.Add((k, name));
        if (kinds.Count == 2) kinds.RemoveAt(1);   // everything is of one kind: nothing to filter
        if (kinds.All(k => k.kind != kind)) kind = ClipRows.All;
        rows = ClipRows.Of(History, Pins, box.Text, views, true, kind, Gone);
        var items = Items();
        if (moved && selId != null && items.FindIndex(r => r.Item.Id == selId) is >= 0 and var at) sel = at;
        sel = Math.Clamp(sel, 0, Math.Max(0, items.Count - 1));
        selId = items.ElementAtOrDefault(sel)?.Item.Id;
        if (items.Count == 0) look = false;
    }

    void Select(int i, bool reveal = true)
    {
        var items = Items();
        if (items.Count == 0) return;
        i = Math.Clamp(i, 0, items.Count - 1);
        if (i != sel) lookTop = 0;
        sel = i; selId = items[i].Item.Id; moved = true;
        if (reveal) Reveal();
        Redraw();
    }

    /// <summary>Scrolls just enough to show the selected row, with a little of the next one: there's more that way.</summary>
    void Reveal()
    {
        float y = 0; int n = -1; float peek = 22;
        foreach (var r in rows)
        {
            float h = RowH(r);
            if (r.Item != null && ++n == sel)
            {
                float lo = Math.Max(0, y - (n == 0 ? 1000 : peek)), hi = y + h + peek - listH;
                if (top > lo) top = lo; else if (top < hi) top = hi;
                break;
            }
            y += h;
        }
        top = Math.Clamp(top, 0, Math.Max(0, Total - listH));
    }

    float Total => rows.Sum(RowH);
    float listH = 300;

    // ---- keys --------------------------------------------------------------------------------------------------

    bool CaretAtEnd => box.Caret == box.Text.Length && box.Anchor == box.Caret;
    ClipRow Row(int n) => Items().ElementAtOrDefault(n);

    public void ControlHeld(bool on) { if (ctrl == on) return; ctrl = on; Redraw(); }

    public void Key(PanelKey k)
    {
        double now = clock.Now;
        List();
        Redraw();
        if (help) { help = false; if (k.Vk is 0x70 or 0x1B or 0x25) return; }
        if (k.Ctrl)
        {
            int n = k.Vk is >= '1' and <= '9' ? k.Vk - '1' : k.Vk is >= 0x61 and <= 0x69 ? k.Vk - 0x61 : -1;
            if (n >= 0) { Use(Row(n), k.Shift ? ClipUse.Plain : ClipUse.Paste); return; }
            switch (k.Vk)
            {
                case 'C': case 0x2D: Use(Row(sel), ClipUse.Copy); return;
                case 'V': Use(Row(sel), k.Shift ? ClipUse.Plain : ClipUse.Paste); return;
                case 'P': Pin(Row(sel)); return;
                case 'J': Select(sel + 1); return;
                case 'K': Select(sel - 1); return;
                case 'F': if (look) look = false; box.Set(box.Text, true); return;
                case 'Z' when gone.Count > 0: Restore(); return;
            }
        }
        int page = Math.Max(1, (int)(listH / 48) - 1), count = Items().Count;
        switch (k.Vk)
        {
            case 0x70: help = true; return;
            case 0x1B:
                if (look) look = false; else if (box.Text.Length > 0) box.Set(""); else Closed();
                return;
            case 0x0D: Use(Row(sel), k.Ctrl ? ClipUse.Copy : k.Shift ? ClipUse.Plain : ClipUse.Paste); return;
            case 0x2D when k.Shift: Use(Row(sel), ClipUse.Paste); return;
            case 0x26: Select(sel == 0 ? count - 1 : sel - 1); return;
            case 0x28: Select(sel == count - 1 ? 0 : sel + 1); return;
            case 0x21: if (look) LookBy(-lookH * 0.85f); else Select(sel - page); return;
            case 0x22: if (look) LookBy(lookH * 0.85f); else Select(sel + page); return;
            case 0x24 when !k.Shift: if (look) LookBy(-1e6f); else Select(0); return;
            case 0x23 when !k.Shift: if (look) LookBy(1e6f); else Select(count - 1); return;
            case 0x09: Filter(k.Shift ? -1 : 1); return;
            case 0x5D: if (count > 0) { look = !look; lookTop = 0; } return;
            case 0x25 when look: look = false; return;
            case 0x27 when look: return;
            case 0x27 when !k.Shift && !k.Ctrl && CaretAtEnd: if (count > 0) { look = true; lookTop = 0; } return;
            case 0x2E when look || CaretAtEnd: Delete(Row(sel)); return;
        }
        if (k.Text != null) { look = false; foreach (char ch in k.Text) box.Char(ch, now); }
        else if (!look && (k.Ctrl || k.Vk is 0x08 or 0x2E or >= 0x23 and <= 0x27)) box.Key(k.Vk, k.Ctrl, k.Shift, now);
        List();
    }

    void Filter(int by)
    {
        if (kinds.Count < 2) return;
        int i = kinds.FindIndex(k => k.kind == kind);
        SetKind(kinds[((i + by) % kinds.Count + kinds.Count) % kinds.Count].kind);
    }
    void SetKind(string k) { kind = k; look = false; sel = 0; selId = null; moved = false; top = 0; List(); Redraw(); }
    void LookBy(float d) { lookTop = Math.Clamp(lookTop + d, 0, lookMax); Redraw(); }

    void Use(ClipRow r, ClipUse how) { if (r?.Item != null) Chosen(r.Item, r.Pin, how); }

    public void Say(string words, double seconds = 2) { said = words; undo = false; saidUntil = clock.Now + seconds; Redraw(); }
    /// <summary>When something said goes away again (to draw then), or never.</summary>
    public double SaidUntil => said == null || clock.Now >= saidUntil ? double.PositiveInfinity : saidUntil;

    void Pin(ClipRow r)
    {
        if (r?.Item == null || Pins == null) return;
        string key = ClipPins.KeyOf(r.Item);
        if (r.Pin != null) { Pins.Remove(r.Pin); Say("Unpinned"); }
        else if (!ClipPins.CanPin(r.Item)) Say(r.Item.Kind == "files" ? "Files can't be pinned" : "This can't be pinned");
        else if (!Pins.Toggle(r.Item)) Say($"{ClipPins.Max} pins at most");
        else Say("Pinned");
        List();
        // it moved among the pins (or back to when it was copied): the selection goes with it, so the same key undoes it
        if (Items().FindIndex(x => ClipPins.KeyOf(x.Item) == key) is >= 0 and var at) Select(at);
        Redraw();
    }

    void Delete(ClipRow r)
    {
        if (r?.Item == null) return;
        gone.Add((r.Item, r.Pin));
        moved = false;   // the next one takes its place under the selection
        Say(r.Pin != null ? "Unpinned" : "Deleted", 4); undo = true;
        List();
        top = Math.Clamp(top, 0, Math.Max(0, Total - listH));
    }

    void Restore()
    {
        if (gone.Count == 0) return;
        var (item, _) = gone[^1]; gone.RemoveAt(gone.Count - 1);
        selId = item.Id; moved = true; said = null;
        List(); Reveal(); Redraw();
    }

    // ---- the pointer -------------------------------------------------------------------------------------------

    /// <summary>The pointer moved (really: a list opening or scrolling under a still pointer selects nothing).</summary>
    public void PointerMoved(float x, float y)
    {
        Ux.Move(x, y);
        if (Ux.Hot is { } h && h.StartsWith("row:") && int.TryParse(h.Split(':')[1], out int i) && i != sel && !look) Select(i, reveal: false);
        Redraw();
    }

    // ---- drawing -----------------------------------------------------------------------------------------------

    public const float Width = 380, Pad = 8, Radius = 16;
    const float SearchH = 34, ChipsH = 34, FootH = 34;

    readonly Dictionary<string, (string a, string b)> lines = new();
    (string a, string b) LinesOf(ClipItem i) => lines.TryGetValue(i.Id, out var l) ? l : lines[i.Id] = ClipRows.Lines(i.Text);

    float RowH(ClipRow r)
    {
        if (r.Label != null) return 26;
        if (r.Item.Kind == "image") return 76;
        var (a, b) = LinesOf(r.Item);
        return b != null || Long(a) && !ClipRows.IsLink(a) ? 54 : 38;
    }
    /// <summary>Too long for its row's one line (a guess good enough to give it two, without measuring every row).</summary>
    static bool Long(string s) => s.Length > 46;

    /// <summary>
    /// How tall it wants to be, set when it opens and kept: it doesn't grow and shrink as the search narrows the list.
    /// </summary>
    public float Wanted()
    {
        List();
        return Math.Clamp(Head + Total + FootH + 6, 250, 500);
    }
    float Head => Pad + SearchH + (kinds.Count > 1 ? ChipsH : 6);

    public void Draw(Canvas c, Box b, bool glass, bool animate)
    {
        List();
        Ux.BeginFrame(c);
        Ux.ReduceMotion = !animate;
        c.Fill(b, Col.Hex(0x1c1c20, glass ? 0.62f : 1), Radius);
        c.Stroke(b.Inset(0.5f), Col.White.A(0.12f), Radius - 0.5f, 1);
        Ux.Add("panel", b, () => { }, Radius, CursorKind.Arrow).Backing = true;
        // the whole of one item slides over the list from the right, and back
        float t = Page("look", look), hp = Page("help", help);
        float under = Math.Max(t, hp);
        var foot = new Box(b.X, b.Bottom - FootH, b.W, FootH);
        var body = new Box(b.X, b.Y, b.W, b.H - FootH);
        if (under < 0.99f) Layer(c, body, -26 * under, 1 - under, under < 0.5f, () => ListPage(c, body));
        if (t > 0.01f) Layer(c, body, 26 * (1 - t), t, look && !help, () => LookPage(c, body));
        if (hp > 0.01f) Layer(c, body, 26 * (1 - hp), hp, help, () => HelpPage(c, body));
        Foot(c, foot);
        Ux.EndFrame();
    }

    float Page(string id, bool on)
    {
        float t = Math.Clamp(Ux.AnimFrom("page:" + id, 0, on ? 1 : 0, on ? SpringSpec.Content : SpringSpec.Snappy), 0, 1);
        return Ux.ReduceMotion ? on ? 1 : 0 : t;
    }

    void Layer(Canvas c, Box b, float dx, float a, bool live, Action draw)
    {
        if (a >= 0.999f && Math.Abs(dx) < 0.01f) { draw(); return; }
        int mark = Ux.ZoneCount;
        var was = c.Transform;
        c.ClipRect(b.Inset(1));
        c.Transform = Matrix3x2.CreateTranslation(dx, 0) * was;
        c.Push(null, a);
        draw();
        c.Pop();
        c.Transform = was;
        c.Unclip();
        if (!live) Ux.DropZonesFrom(mark);
    }

    void ListPage(Canvas c, Box b)
    {
        var accent = Accent();
        // where the typing goes: always this field, so it's always lit
        var f = new Box(b.X + Pad, b.Y + Pad, b.W - 2 * Pad, SearchH);
        c.Fill(f, Col.White.A(0.08f), Radius - Pad);
        c.Icon(Glyph.Search, f.X + 17, f.CY, 12.5f, Col.White.A(0.55f));
        var words = new Box(f.X + 34, f.Y, f.W - 34 - (box.Text.Length > 0 ? 34 : 12), f.H);
        box.Draw(c, words, 13, true, clock.Now, accent);
        Ux.TextField("search", f, box, () => WantsKeyboard(), () => clock.Now, () => false, Radius - Pad);
        if (box.Text.Length > 0) Ux.IconButton("clear", f.Right - 17, f.CY, 24, Glyph.Close, () => { box.Set(""); Redraw(); }, null, 9.5f);
        if (kinds.Count > 1) Chips(c, new Box(b.X + Pad, f.Bottom, b.W - 2 * Pad, ChipsH), accent);

        var list = new Box(b.X + Pad, b.Y + Head, b.W - 2 * Pad, b.H - Head);
        listH = list.H;
        if (rows.Count == 0) { Nothing(c, list); return; }
        float total = Total, max = Math.Max(0, total - list.H);
        top = Math.Clamp(top, 0, max);
        float sc = Ux.Anim("scroll", top, SpringSpec.Snappy, 0.05);
        var z = Ux.Add("list", list, null, 0, CursorKind.Arrow);
        z.ScrollPx = 54; z.Wheel = (d, _) => { top = Math.Clamp(top - d / 120f * 54, 0, max); Redraw(); };
        Paint.ScrollBar(c, Ux, "list", new Box(list.X, list.Y, list.W + 5, list.H), sc, top, total, 1, v => { top = v; Redraw(); }, "scroll");
        c.FadeScroll(list, sc, max);
        float y = list.Y - sc; int n = -1;
        float right = list.Right - (max > 0 ? 6 : 0);
        foreach (var r in rows)
        {
            float h = RowH(r);
            if (r.Item != null) n++;
            if (y + h >= list.Y && y <= list.Bottom)
            {
                if (r.Label != null) c.Text(r.Label, new Box(list.X + 10, y + 4, 200, h - 4), 11, Col.White.A(0.45f), FontWeight.SemiBold);
                else Row(c, r, n, new Box(list.X, y, right - list.X, h - 2), list, accent);
            }
            y += h;
        }
        c.Unfade();
    }

    void Chips(Canvas c, Box b, Color4 accent)
    {
        float x = b.X;
        var at = new List<Box>();
        foreach (var (_, name) in kinds) { float w = c.Measure(name, 12, FontWeight.SemiBold).w + 20; at.Add(new Box(x, b.Y + 6, w, 22)); x += w + 2; }
        int i = Math.Max(0, kinds.FindIndex(k => k.kind == kind));
        // one marker that slides, so it's seen which way Tab went
        float mx = Ux.Anim("chip:x", at[i].X, SpringSpec.Snappy, 0.05), mw = Ux.Anim("chip:w", at[i].W, SpringSpec.Snappy, 0.05);
        c.Fill(new Box(mx, at[i].Y, mw, 22), Col.White.A(0.15f), 11);
        for (int k = 0; k < kinds.Count; k++)
        {
            string id = kinds[k].kind;
            Ux.Add("kind:" + id, at[k].Inset(0, -4), () => SetKind(id), 11);
            c.Text(kinds[k].name, at[k], 12, Col.White.A(k == i ? 1 : 0.55f + 0.25f * Ux.HoverT("kind:" + id)), FontWeight.SemiBold, HAlign.Center);
        }
    }

    void Row(Canvas c, ClipRow r, int n, Box b, Box list, Color4 accent)
    {
        var it = r.Item; string id = "row:" + n;
        bool on = n == sel;
        if (on) c.Fill(b, Col.White.A(0.13f), Radius - Pad);
        // rows scrolled half out take no clicks past the list's ends
        var hit = new Box(b.X, Math.Max(b.Y, list.Y), b.W, Math.Min(b.Bottom, list.Bottom) - Math.Max(b.Y, list.Y));
        if (hit.H > 4)
        {
            var z = Ux.Add(id, hit, () => Use(r, PlainClick() ? ClipUse.Plain : CopyClick() ? ClipUse.Copy : ClipUse.Paste), Radius - Pad);
            z.Hold = () => { Select(n); look = true; lookTop = 0; Redraw(); };   // a finger: everything there is to do with it, in words
        }
        bool link = it.Kind == "text" && ClipRows.IsLink(it.Text), color = ClipRows.IsColor(it, out var swatch);
        float ix = b.X + 18, tx = b.X + 36;
        if (color)
        {
            var s = Box.Centered(ix, b.CY, 16, 16);
            c.Fill(s, swatch, 5); c.Stroke(s.Inset(0.5f), Col.White.A(0.22f), 4.5f, 1);
        }
        else if (it.Kind == "image")
        {
            var pic = it.Image == null ? null : Paint.Small(c, "clip:" + it.Id, it.Image);
            var room = new Box(b.X + 6, b.Y + 6, 200, b.H - 12);
            if (pic != null)
            {
                // the whole picture, in its own shape: cropped to one size, two screenshots looked the same
                float pw = pic.PixelSize.Width, ph = pic.PixelSize.Height, k = Math.Min(room.W / pw, room.H / ph);
                var pb = new Box(room.X, room.Y + (room.H - ph * k) / 2, Math.Max(20, pw * k), Math.Max(12, ph * k));
                c.Image(pic, pb, 1, 5, true); c.Stroke(pb.Inset(0.5f), Col.White.A(0.12f), 4.5f, 1);
            }
            else if (it.Image != null) Paint.Skeleton(c, new Box(room.X, room.Y, 110, room.H), 5, clock.Now);
            else { c.Icon('\ueb9f', ix, b.CY, 13, Col.White.A(0.5f)); c.Text("Image", new Box(tx, b.Y, 120, b.H), 13, Col.White.A(0.9f)); }
        }
        else c.Icon(link ? Glyph.Link : it.Kind == "text" ? Glyph.Note : Glyph.Folder, ix, b.CY, 13, Col.White.A(on ? 0.75f : 0.5f));

        const float side = 62;
        if (it.Kind != "image")
        {
            var (l1, l2) = LinesOf(it);
            var tb = new Box(tx, b.Y, b.Right - tx - side, b.H);
            var ink = Col.White.A(on ? 1 : 0.88f);
            if (link)
            {
                // the site reads first, the rest of the address after it
                var (site, rest) = Site(l1);
                float w = Math.Min(tb.W, c.Measure(site, 13).w);
                c.Text(site, new Box(tb.X, tb.Y, tb.W, tb.H), 13, ink);
                if (tb.W - w > 14) c.Text(rest, new Box(tb.X + w, tb.Y, tb.W - w, tb.H), 13, Col.White.A(on ? 0.6f : 0.45f));
            }
            else if (l2 != null)
            {
                c.Text(l1, new Box(tb.X, b.CY - 18, tb.W, 18), 13, ink);
                c.Text(l2, new Box(tb.X, b.CY, tb.W, 18), 13, Col.White.A(on ? 0.7f : 0.55f));
            }
            else if (Long(l1)) c.Text(l1, new Box(tb.X, b.CY - 18, tb.W, 36), 13, ink, wrap: true);
            else c.Text(l1, tb, 13, ink);
        }

        // on the right: how long ago, its number while Ctrl is held, or its two buttons under the pointer
        float act = Ux.Anim(id + ":act", Ux.TouchMode ? 0 : Hovered(id) ? 1 : 0, SpringSpec.Snappy);
        float num = n < 9 && ctrl ? 1 : 0;
        var end = new Box(b.Right - side, b.Y, side - 10, b.H);
        float rest1 = (1 - act) * (1 - num);
        if (rest1 > 0.01f)
        {
            string ago = DashboardPage.Ago(it.At, DateTime.Now);
            c.Text(ago, end, 11, Col.White.A(0.45f * rest1), FontWeight.SemiBold, HAlign.Right);
            if (r.Pin != null) c.Icon(Glyph.Pin, end.Right - c.Measure(ago, 11, FontWeight.SemiBold).w - 11, end.CY, 10, accent.A(0.9f * rest1));
        }
        if (num > 0) Cap(c, (n + 1).ToString(), end.Right, end.CY, 1, right: true);
        if (act > 0.3f && num == 0 && hit.H > 24)
        {
            c.Push(null, act);
            bool pin = Pins != null && (r.Pin != null || ClipPins.CanPin(it));
            if (pin) Ux.IconButton(id + ":pin", b.Right - 46, b.CY, 24, r.Pin != null ? Glyph.Unpin : Glyph.Pin, () => Pin(r), r.Pin != null ? accent : null, 11);
            if (r.Pin == null) Ux.IconButton(id + ":del", b.Right - 18, b.CY, 24, Glyph.Delete, () => { Select(n, false); Delete(r); }, null, 11);
            c.Pop();
        }
    }
    bool Hovered(string id) => Ux.MouseInside && Ux.Hot != null && (Ux.Hot == id || Ux.Hot.StartsWith(id + ":", StringComparison.Ordinal));
    internal Func<bool> PlainClick = () => Native.Win32.GetKeyState(0x10) < 0, CopyClick = () => Native.Win32.CtrlHeld();

    /// <summary>"example.com" and "/the/rest": what a link's row says, without its https.</summary>
    internal static (string site, string rest) Site(string url)
    {
        string s = url.Trim();
        int p = s.IndexOf("://", StringComparison.Ordinal); if (p >= 0) s = s[(p + 3)..];
        if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) s = s[4..];
        int e = s.IndexOfAny(new[] { '/', '?', '#' });
        return e < 0 ? (s, "") : (s[..e], s[e..] == "/" ? "" : s[e..]);
    }

    void Nothing(Canvas c, Box b)
    {
        string q = box.Text.Trim();
        if (q.Length > 0 || kind != ClipRows.All)
        {
            c.Icon(Glyph.Search, b.CX, b.CY - 24, 24, Col.White.A(0.3f));
            c.Text(q.Length == 0 ? "Nothing here" : $"Nothing you copied has \u201c{(q.Length > 24 ? q[..24] + "\u2026" : q)}\u201d in it", new Box(b.X, b.CY, b.W, 20), 13, Col.White.A(0.6f), FontWeight.Medium, HAlign.Center);
            return;
        }
        if (History?.Loaded == false) { for (int k = 0; k < 4; k++) Paint.SkeletonRow(c, new Box(b.X, b.Y + k * 42, b.W, 38), clock.Now, 1 - 0.18f * k, k); return; }
        bool off = History?.WindowsHistory == false;
        c.Icon(Glyph.Clipboard, b.CX, b.CY - (off ? 46 : 26), 26, Col.White.A(0.35f));
        c.Text("Nothing copied yet", new Box(b.X, b.CY - (off ? 24 : 2), b.W, 22), 14, Col.White.A(0.85f), FontWeight.SemiBold, HAlign.Center);
        if (off)
        {
            c.Text("Turn on Windows' clipboard history to keep images, and what you copied before", new Box(b.X + 40, b.CY, b.W - 80, 34), 12, Col.White.A(0.5f), FontWeight.Normal, HAlign.Center, VAlign.Top, true);
            Ux.Pill("windows", Box.Centered(b.CX, b.CY + 56, 160, 28), "Clipboard settings", () => WindowsSettings(), Col.White);
        }
        else c.Text("What you copy shows up here", new Box(b.X, b.CY + 20, b.W, 18), 12, Col.White.A(0.5f), FontWeight.Normal, HAlign.Center);
    }

    // ---- the whole of one item ---------------------------------------------------------------------------------

    float lookMax, lookH = 300;

    internal static string Details(ClipItem i, DateTime now, bool h24)
    {
        string when = DashboardPage.On("Copied", i.At, now, h24);
        if (i.Kind != "text") return when;
        int n = i.Text.Length, l = i.Text.Replace("\r\n", "\n").Split('\n').Length;
        string s = n == 1 ? "1 character" : $"{n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} characters";
        return (l > 1 ? $"{s}, {l.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} lines" : s) + " \u00b7 " + when;
    }

    void LookPage(Canvas c, Box b)
    {
        var r = Row(sel); if (r?.Item == null) return;
        var it = r.Item;
        Ux.IconButton("back", b.X + 24, b.Y + 25, 28, Glyph.Back, () => { look = false; Redraw(); }, null, 12);
        string title = ClipRows.KindOf(it) switch { ClipRows.Image => "Image", ClipRows.Link => "Link", ClipRows.Files => "Files", _ => "Text" };
        c.Text(title, new Box(b.X + 46, b.Y + 8, b.W - 60, 18), 13, Col.White, FontWeight.SemiBold);
        c.Text(Details(it, DateTime.Now, Hour24()), new Box(b.X + 46, b.Y + 25, b.W - 60, 16), 11, Col.White.A(0.5f), FontWeight.Medium);
        const float bar = 40;
        var v = new Box(b.X + 16, b.Y + 50, b.W - 32, b.H - 50 - bar);
        lookH = v.H;
        if (it.Kind == "image")
        {
            lookMax = 0;
            var pic = it.Image == null ? null : Paint.Small(c, "clip:" + it.Id, it.Image);
            if (pic != null)
            {
                float pw = pic.PixelSize.Width, ph = pic.PixelSize.Height, k = Math.Min(v.W / pw, v.H / ph);
                var pb = Box.Centered(v.CX, v.CY, pw * k, ph * k);
                c.Image(pic, pb, 1, 8, true); c.Stroke(pb.Inset(0.5f), Col.White.A(0.12f), 7.5f, 1);
            }
        }
        else
        {
            // long enough to know it by; laying out a whole log would hold up the panel
            string s = it.Text.Length > 12000 ? it.Text[..12000] + "\u2026" : it.Text;
            s = s.Replace("\t", "    ");
            float h = c.Measure(s, 13, FontWeight.Normal, v.W, true).h;
            lookMax = Math.Max(0, h - v.H + 8);
            lookTop = Math.Clamp(lookTop, 0, lookMax);
            float sc = Ux.Anim("look:scroll", lookTop, SpringSpec.Snappy, 0.05);
            var z = Ux.Add("look:list", v, null, 0, CursorKind.Arrow); z.ScrollPx = 54; z.Wheel = (d, _) => LookBy(-d / 120f * 54);
            Paint.ScrollBar(c, Ux, "look", new Box(v.X, v.Y, v.W + 13, v.H), sc, lookTop, h + 8, 1, y => { lookTop = y; Redraw(); }, "look:scroll");
            c.FadeScroll(v, sc, lookMax);
            c.Text(s, new Box(v.X, v.Y + 2 - sc, v.W, h + 20), 13, Col.White.A(0.92f), FontWeight.Normal, HAlign.Left, VAlign.Top, true, moving: true);
            c.Unfade();
        }
        // everything there is to do with it, for a mouse or a finger
        float x = b.X + 12, y0 = b.Bottom - bar / 2 + 2;
        void Do(string id, string label, Action act, Color4 tint, bool main = false)
        {
            float w = Ux.PillWidth(label, false, 12) - 4;
            Ux.Pill("do:" + id, new Box(x, y0 - 14, w, 28), label, act, tint, '\0', main, 12);
            x += w + 6;
        }
        Do("paste", CopyOnly ? "Copy" : "Paste", () => Use(r, CopyOnly ? ClipUse.Copy : ClipUse.Paste), Col.White, true);
        if (it.Kind == "text" && !CopyOnly) Do("plain", "Plain text", () => Use(r, ClipUse.Plain), Col.White);
        if (!CopyOnly) Do("copy", "Copy", () => Use(r, ClipUse.Copy), Col.White);
        if (Pins != null && (r.Pin != null || ClipPins.CanPin(it))) Do("pin", r.Pin != null ? "Unpin" : "Pin", () => Pin(r), Col.White);
        if (r.Pin == null) Do("del", "Delete", () => Delete(r), Col.Hex(0xff6961));
    }

    // ---- the keys, and the line at the foot --------------------------------------------------------------------

    internal static readonly (string[] keys, string what)[] Help =
    {
        (new[] { "Enter" }, "Paste"), (new[] { "Shift", "Enter" }, "Paste as plain text"), (new[] { "Ctrl", "Enter" }, "Copy, without pasting"),
        (new[] { "Ctrl", "1-9" }, "Paste one of the first nine"), (new[] { "Tab" }, "Next kind: text, links, images"), (new[] { "Right" }, "See all of it"),
        (new[] { "Ctrl", "P" }, "Pin or unpin"), (new[] { "Delete" }, "Delete"), (new[] { "Ctrl", "Z" }, "Bring back what you deleted"), (new[] { "Esc" }, "Clear the search, then close"),
    };

    void HelpPage(Canvas c, Box b)
    {
        Ux.IconButton("back", b.X + 24, b.Y + 25, 28, Glyph.Back, () => { help = false; Redraw(); }, null, 12);
        c.Text("Keys", new Box(b.X + 46, b.Y + 8, b.W - 60, 34), 14, Col.White, FontWeight.SemiBold);
        float room = b.H - 50, step = Math.Min(31, room / Help.Length), y = b.Y + 48;
        foreach (var (keys, what) in Help)
        {
            float x = b.X + 20;
            foreach (var k in keys) x = Cap(c, k, x, y + step / 2, 1) + 4;
            c.Text(what, new Box(b.X + 128, y, b.W - 140, step), 12.5f, Col.White.A(0.85f));
            y += step;
        }
    }

    /// <summary>One key, drawn as a key; returns where it ends (or, from the right, where it starts).</summary>
    static float Cap(Canvas c, string key, float x, float cy, float a, bool right = false)
    {
        float w = Math.Max(20, c.Measure(key, 10.5f, FontWeight.SemiBold).w + 11);
        if (right) x -= w;
        var b = new Box(x, cy - 9.5f, w, 19);
        c.Fill(b, Col.White.A(0.13f * a), 5); c.Stroke(b.Inset(0.5f), Col.White.A(0.1f * a), 4.5f, 1);
        c.Text(key, b, 10.5f, Col.White.A(0.85f * a), FontWeight.SemiBold, HAlign.Center);
        return right ? x : x + w;
    }

    void Foot(Canvas c, Box b)
    {
        c.Fill(new Box(b.X + 1, b.Y, b.W - 2, 1), Col.White.A(0.08f));
        float x = b.X + 12;
        void Hint(string key, string what)
        {
            float end = Cap(c, key, x, b.CY, 1) + 6;
            float w = c.Measure(what, 11.5f, FontWeight.Medium).w;
            c.Text(what, new Box(end, b.Y, w + 4, b.H), 11.5f, Col.White.A(0.6f), FontWeight.Medium);
            x = end + w + 14;
        }
        if (clock.Now < saidUntil && said != null)
        {
            c.Text(said, new Box(x, b.Y, 260, b.H), 12, Col.White.A(0.9f), FontWeight.SemiBold);
            if (undo && gone.Count > 0)
            {
                x += c.Measure(said, 12, FontWeight.SemiBold).w + 14;
                float from = x; Hint("Ctrl Z", "Undo");
                Ux.Add("undo", new Box(from - 4, b.Y + 3, x - from, b.H - 6), Restore, 8);
            }
            return;
        }
        var it = Row(sel)?.Item;
        if (help) Hint("Esc", "Back");
        else if (it != null)
        {
            if (CopyOnly) Hint("Enter", "Copy, then press Ctrl+V");
            else
            {
                Hint("Enter", "Paste");
                if (it.Kind == "text") Hint("Shift Enter", "Plain");
                if (!look) Hint("\u2192", "See all"); else Hint("\u2190", "Back");
            }
        }
        // the rest of the keys, for whoever wants them
        float fw = c.Measure("Keys", 11.5f, FontWeight.Medium).w, fx = b.Right - 12 - fw;
        var z = new Box(fx - 36, b.Y + 3, fw + 44, b.H - 6);
        Ux.Add("keys", z, () => { help = !help; Redraw(); }, 8);
        float hv = Ux.HoverT("keys");
        c.Text("Keys", new Box(fx, b.Y, fw + 4, b.H), 11.5f, Col.White.A(0.6f + 0.3f * hv), FontWeight.Medium);
        Cap(c, "F1", fx - 6, b.CY, 1, right: true);
    }
}
