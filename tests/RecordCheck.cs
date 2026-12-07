using System.Diagnostics;
using System.Runtime.InteropServices;
using Isola.App;
using Isola.Native;
using Isola.Services;

namespace Isola.Tests;

/// <summary>
/// Screen recording for real, on this PC, with Isola's own FFmpeg (runner mode --record-check &lt;dir&gt;): every
/// way of recording this machine has, the fallback when one fails, a GIF, stopping, and that a window Windows is told
/// to leave out of captures (as Isola's island and recording controls are) is missing from the recording while a
/// window beside it is there. Two small colored squares show near the screen's top-left corner for a few seconds.
/// </summary>
public static unsafe partial class RecordCheck
{
    static int fails;
    static void Check(bool ok, string what) { Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}"); if (!ok) fails++; }

    public static int Run(string dir)
    {
        Directory.CreateDirectory(dir);
        Ui.Clock = new RealClock();
        string ff = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Isola", "download-tools", "ffmpeg.exe");
        if (!File.Exists(ff)) { Console.WriteLine("Isola's FFmpeg isn't installed here; nothing to check"); return 1; }
        SetProcessDpiAwarenessContext(-4);
        var mon = Win32.MonitorFromWindow(0, 1);
        var monRect = Win32.MonitorRect(mon);
        Console.WriteLine($"screen {monRect.Width}x{monRect.Height} at ({monRect.Left},{monRect.Top}), FFmpeg {ff}");

        var enc = ScreenRecorder.ProbeAsync(ff).GetAwaiter().GetResult();
        Console.WriteLine($"hardware encoders that work here: {(enc.Count == 0 ? "none" : string.Join(", ", enc))}");

        // two squares: red, left out of captures; green, not
        var (red, green) = (Square(monRect.Left + 120, monRect.Top + 120, 0x0000FF), Square(monRect.Left + 280, monRect.Top + 120, 0x00FF00));
        Win32.SetWindowDisplayAffinity(red, 0x11);
        Log.Echo = Environment.GetEnvironmentVariable("ISOLA_RECORD_LOG") == "1";
        Pump(0.6);
        var area = new RECT(monRect.Left + 80, monRect.Top + 80, monRect.Left + 480, monRect.Top + 300);

        bool soundOnly = Environment.GetEnvironmentVariable("ISOLA_RECORD_ONLY") == "sound";
        foreach (var plan in soundOnly ? new List<ScreenRecorder.Plan>() : ScreenRecorder.PlansFor(enc, true))
        {
            string name = $"{(plan.Source == ScreenRecorder.Source.WindowsCapture ? "wgc" : "gdi")}-{plan.Encoder}";
            var (file, why, used, sec) = Record(ff, dir, name, mon, monRect, area, ScreenRecorder.Format.Video, new() { plan });
            Check(file != null, $"{name}: recorded ({why ?? "saved"})");
            if (file == null) continue;
            var (w, h, dur) = Probe(ff, file);
            Check(w == 400 && h == 220, $"{name}: 400 x 220 ({w} x {h})");
            Check(dur > 1.3 && dur < 3.5, $"{name}: about 2 s long ({dur:0.00} s, stopped after {sec:0.0} s)");
            var px = Frame(ff, file, w, h);
            if (px != null)
            {
                var (rr, rg, rb) = At(px, w, 120 + 40 - 80, 120 + 40 - 80);
                var (gr, gg, gb) = At(px, w, 280 + 40 - 80, 120 + 40 - 80);
                Check(gg > 200 && gr < 80, $"{name}: the green square is in it ({gr},{gg},{gb})");
                Check(!(rr > 200 && rg < 80), $"{name}: the red square, left out of captures, isn't ({rr},{rg},{rb})");
            }
        }

        // a way that fails as it starts (a graphics chip's encoder this PC doesn't have): the next one takes over
        if (!soundOnly && ScreenRecorder.HardwareEncoders.FirstOrDefault(e => !enc.Contains(e)) is string missing)
        {
            var (file, why, used, _) = Record(ff, dir, "fallback", mon, monRect, area, ScreenRecorder.Format.Video,
                new() { new(ScreenRecorder.Source.WindowsCapture, missing), new(ScreenRecorder.Source.WindowsCapture, ScreenRecorder.Software) });
            Check(file != null && used?.Encoder == ScreenRecorder.Software, $"fallback: {missing} (not on this PC) failed, then software took over ({used?.Encoder ?? why})");
            if (file != null) { var (w, h, dur) = Probe(ff, file); Check(w == 400 && dur > 1.3, $"fallback: a whole recording ({w} x {h}, {dur:0.00} s)"); }
        }
        else Console.WriteLine("  (every hardware encoder works here: no failing one to test the fallback with)");

        // a GIF, through the best way this PC has
        {
            var (file, why, _, _) = Record(ff, dir, "gif", mon, monRect, area, ScreenRecorder.Format.Gif, null);
            Check(file != null && file.EndsWith(".gif"), $"GIF: made ({why ?? Path.GetFileName(file)})");
            if (file != null) { var (w, h, _) = Probe(ff, file); Check(w == 400 && h == 220, $"GIF: 400 x 220 ({w} x {h})"); }
        }

        // paused in the middle: two pieces joined into one recording, the pause left out, with its sound
        {
            var rec = new ScreenRecorder(() => ff) { Sound = true, LeaveOut = (uint)Environment.ProcessId };
            string file = null, why = null; bool done = false;
            rec.Finished += (f, w) => { file = f; why = w; done = true; };
            var t = rec.StartAsync(mon, monRect, area, ScreenRecorder.Format.Video, true, Path.Combine(dir, "paused"));
            while (!t.IsCompleted) Pump(0.05);
            Pump(1.6);
            Check(rec.Pause(), "paused");
            var sw = Stopwatch.StartNew();
            while (!rec.Paused && sw.Elapsed.TotalSeconds < 8) Pump(0.05);
            Check(rec.Paused && rec.Recording, "paused: still recording, nothing running");
            var held = rec.Elapsed;
            Pump(1.5);
            Check(Math.Abs((rec.Elapsed - held).TotalSeconds) < 0.01, $"the clock stands still while paused ({held.TotalSeconds:0.00} s)");
            Check(rec.Resume(), "resumed");
            Pump(1.6);
            rec.Stop();
            sw.Restart();
            while (!done && sw.Elapsed.TotalSeconds < 60) Pump(0.05);
            Check(file != null, $"saved ({why ?? Path.GetFileName(file)})");
            if (file != null)
            {
                var (w, h, dur) = Probe(ff, file);
                Check(w == 400 && dur > 2.4 && dur < 4.0, $"one recording of both pieces, without the pause ({w} x {h}, {dur:0.00} s; 3.2 recorded, 1.5 paused)");
                var (audio, ad, vd) = Streams(ff, file);
                Check(audio && ad > 2.2, $"its sound through both pieces ({ad:0.00} s of sound, {vd:0.00} s of picture)");
            }
            Check(Directory.GetFiles(Path.GetTempPath(), "isola-recording-*.mkv").Length == 0 && Directory.GetFiles(Path.GetTempPath(), "isola-pieces-*.txt").Length == 0, "no pieces left behind");
        }

        // a pause, then Discard: nothing kept
        {
            int before = Directory.Exists(Path.Combine(dir, "paused2")) ? Directory.GetFiles(Path.Combine(dir, "paused2")).Length : 0;
            var rec = new ScreenRecorder(() => ff);
            string got = "x"; bool done = false;
            rec.Finished += (f, w) => { got = f; done = true; };
            var t = rec.StartAsync(mon, monRect, area, ScreenRecorder.Format.Gif, true, Path.Combine(dir, "paused2"));
            while (!t.IsCompleted) Pump(0.05);
            Pump(1.2); rec.Pause();
            var sw = Stopwatch.StartNew();
            while (!rec.Paused && sw.Elapsed.TotalSeconds < 8) Pump(0.05);
            rec.Stop(cancel: true);
            while (!done && sw.Elapsed.TotalSeconds < 20) Pump(0.05);
            Check(done && got == null && Directory.GetFiles(Path.Combine(dir, "paused2")).Length == before, "paused, then discarded: nothing saved");
        }

        // the computer's sound: a tone and a white square at the same moment land together in the recording; Isola's
        // own sounds (here, this process's) are left out. Windows plays a sound a little after it's asked to, so that
        // delay is measured first, from the computer's sound itself, and taken off
        var soundPlans = new List<ScreenRecorder.Plan> { new(ScreenRecorder.Source.WindowsCapture, ScreenRecorder.Software), new(ScreenRecorder.Source.Gdi, ScreenRecorder.Software) };
        if (enc.Count > 0) { soundPlans.Add(new(ScreenRecorder.Source.WindowsCapture, enc[0])); soundPlans.Add(new(ScreenRecorder.Source.Gdi, enc[0])); }
        foreach (var plan in soundPlans)
        {
            string name = (plan.Source == ScreenRecorder.Source.WindowsCapture ? "wgc-" : "gdi-") + plan.Encoder;
            uint other = (uint)(Process.GetProcessesByName("explorer").FirstOrDefault()?.Id ?? 4);
            var (file, toneLate) = RecordWithTone(ff, dir, "sound-" + name, mon, monRect, area, plan, leaveOut: other);
            Check(file != null, $"{name} with sound: recorded");
            if (file == null) continue;
            var (hasAudio, audioDur, videoDur) = Streams(ff, file);
            Check(hasAudio, $"{name}: has a sound track");
            // Windows Graphics Capture's picture runs on a moment past the stop; the sound ends at it
            Check(Math.Abs(audioDur - videoDur) < 0.4, $"{name}: sound as long as the picture, give or take the picture's last moment ({audioDur:0.00} s, {videoDur:0.00} s)");
            var (tone, white) = Onsets(ff, file, 300 - 80, 200 - 80);
            Console.WriteLine($"  ({name}: tone at {tone:0.000} s, square at {white:0.000} s in the file; the tone really started {toneLate * 1000:0} ms after the square)");
            Console.WriteLine($"  ({name}: the sound's 0 was {(lastHeardAt - tone - lastTapStart) * 1000:+0;-0} ms after the tap started, the picture's 0 {(lastShownAt - white - lastTapStart) * 1000:+0;-0} ms)");
            Check(tone > 0 && white > 0, $"{name}: the tone and the square both in it");
            // the tone, heard live beside the recording, came that much after the square: the file should say the same
            double off = tone - white - toneLate;
            if (tone > 0 && white > 0) Check(Math.Abs(off) < 0.08, $"{name}: in step ({off * 1000:+0;-0} ms between sound and picture, the tone's own delay taken off)");
        }
        {
            // leaving out this process: its tone isn't in the recording
            var plan = new ScreenRecorder.Plan(ScreenRecorder.Source.WindowsCapture, ScreenRecorder.Software);
            var (file, _) = RecordWithTone(ff, dir, "sound-own", mon, monRect, area, plan, leaveOut: (uint)Environment.ProcessId);
            if (file != null)
            {
                var (tone, _) = Onsets(ff, file, 300 - 80, 200 - 80);
                Check(tone < 0, $"Isola's own sound left out (tone found at {tone:0.000})");
            }
        }

        // a cancelled one leaves nothing
        {
            int before = Directory.GetFiles(dir).Length;
            var rec = new ScreenRecorder(() => ff);
            string got = "x"; bool done = false;
            rec.Finished += (f, w) => { got = f; done = true; };
            rec.StartAsync(mon, monRect, area, ScreenRecorder.Format.Video, true, dir).GetAwaiter().GetResult();
            Pump(1.2);
            rec.Stop(cancel: true);
            var sw = Stopwatch.StartNew();
            while (!done && sw.Elapsed.TotalSeconds < 15) Pump(0.05);
            Check(done && got == null && Directory.GetFiles(dir).Length == before, "discarded: nothing saved");
        }

        Win32.DestroyWindow(red); Win32.DestroyWindow(green);
        Console.WriteLine(fails == 0 ? "all good" : $"{fails} failed");
        return fails == 0 ? 0 : 1;
    }

    static (string file, string why, ScreenRecorder.Plan used, double sec) Record(string ff, string dir, string name, nint mon, RECT monRect, RECT area, ScreenRecorder.Format f, List<ScreenRecorder.Plan> only)
    {
        var rec = new ScreenRecorder(() => ff) { Only = only };
        string file = null, why = null; bool done = false;
        rec.Finished += (fl, w) => { file = fl; why = w; done = true; };
        var sw = Stopwatch.StartNew();
        var t = rec.StartAsync(mon, monRect, area, f, true, Path.Combine(dir, name));
        while (!t.IsCompleted) Pump(0.05);
        if (!t.Result) return (null, "didn't start", null, 0);
        // 2 s of recording, once the way that works is going (a failed one's restart counts from then)
        var started = rec.Started;
        while (sw.Elapsed.TotalSeconds < 12)
        {
            Pump(0.05);
            if (rec.Started != started) started = rec.Started;
            if ((DateTime.Now - started).TotalSeconds >= 2.0 && (DateTime.Now - started).TotalSeconds > ScreenRecorder.StartupGrace - 0.4) break;
        }
        var used = rec.Using;
        double sec = (DateTime.Now - started).TotalSeconds;
        rec.Stop();
        while (!done && sw.Elapsed.TotalSeconds < 60) Pump(0.05);
        return (file, why, used, sec);
    }

    /// <summary>
    /// Records about 3.5 s with sound; 1.5 s in, a white square shows and a tone is played. Windows starts a sound a
    /// while after it's asked to (half a second, the first time), so when it really started is heard live, beside the
    /// recording: how long after the square it came.
    /// </summary>
    static double lastShownAt, lastHeardAt, lastTapStart;
    static (string file, double toneLate) RecordWithTone(string ff, string dir, string name, nint mon, RECT monRect, RECT area, ScreenRecorder.Plan plan, uint leaveOut)
    {
        uint other = (uint)(Process.GetProcessesByName("explorer").FirstOrDefault()?.Id ?? 4);
        using var ear = Listener.Start(other);
        var rec = new ScreenRecorder(() => ff) { Only = new() { plan }, Sound = true, LeaveOut = leaveOut };
        string file = null; bool done = false;
        rec.Finished += (f, why) => { file = f; done = true; if (f == null) Console.WriteLine("  (" + name + ": " + why + ")"); };
        var sw = Stopwatch.StartNew();
        var t = rec.StartAsync(mon, monRect, area, ScreenRecorder.Format.Video, false, Path.Combine(dir, name));
        while (!t.IsCompleted) Pump(0.05);
        if (!t.Result) return (null, 0);
        while (rec.Tap is { Reading: false } && sw.Elapsed.TotalSeconds < 10) Pump(0.02);
        Pump(1.5);
        var white = Square(monRect.Left + 300, monRect.Top + 200, 0xFFFFFF);
        double shown = ear?.Now ?? 0;
        lastShownAt = (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
        var recTap = rec.Tap;
        PlayTone();
        Pump(2.0);
        double toneLate = ear?.Heard is double h ? h - shown : 0;
        lastHeardAt = lastShownAt + toneLate;
        lastTapStart = recTap?.StartedAt ?? 0;
        rec.Stop();
        while (!done && sw.Elapsed.TotalSeconds < 60) Pump(0.05);
        Win32.DestroyWindow(white);
        Pump(0.3);
        return (file, toneLate);
    }

    /// <summary>The computer's sound read live (through the same tap a recording uses), to tell when a sound really started.</summary>
    sealed class Listener : Stream
    {
        AudioTap tap;
        long frames;
        readonly byte[] carry = new byte[8];
        int carried;
        /// <summary>When the first loud sample came, in seconds on <see cref="Now"/>'s clock; null until then.</summary>
        public double? Heard;
        /// <summary>Seconds since the sound began.</summary>
        public double Now => (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds - tap.StartedAt;

        public static Listener Start(uint leaveOut)
        {
            var l = new Listener();
            l.tap = AudioTap.Start(leaveOut, l);
            if (l.tap == null) return null;
            Thread.Sleep(200);
            return l;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            for (int i = 0; i < count; i++)
            {
                carry[carried++] = buffer[offset + i];
                if (carried < 8) continue;
                carried = 0;
                if (Heard == null && Math.Abs(BitConverter.ToSingle(carry, 0)) > 0.05) Heard = frames / (double)AudioTap.Rate;
                frames++;
            }
        }

        protected override void Dispose(bool disposing) { if (disposing) { var t = tap; tap = null; t?.Dispose(); } base.Dispose(disposing); }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => frames * 8;
        public override long Position { get => frames * 8; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    static GCHandle toneHandle;
    /// <summary>A 0.4 s 1 kHz tone, through Windows' own sound playing (it reaches the speakers like any app's).</summary>
    static void PlayTone()
    {
        if (!toneHandle.IsAllocated)
        {
            int rate = 48000, n = rate * 4 / 10;
            var ms = new MemoryStream();
            var bw = new BinaryWriter(ms);
            bw.Write("RIFF"u8); bw.Write(36 + n * 2); bw.Write("WAVE"u8); bw.Write("fmt "u8); bw.Write(16); bw.Write((short)1); bw.Write((short)1);
            bw.Write(rate); bw.Write(rate * 2); bw.Write((short)2); bw.Write((short)16); bw.Write("data"u8); bw.Write(n * 2);
            for (int i = 0; i < n; i++) bw.Write((short)(Math.Sin(2 * Math.PI * 1000 * i / rate) * 9000));
            toneHandle = GCHandle.Alloc(ms.ToArray(), GCHandleType.Pinned);
        }
        PlaySoundW(toneHandle.AddrOfPinnedObject(), 0, 0x0004 /* memory */ | 0x0001 /* async */);
    }

    static (bool audio, double audioDur, double videoDur) Streams(string ff, string file)
    {
        var p = Process.Start(new ProcessStartInfo(ff, $"-hide_banner -i \"{file}\" -f null -") { UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true })!;
        string e = p.StandardError.ReadToEnd(); p.WaitForExit();
        bool audio = e.Contains("Audio: aac");
        // the last progress line counts the picture; the sound's length from its own decode below
        double vd = Probe(ff, file).dur;
        var q = Process.Start(new ProcessStartInfo(ff, $"-hide_banner -i \"{file}\" -map 0:a -f null -") { UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true })!;
        string ae = q.StandardError.ReadToEnd(); q.WaitForExit();
        var m = System.Text.RegularExpressions.Regex.Matches(ae, @"time=(\d+):(\d+):([\d.]+)");
        double ad = m.Count == 0 ? -1 : int.Parse(m[^1].Groups[1].Value) * 3600 + int.Parse(m[^1].Groups[2].Value) * 60 + double.Parse(m[^1].Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
        return (audio, ad, vd);
    }

    /// <summary>When, in the file's own time, the sound first gets loud and the square at (x, y) first turns white; -1 if never.</summary>
    static (double tone, double white) Onsets(string ff, string file, int x, int y)
    {
        var p = Process.Start(new ProcessStartInfo(ff,
            x < 0 ? $"-hide_banner -i \"{file}\" -af astats=metadata=1:reset=1,ametadata=mode=print:key=lavfi.astats.Overall.Peak_level -f null -" :
            $"-hide_banner -i \"{file}\" -filter_complex \"[0:a]astats=metadata=1:reset=1,ametadata=mode=print:key=lavfi.astats.Overall.Peak_level[a];" +
            $"[0:v]crop=20:20:{x + 30}:{y + 30},signalstats,metadata=mode=print:key=lavfi.signalstats.YAVG[v]\" -map \"[a]\" -map \"[v]\" -f null -")
            { UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true })!;
        string e = p.StandardError.ReadToEnd(); p.WaitForExit();
        double tone = -1, white = -1, t = 0;
        bool audioBlock = false;
        foreach (var line in e.Split('\n'))
        {
            var pts = System.Text.RegularExpressions.Regex.Match(line, @"pts_time:([\d.]+)");
            if (pts.Success) { t = double.Parse(pts.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture); audioBlock = line.Contains("ametadata") || line.Contains("Parsed_ametadata"); continue; }
            var peak = System.Text.RegularExpressions.Regex.Match(line, @"Peak_level=(-?[\d.]+|-inf)");
            if (peak.Success && tone < 0 && peak.Groups[1].Value != "-inf" && double.Parse(peak.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) > -24) tone = t;
            var yavg = System.Text.RegularExpressions.Regex.Match(line, @"YAVG=([\d.]+)");
            if (yavg.Success && white < 0 && double.Parse(yavg.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) > 200) white = t;
        }
        return (tone, white);
    }

    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PlaySoundW(nint sound, nint module, uint flags);

    static (int w, int h, double dur) Probe(string ff, string file)
    {
        var p = Process.Start(new ProcessStartInfo(ff, $"-hide_banner -i \"{file}\"") { UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true })!;
        string e = p.StandardError.ReadToEnd(); p.WaitForExit();
        var m = System.Text.RegularExpressions.Regex.Match(e, @"Video: .*?, (\d{2,5})x(\d{2,5})");
        var d = System.Text.RegularExpressions.Regex.Match(e, @"Duration: (\d+):(\d+):([\d.]+)");
        double dur = d.Success ? int.Parse(d.Groups[1].Value) * 3600 + int.Parse(d.Groups[2].Value) * 60 + double.Parse(d.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture) : -1;
        return m.Success ? (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), dur) : (0, 0, dur);
    }

    /// <summary>A frame from the middle of the recording, as BGRA.</summary>
    static byte[] Frame(string ff, string file, int w, int h)
    {
        string raw = Path.ChangeExtension(file, ".raw");
        var p = Process.Start(new ProcessStartInfo(ff, $"-hide_banner -loglevel error -y -ss 1 -i \"{file}\" -frames:v 1 -f rawvideo -pix_fmt bgra \"{raw}\"") { UseShellExecute = false, CreateNoWindow = true })!;
        p.WaitForExit();
        if (!File.Exists(raw)) return null;
        var b = File.ReadAllBytes(raw); File.Delete(raw);
        return b.Length >= w * h * 4 ? b : null;
    }

    static (int r, int g, int b) At(byte[] px, int w, int x, int y) { int i = (y * w + x) * 4; return (px[i + 2], px[i + 1], px[i]); }

    static nint Square(int x, int y, uint bgr)
    {
        nint inst = Win32.GetModuleHandleW(null);
        string cls = "IsolaRecordCheck" + bgr;
        fixed (char* n = cls)
        {
            var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &Proc, hInstance = inst, lpszClassName = n, hbrBackground = CreateSolidBrush(bgr) };
            Win32.RegisterClassExW(&wc);
        }
        var h = Win32.CreateWindowExW(Win32.WS_EX_TOPMOST | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE, cls, "", Win32.WS_POPUP, x, y, 80, 80, 0, 0, inst, 0);
        Win32.ShowWindow(h, 4);
        return h;
    }

    [UnmanagedCallersOnly] static nint Proc(nint h, uint m, nint w, nint l) => Win32.DefWindowProcW(h, m, w, l);

    static void Pump(double seconds)
    {
        var sw = Stopwatch.StartNew();
        do
        {
            while (Win32.PeekMessageW(out var msg, 0, 0, 0, 1)) { Win32.TranslateMessage(msg); Win32.DispatchMessageW(msg); }
            Ui.Drain(); Ui.RunTimers();
            Thread.Sleep(15);
        } while (sw.Elapsed.TotalSeconds < seconds);
    }

    [LibraryImport("gdi32.dll")] private static partial nint CreateSolidBrush(uint color);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetProcessDpiAwarenessContext(nint ctx);
}
