using System.Text.Json;
using System.Text.Json.Serialization;
using Isola.App;

namespace Isola.Services;

/// <summary>
/// Development only (ISOLA_SHOWCASE_MEDIA=tracks.json): a stand-in for
/// what's playing, for the README's images and the Store trailer. It shows
/// real tracks (their names and covers from the file) "playing", with a beat
/// for the visualizer, so the recordings look like real use without playing
/// anything aloud or touching anyone's music app. Next and Previous move
/// through the list, so a track change can be recorded too.
/// </summary>
public sealed class ShowcaseMedia : IMediaSourceEx
{
    public sealed class Track
    {
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Album { get; set; } = "";
        public string App { get; set; } = "Spotify";
        /// <summary>The cover, a JPEG or PNG beside the list.</summary>
        public string Art { get; set; } = "";
        public double Duration { get; set; } = 200;
        public double Position { get; set; } = 40;
        /// <summary>Its sound beside the list (mono 48 kHz, 32-bit float samples and nothing else), so the visualizer moves as it does with the song playing; without one it follows <see cref="Bpm"/>.</summary>
        public string Sound { get; set; } = "";
        /// <summary>Beats a minute, for the visualizer.</summary>
        public double Bpm { get; set; } = 100;
    }

    readonly IClock clock;
    readonly List<Track> tracks;
    readonly string dir;
    int index;
    MediaInfo current;
    double startedAt;
    public event Action Changed;
    public event Action<MediaInfo, MediaInfo> TrackChanged;

    public ShowcaseMedia(string listFile, IClock c)
    {
        clock = c;
        dir = Path.GetDirectoryName(Path.GetFullPath(listFile))!;
        tracks = JsonSerializer.Deserialize(File.ReadAllText(listFile), ShowcaseJson.Default.ListTrack) ?? new();
        if (tracks.Count == 0) tracks.Add(new Track { Title = "Track", Artist = "Artist" });
        Load(0);
        // announced once the island is listening, as the real player is when it first reads the
        // session: the island takes the glow's colors from the cover then (it stayed on the defaults)
        Ui.After(0.3, () => Changed?.Invoke());
    }

    void Load(int i)
    {
        index = (i % tracks.Count + tracks.Count) % tracks.Count;
        var t = tracks[index];
        byte[] art = null;
        try { if (t.Art.Length > 0) art = File.ReadAllBytes(Path.Combine(dir, t.Art)); } catch (Exception ex) { Log.W("showcase", "cover: " + ex.Message); }
        startedAt = clock.Now;
        if (SoundNow == null)
        {
            sound = null; heardTo = -1;
            try { if (t.Sound.Length > 0) sound = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(Path.Combine(dir, t.Sound))).ToArray(); }
            catch (Exception ex) { Log.W("showcase", "sound: " + ex.Message); }
        }
        current = new MediaInfo
        {
            SessionId = t.App == "Spotify" ? "Spotify.exe" : t.App, AppName = t.App, Title = t.Title, Artist = t.Artist, Album = t.Album,
            Playing = true, Position = t.Position, PositionStamp = clock.Now, Duration = t.Duration, CanSeek = true, CanNext = true, CanPrev = true,
            Art = art, ArtKey = t.Title + t.Artist, Palette = art != null ? MediaService.PaletteOf(art) : null, PlayingSince = clock.Now,
        };
    }

    public MediaInfo Current => current;
    public IReadOnlyList<MediaInfo> Sessions => new[] { current };
    public double LastPlayingAt => clock.Now;

    // ---- a real song's sound ---------------------------------------------------------------------------------

    const int Rate = 48000;
    float[] sound;
    readonly SpectrumAnalyzer analyzer = new(Rate);
    readonly float[] heard = new float[SpectrumAnalyzer.Bands];
    readonly EasedBands eased = new();
    long heardTo = -1;
    double heardAt = double.NaN;
    float peak, peakRef;

    /// <summary>Sound to move with instead of the list's (the trailer's music), and where in it now is, in seconds.</summary>
    public void Hear(float[] samples, Func<double> seconds) { sound = samples; SoundNow = seconds; heardTo = -1; }
    Func<double> SoundNow;

    /// <summary>The sound up to now through the analyzer the app's own capture uses, once a frame.</summary>
    bool Heard()
    {
        if (sound == null || sound.Length == 0) return false;
        double now = clock.Now;
        if (now == heardAt) return true;
        // the list's sounds are excerpts: they start with the track and go round
        long to = (long)((SoundNow?.Invoke() ?? now - startedAt) * Rate);
        if (heardTo < 0 || to < heardTo || to - heardTo > Rate) heardTo = to - SpectrumAnalyzer.LongSize;
        for (; heardTo < to; heardTo++) analyzer.Push(At(heardTo));
        analyzer.Analyze(heard, double.IsNaN(heardAt) ? 0 : now - heardAt);
        peak = 0;
        for (long i = to - Rate / 20; i < to; i++) peak = Math.Max(peak, Math.Abs(At(i)));
        peakRef = Math.Max(peak, peakRef * (float)Math.Exp(-(double.IsNaN(heardAt) ? 0 : now - heardAt) / 4));
        heardAt = now;
        return true;
        float At(long i) => i < 0 ? 0 : sound[i % sound.Length];
    }

    public float Loudness => current.Playing && Heard() ? Math.Clamp(peak / Math.Max(0.05f, peakRef) * 0.9f, 0, 1) : Level;

    /// <summary>A kick on every beat and a little in between, like a song's level.</summary>
    public float Level
    {
        get
        {
            if (!current.Playing) return 0;
            if (Heard()) return peak;
            double beat = (clock.Now - startedAt) * tracks[index].Bpm / 60.0, f = beat - Math.Floor(beat);
            double kick = Math.Exp(-f * 6), off = 0.35 * Math.Exp(-Math.Abs(f - 0.5) * 9);
            double drift = 0.15 * Math.Sin(beat * 0.7) + 0.1 * Math.Sin(beat * 2.3);
            return (float)Math.Clamp(0.25 + 0.45 * kick + off * 0.5 + drift, 0, 1);
        }
    }

    /// <summary>A song's frequencies: the kick in the bass on the beat, a snare in the middle on the off-beat, hats on the eighths.</summary>
    public float[] Spectrum
    {
        get
        {
            if (!current.Playing) return null;
            if (Heard()) return eased.Next(heard, clock.Now);
            double beat = (clock.Now - startedAt) * tracks[index].Bpm / 60.0, f = beat - Math.Floor(beat), e = beat * 2 - Math.Floor(beat * 2);
            double kick = Math.Exp(-f * 7), snare = Math.Exp(-Math.Abs(f - 0.5) * 10), hat = Math.Exp(-e * 12);
            var bands = new float[SpectrumAnalyzer.Bands];
            for (int k = 0; k < bands.Length; k++)
            {
                double x = (double)k / (bands.Length - 1);
                double low = Math.Exp(-x * 7) * (0.35 + 0.65 * kick), mid = Math.Exp(-Math.Pow((x - 0.45) * 4, 2)) * (0.3 + 0.55 * snare + 0.1 * Math.Sin(beat * 1.3 + k)),
                    high = Math.Exp(-Math.Pow((x - 0.88) * 5, 2)) * (0.15 + 0.6 * hat);
                bands[k] = (float)Math.Clamp(low + mid + high + 0.06 * Math.Sin(beat * 3.1 + k * 1.7), 0, 1);
            }
            return bands;
        }
    }

    void Move(int d)
    {
        var old = current;
        Load(index + d);
        TrackChanged?.Invoke(old, current);
        Changed?.Invoke();
    }

    public void PlayPause()
    {
        current.Position = current.Position + (current.Playing ? clock.Now - current.PositionStamp : 0);
        current.PositionStamp = clock.Now;
        current.Playing = !current.Playing;
        if (current.Playing) { current.Ended = false; current.EndedAt = double.NaN; }
        current.PlayingSince = current.Playing ? clock.Now : double.NaN;
        Changed?.Invoke();
    }
    /// <summary>What a song reaching its end does: it stops there.</summary>
    public void Finish()
    {
        current.Position = current.Duration; current.PositionStamp = clock.Now;
        current.Playing = false; current.Ended = true; current.EndedAt = clock.Now; current.PlayingSince = double.NaN;
        Changed?.Invoke();
    }
    public void Next() => Move(1);
    public void Previous() => Move(-1);
    public void Seek(double seconds) { current.Position = seconds; current.PositionStamp = clock.Now; Changed?.Invoke(); }
    public void ToggleShuffle() { }
    public void CycleRepeat() { }
    public void Select(string sessionId) { }
}

[JsonSerializable(typeof(List<ShowcaseMedia.Track>))]
internal partial class ShowcaseJson : JsonSerializerContext { }
