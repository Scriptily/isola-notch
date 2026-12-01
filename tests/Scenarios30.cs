using Isola.App;
using Isola.Island;
using Isola.Services;

namespace Isola.Tests;

/// <summary>Calls in any app (Discord, Teams, a meeting in a browser) and the microphone's mute.</summary>
public static partial class Scenarios
{
    [Scenario("a call app on the microphone is a call once it holds a moment; a blip isn't, and a browser waits longer")]
    public static void CallAppIsACall()
    {
        var clock = new FakeClock();
        var w = new CallWatch(clock, null);
        int changes = 0; w.Changed += () => changes++;
        var discord = new List<(uint, string)> { (40, "Discord"), (12, "obs64") };
        w.Apply(discord, false);
        clock.Now += 1; w.Apply(discord, false);
        True(w.Current == null, "not yet: a second isn't a call");
        clock.Now += 1.5; w.Apply(discord, false);
        Eq("Discord", w.Current?.App, "a call in Discord");
        Eq(1, changes, "told once");
        Eq(1000.0, w.Current.Started, "its time counts from when it was first seen");

        // the microphone let go for a moment (switching headsets): the call goes on
        clock.Now += 1; w.Apply(new(), false);
        clock.Now += 2; w.Apply(discord, false);
        Eq("Discord", w.Current?.App, "a short gap doesn't end it");
        Eq(1, changes, "nor restart its timer");

        clock.Now += 1; w.Apply(new(), false);
        clock.Now += 5; w.Apply(new(), false);
        True(w.Current == null, "the microphone let go for good: the call's over");
        Eq(2, changes, "told");

        // a recorder isn't a call, and a site using the microphone briefly isn't either
        var other = new CallWatch(clock, null);
        other.Apply(new() { (12, "obs64") }, false); clock.Now += 10; other.Apply(new() { (12, "obs64") }, false);
        True(other.Current == null, "OBS recording isn't a call");
        var chrome = new List<(uint, string)> { (7, "chrome") };
        other.Apply(chrome, false); clock.Now += 3; other.Apply(chrome, false);
        True(other.Current == null, "three seconds in a browser: a voice search, maybe");
        clock.Now += 4; other.Apply(chrome, false);
        Eq("Chrome", other.Current?.App, "longer: a call on a website");
        True(other.Current.InBrowser, "in a browser");

        // a call app wins over a browser when both record
        Eq("Microsoft Teams", CallWatch.Find(new() { (7, "chrome"), (9, "ms-teams") }).App, "Teams, not the browser");
    }

    [Scenario("a call shows on the pill ahead of the timer and media, with its time and the microphone's mute, which the row's button toggles")]
    public static void CallOnThePill()
    {
        var (isl, host, clock) = NewIsland(new Config());
        bool? micMuted = false;
        isl.Svc.MuteMic = m => { micMuted = m; return true; };
        var w = new CallWatch(clock, null);
        isl.Svc.Calls = w;
        isl.Svc.Timer = new CountdownTimer(clock);
        isl.Svc.Timer.Start(300);
        Eq("timer", CompactPage.Pick(isl), "no call: the timer");
        var zoom = new List<(uint, string)> { (5, "Zoom") };
        w.Apply(zoom, false); clock.Now += 3; w.Apply(zoom, false);
        Eq("call", CompactPage.Pick(isl), "a call comes first");
        Eq("call", CompactPage.Running(isl).FirstOrDefault(), "and leads the rows under the open island");
        isl.Cfg.AppCalls = false;
        Eq("timer", CompactPage.Pick(isl), "turned off: not shown");
        isl.Cfg.AppCalls = true;

        // the row's microphone mutes every app, shown at once
        CompactPage.ToggleCallMute(isl);
        True(micMuted == true, "the microphone is muted");
        True(w.MicMuted, "and the row says so straight away");
        CompactPage.ToggleCallMute(isl);
        True(micMuted == false && !w.MicMuted, "pressed again: back on");
        isl.Svc.MuteMic = m => false;
        CompactPage.ToggleCallMute(isl);
        True(!w.MicMuted, "Windows said no: the row doesn't claim it's muted");

        // muted elsewhere (the call app's own button on Windows' mute, Sound settings): the next look shows it
        w.Apply(zoom, true);
        True(w.MicMuted, "seen");
    }
}
