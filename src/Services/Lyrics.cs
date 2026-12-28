using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Isola.App;

namespace Isola.Services;

/// <summary>A song's lyrics with their timings: lines, and for some songs each word.</summary>
public sealed class SongLyrics
{
    public sealed record Word(double Start, double End, string Text);
    /// <summary>A line from <see cref="Start"/> to the next line's start; empty text is a pause in the singing.</summary>
    public sealed record Line(double Start, double End, string Text, IReadOnlyList<Word> Words);

    public IReadOnlyList<Line> Lines = Array.Empty<Line>();
    /// <summary>Every sung line has word timings: the current line can fill in as it's sung.</summary>
    public bool HasWords;
    public string Source = "";

    /// <summary>The line being sung at <paramref name="t"/> seconds: -1 before the first.</summary>
    public int LineAt(double t)
    {
        int lo = 0, hi = Lines.Count - 1, at = -1;
        while (lo <= hi) { int mid = (lo + hi) / 2; if (Lines[mid].Start <= t) { at = mid; lo = mid + 1; } else hi = mid - 1; }
        return at;
    }

    /// <summary>
    /// How much of a line has been sung at <paramref name="t"/>, in characters (fractions within a word); the
    /// whole line where there are no word timings.
    /// </summary>
    public static double SungChars(Line l, double t)
    {
        if (l.Words.Count == 0) return l.Text.Length;
        double chars = 0;
        foreach (var w in l.Words)
        {
            if (t >= w.End) { chars += w.Text.Length; continue; }
            if (t > w.Start) chars += w.Text.Length * (t - w.Start) / Math.Max(0.01, w.End - w.Start);
            break;
        }
        return chars;
    }
}

/// <summary>
/// Timed lyrics for the music playing, from LRCLIB (lrclib.net: a free, open database of synced lyrics, no
/// account). Only a strict match is used: the same title and artist and the song's length within a second or two;
/// anything less shows as unavailable rather than words that don't fit the song. Asked for only when the island
/// shows lyrics (or a song starts with lyrics on), and kept for the session.
/// </summary>
public sealed partial class LyricsService
{
    public enum State { None, Loading, Ready, Unavailable }
    sealed class Entry { public State State; public SongLyrics Lyrics; public double At; }

    /// <summary>Where lyrics come from; a word-timed source can be put ahead of LRCLIB later.</summary>
    public interface ISource { string Name { get; } Task<SongLyrics> FindAsync(MediaInfo m, CancellationToken ct); }

    readonly IClock clock;
    readonly List<ISource> sources;
    readonly Dictionary<string, Entry> cache = new();
    public event Action Changed;

    public LyricsService(IClock clock, HttpMessageHandler handler = null)
    {
        this.clock = clock;
        sources = new List<ISource> { new LrcLib(handler) };
    }

    /// <summary>Tests: other sources in their place.</summary>
    internal LyricsService(IClock clock, params ISource[] given) { this.clock = clock; sources = given.ToList(); }

    static string Key(MediaInfo m) => $"{m.Title}|{m.Artist}|{m.Album}|{Math.Round(m.Duration)}";

    /// <summary>
    /// The lyrics for <paramref name="m"/> as far as known, asking for them the first time (an answer comes with
    /// <see cref="Changed"/>). None for what isn't music; Loading until the song's length is known and the answer is in.
    /// </summary>
    public (State state, SongLyrics lyrics) For(MediaInfo m)
    {
        if (!IsMusic(m)) return (State.None, null);
        if (m.Duration <= 0) return (State.Loading, null);   // its length isn't in yet, and the match needs it
        string key = Key(m);
        lock (cache)
        {
            if (cache.TryGetValue(key, out var e))
            {
                // a failed look-up (no connection) is tried again after a while; "not found" is final for the session
                if (e.State == State.Unavailable && e.Lyrics == null && e.At < 0 && clock.Now + e.At > 60) cache.Remove(key);
                else return (e.State, e.Lyrics);
            }
            cache[key] = new Entry { State = State.Loading, At = clock.Now };
        }
        _ = FetchAsync(m.Snapshot(), key);
        return (State.Loading, null);
    }

    async Task FetchAsync(MediaInfo m, string key)
    {
        SongLyrics found = null; bool failed = false;
        foreach (var s in sources)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                found = await s.FindAsync(m, cts.Token).ConfigureAwait(false);
                if (found != null && Fits(found, m.Duration)) break;
                found = null;
            }
            catch (Exception ex) { failed = true; Log.D("lyrics", $"{s.Name} didn't answer: {ex.Message}"); }
        }
        lock (cache)
            cache[key] = found != null ? new Entry { State = State.Ready, Lyrics = found, At = clock.Now }
                                       : new Entry { State = State.Unavailable, At = failed ? -clock.Now : clock.Now };
        // the log keeps whether there were lyrics, not what song it was
        Log.D("lyrics", found != null ? $"found ({found.Lines.Count} lines, {(found.HasWords ? "word" : "line")} timing, {found.Source})" : failed ? "couldn't look them up" : "none for this song");
        Ui.Post(() => Changed?.Invoke());
    }

    /// <summary>Lyrics that belong to this song: in order, inside its length, more than a line or two.</summary>
    internal static bool Fits(SongLyrics l, double duration)
    {
        var sung = l.Lines.Where(x => x.Text.Length > 0).ToList();
        if (sung.Count < 3) return false;
        if (l.Lines[0].Start < 0 || l.Lines[^1].Start > duration + 1) return false;
        for (int i = 1; i < l.Lines.Count; i++) if (l.Lines[i].Start < l.Lines[i - 1].Start) return false;
        return true;
    }

    // ---- what counts as music ---------------------------------------------------------------------------------

    static readonly string[] MusicApps = { "spotify", "apple music", "applemusic", "itunes", "tidal", "amazon music", "deezer", "youtube music", "qobuz", "foobar", "musicbee", "aimp", "winamp", "soundcloud", "pandora", "napster", "plexamp", "cider", "audirvana", "dopamine" };
    static readonly string[] Browsers = { "chrome", "msedge", "edge", "firefox", "opera", "brave", "vivaldi", "arc", "zen", "librewolf", "thorium" };

    /// <summary>
    /// Music, not a video: a music app's song, or a browser playing music (web Spotify, YouTube Music: they name
    /// an album; a video on YouTube doesn't). Never something Windows marks as a video.
    /// </summary>
    public static bool IsMusic(MediaInfo m)
    {
        if (m == null || m.IsVideo || m.IsPlaceholder || string.IsNullOrWhiteSpace(m.Title) || string.IsNullOrWhiteSpace(m.Artist)) return false;
        string app = (m.AppName + " " + m.SessionId).ToLowerInvariant();
        if (MusicApps.Any(app.Contains)) return true;
        if (Browsers.Any(app.Contains)) return !string.IsNullOrWhiteSpace(m.Album);
        return !string.IsNullOrWhiteSpace(m.Album);
    }

    // ---- LRC ----------------------------------------------------------------------------------------------

    [GeneratedRegex(@"\[(\d{1,3}):(\d{1,2}(?:[.:]\d{1,3})?)\]")] private static partial Regex LineTag();
    [GeneratedRegex(@"<(\d{1,3}):(\d{1,2}(?:[.:]\d{1,3})?)>")] private static partial Regex WordTag();
    [GeneratedRegex(@"^\[offset:\s*([+-]?\d+)\]", RegexOptions.IgnoreCase)] private static partial Regex OffsetTag();

    static double Seconds(string min, string sec) =>
        int.Parse(min, CultureInfo.InvariantCulture) * 60 + double.Parse(sec.Replace(':', '.'), CultureInfo.InvariantCulture);

    /// <summary>
    /// Synced lyrics in LRC: "[01:02.50] a line", several times on one line for a repeated chorus, and the
    /// enhanced form with each word's time ("[01:02.50] &lt;01:02.50&gt;a &lt;01:02.90&gt;line &lt;01:03.40&gt;").
    /// An [offset:] shifts them all.
    /// </summary>
    public static SongLyrics ParseLrc(string lrc, double duration)
    {
        double offset = 0;
        var raw = new List<(double start, string text, List<(double at, string word)> words)>();
        foreach (var line0 in (lrc ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var line = line0.Trim();
            if (OffsetTag().Match(line) is { Success: true } om) { offset = int.Parse(om.Groups[1].Value, CultureInfo.InvariantCulture) / 1000.0; continue; }
            var tags = new List<double>();
            int pos = 0;
            Match tm;
            while ((tm = LineTag().Match(line, pos)).Success && tm.Index == pos) { tags.Add(Seconds(tm.Groups[1].Value, tm.Groups[2].Value)); pos = tm.Index + tm.Length; }
            if (tags.Count == 0) continue;   // metadata ([ar:], [ti:]) and anything else
            string rest = line[pos..];
            var words = new List<(double at, string word)>();
            var wm = WordTag().Matches(rest);
            string text;
            if (wm.Count > 0)
            {
                for (int i = 0; i < wm.Count; i++)
                {
                    int from = wm[i].Index + wm[i].Length, to = i + 1 < wm.Count ? wm[i + 1].Index : rest.Length;
                    words.Add((Seconds(wm[i].Groups[1].Value, wm[i].Groups[2].Value), rest[from..to]));
                }
                text = string.Concat(words.Select(w => w.word)).Trim();
                if (wm[0].Index > 0) text = (rest[..wm[0].Index] + text).Trim();
            }
            else text = rest.Trim();
            foreach (var t in tags) raw.Add((t, text, words));
        }
        raw.Sort((a, b) => a.start.CompareTo(b.start));
        var lines = new List<SongLyrics.Line>();
        bool allWords = raw.Count > 0;
        for (int i = 0; i < raw.Count; i++)
        {
            double start = Math.Max(0, raw[i].start - offset);
            double end = i + 1 < raw.Count ? Math.Max(start, raw[i + 1].start - offset) : Math.Max(start, duration);
            var ws = new List<SongLyrics.Word>();
            var src = raw[i].words;
            bool closed = src.Count > 0 && src[^1].word.Length == 0;   // a closing time tag gives the last word its end
            // the words' times belong to the line's first appearance; a repeat shifts them along with it
            double shift = src.Count > 0 ? raw[i].start - raw.First(r => ReferenceEquals(r.words, src)).start : 0;
            for (int k = 0; k < src.Count; k++)
            {
                string w = src[k].word;
                if (w.Length == 0) continue;   // a closing time tag: the end of the previous word
                double ws0 = src[k].at + shift - offset, we = k + 1 < src.Count ? src[k + 1].at + shift - offset : closed ? end : ws0;
                ws.Add(new SongLyrics.Word(Math.Max(start, ws0), Math.Max(ws0, we), w));
            }
            // a last word without a closing time: as long as it takes at the line's pace, not until the next line
            if (!closed && ws.Count > 0)
            {
                ws[^1] = ws[^1] with { End = ws[^1].Start };
                double next = NextStart(raw.Select(r => r.start - offset), ws[^1].Start);
                if (double.IsNaN(next) && duration > ws[^1].Start) next = duration;   // (a player that doesn't say how long the song is: no limit)
                EstimateEnds(ws, next, next);
            }
            // the shown text starts at the first word: leading spaces of the first word are dropped
            if (ws.Count > 0 && ws[0].Text.Length != ws[0].Text.TrimStart().Length)
                ws[0] = ws[0] with { Text = ws[0].Text.TrimStart() };
            if (raw[i].text.Length > 0 && ws.Count == 0) allWords = false;
            lines.Add(new SongLyrics.Line(start, end, raw[i].text, ws));
        }
        SpreadRushed(lines);
        return new SongLyrics { Lines = lines, HasWords = allWords && lines.Any(l => l.Words.Count > 0) };
    }

    // ---- LRCLIB's lyrics file ---------------------------------------------------------------------------------

    /// <summary>
    /// LRCLIB's newer lyrics file (YAML): each line with its start and end, and for many songs each word or syllable
    /// with its own ("words:"). Only that part is read; null when it isn't in that shape.
    /// </summary>
    public static SongLyrics ParseLyricsFile(string yaml, double duration)
    {
        if (string.IsNullOrWhiteSpace(yaml)) return null;
        var read = new List<(double start, double end, string text, List<SongLyrics.Word> words)>();
        bool inLines = false, inWords = false;
        int lineIndent = -1, wordIndent = -1;
        string text = null; double start = -1, end = -1; List<SongLyrics.Word> words = null;
        string wText = null; double wStart = -1, wEnd = -1;

        void EndWord()
        {
            if (wText != null && wStart >= 0 && words != null) words.Add(new SongLyrics.Word(wStart, Math.Max(wStart, wEnd), wText));
            wText = null; wStart = wEnd = -1;
        }
        void EndLine()
        {
            EndWord();
            if (text != null && start >= 0) read.Add((start, end, text.TrimEnd(), words ?? new()));
            text = null; start = end = -1; words = null; inWords = false; wordIndent = -1;
        }
        static double Ms(string v) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d / 1000 : -1;

        foreach (var raw in yaml.Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.Trim().Length == 0) continue;
            int indent = raw.Length - raw.TrimStart().Length;
            string body = raw.Trim();
            bool item = body.StartsWith("- ");
            if (item) body = body[2..];
            if (indent == 0 && !item) { if (inLines) EndLine(); inLines = body == "lines:"; continue; }
            if (!inLines) continue;
            int colon = body.IndexOf(':');
            if (colon < 0) continue;
            string k = body[..colon].Trim(), v = Scalar(body[(colon + 1)..].Trim());
            if (item && (lineIndent < 0 || indent == lineIndent))
            {
                // a new line
                EndLine();
                lineIndent = indent;
                if (k == "text") text = v; else if (k == "start_ms") start = Ms(v); else if (k == "end_ms") end = Ms(v);
                continue;
            }
            if (!item && indent == lineIndent + 2)
            {
                // the line's own field ("words:" starts its list of words)
                if (k == "words") { EndWord(); inWords = true; words = new List<SongLyrics.Word>(); continue; }
                if (k == "text") text = v; else if (k == "start_ms") start = Ms(v); else if (k == "end_ms") end = Ms(v);
                continue;
            }
            if (inWords)
            {
                if (item) { EndWord(); wordIndent = indent; }
                if (k == "text") wText = v; else if (k == "start_ms") wStart = Ms(v); else if (k == "end_ms") wEnd = Ms(v);
            }
        }
        if (inLines) EndLine();
        if (read.Count == 0) return null;
        var lines = new List<SongLyrics.Line>();
        foreach (var l in read.OrderBy(l => l.start))
        {
            // many songs give each word only its start (taken as ending where it started, every word lit up at once);
            // worked out once every line is known, as only the next line's start can cut a line's last word short
            if (l.words.Count > 0) EstimateEnds(l.words, l.end > l.start ? l.end : double.NaN, NextStart(read.Select(r => r.start), l.words[^1].Start));
            // the singing ends with its last word, whatever the file says the line's end is: that's often the next
            // line's start (the time between is instrumental), or where the last word begins
            lines.Add(new SongLyrics.Line(l.start, Math.Max(l.start, l.words.Count > 0 ? l.words[^1].End : l.end), l.text, l.words));
        }
        SpreadRushed(lines);
        // the shown text starts at the first word: leading spaces of the first word are dropped
        for (int i = 0; i < lines.Count; i++)
            if (lines[i].Words.Count > 0 && lines[i].Words[0].Text.Length != lines[i].Words[0].Text.TrimStart().Length)
            {
                var ws = lines[i].Words.ToList(); ws[0] = ws[0] with { Text = ws[0].Text.TrimStart() };
                lines[i] = lines[i] with { Words = ws };
            }
        bool allWords = lines.Where(l => l.Text.Length > 0).All(l => l.Words.Count > 0);
        return new SongLyrics { Lines = lines, HasWords = allWords };
    }

    /// <summary>The first line start after <paramref name="t"/>; NaN when there's none.</summary>
    static double NextStart(IEnumerable<double> starts, double t) => starts.Where(s => s > t).DefaultIfEmpty(double.NaN).Min();

    static int LettersIn(string s) => Math.Max(1, s.Count(char.IsLetterOrDigit));

    /// <summary>
    /// Word times nobody could sing, put right. In some fast songs the lines are timed well and their words aren't: ten
    /// of them start within a fifth of a second, so the line filled in at once and sat there done until the next. Such
    /// a line's words are laid out evenly from its first, by their letters, at the song's own pace and no further than
    /// the next line. Lines that are only fast stay as they are; in a song where a third are like this, a line with
    /// a single such jump isn't believed either.
    /// </summary>
    internal static void SpreadRushed(List<SongLyrics.Line> lines)
    {
        // a gap no word fits in
        static bool Quick(SongLyrics.Line l, int k) => l.Words[k + 1].Start - l.Words[k].Start < 0.02 * LettersIn(l.Words[k].Text) + 0.02;
        static int Quicks(SongLyrics.Line l) => Enumerable.Range(0, l.Words.Count - 1).Count(k => Quick(l, k));
        static bool Rushed(SongLyrics.Line l) => l.Words.Count >= 3
            && (l.Words[^1].Start - l.Words[0].Start < 0.03 * l.Words.Take(l.Words.Count - 1).Sum(w => LettersIn(w.Text)) || Quicks(l) >= 0.4 * (l.Words.Count - 1));
        var timed = lines.Where(l => l.Words.Count > 0).ToList();
        int rushed = timed.Count(Rushed);
        if (rushed == 0) return;
        bool often = rushed * 3 >= timed.Count;
        double Room(SongLyrics.Line l) => NextStart(lines.Select(x => x.Start), l.Start) is var next && double.IsNaN(next) ? 60 : next - l.Start;
        var paces = timed.Select(l => Room(l) / l.Words.Sum(w => LettersIn(w.Text))).Order().ToList();
        double pace = Math.Clamp((paces[(paces.Count - 1) / 2] + paces[paces.Count / 2]) / 2, 0.045, 0.12);
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (!Rushed(l) && !(often && l.Words.Count >= 3 && Quicks(l) > 0)) continue;
            int letters = l.Words.Sum(w => LettersIn(w.Text));
            // capped by the pace: a long pause after the line isn't sung through
            double at = l.Words[0].Start, length = Math.Max(0.05, Math.Min(Room(l) - (at - l.Start), letters * pace * 1.15));
            int sung = 0;
            var words = new List<SongLyrics.Word>();
            foreach (var w in l.Words)
            {
                double from = at + length * sung / letters; sung += LettersIn(w.Text);
                words.Add(w with { Start = from, End = at + length * sung / letters });
            }
            lines[i] = l with { Words = words, End = words[^1].End };
        }
    }

    /// <summary>
    /// Ends for the words that only have a start. The line's own pace (seconds per letter, from the gaps between
    /// its words' starts) says how long a word takes to sing: a word sung straight into the next lasts until it, but
    /// one followed by a pause lasts about its own length at that pace. A line's last word is held longer, about twice
    /// the pace in songs that do say when it ends. The line's own end is a poor guide to it: it's often the next line's
    /// start (the word was drawn out over the instrumental between), and in some songs it's where the last word begins
    /// (the word lit up at once). So it's believed only when it makes the word a little longer; what cuts the word off
    /// is the next line.
    /// </summary>
    /// <param name="lineEnd">Where the file says the line ends; NaN when it doesn't.</param>
    /// <param name="nextLine">The first line to start after the last word does; NaN when none does.</param>
    internal static void EstimateEnds(List<SongLyrics.Word> words, double lineEnd, double nextLine)
    {
        if (words.Count == 0) return;
        var paces = new List<double>();
        for (int k = 0; k + 1 < words.Count; k++)
        {
            double gap = words[k + 1].Start - words[k].Start;
            if (gap > 0.02 && gap < 3) paces.Add(gap / LettersIn(words[k].Text));
        }
        paces.Sort();
        double pace = paces.Count > 0 ? Math.Clamp(paces[paces.Count / 2], 0.03, 0.25) : 0.07;   // the median: a pause doesn't skew it
        for (int k = 0; k < words.Count; k++)
        {
            if (words[k].End > words[k].Start + 0.001) continue;
            double start = words[k].Start;
            if (k + 1 == words.Count)
            {
                double held = Math.Clamp(LettersIn(words[k].Text) * pace * 2, 0.35, 1.8);
                if (lineEnd - start >= held && lineEnd - start <= held * 1.5) held = lineEnd - start;
                if (nextLine - start < held) held = Math.Max(0.12, nextLine - start);
                words[k] = words[k] with { End = start + held };
                continue;
            }
            double sung = Math.Clamp(LettersIn(words[k].Text) * pace * 1.35, 0.18, 1.6);   // its own length at this line's pace
            double next = words[k + 1].Start, gapTo = next - start;
            // straight into the next word: until it; a pause after it: only as long as it takes
            double end = gapTo <= sung * 1.8 ? next : start + sung;
            words[k] = words[k] with { End = Math.Max(start + 0.05, end) };
        }
    }

    /// <summary>A YAML scalar: "double quoted" (with escapes), 'single quoted' ('' for '), or bare.</summary>
    static string Scalar(string v)
    {
        if (v.Length >= 2 && v[0] == '"' && v[^1] == '"')
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 1; i < v.Length - 1; i++)
            {
                char ch = v[i];
                if (ch != '\\' || i + 1 >= v.Length - 1) { sb.Append(ch); continue; }
                char e = v[++i];
                if (e == 'n') sb.Append('\n');
                else if (e == 't') sb.Append('\t');
                else if (e == 'u' && i + 4 < v.Length - 1 && int.TryParse(v.AsSpan(i + 1, 4), NumberStyles.HexNumber, null, out int u)) { sb.Append((char)u); i += 4; }
                else sb.Append(e);
            }
            return sb.ToString();
        }
        if (v.Length >= 2 && v[0] == '\'' && v[^1] == '\'') return v[1..^1].Replace("''", "'");
        return v;
    }

    // ---- matching ----------------------------------------------------------------------------------------------

    [GeneratedRegex(@"\s*[\(\[](feat\.?|ft\.?|with)\s[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)] private static partial Regex Featuring();
    [GeneratedRegex(@"\s+-\s+(\d{4}\s+)?(remaster(ed)?|radio edit|single version|album version|explicit|clean)(\s+\d{4})?.*$", RegexOptions.IgnoreCase)] private static partial Regex Edition();

    /// <summary>A title or name as compared: lower case, "feat." and editions like "- Remastered 2011" taken off, punctuation ignored.</summary>
    internal static string Norm(string s)
    {
        s = Edition().Replace(Featuring().Replace(s ?? "", ""), "").Replace("&", " and ");
        var sb = new System.Text.StringBuilder();
        foreach (var ch in Letters.Bare(s))
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            else if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
        }
        return sb.ToString().Trim();
    }

    /// <summary>A result is this song: the same title, one of its artists, and its length within 1.5 seconds.</summary>
    internal static bool SameSong(MediaInfo m, string title, string artist, double duration)
    {
        if (Math.Abs(duration - m.Duration) > 1.5) return false;
        if (Norm(title) != Norm(m.Title)) return false;
        string a = Norm(artist), main = Norm(MediaInfo.MainArtist(m.Artist)), all = Norm(m.Artist);
        return a.Length > 0 && (a == main || a == all || a.Contains(main) && main.Length >= 3 || all.Contains(a) && a.Length >= 3);
    }

    /// <summary>LRCLIB: the exact match by title, artist, album and length; else its search, kept only when the result is this song.</summary>
    sealed class LrcLib : ISource
    {
        readonly HttpClient http;
        public string Name => "LRCLIB";
        public LrcLib(HttpMessageHandler handler)
        {
            http = handler == null ? new HttpClient() : new HttpClient(handler);
            http.Timeout = TimeSpan.FromSeconds(10);
            // LRCLIB asks clients to say who they are
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Isola (https://github.com/" + Updater.Repo + ")");
        }

        public async Task<SongLyrics> FindAsync(MediaInfo m, CancellationToken ct)
        {
            string main = MediaInfo.MainArtist(m.Artist);
            string title = Featuring().Replace(m.Title, "").Trim();
            if (!string.IsNullOrWhiteSpace(m.Album))
            {
                foreach (var artist in new[] { main, m.Artist }.Distinct())
                {
                    string url = $"https://lrclib.net/api/get?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}&album_name={Uri.EscapeDataString(m.Album)}&duration={Math.Round(m.Duration).ToString(CultureInfo.InvariantCulture)}";
                    using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
                    if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) continue;
                    resp.EnsureSuccessStatusCode();
                    var o = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                    if (From(o, m) is { } got) return got;
                }
            }
            string q = $"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(main)}";
            using (var resp = await http.GetAsync(q, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                if (JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) is JsonArray arr)
                {
                    // the one from the same album first; every candidate must be this song
                    var hits = arr.Where(o => o != null).OrderByDescending(o => Norm((string)o["albumName"]) == Norm(m.Album) ? 1 : 0);
                    foreach (var o in hits) if (From(o, m) is { } got) return got;
                }
            }
            return null;
        }

        static SongLyrics From(JsonNode o, MediaInfo m)
        {
            if (o == null || (bool?)o["instrumental"] == true) return null;
            string synced = (string)o["syncedLyrics"];
            if (string.IsNullOrWhiteSpace(synced)) return null;   // unsynced words would be out of time: never shown
            double dur = (double?)o["duration"] ?? 0;
            if (!SameSong(m, (string)o["trackName"], (string)o["artistName"], dur)) return null;
            // the lyrics file has each line's end and, for many songs, each word's timing: the line fills in as it's sung
            var l = ParseLyricsFile((string)o["lyricsfile"], m.Duration) is { } lf && Fits(lf, m.Duration) ? lf : ParseLrc(synced, m.Duration);
            l.Source = "LRCLIB";
            return l;
        }
    }
}
