using System.Text.Json.Nodes;
using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;
using Isola.Services.Voice;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Box = Isola.Render.Box;

namespace Isola.Tests;

/// <summary>
/// The frames of the README's Announce notifications animation: the real island with made-up notices, and under it what
/// the voice says about each, in Isola's own wording, its words and level bar in step with the sound the real voice made
/// for them. Drawn off screen; nothing is shown and nothing is played. tools/readme-media/announce.py makes the WebP.
/// </summary>
static class AnnounceReel
{
    const int Fps = 30;
    sealed class Line { public Alert A; public string Says; public double At, From, Lasts; public float[] Level; public (string word, double from, double to)[] Words; public string Gone; }

    public static int Run(string dir, string layoutFile)
    {
        var j = JsonNode.Parse(File.ReadAllText(layoutFile))!.AsObject();
        int W = (int)j["W"]!, H = (int)j["H"]!; float k = (float?)j["Scale"] ?? 2; bool dark = (bool)j["Dark"]!;
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(dir, "f*.png")) File.Delete(f);

        var voices = new List<VoiceInfo> { Voices.Of((string)j["Voice"]!) };
        var now = DateTime.Today.AddHours(9.5);
        var e = new CalEvent("1", "Design review", now.AddMinutes(10), now.AddMinutes(40), false, "", "https://example.com/meet");
        byte[] chat = File.ReadAllBytes((string)j["Chat"]!);
        var lines = new List<Line>
        {
            new() { A = Alerts.Notification("1", "Discord", "Sam", "Still on for lunch? I found a new place by the river.", chat, 60), Gone = "notif:1", Says = Wording.Of("Discord", "Sam", "", "title", voices).text },
            new() { A = Alerts.Call("2", "Mia Reyes", null, () => { }, () => { }, () => { }), Gone = "call:2", Says = Wording.Own(new("call", "Mia Reyes"), "title", voices).text },
            new() { A = Alerts.Meeting(e, now, false, false, () => { }), Says = Wording.Own(new("event", "Design review", 10), "title", voices).text },
        };
        using (var speaker = new Speaker((string)j["Voices"]!, 2))
        {
            double t0 = 0.7;
            foreach (var l in lines)
            {
                var s = speaker.Say("en", voices[0].Key, l.Says, () => false).SelectMany(p => p).ToArray();
                // where it's heard: the quiet at both ends isn't part of it
                int a = Array.FindIndex(s, v => Math.Abs(v) > 0.02f), b = Array.FindLastIndex(s, v => Math.Abs(v) > 0.02f);
                l.At = t0; l.From = t0 + 0.85; l.Lasts = (b - a) / (double)Speaker.Rate;
                int per = Speaker.Rate / Fps;
                l.Level = Enumerable.Range(0, (b - a) / per + 1).Select(i => { double sum = 0; int n = 0; for (int x = a + i * per; x < Math.Min(s.Length, a + (i + 1) * per); x++, n++) sum += s[x] * s[x]; return (float)Math.Min(1, Math.Sqrt(sum / Math.Max(1, n)) * 5.5); }).ToArray();
                var words = l.Says.Split(' '); double all = words.Sum(w => w.Length + 1.5), at = 0;
                l.Words = words.Select(w => { double from = at / all; at += w.Length + 1.5; return (w, from, at / all); }).ToArray();
                Console.WriteLine($"\"{l.Says}\" {l.Lasts:0.00} s");
                t0 = l.From + l.Lasts + 1.25;
            }
        }
        double end = lines[^1].From + lines[^1].Lasts + 1.9;

        float w = W / k, h = H / k;
        using var off = new Scenarios.Offscreen((int)w, (int)h, k);
        var desk = Canvas.FromBgra(off.Ctx, File.ReadAllBytes((string)j["Backdrop"]!), W, H);
        var (isl, clock) = Scenarios.IslandForReel(new Config { Notifications = true }, w);
        Line on = null; int frame = 0, next = 0; bool over = true;
        // for the Store's picture: one frame, partway through one of the sentences, with the words this far down
        int still = (int?)j["Still"] ?? -1; float down = (float?)j["Down"] ?? h;
        double stop = still < 0 ? 0 : lines[still].From + lines[still].Lasts * 0.55;
        var ink = dark ? Col.White : Col.Hex(0x16161a);
        for (double t = 0; t < end; t += 1.0 / Fps, frame++)
        {
            if (next < lines.Count && lines[next].At <= t) { on = lines[next++]; over = false; isl.Alert(on.A); }
            if (on != null && !over && t > on.From + on.Lasts + 0.75) { over = true; isl.NotificationGone(on.Gone ?? on.A.Key); }
            clock.Advance(1.0 / Fps, isl);
            if (still >= 0 && t < stop - 0.5) continue;
            off.Draw(c =>
            {
                c.Image(desk, new Box(0, 0, w, h));
                isl.Render(c);
                if (on == null) return;
                float seen = (float)Math.Clamp(Math.Min((t - on.From + 0.18) / 0.18, 1 - (t - on.From - on.Lasts - 0.45) / 0.22), 0, 1);
                if (seen <= 0) return;
                Caption(c, on, t - on.From, seen);
            });
            if (still >= 0 && t < stop) continue;
            off.SavePng(Path.Combine(dir, still < 0 ? $"f{frame:D4}.png" : "voices.png"));
            if (still >= 0) break;
        }
        Console.WriteLine($"{frame} frames at {Fps} a second");
        return 0;

        // a speaker with the voice's level beside it, then what it's saying, each word lit as it's said
        void Caption(Canvas c, Line l, double at, float seen)
        {
            const float size = 21; float cy = down - 72;
            const int bars = 19; const float gap = 5.5f; float wide = 26 + bars * gap, x0 = w / 2 - wide / 2;
            c.Icon(Glyph.Volume, x0 + 8, cy, 17, ink.A(0.9f * seen));
            int i0 = (int)(at * Fps);
            for (int i = 0; i < bars; i++)
            {
                // the newest in the middle, older ones on their way out to both sides
                int back = Math.Abs(i - bars / 2), n = i0 - back; float v = n >= 0 && n < l.Level.Length ? l.Level[n] : 0;
                float tall = 3 + 21 * v * (1 - back / (bars * 0.75f));
                c.Fill(new Box(x0 + 26 + i * gap, cy - tall / 2, 3, tall), ink.A((0.35f + 0.6f * Math.Min(1, v * 1.6f)) * seen), 1.5f);
            }
            float space = c.Measure("a b", size, FontWeight.SemiBold).w - c.Measure("ab", size, FontWeight.SemiBold).w;
            float total = l.Words.Sum(x => c.Measure(x.word, size, FontWeight.SemiBold).w) + space * (l.Words.Length - 1), x1 = w / 2 - total / 2;
            foreach (var (word, from, to) in l.Words)
            {
                float ww = c.Measure(word, size, FontWeight.SemiBold).w, lit = (float)Math.Clamp((at / l.Lasts - from) / Math.Max(0.02, (to - from) * 0.6), 0, 1);
                c.Text(word, new Box(x1, down - 54, ww + 4, 30), size, ink.A((0.38f + 0.62f * lit) * seen), FontWeight.SemiBold);
                x1 += ww + space;
            }
        }
    }
}
