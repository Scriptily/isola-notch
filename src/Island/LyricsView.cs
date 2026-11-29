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
    float lastTarget;
    SongLyrics leaving; MediaInfo leavingMedia; double leavingPos;
    public LyricsView(string id) { this.id = id; }

    /// <summary>Whether lyrics show for what's playing (music, the setting on).</summary>
    public static bool Wanted(Island isl, MediaInfo m) => isl.Cfg.Lyrics && isl.Cfg.Media && isl.Svc?.Lyrics != null && LyricsService.IsMusic(m);

    public static float Full(bool large) => large ? 108 : 96;
    public const float NoteH = 30;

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
        if (state == LyricsService.State.Ready && lyrics != null) { leaving = lyrics; leavingMedia = m; leavingPos = m.LivePosition(now); }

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
            c.Text("Lyrics unavailable for this song", new Box(a.X, a.Y, a.W, NoteH), 12, Col.White.A(0.38f), FontWeight.Medium, HAlign.Center, VAlign.Middle);
        c.Pop();
        c.Unfade();
        if (state == LyricsService.State.Ready && lyrics != null) Lines(c, ux, a, m, lyrics, m.LivePosition(now), now, fadeIn * t, large, frozen: false);
    }

    void Lines(Canvas c, Ux ux, Box a, MediaInfo m, SongLyrics lyrics, double pos, double now, float t, bool large, bool frozen)
    {
        int at = lyrics.LineAt(pos);
        if (!frozen && at != shownLine)
        {
            // the singing moved on by a line: the lines slide up; a jump (a seek) crossfades instead
            if (shownLine >= -1 && at == shownLine + 1) { ux.Forget(id + ":slide"); ux.AnimFrom(id + ":slide", 1, 0, SpringSpec.Content); }
            else if (shownLine >= -1) { ux.Forget(id + ":jump"); ux.AnimFrom(id + ":jump", 0, 1, SpringSpec.Content); }
            shownLine = at;
        }
        float slide = frozen ? 0 : ux.Anim(id + ":slide", 0, SpringSpec.Content), jump = frozen ? 1 : ux.Anim(id + ":jump", 1, SpringSpec.Content);
        float curSize = large ? 20 : 17, nextSize = large ? 15 : 13.5f;
        float curH = (large ? 25 : 21) * 2, nextH = large ? 22 : 19, step = curH * 0.5f + 8;
        var accent = m.Palette is { Length: > 0 } ? Col.Mix(Col.Legible(m.Palette[0]), Col.White, 0.35f) : Col.White;
        float x = a.X, w = a.W;
        c.FadeClip(a, 1, 1, 10);
        c.Push(null, jump * t);
        float y = a.Y + 2 + slide * step;
        // the line just sung, sliding up and away
        if (slide > 0.01f && at - 1 >= 0)
            c.Text(Shown(lyrics.Lines[at - 1].Text), new Box(x, y - step, w, nextH), nextSize, Col.White.A(0.35f * slide), FontWeight.SemiBold);
        var line = at >= 0 ? lyrics.Lines[at] : null;
        // the line has been sung and the next is a while off (an instrumental break): the breathing dots
        if (line != null && pos > line.End + 0.8 && line.End > line.Start && (at + 1 >= lyrics.Lines.Count || lyrics.Lines[at + 1].Start - pos > 2.5)) line = null;
        if (line == null || line.Text.Length == 0)
            Dots(c, new Box(x, y, w, curH * 0.5f), now, accent.A(0.8f));
        else
        {
            double chars = lyrics.HasWords ? SongLyrics.SungChars(line, pos) : line.Text.Length;
            float lit = 1 - slide * 0.5f;
            c.FillText(line.Text, new Box(x, y, w, curH), curSize, FontWeight.Bold, Col.White.A(lyrics.HasWords ? 0.32f : 0), Col.White.A(lit), chars, accent, 0.55f * lit);
        }
        // the next two, dimmer
        float ny = y + (line != null && line.Text.Length > 0 ? Math.Min(curH, c.Measure(line.Text, curSize, FontWeight.Bold, w, true).h) : curH * 0.5f) + 8;
        for (int k = 1; k <= 2 && at + k < lyrics.Lines.Count; k++)
        {
            string next = Shown(lyrics.Lines[at + k].Text);
            c.Text(next, new Box(x, ny, w, nextH), nextSize, Col.White.A((k == 1 ? 0.5f : 0.28f) * (1 - slide * 0.3f)), FontWeight.SemiBold);
            ny += nextH + 4;
        }
        c.Pop();
        c.Unfade();
    }

    static string Shown(string text) => text.Length == 0 ? "♪" : text;

    /// <summary>A pause in the singing: three dots breathing in turn, as Apple Music shows.</summary>
    static void Dots(Canvas c, Box b, double now, Color4 col)
    {
        for (int i = 0; i < 3; i++)
        {
            float k = 0.5f + 0.5f * (float)Math.Sin(now * 3.2 - i * 0.7);
            float r = 3.2f + 1.2f * k;
            c.Fill(Box.Centered(b.X + 6 + i * 16, b.CY, r * 2, r * 2), col.A(col.A * (0.35f + 0.65f * k)), r);
        }
    }
}
