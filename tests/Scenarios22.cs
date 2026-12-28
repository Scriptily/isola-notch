using System.Net;
using Isola.App;
using Isola.Island;
using Isola.Services;
using Isola.Render;

namespace Isola.Tests;

/// <summary>Lyrics: reading LRC and LRCLIB's lyrics file, strict matching, music only, and where they show.</summary>
public static partial class Scenarios
{
    // invented lines (no real song's words in the tests)
    const string Lrc = "[ar:Test Band]\n[ti:Test Song]\n[00:12.00]First line here\n[00:15.50][01:10.00]The chorus line\n[00:19.25]Third line\n[00:24.00]\n[00:30.00]After the break";

    const string LyricsFile = "version: \"1.0\"\nmetadata:\n  title: Test Song\n  duration_ms: 180000\nlines:\n" +
        "- text: \"Hello there \"\n  start_ms: 10000\n  end_ms: 12000\n  words:\n  - text: \"Hello \"\n    start_ms: 10000\n    end_ms: 10800\n  - text: \"there \"\n    start_ms: 10800\n    end_ms: 12000\n" +
        "- text: \"Say \\\"what\\\" now \"\n  start_ms: 13000\n  end_ms: 15000\n  words:\n  - text: \"Say \"\n    start_ms: 13000\n    end_ms: 13500\n  - text: \"\\\"what\\\" \"\n    start_ms: 13500\n    end_ms: 14200\n  - text: now\n    start_ms: 14200\n    end_ms: 15000\n" +
        "- text: \"Last one \"\n  start_ms: 40000\n  end_ms: 42000\n  words:\n  - text: \"Last \"\n    start_ms: 40000\n    end_ms: 41000\n  - text: \"one \"\n    start_ms: 41000\n    end_ms: 42000\n";

    [Scenario("lyrics: LRC lines with repeated choruses and an offset, and the enhanced form with word timings")]
    public static void ParsesLrc()
    {
        var l = LyricsService.ParseLrc(Lrc, 180);
        Eq(6, l.Lines.Count, "five timed lines, the chorus twice (metadata skipped)");
        Eq("First line here", l.Lines[0].Text, "the first");
        Eq(12.0, l.Lines[0].Start, "at 12 s");
        Eq(15.5, l.Lines[0].End, "until the next line");
        Eq("The chorus line", l.Lines[5].Text, "the chorus again at 1:10");
        Eq("", l.Lines[3].Text, "an empty line is a pause");
        True(!l.HasWords, "no word timings");
        Eq(1, l.LineAt(16), "at 16 s: the chorus (lines in time order)");
        Eq(-1, l.LineAt(5), "before the first line: none");
        var shifted = LyricsService.ParseLrc("[offset:+500]\n[00:10.00]a b c\n[00:12.00]d e f\n[00:14.00]g h i", 30);
        Eq(9.5, shifted.Lines[0].Start, "an offset shifts them all");
        var words = LyricsService.ParseLrc("[00:10.00]<00:10.00>Hello <00:10.80>there <00:12.00>\n[00:13.00]<00:13.00>Next <00:13.50>line <00:14.00>", 30);
        True(words.HasWords, "word timings");
        Eq("Hello there", words.Lines[0].Text, "the words make the line");
        Eq(2, words.Lines[0].Words.Count, "two words (the closing tag ends the last)");
        Eq(12.0, words.Lines[0].Words[1].End, "the last word ends at the closing tag");
    }

    [Scenario("lyrics: LRCLIB's lyrics file gives each line's end and each word's timing")]
    public static void ParsesLyricsFile()
    {
        var l = LyricsService.ParseLyricsFile(LyricsFile, 180);
        Eq(3, l.Lines.Count, "three lines");
        True(l.HasWords, "every line has words: it fills in");
        Eq("Hello there", l.Lines[0].Text, "trailing space trimmed");
        Eq(12.0, l.Lines[0].End, "its own end");
        Eq("Say \"what\" now", l.Lines[1].Text, "quotes unescaped");
        Eq(3, l.Lines[1].Words.Count, "three words");
        Eq("now", l.Lines[1].Words[2].Text, "a bare word");
        Eq(0.0, SongLyrics.SungChars(l.Lines[0], 9.9), "before: nothing sung");
        Eq(6.0, SongLyrics.SungChars(l.Lines[0], 10.8), "\"Hello \" sung");
        True(Math.Abs(SongLyrics.SungChars(l.Lines[0], 11.4) - 9.0) < 0.01, "half of \"there \" sung");
        Eq(12.0, SongLyrics.SungChars(l.Lines[0], 13), "all of it");
        Eq(null, LyricsService.ParseLyricsFile("not: yaml lyrics", 100), "not that shape: none");
    }

    [Scenario("lyrics only for music: music apps and a browser playing music (an album named), never videos")]
    public static void LyricsOnlyForMusic()
    {
        True(LyricsService.IsMusic(new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Artist = "A band" }), "Spotify");
        True(LyricsService.IsMusic(new MediaInfo { AppName = "Apple Music", SessionId = "AppleInc.AppleMusicWin", Title = "A song", Artist = "A band" }), "Apple Music");
        True(LyricsService.IsMusic(new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A song", Artist = "A band", Album = "An album" }), "web Spotify in Chrome (it names the album)");
        True(!LyricsService.IsMusic(new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Artist = "A channel" }), "a YouTube video in Chrome: no album, no lyrics");
        True(!LyricsService.IsMusic(new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A podcast video", Artist = "A show", IsVideo = true }), "anything Windows calls a video: never");
        True(!LyricsService.IsMusic(new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Spotify", Artist = "" }), "no artist: no");
    }

    sealed class FakeLrcLib : HttpMessageHandler
    {
        public Func<string, (HttpStatusCode, string)> Answer = _ => (HttpStatusCode.NotFound, "");
        public readonly List<string> Asked = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            string u = req.RequestUri!.AbsoluteUri; Asked.Add(u);
            var (code, body) = Answer(u);
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
        }
    }

    static string Record(string track, string artist, string album, double duration, string synced, string file = null) =>
        new System.Text.Json.Nodes.JsonObject { ["trackName"] = track, ["artistName"] = artist, ["albumName"] = album, ["duration"] = duration, ["instrumental"] = false, ["syncedLyrics"] = synced, ["lyricsfile"] = file }.ToJsonString();

    static (LyricsService.State, SongLyrics) LookUp(FakeLrcLib lib, MediaInfo m)
    {
        Ui.Reset();
        var clock = new FakeClock(); Ui.Clock = clock;
        var svc = new LyricsService(clock, lib);
        Eq(LyricsService.State.Loading, svc.For(m).state, "looking");
        for (int i = 0; i < 200 && svc.For(m).state == LyricsService.State.Loading; i++) Thread.Sleep(10);
        return svc.For(m);
    }

    [Scenario("lyrics are matched strictly: the same title, artist and length, else unavailable; word timings come from the lyrics file")]
    public static void LyricsMatchStrictly()
    {
        var song = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Test Song (feat. Guest)", Artist = "Test Band, Guest", Album = "Test Album", Duration = 180.4, Playing = true };
        var exact = new FakeLrcLib { Answer = u => u.Contains("/api/get") ? (HttpStatusCode.OK, Record("Test Song", "Test Band", "Test Album", 180, Lrc, LyricsFile)) : (HttpStatusCode.OK, "[]") };
        var (st, l) = LookUp(exact, song);
        Eq(LyricsService.State.Ready, st, "found");
        True(l.HasWords, "with word timings from the lyrics file");
        True(exact.Asked[0].Contains("artist_name=Test%20Band") && exact.Asked[0].Contains("track_name=Test%20Song&"), "asked with the main artist and the title without \"feat.\"");

        var wrongLength = new FakeLrcLib { Answer = u => u.Contains("/api/get") ? (HttpStatusCode.OK, Record("Test Song", "Test Band", "Test Album", 184, Lrc)) : (HttpStatusCode.OK, "[" + Record("Test Song", "Test Band", "Other", 190, Lrc) + "]") };
        Eq(LyricsService.State.Unavailable, LookUp(wrongLength, song).Item1, "four seconds off: another version, not used");

        var fromSearch = new FakeLrcLib
        {
            Answer = u => u.Contains("/api/get") ? (HttpStatusCode.NotFound, "") : (HttpStatusCode.OK,
                "[" + Record("Test Song", "Another Band", "Test Album", 180, Lrc) + "," + Record("Test Song", "Test Band", "Best Of", 181, Lrc) + "]")
        };
        var (st2, l2) = LookUp(fromSearch, song);
        Eq(LyricsService.State.Ready, st2, "the search's matching result");
        True(!l2.HasWords, "line timing only (no lyrics file)");

        var unsynced = new FakeLrcLib { Answer = u => u.Contains("/api/get") ? (HttpStatusCode.OK, Record("Test Song", "Test Band", "Test Album", 180, null)) : (HttpStatusCode.OK, "[]") };
        Eq(LyricsService.State.Unavailable, LookUp(unsynced, song).Item1, "words without timings are never shown");

        var tooShort = new FakeLrcLib { Answer = u => u.Contains("/api/get") ? (HttpStatusCode.OK, Record("Test Song", "Test Band", "Test Album", 180, "[05:00.00]Way past the end\n[05:10.00]and more\n[05:20.00]and more")) : (HttpStatusCode.OK, "[]") };
        Eq(LyricsService.State.Unavailable, LookUp(tooShort, song).Item1, "lyrics running past the song's end don't belong to it");

        var video = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Artist = "A channel", Duration = 600 };
        var svc = new LyricsService(new FakeClock(), exact);
        Eq(LyricsService.State.None, svc.For(video).state, "a video: never looked up");
    }

    [Scenario("the lyrics take three lines under the buttons when found, one short line saying so when not, nothing when off or not music")]
    public static void LyricsRoom()
    {
        var (isl, _, clock) = NewIsland();
        var song = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Test Song", Artist = "Test Band", Album = "Test Album", Duration = 180, Playing = true };
        var lib = new FakeLrcLib { Answer = u => u.Contains("/api/get") ? (HttpStatusCode.OK, Record("Test Song", "Test Band", "Test Album", 180, Lrc, LyricsFile)) : (HttpStatusCode.OK, "[]") };
        isl.Svc.Lyrics = new LyricsService(clock, lib);
        var view = new LyricsView("test");
        Eq(LyricsView.NoteH, view.Target(isl, song, true), "looking it up, after nothing: one line's room");
        for (int i = 0; i < 200 && isl.Svc.Lyrics.For(song).state == LyricsService.State.Loading; i++) Thread.Sleep(10);
        Eq(LyricsView.Full(true), view.Target(isl, song, true), "found: three lines' room");
        True(LyricsView.Moving(isl, song), "and frames while they play");
        // skipping on: the next song keeps the room while it's looked up (it bounced down to one line and back)
        var missing = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Unknown", Artist = "Nobody", Album = "None", Duration = 100, Playing = true };
        Eq(LyricsView.Full(true), view.Target(isl, missing, true), "the next song, still being looked up: the same room");
        for (int i = 0; i < 200 && isl.Svc.Lyrics.For(missing).state == LyricsService.State.Loading; i++) Thread.Sleep(10);
        Eq(LyricsView.NoteH, view.Target(isl, missing, true), "not found: a line saying so");
        Eq(0f, view.Target(isl, new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Artist = "A channel", Duration = 600 }, true), "a video: no room at all");
        isl.Cfg.Lyrics = false;
        Eq(0f, view.Target(isl, song, true), "lyrics off: none");
    }

    [Scenario("a settings file from before the verbose log was always on (with its old switch in it) still loads, keeping what else it says")]
    public static void OldVerboseSwitchStillLoads()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-cfg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string f = Path.Combine(dir, "isola.config.json");
            File.WriteAllText(f, "{\"VerboseLog\": false, \"Style\": \"pill\"}");
            var c = Config.Load(f);
            Eq(null, c.LoadError, "it loads without an error");
            Eq("pill", c.Style, "and keeps the rest");
            False(File.Exists(f + ".broken"), "nothing set aside");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Scenario("pausing a song on Now Playing keeps the island's height: the visualizer's room under the lyrics stays (it shrank under a lyrics line that stayed put, and grew back on play)")]
    public static void PauseKeepsLyricsRoom()
    {
        var (isl, _, clock) = NewIsland();
        var song = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Unknown", Artist = "Nobody", Album = "None", Duration = 100, Playing = true, CanNext = true, CanPrev = true };
        isl.Svc.Lyrics = new LyricsService(clock, new FakeLrcLib { Answer = u => (HttpStatusCode.OK, u.Contains("/api/get") ? "{}" : "[]") });
        isl.Svc.Media = new FakeMedia(clock) { Current = song };
        for (int i = 0; i < 200 && isl.Svc.Lyrics.For(song).state == LyricsService.State.Loading; i++) Thread.Sleep(10);
        Eq(LyricsService.State.Unavailable, isl.Svc.Lyrics.For(song).state, "no lyrics for it");
        isl.Expand(isl.P.Dashboard.TabIndex("media"));
        using var off = new Offscreen(1000, 700);
        void Step(double t) { for (double d = 0; d < t; d += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        Step(3);
        float playing = isl.CurrentHeight;
        song.Playing = false; isl.ActivityChanged(); Step(2);
        Eq(playing, isl.CurrentHeight, "paused: the same height");
        song.Playing = true; isl.ActivityChanged(); Step(2);
        Eq(playing, isl.CurrentHeight, "playing again: the same height");
    }

    [Scenario("skipping to a song without lyrics on Now Playing, the play button holds still while the lyrics go and the island shrinks")]
    public static void TransportHoldsStillAsLyricsGo()
    {
        var (isl, _, clock) = NewIsland();
        var song = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Test Song", Artist = "Test Band", Album = "Test Album", Duration = 180, Playing = true, CanNext = true, CanPrev = true };
        var lib = new FakeLrcLib { Answer = u => u.Contains("/api/get") ? (HttpStatusCode.OK, Record("Test Song", "Test Band", "Test Album", 180, Lrc, LyricsFile)) : (HttpStatusCode.OK, "[]") };
        isl.Svc.Lyrics = new LyricsService(clock, lib);
        var media = new FakeMedia(clock) { Current = song };
        isl.Svc.Media = media;
        for (int i = 0; i < 200 && isl.Svc.Lyrics.For(song).state == LyricsService.State.Loading; i++) Thread.Sleep(10);
        Eq(LyricsService.State.Ready, isl.Svc.Lyrics.For(song).state, "the first song's lyrics found");
        isl.Expand(isl.P.Dashboard.TabIndex("media"));
        using var off = new Offscreen(1000, 700);
        float PlayY() { off.Draw(c => isl.Render(c)); return isl.Ux.Find("play")?.Box.CY ?? float.NaN; }
        for (int i = 0; i < 180; i++) { clock.Advance(1 / 60.0, isl); PlayY(); }
        float y0 = PlayY();
        True(!float.IsNaN(y0), "the play button is there");
        // the next song: looked up (the room kept), then none found (the lyrics go and the island shrinks)
        media.Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Unknown", Artist = "Nobody", Album = "None", Duration = 100, Playing = true, CanNext = true, CanPrev = true };
        float lo = y0, hi = y0;
        for (int i = 0; i < 240; i++)
        {
            clock.Advance(1 / 60.0, isl);
            float y = PlayY();
            if (!float.IsNaN(y)) { lo = Math.Min(lo, y); hi = Math.Max(hi, y); }
            if (i == 20) for (int k = 0; k < 200 && isl.Svc.Lyrics.For(media.Current).state == LyricsService.State.Loading; k++) Thread.Sleep(10);
        }
        True(hi - lo < 1, $"the play button moved {hi - lo:0.0} px as the lyrics went (from {lo:0.0} to {hi:0.0}; {y0:0.0} with lyrics, {PlayY():0.0} without)");
        // and back to the song with lyrics: the island grows, the buttons stay
        media.Current = song;
        lo = hi = PlayY();
        for (int i = 0; i < 240; i++) { clock.Advance(1 / 60.0, isl); float y = PlayY(); if (!float.IsNaN(y)) { lo = Math.Min(lo, y); hi = Math.Max(hi, y); } }
        True(hi - lo < 1, $"the play button moved {hi - lo:0.0} px as the lyrics came");
        // hovering (the peek's card) the same: skip to the song without lyrics and back
        isl.CloseToRest("test"); clock.Advance(1, isl);
        isl.SetMode(Mode.Peek, "test");
        for (int i = 0; i < 120; i++) { clock.Advance(1 / 60.0, isl); PlayY(); }
        float p0 = PlayY();
        True(!float.IsNaN(p0), "the peek's play button is there");
        media.Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Unknown", Artist = "Nobody", Album = "None", Duration = 100, Playing = true, CanNext = true, CanPrev = true };
        lo = hi = p0;
        for (int i = 0; i < 240; i++) { clock.Advance(1 / 60.0, isl); float y = PlayY(); if (!float.IsNaN(y)) { lo = Math.Min(lo, y); hi = Math.Max(hi, y); } }
        True(hi - lo < 1, $"the peek's play button moved {hi - lo:0.0} px as the lyrics went");
    }

    [Scenario("the lyrics' room follows the island's height: the card above holds still while the island grows or shrinks")]
    public static void LyricsRoomFollowsTheIsland()
    {
        var (isl, _, clock) = NewIsland();
        isl.Expand(); clock.Advance(3, isl);
        True(Math.Abs(isl.HeightToGo) < 0.5f, "settled");
        True(Math.Abs(LyricsView.Now(isl, 108) - 108) < 0.5f, "settled: all of its room");
        var media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Artist = "A band", Playing = true } };
        isl.Svc.Media = media;
        isl.Alert(new Alert { Key = "n", Kind = "notification", Title = "Hi", Subtitle = "Messages", Seconds = 5 });   // the island grows a row
        clock.Advance(0.016, isl);
        float toGo = isl.HeightToGo;
        True(toGo > 20, $"growing ({toGo:0})");
        Eq(Math.Max(0, 108 - toGo), LyricsView.Now(isl, 108), "the room is what the island has already grown into");
        clock.Advance(1, isl);
        True(Math.Abs(isl.HeightToGo) < 0.5f, "settled again");
    }

    [Scenario("the bars and the glow move as much with music played quietly (Spotify at 75%) as loudly: measured against the song's own peak")]
    public static void QuietPlaybackStillMoves()
    {
        var clock = new FakeClock();
        float peak = 0.18f;
        var ms = new MediaService(clock, null) { AppPeak = _ => peak, OutputPeak = () => peak };
        ms.Current = Playing("Spotify", "Spotify.exe");
        float loud = 0;
        for (int i = 0; i < 120; i++) { clock.Now += 1 / 60.0; loud = ms.Loudness; }
        True(loud > 0.8f, $"a quiet song at its peak reads near full ({loud:0.00}, level {ms.Level:0.00})");
        peak = 0.09f;
        for (int i = 0; i < 30; i++) { clock.Now += 1 / 60.0; loud = ms.Loudness; }
        True(loud < 0.6f && loud > 0.3f, $"half its peak reads about half ({loud:0.00})");
        peak = 0.001f;
        for (int i = 0; i < 1200; i++) { clock.Now += 1 / 60.0; loud = ms.Loudness; }
        True(loud < 0.05f, $"near silence isn't blown up into motion ({loud:0.00})");
    }

    [Scenario("the fill: a word held long sweeps slowly across, a quick one fades in, a line without word timings is lit whole")]
    public static void WordsFillAtTheirPace()
    {
        var slow = new SongLyrics.Word(10.0, 12.0, "Hello ");    // held two seconds
        var quick = new SongLyrics.Word(12.0, 12.1, "a ");       // a tenth of a second
        var after = new SongLyrics.Word(12.1, 12.6, "day");
        var line = new SongLyrics.Line(10.0, 12.6, "Hello a day", new[] { slow, quick, after });
        var at11 = LyricsView.Pieces(line, 11.0, true);
        Eq(3, at11.Count, "a piece for each word");
        True(Math.Abs(at11[0].Progress - 0.5f) < 0.01f, $"halfway through the held word: half swept ({at11[0].Progress:0.00})");
        True(!at11[0].Fade, "a held word sweeps");
        Eq(0f, at11[1].Progress, "the next word not yet");
        True(at11[1].Fade, "a word quicker than the sweep fades in instead");
        Eq((0, 6), (at11[0].Start, at11[0].Length), "the held word's characters");
        Eq((6, 2), (at11[1].Start, at11[1].Length), "then the quick one's");
        var at12 = LyricsView.Pieces(line, 12.05, true);
        Eq(1f, at12[0].Progress, "the held word done");
        True(Math.Abs(at12[1].Progress - 0.5f) < 0.02f, "the quick one half faded in");
        var whole = LyricsView.Pieces(line, 10.2, false);
        Eq(1, whole.Count, "line timing only: one piece");
        Eq(1f, whole[0].Progress, "lit whole");
        // words without spaces (Japanese): each character is a word, and the pieces line up with them
        var jp = new SongLyrics.Line(5, 7, "\u3053\u3093\u306b\u3061\u306f", new[] { new SongLyrics.Word(5, 5.5, "\u3053\u3093"), new SongLyrics.Word(5.5, 6, "\u306b\u3061"), new SongLyrics.Word(6, 7, "\u306f") });
        var jpp = LyricsView.Pieces(jp, 5.75, true);
        Eq((2, 2), (jpp[1].Start, jpp[1].Length), "the second word's characters");
        True(Math.Abs(jpp[1].Progress - 0.5f) < 0.01f, "half sung");
        // words that don't add up to the line's text: lit whole rather than lighting the wrong letters
        var odd = new SongLyrics.Line(0, 2, "Something else", new[] { new SongLyrics.Word(0, 1, "Not "), new SongLyrics.Word(1, 2, "this") });
        Eq(1, LyricsView.Pieces(odd, 0.5, true).Count, "mismatched words: one piece, lit whole");
    }

    [Scenario("right-to-left lyrics are laid out and filled from the right; others from the left")]
    public static void RightToLeftLyrics()
    {
        True(LyricsView.IsRtl("\u05e9\u05dc\u05d5\u05dd \u05e2\u05d5\u05dc\u05dd"), "Hebrew: right to left");
        True(LyricsView.IsRtl("(\u05e9\u05dc\u05d5\u05dd)"), "punctuation first doesn't decide it");
        True(!LyricsView.IsRtl("Hello world"), "English: left to right");
        True(!LyricsView.IsRtl("\u3053\u3093\u306b\u3061\u306f"), "Japanese: left to right");
        True(!LyricsView.IsRtl("Hello \u05e9\u05dc\u05d5\u05dd"), "the first letter decides");
    }

    [Scenario("the lyrics' clock glides to the player's small corrections instead of jumping, and takes a seek at once")]
    public static void LyricsClockGlides()
    {
        var clock = new FakeClock();
        var m = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Artist = "A band", Playing = true, Position = 30, PositionStamp = clock.Now, Duration = 200, Rate = 1 };
        var view = new LyricsView("t");
        double p0 = view.Position(m, clock.Now);
        Eq(30.0, p0, "starts where the player is");
        clock.Now += 1 / 60.0;
        // the player corrects itself by 0.3 s
        m.Position = 30 + 1 / 60.0 + 0.3; m.PositionStamp = clock.Now;
        double p1 = view.Position(m, clock.Now);
        True(p1 - p0 < 0.05, $"a small correction isn't a jump ({p1 - p0:0.000} s in a frame)");
        for (int i = 0; i < 120; i++) { clock.Now += 1 / 60.0; p1 = view.Position(m, clock.Now); }
        True(Math.Abs(p1 - m.LivePosition(clock.Now)) < 0.02, "and it catches up within two seconds");
        m.Position = 90; m.PositionStamp = clock.Now;
        Eq(90.0, view.Position(m, clock.Now), "a seek: taken at once");
    }

    [Scenario("words given only their start last until the next word starts (and the last until the line ends): they fill in, not light up at once")]
    public static void StartOnlyWordsFill()
    {
        const string file = "lines:\n- text: Youre not the one with nothing\n  start_ms: 6750\n  end_ms: 8310\n  words:\n  - text: 'Youre '\n    start_ms: 6750\n  - text: 'not '\n    start_ms: 7071\n  - text: 'the '\n    start_ms: 7317\n  - text: 'one '\n    start_ms: 7450\n  - text: 'with '\n    start_ms: 7658\n  - text: nothing\n    start_ms: 7885\n" +
            "- text: Second line here\n  start_ms: 8310\n  end_ms: 10010\n  words:\n  - text: 'Second '\n    start_ms: 8310\n  - text: 'line '\n    start_ms: 8670\n  - text: here\n    start_ms: 9050\n" +
            "- text: Third line\n  start_ms: 10070\n  end_ms: 11810\n  words:\n  - text: 'Third '\n    start_ms: 10070\n  - text: line\n    start_ms: 10381\n";
        var l = LyricsService.ParseLyricsFile(file, 120);
        var w = l.Lines[0].Words;
        Eq(7.071, w[0].End, "sung straight into the next word: lasts until it");
        Eq(8.31, w[^1].End, "the last word: the next line comes before it would have finished, so until the line's end");
        var at7 = LyricsView.Pieces(l.Lines[0], 6.9, true);
        True(at7[0].Progress > 0.3f && at7[0].Progress < 0.6f, $"halfway through the first word: partly filled ({at7[0].Progress:0.00}), not lit at once");
        True(!at7[0].Fade, "and it sweeps (a third of a second is long enough)");
    }

    [Scenario("a line's last word, given only its start, lasts as long as it takes at the line's pace: the instrumental after it doesn't draw it out")]
    public static void LastWordNotDrawnOut()
    {
        var words = new List<SongLyrics.Word> {
            new(13.460, 13.460, "That "), new(13.598, 13.598, "song "), new(13.854, 13.854, "has "), new(14.071, 14.071, "been "), new(14.308, 14.308, "rehearsed") };
        LyricsService.EstimateEnds(words, 16.18, 16.18);
        Eq(13.598, words[0].End, "the first words run into each other");
        Eq(14.308, words[3].End, "up to the last word");
        True(words[4].End > 15.2 && words[4].End < 15.6, $"the last word: about 1.2 s, held as last words are, the rest is instrumental ({words[4].End - words[4].Start:0.00} s; it took 1.9 s)");
        // a pause in the middle of a line: the word before it ends, it doesn't stretch over the pause
        var paused = new List<SongLyrics.Word> { new(1.0, 1.0, "Hey "), new(1.2, 1.2, "you "), new(4.0, 4.0, "there "), new(4.25, 4.25, "now") };
        LyricsService.EstimateEnds(paused, 5, 5);
        True(paused[1].End < 1.8, $"\"you\" ends before the pause ({paused[1].End:0.00}), not at 4 s");
        Eq(4.25, paused[2].End, "then runs on into the next word");
        // the line knows when its singing ended (the dots can show in a long break)
        var file = "lines:\n- text: That song has been rehearsed\n  start_ms: 13460\n  end_ms: 16180\n  words:\n  - text: 'That '\n    start_ms: 13460\n  - text: 'song '\n    start_ms: 13598\n  - text: 'has '\n    start_ms: 13854\n  - text: 'been '\n    start_ms: 14071\n  - text: rehearsed\n    start_ms: 14308\n" +
            "- text: Next line one\n  start_ms: 16180\n  end_ms: 18000\n  words:\n  - text: 'Next '\n    start_ms: 16180\n  - text: 'line '\n    start_ms: 16600\n  - text: one\n    start_ms: 17000\n" +
            "- text: And a third\n  start_ms: 18100\n  end_ms: 19700\n  words:\n  - text: 'And '\n    start_ms: 18100\n  - text: 'a '\n    start_ms: 18400\n  - text: third\n    start_ms: 18600\n";
        var l = LyricsService.ParseLyricsFile(file, 120);
        True(l.Lines[0].End < 15.6, $"the line's singing ends with its last word ({l.Lines[0].End:0.00})");
        // the older LRC form: a last word without a closing time is estimated the same way
        var lrc = LyricsService.ParseLrc("[00:13.46]<00:13.46>That <00:13.60>song <00:13.85>has <00:14.07>been <00:14.31>rehearsed\n[00:16.18]<00:16.18>Next <00:16.60>one <00:17.00>\n[00:18.10]<00:18.10>And <00:18.40>third <00:19.00>", 120);
        True(lrc.Lines[0].Words[^1].End < 15.6, $"LRC: the last word isn't drawn out either ({lrc.Lines[0].Words[^1].End:0.00})");
        Eq(17.0, lrc.Lines[1].Words[^1].End, "a closing time tag is kept as given");
    }

    [Scenario("a line's last word fills in even when the file ends the line right where the word starts: only the next line cuts it short, and a real end is kept")]
    public static void LastWordFillsIn()
    {
        // "Two words" at 10 s, its last word at 10.4 with or without its own end, the line's end, and the next line's start
        static SongLyrics Song(int lineEnd, int next, int wordEnd = 0) => LyricsService.ParseLyricsFile($"lines:\n- text: Two words\n  start_ms: 10000\n  end_ms: {lineEnd}\n  words:\n  - text: 'Two '\n    start_ms: 10000\n  - text: words\n    start_ms: 10400\n" + (wordEnd > 0 ? $"    end_ms: {wordEnd}\n" : "")
            + (next > 0 ? $"- text: Next\n  start_ms: {next}\n  end_ms: {next + 900}\n  words:\n  - text: Next\n    start_ms: {next}\n" : ""), 60);
        double Held(int lineEnd, int next, int wordEnd = 0) { var l = Song(lineEnd, next, wordEnd).Lines[0]; Near(l.Words[^1].End, l.End, 1e-9, "the line lasts as long as its last word"); return l.Words[^1].End - 10.4; }
        double free = Held(10400, 0); True(free is >= 0.35 and <= 1.8, $"the line's end right at its start ({free:0.00} s)");
        Near(free, Held(10490, 14000), 1e-9, "0.09 s after it: the same"); Near(free, Held(14000, 14000), 1e-9, "far after it: not drawn out over the instrumental");
        int a = (int)Math.Round(10400 + free * 1000 * 1.3); Near(a / 1000.0 - 10.4, Held(a, 14000), 1e-6, "a believable end, a little later: used"); Near(free, Held((int)(10400 + free * 1000 * 0.8), 14000), 1e-9, "never shorter for it");
        Near(0.25, Held(10490, 10650), 1e-6, "the next line cuts it off"); Near(0.12, Held(10490, 10430), 1e-6, "but it's never nothing"); Near(0.2, Held(10490, 14000, 10600), 1e-6, "its own end is kept"); Near(2.1, Held(10490, 14000, 12500), 1e-6, "a long one too, past the line's end");
        var half = LyricsView.Pieces(Song(10490, 14000).Lines[0], 10.4 + free / 2, true)[^1]; Near(0.5, half.Progress, 0.02, "half sung: half filled"); False(half.Fade, "sweeping");
        // the older form: the next line, or the song's length, is all it has; a player that gives no length leaves the last word alone
        const string lrc = "[00:10.00]<00:10.00>Two <00:10.40>words\n[00:10.65]<00:10.65>Two <00:11.05>words"; var l = LyricsService.ParseLrc(lrc, 0);
        Near(0.25, l.Lines[0].Words[^1].End - 10.4, 1e-6, "LRC: cut off by the next line"); Near(free, l.Lines[1].Words[^1].End - 11.05, 1e-6, "LRC: the song's last word, its length unknown"); Near(0.3, LyricsService.ParseLrc(lrc, 11.35).Lines[1].Words[^1].End - 11.05, 1e-6, "LRC: the song ends");
        // two lines with one time tag (a lyric and its translation): neither cuts the other's last word off
        var both = LyricsService.ParseLrc("[00:10.00]<00:10.00>Two <00:10.40>words\n[00:10.00]<00:10.00>Dos <00:10.40>palabras\n[00:14.00]<00:14.00>Next <00:14.40>one", 60);
        Near(1.333, both.Lines[0].Words[^1].End - 10.4, 0.001, "LRC: the first of two at one time"); Near(1.8, both.Lines[1].Words[^1].End - 10.4, 0.001, "LRC: and the second");
    }

    [Scenario("lyrics whose words start impossibly close together fill in over the line instead of at once; a fast line that can be sung isn't touched, in both formats")]
    public static void RushedLinesSpread()
    {
        // lines of ten four-letter words: when each starts, and how far apart its words are
        static (double at, double gap)[] Then(double at, double gap, params double[] next) => new[] { (at, gap) }.Concat(next.Select(n => (n, 0.3))).ToArray();
        static SongLyrics File((double at, double gap)[] ls) => LyricsService.ParseLyricsFile("lines:\n" + string.Concat(ls.Select(l => $"- text: {string.Join(' ', Enumerable.Repeat("four", 10))}\n  start_ms: {l.at * 1000:0}\n  end_ms: {l.at * 1000 + 900:0}\n  words:\n" + string.Concat(Enumerable.Range(0, 10).Select(k => $"  - text: 'four '\n    start_ms: {(l.at + k * l.gap) * 1000:0}\n")))), 60);
        static string Tag(double t) => $"{(int)t / 60:00}:{t % 60:00.00}";
        static SongLyrics Lrc((double at, double gap)[] ls) => LyricsService.ParseLrc(string.Join('\n', ls.Select(l => $"[{Tag(l.at)}]" + string.Concat(Enumerable.Range(0, 10).Select(k => $"<{Tag(l.at + k * l.gap)}>four ")))), 60);
        foreach (var (name, read) in new (string, Func<(double, double)[], SongLyrics>)[] { ("lyrics file", File), ("LRC", Lrc) })
        {
            var s = read(Then(10, 0.02, 13, 16.2, 19.4)); var w = s.Lines[0].Words; double long_ = w[^1].End - w[0].Start;
            Near(10, w[0].Start, 1e-9, name + ": its first word stays"); True(long_ is >= 2.5 and <= 3.0, $"{name}: over the line ({long_:0.00} s)"); Near(w[^1].End, s.Lines[0].End, 1e-9, name + ": to its last word's end");
            for (int k = 0; k + 1 < w.Count; k++) { Near(long_ / 10, w[k + 1].Start - w[k].Start, 1e-6, name + ": evenly"); Near(w[k + 1].Start, w[k].End, 1e-9, name + ": each into the next"); }
            for (int i = 1; i < 4; i++) for (int k = 0; k < 10; k++) Near(new[] { 0, 13, 16.2, 19.4 }[i] + k * 0.3, s.Lines[i].Words[k].Start, 0.001, name + ": the others as they were");
            Near(24.5, LyricsHalf(s.Lines[0]), 2, name + ": half filled halfway");
            True(read(Then(10, 0.02, 30)).Lines[0].Words[^1].End < 17, name + ": not through a long pause after it");
            var fast = read(Then(10, 0.16, 13, 16.2, 19.4)); for (int k = 0; k < 10; k++) Near(10 + k * 0.16, fast.Lines[0].Words[k].Start, 0.001, name + ": fast, but it can be rapped");
        }
        // one jump is a slip in a song that's right otherwise, and a sign in one where a third are wrong
        static SongLyrics.Line L(double at, params double[] starts) => new(at, at + 3, "x", starts.Select((t, k) => new SongLyrics.Word(at + t, k + 1 < starts.Length ? at + starts[k + 1] : at + t + 0.3, "four")).ToList());
        double[] slip = { 0, 0.4, 0.42, 0.9, 1.3 }, well = { 0, 0.4, 0.8, 1.2, 1.6 }, wrong = { 0, 0.02, 0.04, 0.06, 0.08 };
        var few = new List<SongLyrics.Line> { L(0, wrong), L(3, slip), L(6, well), L(9, well), L(12, well) }; LyricsService.SpreadRushed(few); Near(3.42, few[1].Words[2].Start, 1e-9, "left alone"); True(few[0].Words[1].Start > 0.2, "the wrong one isn't");
        var many = new List<SongLyrics.Line> { L(0, wrong), L(3, slip), L(6, well), L(9, wrong) }; LyricsService.SpreadRushed(many); True(many[1].Words[2].Start > 3.42, "not believed there"); Near(6.4, many[2].Words[1].Start, 1e-9, "a line with no jump is");
        var none = new List<SongLyrics.Line> { L(0, slip), new(3, 6, "", Array.Empty<SongLyrics.Word>()) }; LyricsService.SpreadRushed(none); Near(0.42, none[0].Words[2].Start, 1e-9, "no such line in the song: nothing changes");
        static double LyricsHalf(SongLyrics.Line l) => SongLyrics.SungChars(l, (l.Words[0].Start + l.Words[^1].End) / 2);
    }

    [Scenario("the breathing dots stay through a whole instrumental break until the next line starts; a short breath between lines keeps the sung line")]
    public static void DotsLastTheBreak()
    {
        var lyrics = new SongLyrics { HasWords = true, Lines = new[] {
            new SongLyrics.Line(48, 52, "The line before the break", Array.Empty<SongLyrics.Word>()),
            new SongLyrics.Line(64, 66, "The line after it", Array.Empty<SongLyrics.Word>()),
            new SongLyrics.Line(66.5, 68, "Right after, a breath", Array.Empty<SongLyrics.Word>()),
            new SongLyrics.Line(70, 72, "Last", Array.Empty<SongLyrics.Word>()) } };
        True(!LyricsView.Resting(lyrics, 0, 52.2), "just sung: the line still shows");
        True(LyricsView.Resting(lyrics, 0, 53), "the break: the dots");
        True(LyricsView.Resting(lyrics, 0, 61.5), "3 s before the next line, still the break: still the dots (the sung line came back here)");
        True(LyricsView.Resting(lyrics, 0, 63.9), "until the next line starts");
        Eq(1, lyrics.LineAt(64.1), "then the next line");
        True(!LyricsView.Resting(lyrics, 1, 66.3), "half a second to the next line: a breath, no dots");
        True(!LyricsView.Resting(lyrics, 2, 69.5), "a 2 s gap: still a breath");
        True(LyricsView.Resting(lyrics, 3, 73.5), "after the last line: the dots");
    }

    [Scenario("the breathing dots breathe only while the song plays: paused they settle still, and pick up where they were")]
    public static void DotsRestWhilePaused()
    {
        var ux = new Ux();
        var view = new LyricsView("t");
        var m = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Artist = "A band", Playing = true };
        double now = 100;
        var (p0, _) = view.Breath(m, now, ux);
        for (int i = 0; i < 60; i++) { now += 1 / 60.0; ux.Step(1 / 60.0); view.Breath(m, now, ux); }
        var (p1, a1) = view.Breath(m, now, ux);
        True(p1 - p0 > 0.9, $"playing: the rhythm runs ({p1 - p0:0.00} s)");
        True(a1 > 0.95f, "and they breathe fully");
        m.Playing = false;
        for (int i = 0; i < 120; i++) { now += 1 / 60.0; ux.Step(1 / 60.0); view.Breath(m, now, ux); }
        var (p2, a2) = view.Breath(m, now, ux);
        True(Math.Abs(p2 - p1) < 0.02, "paused: the rhythm stops");
        True(a2 < 0.05f, $"and they settle still ({a2:0.00})");
        m.Playing = true;
        for (int i = 0; i < 30; i++) { now += 1 / 60.0; ux.Step(1 / 60.0); view.Breath(m, now, ux); }
        var (p3, _) = view.Breath(m, now, ux);
        True(p3 > p2 && p3 - p2 < 0.6, "playing again: it picks up from where it was");
    }

    [Scenario("summaries name each app once: a text from the phone through Phone Link and one on the PC are both Messages")]
    public static void SummaryNamesPhoneAppsOnce()
    {
        var (isl, host, clock) = NewIsland(new Config { HoldWhileFocused = true });
        var media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Playing = true } };
        isl.Svc.Media = media;
        isl.Alert(new Alert { Key = "n1", Kind = "notification", Title = "Sam", Subtitle = "Messages", Detail = "hi" });
        isl.Alert(new Alert { Key = "n2", Kind = "notification", Title = "Alex", Subtitle = "Messages · Phone Link", Detail = "on my way" });
        isl.Alert(new Alert { Key = "pods", Kind = "bluetooth", Title = "AirPods Pro 2", Subtitle = "Connected" });
        clock.Advance(1, isl);
        media.Current.Playing = false; isl.ActivityChanged();
        clock.Advance(2, isl);
        Eq("focus:summary", isl.CurrentAlert?.Key, "one summary");
        Eq("Messages, AirPods Pro 2", isl.CurrentAlert.Subtitle, "Messages named once");
        Eq("WhatsApp", Isola.Island.Island.AppName("WhatsApp"), "other apps as they are");
    }

    [Scenario("a burst of timeline events is one read a moment after it settles, and reads come at most once a second")]
    public static void TimelineReadsArePaced()
    {
        var p = new Isola.Services.TimelinePacer();
        int reads = 0; double due = double.NaN;
        // a browser's burst: an event every 50 ms for two seconds
        for (double t = 0; t < 2.0; t += 0.05)
        {
            if (!double.IsNaN(due) && t >= due) { p.Done(); p.Read(due); reads++; due = double.NaN; }
            if (p.Event(t) is double wait) due = t + wait;
        }
        if (!double.IsNaN(due)) { p.Done(); p.Read(due); reads++; }
        True(reads <= 3, $"forty events, {reads} reads");
        True(reads >= 2, "but the timeline still keeps up");
        var q = new Isola.Services.TimelinePacer();
        Eq(Isola.Services.TimelinePacer.Quiet, q.Event(10) ?? -1, "the first waits only for the burst to settle");
        Eq(null, q.Event(10.1), "one read on its way at a time");
        q.Done(); q.Read(10.3);
        True(Math.Abs((q.Event(10.4) ?? -1) - 0.9) < 1e-9, "the next no sooner than a second after the last");
    }
}
