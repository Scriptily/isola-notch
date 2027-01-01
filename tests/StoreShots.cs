using System.Numerics;
using System.Text.Json.Nodes;
using Isola.App;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Vortice.Direct2D1;
using Box = Isola.Render.Box;

namespace Isola.Tests;

/// <summary>
/// The Store listing's pictures of the clipboard panel and the window switcher, each and together, 3840 x 2160: the real ones with made-up
/// things in them, drawn off screen by their own code over the trailer's desktop. store/trailer/stills.py puts the words
/// on them.
/// </summary>
static class StoreShots
{
    public static int Run(string dir, string layoutFile)
    {
        var j = JsonNode.Parse(File.ReadAllText(layoutFile))!.AsObject();
        Directory.CreateDirectory(dir);
        Panels(dir, j); Switcher(dir, j); Both(dir, j);
        return 0;
    }
    /// <summary>The trailer's and the README clips' blue.</summary>
    static readonly Vortice.Mathematics.Color4 Accent = Col.Hex(0x4aa3ff);

    static ID2D1Bitmap1 Pic(Scenarios.Offscreen off, JsonNode p) => Canvas.FromBgra(off.Ctx, File.ReadAllBytes((string)p[0]!), (int)p[1]!, (int)p[2]!);

    static ClipPanel Clip(string dir, string name, JsonObject j, DateTime now, FakeClock clock)
    {
        var history = new ClipboardHistory();
        history.Showcase(new ClipItem[]
        {
            new() { Id = "1", Kind = "text", Text = "Table for four, Friday at 7:30", At = now.AddSeconds(-20) },
            new() { Id = "3", Kind = "text", Text = "https://example.com/album/saturday", At = now.AddMinutes(-4) },
            new() { Id = "2", Kind = "image", Text = "Image", Image = File.ReadAllBytes((string)j["Picture"]!), At = now.AddMinutes(-9) },
            new() { Id = "4", Kind = "text", Text = "Maple!7river&Owl", At = now.AddMinutes(-14) },
            new() { Id = "5", Kind = "text", Text = "#FF7A45", At = now.AddMinutes(-26) },
            new() { Id = "6", Kind = "text", Text = "Oat milk, coffee beans, lemons, basil", At = now.AddMinutes(-48) },
        });
        return new ClipPanel(history, new ClipPins(Path.Combine(dir, name + "-pins.json")), new RecentGlyphs(Path.Combine(dir, name + "-recent.dat")), () => new Config(), clock) { View = { Accent = () => Accent } };
    }

    /// <summary>The clipboard with two items marked, and the emoji found by a word, side by side.</summary>
    static void Panels(string dir, JsonObject j)
    {
        const float k = 2 * 1.5f; const float W = 3840 / k, H = 2160 / k;
        using var off = new Scenarios.Offscreen((int)W, (int)H, k); off.Canvas.TextPicsKept = 400;
        var desk = Pic(off, j["Backdrop"]!); var now = DateTime.Now; var clock = new FakeClock();
        EmojiTiles.AtOnce = true;
        ClipPanel Make(string name) => Clip(dir, name, j, now, clock);
        var clip = Make("clip"); var emoji = Make("emoji");
        clip.View.Open(ClipView.Clip); emoji.View.Open("emoji");
        const float gap = 28; float x = W / 2 - ClipView.Width - gap / 2, y = 30;
        void Step(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                clock.Advance(1 / 30.0); clip.View.Ux.Step(1 / 30f); emoji.View.Ux.Step(1 / 30f);
                off.Draw(c =>
                {
                    c.Image(desk, new Box(0, 0, W, H));
                    clip.Render(c, new Box(x, y, ClipView.Width, ClipView.Height));
                    emoji.Render(c, new Box(x + ClipView.Width + gap, y, ClipView.Width, ClipView.Height));
                });
            }
        }
        Step(15);
        clip.View.Key(new PanelKey(0x28, false, true, null));   // Shift+Down: the first two, marked to go together
        foreach (char ch in "party") emoji.View.Key(new PanelKey(0, false, false, ch.ToString()));
        Step(40);
        off.SavePng(Path.Combine(dir, "clipboard.png"));
        EmojiTiles.AtOnce = false;
    }

    /// <summary>The clipboard panel and the switcher beside it: the two of Windows' own that Isola takes over, in one picture.</summary>
    static void Both(string dir, JsonObject j)
    {
        const float k = 2 * 1.5f; const float W = 3840 / k, H = 2160 / k, gap = 36, y = 30;
        using var off = new Scenarios.Offscreen((int)W, (int)H, k); off.Canvas.TextPicsKept = 400;
        var desk = Pic(off, j["Backdrop"]!); var clock = new FakeClock(); var clip = Clip(dir, "both", j, DateTime.Now, clock); clip.View.Open(ClipView.Clip);
        var (view, pics) = View(off, j, desk, clock, 6);
        var (pw, ph) = view.Size(W - ClipView.Width - gap - 2 * 40, ClipView.Height + 2 * 40); float x = (W - pw - gap - ClipView.Width) / 2;
        var rest = new Box(x + ClipView.Width + gap, y + (ClipView.Height - ph) / 2, pw, ph);
        for (int i = 0; i < 50; i++)
        {
            if (i == 15) clip.View.Key(new PanelKey(0x28, false, true, null));
            clock.Advance(1 / 30.0); clip.View.Ux.Step(1 / 30f); view.Ux.Step(1 / 30f);
            off.Draw(c => { c.Image(desk, new Box(0, 0, W, H)); clip.Render(c, new Box(x, y, ClipView.Width, ClipView.Height)); Draw(c, view, rest, pics); });
        }
        off.SavePng(Path.Combine(dir, "both.png"));
        Console.WriteLine($"both: switcher {pw:0}x{ph:0}, clipboard {ClipView.Width:0}x{ClipView.Height:0}, of {W:0}x{H:0}");
    }

    static (SwitchView, Dictionary<nint, ID2D1Bitmap1>) View(Scenarios.Offscreen off, JsonObject j, ID2D1Bitmap1 desk, FakeClock clock, int most = 99)
    {
        var id = new Guid(1, 0, 0, new byte[8]); var pics = new Dictionary<nint, ID2D1Bitmap1>(); var icons = new Dictionary<nint, ID2D1Bitmap1>(); var list = new List<OpenWindow>();
        foreach (var n in j["Windows"]!.AsArray().Take(most))
        {
            var r = n["Rect"]!;
            var w = new OpenWindow { Hwnd = 100 + list.Count, App = (string)n["App"]!, Title = (string)n["Title"]!, Desktop = id, Rect = new RECT((int)r[0]!, (int)r[1]!, (int)r[2]!, (int)r[3]!) };
            pics[w.Hwnd] = Pic(off, n["Pic"]!); icons[w.Hwnd] = Pic(off, n["Icon"]!); list.Add(w);
        }
        var view = new SwitchView(clock) { Pictured = _ => true, Icon = (_, w, _) => icons[w.Hwnd], Wallpaper = (_, _) => desk, Accent = () => Accent };
        view.Open(list, new List<DesktopInfo> { new(id, "Desktop 1", "wall", true) }, list[0].Hwnd, false, false);
        return (view, pics);
    }

    static void Draw(Canvas c, SwitchView view, Box rest, Dictionary<nint, ID2D1Bitmap1> pics)
    {
        var panel = view.Panel(rest, true);
        c.DropShadow(16, Col.Black.A(0.55f), 8, () => c.Fill(panel, Col.Black, SwitchView.Radius));
        view.DrawUnder(c, panel, false);
        foreach (var p in view.Previews(panel, new RECT(0, 0, 3840, 2160), 1)) { c.ClipRect(p.Clip); c.Image(pics[p.Of.Hwnd], p.At, p.Alpha, 0, true); c.Unclip(); }
        view.DrawOver(c, panel, true);
    }

    static void Switcher(string dir, JsonObject j)
    {
        const float k = 2 * 1.95f; const float W = 3840 / k, H = 2160 / k;
        using var off = new Scenarios.Offscreen((int)W, (int)H, k);
        var desk = Pic(off, j["Backdrop"]!); var clock = new FakeClock(); var (view, pics) = View(off, j, desk, clock);
        // the room is what's over the headline
        var (pw, ph) = view.Size(W, H * 0.9f);
        var rest = new Box((W - pw) / 2, Math.Max(14, (H * 0.755f - ph) / 2), pw, ph);
        for (int i = 0; i < 40; i++)
        {
            clock.Advance(1 / 30.0); view.Ux.Step(1 / 30f);
            off.Draw(c => { c.Image(desk, new Box(0, 0, W, H)); Draw(c, view, rest, pics); });
        }
        off.SavePng(Path.Combine(dir, "switcher.png"));
        Console.WriteLine($"switcher {pw:0}x{ph:0} of {W:0}x{H:0}");
    }
}
