using System.Numerics;
using Isola.App;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>Where a window's live picture goes. Windows draws it, between the switcher's two layers.</summary>
/// <param name="Clip">the part of the panel it may show in (scrolled half out, only half of it shows)</param>
public readonly record struct Preview(string Key, nint Hwnd, Box At, Box Clip, float Alpha);

/// <summary>
/// What the window switcher shows and what its keys do: every open window as a live picture, the desktops above them when
/// there's more than one, and typing to find. The windows it's drawn in are <see cref="App.WindowSwitcher"/>'s, so all of
/// this is tested without one.
///
/// It's drawn in two layers with Windows' live pictures between them: under them the panel and the cards, over them the
/// titles, the outline of the one you're on, and the pictures' round corners. The selection moves at once: this is used
/// hundreds of times a day.
/// </summary>
public sealed class SwitchView
{
    public readonly Ux Ux = new();
    readonly IClock clock;
    public Action Redraw = () => { };
    public Action<OpenWindow> Chosen = _ => { }, CloseIt = _ => { };
    public Action<OpenWindow, int> Move = (_, _) => { };
    public Action<DesktopInfo> GoTo = _ => { };
    public Action NewDesktop = () => { }, Cancelled = () => { };
    /// <summary>The app's icon at a size, in DIPs; null until it's loaded.</summary>
    public Func<Canvas, OpenWindow, float, ID2D1Bitmap1> Icon = (_, _, _) => null;
    public Func<Canvas, string, ID2D1Bitmap1> Wallpaper = (_, _) => null;
    /// <summary>How many screens there are (a window can be sent to another with Shift and an arrow).</summary>
    public Func<int> Screens = () => 1;

    public SwitchView(IClock clock) { this.clock = clock; Ux.Now = () => clock.Now; Ux.RequestFrame = () => Redraw(); }

    // ---- what's in it ------------------------------------------------------------------------------------------

    List<OpenWindow> all = new(), shown = new();
    List<DesktopInfo> desktops = new();
    Func<OpenWindow, bool> here = _ => true;   // on this screen, when only this screen's are wanted
    string hereLabel;
    nint front; bool stays, ctrl;
    int sel, desk; bool onDesks;               // desk: whose windows are listed; onDesks: the arrows are on the row of desktops
    string typed = "", keys = "";              // what was typed, and the same keys as Latin letters
    readonly Dictionary<nint, double> closing = new();
    float top, listH, totalH;

    public bool Stays { get => stays; set { stays = value; Redraw(); } }
    internal OpenWindow Selected => onDesks ? null : shown.ElementAtOrDefault(sel);
    internal IReadOnlyList<OpenWindow> Shown => shown;
    internal string Typed => typed;
    internal bool OnDesktops => onDesks;
    internal DesktopInfo Desktop => desktops.ElementAtOrDefault(desk);
    /// <summary>The row of desktops: with one desktop there's nothing to go to, and room only for making another while it stays open.</summary>
    bool DeskRow => desktops.Count > 1 || stays && desktops.Count == 1 && desktops[0].Id != Guid.Empty;

    /// <summary>
    /// Opens anew. The first window is the one you're in, so the next is selected, as Alt+Tab has always done; the last
    /// one with Shift; the first when you're in none of them (the desktop).
    /// </summary>
    /// <param name="onScreen">which windows are this screen's, when only those are wanted (null: all of them)</param>
    public void Open(List<OpenWindow> windows, List<DesktopInfo> desktops, nint front, bool stays, bool back, Func<OpenWindow, bool> onScreen = null)
    {
        all = windows.ToList(); this.desktops = desktops; this.front = front; this.stays = stays; here = onScreen ?? (_ => true);
        hereLabel = onScreen != null ? "This screen" : null;
        desk = Math.Max(0, desktops.FindIndex(d => d.Current)); onDesks = false; ctrl = false;
        typed = keys = ""; closing.Clear(); top = 0; fit = null;
        Ux.Forget(""); Ux.ClearZones(); Ux.MouseInside = false;
        List();
        sel = back ? Math.Max(0, shown.Count - 1) : First();
    }

    int First() => shown.Count > 1 && shown[0].Hwnd == front && typed.Length == 0 ? 1 : 0;

    bool OnDesk(OpenWindow w, int d) => desktops.Count < 2 || (w.Desktop == Guid.Empty ? desktops[d].Current : w.Desktop == desktops[d].Id);

    void List()
    {
        shown = all.Where(w => here(w) && OnDesk(w, desk)).ToList();
        if (typed.Length > 0)
        {
            // what's typed is looked for on every desktop, and the ones that start with it come first
            shown = all.Where(w => here(w)).Select(w => (w, s: Score(w, typed, keys))).Where(x => x.s > 0).OrderByDescending(x => x.s).Select(x => x.w).ToList();
        }
        sel = Math.Clamp(sel, 0, Math.Max(0, shown.Count - 1));
    }

    /// <summary>
    /// How well a window answers what was typed: 0 not at all, 2 with a word of it (or its app's name) starting so, 1 with
    /// it somewhere. The same keys as Latin letters count too: with another alphabet's keyboard on, "chr" still finds Chrome.
    /// </summary>
    internal static int Score(OpenWindow w, string typed, string keys)
    {
        string text = DashboardPage.Fold(w.App + " " + w.Title);
        int Of(string q)
        {
            var parts = DashboardPage.Fold(q).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int worst = parts.Length > 0 ? 2 : 0;
            foreach (var part in parts)
            {
                int at = text.IndexOf(part, StringComparison.Ordinal);
                if (at < 0) return 0;
                bool starts = false;
                for (; at >= 0 && !starts; at = text.IndexOf(part, at + 1, StringComparison.Ordinal)) starts = at == 0 || !char.IsLetterOrDigit(text[at - 1]);
                if (!starts) worst = 1;
            }
            return worst;
        }
        return Math.Max(Of(typed), Of(keys));
    }

    /// <summary>Windows that closed meanwhile leave, and titles that changed are read again; the selection stays on its window.</summary>
    /// <returns>false when there's nothing left to switch to</returns>
    public bool Refresh(Func<OpenWindow, bool> still)
    {
        var was = shown.ElementAtOrDefault(sel);
        int n = all.Count;
        all.RemoveAll(w => !still(w));
        // one that was asked to close and is still here a while later is asking something itself
        foreach (var h in closing.Where(k => clock.Now - k.Value > 1.5).Select(k => k.Key).ToList()) { closing.Remove(h); Redraw(); }
        if (all.Count == n) return n > 0;
        List();
        if (was != null && shown.IndexOf(was) is >= 0 and var at) sel = at;
        Relay(); Redraw();
        return all.Count > 0;
    }

    // ---- its keys ----------------------------------------------------------------------------------------------

    /// <summary>Tab, or Shift+Tab back. Around the ends when pressed anew, not when the key is just held down: that would never stop.</summary>
    public void Step(bool back, bool repeats)
    {
        onDesks = false;
        if (shown.Count == 0) return;
        int to = sel + (back ? -1 : 1);
        if (to < 0 || to >= shown.Count) { if (repeats) return; to = (to + shown.Count) % shown.Count; }
        Select(to);
    }

    void Select(int i) { onDesks = false; sel = Math.Clamp(i, 0, Math.Max(0, shown.Count - 1)); Reveal(); Redraw(); }

    /// <summary>Alt let go, or Enter: goes to what's selected.</summary>
    public void Go()
    {
        if (onDesks) { if (desk >= desktops.Count) NewDesktop(); else if (desktops[desk].Current) Cancelled(); else GoTo(desktops[desk]); return; }
        if (Selected is { } w) Chosen(w); else if (DeskRow && typed.Length == 0 && desk < desktops.Count && !desktops[desk].Current) GoTo(desktops[desk]); else Cancelled();
    }

    /// <summary>Esc: what was typed first, then the switcher.</summary>
    public void Back() { if (typed.Length > 0) Type("", ""); else Cancelled(); }

    void Type(string text, string latin)
    {
        typed = text; keys = latin; onDesks = false; top = 0;
        if (typed.Length == 0) desk = Math.Max(0, desktops.FindIndex(d => d.Current));
        sel = 0; List(); if (typed.Length == 0) sel = First();
        Relay(); Redraw();
    }

    public void ControlHeld(bool on) { if (ctrl != on) { ctrl = on; Redraw(); } }

    public void Key(PanelKey k)
    {
        switch (k.Vk)
        {
            case 0x09: Step(k.Shift, false); return;
            case 0x1B: Back(); return;
            case 0x0D: Go(); return;
            case 0x25 or 0x27 when k.Ctrl: ToDesk(desk + (k.Vk == 0x25 ? -1 : 1), onDesks); return;
            case 0x25 or 0x27 when k.Shift && Screens() > 1: if (Selected is { } w) Move(w, k.Vk == 0x25 ? -1 : 1); return;
            case 0x25 or 0x27 when onDesks: ToDesk(desk + (k.Vk == 0x25 ? -1 : 1), true); return;
            case 0x25 or 0x27: Step(k.Vk == 0x25, false); return;
            case 0x26 or 0x28: Vertical(k.Vk == 0x28 ? 1 : -1); return;
            case 0x24: Select(0); return;
            case 0x23: Select(shown.Count - 1); return;
            case 0x2E: AskToClose(Selected); return;
            case 0x08: if (typed.Length > 0) Type(k.Ctrl ? "" : typed[..^1], k.Ctrl || keys.Length == 0 ? "" : keys[..^1]); return;
        }
        if (k.Ctrl) { if (k.Vk is >= '1' and <= '9' && k.Vk - '1' < shown.Count) { Select(k.Vk - '1'); Go(); } return; }
        if (string.IsNullOrEmpty(k.Text) || char.IsControl(k.Text[0]) || k.Text == " " && typed.Length == 0 || typed.Length > 60) return;
        Type(typed + k.Text, keys + (k.Vk is >= 'A' and <= 'Z' or >= '0' and <= '9' or 0x20 ? ((char)k.Vk).ToString() : k.Text));
    }

    void AskToClose(OpenWindow w)
    {
        if (w == null || closing.ContainsKey(w.Hwnd)) return;
        closing[w.Hwnd] = clock.Now; CloseIt(w); Redraw();
    }

    /// <summary>Up and Down: the picture nearest above or below, and the desktops over the first row.</summary>
    void Vertical(int by)
    {
        if (onDesks) { if (by > 0) { onDesks = false; if (desk >= desktops.Count) ToDesk(desktops.Count - 1, false); Redraw(); } return; }
        var f = fit; if (f == null || shown.Count == 0) { if (by < 0 && DeskRow && typed.Length == 0) { onDesks = true; Redraw(); } return; }
        var at = f.Tiles[Math.Min(sel, f.Tiles.Count - 1)];
        int best = -1; float far = float.MaxValue;
        float row = by > 0 ? f.Tiles.Where(t => t.Y > at.Y + 1).Select(t => t.Y).DefaultIfEmpty(-1).Min() : f.Tiles.Where(t => t.Y < at.Y - 1).Select(t => t.Y).DefaultIfEmpty(-1).Max();
        if (row < 0) { if (by < 0 && DeskRow && typed.Length == 0) { onDesks = true; Redraw(); } return; }
        for (int i = 0; i < f.Tiles.Count; i++) if (Math.Abs(f.Tiles[i].Y - row) < 1 && Math.Abs(f.Tiles[i].CX - at.CX) < far) { far = Math.Abs(f.Tiles[i].CX - at.CX); best = i; }
        Select(best);
    }

    /// <summary>Another desktop's windows, without going there yet.</summary>
    void ToDesk(int d, bool onRow)
    {
        if (!DeskRow || typed.Length > 0) return;
        int last = desktops.Count - 1 + (onRow && stays ? 1 : 0);   // the one that makes a new desktop
        d = Math.Clamp(d, 0, last);
        onDesks = onRow; desk = d; top = 0;
        if (d < desktops.Count) { sel = 0; List(); sel = desktops[d].Current ? First() : 0; Relay(); }
        Redraw();
    }

    // ---- where things go ---------------------------------------------------------------------------------------

    public const float Radius = 26, Pad = 12, TileRadius = Radius - Pad, In = 6, PicRadius = TileRadius - In, Gap = 8;
    const float Bar = 34, Head = 28, DeskW = 148, DeskPic = 78, DeskH = DeskPic + 2 * In + 20, DeskGap = 16, Least = 84;

    /// <summary>Every card's place, from the top left of the list, and how tall their pictures came out.</summary>
    internal sealed record Fitted(List<Box> Tiles, float Pic, float W, float H);
    Fitted fit; float picMax, wide; Vector2 room;

    /// <summary>
    /// Rows of cards, each as wide as its window's shape asks, the pictures as tall as they can be with all of them in
    /// sight; from the smallest on they scroll instead.
    /// </summary>
    internal static Fitted Fit(IReadOnlyList<float> shapes, float width, float height, float tallest)
    {
        for (float pic = tallest; ; pic -= 4)
        {
            bool last = pic - 4 < Least;
            var rows = new List<List<float>> { new() }; float x = 0;
            foreach (float s in shapes)
            {
                float w = Math.Min(width, TileW(s, pic));
                if (rows[^1].Count > 0 && x + Gap + w > width) { rows.Add(new()); x = 0; }
                x += (rows[^1].Count > 0 ? Gap : 0) + w; rows[^1].Add(w);
            }
            float th = Head + pic + In, h = rows.Count * th + (rows.Count - 1) * Gap;
            if (h > height && !last) continue;
            float most = rows.Max(r => r.Sum() + Gap * Math.Max(0, r.Count - 1));
            var tiles = new List<Box>(); float y = 0;
            foreach (var r in rows)
            {
                float rx = (most - (r.Sum() + Gap * Math.Max(0, r.Count - 1))) / 2;   // each row in the middle, as Windows has them
                foreach (float w in r) { tiles.Add(new Box(rx, y, w, th)); rx += w + Gap; }
                y += th + Gap;
            }
            return new Fitted(tiles, pic, most, h);
        }
    }

    static float TileW(float shape, float pic) => Math.Clamp(pic * shape, Math.Max(112, pic * 0.7f), pic * 2.2f) + 2 * In;

    /// <summary>
    /// The panel's size for what it opened with, on a screen with this much room; it keeps it while it's open, whichever
    /// desktop is looked at and whatever is typed, so nothing jumps under the eye.
    /// </summary>
    public (float w, float h) Size(float roomW, float roomH)
    {
        float inW = MathF.Floor(roomW * 0.92f) - 2 * Pad, inH = MathF.Floor(roomH * 0.86f) - 2 * Pad - Bar - (DeskRow ? DeskH + DeskGap : 0);
        picMax = Math.Clamp(roomH * 0.2f, 130, 230); room = new(inW, inH);
        float w = 0, h = Head + picMax + In;
        var lists = desktops.Count < 2 ? new List<List<OpenWindow>> { shown } : Enumerable.Range(0, desktops.Count).Select(d => all.Where(x => here(x) && OnDesk(x, d)).ToList()).ToList();
        bool one = true;
        foreach (var l in lists)
        {
            if (l.Count == 0) continue;
            var f = Fit(l.Select(x => x.Aspect).ToList(), inW, inH, picMax);
            w = Math.Max(w, f.W); h = one ? f.H : Math.Max(h, f.H); one = false;
        }
        if (DeskRow) w = Math.Max(w, Math.Min(inW, (desktops.Count + (stays ? 1 : 0)) * (DeskW + Gap) - Gap));
        wide = Math.Clamp(w, 360, inW); listH = Math.Min(h, inH);
        Relay();
        return (wide + 2 * Pad, listH + 2 * Pad + Bar + (DeskRow ? DeskH + DeskGap : 0));
    }

    void Relay()
    {
        if (picMax <= 0) return;
        fit = shown.Count == 0 ? null : Fit(shown.Select(x => x.Aspect).ToList(), wide, listH, picMax);
        totalH = fit?.H ?? 0;
        top = Math.Clamp(top, 0, Math.Max(0, totalH - listH));
        Reveal();
    }

    void Reveal()
    {
        if (fit == null || sel >= fit.Tiles.Count) return;
        var t = fit.Tiles[sel];
        if (t.Y < top) top = t.Y; else if (t.Bottom > top + listH) top = t.Bottom - listH;
        top = Math.Clamp(top, 0, Math.Max(0, totalH - listH));
    }

    Box ListIn(Box b) => new(b.X + Pad, b.Bottom - Pad - listH, b.W - 2 * Pad, listH);
    Box DesksIn(Box b) => new(b.X + Pad, b.Y + Pad + Bar, b.W - 2 * Pad, DeskH);

    /// <summary>The cards on the screen now: their window, their place, and the picture's.</summary>
    IEnumerable<(OpenWindow w, int n, Box tile, Box pic)> Cards(Box b)
    {
        if (fit == null) yield break;
        var list = ListIn(b);
        float x = list.X + (list.W - fit.W) / 2, y = list.Y + Math.Max(0, (listH - totalH) / 2) - top;
        for (int i = 0; i < fit.Tiles.Count && i < shown.Count; i++)
        {
            var t = fit.Tiles[i].Offset(x, y);
            if (t.Bottom <= list.Y || t.Y >= list.Bottom) continue;
            yield return (shown[i], i, t, Inside(new Box(t.X + In, t.Y + Head, t.W - 2 * In, t.H - Head - In), shown[i].Aspect));
        }
    }

    /// <summary>The biggest box of a shape inside another, in its middle.</summary>
    static Box Inside(Box b, float shape)
    {
        float w = Math.Min(b.W, b.H * shape), h = w / shape;
        return new Box(b.X + (b.W - w) / 2, b.Y + (b.H - h) / 2, w, h);
    }

    IEnumerable<(DesktopInfo d, int n, Box card, Box pic)> DeskCards(Box b)
    {
        if (!DeskRow) yield break;
        var row = DesksIn(b); int count = desktops.Count + (stays ? 1 : 0);
        float w = Math.Min(DeskW, (row.W - (count - 1) * Gap) / count), x = row.X + (row.W - count * (w + Gap) + Gap) / 2;
        for (int i = 0; i < count; i++, x += w + Gap)
        {
            var card = new Box(x, row.Y, w, DeskH);
            yield return (desktops.ElementAtOrDefault(i), i, card, new Box(card.X + In, card.Y + In, w - 2 * In, DeskPic));
        }
    }

    /// <summary>The live pictures wanted from Windows, the ones to draw first coming first.</summary>
    /// <param name="screen">the screen the panel is on: the desktops' small pictures show it</param>
    public List<Preview> Previews(Box b, RECT screen, float alpha)
    {
        var l = new List<Preview>();
        if (screen.Width > 0 && desktops.Count > 1)
            foreach (var (d, n, _, pic) in DeskCards(b))
            {
                if (d == null) continue;
                float k = Math.Max(pic.W / screen.Width, pic.H / screen.Height);
                float ox = pic.CX - screen.Width * k / 2, oy = pic.CY - screen.Height * k / 2;
                foreach (var w in all.Where(w => !w.Minimized && OnDesk(w, n) && w.Rect.Intersects(screen)).Take(8).Reverse())
                    l.Add(new Preview($"d{n}:{w.Hwnd}", w.Hwnd, new Box(ox + (w.Rect.Left - screen.Left) * k, oy + (w.Rect.Top - screen.Top) * k, w.Rect.Width * k, w.Rect.Height * k), pic, alpha));
            }
        var list = ListIn(b);
        foreach (var (w, _, _, pic) in Cards(b)) l.Add(new Preview("w:" + w.Hwnd, w.Hwnd, pic, list, alpha * (closing.ContainsKey(w.Hwnd) ? 0.35f : 1)));
        return l;
    }

    // ---- drawing -----------------------------------------------------------------------------------------------

    static readonly Color4 Card = Col.Hex(0x2a2a2f);
    static Color4 Panel(bool glass) => Col.Hex(0x1c1c20, glass ? 0.62f : 1);

    /// <summary>What the lower layer depends on: drawn again only when it changes.</summary>
    public string UnderKey(Box b, bool glass, float a) => $"{b} {glass} {a:0.00} {top:0.0} {desk} {pictures} {string.Join(',', shown.Select(w => w.Hwnd))} {fit?.Pic} {all.Count}";
    int pictures;   // goes up as an icon or wallpaper arrives

    /// <summary>Under the live pictures: the panel, the cards, and each app's icon where a picture may not come.</summary>
    public void DrawUnder(Canvas c, Box b, bool glass)
    {
        c.Fill(b, Panel(glass), Radius);
        foreach (var (d, _, card, pic) in DeskCards(b))
        {
            c.Fill(card, Card, TileRadius);
            if (d == null) continue;
            if (Wallpaper(c, d.Wallpaper) is { } wall)
            {
                float pw = wall.PixelSize.Width, ph = wall.PixelSize.Height, k = Math.Max(pic.W / pw, pic.H / ph);
                c.ClipRect(pic); c.Image(wall, Box.Centered(pic.CX, pic.CY, pw * k, ph * k), 1, 0, true); c.Unclip();
            }
            else c.Fill(pic, Col.Hex(0x3b4454), 0);
        }
        var list = ListIn(b);
        c.ClipRect(list);
        foreach (var (w, _, tile, pic) in Cards(b))
        {
            c.Fill(tile, Card, TileRadius);
            c.Fill(pic, Col.White.A(0.05f), PicRadius);
            float s = Math.Min(48, pic.H * 0.4f);
            if (Icon(c, w, 48) is { } icon) c.Image(icon, Box.Centered(pic.CX, pic.CY, s, s), 1, 0, true);
        }
        c.Unclip();
    }

    /// <summary>Over the live pictures: their round corners, the titles, the outline, the field and the desktops' names.</summary>
    public void DrawOver(Canvas c, Box b, bool animate)
    {
        Ux.BeginFrame(c); Ux.ReduceMotion = !animate;
        Ux.Add("panel", b, () => { }, Radius, CursorKind.Arrow).Backing = true;
        c.Stroke(b.Inset(0.5f), Col.White.A(0.12f), Radius - 0.5f, 1);
        TopBar(c, new Box(b.X + Pad, b.Y + Pad, b.W - 2 * Pad, Bar));
        foreach (var (d, n, card, pic) in DeskCards(b)) DeskCard(c, d, n, card, pic);

        var list = ListIn(b);
        if (shown.Count == 0)
            c.Text(typed.Length > 0 ? "No window by that name" : DeskRow ? "Nothing open on this desktop" : "Nothing open", list, 14, Col.White.A(0.55f), FontWeight.Normal, HAlign.Center);
        var z = Ux.Add("list", list, null, 0, CursorKind.Arrow);
        float max = Math.Max(0, totalH - listH);
        z.ScrollPx = 90; z.Wheel = (d, _) => { top = Math.Clamp(top - d / 120f * 90, 0, max); Redraw(); };
        if (max > 0) c.ClipRect(list);
        foreach (var (w, n, tile, pic) in Cards(b)) WindowCard(c, w, n, tile, pic, list);
        if (max > 0)
        {
            // more above or below: it goes under the panel's own color, as Windows' pictures can't be faded at an edge
            Edge(c, new Box(list.X, list.Y - 1, list.W, 22), Math.Min(1, top / 22), true);
            Edge(c, new Box(list.X, list.Bottom - 22, list.W, 23), Math.Min(1, (max - top) / 22), false);
            c.Unclip();
        }
        Ux.EndFrame();
    }

    static void Edge(Canvas c, Box b, float a, bool above)
    {
        if (a <= 0.01f) return;
        var solid = Panel(false);
        using var g = c.Linear(new Vector2(0, above ? b.Y : b.Bottom), new Vector2(0, above ? b.Bottom : b.Y), (0, solid.A(a)), (0.5f, solid.A(a * 0.55f)), (1, solid.A(0)));
        c.C.FillRectangle(b.Raw, g);
    }

    void TopBar(Canvas c, Box b)
    {
        // typing is always looked for: the field says so, and takes no click to start
        bool any = typed.Length > 0;
        c.Icon(Glyph.Search, b.X + 14, b.Y + 13, 12.5f, Col.White.A(any ? 0.8f : 0.45f));
        var words = new Box(b.X + 32, b.Y, b.W - 140, 26);
        if (any)
        {
            c.Text(typed, words, 13.5f, Col.White);
            float w = Math.Min(words.W, c.Measure(typed.Replace(' ', '\u00a0'), 13.5f).w);
            bool rtl = Canvas.IsRtl(typed);
            c.Fill(new Box(rtl ? words.X : words.X + w + 1.5f, words.CY - 8, 1.5f, 16), Col.White.A(0.85f), 0);
        }
        else c.Text("Type to find a window", words, 13.5f, Col.White.A(0.45f));
        float right = b.Right - 6;
        if (stays) { Ux.IconButton("close", right - 9, b.Y + 13, 26, Glyph.Close, () => Cancelled(), null, 10); right -= 34; }
        if (hereLabel != null) c.Text(hereLabel, new Box(right - 120, b.Y, 120, 26), 12, Col.White.A(0.55f), FontWeight.SemiBold, HAlign.Right);
    }

    /// <summary>Rounds a live picture's corners: Windows draws it square, so the card is drawn back over them.</summary>
    static void Corners(Canvas c, Box pic, float r)
    {
        var o = pic.Inset(-1);
        using var square = Gfx.D2DFactory.CreateRectangleGeometry(o.Raw);
        using var round = Gfx.D2DFactory.CreateRoundedRectangleGeometry(new RoundedRectangle(pic.Raw, r, r));
        using var both = Gfx.D2DFactory.CreateGeometryGroup(FillMode.Alternate, new ID2D1Geometry[] { square, round });
        c.C.FillGeometry(both, c.Brush(Card));
        c.Stroke(pic.Inset(0.5f), Col.White.A(0.08f), r - 0.5f, 1);
    }

    /// <summary>A live window reaching past its desktop's small picture is cut by Windows to the picture; only the corners are left to round.</summary>
    void DeskCard(Canvas c, DesktopInfo d, int n, Box card, Box pic)
    {
        string id = "desk:" + n;
        bool looked = n == desk && typed.Length == 0, on = looked && onDesks;
        Ux.Add(id, card, () => { if (d == null) NewDesktop(); else if (d.Current) { ToDesk(n, false); } else GoTo(d); }, TileRadius);
        float hv = Ux.HoverT(id);
        var name = new Box(card.X + 6, pic.Bottom + 3, card.W - 12, 20);
        if (d == null)
        {
            c.Icon('\ue710', pic.CX, pic.CY + 4, 18, Col.White.A(0.65f + 0.35f * hv));
            c.Text("New desktop", name, 12, Col.White.A(0.65f + 0.35f * hv), FontWeight.SemiBold, HAlign.Center);
        }
        else
        {
            Corners(c, pic, PicRadius);
            c.Text(d.Name, name, 12, Col.White.A(looked ? 1 : 0.6f + 0.3f * hv), FontWeight.SemiBold, HAlign.Center);
        }
        if (on) c.Stroke(card.Inset(1), Col.White.A(0.95f), TileRadius - 1, 2);
        else if (looked) c.Stroke(card.Inset(0.75f), Col.White.A(0.35f), TileRadius - 0.75f, 1.5f);
        else if (hv > 0.01f) c.Stroke(card.Inset(0.5f), Col.White.A(0.22f * hv), TileRadius - 0.5f, 1);
    }

    void WindowCard(Canvas c, OpenWindow w, int n, Box t, Box pic, Box list)
    {
        string id = "win:" + w.Hwnd;
        bool on = n == sel && !onDesks, going = closing.ContainsKey(w.Hwnd);
        var hit = new Box(t.X, Math.Max(t.Y, list.Y), t.W, Math.Min(t.Bottom, list.Bottom) - Math.Max(t.Y, list.Y));
        if (hit.H > 4) Ux.Add(id, hit, () => Chosen(w), TileRadius);
        float hv = Ux.HoverT(id), a = going ? 0.4f : 1;
        Corners(c, pic, PicRadius);
        float x = t.X + In + 3, cy = t.Y + Head / 2 + 1;
        if (Icon(c, w, 16) is { } icon) c.Image(icon, Box.Centered(x + 8, cy, 16, 16), a, 0, true);
        bool x2 = (on || hv > 0.3f) && !going && hit.H > Head;
        var title = new Box(x + 23, t.Y + 1, t.Right - In - (x + 23) - (x2 ? 24 : 2), Head);
        c.Text(w.Name, title, 12.5f, Col.White.A((on ? 1 : 0.72f + 0.2f * hv) * a), on ? FontWeight.SemiBold : FontWeight.Normal);
        if (x2) Ux.IconButton(id + ":x", t.Right - In - 10, cy, 22, Glyph.Close, () => AskToClose(w), null, 9);
        if (ctrl && n < 9) Number(c, n + 1, pic);
        if (on) c.Stroke(t.Inset(1), Col.White.A(0.95f), TileRadius - 1, 2);
        else c.Stroke(t.Inset(0.5f), Col.White.A(0.06f + 0.16f * hv), TileRadius - 0.5f, 1);
    }

    static void Number(Canvas c, int n, Box pic)
    {
        var b = new Box(pic.X + 7, pic.Y + 7, 24, 24);
        c.Fill(b, Col.Hex(0x1c1c20, 0.92f), 7); c.Stroke(b.Inset(0.5f), Col.White.A(0.25f), 6.5f, 1);
        c.Text(n.ToString(), b, 13, Col.White, FontWeight.SemiBold, HAlign.Center);
    }

    /// <summary>The windows open on a desktop, the last used first.</summary>
    public IEnumerable<OpenWindow> On(DesktopInfo d) => desktops.IndexOf(d) is >= 0 and var n ? all.Where(w => OnDesk(w, n)) : [];
    /// <summary>A window changed its shape or its screen.</summary>
    public void Reshaped() { var was = Selected; List(); if (was != null && shown.IndexOf(was) is >= 0 and var at) sel = at; Relay(); Redraw(); }

    /// <summary>An icon or a wallpaper came in.</summary>
    public void PictureCame() { pictures++; Redraw(); }

    /// <summary>The window whose card is at a point, for dragging it and for the middle button.</summary>
    public OpenWindow At(Box b, float x, float y) => ListIn(b).Contains(x, y) ? Cards(b).Where(k => k.tile.Contains(x, y)).Select(k => k.w).FirstOrDefault() : null;
    public Box PictureOf(Box b, OpenWindow w) => Cards(b).Where(k => k.w == w).Select(k => k.pic).FirstOrDefault();
    public void MiddleClick(Box b, float x, float y) => AskToClose(At(b, x, y));
    internal Fitted FitForTest => fit;
}
