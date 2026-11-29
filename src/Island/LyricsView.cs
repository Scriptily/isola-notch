using Vortice.DirectWrite;
using Color4 = Vortice.Mathematics.Color4;
using Isola.Render;
using Isola.Services;

namespace Isola.Island;

/// <summary>
/// The lyrics of the song playing, under the media's buttons: the line being sung, lit and glowing (filling in
/// word by word, with a soft edge, where the lyrics have word timings, as Apple Music's do), and the next two
/// lines dimmer below. When the singing moves on, the lines slide up. Only for music, and only when a strict match
/// was found; otherwise it says the song has no lyrics here.
/// <para>
/// Its room grows and shrinks with the island itself: the area takes whatever the island's height still has to
/// go, so the cover and buttons above stay put while it opens or closes. A song still being looked up keeps the
/// room the last one had (skipping through songs made it bounce), and lyrics on their way out fade as their room
/// closes.
/// </para>
/// </summary>
public sealed class LyricsView
{
    readonly string id;
    int shownLine = -2; string shownFor;
    double smoothPos = double.NaN, smoothAt; string smoothFor;
    float lastTarget;
    SongLyrics leaving; MediaInfo leavingMedia; double leavingPos;
    public LyricsView(string id) { this.id = id; }

    /// <summary>Whether lyrics show for what's playing (music, the setting on).</summary>
    public static bool Wanted(Island isl, MediaInfo m) => isl.Cfg.Lyrics && isl.Cfg.Media && isl.Svc?.Lyrics != null && LyricsService.IsMusic(m);

    public static float Full(bool large) => large ? 104 : 88;
    public const float NoteH = 30;
    /// <summary>Room kept under the lyrics when they're the last thing in the island: the glow's visualizer rises there, and the text clashed with its bars.</summary>
    public const float BarsPad = 24;

    /// <summary>
    /// The room the lyrics should have: three lines when there are some, one short line for a note, none for what
    /// isn't music. While a song is being looked up it keeps the room the last one had.
    /// </summary>
    public float Target(Island isl, MediaInfo m, bool large)
    {
        float h;
        if (!Wanted(isl, m)) h = 0;
        else h = isl.Svc.Lyrics.For(m).state switch
        {
            LyricsService.State.Ready => Full(large),
            LyricsService.State.Loading => lastTarget > NoteH ? lastTarget : NoteH,
            LyricsService.State.None => 0,
            _ => NoteH,
        };
        lastTarget = h;
        return h;
    }

    /// <summary>The room right now: the target, less what the island's height still has to go (so the rest of the card holds still).</summary>
    public static float Now(Island isl, float target) => Math.Max(0, target - isl.HeightToGo);

    /// <summary>A word sung faster than this fades in: too quick for a sweep to read.</summary>
    internal const double SweepAtLeast = 0.16;

    /// <summary>
    /// The song's position for the lyrics: it runs on its own and glides to each report from the player, which
    /// corrects its position every second or so by a little either way (the fill jumped back and forth with each
    /// correction); a seek or a pause is taken at once.
    /// </summary>
    internal double Position(MediaInfo m, double now)
    {
        double target = m.LivePosition(now);
        if (m.TrackKey != smoothFor || double.IsNaN(smoothPos) || !m.Playing || Math.Abs(target - smoothPos) > 1.2)
        { smoothFor = m.TrackKey; smoothPos = target; smoothAt = now; return target; }
        double dt = Math.Clamp(now - smoothAt, 0, 0.1);
        smoothAt = now;
        smoothPos += dt * (m.Rate > 0 ? m.Rate : 1);
        smoothPos += (target - smoothPos) * Math.Min(1, dt * 2.5);
        return smoothPos;
    }

    /// <summary>
    /// How far each word of a line has been sung at <paramref name="pos"/>: from its start to its end, so a word held
    /// long fills slowly and a quick one quickly; one quicker than <see cref="SweepAtLeast"/> fades in instead. A line
    /// without word timings is lit whole.
    /// </summary>
    internal static List<Canvas.Sung> Pieces(SongLyrics.Line line, double pos, bool words)
    {
        var list = new List<Canvas.Sung>();
        if (!words || line.Words.Count == 0 || string.Concat(line.Words.Select(w => w.Text)).TrimEnd() != line.Text)
        {
            list.Add(new Canvas.Sung(0, line.Text.Length, 1, false));
            return list;
        }
        int at = 0;
        foreach (var w in line.Words)
        {
            double len = w.End - w.Start;
            float p = pos >= w.End ? 1 : pos <= w.Start ? 0 : (float)((pos - w.Start) / Math.Max(0.001, len));
            list.Add(new Canvas.Sung(at, Math.Min(w.Text.Length, Math.Max(0, line.Text.Length - at)), p, len < SweepAtLeast));
            at += w.Text.Length;
        }
        return list;
    }

    /// <summary>
    /// An instrumental break: the line has been sung and the next is a good while after it. The breathing dots show
    /// from the end of the singing until the next line starts. They used to go once the next line was 2.5 s away,
    /// and the line already sung came back, lit, for the last seconds of the break.
    /// </summary>
    internal static bool Resting(SongLyrics lyrics, int at, double pos)
    {
        if (at < 0) return false;
        var line = lyrics.Lines[at];
        if (line.End <= line.Start || pos <= line.End + 0.8) return false;
        return at + 1 >= lyrics.Lines.Count || lyrics.Lines[at + 1].Start - line.End > BreakAtLeast;
    }

    /// <summary>A gap between lines shorter than this is a breath, not a break: the sung line stays.</summary>
    internal const double BreakAtLeast = 3.0;

    /// <summary>Written right to left (Hebrew and others): it's laid out, aligned and filled from the right.</summary>
    internal static bool IsRtl(string s)
    {
        foreach (char ch in s)
        {
            if (ch >= 0x0590 && ch <= 0x08FF || ch >= 0xFB1D && ch <= 0xFDFF || ch >= 0xFE70 && ch <= 0xFEFF) return true;
            if (char.IsLetter(ch)) return false;   // the first letter decides, as reading direction is set by the first strong character
        }
        return false;
    }

    /// <summary>Lyrics are moving (the line filling in, a slide): the island draws every frame while they show.</summary>
    public static bool Moving(Island isl, MediaInfo m) =>
        Wanted(isl, m) && m.Playing && isl.Svc.Lyrics.For(m).state == LyricsService.State.Ready;

    public void Draw(Island isl, Canvas c, Ux ux, Box a, MediaInfo m, float t, bool large)
    {
        if (a.H < 4) { leaving = null; return; }
        double now = isl.Clock.Now;
        var (state, lyrics) = Wanted(isl, m) ? isl.Svc.Lyrics.For(m) : (LyricsService.State.None, null);
        // another song: the new one's lyrics fade in (and the old ones are kept to fade out if the room closes)
        string key = Wanted(isl, m) ? m.TrackKey : null;
        if (key != shownFor)
        {
            shownFor = key; shownLine = -2;
            ux.Forget(id + ":"); ux.AnimFrom(id + ":in", 0, 1, SpringSpec.Content);
        }
        float fadeIn = ux.Anim(id + ":in", 1, SpringSpec.Content);
        double pos = state == LyricsService.State.Ready ? Position(m, now) : 0;
        if (state == LyricsService.State.Ready && lyrics != null) { leaving = lyrics; leavingMedia = m; leavingPos = pos; }

        // no lyrics for this (a video took over): the last ones fade as their room closes
        if (state is LyricsService.State.None)
        {
            if (leaving != null) Lines(c, ux, a, leavingMedia, leaving, leavingPos, now, t * Math.Clamp(a.H / Full(large), 0, 1), large, frozen: true);
            return;
        }
        c.FadeClip(a, 0, 1, 10);
        c.Push(null, fadeIn * t);
        if (state == LyricsService.State.Loading)
        {
            // the shape of lyrics while they're looked up (three lines if the last song had lyrics, one otherwise)
            if (a.H > NoteH + 20)
                for (int k = 0; k < 3; k++) Paint.Skeleton(c, new Box(a.X, a.Y + 8 + k * 30, a.W * (k == 0 ? 0.62f : 0.48f - k * 0.08f), k == 0 ? 14 : 10), 5, now, 0.7f);
            else Paint.Skeleton(c, Box.Centered(a.CX, a.Y + NoteH / 2, Math.Min(260, a.W * 0.6f), 10), 5, now, 0.7f);
        }
        else if (state != LyricsService.State.Ready || lyrics == null)
            c.Text("Lyrics unavailable for this song", new Box(a.X, a.Y, a.W, NoteH), 12.5f, Col.White.A(0.55f), FontWeight.SemiBold, HAlign.Center, VAlign.Middle);
        c.Pop();
        c.Unfade();
        if (state == LyricsService.State.Ready && lyrics != null) Lines(c, ux, a, m, lyrics, pos, now, fadeIn * t, large, frozen: false);
    }

    /// <summary>How long a line takes to move up when the singing moves on: unhurried, so the eye can follow it.</summary>
    static readonly SpringSpec SlideSpec = new(0.45, 1.0);
    /// <summary>The lines after the one being sung, at this share of its size.</summary>
    const float NextScale = 0.75f;

    /// <summary>
    /// The lines as one moving column. Every line is laid out the same way (same size, weight and width, so it wraps
    /// the same wherever it is) and drawn scaled: the one being sung at full size and lit, the next ones smaller and
    /// dimmer. When the singing moves on, each line glides from where it was to where it goes, growing or shrinking
    /// and brightening or dimming as it moves; the line just sung slides up and fades, and a new one fades in at the
    /// bottom. Before, the incoming line jumped from the small dim style to the big bright one, and moved by a fixed
    /// step whatever the height of the line above it.
    /// </summary>
    void Lines(Canvas c, Ux ux, Box a, MediaInfo m, SongLyrics lyrics, double pos, double now, float t, bool large, bool frozen)
    {
        int at = lyrics.LineAt(pos);
        if (!frozen && at != shownLine)
        {
            // the singing moved on by a line: the column moves up; a jump (a seek) crossfades instead
            if (shownLine >= -1 && at == shownLine + 1) { ux.Forget(id + ":slide"); ux.AnimFrom(id + ":slide", 1, 0, SlideSpec); }
            else if (shownLine >= -1) { ux.Forget(id + ":jump"); ux.AnimFrom(id + ":jump", 0, 1, SpringSpec.Content); }
            shownLine = at;
        }
        float slide = frozen ? 0 : ux.Anim(id + ":slide", 0, SlideSpec), jump = frozen ? 1 : ux.Anim(id + ":jump", 1, SpringSpec.Content);
        float size = large ? 20 : 17, gap = large ? 8 : 6, dotsH = size * 1.25f;
        var accent = m.Palette is { Length: > 0 } ? Col.Mix(Col.Legible(m.Palette[0]), Col.White, 0.35f) : Col.White;
        float x = a.X, w = a.W, y0 = a.Y + 2;
        int count = lyrics.Lines.Count;
        bool resting = Resting(lyrics, at, pos);
        bool leavingDots = at - 1 < 0 || Resting(lyrics, at - 1, pos);   // the line before was a break (or the song's start)
        bool Dots(int i) => i < 0 || (i == at && resting) || (i == at - 1 && leavingDots);
        float Height(int i) => Dots(i) ? dotsH : i >= count ? 0 : c.Measure(Shown(lyrics.Lines[i].Text), size, FontWeight.Bold, w, true).h;
        static float ScaleAt(float rank) => rank <= 0 ? 1 : rank >= 1 ? NextScale : 1 + (NextScale - 1) * rank;
        // where each line sits with line `top` being sung (the line above it just out of view)
        Dictionary<int, float> Column(int top)
        {
            var y = new Dictionary<int, float> { [top] = y0 };
            for (int i = top + 1; i <= top + 4; i++) y[i] = y[i - 1] + Height(i - 1) * ScaleAt(i - 1 - top) + gap;
            y[top - 1] = y0 - (Height(top - 1) + gap);
            return y;
        }
        var now0 = Column(at);
        var was = slide > 0.001f ? Column(at - 1) : now0;

        c.FadeClip(a, 1, 1, 10);
        c.Push(null, jump * t);
        var oldT = c.Transform;
        for (int i = Math.Max(-1, at - 1); i <= at + 3 && i < count; i++)
        {
            if (i < 0 && !Dots(i)) continue;
            float rank = i - at + slide;   // 0 being sung, 1 and 2 next, below 0 leaving; in between while it moves
            float y = now0[i] + (was[i] - now0[i]) * slide;
            if (y > a.Bottom + 4) continue;
            float alpha = rank < 0 ? 1 + rank : rank <= 1 ? 1 : rank <= 2 ? 0.5f + (0.28f - 0.5f) * (rank - 1) : rank <= 3 ? 0.28f * (3 - rank) : 0;
            if (alpha < 0.01f) continue;
            float sc = ScaleAt(rank);
            if (Dots(i))
            {
                // a break (or the song's start): the breathing dots, moving with the column
                float k = rank < 0 ? 1 + rank : rank <= 1 ? 1 - rank * 0.5f : alpha;
                this.DrawDots(c, new Box(x, y, w, dotsH * sc), Breath(m, now, ux), accent.A(0.8f * k));
                continue;
            }
            var line = lyrics.Lines[i];
            string text = Shown(line.Text);
            bool rtl = IsRtl(text);
            c.Transform = System.Numerics.Matrix3x2.CreateScale(sc, new System.Numerics.Vector2(rtl ? x + w : x, y)) * oldT;
            var box = new Box(x, y, w, Height(i) + 4);
            var whole = new[] { new Canvas.Sung(0, text.Length, 1, false) };
            if (rank < 0)
                // sung, sliding up and away, lit as it was
                c.FillWords(text, box, size, FontWeight.Bold, Col.White.A(0), Col.White.A(alpha), whole, rtl);
            else if (rank <= 1)
            {
                // being sung, or becoming it: from the next line's dim to lit, filling with the words where there are timings
                float cur = 1 - rank;
                float dim = 0.5f + ((lyrics.HasWords ? 0.32f : 0) - 0.5f) * cur;
                var pieces = i == at && line.Text.Length > 0 ? Pieces(line, pos, lyrics.HasWords) : whole.ToList();
                c.FillWords(text, box, size, FontWeight.Bold, Col.White.A(dim), Col.White.A(cur), pieces, rtl, accent, 0.55f * cur);
            }
            else c.FillWords(text, box, size, FontWeight.Bold, Col.White.A(alpha), Col.White.A(0), Array.Empty<Canvas.Sung>(), rtl);
            c.Transform = oldT;
        }
        c.Transform = oldT;
        c.Pop();
        c.Unfade();
    }

    static string Shown(string text) => text.Length == 0 ? "♪" : text;
    static HAlign Align(string text) => IsRtl(text) ? HAlign.Right : HAlign.Left;

    double breathPhase, breathAt = double.NaN;

    /// <summary>
    /// Where the dots are in their breathing, and how much they breathe: the rhythm runs only while the song plays,
    /// and paused they settle to an even, still row (they kept breathing over a paused song).
    /// </summary>
    internal (double phase, float amount) Breath(MediaInfo m, double now, Ux ux)
    {
        double dt = double.IsNaN(breathAt) ? 0 : Math.Clamp(now - breathAt, 0, 0.1);
        breathAt = now;
        if (m.Playing) breathPhase += dt;
        return (breathPhase, ux.Anim(id + ":breathe", m.Playing ? 1 : 0, SpringSpec.Smooth));
    }

    /// <summary>A pause in the singing: three dots breathing in turn, as Apple Music shows; still while the song is paused.</summary>
    void DrawDots(Canvas c, Box b, (double phase, float amount) breath, Color4 col)
    {
        for (int i = 0; i < 3; i++)
        {
            float k = 0.5f + 0.5f * breath.amount * (float)Math.Sin(breath.phase * 3.2 - i * 0.7);
            float r = 3.2f + 1.2f * k;
            c.Fill(Box.Centered(b.X + 6 + i * 16, b.CY, r * 2, r * 2), col.A(col.A * (0.35f + 0.65f * k)), r);
        }
    }
}
