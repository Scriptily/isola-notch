using Isola.Native;
using Isola.Render;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.App;

// A shortcut in Settings: click it and press the keys. It used to be a text box to type "Ctrl+Alt+F1" into.
// Esc leaves the shortcut with no keys; a click anywhere else leaves it as it was.
public sealed unsafe partial class SettingsWindow
{
    string keyField;                 // the shortcut listening for its keys (a row's id), or null
    uint keyHeld;                    // the modifiers held while it listens
    readonly HashSet<int> keyDown = new();   // keys seen going down while it listens
    Action<string> keySet;
    string keySays;                  // what went wrong with the last try, in place of the row's line
    string keySaysFor;
    bool eatSysChar;                 // Alt+Space opens the window's menu on the character that follows it

    /// <summary>Every shortcut there is, to tell when the keys pressed are already another one's.</summary>
    static readonly (string id, string name, Func<Config, string> get)[] Shortcuts =
    {
        ("hks", "Open the launcher", c => c.SearchHotkey), ("hkt", "Show / hide the island", c => c.ToggleHotkey), ("hkopen", "Open the island", c => c.IslandHotkey), ("hkmute", "Mute the microphone", c => c.MuteHotkey),
        // (theirs also while Win+V or Win+. is used instead: they're there again when that's turned off)
        ("hkclip", "Clipboard shortcut", c => c.ClipboardHotkey), ("hkemoji", "Emoji shortcut", c => c.EmojiHotkey),
        ("hkstrip", "Show or hide the strip", c => c.StripHotkey), ("hkcap", "Capture", c => c.CaptureHotkey), ("hkrec", "Record the screen", c => c.RecordHotkey),
        ("hktext", "Copy text from the screen", c => c.TextHotkey), ("hkcolor", "Pick a color", c => c.ColorHotkey),
    };

    /// <summary>
    /// Why keys can't be a shortcut: someone else's already. Isola's own aside, that's Windows' and every app's own
    /// (copying, closing), then those a program registered, then those of programs that watch the keyboard themselves.
    /// </summary>
    string UsedBy(uint mods, uint vk)
    {
        if (work.ClipboardPanel && mods == Win32.MOD_WIN && (vk == 'V' && work.ClipboardWinV || vk is 0xBE or 0xBA && work.EmojiWinDot)) return $"{Hotkey.Format(mods, vk)} already opens Isola's {(vk == 'V' ? "clipboard panel" : "emoji")}";
        if (work.AltTab && work.AltTabSameApp && mods is Win32.MOD_ALT or (Win32.MOD_ALT | Win32.MOD_SHIFT) && vk == Shell.SwitchKeys.AppVk()) return $"{Hotkey.Format(mods, vk)} is Isola's window switcher's";
        if (OtherKeys.Windows(mods, vk) is { } w) return w;
        if (KeysUsed?.Invoke(mods, vk) == true) return $"{Hotkey.Format(mods, vk)} is already used by another app";
        return OtherKeys.Whose(mods, vk, 300) is { } who ? $"{who} uses {Hotkey.Format(mods, vk)}" : null;
    }
    internal Func<uint, uint, bool> KeysUsed;

    internal string KeyFieldForTest => keyField;
    internal string KeySaysForTest => keySays;
    /// <summary>The keys each shortcut's box was last drawn with.</summary>
    internal readonly Dictionary<string, string> KeysShownForTest = new();
    internal void KeyMessageForTest(uint m, int vk, uint mods) => KeyFieldMessage(m, vk, mods);

    void KeyRow(Layout L, string id, string title, string sub, string value, Action<string> set)
    {
        bool on = keyField == id;
        KeysShownForTest[id] = value;
        // one that's already set, and someone else has too
        string taken = null;
        if (!on && gatesOff == 0 && value.Length > 0 && app != null)
        {
            OtherKeys.Look(20, () => Ui.Post(() => dirty = true));
            taken = app.KeysTaken(value) ? $"{value} is already used by another app" : Hotkey.TryParse(value, out uint tm, out uint tk) && OtherKeys.Whose(tm, tk) is { } who ? $"{who} uses {value} too" : null;
        }
        bool no = keySaysFor == id && keySays != null, red = no || taken != null;
        string line = no ? keySays : on ? "Press the keys, or Esc for none" : taken ?? sub;
        var b = LabeledRow(L, id, title, line, 240, 52);
        float shake = no && !ux.ReduceMotion ? Shake(Ui.Clock.Now - keyNoAt) : 0;
        if (no && Ui.Clock.Now - keyNoAt < ShakeFor) dirty = true;
        var fb = new Box(b.Right - 220 + shake, b.CY - 17, 200, 34);
        float h = ux.HoverT("key:" + id);
        canvas.Fill(fb, Col.Black.A(on ? 0.45f : 0.3f - 0.08f * h), 8);
        // red for keys it can't have: they stay in the box with it, so it's seen which
        float bad = ux.Anim("key:no:" + id, red ? 1 : 0, SpringSpec.Snappy);
        if (bad > 0.01f) canvas.Fill(fb, Red.A(0.14f * bad), 8);
        canvas.Stroke(fb, Col.Mix(on ? Col.Hex(0x0a84ff) : Col.White.A(0.12f + 0.1f * h), Red, Math.Clamp(bad, 0, 1)), 8, on || red ? 1.5f : 1);
        var caps = no && keyTried != null ? keyTried.Split('+') : on ? Hotkey.Names(keyHeld, 0) : value.Length == 0 ? Array.Empty<string>() : value.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (caps.Length == 0)
            canvas.Text(on ? "Press the keys" : "None", fb, 12.5f, Col.White.A(on ? 0.65f : 0.4f), FontWeight.Medium, HAlign.Center);
        else
        {
            // each key as a key, centered in the field
            const float gap = 5, capH = 22;
            var w = caps.Select(k => Math.Max(26, canvas.Measure(k, 11.5f, FontWeight.SemiBold).w + 14)).ToArray();
            float x = fb.CX - (w.Sum() + gap * (caps.Length - 1)) / 2;
            for (int i = 0; i < caps.Length; i++)
            {
                var cap = new Box(x, fb.CY - capH / 2, w[i], capH);
                canvas.Fill(cap, Col.White.A(0.13f + 0.04f * h), 5);
                canvas.Stroke(cap, Col.White.A(0.1f), 5, 1);
                canvas.Text(caps[i], cap, 11.5f, Col.White.A(0.92f), FontWeight.SemiBold, HAlign.Center);
                x += w[i] + gap;
            }
        }
        ux.Add("key:" + id, fb, () => ListenForKeys(id, set), 8);
    }

    static readonly Color4 Red = Col.Hex(0xff453a);
    string keyTried; double keyNoAt = -10;
    /// <summary>A box shaking its head: from side to side, dying out, over about a third of a second.</summary>
    internal const double ShakeFor = 0.36;
    static readonly float[] ShakeTo = { 0, -10, 10, -6, 6, -3, 0 };
    internal static float Shake(double t)
    {
        if (t <= 0 || t >= ShakeFor) return 0;
        double at = t / ShakeFor * (ShakeTo.Length - 1); int i = (int)at;
        return (float)Ease.Lerp(ShakeTo[i], ShakeTo[i + 1], Ease.Smooth(at - i));
    }

    void ListenForKeys(string id, Action<string> set)
    {
        if (app != null) { KeysUsed = app.KeysUsed; OtherKeys.Look(2); }
        keyField = id; keySet = set; keyHeld = 0; keyDown.Clear(); keySays = null; keySaysFor = null; focusField = null;
        app?.PauseHotkeys(true, KeyCaught, hwnd);   // Isola's own shortcuts would act on the keys instead of arriving here
        dirty = true;
    }

    /// <summary>Stops listening, the shortcut as it was.</summary>
    void StopListening()
    {
        if (keyField == null) return;
        keyField = null; keySet = null; keyHeld = 0; keySays = null; keySaysFor = null;
        app?.PauseHotkeys(false);
        dirty = true;
    }

    void TakeKeys(string combo)
    {
        var set = keySet;
        keyField = null; keySet = null; keyHeld = 0; keySays = null; keySaysFor = null;
        app?.PauseHotkeys(false);
        set(combo);
        Changed();
    }

    void KeyNo(string why, string keys = null)
    {
        keySays = why; keySaysFor = keyField; keyTried = keys; keyNoAt = Ui.Clock.Now;
        dirty = true;
    }

    /// <summary>Keys pressed while it listens, picked out before anyone else had them.</summary>
    internal void KeyCaught(uint held, int vk)
    {
        if (keyField == null) return;
        dirty = true; keyHeld = held;
        if (vk == 0x1B && held == 0) TakeKeys(""); else Offer(held, vk);
    }

    /// <summary>The window's keyboard messages while a shortcut listens; true when it took the message.</summary>
    bool KeyFieldMessage(uint m, int vk, uint held)
    {
        const uint KeyDownM = 0x100, KeyUpM = 0x101, CharM = 0x102, SysDown = 0x104, SysUp = 0x105, SysCharM = 0x106;
        if (m == SysCharM && eatSysChar) { eatSysChar = false; return true; }
        if (keyField == null) return false;
        switch (m)
        {
            case CharM or SysCharM: return true;
            case KeyDownM or SysDown:
            {
                dirty = true;
                eatSysChar = m == SysDown;
                if (Hotkey.ModifierOf(vk) is { } mod && mod != 0) { keyHeld = held | mod; keySays = null; return true; }
                keyDown.Add(vk); keyHeld = held;
                if (vk == 0x1B && held == 0) { TakeKeys(""); return true; }
                Offer(held, vk);
                return true;
            }
            case KeyUpM or SysUp:
            {
                dirty = true;
                keyHeld = held;
                if (Hotkey.ModifierOf(vk) != 0) { keyHeld &= ~Hotkey.ModifierOf(vk); return true; }
                // PrintScreen only ever says it was let go. Any other key that was never pressed here went to whoever
                // has that shortcut: Windows sends its owner the press, and this window only the release
                if (!keyDown.Remove(vk))
                {
                    if (vk == 0x2C) Offer(held, vk);
                    else if (held != 0 && Hotkey.Format(held, (uint)vk) is { } theirs) KeyNo(OtherKeys.Windows(held, (uint)vk) ?? $"{theirs} is already used by another app", theirs);
                }
                return true;
            }
        }
        return false;
    }

    void Offer(uint held, int vk)
    {
        string combo = Hotkey.Format(held, (uint)vk);
        if (combo == null) { KeyNo("That key can't be in a shortcut"); return; }
        if (!Hotkey.TryParse(combo, out _, out _)) { KeyNo("Add Ctrl, Alt or Win to it", combo); return; }
        var other = Shortcuts.FirstOrDefault(s => s.id != keyField && Hotkey.Same(s.get(work), combo));
        if (other.id != null) { KeyNo($"{combo} is already \u201c{other.name}\u201d", combo); return; }
        if (UsedBy(held, (uint)vk) is { } theirs) { KeyNo(theirs, combo); return; }
        TakeKeys(combo);
    }

    /// <summary>The modifiers held now, as a shortcut has them.</summary>
    static uint HeldModifiers() =>
        (Win32.GetKeyState(0x11) < 0 ? Win32.MOD_CONTROL : 0) | (Win32.GetKeyState(0x12) < 0 ? Win32.MOD_ALT : 0)
        | (Win32.GetKeyState(0x10) < 0 ? Win32.MOD_SHIFT : 0) | (Win32.GetKeyState(0x5B) < 0 || Win32.GetKeyState(0x5C) < 0 ? Win32.MOD_WIN : 0);
}
