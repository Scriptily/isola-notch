using System.Reflection;
using System.Text;

namespace Isola.Services.Voice;

/// <summary>
/// Every voice saying hello, shipped with Isola so that one can be heard before it's downloaded. Four bits a sample
/// (IMA ADPCM, as old as Windows): speech at 24 kHz comes out as good, at a quarter of the size, and unpacking it needs
/// nothing Windows may be missing (its AAC decoder isn't in the N editions).
/// </summary>
public static class VoiceSamples
{
    static readonly int[] steps =
    {
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449,
        494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442,
        11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
    };
    static readonly int[] moves = { -1, -1, -1, -1, 2, 4, 6, 8 };

    static int Next(int nibble, ref int last, ref int at)
    {
        int step = steps[at], d = step >> 3;
        if ((nibble & 4) != 0) d += step;
        if ((nibble & 2) != 0) d += step >> 1;
        if ((nibble & 1) != 0) d += step >> 2;
        last = Math.Clamp(last + ((nibble & 8) != 0 ? -d : d), short.MinValue, short.MaxValue);
        at = Math.Clamp(at + moves[nibble & 7], 0, steps.Length - 1);
        return last;
    }

    internal static byte[] Pack(short[] pcm)
    {
        var o = new byte[(pcm.Length + 1) / 2];
        int last = 0, at = 0;
        for (int i = 0; i < pcm.Length; i++)
        {
            int d = pcm[i] - last, n = 0, step = steps[at];
            if (d < 0) { n = 8; d = -d; }
            if (d >= step) { n |= 4; d -= step; }
            if (d >= step >> 1) { n |= 2; d -= step >> 1; }
            if (d >= step >> 2) n |= 1;
            Next(n, ref last, ref at);
            o[i / 2] |= (byte)(n << (i % 2 * 4));
        }
        return o;
    }

    internal static short[] Unpack(ReadOnlySpan<byte> b)
    {
        var o = new short[b.Length * 2];
        int last = 0, at = 0;
        for (int i = 0; i < o.Length; i++) o[i] = (short)Next(b[i / 2] >> (i % 2 * 4) & 15, ref last, ref at);
        return o;
    }

    /// <summary>All voices at one loudness, that of the island's own sounds (<see cref="Sounds.TargetLoudness"/>).</summary>
    internal static short[] Level(float[] sound)
    {
        double g = Gain(sound);
        return Array.ConvertAll(sound, f => (short)(Math.Clamp(f * g, -1, 1) * 32767));
    }

    /// <summary>What to multiply a voice by: they come out of the model up to three times as loud as each other.</summary>
    internal static double Gain(float[] sound)
    {
        var x = new double[sound.Length * 2];
        for (int i = 0; i < sound.Length; i++) x[i * 2] = x[i * 2 + 1] = sound[i];
        double peak = sound.Length == 0 ? 0 : sound.Max(Math.Abs);
        return peak <= 0.001 ? 1 : Math.Min(Math.Pow(10, (Sounds.TargetLoudness - Sounds.Loudness(x, x)) / 20), Sounds.Ceiling / peak);
    }

    internal static byte[] Bundle(List<(string key, byte[] sound)> all)
    {
        var m = new MemoryStream(); var w = new BinaryWriter(m, Encoding.UTF8);
        w.Write(all.Count);
        foreach (var (k, b) in all) { w.Write(k); w.Write(b.Length); }
        foreach (var (_, b) in all) w.Write(b);
        return m.ToArray();
    }

    /// <summary>A voice's hello (24 kHz, mono), or null.</summary>
    public static short[] Of(string key)
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("voice-samples.bin");
            using var r = new BinaryReader(s, Encoding.UTF8);
            int n = r.ReadInt32(), from = 0, size = -1;
            for (int i = 0; i < n; i++) { string k = r.ReadString(); int len = r.ReadInt32(); if (k == key) size = len; else if (size < 0) from += len; }
            if (size < 0) return null;
            s.Seek(from, SeekOrigin.Current);
            return Unpack(r.ReadBytes(size));
        }
        catch { return null; }
    }
}
