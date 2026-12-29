namespace Isola.Shell;

/// <summary>How the window switcher was asked for.</summary>
/// <param name="Back">with Shift: from the other end</param>
/// <param name="Other">Win+Alt+Tab: the other of the two lists, all windows and the pointer's screen's</param>
/// <param name="Stays">it stays open without the keys held: Ctrl+Alt+Tab, or Alt+Tab with the two swapped</param>
/// <param name="App">Alt and the key over Tab: only the windows of the app in front</param>
/// <param name="Round">which press this was, for <see cref="SwitchKeys.Ended"/></param>
/// <param name="At">when the key went down, by <see cref="Environment.TickCount64"/>; 0 if that isn't known</param>
public readonly record struct SwitchAsk(bool Back, bool Other, bool Stays, int Round = 0, bool App = false, long At = 0);

/// <summary>
/// Alt+Tab for Isola's window switcher. Windows keeps Alt+Tab for itself and refuses it to every app, so it's picked out
/// of the keyboard's hook (see <see cref="PanelKeys"/>), on that hook's thread. This decides which presses are Isola's.
///
/// Whatever isn't clearly fine is left to Windows, whose own switcher then comes as it always did: the switcher is off, a
/// game has the screen to itself or may have, an anti-cheat runs beside the game in front, or Isola hasn't answered the
/// last press. A window running as administrator never gets here: Windows keeps its keys from the hook.
/// </summary>
public sealed class SwitchKeys
{
    volatile bool on, up;
    /// <summary>Alt+Tab is Isola's (the setting).</summary>
    public bool On { get => on; set { if (on == value) return; on = value; Changed(); } }
    /// <summary>The switcher is open with no key held (set by it).</summary>
    public bool Up { get => up; set { if (up == value) return; up = value; Changed(); } }
    internal Action Changed = () => { };

    /// <summary>Whether Windows' own switcher should answer this press. Asked on the hook's thread, so it has to be quick.</summary>
    public Func<bool> Theirs = () => false;
    /// <summary>Alt+Tab is the one that stays open, and Ctrl+Alt+Tab the one held (the setting).</summary>
    public volatile bool Stay;
    /// <summary>Alt and the key over Tab (` on most keyboards) goes through the windows of the app in front.</summary>
    public volatile bool AppKey;
    /// <summary>Whether that key is something else's for the window in front (it turns Japanese typing on and off). On the hook's thread.</summary>
    public Func<bool> AppKeyTaken = () => false;
    /// <summary>Space, and the key over Tab, while Alt is held: Alt+Space may be a shortcut of its own, Isola's launcher's to begin with.</summary>
    public Action<bool> Spaced = _ => { };
    public Action<bool, bool> Apped = (_, _) => { };
    /// <summary>All on the UI thread.</summary>
    public Action<SwitchAsk> Began = _ => { };
    /// <summary>Tab again: backwards with Shift; and whether it's the key held down, repeating.</summary>
    public Action<bool, bool> Stepped = (_, _) => { };
    public Action Released = () => { }, Cancelled = () => { };
    /// <summary>The clipboard panel is open over it: Esc is that one's. On the hook's thread.</summary>
    internal Func<bool> Panel = () => false;
    /// <summary>Ctrl came to it while Alt was held: from now on it stays open with nothing held, as if it had been Ctrl+Alt+Tab.</summary>
    public Action Kept = () => { };
    bool keeps;       // Ctrl does that in this one: not in one that Ctrl opened
    bool ctrlAlone;   // Ctrl was pressed while it's held open, and nothing with it: Ctrl and an arrow is another desktop's windows

    /// <summary>Alt is held from an Alt+Tab that was Isola's.</summary>
    volatile bool holding; volatile int round;
    internal bool Holding => holding;

    /// <summary>
    /// The switcher closed, whatever the keys did (Esc, a click, or Alt let go where the hook couldn't see it: over an
    /// administrator window, on the lock screen). Not when another press came meanwhile: that one's Alt is held.
    /// </summary>
    public void Ended(int which) { if (which == round) holding = false; }

    /// <summary>When a press was last left to Windows, by <see cref="Environment.TickCount64"/>.</summary>
    public long LeftAt => Interlocked.Read(ref leftAt);
    long leftAt = -100000;
    /// <summary>A press was left to Windows, with how long Isola had left something waiting. On the UI thread.</summary>
    public Action<long> Left = _ => { };
    /// <summary>When the key being looked at went down (the hook's thread only).</summary>
    internal long At;

    /// <summary>How long Isola may leave a press unanswered before the next ones are Windows' again.</summary>
    internal const long Answers = 400;

    const int Tab = 0x09, Esc = 0x1B, Space = 0x20, OverTab = 0x29 /*its place on the keyboard*/;
    /// <summary>What the key above Tab is on this keyboard: ` on a US one, ^ on a German one, each with its own code.</summary>
    internal static Func<uint> AppVk = () => Native.Win32.MapVirtualKeyW(OverTab, 1);
    static bool Alt(int vk) => vk is 0x12 or 0xA4 or 0xA5;
    static bool Ctrl(int vk) => vk is 0x11 or 0xA2 or 0xA3;

    /// <summary>A key as the hook sees it; true keeps it from everyone else.</summary>
    /// <param name="scan">where it is on the keyboard, whatever it types there</param>
    /// <param name="taken">keys whose press was kept: their release is too</param>
    /// <param name="unanswered">how long Isola's UI thread has left something waiting, in ms</param>
    /// <param name="tell">hands something to the UI thread, in order</param>
    /// <param name="mask">a key that does nothing, sent so the Alt let go under it opens no menu and Isola may come forward</param>
    internal bool OnKey(int vk, int scan, bool down, bool ctrl, bool shift, bool alt, bool win, HashSet<int> taken, long unanswered, Action<Action> tell, Action mask)
    {
        if (!on && !holding && !up) return false;
        if (!down)
        {
            // never kept: Windows would think Alt is still down
            if (Alt(vk) && holding) { if (keeps && ctrl && ctrlAlone) Keep(tell); else { holding = false; tell(() => Released()); } }
            return vk is Tab or Esc && taken.Remove(vk);
        }
        // Esc is kept with nothing held too. Its window used to get it, closed as it went down, and the rest of the press
        // went to the window behind: a fullscreen video ended with the Esc that was the switcher's. (Ctrl+Esc is Start's)
        if (vk == Esc && up && !alt && !ctrl && !win && !Panel())
        {
            if (taken.Add(vk)) tell(() => Cancelled());
            return true;
        }
        if (!alt) return false;   // open and not held, its keys come to its window as to any other
        if (Ctrl(vk)) { if (!ctrl) ctrlAlone = true; } else ctrlAlone = false;
        if (vk == Esc && (holding || up))
        {
            // Alt+Esc is Windows' too: it sends the window in front to the back
            taken.Add(vk); tell(() => Cancelled());
            return true;
        }
        // (open with nothing held, Alt may still be: from the Alt+Tab that opened it)
        if (vk == Space && (holding || up)) { bool held = !taken.Add(vk); tell(() => Spaced(held)); return true; }
        // (a Japanese keyboard has a key of its own there, and it doesn't type a character)
        bool app = AppKey && scan == OverTab && vk is >= 0xBA and <= 0xE2 && !ctrl && !win;
        if (app && (holding || up))
        {
            bool held = !taken.Add(vk); if (shift) mask();
            tell(() => Apped(shift, held));
            return true;
        }
        if (vk != Tab && !app) return false;
        bool again = taken.Contains(vk);
        if (!holding && !up)
        {
            if (again) return true;   // held down from one that has closed since, or that stays open and is on its way
            if (!on) return false;
            if (app && AppKeyTaken()) return false;
            if (unanswered > Answers || Theirs()) { Interlocked.Exchange(ref leftAt, Environment.TickCount64); tell(() => Left(unanswered)); return false; }
            // one app's windows are always held: that shortcut has no other to swap with
            bool stays = !app && ctrl != Stay;
            round++; holding = !stays; keeps = !ctrl; ctrlAlone = false;
            if (stays) up = true;   // at once, as in Keep
            var ask = new SwitchAsk(shift, win, stays, round, app, At);
            // a release Windows never told of (a busy moment, the lock screen) would make the first Space count as one held down
            taken.Remove(Space);
            taken.Add(vk); mask(); tell(() => Began(ask));
            return true;
        }
        // Isola stopped answering while it was open: the key does nothing rather than half of two switchers
        taken.Add(vk);
        // Windows doesn't see this Tab: Alt+Shift alone would change the keyboard's language when they're let go
        if (shift) mask();
        if (unanswered <= Answers) tell(() => Stepped(shift, again));
        if (keeps && ctrl && holding) Keep(tell);
        return true;
    }

    /// <summary>Up at once, not when the UI thread gets to it: a Tab in between would open another.</summary>
    void Keep(Action<Action> tell) { up = true; holding = false; tell(() => Kept()); }
}
