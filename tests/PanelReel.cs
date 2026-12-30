using System.Numerics;
using System.Reflection;
using Isola.App;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Isola.Shell;
using Vortice.DirectWrite;
using Box = Isola.Render.Box;
using Color4 = Vortice.Mathematics.Color4;

namespace Isola.Tests;

/// <summary>
/// The frames of the README's clipboard and emoji animation: an email being written over a made-up desktop, with the real
/// panel opened, driven by its own keys and drawn by its own code, off screen. Nothing is shown and no input is sent.
/// tools/readme-media/panel.py draws the desktop and makes the WebP.
/// </summary>
static class PanelReel
{
    const int Fps = 30;

    public static int Run(string dir, string layoutFile)
    {
        var j = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(layoutFile))!.AsObject();
        int W = (int)j["W"]!, H = (int)j["H"]!; float k = (int)j["Dpi"]! / 96f;
        bool dark = (bool)j["Dark"]!;
        float bx = (float)j["Body"]![0]!, by = (float)j["Body"]![1]!;
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(dir, "f*.png")) File.Delete(f);

        using var off = new Scenarios.Offscreen((int)MathF.Round(W / k), (int)MathF.Round(H / k), k);
        off.Canvas.TextPicsKept = 260;
        using var desk = Canvas.FromBgra(off.Ctx, File.ReadAllBytes((string)j["Backdrop"]!), W, H);

        var clock = new FakeClock(); var now = DateTime.Now; var history = new ClipboardHistory();
        history.Showcase(new ClipItem[]
        {
            new() { Id = "1", Kind = "text", Text = "Table for four, Friday at 7:30", At = now.AddSeconds(-20) },
            new() { Id = "2", Kind = "image", Text = "Image", Image = File.ReadAllBytes((string)j["Picture"]!), At = now.AddMinutes(-4) },
            new() { Id = "3", Kind = "text", Text = "https://example.com/album/saturday", At = now.AddMinutes(-9) },
            new() { Id = "4", Kind = "text", Text = "#FF7A45", At = now.AddMinutes(-26) },
            new() { Id = "5", Kind = "text", Text = "Oat milk, coffee beans, lemons, basil", At = now.AddMinutes(-48) },
            new() { Id = "6", Kind = "text", Text = "12 Maple Street", At = now.AddHours(-2) },
        });
        EmojiTiles.AtOnce = true;
        var recent = new RecentGlyphs(Path.Combine(dir, "recent.dat"));
        var panel = new ClipPanel(history, new ClipPins(Path.Combine(dir, "pins.json")), recent, () => new Config(), clock);
        var leaving = typeof(ClipPanel).GetField("leaving", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var corner = typeof(ClipPanel).GetField("from", BindingFlags.NonPublic | BindingFlags.Instance)!;
        RECT at = default; Box box = default; var caret = new Vector2(bx, by);
        // where the panel itself goes for a text cursor there on this screen
        void AtCaret()
        {
            int px = (int)(caret.X * k), top = (int)(caret.Y * k), bottom = (int)((caret.Y + 19) * k);
            at = ClipPanel.Place(new RECT(0, 0, W, H), new RECT(px, top, px + 1, bottom), k, ClipView.Width, ClipView.Height);
            box = new Box(at.Left / k, at.Top / k, at.Width / k, at.Height / k);
            corner.SetValue(panel, new Vector2(px / k, Math.Clamp(bottom / k, box.Y, box.Bottom)));
        }

        string body = (string)j["Typed"]!; bool shown = false; double typedAt = 0, t = 0;
        string[] keys = null; double keysAt = -9, keysFor = 1.1;
        void Out() { leaving.SetValue(panel, true); }
        panel.View.Chosen = (i, _, _, _) => { body += i.Text; typedAt = t; Out(); };
        panel.View.Insert = (s, _, _) => { body += s; typedAt = t; Out(); };
        void Hud(double lasts, params string[] caps) { keys = caps; keysAt = t; keysFor = lasts; }
        void Open(string tab) { AtCaret(); panel.View.Open(tab); panel.View.Ux.Forget("panel:"); leaving.SetValue(panel, false); shown = true; }
        void Key(int vk) => panel.View.Key(new PanelKey(vk, false, false, null));

        var steps = new List<(double at, Action go)>
        {
            (0.70, () => Hud(1.3, "Win", "V")), (0.90, () => Open(ClipView.Clip)),
            (2.10, () => { Hud(0.9, "\u2193"); Key(0x28); }), (2.50, () => { keysAt = t - 0.2; Key(0x28); }),
            (3.20, () => { Hud(0.9, "Enter"); Key(0x0D); }),
        };
        double w = 4.1;
        foreach (char ch in "\nSee you Friday ") { char c1 = ch; steps.Add((w, () => { body += c1; typedAt = t; })); w += ch == ' ' ? 0.09 : 0.06; }
        steps.Add((w + 0.35, () => Hud(1.3, "Win", "."))); steps.Add((w + 0.55, () => Open("emoji")));
        w += 1.75;
        foreach (char ch in "party") { char c1 = ch; steps.Add((w, () => panel.View.Key(new PanelKey(0, false, false, c1.ToString())))); w += 0.13; }
        steps.Add((w + 0.75, () => { Hud(0.9, "Enter"); Key(0x0D); }));
        double end = w + 0.75 + 2.4;

        Color4 ink = dark ? Col.Hex(0xeceef2) : Col.Hex(0x1f2328), link = dark ? Col.Hex(0x8ab4ff) : Col.Hex(0x0b57d0);
        int frame = 0, next = 0;
        for (; t < end; frame++)
        {
            while (next < steps.Count && steps[next].at <= t) steps[next++].go();
            clock.Advance(1.0 / Fps); panel.View.Ux.Step(1.0 / Fps);
            if (shown && (bool)leaving.GetValue(panel)! && panel.View.Ux.AnimValue("panel:in") < 0.02f) shown = false;
            void Email(Canvas c)
            {
                c.Image(desk, new Box(0, 0, W / k, H / k));
                // what's written so far, and the text cursor after it
                float y = by, x = bx;
                foreach (var line in body.Split('\n'))
                {
                    bool url = line.StartsWith("https://");
                    c.Text(line, new Box(bx, y, 380, 26), 15, url ? link : ink);
                    // spaces at the end don't measure: the cursor stands after them all the same
                    float lw = c.Measure(line.Replace(' ', '\u00a0') + "|", 15).w - c.Measure("|", 15).w;
                    if (url) c.Fill(new Box(bx, y + 22, lw, 1), link.A(0.6f), 0);
                    x = bx + lw; y += 28;
                }
                caret = new Vector2(x + 1, y - 28 + 4);
                if (((t - typedAt) % 1.06) < 0.53) c.Fill(new Box(x + 1, y - 28 + 4, 1.5f, 19), ink, 0);
                if (keys != null) Caps(c, keys, W / k - bx - 34, H / k - 88, Ease(t - keysAt, keysFor), dark);
            }
            off.Draw(c =>
            {
                Email(c);
                if (!shown) return;
                // as the panel draws itself (ClipPanel.Render), over what Windows does on the real screen: what's behind it, blurred
                bool going = (bool)leaving.GetValue(panel)!;
                float a = Math.Clamp(panel.View.Ux.AnimFrom("panel:in", 0, going ? 0 : 1, going ? ClipPanel.Out : ClipPanel.In), 0, 1), s = 0.97f + 0.03f * a;
                var scale = Matrix3x2.CreateScale(s, s, (Vector2)corner.GetValue(panel)!); var tl = Vector2.Transform(new Vector2(box.X, box.Y), scale);
                Frosted(c, new Box(tl.X, tl.Y, box.W * s, box.H * s), ClipView.Radius * s, a, Email);
                var was = c.Transform; c.Transform = scale * was; c.Push(null, a); panel.View.Draw(c, box, true, true); c.Pop(); c.Transform = was;
            });
            off.SavePng(Path.Combine(dir, $"f{frame:D4}.png"));
            t += 1.0 / Fps;
        }
        EmojiTiles.AtOnce = false;
        Console.WriteLine($"{frame} frames at {Fps} a second; panel at {at.Left},{at.Top}-{at.Right},{at.Bottom}");
        return 0;
    }

    /// <summary>Windows' glass as it looks: what's behind, blurred, in the panel's shape (as in the theme pictures).</summary>
    internal static void Frosted(Canvas c, Box b, float r, float a, Action<Canvas> behind)
    {
        using var shape = Island.Island.PillGeometry(b, r);
        c.Push(shape, a); c.Blurred(22, () => behind(c)); c.Pop();
    }

    /// <summary>In over 0.12 s, held, out over 0.2 s.</summary>
    static float Ease(double t, double lasts) => (float)Math.Clamp(Math.Min(t / 0.12, (lasts - t) / 0.2), 0, 1);

    /// <summary>The keys being pressed, as caps in a row that ends at <paramref name="right"/>.</summary>
    static void Caps(Canvas c, string[] keys, float right, float y, float a, bool dark)
    {
        if (a <= 0) return;
        var ink = dark ? Col.White : Col.Black;
        float Wide(string s) => Math.Max(34, c.Measure(s, 14, FontWeight.SemiBold).w + 22);
        float x = right + 6 - keys.Sum(s => Wide(s) + 6);
        foreach (var k in keys)
        {
            float w = Wide(k);
            var b = new Box(x, y, w, 34);
            c.Fill(b, ink.A(0.09f * a), 8); c.Stroke(b.Inset(0.5f), ink.A(0.16f * a), 7.5f, 1);
            c.Text(k, b, 14, ink.A(0.88f * a), FontWeight.SemiBold, HAlign.Center);
            x += w + 6;
        }
    }
}
