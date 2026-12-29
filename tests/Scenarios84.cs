using System.Reflection;
using Vortice.DirectWrite;
using Isola.App;
using Isola.Shell;
using Isola.Island;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Box = Isola.Render.Box;

namespace Isola.Tests;

/// <summary>Taking things off a list: no notice of its own, the island closing up after the rows; and answers with a sound that comes at once.</summary>
public static partial class Scenarios
{
    static DownloadJob DoneJob(string dir, int i, string kind = "video")
    {
        string f = Path.Combine(dir, $"Clip {i + 1}.mp4"); File.WriteAllText(f, "v");
        return new DownloadJob { Kind = kind, State = "done", Stage = "Done", Title = $"Clip {i + 1}", Source = kind == "video" ? "https://example.com/" + i : f, Format = kind == "video" ? "" : "gif", Output = f, OutputBytes = 9000000, Finished = DateTime.Now.AddMinutes(-i - 1) };
    }

    [Scenario("taking a finished or failed download off the list is quiet (its Downloaded notice came again, with its sound, each time); the last of a group going away still brings the group's")]
    public static void RemovedQuietly()
    {
        var (isl, _, clock) = NewIsland(); var (dl, started, home, _) = JobsWorld(clock); int one = 0, group = 0; dl.Finished += _ => one++; dl.BatchFinished += _ => group++;
        try
        {
            for (int i = 0; i < 3; i++) dl.Jobs.Add(DoneJob(home, i)); dl.Jobs[2].State = "failed"; dl.Jobs.Add(DoneJob(home, 3, "convert"));
            foreach (var j in dl.Jobs.ToList()) { dl.Remove(j); Ui.Drain(); }
            Eq(0, dl.Jobs.Count, "all off the list"); Eq(0, one, "without a word");
            var many = dl.Download(new[] { "https://example.com/a", "https://example.com/b" }, false); Until(() => started.Count == 2, "both going");
            Wrote(dl, many[0], started[0], "A.mp4"); Until(() => !many[0].Active, "one is through"); Eq(0, group, "the other still goes");
            dl.Remove(many[1]); Until(() => group == 1, "the one it waited for is gone: the group's notice"); dl.Remove(many[0]); Ui.Drain(); Eq((0, 1), (one, group), "and nothing for the one taken off after");
        }
        finally { try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("a row taken off a list the island fits crumbles whole before the island closes up: the ones under it wait, then follow; none is ever cut off below, and what's under the list never jumps")]
    public static void IslandFollowsTheRows()
    {
        var (isl, host, clock) = NewIsland(); isl.Cfg.Glow = false; isl.Cfg.StatusRow = false; var (dl, _, home, _) = JobsWorld(clock); isl.Svc.Downloads = dl;
        using var off = new Offscreen(1000, 700, 1); var ux = isl.Ux;
        void Step(double t) { for (double d = 0; d < t - 0.001; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        float Lit(Box b) { var px = off.Pixels(700); double sum = 0; int n = 0; for (int y = (int)b.Y; y < b.Bottom; y++) for (int x = (int)b.X; x < b.Right; x++) { int i = (y * 1000 + x) * 4; sum += px[i] + px[i + 1] + px[i + 2]; n++; } return (float)(sum / 3 / Math.Max(1, n)); }
        try
        {
            void Fill(string kind, int n) { isl.CloseToRest("x"); Step(1); dl.Jobs.Clear(); for (int i = 0; i < n; i++) dl.Jobs.Add(DoneJob(home, i, kind)); isl.Expand(isl.P.Dashboard.TabIndex(kind == "video" ? "downloads" : "convert")); Step(1.5); isl.MouseMove(500, 14); Step(0.2); }
            foreach (string kind in new[] { "video", "convert" })
                foreach (int which in new[] { 0, 2 })
                {
                    string what = $"{kind} {which}"; Fill(kind, 3); var jobs = dl.Listed(kind == "convert"); var ids = jobs.Select(j => "job:" + j.Id).ToList();
                    var gone = ux.Find(ids[which]).Box; var left = ids.Where((_, i) => i != which).ToList(); float tall = isl.CurrentHeight, whole = Lit(gone); var was = left.ToDictionary(id => id, id => ux.Find(id).Box.Y); float strip = Lit(new Box(gone.X + 60, gone.Bottom - 5, 200, 3));
                    ux.Dust.Blow(ids[which]); dl.Remove(jobs[which]);
                    for (int f = 0; f < 60; f++)
                    {
                        Step(1 / 60.0);
                        if (f == 3) foreach (var id in left) Near(was[id], ux.Find(id).Box.Y, 0.01f, what + ": the others wait");
                        if (f == 9) { Near(tall, isl.CurrentHeight, 0.5f, what + ": and so does the island"); if (which == 2) True(Lit(gone) > whole * 0.45f, $"{what}: it's seen coming apart ({Lit(gone):0.0} of {whole:0.0})"); }
                        foreach (var id in left) { var b = ux.Find(id).Box; True(b.Bottom <= isl.CurrentHeight + 1, $"{what} frame {f}: a row reaches {b.Bottom:0}, past the island's {isl.CurrentHeight:0}"); True(Lit(new Box(b.X + 60, b.Bottom - 5, 200, 3)) > strip * 0.8f, $"{what} frame {f}: a row is cut off at {b.Bottom:0}"); }
                    }
                    True(isl.CurrentHeight < tall - 40, $"{what}: closed up, {tall:0} to {isl.CurrentHeight:0}"); Near(was[left[0]], which == 0 ? ux.Find(left[0]).Box.Y + 50 : ux.Find(left[0]).Box.Y, 0.6f, what + ": in place");
                }
            // several: the last to come apart is whole until it's its turn
            Fill("video", 4); var last = ux.Find("job:" + dl.Listed(false)[3].Id).Box; float lit = Lit(last), full = isl.CurrentHeight; ux.Dust.Blow(k => k.StartsWith("job:")); dl.ClearHistory(); Step(0.25); Near(full, isl.CurrentHeight, 0.5f, "cleared: the island waits for the last of them"); True(Lit(last) > lit * 0.4f, $"cleared: the bottom row isn't cut off ({Lit(last):0.0} of {lit:0.0})"); Step(1.5); False(ux.Dust.Alive, "done");
            // files to convert: the choices under them
            var files = Enumerable.Range(0, 3).Select(i => DoneJob(home, i).Output).ToArray(); isl.ShowConvert(files); Step(1.5); float y0 = ux.Find("conv:to:zip").Box.Y; var x = ux.Find("conv:f:" + files[2]).Box; isl.MouseMove(x.Right - 18, x.CY); Step(0.5); ux.Find("conv:f:" + files[2] + ":x").Click();
            float at = y0, most = 0; for (int f = 0; f < 60; f++) { Step(1 / 60.0); float y = ux.Find("conv:to:zip").Box.Y; most = Math.Max(most, Math.Abs(y - at)); at = y; }
            True(most < 8, $"the choices glide, {most:0.0} px a frame at most"); Near(y0 - 40, at, 0.6f, "to under the last file");
            // scrolled to its end, a list closing up waits too
            Fill("video", 6); isl.Wheel(500, 300, -1200, false); Step(1); var end = dl.Listed(false); float fifth = ux.Find("job:" + end[4].Id).Box.Y; ux.Dust.Blow("job:" + end[5].Id); dl.Remove(end[5]); Step(0.07); Near(fifth, ux.Find("job:" + end[4].Id).Box.Y, 0.01f, "scrolled to the end: the row above waits as well"); Step(1); Near(fifth + 50, ux.Find("job:" + end[4].Id).Box.Y, 0.6f, "then takes its place");
        }
        finally { try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("\"Nothing to add\" sounds the moment it's asked for on headphones that were asleep: using the shelf, with the pointer or the keys, wakes them; an open island nobody touches doesn't, nor another tab, nor with the sounds off")]
    public static void AnswersSoundAtOnce()
    {
        var bt = Sounds.OutputIsBluetooth; var awake = Sounds.OutputAwake; var open = Sounds.KeepOutputOpen; string dir = Path.Combine(Path.GetTempPath(), "isola-near-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
            Sounds.OutputIsBluetooth = () => true; Sounds.OutputAwake = () => false; double held = 0; Sounds.KeepOutputOpen = _ => held++;
            var (isl, host, clock) = NewIsland(); isl.Svc.Shelf = new ShelfStore(Path.Combine(dir, "shelf.json")); isl.Svc.Media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Player", SessionId = "p", Title = "A song", Playing = false } };
            var snd = new AlertSounds(() => isl.Cfg, () => false, () => false, null) { Play = (_, _, _) => { } }; isl.SoundNear = snd.Near;
            using var off = new Offscreen(1000, 700, 1); void Step(double t) { double f = t > 2 ? 0.1 : 1 / 60.0; for (double d = 0; d < t - 0.001; d += f) { clock.Advance(f, isl); off.Draw(c => isl.Render(c)); } }
            void Open(string tab) { isl.CloseToRest("x"); isl.MouseLeave(); Step(8); Sounds.Doze(); held = 0; isl.Expand(isl.P.Dashboard.TabIndex(tab)); Step(0.5); }
            double Lead() => Sounds.LeadFor(Sounds.Notice);
            Open("shelf"); Eq(0.0, held, "just open: left alone"); Near(Sounds.LeadInBluetooth, Lead(), 0.001, "asleep");
            var paste = isl.Ux.Find("shelf:paste").Box; isl.MouseMove(paste.CX, paste.CY - 60); Step(0.45); Near(0, Lead(), 0.001, "the pointer came: awake by the time it presses");
            isl.MouseMove(paste.CX, paste.CY); Step(30); Near(0, Lead(), 0.001, "and half a minute later, still on the button"); Step(50); Near(Sounds.LeadInBluetooth, Lead(), 0.001, "but not for good"); True(held < 40, $"{held} times");
            isl.MouseDown(paste.CX, paste.CY); isl.MouseUp(paste.CX, paste.CY); Step(0.45); Near(0, Lead(), 0.001, "a click wakes it as well"); isl.CloseToRest("x"); isl.MouseLeave(); Step(8); Near(Sounds.LeadInBluetooth, Lead(), 0.001, "closed: it goes back to sleep");
            Open("shelf"); isl.OpenWithKeys(); Step(0.45); Near(0, Lead(), 0.001, "opened with its shortcut"); Step(80); Near(Sounds.LeadInBluetooth, Lead(), 0.001, "asleep"); isl.KeyDown(0x28, false, false); Step(0.45); Near(0, Lead(), 0.001, "a key"); isl.KeyDown(0x1B, false, false); isl.KeyDown(0x1B, false, false);
            Open("media"); isl.MouseMove(500, 60); Step(0.5); Eq(0.0, held, "Now Playing answers nothing out loud: headphones are left to whatever has them");
            isl.Cfg.NoticeSound = false; Open("shelf"); isl.MouseMove(500, 90); Step(0.5); Eq(0.0, held, "notices silent: nothing to wake for");
            // Settings: a sound's preview, chosen with the keys or found by searching
            using var rig = new SettingsRig(new Hub(), new Config()); rig.W.GoTo("Sounds"); rig.Frames(20); Sounds.Doze(); held = 0; rig.W.KeyForTest(0x09); True(held > 0, "a key on the Sounds page");
        }
        finally { Sounds.OutputIsBluetooth = bt; Sounds.OutputAwake = awake; Sounds.KeepOutputOpen = open; Sounds.Doze(); try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("a note added comes in as a whole, its words never moving sideways (they wobbled right as it landed), and the notes under it make room smoothly; a time that's missing shakes the box so it's seen")]
    public static void NoteArrivesInPlace()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-note-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir); string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
        try
        {
            var (isl, _, clock) = NewIsland(); isl.Cfg.Glow = false; var notes = isl.Svc.Notes = new NotesStore(Path.Combine(dir, "notes.json")); notes.Add("Bring the charger"); notes.Add("Seat 22A");
            const int S = 2; using var off = new Offscreen(1000, 600, S); var ux = isl.Ux; void Step() { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } void Wait(double s) { for (double d = 0; d < s; d += 1 / 60.0) Step(); }
            isl.Expand(isl.P.Dashboard.TabIndex("notes")); Wait(1.5); isl.MouseMove(500, 14); Wait(0.3);
            // the first and last ink of a row's words, in pixels, and how bright it is (past where the note under it, still close at first, has any)
            (int l, int r, int max) Ink(Box row)
            {
                var px = off.Pixels(600 * S); int l = -1, r = -1, max = 0, x0 = (int)((row.X + 110) * S), x1 = (int)((row.X + 280) * S), y0 = (int)((row.Y + 6) * S), y1 = (int)((row.Bottom - 6) * S);
                int At(int x, int y) => px[(y * 1000 * S + x) * 4 + 1];
                for (int x = x0; x < x1; x++) for (int y = y0; y < y1; y++) max = Math.Max(max, At(x, y));
                for (int x = x0; x < x1; x++) for (int y = y0; y < y1; y++) if (At(x, y) > max / 2) { if (l < 0) l = x; r = x; }
                return (l, r, max);
            }
            string Id(int i) => "note:" + notes.Items[i].Created.Ticks;
            string under = Id(0), last = Id(1); float was = ux.Find(under).Box.Y, lastWas = ux.Find(last).Box.Y;
            void Enter(string text) { ux.Find("notes:field").Click(); isl.P.Dashboard.TypeNoteForTest(text); isl.KeyDown(0x0D, false, false); }
            Enter("Meet at the station"); Eq(3, notes.Items.Count, "added"); var seen = new List<(int l, int r, int max)>(); float at = was, most = 0;
            for (int f = 0; f < 60; f++)
            {
                Step(); if (shots != null && f < 24 && f % 2 == 0) off.SavePng(Path.Combine(shots, $"note-{f:00}.png"));
                var row = ux.Find(Id(0)).Box; seen.Add(Ink(row)); float y = ux.Find(under).Box.Y; most = Math.Max(most, Math.Abs(y - at)); True(y >= at - 0.01f, "the one under it only goes down"); Near(y - was, ux.Find(last).Box.Y - lastWas, 0.01f, "and the rest with it"); at = y;
            }
            var end = seen[^1]; True(end.max > 150, "there to read"); True(seen[0].max < end.max / 3, $"it fades in ({seen[0].max} of {end.max})");
            foreach (var (l, r, max) in seen.Where(s => s.max > end.max / 3)) True(Math.Abs(l - end.l) <= 0 && Math.Abs(r - end.r) <= 0, $"its words stay put: at {l} to {r}, then {end.l} to {end.r}");
            True(most is > 1 and < 9, $"room is made smoothly, {most:0.0} px a frame at most"); Near(was + 38, at, 0.01f, "one row further down"); Near(was, ux.Find(Id(0)).Box.Y, 0.01f, "in its place");
            // two quickly, one after the other: nothing jumps back; and a blank one moves nothing
            Enter("Gate 14"); for (int f = 0; f < 5; f++) Step(); at = ux.Find(under).Box.Y; Enter("Seat 9C"); Step(); True(Math.Abs(ux.Find(under).Box.Y - at) < 9, "a second one meanwhile doesn't make the others jump"); Wait(1); Near(was + 114, ux.Find(under).Box.Y, 0.01f, "all in place");
            Enter("   "); Step(); Near(was, ux.Find(Id(0)).Box.Y, 0.01f, "nothing added, nothing moves");
            // far down a long list: back up to see it
            for (int i = 0; i < 12; i++) notes.Add("Stop " + i); Wait(0.5); isl.Wheel(500, 300, -1200, false); Wait(1); Enter("Home"); Wait(1); True(ux.Find(Id(0)) is { } home && Math.Abs(home.Box.Y - was) < 0.6f, "in sight");
            // asked for a reminder without a time: the box shakes, to be seen
            float x = ux.Find("notes:field").Box.X, far = 0; Enter("remind me to call back"); for (int f = 0; f < 60; f++) { Step(); far = Math.Max(far, Math.Abs(ux.Find("notes:field").Box.X - x)); } True(far is > 7 and < 14, $"shaken by {far:0.0} px");
            // with less motion asked for, it's just there
            isl.Cfg.ReduceMotion = ux.ReduceMotion = true; Wait(0.2); isl.P.Dashboard.TypeNoteForTest(""); Enter("Bring the umbrella and the keys"); Step(); Step(); Near(was, ux.Find(Id(0)).Box.Y, 0.01f, "in place at once"); True(Ink(ux.Find(Id(0)).Box).max > 150, "and there to read");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("a time that grows from minutes to hours rolls like any other (50:00 to 1:00:00 changed in one frame): what both have glides to its place and size, the rest rolls in, or out on the way back")]
    public static void DigitsRollToHours()
    {
        using var off = new Offscreen(200, 60, 2); var ux = new Ux(); double now = 10; ux.Now = () => now; string text = "50:00"; string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS"); int shot = 0;
        byte[] Frame(double dt) { now += dt; off.Draw(c => { ux.BeginFrame(c); ux.RollingText("t", text, new Box(0, 10, 200, 40), text.Length > 6 ? 26 : 30, Col.White, FontWeight.SemiBold); ux.EndFrame(); }); if (shots != null) off.SavePng(Path.Combine(shots, $"roll-{shot++:00}.png")); return off.Pixels(120); }
        (int l, int r) Ink(byte[] px, int from = 0) { int l = 400, r = -1; for (int y = 0; y < 120; y++) for (int x = from; x < 400; x++) if (px[(y * 400 + x) * 4 + 3] > 90) { l = Math.Min(l, x); r = Math.Max(r, x); } return (l, r); }
        double Apart(byte[] a, byte[] b) { double d = 0; for (int i = 3; i < a.Length; i += 4) d += Math.Abs(a[i] - b[i]); return d / 255; }
        foreach (var (from, to) in new[] { ("50:00", "1:00:00"), ("1:30:00", "25:00"), ("10:00", "9:59") })
        {
            text = from; Frame(0); Frame(2); var was = Frame(1); var a = Ink(was); text = to; var all = new List<byte[]> { was, Frame(0.0001) };
            True(Apart(was, all[1]) < was.Where((_, q) => q % 4 == 3).Sum(v => v) / 255.0 * 0.12, $"{from} to {to}: it starts from what was there ({Apart(was, all[1]):0} of ink moved at once)");
            for (int f = 0; f < 40; f++) all.Add(Frame(1 / 60.0));
            var end = Frame(1); var z = Ink(end); double whole = Apart(was, end), most = 0; for (int i = 1; i < all.Count; i++) most = Math.Max(most, Apart(all[i - 1], all[i]));
            True(most < whole * 0.75, $"{from} to {to}: bit by bit, {most:0} of {whole:0} in the biggest step"); True(Apart(all[^1], end) < 1, "and it's done in good time");
            for (int i = 1; i < all.Count; i++) { int r = Ink(all[i]).r; True(r >= Math.Min(a.r, z.r) - 3 && r <= Math.Max(a.r, z.r) + 3, $"{from} to {to}: the last digit goes straight to its place ({r}, between {a.r} and {z.r})"); }
            // as if it had been written there
            var plain = new Ux { Now = () => now }; off.Draw(c => { plain.BeginFrame(c); plain.RollingText("p", to, new Box(0, 10, 200, 40), to.Length > 6 ? 26 : 30, Col.White, FontWeight.SemiBold); plain.EndFrame(); });
            var p = Ink(off.Pixels(120)); True(Math.Abs(p.l - z.l) <= 1 && Math.Abs(p.r - z.r) <= 1, $"{to} ends centered ({z.l} to {z.r}, {p.l} to {p.r})");
        }
        ux.ReduceMotion = true; text = "9:58"; Frame(0); text = "1:00:00"; var still = Frame(0.0001); True(Apart(still, Frame(1)) < 1, "with less motion asked for, it's just changed");
    }

    [Scenario("the switcher's cards get no app icon under a picture that's there (as the panel faded in, and out, every icon showed through the half-faded pictures); a window with no picture has its icon from the start")]
    public static void NoIconThroughPictures()
    {
        // under the pictures only, where the icon would be: is anything but the plain card there?
        float Mark(SwitchRig r, float a)
        {
            var pic = r.View.PictureOf(r.Panel, r.View.Shown[1]); r.Off.Draw(c => { c.Push(null, a); r.View.DrawUnder(c, r.Panel, false); c.Pop(); });
            int W = (int)(((int)r.View.KeysSize(r.Rest.W, r.Rest.H).w + 48) * 1.5f); var px = r.Off.Pixels((int)(r.Panel.Bottom * 1.5f)); int hi = 0, lo = 255;
            for (int y = (int)((pic.CY - 20) * 1.5f); y < (pic.CY + 20) * 1.5f; y++) for (int x = (int)((pic.CX - 20) * 1.5f); x < (pic.CX + 20) * 1.5f; x++) { int v = px[(y * W + x) * 4 + 1]; hi = Math.Max(hi, v); lo = Math.Min(lo, v); }
            return hi - lo;
        }
        using var r = new SwitchRig(4); True(Mark(r, 0.5f) < 3, "coming in: nothing under the picture to show through"); string before = r.View.UnderKey(r.Panel, false, 1);
        r.View.IconsUnder = true; True(Mark(r, 1) > 40, "all in: it's there again, should Windows have nothing to show after all"); True(before != r.View.UnderKey(r.Panel, false, 1), "and drawn anew for that");
        r.Key(0x70); r.Step(0.05); True(Mark(r, 1) < 3, "not while the pictures fade for the page of keys");
        using var n = new SwitchRig(4) { Real = false }; n.Step(0.05); True(Mark(n, 0.5f) > 15, "no picture: its icon from the start");
    }

    [Scenario("F1 in the switcher slides its keys in as the clipboard panel does (it was made anew at another size, in one frame), the panel growing to them and back, the pictures fading, and only the page that's coming can be clicked")]
    public static void SwitchKeysSlideIn()
    {
        using var r = new SwitchRig(1); var home = r.Panel; float w = home.W, h = home.H, most = 0; var screen = new RECT(0, 0, 1920, 1080); r.View.Key(new PanelKey(0x70, false, false, null)); float a = 1; bool half = false;
        for (int f = 0; f < 40; f++)
        {
            r.Step(0.001); True(r.W >= w - 0.01f && r.H >= h - 0.01f, "it only grows"); most = Math.Max(most, r.W - w); w = r.W; h = r.H; Near(home.CX, r.Panel.CX, 0.01f, "around its middle");
            var live = r.View.Previews(r.Panel, screen, 1); float now = live.Count == 0 ? 0 : live[0].Alpha; True(now <= a, "the picture only fades"); a = now; half |= a is > 0.2f and < 0.8f; if (live.Count > 0) True(live[0].Clip.Right <= r.Panel.Right + 0.01f, "and stays inside");
            if (f is 2 or 5) { if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } s) r.Off.SavePng(Path.Combine(s, $"switch-slide-{f}.png")); }
        }
        Eq(0f, a, "gone"); True(half, "seen fading"); True(r.W > 600, $"room for the keys ({r.W:0})"); True(most < (r.W - home.W) * 0.4f, $"bit by bit ({most:0} of {r.W - home.W:0})"); True(r.View.Ux.Find("nohelp") != null && r.View.Ux.Find("win:100") == null, "only the keys' own X"); Eq(null, r.Last, "nothing done");
        r.View.Ux.Find("nohelp").Click(); r.Step(0.05); True(r.W < w && r.W > home.W, "and back the same way"); r.Step(0.6); Near(home.W, r.W, 0.5f, "to what it was"); True(r.View.Ux.Find("win:100") != null, "with its windows");
        r.Key(0x70); r.Step(0.3); r.Type("no"); False(r.View.Helping, "typing goes back to the windows"); Eq("no", r.View.Typed, "and looks for them");
    }

    [Scenario("what's typed in the switcher edits like any text box: Ctrl+A, a word at a time, undo, the mouse; Delete with some of it selected takes that, not a window; the arrows by themselves still go through the windows; a Cyrillic keyboard's keys go on finding Latin names after an edit")]
    public static void SwitchTextEdits()
    {
        using var r = new SwitchRig(9); void K(int vk, bool ctrl = false, bool shift = false) => r.Key(vk, ctrl, shift); string V() => r.View.Typed;
        r.Type("no way"); K('A', true); r.Shot("selected"); K(0x2E); Eq("", V(), "Ctrl+A, Delete: empty"); Eq(null, r.Last, "no window closed"); K('Z', true); Eq("no way", V(), "undone"); K('A', true); r.Type("f"); Eq("f", V(), "typed over"); Eq("Files", r.Sel, "and looked for");
        r.Type("iles down"); K(0x08, true); Eq("files ", V(), "Ctrl+Backspace: a word"); K(0x25, true); r.Type("x"); Eq("xfiles ", V(), "Ctrl+Left: before it"); K(0x08); Eq("files ", V(), "Backspace there"); K(0x23, false, true); K(0x08); Eq("", V(), "Shift+End, Backspace"); K(0x08); Eq("", V(), "and nothing more to take");
        r.Type("e"); string was = r.Sel; K(0x27); True(r.Sel != was && V() == "e", "the arrows go on through the windows"); K(0x2E); Eq("close " + r.Sel, r.Last, "and Delete closes the one you're on"); K(0x1B); Eq("", V(), "Esc clears"); Eq(null, r.Last, "and stays");
        // the mouse
        r.Type("notes"); var z = r.View.Ux.Find("search"); True(z != null, "it can be clicked"); z.Drag(z.Box.Right, z.Box.CY, false); z.Drag(z.Box.X, z.Box.CY, true); r.Step(0.02); r.Type("m"); Eq("m", V(), "dragged over, it's all selected");
        // another alphabet: the same keys as Latin letters, kept with the text
        K('A', true); foreach (var (vk, ch) in new[] { ('N', "\u0442"), ('O', "\u0449"), ('T', "\u0435") }) r.Key(vk, text: ch); Eq("Notes", r.Sel, "its keys find it"); K(0x08); Eq("Notes", r.Sel, "after Backspace"); r.Key('T', text: "\u0435"); K(0x24, true); r.Key('X', text: "\u0447"); K(0x08); Eq("Notes", r.Sel, "and after an edit in the middle");
    }

    [Scenario("the clipboard panel over a switcher left open: the keys are the panel's alone (Ctrl numbered both, and Alt and a letter was typed underneath), but what it pastes arrives; Alt+Esc closes the panel only, Alt+Tab goes back to the windows, and a click counts as beside the switcher only when it is")]
    public static void PanelOverSwitcher()
    {
        const int down = 0x100, up = 0x101, chr = 0x102, sys = 0x104, syschr = 0x106; var keys = new PanelKeys(); bool panel = true; var did = new List<string>();
        using var s = new WindowSwitcher(keys, () => new Config(), new FakeClock()) { Covered = () => panel, KeysTaken = () => panel, Uncover = (why, _) => { if (panel) did.Add(why); panel = false; } };
        void Field(string name, object v) => typeof(WindowSwitcher).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(s, v);
        bool Numbers() => (bool)typeof(SwitchView).GetField("ctrl", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(s.View);
        s.View.Open(Enumerable.Range(0, 5).Select(i => SwitchRig.Win(i)).ToList(), SwitchRig.One(), 100, true, false); Field("open", true); Field("stays", true); string on = s.View.Selected.App;
        s.Typed(down, 0x11, 0); False(Numbers(), "Ctrl numbers the panel's rows, not its windows"); s.Typed(up, 0x11, 0); s.Typed(sys, 'N', 0); s.Typed(syschr, 'n', 0); Eq("", s.View.Typed, "nor is Alt and a letter typed there"); s.Typed(down, 0x27, 0); Eq(on, s.View.Selected.App, "nor an arrow");
        s.Typed(down, 0xE7, 0, Win32.OwnButton); s.Typed(chr, 0xD83D, 0); s.Typed(chr, 0xDE00, 0); Eq("\U0001F600", s.View.Typed, "an emoji put in with the panel staying open arrives"); s.Typed(down, 0x11, 0, Win32.OwnButton); False(Numbers(), "and the Ctrl of the paste shows nothing"); s.View.Back(); Eq("", s.View.Typed, "cleared");
        keys.Switch.Cancelled(); Eq("Esc", string.Join(",", did), "Alt+Esc: the panel closes"); True(s.Open, "the switcher stays"); keys.Switch.Cancelled(); False(s.Open, "and then it goes"); did.Clear();
        s.View.Open(Enumerable.Range(0, 5).Select(i => SwitchRig.Win(i)).ToList(), SwitchRig.One(), 100, true, false); Field("open", true); Field("stays", true); panel = true; on = s.View.Selected.App;
        keys.Switch.Stepped(false, false); False(panel, "Alt+Tab: back to the windows"); True(s.View.Selected.App != on, "and on to the next"); s.Typed(down, 0x11, 0); True(Numbers(), "Ctrl is its own again"); s.Typed(up, 0x11, 0);
        Field("over", (nint)7001); Field("under", (nint)7002); s.ClickedAt(7001); s.ClickedAt(7002); True(s.Open, "a click on it that closed the panel leaves it"); Field("over", (nint)0); Field("under", (nint)0); panel = true; did.Clear(); s.ClickedAt(7003); False(s.Open, "one beside both closes both"); Eq("the switcher closed", string.Join(",", did), "the panel with it");
        int Spent() => (int)typeof(PanelKeys).GetField("spent", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(keys);
        s.View.Open(Enumerable.Range(0, 5).Select(i => SwitchRig.Win(i)).ToList(), SwitchRig.One(), 100, true, false); Field("open", true); Field("stays", true); s.Typed(down, 0x27, 0); Eq(0, Spent(), "an arrow leaves it open"); s.Typed(down, 0x1B, 0); False(s.Open, "a key that came to its window closed it"); Eq(0x1B, Spent(), "and held on, it isn't the next window's");
    }

    [Scenario("a notification cleared from Windows still opens from Recent: its link, or its app when only the real one could have taken the click (it opened an empty notification center)")]
    public static void RecentOpensClearedNotification()
    {
        var feed = new NotificationFeed(new FakeClock()); var n = new NotificationItem { Id = 5, App = "Example", Title = "Update", At = DateTime.Now }; feed.Apply(new()); feed.Apply(new() { n }); True(feed.Has(5), "in Windows"); feed.Apply(new()); False(feed.Has(5), "cleared there");
        var git = ToastActions.Parse("""<toast launch="open"><visual/><actions><action content="Yes" arguments="0"/></actions></toast>"""); var was = ToastActions.Launch; string opened = null; int live = 0; ToastActions.WarmShortcuts(); for (int i = 0; i < 500 && !ToastActions.Ready; i++) Thread.Sleep(10); True(ToastActions.Ready, "handlers known");
        try
        {
            ToastActions.Launch = a => opened = a; ToastActions.Run(git, null, "Example.Updater", null, () => live++); Eq(1, live, "there: pressed on Windows' own"); True(opened == null, "nothing else opened");
            ToastActions.Run(git, null, "Example.Updater", null, () => live++, cleared: true); Eq(1, live, "cleared: no looking for it"); Eq("Example.Updater", opened, "its app opens");
        }
        finally { ToastActions.Launch = was; }
    }

    [Scenario("what opens over the switcher or the clipboard panel gives the keyboard back to the window behind them, not to one of them that's gone by then")]
    public static void KeyboardBackBehindOverlays()
    {
        const int app = 1, stage = 2, panel = 3; Eq(app, (int)Overlays.Through(app, (panel, stage), (stage, app)), "any other window is itself"); Eq(app, (int)Overlays.Through(stage, (0, 0), (stage, app)), "the switcher's");
        Eq(app, (int)Overlays.Through(panel, (panel, app), (stage, 9)), "the panel's"); Eq(app, (int)Overlays.Through(panel, (panel, stage), (stage, app)), "the panel over the switcher"); Eq(app, (int)Overlays.Through(panel, (stage, app), (panel, stage)), "in either order");
        const int island = 4; Eq(app, (int)Overlays.Through(island, (panel, 0), (stage, 0), (island, app)), "the open island's"); Eq(app, (int)Overlays.Through(panel, (panel, stage), (stage, island), (island, app)), "all three, one over the other");
        Eq(0, (int)Overlays.Through(0, (0, 5), (0, 6)), "none is none"); Overlays.Through(stage, (panel, stage), (stage, panel)); // never forever
    }
}
