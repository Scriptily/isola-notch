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

    static (MediaService ms, FakeClock clock) EndRig(MediaInfo m)
    {
        Ui.Reset();
        var clock = new FakeClock(); Ui.Clock = clock;
        var ms = new MediaService(clock, null) { AppPeak = _ => null, OutputPeak = () => 0 };
        ms.Track(m);
        return (ms, clock);
    }

    static void PauseAt(MediaService ms, MediaInfo m, double position, bool stopped = false)
    {
        m.Playing = false;
        ms.PlaybackChanged(m, true, position, stopped);
    }

    [Scenario("pause or end: paused part way it stays; at its very end (or stopped) it has ended, stays a minute, then lets go; played again, it's back")]
    public static void TellsPauseFromEnd()
    {
        var song = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Artist = "A band", Playing = true, Duration = 200 };
        var (ms, clock) = EndRig(song);
        PauseAt(ms, song, 95);
        True(!song.Ended, "paused part way: not ended");
        clock.Advance(120);
        True(MediaShown.Showing(song, clock.Now), "paused two minutes: still shown");
        song.Playing = true; ms.PlaybackChanged(song, false, 95, false);
        PauseAt(ms, song, 199.2);
        True(song.Ended, "paused at its very end: ended");
        True(MediaShown.Showing(song, clock.Now), "it stays in the pill, with its check");
        clock.Advance(MediaShown.EndedFor - 1);
        True(MediaShown.Showing(song, clock.Now), "still there just under a minute");
        clock.Advance(2);
        True(!MediaShown.Showing(song, clock.Now), "a minute on: the island lets it go");
        song.Playing = true; ms.PlaybackChanged(song, false, 0, false);
        True(!song.Ended && double.IsNaN(song.EndedAt) && MediaShown.Showing(song, clock.Now), "played again: back, no longer ended");
        PauseAt(ms, song, 40, stopped: true);
        True(song.Ended, "the app saying Stopped counts as ended");
    }

    [Scenario("the next song or YouTube's next video takes the pill from an ended one at once")]
    public static void NextUpTakesOver()
    {
        var video = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "Video one", Playing = true, Duration = 600, CanNext = true };
        var (ms, clock) = EndRig(video);
        PauseAt(ms, video, 599);
        True(video.Ended, "ended, its check showing");
        clock.Advance(5);
        video.Title = "Video two"; video.Playing = true; ms.PlaybackChanged(video, false, 0, false);
        True(!video.Ended && MediaShown.Showing(video, clock.Now), "autoplay: the next video plays in the pill");
    }

    [Scenario("the pill's signs: paused dims it with a pause sign, played again a play sign fades out, ended a check stays a minute, then the eyes")]
    public static void PlaybackSigns()
    {
        var (isl, _, clock) = NewIsland(new Config { AutoHideMinutes = 2, StayWhilePlaying = true });
        var song = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Artist = "A band", Playing = true, Duration = 200 };
        var media = new FakeMedia(clock) { Current = song };
        isl.Svc.Media = media; isl.ActivityChanged(); isl.MarkActive();
        clock.Advance(1, isl);
        (float pause, float play, float end) Now() => CompactPage.Signs(media.Current, clock.Now, isl.PlaySignAt);
        True(Now() == (0, 0, 0), "playing: no sign");
        song.Playing = false; isl.ActivityChanged(); clock.Advance(0.6, isl);
        Eq(1f, Now().pause, "paused: the pause sign");
        Eq(Mode.Rest, isl.Mode, "no popup, nothing expands");
        song.Playing = true; isl.ActivityChanged(); clock.Advance(0.2, isl);
        True(Now().play > 0.95f && Now().pause == 0, $"played again: the play sign ({Now().play:0.00})");
        clock.Advance(1.2, isl);
        Eq(0f, Now().play, "and it fades away");
        // another song taking the pill isn't "played again"
        var next = new MediaInfo { AppName = "Spotify", SessionId = "Spotify2", Title = "Next", Playing = true };
        double before = isl.PlaySignAt;
        media.Current = next; isl.ActivityChanged(); clock.Advance(0.2, isl);
        Eq(before, isl.PlaySignAt, "a new track: no play sign");
        media.Current = song; isl.ActivityChanged(); clock.Advance(0.2, isl);
        song.Playing = false; song.Ended = true; song.EndedAt = clock.Now; isl.ActivityChanged(); clock.Advance(0.6, isl);
        Eq(1f, Now().end, "ended: the check");
        Eq(0f, Now().pause, "not the pause sign");
        Eq(Mode.Rest, isl.Mode, "it stays on screen, no popup");
        True(isl.ShowsMedia(), "still the song in the pill");
        clock.Advance(50, isl);
        True(isl.ShowsMedia() && isl.Mode == Mode.Rest, "50 s on: still there");
        clock.Advance(15, isl);
        True(!isl.ShowsMedia(), "a minute on: the normal island (the eyes)");
        clock.Advance(130, isl);
        Eq(Mode.Hidden, isl.Mode, "and it tucks away after the inactivity time");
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
        var (ms, clk) = EndRig(Song("Quiet"));
        ms.AppPeak = _ => 0f;
        ms.Current.PlayingSince = clk.Now;
        True(ms.Audible(ms.Current), "just started: counted as heard until it's been listened to");
        clk.Advance(MediaService.HeardFor + 1);
        True(!ms.Audible(ms.Current), "silent for a while: not audible");
    }

    [Scenario("a video that ends and closes in the same moment (YouTube) keeps its check in the pill a minute, even with Spotify playing at 0%; music you can hear takes over")]
    public static void EndedAndClosedKeepsItsCheck()
    {
        var video = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Playing = true, Duration = 600, IsVideo = true };
        var spotify = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Playing = true, Duration = 200 };
        var (ms, clock) = EndRig(video);
        ms.AppPeak = i => i == spotify ? 0f : 0.5f;
        spotify.PlayingSince = clock.Now - 600;
        ms.Track(spotify);
        Eq("Chrome", ms.Current?.AppName, "the video on the island");
        PauseAt(ms, video, 599.5);
        ms.Close(video.SessionId);
        Eq("Chrome", ms.Current?.AppName, "it closed, but its check stays: not silent Spotify");
        True(MediaShown.Showing(ms.Current, clock.Now), "shown");
        clock.Advance(MediaShown.EndedFor + 0.2);
        Eq("Spotify", ms.Current?.AppName, "a minute on: the island moves to what's playing");

        // music you can hear starting takes over at once
        var v2 = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "Another video", Playing = true, Duration = 300 };
        var (ms2, clock2) = EndRig(v2);
        ms2.AppPeak = _ => 0.5f;
        PauseAt(ms2, v2, 299.5);
        ms2.Close(v2.SessionId);
        Eq("Chrome", ms2.Current?.AppName, "the ended video keeps the pill");
        var loud = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Playing = true, Duration = 200, PlayingSince = clock2.Now };
        ms2.Track(loud); ms2.StartWatching();
        clock2.Advance(MediaService.Settle + 0.5);
        Eq("Spotify", ms2.Current?.AppName, "music you can hear: it shows");

        // closed part way isn't ended: nothing is kept
        var v3 = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "Third", Playing = true, Duration = 300 };
        var (ms3, clock3) = EndRig(v3);
        PauseAt(ms3, v3, 120);
        ms3.Close(v3.SessionId);
        Eq(null, ms3.Current, "closed part way: gone");
    }

    [Scenario("a video that ended, its check showing, then closed (the tab, another page, the browser): it goes at once, not a minute later")]
    public static void EndedThenClosedGoesAtOnce()
    {
        var video = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Playing = true, Duration = 600, IsVideo = true };
        var (ms, clock) = EndRig(video);
        PauseAt(ms, video, 599.5);
        Eq("Chrome", ms.Current?.AppName, "ended: the check shows");
        True(video.Ended, "ended");
        clock.Advance(12);
        ms.Close(video.SessionId);
        Eq(null, ms.Current, "closed after you saw it end: gone at once");

        // closing just as it ends is the app tidying up (YouTube): the check stays its minute
        var v2 = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "Another", Playing = true, Duration = 300, IsVideo = true };
        var (ms2, clock2) = EndRig(v2);
        PauseAt(ms2, v2, 299.5);
        clock2.Advance(MediaService.ClosesWithItsEnd - 1);
        ms2.Close(v2.SessionId);
        Eq("Chrome", ms2.Current?.AppName, "closed as it ended: the check stays");
    }

    [Scenario("a finished video's check: dismissed by hand it goes at once (the pill lets it go); one played again isn't dismissed")]
    public static void EndedDismissedByHand()
    {
        var video = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Playing = true, Duration = 600, IsVideo = true };
        var (ms, clock) = EndRig(video);
        PauseAt(ms, video, 599.5);
        clock.Advance(3);
        True(MediaShown.Showing(ms.Current, clock.Now), "ended: the check shows (its minute isn't up)");
        ms.DismissEnded();
        False(MediaShown.Showing(ms.Current, clock.Now), "dismissed: the pill lets it go now");

        var v2 = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "Another", Playing = true, Duration = 300, IsVideo = true };
        var (ms2, clock2) = EndRig(v2);
        PauseAt(ms2, v2, 120);
        ms2.DismissEnded();
        True(MediaShown.Showing(ms2.Current, clock2.Now), "paused part way isn't ended: nothing to dismiss");
    }
}
