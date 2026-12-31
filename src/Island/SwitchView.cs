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
public readonly record struct Preview(string Key, OpenWindow Of, Box At, Box Clip, float Alpha);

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
    /// <summary>Whether Windows has a live picture of a window: its card gets no icon then. The pictures fade in with the panel, and every app's icon flashed through them.</summary>
    public Func<nint, bool> Pictured = _ => false;
    /// <summary>All of it is in and solid: the icons go under the pictures too, for a window Windows says it has a picture of and then shows nothing for.</summary>
    public bool IconsUnder;
    public Func<Color4> Accent = () => Col.Hex(0x4aa3ff);
    public Func<bool> ShiftHeld = () => false;

    public SwitchView(IClock clock) { this.clock = clock; box = Box0(); Ux.Now = () => clock.Now; Ux.RequestFrame = () => Redraw(); }

    // ---- what's in it ------------------------------------------------------------------------------------------

    List<OpenWindow> all = new(), shown = new();
    List<DesktopInfo> desktops = new();
    Func<OpenWindow, bool> here = _ => true;   // on this screen, when only this screen's are wanted
    string hereLabel;
    nint front; bool stays, ctrl;
    int sel, desk; bool onDesks;               // desk: whose windows are listed; onDesks: the arrows are on the row of desktops
    TextBox box; string typed => box.Text;     // what was typed
    string keys = "", was = "", latin;         // the same keys as Latin letters; what it said before; and the key going in now
    readonly Dictionary<nint, double> closing = new();
    float top, listH, totalH;
    /// <summary>Where the list is drawn on its way to <see cref="top"/>: the wheel glides there, the keys go at once.</summary>
    float Rolled => gliding ? glide : top;
    float glide; bool gliding;
    internal (float drawn, float to) TopForTest => (Rolled, top);

    public bool Stays { get => stays; set { stays = value; Redraw(); } }
    internal OpenWindow Selected => onDesks ? null : shown.ElementAtOrDefault(sel);
    internal IReadOnlyList<OpenWindow> Shown => shown;
    internal string Typed => typed;
    internal IReadOnlyList<nint> Marked => marks;
    internal bool Helping => help;
    /// <summary>Which app a window is of, the same for all of its windows.</summary>
    public Func<OpenWindow, string> AppOf = w => w.App;
    /// <summary>Several windows, to share the screen; the keyboard goes to the second.</summary>
    public Action<List<OpenWindow>, OpenWindow> Together = (_, _) => { };
    /// <summary>Kept on top or no more, and put away or brought back: each says how it is after.</summary>
    public Func<OpenWindow, bool> KeepOnTop = w => w.OnTop, PutAway = w => w.Minimized;
    readonly List<nint> marks = new();     // to go side by side, in this order
    string only;                           // one app's windows
    // kept at the front of the list, in this order, for as long as each is open (Windows gives a closed one's number out again)
    readonly List<(nint h, uint pid)> pins = new();
    internal const int MostPins = 3;
    readonly Dictionary<nint, Vector2> moved = new(); float moveT = 1;   // where the cards come from as one is pinned
    string said; double saidUntil;
    bool help;

    internal bool OnDesktops => onDesks;
    internal DesktopInfo Desktop => desktops.ElementAtOrDefault(desk);
    /// <summary>The row of desktops, for those who use them: with one there's nothing to go to, and the row would only be in the way.</summary>
    bool DeskRow => desktops.Count > 1;

    /// <summary>One window is picked, for one place: nothing is marked to share the screen.</summary>
    public bool One;

    /// <summary>
    /// Opens anew. The first window is the one you're in, so the next is selected, as Alt+Tab has always done; the last
    /// one with Shift; the first when you're in none of them (the desktop).
    /// </summary>
    /// <param name="onScreen">which windows are one screen's, when only those are wanted (null: all of them)</param>
    /// <param name="screen">what that screen is called</param>
    public void Open(List<OpenWindow> windows, List<DesktopInfo> desktops, nint front, bool stays, bool back, Func<OpenWindow, bool> onScreen = null, bool app = false, string screen = "This screen", double? pressed = null)
    {
        all = windows.ToList(); PinsStill();
        here = onScreen ?? (_ => true);
        inRow = !stays && !app && tapped && front == wentTo && (pressed ?? clock.Now) - wentAt < InARow && all.Any(w => Pinned(w) && here(w));
        tapped = false; handled = false;
        // the cards stay where they are while it's pressed again and again
        if (inRow) all = OpenWindows.InOrder(all, order, w => w.Hwnd, _ => false); else order = all.Select(w => w.Hwnd).ToList();
        moved.Clear(); said = null; this.desktops = desktops; this.front = front; this.stays = stays; One = false;
        hereLabel = onScreen != null ? screen : null;
        marks.Clear(); help = false; only = null;
        // the app you're in; or on the desktop, the one you were in last
        if (app && (all.Find(w => w.Hwnd == front) ?? all.FirstOrDefault()) is { } mine) only = AppOf(mine);
        desk = Math.Max(0, desktops.FindIndex(d => d.Current)); onDesks = false; ctrl = false;
        box = Box0(); keys = was = ""; closing.Clear(); top = 0; gliding = false; fit = null;
        Ux.Forget(""); Ux.ClearZones(); Ux.MouseInside = false;
        List();
        sel = First(back); startedOn = Selected?.Hwnd ?? 0;
    }

    /// <summary>
    /// Where Alt+Tab starts: the window you were in before this one, wherever it's listed, pinned or not, so one press goes
    /// there and the next comes back. Pressed again right away with windows pinned, it's the next card along instead, as with
    /// Alt held and Tab pressed again: there and back, it swapped two of them for good and the third never had its turn.
    /// (For a while it went on from a pinned window however long you'd been in it, and there was no going back to where you were.)
    /// </summary>
    int First(bool back = false)
    {
        if (shown.Count == 0 || typed.Length > 0) return 0;
        if (inRow && shown.FindIndex(w => w.Hwnd == front) is >= 0 and var i) return (i + (back ? -1 : 1) + shown.Count) % shown.Count;
        if (back) return shown.Count - 1;
        var last = all.Where(shown.Contains).Take(2).ToList();
        return shown.IndexOf(last[^1].Hwnd == front || last[0].Hwnd != front ? last[0] : last[^1]);
    }

    // ---- press after press ---------------------------------------------------------------------------------------

    /// <summary>
    /// Pressed again within this long of arriving, it goes on along the list: about what tapping takes, and less than looking
    /// at a window does. In seconds.
    /// </summary>
    internal const double InARow = 1.0;
    List<nint> order = new();              // by last use, as it was at the first press of a row
    bool inRow, tapped, handled; nint wentTo, startedOn; double wentAt;

    /// <summary>
    /// By last use as it was before the switcher went anywhere: a window only passed through, press after press, wasn't
    /// used, no more than a card Tab went over. So after a row, one press goes back to where it began.
    /// </summary>
    internal IReadOnlyList<nint> Before => order;

    /// <summary>For the log: which card it went to and why, without saying what's in it.</summary>
    internal string Why(OpenWindow w) => $"card {shown.IndexOf(w) + 1} of {shown.Count}, {shown.Count(Pinned)} pinned{(Pinned(w) ? ", this one too" : "")}, " + (w.Hwnd != startedOn || handled ? "picked" : inRow ? "the next in a row" : "the one before");

    void Choose(OpenWindow w)
    {
        wentTo = w.Hwnd; wentAt = clock.Now; tapped = !handled && w.Hwnd == startedOn;
        Chosen(w);
    }

    // ---- pinned ones ---------------------------------------------------------------------------------------------

    bool Pinned(OpenWindow w) => pins.Contains((w.Hwnd, w.Pid));
    /// <summary>The pinned ones first, in the order they were pinned; the rest by when they were last used, as they come.</summary>
    List<OpenWindow> Ordered(IEnumerable<OpenWindow> l) => l.OrderBy(w => pins.IndexOf((w.Hwnd, w.Pid)) is >= 0 and var i ? i : MostPins).ToList();
    /// <summary>A pin is the window's, and goes with it: opened again later, an app's window is a new one.</summary>
    void PinsStill() => pins.RemoveAll(p => !all.Any(w => w.Hwnd == p.h && w.Pid == p.pid));

    /// <summary>Pins a window to the front of the list, or lets it go back to its place. The cards slide to where they go; the selection stays on its window.</summary>
    void Pin(OpenWindow w)
    {
        if (w == null) return;
        if (!pins.Remove((w.Hwnd, w.Pid)))
        {
            if (pins.Count >= MostPins)
            {
                said = $"Only {MostPins} windows can be pinned"; saidUntil = clock.Now + 2.4; Ui.After(2.45, () => Redraw());
                Ux.Kick("pin:no:" + w.Hwnd, 220); Redraw(); return;
            }
            pins.Add((w.Hwnd, w.Pid));
        }
        var on = shown.ElementAtOrDefault(sel); var from = Places(); float at = top;
        List(); if (on != null && shown.IndexOf(on) is >= 0 and var i) sel = i;
        Relay(); top = Math.Clamp(at, 0, Math.Max(0, totalH - listH));   // the list isn't scrolled away under the pointer
        var to = Places(false); moved.Clear();
        foreach (var (h, p) in from) if (to.TryGetValue(h, out var q) && Vector2.Distance(p, q) > 0.5f) moved[h] = p - q;
        moveT = 0; Ux.Forget("pins:move"); Redraw();
    }

    Vector2 Off(nint h) => moveT < 1 && moved.TryGetValue(h, out var o) ? o * (1 - moveT) : default;
    /// <summary>Where each card is in the list, on its way or not.</summary>
    Dictionary<nint, Vector2> Places(bool now = true)
    {
        var l = new Dictionary<nint, Vector2>();
        for (int i = 0; fit != null && i < shown.Count && i < fit.Tiles.Count; i++) l[shown[i].Hwnd] = new Vector2(fit.Tiles[i].X + (wide - fit.W) / 2, fit.Tiles[i].Y) + (now ? Off(shown[i].Hwnd) : default);
        return l;
    }

    bool OnDesk(OpenWindow w, int d) => desktops.Count < 2 || (w.Desktop == Guid.Empty ? desktops[d].Current : w.Desktop == desktops[d].Id);

    bool Mine(OpenWindow w) => only == null || AppOf(w) == only;

    void List()
    {
        shown = Ordered(all.Where(w => here(w) && OnDesk(w, desk) && Mine(w)));
        if (typed.Length > 0)
        {
            // what's typed is looked for on every desktop, and the ones that start with it come first
            shown = all.Where(w => here(w) && Mine(w)).Select(w => (w, s: Score(w, typed, keys))).Where(x => x.s > 0).OrderByDescending(x => x.s).Select(x => x.w).ToList();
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
        marks.RemoveAll(h => all.All(w => w.Hwnd != h));
        // one that was asked to close and is still here a while later is asking something itself
        foreach (var h in closing.Where(k => clock.Now - k.Value > 1.5).Select(k => k.Key).ToList()) { closing.Remove(h); Redraw(); }
        if (all.Count == n) return n > 0;
        PinsStill(); List();
        if (was != null && shown.IndexOf(was) is >= 0 and var at) sel = at;
        Relay(); Redraw();
        return all.Count > 0;
    }

    // ---- its keys ----------------------------------------------------------------------------------------------

    /// <summary>Tab, or Shift+Tab back. Around the ends, held down too: as Windows' own goes.</summary>
    public void Step(bool back)
    {
        onDesks = false; handled = true;
        if (shown.Count == 0) return;
        Select((sel + (back ? -1 : 1) + shown.Count) % shown.Count);
    }

    void Select(int i) { onDesks = false; handled = true; sel = Math.Clamp(i, 0, Math.Max(0, shown.Count - 1)); Reveal(); Redraw(); }

    /// <summary>Alt let go, or Enter: goes to what's selected.</summary>
    public void Go()
    {
        if (!onDesks && Group() is { Count: > 1 } group) { Together(group, Selected); return; }
        if (onDesks) { if (desk >= desktops.Count) NewDesktop(); else if (desktops[desk].Current) Cancelled(); else GoTo(desktops[desk]); return; }
        if (Selected is { } w) Choose(w); else if (DeskRow && typed.Length == 0 && desk < desktops.Count && !desktops[desk].Current) GoTo(desktops[desk]); else Cancelled();
    }

    /// <summary>
    /// The windows that would share the screen now: the marked ones and the one you're on. With only that one, it goes
    /// beside the window you were in, which is what's wanted most: Alt+Tab, Space, let go.
    /// </summary>
    internal List<OpenWindow> Group()
    {
        if (marks.Count == 0) return [];
        var l = marks.Select(h => all.Find(w => w.Hwnd == h)).Where(w => w != null).ToList();
        if (Selected is { } s && !l.Contains(s) && l.Count < Most && (l.Count == 0 || l[0].Desktop == s.Desktop)) l.Add(s);
        if (l.Count == 1 && l[0].Hwnd != front && all.Find(w => w.Hwnd == front) is { } mine && mine.Desktop == l[0].Desktop) l.Insert(0, mine);
        return l;
    }
    internal const int Most = 6;   // more than that and nothing on them can be read

    /// <summary>Space: marks the window, or takes the mark off. While something is typed it's a space.</summary>
    public void Space(bool repeats)
    {
        if (typed.Length > 0) { Key(new PanelKey(0x20, false, false, " ")); return; }
        if (!repeats && !onDesks && !One) Mark(Selected);
    }

    void Mark(OpenWindow w)
    {
        if (w == null || marks.Remove(w.Hwnd)) { Redraw(); return; }
        // side by side on one desktop: Windows lets no app move another's window to a different one
        if (marks.Count < Most && (marks.Count == 0 || all.Find(x => x.Hwnd == marks[0])?.Desktop == w.Desktop)) marks.Add(w.Hwnd);
        Redraw();
    }

    /// <summary>The key over Tab: only the windows of the app you're on, and through them from then on.</summary>
    public void OneApp(bool back, bool repeats)
    {
        if (only != null || Selected is not { } w) { Step(back); return; }
        if (typed.Length > 0) box.Set(""); only = AppOf(w); onDesks = false; top = 0; gliding = false;
        List(); sel = Math.Max(0, shown.IndexOf(w));
        Relay(); Redraw();
    }

    /// <summary>What a key is for: the marked windows, or the one you're on.</summary>
    List<OpenWindow> Meant() => marks.Count > 0 ? marks.Select(h => all.Find(w => w.Hwnd == h)).Where(w => w != null).ToList() : Selected is { } s ? [s] : [];

    void Away()
    {
        var l = Meant(); if (l.Count == 0) return;
        bool some = l.Any(w => !w.Minimized);   // all of them the same way
        foreach (var w in l) if (w.Minimized != some) w.Minimized = PutAway(w);
        // let go now, you'd want the next one, not this one back
        if (some && marks.Count == 0 && sel + 1 < shown.Count) Select(sel + 1);
        Redraw();
    }

    void Help(bool on) { if (help == on) return; help = on; Redraw(); }

    /// <summary>Esc: the page of keys, then what was typed, then the marks, then the switcher.</summary>
    public void Back()
    {
        if (help) Help(false);
        else if (typed.Length > 0) { box.Set(""); Redraw(); }
        else if (marks.Count > 0) { marks.Clear(); Redraw(); }
        else Cancelled();
    }

    /// <summary>A new box each time it opens: nothing of the last time to undo, or left fading.</summary>
    TextBox Box0() => new() { Placeholder = "Type to find a window", MaxLength = 60, Steady = true, Changed = TypedInto };

    /// <summary>What's in the box changed, by typing, pasting, cutting or undoing: its Latin twin is changed in the same place.</summary>
    void TypedInto()
    {
        string now = box.Text; int a = 0, z = 0;
        while (a < now.Length && a < was.Length && now[a] == was[a]) a++;
        while (z < now.Length - a && z < was.Length - a && now[^(z + 1)] == was[^(z + 1)]) z++;
        string put = now[a..^z];
        keys = keys[..a] + (latin?.Length == put.Length ? latin : put) + keys[^z..];
        was = now;
        onDesks = false; handled = true; top = 0; gliding = false;
        if (typed.Length == 0) desk = Math.Max(0, desktops.FindIndex(d => d.Current));
        sel = 0; List(); if (typed.Length == 0) sel = First();
        Relay(); Redraw();
    }

    public void ControlHeld(bool on) { if (ctrl != on) { ctrl = on; Redraw(); } }

    public void Key(PanelKey k)
    {
        if (help && k.Vk is not (0x70 or 0x1B or 0x10 or 0x11)) Help(false);   // anything else is for the windows
        switch (k.Vk)
        {
            case 0x09: Step(k.Shift); return;
            case 0x1B: Back(); return;
            case 0x70: Help(!help); return;
            case 0x20 when k.Text == null && typed.Length == 0: Space(false); return;
            case >= '1' and <= '9' when k.Text == null && !k.Ctrl && !k.Shift && typed.Length == 0 && k.Vk - '1' < shown.Count: Select(k.Vk - '1'); Go(); return;
            case 0x26 when k.Shift && !onDesks: if (Meant() is { Count: > 0 } l) { bool on = l.Any(w => !w.OnTop); foreach (var w in l) if (w.OnTop != on) w.OnTop = KeepOnTop(w); Redraw(); } return;
            case 0x28 when k.Shift && !onDesks: Away(); return;
            case 0x0D: Go(); return;
            // something typed: the keys that only mean something in a text box are its own (Ctrl+A, C, X, Z, a word at a
            // time). The arrows by themselves stay the windows', and so does Delete unless some of it is selected
            case 0x25 or 0x27 or 0x24 or 0x23 when typed.Length > 0 && (k.Ctrl || k.Shift && k.Vk is 0x24 or 0x23): box.Key(k.Vk, k.Vk is 0x25 or 0x27, k.Shift, clock.Now); Redraw(); return;
            case 0x2E when typed.Length > 0 && (box.HasSel || k.Ctrl): box.Key(k.Vk, k.Ctrl, false, clock.Now); Redraw(); return;
            case 0x41 or 0x43 or 0x56 or 0x58 or 0x59 or 0x5A when k.Ctrl: box.Key(k.Vk, true, k.Shift, clock.Now); Redraw(); return;
            case 0x50 when k.Ctrl: { var them = Meant(); bool on = them.Any(w => !Pinned(w)); foreach (var w in them) if (Pinned(w) != on) Pin(w); return; }
            case 0x25 or 0x27 when k.Ctrl: ToDesk(desk + (k.Vk == 0x25 ? -1 : 1), onDesks); return;
            case 0x25 or 0x27 when k.Shift && Screens() > 1: foreach (var w in Meant()) Move(w, k.Vk == 0x25 ? -1 : 1); return;
            case 0x25 or 0x27 when onDesks: ToDesk(desk + (k.Vk == 0x25 ? -1 : 1), true); return;
            case 0x25 or 0x27: Step(k.Vk == 0x25); return;
            case 0x26 or 0x28: Vertical(k.Vk == 0x28 ? 1 : -1); return;
            case 0x24: Select(0); return;
            case 0x23: Select(shown.Count - 1); return;
            case 0x2E: foreach (var w in Meant()) AskToClose(w); return;
            case 0x08: box.Key(k.Vk, k.Ctrl, false, clock.Now); Redraw(); return;
        }
        if (k.Ctrl) { if (k.Vk is >= '1' and <= '9' && k.Vk - '1' < shown.Count) { Select(k.Vk - '1'); Go(); } return; }
        if (string.IsNullOrEmpty(k.Text) || char.IsControl(k.Text[0]) || k.Text == " " && typed.Length == 0) return;
        foreach (char ch in k.Text)
        {
            latin = k.Text.Length == 1 && k.Vk is >= 'A' and <= 'Z' or >= '0' and <= '9' or 0x20 ? ((char)k.Vk).ToString() : null;
            box.Char(ch, clock.Now);
        }
        latin = null; Redraw();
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
        onDesks = onRow; desk = d; top = 0; gliding = false;
        if (d < desktops.Count) { sel = 0; List(); sel = First(); Relay(); }
        Redraw();
    }

    // ---- where things go ---------------------------------------------------------------------------------------

    public const float Radius = 26, Pad = 12, TileRadius = Radius - Pad, In = 6, PicRadius = TileRadius - In, Gap = 8;
    internal const float Bar = 34, Head = 28, DeskW = 148, DeskPic = 78, DeskH = DeskPic + 2 * In + 20, DeskGap = 16, Least = 84;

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
        var lists = desktops.Count < 2 ? new List<List<OpenWindow>> { shown } : Enumerable.Range(0, desktops.Count).Select(d => Ordered(all.Where(x => here(x) && OnDesk(x, d)))).ToList();
        bool one = true;
        foreach (var l in lists)
        {
            if (l.Count == 0) continue;
            var f = Fit(l.Select(x => x.Aspect).ToList(), inW, inH, picMax);
            w = Math.Max(w, f.W); h = one ? f.H : Math.Max(h, f.H); one = false;
        }
        if (DeskRow) w = Math.Max(w, Math.Min(inW, (desktops.Count + (stays ? 1 : 0)) * (DeskW + Gap) - Gap));
        wide = Math.Min(Math.Max(w, 360), inW);   // (beside a window that took two thirds there may be less than that)
        listH = Math.Min(h, inH);
        Relay();
        return (wide + 2 * Pad, listH + 2 * Pad + Bar + (DeskRow ? DeskH + DeskGap : 0));
    }

    /// <summary>The panel's size while it has the page of keys: never smaller than what it opened with.</summary>
    public (float w, float h) KeysSize(float w, float h) => (Math.Max(w, Math.Min(620, room.X) + 2 * Pad), Math.Max(h, Math.Min(HelpRows * 30 + 6, room.Y) + 2 * Pad + Bar));

    Box home, keysAt; float keysIn;
    /// <summary>
    /// The panel now, from where it opened: it grows to the page of keys as that slides in over the windows from the
    /// right, and back. (It was made anew at the other size, in one frame, and its pictures came in all over again.)
    /// </summary>
    public Box Panel(Box at, bool animate)
    {
        home = at; var (w, h) = KeysSize(at.W, at.H); keysAt = Box.Centered(at.CX, at.CY, w, h);
        float t = Math.Clamp(Ux.AnimFrom("keys", help ? 1 : 0, help ? 1 : 0, help ? SpringSpec.Content : SpringSpec.Snappy), 0, 1);
        keysIn = animate ? t : help ? 1 : 0;
        moveT = moved.Count == 0 || !animate ? 1 : Math.Clamp(Ux.AnimFrom("pins:move", 0, 1, SpringSpec.Snappy), 0, 1);
        if (moveT > 0.998f) { moveT = 1; moved.Clear(); }
        if (!animate || !gliding) { Ux.Forget("list:top"); gliding = false; }
        else { glide = Ux.Anim("list:top", top, SpringSpec.Scroll, 0.05); if (Math.Abs(glide - top) < 0.05f) gliding = false; }
        return Box.Centered(at.CX, at.CY, at.W + (w - at.W) * keysIn, at.H + (h - at.H) * keysIn);
    }
    const float Slide = 26;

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
        if (t.Y < top || t.Bottom > top + listH) gliding = false;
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
        float x = list.X + (list.W - fit.W) / 2, y = list.Y - Rolled;
        for (int i = 0; i < fit.Tiles.Count && i < shown.Count; i++)
        {
            var o = Off(shown[i].Hwnd); var t = fit.Tiles[i].Offset(x + o.X, y + o.Y);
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
        if (keysIn > 0.99f) return l;
        var frame = b; b = home.Offset(-Slide * keysIn, 0); alpha *= 1 - keysIn;
        if (screen.Width > 0 && DeskRow)
            foreach (var (d, n, _, pic) in DeskCards(b))
            {
                if (d == null) continue;
                float k = Math.Max(pic.W / screen.Width, pic.H / screen.Height);
                float ox = pic.CX - screen.Width * k / 2, oy = pic.CY - screen.Height * k / 2;
                foreach (var w in all.Where(w => !w.Minimized && OnDesk(w, n) && w.Rect.Intersects(screen)).Take(8).Reverse())
                    l.Add(new Preview($"d{n}:{w.Hwnd}", w, new Box(ox + (w.Rect.Left - screen.Left) * k, oy + (w.Rect.Top - screen.Top) * k, w.Rect.Width * k, w.Rect.Height * k), Both(pic, frame), alpha));
            }
        var list = Both(ListIn(b), frame);
        foreach (var (w, _, _, pic) in Cards(b)) l.Add(new Preview("w:" + w.Hwnd, w, pic, list, alpha * (closing.ContainsKey(w.Hwnd) ? 0.35f : 1)));
        return l;
    }

    static Box Both(Box a, Box b)
    {
        float x = Math.Max(a.X, b.X), y = Math.Max(a.Y, b.Y);
        return new Box(x, y, Math.Max(0, Math.Min(a.Right, b.Right) - x), Math.Max(0, Math.Min(a.Bottom, b.Bottom) - y));
    }

    // ---- drawing -----------------------------------------------------------------------------------------------

    static readonly Color4 Card = Col.Hex(0x2a2a2f);

    /// <summary>What the lower layer depends on: drawn again only when it changes.</summary>
    public string UnderKey(Box b, bool glass, float a) => $"{b} {glass} {a:0.00} {Rolled:0.0} {moveT:0.000} {desk} {pictures} {keysIn:0.000} {IconsUnder} {string.Join(',', shown.Select(w => w.Hwnd))} {fit?.Pic} {all.Count} {string.Join(',', shown.Where(w => Pictured(w.Hwnd)).Select(w => w.Hwnd))}";
    int pictures;   // goes up as an icon or wallpaper arrives

    /// <summary>Under the live pictures: the panel, the cards, and each app's icon where a picture may not come.</summary>
    public void DrawUnder(Canvas c, Box b, bool glass)
    {
        c.Fill(b, ClipView.Back(glass), Radius);
        if (keysIn > 0.99f) return;
        bool sliding = keysIn > 0.001f;
        if (sliding) { c.ClipRect(b.Inset(1)); c.Push(null, 1 - keysIn); }
        b = home.Offset(-Slide * keysIn, 0);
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
            if (Pictured(w.Hwnd) && !(IconsUnder && !sliding)) continue;
            if (Icon(c, w, 48) is { } icon) c.Image(icon, Box.Centered(pic.CX, pic.CY, s, s), 1, 0, true);
        }
        c.Unclip();
        if (sliding) { c.Pop(); c.Unclip(); }
    }

    /// <summary>Over the live pictures: their round corners, the titles, the outline, the field and the desktops' names.</summary>
    public void DrawOver(Canvas c, Box b, bool animate)
    {
        Ux.BeginFrame(c); Ux.ReduceMotion = !animate;
        Ux.Add("panel", b, () => { }, Radius, CursorKind.Arrow).Backing = true;
        c.Stroke(b.Inset(0.5f), Col.White.A(0.12f), Radius - 0.5f, 1);
        if (keysIn < 0.99f) ClipView.Layer(Ux, c, b, -Slide * keysIn, 1 - keysIn, !help, () => WindowsPage(c, home));
        if (keysIn > 0.01f) ClipView.Layer(Ux, c, b, Slide * (1 - keysIn), keysIn, help, () => KeysPage(c, keysAt));
        if (box.Dissolving != null) Redraw();
        Ux.EndFrame();
    }

    void KeysPage(Canvas c, Box b)
    {
        c.Text("Keys", new Box(b.X + Pad + 8, b.Y + Pad, 200, 26), 14, Col.White, FontWeight.SemiBold);
        Ux.IconButton("nohelp", b.Right - Pad - 15, b.Y + Pad + 13, 26, Glyph.Close, () => Help(false), null, 10);
        HelpPage(c, new Box(b.X + Pad, b.Y + Pad + Bar, b.W - 2 * Pad, b.H - 2 * Pad - Bar));
    }

    void WindowsPage(Canvas c, Box b)
    {
        TopBar(c, new Box(b.X + Pad, b.Y + Pad, b.W - 2 * Pad, Bar));
        foreach (var (d, n, card, pic) in DeskCards(b)) DeskCard(c, d, n, card, pic);

        var list = ListIn(b);
        if (shown.Count == 0)
            c.Text(typed.Length > 0 ? "No window by that name" : hereLabel != null ? hereLabel == "This screen" ? "Nothing open on this screen" : "Nothing open on the pointer's screen" : DeskRow ? "Nothing open on this desktop" : "Nothing open", list, 14, Col.White.A(0.55f), FontWeight.Normal, HAlign.Center);
        var z = Ux.Add("list", list, null, 0, CursorKind.Arrow);
        float max = Math.Max(0, totalH - listH);
        z.ScrollPx = 90; z.Wheel = (d, _) =>
        {
            if (!gliding) { Ux.Forget("list:top"); glide = top; Ux.Anim("list:top", glide, SpringSpec.Scroll, 0.05); gliding = true; }   // from where it is
            top = Math.Clamp(top - d / 120f * 90, 0, max);
            Ux.Anim("list:top", top, SpringSpec.Scroll, 0.05); Redraw();   // off now, not a frame later
        };
        if (max > 0) c.ClipRect(list);
        foreach (var (w, n, tile, pic) in Cards(b)) WindowCard(c, w, n, tile, pic, list);
        if (max > 0)
        {
            // more above or below: it goes under the panel's own color, as Windows' pictures can't be faded at an edge
            Edge(c, new Box(list.X, list.Y - 1, list.W, 22), Math.Min(1, Rolled / 22), true);
            Edge(c, new Box(list.X, list.Bottom - 22, list.W, 23), Math.Min(1, (max - Rolled) / 22), false);
            c.Unclip();
        }
    }

    static void Edge(Canvas c, Box b, float a, bool above)
    {
        if (a <= 0.01f) return;
        var solid = ClipView.Back(false);
        using var g = c.Linear(new Vector2(0, above ? b.Y : b.Bottom), new Vector2(0, above ? b.Bottom : b.Y), (0, solid.A(a)), (0.5f, solid.A(a * 0.55f)), (1, solid.A(0)));
        c.C.FillRectangle(b.Raw, g);
    }

    void TopBar(Canvas c, Box b)
    {
        // typing is always looked for: the field says so, and takes no click to start
        bool any = typed.Length > 0;
        c.Icon(Glyph.Search, b.X + 14, b.Y + 13, 12.5f, Col.White.A(any ? 0.8f : 0.45f));
        var words = new Box(b.X + 32, b.Y, b.W - 140, 26);
        box.Draw(c, words, 13.5f, any, clock.Now, Accent());
        if (any) Ux.TextField("search", new Box(words.X - 4, words.Y, Math.Min(words.W, c.Measure(typed.Replace(' ', '\u00a0'), 13.5f).w + 24), words.H), box, null, () => clock.Now, () => ShiftHeld(), 8);
        float right = b.Right - 6;
        if (stays) { Ux.IconButton("close", right - 9, b.Y + 13, 26, Glyph.Close, () => Cancelled(), null, 10); right -= 34; }
        // what it would do now, or which windows these are; and otherwise the keys nobody would guess
        string label = Group().Count is > 1 and var n ? $"{n} side by side" : only != null ? "One app's windows" : hereLabel;
        bool saying = said != null && clock.Now < saidUntil; if (saying) label = said;
        float left = b.X + 32 + (any ? c.Measure(typed.Replace(' ', '\u00a0'), 13.5f).w : 134) + 20;   // where the field's words end
        void Hint(string key, string what, Action act)
        {
            float w = c.Measure(what, 11.5f, FontWeight.Medium).w, cap = Math.Max(20, c.Measure(key, 10.5f, FontWeight.SemiBold).w + 11), all = w + 6 + cap;
            if (right - all < left) return;
            if (act != null) Ux.Add("hint:" + key, new Box(right - all - 5, b.Y, all + 10, 26), act, 8);
            float hv = act != null ? Ux.HoverT("hint:" + key) : 0;
            c.Text(what, new Box(right - w, b.Y, w + 4, 26), 11.5f, Col.White.A(0.55f + 0.35f * hv), FontWeight.Medium);
            ClipView.Cap(c, key, right - w - 6, b.Y + 13, 0.9f, right: true);
            right -= all + 14;
        }
        Hint("F1", "Keys", () => Help(true));
        if (label != null) c.Text(label, new Box(Math.Max(left, right - 230), b.Y, right - Math.Max(left, right - 230), 26), 12, Col.White.A(marks.Count > 0 || saying ? 0.95f : 0.6f), FontWeight.SemiBold, HAlign.Right);
        else if (!any && !One) Hint("Space", "Side by side", null);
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
        Ux.Add(id, card, () => { if (d == null) NewDesktop(); else if (d.Current) { ToDesk(n, false); } else GoTo(d); }, TileRadius, CursorKind.Arrow);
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
        if (on) c.Stroke(card.Inset(1), Accent(), TileRadius - 1, 2);
        else if (looked) c.Stroke(card.Inset(0.75f), Col.White.A(0.35f), TileRadius - 0.75f, 1.5f);
        else if (hv > 0.01f) c.Stroke(card.Inset(0.5f), Col.White.A(0.22f * hv), TileRadius - 0.5f, 1);
    }

    void WindowCard(Canvas c, OpenWindow w, int n, Box t, Box pic, Box list)
    {
        string id = "win:" + w.Hwnd;
        bool on = n == sel && !onDesks, going = closing.ContainsKey(w.Hwnd);
        var hit = new Box(t.X, Math.Max(t.Y, list.Y), t.W, Math.Min(t.Bottom, list.Bottom) - Math.Max(t.Y, list.Y));
        if (hit.H > 4) Ux.Add(id, hit, () => { if (ctrl && !One) Mark(w); else if (marks.Count > 0) { Select(n); Go(); } else { handled = true; Choose(w); } }, TileRadius, CursorKind.Arrow);   // (the plain pointer, as over windows anywhere; its buttons have the hand)
        float hv = Ux.HoverT(id), a = going ? 0.4f : 1;
        Corners(c, pic, PicRadius);
        float x = t.X + In + 3, cy = t.Y + Head / 2 + 1;
        if (Icon(c, w, 16) is { } icon) c.Image(icon, Box.Centered(x + 8, cy, 16, 16), a, 0, true);
        bool x2 = (on || hv > 0.3f) && !going && hit.H > Head;
        bool number = !x2 && n < 9 && typed.Length == 0;
        // the same room and weight whether it's selected or not: its name would shift, or be cut elsewhere, as the selection passes
        float end = t.Right - In - 24;
        if (number) c.Text((n + 1).ToString(), new Box(t.Right - In - 16, t.Y + 1, 12, Head), 11, Col.White.A(0.34f), FontWeight.SemiBold, HAlign.Right);
        // the pin beside the X as the pointer is on it, and by itself on one that's pinned
        bool pinned = Pinned(w), over = hv > 0.3f && !going && hit.H > Head;
        if (pinned || over)
        {
            float px = t.Right - In - 33 + Ux.Anim("pin:no:" + w.Hwnd, 0, SpringSpec.Wobbly);
            if (over) Ux.IconButton(id + ":pin", px, cy, 22, pinned ? Glyph.Unpin : Glyph.Pin, () => Pin(w), pinned ? Col.White : null, 10.5f);
            else c.Icon(Glyph.Pin, px, cy, 10.5f, Col.White.A(0.85f * a));   // no accent: that follows the song's cover, and an orange pin looked like a warning
            end -= 22;
        }
        if (w.OnTop) { c.Icon(Glyph.OnTop, end - 8, cy, 11, Col.White.A(0.8f * a)); end -= 18; }
        var title = new Box(x + 23, t.Y + 1, end - (x + 23), Head);
        c.Text(w.Name, title, 12.5f, Col.White.A((on ? 1 : 0.66f + 0.26f * hv) * a), FontWeight.Medium);
        if (x2) Ux.IconButton(id + ":x", t.Right - In - 10, cy, 22, Glyph.Close, () => AskToClose(w), null, 9);
        if (ctrl && n < 9) Number(c, n + 1, pic);
        if (marks.Count > 0 && Group().FindIndex(g => g.Hwnd == w.Hwnd) is >= 0 and var m)
        {
            // which place it takes, where it can't be missed over any picture; hollow for one that only comes along
            bool marked = marks.Contains(w.Hwnd);
            var b = new Box(pic.Right - 33, pic.Y + 7, 26, 26);
            c.Fill(b.Inset(-2), Col.Hex(0x1c1c20, marked ? 0.55f : 0.92f), 15);
            if (marked) c.Fill(b, Col.White, 13); else c.Stroke(b.Inset(0.75f), Col.White.A(0.75f), 12.25f, 1.5f);
            c.Text((m + 1).ToString(), b, 13, marked ? Col.Hex(0x1c1c20) : Col.White, FontWeight.Bold, HAlign.Center);
        }
        if (on) c.Stroke(t.Inset(1), Accent(), TileRadius - 1, 2);
        else c.Stroke(t.Inset(0.5f), Col.White.A(0.06f + 0.16f * hv), TileRadius - 0.5f, 1);
    }

    internal static readonly (string[] keys, string what)[] Keys =
    {
        (["Tab"], "Next, with Shift back"), (["1-9"], "Go to one of the first nine"), (["Space"], "Mark it, to go side by side"), (["`"], "Only this app's windows"),
        (["Delete"], "Close it"), (["Esc"], "Never mind"), (["A-Z"], "Find a window"), (["\u2191"], "Up to the desktops"),
        (["Shift", "\u2191"], "Keep it on top"), (["Shift", "\u2193"], "Put it away, or bring it back"), (["Shift", "\u2190\u2192"], "To the next screen"), (["Ctrl", "\u2190\u2192"], "Another desktop"),
        (["Ctrl", "P"], "Pin it first, or unpin it"), (["Ctrl", "Alt", "Tab"], null), (["Win", "Alt", "Tab"], null),
    };
    /// <summary>What Win+Alt+Tab lists, for the page of keys.</summary>
    public string WinShows = "Only the pointer's screen";
    /// <summary>What Ctrl+Alt+Tab does, there too.</summary>
    public string CtrlDoes = "Stays open, nothing held";
    static int HelpRows => (Keys.Length + 1) / 2;

    void HelpPage(Canvas c, Box b)
    {
        float step = Math.Min(30, b.H / HelpRows), col = b.W / 2;
        for (int i = 0; i < Keys.Length; i++)
        {
            float x = b.X + 8 + (i / HelpRows) * col, y = b.Y + (i % HelpRows) * step;
            float at = x;
            foreach (var k in Keys[i].keys) at = ClipView.Cap(c, k, at, y + step / 2, 1) + 4;
            c.Text(Keys[i].what ?? (Keys[i].keys[0] == "Win" ? WinShows : CtrlDoes), new Box(x + (i < HelpRows ? 62 : 112), y, col - (i < HelpRows ? 70 : 120), step), 12.5f, Col.White.A(0.85f));
        }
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
    /// <summary>A window put itself away while this is open: it's no picture on its desktop's card any more, and its own card may only have its icon.</summary>
    public void NowAway(nint h) { if (all.Find(w => w.Hwnd == h) is { } w) { w.Minimized = true; PictureCame(); } }

    /// <summary>The window whose card is at a point, for dragging it and for the middle button.</summary>
    public OpenWindow At(Box b, float x, float y) => ListIn(b).Contains(x, y) ? Cards(b).Where(k => k.tile.Contains(x, y)).Select(k => k.w).FirstOrDefault() : null;
    public Box PictureOf(Box b, OpenWindow w) => Cards(b).Where(k => k.w == w).Select(k => k.pic).FirstOrDefault();
    public void MiddleClick(Box b, float x, float y) => AskToClose(At(b, x, y));
    internal Fitted FitForTest => fit;
}
