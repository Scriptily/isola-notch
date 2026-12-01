using Isola.App;
using Isola.Services;

namespace Isola.Tests;

/// <summary>Another tab taking a browser's place doesn't inherit the closed tab's end.</summary>
public static partial class Scenarios
{
    [Scenario("a browser tab whose video ended closes, and the paused one behind it takes its place: no check, and it stays")]
    public static void TabTakingOverIsntEnded()
    {
        Ui.Reset();
        var clock = new FakeClock(); Ui.Clock = clock;
        var ms = new MediaService(clock, null);
        var chrome = new MediaInfo { SessionId = "Chrome", AppName = "Chrome", Title = "A product video", Duration = 60, Position = 59.5, PositionStamp = clock.Now, Playing = false };
        ms.PlaybackChanged(chrome, was: true, before: 59.9, stopped: false);
        True(chrome.Ended, "the private window's video played to its end");
        // its tab closes; the paused video in the other tab is Chrome's session now
        ms.TookOver(chrome);
        chrome.Title = "A long video, paused halfway"; chrome.Duration = 1200; chrome.Position = 600;
        True(!chrome.Ended, "no check: this one didn't end");
        clock.Now += 120;
        True(MediaShown.Showing(chrome, clock.Now), "and it's still there two minutes later, paused (an ended one goes after a minute)");
    }
}
