namespace Isola.App;

/// <summary>
/// Finds settings by what people call them, not only by the words on the row: "fps" finds the frames a second, "keybind
/// mute" the microphone's shortcut, "startup" Start with Windows, "screenshot" the strip in recordings, "notifcation"
/// (a typo) the notifications. Each word of the search is matched against a setting's title first, then its group,
/// its description and its section, whole words before word starts before near-misses, and the results come in order
/// of how well they match.
/// </summary>
public static class SettingsSearch
{
    /// <summary>A setting as the search sees it, and what it's for (handed back with the results).</summary>
    public sealed record Item(string Title, string Sub, string Group, string Section, object Tag);

    /// <summary>Everyday words for what the settings call things, each pointing at the words on the rows.</summary>
    static readonly Dictionary<string, string[]> Synonyms = Build(new (string[] words, string[] means)[]
    {
        (new[] { "fps", "frames", "framerate", "framerates" }, new[] { "frames per second", "performance strip" }),
        (new[] { "overlay", "osd", "stats", "performance", "perf" }, new[] { "performance strip", "strip" }),
        (new[] { "game", "games", "gaming", "play", "playing" }, new[] { "games", "performance strip", "fullscreen" }),
        (new[] { "cpu", "gpu", "ram", "memory", "network", "temperature", "temp", "temps", "heat" }, new[] { "performance strip", "temperature" }),
        (new[] { "keybind", "keybinds", "hotkey", "hotkeys", "shortcut", "shortcuts", "bind", "binding", "keyboard", "key", "keys" }, new[] { "shortcut", "keys", "show or hide", "mute the microphone", "open search" }),
        (new[] { "mute", "mic", "microphone", "unmute" }, new[] { "mute the microphone", "microphone" }),
        (new[] { "startup", "boot", "login", "logon", "autostart", "launch", "signin" }, new[] { "start with windows" }),
        (new[] { "dark", "color", "colour", "colors", "colours", "rgb", "rim" }, new[] { "glow", "colorful rim", "theme" }),
        (new[] { "theme", "themes", "skin", "skins", "appearance", "aurora", "halo", "tinted", "tint", "graphite", "grey", "gray", "ink", "black", "minimal", "outline" }, new[] { "theme" }),
        (new[] { "notch", "pill", "island", "shape", "look" }, new[] { "island style", "style" }),
        (new[] { "glass", "frosted", "blur", "blurry", "transparent", "transparency", "translucent", "acrylic", "mica", "liquid" }, new[] { "theme" }),
        (new[] { "size", "scale", "bigger", "smaller", "zoom", "large", "small" }, new[] { "size" }),
        (new[] { "screen", "monitor", "display", "tv", "screens", "monitors", "displays" }, new[] { "show on", "screen", "display" }),
        (new[] { "screenshot", "screenshots", "capture", "snip", "snipping", "printscreen", "prtsc", "sharex", "region" }, new[] { "screen capture", "capture an area", "screenshots" }),
        (new[] { "record", "recording", "recordings", "obs", "stream", "streaming", "clip", "clips" }, new[] { "recordings and screenshots" }),
        (new[] { "ocr", "extract", "recognize", "recognise", "scan" }, new[] { "copy text from the screen" }),
        (new[] { "eyedropper", "picker", "hex", "pixel" }, new[] { "pick a color" }),
        (new[] { "sound", "sounds", "chime", "chimes", "audio", "quiet", "silent", "ding", "loud" }, new[] { "sounds", "island sounds", "capture sounds" }),
        (new[] { "shutter", "sfx", "effect", "effects", "click" }, new[] { "capture sounds" }),
        (new[] { "bitrate", "crf", "resolution", "blurry", "pixelated", "fps", "60fps", "smooth", "framerate" }, new[] { "recording quality", "frame rate" }),
        (new[] { "audio", "sound", "desktop audio", "system audio", "loopback" }, new[] { "computer's sound" }),
        (new[] { "ring", "ringtone", "ringer", "ringing" }, new[] { "ringtone", "calls" }),
        (new[] { "call", "calls", "discord", "teams", "zoom", "phone", "facetime" }, new[] { "calls in apps", "phone calls" }),
        (new[] { "notification", "notifications", "notif", "notifs", "alert", "alerts", "popup", "popups", "banner", "banners", "toast" }, new[] { "notifications", "alerts" }),
        (new[] { "music", "song", "songs", "spotify", "media", "player", "youtube", "playing", "track" }, new[] { "now playing", "media", "spotify" }),
        (new[] { "waveform", "visualizer", "visualiser", "wave", "bars", "equalizer" }, new[] { "live waveform" }),
        (new[] { "hide", "hidden", "autohide", "disappear" }, new[] { "hide" }),
        (new[] { "battery", "charger", "charging", "power" }, new[] { "battery" }),
        (new[] { "airpods", "earbuds", "headphones", "buds", "earphones" }, new[] { "airpods" }),
        (new[] { "bt" }, new[] { "bluetooth" }),
        (new[] { "alarm", "pomodoro", "countdown", "stopwatch" }, new[] { "timer" }),
        (new[] { "convert", "mp3", "mp4", "save" }, new[] { "downloads" }),
        (new[] { "find", "files", "launcher", "spotlight", "palette", "learn", "forget" }, new[] { "search" }),
        (new[] { "smart", "lights", "homeassistant", "ha", "light" }, new[] { "home assistant" }),
        (new[] { "update", "updates", "version", "upgrade" }, new[] { "updates" }),
        (new[] { "logs", "debug", "verbose", "diagnostics" }, new[] { "log" }),
        (new[] { "bug", "report", "issue", "problem", "contact" }, new[] { "feedback" }),
        (new[] { "privacy", "camera", "webcam", "spy" }, new[] { "camera or microphone" }),
        (new[] { "clock", "time", "24h", "ampm" }, new[] { "time", "clock" }),
        (new[] { "eyes", "face", "idle" }, new[] { "when idle" }),
        (new[] { "caps", "capslock", "layout", "language" }, new[] { "caps lock", "keyboard language" }),
        (new[] { "volume", "hud", "huds", "indicator", "indicators" }, new[] { "indicators" }),
        (new[] { "hover", "peek" }, new[] { "hover" }),
        (new[] { "focus", "dnd", "disturb" }, new[] { "while you're focused", "hold notifications" }),
        (new[] { "alttab", "switcher", "switching", "taskview", "multitasking", "desktop", "desktops" }, new[] { "window switcher" }),
        (new[] { "snap", "snapping", "tile", "tiling", "layout", "layouts", "zones", "fancyzones", "magnet", "arrows", "split", "half" }, new[] { "arrange windows", "sides and layouts", "win and the arrow", "stick" }),
        (new[] { "winv", "paste", "copied" }, new[] { "clipboard panel", "panel with win v", "clipboard" }),
        (new[] { "tab", "tabs", "reorder", "rearrange", "order" }, new[] { "a tab on the island" }),
    });

    static readonly HashSet<string> Stop = new() { "the", "a", "an", "to", "of", "in", "on", "my", "for", "and", "or", "is", "it", "how", "do", "i", "can", "with", "when", "what", "where", "turn", "change", "set", "make", "off" };

    static Dictionary<string, string[]> Build((string[] words, string[] means)[] list)
    {
        var d = new Dictionary<string, string[]>();
        foreach (var (words, means) in list) foreach (var w in words) d[w] = d.TryGetValue(w, out var had) ? had.Concat(means).ToArray() : means;
        return d;
    }

    internal static List<string> Words(string s) =>
        new string((s ?? "").ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>How well one word of the search matches one word of a setting: whole, its start, a near-miss.</summary>
    static double Match(string q, string w)
    {
        if (q == w) return 1;
        if (q.Length >= 2 && w.StartsWith(q, StringComparison.Ordinal)) return 0.85;
        if (w.Length >= 4 && q.StartsWith(w, StringComparison.Ordinal)) return 0.6;   // "notifications" for "notification"
        if (q.Length >= 4 && Near(q, w, q.Length >= 8 ? 2 : 1)) return 0.6;          // a typo
        return 0;
    }

    /// <summary>Within <paramref name="max"/> letters' edit (a slip of the finger).</summary>
    static bool Near(string a, string b, int max)
    {
        if (Math.Abs(a.Length - b.Length) > max) return false;
        var prev = new int[b.Length + 1]; var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i; int best = cur[0];
            for (int j = 1; j <= b.Length; j++)
            {
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                best = Math.Min(best, cur[j]);
            }
            if (best > max) return false;
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length] <= max;
    }

    /// <summary>The settings that match, best first; nothing for an empty search.</summary>
    public static List<Item> Rank(string query, IReadOnlyList<Item> items)
    {
        var q = Words(query).Where(w => !Stop.Contains(w)).ToList();
        if (q.Count == 0) q = Words(query);
        if (q.Count == 0) return new();
        string phrase = string.Join(" ", Words(query));
        var scored = new List<(Item item, double score, int order)>();
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            var fields = new (List<string> words, double weight)[] { (Words(it.Title), 3), (Words(it.Group), 2), (Words(it.Sub), 1.2), (Words(it.Section), 1) };
            double total = 0; int matched = 0;
            foreach (var t in q)
            {
                double best = 0;
                // the word itself
                foreach (var (words, weight) in fields)
                    foreach (var w in words)
                        best = Math.Max(best, Match(t, w) * weight);
                // then what it usually means here: a whole phrase found counts most, the first meaning listed more
                // than the later ones (fps is the frames a second before it's the strip they're in)
                if (Synonyms.TryGetValue(t, out var means))
                    for (int k = 0; k < means.Length; k++)
                    {
                        var mw = Words(means[k]);
                        double rank = 1 - 0.12 * Math.Min(k, 4);
                        foreach (var (words, weight) in fields)
                        {
                            int found = mw.Count(m => words.Any(w => Match(m, w) >= 0.85));
                            if (found == 0) continue;
                            double part = found == mw.Count ? 0.95 : 0.6 * found / mw.Count;
                            best = Math.Max(best, part * weight * rank);
                        }
                    }
                if (best > 0) matched++;
                total += best;
            }
            if (matched == 0) continue;
            // every word found counts for more than one word found strongly; the whole search in the title, most of all
            total *= (double)matched / q.Count;
            if (phrase.Length >= 3 && it.Title.ToLowerInvariant().Contains(phrase)) total += 4;
            if (total >= 0.9) scored.Add((it, total, i));
        }
        // the long tail of weak matches (a shared word in a description) isn't shown when there are strong ones
        double top = scored.Count > 0 ? scored.Max(s => s.score) : 0;
        return scored.Where(s => s.score >= Math.Min(top * 0.35, 1.5)).OrderByDescending(s => s.score).ThenBy(s => s.order).Select(s => s.item).ToList();
    }
}
