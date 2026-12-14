using Isola.App;
using Isola.Render;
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
    internal double PromptSpeed => prompt == null ? 0 : PxPerSecond(Wpm, prompt.Words, prompt.ContentH, prompt.LineH);
    internal bool PromptPlaying => prompt?.Playing == true && isl.Clock.Now >= prompt.GoAt;

    /// <summary>Opens the teleprompter on <paramref name="text"/> (what was copied); empty, it says how to fill it.</summary>
    public void StartPrompter(string text)
    {
        prompt = new PromptState();
        SetScript(text);
        isl.Expand();
        isl.TakeKeyboard();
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
        switch (vk)
        {
            case 0x20: TogglePrompt(); return true;                                        // Space
            case 0x1B: StopPrompter(); isl.CloseToRest("teleprompter closed"); return true;  // Esc
            case 0x26: p.Offset = Math.Max(0, p.Offset - p.LineH); return true;            // Up
            case 0x28: p.Offset = Math.Min(MaxOffset(p), p.Offset + p.LineH); return true;   // Down
            case 0x24: p.Offset = 0; return true;                                          // Home
            case 0x25: Pace(-WpmStep); return true;                                        // Left: slower
            case 0x27: Pace(WpmStep); return true;                                         // Right: faster
            case 0x56 when ctrl: SetScript(Native.Win32.GetClipboardText()); return true;   // Ctrl+V: a new script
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
        if (p.Words == 0)
        {
            Empty(c, view.Inset(0, -10), '', "Nothing to read yet", "Copy your script, then press Ctrl+V here.", t);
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

        // the controls along the bottom: play or pause, the pace, close
        float cy = a.Bottom - 28;
        bool playing = p.Playing && now >= p.GoAt;
        ux.IconButton("prompt:play", a.CX - 112, cy, 32, playing || now < p.GoAt && p.Playing ? Glyph.Pause : Glyph.Play, TogglePrompt, null, 13);
        ux.IconButton("prompt:slower", a.CX - 52, cy, 28, '', () => Pace(-WpmStep), null, 11);
        c.Text($"{Wpm} wpm", new Box(a.CX - 36, cy - 9, 72, 18), 12, Col.White.A(0.8f * t), FontWeight.SemiBold, HAlign.Center);
        ux.IconButton("prompt:faster", a.CX + 52, cy, 28, Glyph.Add, () => Pace(WpmStep), null, 11);
        ux.IconButton("prompt:close", a.CX + 112, cy, 32, Glyph.Close, () => { StopPrompter(); isl.CloseToRest("teleprompter closed"); }, null, 12);
        ux.Find("prompt:play").Tooltip = "Play or pause (Space)";
        ux.Find("prompt:slower").Tooltip = "Slower (Left)";
        ux.Find("prompt:faster").Tooltip = "Faster (Right)";
        ux.Find("prompt:close").Tooltip = "Close (Esc)";
    }
}
