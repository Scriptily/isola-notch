using Isola.App;
using Isola.Render;
using Isola.Services;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

// The teleprompter: a script scrolling up in the island, right under the camera, so reading it keeps your eyes
// near the lens. It takes the whole island while it runs; notices wait until it's closed.
public sealed partial class DashboardPage
{
    public const float PromptH = 250, PromptSize = 23;
    public const int WpmMin = 60, WpmMax = 240, WpmStep = 10;
    const double PromptCountdown = 3;

    sealed class PromptState
    {
        public string Text = "";
        public double Offset;          // how far the script has scrolled, px
        public bool Playing;
        public double GoAt;            // the countdown ends (scrolling starts) at this time
        public double Last = double.NaN;
        public float ContentH, LineH, ViewH;
        public int Words;
    }
    PromptState prompt;

    /// <summary>The teleprompter is up (the island stays open, and notices wait).</summary>
    public bool Prompting => prompt != null;
    internal double PromptOffset => prompt?.Offset ?? 0;
    internal string PromptText => prompt?.Text;
    internal double PromptSpeed => prompt == null ? 0 : PxPerSecond(Wpm, prompt.Words, prompt.ContentH, prompt.LineH);
    internal bool PromptPlaying => prompt?.Playing == true && isl.Clock.Now >= prompt.GoAt;

    /// <summary>Opens the teleprompter on <paramref name="text"/> (what was copied); empty, it says how to fill it.</summary>
    public void StartPrompter(string text)
    {
        prompt = new PromptState();
        SetScript(text);
        isl.Expand();
        isl.TakeKeyboard(typing: false);   // it's read, not typed in
        isl.Ux.HideFocus();
        Log.I("prompter", $"started, {prompt.Words} words");
    }

    void SetScript(string text)
    {
        // tidy, not reflowed: paragraphs stay paragraphs, runs of blank lines and stray spaces go
        var lines = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => string.Join(' ', l.Split(' ', '\t').Where(w => w.Length > 0))).ToList();
        var kept = new List<string>();
        foreach (var l in lines) if (l.Length > 0 || (kept.Count > 0 && kept[^1].Length > 0)) kept.Add(l);
        while (kept.Count > 0 && kept[^1].Length == 0) kept.RemoveAt(kept.Count - 1);
        prompt.Text = string.Join("\n", kept);
        prompt.Words = prompt.Text.Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
        prompt.Offset = 0;
        prompt.ContentH = 0;   // measured again at the next draw
        prompt.Playing = prompt.Words > 0;
        prompt.GoAt = isl.Clock.Now + PromptCountdown;
        prompt.Last = double.NaN;
    }

    /// <summary>A drop on the open teleprompter: text, or a text file, becomes the script. False when it isn't one.</summary>
    public bool PromptDrop(Shell.DropPayload d)
    {
        if (prompt == null) return false;
        string text = d.Files.Count > 0 ? ReadScript(d.Files[0]) : d.Text;
        if (string.IsNullOrWhiteSpace(text)) return false;
        SetScript(text);
        Log.I("prompter", d.Files.Count > 0 ? "script from a dropped file" : "script from dropped text");
        return true;
    }

    bool promptShelf;   // choosing a script from the shelf

    /// <summary>What on the shelf can be read out: notes with more than a word, and text or Markdown files still there.</summary>
    List<ShelfItem> ShelfScripts() => isl.Svc?.Shelf?.Items.Where(i => i.Kind == "text" ? i.Text.Contains(' ') : i.Kind == "file" && IsScriptFile(i.Path) && i.Exists).ToList() ?? new();

    /// <summary>A shelf item as the script: a note's words, or a file's.</summary>
    internal void ScriptFromShelf(ShelfItem i)
    {
        string text = i.Kind == "text" ? i.Text : ReadScript(i.Path);
        promptShelf = false;
        if (string.IsNullOrWhiteSpace(text)) return;
        SetScript(text);
        Log.I("prompter", "script from the shelf");
    }

    /// <summary>Picking a script from the shelf, in place of the script.</summary>
    void PromptShelfPicker(Canvas c, Ux ux, Box view, float t)
    {
        var items = ShelfScripts();
        c.Text("From your shelf", new Box(view.X + 2, view.Y - 3, 200, 18), 12.5f, Col.White.A(0.9f * t), FontWeight.SemiBold);
        ux.Pill("prompt:shelf-back", new Box(view.Right - 80, view.Y - 5, 80, 24), "Back", () => { promptShelf = false; isl.Host.RequestFrame(); }, Col.White, '\0', false, 11);
        string Line(ShelfItem i)
        {
            int words = ScriptWords(i);
            string w = words == 1 ? "1 word" : $"{words:N0} words";
            return i.Kind == "text" ? "Note · " + w : $"{Path.GetExtension(i.Path).TrimStart('.').ToUpperInvariant()} file · {w}";
        }
        var byKey = new Dictionary<string, ShelfItem>();
        foreach (var i in items) byKey.TryAdd(i.Kind == "text" ? "text:" + i.TileId : i.Path, i);
        PickList(c, ux, new Box(view.X, view.Y + 26, view.W, view.H - 26), "promptpick",
            byKey.Select(kv => (kv.Key, kv.Value.Kind == "text" ? ShelfCovered(kv.Value) ? "Private note" : FirstLine(kv.Value.Start) : kv.Value.Name, Line(kv.Value), (bool?)null)).ToList(),
            key => ScriptFromShelf(byKey[key]), t, key => key.StartsWith("text:") ? Glyph.Note : Glyph.File);
    }

    readonly Dictionary<string, (long size, DateTime at, int words)> scriptWords = new();
    /// <summary>How many words a script has. Files are counted once and again when they change, not read for every frame.</summary>
    internal int ScriptWords(ShelfItem i)
    {
        static int Count(string s) => s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (i.Kind == "text") return i.Words;
        long size = -1; DateTime at = default;
        try { var f = new FileInfo(i.Path); if (f.Exists) { size = f.Length; at = f.LastWriteTimeUtc; } } catch (Exception) { }
        if (scriptWords.TryGetValue(i.Path, out var was) && was.size == size && was.at == at) return was.words;
        ScriptReads++;
        int n = Count(ReadScript(i.Path) ?? "");
        scriptWords[i.Path] = (size, at, n);
        return n;
    }
    /// <summary>Script files read to count their words, for the tests.</summary>
    internal int ScriptReads;

    /// <summary>A script from the clipboard (the Paste buttons and Ctrl+V).</summary>
    void PasteScript()
    {
        if (Native.Win32.GetClipboardText() is { } s && !string.IsNullOrWhiteSpace(s)) SetScript(s);
    }

    static readonly string[] ScriptFiles = { ".txt", ".text", ".md", ".markdown" };
    internal static bool IsScriptFile(string path) => ScriptFiles.Contains(Path.GetExtension(path ?? "").ToLowerInvariant());

    /// <summary>
    /// A text or Markdown file's words, as they'd be read out: Markdown's marks (headings, bullets, emphasis, link
    /// addresses) left out. Null for anything else, or past a megabyte (that's not a script).
    /// </summary>
    internal static string ReadScript(string path)
    {
        try
        {
            if (!IsScriptFile(path) || !File.Exists(path) || new FileInfo(path).Length > 1_000_000) return null;
            string text = File.ReadAllText(path);
            if (!path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase)) return text;
            var lines = text.Replace("\r\n", "\n").Split('\n').Select(l =>
            {
                l = System.Text.RegularExpressions.Regex.Replace(l, @"^\s{0,3}(#{1,6}\s+|>\s?|[-*+]\s+|\d+[.)]\s+)", "");
                l = System.Text.RegularExpressions.Regex.Replace(l, @"!?\[([^\]]*)\]\([^)]*\)", "$1");
                return l.Replace("**", "").Replace("__", "").Replace("`", "");
            });
            return string.Join("\n", lines);
        }
        catch (Exception ex) { Log.E("prompter", "couldn't read the script file", ex); return null; }
    }

    public void StopPrompter()
    {
        if (prompt == null) return;
        prompt = null;
        Log.I("prompter", "closed");
        // the notices that waited for it come back (posted: this also runs while the island changes mode)
        Ui.Post(isl.ActivityChanged);
    }

    /// <summary>Pixels a second for the words-a-minute pace: the script's own words per line set it.</summary>
    internal static double PxPerSecond(int wpm, int words, float contentH, float lineH)
    {
        if (words <= 0 || contentH <= 0 || lineH <= 0) return 0;
        double lines = Math.Max(1, contentH / lineH);
        return wpm / 60.0 * lines / words * lineH;
    }

    int Wpm => Math.Clamp(isl.Cfg.PrompterWpm, WpmMin, WpmMax);
    void Pace(int d)
    {
        isl.Cfg.PrompterWpm = Math.Clamp(Wpm + d, WpmMin, WpmMax);
        isl.SettingsChanged?.Invoke();
    }

    void TogglePrompt()
    {
        var p = prompt;
        if (p.Words == 0) return;
        bool atEnd = p.Offset >= MaxOffset(p) - 0.5;
        if (atEnd) { p.Offset = 0; p.Playing = true; p.GoAt = isl.Clock.Now + PromptCountdown; }
        else if (isl.Clock.Now < p.GoAt) { p.GoAt = isl.Clock.Now; p.Playing = true; }   // skip the countdown
        else p.Playing = !p.Playing;
        p.Last = double.NaN;
    }

    static double MaxOffset(PromptState p) => Math.Max(0, p.ContentH - p.LineH * 1.5);

    bool PromptKey(int vk, bool ctrl, bool shift)
    {
        var p = prompt;
        // its buttons are reached with Tab; with nothing to read yet, or choosing a script, the keys only move around
        bool reading = p.Words > 0 && !promptShelf;
        if (vk == 0x1B && promptShelf) { promptShelf = false; return true; }
        if (vk == 0x09 || vk is 0x0D or 0x20 or >= 0x25 and <= 0x28 && (!reading || isl.Ux.Focused != null)) return false;
        switch (vk)
        {
            case 0x20: TogglePrompt(); return true;                                        // Space
            case 0x1B: StopPrompter(); isl.CloseToRest("teleprompter closed"); return true;  // Esc
            case 0x26: p.Offset = Math.Max(0, p.Offset - p.LineH); return true;            // Up
            case 0x28: p.Offset = Math.Min(MaxOffset(p), p.Offset + p.LineH); return true;   // Down
            case 0x24: p.Offset = 0; return true;                                          // Home
            case 0x25: Pace(-WpmStep); return true;                                        // Left: slower
            case 0x27: Pace(WpmStep); return true;                                         // Right: faster
            case 0x56 when ctrl: PasteScript(); return true;                                // Ctrl+V: a new script
        }
        return true;   // the teleprompter has the keyboard: nothing falls through to the tabs
    }

    bool PromptChar(char ch)
    {
        if (ch is '+' or '=') Pace(WpmStep);
        else if (ch is '-' or '_') Pace(-WpmStep);
        return true;
    }

    void PrompterView(Canvas c, Ux ux, Box a, float t)
    {
        var p = prompt;
        double now = isl.Clock.Now;
        float top = Paint.StatusRowOn(isl) ? Paint.StatusRowH + 10 : 18;
        var view = new Box(a.X + 44, a.Y + top, a.W - 88, a.H - top - 52);
        p.ViewH = view.H;
        bool fromShelf = ShelfScripts().Count > 0;
        if (!fromShelf) promptShelf = false;
        if (promptShelf) PromptShelfPicker(c, ux, view, t);
        else if (p.Words == 0)
        {
            // four ways in: these buttons, Ctrl+V, or a text file dropped here
            Empty(c, view.Inset(0, -18), '\uE8D2', "Nothing to read yet", fromShelf ? "Paste your script, pick one from your shelf, or drop a text file here." : "Paste your script, or drop a text file here.", t);
            float pw = ux.PillWidth("Paste script", true), sw = fromShelf ? ux.PillWidth("From Shelf", true) : 0;
            float x0 = view.CX - (pw + (fromShelf ? 8 + sw : 0)) / 2;
            ux.Pill("prompt:paste-big", new Box(x0, view.Bottom - 30, pw, 30), "Paste script", PasteScript, Col.White, Glyph.Clipboard);
            if (fromShelf) ux.Pill("prompt:shelf-big", new Box(x0 + pw + 8, view.Bottom - 30, sw, 30), "From Shelf", () => { promptShelf = true; scroll["promptpick"] = 0; isl.Host.RequestFrame(); }, Col.White, Glyph.Folder);
        }
        else
        {
            if (p.ContentH <= 0)
            {
                p.ContentH = c.Measure(p.Text, PromptSize, FontWeight.SemiBold, view.W, true).h;
                p.LineH = c.Measure("Ag", PromptSize, FontWeight.SemiBold).h;
            }
            // scrolling: the frame's own time step, so a slow frame doesn't slow the script
            if (p.Playing && now >= p.GoAt)
            {
                if (!double.IsNaN(p.Last)) p.Offset += PxPerSecond(Wpm, p.Words, p.ContentH, p.LineH) * Math.Min(0.1, now - p.Last);
                p.Last = now;
                if (p.Offset >= MaxOffset(p)) { p.Offset = MaxOffset(p); p.Playing = false; }
            }
            else p.Last = double.NaN;
            float go = (float)Math.Clamp(p.GoAt - now, 0, PromptCountdown);
            // the script dims under the countdown, then comes up to full as it starts
            float dim = go > 0 ? 0.22f : 1f;
            var area = ux.Add("prompt:view", view, null, 0, CursorKind.Arrow);
            area.ScrollPx = p.LineH;
            area.Wheel = (d, h) => { p.Offset = Math.Clamp(p.Offset - d / 120f * p.LineH, 0, MaxOffset(p)); isl.Host.RequestFrame(); };
            c.ClipRect(view.Inset(-4, 0));
            c.FadeScroll(view, (float)p.Offset, Math.Max(1, p.ContentH - view.H), 26);
            c.Text(p.Text, new Box(view.X, view.Y + 6 - (float)p.Offset, view.W, p.ContentH + 4), PromptSize, Col.White.A(0.95f * dim * t), FontWeight.SemiBold, HAlign.Center, VAlign.Top, true);
            c.Unfade();
            c.Unclip();
            if (go > 0)
            {
                // 3, 2, 1: each number comes in a little large and settles, a beat to get ready
                int n = (int)Math.Ceiling(go);
                float k = (float)(go - Math.Floor(go)), s = 1 + 0.25f * (k > 0.75f ? (k - 0.75f) * 4 : 0);
                c.Circle(view.CX, view.CY, 34 * s, Col.Hex(0x1c1c1e).A(0.94f * t));
                c.Text(n.ToString(System.Globalization.CultureInfo.InvariantCulture), new Box(view.CX - 30, view.CY - 22, 60, 44), 34 * s, Col.White.A(t * Math.Min(1, k * 4 + 0.2f)), FontWeight.Bold, HAlign.Center);
            }
        }

        // the controls along the bottom: paste, play or pause, the pace, back to the top, close
        float cy = a.Bottom - 28;
        bool playing = p.Playing && now >= p.GoAt;
        // nothing to read yet: only the pace and close (the big buttons above do the rest)
        bool script = p.Words > 0 && !promptShelf;
        // with something on the shelf to read, its button joins the left end and the row shifts to stay centered
        bool shelfBtn = script && fromShelf;
        float bx = a.CX + (shelfBtn ? 28 : 0);
        if (script)
        {
            if (shelfBtn) { ux.IconButton("prompt:shelf", bx - 224, cy, 32, Glyph.Folder, () => { promptShelf = true; scroll["promptpick"] = 0; }, null, 13); ux.Find("prompt:shelf").Tooltip = "A script from your shelf"; }
            ux.IconButton("prompt:paste", bx - 168, cy, 32, Glyph.Clipboard, PasteScript, null, 13);
            ux.IconButton("prompt:top", bx + 112, cy, 32, Glyph.Up, () => { p.Offset = 0; p.Last = double.NaN; }, null, 13);
        }
        if (script) ux.IconButton("prompt:play", bx - 112, cy, 32, playing || now < p.GoAt && p.Playing ? Glyph.Pause : Glyph.Play, TogglePrompt, null, 13);
        ux.IconButton("prompt:slower", bx - 52, cy, 28, '\uE738', () => Pace(-WpmStep), null, 11);
        c.Text($"{Wpm} wpm", new Box(bx - 36, cy - 9, 72, 18), 12, Col.White.A(0.8f * t), FontWeight.SemiBold, HAlign.Center);
        ux.IconButton("prompt:faster", bx + 52, cy, 28, Glyph.Add, () => Pace(WpmStep), null, 11);
        ux.IconButton("prompt:close", bx + (script ? 168 : 112), cy, 32, Glyph.Close, () => { StopPrompter(); isl.CloseToRest("teleprompter closed"); }, null, 12);
        if (script)
        {
            ux.Find("prompt:paste").Tooltip = "Paste a new script (Ctrl+V)";
            ux.Find("prompt:top").Tooltip = "Back to the top (Home)";
            ux.Find("prompt:play").Tooltip = "Play or pause (Space)";
        }
        ux.Find("prompt:slower").Tooltip = "Slower (Left)";
        ux.Find("prompt:faster").Tooltip = "Faster (Right)";
        ux.Find("prompt:close").Tooltip = "Close (Esc)";
    }
}
