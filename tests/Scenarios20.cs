using Isola.App;
using Isola.Island;
using Isola.Services;
using Isola.Render;

namespace Isola.Tests;

/// <summary>Paused media stays, ended media goes with a notice, and media starting under a notice keeps the island out.</summary>
public static partial class Scenarios
{
    [Scenario("pausing after a long stretch of playing keeps the media in the pill (it went to the eyes at once) for as long as it's open, and keeps the island out for up to 30 minutes")]
    public static void PauseKeepsThePill()
    {
        var (isl, _, clock) = NewIsland(new Config { AutoHideMinutes = 2, StayWhilePlaying = true });
        var video = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Playing = true, Duration = 1200 };
        var media = new FakeMedia(clock) { Current = video, LastPlayingAt = clock.Now };
        isl.Svc.Media = media; isl.ActivityChanged(); isl.MarkActive();
        clock.Advance(600, isl);   // ten minutes of the video, with no report from Chrome in between
        True(isl.ShowsMedia(), "playing: the video in the pill");
        video.Playing = false; isl.ActivityChanged(); clock.Advance(0.5, isl);
        True(isl.ShowsMedia(), "paused: still the video, not the sleeping eyes");
        clock.Advance(29 * 60, isl);
        True(isl.ShowsMedia(), "paused 29 minutes: still there");
        Eq(Mode.Rest, isl.Mode, "and the island stays out (Stay while media plays)");
        clock.Advance(70, isl);
        Eq(Mode.Hidden, isl.Mode, "paused half an hour: a long pause, it tucks away");
        isl.Reveal("test"); clock.Advance(0.5, isl);
        True(isl.ShowsMedia(), "brought back, the paused video is still in the pill");
        video.Playing = true; isl.ActivityChanged(); clock.Advance(0.5, isl);
        True(isl.ShowsMedia(), "resumed: the same pill, no jump");
        media.Current = null; isl.ActivityChanged(); clock.Advance(0.5, isl);
        True(!isl.ShowsMedia(), "the tab closed: the eyes");
        clock.Advance(130, isl);
        Eq(Mode.Hidden, isl.Mode, "and after the inactivity time it tucks away");
    }

    [Scenario("a video that starts while a notice is over the tucked-away island keeps it out when the notice goes (it went back to hidden for the whole video)")]
    public static void MediaUnderANoticeKeepsTheIslandOut()
    {
        var (isl, _, clock) = NewIsland(new Config { AutoHideMinutes = 2, StayWhilePlaying = true });
        var video = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Playing = false, Ended = true };
        var media = new FakeMedia(clock) { Current = video };
        isl.Svc.Media = media; isl.ActivityChanged();
        clock.Advance(130, isl);
        Eq(Mode.Hidden, isl.Mode, "tucked itself away");
        isl.Alert(new Alert { Key = "n1", Kind = "notification", Title = "Sam", Subtitle = "Messages", Detail = "hi", Seconds = 5 });
        clock.Advance(1, isl);
        Eq(Mode.Alert, isl.Mode, "a notification over it");
        video.Playing = true; video.Ended = false; isl.ActivityChanged();
        clock.Advance(6, isl);
        Eq(Mode.Rest, isl.Mode, "the notice went: the island stays out for the video");
        True(isl.ShowsMedia(), "showing the video");
        clock.Advance(600, isl);
        Eq(Mode.Rest, isl.Mode, "and stays while it plays");

        // hidden by hand: a notice and a video starting don't bring it back
        isl.RightClick(450, 20); clock.Advance(0.5, isl);
        video.Playing = false; isl.ActivityChanged();
        isl.Alert(new Alert { Key = "n2", Kind = "notification", Title = "Sam", Subtitle = "Messages", Detail = "hi", Seconds = 5 });
        clock.Advance(1, isl);
        video.Playing = true; isl.ActivityChanged();
        clock.Advance(6, isl);
        Eq(Mode.Hidden, isl.Mode, "hidden by hand stays hidden");
    }

    static (MediaService ms, FakeClock clock, List<MediaInfo> finished) EndRig(MediaInfo m)
    {
        Ui.Reset();
        var clock = new FakeClock(); Ui.Clock = clock;
        var ms = new MediaService(clock, null) { AppPeak = _ => null, OutputPeak = () => 0 };
        var finished = new List<MediaInfo>();
        ms.Finished += finished.Add;
        ms.Track(m);
        return (ms, clock, finished);
    }

    static void PauseAt(MediaService ms, MediaInfo m, double position, bool stopped = false)
    {
        m.Playing = false;
        ms.PlaybackChanged(m, true, position, stopped);
    }

    [Scenario("pause or end: paused part way it stays; at its very end (or stopped) it has ended, and with nothing after it a notice says it finished")]
    public static void TellsPauseFromEnd()
    {
        var song = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Artist = "A band", Playing = true, Duration = 200 };
        var (ms, clock, finished) = EndRig(song);
        PauseAt(ms, song, 95);
        True(!song.Ended, "paused part way: not ended");
        True(MediaShown.Showing(song), "still shown");
        clock.Advance(30);
        Eq(0, finished.Count, "no notice for a pause");
        song.Playing = true; ms.PlaybackChanged(song, false, 95, false);
        PauseAt(ms, song, 199.2);
        True(song.Ended, "paused at its very end: ended");
        True(!MediaShown.Showing(song), "the pill lets it go");
        clock.Advance(MediaService.FinishGrace + 0.1);
        Eq(1, finished.Count, "nothing came after it: it finished");
        Eq("A song", finished[0].Title, "this one");
        song.Playing = true; ms.PlaybackChanged(song, false, 0, false);
        True(!song.Ended && MediaShown.Showing(song), "played again: back in the pill");

        // the app says Stopped
        PauseAt(ms, song, 40, stopped: true);
        True(song.Ended, "stopped counts as ended");
    }

    [Scenario("the end of something with more after it (the next song, YouTube's autoplay) isn't called finished")]
    public static void NextUpIsNotFinished()
    {
        var video = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "Video one", Playing = true, Duration = 600, CanNext = true };
        var (ms, clock, finished) = EndRig(video);
        PauseAt(ms, video, 599);
        clock.Advance(MediaService.FinishGrace + 0.5);
        Eq(0, finished.Count, "with a next one lined up it waits longer (autoplay counts down first)");
        video.Title = "Video two"; video.Playing = true; ms.PlaybackChanged(video, false, 0, false);
        clock.Advance(MediaService.FinishGraceWithNext);
        Eq(0, finished.Count, "the next video started: no notice");

        // an album: the next song comes right after the last moment
        var song = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "Track 1", Playing = true, Duration = 180 };
        var (ms2, clock2, finished2) = EndRig(song);
        PauseAt(ms2, song, 179.5);
        clock2.Advance(0.4);
        song.Title = "Track 2"; song.Playing = true; ms2.PlaybackChanged(song, false, 0, false);
        clock2.Advance(MediaService.FinishGrace + 1);
        Eq(0, finished2.Count, "the next song played: no notice");

        // a next item loaded but not started: it still counts as something coming, so no notice
        var clip = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "Clip", Playing = true, Duration = 60, CanNext = true };
        var (ms3, clock3, finished3) = EndRig(clip);
        PauseAt(ms3, clip, 59.5);
        clock3.Advance(1); clip.Title = "Next clip";
        clock3.Advance(MediaService.FinishGraceWithNext);
        Eq(0, finished3.Count, "a next one is waiting: no notice");

        // and with nothing after it, even an app with Next enabled says finished, after the longer wait
        var last = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "Last video", Playing = true, Duration = 300, CanNext = true };
        var (ms4, clock4, finished4) = EndRig(last);
        PauseAt(ms4, last, 299.5);
        clock4.Advance(MediaService.FinishGraceWithNext + 0.1);
        Eq(1, finished4.Count, "nothing came: finished");
    }

    [Scenario("when media finishes the island shows its cover with a check, then rests on the eyes and can tuck away")]
    public static void FinishedNotice()
    {
        var (isl, _, clock) = NewIsland(new Config { AutoHideMinutes = 2, StayWhilePlaying = true });
        var song = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Artist = "A band", Playing = true, Duration = 200 };
        var media = new FakeMedia(clock) { Current = song };
        isl.Svc.Media = media; isl.ActivityChanged(); isl.MarkActive();
        clock.Advance(5, isl);
        song.Playing = false; song.Ended = true; isl.ActivityChanged();
        isl.Alert(Alerts.Finished(song));
        clock.Advance(0.5, isl);
        Eq("finished", isl.CurrentAlert?.Kind, "the notice");
        Eq("Finished playing", isl.CurrentAlert.Title, "says it finished");
        Eq("A song - A band", isl.CurrentAlert.Subtitle, "what finished");
        Eq("Video finished", Alerts.Finished(new MediaInfo { Title = "Clip", AppName = "Chrome", IsVideo = true }).Title, "a video says so");
        Eq("Clip", Alerts.Finished(new MediaInfo { Title = "Clip", AppName = "Chrome", Artist = "Chrome" }).Subtitle, "an artist that's only the app's name is left out");
        clock.Advance(5, isl);
        Eq(Mode.Rest, isl.Mode, "gone after its time");
        True(!isl.ShowsMedia(), "the pill rests on the eyes");
        clock.Advance(130, isl);
        Eq(Mode.Hidden, isl.Mode, "and the island tucks away after the inactivity time");
    }

    [Scenario("the next song or a skip, with the pill already on that app's music, changes the title in the pill; the popup is for music starting or a tucked-away island")]
    public static void SkipsChangeThePill()
    {
        var (isl, _, clock) = NewIsland();
        MediaInfo Song(string t) => new() { AppName = "Spotify", SessionId = "Spotify.exe", Title = t, Artist = "A band", Playing = true };
        var media = new FakeMedia(clock) { Current = Song("One") };
        isl.Svc.Media = media; isl.ActivityChanged(); clock.Advance(0.5, isl);
        True(isl.ShowsMedia(), "the pill shows the music");
        foreach (var t in new[] { "Two", "Three", "Four" })
        {
            var old = media.Current; media.Current = Song(t);
            isl.TrackChanged(old, media.Current); isl.ActivityChanged();
            clock.Advance(Island.Island.TrackSettle + 0.3, isl);
            Eq(Mode.Rest, isl.Mode, $"skipped to {t}: no popup, it changes in the pill");
            clock.Advance(Island.Island.TrackGap, isl);
        }
        // tucked away, the new song still peeks out
        isl.RightClick(450, 20); clock.Advance(0.5, isl);
        var prev = media.Current; media.Current = Song("Five");
        isl.TrackChanged(prev, media.Current);
        clock.Advance(Island.Island.TrackSettle + 0.3, isl);
        Eq(Mode.Alert, isl.Mode, "hidden: the new song peeks out");
        clock.Advance(5, isl);
        // music starting while the pill rests on the eyes: the popup
        var (isl2, _, clock2) = NewIsland();
        var m2 = new FakeMedia(clock2) { Current = null };
        isl2.Svc.Media = m2; isl2.ActivityChanged(); clock2.Advance(0.5, isl2);
        True(!isl2.ShowsMedia(), "the eyes");
        m2.Current = Song("Opening song");
        isl2.TrackChanged(null, m2.Current); isl2.ActivityChanged();
        clock2.Advance(Island.Island.TrackSettle + 0.2, isl2);
        Eq(Mode.Alert, isl2.Mode, "music starting: it pops out");
        // another app taking over the pill is a new session too
        clock2.Advance(Island.Island.TrackGap + 5, isl2);
        var video = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Artist = "A channel", Playing = true };
        var was = m2.Current; m2.Current = video;
        isl2.TrackChanged(was, video); isl2.ActivityChanged();
        clock2.Advance(Island.Island.TrackSettle + 0.2, isl2);
        Eq(Mode.Alert, isl2.Mode, "another app takes over: it pops out");
    }

    [Scenario("music you can't hear (Spotify at 0%) never pops out, even with the island tucked away")]
    public static void SilentMusicIsNotAnnounced()
    {
        var (isl, _, clock) = NewIsland();
        MediaInfo Song(string t) => new() { AppName = "Spotify", SessionId = "Spotify.exe", Title = t, Artist = "A band", Playing = true };
        var media = new FakeMedia(clock) { Current = Song("One"), Hear = _ => false };
        isl.Svc.Media = media; isl.ActivityChanged(); clock.Advance(0.5, isl);
        isl.RightClick(450, 20); clock.Advance(0.5, isl);
        for (int k = 0; k < 3; k++)
        {
            var old = media.Current; media.Current = Song("Song " + k);
            isl.TrackChanged(old, media.Current);
            clock.Advance(Island.Island.TrackSettle + 0.3, isl);
            Eq(Mode.Hidden, isl.Mode, $"silent song {k}: no popup");
            clock.Advance(Island.Island.TrackGap, isl);
        }
        // and the island's view of it: one measured silent isn't audible, one just started is
        var (ms, clk, _) = EndRig(Song("Quiet"));
        ms.AppPeak = _ => 0f;
        ms.Current.PlayingSince = clk.Now;
        True(ms.Audible(ms.Current), "just started: counted as heard until it's been listened to");
        clk.Advance(MediaService.HeardFor + 1);
        True(!ms.Audible(ms.Current), "silent for a while: not audible");
    }

    [Scenario("a video that ends and closes in the same moment (YouTube) still says it finished, even with Spotify playing at 0% taking the island")]
    public static void EndedAndClosedStillFinishes()
    {
        var video = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Playing = true, Duration = 600, IsVideo = true };
        var spotify = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Playing = true, Duration = 200 };
        var (ms, clock, finished) = EndRig(video);
        bool spotifyHeard = false;
        ms.AppPeak = i => i == spotify ? (spotifyHeard ? 0.5f : 0f) : 0.5f;
        spotify.PlayingSince = clock.Now - 600;
        ms.Track(spotify);
        PauseAt(ms, video, 599.5);
        ms.Close(video.SessionId);
        Eq("Spotify", ms.Current?.AppName, "the island moves to Spotify, playing silently");
        clock.Advance(MediaService.FinishGrace + 0.1);
        Eq(1, finished.Count, "the video still finished");
        True(finished[0].IsVideo, "a video");

        // a song you can hear playing elsewhere: the end isn't the end of listening, no notice
        var v2 = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "Another video", Playing = true, Duration = 300 };
        var (ms2, clock2, finished2) = EndRig(v2);
        var loud = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Playing = true, Duration = 200, PlayingSince = clock2.Now };
        ms2.AppPeak = _ => 0.5f;
        ms2.Track(loud); ms2.StartWatching();
        PauseAt(ms2, v2, 299.5);
        ms2.Close(v2.SessionId);
        clock2.Advance(MediaService.FinishGrace + 0.1);
        Eq(0, finished2.Count, "music you can hear is playing: no notice");

        // closed part way isn't finished
        var v3 = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "Third", Playing = true, Duration = 300 };
        var (ms3, clock3, finished3) = EndRig(v3);
        PauseAt(ms3, v3, 120);
        ms3.Close(v3.SessionId);
        clock3.Advance(MediaService.FinishGraceWithNext + 1);
        Eq(0, finished3.Count, "closed part way: no notice");
    }
}
