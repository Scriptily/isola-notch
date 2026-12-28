using System.Diagnostics;
using System.Text;
using Isola.Services.Voice;

/// <summary>
/// The announcing voice by hand, with a downloaded voice's folder: how it reads a list of texts (to hold against the
/// voice's own package, line by line), and how it sounds and how fast.
/// </summary>
static class VoiceCheck
{
    /// <summary>Lines of "language, tab, text" in; "language, text, phonemes" out.</summary>
    public static int Read(string dir, string from, string to)
    {
        using var s = new Speaker(dir, 2);
        var o = new StringBuilder();
        foreach (var line in File.ReadLines(from))
        {
            var p = line.Split('\t', 2);
            if (p.Length == 2) o.Append(p[0]).Append('\t').Append(p[1]).Append('\t').Append(p[0] == "en" ? SpokenText.Normalize(p[1]) : p[1]).Append('\t').Append(s.Phonemes(p[0], p[1])).Append('\n');
        }
        File.WriteAllText(to, o.ToString());
        return 0;
    }

    public static int Say(string dir, string language, string voice, string text, string wav)
    {
        var t = Stopwatch.StartNew();
        using var s = new Speaker(dir, 2);
        s.Load(language);
        Console.WriteLine($"loaded in {t.ElapsedMilliseconds} ms");
        t.Restart();
        var all = new List<float>();
        foreach (var piece in s.Say(language, voice, text, () => false)) { Console.WriteLine($"  {t.ElapsedMilliseconds} ms: {piece.Length / (double)Speaker.Rate:0.00} s"); all.AddRange(piece); }
        Wav(wav, all.Select(f => (short)(Math.Clamp(f, -1, 1) * 32767)).ToArray());
        Console.WriteLine($"peak memory {Process.GetCurrentProcess().PeakWorkingSet64 / 1_000_000} MB");
        return 0;
    }

    static readonly Dictionary<string, string> hello = new()
    {
        ["en"] = "Hi, I'm {0}. I'll read your notifications.", ["de"] = "Hallo, ich bin {0}. Ich lese deine Benachrichtigungen vor.",
        ["es"] = "Hola, soy {0}. Voy a leer tus notificaciones.", ["fr"] = "Bonjour, je suis {0}. Je lirai vos notifications.",
        ["hi"] = "नमस्ते, मेरा नाम {0} है। आपकी सूचनाएँ मैं पढ़ूँगी।", ["it"] = "Ciao, sono {0}. Leggerò le tue notifiche.",
        ["pt"] = "Olá, eu sou {0}. Vou ler as suas notificações.", ["ru"] = "Привет, меня зовут {0}. Я буду читать ваши уведомления.",
    };
    // a name in the language's own letters, or eSpeak says it as an English word
    static readonly Dictionary<string, string> native = new()
    {
        ["olga"] = "Ольга", ["tatiana"] = "Татьяна", ["sergei"] = "Сергей", ["alexei"] = "Алексей", ["priya"] = "प्रिया", ["ananya"] = "अनन्या", ["arjun"] = "अर्जुन", ["vikram"] = "विक्रम",
    };

    /// <summary>Makes assets/voice-samples.bin: every voice introducing itself, for the previews in Settings before anything is downloaded.</summary>
    public static int Samples(string dir, string to, string wavs)
    {
        to = Path.GetFullPath(to);   // eSpeak moves to its own folder
        using var s = new Speaker(dir, 4);
        var all = new List<(string, byte[])>();
        foreach (var v in Voices.All.OrderBy(v => v.Language))
        {
            string line = string.Format(hello[v.Language], native.GetValueOrDefault(v.Key, v.Name));
            if (v.Language == "hi" && v.About == "Man") line = line.Replace("पढ़ूँगी", "पढ़ूँगा");
            var sound = s.Say(v.Language, v.Key, line, () => false).SelectMany(p => p).ToArray();
            // without the pause the model leaves around it: a click answers at once, and the file is smaller
            int from = Math.Max(0, Array.FindIndex(sound, f => Math.Abs(f) > 0.01f) - 480), to2 = Math.Min(sound.Length, Array.FindLastIndex(sound, f => Math.Abs(f) > 0.01f) + 1200);
            sound = sound[from..to2];
            var pcm = VoiceSamples.Level(sound);
            var b = VoiceSamples.Pack(pcm);
            all.Add((v.Key, b));
            Console.WriteLine($"{v.Key}: {pcm.Length / 24000.0:0.0} s, {b.Length} bytes, peak {pcm.Max(x => Math.Abs((int)x))}");
            if (wavs != null) Wav(Path.Combine(wavs, v.Language + "-" + v.Key + ".wav"), VoiceSamples.Unpack(b));
        }
        File.WriteAllBytes(to, VoiceSamples.Bundle(all));
        return 0;
    }

    static void Wav(string to, short[] pcm)
    {
        using var w = new BinaryWriter(File.Create(to));
        int n = pcm.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + n); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Speaker.Rate); w.Write(Speaker.Rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n);
        foreach (short f in pcm) w.Write(f);
    }

    /// <summary>The helper process of a built Isola, asked for things as the island would: how long until the first sound, and what it leaves behind.</summary>
    public static int Client(string exe, string dir)
    {
        Isola.App.Ui.Reset();
        var c = new VoiceClient(dir) { Exe = exe };
        void Ask(string l, string v, string text, bool cancel = false)
        {
            var t = Stopwatch.StartNew(); bool over = false; double sound = 0; long first = -1;
            int id = c.Make(l, v, text, p => { if (first < 0) first = t.ElapsedMilliseconds; sound += p.Length / (double)Speaker.Rate; }, ok => { over = true; Console.WriteLine($"{l} {v}: first sound {first} ms, all {t.ElapsedMilliseconds} ms, {sound:0.0} s of it, {(ok ? "well" : "FAILED")} | {text}"); });
            if (cancel) { Thread.Sleep(20); c.Cancel(id); Console.WriteLine("canceled"); return; }
            while (!over && t.ElapsedMilliseconds < 60_000) { Isola.App.Ui.Drain(); Thread.Sleep(2); }
        }
        Ask("en", "serena", "Discord. Sam."); Ask("en", "serena", "Messages. Alex. Are we still on for lunch at one?"); Ask("en", "danny", "Outlook. Design review starts in ten minutes.");
        Ask("en", "serena", "Discord. Canceled.", true); Ask("de", "anna", "WhatsApp. Dein Paket kommt heute."); Ask("en", "otis", "Discord sent you a notification."); Ask("en", "nobody", "No such voice.");
        Ask("en", "serena", "Still here.");
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe))) if (p.MainModule?.FileName == exe) Console.WriteLine($"helper: {p.WorkingSet64 / 1_000_000} MB, peak {p.PeakWorkingSet64 / 1_000_000} MB, {p.TotalProcessorTime.TotalSeconds:0.0} s of processor");
        c.Close(); Thread.Sleep(300); Isola.App.Ui.Drain();
        Console.WriteLine("closed: " + !c.Running);
        return 0;
    }
}
