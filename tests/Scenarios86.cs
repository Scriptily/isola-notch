using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using Isola.App;
using Isola.Services;
using Isola.Services.Voice;
using Isola.Render;

namespace Isola.Tests;

/// <summary>Announce notifications: what's said, in which language, when, and what stops it.</summary>
public static partial class Scenarios
{
    [Scenario("announcing: numbers, times, money and dates are said as words")]
    public static void NumbersInWords()
    {
        foreach (var (text, said) in new[]
        {
            ("Sam sent you 3 photos at 3:45pm.", "Sam sent you three photos at three forty-five PM."),
            ("Dinner at 7pm", "Dinner at seven PM"), ("07:05", "seven oh five"), ("12:00", "twelve o'clock"),
            ("You spent $42.50", "You spent forty-two dollars and fifty cents"), ("$1", "one dollar"), ("$1.2B", "one point two billion dollars"),
            ("2026-10-13", "October thirteenth, twenty twenty-six"), ("15% & rising", "fifteen percent and rising"),
            ("1,234 books", "one thousand, two hundred and thirty-four books"), ("the 21st race", "the twenty-first race"), ("in 2005", "in two thousand and five"),
            ("Version 2.0.1", "Version two point zero point one"), ("Pages 10-15", "Pages ten to fifteen"), ("-3°C", "minus three degrees Celsius"),
            ("Dr. Lee: hello", "Doctor Lee, hello"), ("ten minutes, 15 max.", "ten minutes, fifteen maximum."), ("v1.23.4 is out", "version one point twenty-three point four is out"), ("10.0.0.1", "ten point zero point zero point one"),
            ("report_v2.docx", "report v2 dot docx"), ("on example.com.", "on example dot com."), ("order #48213", "order number four eight two one three"), ("PR #12", "PR number twelve"), ("#general", "#general"), ("see https://example.com/a", "see link"), ("99999999999999999999999", string.Join(' ', Enumerable.Repeat("nine", 23))), ("", ""),
        }) Eq(said, SpokenText.Normalize(text), text);
    }

    [Scenario("announcing: a word is said by its place in the sentence, its ending, or letter by letter; one no dictionary has, by its spelling")]
    public static void WordsInSounds()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-words-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            string F(string n, string json) { string p = Path.Combine(dir, n); File.WriteAllText(p, json); return p; }
            var e = new EnglishSounds(F("g", "{\"record\": {\"DEFAULT\": \"ɹˈɛkəɹd\", \"VERB\": \"ɹəkˈɔɹd\"},\n \"photo\": \"fˈOTO\", \"wait\": \"wˈAt\", \"box\": \"bˈɑks\", \"U\": \"jˈu\", \"S\": \"ˈɛs\", \"B\": \"bˈi\", \"to\": {\"DEFAULT\": \"tˈu\", \"None\": \"tə\"}, \"apple\": \"ˈæpᵊl\", \"key\": \"kˈi\"}"),
                F("s", "{\"zebra\": \"zˈibɹə\"}"), F("n", "{\"riley\": \"ɹˈIli\"}"), w => "<" + w + ">");
            Eq("ðə ɹˈɛkəɹd.", e.Say("The record."), "the noun"); Eq("tə ɹəkˈɔɹd", e.Say("to record"), "the verb");
            Eq("ði ˈæpᵊl", e.Say("the apple"), "the, before a vowel"); Eq("ðə kˈi", e.Say("the key"), "and not");
            Eq("fˈOTOz", e.Say("photos"), "-s"); Eq("bˈɑksᵻz", e.Say("boxes"), "-es"); Eq("wˈATᵻd", e.Say("waited"), "-ed"); Eq("wˈATɪŋ", e.Say("waiting"), "-ing");
            Eq("jˌuˌɛsbˈi", e.Say("USB"), "letter by letter"); Eq("zˈibɹə", e.Say("Zebra"), "the second dictionary"); Eq("ɹˈIli", e.Say("Riley"), "a name");
            Eq("<Qorvex>!", e.Say("Qorvex!"), "by its spelling, its mark kept"); Eq("", e.Say(""), "nothing");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Scenario("announcing: each text goes to the voice of its language, one in a language nobody reads to none, and an unsure one is read")]
    public static void LanguageOfAText()
    {
        string[] en = { "en" }, both = { "en", "es", "ru" };
        string P(string t, string[] l) => TongueOf.Pick(t, l) ?? "none";
        foreach (var t in new[] { "Sam Carter", "Lunch?", "Low battery: 15% remaining.", "Download finished: holiday_video_final.mp4 (1.2 GB).", "Bluetooth headphones connected.", "Final score: 3-2.", "3 + 4", "Thermostat set to 21 degrees.", "José invited you to a group" })
            Eq("en", P(t, en), t);
        foreach (var t in new[] { "Je pakket wordt vandaag bezorgd tussen twee en vier uur.", "Ditt paket kommer idag.", "Dein Paket kommt heute zwischen 14 und 16 Uhr.", "Tu pedido llegará mañana a las 10.", "Привет! Как дела?", "שלום עולם", "你好，在吗", "नमस्ते, आप कैसे हैं?" })
            Eq("none", P(t, en), t);
        Eq("es", P("¿Dónde estás? ¡Ya llegué!", both), "Spanish"); Eq("ru", P("Привет! Как дела?", both), "Russian"); Eq("en", P("Are you there?", both), "English among them");
        Eq("none", P("Ваше замовлення прибуде завтра, їдемо.", both), "Ukrainian isn't Russian");
        Eq("none", P("Sam: שלום עולם", en), "a name and a message it can't read");
    }

    static readonly VoiceInfo[] English = { Voices.Of("serena") };

    [Scenario("announcing: short whatever the notification holds: a long message is left out, a long title too, a code or password never said, and one it can't read says so")]
    public static void WhatIsSaid()
    {
        string W(string app, string title, string body, string read = "message") => Wording.Of(app, title, body, read, English).text;
        const string Sent = "Discord sent you a notification.";
        Eq("Sam on Discord says: On my way!", W("Discord", "Sam", "On my way!"), "all of it"); Eq("Sam just messaged you on Discord.", W("Discord", "Sam", "On my way!", "title"), "app and title"); Eq(Sent, W("Discord", "Sam", "On my way!", "app"), "the app");
        Eq("Sam just messaged you on Discord.", W("Discord", "Sam", string.Concat(Enumerable.Repeat("and then we went home ", 20))), "a long message is left out");
        Eq(Sent, W("Discord", string.Concat(Enumerable.Repeat("a very long title ", 9)), "hi"), "a long title too");
        Eq(Sent, W("Discord", string.Concat(Enumerable.Repeat("a very long title ", 9)), "", "title"), "whichever is read");
        True(W("Discord", "8472 9912 3345 1123 5542", "") == Sent, "numbers take longer to say than to write");
        foreach (int n in new[] { 1, 40, 75, 76, 200, 5000 }) True(W("App", new string('a', 1) + string.Concat(Enumerable.Repeat(" word", n / 5)), new string('b', n)).Length <= Wording.Longest + 25, $"never long ({n})");
        False(W("Bank", "Your code is 482913", "").Contains("482"), "a code in the title"); Eq("From Bank: Sign in.", W("Bank", "Sign in", "Your verification code is 482913"), "one in the message: the rest is said");
        False(W("Notes", "Wi-Fi", "password: Tr0ub4dor&3").Contains("Tr0"), "a password");
        Eq("Discord sent a notification I can't read.", W("Discord", "Sam", "Je pakket wordt vandaag bezorgd tussen twee en vier uur."), "another language");
        Eq("An app sent a notification I can't read.", W("שלום", "שלום עולם", ""), "its app's name neither");
        Eq("From Slack: Party tonight.", W("Slack", "Party tonight 🎉🎉", "", "title"), "no emoji"); Eq("From Slack: see a link.", W("Slack", "see https://example.com/x?y=1", "", "title"), "no address spelled out");
        Eq("From Spotify: New release.", W("Spotify", "Spotify", "New release"), "the app's name once"); Eq("From Mail: One. Two.", W("Mail", "One\nTwo", "", "title"), "lines are sentences"); Eq("From Mail: Soooo good!", W("Mail", "Soooooooooo good!!!!!", "", "title").Replace("Sooo ", "Soooo "), "stretched words");
        Eq("Sam just messaged you on Discord.", W("Discord", "Sam", ""), "no previews: no message to say");
        var es = Wording.Of("Discord", "¿Dónde estás? ¡Ya llegué!", "", "title", new[] { Voices.Of("serena"), Voices.Of("elena") }); Eq("elena", es.voice.Key, "its own language's voice");
        Eq("serena", Wording.Of("Discord", "Привет! Как дела?", "", "title", new[] { Voices.Of("serena"), Voices.Of("elena") }).voice.Key, "one it can't read is told by the main one");
        foreach (var l in Voices.Languages) { True(l.Unreadable.Contains("{0}"), l.Id); True(Voices.All.Count(v => v.Language == l.Id) >= 3, l.Id + " has voices"); }
        foreach (var v in Voices.All) True(VoiceSamples.Of(v.Key) is { Length: > 24000 } s && s.Max(x => Math.Abs((int)x)) > 3000, v.Key + " can be heard before it's downloaded");
        Eq(37, Voices.All.Length, "every voice there is");
    }

    // ---- the download ----
    sealed class VoiceWeb : HttpMessageHandler
    {
        public readonly Dictionary<string, byte[]> Files = new(); public bool Ranges = true, Offline; public long Sent; public readonly List<string> Asked = new();
        public Action<string> Before;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            string u = r.RequestUri.ToString(); lock (Asked) Asked.Add(u); Before?.Invoke(u);
            ct.ThrowIfCancellationRequested();
            if (Offline) throw new HttpRequestException("offline");
            var all = Files[u]; var range = r.Headers.Range.Ranges.First(); int a = (int)range.From, n = (int)(range.To - range.From) + 1;
            var m = new HttpResponseMessage(Ranges ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(Ranges ? all[a..(a + n)] : all) };
            if (Ranges) m.Content.Headers.ContentRange = new(a, a + n - 1, all.Length);
            Interlocked.Add(ref Sent, Ranges ? n : all.Length);
            return Task.FromResult(m);
        }
    }

    static (VoicePack pack, VoiceWeb web, string dir, string list) VoiceShop(bool wrong = false)
    {
        var web = new VoiceWeb(); var list = new List<string>();
        byte[] junk = new byte[300], dll = Enumerable.Range(0, 90_000).Select(i => (byte)(i / 700)).ToArray();
        var packed = new MemoryStream(); using (var d = new DeflateStream(packed, CompressionLevel.Optimal, true)) d.Write(dll);
        web.Files["https://x/pkg.whl"] = junk.Concat(packed.ToArray()).Concat(junk).ToArray();
        string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
        list.Add($"base\trun/engine.dll\thttps://x/pkg.whl\t300\t{packed.Length}\t{dll.Length}\t{(wrong ? new string('0', 64) : Sha(dll))}");
        foreach (var l in new[] { "en", "de" })
        {
            var model = Enumerable.Repeat((byte)l[0], 5000).ToArray(); web.Files[$"https://x/{l}.onnx"] = model;
            list.Add($"{l}\tkitten_{l}.onnx\thttps://x/{l}.onnx\t0\t5000\t5000\t{Sha(model)}");
            var both = new byte[2000]; Array.Fill(both, (byte)7, 1000, 1000); web.Files[$"https://x/voices_{l}.npz"] = both; int k = 0;
            foreach (var v in Voices.All.Where(v => v.Language == l).Take(2)) { list.Add($"{l}/{v.Key}\t{v.Key}.npy\thttps://x/voices_{l}.npz\t{k * 1000}\t1000\t1000\t{Sha(both[(k * 1000)..(k * 1000 + 1000)])}"); k++; }
        }
        string dir = Path.Combine(Path.GetTempPath(), "isola-voices-" + Guid.NewGuid().ToString("N")[..8]), text = string.Join("\n", list) + "\n";
        return (new VoicePack(dir, web, text), web, dir, text);
    }
    static void Settle(VoicePack p) { for (int i = 0; i < 1000 && p.Busy; i++) { Ui.Drain(); Thread.Sleep(3); } Ui.Drain(); False(p.Busy, "done"); }

    [Scenario("announcing: only the voices picked are downloaded, each file by its place in its package and checked; what doesn't match is thrown away, and removing frees only what's not in use")]
    public static void VoicesOnDemand()
    {
        Ui.Reset(); VoiceInfo serena = Voices.Of("serena"), grace = Voices.Of("grace"), anna = Voices.Of("anna");
        var (p, web, dir, list) = VoiceShop();
        try
        {
            False(p.Has(serena), "not here yet"); Eq(0, web.Asked.Count, "nothing asked for by itself");
            p.Get(new[] { serena }); True(p.Busy, "on its way"); Settle(p);
            True(p.Has(serena), "here"); Eq(90_000L, new FileInfo(Path.Combine(dir, "run", "engine.dll")).Length, "unpacked"); False(p.Has(grace) || p.Has(anna), "and no other");
            Eq("", p.Problem, "no problem"); True(web.Sent < 7500, $"not the whole package ({web.Sent} bytes)"); False(Directory.EnumerateFiles(dir, "*" + Isola.Shared.SafeFile.Part, SearchOption.AllDirectories).Any(), "nothing half done left");
            int asked = web.Asked.Count; p.Get(new[] { serena, grace }); Settle(p); True(p.Has(grace), "another voice"); Eq(asked + 1, web.Asked.Count, "only its own file");
            // a voice picked while another is on its way joins in
            Directory.Delete(dir, true); var again = new VoicePack(dir, web, list); web.Before = u => { if (u.EndsWith("en.onnx")) { web.Before = null; again.Get(new[] { serena, anna }); } };
            again.Get(new[] { serena }); Settle(again); True(again.Has(serena) && again.Has(anna), "both");
            True(again.Spare(new[] { anna }) == 6000, $"English is spare ({again.Spare(new[] { anna })})"); again.Keep(new[] { anna });
            True(again.Has(anna) && !again.Has(serena), "only the one in use stays"); Eq(0L, again.Spare(new[] { anna }), "nothing more to free");
            again.Keep(Array.Empty<VoiceInfo>()); False(Directory.Exists(dir), "all of it");
            // through a proxy that ignores ranges
            var plain = new VoicePack(dir, web, list); web.Ranges = false; plain.Get(new[] { grace }); Settle(plain); True(plain.Has(grace), "the part wanted out of the whole file"); web.Ranges = true;
            // offline, then not
            plain.Keep(Array.Empty<VoiceInfo>()); web.Offline = true; plain.Get(new[] { serena }); Settle(plain); True(plain.Problem.Contains("connection") && !plain.Has(serena), "says so: " + plain.Problem);
            web.Offline = false; plain.Get(new[] { serena }); Settle(plain); True(plain.Has(serena) && plain.Problem == "", "and works on another try");
            // a file damaged on the disk isn't one
            File.WriteAllText(Path.Combine(dir, "serena.npy"), "cut"); False(new VoicePack(dir, web, list).Has(serena), "a cut file");
            // turned off halfway, and on again before it had stopped
            plain.Keep(Array.Empty<VoiceInfo>()); web.Before = u => { if (u.EndsWith("en.onnx")) { web.Before = null; plain.Stop(); plain.Get(new[] { serena }); } };
            plain.Get(new[] { serena }); Settle(plain); True(plain.Has(serena), "stopped and wanted again");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
        var (bad, _, dir2, _) = VoiceShop(wrong: true);
        try { bad.Get(new[] { serena }); Settle(bad); False(bad.Has(serena), "a wrong file isn't used"); True(bad.Problem.Contains("match"), bad.Problem); False(File.Exists(Path.Combine(dir2, "run", "engine.dll")), "nor kept"); }
        finally { try { Directory.Delete(dir2, true); } catch { } }
        // the real list: every voice has its files, from the two places only
        using var s = typeof(VoicePack).Assembly.GetManifestResourceStream("voices.txt"); var rows = new StreamReader(s).ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r').Split('\t')).ToList();
        foreach (var v in Voices.All) Eq(1, rows.Count(r => r[0] == v.Language + "/" + v.Key && r[1] == v.Key + ".npy"), v.Key);
        True(rows.All(r => r[2].StartsWith("https://files.pythonhosted.org/") || r[2].StartsWith("https://huggingface.co/KittenML/kitten-tts-2-nano/resolve/0843ae61")), "where they come from"); True(rows.All(r => r[6].Length == 64 && !r[1].Contains("..")), "each with its checksum");
    }

    [Scenario("announcing: removing unused voices frees all of them the first time, languages never downloaded or not, and a file in use doesn't keep the others")]
    public static void RemovingVoicesFreesThemAll()
    {
        var (first, web, dir, list) = VoiceShop(); VoiceInfo serena = Voices.Of("serena"), grace = Voices.Of("grace"), anna = Voices.Of("anna");
        // as the real list has it: a language with a folder of its own, that was never downloaded, before the others
        string sha = new('0', 64); var p = new VoicePack(dir, web, $"ru\trun/lang/zle/ru\thttps://x/ru\t0\t9\t9\t{sha}\nru\tkitten_ru.onnx\thttps://x/ru2\t0\t9\t9\t{sha}\n" + list);
        try
        {
            p.Get(new[] { serena, grace, anna }); Settle(p); True(p.Has(anna) && p.Has(grace), "here"); long spare = p.Spare(new[] { serena }); Eq(7000L, spare, "German and Grace");
            Eq(spare, p.Keep(new[] { serena }), "all of it, the first time"); Eq(0L, p.Spare(new[] { serena }), "nothing left to remove"); True(p.Has(serena) && !p.Has(anna) && !p.Has(grace), "the one in use stays");
            p.Get(new[] { serena, grace, anna }); Settle(p); Directory.CreateDirectory(Path.Combine(dir, "run", "lang", "old"));
            using (File.OpenRead(Path.Combine(dir, "kitten_de.onnx"))) { p.Keep(new[] { serena }); Eq(5000L, p.Spare(new[] { serena }), "one that's open stays, the rest is gone"); p.Keep(Array.Empty<VoiceInfo>()); True(p.Spare(Array.Empty<VoiceInfo>()) == 5000, "all but the open one"); }
            False(Directory.Exists(Path.Combine(dir, "run")), "no empty folders"); p.Keep(Array.Empty<VoiceInfo>()); False(Directory.Exists(dir), "then that too");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ---- when it speaks ----
    sealed class FakeSpeaker : ISpeaker
    {
        public double Takes = 0.6; public bool Fails; public double Seconds = 2;
        public readonly List<string> Made = new(); public readonly List<int> Canceled = new(); int n;
        public int Make(string l, string v, string text, Action<short[]> piece, Action<bool> over)
        {
            int id = ++n; if (text.Length == 0) return id;
            Made.Add(text);
            Ui.After(Takes, () => { if (Canceled.Contains(id)) return; if (!Fails) { var pcm = new short[(int)(Seconds * Speaker.Rate)]; for (int i = 0; i < pcm.Length; i++) pcm[i] = (short)(8000 * Math.Sin(i * 0.05)); piece(pcm); } over(!Fails); });
            return id;
        }
        public void Cancel(int id) => Canceled.Add(id);
    }

    sealed class VoiceRig
    {
        public readonly SoundRig R; public readonly FakeSpeaker S = new(); public readonly Announcer A; public Config Cfg; public readonly List<(double at, float vol)> Said = new(); public int Hushed;
        public bool Game, Call, Lock, Phones, Here = true; public double T0;
        public VoiceRig(Config cfg = null, bool media = false)
        {
            Cfg = cfg ?? new Config(); Cfg.Announce = true; Cfg.AnnounceRead = "message";
            R = new SoundRig(Cfg); if (!media) R.Media.Current = null;
            var snd = new AlertSounds(() => Cfg, () => R.Media.Current is { Playing: true }, () => R.Heard, R.Ducker) { Play = (k, v, t) => R.Played.Add((k, v, R.Clock.Now)), Stop = () => R.Stops++, Length = (k, t) => 1, Over = (k, t) => 0.8, Silenced = () => Game };
            A = new Announcer(() => Cfg, _ => Here, S, () => R.Media.Current is { Playing: true } && R.Heard, R.Ducker)
            { Turns = 0, InGame = () => Game, InCall = () => Call, Locked = () => Lock, Headphones = () => Phones, Out = (pcm, v, lead) => Said.Add((R.Clock.Now, v)), Hush = () => Hushed++, Waking = () => 0 };
            R.Isl.SoundOn = a => A.On(a, snd.On); R.Isl.SoundOff = snd.Off; R.Isl.PutAway = A.Dismissed; R.Isl.ReadOut = A.Reads; T0 = R.Clock.Now;
        }
        public Alert Send(string key = "notif:1", string title = "Sam", string body = "hi there")
        {
            var a = SoundRig.Message(key); a.Spoken = ("Discord", title, body); a.Seconds = 6; R.Isl.Alert(a); return a;
        }
        public void Go(double s) => R.Clock.Advance(s, R.Isl);
    }

    [Scenario("announcing: the chime first, then the voice, made meanwhile; with the chime or all sounds off the voice comes on its own; a slow PC says it when it's ready, and not at all when that's too late")]
    public static void ChimeThenVoice()
    {
        var v = new VoiceRig(); v.Send(); Eq(1, v.S.Made.Count, "being made at once"); Eq("Sam on Discord says: hi there.", v.S.Made[0], "what");
        v.Go(0.7); Eq(1, v.R.Played.Count, "the chime"); Eq(0, v.Said.Count, "ready, but the chime isn't over"); v.Go(0.4); Eq(1, v.Said.Count, "then the voice"); True(Near((float)(v.Said[0].at - v.T0), 0.9f, 0.05f), $"right after it ({v.Said[0].at - v.T0:0.00} s)");
        v.Go(5); False(v.A.Speaking, "over"); Eq(1, v.Said.Count, "said once");
        var off = new VoiceRig(new Config { NotificationSound = false }); off.Send(); off.Go(0.8); Eq(0, off.R.Played.Count, "no chime"); True(off.Said.Count == 1 && off.Said[0].at - off.T0 < 0.7, "the voice as soon as it's made");
        var none = new VoiceRig(new Config { Sounds = false }); none.Send(); none.Go(1); Eq(0, none.R.Played.Count, "Island sounds off"); Eq(1, none.Said.Count, "the voice still");
        var slow = new VoiceRig(); slow.S.Takes = 5; slow.Send(); slow.Go(4); Eq(0, slow.Said.Count, "a slow PC"); slow.Go(1.2); Eq(1, slow.Said.Count, "when it's ready");
        var late = new VoiceRig(); late.S.Takes = 20; late.Send(); late.Go(25); Eq(0, late.Said.Count, "too late to be about anything"); False(late.A.Speaking, "given up"); late.S.Takes = 0.2; late.Send("notif:2"); late.Go(2); Eq(1, late.Said.Count, "the next one is said");
        var broken = new VoiceRig(); broken.S.Fails = true; broken.Send(); broken.Go(3); Eq(1, broken.R.Played.Count, "a voice that fails leaves the chime"); False(broken.A.Speaking, "and nothing waiting");
        var away = new VoiceRig { Here = false }; away.Send(); away.Go(2); Eq(0, away.S.Made.Count, "not downloaded yet: only the chime"); Eq(1, away.R.Played.Count, "chimed");
        var not = new VoiceRig(); not.Cfg.Announce = false; not.Send(); not.Go(2); Eq(0, not.S.Made.Count, "off");
        var plain = new VoiceRig(); plain.R.Isl.Alert(SoundRig.Message()); plain.Go(2); Eq(0, plain.S.Made.Count, "Isola's own notices aren't read"); var hush = SoundRig.Message("notif:9"); hush.Spoken = ("Mail", "Hi", ""); hush.Sound = null; plain.R.Isl.Alert(hush); plain.Go(8); Eq(0, plain.S.Made.Count, "nor one its app wanted silent");
    }

    [Scenario("announcing: a notification dismissed fades the voice out, or cancels it before it's heard; cleared by its app too; one whose time ran out is finished")]
    public static void DismissedStopsTheVoice()
    {
        var v = new VoiceRig(); v.Send(); v.Go(1.4); Eq(1, v.Said.Count, "speaking"); v.R.Isl.EndTransient("swiped away"); Eq(1, v.Hushed, "fades out"); v.Go(1.5); False(v.A.Speaking, "over");
        var e = new VoiceRig(); e.Send(); e.Go(0.3); e.R.Isl.EndTransient("dismissed"); Eq(1, e.S.Canceled.Count, "canceled while it was being made"); e.Go(3); Eq(0, e.Said.Count, "never heard"); Eq(0, e.Hushed, "nothing to fade");
        var c = new VoiceRig(); c.Send(); c.Go(1.4); c.R.Isl.NotificationGone("notif:1"); Eq(1, c.Hushed, "cleared in Windows");
        var t = new VoiceRig(); t.S.Seconds = 7; t.Send(); t.Go(7.5); True(t.A.Speaking && t.R.Isl.CurrentAlert != null, "its time is up, and it stays while it's read"); Eq(0, t.Hushed, "the voice goes on"); t.Go(2.5); False(t.A.Speaking, "to its end"); True(t.R.Isl.CurrentAlert == null, "and then it goes");
        // gone from the screen, still being said, and cleared then
        var g = new VoiceRig(); g.S.Seconds = 9; g.Send(); g.R.Isl.ReadOut = null; g.Go(7.5); True(g.R.Isl.CurrentAlert == null, "gone"); g.R.Isl.NotificationGone("notif:1"); Eq(1, g.Hushed, "cleared after it left the screen");
        var o = new VoiceRig(); o.Send(); o.Go(1.4); o.R.Isl.DismissAlert("notif:other"); Eq(0, o.Hushed, "another one's dismissal");
    }

    [Scenario("announcing: nothing in a call, on a locked PC, over a game unless asked for, or on speakers when only headphones are wanted; a call that rings or a lock stops it")]
    public static void WhenItKeepsQuiet()
    {
        int Heard(Action<VoiceRig> set, Config c = null) { var v = new VoiceRig(c); set(v); v.Send(); v.Go(2); return v.Said.Count; }
        Eq(1, Heard(v => { }), "as usual"); Eq(0, Heard(v => v.Call = true), "in a call"); Eq(0, Heard(v => v.Lock = true), "locked"); Eq(0, Heard(v => v.Game = true), "in a game");
        Eq(1, Heard(v => { v.Game = true; v.Cfg.AnnounceInGames = true; }), "in a game, asked for"); Eq(0, Heard(v => v.Cfg.AnnounceOnlyHeadphones = true), "speakers"); Eq(1, Heard(v => { v.Cfg.AnnounceOnlyHeadphones = true; v.Phones = true; }), "headphones");
        Eq(0, Heard(v => v.R.Isl.SetWindowsFocus(true)), "held for Windows' Focus: not on screen, not said");
        var c = new VoiceRig(); c.Send(); c.Go(0.5); c.Call = true; c.Go(2); Eq(0, c.Said.Count, "a call began during the chime");
        var r = new VoiceRig(); r.Send(); r.Go(1.4); r.R.Isl.Alert(SoundRig.Call()); r.Go(0.5); Eq(1, r.Hushed, "a call rings: the voice stops"); r.Go(1); False(r.A.Speaking, "and doesn't come back over it");
        var l = new VoiceRig(); l.Send(); l.Go(1.4); l.A.Quiet("locked"); Eq(1, l.Hushed, "the PC is locked");
    }

    [Scenario("announcing: over music the voice goes by the same settings as the chimes: under it, quieter or not at all, and the music stays down until it's over")]
    public static void VoiceOverMusic()
    {
        var v = new VoiceRig(media: true); v.Send(); v.Go(1.6); Eq(1, v.Said.Count, "said"); True(Near(v.R.Music.V, 0.8f * Ducker.Depth), $"the music is down ({v.R.Music.V:0.00})"); v.Go(0.8); True(Near(v.R.Music.V, 0.8f * Ducker.Depth), "still, while it speaks"); v.Go(3); Eq(0.8f, v.R.Music.V, "back after");
        float full = v.Said[0].vol; var q = new VoiceRig(new Config { SoundsWhilePlaying = "quiet" }, true); q.Send(); q.Go(2); True(Near(q.Said[0].vol, full * 0.35f, full * 0.02f), "quieter");
        var m = new VoiceRig(new Config { SoundsWhilePlaying = "mute" }, true); m.Send(); m.Go(2); Eq(0, m.S.Made.Count, "muted: not even made");
        var n = new VoiceRig(new Config { DuckMedia = false }, true); n.Send(); n.Go(1.6); Eq(0.8f, n.R.Music.V, "the media left alone"); Eq(1, n.Said.Count, "the voice over it");
        var d = new VoiceRig(media: true); d.Send(); d.Go(1.6); d.R.Isl.EndTransient("dismissed"); d.Go(2); Eq(0.8f, d.R.Music.V, "dismissed: the music comes back at once");
        var loud = new VoiceRig(new Config { SoundLevel = 1.5 }); loud.Send(); loud.Go(2); True(Near(loud.Said[0].vol, full * 1.5f, full * 0.05f), "the sound volume counts");
    }

    [Scenario("announcing: several at once are said one after another without a chime over the voice; many that came meanwhile, in one line")]
    public static void VoicesTakeTurns()
    {
        var v = new VoiceRig(); v.Send("notif:1", "One"); v.Go(1.5); v.Send("notif:2", "Two"); v.Go(1.6);
        var a = SoundRig.Message("notif:2"); a.Spoken = ("Discord", "Two", "");
        v.Go(10); Eq(2, v.S.Made.Count, "both said"); Eq(2, v.Said.Count, "both heard"); True(v.Said[1].at - v.Said[0].at >= 2 + Announcer.Between - 0.05, "one after the other");
        // straight at the voice: four while it's on the first
        var m = new VoiceRig(); double Chimed(Alert x) { m.R.Played.Add(("x", 1, 0)); return 0.5; }
        for (int i = 0; i < 5; i++) { var x = SoundRig.Message("notif:" + i); x.Spoken = ("Mail", "Number " + "abcde"[i], ""); m.A.On(x, Chimed); }
        Eq(1, m.R.Played.Count, "one chime, none over the voice"); m.Go(15); Eq("From Mail: Number a. | 4 more notifications from Mail.", string.Join(" | ", m.S.Made), "the first, then the rest in one line"); False(m.A.Speaking, "done");
        var w = new VoiceRig(); for (int i = 0; i < 2; i++) { var x = SoundRig.Message("notif:" + i); x.Spoken = ("Mail", "Number " + "ab"[i], ""); w.A.On(x, _ => 0); } w.A.Dismissed("notif:1"); w.Go(6); Eq(1, w.S.Made.Count, "one waiting and dismissed isn't said");
        var x2 = new VoiceRig(); x2.A.On(x2.Send(), _ => 0); x2.Go(1); x2.A.Dismissed("notif:1"); var nx = SoundRig.Message("notif:5"); nx.Spoken = ("Mail", "Next", ""); x2.A.On(nx, _ => 0); x2.Go(0.2); Eq(1, x2.S.Made.Count, "while one fades out the next waits"); x2.Go(1.5); Eq(2, x2.S.Made.Count, "then it's said");
    }

    [Scenario("announcing with notifications on screen for 5 seconds: a long one stays until it's been read, unless others wait; back to back, the voice catches up in one line instead of falling behind, and nothing chimes over it")]
    public static void VoiceKeepsUp()
    {
        VoiceRig Five(double says) { var r = new VoiceRig(new Config { AlertSeconds = 5 }); r.S.Seconds = says; return r; }
        Alert Next(VoiceRig r, int i, string app = "Mail") { var a = SoundRig.Message("notif:" + i); a.Subtitle = app; a.Spoken = (app, "Number " + "abcdefghijkl"[i], ""); a.Seconds = 5; r.R.Isl.Alert(a); return a; }
        // 5 s on screen, 8 s of voice
        var v = Five(8); Next(v, 0); v.Go(6); True(v.R.Isl.CurrentAlert != null, "still there at 6 s: there's something to dismiss"); v.Go(1); v.R.Isl.EndTransient("swiped away"); Eq(1, v.Hushed, "and dismissing it stops the voice");
        var e = Five(8); Next(e, 0); e.Go(8.5); True(e.R.Isl.CurrentAlert != null, "to the end of it"); e.Go(1.6); True(e.R.Isl.CurrentAlert == null, "then it goes");
        var s = Five(1.5); Next(s, 0); s.Go(4.8); True(s.R.Isl.CurrentAlert != null, "a short one"); s.Go(0.6); True(s.R.Isl.CurrentAlert == null, "for its 5 s, no longer");
        var stuck = Five(2); stuck.R.Isl.ReadOut = _ => true; Next(stuck, 0); stuck.Go(5 + Isola.Island.Island.ForItsVoice + 1); True(stuck.R.Isl.CurrentAlert == null, "never for good");
        // one while it's speaking: the first makes way, the second is read in full after it
        var two = Five(6); Next(two, 0); two.Go(1); Next(two, 1); two.Go(3); Eq("notif:1", two.R.Isl.CurrentAlert?.Key, "others waiting: it makes way"); two.Go(14); Eq("From Mail: Number a. | From Mail: Number b.", string.Join(" | ", two.S.Made), "both read");
        // ten, a second apart
        var ten = Five(6); for (int i = 0; i < 10; i++) { Next(ten, i); ten.Go(1); } ten.Go(40);
        Eq(1, ten.R.Played.Count(p => p.at - ten.T0 < 6), "nothing chimes over the voice"); True(ten.S.Made.Count is >= 2 and <= 6, string.Join(" | ", ten.S.Made));
        True(ten.S.Made.Skip(1).Any(t => t.Contains("more notifications from Mail")), "the rest in a line: " + string.Join(" | ", ten.S.Made));
        True(ten.Said[^1].at - ten.T0 < 32, $"and it's over soon after they are ({ten.Said[^1].at - ten.T0:0} s)"); False(ten.A.Speaking, "done"); True(ten.R.Isl.CurrentAlert == null, "the island too");
        // from different apps; one of them dismissed while the line is said
        var mix = Five(8); Next(mix, 0, "Mail"); mix.Go(1); Next(mix, 1, "Slack"); Next(mix, 2, "Discord"); mix.Go(8.6); Eq("2 more notifications.", mix.S.Made[^1], "whose, only when it's one app"); mix.A.Dismissed("notif:2"); Eq(1, mix.S.Canceled.Count, "dismissing one of them stops it");
        foreach (var l in Voices.Languages) { var one = Wording.Many(3, "Slack", new[] { Voices.First(l.Id) is var k ? Voices.Of(k) : null }).text; True(one.Contains('3') && one.Contains("Slack"), l.Id + ": " + one); }
    }

    [Scenario("Preview popups are seen and heard, not read out: with Announce notifications on, every one shows for its moment and none is said")]
    public static void PreviewIsNotReadOut()
    {
        var r = new VoiceRig(new Config { AlertSeconds = 5 }); r.S.Seconds = 5; foreach (var a in Alerts.Samples(k => r.R.Isl.DismissAlert(k), null, Col.White)) r.R.Isl.Alert(a);
        var seen = new HashSet<string>(); for (int i = 0; i < 1200; i++) { r.Go(0.1); if (r.R.Isl.CurrentAlert is { } a) seen.Add(a.Key); }
        Eq(Alerts.Samples(_ => { }, null, Col.White).Count, seen.Count, "every popup is shown"); True(r.R.Played.Count > 5, "with its sound"); Eq("", string.Join(" | ", r.S.Made), "and nothing said"); Eq(0, r.Hushed, "so nothing cut off");
        r.Send(); r.Go(2); Eq(1, r.S.Made.Count, "a real one is said again after");
    }

    [Scenario("announcing: said as a person would, by the kind of app and never the same way twice running: who wrote and where, a text, an email, an app's news; a title that's no name isn't taken for one")]
    public static void SaidLikeAPerson()
    {
        string W(string app, string title, int turn = 0, string body = "", bool again = false, bool plain = false) => Wording.Of(app, title, body, "message", English, turn, again, plain).text;
        foreach (string app in new[] { "Discord", "Steam", "Outlook", "Messages" }) Eq(3, Enumerable.Range(0, 3).Select(i => W(app, app == "Steam" ? "Download finished" : "Sam Moore", i)).Distinct().Count(), app + ": put three ways");
        Eq("New text from Sam.", W("Messages", "Sam"), "a text"); Eq("Sam says: On my way!", W("Messages", "Sam", 0, "On my way!"), "and what it says"); Eq("New email from Sam Moore. Lunch on Friday.", W("Gmail", "Sam Moore", 0, "Lunch on Friday"), "an email");
        Eq("Sam wrote in general on Discord.", W("Discord", "Sam (#general, Book Club)"), "in a channel"); Eq("Sam wrote in Family on WhatsApp. hi.", W("WhatsApp", "Sam @ Family", 0, "hi"), "in a group"); Eq("Sam just messaged you on WhatsApp.", W("WhatsApp", "Sam (3 messages)"), "how many is left out");
        Eq("Family just messaged you on WhatsApp. Sam: hi.", W("WhatsApp", "Family", 0, "Sam: hi"), "a group whose message names its writer"); Eq("Another message from Sam.", W("Discord", "Sam", 5, "", true), "the same one again");
        Eq("From Steam: Download finished.", W("Steam", "Download finished"), "an app"); Eq("Steam has news: Download finished.", W("Steam", "Download finished", 2), "another way"); Eq("Steam Deck is on sale.", W("Steam", "Steam Deck is on sale", 1), "a title with the app in it: once");
        foreach (var t in new[] { "New message in #design", "Sync failed", "You were mentioned", "3 new messages", "Party tonight", "Are you there?" }) Eq("From Slack: " + t.TrimEnd('?') + (t.EndsWith('?') ? "?" : "."), W("Slack", t, 1), "no name: " + t);
        foreach (var t in new[] { "Sam", "Dr. Ana Lee", "José", "mom", "Ana de la Cruz", "Nova", "Sam M." }) True(Wording.Named(t), "a name: " + t);
        Eq("From Outlook: Standup.", W("Outlook", "Standup", 0, "", false, true), "a calendar's reminder isn't an email from Standup");
        foreach (var l in Voices.Languages)
        {
            var v = new[] { Voices.All.First(x => x.Language == l.Id) }; var p = Phrases.In(l.Id); string name = l.Id == "hi" ? "आन्या" : l.Id == "ru" ? "Анна" : "Anna"; Func<string, string[]> own = _ => new[] { l.Id };
            var said = new List<string>(); for (int i = 0; i < 3; i++) { foreach (var app in new[] { "Discord", "Messages", "Gmail", "Steam" }) foreach (var body in new[] { "", name }) said.Add(Wording.Of(app, name, body, "message", v, own, i).text); said.Add(Wording.Of("Steam", name, "", "app", v, own, i).text); }
            said.Add(Wording.Of("Discord", name + " (#abc)", "", "title", v, own).text); said.Add(Wording.Of("Discord", name, "", "title", v, own, 0, true).text);
            foreach (var a in new Announcement[] { new("call", name), new("call", name, 0, "WhatsApp"), new("call", "555 0132"), new("call"), new("timer", "", 1), new("timer", "", 25), new("timer"), new("break"), new("break-over"), new("reminder", name), new("event", name, 5), new("event", name), new("battery", "", 15), new("agent-waits", "Claude"), new("agent-done", "Claude") }) for (int i = 0; i < 2; i++) said.Add(Wording.Own(a, "title", v, own, i).text);
            foreach (var t in said) True(t.Length > 5 && !t.Contains('{') && !t.Contains("  "), l.Id + ": " + t);
            True(new[] { p.Sent, p.Chat, p.Says, p.Text, p.TextSays, p.Mail, p.Plain, p.Reminder, p.Break }.All(w => w.Length >= 2 && w.Distinct().Count() == w.Length), l.Id + ": more than one way");
        }
        Eq("1 минуту, 3 минуты, 5 минут, 12 минут, 21 минуту", string.Join(", ", new[] { 1, 3, 5, 12, 21 }.Select(n => Phrases.In("ru").Lasting(n, "ru"))).Replace("одну", "1"), "Russian counts");
    }

    [Scenario("announcing calls and the like: a call rings, then the voice says who it is while it goes on ringing; answered, it stops; timers, reminders, events, a low battery and agents speak up too, none lost among other notifications; one switch turns them off")]
    public static void CallsAreAnnounced()
    {
        string O(Announcement a, string read = "title", params string[] voices) => Wording.Own(a, read, voices.Length == 0 ? English : voices.Select(Voices.Of).ToArray()).text;
        Eq("Sam is calling.", O(new("call", "Sam")), "who"); Eq("Sam is calling on WhatsApp.", O(new("call", "Sam", 0, "WhatsApp")), "and where"); Eq("Unknown caller.", O(new("call", "+1 415 555 0132")), "a number isn't read out"); Eq("Unknown caller.", O(new("call", "Unknown caller")), "nobody it says"); Eq("Unknown caller.", O(new("call")), "nor anything");
        Eq("Someone's calling you.", O(new("call", "שלום")), "a name it can't read"); Eq("Someone's calling you.", O(new("call", "Sam"), "app"), "no names when only the app is read"); Eq("Вам звонит Анна.", O(new("call", "Анна"), "title", "serena", "olga"), "a name for another voice");
        Eq("Time's up! Your 10 minute timer is done.", O(Alerts.Timer(600, false, null, null, null).Says), "a timer"); Eq("Time's up! Your timer is done.", O(Alerts.Timer(90, false, null, null, null).Says), "one of a minute and a half"); Eq("Your battery's at 15 percent. Time to plug in.", O(Alerts.Battery("low", 15).Says), "the battery"); Eq(null, Alerts.Battery("plugged", 15).Says, "plugging in needs no word");
        Eq("Reminder: Water the plants.", O(new("reminder", "Water the plants")), "a reminder"); Eq("You have a reminder.", O(new("reminder", "Wi-Fi password: Tr0ub4dor&3")), "never a password"); Eq("You have a reminder.", O(new("reminder", "Water the plants"), "app"), "nor its text when only the app is read");
        Eq("Standup starts in 5 minutes.", O(new("event", "Standup", 5)), "an event"); Eq("Standup is starting now.", O(new("event", "Standup")), "now"); Eq("Claude is waiting for you.", O(new("agent-waits", "Claude")), "an agent");
        NotificationItem N(string app, string scenario, params string[] lines) => new() { App = app, Title = lines[0], Body = lines.Length > 1 ? lines[1] : "", Lines = lines.ToList(), Toast = scenario == null ? null : new ToastInfo { Scenario = scenario } };
        Eq("Sam", NotificationFeed.Ringing(N("WhatsApp", null, "Sam", "Incoming voice call")), "WhatsApp's call"); Eq("Sam", NotificationFeed.Ringing(N("Teams", "incomingCall", "Sam", "Rings")), "marked as one"); Eq(null, NotificationFeed.Ringing(N("WhatsApp", null, "Sam", "call me")), "a message about one isn't");

        Alert Call(string who = "Sam") => Alerts.Call("7", who, null, null, null, null);
        var v = new VoiceRig(); v.R.Isl.Alert(Call()); Eq("Sam is calling.", v.S.Made.Single(), "made at once"); v.Go(0.7); Eq(1, v.R.Played.Count, "it rings"); Eq(0, v.Said.Count, "first"); v.Go(0.5); Eq(1, v.Said.Count, "then the voice"); Eq(0, v.R.Stops, "and it goes on ringing");
        v.R.Isl.DismissAlert("call:7"); Eq(1, v.Hushed, "answered: the voice stops"); v.Go(3); Eq(1, v.S.Made.Count, "said once");
        // while it's reading something: that makes way
        var w = new VoiceRig(); w.Send(); w.Go(1.4); w.R.Isl.Alert(Call()); Eq(1, w.Hushed, "what it was saying stops"); w.Go(2.5); Eq("Sam is calling.", w.S.Made[^1], "for who's calling"); Eq(2, w.Said.Count, "heard");
        var s = new VoiceRig(); var moving = Call(); s.R.Isl.Alert(moving); s.Go(4); s.A.On(moving, _ => 1); s.Go(3); Eq(1, s.S.Made.Count, "moving under a game's strip and back, it isn't said again");
        int Calls(Action<VoiceRig> set) { var x = new VoiceRig(); set(x); x.R.Isl.Alert(Call()); x.Go(3); Eq(1, x.R.Played.Count(p => p.kind == Sounds.Call) + (x.Game ? 1 : 0), "it rings either way"); return x.Said.Count; }
        Eq(0, Calls(x => x.Cfg.AnnounceMore = false), "switched off"); Eq(0, Calls(x => x.Call = true), "in another call"); Eq(0, Calls(x => x.Game = true), "in a game"); Eq(0, Calls(x => x.Cfg.Announce = false), "announcing is off"); Eq(1, Calls(_ => { }), "as usual");
        // a reminder that comes while others wait is said itself, not counted
        var m = new VoiceRig(); void On(Alert a) => m.A.On(a, _ => 0.5); for (int i = 0; i < 4; i++) { var x = SoundRig.Message("notif:" + i); x.Spoken = ("Mail", "Sync " + "abcd"[i], ""); On(x); if (i == 1) On(new Alert { Key = "reminder:1", Kind = "reminder", Sound = Sounds.Notice, Says = new("reminder", "Water the plants") }); }
        m.Go(20); Eq("From Mail: Sync a. | Reminder: Water the plants. | 3 more notifications from Mail.", string.Join(" | ", m.S.Made), "in its own turn");
        // the same one twice within a moment, then much later
        var g = new VoiceRig(); g.Send("notif:1", "Sam", ""); g.Go(8); g.Send("notif:2", "Sam", ""); g.Go(120); g.Send("notif:3", "Sam", ""); g.Go(5); Eq("Sam just messaged you on Discord. | Another message from Sam. | You've got a message from Sam on Discord.", string.Join(" | ", g.S.Made), "another message");
    }

    [Scenario("a ringtone steps back while the voice speaks and comes back up after, smoothly; a chime isn't touched")]
    public static void RingUnderTheVoice()
    {
        short[] ring = Enumerable.Repeat((short)16384, 9600).ToArray(); var o = new float[960 * 2];
        float Level(SoundOut.Mixer m, out float jump) { float before = o[^2]; m.Fill(o); jump = 0; float p = before; for (int i = 0; i < o.Length; i += 2) { jump = Math.Max(jump, Math.Abs(o[i] - p)); p = o[i]; } return o[^2]; }
        var m = new SoundOut.Mixer(); m.Play(ring, 1, 0, true); m.Fill(o); Eq(0.5f, o[^2], "it rings"); m.Speak(new short[48000], 1, 0); float worst = 0, at = 0;   // (a silent voice, so only the ringing is measured)
        for (int k = 0; k < 20; k++) { at = Level(m, out float j); worst = Math.Max(worst, j); } Near(0.5 * Ducker.Depth, at, 0.001, "under the voice, as low as media goes under a chime");
        for (int k = 0; k < 80; k++) { at = Level(m, out float j); worst = Math.Max(worst, j); } Near(0.5, at, 0.001, "back up after"); True(worst < 0.001f, $"no jump ({worst})");
        m.Speak(new short[48000], 1, 0); for (int k = 0; k < 20; k++) m.Fill(o); m.Hush(); for (int k = 0; k < 60; k++) m.Fill(o); Near(0.5, o[^2], 0.001, "the voice cut short: back up as well");
        var c = new SoundOut.Mixer(); c.Play(Enumerable.Repeat((short)16384, 96000).ToArray(), 1, 0, false); c.Speak(new short[48000], 1, 0); for (int k = 0; k < 20; k++) c.Fill(o); Eq(0.5f, o[^2], "a chime keeps its level");
    }

    [Scenario("announcing: a chime doesn't cut the voice, pieces join without a gap, and a dismissed one fades instead of clicking")]
    public static void VoiceHasItsOwnTrack()
    {
        var m = new SoundOut.Mixer(); short[] On(int n) => Enumerable.Repeat((short)16384, n).ToArray(); var o = new float[960 * 2];
        m.Speak(On(4800), 1, 480); m.Fill(o); Eq(0f, o[479 * 2], "silence while the output wakes"); Eq(0.5f, o[480 * 2], "then the voice"); Eq(0.5f, o[480 * 2 + 1], "in both ears");
        m.Play(new short[9600], 1, 0, false); m.Fill(o); True(o.All(x => x == 0.5f), "a chime leaves it alone"); m.Stop(); m.Fill(o); True(o.All(x => x == 0.5f), "and its end too");
        var j = new SoundOut.Mixer(); j.Speak(On(700), 1, 0); j.Speak(On(700), 1, 48000); j.Fill(o); True(o.All(x => x == 0.5f), "one piece after the other"); j.Fill(o); Eq(0f, o[^1], "over"); False(j.Busy, "done");
        var h = new SoundOut.Mixer(); h.Speak(On(48000), 1, 0); h.Fill(o); h.Hush(); float last = 0.5f, step = 0; int frames = 0;
        while (h.Speaking && frames < 48000) { h.Fill(o); for (int i = 0; i < o.Length; i += 2) { step = Math.Max(step, Math.Abs(o[i] - last)); last = o[i]; } frames += 960; }
        True(step < 0.001f, $"no jump ({step})"); True(frames / 48000.0 is > 0.2 and < 0.35, $"a quarter of a second ({frames / 48000.0:0.00})");
        h.Speak(On(480), 1, 0); h.Fill(o); Eq(0.5f, o[0], "the next is at its own level");
        // brought from the voice's rate to the island's: the same tone, twice the samples
        var t = Enumerable.Range(0, 2400).Select(i => (short)(12000 * Math.Sin(2 * Math.PI * 3000 * i / 24000))).ToArray(); var up = Announcer.Twice(t); Eq(4800, up.Length, "twice as many");
        double worst = 0; for (int i = 100; i < 4700; i++) worst = Math.Max(worst, Math.Abs(up[i] - 12000 * Math.Sin(2 * Math.PI * 3000 * i / 48000))); True(worst < 60, $"as if made at that rate ({worst:0})");
    }

    [Scenario("announcing in Settings: off to begin with; on, it picks a voice; what it reads, a voice per language with a preview, games and headphones; the sound rows stay usable for the voice alone")]
    public static void AnnounceSettings()
    {
        var (p, web, dir, _) = VoiceShop();
        try
        {
            using var rig = new SettingsRig(new Hub { Voices = p }); False(rig.Cfg.Announce, "off to begin with");
            List<string> Hits(string q) { rig.W.TypeSearchForTest(q); rig.Frames(2); return rig.W.HitsForTest; }
            True(Hits("announce").Contains("announce"), "found"); True(Hits("text to speech").Contains("announce") && Hits("siri").Contains("announce"), "by what people call it");
            rig.W.TypeSearchForTest(""); rig.W.GoTo("Notifications"); rig.Frames(40); rig.W.ScrollForTest(420); rig.Frames(60); rig.Shot("announce-off");
            rig.W.UxForTest.Find("t:announce").Click(); rig.Frames(3); True(rig.Cfg.Announce, "on"); Eq(1, rig.Cfg.AnnounceVoices.Count, "with a voice"); rig.W.WorkForTest.AnnounceVoices = new() { "serena" };
            rig.Frames(60); rig.Shot("announce-on");
            rig.W.UxForTest.Find("ch:voice:en").Click(); rig.Frames(30); rig.Shot("announce-voices"); rig.W.UxForTest.Find("choice:1").Click(); rig.W.hearingForTest = "grace"; rig.Frames(20); Eq("grace", rig.Cfg.AnnounceVoices[0], "another voice"); rig.Shot("announce-hear");
            True(rig.Has("choice:3"), "the list stays, to try the next"); rig.W.UxForTest.Find("choice:9").Click(); rig.Frames(3); Eq("otis", rig.Cfg.AnnounceVoices[0], "and the next"); rig.W.UxForTest.Find("choice:1").Click(); rig.Frames(3); Eq(10, Enumerable.Range(0, 12).Count(i => rig.Has("choice:" + i)), "one thing to press for each voice");
            Eq(0, rig.W.UxForTest.Zones.Count(z => z.Id.StartsWith("choice:hear")), "no small button inside a row"); rig.W.UxForTest.Find("choice:away").Click(); rig.Frames(3); False(rig.Has("choice:1"), "a click beside it closes it"); rig.W.hearingForTest = null;
            rig.W.UxForTest.Find("ch:annlang").Click(); rig.Frames(30); rig.Shot("announce-languages"); rig.W.UxForTest.Find("choice:0").Click(); rig.Frames(40); Eq("grace anna", string.Join(" ", rig.Cfg.AnnounceVoices), "German too"); rig.Shot("announce-two");
            rig.W.UxForTest.Find("ch:voice:de").Click(); rig.Frames(10); rig.W.UxForTest.Find("choice:4").Click(); rig.Frames(3); Eq("grace", string.Join(" ", rig.Cfg.AnnounceVoices), "and not");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
