using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Isola.Services.Voice;

/// <summary>
/// The voice itself: Kitten TTS 2 Nano (KittenML, Apache-2.0), a small speech model that runs on the processor. Text
/// in, sound out, in the way its own package does it (kittentts2_tiny/model.py). Only ever loaded in the helper
/// process (<see cref="VoiceHost"/>): its 200-odd MB go back to Windows whole when that ends, and a fault in it can't
/// take the island along.
/// </summary>
internal sealed unsafe class Speaker : IDisposable
{
    public const int Rate = 24000;
    readonly string dir;
    readonly Onnx onnx;
    readonly Espeak espeak;
    readonly Dictionary<int, int> symbols = new();
    EnglishSounds english;
    string open; nint session;
    readonly Dictionary<string, float[]> styles = new();

    public Speaker(string dir, int threads)
    {
        this.dir = dir;
        string run = Path.Combine(dir, "run");
        // Microsoft's C++ runtime first, from the same folder: a PC nothing else has put it on doesn't have it, and
        // Windows then says only that a module is missing
        foreach (var dll in new[] { "vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll", "msvcp140_1.dll" }) NativeLibrary.Load(Path.Combine(run, dll));
        onnx = new Onnx(Path.Combine(run, "onnxruntime.dll"), threads);
        espeak = new Espeak(run);
        using var v = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir, "vocab.json")));
        foreach (var p in v.RootElement.EnumerateObject()) symbols[char.ConvertToUtf32(p.Name, 0)] = p.Value.GetInt32();
    }

    /// <summary>Has a language's model in memory, one at a time: another's takes its place.</summary>
    public void Load(string language)
    {
        if (language == "en") english ??= new EnglishSounds(Path.Combine(dir, "us_gold.json"), Path.Combine(dir, "us_silver.json"), Path.Combine(dir, "cmu_misaki_us.json"), espeak.Word);
        if (open == language) return;
        if (session != 0) { onnx.Close(session); session = 0; open = null; }
        session = onnx.Open(Path.Combine(dir, $"kitten_tts_2_nano_{language}.onnx"));
        open = language;
    }

    /// <summary>A text's sounds as the model reads them.</summary>
    public string Phonemes(string language, string text)
    {
        Load(language);
        string ps = language == "en" ? english.Say(SpokenText.Normalize(text)) : espeak.Say(language, text);
        return string.Concat(ps.Where(c => symbols.ContainsKey(c)));
    }

    const int Longest = 350;
    static readonly Regex Sentences = new(@"(?<=[.!?…।])\s+", RegexOptions.CultureInvariant);

    /// <summary>
    /// Says a text, a piece at a time as each is ready: a first short sentence is heard while the rest is still being
    /// made. Stops between pieces when <paramref name="stop"/> says so.
    /// </summary>
    public IEnumerable<float[]> Say(string language, string voice, string text, Func<bool> stop)
    {
        Load(language);
        var pieces = new List<string>();
        foreach (var sentence in Sentences.Split(text))
        {
            string ps = Phonemes(language, sentence);
            if (!ps.Any(c => !char.IsWhiteSpace(c) && !char.IsPunctuation(c))) continue;
            // a very short one reads better with its neighbor than alone
            if (pieces.Count > 0 && (pieces[^1].Length < 40 || ps.Length < 25) && pieces[^1].Length + ps.Length < Longest) { pieces[^1] += " " + ps; continue; }
            while (ps.Length > Longest) { int cut = ps.LastIndexOf(' ', Longest); if (cut <= 0) cut = Longest; pieces.Add(ps[..cut]); ps = ps[cut..].Trim(); }
            if (ps.Length > 0) pieces.Add(ps);
        }
        for (int i = 0; i < pieces.Count && !stop(); i++) yield return Piece(voice, pieces[i], i == 0, i < pieces.Count - 1);
    }

    float[] Piece(string voice, string ps, bool first, bool more)
    {
        var tokens = new List<long> { 0 };
        tokens.AddRange(ps.Select(c => (long)symbols[c])); tokens.Add(10); tokens.Add(0);
        var style = Style(voice);
        int row = Math.Min(tokens.Count - 1, style.Length / 256 - 1);
        var (w, lengths) = onnx.Speak(session, tokens.ToArray(), style[(row * 256)..((row + 1) * 256)], 1);
        // the pause it leaves before and after belongs to the first piece only; the rest follow at a sentence's own gap
        int per = Math.Max(1, (int)Math.Round(w.Length / (double)Math.Max(1, lengths.Sum())));
        int lead = first ? 0 : (int)Math.Max(0, lengths[0] - 1) * per, trail = (int)Math.Max(0, lengths[^1] - 1) * per;
        if (lead + trail + per >= w.Length) lead = trail = 0;
        int n = w.Length - lead - trail, fade = Math.Min(120, n / 8);
        var o = new float[n + (more ? (int)(0.15 * Rate) : 0)];
        for (int i = 0; i < n; i++) o[i] = Math.Clamp(w[lead + i], -1, 1);
        for (int i = 0; i < fade; i++) { float k = i / (float)Math.Max(1, fade - 1); o[i] *= k; o[n - 1 - i] *= k; }
        return o;
    }

    /// <summary>A voice: a table of 510 styles, one for each length of text (a NumPy file of 32-bit floats).</summary>
    float[] Style(string voice)
    {
        if (styles.TryGetValue(voice, out var s)) return s;
        byte[] b = File.ReadAllBytes(Path.Combine(dir, voice + ".npy"));
        int from = 10 + BitConverter.ToUInt16(b, 8);
        return styles[voice] = MemoryMarshal.Cast<byte, float>(b.AsSpan(from)).ToArray();
    }

    public void Dispose() { if (session != 0) onnx.Close(session); onnx.Dispose(); }
}
