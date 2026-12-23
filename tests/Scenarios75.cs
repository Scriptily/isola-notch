using Isola.App;
using Isola.Island;
using Isola.Services;
using Isola.Shared;

namespace Isola.Tests;

// What's on the disk when Isola crashes or the PC loses power at the worst moment.
public static partial class Scenarios
{
    static string NewDir(string name) => Directory.CreateTempSubdirectory("isola-" + name).FullName;

    /// <summary>Runs <paramref name="act"/> with <paramref name="look"/> called each time something is being pushed to the disk itself: a power cut there loses what isn't on it yet.</summary>
    static void AtTheDisk(Action look, Action act)
    {
        // a check that fails in there is only a disk that couldn't be written to, as far as Isola knows: said here
        var disk = Vault.ToDisk; Exception failed = null;
        try { Vault.ToDisk = h => { try { look(); } catch (Exception ex) { failed ??= ex; } disk(h); }; act(); }
        finally { Vault.ToDisk = disk; }
        if (failed != null) throw new Exception("at the disk: " + failed.Message);
    }

    [Scenario("a file Isola writes has its name only once its contents are on the disk itself: a picture, a copy, a move, a move to another drive, a converted file")]
    public static void FilesWholeOrNotAtAll()
    {
        string dir = NewDir("whole");
        try
        {
            string a = Path.Combine(dir, "a.png"), src = Path.Combine(dir, "src.bin"); int looked = 0;
            AtTheDisk(() => { looked++; False(File.Exists(a), "not there yet"); }, () => WholeFile.Write(a, new byte[] { 1, 2, 3 }));
            Eq(1, looked, "pushed once"); Eq(3, File.ReadAllBytes(a).Length, "then there, whole");
            Throws(() => WholeFile.Write(a, new byte[] { 9 }), "never over another file"); Eq(3, File.ReadAllBytes(a).Length, "which is as it was");
            string old = "";
            AtTheDisk(() => old = File.ReadAllText(a).Length + "", () => SafeFile.Write(a, new byte[] { 7, 7 }, overwrite: true));
            Eq("3", old, "replacing one: the old one stands until the new one is on the disk"); Eq(2, File.ReadAllBytes(a).Length, "then the new one");

            File.WriteAllBytes(src, new byte[5000]); string b = Path.Combine(dir, "b.bin"); looked = 0;
            AtTheDisk(() => { looked++; False(File.Exists(b), "not there yet"); }, () => SafeFile.Copy(src, b)); Eq(1, looked, "a copy"); Eq(5000L, new FileInfo(b).Length, "whole");
            string c = Path.Combine(dir, "c.bin"); looked = 0;
            AtTheDisk(() => { looked++; True(File.Exists(src) && !File.Exists(c), "still where it was"); }, () => SafeFile.Move(src, c)); Eq(1, looked, "a move"); True(File.Exists(c) && !File.Exists(src), "moved");
            // the same folder under a name that reads as another drive's
            string far = @"\\?\" + Path.Combine(dir, "d.bin"); looked = 0;
            AtTheDisk(() => { looked++; True(File.Exists(c) && !File.Exists(far) && File.Exists(Path.Combine(dir, "job" + SafeFile.Part)), "copied under another name, the original still there"); }, () => SafeFile.Move(c, far, Path.Combine(dir, "job" + SafeFile.Part)));
            Eq(1, looked, "to another drive"); True(File.Exists(far) && !File.Exists(c), "moved"); Eq(0, Directory.GetFiles(dir, "*" + SafeFile.Part).Length, "nothing left on the way");
            // what's dropped from a temporary folder is the shelf's own copy: the same, and free for anyone the moment it's there
            var shelf = new ShelfStore(Path.Combine(dir, "shelf.json")); string kept = Path.Combine(dir, "shelf", "files", "src.bin"); looked = 0; File.WriteAllBytes(src, new byte[4000]);
            var passing = Isola.Services.ShelfStore.Passing; Isola.Services.ShelfStore.Passing = p => p == src;
            try { AtTheDisk(() => { if (Directory.Exists(Path.Combine(dir, "shelf")) && !File.Exists(kept)) looked++; }, () => shelf.Add(new[] { src })); } finally { Isola.Services.ShelfStore.Passing = passing; }
            Eq(1, looked, "kept on the shelf: on the disk before it has its name"); using (new FileStream(kept, FileMode.Open, FileAccess.Read, FileShare.Read)) { } LaterFile.Flush();
            Throws(() => SafeFile.Copy(Path.Combine(dir, "none"), b, true), "a copy that fails"); Eq(5000L, new FileInfo(b).Length, "leaves what was there");
        }
        finally { Directory.Delete(dir, true); }
    }

    static void Throws(Action a, string what) { try { a(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; } True(false, what); }

    [Scenario("settings, notes and the shelf a power cut left full of zeros, or damaged, come back as they were a save earlier; a note deleted isn't kept behind")]
    public static void DamagedFilesComeBack()
    {
        string dir = NewDir("kept");
        try
        {
            string nf = Path.Combine(dir, "notes.json");
            var notes = new NotesStore(nf); notes.Add("one"); LaterFile.Flush(); notes.Add("two"); LaterFile.Flush();
            File.WriteAllBytes(nf, new byte[new FileInfo(nf).Length]);
            Eq("one", string.Join(",", new NotesStore(nf).Items.Select(n => n.Text)), "full of zeros: the save before it");
            True(File.Exists(nf + ".unreadable"), "the damaged one set aside"); Eq("one", string.Join(",", new NotesStore(nf).Items.Select(n => n.Text)), "and it's the file again");
            notes = new NotesStore(nf); notes.Add("three"); LaterFile.Flush();
            var bytes = File.ReadAllBytes(nf); bytes[^4] ^= 0x55; File.Delete(nf); File.WriteAllBytes(nf, bytes);
            Eq("one", string.Join(",", new NotesStore(nf).Items.Select(n => n.Text)), "damaged: the same");
            File.Delete(nf); File.WriteAllBytes(nf, Array.Empty<byte>());
            Eq("one", string.Join(",", new NotesStore(nf).Items.Select(n => n.Text)), "empty: the same");

            string cf = Path.Combine(dir, "isola.config.json");
            var c = new Config { Style = "pill" }; c.Save(cf); c.Style = "notch"; c.Save(cf);
            File.WriteAllBytes(cf, new byte[900]);
            var back = Config.Load(cf); Eq("pill", back.Style, "settings too"); Eq(null, back.LoadError, "nothing to report");

            notes = new NotesStore(nf); notes.Add("a secret"); LaterFile.Flush(); notes.Remove(notes.Items[0]); LaterFile.Flush();
            True(Vault.ReadText(nf + Vault.Kept).Contains("secret"), "the save before still has it"); _ = new NotesStore(nf);
            False(Vault.Open(File.ReadAllBytes(nf + Vault.Kept)).Contains("secret"), "until the next start");
            string plain = Path.Combine(dir, "shelf.json"); File.WriteAllText(plain, "[]"); new ShelfStore(plain).AddText("kept"); LaterFile.Flush();
            False(File.Exists(plain + Vault.Kept), "one from before files were sealed is never kept in the clear");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Scenario("notes and lists wait for a slow disk before they take the old file's place")]
    public static void ListsWaitForTheDisk()
    {
        string dir = NewDir("slow"); var disk = Vault.ToDisk;
        try
        {
            string f = Path.Combine(dir, "notes.json"); LaterFile.Write(f, "one"); LaterFile.Flush();
            bool there = false; Vault.ToDisk = h => { Thread.Sleep(700); there = true; disk(h); };
            LaterFile.Write(f, "two"); Thread.Sleep(450);
            False(there, "the disk is still at it"); Eq("one", Vault.ReadText(f), "the old file stands"); True(LaterFile.Flush(5000), "written"); Eq("two", Vault.ReadText(f), "then the new one");
        }
        finally { Vault.ToDisk = disk; Directory.Delete(dir, true); }
    }

    sealed class SlowBanners : IBannerStore
    {
        readonly FakeBanners all = new(); public SlowBanners(string journal) { all.Journal = journal; all.Values["Mail"] = 1; }
        public List<TaskCompletionSource<bool>> Asked = new();
        public IReadOnlyList<string> Apps() => all.Apps(); public int? Get(string a) => all.Get(a); public void Set(string a, int v) => all.Set(a, v); public void Delete(string a) => all.Delete(a);
        public string GetSound(string a) => all.GetSound(a); public void SetSound(string a, string v) => all.SetSound(a, v); public void DeleteSound(string a) => all.DeleteSound(a);
        public Task<bool> Settle() { var t = new TaskCompletionSource<bool>(); Asked.Add(t); return t.Task; }
    }

    [Scenario("Windows' banners put back: the journal stays until Windows has written that to the disk, so a power cut can't leave them off for good")]
    public static void BannersSurviveAPowerCut()
    {
        string j = TempJournal();
        try
        {
            var s = new SlowBanners(j); var b = new WindowsBanners(s, j);
            b.Suppress(); Eq(0, s.Get("Mail"), "off"); b.Restore("a game"); Eq(1, s.Get("Mail"), "back on"); True(File.Exists(j), "not on the disk yet: the journal stays");
            s.Asked[0].SetResult(true); b.Settled.Wait(2000); False(File.Exists(j), "then it goes");
            b.Suppress(); b.Restore("a game"); b.Suppress(); s.Asked[1].SetResult(true); Thread.Sleep(100); True(File.Exists(j), "off again meanwhile: that journal isn't the old one's to delete");
            b.Restore("a game"); s.Asked[2].SetResult(false); b.Settled.Wait(2000); True(File.Exists(j), "couldn't be written: kept for the next start");
            Eq(0, new RegistryBanners().Settle().Result ? 0 : 1, "Windows' own registry can be asked");
        }
        finally { File.Delete(j); }
    }

    [Scenario("a download the PC went down on starts over (its parts may be blank); after a crash of Isola's alone, or a proper close, it goes on from what it had")]
    public static void DownloadsAfterAPowerCut()
    {
        var (_, _, clock) = NewIsland(); var (dl, started, home, cfg) = JobsWorld(clock); var boot = Downloads.BootTime; var no = Downloads.BootNo; True(no() > 0, "Windows counts its startups");
        try
        {
            var job = dl.Download("https://example.com/v", false); Until(() => started.Count == 1, "going"); LaterFile.Flush();
            string part = Path.Combine(dl.TempDir, job.Id, "v.mp4.part"); File.WriteAllText(part, "so far"); string file = Path.Combine(home, "downloads.json");
            Downloads Again(string history, List<FakeJob> ran) => new(history, new DownloadTools(Path.Combine(home, "download-tools"), clock)) { Cfg = () => cfg, Run = (exe, args) => { var j = new FakeJob { Exe = exe, Args = args }; lock (ran) ran.Add(j); return j; } };
            string asItWas = Path.Combine(home, "crash.json"); File.Copy(file, asItWas);
            var one = new List<FakeJob>(); var crashed = Again(file, one); crashed.Resume(); Until(() => one.Count == 1, "Isola crashed"); True(File.Exists(part), "it goes on from its part"); LaterFile.Flush();
            // it came back so fast that the minutes are the same: Windows' own count tells
            Downloads.BootNo = () => no() + 1; string again = Path.Combine(home, "again.json"); File.Copy(asItWas, again);
            var fast = new List<FakeJob>(); var quick = Again(again, fast); quick.Resume(); Until(() => fast.Count == 1, "down and up again"); False(File.Exists(part), "it starts over");
            LaterFile.Flush(); File.WriteAllText(part, "so far"); Downloads.BootNo = no;
            Downloads.BootTime = () => boot() + 60;
            var two = new List<FakeJob>(); var cut = Again(asItWas, two); cut.Resume(); Until(() => two.Count == 1, "the PC went down"); False(File.Exists(part), "it starts over");
            LaterFile.Flush(); File.WriteAllText(part, "so far"); cut.Close(); LaterFile.Flush(); Downloads.BootTime = () => boot() + 500;
            var three = new List<FakeJob>(); var closed = Again(asItWas, three); closed.Resume(); Until(() => three.Count == 1, "closed, then the PC restarted"); True(File.Exists(part), "it goes on from its part"); closed.Close();
            foreach (var s in started.Concat(one).Concat(fast).Concat(two).Concat(three)) s.End(1);
        }
        finally { Downloads.BootTime = boot; Downloads.BootNo = no; LaterFile.Flush(); try { Directory.Delete(home, true); } catch { } }
    }

    [Scenario("a note half typed is there again after a crash; once it's added, or the box is cleared, it isn't")]
    public static void NoteDraftKept()
    {
        string dir = NewDir("draft"), f = Path.Combine(dir, "note-draft.txt");
        try
        {
            var (isl, _, _) = NewIsland(); isl.P.Dashboard.KeepDraft(f); isl.P.Dashboard.TypeNoteForTest("call the pl"); isl.P.Dashboard.SaveDraft(); LaterFile.Flush();
            True(Vault.IsSealed(f), "sealed like the notes");
            var (after, _, _) = NewIsland(); after.P.Dashboard.KeepDraft(f); Eq("call the pl", after.P.Dashboard.NoteTextForTest, "still there");
            after.P.Dashboard.TypeNoteForTest(""); LaterFile.Flush(); var (third, _, _) = NewIsland(); third.P.Dashboard.KeepDraft(f); Eq("", third.P.Dashboard.NoteTextForTest, "cleared: gone at once");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Scenario("a recording Isola never got to finish is finished at the next start, from its notes; nothing of it goes before the finished file is there")]
    public static void UnfinishedRecordings()
    {
        string dir = NewDir("rec"), notes = Path.Combine(dir, "recording"), outDir = Path.Combine(dir, "Captures"); Directory.CreateDirectory(notes);
        try
        {
            string Piece(string n, int size) { string f = Path.Combine(dir, n); File.WriteAllBytes(f, Enumerable.Repeat((byte)5, size).ToArray()); return f; }
            string Noted(string output, params string[] files)
            {
                string f = Path.Combine(notes, Guid.NewGuid().ToString("N") + ".json");
                Vault.WriteText(f, "{\"output\":" + Q(output) + ",\"gif\":false,\"sound\":true,\"look\":1,\"pieces\":[" + string.Join(",", files.Select(p => "{\"file\":" + Q(p) + ",\"wav\":" + Q(p + ".wav") + ",\"first\":" + Q(p + ".first.txt") + ",\"source\":0,\"at\":1.5}")) + "]}");
                return f;
            }
            static string Q(string s) => "\"" + s.Replace("\\", "\\\\") + "\"";
            string none = Path.Combine(dir, "no-ffmpeg.exe");
            // without FFmpeg it can't be made into an MP4: the recording as it is, in its folder
            string a = Piece("a.mkv", 4000), b = Piece("b.mkv", 3000), tiny = Piece("c.mkv", 10);
            string n1 = Noted(Path.Combine(outDir, "Recording 1.mp4"), a, b, tiny);
            Eq(1, ScreenRecorder.Left(notes).Count, "found");
            Eq(Path.Combine(outDir, "Recording 1.mkv"), ScreenRecorder.FinishLeft(n1, none), "kept as it is"); Eq(4000L, new FileInfo(Path.Combine(outDir, "Recording 1.mkv")).Length, "whole");
            True(File.Exists(Path.Combine(outDir, "Recording 1.part2.mkv")), "the second piece beside it"); False(File.Exists(n1) || File.Exists(a) || File.Exists(b) || File.Exists(tiny), "its pieces and notes gone");
            string n2 = Noted(Path.Combine(outDir, "Recording 2.mp4"), Path.Combine(dir, "gone.mkv")); Eq(null, ScreenRecorder.FinishLeft(n2, none), "nothing left of it"); False(File.Exists(n2), "forgotten");
            // its folder can't be written to: everything stays for the next start, three times
            string blocked = Path.Combine(dir, "file"); File.WriteAllText(blocked, "x"); string c = Piece("d.mkv", 2000), n3 = Noted(Path.Combine(blocked, "Recording 3.mp4"), c);
            for (int i = 0; i < 3; i++) { Eq(null, ScreenRecorder.FinishLeft(n3, none), "not now"); True(File.Exists(c) && File.Exists(n3), "kept for the next start"); }
            Eq(null, ScreenRecorder.FinishLeft(n3, none), "given up"); True(File.Exists(c) && !File.Exists(n3), "its piece still there, but not tried forever");

            // the last step fails (something has the name): the same
            string e = Piece("e.mkv", 2500), n4 = Noted(Path.Combine(outDir, "Recording 4.mp4"), e); Directory.CreateDirectory(Path.Combine(outDir, "Recording 4.mkv"));
            Eq(null, ScreenRecorder.FinishLeft(n4, none), "couldn't be put in place"); True(File.Exists(e) && File.Exists(n4), "all of it kept"); Directory.Delete(Path.Combine(outDir, "Recording 4.mkv"));
            True(ScreenRecorder.FinishLeft(n4, none) != null && !File.Exists(n4) && !File.Exists(e), "and made at the next start");

            var r = new Isola.Native.RECT { Right = 400, Bottom = 300 }; string rec = ScreenRecorder.RecordArgs(new ScreenRecorder.Plan(ScreenRecorder.Source.Gdi, ScreenRecorder.Software), 0, r, r, false, "a.mkv", firstFrame: "a.txt");
            True(rec.Contains("-cluster_time_limit 1000 -flush_packets 1 \"a.mkv\"") && rec.Contains(":direct=1"), "while it records, the file is never more than a second behind");

            var wav = new byte[44 + 8 * 100 + 3]; string w = Path.Combine(dir, "s.wav"); File.WriteAllBytes(w, wav); AudioTap.Mend(w);
            var h = File.ReadAllBytes(w); Eq(800, BitConverter.ToInt32(h, 40), "a sound file's length filled in"); Eq(836, BitConverter.ToInt32(h, 4), "and the whole's");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Scenario("recording: FFmpeg ends when Isola does, however Isola ends; on its own it would go on recording the screen")]
    public static void RecordingEndsWithIsola()
    {
        string dir = NewDir("rec-ends");
        ScreenRecorder.AssumeEncoders(new List<string>());
        // stands in for FFmpeg: it waits for keys, as FFmpeg does
        var rec = new ScreenRecorder(() => Path.Combine(Environment.SystemDirectory, "cmd.exe")) { Only = new() { new(ScreenRecorder.Source.Gdi, ScreenRecorder.Software) } };
        var r = new Isola.Native.RECT { Right = 400, Bottom = 300 };
        System.Diagnostics.Process p = null;
        try
        {
            True(rec.StartAsync(0, r, r, ScreenRecorder.Format.Gif, false, dir).GetAwaiter().GetResult(), "going");
            p = rec.Going; False(p.HasExited, "still running");
            True(Isola.Native.ChildJob.Holds(p), "Windows ends it with Isola");
        }
        finally { try { p?.Kill(); p?.WaitForExit(3000); } catch { } rec.Stop(cancel: true); Directory.Delete(dir, true); }
    }
}
