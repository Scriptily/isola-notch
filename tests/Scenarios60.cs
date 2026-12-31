using System.Net;
using System.IO.Compression;
using Isola.App;
using Isola.Island;
using Isola.Services;
using Col = Isola.Render.Col;
using Box = Isola.Render.Box;
using Vortice.WIC;

namespace Isola.Tests;

/// <summary>The Convert tab, the Downloads tab and the Shelf as they were redesigned: what files can become, the ways
/// in, and the jobs that do it.</summary>
public static partial class Scenarios
{
    /// <summary>A picture <paramref name="w"/> by <paramref name="h"/>: red on the left half, transparent on the right.</summary>
    static void HalfClearPng(string path, int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w / 2; x++) { int i = (y * w + x) * 4; px[i + 2] = 230; px[i + 1] = 40; px[i] = 30; px[i + 3] = 255; }
        File.WriteAllBytes(path, Png.Encode(px, w, h));
    }

    /// <summary>A picture file's size and the color of one pixel (B, G, R, A), read back with Windows' imaging.</summary>
    static (int w, int h, byte[] bgra) ReadPicture(string path, int x, int y)
    {
        using var wic = new IWICImagingFactory();
        using var dec = wic.CreateDecoderFromFileName(path, FileAccess.Read, DecodeOptions.CacheOnLoad);
        using var frame = dec.GetFrame(0);
        using var conv = wic.CreateFormatConverter();
        conv.Initialize(frame, Vortice.WIC.PixelFormat.Format32bppBGRA, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom);
        int w = frame.Size.Width, h = frame.Size.Height;
        var all = new byte[w * h * 4];
        conv.CopyPixels((uint)(w * 4), all);
        return (w, h, all.Skip((y * w + x) * 4).Take(4).ToArray());
    }

    [Scenario("convert options follow the file: each kind only what it can become (never itself), the likeliest first; files of different kinds share Compress and ZIP; anything else only zips")]
    public static void ConvertOptionsPerKind()
    {
        string Ids(string path) => string.Join(",", Convertible.OptionsFor(new[] { path }).Select(o => o.Id));
        Eq("small,webm,gif,mp3,m4a,wav,zip", Ids("clip.mp4"), "an MP4 is compressed first");
        Eq("mp4,small,webm,gif,mp3,m4a,wav,zip", Ids("clip.mov"), "any other video becomes an MP4 first");
        Eq("mp3,m4a,wav,small,zip", Ids("song.flac"), "audio becomes audio");
        Eq("m4a,wav,flac,small,zip", Ids("song.mp3"), "an MP3 isn't offered as an MP3");
        Eq("mp4,webm,small,zip", Ids("loop.gif"), "a GIF becomes a video, or a smaller GIF");
        Eq("jpg,webp,ico,small,zip", Ids("shot.png"), "a PNG becomes a JPG first");
        Eq("png,webp,ico,small,zip", Ids("photo.jpeg"), "a JPG becomes a PNG first");
        Eq("png,jpg,webp,ico,small,zip", Ids("phone.heic"), "a HEIC photo becomes a PNG or a JPG");
        Eq("zip", Ids("report.pdf"), "anything else only zips");
        Eq("small,zip", string.Join(",", Convertible.OptionsFor(new[] { "clip.mp4", "song.mp3", "shot.png" }).Select(o => o.Id)), "videos, songs and pictures together: Compress or ZIP");
        Eq("zip", string.Join(",", Convertible.OptionsFor(new[] { "clip.mp4", "report.pdf" }).Select(o => o.Id)), "with a document among them: only ZIP");
        Eq("webp,ico,small,zip", string.Join(",", Convertible.OptionsFor(new[] { "a.png", "b.png", "c.jpg" }).Select(o => o.Id)), "two PNGs and a JPG: neither PNG nor JPG");
        True(Convertible.OptionsFor(new[] { "a.mp4", "b.png" }).First(o => o.Id == "small").Hint.Contains("own kind"), "mixed, Compress says each stays its own kind");
        Eq(".jpg", Convertible.Extension("small", "image"), "a compressed picture is a JPG");
        Eq(".mp3", Convertible.Extension("small", "audio"), "a compressed song an MP3");
        Eq(".gif", Convertible.Extension("small", "gif"), "a compressed GIF a GIF");
        Eq(".mp4", Convertible.Extension("small", "video"), "a compressed video an MP4");
        Eq("mp3,m4a,wav,small", string.Join(",", Downloads.FormatsFor("song.flac")), "the jobs' own list is the same, a ZIP aside");
        var song = string.Join(" ", Downloads.FfmpegArgs("in.flac", "out.mp3", "small"));
        True(song.Contains("libmp3lame") && song.Contains("96k"), "Compress on a song: a 96 kbps MP3: " + song);
        var gif = string.Join(" ", Downloads.FfmpegArgs("in.gif", "out.gif", "small"));
        True(gif.Contains("max_colors=64") && gif.Contains("fps=10"), "Compress on a GIF: fewer colors and frames: " + gif);
        var video = string.Join(" ", Downloads.FfmpegArgs("in.mp4", "out.mp4", "small"));
        True(video.Contains("libx264") && !video.Contains("max_colors"), "Compress on a video: a smaller MP4");
        True(string.Join(" ", Downloads.FfmpegArgs("in.gif", "out.mp4", "mp4")).Contains("trunc(iw/2)*2"), "a GIF into an MP4 gets even sides (H.264 needs them)");
        True(string.Join(" ", Downloads.FfmpegArgs("in.wav", "out.flac", "flac")).Contains("-c:a flac"), "FLAC");
        True(Convertible.InProcess("jpg", "image") && Convertible.InProcess("zip", "video") && !Convertible.InProcess("webp", "image") && !Convertible.InProcess("mp3", "video"),
            "pictures and ZIPs are done here; WebP and media by FFmpeg");
    }

    [Scenario("pictures convert with Windows' own imaging, no tools needed: a JPG gets a white background, Compress fits 2560 px, an ICO is 256 px; a picture Windows can't open fails with a sentence")]
    public static void PicturesConvertHere()
    {
        var (_, _, clock) = NewIsland();
        var (dl, started, home, cfg) = JobsWorld(clock);
        // the tools aren't there: pictures don't need them
        foreach (var f in Directory.EnumerateFiles(Path.Combine(home, "download-tools"))) File.Delete(f);
        try
        {
            string png = Path.Combine(home, "Banner.png");
            HalfClearPng(png, 3000, 1500);
            DownloadJob Run(string src, string fmt)
            {
                var j = dl.Convert(src, fmt);
                Until(() => !j.Active, fmt + " done");
                return j;
            }
            var jpg = Run(png, "jpg");
            Eq("done", jpg.State, "converted: " + jpg.Error);
            Eq(0, started.Count, "nothing was run for it");
            Eq(Path.Combine(cfg.DownloadFolder, "Banner.jpg"), jpg.Output, "named after the original");
            var (w, h, left) = ReadPicture(jpg.Output, 10, 10);
            Eq((3000, 1500), (w, h), "full size");
            True(left[2] > 200 && left[1] < 80, "the red stays red: " + string.Join(",", left));
            var right = ReadPicture(jpg.Output, 2900, 700).bgra;
            True(right.Take(3).All(b => b > 245), "the clear half is white, not black: " + string.Join(",", right));

            // Compress: on a detailed picture (grain, like a photo's), a JPG no wider than 2560
            string photo = Path.Combine(home, "Harbor.png");
            var rnd = new Random(7); var grain = new byte[3000 * 1500 * 4];
            for (int i = 0; i < grain.Length; i += 4) { byte v = (byte)(90 + rnd.Next(60)); grain[i] = v; grain[i + 1] = (byte)(v + 20); grain[i + 2] = (byte)(v + 40); grain[i + 3] = 255; }
            File.WriteAllBytes(photo, Png.Encode(grain, 3000, 1500));
            var small = Run(photo, "small");
            Eq("done", small.State, "compressed: " + small.Error);
            Eq(Path.Combine(cfg.DownloadFolder, "Harbor (compressed).jpg"), small.Output, "Compress: a JPG, named so");
            Eq((2560, 1280), (ReadPicture(small.Output, 0, 0).w, ReadPicture(small.Output, 0, 0).h), "no wider than 2560, in proportion");
            True(new FileInfo(small.Output).Length < new FileInfo(photo).Length / 2, "and much smaller");
            // a flat picture is smaller as a PNG than as any JPG: Compress says so and leaves nothing
            string icon = Path.Combine(home, "Badge.png"); HalfClearPng(icon, 120, 80);
            var flat = Run(icon, "small");
            Eq("failed", flat.State, $"nothing to gain ({new FileInfo(icon).Length} bytes as a PNG)");
            True(flat.Error.Contains("already as small"), "it says so: " + flat.Error);
            False(File.Exists(Path.Combine(cfg.DownloadFolder, "Badge (compressed).jpg")), "no bigger \"compressed\" file left behind");

            var ico = Run(png, "ico");
            var bytes = File.ReadAllBytes(ico.Output);
            Eq("0,0,1,0,1,0", string.Join(",", bytes.Take(6)), "an icon file with one image");
            Eq((byte)0, bytes[6], "256 wide (0 means 256)");
            True(bytes.Skip(22).Take(4).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47 }), "a PNG inside");
            Eq((256, 128), (ReadPicture(ico.Output, 0, 0).w, ReadPicture(ico.Output, 0, 0).h), "Windows reads it back, 256 px across");
            True(ReadPicture(ico.Output, 250, 64).bgra[3] == 0, "and the icon keeps its transparency");

            var back = Run(jpg.Output, "png");
            Eq("done", back.State, "a JPG becomes a PNG too");
            Eq((3000, 1500), (ReadPicture(back.Output, 0, 0).w, ReadPicture(back.Output, 0, 0).h), "full size");

            string heic = Path.Combine(home, "Phone photo.heic"); File.WriteAllBytes(heic, new byte[] { 0, 0, 0, 24, 1, 2, 3 });
            var bad = Run(heic, "jpg");
            Eq("failed", bad.State, "not a picture Windows can open");
            True(bad.Error.Contains("HEIF Image Extensions"), "and it says what would help: " + bad.Error);
            Until(() => !Directory.EnumerateFileSystemEntries(dl.TempDir).Any(), "nothing left in the work folder");   // cleared just after it reads failed

            // how much smaller, said only when it's worth saying
            var j2 = new DownloadJob { Kind = "convert", State = "done", Output = small.Output, SourceBytes = new FileInfo(small.Output).Length * 4 };
            Eq("75% smaller", Downloads.Saved(j2), "a quarter of the size");
            j2.SourceBytes = new FileInfo(small.Output).Length + 10;
            Eq(null, Downloads.Saved(j2), "barely smaller: nothing to say");
        }
        finally { try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("ZIPs: files and folders into one archive, two files with the same name both kept, named after the first; done without tools, kept across restarts and retried as they were")]
    public static void ZipJobs()
    {
        var (_, _, clock) = NewIsland();
        var (dl, started, home, cfg) = JobsWorld(clock);
        try
        {
            Directory.CreateDirectory(Path.Combine(home, "a")); Directory.CreateDirectory(Path.Combine(home, "b"));
            Directory.CreateDirectory(Path.Combine(home, "Trip", "day 1"));
            string a = Path.Combine(home, "a", "photo.jpg"), b = Path.Combine(home, "b", "photo.jpg");
            File.WriteAllText(a, "first"); File.WriteAllText(b, "second");
            File.WriteAllText(Path.Combine(home, "Trip", "day 1", "notes.txt"), "beach");
            var job = dl.Zip(new[] { a, b, Path.Combine(home, "Trip"), Path.Combine(home, "gone.txt") });
            Until(() => !job.Active, "zipped");
            Eq("done", job.State, "done: " + job.Error);
            Eq(0, started.Count, "nothing run for it");
            Eq("photo and 2 more", job.Title, "titled after the first and how many more");
            Eq(Path.Combine(cfg.DownloadFolder, "photo and 2 more.zip"), job.Output, "named after the first");
            using (var z = ZipFile.OpenRead(job.Output))
            {
                Eq("Trip/day 1/notes.txt,photo (2).jpg,photo.jpg", string.Join(",", z.Entries.Select(e => e.FullName).OrderBy(x => x, StringComparer.Ordinal)), "both photos, and the folder with what's in it");
                using var r = new StreamReader(z.GetEntry("photo (2).jpg").Open());
                Eq("second", r.ReadToEnd(), "the second one under its own name");
            }
            var one = dl.Convert(a, "zip");
            Until(() => !one.Active, "one file zipped");
            Eq(Path.Combine(cfg.DownloadFolder, "photo.zip"), one.Output, "one file: a ZIP of its own name");
            var twice = dl.Convert(a, "zip");
            Until(() => !twice.Active, "zipped again");
            Eq(Path.Combine(cfg.DownloadFolder, "photo (2).zip"), twice.Output, "again: beside the first, not over it");

            // kept across a restart, with what went in, so Try again makes the same ZIP
            var again = new Downloads(Path.Combine(home, "downloads.json"), new DownloadTools(Path.Combine(home, "download-tools"), clock)) { Cfg = () => cfg };
            var kept = again.Jobs.First(j => j.Id == job.Id);
            Eq(3, kept.Sources.Count, "what went in is remembered (the missing one left out)");
            var retry = again.Retry(kept);
            Until(() => !retry.Active, "retried");
            Eq("done", retry.State, "retried: " + retry.Error);
            using (var z = ZipFile.OpenRead(retry.Output)) Eq(3, z.Entries.Count, "the same three");
            bool threw = false; try { dl.Zip(new[] { Path.Combine(home, "nothing.txt") }); } catch (ArgumentException) { threw = true; }
            True(threw, "nothing there: refused");
        }
        finally { try { Directory.Delete(home, true); } catch { } }
    }

    /// <summary>The island with Downloads and the Shelf on, a fake job runner, and a frame stepper.</summary>
    static (Island.Island isl, FakeHost host, FakeClock clock, Downloads dl, List<FakeJob> started, string home, Config cfg, Offscreen off, Action<double> step) ConvertWorld()
    {
        var (isl, host, clock) = NewIsland(new Config { Downloads = true, Shelf = true });
        var (dl, started, home, cfg) = JobsWorld(clock);
        isl.Cfg.DownloadTo = cfg.DownloadTo; isl.Cfg.DownloadFolder = cfg.DownloadFolder;
        isl.Svc.Downloads = dl; isl.Svc.Shelf = new ShelfStore(Path.Combine(home, "shelf.json"));
        var off = new Offscreen(1000, 700);
        void Step(double t) { for (double d = 0; d < t; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        return (isl, host, clock, dl, started, home, cfg, off, Step);
    }

    static void Tap(Island.Island isl, string id, Action<double> step)
    {
        var z = isl.Ux.Find(id) ?? throw new Exception("no " + id + " on screen");
        isl.MouseMove(z.Box.CX, z.Box.CY); step(0.05);
        isl.MouseDown(z.Box.CX, z.Box.CY); isl.MouseUp(z.Box.CX, z.Box.CY); step(0.4);
    }

    static void Shot(Offscreen off, string name)
    {
        if (Environment.GetEnvironmentVariable("ISOLA_TEST_SHOTS") is { Length: > 0 } shots) off.SavePng(Path.Combine(shots, name + ".png"));
    }

    [Scenario("the Convert tab: files chosen, pasted, dropped or picked from the shelf; it offers what they can become with the likeliest picked; one button starts them all and they're listed under")]
    public static void ConvertTabFlow()
    {
        var (isl, host, clock, dl, started, home, cfg, off, Step) = ConvertWorld();
        var (choose, clipFiles, clipPng, clipText) = (DashboardPage.ChooseFiles, DashboardPage.ClipboardFiles, DashboardPage.ClipboardPng, DashboardPage.ClipboardText);
        try
        {
            var d = isl.P.Dashboard;
            string clip = Path.Combine(home, "Beach day.mp4"), song = Path.Combine(home, "Voice memo.m4a"), shot = Path.Combine(home, "Screenshot 2026-12-01.png"), doc = Path.Combine(home, "Itinerary.pdf");
            File.WriteAllBytes(clip, new byte[180_000]); File.WriteAllBytes(song, new byte[42_000]); HalfClearPng(shot, 320, 200); File.WriteAllText(doc, "pdf");
            isl.Expand(d.TabIndex("convert")); Step(0.8);
            Eq("convert", d.CurrentTabId, "the Convert tab");
            True(isl.Ux.Find("conv:choose") != null && isl.Ux.Find("conv:paste") != null, "empty: choose files and paste");
            True(isl.Ux.Find("conv:shelf") == null, "nothing on the shelf: no From Shelf");
            Shot(off, "convert-empty");

            // Windows' dialog, several files at once
            nint owner = -1;
            DashboardPage.ChooseFiles = o => { owner = o; return new List<string> { clip, song }; };
            Tap(isl, "conv:choose", Step); Step(0.5);
            Eq(2, d.StagedForTest.Count, "both chosen files are in");
            Eq("small,mp3,wav,zip", string.Join(",", Convertible.OptionsFor(d.StagedForTest).Select(o => o.Id)), "a video and a song: what both can become (their sound, as MP3 or WAV), Compress or ZIP");
            True(isl.Ux.Find("conv:to:mp3") != null && isl.Ux.Find("conv:to:zip") != null && isl.Ux.Find("conv:to:gif") == null && isl.Ux.Find("conv:to:m4a") == null, "only those are offered");
            Shot(off, "convert-mixed");

            // the song taken out: the video's own choices, an MP4's likeliest picked
            var row = isl.Ux.Find("conv:f:" + song);
            isl.MouseMove(row.Box.X + 60, row.Box.CY); Step(0.05); isl.MouseMove(row.Box.X + 61, row.Box.CY); Step(0.4);
            Tap(isl, "conv:f:" + song + ":x", Step);
            Eq(1, d.StagedForTest.Count, "removed");
            Eq("small", d.ConvChoiceForTest, "an MP4: Compress picked");
            True(isl.Ux.Find("conv:to:gif") != null && isl.Ux.Find("conv:to:mp4") == null, "a video's formats, not its own");
            Tap(isl, "conv:to:gif", Step);
            Eq("gif", d.ConvChoiceForTest, "GIF picked");
            // a picture added: GIF isn't something both can be, so the likeliest of what they share; taken out, GIF again
            d.StageConvert(new[] { shot }); Step(0.3);
            Eq("small", d.ConvChoiceForTest, "with a picture: Compress");
            row = isl.Ux.Find("conv:f:" + shot);
            isl.MouseMove(row.Box.X + 60, row.Box.CY); Step(0.05); isl.MouseMove(row.Box.X + 61, row.Box.CY); Step(0.4);
            Tap(isl, "conv:f:" + shot + ":x", Step);
            Eq("gif", d.ConvChoiceForTest, "taken out: your GIF is picked again");
            Shot(off, "convert-staged");
            Tap(isl, "conv:go", Step);
            Until(() => started.Count == 1, "FFmpeg started");
            True(started[0].Args.Contains("-loop") || string.Join(" ", started[0].Args).Contains("palettegen"), "making a GIF");
            Eq(0, d.StagedForTest.Count, "started: the list is cleared");
            var job = dl.Jobs.First(j => j.IsConversion);
            Step(0.4);
            True(isl.Ux.Find("job:" + job.Id) != null, "and its row shows on the Convert tab");
            True(isl.Ux.Find("conv:choose") != null, "with the ways in still on top");
            started[0].Say("  Duration: 00:00:10.00, start: 0.000000, bitrate: 312 kb/s");
            started[0].Say("out_time_us=4000000"); Step(0.3);
            Shot(off, "convert-jobs");

            // pasted files
            DashboardPage.ClipboardFiles = () => new List<string> { shot };
            Tap(isl, "conv:paste", Step);
            Eq(shot, d.StagedForTest.SingleOrDefault(), "the copied picture is in");
            Eq("jpg", d.ConvChoiceForTest, "a PNG: JPG picked");
            // a copied picture with no file (a screenshot): saved, then in
            DashboardPage.ClipboardFiles = () => new List<string>();
            var hasPic = DashboardPage.ClipboardHasPicture; DashboardPage.ClipboardHasPicture = () => true; DashboardPage.ClipboardPng = () => File.ReadAllBytes(shot);
            Tap(isl, "conv:more", Step); Pick(isl, "Paste files", Step); Until(() => d.StagedForTest.Count == 2, "saved, off the island's thread"); Step(0.1); DashboardPage.ClipboardHasPicture = hasPic;
            Eq(2, d.StagedForTest.Count, "the pasted picture joined it");
            True(d.StagedForTest[1].Contains("Pasted picture"), "saved as a picture file: " + d.StagedForTest[1]);
            Tap(isl, "conv:restart", Step);
            Eq(0, d.StagedForTest.Count, "Start over empties it");

            // from the shelf: what's there that's a file, ticked
            isl.Svc.Shelf.Add(new[] { doc, shot });
            isl.Svc.Shelf.AddText("not a file");
            Step(0.4);
            Tap(isl, "conv:shelf", Step);
            True(isl.Ux.Find("convpick:" + doc) != null && isl.Ux.Find("convpick:" + shot) != null, "the shelf's files are listed");
            Eq(2, isl.Ux.Zones.Count(z => z.Id.StartsWith("convpick:") && !z.Id.EndsWith(":scroll")), "and only its files, not its text");
            True(isl.Ux.Find("conv:pick-add") == null, "nothing ticked: Add isn't a button yet");
            Tap(isl, "convpick:" + doc, Step);
            Tap(isl, "convpick:" + shot, Step);
            Step(0.3);
            Shot(off, "convert-from-shelf");
            Tap(isl, "conv:pick-add", Step);
            Eq(2, d.StagedForTest.Count, "both added");
            Eq("zip", d.ConvChoiceForTest, "a document among them: ZIP");
            Tap(isl, "conv:go", Step);
            var zip = dl.Jobs.First(j => j.Format == "zip");
            Until(() => !zip.Active, "zipped");
            Eq("done", zip.State, "a ZIP of them: " + zip.Error);

            // dropped on the tab
            isl.DragEnter(true); Step(0.3);
            Eq("convert", d.CurrentTabId, "a drag over the open Convert tab stays on it");
            isl.Drop(new Isola.Shell.DropPayload { Files = { clip } }); Step(0.4);
            Eq(clip, d.StagedForTest.SingleOrDefault(), "dropped on the Convert tab: ready to convert");
            Eq(2, isl.Svc.Shelf.Items.Count(i => i.Kind == "file"), "and not kept on the shelf");
            True(owner == host.Window, "the dialog belongs to the island's window");
        }
        finally
        {
            (DashboardPage.ChooseFiles, DashboardPage.ClipboardFiles, DashboardPage.ClipboardPng, DashboardPage.ClipboardText) = (choose, clipFiles, clipPng, clipText);
            off.Dispose(); try { Directory.Delete(home, true); } catch { }
        }
    }

    [Scenario("files dragged over the Shelf: a Convert side to drop them on (lit under the pointer); dropped there they're ready on the Convert tab, dropped elsewhere they're kept")]
    public static void ShelfDropToConvert()
    {
        var (isl, host, clock, dl, started, home, cfg, off, Step) = ConvertWorld();
        try
        {
            var d = isl.P.Dashboard;
            string clip = Path.Combine(home, "Clip.mov"); File.WriteAllBytes(clip, new byte[1000]);
            string note = Path.Combine(home, "Plan.txt"); File.WriteAllText(note, "a plan");
            isl.Svc.Shelf.AddText("Groceries: oats, lemons");
            isl.DragEnter(true); Step(0.6);
            Eq("shelf", d.CurrentTabId, "a drag opens the Shelf");
            var p = isl.P.Dashboard;
            // the pointer over the right-hand side, then the left
            var box = isl.Ux.Find("shelf:scroll").Box;
            host.Pointer = (box.Right - 60, box.CY, true); isl.DragOver(); Step(0.4);
            Shot(off, "shelf-drag-convert");
            True(d.ConvertDropAt(box.Right - 60, box.CY), "the right side is Convert");
            False(d.ConvertDropAt(box.X + 60, box.CY), "the left side keeps");
            isl.Drop(new Isola.Shell.DropPayload { Files = { clip } }); Step(0.5);
            Eq("convert", d.CurrentTabId, "dropped on Convert: the Convert tab");
            Eq(clip, d.StagedForTest.SingleOrDefault(), "with the file ready");
            Eq(0, isl.Svc.Shelf.Items.Count(i => i.Kind == "file"), "not kept");

            isl.SetMode(Isola.Island.Mode.Rest, "test"); Step(0.5);
            isl.DragEnter(true); Step(0.6);
            host.Pointer = (box.X + 60, box.CY, true); isl.DragOver(); Step(0.3);
            Shot(off, "shelf-drag-keep");
            isl.Drop(new Isola.Shell.DropPayload { Files = { note } }); Step(0.3);
            Eq(1, isl.Svc.Shelf.Items.Count(i => i.Kind == "file"), "dropped on the left: kept");
            Eq("shelf", d.CurrentTabId, "on the Shelf");

            // text has nothing to convert: no Convert side
            isl.DragEnter(false); Step(0.4);
            host.Pointer = (box.Right - 60, box.CY, true); isl.DragOver(); Step(0.3);
            False(d.ConvertDropAt(box.Right - 60, box.CY), "dragging text: no Convert side");
            isl.Drop(new Isola.Shell.DropPayload { Text = "kept words" }); Step(0.3);
            True(isl.Svc.Shelf.Items.Any(i => i.Text == "kept words"), "text is kept");

            // conversion off: the Shelf takes everything, as before
            isl.Cfg.Downloads = false;
            isl.DragEnter(true); Step(0.4);
            False(d.ConvertDropAt(box.Right - 60, box.CY), "conversion off: no Convert side");
        }
        finally { off.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("the Shelf's tiles: a preview, a name and one line each; hovered, its own actions side by side (none on top of another), each taking its own click; Convert opens the Convert tab with it")]
    public static void ShelfTileActions()
    {
        var (isl, host, clock, dl, started, home, cfg, off, Step) = ConvertWorld();
        try
        {
            var d = isl.P.Dashboard;
            string pic = Path.Combine(home, "Whiteboard.png"); HalfClearPng(pic, 400, 300);
            string txt = Path.Combine(home, "Talk.txt"); File.WriteAllText(txt, "Good morning, everyone. Thanks for coming.");
            string zip = Path.Combine(home, "Backup.zip"); File.WriteAllBytes(zip, new byte[12_000]);
            isl.Svc.Shelf.Add(new[] { pic, txt, zip });
            isl.Svc.Shelf.AddText("Welcome to the quarterly review");
            isl.Svc.Shelf.AddLink("https://example.com/report", "Report");
            isl.Expand(d.TabIndex("shelf")); Step(0.8);
            Shot(off, "shelf-grid");
            True(isl.Ux.Find("shelf:more")?.Tooltip != null && isl.Ux.Find("shelf:capture")?.Tooltip != null, "the header's two buttons, each with words in its tooltip");
            Eq("400 × 300", DashboardPage.TileLine(new ShelfItem { Kind = "image", Path = pic }), "a kept picture says its size");
            Eq("ZIP · 12 KB", DashboardPage.TileLine(isl.Svc.Shelf.Items.First(i => i.Path == zip)), "a file its type and size");
            Eq("5 words", DashboardPage.TileLine(isl.Svc.Shelf.Items.First(i => i.Kind == "text")), "a note its length");
            Eq("example.com", DashboardPage.TileLine(isl.Svc.Shelf.Items.First(i => i.Kind == "link")), "a link its site");
            var expect = new Dictionary<string, string[]>
            {
                [pic] = new[] { "Convert or compress", "Copy the text in it", "Copy", "Show in folder", "Select", "Remove" },
                [txt] = new[] { "Convert or compress", "Read in the teleprompter", "Copy", "Show in folder", "Select", "Remove" },
                [zip] = new[] { "Convert or compress", "Copy", "Show in folder", "Select", "Remove" },
            };
            foreach (var it in isl.Svc.Shelf.Items.ToList())
            {
                string id = "shelf:" + it.Kind + it.Path + it.Text.GetHashCode() + it.Added.Ticks;
                var card = isl.Ux.Find(id);
                True(card != null, "a tile for " + (it.Name ?? it.Kind));
                isl.MouseMove(card.Box.X + 8, card.Box.Bottom - 8); Step(0.05); isl.MouseMove(card.Box.X + 9, card.Box.Bottom - 8); Step(0.4);
                // one button on it, and the rest in its menu
                Eq(id + ":more", string.Join(",", isl.Ux.Zones.Where(z => z.Id.StartsWith(id + ":")).Select(z => z.Id)), "one button");
                if (it.Path == pic) Shot(off, "shelf-hover-picture");
                Tap(isl, id + ":more", Step);
                if (expect.TryGetValue(it.Path ?? "", out var want)) Eq(string.Join(",", want), string.Join(",", isl.MenuItems.Select(m => m.Label)), "its actions: " + it.Name);
                if (it.Path == pic) Shot(off, "shelf-menu");
                isl.KeyDown(0x1B, false, false); Step(0.3); Eq(null, isl.MenuFor, "Esc puts the menu away"); Eq(Isola.Island.Mode.Expanded, isl.Mode, "and only the menu");
            }
            // Convert from a tile: the Convert tab, with it
            var pi = isl.Svc.Shelf.Items.First(i => i.Path == pic);
            string pid = "shelf:" + pi.Kind + pi.Path + pi.Text.GetHashCode() + pi.Added.Ticks;
            var pc = isl.Ux.Find(pid);
            isl.MouseMove(pc.Box.X + 8, pc.Box.Bottom - 8); Step(0.05); isl.MouseMove(pc.Box.X + 9, pc.Box.Bottom - 8); Step(0.4);
            Tap(isl, pid + ":more", Step); Pick(isl, "Convert or compress", Step);
            Eq("convert", d.CurrentTabId, "Convert opens the Convert tab");
            Eq(pic, d.StagedForTest.SingleOrDefault(), "with the picture ready");
            Eq(5, isl.Svc.Shelf.Items.Count, "and it stays on the shelf");
        }
        finally { off.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("the Downloads tab: the link bar and every download (not conversions) with its history, a link dropped on it goes into the bar, an empty one says how to start")]
    public static void DownloadsTab()
    {
        var (isl, host, clock, dl, started, home, cfg, off, Step) = ConvertWorld();
        try
        {
            var d = isl.P.Dashboard;
            isl.ShowDownloads(); Step(0.8);
            Eq("downloads", d.CurrentTabId, "the Downloads tab");
            True(isl.Ux.Find("link:field") != null, "its link bar");
            True(isl.Ux.Find("dl:more") == null, "nothing yet: nothing to clear");
            Shot(off, "downloads-empty");
            var j = dl.Download("https://www.youtube.com/watch?v=aaaaaaaaaaa", audio: false);
            Until(() => started.Count == 1, "started");
            Step(0.3);
            True(isl.Ux.Find("job:" + j.Id) != null, "running: listed");
            Directory.CreateDirectory(cfg.DownloadFolder);
            string file = Path.Combine(cfg.DownloadFolder, "Clip.mp4"); File.WriteAllText(file, "video");
            started[0].Say("ISOLA|file|" + file); started[0].End(0);
            Until(() => j.State == "done", "done");
            string src = Path.Combine(home, "a.mov"); File.WriteAllText(src, "v");
            var conv = dl.Convert(src, "mp4");
            Until(() => started.Count == 2, "FFmpeg started");
            File.WriteAllText(started[1].Args[^1], "mp4 data"); started[1].Say("progress=end"); started[1].End(0);
            Until(() => conv.State == "done", "converted");
            Step(0.4);
            True(isl.Ux.Find("job:" + j.Id) != null, "finished: still listed");
            True(isl.Ux.Find("job:" + conv.Id) == null, "a conversion isn't on this list");
            Shot(off, "downloads-tab");
            isl.SetMode(Isola.Island.Mode.Rest, "test"); Step(0.5);
            isl.ShowDownloads(); Step(0.6);
            True(isl.Ux.Find("job:" + j.Id) != null, "closed and opened again: still listed (it's the history)");
            Tap(isl, "dl:more", Step); Pick(isl, "Clear the list", Step);
            True(!dl.Jobs.Contains(j), "Clear forgets finished downloads");
            True(dl.Jobs.Contains(conv), "but not the conversions");
            isl.Drop(new Isola.Shell.DropPayload { Url = "https://www.youtube.com/watch?v=bbbbbbbbbbb" }); Step(0.3);
            True(dl.Jobs.Any(x => x.Active && x.Source == "https://www.youtube.com/watch?v=bbbbbbbbbbb"), "a link dropped on it starts downloading");
            Eq(0, isl.Svc.Shelf.Items.Count, "and not kept on the shelf");
        }
        finally { off.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("the teleprompter can read something kept on the shelf: From Shelf lists its notes and text files, a click makes it the script")]
    public static void PrompterFromShelf()
    {
        var (isl, host, clock, dl, started, home, cfg, off, Step) = ConvertWorld();
        try
        {
            var d = isl.P.Dashboard;
            d.StartPrompter(""); Step(0.8);
            True(isl.Ux.Find("prompt:shelf-big") == null, "nothing on the shelf to read: no From Shelf");
            string md = Path.Combine(home, "Keynote.md"); File.WriteAllText(md, "# Hello\n\nWelcome, **everyone**.");
            isl.Svc.Shelf.Add(new[] { md, Path.Combine(home, "missing.txt") });
            isl.Svc.Shelf.AddText("Thanks for joining the call today");
            isl.Svc.Shelf.AddText("one");
            Step(0.4);
            Shot(off, "prompter-empty-shelf");
            Tap(isl, "prompt:shelf-big", Step);
            var rows = isl.Ux.Zones.Where(z => z.Id.StartsWith("promptpick:") && !z.Id.EndsWith(":scroll")).ToList();
            Eq(2, rows.Count, "the Markdown file and the note with words (not a one-word note)");
            Shot(off, "prompter-from-shelf");
            Tap(isl, "promptpick:" + md, Step);
            Eq("Hello\n\nWelcome, everyone.", d.PromptText, "the file, read without its marks");
            True(isl.Ux.Find("prompt:shelf") != null, "with a script, From Shelf is a button in the row");
            var row = new[] { "prompt:shelf", "prompt:paste", "prompt:play", "prompt:slower", "prompt:faster", "prompt:top", "prompt:close" }.Select(id => isl.Ux.Find(id).Box).ToList();
            for (int i = 1; i < row.Count; i++) True(row[i].X >= row[i - 1].Right - 1, "the row's buttons don't overlap");
            Tap(isl, "prompt:shelf", Step);
            var note = isl.Ux.Zones.First(z => z.Id.StartsWith("promptpick:text:"));
            Tap(isl, note.Id, Step);
            Eq("Thanks for joining the call today", d.PromptText, "a note becomes the script");
        }
        finally { isl.P.Dashboard.StopPrompter(); off.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("the command palette converts: convert, compress and zip offer what's on the shelf, a typed path or a fresh download; each runs on the Convert tab; Convert files opens it")]
    public static void PaletteConverts()
    {
        var (isl, host, clock, dl, started, home, cfg, off, Step) = ConvertWorld();
        try
        {
            string photo = Path.Combine(home, "Sunset.jpg"), clip = Path.Combine(home, "Clip.mp4"), doc = Path.Combine(home, "Notes.pdf");
            HalfClearPng(photo, 64, 64); File.WriteAllText(clip, "v"); File.WriteAllText(doc, "d");
            isl.Svc.Shelf.Add(new[] { photo, clip });
            List<string> Titles(string q) => Launcher.Answers(q, isl).Where(i => i.Tag == "Convert").Select(i => i.Title).ToList();
            var all = Titles("compress");
            True(all.Contains("Compress Sunset.jpg") && all.Contains("Compress Clip.mp4"), "compress: each on the shelf: " + string.Join(" | ", all));
            True(Titles("convert png").SequenceEqual(new[] { "Convert Sunset.jpg to PNG" }), "convert png: only what can become one: " + string.Join(" | ", Titles("convert png")));
            True(Titles("convert clip to gif").SequenceEqual(new[] { "Convert Clip.mp4 to GIF" }), "a file named in the query: just that one: " + string.Join(" | ", Titles("convert clip to gif")));
            var zips = Titles("zip");
            True(zips.First() == "Zip everything on your shelf", "zip: the whole shelf first: " + string.Join(" | ", zips));
            True(Titles("convert \"" + doc + "\"").Contains("Zip Notes.pdf"), "a typed path that isn't media: zip it");
            var plain = Titles("convert");
            True(plain.Contains("Convert Clip.mp4 to WebM") || plain.Contains("Compress Clip.mp4"), "convert alone: the likeliest and Compress: " + string.Join(" | ", plain));
            True(Launcher.Answers("convert files", isl).Any(i => i.Title == "Convert files"), "Convert files is a command");
            True(Launcher.Answers("downloads", isl).Any(i => i.Title == "Downloads"), "and Downloads");
            var go = Launcher.Answers("convert png", isl).First(i => i.Title == "Convert Sunset.jpg to PNG");
            go.Run(); Step(0.6);
            var job = dl.Jobs.First(j => j.Format == "png");
            Until(() => !job.Active, "converted");
            Eq("done", job.State, "it ran: " + job.Error);
            Eq("convert", isl.P.Dashboard.CurrentTabId, "on the Convert tab, where it's listed");
            var more = Launcher.Answers("compress", isl).First(i => i.Title == "Compress Clip.mp4").Actions.First(a => a.Item1 == "More formats");
            more.Item4(); Step(0.4);
            Eq(clip, isl.P.Dashboard.StagedForTest.SingleOrDefault(), "More formats: ready on the Convert tab");
            Launcher.Answers("convert files", isl).First(i => i.Title == "Convert files").Run(); Step(0.4);
            Eq("convert", isl.P.Dashboard.CurrentTabId, "Convert files opens the tab");
        }
        finally { off.Dispose(); try { Directory.Delete(home, true); } catch { } }
    }
    [Scenario("over the tabs a touchpad moves with the fingers: a tab per stretch of travel, during the swipe, not after; notch-sized steps from a touchpad don't jump; a mouse notch is a tab; a flick can't race or keep going; turning back answers at once; the main direction decides; the ends hold; drifting onto the panel keeps the swipe; the pill leans toward the next tab and settles back")]
    public static void TabsWheelByGesture()
    {
        var (isl, _, clock) = NewIsland(new Config { Style = "notch" });
        using var off = new Offscreen(1000, 600);
        void Run(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        // wheel steps come between frames, as on screen
        void Gap(double s) { clock.Advance(s, isl); off.Draw(c => isl.Render(c)); }
        Run(1);
        var ids = isl.P.Dashboard.TabIds.ToList();
        True(ids.Count >= 10, "enough tabs: " + string.Join(",", ids));
        isl.Expand(2); Run(0.8);
        var strip = isl.Ux.Find("tab:wheel").Box;
        float step = DashboardPage.SwipeStep;
        // a touchpad swipe of a given travel, in steps of about 10 every 10 ms
        void Pad(float travel, int sign = 1, bool horizontal = true, float x = float.NaN, float y = float.NaN, bool end = true)
        {
            float left = travel; int k = 0;
            while (left > 0) { float d = Math.Min(left, 7 + k++ % 7); left -= d; isl.Wheel(float.IsNaN(x) ? strip.CX : x, float.IsNaN(y) ? strip.CY : y, sign * d, horizontal, true); Gap(0.01); }
            if (end) Run(0.4);
        }
        int at = 2;
        Pad(step * 1.2f); Eq(at += 1, isl.Tab, "a short swipe: one tab");
        Pad(step * 4.3f); Eq(at += 4, isl.Tab, "a long one: four, as far as the fingers went");
        Pad(step * 0.4f); Eq(at, isl.Tab, "brushing the pad: none");
        // during a swipe, not after it: the tab changes while the fingers are still moving
        Pad(step * 1.5f, -1, end: false); Eq(at -= 1, isl.Tab, "mid-swipe: already one back");
        Pad(step * 1.0f, -1); Eq(at -= 1, isl.Tab, "and one more as it goes on, with no pause between");
        // a touchpad's steps can be exactly a notch's size when moving fast: no jumping a tab per step
        for (int k = 0; k < 4; k++) { isl.Wheel(strip.CX, strip.CY, 120, true, true); Gap(0.01); }
        Run(0.4); Eq(at += 3, isl.Tab, "four notch-sized steps from the touchpad: 480 of travel, three tabs, not four");
        // the same steps from a mouse: a tab a notch
        for (int k = 0; k < 2; k++) { isl.Wheel(strip.CX, strip.CY, 120, false); Gap(0.03); }
        Run(0.4); Eq(at -= 2, isl.Tab, "two mouse notches up: two tabs back");
        // a flick: three huge steps; a step moves one tab at most and carries one more at most
        for (int k = 0; k < 3; k++) { isl.Wheel(strip.CX, strip.CY, 900, true, true); Gap(0.01); }
        Eq(at += 3, isl.Tab, "a flick: one tab a step");
        Run(0.6); Eq(at, isl.Tab, "and nothing after the fingers stop");
        // turning back answers at once instead of first undoing what had built up
        Pad(step * 0.9f, 1, end: false); Pad(step * 1.1f, -1); Eq(at -= 1, isl.Tab, "turned back: one back, the way it went");
        // the main direction decides: a sideways swipe's up-and-down doesn't count
        for (int k = 0; k < 40; k++)
        {
            isl.Wheel(strip.CX, strip.CY, -12, true, true); Gap(0.005);
            isl.Wheel(strip.CX, strip.CY, k % 2 == 0 ? 9 : -9, false, true); Gap(0.005);
        }
        Run(0.4); Eq(at -= 3, isl.Tab, "a diagonal swipe left: 480 sideways, three tabs back");
        // the fingers drift down onto the panel as they go: still the tabs, not the list under them
        float panelY = strip.Bottom + 120;
        Pad(step * 0.6f, -1, false, end: false); Pad(step * 1.6f, -1, false, strip.CX, panelY);
        Eq(at += 2, isl.Tab, "a swipe down the pad drifting onto the panel: 2.2 steps of travel, two tabs; the swipe stayed with the tabs");
        // a sideways swipe over the panel moves tabs too
        Pad(step * 1.2f, 1, true, strip.CX, panelY); Eq(at += 1, isl.Tab, "sideways over the panel: one tab");
        // the pill leans toward where the fingers are heading, and settles back once they stop
        float rest = isl.Ux.AnimValue("tab:selx");
        Pad(step * 0.8f, 1, end: false); Run(0.12);
        float leaned = isl.Ux.AnimValue("tab:selx");
        True(leaned > rest + 6, $"mid-swipe the pill leans toward the next tab ({rest:0} -> {leaned:0})");
        Run(0.6);
        Near(rest, isl.Ux.AnimValue("tab:selx"), 1, "and settles back when the fingers stop");
        // the ends hold, and what was pulled past one isn't owed on the way back
        Pad(step * 30, -1); Eq(0, isl.Tab, "a long swipe back: the first tab");
        Pad(step * 3, -1); Eq(0, isl.Tab, "no wrapping round to the last");
        Pad(step * 1.1f, 1); Eq(1, isl.Tab, "and one swipe forward is one tab");
    }
    sealed class ShufflingApps : IPerfSource
    {
        public List<AppUse> Apps = new();
        public bool WantApps { get; set; }
        public PerfSample Read() => new() { Cpu = 0.2, Ram = 0.4, TopCpu = Apps.OrderByDescending(a => a.Cpu).ToList(), TopMemory = Apps.OrderByDescending(a => a.Memory).ToList() };
        public void Dispose() { }
    }

    [Scenario("the System tab's busiest apps hold still under the pointer: as the readings re-sort them, the hovered app keeps its row and its End, its number updating in place; an ended app leaves; a moment after the pointer leaves, they re-sort")]
    public static void SystemAppsHoldUnderPointer()
    {
        var (isl, _, clock) = NewIsland();
        var src = new ShufflingApps();
        const double G = 1 << 30;
        src.Apps = new() { new("Paint Studio", "paintstudio.exe", 0.30, 1 * G, 3, 10), new("Mail", "mail.exe", 0.20, 1 * G, 2, 11),
                           new("Music", "music.exe", 0.10, 1 * G, 2, 12), new("Notes", "notes.exe", 0.05, 1 * G, 1, 13) };
        isl.Svc.Perf = new PerfService(src);
        using var off = new Offscreen(1000, 560);
        void Step(double s) { for (double d = 0; d < s; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        isl.Expand(isl.P.Dashboard.TabIndex("system"));
        Step(2.5);
        var mail = isl.Ux.Find("sys:app:mail.exe");
        True(mail != null, "Mail's row");
        float mailY = mail.Box.CY;
        isl.MouseMove(mail.Box.CX, mail.Box.CY); Step(0.4);
        True(isl.Ux.Find("sys:end:mail.exe") != null, "hovered: its End");
        // Mail gets busiest, Paint Studio drops to the bottom: the list would re-sort under the pointer
        src.Apps[1] = src.Apps[1] with { Cpu = 0.55 };   // over 40%: a line about it would appear above the list src.Apps[0] = src.Apps[0] with { Cpu = 0.01 };
        Step(3);
        Near(mailY, isl.Ux.Find("sys:app:mail.exe").Box.CY, 0.5, "Mail stays where the pointer is, though Mail now takes over 40% (its line waits)");
        True(isl.Ux.Find("sys:end:mail.exe") != null, "and so does its End, through three readings");
        True(isl.P.Dashboard.SysHeldForTest.SequenceEqual(new[] { "paintstudio.exe", "mail.exe", "music.exe", "notes.exe" }), "the order held: " + string.Join(",", isl.P.Dashboard.SysHeldForTest));
        // the pointer moves down to another row and back across the gap between rows: still held
        var music = isl.Ux.Find("sys:app:music.exe").Box;
        for (float y = mailY; y <= music.CY; y += 2) { isl.MouseMove(mail.Box.CX, y); Step(1 / 60.0); }
        True(isl.P.Dashboard.SysHeldForTest.First() == "paintstudio.exe", "moving between rows, nothing re-sorts");
        // an app that's gone leaves
        src.Apps.RemoveAt(2); Step(1.2);
        True(isl.Ux.Find("sys:app:music.exe") == null, "Music, ended, left the list");
        // the pointer leaves: a moment later, the busiest first
        isl.MouseMove(5, 5); Step(1.5);
        True(isl.Ux.Find("sys:app:mail.exe").Box.CY < isl.Ux.Find("sys:app:paintstudio.exe").Box.CY, "after the pointer left, Mail rose above Paint Studio");
        True(DashboardPage.Insights(isl.Svc.Perf.Now).Any(x => x.text.StartsWith("Mail is using")), "and the line about Mail shows");
    }

    [Scenario("scrolling a list never works the controls in it: over a light's tile in a Home grid with more than fits, or a volume slider in the Sound tab, the wheel scrolls the list; only a light takes the wheel at all (a climate or script tile never gets a brightness); with nothing to scroll, the wheel still dims a light")]
    public static void ScrollingListsSkipControls()
    {
        var ids = new List<string> { "light.desk", "climate.lounge", "script.movie_time" };
        for (int k = 0; k < 14; k++) ids.Add($"switch.plug_{k}");
        var (ha, fake, clock, listener) = Ha(ids.ToArray());
        try
        {
            fake.Entity("light.desk", "on", "Desk Lamp", "\"brightness\":128,\"supported_color_modes\":[\"brightness\"]");
            fake.Entity("climate.lounge", "cool", "Lounge AC", "\"hvac_modes\":[\"off\",\"cool\"],\"temperature\":22");
            fake.Entity("script.movie_time", "off", "Movie time", "");
            for (int k = 0; k < 14; k++) fake.Entity($"switch.plug_{k}", "off", $"Plug {k}", "");
            Refresh(ha, clock);
            var (isl, _, iclock) = NewIsland(new Config { HaEntities = ids });
            isl.Svc.Ha = ha;
            isl.Expand(isl.P.Dashboard.TabIndex("home"));
            using var off = new Offscreen(1000, 520);
            void Run(double s) { for (double k = 0; k < s; k += 1 / 60.0) { iclock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            Run(0.8);
            double before = ha.Entities["light.desk"].Brightness;
            var lamp = isl.Ux.Find("ha:light.desk").Box;
            for (int k = 0; k < 3; k++) { isl.Wheel(lamp.CX, lamp.CY, -120, false); Run(0.05); }
            Run(0.6);
            Near(before, ha.Entities["light.desk"].Brightness, 0.001, "the lamp kept its brightness");
            True(isl.Ux.Find("ha:light.desk").Box.CY < lamp.CY - 20, "the grid scrolled instead");
            True(isl.Ux.Find("ha:climate.lounge").Wheel == null && isl.Ux.Find("ha:script.movie_time").Wheel == null, "a climate or script tile doesn't take the wheel");
            for (int i = 0; i < 40 && fake.Calls.Count == 0; i++) Thread.Sleep(5);
            Eq(0, fake.Calls.Count, "nothing sent to Home Assistant: " + string.Join(", ", fake.Calls));
        }
        finally { listener.Stop(); }

        // the Sound tab's sliders, in a list with more than fits
        {
            var (isl, _, clock2) = NewIsland(new Config { Style = "notch" });
            var au = new AudioService();
            for (int i = 0; i < 4; i++) au.Outputs.Add(new OutputDevice { Id = "out" + i, Name = "Speakers " + (i + 1), Default = i == 1, Volume = 0.5f });
            for (int i = 0; i < 6; i++) au.Apps.Add(new AppSession { Key = "app" + i, Name = "App " + (i + 1), Volume = 0.8f, Active = true });
            isl.Svc.Audio = au;
            using var off = new Offscreen(1000, 600);
            void Run(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock2.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            Run(1);
            isl.Expand(isl.P.Dashboard.TabIndex("sound")); Run(1.2);
            var s1 = isl.Ux.Find("outvol:out1").Box;
            isl.Wheel(s1.CX, s1.CY, -120, false); Run(0.3);
            Near(0.5, au.Outputs[1].Volume, 0.001, "the slider under the pointer didn't move");
            True(isl.Ux.Find("outvol:out1").Box.CY < s1.CY - 20, "the list scrolled");
        }
    }
    [Scenario("Tinted's dark wash is dithered before it's rounded to 8 bits: averaged down a column, the shade changes smoothly across the island, with no step where it jumps a whole shade (noise laid over an already-rounded gradient kept its bands)")]
    public static void TintedWashDithered()
    {
        foreach (float scale in new[] { 1f, 1.5f })
        {
            var (isl, _, clock) = NewIsland(new Config { Theme = "tinted" });
            using var off = new Offscreen(1000, 560, scale);
            void Run(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            Run(1);
            int built = off.Canvas.DitherBuildsForTest;
            isl.Expand(isl.P.Dashboard.TabIndex("media")); Run(1.5);
            // remade as the glow drifts (each frame), and seldom for the island's size alone
            True(off.Canvas.DitherBuildsForTest - built <= 92, $"no more than once a frame ({off.Canvas.DitherBuildsForTest - built} in 90 frames)");
            if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir) off.SavePng(Path.Combine(dir, $"tinted-{scale * 100:0}.png"));
            var b = isl.Shape;
            // an empty stretch near the bottom (under "Nothing playing"), 48 rows, between the rounded corners
            int y0 = (int)((b.Bottom - 70) * scale), rows = 48, x0 = (int)((b.X + 60) * scale), x1 = (int)((b.Right - 60) * scale), w = (int)(1000 * scale);
            var avg = new double[x1 - x0];
            var px = off.Pixels(y0 + rows + 1);
            for (int r = 0; r < rows; r++)
            {
                for (int x = x0; x < x1; x++) { int o = ((y0 + r) * w + x) * 4; avg[x - x0] += (px[o] + px[o + 1] + px[o + 2]) / 3.0 / rows; }
            }
            // shown texel for texel: its noise is there on screen (each column's rows differ), not smoothed away
            int varied = 0;
            for (int x = x0; x < x1; x++)
            {
                int first = px[(y0 * w + x) * 4 + 1];
                for (int r = 1; r < rows; r++) if (px[((y0 + r) * w + x) * 4 + 1] != first) { varied++; break; }
            }
            True(varied > (x1 - x0) * 0.8, $"at {scale * 100:0}%: its dither shows on screen ({varied} of {x1 - x0} columns vary down)");
            double span = Math.Abs(avg[^1] - avg[0]);
            True(span > 2, $"and it is a gradient ({span:0.0} shades end to end)");
        }
    }
    [Scenario("the wash's picture averages to the gradient's true shade down every column (dithered before rounding), where rounding alone leaves bands half a shade off; with its colors where the drifting glow puts them, steep and turning back")]
    public static void WashPictureHasNoBands()
    {
        var stops = new (float, Vortice.Mathematics.Color4)[] { (0, Col.Hex(0x3a0d12)), (0.28f, Col.Hex(0x3a0d12)), (0.55f, Col.Hex(0x0d0f2a)), (0.74f, Col.Hex(0x2a0d33)), (1, Col.Hex(0x2a0d33)) };
        const int w = 2048, h = 64;
        double Worst(bool noise)
        {
            var px = Isola.Render.Canvas.DitherPixels(stops, w, h, noise);
            double worst = 0;
            for (int x = 0; x < w; x++)
            {
                var (r, g, b) = Isola.Render.Canvas.GradientAt(stops, x / (float)(w - 1));
                double mr = 0, mg = 0, mb = 0;
                for (int y = 0; y < h; y++) { int o = (y * w + x) * 4; mb += px[o]; mg += px[o + 1]; mr += px[o + 2]; }
                worst = Math.Max(worst, Math.Max(Math.Abs(mr / h - r), Math.Max(Math.Abs(mg / h - g), Math.Abs(mb / h - b))));
            }
            return worst;
        }
        double dithered = Worst(true), rounded = Worst(false);
        True(rounded > 0.45, $"rounded alone, a column is up to {rounded:0.00} of a shade off (the bands)");
        True(dithered < 0.3, $"dithered, every column averages within {dithered:0.00} of a shade of the true gradient");
    }

    [Scenario("the room under the time row only moves what's under it: with it and without it, every tab's controls (Now Playing with lyrics, without, with the visualizer off, a video, two players, nothing playing; Sound, System, Notes, Shelf, Convert, Timer, Controls) sit exactly 6 lower at the same size, and the island is 6 taller")]
    public static void TimeRowRoomShiftsOnly()
    {
        var song = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Test Song", Artist = "Test Band", Album = "Test Album", Duration = 180, Position = 14, Playing = true };
        var video = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Artist = "A channel", Duration = 600, Position = 30, Playing = true };
        var cases = new List<(string name, string tab, Action<Config> cfg, MediaInfo media)>
        {
            ("song with lyrics", "media", c => { }, song),
            ("lyrics off", "media", c => c.Lyrics = false, song),
            ("visualizer off", "media", c => c.MediaWaveform = false, song),
            ("visualizer and lyrics off", "media", c => { c.MediaWaveform = false; c.Lyrics = false; }, song),
            ("a video", "media", c => { }, video),
            ("nothing playing", "media", c => { }, null),
        };
        foreach (var tab in new[] { "sound", "system", "notes", "shelf", "convert", "timer", "controls" }) cases.Add((tab, tab, c => { }, null));
        (List<(string id, Isola.Render.Box box)> zones, float h, float stripBottom) Lay(string tab, Action<Config> setup, MediaInfo m, float gap)
        {
            DashboardPage.StatusGap = gap;
            var cfg = new Config(); setup(cfg);
            var (isl, _, clock) = NewIsland(cfg);
            var lib = new FakeLrcLib { Answer = u => u.Contains("/api/get") ? (HttpStatusCode.OK, Record("Test Song", "Test Band", "Test Album", 180, Lrc, LyricsFile)) : (HttpStatusCode.OK, "[]") };
            isl.Svc.Lyrics = new LyricsService(clock, lib);
            if (m != null) isl.Svc.Media = new FakeMedia(clock) { Current = m };
            if (m != null && cfg.Lyrics) for (int i = 0; i < 200 && isl.Svc.Lyrics.For(m).state == LyricsService.State.Loading; i++) Thread.Sleep(10);
            using var off = new Offscreen(1000, 700);
            void Run(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            Run(0.5);
            isl.Expand(isl.P.Dashboard.TabIndex(tab)); Run(2.5);
            var strip = isl.Ux.Find("tab:wheel").Box;
            return (isl.Ux.LiveForTest.Select(z => (z.Id, z.Box)).ToList(), isl.Shape.H, strip.Bottom);
        }
        var heights = new Dictionary<string, float>();
        try
        {
            foreach (var (name, tab, setup, m) in cases)
            {
                var a = Lay(tab, setup, m, 0);
                var b = Lay(tab, setup, m, 6);
                Near(a.h + 6, b.h, 0.6, $"{name}: the island 6 taller");
                var under = a.zones.Where(z => z.box.Y >= a.stripBottom && !z.id.StartsWith("dash:status")).ToList();
                if (m != null) True(under.Count >= 3, $"{name}: the player's controls under the tabs ({string.Join(", ", under.Select(z => z.id))})");
                heights[name] = b.h;
                foreach (var (id, box) in under)
                {
                    var other = b.zones.FirstOrDefault(z => z.id == id);
                    True(other.id != null, $"{name}: {id} still there");
                    Near(box.Y + 6, other.box.Y, 0.6, $"{name}: {id} 6 lower");
                    Near(box.H, other.box.H, 0.6, $"{name}: {id} the same height");
                    Near(box.W, other.box.W, 0.6, $"{name}: {id} the same width");
                }
            }
            True(heights["song with lyrics"] > heights["lyrics off"] + 40, $"the lyrics were really there ({heights["song with lyrics"]} vs {heights["lyrics off"]})");
        }
        finally { DashboardPage.StatusGap = 6; }
    }
    [Scenario("a scrolling tab row keeps an arrow's room only at an end with tabs beyond it: at the first tab the track hugs it on the left (no empty slot) with an arrow on the right, at the last the other way round, in the middle both")]
    public static void TabTrackEndsHug()
    {
        var cfg = new Config { Theme = "tinted", Calendar = true, CalendarLinks = new() { "https://calendar.example.com/a.ics" }, Mirror = true, Media = true, Weather = true, City = "Lisbon", BluetoothAlerts = true };
        var (isl, _, clock) = NewIsland(cfg);
        using var off = new Offscreen(1000, 420);
        void Run(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        var ids = isl.P.Dashboard.TabIds.Where(id => id != "recent").ToList();
        var search = new Isola.Render.Box(); var bell = new Isola.Render.Box();
        (float left, float right) Gaps()
        {
            // the track's ends: from the buttons' circles, as the row lays it out (TrackGap from each)
            search = isl.Ux.Find("dash:search").Box; bell = isl.Ux.Find("dash:recent").Box;
            float trackL = search.CX + 16 + DashboardPage.TrackGap - DashboardPage.TrackPad, trackR = bell.CX - 16 - DashboardPage.TrackGap + DashboardPage.TrackPad;
            var tabs = ids.Select(id => isl.Ux.Find("tab:" + id)?.Box).Where(b => b != null).Select(b => b.Value).ToList();
            return (tabs.Min(b => b.X) - trackL, trackR - tabs.Max(b => b.Right));
        }
        isl.Expand(isl.P.Dashboard.TabIndex(ids[0])); Run(1.5);
        string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "track-first.png"));
        var (l, r) = Gaps();
        True(l <= DashboardPage.TrackPad + 1, $"at the first tab: it starts at the track's edge, no empty slot ({l:0.0} px)");
        True(isl.Ux.Find("tab:more-left") == null && isl.Ux.Find("tab:more-right") != null, "and only the right arrow");
        isl.Expand(isl.P.Dashboard.TabIndex(ids[^1])); Run(1.5);
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "track-last.png"));
        (l, r) = Gaps();
        True(isl.Ux.Find("tab:more-right") == null && isl.Ux.Find("tab:more-left") != null, "at the last tab: only the left arrow");
        var last = isl.Ux.Find("tab:" + ids[^1]).Box;
        float trackR2 = bell.CX - 16 - DashboardPage.TrackGap + DashboardPage.TrackPad;
        True(trackR2 - last.Right <= DashboardPage.TrackPad + 1, $"and the last tab ends at the track's edge ({trackR2 - last.Right:0.0} px)");
        isl.Expand(isl.P.Dashboard.TabIndex(ids[ids.Count / 2])); Run(1.5);
        True(isl.Ux.Find("tab:more-left") != null && isl.Ux.Find("tab:more-right") != null, "in the middle: both arrows, each in its room");
    }
    [Scenario("on a 12-hour clock the time says AM or PM: in the row along the top of the open island and beside the hover card's big clock (it read a bare 3:00); a 24-hour clock has none")]
    public static void TwelveHourSaysAmPm()
    {
        Eq("3:00 PM", Paint.TimeText(new DateTime(2026, 11, 14, 15, 0, 0), false), "afternoon");
        Eq("9:05 AM", Paint.TimeText(new DateTime(2026, 11, 14, 9, 5, 0), false), "morning");
        Eq("15:00", Paint.TimeText(new DateTime(2026, 11, 14, 15, 0, 0), true), "24-hour: none");
        float RowW(bool h24)
        {
            var (isl, _, clock) = NewIsland(new Config { Use24Hour = h24 });
            using var off = new Offscreen(1000, 560);
            isl.Expand(isl.P.Dashboard.TabIndex("notes"));
            for (int k = 0; k < 60; k++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
            return isl.Ux.Find("dash:status:time").Box.W;
        }
        // "3:00 PM" is wider than "15:00" by the AM or PM's width less a digit's
        float w12 = RowW(false), w24 = RowW(true);
        True(w12 > w24 + 10, $"the open island's time row carries PM ({w12:0} wide, {w24:0} on a 24-hour clock)");

        // the hover card: something light just right of the big digits, on a 12-hour clock only
        int Lit(bool h24)
        {
            var (isl, _, clock) = NewIsland(new Config { Use24Hour = h24 });
            using var off = new Offscreen(1000, 560);
            void Step(double s) { for (double d = 0; d < s; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            Step(0.5);
            isl.SetMode(Mode.Peek, "hover"); Step(1);
            var z = isl.Ux.Find("peek:time").Box;
            if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir) off.SavePng(Path.Combine(dir, h24 ? "glance-24.png" : "glance-12.png"));
            // the digits "3:00" end about 70 px in; PM sits after them on the digits' lower half
            int n = 0;
            for (int x = (int)z.X + 82; x < (int)z.X + 112; x++)
                for (int y = (int)z.Y + 16; y < (int)z.Y + 36; y++)
                    if (off.Pixel(x, y).r > 120) n++;
            return n;
        }
        int lit12 = Lit(false);
        True(lit12 > 20, $"the hover card's clock says PM beside its digits ({lit12} lit pixels there)");
    }
    [Scenario("the battery shows it's on the charger even when it isn't charging (held at a charge limit, or full): green, with a plug beside it, as charging is green with a bolt; on battery, neither")]
    public static void BatteryPluggedShowsIt()
    {
        string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
        (int greenFill, int greenBeside) Look(byte ac, byte flag, string name)
        {
            var (isl, _, clock) = NewIsland();
            isl.Svc.Battery = new BatteryService(new Power { S = new Isola.Native.SYSTEM_POWER_STATUS { ACLineStatus = ac, BatteryFlag = flag, BatteryLifePercent = 83, BatteryLifeTime = ac == 1 ? -1 : 9000 } });
            isl.Svc.Battery.Refresh();
            using var off = new Offscreen(1000, 560);
            isl.Expand(isl.P.Dashboard.TabIndex("notes"));
            for (int k = 0; k < 60; k++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "battery-" + name + ".png"));
            // the battery sits at the row's right end: its body is the last 26 px, what's beside it the 16 before
            var z = isl.Ux.Find("dash:status:battery").Box;
            bool Green((int r, int g, int b) p) => p.g > 120 && p.g > p.r + 50 && p.g > p.b + 30;
            int Count(float x0, float x1) { int n = 0; for (int x = (int)x0; x < (int)x1; x++) for (int y = (int)z.Y; y < (int)z.Bottom; y++) if (Green(off.Pixel(x, y))) n++; return n; }
            float right = z.Right - 2;
            return (Count(right - 26, right), Count(right - 26 - 16, right - 26));
        }
        var onBattery = Look(0, 0, "battery");
        var held = Look(1, 1, "plugged");
        var charging = Look(1, 8, "charging");
        True(onBattery.greenFill == 0 && onBattery.greenBeside == 0, $"on battery: no green ({onBattery})");
        True(held.greenFill > 30, $"held at a charge limit: the level fills green ({held.greenFill} green pixels)");
        True(held.greenBeside > 8, $"and a plug beside it ({held.greenBeside} green pixels)");
        True(charging.greenFill > 30 && charging.greenBeside > 8, $"charging: green, with the bolt ({charging})");
    }
    [Scenario("a reminder ticked off keeps its time and bell, quieter, so it isn't just a crossed-out note; one missed on another day says which day, on its notice and in the list")]
    public static void DoneRemindersKeepTheirTime()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-remind4-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var (isl, _, clock) = NewIsland();
            var notes = new NotesStore(Path.Combine(dir, "notes.json"));
            isl.Svc.Notes = notes;
            var now = clock.Wall;
            notes.Add("buy bread");
            var bread = notes.Items[0];
            var sam = notes.AddReminder(new ReminderAsk("call Sam", now.Date.AddDays(-1).AddHours(17), ""));
            // rows are known by when they were added: apart, as typed ones are
            sam.Created = bread.Created.AddSeconds(1);
            using var off = new Offscreen(1000, 520);
            string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
            void Step(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            isl.Expand(isl.P.Dashboard.TabIndex("notes")); Step(0.6);

            // what's drawn at the right end of a row, where a note's age or a reminder's time goes
            int Ink(Note n)
            {
                var b = isl.Ux.Find("note:" + n.Created.Ticks).Box;
                var px = off.Pixels(520);
                int count = 0;
                for (int y = (int)b.Y + 8; y < b.Bottom - 8; y++)
                    for (int x = (int)b.Right - 130; x < b.Right - 44; x++)
                    { int i = (y * 1000 + x) * 4; if (px[i] + px[i + 1] + px[i + 2] > 200) count++; }
                return count;
            }
            True(Ink(sam) > 60, $"waiting: its time is there ({Ink(sam)})");
            rcDone(sam); notes.MarkDone(bread); Step(0.8);
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "reminder-done.png"));
            True(Ink(sam) > 60, $"done: the time is still there ({Ink(sam)})");
            True(Ink(bread) < 20, $"a note has none ({Ink(bread)})");
            Eq("Done; was due yesterday at 5:00 PM", isl.Ux.Find("note:" + sam.Created.Ticks).Tooltip, "and resting on it says so");
            void rcDone(Note n) => new ReminderClock(notes) { Wall = () => clock.Wall }.Done(n);

            string Missed(DateTime due) => Alerts.Reminder(new Note { Text = "x", Due = due }, now, false, () => { }, () => { }).Subtitle;
            Eq("Missed at 9:00 AM", Missed(now.Date.AddHours(9)), "missed earlier today");
            Eq("Missed yesterday at 5:00 PM", Missed(now.Date.AddDays(-1).AddHours(17)), "the PC was off since yesterday");
            True(Missed(now.Date.AddDays(-3).AddHours(17)).EndsWith(now.Date.AddDays(-3).ToString("ddd, MMM d", System.Globalization.CultureInfo.InvariantCulture) + " at 5:00 PM"), "or for longer: " + Missed(now.Date.AddDays(-3).AddHours(17)));
            Eq("Yesterday 5:00 PM", Reminders.When(now.Date.AddDays(-1).AddHours(17), "", now, false), "and the list says yesterday");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("Reminders (the Notes tab, renamed): a time in what's typed makes it a reminder without \"remind me\", shown on a chip before Enter (\"at 20\" reads 8 PM today) with an x to keep it a plain to-do; so does a day said as when (\"on saturday\", \"tomorrow\"), while a weekday that only names something or a bare number stays a note; clicking off the box takes its caret; the bell gives quick times that wait for words")]
    public static void RemindersReadTimes()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-remind2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var (isl, _, clock) = NewIsland();
            var notes = new NotesStore(Path.Combine(dir, "notes.json"));
            isl.Svc.Notes = notes;
            using var off = new Offscreen(1000, 520);
            string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
            void Step(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            Eq("Reminders", IslandTabs.All.First(tb => tb.Id == "notes").Label, "the tab says what it's for");
            isl.Expand(isl.P.Dashboard.TabIndex("notes")); Step(0.5);
            var dash = isl.P.Dashboard;
            isl.Ux.Find("notes:field").Click();
            void Write(string s) { foreach (char ch in s) dash.OnChar(isl, ch); Step(0.3); }
            void Enter() { dash.OnKey(isl, 0x0D, false, false); Step(0.3); }
            void Clear() { while (dash.NoteTextForTest.Length > 0) dash.OnKey(isl, 0x08, false, false); Step(0.3); }
            var today = clock.Wall.Date;

            Write("stretch at 20");
            True(isl.Ux.Find("notes:chip:off") != null, "a time in it: the chip says it'll be a reminder");
            Eq(today.AddHours(20), dash.NotePending()?.Due, "at 20: 8 PM today");
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "reminders-chip.png"));
            Enter();
            var st = notes.Items.First();
            Eq("stretch", st.Text, "added without its time in the words");
            Eq(today.AddHours(20), st.Due, "due at 8 PM");

            foreach (var plain in new[] { "Monday meeting notes", "buy 2 eggs" })
            {
                Write(plain);
                True(isl.Ux.Find("notes:chip:off") == null, $"'{plain}': no chip");
                Enter();
                Eq(null, notes.Items.First().Due, $"'{plain}' is a plain to-do");
            }

            // a day said as when (the test clock's Saturday, 3 PM): this morning has gone, so next Saturday at 9
            foreach (var (typed, what, due) in new[] {
                ("call sarah on saturday", "call sarah", today.AddDays(7).AddHours(9)),
                ("dentist tomorrow", "dentist", today.AddDays(1).AddHours(9)),
                ("pay rent next friday", "pay rent", today.AddDays(6).AddHours(9)),
                ("book flights on monday at 6pm", "book flights", today.AddDays(2).AddHours(18)) })
            {
                Write(typed);
                True(isl.Ux.Find("notes:chip:off") != null, $"'{typed}': the chip");
                Enter();
                Eq(what, notes.Items.First().Text, $"'{typed}': what");
                Eq(due, notes.Items.First().Due, $"'{typed}': when");
            }

            Write("call Sam at 5");
            Eq(today.AddHours(17), dash.NotePending()?.Due, "at 5 in the afternoon: 5 PM");
            isl.Ux.Find("notes:chip:off").Click(); Step(0.3);
            Eq(null, dash.NotePending(), "the x keeps it a plain to-do");
            Enter();
            Eq("call Sam at 5", notes.Items.First().Text, "added as typed");
            Eq(null, notes.Items.First().Due, "with no time");
            Write("call Sam at 5");
            True(dash.NotePending() != null, "the next one is read afresh");
            isl.Ux.Find("notes:chip:off").Click(); Step(0.3);
            Clear();
            Write("stretch in 10 min");
            True(dash.NotePending() != null, "and so is one typed after erasing a closed one");
            Clear();

            // the bell: quick times; one picked waits for what to be reminded of
            isl.Ux.Find("notes:when").Click(); Step(0.3);
            True(dash.NoteTimesForTest, "the bell shows the quick times");
            var times = isl.Ux.LiveForTest.Where(z => z.Id.StartsWith("notes:at:")).Select(z => z.Id[9..]).ToList();
            True(times.Count is >= 3 and <= 4, $"a few of them: {string.Join(", ", times)}");
            Eq("In 20 min", times[0], "soonest first");
            if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "reminders-times.png"));
            isl.Ux.Find("notes:at:In 1 hour").Click(); Step(0.3);
            False(dash.NoteTimesForTest, "picked: the times close");
            Enter();
            True(dash.NoteHintForTest, "nothing typed: it asks for words instead of adding an empty reminder");
            int before = notes.Items.Count;
            Eq(before, notes.Items.Count, "and adds nothing");
            Write("water the plants");
            Enter();
            Eq("water the plants", notes.Items.First().Text, "the words typed after picking");
            Near((notes.Items.First().Due.Value - clock.Wall).TotalMinutes, 60, 1, "due in an hour");

            // a picked time wins over one in the words, which come off
            isl.Ux.Find("notes:when").Click(); Step(0.3);
            isl.Ux.Find("notes:at:In 20 min").Click(); Step(0.3);
            Write("call Sam at 5");
            Near((dash.NotePending().Due - clock.Wall).TotalMinutes, 20, 1, "the picked time");
            Enter();
            Eq("call Sam", notes.Items.First().Text, "and the words without their time");

            // clicking away from the box takes the caret out: on the list, or in another window
            Clear();
            True(dash.AnyFieldFocused, "typing: the box has the caret");
            var row = isl.Ux.LiveForTest.First(z => z.Id.StartsWith("note:") && !z.Id.EndsWith(":del")).Box;
            isl.MouseDown(row.Right - 60, row.CY + 40 > isl.Shape.Bottom ? row.CY : row.CY + 40); isl.MouseUp(row.Right - 60, row.CY + 40 > isl.Shape.Bottom ? row.CY : row.CY + 40); Step(0.3);
            False(dash.AnyFieldFocused, "a click on the island off the box: no caret");
            dash.OnChar(isl, 'x'); Step(0.1);
            Eq("", dash.NoteTextForTest, "and typing no longer goes into it");
            var fld = isl.Ux.Find("notes:field").Box;
            isl.MouseDown(fld.X + 60, fld.CY); isl.MouseUp(fld.X + 60, fld.CY); Step(0.3);
            True(dash.AnyFieldFocused, "a click in the box: the caret again");
            Write("call Sam at 5");
            var x = isl.Ux.Find("notes:chip:off").Box;
            isl.MouseDown(x.CX, x.CY); isl.MouseUp(x.CX, x.CY); Step(0.3);
            True(dash.AnyFieldFocused, "the chip's x is part of the box: still typing");
            Clear();
            isl.KeyboardLost(); Step(0.3);
            False(dash.AnyFieldFocused, "another window clicked: no caret either");
            isl.Expand(isl.P.Dashboard.TabIndex("notes")); Step(0.5);   // (not hovered, the island closed)
            isl.Ux.Find("notes:field").Click(); Step(0.3);

            // "remind me" still works, and without a time still says what's missing
            Write("remind me to call Sam");
            Enter();
            True(dash.NoteHintForTest, "remind me without a time: the hint");
            Eq("remind me to call Sam", dash.NoteTextForTest, "the text stays to add the time to");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
    [Scenario("reminders read dates the way people write them: dec 20, December 3rd, 5 jan (next year once gone), the 20th of November, the 1st, 12/20 or 20/12 as Windows orders dates, 2027-04-15, in 3 days, in 2 weeks, next week, next month, at 5.30; and leave alone what isn't one: 1/2 cup, version 3.14, Feb 30, a date already gone")]
    public static void RemindersReadDates()
    {
        var now = new DateTime(2026, 11, 14, 15, 0, 0);   // a Saturday afternoon
        bool was = Reminders.DayFirst;
        try
        {
            Reminders.DayFirst = false;
            foreach (var (text, what, due) in new[] {
                ("call mom on dec 20", "call mom", new DateTime(2026, 12, 20, 9, 0, 0)),
                ("dentist December 3rd at 4", "dentist", new DateTime(2026, 12, 3, 16, 0, 0)),
                ("renew passport 5 jan", "renew passport", new DateTime(2027, 1, 5, 9, 0, 0)),
                ("party on the 20th of November at 8pm", "party", new DateTime(2026, 11, 20, 20, 0, 0)),
                ("pay rent on the 1st", "pay rent", new DateTime(2026, 12, 1, 9, 0, 0)),
                ("lunch the 14th at noon", "lunch", new DateTime(2026, 12, 14, 12, 0, 0)),
                ("submit report 12/20", "submit report", new DateTime(2026, 12, 20, 9, 0, 0)),
                ("taxes 2027-04-15", "taxes", new DateTime(2027, 4, 15, 9, 0, 0)),
                ("taxes on 4/15/2027 at 10am", "taxes", new DateTime(2027, 4, 15, 10, 0, 0)),
                ("call the bank on 12/5", "call the bank", new DateTime(2026, 12, 5, 9, 0, 0)),
                ("water plants in 3 days", "water plants", new DateTime(2026, 11, 17, 9, 0, 0)),
                ("follow up in 2 weeks", "follow up", new DateTime(2026, 11, 28, 9, 0, 0)),
                ("dentist next week", "dentist", new DateTime(2026, 11, 16, 9, 0, 0)),
                ("review budget next month", "review budget", new DateTime(2026, 12, 1, 9, 0, 0)),
                ("meet Ana at 5.30", "meet Ana", new DateTime(2026, 11, 14, 17, 30, 0)),
            })
            {
                True(Reminders.Sounds(text), $"'{text}' sounds like a reminder");
                var r = Reminders.Parse(text, now);
                True(r != null, $"'{text}' is read");
                Eq(what, r.What, $"'{text}': what");
                Eq(due, r.Due, $"'{text}': when");
            }
            Reminders.DayFirst = true;
            Eq(new DateTime(2026, 12, 20, 9, 0, 0), Reminders.Parse("submit report 20/12", now)?.Due, "days first where Windows writes them so");
            Eq(new DateTime(2026, 12, 20, 9, 0, 0), Reminders.Parse("submit report 12/20", now)?.Due, "and 12/20 still, the only way it's a date");
            Reminders.DayFirst = false;
            foreach (var plain in new[] { "1/2 cup flour", "read version 3.14 notes", "Feb 30 trivia", "Monday meeting notes", "buy 2 eggs" })
                False(Reminders.Sounds(plain), $"'{plain}' stays a note");
            Eq(null, Reminders.Parse("event 2020-01-01", now), "a date already gone: no reminder");
            Eq("Jan 5, 2027 9:00 AM", Reminders.When(new DateTime(2027, 1, 5, 9, 0, 0), "", now, false), "another year says so");
        }
        finally { Reminders.DayFirst = was; }
    }
    [Scenario("an hour or day of the weather opened up: what it is and how it compares with now, a curve of the hours (or days, with lows) around it with any other a click away, arrows stepping through them, and its readings as tiles with meters for rain, humidity and UV")]
    public static void WeatherDetailExpanded()
    {
        var (isl, _, clock) = NewIsland(new Config { City = "Springfield" });
        var start = clock.Wall.Date.AddHours(clock.Wall.Hour);
        var w = new WeatherNow { Temp = 23, High = 24, Low = 20, Condition = "Partly cloudy", Icon = "partly-day", Humidity = 40, Wind = 17, WindUnit = "km/h", Location = "Home", Source = "Open-Meteo", Updated = DateTime.Now,
            Sunrise = clock.Wall.Date.AddHours(6.5), Sunset = clock.Wall.Date.AddHours(17) };
        double[] temps = { 23, 23, 22, 21, 20, 19, 18, 18, 17, 17, 16, 16 };
        for (int h = 0; h < 12; h++)
            w.Hourly.Add(new Forecast { At = start.AddHours(h), Label = start.AddHours(h).ToString("htt", System.Globalization.CultureInfo.InvariantCulture).ToLowerInvariant(), Condition = h < 4 ? "Partly cloudy" : "Cloudy", Icon = h < 3 ? "partly-day" : "cloud",
                Temp = temps[h], FeelsLike = temps[h] - 1, Precip = h * 7, PrecipAmount = h > 6 ? 0.4 : 0, Humidity = 40 + h * 3, Wind = 14, Uv = Math.Max(0, 4 - h) });
        for (int d = 0; d < 7; d++)
            w.Daily.Add(new Forecast { At = clock.Wall.Date.AddDays(d), Label = d == 0 ? "Today" : clock.Wall.Date.AddDays(d).ToString("ddd"), Condition = "Sunny", Icon = "sun", Temp = 24 + d % 3, Low = 15 + d % 2, Precip = d * 10, Uv = 5 + d % 3, Humidity = 50 });
        isl.Svc.Weather = new WeatherService(clock, null) { Now = w };
        using var off = new Offscreen(1000, 700);
        string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
        void Run(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        isl.Expand(isl.P.Dashboard.TabIndex("weather")); Run(1.5);
        var dash = isl.P.Dashboard;
        float shut = isl.Shape.H;
        isl.Ux.Find("wx:f3").Click(); Run(1);
        Eq(3, dash.WxDetailForTest, "the hour opened");
        True(isl.Shape.H > shut + 90, $"the island grows to show it ({shut:0} to {isl.Shape.H:0})");
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "wx-hour.png"));
        var pts = isl.Ux.LiveForTest.Where(z => z.Id.StartsWith("wx:pt:")).Select(z => int.Parse(z.Id[6..])).OrderBy(k => k).ToList();
        Eq(6, pts.Count, $"six hours around it on the curve ({string.Join(",", pts)})");
        False(pts.Contains(3), "the open one is marked, not a button");
        isl.Ux.Find("wx:next").Click(); Run(0.6);
        Eq(4, dash.WxDetailForTest, "the arrow steps to the next hour");
        isl.Ux.Find("wx:pt:1").Click(); Run(0.6);
        Eq(1, dash.WxDetailForTest, "a point on the curve opens that hour");
        isl.Ux.Find("wx:pt:0").Click(); Run(0.6);
        Eq(0, dash.WxDetailForTest, "the first hour");
        True(isl.Ux.Find("wx:prev") == null && isl.Ux.Find("wx:next") != null, "at the first: no step back, only on");
        isl.Ux.Find("wx:close").Click(); Run(0.05);
        Eq(-1, dash.WxDetailForTest, "closed");
        True(dash.WxLeavingForTest is > 0.2f and < 0.95f, $"and on its way out, fading as it shrinks (at {dash.WxLeavingForTest:0.00} after 50 ms), not gone in a frame");
        True(isl.Ux.Find("wx:close")?.Click == null, "taking no clicks as it goes");
        Run(0.25);
        Eq(0f, dash.WxLeavingForTest, "gone in well under a quarter second (quicker than it came)");
        Run(0.5);
        Near(shut, isl.Shape.H, 1, "and the island back to its size");
        isl.Ux.Find("wx:days").Click(); Run(0.6);
        isl.Ux.Find("wx:f0").Click(); Run(1);
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "wx-day.png"));
        Eq(0, dash.WxDetailForTest, "today opened");
        Eq("Moderate", DashboardPage.UvWord(5), "UV in words");
    }
    [Scenario("Focus when Windows won't let Isola start it (its Focus interface answers apps it hasn't unlocked \"access denied\"): the tile opens Windows' Focus page instead of doing nothing, says so from then on, and goes straight there next time; a Focus that starts works as before")]
    public static void FocusFallsBackToSettings()
    {
        var sw = new QuickSwitches();
        var opened = new List<string>(); int calls = 0;
        sw.Open = opened.Add;
        sw.FocusCall = on => { calls++; throw new UnauthorizedAccessException("Access is denied."); };
        sw.SetFocus(true);
        Eq(1, calls, "it tries Windows first");
        Eq(QuickSwitches.FocusPage, opened.LastOrDefault(), "denied: Windows' Focus page opens");
        True(sw.FocusOpens, "and the tile knows it opens Settings now");
        sw.SetFocus(true);
        Eq(1, calls, "the next press doesn't try again");
        Eq(2, opened.Count, "it goes straight to the page");

        var ok = new QuickSwitches(); var opened2 = new List<string>(); bool? started = null;
        ok.Open = opened2.Add; ok.FocusCall = on => started = on;
        ok.SetFocus(true);
        Eq(true, started, "allowed: Focus starts");
        Eq(0, opened2.Count, "with no page opened");
        False(ok.FocusOpens, "and the tile stays a switch");

        // the tile says it
        var (isl, _, clock) = NewIsland(new Config());
        var fake = new FakeSwitches();
        isl.Svc.Switches = fake;
        using var off = new Offscreen(1000, 560);
        isl.Expand(isl.P.Dashboard.TabIndex("controls"));
        for (int k = 0; k < 60; k++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
        True(isl.Ux.Find("ctl:focus")?.Tooltip?.StartsWith("Windows' Focus") == true, "a switch while Windows lets it be");
    }
    [Scenario("night light from the island: the record Windows keeps is written with its on flag and a fresh stamp, read back as on or off (a record never written is off), and the Controls tile switches it; the Store version, which can't write it, opens its settings page")]
    public static void NightLightSwitches()
    {
        var at = new DateTimeOffset(2026, 12, 14, 16, 45, 0, TimeSpan.Zero);
        var on = QuickSwitches.NightLightRecord(true, at);
        var off = QuickSwitches.NightLightRecord(false, at);
        Eq(43, on.Length, "on: 43 bytes, as Windows writes it");
        Eq(41, off.Length, "off: 41");
        Eq((byte)0x15, on[18], "the inner record's length says on");
        Eq((byte)0x13, off[18], "and off");
        Eq(true, QuickSwitches.NightLightFrom(on), "read back: on");
        Eq(false, QuickSwitches.NightLightFrom(off), "read back: off");
        Eq(false, QuickSwitches.NightLightFrom(new byte[] { 0x43, 0x42, 0x01, 0x00, 0x0A, 0x02, 0x01, 0x00, 0x2A, 0x2A, 0x00, 0x00, 0x00 }), "never turned on: off");
        // one as Windows left it on a laptop after it was turned off
        var windowsOff = Convert.FromHexString("434201000A0201002A0681E6FFD8062A2B0E1343420100D00A02C614E6FCB4A6A734000000000000000000".Substring(0, 82));
        Eq(false, QuickSwitches.NightLightFrom(windowsOff), "Windows' own off record");
        Eq(null, QuickSwitches.NightLightFrom(new byte[] { 1, 2, 3 }), "something else: unknown");

        var (isl, _, clock) = NewIsland(new Config());
        var sw = new FakeSwitches();
        isl.Svc.Switches = sw;
        using var offs = new Offscreen(1000, 560);
        void Run(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); offs.Draw(c => isl.Render(c)); } }
        sw.NightLightCan(false);
        isl.Expand(isl.P.Dashboard.TabIndex("controls")); Run(1);
        isl.Ux.Find("ctl:night").Click(); Run(0.3);
        Eq("night True", sw.Asked.LastOrDefault(), "the tile turns it on");
        Eq(true, sw.NightLightOn, "and shows it on");
        if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir) offs.SavePng(Path.Combine(dir, "controls-night.png"));
        isl.Ux.Find("ctl:night").Click(); Run(0.3);
        Eq("night False", sw.Asked.LastOrDefault(), "and off again");
        sw.NightLightCan(null); Run(0.3);
        isl.Ux.Find("ctl:night").Click(); Run(0.3);
        Eq("night True", sw.Asked.LastOrDefault(), "where it can't be set, the same press goes to Windows (which opens the settings page)");

        // the real switches, where the record can't be written: the page
        var real = new QuickSwitches(); var opened = new List<string>();
        real.Open = opened.Add;
        real.SetNightLight(true);
        Eq("ms-settings:nightlight", opened.LastOrDefault(), "unknown (as in the Store version): its settings page");
    }
    [Scenario("text and icons on a solid color pick their ink from how light it is: a light accent from a video gets dark ink on the Controls tiles (white washed out on it), a dark one keeps white, as do the island's own dark surfaces; a selected pill's label follows its fill")]
    public static void InkFollowsTheFill()
    {
        Eq(Col.White, Col.InkOn(Col.Black), "black: white ink");
        Eq(Col.White, Col.InkOn(Col.Hex(0x1d3a8a)), "a deep blue: white");
        True(Col.Luma(Col.InkOn(Col.Hex(0x22ccff))) < 0.02f, "a light cyan: dark ink");
        True(Col.Luma(Col.InkOn(Col.Hex(0xffd60a))) < 0.02f, "yellow: dark");
        True(Col.Luma(Col.InkOn(Col.White, 0.9f)) < 0.02f, "a white pill, selected: dark");
        Eq(Col.White, Col.InkOn(Col.Hex(0xff3b30), 0.9f), "a red one: white");
        var cyanInk = Col.InkOn(Col.Hex(0x22ccff));
        True(cyanInk.B > cyanInk.R, "the dark ink is a shade of the fill's own hue, not plain black");

        var (isl, _, clock) = NewIsland(new Config());
        var media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Video", SessionId = "v", Title = "A clip", Playing = true, Palette = new[] { Col.Hex(0x22ccff) } } };
        isl.Svc.Media = media;
        isl.Svc.Switches = new FakeSwitches();
        using var off = new Offscreen(1000, 560);
        isl.Expand(isl.P.Dashboard.TabIndex("controls"));
        for (int k = 0; k < 90; k++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
        if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir) off.SavePng(Path.Combine(dir, "controls-light-accent.png"));
        var px = off.Pixels(560);
        (float darkest, float lightest) Range(string id)
        {
            var tile = isl.Ux.Find(id).Box;
            float darkest = 1, lightest = 0;
            for (int y = (int)tile.Y + 8; y < (int)tile.Bottom - 8; y++)
                for (int x = (int)tile.X + 8; x < (int)tile.Right - 8; x++)
                {
                    int o = (y * 1000 + x) * 4;
                    float L = Col.Luma(new Vortice.Mathematics.Color4(px[o + 2] / 255f, px[o + 1] / 255f, px[o] / 255f, 1));
                    darkest = Math.Min(darkest, L); lightest = Math.Max(lightest, L);
                }
            return (darkest, lightest);
        }
        float fill = Col.Luma(Paint.Accent(isl));
        True(fill > 0.35f, $"the accent from the video is light ({fill:0.00})");
        var on = Range("ctl:wifi");
        True(on.darkest < 0.05f, $"on it, the Wi-Fi tile's words are dark (darkest {on.darkest:0.00})");
        var offTile = Range("ctl:focus");
        True(offTile.lightest > 0.8f && offTile.darkest < 0.05f, $"a tile that's off, dark, keeps white words (lightest {offTile.lightest:0.00})");
    }
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern bool QueryThreadCycleTime(nint thread, out ulong cycles);
    /// <summary>How fast that counter runs: the most it moved in a millisecond of doing nothing but looking at the clock.</summary>
    static double CyclesPerMs()
    {
        double best = 0;
        for (int i = 0; i < 20; i++)
        {
            QueryThreadCycleTime(-2, out ulong a); var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.Elapsed.TotalMilliseconds < 1) { }
            double t = sw.Elapsed.TotalMilliseconds; QueryThreadCycleTime(-2, out ulong b);
            best = Math.Max(best, (b - a) / t);
        }
        return best;
    }

    [Scenario("every theme's colors drift: Aurora's and Sea glass's pools, Halo's rim, the line along Tinted's and Graphite's lower edge, and Tinted's wash across the whole island (its dithered picture refilled at every frame, so it moves as smoothly as the rest: remade ten times a second against 15 frames, it moved on two frames in three and looked jumpy; and cheaply); with Glow drift off or Reduce motion on, all of them hold still; Ink has no color to move")]
    public static void GlowsDriftEveryTheme()
    {
        foreach (var theme in new[] { "aurora", "glass", "halo", "tinted", "graphite", "ink" })
            foreach (var (mode, drift, reduce) in new[] { ("drifting", true, false), ("drift off", false, false), ("reduce motion", true, true) })
            {
                var (isl, _, clock) = NewIsland(new Config { Theme = theme, IdleFace = "none", GlowColors = "aurora", GlowDrift = drift, ReduceMotion = reduce });
                using var off = new Offscreen(1000, 200);
                void Run(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
                Run(3);
                var a = off.Pixels(200);
                int built = off.Canvas.DitherBuildsForTest;
                Run(6);
                var b = off.Pixels(200);
                int moved = 0;
                for (int k = 0; k < a.Length; k++) if (Math.Abs(a[k] - b[k]) > 3) moved++;
                bool still = !drift || reduce || theme == "ink";
                if (still) Eq(0, moved, $"{theme}, {mode}: it holds still");
                else True(moved > 200, $"{theme}, {mode}: its colors move ({moved} values changed in 6 s)");
                if (theme == "tinted")
                {
                    int remade = off.Canvas.DitherBuildsForTest - built;
                    if (still) Eq(0, remade, $"tinted, {mode}: the wash isn't remade");
                    else True(remade >= 170 && remade <= 180, $"tinted, drifting: the wash follows the drift at every frame ({remade} of 180 frames in 6 s)");
                }
            }

        // what remaking the wash costs
        using (var off = new Offscreen(400, 60))
        {
            // the processor time this thread used, and the quickest of a few goes: time on the clock also counts every
            // moment a busy machine (the suite in parallel, a build server) gave to something else
            int n = 40; double ms = double.MaxValue, cyclesPerMs = CyclesPerMs();
            for (int round = 0; round < 8 && ms >= 0.5; round++)
            {
                QueryThreadCycleTime(-2, out ulong c0);
                off.Draw(c => { for (int k = 0; k < n; k++) c.DitheredLinearX(new Isola.Render.Box(0, 0, 400, 60), (0, Col.Hex(0x101820)), (0.2f + k * 0.001f, Col.Hex(0x101820)), (0.5f, Col.Hex(0x0c1a10)), (0.8f, Col.Hex(0x1a1020)), (1, Col.Hex(0x1a1020))); });
                QueryThreadCycleTime(-2, out ulong c1); ms = Math.Min(ms, (c1 - c0) / cyclesPerMs / n);
            }
            Console.WriteLine($"    the Tinted wash: {ms:0.00} ms to remake, {ms * 30:0.0} ms a second at 30 frames a second");
            True(ms < 1, $"remaking it is cheap ({ms:0.00} ms)");
        }
    }
    [Scenario("Drift speed and Drift distance: the drift runs at the chosen pace, the colors go as far as chosen and stay apart, and a faster drift asks for a few more frames (30 a second, up to 60), never more; Reduce motion and Glow drift off still hold it still at any speed; a hand-edited value is brought into range")]
    public static void DriftSpeedAndDistance()
    {
        // the pace: the drift clock runs that many times faster, and the picture moves more for it
        foreach (var speed in new[] { 0.25, 1.0, 3.0 })
        {
            var (isl, _, clock) = NewIsland(new Config { Theme = "aurora", IdleFace = "none", GlowColors = "aurora", GlowDriftSpeed = speed });
            using var off = new Offscreen(1000, 200);
            double from = isl.DriftClockForTest;
            for (int k = 0; k < 120; k++) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); }
            Near(4 * speed, isl.DriftClockForTest - from, 0.05 * speed, $"at {speed}×, 4 s of drift is {4 * speed:0.#} s of the usual");
            double every = isl.AmbientInterval;
            double want = 1 / (30 * Math.Clamp(speed, 1, 2));
            Near(want, every, 0.001, $"at {speed}×, a frame every {want * 1000:0} ms");
            True(every >= 1 / 60.0 - 1e-6, "never more than 60 frames a second");
        }
        foreach (var (reduce, drift) in new[] { (true, true), (false, false) })
        {
            var (isl, _, clock) = NewIsland(new Config { Theme = "tinted", IdleFace = "none" /* a blink asks for a frame too */, GlowColors = "aurora", GlowDriftSpeed = 3, ReduceMotion = reduce, GlowDrift = drift });
            using var off = new Offscreen(1000, 200);
            double from = isl.DriftClockForTest;
            for (double k = 0; k < 2; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); }
            Eq(from, isl.DriftClockForTest, reduce ? "Reduce motion at 3×: still" : "drift off at 3×: still");
            True(isl.AmbientInterval == 0 || isl.AmbientInterval >= 0.5, "and no frames asked for to drift");
        }

        // the distance: each color's swing scales with it, and the edge's colors stay apart and inside at any of them
        foreach (var range in new[] { 0.5f, 1f, 1.5f })
        {
            float[] lo = { 9, 9, 9 }, hi = { -9, -9, -9 };
            float[] prev = null;
            for (double now = 0; now < 600; now += 0.05)
            {
                var xs = Isola.Island.Island.BlobX(now, range);
                for (int i = 0; i < 3; i++) { lo[i] = Math.Min(lo[i], xs[i]); hi[i] = Math.Max(hi[i], xs[i]); }
                var st = Isola.Island.Island.EdgeStops(xs);
                float gap = Isola.Island.Island.EdgeGap - 0.001f;
                True(st[1] - st[0] >= gap && st[2] - st[1] >= gap, $"at {range}×, {now:0.0} s: the edge's colors stay apart");
                True(st[0] > 0 && st[2] < 1, $"at {range}×: inside the line");
                if (prev != null) for (int k = 0; k < 3; k++) True(Math.Abs(st[k] - prev[k]) < 0.02f * Math.Max(1, range), $"at {range}×: stop {k} jumped at {now:0.0} s");
                prev = st;
            }
            Near(2 * 0.24 * range, hi[1] - lo[1], 0.01, $"at {range}×: the middle color swings {(hi[1] - lo[1]) * 100:0}% of the width");
        }

        // and the island draws with it: the same moment at two distances is a different picture (the pools, the edge,
        // Tinted's wash)
        foreach (var theme in new[] { "aurora", "tinted" })
        {
            byte[] At(double range)
            {
                var (isl, _, clock) = NewIsland(new Config { Theme = theme, IdleFace = "none", GlowColors = "aurora", GlowDriftRange = range });
                using var off = new Offscreen(1000, 200);
                for (int k = 0; k < 90; k++) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); }
                return off.Pixels(200);
            }
            var near = At(0.5); var far = At(1.5);
            int differ = 0;
            for (int k = 0; k < near.Length; k++) if (Math.Abs(near[k] - far[k]) > 3) differ++;
            True(differ > 200, $"{theme}: the distance changes where its colors are ({differ} values differ)");
        }

        // hand-edited
        var odd = new Config { GlowDriftSpeed = 50, GlowDriftRange = double.NaN }; odd.Normalize();
        Eq((3.0, 1.0), (odd.GlowDriftSpeed, odd.GlowDriftRange), "out of range: brought back in");
    }

    [Scenario("the glow rows in Settings are live where they change something and greyed out (taking no click) where they can't: no colors under Ink (Glow colors, the accents too, stays live with the rim off), drift with the rim off outside Tinted, Glow drift's speed and distance with drift off, all of drift with Reduce motion; Tinted's wash uses the colors and their drift with the rim off, so they stay live there")]
    public static void GlowRowsWhereTheyApply()
    {
        using var rig = new SettingsRig(new Hub(), new Config { Style = "notch" });
        rig.W.GoTo("Appearance"); rig.Frames(10);
        var ux = rig.W.UxForTest; var w = rig.W.WorkForTest;
        bool Live(string id) => ux.Find(id) is { } z && (z.Click != null || z.Drag != null);
        void Check(string what, bool colors, bool drift, bool pace)
        {
            rig.Frames(5);
            Eq(colors, Live("seg:glowc0"), $"{what}: Glow colors {(colors ? "live" : "greyed out")}");
            Eq(drift, Live("t:glowdrift"), $"{what}: Glow drift {(drift ? "live" : "greyed out")}");
            Eq(pace, Live("s:driftspeed"), $"{what}: Drift speed {(pace ? "live" : "greyed out")}");
            Eq(pace, Live("s:driftrange"), $"{what}: Drift distance {(pace ? "live" : "greyed out")}");
        }
        Check("by default", true, true, true);
        rig.ScrollShot(ux.Find("t:glowdrift").Box.Y - 300, "settings-glow");
        w.GlowDrift = false; Check("drift off", true, true, false);
        w.GlowDrift = true; w.ReduceMotion = true; Check("Reduce motion", true, false, false);
        w.ReduceMotion = false; w.Glow = false; Check("rim off, Aurora (the colors still the accents')", true, false, false);
        w.Theme = "tinted"; Check("rim off, Tinted", true, true, true);
        w.Theme = "ink"; w.Glow = true; Check("Ink", false, false, false);
        w.Theme = "aurora"; Check("back to Aurora", true, true, true);

        // dragging the speed: the island shows it as it goes, and lets go to keep it
        int previews = rig.Previews;
        var s = ux.Find("s:driftspeed");
        s.Drag(s.Box.X + s.Box.W * 0.9f, s.Box.CY, false); rig.Frames(2);
        True(rig.Previews > previews, "the island previews the speed while it's dragged");
        s.Drag(s.Box.X + s.Box.W * 0.9f, s.Box.CY, true); rig.Frames(2);
        True(rig.Cfg.GlowDriftSpeed > 2.4, $"let go near the right: kept ({rig.Cfg.GlowDriftSpeed}×)");
    }

    [Scenario("the theme colors the whole island, not just its body: under Ink every tab is grey (the song's controls, the System tab's readings, Home Assistant's tiles, Controls), only the alert red left to say something's wrong (a button like Clear all goes grey; a lit tile's small text stays readable); under the others, the island's accents are the glow's colors (the song's under Auto, the chosen ones otherwise)")]
    public static void ThemesColorTheIsland()
    {
        // the canvas's greys: the same lightness, the alert red kept
        using (var o = new Offscreen(10, 10))
        {
            o.Canvas.Mono = true;
            var blue = o.Canvas.Tone(Col.Hex(0x2f6bff));
            True(Math.Abs(blue.R - blue.G) < 1e-4 && Math.Abs(blue.G - blue.B) < 1e-4, "a blue becomes a grey");
            Near(Col.Luma(Col.Hex(0x2f6bff)), Col.Luma(blue), 0.002, "as light as it was");
            var half = new Vortice.Mathematics.Color4(1, 0x45 / 255f, 0x3a / 255f, 0.5f);
            Eq(half, o.Canvas.Tone(half), "the alert red stays");
            o.Canvas.Mono = false;
            Eq(Col.Hex(0x2f6bff), o.Canvas.Tone(Col.Hex(0x2f6bff)), "off, colors pass");
        }

        var (ha, fake, _, listener) = Ha("light.desk", "climate.ac", "switch.fan");
        try
        {
            fake.Entity("light.desk", "on", "Desk lamp", "\"brightness\":200,\"rgb_color\":[255,140,0]");
            fake.Entity("climate.ac", "cool", "Air conditioner", "\"current_temperature\":24,\"temperature\":22");
            fake.Entity("switch.fan", "on", "Fan");
            ha.RefreshAsync().Wait();
            const double G = 1 << 30;
            var tabs = new[] { "media", "sound", "home", "system", "controls", "weather", "timer", "notes", "calendar", "shelf", "clipboard" };
            int Colored(string theme, string tab, out int seen)
            {
                var (isl, _, clock) = NewIsland(new Config { Theme = theme, GlowColors = "auto", HaEntities = new() { "light.desk", "climate.ac", "switch.fan" } });
                isl.Svc.Media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Player", SessionId = "p", Title = "A song", Artist = "A band", Playing = true, Duration = 200, Position = 60, Palette = new[] { Col.Hex(0xff8a00), Col.Hex(0x22ccff), Col.Hex(0x8b5cf6) } } };
                isl.Svc.Switches = new FakeSwitches();
                isl.Svc.Ha = ha;
                var src = new ShufflingApps();
                src.Apps = new() { new("Paint Studio", "paintstudio.exe", 0.30, 1 * G, 3, 10), new("Mail", "mail.exe", 0.20, 1 * G, 2, 11) };
                isl.Svc.Perf = new PerfService(src);
                var cb = new ClipboardHistory(); cb.Showcase(new[] { new ClipItem { Id = "c1", Kind = "text", Text = "12 Elm Road", At = DateTime.Now.AddMinutes(-2) } });
                isl.Svc.Clipboard = cb;
                using var off = new Offscreen(1000, 560);
                int idx = isl.P.Dashboard.TabIndex(tab);
                isl.Expand(idx);
                for (int k = 0; k < 120; k++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
                seen = isl.P.Dashboard.CurrentIdForTest == tab ? 1 : 0;
                if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir && (tab is "media" or "system" or "home" or "controls")) off.SavePng(Path.Combine(dir, $"theme-{theme}-{tab}.png"));
                var px = off.Pixels(560);
                if (theme == "ink" && seen == 1 && tab == "clipboard")
                {
                    // clearing it is a choice in a menu, not a warning: grey like the rest
                    isl.Ux.Find("clip:more").Click();
                    for (int k = 0; k < 30; k++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
                    px = off.Pixels(560);
                    var box = isl.Ux.Find("menu:0").Box;
                    int red = 0;
                    for (int y = (int)box.Y; y < (int)box.Bottom; y++)
                        for (int x = (int)box.X; x < (int)box.Right; x++) { int o = (y * 1000 + x) * 4; if (px[o + 2] > px[o + 1] + 10) red++; }
                    Eq(0, red, "Ink, Clipboard: Clear the history is grey");
                }
                if (theme == "ink" && seen == 1 && tab == "home")
                {
                    // a lit tile's state line reads against it
                    var box = isl.Ux.Find("ha:switch.fan").Box;
                    float light = 0, dark = 1;
                    for (int y = (int)box.Bottom - 26; y < (int)box.Bottom - 12; y++)
                        for (int x = (int)box.X + 10; x < (int)box.CX; x++)
                        {
                            int o = (y * 1000 + x) * 4;
                            float L = Col.Luma(new Vortice.Mathematics.Color4(px[o + 2] / 255f, px[o + 1] / 255f, px[o] / 255f, 1));
                            light = Math.Max(light, L); dark = Math.Min(dark, L);
                        }
                    float ratio = (light + 0.05f) / (dark + 0.05f);
                    True(ratio >= 4.5f, $"Ink, Home: the lit Fan tile's state line has contrast {ratio:0.0}:1 (4.5 needed)");
                }
                int colored = 0;
                for (int o = 0; o < px.Length; o += 4)
                {
                    int b = px[o], g = px[o + 1], r = px[o + 2];
                    if (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) <= 10) continue;
                    if (r > g + 10 && Math.Abs(g - b) <= 16) continue;   // the alert red, and its edges
                    colored++;
                }
                return colored;
            }
            int shown = 0;
            foreach (var tab in tabs)
            {
                int ink = Colored("ink", tab, out int seen);
                if (seen == 0) continue;
                shown++;
                Eq(0, ink, $"Ink, the {tab} tab: no color left");
                if (tab is "media" or "system" or "home" or "controls")
                {
                    int aurora = Colored("aurora", tab, out _);
                    True(aurora > 300, $"Aurora, the {tab} tab: it has color to take away ({aurora} colored values)");
                }
            }
            True(shown >= 6, $"the tabs were there to look at ({shown})");
        }
        finally { listener.Stop(); }

        // the accents follow the theme's colors
        var (i2, _, c2) = NewIsland(new Config { Theme = "aurora", GlowColors = "auto" });
        i2.Svc.Media = new FakeMedia(c2) { Current = new MediaInfo { AppName = "Player", SessionId = "p", Title = "A song", Playing = true, Palette = new[] { Col.Hex(0xff8a00) } } };
        Eq(Col.Legible(Col.Hex(0xff8a00)), Isola.Island.Paint.Accent(i2), "Auto: the song's color");
        foreach (var preset in new[] { "ocean", "sunset", "aurora", "mono" })
        {
            i2.Cfg.GlowColors = preset;
            Eq(Col.Legible(Isola.Island.Island.PaletteFor(preset)[0]), Isola.Island.Paint.Accent(i2), $"{preset}: the glow's own color, not the song's");
        }
        i2.Cfg.GlowColors = "custom"; i2.Cfg.GlowCustom = new() { "#E0457B", "#123456", "#654321" };
        Eq(Col.Legible(Col.Hex(0xe0457b)), Isola.Island.Paint.Accent(i2), "Custom: its first color");
        i2.Cfg.Theme = "ink"; i2.Cfg.GlowColors = "auto";
        Eq(Col.White, Isola.Island.Paint.Accent(i2), "Ink: white");
    }

    [Scenario("a fade draws the same picture recorded and played back by parts as through one layer over the whole view (top and bottom, one edge, across, at 150% with views off the pixel grid), no seam where the parts meet; and it's recorded, not layered")]
    public static void FadeRecordedLikeLayered()
    {
        using var off = new Offscreen(300, 220, 1.5f);
        var cases = new (string name, Action<Isola.Render.Canvas> draw)[]
        {
            ("both edges", c => { c.FadeClip(new Box(10.3f, 12.7f, 270.4f, 190.2f), 1f, 0.6f, 24); Rows(c); c.Unfade(); }),
            ("top only", c => { c.FadeClip(new Box(10, 12.5f, 270, 190), 1f, 0f, 24); Rows(c); c.Unfade(); }),
            ("bottom only", c => { c.FadeScroll(new Box(0, 0, 300, 220), 0, 400, 28); Rows(c); c.Unfade(); }),
            ("across", c => { c.FadeClipX(new Box(20.6f, 30, 240.2f, 60), 0.8f, 1f, 16); c.Text("A title long enough to run past both edges of its row", new Box(0, 40, 400, 30), 15, new Vortice.Mathematics.Color4(1, 1, 1, 1)); c.Unfade(); }),
            ("nested", c => { c.FadeClip(new Box(10, 10, 280, 200), 1f, 1f, 24); Rows(c); c.FadeClipX(new Box(30, 60, 200, 40), 1f, 1f, 16); c.Text("Nested sliding title that runs on", new Box(10, 66, 320, 30), 14, new Vortice.Mathematics.Color4(1, 1, 1, 1)); c.Unfade(); c.Unfade(); }),
        };
        static void Rows(Isola.Render.Canvas c)
        {
            c.Fill(new Box(-10, -10, 400, 400), new Vortice.Mathematics.Color4(0.2f, 0.25f, 0.3f, 0.9f));
            for (int i = 0; i < 9; i++)
            {
                c.Fill(new Box(16, 4 + i * 24.37f, 250, 20), new Vortice.Mathematics.Color4(1, 1, 1, 0.5f + 0.05f * i), 6);
                c.Text("Row " + i, new Box(24, 6 + i * 24.37f, 200, 18), 12, new Vortice.Mathematics.Color4(0, 0, 0, 1));
            }
        }
        foreach (var (name, draw) in cases)
        {
            Isola.Render.Canvas.LayersAsBefore = true;
            off.Draw(draw);
            var layered = off.Pixels(off.Target.PixelSize.Height);
            Isola.Render.Canvas.LayersAsBefore = false;
            off.Canvas.FadesRecordedForTest = 0;
            off.Draw(draw);
            var recorded = off.Pixels(off.Target.PixelSize.Height);
            True(off.Canvas.FadesRecordedForTest >= 1, name + ": recorded");
            int worst = 0, over = 0;
            for (int i = 0; i < layered.Length; i++) { int d = Math.Abs(layered[i] - recorded[i]); worst = Math.Max(worst, d); if (d > 2) over++; }
            True(worst <= 3, $"{name}: every pixel as before (worst {worst} of 255, {over} values off by more than 2)");
        }
        Isola.Render.Canvas.LayersAsBefore = false;
    }

    [Scenario("Settings (and every other window but the island: setup, capture, the recording controls) draws on a graphics device of its own, so its Present doesn't wait behind the island's in the same refresh (on one device the second Present of a refresh waited about 6 ms and Settings scrolled at half the screen's rate); drawing it enters that device and leaving it goes back to the island's, recorded fades and all; a lost device is made again on its own lane, the island's untouched")]
    public static void SettingsOwnDevice()
    {
        if (Isola.Render.Gfx.D2DDevice == null) Isola.Render.Gfx.Init(true);
        var G = typeof(Isola.Render.Gfx);
        var main = Isola.Render.Gfx.Main;
        var mon = new Isola.Shell.Monitor(0, "TEST", new Isola.Native.RECT(0, 0, 1600, 1000), 96);
        var w = new SettingsWindow(null, new Hub(), () => new Config(), c => { });
        w.CreateForTest(mon);
        try
        {
            var lane = w.SurfaceForTest.Lane;
            True(lane != null && lane != main, "Settings' surface is on a lane of its own");
            False(lane.Borrowed, "with a device of its own");
            True(!ReferenceEquals(lane.Device, main.Device) && !ReferenceEquals(lane.D2DDevice, main.D2DDevice), "not the island's device");

            // a frame: the lane's device while drawing (a recorded fade makes its recording on it too), the main one after
            bool was = Isola.Render.Gfx.Software;
            Isola.Render.Gfx.Software = true;
            try
            {
                var surf = w.SurfaceForTest;
                var ctx = surf.Begin();
                True(ReferenceEquals(Isola.Render.Gfx.D2DDevice, lane.D2DDevice), "drawing Settings: its own device");
                var c = new Isola.Render.Canvas();
                c.Begin(ctx);
                c.FadeClip(new Box(0, 0, 300, 200), 1f, 1f, 28);
                c.Push(null, 0.4f);
                c.Fill(new Box(10, 10, 200, 150), new Vortice.Mathematics.Color4(1, 1, 1, 1), 12);
                c.Pop();
                c.Unfade();
                surf.End();
                True(ReferenceEquals(Isola.Render.Gfx.D2DDevice, main.D2DDevice), "after the frame: the island's device again");
                True(c.FadesRecordedForTest == 1 && c.GroupsRecordedForTest == 1, "the fade and the group were recorded on Settings' device");
                True(surf.LastPresentMs >= 0, "the frame presented");
            }
            finally { Isola.Render.Gfx.Software = was; }

            // a lost device on Settings' lane: that lane alone is made again
            int mainGen = main.Generation, laneGen = lane.Generation;
            Isola.Render.Gfx.Enter(lane);
            Isola.Render.Gfx.Recover("test");
            Isola.Render.Gfx.Leave();
            Eq(mainGen, main.Generation, "the island's device untouched");
            True(lane.Generation != laneGen && lane.Device != null && !lane.Borrowed, "Settings' device made again");
            True(lane.Generation != main.Generation, "a generation of its own, so nothing cached on the other device is taken for its own");
        }
        finally { w.Close(); }

        // every other kind of window gets a lane of its own by its window class, made once and shared by its kind;
        // a surface told to use the main lane (the island) keeps it
        nint a1 = Isola.Native.Win32.CreateWindowExW(0x00200000, "Static", "", 0x80000000, 0, 0, 200, 100, 0, 0, 0, 0);
        nint a2 = Isola.Native.Win32.CreateWindowExW(0x00200000, "Static", "", 0x80000000, 0, 0, 200, 100, 0, 0, 0, 0);
        nint b1 = Isola.Native.Win32.CreateWindowExW(0x00200000, "Button", "", 0x80000000, 0, 0, 200, 100, 0, 0, 0, 0);
        try
        {
            var s1 = new Isola.Render.Surface(a1, 200, 100);
            var s2 = new Isola.Render.Surface(a2, 200, 100);
            var s3 = new Isola.Render.Surface(b1, 200, 100);
            var isle = new Isola.Render.Surface(b1, 200, 100) { Lane = main };
            True(s1.Lane != main && s3.Lane != main, "another window: not the island's device");
            True(ReferenceEquals(s1.Lane, s2.Lane), "two windows of one kind share their kind's device");
            True(!ReferenceEquals(s1.Lane, s3.Lane), "another kind of window, another device");
            True(ReferenceEquals(isle.Lane, main), "the island keeps the main device");
            Eq("Static", s1.Lane.Name, "named for its window class");
        }
        finally { Isola.Native.Win32.DestroyWindow(a1); Isola.Native.Win32.DestroyWindow(a2); Isola.Native.Win32.DestroyWindow(b1); }
    }

    [Scenario("a screen's refresh rate is asked of Windows again after a second, without any display-change message: a laptop dropping to 60 Hz on battery sends none, and the 120 kept from before made every frame look like a missed refresh (the island held to 30 a second)")]
    public static void RefreshRateFollowsBattery()
    {
        var fake = new FakeDisplays();
        fake.Laptop();
        var dw = new Isola.Shell.DisplayWatcher(fake);
        dw.Refresh("startup");
        Eq(120.0, dw.RateOf(@"\\.\DISPLAY1", 10), "plugged in: 120");
        // on battery: Windows' paths say 60, and no message comes
        fake.Paths[0] = fake.Paths[0] with { Hz = 60 };
        Eq(120.0, dw.RateOf(@"\\.\DISPLAY1", 10.4), "asked again only after a second");
        Eq(60.0, dw.RateOf(@"\\.\DISPLAY1", 11.1), "a second on: 60");
        Eq(0.0, dw.RateOf(@"\\.\DISPLAY9", 11.2), "a screen it doesn't know: unknown");

        // what the island's pacing makes of it: frames every 60 Hz refresh aren't missed ones
        var w = new RefreshWatch { Known = 1 / dw.RateOf(@"\\.\DISPLAY1", 11.2) };
        for (int i = 0; i < 60; i++) w.Refreshed(i / 60.0);
        Eq(0, w.Missed, "at 60 Hz, a frame every refresh misses none");
        False(w.Behind, "and the island isn't held back");
    }

    [Scenario("the refresh watch learns a refresh from the shortest gap on any screen (60, 120, 144 Hz), counts gaps half again as long as missed, calls it behind past one in six, ignores pauses, and forgets on Clear")]
    public static void RefreshWatchKeepsCount()
    {
        foreach (double hz in new[] { 60.0, 120.0, 144.0 })
        {
            double p = 1 / hz, t = 0;
            var w = new RefreshWatch();
            for (int i = 0; i < 60; i++) { w.Refreshed(t); t += p; }
            True(Math.Abs(w.Period - p) < 1e-9, $"{hz} Hz: one refresh learned");
            Eq(0, w.Missed, $"{hz} Hz: keeping up, nothing missed");
            False(w.Behind, $"{hz} Hz: not behind");

            // every other frame takes two refreshes: about a third of the gaps miss
            for (int i = 0; i < 60; i++) { w.Refreshed(t); t += i % 2 == 0 ? p : 2 * p; }
            True(w.Behind, $"{hz} Hz: behind when every other frame misses");
            Eq(29, w.Missed, $"{hz} Hz: the long gaps counted (29 of the last 60: the first gap is still a short one)");

            // one miss in ten is a hiccup, not falling behind
            w.Clear();
            for (int i = 0; i < 60; i++) { w.Refreshed(t); t += i % 10 == 9 ? 2 * p : p; }
            False(w.Behind, $"{hz} Hz: one in ten isn't behind");

            w.Clear();
            Eq(0.0, w.Period, "forgotten");
            for (int i = 0; i < 25; i++) { w.Refreshed(t); t += p; }
            t += 2; w.Refreshed(t);   // a pause of two seconds
            Eq(0, w.Missed, $"{hz} Hz: a pause isn't a missed refresh");
        }
        var few = new RefreshWatch();
        for (int i = 0; i < 10; i++) few.Refreshed(i * 0.02);
        False(few.Behind, "too few refreshes seen to say");

        // every frame misses: the shortest gap is two refreshes, and guessing from it sees nothing wrong; the
        // screen's own rate sees every gap as missed (the island was held to 34 frames a second at 120 Hz)
        double r = 1 / 120.0, tt = 0;
        var guess = new RefreshWatch();
        var known = new RefreshWatch { Known = r };
        for (int i = 0; i < 60; i++) { guess.Refreshed(tt); known.Refreshed(tt); tt += 2 * r; }
        True(Math.Abs(guess.Period - 2 * r) < 1e-9, "guessed: two refreshes taken for one");
        False(guess.Behind, "guessed: not seen as behind");
        True(Math.Abs(known.Period - r) < 1e-12, "known: the screen's refresh");
        True(known.Behind, "known: behind");
        Eq(59, known.Missed, "known: every gap missed one");
    }

    [Scenario("an opacity layer (a greyed-out row, a chip's check fading in) draws the same picture recorded and played back through a layer as big as what it drew as through one over the whole view, nested and inside a fade too; at full opacity there's no layer at all")]
    public static void OpacityGroupLikeLayered()
    {
        using var off = new Offscreen(300, 220, 1.5f);
        static void Row(Isola.Render.Canvas c, float y)
        {
            c.Fill(new Box(16.4f, y, 250, 40), new Vortice.Mathematics.Color4(1, 1, 1, 0.2f), 8);
            c.Fill(new Box(30, y + 8, 60, 24), new Vortice.Mathematics.Color4(0.2f, 0.5f, 1, 0.9f), 12);
            c.Text("Overlapping words", new Box(40.3f, y + 10, 200, 20), 13, new Vortice.Mathematics.Color4(1, 1, 1, 1));
        }
        var cases = new (string name, Action<Isola.Render.Canvas> draw)[]
        {
            ("greyed row", c => { c.Fill(new Box(0, 0, 300, 220), new Vortice.Mathematics.Color4(0.1f, 0.1f, 0.12f, 0.8f)); c.Push(null, 0.38f); Row(c, 20.6f); c.Pop(); Row(c, 80); }),
            ("nested", c => { c.Push(null, 0.6f); Row(c, 20); c.Push(null, 0.5f); Row(c, 50.5f); c.Pop(); c.Pop(); }),
            ("in a fade", c => { c.FadeClip(new Box(0, 0, 300, 220), 1f, 1f, 28); c.Push(null, 0.38f); Row(c, 10); Row(c, 90); c.Pop(); Row(c, 170); c.Unfade(); }),
            ("empty", c => { c.Push(null, 0.5f); c.Pop(); Row(c, 30); }),
        };
        foreach (var (name, draw) in cases)
        {
            Isola.Render.Canvas.LayersAsBefore = true;
            off.Draw(draw);
            var layered = off.Pixels(off.Target.PixelSize.Height);
            Isola.Render.Canvas.LayersAsBefore = false;
            off.Canvas.GroupsRecordedForTest = 0;
            off.Draw(draw);
            var recorded = off.Pixels(off.Target.PixelSize.Height);
            True(off.Canvas.GroupsRecordedForTest >= 1, name + ": recorded");
            int worst = 0;
            for (int i = 0; i < layered.Length; i++) worst = Math.Max(worst, Math.Abs(layered[i] - recorded[i]));
            True(worst <= 3, $"{name}: every pixel as before (worst {worst} of 255)");
        }
        off.Canvas.GroupsRecordedForTest = 0;
        off.Draw(c => { c.Push(null, 1); Row(c, 20); c.Pop(); });
        Eq(0, off.Canvas.GroupsRecordedForTest, "full opacity: nothing recorded");

        // on a GPU, a layer fills in a fraction of what recording costs: fades and opacity stay layers there
        bool was = Isola.Render.Gfx.Software;
        try
        {
            Isola.Render.Gfx.Software = false;
            off.Canvas.GroupsRecordedForTest = off.Canvas.FadesRecordedForTest = off.Canvas.FadesLayeredForTest = 0;
            off.Draw(c => { c.FadeClip(new Box(0, 0, 300, 220), 1f, 1f, 28); c.Push(null, 0.38f); Row(c, 40); c.Pop(); c.Unfade(); });
            Eq(0, off.Canvas.GroupsRecordedForTest + off.Canvas.FadesRecordedForTest, "on a GPU: nothing recorded");
            Eq(1, off.Canvas.FadesLayeredForTest, "the fade a layer");
        }
        finally { Isola.Render.Gfx.Software = was; }
        Isola.Render.Canvas.LayersAsBefore = false;
    }

    [Scenario("Settings' window lets two frames wait for the screen, with a buffer to match, so its Present doesn't hold up the next frame (on a 120 Hz laptop beside a 144 Hz TV a scroll ran at about 75 frames a second); the island and the rest keep one")]
    public static void SettingsQueueDepth()
    {
        Eq(2u, Isola.Render.Surface.BuffersFor(1), "one waiting: two buffers, as before");
        Eq(3u, Isola.Render.Surface.BuffersFor(2), "two waiting: three");
        Eq(2u, Isola.Render.Surface.BuffersFor(0), "never fewer than two");
        Eq(1, new Isola.Render.Surface(0, 10, 10).Queue, "a window's surface keeps one unless it asks");
        Eq(2, SettingsWindow.FrameQueue, "Settings asks for two");
    }

    [Scenario("over a game, every theme's colors hold still (the strip alone and with the song's pill stacked under it, smooth transitions on or off): no frames asked for to drift them, which a G-Sync screen would flicker at, Tinted's wash not remade; the stacked pill wears the theme's body like the strip it hangs from; after the game the drift carries on from where it stopped")]
    public static void ThemesHoldStillOverGames()
    {
        foreach (var theme in new[] { "aurora", "glass", "halo", "tinted", "graphite", "ink" })
            foreach (var stacked in new[] { false, true })
                foreach (var smooth in new[] { true, false })
                {
                    string name = $"{theme}, {(stacked ? "song stacked under the strip" : "the strip alone")}, transitions {(smooth ? "on" : "off")}";
                    var (isl, _, clock) = NewIsland(new Config { Theme = theme, IdleFace = "none", GlowColors = "aurora", AnimateOverGames = smooth });
                    isl.Svc.Perf = new PerfService(new FakePerf());
                    if (stacked) isl.Svc.Media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Playing = false, Duration = 200 } };
                    using var off = new Offscreen(1000, 200);
                    void Run(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
                    Run(2);
                    isl.SetStrip(true, true, "Some Game");
                    Run(3);
                    True(isl.StripInGame, $"{name}: the strip, over the game");
                    if (stacked) Eq("media", isl.UnderKind, $"{name}: the song under it");
                    double amb = isl.AmbientInterval;
                    True(amb == 0 || amb >= 0.5, $"{name}: nothing asks for frames faster than twice a second (every {amb:0.000} s)");
                    False(isl.NeedsContinuousFrames, $"{name}: nor every frame");
                    int built = off.Canvas.DitherBuildsForTest;
                    var a = off.Pixels(200);
                    Run(6);
                    var b = off.Pixels(200);
                    int moved = 0;
                    for (int k = 0; k < a.Length; k++) if (Math.Abs(a[k] - b[k]) > 3) moved++;
                    Eq(0, moved, $"{name}: its colors hold still");
                    Eq(built, off.Canvas.DitherBuildsForTest, $"{name}: no wash remade");
                    if (stacked && !smooth && Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir) off.SavePng(Path.Combine(dir, $"game-stacked-{theme}.png"));

                    if (stacked && theme is "graphite" && !smooth)
                    {
                        // the song's pill: Graphite's grey, as the strip above it, not plain black
                        // (the color most of it is: its content and the song's fill draw over parts of it)
                        var under = isl.UnderBoxForTest;
                        var counts = new Dictionary<int, int>();
                        for (int y = (int)under.Y + 2; y < (int)under.Bottom - 2; y++)
                            for (int x = (int)under.X + 12; x < (int)under.Right - 12; x++)
                            {
                                int o = (y * 1000 + x) * 4, key = b[o + 2] << 16 | b[o + 1] << 8 | b[o];
                                counts[key] = counts.GetValueOrDefault(key) + 1;
                            }
                        int body = counts.MaxBy(kv => kv.Value).Key;
                        int sum = (body >> 16) + (body >> 8 & 255) + (body & 255);
                        True(sum > 3 * 8, $"{name}: the stacked pill is Graphite's grey, not black (mostly #{body:x6})");
                    }
                    if (theme == "aurora" && !stacked && smooth)
                    {
                        isl.SetStrip(false, false, ""); Run(2);
                        var c1 = off.Pixels(200); Run(4); var c2 = off.Pixels(200);
                        int after = 0; for (int k = 0; k < c1.Length; k++) if (Math.Abs(c1[k] - c2[k]) > 3) after++;
                        True(after > 200, $"after the game: the colors drift again ({after})");
                    }
                }
    }
}
