using Isola.App;
using Isola.Island;
using Isola.Services;
using Isola.Render;

namespace Isola.Tests;

/// <summary>Notices at the bottom of the open island; resumed media isn't announced; a paused hand-picked app lets go; fullscreen blips.</summary>
public static partial class Scenarios
{
    [Scenario("a notice in the open island grows it by a row at the bottom, then gives the room back")]
    public static void InlineNoticeGrowsTheIsland()
    {
        var (isl, _, clock) = NewIsland();
        isl.Expand(); clock.Advance(0.6, isl);
        double before = isl.TargetHeight;
        isl.Alert(new Alert { Key = "n1", Kind = "notification", Title = "Sam", Subtitle = "Messages", Detail = "hi", Seconds = 5 });
        clock.Advance(0.1, isl);
        Eq(Mode.Expanded, isl.Mode, "still open on its tab");
        True(Math.Abs(isl.TargetHeight - before - Island.Island.InlineH) < 0.5, $"a row added at the bottom ({before} -> {isl.TargetHeight})");
        clock.Advance(6, isl);
        True(isl.InlineAlert == null, "gone after its moment");
        True(Math.Abs(isl.TargetHeight - before) < 0.5, "and the room given back");
    }

    [Scenario("a timer's alarm in the open island rings there with its buttons; closing the island moves it to the pill, still ringing; dismissed, it stops")]
    public static void AlarmInTheOpenIsland()
    {
        var (isl, _, clock) = NewIsland();
        isl.Expand(); clock.Advance(0.6, isl);
        int shown = 0, ended = 0, suspended = 0;
        var alarm = Alerts.Timer(60, false, () => { }, () => { }, () => ended++, () => shown++);
        alarm.Suspended = () => suspended++;
        isl.Alert(alarm);
        clock.Advance(0.2, isl);
        Eq(Mode.Expanded, isl.Mode, "the island stays open (the alarm used to close it)");
        Eq("timer", isl.InlineAlert?.Key, "the alarm at its bottom");
        Eq(1, shown, "ringing");
        True(alarm.Actions.Count >= 2, "with its buttons");
        clock.Advance(10, isl);
        Eq("timer", isl.InlineAlert?.Key, "it keeps ringing (not gone after a notification's moment)");
        isl.CloseToRest("test"); clock.Advance(0.3, isl);
        Eq(Mode.Alert, isl.Mode, "the island closed: the alarm moves to the pill");
        Eq("timer", isl.CurrentAlert?.Key, "the same alarm");
        Eq(0, ended, "not ended by the move");
        isl.DismissAlert("timer"); clock.Advance(0.3, isl);
        Eq(1, ended, "dismissed: the alarm stops");
    }

    [Scenario("a song or video resumed part way through isn't announced; one starting from its beginning is")]
    public static void ResumedIsNotAnnounced()
    {
        var (isl, _, clock) = NewIsland();
        var video = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Artist = "A channel", Playing = true, Duration = 1800, Position = 787, PositionStamp = clock.Now };
        var media = new FakeMedia(clock) { Current = null };
        isl.Svc.Media = media; isl.ActivityChanged(); clock.Advance(0.5, isl);
        media.Current = video; isl.TrackChanged(null, video); isl.ActivityChanged();
        clock.Advance(Island.Island.TrackSettle + 0.3, isl);
        Eq(Mode.Rest, isl.Mode, "13 minutes in: resumed, no popup");
        clock.Advance(Island.Island.TrackGap, isl);
        var song = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Artist = "A band", Playing = true, Duration = 200, Position = 0, PositionStamp = clock.Now };
        media.Current = song; isl.TrackChanged(video, song); isl.ActivityChanged();
        clock.Advance(Island.Island.TrackSettle + 0.3, isl);
        Eq(Mode.Alert, isl.Mode, "a song starting from its beginning: the popup");
    }

    [Scenario("a hand-picked app that's paused lets go once another can be heard (Spotify turned up from 0%)")]
    public static void PausedPickLetsGoForAudible()
    {
        var chrome = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Playing = false };
        var spotify = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Playing = true };
        var (ms, clock) = EndRig(chrome);
        float spotifyLevel = 0;
        ms.AppPeak = i => i == spotify ? spotifyLevel : 0f;
        spotify.PlayingSince = clock.Now - 600;
        ms.Track(spotify);
        ms.Select("Chrome");
        ms.StartWatching();
        clock.Advance(5);
        Eq("Chrome", ms.Current?.AppName, "picked and paused, with Spotify silent: Chrome stays");
        spotifyLevel = 0.4f;
        clock.Advance(1);
        Eq("Spotify", ms.Current?.AppName, "Spotify turned up: it takes over without a pause and play");

        // a picked app that's playing keeps the island
        var c2 = new MediaInfo { AppName = "Chrome", SessionId = "Chrome", Title = "A video", Playing = true, PlayingSince = 0 };
        var s2 = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A song", Playing = true };
        var (ms2, clock2) = EndRig(c2);
        float level2 = 0;
        ms2.AppPeak = i => i == s2 ? level2 : 0.5f;
        s2.PlayingSince = clock2.Now - 600;
        ms2.Track(s2); ms2.Select("Chrome"); ms2.StartWatching();
        clock2.Advance(5); level2 = 0.4f; clock2.Advance(1);
        Eq("Chrome", ms2.Current?.AppName, "picked and playing: it stays picked");
    }

    [Scenario("a fullscreen blip (a screenshot tool's overlay) doesn't close the open island; staying fullscreen steps it aside")]
    public static void FullscreenBlip()
    {
        var (isl, _, clock) = NewIsland();
        isl.Expand(); clock.Advance(0.6, isl);
        isl.RequestFullscreen(true, "capture overlay");
        clock.Advance(0.1, isl);
        isl.RequestFullscreen(false, "gone");
        clock.Advance(1, isl);
        Eq(Mode.Expanded, isl.Mode, "a tenth of a second: the island stays open");
        isl.RequestFullscreen(true, "a video");
        clock.Advance(Island.Island.FullscreenConfirm + 0.1, isl);
        Eq(Mode.Off, isl.Mode, "it stayed: the island steps aside");
        isl.RequestFullscreen(false, "ended"); clock.Advance(0.5, isl);
        Eq(Mode.Rest, isl.Mode, "back when it ends");
    }
}
