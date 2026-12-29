using Isola.App;
using Isola.Native;
using Isola.Island;
using Isola.Render;
using Isola.Services;
using OverFullscreen = Isola.Shell.OverFullscreen;
using DisplayPath = Isola.Shell.DisplayPath;
using DisplayWatcher = Isola.Shell.DisplayWatcher;

namespace Isola.Tests;

/// <summary>The resting eyes under a hand: stroked, circled, pressed.</summary>
public static partial class Scenarios
{
    /// <summary>The resting island, drawn as the app draws it, and a pointer to touch it with.</summary>
    sealed class EyesRig : IDisposable
    {
        public readonly Offscreen Off = new(900, 200, 2);
        public readonly Island.Island Isl; public readonly FakeHost Host; public readonly FakeClock Clock;
        public Face Face => Isl.P.Idle.Face;
        public EyesRig(Config cfg = null)
        {
            (Isl, Host, Clock) = NewIsland(cfg ?? new Config { Style = "pill" });
            Clock.Wall = new DateTime(2026, 11, 14, 14, 0, 0);
            Wait(1);
        }
        public Action OnFrame;
        void Frame() { Clock.Advance(1 / 60.0, Isl); _ = Isl.NeedsContinuousFrames; Off.Draw(c => Isl.Render(c)); OnFrame?.Invoke(); }
        public void Wait(double t) { for (double d = 0; d < t; d += 1 / 60.0) Frame(); }
        /// <summary>The pointer here, from the middle of the island; on the island it's a mouse over it.</summary>
        public void At(double dx, double dy)
        {
            var s = Isl.Shape; float x = s.CX + (float)dx, y = s.CY + (float)dy;
            Host.Pointer = (x, y, true);
            if (Math.Abs(dx) < s.W / 2 && Math.Abs(dy) < s.H / 2) Isl.MouseMove(x, y); else if (Isl.Hovering) Isl.MouseLeave();
            Frame();
        }
        /// <summary>Back and forth over it, twice a second, this far either side.</summary>
        double phase;
        public void Stroke(double t, double reach = 26) { for (double d = 0; d < t; d += 1 / 60.0) At(reach * Math.Sin((phase += 1 / 60.0) * Math.PI * 4), 3); }
        public void Circle(double turns, double rx = 110, double ry = 110) { for (double a = 0; a < Math.PI * 2 * turns; a += 0.2) At(rx * Math.Cos(a), ry * Math.Sin(a)); }
        public void Away() { phase = 0; Host.Pointer = (450, 900, true); if (Isl.Hovering) Isl.MouseLeave(); Frame(); }
        public void Shot(string n) => Scenarios.Shot(Off, "face-" + n);
        public void Dispose() => Off.Dispose();
    }

    [Scenario("stroking the eyes pets them: they smile and blush, hearts rise when it goes on, the hover card waits until it's over; one pass of the pointer isn't petting")]
    public static void EyesPetted()
    {
        using var r = new EyesRig();
        // passing over it once, on the way somewhere
        for (int x = -140; x <= 140; x += 6) r.At(x, 0);
        False(r.Face.Now == Feeling.Petted, "one pass isn't petting");
        r.Away(); r.Wait(3);
        // what a pointer does by accident: there and back twice in a hurry, small fidgeting, up and down across it, in and out
        void Never(string what, double secs, Func<double, (double x, double y)> at) { for (double d = 0; d < secs; d += 1 / 60.0) { var (x, y) = at(d); r.At(x, y); False(r.Face.Now is Feeling.Petted or Feeling.Tickled, what); } r.Away(); r.Wait(3); }
        Never("there and back twice", 0.6, d => (50 * Math.Sin(d * Math.PI * 2 / 0.3), 2));
        Never("fidgeting", 3, d => (9 * Math.Sin(d * Math.PI * 6), 2));
        Never("up and down across it", 2.5, d => (16 * Math.Sin(d * Math.PI * 4), 14 * Math.Sin(d * Math.PI * 4)));
        Never("past its edge and back, again and again", 3, d => (95 + 60 * Math.Sin(d * Math.PI * 4), 0));
        r.Stroke(0.8); False(r.Face.Now == Feeling.Petted, "not at once"); r.Stroke(0.9); Eq(Feeling.Petted, r.Face.Now, "stroked for a second and a bit"); r.Shot("petted");
        Eq(0, r.Face.Hearts, "no hearts yet");
        r.Stroke(2.5); True(r.Face.Hearts > 0, "kept up: hearts"); r.Shot("hearts");
        Eq(Mode.Rest, r.Isl.Mode, "the hover card didn't open over it");
        // the hand rests on it: the smile passes, then the card opens as ever
        r.Wait(1.1); Eq(Feeling.Happy, r.Face.Now, "it was nice"); r.Shot("after");
        r.Wait(3); Eq(Mode.Peek, r.Isl.Mode, "held still: the card, once it has passed");
        r.Away(); r.Wait(6); Eq(0, r.Face.Hearts, "the hearts are gone");
    }

    [Scenario("circling makes the eyes dizzy, on the island or around it, and they shake it off; kept up they're cross and look away; petting makes up for it")]
    public static void EyesDizzyThenCross()
    {
        using var r = new EyesRig();
        r.Circle(3.2, 24, 9); Eq(Feeling.Dizzy, r.Face.Now, "circled on the island itself: dizzy, not petted"); r.Shot("dizzy");
        r.Wait(2.25); Eq(Feeling.Shake, r.Face.Now, "shaken off"); r.Shot("shake");
        r.Away(); r.Wait(3);
        for (int i = 0; i < 2; i++) { r.Circle(3.2); Eq(Feeling.Dizzy, r.Face.Now, "again"); r.Away(); r.Wait(4.5); if (i == 0) False(r.Face.Now == Feeling.Grumpy, "twice is still play"); }
        Eq(Feeling.Grumpy, r.Face.Now, "three times: enough");
        r.At(120, 20); r.Wait(0.3); r.Shot("grumpy");
        r.Stroke(1.2); Eq(Feeling.Petted, r.Face.Now, "petted"); r.Away(); r.Wait(4); True(r.Face.Now is not (Feeling.Grumpy or Feeling.Petted), "friends again (" + r.Face.Now + ")");   // (calm, or up to something of its own: a wink)
        r.Circle(3.2); r.Away(); r.Wait(2.25); Eq(Feeling.Shake, r.Face.Now, "and forgiven: dizzy once more is only play");
    }

    [Scenario("the eyes keep still when asked: no antics with the pointer reaction off, with reduced motion or over a game, and a still face asks for hardly any frames")]
    public static void EyesKeepStill()
    {
        foreach (var (cfg, why) in new[] { (new Config { Style = "pill", EyesFollowCursor = false }, "reaction off"), (new Config { Style = "pill", ReduceMotion = true }, "reduced motion") })
        {
            using var r = new EyesRig(cfg);
            r.Stroke(1.2); False(r.Face.Now == Feeling.Petted, why + ": not petted");
            r.Away(); r.Wait(1); r.Circle(3.2); False(r.Face.Now == Feeling.Dizzy, why + ": not dizzy");
        }
        using var e = new EyesRig();
        e.Stroke(3); e.Away(); e.Wait(8);
        // left with its thoughts: the frames it asks for while nothing goes on
        int asked = 0; double next = 0;
        for (double t = 0; t < 30; t += 1 / 60.0)
        {
            e.Clock.Advance(1 / 60.0, e.Isl);
            if (e.Clock.Now < next && !e.Isl.NeedsContinuousFrames) continue;
            e.Off.Draw(c => e.Isl.Render(c)); asked++;
            next = e.Clock.Now + e.Isl.P.Idle.AmbientInterval(e.Isl);
        }
        True(asked < 30 * 60 * 0.3, $"at rest after the petting: {asked} frames in 30 s of 1800");
    }

    [Scenario("pressing the eyes squeezes them shut, a wink closes one eye, and every face is its own")]
    public static void EyesFaces()
    {
        using var r = new EyesRig();
        r.At(0, 2); var s = r.Isl.Shape;
        r.Isl.MouseDown(s.CX, s.CY + 2); r.Wait(0.2); r.Shot("pressed");
        Eq(1f, r.Face.Wearing.Squeeze, "held: squeezed shut");
        r.Isl.MouseUp(s.CX, s.CY + 2); r.Wait(0.5); Eq(0f, r.Face.Wearing.Squeeze, "let go"); Eq(Mode.Expanded, r.Isl.Mode, "and the click opens the island as ever");
        var all = Enum.GetValues<Feeling>().Where(f => f is not (Feeling.Look or Feeling.Dizzy)).ToList();
        Eq(all.Count, all.Select(Face.PoseOf).Distinct().Count(), "no two feelings share a face");
        foreach (var f in new[] { Feeling.Wink, Feeling.Grumpy, Feeling.Yawn, Feeling.Shake, Feeling.Curious, Feeling.Sad, Feeling.Happy, Feeling.Surprised })
        {
            using var e = new EyesRig(); e.Face.React(f, e.Clock.Now); e.Wait(0.28); e.Shot("is-" + f.ToString().ToLowerInvariant());
        }
    }

    [Scenario("more of the eyes under a pointer: quick strokes tickle, long petting makes hearts of them, one the pointer stays on shuts, but not under a hand coming to stroke them, between them they turn in a little, stared at they turn shy, and something carried past widens them")]
    public static void EyesMoreTouches()
    {
        using (var r = new EyesRig())
        {
            for (double d = 0; d < 1.4; d += 1 / 60.0) r.At(16 * Math.Sin(d * Math.PI * 10), 3);
            Eq(Feeling.Tickled, r.Face.Now, "stroked fast: it tickles"); r.Shot("tickled");
            r.Stroke(1.2); Eq(Feeling.Petted, r.Face.Now, "slower: petted"); r.Stroke(3.5); Eq(Feeling.Adoring, r.Face.Now, "and kept up: in love"); r.Shot("adoring");
        }
        using (var r = new EyesRig(new Config { Style = "pill", HoverToExpand = false }))
        {
            // a hand that comes to stroke them goes over both, slowly too, and stops for a moment: neither shuts
            for (double x = -60; x <= 60; x += 1.5) { r.At(x, 2); True(r.Face.Wearing is { OpenL: 1, OpenR: 1 }, $"open under a hand at {x:0}"); }
            r.At(13, 0); r.Wait(0.3); Eq(1f, r.Face.Wearing.OpenR, "a moment's stop on one: open"); for (double d = 0; d < 0.9; d += 1 / 60.0) { r.At(22 * Math.Cos(d * Math.PI * 3), 1); True(r.Face.Wearing is { OpenL: 1, OpenR: 1 }, "stroked: open"); }
            r.Away(); r.Wait(1); True(Face.Converge <= 1, "looking between them, they stay as far apart as eyes do");
            r.At(-13, 0); r.Wait(0.7); Near(0.1, r.Face.Wearing.OpenL, 0.01, "poked in one eye"); Eq(1f, r.Face.Wearing.OpenR, "the other is open"); r.Shot("poked");
            r.At(0, 0); r.Wait(0.3); True(r.Face.Wearing.Cross > 0.9f && r.Face.Wearing.OpenL == 1, "between them: both on it"); r.Shot("crossed");
            r.At(60, 30); r.Wait(0.3); Eq(0f, r.Face.Wearing.Cross, "away: straight again");
            r.Wait(2); Eq(Feeling.Curious, r.Face.Now, "stared at"); r.Wait(5.5); Eq(Feeling.Shy, r.Face.Now, "for long: shy"); r.Wait(0.4); r.Shot("shy");
            r.Wait(3); Eq(Feeling.Curious, r.Face.Now, "over it"); r.Wait(12); Eq(Feeling.Curious, r.Face.Now, "once a stare");
            r.Host.ButtonDown = true; for (int x = 200; x > 60; x -= 4) r.At(x, 60);
            Eq(Feeling.Eager, r.Face.Now, "something carried past"); r.Shot("eager");
            r.Host.ButtonDown = false; r.At(62, 60); r.Wait(0.2); False(r.Face.Now == Feeling.Eager, "let go");
        }
    }

    [Scenario("the eyes answer what happens on the PC: stars, tears, sweat, a head shaken at full volume, a yawn after hours away; and they watch a firefly, unless you come near")]
    public static void EyesAnswerThePc()
    {
        foreach (var (a, want) in new[]
        {
            (Alerts.FocusDone(2, 300, () => { }, () => { }), Feeling.Starry), (Alerts.DownloadFailed(new DownloadJob { Error = "No connection" }, null), Feeling.Crying),
            (Alerts.PerfAlert(("The processor is busy", "cpu"), () => { }), Feeling.Hot), (Alerts.Screenshot(800, 600, true, null, null, null), Feeling.Wink),
        })
        {
            using var r = new EyesRig(); r.Isl.Alert(a); r.Wait(0.5); r.Isl.EndTransient("test"); r.Wait(0.45); Eq(want, r.Face.Now, a.Title); r.Wait(0.2); r.Shot("pc-" + want.ToString().ToLowerInvariant());
        }
        using (var r = new EyesRig(new Config { Style = "pill", AutoHideMinutes = 0 }))
        {
            r.Isl.Hud(HudKind.Volume, 0.6f); r.Wait(2.3); Eq(Feeling.Calm, r.Face.Now, "volume changed: nothing to it");
            r.Isl.Hud(HudKind.Volume, 1f); r.Wait(2.2); Eq(Feeling.Shake, r.Face.Now, "all the way up: too loud");
            r.Wait(1); r.Isl.Welcome(); r.Wait(0.1); Eq(Feeling.Happy, r.Face.Now, "unlocked after a moment");
            r.Clock.Advance(4 * 3600, r.Isl); r.Isl.Welcome(); r.Wait(0.2); Eq(Feeling.Yawn, r.Face.Now, "after hours: a yawn"); r.Wait(1.3); Eq(Feeling.Happy, r.Face.Now, "then glad");
            r.Wait(3); r.Clock.Advance(4 * 3600, r.Isl); r.Wait(0.2); Eq(Feeling.Yawn, r.Face.Now, "out of sight for hours, then seen: a yawn too");
            r.Wait(3); r.Face.Daydream(r.Clock.Now); r.Wait(1.4); True(r.Face.Watching(r.Clock.Now), "a firefly"); r.Shot("firefly");
            r.At(120, 40); r.Wait(0.1); False(r.Face.Watching(r.Clock.Now), "you're more interesting");
        }
        // over a game, or with reduced motion, nothing drips or twinkles: each feeling is one still picture
        using (var r = new EyesRig(new Config { Style = "pill", ReduceMotion = true }))
        {
            r.Face.React(Feeling.Crying, r.Clock.Now); r.Wait(0.5); True(r.Face.Next(r.Clock.Now) > r.Clock.Now + 0.05, "reduced motion: a still tear, no frames for it");
        }
    }

    [Scenario("the island's sounds are close and dry: hardly anything out to the sides, and no room ringing after the note")]
    public static void SoundsAreDry()
    {
        foreach (var kind in Sounds.All.Append(Sounds.Capture)) foreach (var (id, _) in Sounds.Choices(kind))
        {
            var (l, r) = Sounds.Decode(Sounds.Render(kind, 1f, id));
            double mid = 0, side = 0; for (int i = 0; i < l.Length; i++) { mid += Math.Pow(l[i] + r[i], 2); side += Math.Pow(l[i] - r[i], 2); }
            True(10 * Math.Log10((side + 1e-9) / mid) < -20, $"{kind}/{id}: from in front, not from all around ({10 * Math.Log10((side + 1e-9) / mid):0} dB)");
        }
        // Bubble is a third of a second of glide: with the room it went on for over a second
        var (b, _) = Sounds.Decode(Sounds.Render(Sounds.Notification, 1f, "bubble"));
        True(b.Length / (double)Sounds.Rate < 0.5, $"Bubble ends when it ends ({b.Length / (double)Sounds.Rate:0.00} s)");
    }

    [Scenario("Dark / light mode: the Store version leaves it to its helper outside the package, whose writes Windows sees")]
    public static void ThemeThroughHelper()
    {
        const string key = @"Software\Isola.Tests\Theme";
        var (needs, run) = (Launcher.ThemeNeedsHelper, Launcher.RunHelper);
        try
        {
            using var asked = new ManualResetEventSlim(); string verb = null;
            Launcher.ThemeNeedsHelper = true; Launcher.RunHelper = v => { verb = v; asked.Set(); return true; };
            Launcher.ToggleTheme();
            True(asked.Wait(3000), "the helper is asked"); Eq(Launcher.FlipVerb, verb, "to flip it");
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key);
            k.SetValue("AppsUseLightTheme", 1); k.SetValue("SystemUsesLightTheme", 1);
            Launcher.FlipValues(key); Eq("0 0", $"{k.GetValue("AppsUseLightTheme")} {k.GetValue("SystemUsesLightTheme")}", "both dark");
            Launcher.FlipValues(key); Eq("1 1", $"{k.GetValue("AppsUseLightTheme")} {k.GetValue("SystemUsesLightTheme")}", "and back");
        }
        finally { Launcher.ThemeNeedsHelper = needs; Launcher.RunHelper = run; Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\Isola.Tests", false); }
    }

    [Scenario("a long search doesn't run on under the hint beside it, or under the note about waiting notifications")]
    public static void SearchTextKeepsClear()
    {
        using var off = new Offscreen(900, 400);
        var (isl, host, clock) = NewIsland(new Config { Style = "pill" });
        void Wait(double t) { for (double d = 0; d < t; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        isl.OpenSearch(); Wait(0.6);
        isl.P.Search.Type("notes"); Wait(0.5); True(isl.P.Search.HintFits, "a short search: the hint shows"); Shot(off, "search-short");
        isl.P.Search.Type("https://example.com/a/very/long/address/of/a/video/that/goes/on.webm"); Wait(0.5);
        False(isl.P.Search.HintFits, "a long one: the hint makes way"); Shot(off, "search-long");
        float before = isl.P.Search.FieldRight;
        isl.Alert(Note(1)); isl.Alert(Note(2)); Wait(0.5);
        True(isl.P.Search.FieldRight < before - 60, $"notifications waiting: the text ends before the note ({before:0} -> {isl.P.Search.FieldRight:0})"); Shot(off, "search-queued");
    }

    [Scenario("mirrored screens: the island is on the picture they share whichever was picked; no notice for switching between Extend and Duplicate; paced by the slower one")]
    public static void MirroredScreens()
    {
        const uint Edp = Isola.Native.Win32.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED, Hdmi = Isola.Native.Win32.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_HDMI;
        // as Windows reports a mirror, on one graphics chip or two: a path each, one name, one monitor
        const string One = @"\\.\DISPLAY1";
        DisplayPath panel = new(One, "Built-in panel", "laptop-path", Edp, 1920, 1080, 144), tv = new(One, "Living Room TV", "tv-path", Hdmi, 1920, 1080, 60);
        var full = new Isola.Native.RECT(0, 0, 1920, 1080);
        foreach (var pick in new[] { "laptop", "primary", "laptop-path", "tv-path" })
        {
            var (_, _, clock) = NewIsland();
            var d = new FakeDisplays(); d.Laptop(); d.Tv();
            var w = new DisplayWatcher(d) { ShowOn = () => pick }; var said = new List<string>(); w.DisplayChanged += (p, on) => said.Add((on ? "+" : "-") + p.FriendlyName);
            w.Refresh("startup");
            d.Paths.Clear(); d.Mons.Clear();   // Duplicate
            d.Paths.Add(panel); d.Paths.Add(tv); d.Mons.Add(new Shell.Monitor(9, One, full, 120, true));
            w.Refresh("display change"); clock.Advance(4);
            Eq((nint)9, w.Laptop?.Handle ?? 0, $"{pick}: on the shared picture");
            Eq(60.0, w.RateOf(One, clock.Now), "the slower screen's rate");
            d.Paths.Clear(); d.Mons.Clear(); d.Laptop(); d.Tv();   // Extend again
            w.Refresh("display change"); clock.Advance(4);
            Eq((nint)(pick == "tv-path" ? 2 : 1), w.Laptop?.Handle ?? 0, $"{pick}: extended, back on its own screen");
            Eq("", string.Join(",", said), "nothing was plugged in or out");
        }
    }

    [Scenario("two screens of the same model are told apart in Settings, each keeping its number")]
    public static void SameScreensNumbered()
    {
        const uint Dp = Isola.Native.Win32.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EXTERNAL;
        DisplayPath P(string name, string path) => new(@"\\.\DISPLAY2", name, path, Dp, 1920, 1080, 60);
        var (a, b, tv, bare) = (P("Desk 27", "path-a"), P("Desk 27", "path-b"), P("Living Room TV", "path-tv"), P("", "path-bare"));
        string Said(params DisplayPath[] p) => string.Join(" | ", DisplayWatcher.Named(p).Select(x => x.label + "=" + x.value));
        Eq("Desk 27 (1)=path-a | Living Room TV=path-tv | Desk 27 (2)=path-b | DisplayPort=path-bare", Said(a, tv, b, bare), "numbered, the others plain");
        Eq("Desk 27 (2)=path-b | Desk 27 (1)=path-a", Said(b, a), "listed the other way round: the same numbers");
        Eq("Desk 27=path-b", Said(b), "one alone: no number");
    }

    [Scenario("the launcher finds Isola's own settings by its name")]
    public static void IsolaSettingsByName()
    {
        foreach (var q in new[] { "settings", "isola", "isola settings", "isola set" })
        {
            var (isl, _, clock) = NewIsland(); isl.OpenSearch(); isl.P.Search.Type(q); clock.Advance(0.5, isl);
            Eq("Island settings", isl.P.Search.Items.FirstOrDefault()?.Title, $"first for \"{q}\"");
        }
    }

    [Scenario("a game's frames are counted from numbers any program can read: nothing to allow; one frame in two counters is one; paused is 0; a game Windows hides falls back to the events")]
    public static void FramesWithoutPermission()
    {
        double now = 100; uint[] at = { 0, 0, 5000, 0 }; bool open = true; int reads = 0;
        var st = new FrameStats { Now = () => now, Read = _ => { reads++; return open ? (uint[])at.Clone() : null; } };
        True(double.IsNaN(st.Rate(7)), "one look: nothing to tell yet");
        double frames = 0;
        void Play(double secs, double fps) { for (double t = 0; t < secs - 1e-6; t += 0.25) { now += 0.25; frames += fps * 0.25; at[0] = (uint)frames; at[1] = (uint)frames; st.Rate(7); } }
        Play(3, 144); Near(144, st.Rate(7), 1.01, "144, though each frame is in two counters");
        Play(1.25, 60); Near(60, st.Rate(7), 1.01, "down to 60 within a second or so");
        Play(1.5, 0); Eq(0.0, st.Rate(7), "paused: 0, not unknown");
        at[0] = uint.MaxValue - 9; at[1] = 0; Play(0, 0); now += 0.25; st.Rate(7); now += 2; st.Rate(7); at[0] = 50; now += 1; Near(60, st.Rate(7), 0.01, "a counter that runs over goes on");
        int before = reads; st.Rate(7); st.Rate(7); Eq(before, reads, "asked twice in a moment: read once");
        at = new uint[] { 9, 9 }; now += 1; True(double.IsNaN(st.Rate(7)), "a graphics chip gone: it starts over");
        at = new uint[] { 0, 0 }; True(double.IsNaN(st.Rate(8)), "one that hasn't drawn"); now += 1; True(double.IsNaN(st.Rate(8)), "is unknown, so no FPS column");
        False(st.Refused(7), "readable"); open = false; now += 1; True(double.IsNaN(st.Rate(7)) && st.Refused(7), "kept to itself: said so");
        False(FrameCounter.NeedsEvents(false, 0.5), "counted: Windows' events stay off, and with them the permission");
        True(FrameCounter.NeedsEvents(true, 0) && FrameCounter.NeedsEvents(false, 8), "hidden, or silent for a while: the events");
        // the real thing on whatever this is: no graphics chip, or one, it answers and never throws
        var real = new FrameStats(); uint me = (uint)Environment.ProcessId; real.Rate(me); Thread.Sleep(450); _ = real.Rate(me); real.Clear();
    }

    [Scenario("a long notification under the strip goes past once at a reading pace and stays until it has; its words go with its pill, not before; the next one waiting moves it along")]
    public static void LongNoticeUnderStrip()
    {
        foreach (float o in new[] { 20f, 300, 900, Canvas.LongestLine })
        {
            double read = Canvas.LineSeconds(o);
            True(read <= Canvas.LongestRead + 0.01, $"{o}: {read:0.0} s at the most");
            Near(o, Canvas.LineOffset(o, read - 1.2), 0.5, $"{o}: at its end before it goes"); Near(o, Canvas.LineOffset(o, 90), 0.01, "and stays there");
        }
        using var off = new EyesRig(new Config { Style = "notch", AlertSeconds = 10, StripItems = new() { "fps", "cpu", "cputemp", "gpu", "gputemp", "ram" } });
        var isl = off.Isl; isl.Svc.Perf = new PerfService(new StripPerf()); isl.Svc.Perf.Apply(new StripPerf().Read());
        isl.SetStrip(true, true, "Some Game"); off.Wait(1);
        string body = string.Join(" ", Enumerable.Repeat("the train on platform four leaves twelve minutes late", 4)) + " so take the bus";
        // bright pixels in the row under the strip, over its words
        int Lit() { var u = isl.UnderBoxForTest; int n = 0; if (u.W < 1) return 0; var px = off.Off.Pixels(200); for (int y = (int)(u.Y * 2) + 8; y < Math.Min(199, u.Bottom * 2 - 8); y++) for (int x = (int)(u.X * 2) + 90; x < u.Right * 2 - 30; x++) if (px[(y * 1800 + x) * 4] > 24) n++; return n; }
        double Stays(Alert a, double most = 30) { if (isl.UnderAlert != a) isl.Alert(a); double t0 = off.Clock.Now; while (off.Clock.Now - t0 < most && isl.UnderAlert == a) off.Wait(0.1); return off.Clock.Now - t0; }
        Near(10, Stays(Alerts.Notification("s", "Example Chat", "Sam", "Hi", null, 10)), 0.3, "a short one: the time in Settings");
        off.Wait(2);
        var longOne = Alerts.Notification("l", "Example Chat", "Sam", body, null, 5);
        isl.Alert(longOne); off.Wait(4); Shot(off.Off, "under-long-mid");
        double left = Stays(longOne);
        True(longOne.ReadFor > 11 && left + 4 > 12 && left < 20, $"a long one stays until it has gone past ({longOne.ReadFor:0.0} s to read, set to 5)");
        off.Wait(0.03); Shot(off.Off, "under-long-leaving"); True(Lit() > 40, "its words are still there as the pill goes");
        off.Wait(2);
        var first = Alerts.Notification("a", "Example Chat", "Sam", body, null, 10);
        isl.Alert(first); off.Wait(1); isl.Alert(Alerts.Notification("b", "Example Chat", "Alex", "Lunch?", null, 10));
        double held = off.Clock.Now - 1; while (off.Clock.Now - held < 20 && isl.UnderAlert == first) off.Wait(0.1); held = off.Clock.Now - held;
        Near(Isola.Island.Island.UnderBrisk, held, 0.4, "another one waiting: on to it"); Eq("Alex", isl.UnderAlert?.Title, "the next"); off.Wait(0.12); Shot(off.Off, "under-long-swap");
        string cut = CompactPage.Fitting(off.Off.Canvas, "Sam", string.Join(" ", Enumerable.Repeat(body, 8)), 2400);
        True(cut.EndsWith("\u2026") && cut.Length > 200 && cut.Length < 900, $"far too long: cut at what can be read ({cut.Length} letters)");
    }
    sealed class StripPerf : IPerfSource
    {
        public PerfSample Read() => new() { Cpu = 0.35, Gpu = 1, Ram = 0.6, CpuTemp = 71, GpuTemp = 88, Fps = 140, Down = 9e4, Up = 2e4 };
        public void Dispose() { }
    }

    [Scenario("the strip's graphics card is the busiest real one, never Windows' software renderer; a temperature that skips a reading keeps its last for ten seconds")]
    public static void GpuTempSteady()
    {
        var used = new Dictionary<string, double> { ["0x0_0xA"] = 0.31, ["0x0_0xB"] = 0, ["0x0_0xC"] = 1.0 };
        Eq("0x0_0xA", RealPerf.Busiest(used, new[] { "0x0_0xa", "0x0_0xb" }).Key, "the software renderer at 100% isn't it");
        Eq("0x0_0xC", RealPerf.Busiest(used, Array.Empty<string>()).Key, "with no other, it is");
        using var p = new RealPerf();
        Eq(71.0, p.Steady("g", 71, 1000), "as read"); Eq(71.0, p.Steady("g", double.NaN, 4000), "skipped: the last"); Eq(73.0, p.Steady("g", 73, 5000), "and on");
        True(double.IsNaN(p.Steady("g", double.NaN, 16000)), "gone for more than ten seconds: unknown"); True(double.IsNaN(p.Steady("h", double.NaN, 16000)), "never read: unknown");
    }

    [Scenario("going in and out of a game with a notification up: it chimes once, keeps its clock as it moves, and those waiting behind it still come; a call goes on ringing")]
    public static void NoticeKeepsItsClock()
    {
        (Island.Island isl, FakeClock clock, List<string> chimes) New()
        {
            var (i, _, c) = NewIsland(new Config()); i.Svc.Perf = new PerfService(new StripPerf()); var heard = new List<string>();
            i.SoundOn = a => heard.Add(a.Title); c.Advance(0.5, i); return (i, c, heard);
        }
        bool Up(Island.Island i, Alert a) => i.CurrentAlert == a && i.Mode == Mode.Alert || i.UnderAlert == a;
        var (isl, clock, chimes) = New();
        var n = Alerts.Notification("a", "Example Chat", "Sam", "Hi", null, 10);
        isl.Alert(n); double t0 = clock.Now; bool strip = false;
        while (Up(isl, n) && clock.Now - t0 < 60) { clock.Advance(1.5, isl); strip = !strip; isl.SetStrip(strip, strip, strip ? "Some Game" : ""); clock.Advance(0.1, isl); }
        Eq(1, chimes.Count, "one chime, however often you go in and out"); Near(10, clock.Now - t0, 2, "gone when its ten seconds are up");

        // a long one, whose message takes longer than that to read: twenty seconds in all at the most
        using (var r = new EyesRig(new Config { Style = "notch" }))
        {
            r.Isl.Svc.Perf = new PerfService(new StripPerf()); r.Isl.Svc.Perf.Apply(new StripPerf().Read());
            var l = Alerts.Notification("l", "Example Chat", "Sam", string.Join(" ", Enumerable.Repeat("the train on platform four leaves twelve minutes late", 6)), null, 10);
            r.Isl.Alert(l); t0 = r.Clock.Now; strip = false;
            while (Up(r.Isl, l) && r.Clock.Now - t0 < 60) { strip = !strip; r.Isl.SetStrip(strip, strip, strip ? "Some Game" : ""); r.Wait(2); }
            True(r.Clock.Now - t0 is > 8 and < 22.5, $"a long one too ({r.Clock.Now - t0:0.0} s)");
        }

        // two waiting behind it under the strip, and out of the game
        (isl, clock, chimes) = New(); isl.SetStrip(true, true, "Some Game");
        foreach (var who in new[] { "Sam", "Alex", "Robin" }) isl.Alert(Alerts.Notification(who, "Example Chat", who, "Hi", null, 10));
        clock.Advance(1, isl); isl.SetStrip(false, false, ""); clock.Advance(20, isl);
        Eq("Alex Robin Sam", string.Join(" ", chimes.OrderBy(x => x)), "each comes, and chimes, once");

        (isl, clock, chimes) = New(); isl.Alert(Alerts.Call("c", "Sam", null, () => { }, () => { }, null)); clock.Advance(1, isl);
        isl.SetStrip(true, true, "Some Game"); clock.Advance(0.5, isl); Eq(2, chimes.Count, "a call rings on under the strip");
        clock.Advance(80, isl); True(isl.UnderAlert == null, "and gives up when it would have");
    }

    [Scenario("tucked away with a song on, into a game and out again: the island that wakes is the song's pill from its first frame, not the strip with the song under it; into the game it comes down as the strip")]
    public static void WakesInItsOwnShape()
    {
        foreach (var style in new[] { "notch", "pill" })
        {
            using var r = new EyesRig(new Config { Style = style }); var isl = r.Isl;
            isl.Svc.Perf = new PerfService(new StripPerf()); isl.Svc.Perf.Apply(new StripPerf().Read());
            isl.Svc.Media = new FakeMedia(r.Clock) { Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Playing = true, Duration = 200 } };
            isl.ActivityChanged(); r.Wait(1); float song = isl.Shape.W;
            isl.SetMode(Mode.Hidden, "tucked away"); r.Wait(1);
            isl.SetStrip(true, true, "Some Game");
            for (int i = 0; i < 40; i++) { r.Wait(1 / 60.0); True(isl.Shape.W > song + 60, $"{style}: comes down as the strip, frame {i} ({isl.Shape.W:0}, the song's is {song:0})"); }
            r.Wait(2); Eq("media", isl.UnderKind, "the song under it");
            isl.SetStrip(false, false, ""); r.Wait(1.5); Eq(Mode.Hidden, isl.Mode, "tucked away again");
            isl.Reveal("hover");
            for (int i = 0; i < 40; i++)
            {
                r.Wait(1 / 60.0); if (i == 9) Shot(r.Off, "wake-" + style);
                True(isl.Shape.W < song + 30, $"{style}: wakes as the song's pill, frame {i} ({isl.Shape.W:0}, wanted {song:0})");
                True(isl.UnderBoxForTest.W < 1, $"{style}: and nothing under it, frame {i}");
            }
        }
    }

    [Scenario("Isola started over a game: the hello keeps its glass to the end though the game is found halfway, and the glass fades to solid, never in one frame; then Windows' backdrop is let go")]
    public static void HelloKeepsItsGlass()
    {
        var was = Isola.Render.SeaGlass.Effects; Isola.Render.SeaGlass.Effects = () => true;
        try
        {
            var (isl, host, clock) = NewIsland(new Config { Theme = "glass", AnimateOverGames = true }, hello: true);
            isl.Svc.Perf = new PerfService(new StripPerf()); isl.Svc.Perf.Apply(new StripPerf().Read());
            using var off = new Offscreen(900, 200); float A() => isl.Glass?.A ?? 0; void F() { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
            for (int i = 0; i < 50; i++) F();
            Eq(Mode.Hello, isl.Mode, "saying hello"); Near(1, A(), 0.02, "in glass");
            isl.GameOnScreen = isl.GameInFront = true; isl.SetStrip(true, true, "Some Game");
            float last = A(), step = 0; int inHello = 0, fading = 0;
            for (int i = 0; i < 600; i++)
            {
                F(); step = Math.Max(step, last - A()); last = A();
                if (isl.Mode == Mode.Hello) { inHello++; Near(1, last, 0.02, "the hello stays glass to its end"); } else if (last > 0) fading++;
            }
            True(inHello > 20, "found while it said hello"); True(isl.StripOn && fading is > 6 and < 40, $"then fades to solid ({fading} frames)"); True(step < 0.25f, $"never in one frame ({step:0.00})");
            Eq(0f, last, "solid over the game"); False(isl.GlassWanted, "and Windows' backdrop let go");
        }
        finally { Isola.Render.SeaGlass.Effects = was; }
    }

    [Scenario("a game going in and out of fullscreen keeps its frame rate: its frames move from one counter to the other, and it's told apart from one whose frames are in both")]
    public static void FramesAcrossFullscreen()
    {
        double now = 100, frames = 0; uint[] at = { 0, 0, 0, 0 };
        var st = new FrameStats { Now = () => now, Read = _ => (uint[])at.Clone() };
        void Play(double secs, bool direct) { for (double t = 0; t < secs - 1e-6; t += 0.1) { now += 0.1; at[direct ? 0 : 1] += 12; frames += 12; st.Rate(7); } }
        st.Rate(7); Play(2, false); Near(120, st.Rate(7), 0.5, "in a window"); False(st.Direct(7), "through the desktop");
        for (int i = 0; i < 12; i++) { Play(0.1, true); Near(120, st.Rate(7), 0.5, $"into fullscreen, {i + 1} tenths in"); }
        True(st.Direct(7), "straight to the screen");
        for (int i = 0; i < 12; i++) { Play(0.1, false); Near(120, st.Rate(7), 0.5, $"and out, {i + 1} tenths in"); }
        False(st.Direct(7), "through the desktop again"); now += 0.3; st.Rate(7); False(st.Direct(7), "paused: not called direct");
        for (int i = 0; i < 20; i++) { now += 0.1; at[0] += 12; at[1] += 12; st.Rate(7); }
        Near(120, st.Rate(7), 0.5, "each frame in both counters: once"); False(st.Direct(7), "and the desktop has them");
    }

    [Scenario("fullscreen Minecraft: its window goes a pixel taller as it takes the screen, before a frame gets past the desktop, and back when the strip goes; quick F11s each count; left alone while something else is in front, once the game has moved it, against a game that undoes it, and where it doesn't help")]
    public static void StripOverFullscreenGame()
    {
        True(new Config().StripOverFullscreen, "on from the start: a strip gone on F11 looks broken");
        var scr = new RECT { Right = 2880, Bottom = 1800 }; var window = new RECT { Left = 300, Top = 200, Right = 1300, Bottom = 900 };
        var win = window; var moves = new List<int>(); bool stubborn = false, deaf = false; double now = 0;
        var o = new OverFullscreen { Rect = _ => win, Place = (_, r) => { moves.Add(r.Bottom); if (!stubborn) win = r; } };
        void Look(nint game = 5, double secs = 0.1) { for (double t = 0; t < secs - 1e-6; t += 0.1) { now += 0.1; o.Look(game, game == 0 ? default : scr, () => deaf || win.Bottom == 1800, now); } }
        string Moves() { var m = string.Join(" ", moves); moves.Clear(); return m; }
        True(OverFullscreen.Knows("GLFW30") && OverFullscreen.Knows("LWJGL") && !OverFullscreen.Knows("WINDOWSCLIENT") && !OverFullscreen.Knows("UnrealWindow"), "OpenGL's windows only");
        Look(); Eq("", Moves(), "in a window: untouched");
        win = scr; Look(); Eq("1801", Moves(), "at the first look, not once its frames have gone past"); Look(secs: 5); Eq("", Moves(), "and once");
        for (int i = 0; i < 6; i++) { win = window; Look(); win = scr; Look(); Eq("1801", Moves(), $"F11 out and in within a moment, time {i + 1}"); }
        for (int i = 0; i < 5; i++)
        {
            // Alt+Tab: something else in front, the game minimized; back again well within a second
            o.Away(); Eq("", Moves(), "something else in front: left as it is"); now += 0.4; win = scr; Look(); Eq("1801", Moves(), $"tabbed away and quickly back, time {i + 1}: at once");
        }
        stubborn = true; o.Away(); win = scr; Look(); Look(); Look(); Eq("1801", Moves(), "asked, and the game hasn't got to it yet: not asked over and over"); stubborn = false; win.Bottom++;
        Look(0); Eq("1800", Moves(), "the strip hidden: as it was"); Eq(1800, win.Bottom, "to the pixel");
        Look(); win = window; moves.Clear(); Look(0); Eq("", Moves(), "out of fullscreen by itself: left where the game put it");
        win = scr; stubborn = true; Look(secs: 30); Eq("1801 1801 1801", Moves(), "one that undoes it: three goes, then left alone");
        Look(0); Moves(); stubborn = false; deaf = true; Look(secs: 30); Eq("1801 1800", Moves(), "one it doesn't help: put back");
        o.Away(); Look(0); Look(secs: 5); Eq("", Moves(), "and not tried on it again");

        // the strip's key, in fullscreen: the window stays as it is, hidden or shown
        foreach (bool setting in new[] { true, false })
        {
            win = window; moves.Clear(); stubborn = deaf = false; o = new OverFullscreen { Rect = _ => win, Place = (_, r) => { moves.Add(r.Bottom); win = r; } }; bool? key = null; bool here = true;
            void Frame(double secs) { for (double t = 0; t < secs; t += 0.1) { now += 0.1; bool on = App.App.StaysOver(o.Holds(5, scr), here, setting, App.App.StripWanted(key, 7, 7, here, setting)); o.Look(on ? 5 : 0, on ? scr : default, () => win.Bottom == 1800, now); } }
            Frame(1); win = scr; Frame(3); Eq(setting ? "1801" : "", Moves(), $"into fullscreen, the strip {(setting ? "on" : "off")} in Settings");
            key = true; Frame(3); Eq(setting ? "" : "1801", Moves(), "shown by its key");
            for (int i = 0; i < 4; i++) { key = false; Frame(0.5); Eq("", Moves(), "hidden by its key: no change to the window, so no black flash"); key = true; Frame(2); Eq("", Moves(), "and shown again"); }
            key = false; Frame(1); win = window; Frame(1); Eq("", Moves(), "out of fullscreen"); win = scr; Frame(3); Eq(setting ? "1801" : "", Moves(), "in again with the strip hidden: ready for the key only where the strip is on");
            key = null; here = false; win = window; Frame(1); moves.Clear(); win = scr; Frame(3); Eq("", Moves(), "on a screen the strip isn't on: untouched");
        }
    }

    [Scenario("under the strip, a right-to-left message from someone whose name is in English opens on its first words at the right and slides right, its punctuation where it belongs; an English one from a right-to-left name still slides left")]
    public static void RtlMessageUnderStrip()
    {
        string hi = "\u05e9\u05dc\u05d5\u05dd \u05e2\u05d5\u05dc\u05dd ";   // "hello world"
        string rtl = string.Concat(Enumerable.Repeat(hi, 14)), ltr = string.Concat(Enumerable.Repeat("hello world ", 14));
        using var r = new EyesRig(new Config { Style = "notch", AlertSeconds = 10, StripItems = new() { "fps", "cpu", "cputemp", "gpu", "gputemp", "ram" } });
        var isl = r.Isl; isl.Svc.Perf = new PerfService(new StripPerf()); isl.Svc.Perf.Apply(new StripPerf().Read()); isl.SetStrip(true, true, "Some Game"); r.Wait(1);
        // where the bright sender's name is, as a share of the line: it starts where the reading does, and leaves the other way
        float Name() { var u = isl.UnderBoxForTest; var px = r.Off.Pixels(200); double sum = 0, at = 0; for (int x = (int)((u.X + 40) * 2); x < (u.Right - 14) * 2; x++) for (int y = (int)(u.Y * 2) + 10; y < u.Bottom * 2 - 10; y++) if (px[(y * 1800 + x) * 4] > 190) { sum++; at += x; } return sum == 0 ? -1 : (float)((at / sum / 2 - u.X) / u.W); }
        void Goes(string title, string body, bool right)
        {
            var al = Alerts.Notification(title, "Example Chat", title, body, null, 6); isl.Alert(al); r.Wait(0.9); float at = Name(); Shot(r.Off, $"under-{(right ? "rtl" : "ltr")}-start");
            True(right ? at > 0.7f : at is > 0 and < 0.4f, $"{(right ? "right" : "left")} to start ({at:0.00})");
            r.Wait(3); Shot(r.Off, $"under-{(right ? "rtl" : "ltr")}-mid"); True(Name() < 0, "gone past, on its side"); while (isl.UnderAlert == al) r.Wait(0.2); r.Wait(1);
        }
        Goes("Sam", rtl, true); Goes("\u05e9\u05dc\u05d5\u05dd", ltr, false);
        Eq("\u202b\u05e9\u05dc\u05d5\u05dd?\u202c  ", Canvas.RtlTail("  \u05e9\u05dc\u05d5\u05dd?"), "marked as right to left, the gap facing the name");
        Eq("\"Live\" - ", Canvas.RtlTail(" - \"Live\""), "only the separator moves");
    }

    [Scenario("a paused song comes back after a notification: the song first, then its pause sign eases in over it, under the strip and in the pill; with transitions off it's all there in one frame")]
    public static void PauseSignEasesBackIn()
    {
        foreach (bool strip in new[] { true, false })
            foreach (bool smooth in new[] { true, false })
            {
                if (!strip && !smooth) continue;
                using var r = new EyesRig(new Config { Style = "notch", AlertSeconds = 5, AnimateOverGames = smooth }); var isl = r.Isl; string where = strip ? "under the strip" : "in the pill";
                isl.Svc.Perf = new PerfService(new StripPerf()); isl.Svc.Perf.Apply(new StripPerf().Read());
                isl.Svc.Media = new FakeMedia(r.Clock) { Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Duration = 200 } };
                isl.ActivityChanged(); if (strip) isl.SetStrip(true, true, "Some Game"); r.Wait(3);
                float Sign() => isl.Ux.AnimValue("sign:pause") is var v && float.IsNaN(v) ? 0 : v;
                Near(1, Sign(), 0.01, $"{where}: paused");
                isl.Alert(Alerts.Notification("a", "Example Chat", "Sam", "Hello there", null, 5)); r.Wait(2);
                bool Up() => strip ? isl.UnderAlert != null : isl.Mode == Mode.Alert;
                True(Up(), "a notification"); while (Up()) r.Wait(1 / 60.0);
                if (!smooth) { r.Wait(1 / 30.0); Near(1, Sign(), 0.01, "transitions off: there at once"); continue; }
                float last = Sign(), step = 0; int rising = 0; True(last < 0.05f, $"{where}: not there as the song comes back ({last:0.00})");
                for (int i = 0; i < 90; i++) { r.Wait(1 / 60.0); float s = Sign(); step = Math.Max(step, s - last); if (s is > 0.03f and < 0.97f) rising++; last = s; }
                Near(1, last, 0.02, $"{where}: back"); True(step < 0.25f && rising >= 8, $"{where}: eased in ({rising} frames, {step:0.00} at the most in one)");
            }
    }

    [Scenario("the strip hidden over a fullscreen game with a notification under it: the notification waits instead of opening in full over the game, comes back under the strip or after the game with the time it had left, and isn't brought up again long after; set to show over fullscreen apps, it does")]
    public static void HiddenStripKeepsNoticeAway()
    {
        foreach (var over in new[] { false, true })
        {
            var (isl, host, clock) = NewIsland(new Config { HideInFullscreen = true, AlertsOverFullscreen = over, AlertSeconds = 10 });
            isl.Svc.Perf = new PerfService(new StripPerf()); isl.Svc.Perf.Apply(new StripPerf().Read());
            int chimes = 0; isl.SoundOn = _ => chimes++;
            void Note(string key) => isl.Alert(new Alert { Key = key, Kind = "notification", Title = "Sam", Subtitle = "Chat", Detail = "See you at noon", Seconds = 10, Created = clock.Now });
            isl.SetStrip(true, true, "Some Game"); isl.SetFullscreen(true, "a game"); clock.Advance(1, isl);
            Note("n1"); clock.Advance(2, isl); Eq("n1", isl.UnderAlert?.Key, "under the strip"); Eq(1, chimes, "chimed");

            isl.SetStrip(false, false, ""); clock.Advance(1, isl);
            if (over) { Eq(Mode.Alert, isl.Mode, "the setting says over fullscreen apps: shown"); continue; }
            Eq(Mode.Off, isl.Mode, "hidden: nothing over the game"); Eq(null, isl.CurrentAlert, "no notice in full");
            isl.SetStrip(true, true, "Some Game"); clock.Advance(1, isl);
            Eq("n1", isl.UnderAlert?.Key, "the strip back: under it again"); Eq(1, chimes, "without chiming again");
            clock.Advance(9, isl); Eq(null, isl.UnderAlert, "for the time it had left, not all over");

            Note("n2"); clock.Advance(2, isl); isl.SetStrip(false, false, ""); clock.Advance(1, isl); Eq(Mode.Off, isl.Mode, "hidden again");
            isl.SetFullscreen(false, "left"); clock.Advance(0.5, isl); Eq("n2", isl.CurrentAlert?.Key, "out of the game soon: the rest of it"); clock.Advance(12, isl);

            isl.SetStrip(true, true, "Some Game"); isl.SetFullscreen(true, "a game"); Note("n3"); clock.Advance(2, isl); isl.SetStrip(false, false, "");
            clock.Advance(300, isl); isl.SetFullscreen(false, "left"); clock.Advance(1, isl);
            Eq(null, isl.CurrentAlert, "out of the game much later: seen already, not brought up again"); Eq(3, chimes, "no more chimes");

            isl.SetStrip(true, true, "Some Game"); isl.SetFullscreen(true, "a game"); Note("n4"); clock.Advance(2, isl); isl.SetStrip(false, false, "");
            clock.Advance(300, isl); isl.SetStrip(true, true, "Some Game"); clock.Advance(1, isl); Eq(null, isl.UnderAlert, "nor under the strip");
        }
    }

    [Scenario("the strip coming on over a game goes back above it before its first frame: a game that came forward while the strip was hidden covered the slide, and the strip popped up in place")]
    public static void StripSlidesInAboveTheGame()
    {
        var (isl, host, clock) = NewIsland(new Config { HideInFullscreen = true });
        isl.Svc.Perf = new PerfService(new StripPerf()); isl.Svc.Perf.Apply(new StripPerf().Read());
        isl.SetFullscreen(true, "a game"); clock.Advance(0.3, isl); int was = host.Raised;
        isl.SetStrip(true, true, "Some Game"); Eq(was + 1, host.Raised, "above the game at once"); True(isl.Shape.Bottom < 5, "before any of it shows");
        clock.Advance(1, isl); isl.SetStrip(true, true, "Some Game"); Eq(was + 1, host.Raised, "and only as it comes on");
        isl.SetStrip(false, false, ""); clock.Advance(1, isl); isl.SetStrip(true, false, ""); Eq(was + 1, host.Raised, "no game: nothing to move above");
    }

    /// <summary>The kinds of notice, as their makers set them: what can wait, and what can't (a call, an alarm, a reminder).</summary>
    static readonly (string kind, int prio, bool sticky, double secs, double max, bool waits)[] NoticeKinds =
    {
        ("notification", 0, false, 10, 0, true), ("bluetooth", 0, false, 4, 0, true), ("download", 0, false, 6, 0, true), ("meeting", 1, false, 20, 0, true), ("notification", 0, true, 10, 600, true),
        ("battery", 2, false, 6, 0, false), ("call", 3, true, 30, 75, false), ("timer", 2, false, 60, 0, false), ("reminder", 2, true, 30, 600, false), ("agent", 2, true, 30, 500, false),
    };

    [Scenario("every kind of notice up outside a fullscreen game, then in, the strip hidden and shown and hidden, and out again: what can wait stays off the game and comes back, calls and alarms stay up, none is lost and no clock starts over; with the strip hidden already, the same")]
    public static void EveryNoticeInAndOutOfAGame()
    {
        foreach (var stacked in new[] { true, false })
        foreach (var n in NoticeKinds)
        {
            string what = $"{n.kind}{(n.sticky ? " that waits for an answer" : "")}, {(stacked ? "under the strip" : "over it")}";
            var (isl, host, clock) = NewIsland(new Config { HideInFullscreen = true, StripStacked = stacked });
            isl.Svc.Perf = new PerfService(new StripPerf()); isl.Svc.Perf.Apply(new StripPerf().Read());
            int chimes = 0; isl.SoundOn = _ => chimes++;
            Alert A() => new() { Key = "k", Kind = n.kind, Priority = n.prio, Sticky = n.sticky, Seconds = n.secs, MaxSeconds = n.max, Title = "Sam", Subtitle = "Chat" };
            void Inside(string when)
            {
                clock.Advance(0.4, isl);
                if (isl.StripOn && stacked) Eq(n.kind, isl.UnderAlert?.Kind, $"{what}, {when}: under the strip");
                else if (n.waits) Eq(isl.StripOn ? Mode.Rest : Mode.Off, isl.Mode, $"{what}, {when}: off the game");
                else Eq(Mode.Alert, isl.Mode, $"{what}, {when}: can't wait, still up");
            }
            void Strip(bool on) => isl.SetStrip(on, on, on ? "Some Game" : "");

            isl.Alert(A()); clock.Advance(0.5, isl); Eq(Mode.Alert, isl.Mode, what + ": up outside");
            Strip(true); isl.SetFullscreen(true, "a game"); Inside("in the game");
            Strip(false); Inside("the strip hidden"); Strip(true); Inside("shown again"); Strip(false); Inside("hidden again");
            isl.SetFullscreen(false, "left"); clock.Advance(0.3, isl); Eq(Mode.Alert, isl.Mode, what + ": back outside, not lost");
            if (n.kind is not ("call" or "timer")) Eq(1, chimes, what + ": chimed once");
            double left = 0; while (isl.Mode == Mode.Alert && left < 700) { clock.Advance(0.1, isl); left += 0.1; }
            double whole = n.sticky ? n.max : n.secs;
            // (under the strip an alarm is brief: a game's own clicks can't stop it there)
            True(left < whole - 0.5, $"{what}: the time it had left ({left} of {whole})");
            if (n.sticky) True(left > whole - 8, $"{what}: all of what it had left ({left} of {whole})");

            // the strip hidden already
            isl.Alert(A()); clock.Advance(0.5, isl); isl.SetFullscreen(true, "a game"); Inside("strip hidden already"); isl.SetFullscreen(false, "left"); clock.Advance(0.3, isl);
            Eq(Mode.Alert, isl.Mode, what + ": strip hidden already, not lost");
            isl.SetFullscreen(true, "a game"); clock.Advance(300, isl); isl.SetFullscreen(false, "left"); clock.Advance(0.5, isl);
            if (n.waits) Eq(n.sticky, isl.Mode == Mode.Alert, what + ": much later, only what waits for an answer");
        }
    }

    [Scenario("notifications held until you're done: one up as a fullscreen video or a game starts waits too, with those that come meanwhile, in one summary after; a call ringing isn't held, and quick looks in and out don't keep one up for good")]
    public static void NoticeUpAsYouStartIsHeld()
    {
        foreach (var game in new[] { false, true })
        foreach (var more in new[] { 0, 2 })
        {
            string what = (game ? "a game" : "a video") + $", {more} more";
            var (isl, host, clock) = NewIsland(new Config { HideInFullscreen = true, HoldWhileFocused = true, AutoHideMinutes = 0 });
            isl.Svc.Perf = new PerfService(new StripPerf()); isl.Svc.Perf.Apply(new StripPerf().Read());
            Alert Note(string key) => new() { Key = key, Kind = "notification", Title = key, Subtitle = "Chat", Seconds = 10 };
            void In() { if (game) isl.SetStrip(true, true, "Some Game"); isl.SetFullscreen(true, what); isl.SetAnyFullscreen(true); clock.Advance(0.5, isl); }
            void Out() { isl.SetFullscreen(false, "done"); if (game) isl.SetStrip(false, false, ""); isl.SetAnyFullscreen(false); clock.Advance(2.2, isl); }

            isl.Alert(Note("first")); isl.Alert(Note("second")); clock.Advance(1, isl); In();
            Eq(game ? Mode.Rest : Mode.Off, isl.Mode, what + ": nothing over it"); Eq(null, isl.UnderAlert, what + ": nor under the strip"); Eq(2, isl.HeldAlerts.Count, what + ": both held, the one waiting its turn too");
            for (int i = 0; i < more; i++) isl.Alert(Note("m" + i));
            clock.Advance(600, isl); Out();
            Eq($"{2 + more} while you were focused", isl.CurrentAlert?.Title, what + ": one summary of them all"); clock.Advance(20, isl); Eq(Mode.Rest, isl.Mode, what + ": and nothing after it");

            isl.Alert(Note("alone")); clock.Advance(2, isl); In(); clock.Advance(600, isl); Out(); Eq("alone", isl.CurrentAlert?.Title, what + ": alone, it comes as itself");
            clock.Advance(7, isl); Eq("alone", isl.CurrentAlert?.Title, what + ": for its whole turn"); clock.Advance(4, isl); Eq(null, isl.CurrentAlert, what + ": then goes");

            isl.Alert(Note("quick")); int looks = 0;
            for (; looks < 20 && (looks == 0 || isl.CurrentAlert != null); looks++) { clock.Advance(1, isl); In(); Out(); }
            True(looks < 9, $"{what}: in and out quickly, only the time it had left ({looks} times)"); clock.Advance(15, isl);

            isl.Alert(new Alert { Key = "c", Kind = "call", Priority = 3, Sticky = true, MaxSeconds = 75, Title = "Sam", Subtitle = "Phone" }); clock.Advance(1, isl); In();
            Eq("call", (game ? isl.UnderAlert : isl.CurrentAlert)?.Kind, what + ": a call already ringing goes on"); Eq(0, isl.HeldAlerts.Count, what + ": not held");
        }
    }

    [Scenario("out of a game with a song on: the bar under the strip tucks away behind the island as it narrows, never sticking out past its sides, in both styles")]
    public static void BarUnderStripTucksAway()
    {
        foreach (var style in new[] { "notch", "pill" })
            foreach (var playing in new[] { true, false })
            {
                string what = $"{style}, {(playing ? "playing" : "paused")}";
                using var r = new EyesRig(new Config { Style = style, AnimateOverGames = true }); var isl = r.Isl;
                isl.Svc.Perf = new PerfService(new StripPerf()); isl.Svc.Perf.Apply(new StripPerf().Read());
                isl.Svc.Media = new FakeMedia(r.Clock) { Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song with quite a long name", Playing = playing, Duration = 200 } };
                isl.ActivityChanged(); isl.SetStrip(true, true, "Some Game"); r.Wait(3); True(isl.UnderBoxForTest.W > 200, what + ": the song under the strip");
                isl.SetStrip(false, false, ""); int with = 0; float widest = 0, step = 0, was = isl.UnderBoxForTest.W;
                for (int i = 0; i < 120; i++)
                {
                    r.Wait(1 / 60.0); var u = isl.UnderBoxForTest; var b = isl.Shape; if (u.W < 1) continue;
                    with++; if (i is 6 or 14 or 22) r.Shot($"tuck-{style}-{playing}-{i}");
                    if (style == "notch") widest = Math.Max(widest, u.W - (b.W - 2 * Math.Min(isl.Radius, b.H / 2)));
                    step = Math.Max(step, Math.Abs(u.W - was)); was = u.W;
                    // drawn out past the island's sides, under its lower edge?
                    var px = r.Off.Pixels(200); int y0 = (int)Math.Ceiling(b.Bottom * 2) - 1, stray = 0;
                    if (style == "notch") for (int y = y0; y < Math.Min(199, y0 + 3); y++) foreach (int x in new[] { (int)(b.X * 2) - 4, (int)(b.X * 2) + 1, (int)(b.Right * 2) - 1, (int)(b.Right * 2) + 4 }) if (px[(y * 1800 + x) * 4 + 3] > 60) stray++;
                    Eq(0, stray, $"{what}: nothing past the island's sides, frame {i} (the bar {u.W:0}, the island {b.W:0})");
                }
                True(with > 5, $"{what}: it tucks away over a few frames ({with})"); True(widest <= 0.5f, $"{what}: within the flat of the island's lower edge ({widest:0.0} over)"); True(step < 60, $"{what}: with no jump ({step:0})");
            }
    }

    [Scenario("the hello's eyes open, follow the word as it's written, wink once and stay open into the resting eyes, which don't blink the moment they take over")]
    public static void HelloEyes()
    {
        double Shut(float open, float smile) => Math.Max(1 - open, smile);
        int winks = 0; bool winking = false; float lastX = 0, furthest = 0;
        for (double el = 0.5; el < 3.4; el += 1 / 60.0)
        {
            var (look, p) = HelloPage.Eyes(el, false);
            True(Shut(p.OpenL, Math.Max(p.Smile, p.SmileL)) < 0.02, $"one eye is always open ({el:0.00} s)");
            bool w = Shut(p.OpenR, Math.Max(p.Smile, p.SmileR)) > 0.5; if (w && !winking) winks++; winking = w;
            if (el is > 0.65 and < 1.85) { True(look.X >= lastX, $"along the word, never back ({el:0.00} s)"); lastX = look.X; furthest = Math.Max(furthest, look.X); }
            if (el is > 2.16 and < 2.2) Near(0, look.X, 0.05, "then at you");
            if (el > 3) { Near(0, Shut(p.OpenR, p.SmileR), 0.01, "open to the end"); Near(0, look.Length(), 0.01, "looking at you"); }
        }
        Eq(1, winks, "one wink"); True(furthest > 3, "it follows the word");
        for (double el = 0; el < 3.4; el += 0.05) Eq(0f, HelloPage.Eyes(el, true).look.Length(), "motion reduced: no looking about");

        for (int run = 0; run < 12; run++)
        {
            var (isl, _, clock) = NewIsland(new Config { Style = "notch" }, hello: true);
            using var off = new Offscreen(900, 120); double restAt = double.NaN;
            for (int i = 0; i < 300; i++)
            {
                clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c));
                if (run == 0 && Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir && i % 12 == 0) off.SavePng(Path.Combine(dir, $"hello-{i:000}.png"));
                if (isl.Mode != Mode.Rest) continue;
                if (double.IsNaN(restAt)) restAt = clock.Now;
                if (clock.Now - restAt < 1.3) False(isl.P.Idle.Face.Blinking(clock.Now), "the resting eyes don't blink as they take over");
            }
            False(double.IsNaN(restAt), "at rest after it");
        }
    }

    [Scenario("a game with the screen to itself (exclusive fullscreen) is told from one that shares it: remembered, so it's known the moment it's tabbed back into; a new fullscreen game is watched a few seconds before the strip may show; set to borderless, it's believed")]
    public static void ExclusiveGames()
    {
        int windows = 5; var x = new Isola.Shell.ExclusiveScreen { State = () => windows }; double t = 100;
        var yes = Isola.Shell.ExclusiveScreen.Answer.Yes; var no = Isola.Shell.ExclusiveScreen.Answer.No; var unsure = Isola.Shell.ExclusiveScreen.Answer.Unsure;
        Isola.Shell.ExclusiveScreen.Answer Look(string who, bool full = true) => x.Look(who, full, t += 0.1);

        Eq(no, Look("chat.exe", false), "a window"); Eq(unsure, Look("siege.exe"), "fullscreen, not known yet"); windows = 2; Eq(unsure, Look("siege.exe"), "still loading");
        windows = 3; Eq(yes, Look("siege.exe"), "it has the screen"); t += 600; Eq(yes, Look("siege.exe"), "and keeps it");
        windows = 5; Eq(no, Look("chat.exe", false), "tabbed out"); t += 60;
        Eq(yes, Look("siege.exe", false), "back in, not even fullscreen yet: known at once"); windows = 2; Eq(yes, Look("siege.exe"), "nor its own again yet"); t += 0.5; windows = 3; Eq(yes, Look("siege.exe"), "it has it");
        windows = 2; Eq(yes, Look("siege.exe"), "a blink of a mode change"); t += 2.2; Eq(unsure, Look("siege.exe"), "set to borderless in its settings: watched again, however long it was on before"); for (int i = 0; i < 20; i++) Look("siege.exe"); Eq(no, Look("siege.exe"), "it shares the screen now");

        Eq(unsure, Look("other.exe"), "a new borderless game"); for (int i = 0; i < 15; i++) Eq(unsure, Look("other.exe"), "watched for a while"); for (int i = 0; i < 9; i++) Look("other.exe"); Eq(no, Look("other.exe"), "shares it");
        Look("third.exe"); for (int turn = 0; turn < 3; turn++) { Look("chat.exe", false); t += 5; for (int i = 0; i < 7; i++) Eq(unsure, Look("third.exe"), "tabbed in and out of while it's watched"); }
        Look("chat.exe", false); for (int i = 0; i < 4; i++) Look("third.exe"); Eq(no, Look("third.exe"), "its turns in front add up: it doesn't start over with each");
        Look("chat.exe", false); Eq(no, Look("other.exe"), "known when it's tabbed back into: no wait"); windows = 3; Eq(yes, Look("other.exe"), "set to exclusive: noticed right away");
        Eq(no, Look(null), "Isola's own window, or an OpenGL game");
        True(x.Room(no, false), "room for the strip"); False(x.Room(unsure, false), "not until it's known"); True(x.Room(unsure, true), "but one that's up stays as the game goes borderless"); False(x.Room(yes, true), "and goes when the game takes the screen");
    }

    [Scenario("a game with the screen to itself: nothing of the island comes over it, whatever arrives or is asked for, a call and an alarm included (heard for a moment, and up after it); what was up steps aside; then all is as it was")]
    public static void NothingOverAnExclusiveGame()
    {
        foreach (var hide in new[] { true, false })   // also with "stay over fullscreen apps"
        foreach (var n in NoticeKinds)
        {
            string what = $"{n.kind}{(n.sticky ? " that waits for an answer" : "")}, {(hide ? "stepping aside" : "staying")}";
            var (isl, host, clock) = NewIsland(new Config { HideInFullscreen = hide, AlertsOverFullscreen = true, AutoHideMinutes = 0 });
            isl.Svc.Perf = new PerfService(new StripPerf()); isl.Svc.Perf.Apply(new StripPerf().Read());
            var ringing = new List<string>(); int chimes = 0; isl.SoundOn = a => { chimes++; ringing.Add(a.Key); }; isl.SoundOff = a => ringing.Remove(a.Key);
            Alert A(string key) => new() { Key = key, Kind = n.kind, Priority = n.prio, Sticky = n.sticky, Seconds = n.secs, MaxSeconds = n.max, Title = "Sam", Subtitle = "Chat" };
            void Nothing(string when) { for (int i = 0; i < 6; i++) { clock.Advance(0.1, isl); Eq(Mode.Off, isl.Mode, $"{what}, {when}: nothing over the game"); } }

            isl.Alert(A("up")); clock.Advance(0.5, isl); isl.SetStrip(true, true, "Some Game"); isl.SetExclusive(true); isl.SetFullscreen(true, "a game"); Nothing("one up as it starts");
            False(isl.StripOn, what + ": no strip"); isl.SetStrip(true, true, "Some Game"); False(isl.StripOn, what + ": nor asked for again"); Nothing("the strip asked for");
            chimes = 0; isl.Alert(A("in")); Nothing("one that comes"); if (n.prio >= 2) True(chimes > 0, what + ": heard");
            clock.Advance(9, isl); Eq(0, ringing.Count, what + ": but not on and on, with no way to stop it");
            isl.Hud(HudKind.Volume, 0.5f); isl.OpenSearch(); isl.Toggle(); isl.Reveal("asked"); isl.ActivityChanged(); isl.SetFullscreen(false, "a blink"); Nothing("the volume, the launcher, the island's key");
            isl.SetWindowsFocus(true); isl.Alert(new Alert { Key = "held", Kind = "notification", Title = "Alex", Subtitle = "Chat", Seconds = 5 }); isl.SetWindowsFocus(false); clock.Advance(1.4, isl); Nothing("held ones let go"); Nothing("and a moment later");

            isl.SetExclusive(false); clock.Advance(0.5, isl);
            if (n.prio >= 2 || n.sticky) Eq(Mode.Alert, isl.Mode, what + ": up after it"); else True(isl.Mode is Mode.Alert or Mode.Rest, what + ": back");
            clock.Advance(3000, isl); Eq(Mode.Rest, isl.Mode, what + ": as it was"); Eq(0, isl.QueuedAlerts.Count, what + ": none left behind");
        }
    }

    [Scenario("Isola's windows stay hidden for as long as a game has the screen to itself, whatever the island asks meanwhile, and come back as it wants them then")]
    public static void HostKeepsOff()
    {
        var h = new Isola.Shell.Host.OffScreen();
        h.Want(true); True(h.Visible, "shown"); h.Keep(true); False(h.Visible, "off the game at once"); h.Want(true); False(h.Visible, "asked to show: not over it");
        h.Keep(false); True(h.Visible, "back"); h.Keep(true); h.Want(false); h.Keep(false); False(h.Visible, "wanted hidden meanwhile: hidden"); h.Want(true); True(h.Visible, "and shown as usual");
    }

    [Scenario("out of a game that had the screen to itself: the island isn't there from the first moment (it finished sliding away over the game, or its strip was just there); it slides in, the strip too")]
    public static void SlidesInAfterAnExclusiveGame()
    {
        foreach (bool strip in new[] { false, true })
        {
            var (isl, host, clock) = NewIsland(new Config { HideInFullscreen = true, AutoHideMinutes = 0 });
            isl.Svc.Perf = new PerfService(new StripPerf()); isl.Svc.Perf.Apply(new StripPerf().Read());
            isl.SetStrip(strip, strip, strip ? "Some Game" : ""); clock.Advance(1.5, isl); float full = isl.Shape.Bottom; True(full > 20, "up");
            isl.SetExclusive(true); isl.SetFullscreen(true, "a game");   // (no frames from here: its windows are hidden)
            Near(isl.Presence, 0, 0.001, "gone at once, not frozen on its way"); True(isl.Shape.Bottom < 5, "off the screen"); False(host.Shown, "and not asked to show");
            isl.SetExclusive(false);
            if (strip) isl.SetStrip(true, true, "Some Game"); else isl.SetFullscreen(false, "left");
            True(host.Shown, "back"); True(isl.Shape.Bottom < 5, "from above the edge");
            float last = isl.Shape.Bottom; int moving = 0;
            for (int f = 0; f < 60; f++) { clock.Advance(1 / 60.0, isl); if (isl.Shape.Bottom > last + 0.2) moving++; last = isl.Shape.Bottom; }
            True(moving > 5, $"slides in over several frames ({moving})"); True(last > 20, "and is there");
        }
        // as you Alt+Tab, the game's last picture is still up: not yet
        bool L(nint front, bool showing, double since) => Isola.Shell.ExclusiveScreen.Leaving(true, front, 5, showing, since);
        True(L(9, true, 0.2), "another window in front, the game not out of the way yet"); False(L(9, false, 0.3), "minimized: now"); False(L(9, true, 1.1), "one that never minimizes: after a second");
        True(L(0, true, 4), "the screen changing mode, nothing in front"); False(L(5, true, 0), "the game itself"); False(Isola.Shell.ExclusiveScreen.Leaving(false, 9, 5, true, 0.1), "it shared the screen");
    }

    [Scenario("a borderless game still showing on the island's screen while you work on another: it's been left, so the island is back (Windows' popups came up instead of it); not while Alt+Tab is up, for the game's own windows, or for a video")]
    public static void GameLeftOnItsScreen()
    {
        Isola.Shell.WinInfo W(nint h, uint pid, RECT r) => FakeWindows.Win(h, r, caption: false) with { Pid = pid };
        var src = new FakeWindows();
        src.Stack.AddRange(new[] { W(20, 200, Tv), W(10, 100, Lap), W(11, 100, Lap) });
        var f = new Isola.Shell.FullscreenDetector(src); f.Ours.Add(77);
        f.Front(10, "R6Game"); False(f.Left(10, true), "in the game");
        f.Front(30, "ForegroundStaging"); f.Front(31, "XamlExplorerHostIslandWindow"); f.Front(0, ""); f.Front(77, "Isola"); False(f.Left(10, true), "Alt+Tab up, nothing in front, or Isola's own window: not left yet");
        f.Front(11, "GameDialog"); False(f.Left(10, true), "a window of the game's own");
        f.Front(20, "Chrome_WidgetWin_1"); True(f.Left(10, true), "Chrome on the other screen"); False(f.Left(10, false), "a video is still being watched"); False(f.Left(0, true), "nothing fullscreen");
        f.Front(77, "Isola"); True(f.Left(10, true), "a click on the island changes nothing");
        f.Front(10, "R6Game"); False(f.Left(10, true), "back in it");
    }

    [Scenario("leaving a borderless game for another screen: the strip becomes the island where it is, and notifications show on it")]
    public static void StripBecomesIslandOnLeaving()
    {
        var (isl, host, clock) = NewIsland(new Config { HideInFullscreen = true, AutoHideMinutes = 0 });
        isl.Svc.Perf = new PerfService(new StripPerf()); isl.Svc.Perf.Apply(new StripPerf().Read());
        isl.SetStrip(true, true, "Some Game"); isl.RequestFullscreen(true, "a game"); clock.Advance(1.5, isl); True(isl.Fullscreen, "in the game");
        isl.RequestFullscreen(false, "the game was left"); isl.SetStrip(false, false, "");
        for (int f = 0; f < 60; f++) { clock.Advance(1 / 60.0, isl); Eq(Mode.Rest, isl.Mode, "there all along"); True(isl.Shape.Bottom > 15, "never slides away"); }
        True(isl.CanShowAlerts, "Windows' popups aren't needed"); isl.Alert(new Alert { Key = "n", Kind = "notification", Title = "Sam", Subtitle = "Chat", Seconds = 5 });
        clock.Advance(0.3, isl); Eq(Mode.Alert, isl.Mode, "a notification shows");
    }

    [Scenario("a shortcut's key that registers twice for one press (a bouncing switch) acts once; pressed again, however soon a person can, it acts again, and each shortcut has its own")]
    public static void KeyRegistersTwice()
    {
        var p = new Isola.App.KeyPresses();
        True(p.Real(4, 1000), "pressed"); foreach (int bounce in new[] { 18, 36, 108 }) False(p.Real(4, 1000 + bounce), $"again {bounce} ms later: the same press");
        True(p.Real(3, 1040), "another shortcut"); True(p.Real(4, 1500), "pressed again"); True(p.Real(4, 1750), "and quickly again");
        True(p.Real(4, int.MaxValue - 5), "much later"); False(p.Real(4, unchecked(int.MaxValue + 30)), "as Windows' clock wraps around"); True(p.Real(4, unchecked(int.MaxValue + 400)), "and after it");
    }

    [Scenario("the island opened over a game takes its own clicks, where they went through it to the game; the strip and what's under it still leave every click to the game")]
    public static void OpenedOverAGameTakesClicks()
    {
        var (isl, host, clock) = NewIsland(new Config { AutoHideMinutes = 0 });
        using var off = new Offscreen(900, 400);
        void Step(double t) { for (double d = 0; d < t; d += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
        // both have to agree: the window lets clicks through or not, and the part of it that takes them
        void Takes(bool on, string why) { Eq(!on, isl.ClicksPassThrough, why); Eq(on, host.Hit.W > 0, why + ": the part that takes clicks"); }
        isl.Svc.Perf = new PerfService(new StripPerf()); isl.Svc.Perf.Apply(new StripPerf().Read());
        Step(0.5); Takes(true, "no game"); isl.SetStrip(true, true, "Some Game"); Step(1); Takes(false, "the strip: the game's clicks");
        isl.Alert(new Alert { Key = "n", Kind = "notification", Title = "Sam", Subtitle = "Chat", Seconds = 5 }); Step(1); Takes(false, "a notice under it too");
        isl.SecondLaunch(); Step(0.6); Eq(Mode.Expanded, isl.Mode, "opened"); Takes(true, "it's there to be clicked"); True(host.Hit.Bottom > 100, "all of it");
        Step(20); Eq(Mode.Rest, isl.Mode, "closed again"); Takes(false, "the game's again");
    }

    [Scenario("with Sea glass, the strip comes in solid over a fullscreen game: the blur was asked for again over the game while it slid in")]
    public static void StripComesInSolidOverAGame()
    {
        var was = Isola.Render.SeaGlass.Effects; Isola.Render.SeaGlass.Effects = () => true;
        try
        {
            var (isl, _, clock) = NewIsland(new Config { AutoHideMinutes = 0, Theme = "glass" });
            using var off = new Offscreen(900, 200); float most = 0;
            void Step(double t) { for (double d = 0; d < t; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); most = Math.Max(most, isl.Glass?.A ?? 0); } }
            isl.Svc.Perf = new PerfService(new StripPerf()); isl.Svc.Perf.Apply(new StripPerf().Read());
            Step(2); True(most > 0.9f, "glass on the desktop");
            isl.SetFullscreen(true, "test"); Step(2); Eq(Mode.Off, isl.Mode, "a fullscreen game: out of sight");
            most = 0; isl.GameInFront = true; isl.SetStrip(true, true, "Some Game"); Step(2);
            Eq(Mode.Rest, isl.Mode, "the strip is up"); True(most < 0.01f, $"solid from its first frame ({most:0.00})");
        }
        finally { Isola.Render.SeaGlass.Effects = was; }
    }

    [Scenario("clicking a notification opens it, or only puts it away when Settings says so: as the island's notice, in the open island and for a summary; a notice that's there to open something still does")]
    public static void ClickingANotification()
    {
        foreach (var way in new[] { "open", "dismiss" })
        {
            var cfg = new Config { AutoHideMinutes = 0, NotificationClick = way }; cfg.Normalize();
            var (isl, _, clock) = NewIsland(cfg);
            using var off = new Offscreen(900, 500); int opened = 0, expected = way == "open" ? 1 : 0;
            void Step(double t) { for (double d = 0; d < t; d += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
            void Click(float x, float y) { isl.MouseDown(x, y); isl.MouseUp(x, y); Step(0.6); }
            Alert Note(string id) { var a = Alerts.Notification(id, "Chat", "Sam", "Lunch at one?", null, 8); a.Opens = () => opened++; return a; }
            isl.Alert(Note("1")); Step(0.8); Eq(Mode.Alert, isl.Mode, "shown"); Click(450, 30);
            Eq(expected, opened, way + ": the notice"); Eq(null, isl.CurrentAlert, way + ": gone at once either way"); True(isl.Mode is Mode.Rest or Mode.Peek, way + ": and the island stays (not tucked away)");
            opened = 0; var sum = Note("2"); sum.Kind = "summary"; isl.Alert(sum); Step(0.8); Click(450, 30); Eq(expected, opened, way + ": a summary of them");
            opened = 0; var shot = Note("3"); shot.Kind = "capture"; isl.Alert(shot); Step(0.8); Click(450, 30); Eq(1, opened, way + ": a saved screenshot still opens");
            opened = 0; isl.Expand(); Step(1); isl.Alert(Note("4")); Step(1); True(isl.InlineAlert != null, "in the open island");
            isl.Ux.Find("inline:alert").Click(); Step(0.6); Eq(expected, opened, way + ": there too"); Eq(null, isl.InlineAlert, way + ": gone"); Eq(Mode.Expanded, isl.Mode, "with the island still open");
        }
        var odd = new Config { NotificationClick = "bogus" }; odd.Normalize(); Eq("open", odd.NotificationClick, "a value it doesn't know: as Windows does"); Eq("open", new Config().NotificationClick, "and that's the default");
    }

    /// <summary>An island drawing itself, and what its notices' clicks did ("open", "b0", "b1").</summary>
    sealed class NoticeBench : IDisposable
    {
        public readonly Island.Island Isl; readonly FakeClock clock; readonly Offscreen off = new(900, 640); public string Did = "";
        readonly TouchInput finger;
        public NoticeBench() { var cfg = new Config { AutoHideMinutes = 0 }; cfg.Normalize(); (Isl, _, clock) = NewIsland(cfg); finger = new TouchInput(Isl); }
        public void Step(double t) { for (double d = 0; d < t; d += 1 / 30.0) { clock.Advance(1 / 30.0, Isl); off.Draw(c => Isl.Render(c)); } }
        public Alert Note(string id, int buttons = 2, bool row = true)
        {
            var a = Alerts.Notification(id, "Chat", "Sam", "Lunch at one?", null, 30); a.Opens = () => Did += "open"; a.ButtonRow = row && buttons > 0;
            for (int i = 0; i < buttons; i++) { string d = id + "b" + i; a.Actions.Add(new AlertAction { Label = "Yes", Glyph = Glyph.Bell, Run = () => Did += d }); }
            return a;
        }
        public void Mouse(float x, float y) { Isl.Ux.TouchMode = false; Isl.MouseMove(x, y); Isl.MouseDown(x, y); Isl.MouseUp(x, y); }
        public void Tap(float x, float y) { finger.Down(x, y, clock.Now); finger.Up(x, y, clock.Now); }
        public Box At(string id) => Isl.Ux.Find(id).Box;
        public string Take() { var d = Did; Did = ""; return d; }
        public void Dispose() => off.Dispose();
    }

    [Scenario("a press between or just beside a notice's buttons never goes through to the notice, by mouse or finger: a finger's goes to the button it just missed")]
    public static void ButtonsKeepTheirPresses()
    {
        foreach (bool open in new[] { false, true })
            foreach (bool row in new[] { true, false })
            {
                using var b = new NoticeBench(); string at = (open ? "in the open island" : "as a notice") + (row ? ", in a row" : ", at the side"), ids = (open ? "inline:" : "alert:") + (row ? "row" : "act");
                void Show(string id) { if (open && b.Isl.Mode != Mode.Expanded) { b.Isl.Expand(); b.Step(1); } b.Isl.Alert(b.Note(id, 2, row)); b.Step(1); True(b.Isl.Ux.Find(ids + "1") != null, at + ": its buttons are there"); }
                bool Up() => (open ? b.Isl.InlineAlert : b.Isl.CurrentAlert) != null;
                Show("1"); var one = b.At(ids + "0"); var two = b.At(ids + "1"); float gap = (one.Right + two.X) / 2; True(two.X - one.Right >= 6, at + ": a gap between them");
                b.Mouse(gap, one.CY); b.Step(0.5); Eq("", b.Take(), at + ": the mouse between them"); True(Up(), at + ": and it stays up");
                b.Mouse(one.CX, one.Bottom + 3); b.Step(0.5); Eq("", b.Take(), at + ": just under one"); True(Up(), at + ": still up");
                // pressed on a button, let go beside it: neither
                b.Isl.MouseDown(one.CX, one.CY); b.Isl.MouseMove(gap, one.CY); b.Isl.MouseUp(gap, one.CY); b.Step(0.5); Eq("", b.Take(), at + ": let go off it"); True(Up(), at + ": still up");
                b.Tap(one.Right + 2, one.CY); b.Step(0.6); Eq("1b0", b.Take(), at + ": a finger just past the first presses it"); True(!Up(), at + ": done");
                Show("2"); two = b.At(ids + "1"); b.Tap(two.CX, two.Bottom + 5); b.Step(0.6); Eq("2b1", b.Take(), at + ": a finger just under the second");
                Show("3"); var text = open ? b.At("inline:alert") : b.At(ids + "0"); float tx = open ? text.X + 24 : 300, ty = open ? text.Y + 14 : row ? text.Y - 40 : text.CY;
                b.Mouse(tx, ty); b.Step(0.6); Eq("open", b.Take(), at + ": the notice itself still opens");
            }
    }

    [Scenario("a click is only for the notice it began on: not the one that came up under it, nor the second half of a double click")]
    public static void ClicksStayWithTheirNotice()
    {
        using var b = new NoticeBench();
        b.Isl.Alert(b.Note("1")); b.Step(1); var btn = b.At("alert:row0");
        b.Isl.MouseMove(btn.CX, btn.CY); b.Isl.MouseDown(btn.CX, btn.CY); b.Isl.EndTransient("timeout"); b.Isl.Alert(b.Note("2")); b.Step(1); Eq("notif:2", b.Isl.CurrentAlert?.Key, "another came up under the press");
        b.Isl.MouseUp(btn.CX, btn.CY); b.Step(0.5); Eq("", b.Take(), "letting go doesn't press the new one's button"); True(b.Isl.CurrentAlert != null, "nor closes it");
        b.Mouse(btn.CX, btn.CY); Eq("2b0", b.Take(), "a click of its own does"); b.Step(1);
        // the same with a press on the notice itself, and with one on the resting island as a notice comes up under it
        b.Isl.Alert(b.Note("5")); b.Step(1); b.Isl.MouseDown(450, 30); b.Isl.EndTransient("timeout"); b.Isl.Alert(b.Note("6")); b.Step(1); b.Isl.MouseUp(450, 30); b.Step(0.5);
        Eq("", b.Take(), "a press on one never opens the next"); Eq("notif:6", b.Isl.CurrentAlert?.Key, "which stays"); b.Isl.EndTransient("timeout"); b.Step(1);
        b.Isl.MouseDown(450, 10); b.Isl.Alert(b.Note("7")); b.Step(1); b.Isl.MouseUp(450, 10); b.Step(0.5); Eq("", b.Take(), "nor does a press from before it came"); Eq("notif:7", b.Isl.CurrentAlert?.Key, "it stays too");
        btn = b.At("alert:row0"); b.Mouse(btn.CX, btn.CY); Eq("7b0", b.Take(), "and answers its own click");
        b.Isl.Alert(b.Note("3")); b.Step(0.15); Eq("notif:3", b.Isl.CurrentAlert?.Key, "the next is up at once");
        b.Mouse(450, 30); b.Step(0.6); Eq("", b.Take(), "a double click's second half isn't for it"); Eq("notif:3", b.Isl.CurrentAlert?.Key, "it stays");
        b.Mouse(450, 30); b.Step(0.6); Eq("open", b.Take(), "a click a moment later is");
        // the same notice brought up to date under the press is still that notice
        b.Isl.Alert(b.Note("4")); b.Step(1); btn = b.At("alert:row0"); b.Isl.MouseDown(btn.CX, btn.CY); b.Isl.Alert(b.Note("4")); b.Step(0.2); b.Isl.MouseUp(btn.CX, btn.CY); Eq("4b0", b.Take(), "updated in place, its button still answers");
    }

    [Scenario("a notification in Recent opens what it's about, as in Windows' list; its buttons' gaps don't")]
    public static void RecentOpens()
    {
        using var b = new NoticeBench(); b.Isl.Alert(b.Note("1")); b.Step(0.5); b.Isl.EndTransient("timeout"); b.Step(0.6);
        b.Isl.Expand(b.Isl.P.Dashboard.TabIndex("recent")); b.Step(1.2);
        var row = b.At("recent:row:0"); var one = b.At("recent:btn:00"); var two = b.At("recent:btn:01");
        b.Mouse(row.X + 80, row.Y + 14); Eq("open", b.Take(), "a click on it");
        b.Mouse((one.Right + two.X) / 2, one.CY); Eq("", b.Take(), "between its buttons"); b.Tap(one.CX, one.Bottom + 4); Eq("1b0", b.Take(), "a finger just under one");
    }

    [Scenario("a clicked notification leaves Windows' list, as clicking Windows' own popup does; one its app goes on changing, or a reply it didn't take, stays")]
    public static void ClickedLeavesWindows()
    {
        var launch = ToastActions.Launch; var opener = Services.Shell.Opener; string app = "isola.test." + Guid.NewGuid().ToString("N");
        try
        {
            string link = null; int gone = 0; bool opened = false; Services.Shell.Opener = (f, _, _, _, _) => { link = f; return true; }; ToastActions.Launch = _ => opened = true;
            var t = ToastActions.Parse("<toast launch='ms-phone:phonenotifications?notificationId=a|7&amp;packagename=app.example&amp;toastId=x' activationType='protocol'><visual/><actions><action content='Later' activationType='protocol' arguments='isola-test:later'/><action content='Next' activationType='protocol' arguments='isola-test:next' afterActivationBehavior='pendingUpdate'/></actions></toast>");
            Eq(ToastRoute.Protocol, ToastActions.Run(t, null, app, () => gone++, null), "a phone app's, through Phone Link"); Until(() => link != null, "opened");
            Eq("ms-phone:phonenotifications?notificationId=a|7&packagename=app.example&toastId=x", link, "with Phone Link's own link, whole"); Eq(1, gone, "and off Windows' list");
            ToastActions.Run(t, t.Buttons[0], app, () => gone++, null); Eq(2, gone, "a button too"); ToastActions.Run(t, t.Buttons[1], app, () => gone++, null); Eq(2, gone, "not one the app answers by changing it");
            ToastActions.ActivatorForTest(app, Guid.NewGuid()); var r = new ToastInfo { Launch = "x" };   // a handler registered nowhere: it can't start
            ToastActions.Run(r, null, app, () => gone++, null); Until(() => opened, "its app opened instead"); Eq(3, gone, "a click its handler didn't take: the app opened, so it's done with");
            opened = false; ToastActions.Run(r, new ToastButton { Label = "Send", Arguments = "s" }, app, () => gone++, null, refused: () => { }); Until(() => opened, "again"); Eq(3, gone, "a reply it didn't take stays, to be answered again");
        }
        finally { ToastActions.Launch = launch; Services.Shell.Opener = opener; }
    }
}
