using System.Numerics;
using Isola.App;
using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>What to do with what's chosen in the panel.</summary>
public enum ClipUse { Paste, Plain, Copy }

/// <summary>
/// The panel at the pointer: the clipboard's history, and the emoji, kaomoji and symbols (ClipView.Glyphs.cs), in tabs as
/// in Windows' own. What it shows and what its keys do; the window around it (<see cref="App.ClipPanel"/>) only places it
/// and hands it keys and the pointer, so all of this is tested without one.
///
/// It's made for the keyboard: opened, the last thing copied is selected; typing searches; the arrows, Page Up and Down,
/// Home and End move; Enter pastes. Nothing it does needs the mouse, and the mouse can do all of it. The selection moves
/// at once, with no animation: it's used too often to be watched.
/// </summary>
public sealed partial class ClipView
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
    /// <summary>One was chosen; the last says the panel stays for more.</summary>
    public Action<ClipItem, PinnedClip, ClipUse, bool> Chosen = (_, _, _, _) => { };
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
        box.Changed = () => { sel = 0; selId = null; moved = false; top = 0; lookedAt = -1; };
    }

    // ---- the tabs ----------------------------------------------------------------------------------------------

    public const string Clip = "clip";
    /// <summary>The clipboard's history is on (off, the panel is the emoji's alone).</summary>
    string tab = Clip; double openedAt;
    public string Tab => tab;
    /// <summary>In the order Windows has them.</summary>
    static readonly (string id, string name, char icon, string drawn)[] Tabs =
    {
        (Glyphs.Emoji, "Emoji", '\ue76e', null), (Glyphs.Kaomoji, "Kaomoji", '\0', ";-)"), (Glyphs.Symbol, "Symbols", '\0', "\u03a9"), (Clip, "Clipboard", Glyph.Clipboard, null),
    };

    /// <summary>Another tab, with what was typed still in the search.</summary>
    public void Show(string to)
    {
        if (to == tab || Tabs.All(t => t.id != to)) return;
        tab = to; kind = ClipRows.All; look = help = other = false; marks.Clear(); sel = 0; selId = null; moved = false; top = 0; lookedAt = -1;
        Ux.Forget("scroll"); Ux.Forget("chip:");
        List(); Redraw();
    }
    void NextTab(int by)
    {
        var t = Tabs; int i = Array.FindIndex(t, x => x.id == tab);
        Show(t[((i + by) % t.Length + t.Length) % t.Length].id);
    }

    // ---- what's listed -----------------------------------------------------------------------------------------

    /// <summary>Passwords and keys are covered until they're rested on.</summary>
    public Func<bool> Covers = () => true;
    string shownId;       // the one asked to be shown, while the whole of it is open
    bool byKeys;          // the last move was the keyboard's: what it's on is what's rested on, wherever the pointer lies
    bool Covered(ClipItem i) => i.Kind == "text" && Covers() && Sensitive.Is(i.Text);

    string kind = ClipRows.All;
    int sel; string selId; bool moved;
    float top;              // how far the list is scrolled
    bool look, help, ctrl, shift;
    float lookTop;
    string said; double saidUntil; bool undo;   // undo: what's said can be taken back with Ctrl+Z
    readonly List<List<(ClipItem item, PinnedClip pin)>> gone = new();   // deleted here, a step at a time: really so once the panel closes, so Ctrl+Z can take it back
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

    bool Gone(ClipItem i) => gone.Any(g => g.Any(x => x.item.Id == i.Id));

    /// <summary>Opens anew: nothing typed, everything listed, the last thing copied (or used) selected.</summary>
    public void Open(string on = Clip)
    {
        openedAt = clock.Now; tab = Tabs.Any(t => t.id == on) ? on : Glyphs.Emoji; layout = null; lookedAt = -1;
        kind = ClipRows.All; still = null; look = help = ctrl = shift = other = reading = EmojiSeen = false; said = null; gone.Clear(); marks.Clear(); views.Clear(); lines.Clear();
        box.Set(""); Ux.Forget(""); Ux.ClearZones(); Ux.MouseInside = false;
        sel = 0; selId = null; moved = false; top = 0;
        List();
    }

    /// <summary>What's deleted is deleted: called once the panel has closed.</summary>
    public void Settle()
    {
        if (gone.Count > 0 && History?.Items.Count > 0 && History.Items.All(Gone)) History.Clear();   // all of it: asked of Windows once
        foreach (var (item, pin) in gone.SelectMany(g => g)) { if (pin != null) Pins?.Remove(pin); else if (History?.Items.Contains(item) == true) History.Delete(item); }
        gone.Clear();
        foreach (var (list, text) in used) Recent?.Used(list, text);
        used.Clear();
    }

    /// <summary>
    /// What's pasted goes to the top of the list, and with the panel staying for more the rows would move from under the
    /// pointer: the next click would paste another. So they keep their places until something else changes what's listed.
    /// </summary>
    (string kind, string query, int gone, int pins, HashSet<string> all)? still;
    bool HoldsStill()
    {
        if (still is not { } s) return false;
        if (s.kind == kind && s.query == box.Text && s.gone == gone.Count && s.pins == (Pins?.Items.Count ?? 0) && History?.Items.All(i => s.all.Contains(ClipPins.KeyOf(i))) != false) return true;
        still = null;
        return false;
    }
    void HoldStill() => still ??= (kind, box.Text, gone.Count, Pins?.Items.Count ?? 0, History?.Items.Select(ClipPins.KeyOf).ToHashSet() ?? new());

    /// <summary>The list as it is now. Something copied meanwhile doesn't move the selection off what it was on.</summary>
    void List()
    {
        if (tab != Clip) { Arrange(); return; }
        if (HoldsStill()) return;
        var all = ClipRows.Of(History, Pins, "", views, true, ClipRows.All, Gone);
        kinds = new() { (ClipRows.All, "All") };
        if (all.Any(r => r.Pin != null)) kinds.Add((ClipRows.Pinned, "Pinned"));
        foreach (var (k, name) in new[] { (ClipRows.Text, "Text"), (ClipRows.Link, "Links"), (ClipRows.Image, "Images"), (ClipRows.Files, "Files") })
            if (all.Any(r => r.Item != null && ClipRows.KindOf(r.Item) == k)) kinds.Add((k, name));
        if (kinds.Count == 2) kinds.RemoveAt(1);   // everything is of one kind: nothing to filter
        if (kinds.All(k => k.kind != kind)) kind = ClipRows.All;
        rows = ClipRows.Of(History, Pins, box.Text, views, true, kind, Gone);
        if (marks.Count > 0) marks.RemoveAll(m => all.All(r => r.Item?.Id != m.item.Id));   // deleted, or fallen off the end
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
                float lo = Math.Max(0, y - (n == 0 ? 1000 : peek)), hi = y + h + peek - Gap - listH;
                if (top > lo) top = lo; else if (top < hi) top = hi;
                break;
            }
            y += h;
        }
        top = Math.Clamp(top, 0, Math.Max(0, Total - listH));
    }

    float Total => rows.Sum(RowH);
    /// <summary>How far a notch of the wheel goes: as in Settings.</summary>
    internal const float Notch = 90;
    float listH = 300;

    // ---- keys --------------------------------------------------------------------------------------------------

    bool CaretAtEnd => box.Caret == box.Text.Length && box.Anchor == box.Caret;
    ClipRow Row(int n) => Items().ElementAtOrDefault(n);

    public void ControlHeld(bool on) { if (ctrl == on) return; ctrl = on; Redraw(); }
    public void ShiftHeld(bool on) { if (shift == on) return; shift = on; Redraw(); }

    public void Key(PanelKey k)
    {
        double now = clock.Now;
        byKeys = true;
        List();
        Redraw();
        if (help) { help = false; if (k.Vk is 0x70 or 0x1B or 0x25) return; }
        if (k.Ctrl && (k.Vk is 0x09 or 0x21 or 0x22)) { NextTab(k.Vk == 0x21 || k.Vk == 0x09 && k.Shift ? -1 : 1); return; }
        if (tab != Clip) { GlyphKey(k); return; }
        if (other && FormKey(k)) return;
        if (k.Ctrl)
        {
            int n = k.Vk is >= '1' and <= '9' ? k.Vk - '1' : k.Vk is >= 0x61 and <= 0x69 ? k.Vk - 0x61 : -1;
            if (n >= 0) { Use(Row(n), k.Shift ? ClipUse.Plain : ClipUse.Paste); return; }
            switch (k.Vk)
            {
                case 'C': case 0x2D: UseHere(ClipUse.Copy); return;
                case 'E': PasteAs(); return;
                case 0x20: ToggleMark(Row(sel)); return;
                case 'V': UseHere(k.Shift ? ClipUse.Plain : ClipUse.Paste); return;
                case 'P': Pin(Row(sel)); return;
                case 'J': Select(sel + 1); return;
                case 'K': Select(sel - 1); return;
                case 'F': if (look) look = false; box.Set(box.Text, true); return;
                case 'Z' when gone.Count > 0: Restore(); return;
                case 0x2E when k.Shift: ClearAll(); return;
            }
        }
        int page = Math.Max(1, (int)(listH / 56) - 1), count = Items().Count;
        switch (k.Vk)
        {
            case 0x70: help = true; return;
            case 0x1B:
                if (look) look = false; else if (box.Text.Length > 0) box.Set(""); else if (marks.Count > 0) marks.Clear(); else Closed();
                return;
            case 0x0D: UseHere(k.Ctrl ? ClipUse.Copy : k.Shift ? ClipUse.Plain : ClipUse.Paste); return;
            case 0x2D when k.Shift: UseHere(ClipUse.Paste); return;
            case 0x26 when k.Shift && !look: Extend(-1); return;
            case 0x28 when k.Shift && !look: Extend(1); return;
            case 0x26: Select(sel == 0 ? count - 1 : sel - 1); return;
            case 0x28: Select(sel == count - 1 ? 0 : sel + 1); return;
            case 0x21: if (look) LookBy(-lookH * 0.85f); else Select(sel - page); return;
            case 0x22: if (look) LookBy(lookH * 0.85f); else Select(sel + page); return;
            case 0x24 when !k.Shift: if (look) LookBy(-1e6f); else Select(0); return;
            case 0x23 when !k.Shift: if (look) LookBy(1e6f); else Select(count - 1); return;
            case 0x09: Filter(k.Shift ? -1 : 1); return;
            case 0x5D: if (count > 0) { look = !look; lookTop = 0; } return;
            case 0x25 when look: look = false; return;
            case 0x27 when look: shownId = Row(sel)?.Item.Id; return;   // again: what's covered in it
            case 0x27 when !k.Shift && !k.Ctrl && CaretAtEnd: if (count > 0) { look = true; lookTop = 0; } return;
            case 0x2E when look || CaretAtEnd: if (marks.Count > 0 && !look) DeleteMarked(); else Delete(Row(sel)); return;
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

    void Use(ClipRow r, ClipUse how, bool stay = false)
    {
        if (r?.Item == null) return;
        if (stay) { HoldStill(); usedId = r.Item.Id; usedAt = clock.Now; Redraw(); }
        Chosen(r.Item, r.Pin, how, stay);
    }
    string usedId; double usedAt = -1;   // the row pasted with the panel staying: it lights up, as nothing else here says it went

    public void Say(string words, double seconds = 2) { said = words; undo = false; saidUntil = clock.Now + seconds; Redraw(); }
    /// <summary>When something said goes away again (to draw then), or never.</summary>
    public double SaidUntil => said == null || clock.Now >= saidUntil ? double.PositiveInfinity : saidUntil;

    void Pin(ClipRow r)
    {
        if (r?.Item == null || Pins == null) return;
        string key = ClipPins.KeyOf(r.Item);
        if (r.Pin != null) { Pins.Remove(r.Pin); Say("Unpinned"); }
        else if (!ClipPins.CanPin(r.Item)) Say(r.Item.Kind == "files" ? "Files can't be pinned" : ClipPins.TooBig(r.Item) ? "Too big to pin" : "This can't be pinned");
        else if (!Pins.Toggle(r.Item)) Say(Pins.Items.Count >= ClipPins.Max ? $"{ClipPins.Max} pins at most" : "No room for more pictures. Unpin one first");
        else Say("Pinned");
        List();
        // it moved among the pins (or back to when it was copied): the selection goes with it, so the same key undoes it
        if (Items().FindIndex(x => ClipPins.KeyOf(x.Item) == key) is >= 0 and var at) Select(at);
        Redraw();
    }

    void Delete(ClipRow r)
    {
        if (r?.Item == null) return;
        Ux.Dust.Blow(look ? "look" : "row:" + r.Item.Id);
        gone.Add(new() { (r.Item, r.Pin) });
        moved = false;   // the next one takes its place under the selection
        Say(r.Pin != null ? "Unpinned" : "Deleted", 4); undo = true;
        List();
        top = Math.Clamp(top, 0, Math.Max(0, Total - listH));
    }

    /// <summary>Everything but the pins, until Ctrl+Z.</summary>
    void ClearAll()
    {
        List();
        var all = (History?.Items ?? new()).Where(i => !Gone(i) && Pins?.IsPinned(i) != true).Select(i => (i, (PinnedClip)null)).ToList();
        if (all.Count == 0) return;
        var ids = all.Select(a => "row:" + a.i.Id).ToHashSet();
        Ux.Dust.Blow(ids.Contains);
        gone.Add(all);
        look = false; moved = false; top = 0;
        Say("Cleared", 5); undo = true;
        List();
    }

    void Restore()
    {
        if (gone.Count == 0) return;
        Ux.Dust.Drop();
        var item = gone[^1][0].item; gone.RemoveAt(gone.Count - 1);
        selId = item.Id; moved = true; said = null;
        List(); Reveal(); Redraw();
    }

    // ---- the pointer -------------------------------------------------------------------------------------------

    /// <summary>The pointer moved (really: a list opening or scrolling under a still pointer selects nothing).</summary>
    public void PointerMoved(float x, float y)
    {
        Ux.Move(x, y);
        byKeys = false;
        if (tab != Clip) GlyphHover();
        else if (Ux.Hot is { } h && h.StartsWith("row:") && int.TryParse(h.Split(':')[1], out int i) && i != sel && !look) Select(i, reveal: false);
        Redraw();
    }

    // ---- drawing -----------------------------------------------------------------------------------------------

    public const float Width = 380, Height = 484, Pad = 8, Radius = 16;
    const float TabsH = 38, SearchH = 34, ChipsH = 38, FootH = 34, Gap = 6, Head = Pad + TabsH + 4 + SearchH + ChipsH;

    readonly Dictionary<string, (string a, string b)> lines = new();
    (string a, string b) LinesOf(ClipItem i) => lines.TryGetValue(i.Id, out var l) ? l : lines[i.Id] = ClipRows.Lines(i.Text);

    /// <summary>A card and the gap under it.</summary>
    float RowH(ClipRow r)
    {
        if (r.Label != null) return 28;
        if (r.Item.Kind == "image") return 88 + Gap;
        var (a, b) = LinesOf(r.Item);
        return (b != null || Long(a) && !ClipRows.IsLink(a) ? 60 : 44) + Gap;
    }
    /// <summary>Too long for its row's one line (a guess good enough to give it two, without measuring every row).</summary>
    static bool Long(string s) => s.Length > 44;

    /// <summary>
    /// The panel's color, the window switcher's too. Over the glass it's dark enough that the small grey words can be
    /// read with a white page behind it, and light enough that a wallpaper still shows through.
    /// </summary>
    internal static Color4 Back(bool glass) => Col.Hex(0x1c1c20, glass ? 0.74f : 1);

    public void Draw(Canvas c, Box b, bool glass, bool animate)
    {
        List();
        Ux.BeginFrame(c);
        Tiles?.Begin(c.C, c.C.Dpi.Width / 96f, clock.Now);
        Ux.ReduceMotion = !animate;
        c.Fill(b, Back(glass), Radius);
        c.Stroke(b.Inset(0.5f), Col.White.A(0.12f), Radius - 0.5f, 1);
        Ux.Add("panel", b, () => { }, Radius, CursorKind.Arrow).Backing = true;
        // the whole of one item slides over the list from the right, and back
        float t = Page("look", look), hp = Page("help", help), op = Page("other", other);
        float under = Math.Max(t, Math.Max(hp, op));
        var foot = new Box(b.X, b.Bottom - FootH, b.W, FootH);
        var body = new Box(b.X, b.Y, b.W, b.H - FootH);
        if (under < 0.99f) Layer(c, body, -26 * under, 1 - under, under < 0.5f, () => ListPage(c, body));
        if (t > 0.01f) Layer(c, body, 26 * (1 - t), t, look && !help, () => LookPage(c, body));
        if (!look) shownId = null;
        if (op > 0.01f) Layer(c, body, 26 * (1 - op), op, other && !help, () => OtherPage(c, body));
        if (hp > 0.01f) Layer(c, body, 26 * (1 - hp), hp, help, () => HelpPage(c, body));
        if (Ux.Dust.Alive) { c.ClipRect(body.Inset(1)); Ux.Dust.Paint(c); c.Unclip(); }
        Foot(c, foot);
        Tiles?.End(clock.Now - openedAt < 0.1);
        if (Tiles?.Fading == true) Redraw();
        Ux.EndFrame();
    }

    float Page(string id, bool on)
    {
        float t = Math.Clamp(Ux.AnimFrom("page:" + id, 0, on ? 1 : 0, on ? SpringSpec.Content : SpringSpec.Snappy), 0, 1);
        return Ux.ReduceMotion ? on ? 1 : 0 : t;
    }

    void Layer(Canvas c, Box b, float dx, float a, bool live, Action draw) => Layer(Ux, c, b, dx, a, live, draw);
    /// <summary>A page on its way in or out: moved by <paramref name="dx"/>, faded, cut at the panel's edge, and not to be clicked unless it's the one coming.</summary>
    internal static void Layer(Ux Ux, Canvas c, Box b, float dx, float a, bool live, Action draw)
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
        TabRow(c, new Box(b.X + Pad, b.Y + Pad, b.W - 2 * Pad, TabsH), accent);
        // where the typing goes: always this field, so it's always lit
        var f = new Box(b.X + Pad, b.Y + Pad + TabsH + 4, b.W - 2 * Pad, SearchH);
        c.Fill(f, Col.White.A(0.08f), Radius - Pad);
        c.Icon(Glyph.Search, f.X + 17, f.CY, 12.5f, Col.White.A(0.55f));
        var words = new Box(f.X + 34, f.Y, f.W - 34 - (box.Text.Length > 0 ? 34 : 12), f.H);
        box.Draw(c, words, 13, true, clock.Now, accent);
        Ux.TextField("search", f, box, () => WantsKeyboard(), () => clock.Now, () => false, Radius - Pad);
        if (box.Text.Length > 0) Ux.IconButton("clear", f.Right - 17, f.CY, 24, Glyph.Close, () => { box.Set(""); Redraw(); }, null, 9.5f);

        var under = new Box(b.X + Pad, f.Bottom, b.W - 2 * Pad, ChipsH);
        var list = new Box(b.X + Pad, b.Y + Head, b.W - 2 * Pad, b.H - Head);
        listH = list.H;
        if (tab != Clip) { GlyphPage(c, under, list, accent); return; }
        ClipHeader(c, under);
        if (rows.Count == 0)
        {
            float after = Ux.Dust.After;
            if (after < 0.999f) { c.Push(null, after); Nothing(c, list); c.Pop(); } else Nothing(c, list);
            return;
        }
        float total = Total, max = Math.Max(0, total - list.H);
        float sc = Scroll(c, list, total);
        float at = 0; int n = -1;
        foreach (var r in rows)
        {
            float h = RowH(r), y = list.Y + 1 - sc + at + Ux.Dust.Under("clips", at);
            if (r.Item != null) n++;
            if (y + h >= list.Y && y <= list.Bottom)
            {
                if (r.Label != null) c.Text(r.Label, new Box(list.X + 4, y + 2, 200, h - 6), 12, Col.White.A(0.55f), FontWeight.SemiBold);
                else
                {
                    var card = new Box(list.X + 1, y, list.W - 9, h - Gap); int k = n;
                    Ux.Dust.Row("row:" + r.Item.Id, card, list, () => Card(c, r, k, card, list, accent), "clips", at, h);
                }
            }
            at += h;
        }
        c.Unfade();
    }

    /// <summary>The list's scrolling: its wheel, bar and faded ends (the caller ends the fade). Returns how far it's scrolled now.</summary>
    float Scroll(Canvas c, Box list, float total)
    {
        float max = Math.Max(0, total - list.H);
        top = Math.Clamp(top, 0, max);
        float sc = Ux.Place("scroll", top, SpringSpec.Scroll, 0.05);
        var z = Ux.Add("list", list, null, 0, CursorKind.Arrow);
        z.ScrollPx = Notch; z.Wheel = (d, _) => { top = Math.Clamp(top - d / 120f * Notch, 0, max); Ux.Place("scroll", top, SpringSpec.Scroll, 0.05); Redraw(); };   // off now, not a frame later
        Paint.ScrollBar(c, Ux, "list", new Box(list.X, list.Y, list.W + 5, list.H), sc, top, total, 1, v => { top = v; Redraw(); }, "scroll");
        c.FadeScroll(list, sc, max);
        return sc;
    }

    /// <summary>Icons, as in Windows' own panel; the one you're on has its name too, and the line under it slides along.</summary>
    void TabRow(Canvas c, Box b, Color4 accent)
    {
        var tabs = Tabs; float x = b.X; Box on = default;
        foreach (var t in tabs)
        {
            string id = "tab:" + t.id; bool at = t.id == tab;
            float name = c.Measure(t.name, 13, FontWeight.SemiBold).w;
            float open = Ux.Anim(id + ":open", at ? 1 : 0, SpringSpec.Snappy);
            var tb = new Box(x, b.Y, 42 + (name + 2) * open, b.H - 4);
            Ux.Add(id, tb, () => Show(t.id), Radius - Pad);
            float hv = Ux.HoverT(id), a = at ? 1 : 0.6f + 0.25f * hv;
            if (hv > 0.01f && !at) c.Fill(tb.Inset(1, 2), Col.White.A(0.07f * hv), Radius - Pad);
            if (t.drawn != null) c.Text(t.drawn, new Box(tb.X, tb.Y - 1, 42, tb.H), t.drawn.Length > 1 ? 14 : 17, Col.White.A(a), FontWeight.SemiBold, HAlign.Center);
            else c.Icon(t.icon, tb.X + 21, tb.CY, 16, Col.White.A(a));
            if (open > 0.02f)
            {
                c.ClipRect(tb);
                c.Text(t.name, new Box(tb.X + 36, tb.Y, name + 4, tb.H), 13, Col.White.A(open * open), FontWeight.SemiBold);
                c.Unclip();
            }
            if (at) on = tb;
            x = tb.Right;
        }
        float mx = Ux.Anim("tab:x", on.X + 12, SpringSpec.Snappy, 0.05), mw = Ux.Anim("tab:w", on.W - 20, SpringSpec.Snappy, 0.05);   // from the icon's left edge to the end of the name
        c.Fill(new Box(mx, b.Bottom - 4, mw, 3), accent, 1.5f);
        Ux.IconButton("close", b.Right - 15, b.Y + b.H / 2 - 2, 28, Glyph.Close, () => Closed(), null, 10.5f);
    }

    void ClipHeader(Canvas c, Box b)
    {
        bool any = History?.Items.Any(i => !Gone(i) && Pins?.IsPinned(i) != true) == true;
        if (any)
        {
            float w = c.Measure("Clear all", 12, FontWeight.SemiBold).w + 18;
            var z = new Box(b.Right - w, b.CY - 12, w, 24);
            Ux.Add("clearall", z.Inset(0, -5), ClearAll, 7);
            float hv = Ux.HoverT("clearall"), p = 1 - 0.03f * Ux.PressT("clearall");
            var d = Box.Centered(z.CX, z.CY, z.W * p, z.H * p);
            c.Fill(d, Col.White.A(0.05f + 0.07f * hv), 7); c.Stroke(d.Inset(0.5f), Col.White.A(0.12f), 6.5f, 1);
            c.Text("Clear all", d, 12, Col.White.A(0.8f + 0.2f * hv), FontWeight.SemiBold, HAlign.Center);
        }
        if (kinds.Count < 2) { c.Text("Clipboard", new Box(b.X + 4, b.Y, 200, b.H), 13, Col.White.A(0.9f), FontWeight.SemiBold); return; }
        Chips(c, b, kinds.Select(k => (k.kind, k.name)).ToList(), Math.Max(0, kinds.FindIndex(k => k.kind == kind)), i => SetKind(kinds[i].kind));
    }

    /// <summary>Words in a row, with one marker that slides, so it's seen which way Tab went.</summary>
    void Chips(Canvas c, Box b, List<(string id, string name)> chips, int at, Action<int> go)
    {
        float x = b.X, pad = 16;
        var w = chips.Select(k => c.Measure(k.name, 12, FontWeight.SemiBold).w).ToList();
        var boxes = w.Select(v => { var r = new Box(x, b.CY - 12, v + pad, 24); x += v + pad + 1; return r; }).ToList();
        float mx = Ux.Anim("chip:x", boxes[at].X, SpringSpec.Snappy, 0.05), mw = Ux.Anim("chip:w", boxes[at].W, SpringSpec.Snappy, 0.05);
        c.Fill(new Box(mx, boxes[at].Y, mw, 24), Col.White.A(0.15f), 12);
        for (int k = 0; k < chips.Count; k++)
        {
            int go1 = k; string id = "kind:" + chips[k].id;
            Ux.Add(id, boxes[k].Inset(0, -5), () => go(go1), 12);
            c.Text(chips[k].name, boxes[k], 12, Col.White.A(k == at ? 1 : 0.55f + 0.25f * Ux.HoverT(id)), FontWeight.SemiBold, HAlign.Center);
        }
    }

    /// <summary>A card's surface: each thing stands on its own, and the one the keys act on is outlined, in the accent color of the tab's line and the caret.</summary>
    void Surface(Canvas c, Box b, bool on, float hover = 0)
    {
        c.Fill(b, Col.White.A(on ? 0.11f : 0.055f + 0.03f * hover), Radius - Pad);
        if (on) c.Stroke(b.Inset(0.75f), Accent(), Radius - Pad - 0.75f, 1.5f);
        else c.Stroke(b.Inset(0.5f), Col.White.A(0.06f), Radius - Pad - 0.5f, 1);
    }

    void Card(Canvas c, ClipRow r, int n, Box b, Box list, Color4 accent)
    {
        var it = r.Item; string id = "row:" + n;
        bool on = n == sel;
        // rows scrolled half out take no clicks past the list's ends
        var hit = new Box(b.X, Math.Max(b.Y, list.Y), b.W, Math.Min(b.Bottom, list.Bottom) - Math.Max(b.Y, list.Y));
        if (hit.H > 4)
        {
            // Ctrl marks it, as in any list; with some marked, so does a click. Shift pastes it and stays for more
            var z = Ux.Add(id, hit, () => { if (CopyClick() || marks.Count > 0) ToggleMark(r); else Use(r, ClipUse.Paste, stay: StayClick()); }, Radius - Pad);
            z.Hold = () => { Select(n); look = true; lookTop = 0; Redraw(); };   // a finger: everything there is to do with it, in words
        }
        Surface(c, b, on);
        if (usedId == it.Id && clock.Now - usedAt < 0.3) { c.Fill(b, Col.White.A(0.2f * (float)(1 - (clock.Now - usedAt) / 0.3)), Radius - Pad); Redraw(); }
        float mt = Math.Clamp(Ux.Anim("marking", marks.Count > 0 ? 1 : 0, SpringSpec.Snappy), 0, 1);
        if (mt > 0.01f) { MarkRing(c, r, id, b, mt); b = new Box(b.X + 26 * mt, b.Y, b.W - 26 * mt, b.H); }
        bool link = it.Kind == "text" && ClipRows.IsLink(it.Text), color = ClipRows.IsColor(it, out var swatch);
        float ix = b.X + 20, tx = b.X + 14; bool hidden = false;
        const float side = 74;
        if (it.Kind == "image")
        {
            var pic = it.Image == null ? null : Paint.Small(c, "clip:" + it.Id, it.Image);
            var room = new Box(b.X + 8, b.Y + 8, b.W - side - 12, b.H - 16);
            if (pic != null)
            {
                // the whole picture, in its own shape: cropped to one size, two screenshots looked the same
                float pw = pic.PixelSize.Width, ph = pic.PixelSize.Height, k = Math.Min(room.W / pw, room.H / ph);
                var pb = new Box(room.X, room.Y + (room.H - ph * k) / 2, Math.Max(20, pw * k), Math.Max(12, ph * k));
                c.Image(pic, pb, 1, 5, true); c.Stroke(pb.Inset(0.5f), Col.White.A(0.12f), 4.5f, 1);
            }
            else if (it.Image != null) Paint.Skeleton(c, new Box(room.X, room.Y, 120, room.H), 5, clock.Now);
            else { c.Icon('\ueb9f', ix, b.CY, 13, Col.White.A(0.5f)); c.Text("Image", new Box(b.X + 38, b.Y, 120, b.H), 13, Col.White.A(0.9f)); }
        }
        else
        {
            if (color)
            {
                var s = Box.Centered(ix + 2, b.CY, 18, 18); tx = b.X + 42;
                c.Fill(s, swatch, 5); c.Stroke(s.Inset(0.5f), Col.White.A(0.22f), 4.5f, 1);
            }
            else if (Covered(it)) { hidden = true; tx = b.X + 38; }
            else if (link || it.Kind != "text") { c.Icon(link ? Glyph.Link : Glyph.Folder, ix + 1, b.CY, 13, Col.White.A(0.6f)); tx = b.X + 38; }
            var (l1, l2) = LinesOf(it);
            var tb = new Box(tx, b.Y, b.Right - tx - side, b.H);
            var ink = Col.White.A(on ? 1 : 0.9f);
            if (hidden)
            {
                float rest = Ux.Covered("cover:" + it.Id, byKeys ? on && moved : Ux.Over(id), new Box(tb.X - 4, b.Y + 1, tb.W + 8, b.H - 2), Words);
                Ux.CoverLock(ix + 1, b.CY, rest, 1);
            }
            else Words();
            void Words()
            {
            if (link)
            {
                // the site reads first, the rest of the address after it
                var (site, rest) = Site(l1);
                float w = Math.Min(tb.W, c.Measure(site, 13).w);
                c.Text(site, tb, 13, ink);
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
        }

        // on the right: how long ago, its number while Ctrl is held, or on the selected one its two buttons
        var end = new Box(b.Right - side, b.Y, side - 14, b.H);
        if (n < 9 && ctrl) Cap(c, (n + 1).ToString(), end.Right, end.CY, 1, right: true);
        else if (on && hit.H > 24)
        {
            bool pin = Pins != null && (r.Pin != null || ClipPins.CanPin(it));
            if (pin) Ux.IconButton(id + ":pin", b.Right - 52, b.CY, 28, r.Pin != null ? Glyph.Unpin : Glyph.Pin, () => Pin(r), r.Pin != null ? Col.White : null, 12.5f);
            Ux.IconButton(id + ":more", b.Right - 21, b.CY, 28, '\ue712', () => { Select(n, false); look = true; lookTop = 0; }, null, 13);
        }
        else
        {
            string ago = DashboardPage.Ago(it.At, DateTime.Now);
            c.Text(ago, end, 11, Col.White.A(0.45f), FontWeight.SemiBold, HAlign.Right);
            if (r.Pin != null) c.Icon(Glyph.Pin, end.Right - c.Measure(ago, 11, FontWeight.SemiBold).w - 11, end.CY, 10, Col.White.A(0.8f));
        }
    }
    internal Func<bool> StayClick = () => Native.Win32.GetKeyState(0x10) < 0, CopyClick = () => Native.Win32.CtrlHeld();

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

    /// <summary>The app it was copied in, by its icon and name, beside what it is.</summary>
    void From(Canvas c, ClipFrom app, float x, float cy, float right)
    {
        c.Text("from", new Box(x, cy - 9, 40, 18), 13, Col.White.A(0.5f)); x += c.Measure("from", 13).w + 7;
        if (app.Path != null)
        {
            // its icon comes a moment later the first time: the name keeps its place meanwhile
            if (AppIcon(c, app.Path) is { } icon) c.Image(icon, Box.Centered(x + 8, cy, 16, 16), 1, 0, true);
            else if (askedIcon != app.Path) { askedIcon = app.Path; askedAt = clock.Now; }
            bool soon = askedIcon == app.Path && clock.Now - askedAt < 1.5;
            if (soon) Redraw();
            if (soon || AppIcon(c, app.Path) != null) x += 21;   // (none for an app that's gone: no gap either)
        }
        if (right - x > 24) c.Text(app.Name, new Box(x, cy - 9, right - x, 18), 13, Col.White.A(0.85f), FontWeight.Medium);
    }
    string askedIcon; double askedAt;
    internal Func<Canvas, string, Vortice.Direct2D1.ID2D1Bitmap1> AppIcon = (c, path) => DashboardPage.AppIcon(c, path, 16);

    void LookPage(Canvas c, Box b)
    {
        var r = Row(sel); if (r?.Item == null) return;
        var it = r.Item;
        Ux.IconButton("back", b.X + 24, b.Y + 25, 28, Glyph.Back, () => { look = false; Redraw(); }, null, 12);
        float right = b.Right - 14;
        string title = ClipRows.KindOf(it) switch { ClipRows.Image => "Image", ClipRows.Link => "Link", ClipRows.Files => "Files", _ => "Text" };
        c.Text(title, new Box(b.X + 46, b.Y + 8, b.W - 60, 18), 13, Col.White, FontWeight.SemiBold);
        if (it.Kind is "text" or "image")
        {
            string l = CopyOnly ? "Copy as" : "Paste as"; float w = Ux.PillWidth(l, false, 12) - 4;
            right = b.Right - 20 - w;
            Ux.Pill("do:as", new Box(b.Right - 12 - w, b.Y + 11, w, 28), l, () => { PasteAs(); Redraw(); }, Col.White, '\0', false, 12);
        }
        c.Text(Details(it, DateTime.Now, Hour24()), new Box(b.X + 46, b.Y + 25, right - b.X - 46, 16), 11, Col.White.A(0.5f), FontWeight.Medium);
        if (it.From is { } app) From(c, app, b.X + 46 + c.Measure(title, 13, FontWeight.SemiBold).w + 8, b.Y + 17, right);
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
            float sc = Ux.Anim("look:scroll", lookTop, SpringSpec.Scroll, 0.05);
            var z = Ux.Add("look:list", v, null, 0, CursorKind.Arrow); z.ScrollPx = Notch; z.Wheel = (d, _) => LookBy(-d / 120f * Notch);
            Paint.ScrollBar(c, Ux, "look", new Box(v.X, v.Y, v.W + 13, v.H), sc, lookTop, h + 8, 1, y => { lookTop = y; Redraw(); }, "look:scroll");
            string cover = "coverlook:" + it.Id; bool hidden = Covered(it);
            float seen = Ux.AnimValue("covered:" + cover) is var got && !float.IsNaN(got) ? Math.Clamp(got, 0, 1) : 0;
            // while it's blurred, with the room the blur runs out into
            c.FadeScroll(hidden && seen < 0.995f ? new Box(v.X - 16, v.Y - 10, v.W + 32, v.H + 20) : v, sc, lookMax);
            void Words() => c.Text(s, new Box(v.X, v.Y + 2 - sc, v.W, h + 20), 13, Col.White.A(0.92f * Ux.Dust.After), FontWeight.Normal, HAlign.Left, VAlign.Top, true, moving: true);
            float rest = 1;
            Ux.Dust.Row("look", v, v, () =>
            {
                if (hidden) rest = Ux.Covered(cover, Ux.Over("look:words"), v, Words, asked: shownId == it.Id);
                else Words();
            });
            c.Unfade();
            if (hidden)
            {
                // it can be shown at once too: a click on it, Right again, or this, for a finger
                Ux.Add("look:words", v, () => { shownId = it.Id; Redraw(); }, 8, CursorKind.Arrow);
                float a = 1 - seen;
                if (a > 0.02f)
                {
                    float w = Ux.PillWidth("Show", true, 12);
                    c.Push(null, a); Ux.Pill("look:words:show", Box.Centered(v.CX, v.CY, w, 30), "Show", () => { shownId = it.Id; Redraw(); }, Col.White, Glyph.Eye, false, 12); c.Pop();
                }
            }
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
        (new[] { "Enter" }, "Paste"), (new[] { "Shift", "Enter" }, "Paste as plain text"), (new[] { "Shift", "Click" }, "Paste, and stay for more"), (new[] { "Ctrl", "Enter" }, "Copy, without pasting"),
        (new[] { "Ctrl", "1-9" }, "Paste one of the first nine"), (new[] { "Tab" }, "Next kind: text, links, images"), (new[] { "Right" }, "See all of it"),
        (new[] { "Ctrl", "E" }, "Paste it another way"), (new[] { "Shift", "\u2191\u2193" }, "Mark several, to paste together"),
        (new[] { "Ctrl", "P" }, "Pin or unpin"), (new[] { "Delete" }, "Delete"), (new[] { "Ctrl", "Z" }, "Bring back what you deleted"), (new[] { "Ctrl", "Tab" }, "Next tab: emoji, symbols"), (new[] { "Esc" }, "Clear the search, then close"),
    };

    void HelpPage(Canvas c, Box b)
    {
        Ux.IconButton("back", b.X + 24, b.Y + 25, 28, Glyph.Back, () => { help = false; Redraw(); }, null, 12);
        c.Text("Keys", new Box(b.X + 46, b.Y + 8, b.W - 60, 34), 14, Col.White, FontWeight.SemiBold);
        var keyList = tab == Clip ? Help : GlyphHelp;
        float room = b.H - 50, step = Math.Min(33, room / keyList.Length), y = b.Y + 48;
        foreach (var (keys, what) in keyList)
        {
            float x = b.X + 20;
            foreach (var k in keys) x = Cap(c, k, x, y + step / 2, 1) + 4;
            c.Text(what, new Box(b.X + 128, y, b.W - 140, step), 12.5f, Col.White.A(0.85f));
            y += step;
        }
    }

    /// <summary>One key, drawn as a key; returns where it ends (or, from the right, where it starts).</summary>
    internal static float Cap(Canvas c, string key, float x, float cy, float a, bool right = false, bool over = false)
    {
        float w = Math.Max(20, c.Measure(key, 10.5f, FontWeight.SemiBold).w + 11);
        if (right) x -= w;
        var b = new Box(x, cy - 9.5f, w, 19);
        if (over) c.Fill(b, Col.Hex(0x3a3a40), 5);   // on top of a picture
        else c.Fill(b, Col.White.A(0.13f * a), 5);
        c.Stroke(b.Inset(0.5f), Col.White.A(0.1f * a), 4.5f, 1);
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
        else if (tab != Clip) GlyphFoot(c, b, Hint);
        else if (other) { Hint("Enter", CopyOnly ? "Copy" : "Paste"); Hint("\u2190", "Back"); }
        else if (marks.Count > 0 && !look)
        {
            float from = x; Hint("Enter", $"{(CopyOnly ? "Copy" : "Paste")} {marks.Count}"); Ux.Add("together", new Box(from - 4, b.Y + 3, x - from, b.H - 6), () => UseHere(CopyOnly ? ClipUse.Copy : ClipUse.Paste), 8);
            from = x; Hint("Ctrl E", "Paste as"); Ux.Add("as", new Box(from - 4, b.Y + 3, x - from, b.H - 6), () => { PasteAs(); Redraw(); }, 8);
        }
        else if (it != null)
        {
            if (CopyOnly) Hint("Enter", "Copy, then press Ctrl+V");
            else
            {
                if (shift && !look) { Hint("Shift Click", "Paste and stay"); if (it.Kind == "text") Hint("Enter", "Plain"); }
                else
                {
                Hint("Enter", "Paste");
                if (look && it.Kind is "text" or "image") Hint("Ctrl E", "Paste as"); else if (it.Kind == "text") Hint("Shift Enter", "Plain");
                if (!look) Hint("\u2192", "See all"); else Hint("\u2190", "Back");
                }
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
