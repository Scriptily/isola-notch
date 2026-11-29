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

    /// <summary>A kick on every beat and a little in between, like a song's level.</summary>
    public float Level
    {
        get
        {
            if (!current.Playing) return 0;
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
        if (current.Playing) current.Ended = false;
        current.PlayingSince = current.Playing ? clock.Now : double.NaN;
        Changed?.Invoke();
    }
    /// <summary>What a song reaching its end does: it stops, and a moment later counts as finished.</summary>
    public event Action<MediaInfo> Finished;
    public void Finish()
    {
        current.Position = current.Duration; current.PositionStamp = clock.Now;
        current.Playing = false; current.Ended = true; current.PlayingSince = double.NaN;
        Changed?.Invoke();
        var m = current;
        Ui.After(MediaService.FinishGrace, () => { if (m.Ended && !m.Playing) Finished?.Invoke(m); });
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
