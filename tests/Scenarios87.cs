using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;
using Isola.Services.Voice;

namespace Isola.Tests;

/// <summary>The Sound tab's live levels and microphones, and telling headphones from speakers.</summary>
public static partial class Scenarios
{
    /// <summary>The Sound tab with invented devices whose loudness the test sets.</summary>
    sealed class LevelRig : IDisposable
    {
        public readonly Island.Island Isl; public readonly FakeClock Clock; public readonly Offscreen Off; public readonly Action<double> Tick; public readonly AudioService Au = new();
        public float Music, Voice, Talk; public readonly List<string> Did = new(); public int Saves; public List<BtDevice> Paired = new(); public Func<string, IDisposable> Opens;
        sealed class Handle(Action end) : IDisposable { public void Dispose() => end(); }
        public OutputDevice Mic => Au.Inputs[0];
        public LevelRig(Config cfg = null, bool mics = true)
        {
            (Isl, _, Clock, Off, Tick) = Drawn(cfg ?? new Config(), null, isl =>
            {
                Au.MixerRead = true;
                Au.Outputs.Add(new OutputDevice { Id = "o1", Name = "Speakers", Default = true, Volume = 0.6f, Peak = () => Music }); Au.Outputs.Add(new OutputDevice { Id = "o2", Name = "Headphones", Volume = 0.3f });
                if (mics) { Au.Inputs.Add(new OutputDevice { Id = "m1", Name = "Desk microphone", Default = true, Input = true, Volume = 0.8f, Bus = "USB", Peak = () => Voice }); Au.Inputs.Add(new OutputDevice { Id = "m2", Name = "Webcam microphone", Input = true, Volume = 1 }); }
                foreach (var (k, v) in new[] { ("Music player", 0.5f), ("Browser", 1f) }) Au.Apps.Add(new AppSession { Key = k, Name = k, Volume = v, Active = true, Peaks = { () => k == "Browser" ? Talk : Music } });
                isl.Svc.Audio = Au; isl.SaveConfig = () => Saves++; isl.Svc.MuteMic = m => { Did.Add(m ? "mute" : "unmute"); return true; };
            });
            Opens = id => { lock (Did) Did.Add("on " + id); return new Handle(() => { lock (Did) Did.Add("off " + id); }); };
            Au.Listener.Now = () => Clock.Now; Au.Listener.Open = id => Opens(id);
            Tick(0.5); Isl.Expand(Isl.P.Dashboard.TabIndex("sound")); Tick(1);
        }
        /// <summary>Time passes, with a moment for what runs on other threads.</summary>
        public void Run(double s) { for (double e = 0; e < s - 1e-6; e += 0.1) { Tick(0.1); Thread.Sleep(12); Ui.Drain(); } }
        public string Log { get { lock (Did) { string s = string.Join(", ", Did); Did.Clear(); return s; } } }
        /// <summary>The color just under a slider, near its start.</summary>
        public string Under(string slider) { var b = Isl.Ux.Find(slider).Box; var px = Off.Pixels(600); int i = ((int)(b.CY + 5) * Off.PxW + (int)b.X + 20) * 4; return $"{px[i + 2]},{px[i + 1]},{px[i]}"; }
        /// <summary>How much of a slider's track the level under it covers, from the picture.</summary>
        public float Shown(string slider)
        {
            var b = Isl.Ux.Find(slider).Box; var px = Off.Pixels(600); int y = (int)(b.CY + 5), n = 0; var a = Paint.Accent(Isl);
            for (int x = (int)b.X; x < b.Right; x++) { int i = (y * Off.PxW + x) * 4; if (Math.Abs(px[i] - a.B * 255) < 60 && Math.Abs(px[i + 2] - a.R * 255) < 60 && Math.Max(px[i], px[i + 1]) > 90) n++; }
            return n / b.W;
        }
        public void Shot(string name) { if (Environment.GetEnvironmentVariable("ISOLA_SHOTS") is { Length: > 0 } dir) Off.SavePng(Path.Combine(dir, name + ".png")); }
        public void Dispose() => Off.Dispose();
    }

    [Scenario("the Sound tab: under each volume a live level, as much of the volume as is playing now; up at once, down gently, still when silent or muted")]
    public static void SoundLevels()
    {
        using var r = new LevelRig(); Eq(0f, r.Shown("appvol:Browser"), "silent: no level");
        double idle = r.Isl.P.Dashboard.AmbientInterval(r.Isl); True(idle is >= 0.05 and <= 0.1, $"looked at often enough to catch a sound starting, and no more ({idle})");
        r.Talk = 1; r.Tick(0.15); float full = r.Shown("appvol:Browser"); True(full > 0.93f, $"as loud as it goes at full volume: the whole line ({full:0.00})"); Eq(0f, r.Shown("appvol:Music player"), "each app its own");
        True(r.Isl.P.Dashboard.AmbientInterval(r.Isl) <= 1 / 30.0, "moving: drawn as fast as the visualizer");
        r.Music = 1; r.Tick(0.3); float half = r.Shown("appvol:Music player"), all = r.Shown("outvol:o1"); Near(0.5, half, 0.05, "never past the app's volume"); Near(0.6, all, 0.05, "the output's own level too"); r.Shot("sound-levels");
        r.Music = 0.1f; r.Tick(0.1); float falling = r.Shown("appvol:Music player"); r.Tick(1.5); float low = r.Shown("appvol:Music player"); True(falling > low + 0.05f, $"down gently ({falling:0.00}, then {low:0.00})"); True(low is > 0.08f and < 0.2f, "quiet is still seen: " + low);
        r.Au.Apps[1].Muted = true; r.Tick(1.5); Eq(0f, r.Shown("appvol:Browser"), "muted: nothing is heard"); r.Music = 0; r.Tick(2); Eq(0f, r.Shown("outvol:o1"), "silent again");
        r.Au.Apps.Clear(); r.Mic.Muted = true; r.Tick(0.2); Eq(1.0, r.Isl.P.Dashboard.AmbientInterval(r.Isl), "nothing could play: once a second");
    }

    [Scenario("an app's level is the color of its icon; the island's accent where the icon is black, white or grey, or there's none")]
    public static void LevelsTakeAppColors()
    {
        static byte[] Icon(params (int n, byte r, byte g, byte b)[] parts) { var o = new List<byte>(); foreach (var (n, r, g, b) in parts) for (int i = 0; i < n; i++) o.AddRange(new byte[] { b, g, r, 255 }); while (o.Count < 484 * 4) o.Add(0); return o.ToArray(); }
        var green = MediaService.IconColor(Icon((300, 30, 215, 96), (100, 0, 0, 0))) ?? default; True(green.G > 0.7f && green.R < 0.4f && green.B < 0.6f, "green: " + green);
        Eq(null, MediaService.IconColor(Icon((400, 20, 20, 20), (60, 240, 240, 240))), "black and white"); Eq(null, MediaService.IconColor(Icon((400, 128, 128, 130), (5, 255, 0, 0))), "grey with a speck of red"); Eq(null, MediaService.IconColor(Icon()), "nothing in it");
        using var r = new LevelRig();
        r.Talk = 1; r.Tick(0.3); var accent = r.Under("appvol:Browser"); Eq(r.Under("outvol:o1"), "0,0,0", "silent there"); r.Au.Apps[1].ExePath = @"C:\none\red.exe"; Dashboard(r, @"C:\none\red.exe", Icon((300, 230, 30, 40))); r.Tick(0.2); var red = r.Under("appvol:Browser");
        True(red != accent && int.Parse(red.Split(',')[0]) > 200 && int.Parse(red.Split(',')[2]) < 160, $"its icon's red ({accent}, then {red})"); r.Shot("sound-app-color");
        Dashboard(r, @"C:\none\red.exe", Icon((300, 10, 10, 10))); r.Tick(0.2); Eq(accent, r.Under("appvol:Browser"), "a black icon: the accent");
        static void Dashboard(LevelRig r, string exe, byte[] px) => DashboardPage.IconForTest(exe, px, 22, 22);
    }

    [Scenario("the Sound tab's Input: every microphone, a tap switches; volume, and a mute that's the one for every app; none connected is said")]
    public static void SoundInputs()
    {
        using var r = new LevelRig(); var ux = r.Isl.Ux; True(ux.Find("in:m1") != null && ux.Find("in:m2") != null, "all of them, with nothing to open"); True(r.Off.Pixels(600).Length > 0 && ux.Find("appvol:Browser") != null, "the apps in sight"); r.Shot("sound-inputs"); Eq(null, ux.Find("in:switch"), "no Switch"); True(ux.Find("invol:m1") != null, "the one in use with its volume"); True(ux.Find("invol:m2") != null && ux.Find("inmute:m2") != null && ux.Find("outvol:o2") != null, "and the others with theirs, pointed at or not");
        r.Au.SetVolume(0.6f); ux.Find("invol:m1").Adjust(-4); Near(0.72, r.Mic.Volume, 0.001, "its own volume"); Near(0.6, r.Au.Volume, 0.001, "and not the speakers'"); r.Au.SetVolume(0.9f); ux.Find("invol:m1").Adjust(1); Near(0.9, r.Au.Volume, 0.001, "still not");
        ux.Find("inmute:m1").Click(); r.Tick(0.5); Eq("mute", r.Log, "muted for every app"); True(r.Mic.Muted, "and shown"); r.Shot("sound-mic-muted"); ux.Find("inmute:m1").Click(); Eq("unmute", r.Log, "and back"); False(r.Mic.Muted, "shown");
        r.Isl.Svc.MuteMic = _ => false; ux.Find("inmute:m1").Click(); False(r.Mic.Muted, "Windows said no: not shown as muted");
        string tried = null; r.Au.Switch = d => { tried = d.Id; return true; }; ux.Find("in:m1").Enter?.Invoke(); Eq(null, tried, "the one in use stays"); ux.Find("in:m2").Click(); r.Run(0.5); Eq("m2", tried, "a tap on another switches to it"); True(ux.Find("in:m2") != null, "and it stays listed"); ux.Find("out:o2").Click(); r.Run(0.5); Eq("o2", tried, "as an output does");
        using var none = new LevelRig(mics: false); True(none.Isl.Ux.Find("outvol:o1") != null, "no microphone: the rest is there"); none.Shot("sound-no-mic");
    }

    [Scenario("the microphone's level: Isola listens only once asked to, only while the Sound tab is open, never to a muted or a Bluetooth one, nor while an app already does")]
    public static void MicLevelListens()
    {
        using var r = new LevelRig(); r.Run(1.5); Eq("", r.Log, "looking at the tab doesn't turn a microphone on"); r.Shot("sound-mic-offer");
        r.Isl.Ux.Find("in:m1").Click(); r.Run(0.4); True(r.Isl.Cfg.MicLevel, "a tap asks for it"); Eq(1, r.Saves, "kept"); r.Run(1); Eq("on m1", r.Log, "listening"); r.Voice = 0.5f; r.Run(0.4); float s = r.Shown("invol:m1"); True(s is > 0.55f and < 0.75f, $"how loud you are, on the whole line ({s:0.00})"); r.Shot("sound-mic-level");
        r.Run(3); Eq("", r.Log, "once"); r.Isl.Expand(r.Isl.P.Dashboard.TabIndex("system")); r.Run(1.2); Eq("off m1", r.Log, "another tab: let go"); r.Isl.Expand(r.Isl.P.Dashboard.TabIndex("sound")); r.Run(1); Eq("on m1", r.Log, "back");
        r.Isl.CloseToRest("test"); r.Run(0.3); Eq("off m1", r.Log, "closed: let go"); r.Isl.Expand(r.Isl.P.Dashboard.TabIndex("sound")); r.Run(1); Eq("on m1", r.Log, "open again");
        r.Mic.Muted = true; r.Run(1); Eq("off m1", r.Log, "muted: let go"); Eq(0f, r.Shown("invol:m1"), "nothing to show"); r.Mic.Muted = false; r.Run(1); Eq("on m1", r.Log, "and back");
        r.Mic.InUse = true; r.Run(1); Eq("off m1", r.Log, "an app has it open: Isola needn't"); True(r.Shown("invol:m1") > 0.5f, "its level goes on"); r.Mic.InUse = false;
        r.Mic.Name = "Headset (Sam's Buds)"; r.Mic.Bus = "BTHHFENUM"; r.Voice = 0; r.Run(1.5); Eq("", r.Log, "a Bluetooth one would drop the music to phone quality"); r.Shot("sound-mic-bluetooth");
        r.Mic.Name = "Desk microphone"; r.Mic.Bus = "USB"; r.Opens = _ => throw new UnauthorizedAccessException(); r.Run(1); Eq(MicListener.State.Blocked, r.Au.Listener.Current, "Windows keeps apps from it"); r.Shot("sound-mic-blocked");
        string link = null; r.Isl.OpenLink = l => link = l; r.Isl.Ux.Find("in:m1").Click(); r.Run(0.4); Eq("ms-settings:privacy-microphone", link, "a tap goes to the switch");
        // left while it was still opening: closed as soon as it's open
        using var q = new LevelRig(new Config { MicLevel = true }); q.Run(1); var _1 = q.Log; q.Isl.CloseToRest("test"); q.Run(1); _1 = q.Log; using var gate = new ManualResetEventSlim(); var plain = q.Opens; q.Opens = id => { gate.Wait(3000); return plain(id); };
        q.Isl.Expand(q.Isl.P.Dashboard.TabIndex("sound")); q.Run(1); q.Isl.CloseToRest("test"); q.Run(0.5); gate.Set(); Thread.Sleep(80); q.Run(0.3); Eq("on m1, off m1", q.Log, "not left on");
    }

    [Scenario("which microphones Isola won't listen to: Bluetooth ones however Windows lists them, and Bluetooth transmitters; wired headsets are fine")]
    public static void BluetoothMicrophones()
    {
        var box = Guid.NewGuid(); var paired = new[] { new BtDevice { Name = "Sam's Buds", ContainerId = box.ToString() } }; bool Drops(string name, string bus, uint form = 4, Guid c = default) => AudioService.DropsQuality(new OutputDevice { Input = true, Name = name, Bus = bus, Form = form, Container = c }, paired);
        True(Drops("Headset (Other)", "BTHHFENUM"), "by its bus"); True(Drops("Headset (Any)", "INTELAUDIO", 5, box), "by its device"); True(Drops("Headset (Any)", "{2101C4C0-2C15-4035-A0D0-EEC3C2277B11}", 5), "a headset on a bus that isn't a cable's"); True(Drops("Microphone (Creative BT-W6)", "USB"), "a transmitter");
        False(Drops("Headset (Gaming)", "USB", 5), "a USB headset"); False(Drops("Headset Microphone (Realtek(R) Audio)", "HDAUDIO", 5), "one in the jack"); False(Drops("Microphone Array (Realtek(R) Audio)", "HDAUDIO"), "the laptop's own"); False(Drops("Microphone Array", "INTELAUDIO"), "or on Intel's audio");
    }

    [Scenario("only through headphones: Windows' word for the output, unless you've said what it is; Settings shows which, and remembers yours for that output")]
    public static void HeadphonesOrSpeakers()
    {
        var buds = ("b", "Headphones (Buds)", true); var dongle = ("d", "Speakers (USB)", false); var none = new Dictionary<string, string>();
        True(AudioService.Private(buds, none), "headphones by Windows"); False(AudioService.Private(dongle, none), "speakers"); False(AudioService.Private(null, none), "no output"); False(AudioService.Private(buds, new() { ["b"] = "speakers" }), "yours comes first"); True(AudioService.Private(dongle, new() { ["d"] = "headphones" }), "either way");
        using var rig = new SettingsRig(new Hub(), new Config { Announce = true, AnnounceVoices = new() { "serena" } }); rig.W.heardForTest = dongle; rig.W.GoTo("Notifications"); rig.Frames(40); rig.W.ScrollForTest(700); rig.Frames(40);
        False(rig.Has("seg:annkind:0") || rig.W.UxForTest.Zones.Any(z => z.Id.Contains("annkind")), "off: nothing more to ask"); rig.W.UxForTest.Find("t:annhead").Click(); rig.Frames(40); rig.Shot("announce-headphones");
        var seg = rig.W.UxForTest.Zones.Where(z => z.Id.Contains("annkind")).ToList(); Eq(2, seg.Count, "headphones or speakers: " + string.Join(" ", seg.Select(z => z.Id))); seg[0].Click(); rig.Frames(3); Eq("headphones", rig.Cfg.OutputKinds.GetValueOrDefault("d"), "remembered for that output");
        rig.W.UxForTest.Zones.Where(z => z.Id.Contains("annkind")).ToList()[1].Click(); rig.Frames(3); Eq(0, rig.Cfg.OutputKinds.Count, "as Windows says: nothing to remember");
    }

    [Scenario("picking a voice that has to be downloaded leaves the open list where it is: before, during and after, and when it fails; an open list keeps to its side of its button")]
    public static void VoiceListHoldsStill()
    {
        var (p, web, dir, _) = VoiceShop(); using var hold = new ManualResetEventSlim(true);
        try
        {
            p.Get(new[] { Voices.Of("serena") }); Settle(p); web.Before = _ => hold.Wait(5000);
            using var rig = new SettingsRig(new Hub { Voices = p }, new Config { Announce = true, AnnounceVoices = new() { "serena" } }); rig.W.GoTo("Notifications"); rig.Frames(40); rig.W.ScrollForTest(420); rig.Frames(90);
            Box Pill() => rig.W.UxForTest.Find("ch:voice:en").Box; Box Item(int k) => rig.W.UxForTest.Find("choice:" + k).Box;
            // the button where its list only just fits under it: any lower and it goes above
            const float List = 10 * 34 + 12; float at = 420 + Pill().Bottom - (SetH - 8 - 6 - List - 20); rig.W.ScrollForTest(at); rig.Frames(90); Near(SetH - 8 - 6 - List - 20, Pill().Bottom, 1.5, "just room for it under its button");
            rig.W.UxForTest.Find("ch:voice:en").Click(); rig.Frames(40); var pill = Pill(); var item = Item(1); True(item.Y > pill.Bottom, "it hangs under");
            void Still(string when) { Near(pill.Y, Pill().Y, 0.01, when + ": the button hasn't moved"); Near(item.Y, Item(1).Y, 0.01, when + ": nor the list"); }
            hold.Reset(); rig.W.UxForTest.Find("choice:1").Click(); p.Get(new[] { Voices.Of("grace") }); True(p.Busy, "on its way");
            for (int i = 0; i < 40; i++) { rig.Frames(1); Still("downloading"); } rig.Shot("voice-downloading");
            hold.Set(); Settle(p); True(p.Has(Voices.Of("grace")), "here"); for (int i = 0; i < 40; i++) { rig.Frames(1); Still("downloaded"); } rig.Shot("voice-downloaded");
            // one that can't be downloaded: why and "Try again" come under the voices
            p.Keep(new[] { Voices.Of("serena") }); web.Offline = true; p.Get(new[] { Voices.Of("grace") }); Settle(p); True(p.Problem.Length > 0, "it failed"); for (int i = 0; i < 40; i++) { rig.Frames(1); Still("failed"); }
            rig.W.UxForTest.Find("choice:away").Click(); rig.Frames(5); True(rig.Has("b:voiceget"), "try again"); rig.Shot("voice-failed");
            // whatever moves the page under an open list, it stays on its side
            rig.W.UxForTest.Find("ch:voice:en").Click(); rig.Frames(30); rig.W.ScrollForTest(at - 60); rig.Frames(60); True(Pill().Y > pill.Y + 50, "the page moved"); True(Item(1).Y > Pill().Y, "still under"); True(Item(9).Bottom <= SetH, "inside the window");
            rig.W.UxForTest.Find("choice:away").Click(); rig.Frames(5); rig.W.UxForTest.Find("ch:voice:en").Click(); rig.Frames(30); True(Item(1).Y < Pill().Y, "opened there, it goes above");
        }
        finally { hold.Set(); try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("a settings list opens as one piece: the words at its right move with the names at its left")]
    public static void ListOpensAsOne()
    {
        var (p, _, dir, _) = VoiceShop();
        try
        {
            using var rig = new SettingsRig(new Hub { Voices = p }, new Config { Announce = true, AnnounceVoices = new() { "serena" } }); rig.W.GoTo("Notifications"); rig.Frames(40); rig.W.ScrollForTest(485); rig.Frames(60);
            rig.W.UxForTest.Find("ch:voice:en").Click(); rig.Frames(6);
            // the middle of the last row's ink, at its left (the name) and at its right (what it's like)
            (float name, float about) Rows() { var row = rig.W.UxForTest.Find("choice:9").Box; var px = rig.Off.Pixels(720); float Mid(float x0, float x1) { double sum = 0, at = 0; for (int y = (int)row.Y - 12; y < row.Bottom - 6; y++) for (int x = (int)x0; x < x1; x++) { int i = (y * rig.Off.PxW + x) * 4; int ink = Math.Max(0, px[i + 1] - Ground(px, rig.Off.PxW, (int)row.CX, y) - 3); sum += ink; at += ink * y; } return (float)(at / sum); } return (Mid(row.X + 10, row.X + 60), Mid(row.Right - 90, row.Right - 26)); }
            static int Ground(byte[] px, int w, int x, int y) => px[(y * w + x) * 4 + 1];
            rig.Shot("list-opening"); var a = Rows(); rig.Frames(60); var b = Rows();
            float n = b.name - a.name, d = b.about - a.about; True(Math.Abs(n) > 1.5f, $"it's moving ({n:0.0})"); Near(n, d, 1.2, "both by as much");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
