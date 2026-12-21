using System.Diagnostics;
using System.IO.Compression;
using Isola.App;
using Isola.Island;
using Isola.Services;

namespace Isola.Tests;

/// <summary>Several things at once, interrupted and taken up again: downloads, conversions and ZIPs that look after themselves (December 2026).</summary>
public static partial class Scenarios
{
    /// <summary>A fake program's file, where it would have written it: yt-dlp's in the job's folder, FFmpeg's where it was told.</summary>
    static void Wrote(Downloads dl, DownloadJob j, FakeJob p, string name, string text = "made")
    {
        string f = j.IsConversion ? p.Args[^1] : Path.Combine(dl.TempDir, j.Id, name);
        File.WriteAllText(f, text);
        if (!j.IsConversion) p.Say("ISOLA|file|" + f);
        p.End(0);
    }

    [Scenario("canceling one download leaves the parts of the others alone, and Try again goes on in the same row from what it had")]
    public static void JobsDontTouchEachOther()
    {
        var (_, _, clock) = NewIsland();
        var (dl, started, home, cfg) = JobsWorld(clock);
        try
        {
            var a = dl.Download("https://example.com/a", false); var b = dl.Download("https://example.com/b", false);
            Until(() => started.Count == 2, "both going");
            string partA = Path.Combine(dl.TempDir, a.Id, "a.f1.mp4"), partB = Path.Combine(dl.TempDir, b.Id, "b.f1.mp4.part");
            foreach (var f in new[] { partA, partB }) { File.WriteAllText(f, "half"); File.SetLastWriteTime(f, DateTime.Now.AddMinutes(-1)); }
            dl.Cancel(b);
            Thread.Sleep(150); Ui.Drain();
            True(File.Exists(partA), "the video a finished before its sound is still there to be merged");
            True(File.Exists(partB), "b's parts wait a while for Try again");
            Until(() => dl.Retry(b).State != "cancelled" && started.Count == 3, "b again");
            Eq(2, dl.Jobs.Count, "in its own row, not a new one");
            True(started[2].Args.Contains(Path.Combine(dl.TempDir, b.Id)), "in the folder with its parts");
            dl.Cancel(b);
            clock.Advance(Downloads.KeepPartsFor + 1);
            Until(() => !File.Exists(partB), "canceled and left: the parts go in the end");
            Wrote(dl, a, started[0], "Clip.mp4");
            Until(() => a.State == "done", "a done: " + a.Error);
            Eq(Path.Combine(cfg.DownloadFolder, "Clip.mp4"), a.Output, "in Downloads");
            Until(() => !Directory.Exists(Path.Combine(dl.TempDir, a.Id)), "and its folder is gone");
        }
        finally { try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("two jobs that come out with the same name both keep their file, whichever ends first; a new video titled like an old one isn't taken for it")]
    public static void SameNamesBothKept()
    {
        var (_, _, clock) = NewIsland();
        var (dl, started, home, cfg) = JobsWorld(clock);
        try
        {
            string mp4 = Path.Combine(home, "Talk.mp4"), mkv = Path.Combine(home, "Talk.mkv");
            File.WriteAllText(mp4, "1"); File.WriteAllText(mkv, "2");
            var a = dl.Convert(mp4, "mp3"); var b = dl.Convert(mkv, "mp3");
            Until(() => started.Count == 2, "both converting");
            var pa = started.First(p => p.Args.Contains(mp4)); var pb = started.First(p => p.Args.Contains(mkv));
            Wrote(dl, b, pb, null, "from mkv"); Wrote(dl, a, pa, null, "from mp4");
            Until(() => !a.Active && !b.Active, "both through");
            Eq("done,done", a.State + "," + b.State, a.Error + b.Error);
            Eq("from mp4,from mkv", File.ReadAllText(a.Output) + "," + File.ReadAllText(b.Output), "each its own file");
            var c = dl.Download("https://example.com/one", false); var d = dl.Download("https://example.com/two", false);
            Until(() => started.Count == 4, "two posts titled the same");
            Wrote(dl, c, started.First(p => p.Args[^1].EndsWith("one")), "Video by someone.mp4", "one");
            Until(() => !c.Active, "the first");
            Wrote(dl, d, started.First(p => p.Args[^1].EndsWith("two")), "Video by someone.mp4", "two");
            Until(() => !d.Active, "the second");
            Eq("one,two", File.ReadAllText(c.Output) + "," + File.ReadAllText(d.Output), "two files");
        }
        finally { try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("a picture or a ZIP doesn't wait behind long downloads and conversions, and many files started together are announced once, when the last is through")]
    public static void LanesAndOneNotice()
    {
        var (_, _, clock) = NewIsland();
        var (dl, started, home, cfg) = JobsWorld(clock);
        var single = new List<DownloadJob>(); var batches = new List<IReadOnlyList<DownloadJob>>();
        dl.Finished += single.Add; dl.BatchFinished += batches.Add;
        try
        {
            for (int i = 0; i < 4; i++) dl.Download($"https://example.com/{i}", false);
            var songs = Enumerable.Range(0, 5).Select(i => { string f = Path.Combine(home, $"Song {i}.wav"); File.WriteAllText(f, "w"); return f; }).ToList();
            var batch = dl.Convert(songs, "mp3");
            Until(() => started.Count == 5, "three downloads and two conversions going");
            string png = Path.Combine(home, "Shot.png"); HalfClearPng(png, 40, 30);
            var pic = dl.Convert(png, "jpg"); var zip = dl.Zip(songs);
            Until(() => !pic.Active && !zip.Active, "done meanwhile");
            Eq("done,done", pic.State + "," + zip.State, pic.Error + zip.Error);
            Eq("Song 0 and 4 more.zip", Path.GetFileName(zip.Output), "the ZIP named as its row says");
            Until(() => single.Count == 2, "each its own notice");
            // the batch: one fails, one is canceled
            FakeJob Of(string f) { FakeJob p = null; Until(() => { lock (started) p = started.LastOrDefault(s => s.Args.Contains(f)); return p != null; }, "started " + f); return p; }
            for (int i = 0; i < 5; i++)
            {
                var j = batch[i];
                if (i == 4) { dl.Cancel(j); continue; }
                var p = Of(songs[i]);
                if (i == 1) { p.Say("Error opening input: Invalid data found when processing input"); p.End(1); } else Wrote(dl, j, p, null);
                Until(() => !j.Active, "song " + i);
                if (i < 3) Eq(0, batches.Count, "nothing said until the last is through");
            }
            Until(() => batches.Count == 1, "then once");
            Eq(2, single.Count, "and not for each");
            var a = Alerts.BatchDone(batches[0], null, null);
            Eq("3 files converted", a.Title, "how many");
            Eq("1 couldn't be: The file is damaged, or isn't really that kind of file.", a.Subtitle, "and what went wrong");
            Eq("Try it again,Show in folder", string.Join(",", a.Actions.Select(x => x.Label)), "what to do");
        }
        finally { try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("the connection goes in the middle: the download waits and goes on by itself; a site that isn't there still says so")]
    public static void DownloadWaitsForConnection()
    {
        var (_, _, clock) = NewIsland();
        var (dl, started, home, cfg) = JobsWorld(clock);
        bool online = true; dl.Online = () => online;
        int said = 0; dl.Finished += _ => said++;
        try
        {
            const string Lost = "ERROR: unable to download video data: <urlopen error [Errno 11001] getaddrinfo failed>";
            var j = dl.Download("https://example.com/v", false);
            Until(() => started.Count == 1, "going");
            started[0].Say("ISOLA|dl|500|1000|NA|2048|3|avc1|none");
            started[0].Say("[download] Got error: The read operation timed out. Retrying (1/10)...");
            Eq("Reconnecting", j.Stage, "says it's trying");
            online = false;
            started[0].Say(Lost); started[0].End(1);
            Until(() => j.Offline, "waits");
            Eq("queued", j.State, "not failed"); Eq("Waiting for the connection", j.Stage, "and says why");
            for (int i = 0; i < 3; i++) { clock.Advance(Downloads.LookEvery + 0.1); Thread.Sleep(20); }
            Eq(1, started.Count, "still no connection: nothing tried");
            online = true;
            clock.Advance(Downloads.LookEvery + 0.1);
            Until(() => started.Count == 2, "back: it goes on by itself");
            Eq(0, said, "without a word");
            Wrote(dl, j, started[1], "V.mp4");
            Until(() => j.State == "done", "done");
            // nothing had come and Windows says there's internet: the link is wrong
            var bad = dl.Download("https://no-such-site.example/v", false);
            Until(() => started.Count == 3, "tried");
            started[2].Say(Lost); started[2].End(1);
            Until(() => bad.State == "failed", "fails at once");
            Eq("Couldn't reach the site. Check your connection.", bad.Error, "in words");
        }
        finally { try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("links as people paste them: several at once, inside a message, without https://; the same one twice is one download")]
    public static void LinksAsPasted()
    {
        string L(string s) => string.Join(" ", Downloads.Links(s));
        Eq("https://youtu.be/a1", L("https://youtu.be/a1"), "one");
        Eq("https://youtu.be/a1 https://x.com/u/status/1", L("https://youtu.be/a1\r\nhttps://x.com/u/status/1\nhttps://youtu.be/a1"), "a list, each once");
        Eq("https://vimeo.com/7", L("look at this (https://vimeo.com/7), it's great"), "in a message");
        Eq("https://www.youtube.com/watch?v=abc", L("www.youtube.com/watch?v=abc"), "without https://");
        Eq("", L("hello world, see notes.txt and C:\\x\\y.mp4 or file:///c:/a.mp4"), "no links");
        Eq("", L("--exec calc"), "nothing that isn't one");
        var (isl, host, clock, dl, started, home, cfg, off, step) = ConvertWorld();
        try
        {
            isl.ShowDownloads(); step(0.6);
            isl.Drop(new Isola.Shell.DropPayload { Text = "https://example.com/1\nhttps://example.com/2\nhttps://example.com/3" });
            step(0.4);
            Eq(3, dl.Jobs.Count(j => j.Active), "a dropped list: all of them");
            True(ReferenceEquals(dl.Jobs[2], dl.Download("https://example.com/1", false)), "the first one again is the one already going");
            Eq(3, dl.Jobs.Count, "no second row");
            True(isl.Ux.Find("dl:cancel-all") != null, "Cancel all, with more than one going");
            Tap(isl, "dl:cancel-all", step);
            Eq(0, dl.ActiveCount, "all stopped");
        }
        finally { off.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("after a link is sent the box is ready for the next, and the island still closes when the pointer leaves; with something typed it stays")]
    public static void LinkBoxReadyForNext()
    {
        var (isl, host, clock, dl, started, home, cfg, off, step) = ConvertWorld();
        var clip = DashboardPage.ClipboardText;
        try
        {
            DashboardPage.ClipboardText = () => "https://example.com/first";
            isl.ShowDownloads(); step(0.6);
            Tap(isl, "link:field", step);
            Eq("https://example.com/first", isl.P.Dashboard.LinkTextForTest, "the copied link is in it");
            isl.KeyDown(0x0D, false, false); step(0.4);
            Eq(1, dl.Jobs.Count, "started"); Eq("", isl.P.Dashboard.LinkTextForTest, "the box is empty");
            foreach (char ch in "example.com/second") isl.CharIn(ch);
            Eq("example.com/second", isl.P.Dashboard.LinkTextForTest, "typing goes on into it, no click needed");
            isl.MouseLeave(); step(3);
            Eq(Mode.Expanded, isl.Mode, "something typed: it stays");
            isl.KeyDown(0x0D, false, false); step(0.2);
            Eq(2, dl.Jobs.Count, "the second");
            Tap(isl, "link:field", step);
            Eq("", isl.P.Dashboard.LinkTextForTest, "a link already downloaded isn't put in again");
            isl.MouseMove(isl.Ux.Find("link:field").Box.CX, isl.Ux.Find("link:field").Box.CY + 60); step(0.1);
            isl.MouseLeave(); step(3);
            True(isl.Mode != Mode.Expanded, "nothing being typed: it closes as the pointer leaves");
        }
        finally { DashboardPage.ClipboardText = clip; off.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("a job's list: what's going first, then what waits in its order, then finished ones, the latest on top; a finished file drags out of its row")]
    public static void JobsInTheirOrder()
    {
        var (isl, host, clock, dl, started, home, cfg, off, step) = ConvertWorld();
        try
        {
            var j = Enumerable.Range(0, 5).Select(i => dl.Download($"https://example.com/{i}", false)).ToList();
            Until(() => started.Count == 3, "three going");
            Wrote(dl, j[1], started.First(p => p.Args[^1].EndsWith("/1")), "One.mp4");
            Until(() => j[1].State == "done" && started.Count == 4, "one done, the next in its place");
            Eq("0 2 3 | 4 | 1", string.Join(" | ", dl.Listed(false).GroupBy(x => x.State == "running" ? 0 : x.Active ? 1 : 2).Select(g => string.Join(" ", g.Select(x => x.Source[^1..])))), "the order");
            True(dl.Overall >= 0.2, "the ring counts what's done: " + dl.Overall);
            Eq("3 downloading, 1 waiting", DashboardPage.Going(dl.Listed(false), "downloading"), "the header");
            isl.ShowDownloads(); step(0.8);
            Shot(off, "downloads-order");
            True(isl.Ux.Find("job:" + j[0].Id).Box.Y < isl.Ux.Find("job:" + j[2].Id).Box.Y, "the first started is on top, as they're drawn");
            scrollTo(isl, "dl", 500); step(0.6);
            var row = isl.Ux.Find("job:" + j[1].Id);
            isl.MouseMove(row.Box.X + 80, row.Box.CY); step(0.05);
            isl.MouseDown(row.Box.X + 80, row.Box.CY); isl.MouseMove(row.Box.X + 120, row.Box.CY + 30); step(0.1);
            Eq(j[1].Output, host.DraggedFiles.FirstOrDefault(), "the file itself");
            isl.MouseUp(row.Box.X + 120, row.Box.CY + 30);
        }
        finally { off.Dispose(); try { Directory.Delete(home, true); } catch { } }
        static void scrollTo(Island.Island isl, string key, float to) { var z = isl.Ux.Find(key + ":scroll"); isl.Ux.LiveForTest.First(q => q.Id == key + ":scroll").Wheel(-to * 120 / 50, false); }
    }

    [Scenario("a video that already holds what's asked for is moved over instead of made again (MKV to MP4, AAC to M4A), a song keeps its cover, and a silent video says it has no sound")]
    public static void KeepsWhatFits()
    {
        const string Obs = "Input #0, matroska,webm, from 'x.mkv':\n  Duration: 00:10:00.00\n  Stream #0:0: Video: h264 (High), yuv420p(tv, bt709, progressive), 1920x1080, 60 fps\n  Stream #0:1(eng): Audio: aac (LC), 48000 Hz, stereo, fltp (default)\nAt least one output file must be specified";
        string A(string f, string fmt, string kind, string said) => string.Join(" ", Downloads.FfmpegArgs(f, "out", fmt, kind, Downloads.Streams.Read(said)));
        True(A("x.mkv", "mp4", "video", Obs).Contains("-c:v copy -c:a copy"), "OBS's MKV: as it is");
        True(A("x.mkv", "mp4", "video", Obs.Replace("aac (LC)", "opus")).Contains("-c:v copy -c:a aac"), "other sound: only that's made again");
        True(A("x.mov", "mp4", "video", Obs.Replace("h264 (High)", "hevc (Main)")).Contains("libx264"), "H.265 is converted (not every player opens it)");
        True(A("x.mkv", "mp4", "video", Obs.Replace("yuv420p(tv", "yuv420p10le(tv")).Contains("libx264"), "and 10-bit");
        True(A("x.mp4", "m4a", "video", Obs).Contains("-map 0:a:0 -vn -c:a copy"), "its AAC into an M4A");
        True(A("x.mp4", "small", "video", Obs).Contains("-crf 28"), "Compress always makes a smaller one");
        const string Song = "  Stream #0:0: Audio: flac, 44100 Hz, stereo, s16\n  Stream #0:1: Video: mjpeg (Baseline), yuvj420p(pc), 600x600, 90k tbr (attached pic)";
        var s = Downloads.Streams.Read(Song);
        Eq((null, "mjpeg", "flac"), (s.Video, s.Cover, s.Audio), "a cover isn't a video");
        True(A("x.flac", "mp3", "audio", Song).Contains("-disposition:v:0 attached_pic") && A("x.flac", "mp3", "audio", Song).Contains("libmp3lame"), "an MP3 with the cover");
        True(A("x.flac", "wav", "audio", Song).Contains("-vn"), "a WAV can't hold one");
        True(Downloads.Streams.Read("nothing to read") == null, "couldn't look: converted as before");

        var (_, _, clock) = NewIsland();
        var (dl, started, home, cfg) = JobsWorld(clock);
        try
        {
            string mkv = Path.Combine(home, "Rec.mkv"); File.WriteAllText(mkv, "v");
            string said = Obs; dl.Describe = (_, _) => Task.FromResult(said);
            var j = dl.Convert(mkv, "mp4");
            Until(() => started.Count == 1, "started");
            True(string.Join(" ", started[0].Args).Contains("-c:v copy"), "copied over");
            started[0].Say("Can't write packet with unknown timestamp"); started[0].End(1);
            Until(() => started.Count == 2, "didn't fit: made again instead of failing");
            True(started[1].Args.Contains("libx264"), "properly");
            Wrote(dl, j, started[1], null);
            Until(() => j.State == "done", "done");
            said = Obs[..Obs.IndexOf("  Stream #0:1")];
            var mute = dl.Convert(mkv, "mp3");
            Until(() => !mute.Active, "through");
            Eq("There's no sound in this file.", mute.Error, "said, not FFmpeg's words");
        }
        finally { try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("a phone's photo taken sideways comes out the right way up, converted or as a preview")]
    public static void PhotosTheRightWayUp()
    {
        string home = Path.Combine(Path.GetTempPath(), "isola-exif-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(home);
        try
        {
            string png = Path.Combine(home, "wide.png"), jpg = Path.Combine(home, "wide.jpg"), phone = Path.Combine(home, "phone.jpg");
            HalfClearPng(png, 400, 200);   // red on the left, clear (white in a JPG) on the right
            Convertible.ConvertPicture(png, jpg, "jpg");
            File.WriteAllBytes(phone, TryMany.Rotated(File.ReadAllBytes(jpg)));   // "turn me a quarter to the right"
            string up = Path.Combine(home, "up.png");
            Convertible.ConvertPicture(phone, up, "png");
            var (w, h, top) = ReadPicture(up, 100, 20);
            Eq((200, 400), (w, h), "standing up");
            True(top[2] > 200 && top[1] < 90, "what was on the left is on top: " + string.Join(",", top));
            True(ReadPicture(up, 100, 380).bgra[1] > 230, "and the white below");
            // every way a camera can note it: the picture's own top left corner ends up where the note says
            var px8 = new byte[400 * 200 * 4];
            for (int y = 0; y < 200; y++) for (int x = 0; x < 400; x++) { int i = (y * 400 + x) * 4; bool red = x < 200 && y < 100; px8[i + 2] = 230; px8[i + 1] = px8[i] = (byte)(red ? 30 : 230); px8[i + 3] = 255; }
            string four = Path.Combine(home, "four.png"), fourJpg = Path.Combine(home, "four.jpg");
            File.WriteAllBytes(four, Png.Encode(px8, 400, 200)); Convertible.ConvertPicture(four, fourJpg, "jpg");
            string corners = "";
            for (byte way = 1; way <= 8; way++)
            {
                string f = Path.Combine(home, $"w{way}.jpg"), o = Path.Combine(home, $"w{way}.png");
                File.WriteAllBytes(f, TryMany.Rotated(File.ReadAllBytes(fourJpg), way)); Convertible.ConvertPicture(f, o, "png");
                var (ow, oh, _) = ReadPicture(o, 0, 0);
                foreach (var (name, x, y) in new[] { ("TL", 20, 20), ("TR", ow - 20, 20), ("BR", ow - 20, oh - 20), ("BL", 20, oh - 20) })
                    if (ReadPicture(o, x, y).bgra[1] < 90) corners += name + " ";
            }
            Eq("TL TR BR BL TL TR BR BL ", corners, "all eight");
            using var wic = new Vortice.WIC.IWICImagingFactory();
            var (px, pw, ph) = PictureLoader.Small(wic, phone, null);
            True(ph == pw * 2, $"the preview too ({pw} x {ph})");
            True(px[(20 * pw + pw / 2) * 4 + 2] > 200 && px[(20 * pw + pw / 2) * 4 + 1] < 90, "red on top");
        }
        finally { try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("a ZIP takes files another program has open, keeps empty folders and dotted names, doesn't go round in circles, stops in the middle of a big file, and says which file it can't read")]
    public static void ZipHardCases()
    {
        string home = Path.Combine(Path.GetTempPath(), "isola-zip-" + Guid.NewGuid().ToString("N")[..8]), dir = Path.Combine(home, "Trip v1.2");
        Directory.CreateDirectory(Path.Combine(dir, "empty")); Directory.CreateDirectory(Path.Combine(dir, "sub"));
        try
        {
            string open = Path.Combine(dir, "report.docx"), z = Path.Combine(home, "a.zip");
            File.WriteAllText(open, "draft");
            Process.Start(new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", "mklink", "/J", Path.Combine(dir, "sub", "round"), dir }, CreateNoWindow = true, UseShellExecute = false }).WaitForExit();
            using (new FileStream(open, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))   // as Word holds it
                Convertible.Zip(new[] { dir }, z);
            using (var zip = ZipFile.OpenRead(z))
                Eq("Trip v1.2/empty/,Trip v1.2/report.docx", string.Join(",", zip.Entries.Select(e => e.FullName).Where(n => !n.Contains("sub")).OrderBy(x => x, StringComparer.Ordinal)), "the open file and the empty folder");
            using (new FileStream(open, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                string why = null;
                try { Convertible.Zip(new[] { dir }, Path.Combine(home, "b.zip")); } catch (InvalidOperationException ex) { why = ex.Message; }
                Eq("report.docx can't be read: another program is using it.", why, "it names the file");
            }
            string big = Path.Combine(home, "big.bin"); File.WriteAllBytes(big, new byte[30_000_000]);
            using var stop = new CancellationTokenSource(); double at = 0;
            bool stopped = false;
            try { Convertible.Zip(new[] { big }, Path.Combine(home, "c.zip"), p => { at = p; if (p > 0.1) stop.Cancel(); }, stop.Token); } catch (OperationCanceledException) { stopped = true; }
            True(stopped && at < 0.3, $"stopped at {at:P0} of one file");
        }
        finally { try { Directory.Delete(Path.Combine(dir, "sub", "round")); Directory.Delete(home, true); } catch { } }
    }

    [Scenario("a playlist or a post with several videos: every file is kept as it lands, under one row that says how many")]
    public static void ManyFromOneLink()
    {
        var (_, _, clock) = NewIsland();
        var (dl, started, home, cfg) = JobsWorld(clock);
        try
        {
            var j = dl.Download("https://example.com/post", false);
            Until(() => started.Count == 1, "going");
            var p = started[0];
            for (int i = 1; i <= 3; i++)
            {
                p.Say($"ISOLA|item|{i}|3"); p.Say("ISOLA|title|Video by someone");
                p.Say("ISOLA|dl|1000|1000|NA|2048|3|avc1|none");
                Eq($"Downloading {i} of 3", j.Stage, "which one");
                True(j.Progress > (i - 1) / 3.0 && j.Progress <= i / 3.0, $"one bar for all: {j.Progress:0.00}");
                string f = Path.Combine(dl.TempDir, j.Id, i.ToString(), "Video by someone.mp4"); Directory.CreateDirectory(Path.GetDirectoryName(f));
                File.WriteAllText(f, "v" + i); p.Say("ISOLA|file|" + f);
                Eq(i, Directory.GetFiles(cfg.DownloadFolder).Length, "in Downloads as soon as it's here");
            }
            p.Say("ERROR: [x] 4: Video unavailable"); p.End(1);
            Until(() => !j.Active, "through");
            Eq("done", j.State, "one that couldn't be had doesn't fail the rest");
            Eq("Video by someone and 2 more", Alerts.DownloadDone(j, null, null).Subtitle, "the notice");
            True(DashboardPage.Describe(j).StartsWith("3 files · MP4"), "the row: " + DashboardPage.Describe(j));
        }
        finally { try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("a list with a file on a drive that has gone away never waits for it: it's looked at in the background and taken to be there until that answers")]
    public static void SlowDrivesDontHoldTheIsland()
    {
        var (isl, _, clock) = NewIsland();
        var own = FileFacts.OwnDrive; var look = FileFacts.Look;
        var gone = new ManualResetEventSlim();
        try
        {
            FileFacts.Reset();
            FileFacts.OwnDrive = r => !r.StartsWith("Q");
            FileFacts.Look = p => { if (p.StartsWith("Q")) gone.Wait(5000); return default; };
            int redraws = 0; FileFacts.Changed = () => redraws++;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 100; i++) { var f = FileFacts.Of(@"Q:\film.mp4"); True(f.Exists && f.Size == -1, "taken to be there, its size not known"); clock.Advance(1 / 60.0); }
            True(sw.ElapsedMilliseconds < 1000, $"no waiting ({sw.ElapsedMilliseconds} ms)");
            gone.Set();
            Until(() => redraws > 0, "it answers");
            False(FileFacts.Of(@"Q:\film.mp4").Exists, "now it's known to be gone");
        }
        finally { FileFacts.OwnDrive = own; FileFacts.Look = look; FileFacts.Changed = null; FileFacts.Reset(); }
    }

    [Scenario("saving a list never holds the island: many saves on a slow disk are written behind it, the newest last, and read back at once")]
    public static void SavesDontHoldTheIsland()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-later-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var disk = Isola.Shared.Vault.ToDisk;
        try
        {
            int writes = 0;
            Isola.Shared.Vault.ToDisk = h => { Interlocked.Increment(ref writes); Thread.Sleep(120); };
            string sf = Path.Combine(dir, "shelf.json"); var shelf = new ShelfStore(sf);
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 30; i++) shelf.AddText($"note number {i}");
            True(sw.ElapsedMilliseconds < 600, $"thirty kept in {sw.ElapsedMilliseconds} ms");
            Eq(30, new ShelfStore(sf).Items.Count, "read back whole at once");
            True(LaterFile.Flush(5000), "written");
            True(writes < 10, $"in a few goes ({writes})");
            True(Isola.Shared.Vault.ReadText(sf).Contains("note number 29"), "the newest is what's on the disk");
        }
        finally { Isola.Shared.Vault.ToDisk = disk; try { Directory.Delete(dir, true); } catch { } }
    }
}
