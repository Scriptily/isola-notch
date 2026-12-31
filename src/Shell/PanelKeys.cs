using System.Runtime.InteropServices;
using Isola.App;
using Isola.Native;

namespace Isola.Shell;

/// <summary>A key for the clipboard panel. <paramref name="Text"/> is what it types (null when it types nothing).</summary>
public readonly record struct PanelKey(int Vk, bool Ctrl, bool Shift, string Text);

/// <summary>
/// The clipboard panel's keys. The panel never takes the keyboard from the window you're in: taking it closes a file
/// being renamed, minimizes a fullscreen game, and leaves the paste waiting for the focus to come back. So while the
/// panel is open its keys are picked out before they reach that window (a low-level keyboard hook), and everything else
/// goes on as it was: Alt+Tab, the Windows key, volume keys.
///
/// The hook is there only while the panel is open, or while Win+V or Win+. opens it, or Alt+Tab the window switcher
/// (Windows keeps those shortcuts for itself and refuses them to every app, so they can only be caught this way). Nothing
/// it sees is kept or written down.
///
/// It has a thread of its own, so a busy moment in the island never holds up anyone's typing, and it lets every key
/// through again when the panel hasn't answered for a second.
/// </summary>
public sealed unsafe partial class PanelKeys : IDisposable
{
    public enum Goes { Through, ToPanel }

    /// <summary>A key for the panel, on the UI thread.</summary>
    public Action<PanelKey> Pressed;
    /// <summary>Win+V (false) or Win+. (true), on the UI thread.</summary>
    public Action<bool> Asked;
    /// <summary>Ctrl went down or up while the panel is open (its rows show their numbers), on the UI thread.</summary>
    public Action<bool> Control;
    /// <summary>The same for Shift (its line at the foot says what a click does then).</summary>
    public Action<bool> ShiftKey;
    /// <summary>The panel's own shortcuts, which Windows delivers by itself: never taken as one of the panel's keys.</summary>
    public (uint mods, uint vk)[] Shortcuts = Array.Empty<(uint, uint)>();

    volatile bool open, winV, winDot;
    /// <summary>The panel is open: its keys go to it.</summary>
    public bool Open { get => open; set { if (open == value) return; open = value; if (value) Interlocked.Exchange(ref waitingSince, 0); Sync(); } }
    /// <summary>Win+V is the panel's too.</summary>
    public bool WinV { get => winV; set { if (winV == value) return; winV = value; Sync(); } }

    /// <summary>Win+. and Win+; (Windows' emoji panel opens with both) are the panel's too.</summary>
    public bool WinDot { get => winDot; set { if (winDot == value) return; winDot = value; Sync(); } }

    /// <summary>Alt+Tab, for the window switcher: the same hook, so a key is looked at once.</summary>
    public readonly SwitchKeys Switch = new();
    /// <summary>The Windows key and the arrows, for arranging windows.</summary>
    public readonly ArrangeKeys Arrange = new();
    public PanelKeys() { Switch.Changed = Arrange.Changed = Sync; Switch.Panel = () => open; }

    /// <summary>
    /// A key that reached a window of Isola's and closed it (a number or Enter in the window switcher). While it's still down its
    /// repeats go nowhere, or they would be typed into the window that comes forward. Its release goes on: Windows saw it pressed.
    /// </summary>
    public int Spent { set => spent = value; }
    volatile int spent;

    /// <summary>
    /// Settings waits for a shortcut to be pressed: every key but the modifiers goes to it and to nobody else, while its
    /// window (<see cref="CatchFor"/>) is the one in front. On the UI thread.
    /// </summary>
    public Action<uint, int> Catch { get => caught; set { if (caught == value) return; caught = value; Sync(); } }
    volatile Action<uint, int> caught;
    public nint CatchFor;
    internal Func<nint> Front = Win32.GetForegroundWindow;

    // ---- deciding ----------------------------------------------------------------------------------------------

    static bool Modifier(int vk) => vk is >= 0x10 and <= 0x12 or >= 0xA0 and <= 0xA5 or 0x5B or 0x5C or 0x14 or 0x90 or 0x91;
    /// <summary>Keys that type: letters, digits, the number pad, Space and the punctuation keys.</summary>
    static bool Types(int vk) => vk is 0x20 or >= '0' and <= '9' or >= 'A' and <= 'Z' or >= 0x60 and <= 0x6F or >= 0xBA and <= 0xC0 or >= 0xDB and <= 0xDF or 0xE2;
    /// <summary>Keys the panel works with: arrows, Home, End, Page Up and Down, Enter, Esc, Tab, Backspace, Delete, Insert, the menu key and F1.</summary>
    static bool Works(int vk) => vk is >= 0x21 and <= 0x28 or 0x0D or 0x1B or 0x09 or 0x08 or 0x2E or 0x2D or 0x5D or 0x70;

    /// <summary>
    /// Whether a key pressed with the panel open is the panel's, and what it types. Windows' own shortcuts (with the
    /// Windows key, Alt+Tab, Ctrl+Esc) and the keys that belong to no window (volume, media, Print Screen) go through.
    /// </summary>
    /// <param name="text">what the key types with the modifiers held, in the front window's keyboard layout</param>
    internal static (Goes goes, PanelKey key) Decide(int vk, bool ctrl, bool shift, bool alt, bool win, (uint mods, uint vk)[] shortcuts, Func<string> text)
    {
        uint mods = (ctrl ? Win32.MOD_CONTROL : 0) | (alt ? Win32.MOD_ALT : 0) | (shift ? Win32.MOD_SHIFT : 0) | (win ? Win32.MOD_WIN : 0);
        if (Modifier(vk) || win || mods != 0 && Array.IndexOf(shortcuts, (mods, (uint)vk)) >= 0) return (Goes.Through, default);
        if (alt && !ctrl)
            // Alt+F4 would close the window behind; it's meant for what's in front of you
            return vk == 0x73 ? (Goes.ToPanel, new PanelKey(0x1B, false, false, null)) : (Goes.Through, default);
        if (alt)
        {
            // AltGr is Ctrl and Alt to Windows: letters on many keyboards, someone's shortcut otherwise
            string t = Types(vk) ? text() : null;
            return string.IsNullOrEmpty(t) ? (Goes.Through, default) : (Goes.ToPanel, new PanelKey(vk, false, shift, t));
        }
        if (vk == 0xE7) return (Goes.ToPanel, new PanelKey(vk, false, false, text()));   // a character sent by a program (the touch keyboard, dictation)
        if (vk == 0x1B && ctrl) return (Goes.Through, default);   // Start, and with Shift the Task Manager
        if (Works(vk)) return (Goes.ToPanel, new PanelKey(vk, ctrl, shift, null));
        if (!Types(vk)) return (Goes.Through, default);
        return (Goes.ToPanel, new PanelKey(vk, ctrl, shift, ctrl ? null : text()));
    }

    // ---- the hook ----------------------------------------------------------------------------------------------

    const long Answers = 1000;
    readonly HashSet<int> taken = new();   // keys whose press was kept: their release is too (the hook's thread only)
    long waitingSince; int waiting;
    long closing;

    /// <summary>Which keys are down now, and what one types (tests have their own).</summary>
    internal Func<int, bool> IsDown = vk => (Win32.GetAsyncKeyState(vk) & 0x8000) != 0;
    internal Func<int, int, bool, bool, bool, string> TextOf = Typed;
    /// <summary>
    /// Whether these keys are a shortcut someone has registered with Windows, Isola or another app: Windows sets those
    /// off whatever has the keyboard, and so they work over the panel too. (Asked for and let go of at once.)
    /// </summary>
    internal Func<uint, uint, bool> Registered = (mods, vk) =>
    {
        if (!Win32.RegisterHotKey(0, 1, mods | Win32.MOD_NOREPEAT, vk)) return true;
        Win32.UnregisterHotKey(0, 1);
        return false;
    };
    internal Action Mask = () => Send(stackalloc (ushort, bool)[] { (0xE8, false), (0xE8, true) });
    internal Action<Action> Post = a => Ui.Post(a);

    /// <summary>
    /// Caps Lock and the keys that change the keyboard's language, for their notices (whether it was let go). While the
    /// hook is there they come from it, and not from raw input: Windows doesn't call the hook of a program that listens
    /// to raw input while one of its own windows is in front (seen on Windows 11), and with Settings or the window
    /// switcher in front, Win+V and Alt+Tab were Windows' again.
    /// </summary>
    public Action<int, bool> Seen;
    /// <summary>The hook is there or isn't any more (on the UI thread).</summary>
    public Action RunningChanged;
    public bool Running => thread != null;

    static bool ForNotices(int vk, bool down) => down ? vk == 0x14 : vk is 0x20 or 0x10 or 0xA0 or 0xA1 or 0x12 or 0xA4 or 0xA5 or 0x5B or 0x5C;

    /// <summary>
    /// Windows takes this key for held, though its press was kept: it lets one through all the same when the hook answers
    /// too late (a game loading). Its release goes on then, or the key would seem to be held from there on, and every
    /// Ctrl or Shift pressed after it to be part of a shortcut.
    /// </summary>
    bool SawItDown(int vk) => IsDown(vk);

    /// <summary>True keeps the key from everyone else.</summary>
    internal bool OnKey(int vk, int scan, bool down, nint extra, long now)
    {
        if (extra == Win32.OwnButton) return false;   // the paste Isola sends itself
        if (Seen != null && ForNotices(vk, down)) Post(() => Seen(vk, !down));
        if ((Switch.On || Switch.Up || Switch.Holding) && Switch.OnKey(vk, scan, down, IsDown(0x11), IsDown(0x10), IsDown(0x12), IsDown(0x5B) || IsDown(0x5C), taken,
            waitingSince is var s && s != 0 ? now - s : 0, a => Tell(a, now), Mask)) return down || !SawItDown(vk);
        if ((Arrange.On || Arrange.Held || !down && taken.Contains(vk)) && !(open && vk == 0x1B) && Arrange.OnKey(vk, down, IsDown(0x11), IsDown(0x10), IsDown(0x12), IsDown(0x5B) || IsDown(0x5C), taken,
            waitingSince is var u && u != 0 ? now - u : 0, a => Tell(a, now), Mask)) return down || !SawItDown(vk);
        if (!down) { if (open && vk is 0x11 or 0xA2 or 0xA3) Tell(() => Control?.Invoke(false), now); if (open && vk is 0x10 or 0xA0 or 0xA1) Tell(() => ShiftKey?.Invoke(false), now); return taken.Remove(vk) && !SawItDown(vk); }
        if (vk == spent) { if (IsDown(vk)) return true; spent = 0; }
        bool ctrl = IsDown(0x11), shift = IsDown(0x10), alt = IsDown(0x12), win = IsDown(0x5B) || IsDown(0x5C);
        if (caught is { } to && !Modifier(vk) && Front() == CatchFor)
        {
            // (the Windows key or Alt let go after a key nobody saw would open Start, or the window's menu)
            if (taken.Add(vk)) { if (win || alt) Mask(); Tell(() => to((ctrl ? Win32.MOD_CONTROL : 0) | (alt ? Win32.MOD_ALT : 0) | (shift ? Win32.MOD_SHIFT : 0) | (win ? Win32.MOD_WIN : 0), vk), now); }
            return true;
        }
        if (win && !ctrl && !shift && !alt && (winV && vk == 'V' || winDot && (vk is 0xBE or 0xBA)))
        {
            if (taken.Add(vk))
            {
                // Windows opens Start when the Windows key was pressed alone, and it never saw the other
                Mask();
                Tell(() => Asked?.Invoke(vk != 'V'), now);
            }
            return true;
        }
        // the Enter that chose a row, still held: its repeats would type into the window the paste goes to
        if (!open) return taken.Contains(vk);
        // the panel hasn't answered for a second: better its keys do nothing than nobody's do anything
        if (waitingSince is var w && w != 0 && now - w > Answers) return false;
        if (vk is 0x11 or 0xA2 or 0xA3) Tell(() => Control?.Invoke(true), now);
        if (vk is 0x10 or 0xA0 or 0xA1) Tell(() => ShiftKey?.Invoke(true), now);
        var (goes, key) = Decide(vk, ctrl, shift, alt, win, Shortcuts, () => TextOf(vk, scan, shift, ctrl, alt));
        if (goes == Goes.Through) return false;
        // where Ctrl and Alt write letters, Ctrl+Alt+I would search for one and the island's shortcut do nothing
        if ((ctrl || alt) && !taken.Contains(vk) && Registered((ctrl ? Win32.MOD_CONTROL : 0) | (alt ? Win32.MOD_ALT : 0) | (shift ? Win32.MOD_SHIFT : 0), (uint)vk)) return false;
        taken.Add(vk);
        Tell(() => Pressed?.Invoke(key), now);
        return true;
    }

    void Tell(Action a, long now)
    {
        if (Interlocked.Increment(ref waiting) == 1) Interlocked.Exchange(ref waitingSince, now);
        Post(() =>
        {
            if (Interlocked.Decrement(ref waiting) == 0) Interlocked.Exchange(ref waitingSince, 0);
            a();
        });
    }

    /// <summary>What a key types in the front window's layout. A dead key types nothing: the search ignores accents.</summary>
    static string Typed(int vk, int scan, bool shift, bool ctrl, bool alt)
    {
        if (vk == 0xE7) return ((char)scan).ToString();
        byte* state = stackalloc byte[256]; new Span<byte>(state, 256).Clear();
        if (shift) state[0x10] = 0x80; if (ctrl) state[0x11] = 0x80; if (alt) state[0x12] = 0x80;
        if ((Win32.GetKeyState(0x14) & 1) != 0) state[0x14] = 1;
        state[vk] = 0x80;
        char* b = stackalloc char[8];
        nint layout = Win32.GetKeyboardLayout(Win32.GetWindowThreadProcessId(Win32.GetForegroundWindow(), out _));
        int n = ToUnicodeEx((uint)vk, (uint)scan, state, b, 8, 4 /*leave the keyboard's own state alone*/, layout);
        return n > 0 && b[0] >= 32 ? new string(b, 0, n) : null;
    }

    // ---- its thread --------------------------------------------------------------------------------------------

    static PanelKeys current;
    Thread thread; uint threadId; nint hook;
    readonly object gate = new();
    const uint WM_LOOK = Win32.WM_APP + 9, WM_AGAIN = Win32.WM_APP + 10;

    /// <summary>
    /// Puts the hook in anew. Windows drops one without a word when it once answered too slowly (a computer waking up, a
    /// game loading), and Win+V and Alt+Tab would be Windows' until Isola is restarted.
    /// </summary>
    public void Again() { lock (gate) if (thread != null) PostThreadMessageW(threadId, WM_AGAIN, 0, 0); }

    /// <summary>Windows didn't let the keys be picked out: the panel takes the keyboard, as a window does.</summary>
    public bool Refused => refused;
    volatile bool refused;

    bool Wanted => open || caught != null || winV || winDot || Switch.On || Switch.Up || Switch.Holding || Arrange.On || Arrange.Held;

    void Sync()
    {
        lock (gate)
        {
            if (Wanted && thread == null)
            {
                current = this;
                refused = false;
                thread = new Thread(Run) { IsBackground = true, Name = "panel keys", Priority = ThreadPriority.Highest };
                using var ready = new ManualResetEventSlim();
                started = ready;
                thread.Start();
                ready.Wait(250);
                started = null;
                RunningChanged?.Invoke();
            }
            else if (thread != null) PostThreadMessageW(threadId, WM_LOOK, 0, 0);
        }
    }
    volatile ManualResetEventSlim started;

    void Run()
    {
        threadId = Win32.GetCurrentThreadId();
        Win32.PeekMessageW(out _, 0, 0, 0, 0);   // makes its message queue
        hook = SetWindowsHookExW(13 /*WH_KEYBOARD_LL*/, &Hook, Win32.GetModuleHandleW(null), 0);
        if (hook == 0) { refused = true; Log.W("keys", $"Windows refused the panel its keys ({Marshal.GetLastPInvokeError()})"); }
        try { started?.Set(); } catch { }
        nuint timer = 0;
        while (GetMessageW(out var m, 0, 0, 0) > 0)
        {
            if (m.message == WM_AGAIN)
            {
                nint fresh = SetWindowsHookExW(13, &Hook, Win32.GetModuleHandleW(null), 0);
                if (fresh != 0) { if (hook != 0) UnhookWindowsHookEx(hook); hook = fresh; refused = false; }
                continue;
            }
            if (m.message is not (WM_LOOK or 0x113 /*WM_TIMER*/)) continue;
            if (Wanted) { closing = 0; continue; }
            // a key that closed the panel is let go a moment later: its release is still kept from the window behind
            long now = Environment.TickCount64;
            if (closing == 0) closing = now;
            if (taken.Count > 0 && now - closing < Answers) { if (timer == 0) timer = SetTimer(0, 0, 40, 0); continue; }
            lock (gate)
            {
                if (Wanted) { closing = 0; continue; }
                if (hook != 0) UnhookWindowsHookEx(hook);
                hook = 0; taken.Clear(); closing = 0; thread = null;
                if (timer != 0) KillTimer(0, timer);
                Post(() => RunningChanged?.Invoke());
                return;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public nint extra; }

    [UnmanagedCallersOnly]
    static nint Hook(int code, nint w, nint l)
    {
        if (code >= 0 && current is { } me)
        {
            try
            {
                var k = (KBDLLHOOKSTRUCT*)l;
                long now = Environment.TickCount64;
                me.Switch.At = now - unchecked((uint)now - k->time);   // Windows stamps the key as it's pressed; the hook may be called later
                if (me.OnKey((int)k->vkCode, (int)k->scanCode, (k->flags & 0x80) == 0, k->extra, now)) return 1;
            }
            catch { }   // whatever it was, the key goes on to where it was going
        }
        return CallNextHookEx(0, code, w, l);
    }

    public void Dispose() { winV = winDot = false; open = false; Switch.On = Switch.Up = false; Arrange.On = Arrange.Held = false; lock (gate) if (thread != null) PostThreadMessageW(threadId, WM_LOOK, 0, 0); }

    // ---- sending keys -------------------------------------------------------------------------------------------

    /// <summary>Presses and releases, marked as Isola's own.</summary>
    internal static void Send(ReadOnlySpan<(ushort vk, bool up)> keys)
    {
        byte* i = stackalloc byte[40 * keys.Length]; new Span<byte>(i, 40 * keys.Length).Clear();
        for (int n = 0; n < keys.Length; n++)
        {
            byte* one = i + 40 * n;   // INPUT: its type, then KEYBDINPUT from byte 8
            *(uint*)one = 1;
            *(ushort*)(one + 8) = keys[n].vk;
            *(ushort*)(one + 10) = (ushort)MapVirtualKeyW(keys[n].vk, 0);
            *(uint*)(one + 12) = (keys[n].up ? 2u : 0) | (keys[n].vk is 0x2D or 0x5B or 0x5C or 0xA3 or 0xA5 ? 1u : 0);   // the keys of the extended set
            *(nint*)(one + 24) = Win32.OwnButton;
        }
        Win32.SendInput((uint)keys.Length, i, 40);
    }

    /// <summary>
    /// Types text as it is, leaving the clipboard alone. The modifiers held for the key that chose it are let go first
    /// (an emoji typed under Ctrl is a shortcut to some apps), and pressed again after when more is to come: the next
    /// Shift+Enter is still Shift+Enter.
    /// </summary>
    internal static List<(ushort vk, ushort ch, bool up)> Typing(string text, Func<int, bool> held, bool again)
    {
        var k = new List<(ushort, ushort, bool)>();
        var mods = new ushort[] { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C }.Where(m => held(m)).ToList();
        foreach (var m in mods) k.Add((m, 0, true));
        foreach (char ch in text) { k.Add((0, ch, false)); k.Add((0, ch, true)); }
        if (again) foreach (var m in mods) k.Add((m, 0, false));
        return k;
    }

    /// <summary>
    /// The presses in the pieces they're sent in, a moment apart. Windows 11's Notepad loses or repeats characters that
    /// come faster than it reads them: a kaomoji sent at once arrived cut short half the time. One emoji, however many
    /// characters it's made of, is one piece.
    /// </summary>
    internal static List<List<(ushort vk, ushort ch, bool up)>> Pieces(string text, Func<int, bool> held, bool again)
    {
        var all = Typing(text, held, again); var pieces = new List<List<(ushort, ushort, bool)>>();
        int first = all.TakeWhile(k => k.vk != 0).Count(), at = first;
        for (int i = 0; i < text.Length; )
        {
            int n = System.Globalization.StringInfo.GetNextTextElementLength(text, i);
            pieces.Add(all.GetRange(pieces.Count == 0 ? 0 : at, 2 * n + (pieces.Count == 0 ? first : 0)));
            at += 2 * n; i += n;
        }
        if (pieces.Count > 0) pieces[^1].AddRange(all.Skip(at));
        return pieces;
    }

    static Task sending = Task.CompletedTask;

    /// <summary>Types it into <paramref name="to"/>, after whatever is still being typed, and stops if another window comes forward.</summary>
    internal static void SendText(string text, bool again, nint to)
    {
        var pieces = Pieces(text, vk => Win32.GetAsyncKeyState(vk) < 0, again);
        if (pieces.Count == 1 && sending.IsCompleted) { SendPiece(pieces[0]); return; }
        sending = sending.ContinueWith(_ =>
        {
            foreach (var p in pieces)
            {
                if (Win32.GetForegroundWindow() != to) { SendPiece(pieces[^1].Where(k => k.vk != 0).ToList()); return; }   // the keys let go for it are still pressed again
                SendPiece(p); Thread.Sleep(8);
            }
        }, TaskScheduler.Default);
    }

    static void SendPiece(List<(ushort vk, ushort ch, bool up)> keys)
    {
        if (keys.Count == 0) return;
        var i = new byte[40 * keys.Count];
        fixed (byte* p = i)
        {
            for (int n = 0; n < keys.Count; n++)
            {
                byte* one = p + 40 * n; var (vk, ch, up) = keys[n];
                *(uint*)one = 1;
                *(ushort*)(one + 8) = vk;
                *(ushort*)(one + 10) = vk == 0 ? ch : (ushort)MapVirtualKeyW(vk, 0);
                *(uint*)(one + 12) = (up ? 2u : 0) | (vk == 0 ? 4u : vk is 0x5B or 0x5C or 0xA3 or 0xA5 ? 1u : 0);
                *(nint*)(one + 24) = Win32.OwnButton;
            }
            Win32.SendInput((uint)keys.Count, p, 40);
        }
    }

    [LibraryImport("user32.dll", SetLastError = true)] private static partial nint SetWindowsHookExW(int id, delegate* unmanaged<int, nint, nint, nint> proc, nint mod, uint thread);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool UnhookWindowsHookEx(nint h);
    [LibraryImport("user32.dll")] private static partial nint CallNextHookEx(nint h, int code, nint w, nint l);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostThreadMessageW(uint thread, uint msg, nint w, nint l);
    [LibraryImport("user32.dll")] private static partial int GetMessageW(out MSG m, nint h, uint min, uint max);
    [LibraryImport("user32.dll")] private static partial nuint SetTimer(nint h, nuint id, uint ms, nint proc);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool KillTimer(nint h, nuint id);
    [LibraryImport("user32.dll")] private static partial int ToUnicodeEx(uint vk, uint scan, byte* state, char* buf, int size, uint flags, nint layout);
    [LibraryImport("user32.dll")] private static partial uint MapVirtualKeyW(uint code, uint type);
}

/// <summary>Pasting into the window in front: the same keys a person would press.</summary>
public static class PasteKeys
{
    /// <summary>
    /// The presses for a paste, given the modifiers still held from the key that chose the row: Ctrl+V, or Shift+Insert
    /// where Ctrl+V isn't paste. What's held is let go first (Ctrl+Shift+V or Alt+V is something else): Shift before
    /// Ctrl goes down (let go under it, the two are Windows' shortcut for another keyboard language), the others under
    /// it, and Ctrl last to come up when it wasn't held, so an Alt let go opens no menu and a Windows key no Start.
    /// </summary>
    /// <param name="again">more is to come: a Shift still held is pressed again after, so the next Shift+click is one</param>
    internal static List<(ushort vk, bool up)> For(bool shiftInsert, Func<int, bool> held, bool again = false)
    {
        var k = new List<(ushort, bool)>();
        bool ctrl = held(0xA2) || held(0xA3);
        var shifts = new ushort[] { 0xA0, 0xA1 }.Where(m => held(m)).ToList();
        foreach (var m in shifts) k.Add((m, true));
        if (!ctrl) k.Add((0xA2, false));
        foreach (ushort m in new ushort[] { 0xA4, 0xA5, 0x5B, 0x5C }) if (held(m)) k.Add((m, true));
        if (!shiftInsert)
        {
            k.Add(('V', false)); k.Add(('V', true));
            if (!ctrl) k.Add((0xA2, true));
            Again();
            return k;
        }
        if (!ctrl) k.Add((0xA2, true)); else foreach (ushort m in new ushort[] { 0xA2, 0xA3 }) if (held(m)) k.Add((m, true));
        k.Add((0xA0, false)); k.Add((0x2D, false)); k.Add((0x2D, true)); k.Add((0xA0, true));
        Again();
        return k;

        void Again() { if (again) foreach (var m in shifts) k.Add((m, false)); }
    }

    /// <summary>Terminals where Ctrl+V types a control character and Shift+Insert pastes: Git Bash's mintty, PuTTY and KiTTY.</summary>
    internal static bool ShiftInsert(string cls) => cls is "mintty" or "PuTTY" or "KiTTY";
}
