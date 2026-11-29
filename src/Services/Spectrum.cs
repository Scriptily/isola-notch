namespace Isola.Services;

/// <summary>
/// The frequencies in an app's sound, for the visualizer: the last 43 ms of it through an FFT, summed into
/// <see cref="Bands"/> bands spaced evenly in pitch (40 Hz to 16 kHz), each 0 (silent) to 1 (as loud as it
/// has recently been). The bars used to be one loudness level with made-up wobble on top, so a kick drum
/// and a cymbal moved them the same way.
/// <para>
/// Each band is measured against its own recent peak (with limited gain, so a band that's barely there
/// stays low): music has far less energy in the treble than the bass, and on one shared scale the high
/// bars hardly moved.
/// </para>
/// </summary>
public sealed class SpectrumAnalyzer
{
    public const int Size = 2048, Bands = 32;
    public const float LowHz = 40, HighHz = 16000;
    /// <summary>How many dB below a band's recent peak reads as 0.</summary>
    public const float RangeDb = 34;
    /// <summary>How far below the loudest band a band's own peak may sit (its most gain).</summary>
    const float MostGainDb = 22;
    /// <summary>Quieter than this (dB below full scale) is silence, whatever the gain.</summary>
    const float FloorDb = -78;

    readonly float[] ring = new float[Size];
    readonly float[] re = new float[Size], im = new float[Size], window = new float[Size];
    readonly float[] edges = new float[Bands + 1];   // in bins
    readonly float[] bandTop = new float[Bands];
    readonly int rate;
    int write;
    float top = -40;

    public SpectrumAnalyzer(int rate = 48000)
    {
        this.rate = rate;
        for (int i = 0; i < Size; i++) window[i] = 0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / (Size - 1));
        float binHz = (float)rate / Size;
        for (int k = 0; k <= Bands; k++) edges[k] = Center(k - 0.5f) / binHz;
        Array.Fill(bandTop, -60);
    }

    /// <summary>The middle of band <paramref name="k"/> in Hz (fractions for its edges).</summary>
    public static float Center(float k) => LowHz * MathF.Pow(HighHz / LowHz, (k + 0.5f) / Bands);

    /// <summary>Adds sound, one mono sample at a time.</summary>
    public void Push(float sample) { ring[write] = sample; write = (write + 1) % Size; }

    public void Push(ReadOnlySpan<float> mono) { foreach (var s in mono) Push(s); }

    /// <summary>Forgets the sound so far (it stopped), keeping how loud each band has been.</summary>
    public void Clear() { Array.Clear(ring); }

    /// <summary>
    /// The bands now, 0..1 each, into <paramref name="into"/>. <paramref name="dt"/> is the time since the
    /// last call: the peaks each band is measured against fall back by 6 dB a second.
    /// </summary>
    public void Analyze(float[] into, double dt)
    {
        for (int i = 0; i < Size; i++) { re[i] = ring[(write + i) % Size] * window[i]; im[i] = 0; }
        Fft(re, im);
        // a full-scale sine sums to this over its bins (Hann window, one side)
        const float Full = 3f * Size * Size / 32f;
        Span<float> db = stackalloc float[Bands];
        float loudest = FloorDb;
        for (int k = 0; k < Bands; k++)
        {
            float a = edges[k], b = edges[k + 1], p = 0;
            if (b - a < 1)
            {
                // narrower than a bin (the bass): the power there, interpolated, for its share of a bin
                float m = (a + b) / 2; int i0 = (int)m; float f = m - i0;
                p = (Pow(i0) * (1 - f) + Pow(i0 + 1) * f) * (b - a);
            }
            else
            {
                int i0 = (int)a, i1 = Math.Min((int)b, Size / 2 - 1);
                for (int i = i0; i <= i1; i++)
                {
                    float w = Math.Min(i + 1, b) - Math.Max(i, a);
                    if (w > 0) p += Pow(i) * w;
                }
            }
            db[k] = 10 * MathF.Log10(p / Full + 1e-12f);
            loudest = Math.Max(loudest, db[k]);
        }
        float fall = (float)(6 * Math.Clamp(dt, 0, 0.5));
        top = Math.Max(loudest, top - fall);
        for (int k = 0; k < Bands; k++)
        {
            bandTop[k] = Math.Clamp(Math.Max(db[k], bandTop[k] - fall), Math.Max(top - MostGainDb, FloorDb + RangeDb), Math.Max(top, FloorDb + RangeDb));
            float v = (db[k] - (bandTop[k] - RangeDb)) / RangeDb;
            into[k] = db[k] <= FloorDb ? 0 : MathF.Pow(Math.Clamp(v, 0, 1), 1.6f);
        }
    }

    float Pow(int i) => i <= 0 || i >= Size / 2 ? 0 : re[i] * re[i] + im[i] * im[i];

    /// <summary>In-place radix-2 FFT.</summary>
    static void Fft(float[] re, float[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len;
            float wr = (float)Math.Cos(ang), wi = (float)Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                float cr = 1, ci = 0;
                for (int j = 0; j < len / 2; j++)
                {
                    int a = i + j, b = a + len / 2;
                    float tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr; im[b] = im[a] - ti;
                    re[a] += tr; im[a] += ti;
                    float nr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = nr;
                }
            }
        }
    }

    /// <summary>
    /// What one of <paramref name="bars"/> bars shows, from the bands under it (low to high, left to right):
    /// mostly its loudest band, so a single note still lifts it.
    /// </summary>
    public static float Bar(float[] bands, int i, int bars)
    {
        if (bands == null || bands.Length == 0) return 0;
        float a = (float)i / bars * bands.Length, b = (float)(i + 1) / bars * bands.Length;
        int i0 = (int)a, i1 = Math.Max(i0, Math.Min(bands.Length - 1, (int)MathF.Ceiling(b) - 1));
        float max = 0, sum = 0;
        for (int k = i0; k <= i1; k++) { max = Math.Max(max, bands[k]); sum += bands[k]; }
        return 0.65f * max + 0.35f * sum / (i1 - i0 + 1);
    }

    /// <summary>The spectrum at <paramref name="p"/> (0 the bass, 1 the treble), between bands.</summary>
    public static float At(float[] bands, float p)
    {
        if (bands == null || bands.Length == 0) return 0;
        float x = Math.Clamp(p, 0, 1) * (bands.Length - 1);
        int i = (int)x; float f = x - i;
        return i >= bands.Length - 1 ? bands[^1] : bands[i] * (1 - f) + bands[i + 1] * f;
    }
}
