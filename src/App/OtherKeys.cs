using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Isola.Native;

namespace Isola.App;

/// <summary>
/// Whose a shortcut already is, asked without pressing it: Windows' own, and those of programs that watch the keyboard
/// themselves. (Most programs register theirs with Windows, which says so when Isola asks for the same one: that's
/// <see cref="App.KeysUsed"/>.) The two that many people have say theirs in files: AutoHotkey in the script it's running,
/// PowerToys in its settings. Any other program that watches the keyboard can't be told from outside.
/// </summary>
public static unsafe partial class OtherKeys
{
    const uint C = Win32.MOD_CONTROL, A = Win32.MOD_ALT, S = Win32.MOD_SHIFT, W = Win32.MOD_WIN;

    // ---- Windows' own ------------------------------------------------------------------------------------------

    static readonly Dictionary<(uint, uint), string> Named = new()
    {
        [(W, 'V')] = "the clipboard history", [(W, 0xBE)] = "the emoji picker", [(W, 0xBA)] = "the emoji picker", [(W, 'E')] = "File Explorer", [(W, 'D')] = "the desktop",
        [(W, 'L')] = "locking the PC", [(W, 'R')] = "Run", [(W, 'I')] = "its Settings", [(W, 'S')] = "search", [(W, 'Q')] = "search", [(W, 'A')] = "quick settings", [(W, 'N')] = "its notifications",
        [(W, 'G')] = "Game Bar", [(W, 'H')] = "voice typing", [(W, 'K')] = "casting", [(W, 'P')] = "choosing screens", [(W, 'W')] = "widgets", [(W, 'X')] = "the Start button's menu", [(W, 'Z')] = "snap layouts",
        [(W, 'C')] = "Copilot", [(W, 0x09)] = "Task View", [(W, 0x20)] = "the keyboard's language", [(W, 0x2C)] = "screenshots", [(W | S, 'S')] = "the Snipping Tool", [(W | S, 'R')] = "the Snipping Tool", [(W | S, 'T')] = "copying text from the screen",
        [(A, 0x09)] = "switching windows", [(A | S, 0x09)] = "switching windows", [(A | C, 0x09)] = "switching windows", [(W | A, 0x09)] = "switching windows", [(A, 0x1B)] = "switching windows", [(A, 0x73)] = "closing a window",
        [(C, 0x1B)] = "Start", [(C | S, 0x1B)] = "Task Manager", [(C | A, 0x2E)] = "its security screen", [(W | C, 'D')] = "a new desktop", [(W | C, 0x73)] = "closing a desktop", [(W | C, 0x25)] = "switching desktops", [(W | C, 0x27)] = "switching desktops",
        [(W | A, 'R')] = "recording the screen", [(W | A, 0x2C)] = "screenshots", [(W | A, 'G')] = "recording the screen", [(W | A, 'B')] = "HDR", [(W | A, 'D')] = "the clock", [(W | A, 'K')] = "muting a call", [(W | A, 'H')] = "voice typing",
        [(W | C, 'V')] = "sound outputs", [(W | C, 'Q')] = "Quick Assist", [(W | C, 'L')] = "live captions", [(W | C, 0x0D)] = "Narrator", [(W | C, 'O')] = "the keyboard on screen", [(W | C, 'C')] = "color filters", [(W | C, 'F')] = "finding PCs",
        [(W | C | S, 'B')] = "restarting the graphics driver", [(C, 'C')] = "copying", [(C, 'V')] = "pasting", [(C, 'X')] = "cutting", [(C, 'Z')] = "undo", [(C, 'Y')] = "redo", [(C, 'A')] = "selecting everything",
    };
    // the rest it has with the Windows key: a taskbar button's number, the arrows that place a window, zoom, and so on
    static bool WithWin(uint vk) => vk is >= '0' and <= '9' or >= 0x25 and <= 0x28 or 0x24 or 0xBB or 0xBD or 0x6B or 0x6D or 0xBF or 0xBC or 0x1B or 0x13 or 'B' or 'F' or 'J' or 'M' or 'O' or 'T' or 'U' or 'Y' or 0x70;
    static bool Editing(uint vk) => vk is >= 0x21 and <= 0x28 or 0x08 or 0x09 or 0x0D or 0x2D or 0x2E;

    /// <summary>What to say when Windows, or every app there is, needs these keys; or null.</summary>
    public static string Windows(uint mods, uint vk)
    {
        string keys = Hotkey.Format(mods, vk);
        if (Named.TryGetValue((mods, vk), out string what)) return mods == C && vk < 0x80 && vk >= 'A' ? $"Every app uses {keys} for {what}" : $"Windows uses {keys} for {what}";
        if (mods == W && WithWin(vk) || mods == (W | S) && (vk is >= 0x25 and <= 0x28 or 'M' or 'V' or >= '0' and <= '9') || mods == (W | A) && (vk is >= 0x25 and <= 0x28 or >= '0' and <= '9' or 0x0D) || mods == (W | C) && (vk is >= '0' and <= '9' or 'N' or 'M' or 'S'))
            return $"Windows uses {keys}";
        if (mods == C && (vk is 'S' or 'F' or 'P' or 'N' or 'O' or 'W' or 'T' || Editing(vk)) || mods == (C | S) && (Editing(vk) && vk != 0x2E && vk != 0x0D || vk == 'Z' || vk == 'V')) return $"Too many apps use {keys}";
        // it's how capitals are typed and text is selected
        if (mods == S && !(vk is >= 0x70 and <= 0x87 or 0x2C or 0x13 or 0x91)) return $"{keys} is for typing. Add Ctrl, Alt or Win";
        return null;
    }

    // ---- programs that watch the keyboard ----------------------------------------------------------------------

    /// <summary>A shortcut a program says it has; <paramref name="Any"/>: with whatever else is held.</summary>
    public readonly record struct Taken(string Who, uint Mods, uint Vk, bool Any = false);
    static volatile IReadOnlyList<Taken> found = [];
    static Task looking = Task.CompletedTask; static long lookedAt = long.MinValue / 2;
    /// <summary>What they have, read again (tests say their own).</summary>
    internal static Func<List<Taken>> Read = ReadAll;

    /// <summary>Looks again, off this thread, unless it was only just done.</summary>
    public static void Look(double atMost, Action done = null)
    {
        long now = Environment.TickCount64;
        if (!looking.IsCompleted || now - lookedAt < atMost * 1000) return;
        lookedAt = now;
        looking = Task.Run(() => { try { found = Read(); } catch (Exception ex) { Log.D("keys", "couldn't look at other programs' shortcuts: " + ex.Message); } done?.Invoke(); });
    }

    /// <summary>"PowerToys", "An AutoHotkey script", or null.</summary>
    /// <param name="wait">for a look that's under way, this long at most (ms)</param>
    public static string Whose(uint mods, uint vk, int wait = 0)
    {
        if (wait > 0) try { looking.Wait(wait); } catch { }
        foreach (var t in found) if (t.Vk == vk && (t.Mods == mods || t.Any && (t.Mods & mods) == t.Mods)) return t.Who;
        return null;
    }

    static List<Taken> ReadAll()
    {
        var l = new List<Taken>();
        foreach (var p in System.Diagnostics.Process.GetProcesses())
            using (p)
                try
                {
                    if (p.ProcessName.StartsWith("AutoHotkey", StringComparison.OrdinalIgnoreCase)) { if (Script(p.Id, p.MainModule?.FileName) is { } f) Ahk(f, l, new(StringComparer.OrdinalIgnoreCase)); }
                    else if (p.ProcessName.Equals("PowerToys", StringComparison.OrdinalIgnoreCase)) PowerToys(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys"), l);
                }
                catch { }   // another account's, or gone meanwhile
        if (l.Count > 0) Log.D("keys", $"other programs' own shortcuts: {string.Join(", ", l.GroupBy(t => t.Who).Select(g => $"{g.Count()} of {g.Key}"))}");
        return l;
    }

    /// <summary>The script an AutoHotkey is running: the one it was started with, or its default beside it or in Documents.</summary>
    static string Script(int pid, string exe)
    {
        string line = CommandLine(pid) ?? "";
        if (ScriptIn().Match(line) is { Success: true } m && (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) is var f && File.Exists(f)) return f;
        foreach (string d in new[] { Path.ChangeExtension(exe ?? "", ".ahk"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AutoHotkey.ahk") }) if (File.Exists(d)) return d;
        return null;
    }

    static string CommandLine(int pid)
    {
        nint h = Win32.OpenProcess(0x1000 /*PROCESS_QUERY_LIMITED_INFORMATION*/, false, (uint)pid);
        if (h == 0) return null;
        try
        {
            var b = new byte[70_000];   // a UNICODE_STRING, then its text
            fixed (byte* p = b)
                return NtQueryInformationProcess(h, 60 /*ProcessCommandLineInformation*/, (nint)p, (uint)b.Length, out _) == 0 ? new string(*(char**)(p + 8), 0, *(ushort*)p / 2) : null;
        }
        finally { Win32.CloseHandle(h); }
    }

    /// <summary>The hotkeys in a script and in what it includes: "^!j::" and Hotkey("^!j", ...).</summary>
    internal static void Ahk(string file, List<Taken> into, HashSet<string> read)
    {
        if (read.Count > 40 || !read.Add(Path.GetFullPath(file)) || new FileInfo(file).Length > 2_000_000) return;
        bool aside = false; string here = Path.GetDirectoryName(file);
        foreach (string raw in File.ReadLines(file))
        {
            string l = raw.Trim();
            if (aside) { if (l.StartsWith("*/") || l.EndsWith("*/")) aside = false; continue; }
            if (l.StartsWith("/*")) { aside = !l.EndsWith("*/"); continue; }
            if (l.Length == 0 || l[0] == ';') continue;
            if (Include().Match(l) is { Success: true } inc)
            {
                string f = inc.Groups[1].Value.Trim().Trim('"').Replace("%A_ScriptDir%", here).Replace("%A_LineFile%\\..", here);
                try { f = Path.Combine(here, f); if (File.Exists(f)) Ahk(f, into, read); else if (Directory.Exists(f)) here = f; } catch { }
                continue;
            }
            var m = HotkeyLine().Match(l);
            if (!m.Success) m = HotkeyCall().Match(l);
            if (!m.Success) continue;
            uint mods = 0; string signs = m.Groups[1].Value;
            foreach (char ch in signs) mods |= ch switch { '#' => W, '!' => A, '^' => C, '+' => S, _ => 0 };
            if (AhkKey(m.Groups[2].Value) is > 0 and var vk) into.Add(new("An AutoHotkey script", mods, vk, signs.Contains('*')));
        }
    }

    static uint AhkKey(string k)
    {
        k = k.ToLowerInvariant();
        if (k.StartsWith("vk") && uint.TryParse(k.AsSpan(2), System.Globalization.NumberStyles.HexNumber, null, out uint v)) return v;
        if (k.StartsWith("numpad"))
            return k[6..] switch { "add" => 0x6B, "sub" => 0x6D, "mult" => 0x6A, "div" => 0x6F, "dot" => 0x6E, "enter" => 0x0D, [>= '0' and <= '9' and var d] => 0x60u + d - '0', _ => 0 };
        k = k switch { "bs" => "backspace", "printscreen" => "printscreen", _ => k };
        return Hotkey.KeyOf(k);
    }

    /// <summary>The shortcuts of the PowerToys that are on.</summary>
    internal static void PowerToys(string folder, List<Taken> into)
    {
        using var all = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "settings.json")));
        if (!all.RootElement.TryGetProperty("enabled", out var on)) return;
        foreach (var tool in on.EnumerateObject())
        {
            string f = Path.Combine(folder, tool.Name, "settings.json");
            if (tool.Value.ValueKind != JsonValueKind.True || !File.Exists(f)) continue;
            try { using var one = JsonDocument.Parse(File.ReadAllText(f)); Keys(one.RootElement); } catch { }
        }
        void Keys(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Array) { foreach (var x in e.EnumerateArray()) Keys(x); return; }
            if (e.ValueKind != JsonValueKind.Object) return;
            if (e.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number && e.TryGetProperty("win", out _))
            {
                uint Held(string name, uint m) => e.TryGetProperty(name, out var h) && h.ValueKind == JsonValueKind.True ? m : 0;
                uint mods = Held("win", W) | Held("ctrl", C) | Held("alt", A) | Held("shift", S);
                if (code.TryGetUInt32(out uint vk) && vk > 0 && mods != 0) into.Add(new("PowerToys", mods, vk));
                return;
            }
            foreach (var p in e.EnumerateObject()) if (!p.Name.StartsWith("Default", StringComparison.Ordinal)) Keys(p.Value);   // (what it was before it was changed)
        }
    }

    [GeneratedRegex("""(?:"([^"]+\.ahk)"|(\S+\.ahk))(?=\s|$)""", RegexOptions.IgnoreCase)] private static partial Regex ScriptIn();
    [GeneratedRegex(@"^#Include(?:Again)?[ ,]+(?:\*i )?(.+?)(?:\s+;.*)?$", RegexOptions.IgnoreCase)] private static partial Regex Include();
    [GeneratedRegex(@"^([#!^+<>*~$]*)([^\s:&#!^+<>*~$][^\s:&]*|[:&#!^+<>*~$])(?:\s+up)?::", RegexOptions.IgnoreCase)] private static partial Regex HotkeyLine();
    [GeneratedRegex("""^Hotkey(?:\(\s*["']|,\s*)([#!^+<>*~$]*)([^\s"',&]+)""", RegexOptions.IgnoreCase)] private static partial Regex HotkeyCall();
    [LibraryImport("ntdll.dll")] private static partial uint NtQueryInformationProcess(nint process, int cls, nint buffer, uint length, out uint returned);
}
