namespace Isola.Services;

/// <summary>
/// The frequencies in an app's sound, for the visualizer: summed into <see cref="Bands"/> bands from the bass
/// (40 Hz) to the treble (16 kHz), each 0 (silent) to 1 (as loud as the loudest band has recently been). The
/// bars used to be one loudness level with made-up wobble on top, so a kick drum and a cymbal moved them the
/// same way.
/// <para>
/// Two FFTs: the last 43 ms for the mids and treble, so they follow the beat closely, and the last 85 ms for
/// the bass, whose notes are only a few Hz apart: in the short one a whole bass band was less than one of its
/// bins, so neighboring bars were copies of each other. Bands are spaced evenly in pitch, but never narrower
/// than a bin of the FFT that reads them, so every band has frequencies of its own.
/// </para>
/// <para>
/// All bands share one scale (the loudest band's recent peak), with the treble lifted a little: music has far
/// less energy up there. Only a little, because the bands widen with pitch and so already gather more of the
/// treble; at 4.5 dB an octave the treble set the scale and pushed the mids (voices, most instruments) down
/// to the floor. 2 dB followed two songs' real spectra best (checked band by band against an 8192-point FFT of
/// the same sound). The range stays 40 dB: a wider one shows a single note's spill into its neighbors.
/// Each band used to be measured against its own recent peak, which made any band with a little sound in it, such as the
/// neighbors of a single note, read as full: the bars around a note rose with it, copies again.
/// </para>
/// </summary>
public sealed class SpectrumAnalyzer
{
    public const int Size = 2048, LongSize = 4096, Bands = 48;
    public const float LowHz = 40, HighHz = 16000;
    /// <summary>How many dB below the loudest band's recent peak reads as 0.</summary>
    public const float RangeDb = 40;
    /// <summary>The treble's lift, dB an octave above <see cref="TiltFromHz"/> (on top of what the widening bands gather).</summary>
    public const float TiltDbPerOctave = 2f, TiltFromHz = 150;
    /// <summary>Quieter than this (dB below full scale, before the lift) is silence.</summary>
    const float FloorDb = -78;

    readonly float[] ring = new float[LongSize];
    readonly float[] re = new float[Size], im = new float[Size], window = new float[Size];
    readonly float[] lre = new float[LongSize], lim = new float[LongSize], lwindow = new float[LongSize];
    readonly float[] edgesHz = new float[Bands + 1];
    readonly bool[] useLong = new bool[Bands];
    readonly float[] tilt = new float[Bands];
    readonly int rate;
    readonly float full, longFull;
    int write;
    float top = -40;

    public SpectrumAnalyzer(int rate = 48000)
    {
        this.rate = rate;
        for (int i = 0; i < Size; i++) window[i] = 0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / (Size - 1));
        // the long one leans toward the newest sound: a slow rise over its first 80%, a quick fall over the rest.
        // A Hann window weighs its newest samples near zero, so in 85 ms a kick drum showed some 40 ms late.
        int rise = LongSize * 4 / 5;
        for (int i = 0; i < LongSize; i++)
            lwindow[i] = i < rise ? 0.5f - 0.5f * MathF.Cos(MathF.PI * i / rise) : 0.5f + 0.5f * MathF.Cos(MathF.PI * (i - rise) / (LongSize - rise));
        // a full-scale sine sums to this over its bins: a quarter of the size times the window's energy
        full = Size * window.Sum(w => w * w) / 4; longFull = LongSize * lwindow.Sum(w => w * w) / 4;
        var e = Edges(rate);
        Array.Copy(e, edgesHz, e.Length);
        float shortBin = (float)rate / Size;
        for (int k = 0; k < Bands; k++)
        {
            // the short FFT only where a band spans at least two of its bins
            useLong[k] = edgesHz[k + 1] - edgesHz[k] < 2 * shortBin;
            float center = MathF.Sqrt(edgesHz[k] * edgesHz[k + 1]);
            tilt[k] = TiltDbPerOctave * MathF.Log2(Math.Max(center, TiltFromHz) / TiltFromHz);
        }
    }

    /// <summary>
    /// The bands' edges in Hz, <see cref="LowHz"/> to <see cref="HighHz"/>: each band the same step in pitch as the
    /// next, but at least one bin of the long FFT wide (so the bass is spaced evenly in Hz, then in pitch).
    /// </summary>
    public static float[] Edges(int rate = 48000)
    {
        float minW = (float)rate / LongSize;
        float[] Walk(double r)
        {
            var e = new float[Bands + 1];
            e[0] = LowHz;
            for (int k = 1; k <= Bands; k++) e[k] = (float)Math.Max(e[k - 1] * r, e[k - 1] + minW);
            return e;
        }
        // the step that lands the last edge on HighHz
        double lo = 1.0001, hi = 2;
        for (int i = 0; i < 60; i++) { double mid = (lo + hi) / 2; if (Walk(mid)[Bands] > HighHz) hi = mid; else lo = mid; }
        var edges = Walk(lo);
        edges[Bands] = HighHz;
        return edges;
    }

    /// <summary>Adds sound, one mono sample at a time.</summary>
    public void Push(float sample) { ring[write] = sample; write = (write + 1) % LongSize; }

    public void Push(ReadOnlySpan<float> mono) { foreach (var s in mono) Push(s); }

    /// <summary>Forgets the sound so far (it stopped), keeping how loud it has been.</summary>
    public void Clear() { Array.Clear(ring); }

    /// <summary>
    /// The bands now, 0..1 each, into <paramref name="into"/>. <paramref name="dt"/> is the time since the
    /// last call: the peak they're measured against falls back by 6 dB a second.
    /// </summary>
    public void Analyze(float[] into, double dt)
    {
        // the newest Size samples for the short FFT, the newest LongSize for the long one
        for (int i = 0; i < Size; i++) { re[i] = ring[(write + LongSize - Size + i) % LongSize] * window[i]; im[i] = 0; }
        for (int i = 0; i < LongSize; i++) { lre[i] = ring[(write + i) % LongSize] * lwindow[i]; lim[i] = 0; }
        Fft(re, im);
        Fft(lre, lim);
        Span<float> db = stackalloc float[Bands];
        float loudest = FloorDb;
        for (int k = 0; k < Bands; k++)
        {
            bool l = useLong[k];
            int n = l ? LongSize : Size;
            float binHz = (float)rate / n;
            // bin i is centered on i * binHz, so it covers i - 0.5 to i + 0.5: shifted by half a bin, measured from
            // its lower edge (it was read as starting at its center, so every band was half a bin too high)
            float a = edgesHz[k] / binHz + 0.5f, b = edgesHz[k + 1] / binHz + 0.5f, p = 0;
            int i0 = (int)a, i1 = Math.Min((int)b, n / 2 - 1);
            for (int i = i0; i <= i1; i++)
            {
                float w = Math.Min(i + 1, b) - Math.Max(i, a);
                if (w > 0) p += (l ? LongPow(i) : Pow(i)) * w;   // index i here is bin i (its span i..i+1 after the shift)
            }
            db[k] = 10 * MathF.Log10(p / (l ? longFull : full) + 1e-12f);
            if (db[k] > FloorDb) loudest = Math.Max(loudest, db[k] + tilt[k]);
        }
        float fall = (float)(6 * Math.Clamp(dt, 0, 0.5));
        top = Math.Max(Math.Max(loudest, top - fall), FloorDb + RangeDb);
        for (int k = 0; k < Bands; k++)
        {
            float v = (db[k] + tilt[k] - (top - RangeDb)) / RangeDb;
            into[k] = db[k] <= FloorDb ? 0 : MathF.Pow(Math.Clamp(v, 0, 1), 1.6f);
        }
    }

    float Pow(int i) => i <= 0 || i >= Size / 2 ? 0 : re[i] * re[i] + im[i] * im[i];
    float LongPow(int i) => i <= 0 || i >= LongSize / 2 ? 0 : lre[i] * lre[i] + lim[i] * lim[i];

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
    /// mostly its loudest band, so a single note still lifts it. Each bar has bands of its own; with more bars
    /// than bands, bars would have to share (callers draw at most <see cref="Bands"/>).
    /// </summary>
    public static float Bar(float[] bands, int i, int bars)
    {
        if (bands == null || bands.Length == 0) return 0;
        int i0 = (int)((long)i * bands.Length / bars), i1 = Math.Max(i0, Math.Min(bands.Length, (int)((long)(i + 1) * bands.Length / bars)) - 1);
        float max = 0, sum = 0;
        for (int k = i0; k <= i1; k++) { max = Math.Max(max, bands[k]); sum += bands[k]; }
        return 0.65f * max + 0.35f * sum / (i1 - i0 + 1);
    }
}

/// <summary>The bands as they're shown: quick to rise, slower to fall, like a meter, so nothing flickers.</summary>
public sealed class EasedBands
{
    float[] eased;
    double at = double.NaN;

    public void Clear() => eased = null;

    /// <param name="lift">Added to every band that has sound (0..1).</param>
    public float[] Next(float[] raw, double now, float lift = 0)
    {
        double dt = double.IsNaN(at) ? 1 : Math.Clamp(now - at, 0, 0.5);
        at = now;
        if (eased == null || eased.Length != raw.Length) eased = new float[raw.Length];
        float up = 1 - (float)Math.Exp(-dt / 0.035), down = 1 - (float)Math.Exp(-dt / 0.16);
        for (int k = 0; k < raw.Length; k++)
        {
            float t = raw[k] > 0 ? Math.Clamp(raw[k] + lift, 0, 1) : 0;
            eased[k] += (t - eased[k]) * (t > eased[k] ? up : down);
        }
        return eased;
    }
}
