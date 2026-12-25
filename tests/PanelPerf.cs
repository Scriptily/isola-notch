using System.Diagnostics;
using Isola.Island;
using Isola.Render;
using Isola.Services;
using Isola.Shell;

namespace Isola.Tests;

/// <summary>What the panel's frames cost: opened, still, scrolled fast, arrowed through and searched, on this PC's GPU or without one.</summary>
static class PanelPerf
{
    public static int Run(bool warp, float scale, bool kept = false)
    {
        Gfx.Init(warp);
        var sw = Stopwatch.StartNew(); _ = Glyphs.Groups.Count; Console.WriteLine($"list read and checked: {sw.Elapsed.TotalMilliseconds:0} ms");
        foreach (var tab in new[] { Glyphs.Emoji, Glyphs.Kaomoji, Glyphs.Symbol, ClipView.Clip })
        {
            using var r = new Scenarios.ClipRig(scale: scale, atOnce: false, fresh: tab == Glyphs.Emoji && !kept);
            var times = new List<double>();
            void Report(string what)
            {
                var l = times.OrderBy(t => t).ToList();
                Console.WriteLine($"  {tab,-8} {what,-16} {l.Count,4} frames: median {l[l.Count / 2]:0.00}, 99% {l[(int)(l.Count * 0.99)]:0.00}, worst {l[^1]:0.00} ms, over 8.3: {l.Count(t => t > 8.3)}");
                times.Clear();
            }
            bool pace = tab == Glyphs.Emoji;
            void Frames(int n, Action<int> each = null)
            {
                for (int i = 0; i < n; i++)
                {
                    if (pace) Thread.Sleep(6);   // as a screen would: the pictures arrive meanwhile
                    each?.Invoke(i);
                    r.Clock.Now += 1 / 120.0; r.View.Ux.Step(1 / 120.0);
                    long t0 = Stopwatch.GetTimestamp();
                    r.Off.Draw(c => r.View.Draw(c, r.Panel, false, true));
                    times.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                }
            }
            r.View.Open(tab); r.Off.Canvas.ForgetPictures();
            Frames(1); Report("first frame");
            Frames(120); Report("still");
            var p = r.Panel;
            Frames(480, i => { if (i % 4 == 0) { r.View.Ux.Move(p.CX, p.Bottom - 120); r.View.Ux.WheelAt(p.CX, p.Bottom - 120, -120, false, r.Clock.Now); } }); Report("wheel, fast");
            r.View.Key(new PanelKey(0x24, false, false, null)); Frames(60); times.Clear();
            Frames(240, i => { if (i % 4 == 0) r.View.Key(new PanelKey(0x28, false, false, null)); }); Report("Down held");
            Frames(120, i => { if (i % 12 == 0) r.View.Key(i / 12 is var n && n < 5 ? new PanelKey(0, false, false, "heart"[n].ToString()) : new PanelKey(0x08, false, false, null)); }); Report("typing");
        }
        return 0;
    }
}
