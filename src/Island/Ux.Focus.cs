using Isola.Render;
using Box = Isola.Render.Box;

namespace Isola.Island;

/// <summary>
/// Working it all from the keyboard. One control at a time has the focus, shown by an outline once a key has been used
/// (and gone again when the mouse moves). The arrows go to the nearest control that way, Tab to the next, Enter and Space
/// press it, and what a pointer over a control would bring out (its own buttons, its tooltip) comes out for the focus
/// too. It lives here, under every tab, notice and window, so a control added anywhere can be reached without a word.
/// </summary>
public sealed partial class Ux
{
    string focusId; Box focusBox; bool focusShown; float keyX, keyY;
    string layerNow; readonly List<(string layer, string back)> layers = new();
    enum Way { None, Up, Down, Left, Right, Next, Back }
    Way pending; int tries; Box pendingView;
    int reveals; double owed, framed; int stillFor;
    bool starting; int waits;   // to show it where the keyboard starts, once what's opening has been drawn

    /// <summary>The control the outline is on, or null while the mouse is what's being used.</summary>
    public string Focused => focusShown ? focusId : null;
    /// <summary>The control last used, by key or click: where the arrows start from.</summary>
    public string FocusPlace => focusId;
    /// <summary>Which part of the window a control is in: up and down stay in it (Settings' sidebar and its page).</summary>
    public Func<Zone, int> Part;
    /// <summary>A page that scrolls without a scroll area of its own (Settings'): where it shows, and what moves it on by so many DIPs.</summary>
    public (Box view, Action<float> by)? Page;
    /// <summary>Where to start when nothing has been used yet.</summary>
    public Func<string> StartAt;

    /// <summary>The focus put somewhere, its outline shown or not.</summary>
    public void FocusOn(string id, bool show = true)
    {
        focusId = id; focusShown = show && id != null; pending = Way.None; reveals = 0;
        starting = false; waits = 40;   // a tab scrolled out of its row is drawn a few frames from now
        if (Last(live, id) is { } z) { focusBox = z.Box; if (show) Reveal(z); }
        keyX = MouseX; keyY = MouseY;
        RecomputeHot(); RequestFrame();
    }
    /// <summary>The outline shown where the keyboard starts: for a shortcut that opens this to be used with keys.</summary>
    public void StartFocus()
    {
        focusId = null; focusShown = true; starting = true; waits = 60; pending = Way.None;
        keyX = MouseX; keyY = MouseY;
        RecomputeHot(); RequestFrame();
    }
    /// <summary>The control whose id starts so (a button named by its label).</summary>
    public Zone LiveZone(string start) => live.LastOrDefault(z => z.Id.StartsWith(start, StringComparison.Ordinal) && z.Click != null);
    /// <summary>The focus on the first or the last of the controls it's told to look at.</summary>
    public bool EndOf(bool last, Func<Zone, bool> among)
    {
        var all = Reachable().Where(among).ToList();
        if (all.Count == 0) return false;
        Land(last ? all.MaxBy(z => z.Box.CY) : all.MinBy(z => z.Box.CY)); return true;
    }
    /// <summary>The focus put on the first control inside a part of the window (the setting a search led to).</summary>
    public bool FocusIn(Box b, Func<Zone, bool> skip = null)
    {
        if (Reachable().Where(z => b.Contains(z.Box.CX, z.Box.CY) && skip?.Invoke(z) != true).OrderByDescending(z => z.First).FirstOrDefault() is not { } first) return false;
        FocusOn(first.Id); return true;
    }
    /// <summary>The mouse, or a finger, is being used: the outline goes, the place stays.</summary>
    public void HideFocus() { if (!focusShown) return; focusShown = starting = false; pending = Way.None; RecomputeHot(); RequestFrame(); }

    bool Lit(string id) => focusShown && focusId != null && (focusId == id || focusId.StartsWith(id + ":", StringComparison.Ordinal));

    static Zone Last(List<Zone> zones, string id)
    {
        if (id != null) for (int i = zones.Count - 1; i >= 0; i--) if (zones[i].Id == id) return zones[i];
        return null;
    }
    static int Layer(List<Zone> zones) { for (int i = zones.Count - 1; i >= 0; i--) if (zones[i].Covers) return i; return -1; }

    static bool Usable(Zone z) => (z.Click != null || z.Drag != null || z.Edit != null || z.Hold != null) && !z.Covers && !z.MouseOnly && (z.Keyed || !z.Backing && z.Cursor != CursorKind.Arrow);

    /// <summary>Nothing lies over it: a press on some part of it would reach it (or a button it holds).</summary>
    bool Open(Zone z)
    {
        if (z.KeysOnly) return true;
        // scrolled out of its list, under whatever is past the list's edge: going to it brings it back
        if (z.In is { } l && (z.Box.CY < l.Y || z.Box.CY > l.Bottom)) return true;
        foreach (float at in new[] { 0.5f, 0.12f, 0.88f })
            if (HitTest(z.Box.X + z.Box.W * at, z.Box.CY) is { } hit && (hit == z || hit.Id == z.Id || Within(hit, z))) return true;
        return false;
    }
    static bool Within(Zone inner, Zone outer) => inner != outer && (inner.Id.StartsWith(outer.Id + ":", StringComparison.Ordinal)
        || inner.Box.X >= outer.Box.X - 5 && inner.Box.Right <= outer.Box.Right + 5 && inner.Box.Y >= outer.Box.Y - 7 && inner.Box.Bottom <= outer.Box.Bottom + 7 && inner.Box.W * inner.Box.H < outer.Box.W * outer.Box.H * 0.8f);

    /// <summary>What the keys can reach now, in the order it's drawn: only what's in the topmost popup, while one is open.</summary>
    internal List<Zone> Reachable()
    {
        float slop = Slop; Slop = 0;
        var all = live.Skip(Layer(live) + 1).Where(z => Usable(z) && Open(z)).ToList();
        Slop = slop;
        return all;
    }

    static bool IsList(Zone l) => l is { Wheel: not null, Drag: null, Horizontal: false } && (l.Click == null || l.Cursor == CursorKind.Arrow);
    /// <summary>The scrolling list a control is in, if any.</summary>
    Zone ListOf(Zone z) => ListOf(live, z);
    Zone ListOf(List<Zone> zones, Zone z)
    {
        // on the page itself (the middle of the page can lie in a list that's on it)
        if (Page is { } p && z.In == p.view) return null;
        // (scrolled out of the list, it's still in it)
        float x = z.In?.CX ?? z.Box.CX, y = z.In?.CY ?? z.Box.CY;
        for (int i = zones.Count - 1; i >= 0; i--)
            if (IsList(zones[i]) && zones[i] != z && zones[i].Box.Contains(x, y)) return zones[i];
        return null;
    }
    bool InPage(Zone z) => Page is { } p && z.Box.CX >= p.view.X && z.Box.CX <= p.view.Right && Layer(live) < 0;

    // ---- keys ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// A key, for the controls: true when it did something. Not for a key a text box is typing with, except Tab and, in
    /// a box of one line, up and down, which leave it (<see cref="Leaves"/>). <paramref name="again"/>: it's being held.
    /// </summary>
    public bool FocusKey(int vk, bool ctrl, bool shift, bool again = false)
    {
        var at = focusShown ? Last(live, focusId) : null;
        switch (vk)
        {
            case 0x25 or 0x27 when at?.Adjust != null && !ctrl && (at.Arrows || shift): shifted |= shift; Adjust(at, vk == 0x27 ? 1 : -1); return true;
            case 0x26 or 0x28 or 0x25 or 0x27 when ctrl && at?.Nudge != null: at.Nudge(vk is 0x26 or 0x25 ? -1 : 1); reveals = 4; stillFor = 0; owed = 0; RequestFrame(); return true;   // the page goes along with it
            case 0xBB or 0x6B or 0xBD or 0x6D when at?.Adjust != null && !ctrl: Adjust(at, vk is 0xBB or 0x6B ? 1 : -1); return true;
            case 0x21 or 0x22 when at?.Adjust != null && at.Slides: Adjust(at, vk == 0x21 ? 5 : -5); return true;
            case 0x25 when !ctrl: return Go(Way.Left);
            case 0x27 when !ctrl: return Go(Way.Right);
            case 0x26 when !ctrl: return Go(Way.Up);
            case 0x28 when !ctrl: return Go(Way.Down);
            case 0x09 when !ctrl: return Go(shift ? Way.Back : Way.Next);
            case 0x21 or 0x22 when at != null:
                for (int i = 0; i < 6; i++) if (!Go(vk == 0x21 ? Way.Up : Way.Down) || pending != Way.None) break;
                return true;
            case 0x0D or 0x20 when !ctrl || at != null && vk == 0x0D:
                // held, it presses once: a switch flickered on and off for as long as Enter was down
                if (at != null) { if (!again) Press(at); return true; }
                // a popup with nothing in it but words
                if (Layer(live) is >= 0 and var l && Reachable().Count == 0) { if (!again) live[l].Click?.Invoke(); RequestFrame(); return true; }
                return false;
            case 0x2E when at != null && !ctrl:
                if ((at.Delete ?? Child(at)) is not { } delete) return false;
                At(at, delete); return true;
            case 0x5D or 0x79 when at?.Hold != null && (vk == 0x5D || shift): At(at, at.Hold); return true;
        }
        return false;

        // the row's own x or trash
        Action Child(Zone row) => live.LastOrDefault(z => z.Click != null && z.Id.StartsWith(row.Id + ":", StringComparison.Ordinal) && z.Id[(row.Id.Length + 1)..] is "del" or "x" or "rm" or "close")?.Click;
    }

    /// <summary>Escape's first step: what's open over the page goes, or a page within the page goes back.</summary>
    public bool BackOut()
    {
        int l = Layer(live);
        var z = l >= 0 ? live[l] : live.LastOrDefault(q => q.Back);
        if (z?.Click == null) return false;
        z.Click(); RequestFrame();
        return true;
    }
    /// <summary>The text box typing would go to: the one the focus is on, or the only one there is.</summary>
    public Zone TypesInto()
    {
        var boxes = Reachable().Where(z => z.Edit != null || z.Cursor == CursorKind.IBeam).ToList();
        return boxes.FirstOrDefault(z => z.Id == Focused) ?? (boxes.Count == 1 ? boxes[0] : null);
    }
    public void Type(Zone z) { FocusOn(z.Id, focusShown); if (z.Edit != null) z.Edit(); else At(z, z.Click); }

    /// <summary>A key that leaves the text box it's pressed in.</summary>
    public static bool Leaves(int vk, bool multiline) => vk == 0x09 || !multiline && vk is 0x26 or 0x28;

    void Adjust(Zone z, int by) { z.Adjust(by); RequestFrame(); }
    void Press(Zone z)
    {
        AnimFrom("press:" + z.Id, 0, 0, SpringSpec.Press); SetVelocity("press:" + z.Id, 9);
        if (z.Edit != null) { z.Edit(); RequestFrame(); } else if ((z.Enter ?? z.Click ?? z.Hold) is { } act) At(z, act);
    }
    /// <summary>Runs it as if the pointer were on the control: a menu it opens comes up there, not where the mouse was left.</summary>
    void At(Zone z, Action what)
    {
        (float x, float y) = (MouseX, MouseY);
        (MouseX, MouseY) = (z.Box.CX, z.Box.CY);
        try { what(); } finally { (MouseX, MouseY) = (x, y); }
        RequestFrame();
    }

    bool Go(Way way)
    {
        var all = Reachable();
        if (all.Count == 0) return Along(way) || Layer(live) >= 0;
        var from = Last(live, focusId);
        if (from != null && live.IndexOf(from) <= Layer(live)) from = null;
        if (from == null && !focusShown && Layer(live) < 0 && Last(live, StartAt?.Invoke()) is { } start) { from = start; focusId = start.Id; focusBox = start.Box; }
        // nothing used yet: the first key only shows where it is
        if (from == null && !focusShown) { Land(all.FirstOrDefault(z => z.First) ?? (way == Way.Back ? all[^1] : all[0])); return true; }
        if (from != null) focusBox = from.Box;
        var list = from == null ? null : ListOf(from);
        bool page = from != null && list == null && InPage(from);
        // up and down stay in the list while it has more that way: something past its edge can lie nearer
        var here = list == null || way is not (Way.Up or Way.Down) ? null : Pick(all.Where(z => ListOf(z) == list).ToList(), from, way);
        var to = here ?? Entered(all, from, Pick(all, from, way));
        // still in the list it came from, or not in one: there. Otherwise the list may only need scrolling
        if (list != null && way is Way.Up or Way.Down or Way.Next or Way.Back && (to == null || ListOf(to) != list))
        {
            pending = way; tries = 0; pendingView = list.Box; stillFor = 0;
            Scroll(list, way is Way.Up or Way.Back ? -list.ScrollPx : list.ScrollPx);
            RequestFrame();
            return true;
        }
        if (to == null) return Along(way) || focusShown || from != null && Show(from);
        Land(to);
        return true;

        bool Show(Zone z) { Land(z); return true; }
    }

    /// <summary>Words with nothing to press (a forecast, release notes): up and down scroll them.</summary>
    bool Along(Way way)
    {
        if (way is not (Way.Up or Way.Down)) return false;
        int layer = Layer(live);
        for (int i = live.Count - 1; i > layer; i--)
            if (IsList(live[i]) && live[i] is { Notched: false, Overflows: true } l)
            { Scroll(l, way == Way.Up ? -l.ScrollPx : l.ScrollPx); RequestFrame(); return true; }
        if (layer < 0 && Page != null) { Scroll(null, way == Way.Up ? -60 : 60); RequestFrame(); return true; }
        return false;
    }

    /// <summary>A row of tabs is come into at the one that's open, wherever along it the key pointed.</summary>
    static Zone Entered(List<Zone> all, Zone from, Zone to) =>
        to?.Group == null || to.Group == from?.Group ? to : all.FirstOrDefault(z => z.Group == to.Group && z.First) ?? to;

    void Land(Zone z)
    {
        focusId = z.Id; focusBox = z.Box; focusShown = true; pending = Way.None;
        keyX = MouseX; keyY = MouseY;
        Reveal(z);
        RecomputeHot(); RequestFrame();
    }

    /// <summary>The control <paramref name="way"/> goes to from the one focused, or null with none that way.</summary>
    Zone Pick(List<Zone> all, Zone from, Way way)
    {
        if (way is Way.Next or Way.Back)
        {
            // a row of tabs is one stop: Tab goes on to what's in the open one, and the arrows go along the row
            all = all.Where(z => z.Group == null || z.Id == from?.Id || z.Group != from?.Group && Entered(all, from, z) == z).OrderBy(z => z.TabLast).ToList();
            int i = from == null ? -1 : all.FindIndex(z => z.Id == from.Id);
            if (i < 0) i = way == Way.Next ? all.FindIndex(z => z.Box.Y >= focusBox.Y - 1) - 1 : all.FindLastIndex(z => z.Box.Y <= focusBox.Y + 1) + 1;
            return all[((way == Way.Next ? i + 1 : i - 1) % all.Count + all.Count) % all.Count];
        }
        int part = from == null || Part == null ? 0 : Part(from);
        var a = focusBox;
        Zone best = null, corner = null; float bestScore = float.MaxValue, cornerScore = float.MaxValue;
        foreach (var z in all)
        {
            if (from != null && z.Id == from.Id) continue;
            var b = z.Box;
            bool inside = from != null && Within(z, from), around = from != null && Within(from, z);
            float gap, aside, off;
            if (way is Way.Up or Way.Down)
            {
                if (inside || around || Part != null && from != null && Part(z) != part) continue;
                float mid = b.CY - a.CY;
                if (way == Way.Up) mid = -mid;
                // it has to be past the middle and not just taller: two controls side by side are neither above nor below
                if (mid < 2 || Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y) > Math.Min(a.H, b.H) * 0.5f) continue;
                gap = Math.Max(0, way == Way.Down ? b.Y - a.Bottom : a.Y - b.Bottom);
                aside = Math.Max(0, Math.Max(b.X - a.Right, a.X - b.Right)); off = Math.Abs(b.CX - a.CX);
            }
            else
            {
                if (around && way == Way.Right) continue;
                if (inside && way == Way.Left) continue;
                float mid = way == Way.Right ? b.CX - a.CX : a.CX - b.CX;
                if (!inside && !around && mid < 2) continue;
                if (!inside && !around && Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X) > Math.Min(a.W, b.W) * 0.5f) continue;
                // a tile's own buttons come after the tile beside it (Tab gets to them); a row has nothing beside it
                gap = inside ? 1000 : around ? 400 : Math.Max(0, way == Way.Right ? b.X - a.Right : a.X - b.Right);
                float share = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
                aside = Math.Max(0, -share); off = inside ? b.X - a.X : Math.Abs(b.CY - a.CY);
                bool leaves = Part != null && from != null && Part(z) != part;
                // sideways stays in its row: what only touches it (the next row, the tabs above a button) isn't beside it
                if (!leaves && share < Math.Min(a.H, b.H) * 0.3f)
                {
                    // but at the end of the row, a button off in the corner that way will do
                    if (aside <= 60 && z.Group == null && !inside && !around && gap + aside * 2 < cornerScore) { corner = z; cornerScore = gap + aside * 2; }
                    continue;
                }
                // back to the sidebar is to the section that's open; into the page is to its first row, not to what happens to be
                // chosen in it or to start further left
                if (leaves && Part(z) < part) { gap += z.First ? 1000 : 2000; aside = 0; }
                else if (leaves) { gap = 2000 + gap * 0.001f; aside = 0; off = z.Box.Y < (Page?.view.Y ?? 0) ? 9000 : z.Box.Y; }
            }
            // (a slider that ends short of the switches over it is still the next row down)
            float score = gap + aside + off * 0.08f;
            if (score < bestScore) { best = z; bestScore = score; }
        }
        return best ?? corner;
    }

    // ---- keeping it in view ----------------------------------------------------------------------------------------

    void Scroll(Zone list, float by)
    {
        if (list != null) { if (list.Notched) list.Wheel(-Math.Sign(by) * 120, false); else list.Wheel(-by * 120 / list.ScrollPx, false); }
        else Page?.by(by);
    }

    /// <summary>How far its list has to move for it to show whole, with a little of what's past it; 0 when it does.</summary>
    float Hidden(Zone z, out Zone list)
    {
        list = ListOf(z);
        Box view; float edge, top;
        if (list != null)
        {
            float room = Math.Min(10, (list.Box.H - z.Box.H) / 2), by = Past(list.Box, room, room);
            // in view in its list, or as far as the list goes: then the list itself may be past the page's edge
            if (!InPage(z) || by != 0 && list.Goes?.Invoke(-by) != false) return by;
            list = null;
        }
        if (InPage(z)) (view, edge, top) = (Page.Value.view, 64, 116);   // (enough for the page's title, and a heading under it, to come back with its first row)
        else return 0;
        return Past(view, edge, top);

        float Past(Box view, float edge, float top)
        {
            if (z.Box.Bottom > view.Bottom - edge && z.Box.Y > view.Y + top) return Math.Min(z.Box.Bottom - (view.Bottom - edge), z.Box.Y - (view.Y + top));
            if (z.Box.Y < view.Y + top && z.Box.Bottom < view.Bottom - edge) return Math.Max(z.Box.Y - (view.Y + top), z.Box.Bottom - (view.Bottom - edge));
            return 0;
        }
    }

    void Reveal(Zone z)
    {
        // the list may still be moving from the last key: only what that doesn't already cover
        float by = Hidden(z, out var list) - (float)owed;
        reveals = 4; stillFor = 0;
        if (Math.Abs(by) < 1) return;
        owed += by; Scroll(list, by);
    }

    /// <summary>After each frame: the focus follows its control as the list moves, and finds another if it went.</summary>
    void KeepFocus(List<Zone> was)
    {
        int layer = Layer(live); string top = layer < 0 ? null : live[layer].Id;
        if (top != layerNow)
        {
            int k = layers.FindIndex(l => l.layer == top);
            if (top != null && k < 0) { layers.Add((top, focusId)); focusId = null; pending = Way.None; }
            else
            {
                // closed: back to what opened it
                int keep = top == null ? 0 : k + 1;
                if (layers.Count > keep) { focusId = layers[keep].back; layers.RemoveRange(keep, layers.Count - keep); }
            }
            layerNow = top;
            // opened with a key: on what's chosen in it, or its first
            if (focusShown && focusId == null && Reachable() is { Count: > 0 } inside) Land(inside.FirstOrDefault(z => z.First) ?? inside[0]);
        }
        if (!focusShown) { owed = 0; return; }
        if (starting)
        {
            string at = layer < 0 ? StartAt?.Invoke() : null;
            var first = Last(live, at);
            // (the one it should start on isn't drawn yet: the page is still coming in)
            if (first == null && (at == null || waits < 1) && Reachable() is { Count: > 0 } any) first = any.FirstOrDefault(q => q.First) ?? any[0];
            if (first != null) { starting = false; Land(first); } else if (waits-- > 0) RequestFrame(); else { starting = false; focusShown = false; }
            return;
        }
        var z = Last(live, focusId); var before = Last(was, focusId);
        float moved = z != null && before != null ? before.Box.Y - z.Box.Y : 0;
        // (a scroll's last pixels creep: near enough still, or Up at a list's top waited for them)
        double now = Now(), dt = now > framed && now - framed < 0.1 ? now - framed : 1 / 60.0; framed = now;
        if (Math.Abs(moved) < 30 * dt) { if (++stillFor > 2) owed = 0; } else { stillFor = 0; owed -= moved; }
        if (pending != Way.None) { Pending(z); return; }
        if (z == null)
        {
            if (waits-- > 0) { RequestFrame(); return; }
            // deleted, or its page changed: what's nearest to where it was
            if (Reachable() is not { Count: > 0 } all) return;
            var a = focusBox;
            Land(all.MinBy(q => Math.Abs(q.Box.CY - a.CY) * 2 + Math.Abs(q.Box.CX - a.CX)));
            return;
        }
        focusBox = z.Box; waits = 2;
        if (reveals > 0 && stillFor > 1)
        {
            if (Math.Abs(Hidden(z, out _)) < 1) reveals = 0;
            else { int left = reveals - 1; owed = 0; Reveal(z); reveals = left; RequestFrame(); }
        }
        else if (reveals > 0) RequestFrame();
    }

    /// <summary>At the end of what a list shows: it was scrolled a little, and what comes into view is where the key goes.</summary>
    void Pending(Zone from)
    {
        var way = pending;
        bool down = way is Way.Down or Way.Next;
        if (from != null) focusBox = from.Box;
        else focusBox = new Box(focusBox.X, down ? pendingView.Y - focusBox.H : pendingView.Bottom, focusBox.W, focusBox.H);
        var all = Reachable();
        if (all.Count == 0) { pending = Way.None; return; }
        var inList = all.Where(z => pendingView.Contains(z.Box.CX, z.Box.CY) && (from == null || z.Id == from.Id || !Within(from, z))).ToList();
        var to = inList.Count == 0 ? null : way is Way.Next or Way.Back ? NextIn(inList, from, down) : Pick(inList, from, way);
        if (to != null) { Land(to); return; }
        if (stillFor < 2 && ++tries < 40) { RequestFrame(); return; }
        // the list had no more: on to what's past it
        pending = Way.None;
        if (Entered(all, from, Pick(all, from, way)) is { } past) Land(past);
    }

    static Zone NextIn(List<Zone> list, Zone from, bool down)
    {
        int i = from == null ? (down ? -1 : list.Count) : list.FindIndex(z => z.Id == from.Id);
        i += down ? 1 : -1;
        return i >= 0 && i < list.Count ? list[i] : null;
    }

    /// <summary>
    /// The outline, over everything drawn: a line just outside the control, following its corners, and kept to the list
    /// it scrolls in (the list's top and bottom only: at its sides nothing is hidden, and the line was cut there).
    /// </summary>
    public void DrawFocus(Canvas c)
    {
        if (!focusShown || Last(building, focusId) is not { } z) return;
        var b = z.Look.W > 0 ? z.Look : z.Box;
        const float Out = 2.5f, Thick = 1.75f;
        float r = Math.Min(z.LookRadius > 0 ? z.LookRadius : z.Radius, Math.Min(b.W, b.H) / 2);
        Box? clip = null;
        if (Layer(building) < 0 || building.IndexOf(z) > Layer(building))
        {
            clip = ListOf(building, z)?.Box;
        }
        if (clip is { } v) c.ClipRect(new Box(v.X - 400, v.Y - 3, v.W + 800, v.H + 6));
        c.Stroke(b.Inset(-Out), Col.White.A(0.92f), r + Out, Thick);
        if (clip != null) c.Unclip();
    }
}
