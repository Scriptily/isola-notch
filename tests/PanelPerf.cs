using Isola.Native;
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
        Full(scale);
        return 0;
    }

    /// <summary>The window switcher crowded: 60 windows on six desktops, on a 4K screen. Tab held, desktops gone through, the list scrolled, typed in.</summary>
    public static int Switcher()
    {
        Gfx.Init(false);
        var desks = Enumerable.Range(1, 6).Select(i => new DesktopInfo(new Guid(i, 0, 0, new byte[8]), "Desktop " + i, null, i == 1)).ToList();
        foreach (var (count, d) in new[] { (12, 1), (60, 6), (120, 6) })
        {
            var on = desks.Take(d).ToList();
            var all = Enumerable.Range(0, count).Select(i => Scenarios.SwitchRig.Win(i, on[count < 100 ? i % d : i % 8 == 0 ? 1 : 0].Id)).ToList();
            using var r = new Scenarios.SwitchRig(0, on, stays: true, windows: all, scale: 2, roomW: 1800, roomH: 980);
            void Run(string what, Action<int> each)
            {
                var cost = new List<double>(); int pics = 0;
                for (int i = 0; i < 300; i++)
                {
                    each(i); r.Clock.Advance(1 / 144.0); r.View.Ux.Step(1 / 144.0);
                    long t0 = Stopwatch.GetTimestamp();
                    var p = r.View.Panel(r.Rest, true); pics = Math.Max(pics, r.View.Previews(p, new RECT(0, 0, 1920, 1080), 1).Count);
                    r.Off.Draw(c => { r.View.DrawUnder(c, p, false); r.View.DrawOver(c, p, true); });
                    cost.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                }
                var l = cost.OrderBy(v => v).ToList();
                Console.WriteLine($"  {count,3} windows, {d} desktops  {what,-16} {pics,3} pictures: median {l[150]:0.00}, 99% {l[296]:0.00}, worst {l[^1]:0.00} ms, over 6.9: {l.Count(v => v > 6.9)}");
            }
            Run("Tab, fast", i => { if (i % 5 == 0) r.View.Key(new PanelKey(0x27, false, false, null)); });
            if (d > 1) Run("desktops, fast", i => { if (i % 6 == 0) r.View.Key(new PanelKey(i / 6 % 10 < 5 ? 0x27 : 0x25, true, false, null)); });
            Run("the wheel", i => { if (i % 6 == 0) { r.View.Ux.Move(r.Panel.CX, r.Panel.CY + 100); r.View.Ux.WheelAt(r.Panel.CX, r.Panel.CY + 100, i < 150 ? -120 : 120, false, r.Clock.Now); } });
        }
        return 0;
    }

    /// <summary>A full history: big pictures, long texts, links and text with emoji. Scrolled by the wheel at 144 Hz, first with nothing drawn yet, then again.</summary>
    static void Full(float scale)
    {
        var t = DateTime.Now; var items = new List<ClipItem>();
        string words = string.Concat(Enumerable.Repeat("The quarterly report covers three regions, and each of them needs its own summary before Friday. ", 60));
        for (int i = 0; i < 24; i++)
            items.Add((i % 4) switch
            {
                0 => new() { Id = "fi" + i, Kind = "image", Text = "Image", Image = Scenarios.ClipRig.Picture(1600, 900, 0x24507a + (uint)i * 900, 0xf2c14e), At = t.AddMinutes(-i) },
                1 => new() { Id = "fw" + i, Kind = "text", Text = i + " " + words + words, At = t.AddMinutes(-i) },
                2 => new() { Id = "fl" + i, Kind = "text", Text = "https://www.example.com/docs/" + i + "/" + new string('a', 300), At = t.AddMinutes(-i) },
                _ => new() { Id = "fe" + i, Kind = "text", Text = "Party \U0001F389 at eight " + i + " \U0001F355 bring drinks\r\n" + words, At = t.AddMinutes(-i) },
            });
        using var r = new Scenarios.ClipRig(items, scale, atOnce: false);
        r.View.Open(ClipView.Clip); r.Off.Canvas.ForgetPictures();
        foreach (var pass in new[] { "first time", "again" })
        {
            var cost = new List<double>(); r.View.Key(new PanelKey(0x24, false, false, null));
            for (int i = 0; i < 500; i++)
            {
                Thread.Sleep(4);
                if (i % 9 == 0) { r.View.Ux.Move(r.Panel.CX, r.Panel.Bottom - 120); r.View.Ux.WheelAt(r.Panel.CX, r.Panel.Bottom - 120, i < 250 ? -120 : 120, false, r.Clock.Now); }
                r.Clock.Now += 1 / 144.0; r.View.Ux.Step(1 / 144.0);
                long t0 = Stopwatch.GetTimestamp();
                r.Off.Draw(c => r.View.Draw(c, r.Panel, false, true));
                cost.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
            }
            var l = cost.OrderBy(v => v).ToList();
            Console.WriteLine($"  full     wheel, {pass,-10} {l.Count} frames: median {l[l.Count / 2]:0.00}, 99% {l[(int)(l.Count * 0.99)]:0.00}, worst {l[^1]:0.00} ms, over 6.9: {l.Count(v => v > 6.9)}");
        }
    }
}
