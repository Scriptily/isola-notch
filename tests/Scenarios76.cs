using Isola.App;
using Isola.Services;

namespace Isola.Tests;

/// <summary>Captures in Pictures and Videos, or the folders picked in Settings (December 2026).</summary>
public static partial class Scenarios
{
    [Scenario("capture: screenshots go to Pictures\\Isola and recordings to Videos\\Isola, or the folders picked; a folder that can't be written to never costs one")]
    public static void CapturesHaveTheirFolders()
    {
        string dir = NewDir("capdirs"), spare = Path.Combine(dir, "own"), blocked = Path.Combine(dir, "file"); File.WriteAllText(blocked, "x");
        try
        {
            var c = new Config { ScreenshotFolder = @"D:\Shots", RecordingFolder = "clips" }; c.Normalize();
            Eq(@"D:\Shots", CaptureFiles.Screenshots(c), "the one picked"); Eq("", c.RecordingFolder, "half a path isn't one: the usual");
            if (!Paths.Apart)
            {
                Eq(Path.Combine(KnownFolders.Videos, "Isola"), CaptureFiles.Recordings(c), "recordings with the user's videos");
                Eq(Path.Combine(KnownFolders.Pictures, "Isola"), CaptureFiles.Screenshots(new Config()), "screenshots with the user's pictures");
            }
            True(Directory.Exists(KnownFolders.Pictures) && Directory.Exists(KnownFolders.Videos) && KnownFolders.Pictures != KnownFolders.Videos, "Windows' own folders for them");

            string at = Path.Combine(dir, "new", "one");
            Eq(at, CaptureFiles.Usable(at, spare), "made when it isn't there"); Eq(0, Directory.GetFiles(at).Length, "with nothing left in it by trying");
            Eq(spare, CaptureFiles.Usable(blocked, spare), "one that can't be written to: Isola's own");
            string shot = App.App.SaveScreenshot(new byte[] { 7 }, out string unsaved, blocked, spare: spare);
            Eq(spare, Path.GetDirectoryName(shot), "the screenshot is kept all the same"); Eq(null, unsaved, "and isn't called unsaved");
            string made = Path.Combine(dir, "made.mp4"); File.WriteAllText(made, "video");
            string put = CaptureFiles.Put(made, Path.Combine(blocked, "Recording 1.mp4"), spare);
            Eq(Path.Combine(spare, "Recording 1.mp4"), put, "and the recording"); Eq("video", File.ReadAllText(put), "whole");

            // one cut off by a power cut goes where recordings go now
            string piece = Path.Combine(dir, "p.mkv"), notes = Path.Combine(dir, "n.json"); 
            foreach (var (folder, want) in new[] { (at, at), (blocked, spare) })
            {
                File.WriteAllBytes(piece, new byte[4000]);
                Isola.Shared.Vault.WriteText(notes, "{\"output\":\"C:\\\\Old\\\\Recording 9.mp4\",\"gif\":false,\"sound\":false,\"look\":1,\"pieces\":[{\"file\":\"" + piece.Replace("\\", "\\\\") + "\"}]}");
                Eq(Path.Combine(want, "Recording 9.mkv"), ScreenRecorder.FinishLeft(notes, Path.Combine(dir, "none.exe"), folder, spare), "a recovered one");
            }

            // a piece that can't be put anywhere: said, never thrown away with the rest
            var parts = new List<string> { piece, Path.Combine(dir, "p2.mkv") }; File.WriteAllText(parts[1], "second");
            bool threw = false; try { ScreenRecorder.KeepBeside(parts, Path.Combine(blocked, "Recording 2.mp4")); } catch (IOException) { threw = true; } catch (UnauthorizedAccessException) { threw = true; }
            True(threw && File.Exists(Path.Combine(dir, "p2.mkv")), "the piece is still there");

            Eq("800 × 600 · saved in Pictures\\Isola", Alerts.Screenshot(800, 600, true, @"C:\Users\someone\Pictures\Isola\a.png", null, null, null, @"C:\Users\someone\Pictures\Isola").Subtitle, "the notice says where");
            Eq("3 MB · saved in D:\\Clips", Alerts.Recorded(@"D:\Clips\a.mp4", 3_000_000, true, null, null, @"D:\Clips").Subtitle, "whichever it is");
            Eq("3 MB · kept in Isola's folder; can't save in D:\\Clips", Alerts.Recorded(Path.Combine(spare, "a.mp4"), 3_000_000, true, null, null, @"D:\Clips").Subtitle, "and when it couldn't be");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Scenario("captures from earlier versions move to their new folders whole, with nothing overwritten and the shelf still finding them; what's in use or just made waits")]
    public static void OldCapturesMove()
    {
        string dir = NewDir("capmove"), old = Path.Combine(dir, "Captures"), pics = Path.Combine(dir, "Pictures", "Isola"), vids = Path.Combine(dir, "Videos", "Isola");
        Directory.CreateDirectory(old); Directory.CreateDirectory(pics);
        try
        {
            var then = new DateTime(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc);
            string Old(string name, string text, bool aged = true) { string f = Path.Combine(old, name); File.WriteAllText(f, text); if (aged) { File.SetCreationTimeUtc(f, then); File.SetLastWriteTimeUtc(f, then); } return f; }
            string a = Old("Screenshot 1.png", "one"), b = Old("Recording 1.mp4", "film"), g = Old("Recording 2.gif", "gif"), fresh = Old("Screenshot 2.png", "new", aged: false),
                taken = Old("Screenshot 3.png", "mine"), half = Old("Screenshot 4.png", "same"), busy = Old("Recording 3.mp4", "busy"), other = Old("notes.txt", "x");
            File.WriteAllText(Path.Combine(pics, "Screenshot 3.png"), "another"); File.WriteAllText(Path.Combine(pics, "Screenshot 4.png"), "same");
            var shelf = new ShelfStore(Path.Combine(dir, "shelf.json")); shelf.Items.Clear();
            foreach (var f in new[] { a, taken, fresh, other }) shelf.Items.Add(new ShelfItem { Kind = "file", Path = f });

            // nowhere to put them: all of them stay
            string blocked = Path.Combine(dir, "file"); File.WriteAllText(blocked, "x");
            Eq(0, CaptureFiles.MoveOut(old, blocked, blocked).Count, "can't be written to: nothing moves"); Eq(8, Directory.GetFiles(old).Length, "nothing lost");
            Eq(0, CaptureFiles.MoveOut(old, old, old).Count, "Isola's own folder picked: they're home already");

            Dictionary<string, string> moved;
            using (File.Open(g, FileMode.Open, FileAccess.Read, FileShare.Read)) moved = CaptureFiles.MoveOut(old, pics, vids, f => f == busy);
            Eq("one", File.ReadAllText(Path.Combine(pics, "Screenshot 1.png")), "a screenshot to Pictures"); Eq("film", File.ReadAllText(Path.Combine(vids, "Recording 1.mp4")), "a recording to Videos");
            Eq(then, File.GetCreationTimeUtc(Path.Combine(vids, "Recording 1.mp4")), "still from the day it was made");
            Eq("another", File.ReadAllText(Path.Combine(pics, "Screenshot 3.png")), "the one already there untouched"); Eq("mine", File.ReadAllText(Path.Combine(pics, "Screenshot 3 (2).png")), "and this one beside it");
            False(File.Exists(half) || File.Exists(Path.Combine(pics, "Screenshot 4 (2).png")), "copied before a power cut: not twice");
            True(File.Exists(fresh) && File.Exists(g) && File.Exists(busy) && File.Exists(other), "just made (it may be on the clipboard), open somewhere, being converted, not a capture: left alone");

            shelf.Follow(old, moved, pics, vids);
            Eq(Path.Combine(pics, "Screenshot 1.png"), shelf.Items[0].Path, "the shelf's follows"); Eq(Path.Combine(pics, "Screenshot 3 (2).png"), shelf.Items[1].Path, "to its own, not its namesake");
            True(shelf.Items[2].Path == fresh && shelf.Items[3].Path == other, "the others stay");
            LaterFile.Flush();
            var again = new ShelfStore(Path.Combine(dir, "shelf.json")); Eq(Path.Combine(pics, "Screenshot 1.png"), again.Items[0].Path, "and it's saved");

            // closed right after the move, before the shelf was told: found by name at the next start
            var late = new ShelfStore(Path.Combine(dir, "late.json")); late.Items.Add(new ShelfItem { Kind = "file", Path = b });
            late.Follow(old, new Dictionary<string, string>(), pics, vids); Eq(Path.Combine(vids, "Recording 1.mp4"), late.Items[0].Path, "found all the same");

            File.Delete(other); moved = CaptureFiles.MoveOut(old, pics, vids, now: DateTime.UtcNow.AddHours(2));
            Eq(3, moved.Count, "the rest at a later start"); False(Directory.Exists(old), "and the empty folder goes");
            var note = Alerts.CapturesMoved(new[] { @"C:\Users\someone\Pictures\Isola\a.png", @"C:\Users\someone\Videos\Isola\b.mp4", @"C:\Users\someone\Pictures\Isola\c.png" });
            Eq("Your 3 captures moved|Now in Pictures\\Isola and Videos\\Isola|Open Pictures,Open Videos", $"{note.Title}|{note.Subtitle}|{string.Join(",", note.Actions.Select(x => x.Label))}", "said once, with a way there");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Scenario("Settings -> Capture: a folder for screenshots and one for recordings, typed, pasted or picked; one Isola can't save in isn't taken, and an empty box is the usual one")]
    public static void CaptureFoldersInSettings()
    {
        string dir = NewDir("capset"), blocked = Path.Combine(dir, "file"), mine = Path.Combine(dir, "Clips"); File.WriteAllText(blocked, "x");
        try
        {
            using var rig = new SettingsRig(new Hub());
            string give = null, asked = null; rig.W.PickFolder = (_, title, _) => { asked = title; return give; };
            void Settle() { rig.Frames(4); for (int i = 0; i < 500 && rig.W.CheckingPathForTest; i++) { Thread.Sleep(2); rig.Frame(); } rig.Frames(20); }
            void Click(string zone) { rig.Frames(2); rig.W.UxForTest.Find(zone).Click(); Settle(); }
            void Focus(string id) { rig.Frames(2); var z = rig.W.UxForTest.Find("f:" + id); z.Drag(z.Box.X + 20, z.Box.CY, false); z.Drag(z.Box.X + 20, z.Box.CY, true); rig.Frames(2); }
            void Type(string id, string text, int then = 0x0D) { Focus(id); rig.W.SetFieldForTest(id, text); rig.Frames(3); if (then != 0) rig.W.KeyForTest(then); Settle(); }
            string usual = CaptureFiles.Recordings(new Config());
            rig.W.GoTo("Capture"); rig.Frames(40); rig.Shot("capture-folders");
            Eq(usual, rig.W.FieldTextForTest("recfolder"), "the box says where they go now"); False(rig.Has("path:usual:recfolder"), "the usual one: nothing to put back");

            Click("path:pick:recfolder"); Eq("Save recordings to", asked, "Windows' own picker"); Eq("", rig.Cfg.RecordingFolder, "canceled: as it was");
            give = mine; Click("path:pick:recfolder"); Eq(mine, rig.Cfg.RecordingFolder, "picked"); Eq("", rig.Cfg.ScreenshotFolder, "the other one its own"); rig.Shot("capture-folders-picked");
            Click("path:usual:recfolder"); Eq("", rig.Cfg.RecordingFolder, "and back to the usual");

            Type("recfolder", "\"" + mine.Replace('\\', '/') + "/\""); Eq(mine, rig.Cfg.RecordingFolder, "pasted in quotes, with forward slashes"); Eq(mine, rig.W.FieldTextForTest("recfolder"), "tidied in the box");
            int applied = rig.Applies; Focus("recfolder"); foreach (var part in new[] { Path.Combine(dir, "N"), Path.Combine(dir, "New"), Path.Combine(dir, "New one") }) { rig.W.SetFieldForTest("recfolder", part); Settle(); }
            rig.Shot("capture-folders-typing"); Eq(applied, rig.Applies, "nothing saved half typed"); False(Directory.Exists(Path.Combine(dir, "N")), "and no folder made of it");
            rig.W.GoTo("Games"); Settle(); Eq(Path.Combine(dir, "New one"), rig.Cfg.RecordingFolder, "gone to another page: what was typed counts"); True(Directory.Exists(Path.Combine(dir, "New one")), "made when it isn't there");
            rig.W.GoTo("Capture"); rig.Frames(5);
            Type("recfolder", mine, 0x1B); Eq(Path.Combine(dir, "New one"), rig.Cfg.RecordingFolder, "Esc: as it was"); Eq(Path.Combine(dir, "New one"), rig.W.FieldTextForTest("recfolder"), "in the box too");
            Type("recfolder", blocked); Eq(Path.Combine(dir, "New one"), rig.Cfg.RecordingFolder, "can't be written to: not taken"); Eq(blocked, rig.W.FieldTextForTest("recfolder"), "still there to put right"); rig.Shot("capture-folders-refused");
            Type("shotfolder", "Clips"); Eq("", rig.Cfg.ScreenshotFolder, "half a path: not taken"); rig.Shot("capture-folders-half");
            Type("recfolder", ""); Eq("", rig.Cfg.RecordingFolder, "emptied: the usual one"); Eq(usual, rig.W.FieldTextForTest("recfolder"), "which it then says");
            Eq(@"D:\", SettingsWindow.CleanPath(" d: ").ToUpperInvariant(), "a drive"); Eq(Path.Combine(Path.GetTempPath(), "a"), SettingsWindow.CleanPath("%TEMP%\\a"), "%TEMP%"); Eq(null, SettingsWindow.CleanPath("a\0b"), "nonsense");

            rig.Cfg = new Config { ScreenshotFolder = @"\\media-server\shared\Family and friends\A folder with quite a long name\Pictures of the screen\2026\December" };
            using var far = new SettingsRig(new Hub(), rig.Cfg); far.W.GoTo("Capture"); far.Frames(40); far.Shot("capture-folders-long");
            // Downloads: a folder or the shelf, in the same way
            rig.W.GoTo("Downloads"); rig.Frames(40); rig.Shot("downloads-folder");
            string Where() => rig.Cfg.DownloadTo + "|" + rig.Cfg.DownloadFolder;
            Eq(KnownFolders.Downloads, rig.W.FieldTextForTest("dlfolder"), "the user's Downloads until another is given"); False(rig.Has("path:usual:dlfolder"), "nothing to put back");
            Type("dlfolder", mine); Eq("folder|" + mine, Where(), "another one"); rig.Shot("downloads-folder-own");
            Click("seg:dlto1"); Eq("shelf|" + mine, Where(), "the shelf"); rig.Frames(30); rig.Shot("downloads-shelf"); { string was = asked = null; rig.W.UxForTest.Find("path:pick:dlfolder")?.Click?.Invoke(); Eq(was, asked, "its folder rests"); }
            Click("seg:dlto0"); Eq("folder|" + mine, Where(), "back to the folder, still the same one");
            Click("path:usual:dlfolder"); Eq("downloads|", Where(), "and to Downloads"); Click("seg:dlto1"); Click("seg:dlto0"); Eq("downloads|", Where(), "a folder with none given is Downloads");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Scenario("no setting's description points to something above or below it: in search results it's on its own")]
    public static void SettingsMakeSenseAlone()
    {
        int seen = 0; var points = new HashSet<string>();
        foreach (var cfg in new[] { new Config(), new Config { DownloadTo = "shelf", Theme = "glass", IdleFace = "clock" } })
        {
            using var rig = new SettingsRig(new Hub(), cfg);
            rig.W.TypeSearchForTest("a"); rig.Frames(3);
            foreach (var (id, title, sub) in rig.W.EntriesForTest) { seen++; if (System.Text.RegularExpressions.Regex.IsMatch(title + " " + sub, @"\b(below|above)\b")) points.Add($"{id}: {sub}"); }
        }
        True(seen > 150, "every setting looked at: " + seen);
        True(points.Count == 0, string.Join("\n", points));
    }

    [Scenario("Settings search: a folder's path is changed right in the results, which stay as they are")]
    public static void CaptureFoldersInSearch()
    {
        string dir = NewDir("capsearch"), mine = Path.Combine(dir, "Clips"), two = Path.Combine(dir, "Two"), blocked = Path.Combine(dir, "file"); File.WriteAllText(blocked, "x");
        try
        {
            using var rig = new SettingsRig(new Hub());
            void Settle() { rig.Frames(4); for (int i = 0; i < 500 && rig.W.CheckingPathForTest; i++) { Thread.Sleep(2); rig.Frame(); } rig.Frames(20); }
            void Search(string q) { rig.W.FocusSearchForTest(); rig.Frames(2); for (int i = 0; i < 40; i++) rig.W.KeyForTest(8); rig.W.TypeForTest(q); rig.Frames(20); }
            void Type(string id, string text) { var z = rig.W.UxForTest.Find("f:" + id); z.Drag(z.Box.X + 20, z.Box.CY, false); z.Drag(z.Box.X + 20, z.Box.CY, true); rig.Frames(2); rig.W.SetFieldForTest(id, text); rig.Frames(3); }
            foreach (var q in new[] { "folder", "path", "save recordings", "gif" }) { Search(q); True(rig.Has("f:recfolder"), $"\"{q}\" finds it"); }
            Search("folder"); True(rig.Has("f:shotfolder") && rig.Has("f:dlfolder"), "all three");
            Type("recfolder", mine); Eq("", rig.Cfg.RecordingFolder, "not half typed"); rig.W.KeyForTest(0x0D); Settle();
            Eq(mine, rig.Cfg.RecordingFolder, "Enter in the results"); True(rig.Has("f:recfolder") && rig.Has("path:usual:recfolder"), "the results still there, with the way back");
            Type("recfolder", blocked); rig.W.KeyForTest(0x0D); Settle(); Eq(mine, rig.Cfg.RecordingFolder, "one it can't save in isn't taken here either"); True(rig.Has("f:recfolder"), "and the row stays");
            Type("recfolder", two); rig.W.FocusSearchForTest(); Settle(); Eq(two, rig.Cfg.RecordingFolder, "left for the search box: it counts");
            Type("recfolder", mine); Search("volume"); Settle(); Eq(mine, rig.Cfg.RecordingFolder, "searched on, the row gone: it counts too");
        }
        finally { Directory.Delete(dir, true); }
    }
}
