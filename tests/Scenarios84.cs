using Isola.App;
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
}
