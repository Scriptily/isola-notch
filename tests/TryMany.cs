using System.Diagnostics;
using Isola.App;
using Isola.Services;

namespace Isola.Tests;

/// <summary>By hand, not part of the suite (it needs the internet and the real tools): --try-many root tools-folder.
/// Several real downloads and conversions at once, stopped, taken up again and closed on in the middle.</summary>
static class TryMany
{
    public static int Run(string root, string tdir)
    {
        Directory.CreateDirectory(root);
        var clock = new RealClock(); Ui.Clock = clock; Ui.Init(0);
        Log.Init(Path.Combine(root, "many.log"));
        string outDir = Path.Combine(root, "out-" + DateTime.Now.ToString("HHmmss"));
        var cfg = new Config { DownloadTo = "folder", DownloadFolder = outDir };
        Downloads Open()
        {
            var d = new Downloads(Path.Combine(root, "many.json"), new DownloadTools(tdir, clock)) { Cfg = () => cfg };
            d.Finished += j => Console.WriteLine($"   notice: {(j.State == "done" ? Alerts.DownloadDone(j, null, null).Title + " | " + Alerts.DownloadDone(j, null, null).Subtitle : "failed | " + j.Error)}");
            d.BatchFinished += js => { var a = Alerts.BatchDone(js, null, null); Console.WriteLine($"   notice: {a.Title} | {a.Subtitle}"); };
            return d;
        }
        void Turn() { Ui.Drain(); Ui.RunTimers(); Thread.Sleep(20); }
        int fails = 0;
        void Check(bool ok, string what) { if (!ok) fails++; Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); }
        void Wait(Func<bool> until, double secs = 240) { var sw = Stopwatch.StartNew(); while (!until() && sw.Elapsed.TotalSeconds < secs) Turn(); Turn(); }

        const string Flower = "https://interactive-examples.mdn.mozilla.net/media/cc0-videos/flower.mp4", Hls = "https://test-streams.mux.dev/x36xhzz/x36xhzz.m3u8", List = "https://archive.org/details/testmp3testfile";
        var dl = Open();
        var sw0 = Stopwatch.StartNew();
        var a = dl.Download(Flower, false); var b = dl.Download(Flower, true); var c = dl.Download(List, true); var again = dl.Download(Flower, false);
        Check(ReferenceEquals(a, again), "the same link asked for twice is one download");
        Wait(() => new[] { a, b, c }.All(j => !j.Active));
        foreach (var j in new[] { a, b, c }) Check(j.State == "done" && File.Exists(j.Output), $"{j.Kind} {j.Source.Split('/')[^1]}: {j.State} {j.Error} {Path.GetFileName(j.Output)} +{j.More} in {sw0.Elapsed.TotalSeconds:0}s");
        var a2 = dl.Download(Flower, false);
        Wait(() => !a2.Active);
        Check(a2.State == "done" && Path.GetFileName(a2.Output).Contains("(2)"), "downloaded again beside the first: " + Path.GetFileName(a2.Output) + " " + a2.Error);

        // a long one in pieces: canceled, again (from its parts), then Isola closes on it, then the next one finishes it
        cfg.DownloadQuality = "720";
        var h = dl.Download(Hls, false);
        Wait(() => h.Progress > 0.15 || !h.Active);
        double at = h.Progress;
        dl.Cancel(h);
        Check(h.State == "cancelled", $"canceled at {at:P0}");
        dl.Retry(h);
        var sw = Stopwatch.StartNew(); double first = 0;
        Wait(() => (first = h.Progress) > 0.001 || !h.Active);
        Check(first >= at - 0.05, $"again: went on from {first:P0} ({h.State} {h.Error})");
        Wait(() => h.Progress > first + 0.1 || !h.Active);
        at = h.Progress;
        dl.Close(); LaterFile.Flush();
        Thread.Sleep(500);
        Check(!Process.GetProcessesByName("yt-dlp").Any(), "closing leaves no yt-dlp running");
        dl = Open(); h = dl.Jobs.First(j => j.Id == h.Id);
        Check(h.State == "queued", "the next Isola has it waiting");
        dl.Resume(); first = 0;
        Wait(() => (first = h.Progress) > 0.001 || !h.Active);
        Check(first >= at - 0.05, $"picked up at {first:P0} of the {at:P0} it had");

        // meanwhile conversions and pictures don't wait for it
        string src = Path.Combine(root, "src"); Directory.CreateDirectory(src);
        string mp4 = Path.Combine(src, "Same name.mp4"), mkv = Path.Combine(src, "Same name.mkv"), photo = Path.Combine(src, "Phone photo.jpg"), broken = Path.Combine(src, "Broken.mp4"), song = Path.Combine(src, "Song.mp3"), quiet = Path.Combine(src, "Silent.mp4");
        string ff = Path.Combine(tdir, "ffmpeg.exe");
        void Make(params string[] args) { var psi = new ProcessStartInfo(ff) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true }; foreach (var x in new[] { "-hide_banner", "-y" }.Concat(args)) psi.ArgumentList.Add(x); using var p = Process.Start(psi); string e = p.StandardError.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0) Console.WriteLine(e); }
        Make("-f", "lavfi", "-i", "testsrc2=size=1280x720:rate=30:duration=20", "-f", "lavfi", "-i", "sine=frequency=440:duration=20", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", mp4);
        Make("-i", mp4, "-c:v", "copy", "-c:a", "libopus", mkv);
        Make("-f", "lavfi", "-i", "testsrc2=size=1280x720:rate=30:duration=3", "-c:v", "libx264", "-pix_fmt", "yuv420p", quiet);
        Make("-f", "lavfi", "-i", "mandelbrot=size=600x600", "-frames:v", "1", Path.Combine(src, "cover.jpg"));
        Make("-f", "lavfi", "-i", "sine=frequency=330:duration=8", "-i", Path.Combine(src, "cover.jpg"), "-map", "0:a", "-map", "1:v", "-c:v", "copy", "-disposition:v", "attached_pic", "-id3v2_version", "3", song);
        File.WriteAllBytes(broken, new byte[5000]);
        File.WriteAllBytes(photo, Rotated(File.ReadAllBytes(Path.Combine(src, "cover.jpg"))));
        sw.Restart();
        var remux = dl.Convert(mkv, "mp4"); var both = dl.Convert(new[] { mp4, mkv, quiet }, "mp3"); var pic = dl.Convert(photo, "png"); var bad = dl.Convert(broken, "webm"); var m4a = dl.Convert(mp4, "m4a"); var flac = dl.Convert(song, "flac");
        var webp = dl.Convert(photo, "webp");
        Wait(() => !pic.Active);
        Check(pic.State == "done" && h.Active, $"a picture done in {sw.Elapsed.TotalSeconds:0.0}s with a download and conversions going ({pic.Error})");
        Wait(() => dl.Listed(true).All(j => !j.Active));
        string Said(DownloadJob j) => File.Exists(j.Output) ? Probe(ff, j.Output) : j.State + ": " + j.Error;
        Check(remux.State == "done", "MKV to MP4: " + Said(remux));
        Check(both.Take(2).All(j => j.State == "done") && both[0].Output != both[1].Output, "two of the same name: " + string.Join(", ", both.Take(2).Select(j => Path.GetFileName(j.Output) + j.Error)));
        Check(both[2].State == "failed", "a video with no sound: " + both[2].Error);
        Check(bad.State == "failed", "not a video: " + bad.Error);
        Check(m4a.State == "done", "its own sound: " + Said(m4a));
        Check(flac.State == "done" && Said(flac).Contains("Video"), "with its cover: " + Said(flac));
        Check(webp.State == "done", "WebP: " + Said(webp));
        Wait(() => !h.Active, 400);
        Check(h.State == "done", $"the long one: {h.State} {h.Error} {Said(h)}");
        Check(!Directory.EnumerateDirectories(Path.Combine(root, "download-temp")).Any(d => dl.Jobs.Any(j => j.State == "done" && d.EndsWith(j.Id))), "nothing left of finished ones in the work folder");
        Console.WriteLine(string.Join("\n", Directory.EnumerateFiles(outDir).Select(f => $"      {Path.GetFileName(f)}  {new FileInfo(f).Length / 1024} KB")));
        LaterFile.Flush();
        Console.WriteLine(fails == 0 ? "all good" : $"{fails} FAILED");
        return fails;
    }

    /// <summary>The JPG with a phone's note that it was taken on its side (Exif orientation 6).</summary>
    public static byte[] Rotated(byte[] jpg, byte way = 6)
    {
        byte[] exif = { 0xFF, 0xE1, 0, 34, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0, (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, 1, 0, 0x12, 1, 3, 0, 1, 0, 0, 0, way, 0, 0, 0, 0, 0, 0, 0 };
        return jpg[..2].Concat(exif).Concat(jpg[2..]).ToArray();
    }

    static string Probe(string ffmpeg, string file)
    {
        var psi = new ProcessStartInfo(ffmpeg) { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("-hide_banner"); psi.ArgumentList.Add("-i"); psi.ArgumentList.Add(file);
        using var p = Process.Start(psi)!;
        string err = p.StandardError.ReadToEnd(); p.WaitForExit();
        return string.Join(" | ", err.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("Duration") || l.StartsWith("Stream")).Select(l => l.Length > 70 ? l[..70] : l));
    }
}
