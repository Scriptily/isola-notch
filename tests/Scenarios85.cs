using System.Numerics;
using System.Reflection;
using Isola.App;
using Isola.Shell;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Box = Isola.Render.Box;
using Kind = Isola.App.CaptureOverlay.Kind;
using Monitor = Isola.Shell.Monitor;
using Tool = Isola.App.Annotations.Tool;

namespace Isola.Tests;

/// <summary>Capture mode, the clipboard panel, the window switcher and the open island over each other.</summary>
public static partial class Scenarios
{
    /// <summary>Capture mode driven by its window's messages, with a made-up pointer, keys and clipboard.</summary>
    sealed class CaptureRig
    {
        public const int Down = 0x100, Char = 0x102, Press = 0x201, Release = 0x202, Twice = 0x203, Right = 0x204, Move = 0x200;
        public readonly CaptureOverlay O; public POINT At = new(400, 300); public readonly HashSet<int> Keys = new(); public string Copied = ""; public bool Ended; public CaptureOverlay.Result Got;
        public CaptureRig(Kind k = Kind.Screenshot, Func<string> copied = null)
        {
            if (Gfx.D2DDevice == null) Gfx.Init(true);
            O = CaptureOverlay.ForTest(k, new Monitor(0, "TEST", new RECT(0, 0, 1000, 700), 96), Flat(0, 0, 1000, 700, 200, 200, 200), new());
            O.PointerAt = () => At; O.HeldKey = Keys.Contains; O.IsDown = _ => false; O.Copied = () => Copied; O.Done = r => { Ended = true; Got = r; };
            Frame();
        }
        public string Text => O.Marks.Typing?.Text;
        public byte[] Frame() { using var off = new Offscreen(1000, 700); off.Ctx.BeginDraw(); O.Render(off.Ctx); off.Ctx.EndDraw(); return off.Pixels(700); }
        public void Mouse(int m, int x, int y) { At = new(x, y); O.Handle((uint)m, 0); }
        public void Click(int x, int y) { Mouse(Press, x, y); Mouse(Release, x, y); }
        /// <summary>A key, as Windows sends it: down, then the letter it types.</summary>
        public void Key(int vk, bool own = false, bool again = false, params int[] with)
        {
            foreach (int w in with) Keys.Add(w);
            O.Handle(Down, vk, again ? 1 << 30 : 0, own ? Win32.OwnButton : 0);
            char ch = with.Contains(0x11) ? vk is >= 'A' and <= 'Z' ? (char)(vk - 64) : '\0' : vk is 8 or 13 or 27 ? (char)vk : vk is >= 'A' and <= 'Z' ? (char)(vk + 32) : vk == 32 ? ' ' : '\0';
            if (ch != 0) O.Handle(Char, ch);
            foreach (int w in with) Keys.Remove(w);
        }
        public void Type(string s) { foreach (char c in s) Key(char.ToUpperInvariant(c)); }
        /// <summary>What the clipboard panel types itself: an emoji, as characters without a key.</summary>
        public void Sent(string s) { foreach (char c in s) { O.Handle(Down, 0xE7, 0, Win32.OwnButton); O.Handle(Char, c); } }
        public void Paste(bool own = false) => Key('V', own, false, 0x11);
    }

    /// <summary>Something open over the capture, for as long as the test runs.</summary>
    static void Over(Func<bool> covered, Action<string> close, Func<bool> keys, Func<POINT?> from, Action test)
    {
        var (c, u, k, f) = (CaptureOverlay.Covered, CaptureOverlay.Uncover, CaptureOverlay.KeysTaken, CaptureOverlay.PanelFrom);
        try { CaptureOverlay.Covered = covered; CaptureOverlay.Uncover = close; CaptureOverlay.KeysTaken = keys; CaptureOverlay.PanelFrom = from ?? (() => null); test(); }
        finally { (CaptureOverlay.Covered, CaptureOverlay.Uncover, CaptureOverlay.KeysTaken, CaptureOverlay.PanelFrom) = (c, u, k, f); }
    }

    [Scenario("capture mode's text is a text box: Ctrl+V pastes into it (nothing did, the clipboard panel's paste included), the arrows, Home, Ctrl+A, Ctrl+Z and Ctrl+Backspace work, and Enter ends it without taking the picture, however long it's held")]
    public static void CaptureTextBox()
    {
        var r = new CaptureRig { Copied = "two words" }; r.O.Marks.Current = Tool.Text; r.Click(300, 300); r.Type("hi "); r.Paste(own: true);
        Eq("hi two words", r.Text, "what the panel pastes arrives"); r.Paste(); Eq("hi two wordstwo words", r.Text, "the user's own Ctrl+V too"); r.Key('Z', with: 0x11); Eq("hi two words", r.Text, "Ctrl+Z takes the paste back, and only that");
        r.Key(0x24); r.Type("oh "); Eq("oh hi two words", r.Text, "Home, and typed there"); r.Key(0x23); r.Key(0x08, with: 0x11); Eq("oh hi two ", r.Text, "Ctrl+Backspace takes a word, and leaves no invisible letter");
        r.Key(0x08); r.Key(0x25, with: 0x10); r.Key(0x25, with: 0x10); r.Type("he"); Eq("oh hi the", r.Text, "Shift and the arrows select, typing replaces it"); r.Key(0x0D, with: 0x10); r.Type("x"); Eq("oh hi the\nx", r.Text, "Shift+Enter: a new line");
        r.Copied = "a\r\nb"; r.Paste(); Eq("oh hi the\nxa\nb", r.Text, "lines pasted stay lines"); r.Sent("\U0001F600"); Eq("oh hi the\nxa\nb\U0001F600", r.Text, "and an emoji whole"); r.Key(0x08); Eq("oh hi the\nxa\nb", r.Text, "gone whole");
        r.Key('A', with: 0x11); r.Type("new"); Eq("new", r.Text, "Ctrl+A"); r.Copied = null; r.Paste(); Eq("new", r.Text, "a picture on the clipboard changes nothing"); True(r.O.Said != null, "and it says so");
        r.Key(0x0D); True(r.Text == null, "Enter ends it"); for (int i = 0; i < 5; i++) r.Key(0x0D, again: true); False(r.Ended, "still held, it doesn't take the picture"); r.Key(0x0D); True(r.O.Over, "pressed again, it does");
        r = new CaptureRig(); r.O.Marks.Current = Tool.Text; r.Click(300, 300); r.Type("a"); r.Key(0x1B); for (int i = 0; i < 5; i++) r.Key(0x1B, again: true); False(r.O.Over, "Esc, held, ends the text and not the capture"); Eq(1, r.O.Marks.Marks.Count, "which stays");
    }

    [Scenario("capture mode: a text begun at the screen's edge stays on it, moving back as it grows, and so does its cursor (one past the edge opened the clipboard panel on the next screen)")]
    public static void CaptureTextAtEdge()
    {
        var r = new CaptureRig(); r.O.Marks.Current = Tool.Text; r.Click(990, 690); r.Frame(); Eq(990f, r.O.Marks.Typing.A.X, "begins where it's clicked");
        r.Type("words at the edge"); r.Frame(); var c = r.O.CaretAt().Value; var m = r.O.Marks.Typing;
        True(m.A.X < 900 && m.A.X > 600, $"moved back by what it needs: {m.A.X}"); True(m.A.Y < 670, $"and up: {m.A.Y}");
        True(c.Right <= 1000 && c.Bottom <= 700 && c.Left > m.A.X, $"its cursor in sight: {c.Left},{c.Top}"); Eq("words at the edge", m.Text, "nothing lost");
        r.Key(0x0D, false, false, 0x10); r.Type("more"); r.Frame(); c = r.O.CaretAt().Value; True(c.Bottom <= 700, $"a new line too: {c.Bottom}");
        // one put past the edge (a drawing can be dragged there): its cursor is still told as on this screen
        m.Points[0] = new Vector2(1100, 400); c = r.O.CaretAt().Value; True(c.Left is >= 0 and < 1000, $"never another screen's: {c.Left}");
        // away from the edges it stays where it's put
        r = new CaptureRig(); r.O.Marks.Current = Tool.Text; r.Click(300, 300); r.Type("some words"); Eq(new Vector2(300, 300), r.O.Marks.Typing.A, "elsewhere it doesn't move");
    }

    [Scenario("capture mode: the mouse in the text being typed puts the caret where it's clicked, selects with a drag, takes a word with a double-click; a click beside it ends it")]
    public static void CaptureTextMouse()
    {
        var was = Ui.Clock; var clock = new FakeClock(); Ui.Clock = clock; try {
        var r = new CaptureRig(); r.O.Marks.Current = Tool.Text; r.Click(300, 300); r.Type("one two three"); r.Frame(); var m = r.O.Marks.Typing; int y = 300 + (int)(m.TextHeight / 2), right = 300 + (int)m.TextWidth;
        r.Click(302, y); r.Type("x"); Eq("xone two three", r.Text, "clicked before the first letter"); r.Key(0x08); r.Frame(); clock.Advance(2);
        r.Mouse(CaptureRig.Press, 301, y); r.Mouse(CaptureRig.Move, 500, y); r.Mouse(CaptureRig.Move, right + 200, y); r.Mouse(CaptureRig.Release, right + 200, y); Eq((0, 13), r.O.Marks.Box.Selection, "dragged past its end: all of it"); r.Mouse(CaptureRig.Move, 310, y); Eq((0, 13), r.O.Marks.Box.Selection, "let go, moving changes nothing");
        var sel = r.Frame(); r.Key(0x23); var plain = r.Frame(); int off = 0; for (int i = 0; i < sel.Length; i += 4) if (sel[i] != plain[i]) off++; True(off > 1000, $"what's selected is seen ({off} pixels)");
        var caret = r.O.CaretAt().Value; True(Math.Abs(caret.Left - right) <= 3 && caret.Top >= 299 && caret.Bottom <= 300 + m.TextHeight + 1, $"the caret, for the panel to open at ({caret.Left}, {caret.Top} to {caret.Bottom})");
        clock.Advance(2); r.Mouse(CaptureRig.Press, 330, y); r.Mouse(CaptureRig.Release, 330, y); r.Mouse(CaptureRig.Twice, 330, y); r.Mouse(CaptureRig.Release, 330, y); Eq((0, 3), r.O.Marks.Box.Selection, "a double-click takes the word"); Eq(m, r.O.Marks.Typing, "and goes on in the same text");
        r.Click(300, 600); True(r.O.Marks.Typing != m, "a click beside it ends it"); True(r.O.CaretAt() is { } c && c.Left < 310, "and begins another"); r.Key(0x1B); True(r.O.CaretAt() == null, "none typed: no caret");
        } finally { Ui.Clock = was; }
    }

    [Scenario("capture mode: a paste with no text being typed is a new text at the pointer (from the panel, where the pointer was when it opened), in the picture whatever the area, not off the screen's side or bottom; in the other modes it says why not")]
    public static void CapturePasteNew()
    {
        var r = new CaptureRig { Copied = "pasted\r\n" }; r.Mouse(CaptureRig.Move, 420, 380); r.Paste(); Eq("pasted", r.Text, "typed into at once, without the line's end it was copied with"); Eq(new Vector2(420, 380), r.O.Marks.Typing.A, "at the pointer");
        r.Paste(own: true); Eq("pastedpasted\n", r.Text, "again: more of the same text"); r.Key(0x1B); Eq(1, r.O.Marks.Marks.Count, "one text"); r.O.UndoRedo(false); Eq(0, r.O.Marks.Marks.Count, "one thing to undo");
        Over(() => false, _ => { }, () => false, () => new POINT(200, 500), () =>
        {
            r.At = new(990, 690); r.Mouse(CaptureRig.Move, 990, 690); r.Paste(own: true); Eq(new Vector2(200, 500), r.O.Marks.Typing.A, "chosen in the panel: where the pointer was before it"); r.Key(0x1B);
            r.Sent("\U0001F600"); Eq("\U0001F600", r.Text, "an emoji too"); r.Key(0x1B); r.O.Handle(CaptureRig.Char, 'q'); True(r.Text == null, "but a letter typed isn't a text");
        });
        r = new CaptureRig { Copied = string.Join(" ", Enumerable.Repeat("long", 60)) }; r.Mouse(CaptureRig.Move, 700, 660); r.Paste(); r.Frame(); var m = r.O.Marks.Typing; True(m.A.X + m.TextWidth <= 1000 && m.TextHeight > 100, $"wraps at the screen's edge ({m.A.X + m.TextWidth:0} wide, {m.TextHeight:0} high)"); True(m.A.Y >= 0 && m.A.Y + m.TextHeight <= 700, $"and moves up from its bottom ({m.A.Y:0})");
        r = new CaptureRig { Copied = "in" }; r.Mouse(CaptureRig.Press, 100, 300); r.Mouse(CaptureRig.Move, 300, 500); r.Mouse(CaptureRig.Release, 300, 500); r.Mouse(CaptureRig.Move, 800, 600); r.Paste(); var a = r.O.Marks.Typing.A; True(a.X is > 100 and < 300 && a.Y is > 300 and < 500, $"the pointer beside the area: in the area all the same ({a})");
        r = new CaptureRig { Copied = "in" }; r.Mouse(CaptureRig.Move, 500, 20); r.Paste(); True(r.O.Marks.Typing.A.Y > 100, "on the bars: under them");
        foreach (var k in new[] { Kind.Color, Kind.Text, Kind.Video }) { r = new CaptureRig(k) { Copied = "x" }; r.Paste(); r.Sent("y"); True(r.Text == null && !r.O.Over && r.O.Said != null, $"{k}: nothing but a word about it"); r.Frame(); }
    }

    [Scenario("a click beside the clipboard panel, the switcher or the island over a capture only closes it: it picked the color underneath, or started an area; the next click is the capture's, and the keys meant for the panel don't reach it")]
    public static void ClicksOverCapture()
    {
        bool open = true; int closed = 0;
        Over(() => open, _ => { open = false; closed++; }, () => open, null, () =>
        {
            var r = new CaptureRig(Kind.Color); r.Click(400, 400); False(r.O.Over, "no color picked"); Eq(1, closed, "closed"); r.Click(400, 400); True(r.O.Over, "the next one picks it");
            open = true; r = new CaptureRig(); r.Mouse(CaptureRig.Press, 100, 100); r.Mouse(CaptureRig.Move, 300, 300); r.Mouse(CaptureRig.Release, 300, 300); True(r.O.Editor.Region == null, "dragged: no area"); r.Mouse(CaptureRig.Press, 100, 100); r.Mouse(CaptureRig.Move, 300, 300); r.Mouse(CaptureRig.Release, 300, 300); True(r.O.Editor.Region != null, "then one");
            open = true; r.Mouse(CaptureRig.Press, 200, 200); r.Mouse(CaptureRig.Release, 200, 200); r.Mouse(CaptureRig.Twice, 200, 200); r.Mouse(CaptureRig.Release, 200, 200); False(r.O.Over, "a double-click: the first closes, and the area isn't taken by the second alone"); r.Mouse(CaptureRig.Twice, 200, 200); True(r.O.Over, "a whole one takes it");
            open = true; r = new CaptureRig(); r.Mouse(CaptureRig.Right, 200, 200); False(r.O.Over, "a right-click closes the panel, not the capture"); r.Mouse(CaptureRig.Right, 200, 200); True(r.O.Over, "then the capture");
            open = true; r = new CaptureRig(Kind.Color); r.O.Contact(CaptureOverlay.Touch.Down, 5, new(300, 300), false, false, 1); r.O.Contact(CaptureOverlay.Touch.Move, 5, new(340, 300), false, false, 1.1); r.O.Contact(CaptureOverlay.Touch.Up, 5, new(340, 300), false, false, 1.2); False(r.O.Over || open, "a finger too"); r.O.Contact(CaptureOverlay.Touch.Down, 6, new(300, 300), false, false, 3); r.O.Contact(CaptureOverlay.Touch.Up, 6, new(300, 300), false, false, 3.1); True(r.O.Over, "and the next picks");
            open = true; r = new CaptureRig(Kind.Color); r.O.Handle(Win32.WM_MOUSEACTIVATE, 0); False(open, "the keyboard comes back with the press: closed then"); r.Click(400, 400); False(r.O.Over, "and the press is no more than that"); r.Click(400, 400); True(r.O.Over, "the next is");
            open = true; r = new CaptureRig { Copied = "in" }; r.Key(0x1B); r.Key(0x20); r.Type("t"); False(r.O.Over, "keys with the panel open are the panel's"); Eq(Tool.Region, r.O.Marks.Current, "T picks no tool"); r.Paste(own: true); Eq("in", r.Text, "but what it pastes arrives");
        });
    }

    [Scenario("Alt+Tab or Win+V in the middle of a drag: the button held since before isn't a click beside it, however long it's held and wherever it's let go; the next press is")]
    public static void HeldButtonIsNoClick()
    {
        var b = new short[8]; var w = new ButtonWatch { Read = i => { short s = b[i]; b[i] = (short)(s & ~1); return s; } }; short held = unchecked((short)0x8000);
        b[1] = (short)(held | 1); w.Start(); for (int i = 0; i < 9; i++) False(w.Pressed(), "held since before"); b[1] = 0; False(w.Pressed(), "let go"); b[1] = (short)(held | 1); True(w.Pressed(), "pressed again"); b[1] = 0;
        w.Start(); False(w.Pressed(), "nothing"); b[2] = 1; True(w.Pressed(), "a click over before anyone looked"); b[5] = 1; w.Start(); False(w.Pressed(), "one from before it opened");
        b[1] = held; w.Start(); b[2] = (short)(held | 1); True(w.Pressed(), "another button, during the drag"); b[1] = 1; True(w.Pressed(), "let go and clicked between two looks"); b[3] = 1; b[2] = 0; w.Pressed(); False(w.Pressed(), "Cancel isn't a button");
    }

    [Scenario("clipboard panel: open over the island, it stays when the island closes and gives the keyboard back, and types into your window from then on")]
    public static void PanelOutlivesTheIsland()
    {
        const nint island = 1, own = 2, yours = 3, other = 4; bool handed = false; bool Back(nint w) => w == island && handed;
        nint to = island;
        True(ClipPanel.StillOver(island, own, false, ref to, Back), "over the open island"); True(ClipPanel.StillOver(0, own, false, ref to, Back), "nothing in front for a moment"); Eq(island, to, "types there");
        nint elsewhere = island; False(ClipPanel.StillOver(other, own, false, ref elsewhere, Back), "another window, the island still open: closes");
        handed = true; True(ClipPanel.StillOver(yours, own, false, ref to, Back), "the island closed: still open"); Eq(yours, to, "and types into your window");
        True(ClipPanel.StillOver(yours, own, false, ref to, Back), "and stays"); False(ClipPanel.StillOver(other, own, false, ref to, Back), "another window after that: closes"); Eq(yours, to, "not typed there");
        True(ClipPanel.StillOver(own, own, true, ref to, Back), "its own search field"); False(ClipPanel.StillOver(yours, own, true, ref to, Back), "and away from it");
    }

    [Scenario("clipboard panel: a shortcut registered with Windows works while it's open, also where Ctrl+Alt writes a letter; other keys are the panel's")]
    public static void ShortcutsOverThePanel()
    {
        var down = new HashSet<int>(); var got = new List<string>();
        using var k = new PanelKeys { IsDown = vk => down.Contains(vk), Mask = () => { }, Post = a => a(), TextOf = (vk, _, _, _, alt) => !alt ? ((char)vk).ToString() : vk == 'I' ? "í" : "é",
            Registered = (m, vk) => m == (Win32.MOD_CONTROL | Win32.MOD_ALT) && vk == 'I' || m == Win32.MOD_CONTROL && vk == '4' };
        k.Pressed = key => got.Add(key.Text ?? "#" + key.Vk); k.Open = true;
        bool Tap(int vk, params int[] with) { foreach (int w in with) down.Add(w); bool kept = k.OnKey(vk, 0, true, 0, 1000); k.OnKey(vk, 0, false, 0, 1000); foreach (int w in with) down.Remove(w); return kept; }
        False(Tap('I', 0x11, 0x12), "Ctrl+Alt+I is the island's"); True(Tap('E', 0x11, 0x12), "Ctrl+Alt+E is a letter here"); True(Tap('I'), "I alone is typed");
        False(Tap('4', 0x11), "another app's Ctrl+4"); True(Tap('5', 0x11), "Ctrl+5 picks the fifth");
        Eq("é I #53", string.Join(" ", got), "what the panel got");
        // Windows' own answer, with keys no one has
        const uint F23 = 0x86, all = Win32.MOD_CONTROL | Win32.MOD_ALT | Win32.MOD_SHIFT; using var real = new PanelKeys();
        False(real.Registered(all, F23), "nobody's"); True(Win32.RegisterHotKey(0, 77, all, F23), "and still free after asking");
        try { True(real.Registered(all, F23), "someone's"); } finally { Win32.UnregisterHotKey(0, 77); }
    }

    [Scenario("while Windows runs a loop of its own (a drag out of the shelf, a menu, a folder window) timers and posted work go on, one turn at a time, also in a loop opened from inside one")]
    public static void TurnsInModalLoops()
    {
        var was = Ui.Turn; int turns = 0, deep = 0;
        try
        {
            Ui.Reset(); Ui.Turn = () => { turns++; Ui.InModal(); Ui.Drain(); Ui.RunTimers(); }; Ui.InModal(); Eq(0, turns, "the app's own loop turns by itself");
            bool posted = false, later = false; string got = Ui.Modal(() => { Ui.Post(() => posted = true); Ui.After(0, () => later = true); Ui.InModal(); return "end"; }); Eq("end", got, "what the loop ends with"); True(posted && later, "posted work and timers ran"); Eq(1, turns, "one turn, not one inside the other");
            Ui.InModal(); Eq(1, turns, "over: none"); Ui.Modal(() => { Ui.Post(() => Ui.Modal(() => { Ui.InModal(); deep = turns; return 0; })); Ui.InModal(); int n = turns; Ui.InModal(); Eq(n + 1, turns, "back in the first, it goes on"); return 0; }); True(deep == 3, $"a menu opened from a turn has its own ({deep})");
            try { Ui.Modal<int>(() => throw new InvalidOperationException()); } catch (InvalidOperationException) { } int before = turns; Ui.InModal(); Eq(before, turns, "one that failed is over too"); Ui.LeaveModal(); Ui.EnterModal(); Ui.InModal(); Eq(before + 1, turns, "an end without a beginning counts for nothing"); Ui.LeaveModal();
        }
        finally { Ui.Turn = was; Ui.Reset(); }
    }

    [Scenario("the text cursor in Isola's own windows is found where it's drawn, for the clipboard panel to open at it")]
    public static void OwnTextCursor()
    {
        if (Gfx.D2DDevice == null) Gfx.Init(true); using var off = new Offscreen(400, 100, 2); var c = new Canvas(); var tb = new TextBox(); tb.Set("abc");
        off.Draw(k => { c = k; tb.Draw(k, new Box(20, 30, 300, 24), 13, false, 0, Col.White); }); True(c.Caret == null, "not typed in: none");
        off.Draw(k => { k.C.Transform = Matrix3x2.CreateTranslation(100, 10) * k.C.Transform; tb.Draw(k, new Box(20, 30, 200, 24), 13, true, 0, Col.White); }); var b = c.Caret.Value; float s = b.X > 200 ? 2 : 1; True(b.X / s is > 135 and < 155, $"after the last letter, moved with what it's drawn in ({b.X})"); True(b.H > 0, "a line");
        off.Draw(k => { }); True(c.Caret == null, "gone with the box");
        // Isola's own folder window has one Windows keeps, and isn't drawn by Isola
        nint w = Win32.CreateWindowExW(0, "Static", "", Win32.WS_POPUP, 40, 40, 300, 60, 0, 0, 0, 0); True(w != 0, "a window (never shown)");
        try
        {
            Eq(null, TextCursor.Find(w), "no cursor in it");
            True(CreateCaret(w, 0, 2, 18) && SetCaretPos(30, 12), "a text cursor in it");
            var r = TextCursor.Find(w); True(r is { } q && q.Left > 40 && q.Height > 0, $"found in a window of Isola's own that isn't its drawing: {r?.Left},{r?.Top}");
        }
        finally { DestroyCaret(); Win32.DestroyWindow(w); }
    }

    [System.Runtime.InteropServices.DllImport("user32")] static extern bool CreateCaret(nint w, nint picture, int width, int height);
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool SetCaretPos(int x, int y);
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool DestroyCaret();
}
