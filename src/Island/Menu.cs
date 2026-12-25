using Isola.App;
using System.Numerics;
using Isola.Render;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>One thing a menu offers. A null <see cref="Run"/> can't be chosen (it says something).</summary>
public sealed record MenuItem(string Label, char Glyph, Action Run, bool Danger = false);

/// <summary>
/// The island's menu: what can be done with one thing (a file on the shelf, a download, something copied), opened by
/// its "..." button, or by a finger held on it (never a right-click: that hides the island). A tab has room for a button or two on each thing; everything
/// else is here, in words, only when asked for. It opens over the island and past its lower edge.
/// </summary>
public sealed partial class Island
{
    List<MenuItem> menu = new();
    string menuFor, menuNote, menuTab; Box menuFrom, menuBox; bool menuOpen, menuFinger; int menuSel = -1;

    /// <summary>What the open menu is about (the id it was opened with), or null.</summary>
    public string MenuFor => menuOpen ? menuFor : null;
    internal IReadOnlyList<MenuItem> MenuItems => menuOpen ? menu : Array.Empty<MenuItem>();
    internal string MenuNoteForTest => menuOpen ? menuNote : null;
    internal Box MenuBox => menuOpen ? menuBox : default;

    /// <summary>Opens a menu under <paramref name="from"/> (or closes it, pressed again). <paramref name="note"/> is a quiet line at its foot.</summary>
    public void OpenMenu(string owner, Box from, IEnumerable<MenuItem> items, string note = null)
    {
        if (menuOpen && menuFor == owner) { CloseMenu(); return; }
        menu = items.ToList(); if (menu.Count == 0) return;
        menuFor = owner; menuFrom = from; menuNote = note; menuOpen = true; menuSel = -1; menuFinger = Ux.TouchMode; menuTab = P.Dashboard.CurrentTabId;
        Ux.Forget("menu:"); Ux.CancelPress();
        Host.RequestFrame();
    }
    /// <summary>Opens it where the finger is, for a press and hold.</summary>
    public void OpenMenuHere(string owner, IEnumerable<MenuItem> items, string note = null) => OpenMenu(owner, new Box(Ux.MouseX, Ux.MouseY - 2, 0, 4), items, note);

    public void CloseMenu() { if (!menuOpen) return; menuOpen = false; Host.RequestFrame(); }

    void ChooseMenu(int i)
    {
        if (!menuOpen || i < 0 || i >= menu.Count || menu[i].Run == null) return;
        var run = menu[i].Run;
        CloseMenu();
        Ui.Guard("menu", run);
        Host.RequestFrame();
    }

    /// <summary>Keys while it's open: the arrows and Enter work it, anything else puts it away first.</summary>
    bool MenuKey(int vk)
    {
        if (!menuOpen) return false;
        switch (vk)
        {
            case 0x26: menuSel = menuSel <= 0 ? menu.Count - 1 : menuSel - 1; break;
            case 0x28: menuSel = (menuSel + 1) % menu.Count; break;
            case 0x0D: ChooseMenu(menuSel); break;
            case 0x1B: CloseMenu(); break;
            default: CloseMenu(); return false;
        }
        Host.RequestFrame();
        return true;
    }

    void DrawMenu(Canvas c)
    {
        // another tab, a notice over it, the island closing: it goes with what it was about
        if (menuOpen && (Mode != Mode.Expanded || menuTab != P.Dashboard.CurrentTabId)) menuOpen = false;
        if (menu.Count == 0) return;
        // in from 97%, out quicker, growing from what opened it
        float a = Ux.AnimFrom("menu:in", 0, menuOpen ? 1 : 0, menuOpen ? SpringSpec.Content : SpringSpec.Snappy);
        if (!menuOpen && a < 0.02f) { menu = new(); Ux.Forget("menu:"); return; }
        const float Pad = 6, R = 14;
        float rowH = menuFinger ? 44 : 32, W = Host.WindowWidth, H = Host.WindowHeight;
        float text = menu.Max(m => c.Measure(m.Label, 12.5f, FontWeight.Medium).w);
        float noteH = menuNote == null ? 0 : 27, split = menu.Count > 1 && menu[^1].Danger ? 9 : 0;
        if (menuNote != null) text = Math.Max(text, c.Measure(menuNote, 10.5f, FontWeight.Medium).w - 24);
        float w = Math.Clamp((float)Math.Ceiling(text) + 34 + 14 + 2 * Pad, 168, 300), h = menu.Count * rowH + split + noteH + 2 * Pad;
        // under what opened it, its right edge kept for a button on the right half; above it with no room below
        float x = Math.Clamp(menuFrom.W > 0 && menuFrom.CX > CX ? menuFrom.Right - w : menuFrom.X, 8, W - w - 8);
        bool above = menuFrom.Bottom + 4 + h > H - 8 && menuFrom.Y - 4 - h > 8;
        float y = above ? menuFrom.Y - 4 - h : Math.Min(menuFrom.Bottom + 4, H - 8 - h);
        var b = new Box(x, y, w, h);
        menuBox = b;
        var was = c.Transform;
        float s = 0.97f + 0.03f * a;
        c.Transform = Matrix3x2.CreateScale(s, s, new Vector2(Math.Clamp(menuFrom.CX, b.X, b.Right), above ? b.Bottom : b.Y)) * was;
        c.DropShadow(14, Col.Black.A(0.5f * a), 6, () => c.Fill(b, Col.Black, R));
        c.Push(null, Math.Clamp(a, 0, 1));
        c.Fill(b, Col.Hex(0x26262b), R);
        c.Stroke(b.Inset(0.5f), Col.White.A(0.1f), R, 1);
        // a press anywhere else only puts it away
        if (menuOpen)
        {
            Ux.Add("menu:out", new Box(0, 0, W, H), CloseMenu, 0, CursorKind.Arrow).Covers = true;
            Ux.Add("menu:body", b, () => { }, R, CursorKind.Arrow);
        }
        float ry = b.Y + Pad;
        for (int i = 0; i < menu.Count; i++)
        {
            var it = menu[i]; int k = i;
            if (split > 0 && i == menu.Count - 1) { c.Fill(new Box(b.X + Pad + 8, ry + 4, b.W - 2 * Pad - 16, 1), Col.White.A(0.09f)); ry += split; }
            var row = new Box(b.X + Pad, ry, b.W - 2 * Pad, rowH);
            if (menuOpen) Ux.Add("menu:" + i, row, () => ChooseMenu(k), R - Pad);
            // the row under the pointer lights at once: a menu is moved through quickly
            bool on = menuOpen && (Ux.Hot == "menu:" + i || Ux.Hot is null or "menu:out" or "menu:body" && menuSel == i);
            if (Ux.Hot == "menu:" + i) menuSel = i;
            var ink = it.Danger ? Col.Hex(0xff6961) : Col.White;
            if (on) c.Fill(row, it.Danger ? Col.Hex(0xff453a, 0.2f) : Col.White.A(0.1f), R - Pad);
            c.Icon(it.Glyph, row.X + 17, row.CY, 13, ink.A(on ? 1 : 0.8f));
            c.Text(it.Label, new Box(row.X + 34, row.Y, row.W - 40, row.H), 12.5f, ink.A(on ? 1 : 0.92f), FontWeight.Medium);
            ry += rowH;
        }
        if (menuNote != null)
        {
            c.Fill(new Box(b.X + Pad + 8, ry + 4, b.W - 2 * Pad - 16, 1), Col.White.A(0.09f));
            c.Text(menuNote, new Box(b.X + Pad + 10, ry + 8, b.W - 2 * Pad - 16, 18), 10.5f, Col.White.A(0.45f), FontWeight.Medium);
        }
        c.Pop();
        c.Transform = was;
        if (a < 0.999f) Host.RequestFrame();
    }
}
