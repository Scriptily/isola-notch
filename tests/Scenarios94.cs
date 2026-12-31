using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    /// <summary>Windows' media session as it is inside: a change frees the info it gave out, makes the new one, and raises the event, all without a lock.</summary>
    sealed class LooseSession
    {
        public bool Changing, Playing; public double At; public int Asked, AskedMeanwhile;
        public Action Said, Moved;
        public PlaybackReport Info() { Look(); return new PlaybackReport(Playing, false, true, false, true, true, -1, false, false, 1); }
        public TimelineReport Line() { Look(); return new TimelineReport(0, 200, At, DateTimeOffset.UnixEpoch); }
        void Look() { Asked++; if (Changing) AskedMeanwhile++; }
        /// <summary>The app reported a change: whoever asks from now until the event is handed freed memory.</summary>
        public void Change(bool playing, double at, Action meanwhile = null) { Changing = true; Playing = playing; At = at; meanwhile?.Invoke(); Changing = false; Said?.Invoke(); Moved?.Invoke(); }
    }

    [Scenario("what a media session says is copied inside its own event and never asked for again: Windows frees the old info as the next change comes, and asking just then crashed Isola")]
    public static void SessionAskedInItsEvent()
    {
        var s = new LooseSession { Playing = true, At = 3 }; var r = new SessionReports();
        s.Said = () => r.PlaybackEvent(s.Info); s.Moved = () => r.TimelineEvent(s.Line);
        True(r.Playback(s.Info).Playing && r.Timeline(s.Line).Position == 3, "before its first event, Windows is asked");
        Eq(2, s.Asked, "once each"); r.Playback(s.Info); r.Timeline(s.Line); Eq(2, s.Asked, "and not again");
        // a browser's burst: the island looks at the last change as the next one is on its way
        for (int i = 0; i < 40; i++) s.Change(i % 2 == 1, i, () => { r.Playback(s.Info); r.Timeline(s.Line); });
        Eq(0, s.AskedMeanwhile, "nothing asked while Windows changes it");
        Eq(2 + 80, s.Asked, "one look inside each event");
        True(r.Playback(s.Info).Playing && r.Timeline(s.Line).Position == 39, "and the island has the last of them");
    }

    [Scenario("a media session's first answer never replaces what an event said while it was asked for, and one with nothing to say is asked again")]
    public static void FirstAnswerIsNotLast()
    {
        var s = new LooseSession { Playing = false }; var r = new SessionReports();
        var p = r.Playback(() => { var old = s.Info(); s.Playing = true; r.PlaybackEvent(s.Info); return old; });
        True(p.Playing && r.Playback(s.Info).Playing, "the event's is the newer one");
        var q = new SessionReports(); Eq(null, q.Playback(() => null), "nothing yet"); True(q.Playback(s.Info) != null, "there the next time");
        q.PlaybackEvent(() => throw new InvalidOperationException()); True(q.Playback(() => null) != null, "an event that couldn't be read leaves the last one");
    }
}
