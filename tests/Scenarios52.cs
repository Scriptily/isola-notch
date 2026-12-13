using Isola.App;
using Isola.Island;
using Isola.Render;
using System.Net;
using System.Net.Sockets;
using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    [Scenario("the wheel over the resting or hover island turns the volume 2% a notch with the volume bar, turning it up unmutes, a touchpad's small steps add up; not when it's off, not over the open island")]
    public static void ScrollVolume()
    {
        var (isl, _, clock) = NewIsland(new Config { Style = "notch" });
        var au = new AudioService(); au.SetVolume(0.40f);
        isl.Svc.Audio = au;
        using var off = new Offscreen(1000, 400);
        void Run(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        Run(1);
        Eq(Mode.Rest, isl.Mode, "resting");
        var b = isl.Shape;
        isl.Wheel(b.CX, b.CY, 120, false); Run(0.1);
        Near(0.42, au.Volume, 0.001, "a notch up: 2% louder");
        Eq(Mode.Hud, isl.Mode, "the volume bar shows it");
        Near(0.42, isl.CurrentHud.value, 0.001, "at the new level");
        isl.Wheel(b.CX, b.CY, -120, false); isl.Wheel(b.CX, b.CY, -120, false); isl.Wheel(b.CX, b.CY, -120, false); Run(0.1);
        Near(0.36, au.Volume, 0.001, "three down while the bar is up");
        for (int k = 0; k < 4; k++) isl.Wheel(b.CX, b.CY, 30, false);
        Near(0.38, au.Volume, 0.001, "four touchpad steps of a quarter notch: one notch");
        isl.Wheel(b.CX, b.CY, 90, false); isl.Wheel(b.CX, b.CY, 90, false);
        Near(0.40, au.Volume, 0.001, "a notch and a half: one notch");
        isl.Wheel(b.CX, b.CY, 60, false);
        Near(0.42, au.Volume, 0.001, "and the half left over counts toward the next");
        for (int k = 0; k < 2; k++) isl.Wheel(b.CX, b.CY, -120, false);
        au.ToggleMute();
        isl.Wheel(b.CX, b.CY, -120, false);
        True(au.Muted, "down while muted stays muted");
        isl.Wheel(b.CX, b.CY, 120, false);
        False(au.Muted, "up unmutes, like the volume keys");
        for (int k = 0; k < 60; k++) isl.Wheel(b.CX, b.CY, 120, false);
        Near(1.0, au.Volume, 0.001, "stops at 100%");
        Run(4);
        isl.Cfg.ScrollVolume = false;
        isl.Wheel(b.CX, b.CY, -120, false);
        Near(1.0, au.Volume, 0.001, "turned off: the wheel does nothing");
        isl.Cfg.ScrollVolume = true;
        isl.Expand(isl.P.Dashboard.TabIndex("home")); Run(1);
        var e = isl.Shape;
        isl.Wheel(e.CX, e.CY, -120, false);
        Near(1.0, au.Volume, 0.001, "the open island keeps the wheel for its own lists");
        Eq(true, new Config().ScrollVolume, "on by default");
    }

    [Scenario("the wheel over a volume slider moves it 2% a notch, but a scroll that started on the list keeps scrolling the list past the sliders (latched until the notches stop)")]
    public static void SliderWheelLatch()
    {
        var (isl, _, clock) = NewIsland(new Config { Style = "notch" });
        var au = new AudioService();
        for (int i = 0; i < 4; i++) au.Outputs.Add(new OutputDevice { Id = "out" + i, Name = "Speakers " + (i + 1), Default = i == 0, Volume = 0.5f });
        for (int i = 0; i < 6; i++) au.Apps.Add(new AppSession { Key = "app" + i, Name = "App " + (i + 1), Volume = 0.8f, Active = true });
        isl.Svc.Audio = au;
        using var off = new Offscreen(1000, 600);
        void Run(double s) { for (double k = 0; k < s; k += 1 / 60.0) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
        Run(1);
        isl.Expand(isl.P.Dashboard.TabIndex("sound")); Run(1.2);
        var s1 = isl.Ux.Find("outvol:out1");
        True(s1 != null, "the second speaker's slider");
        var list = isl.Ux.Find("sound:scroll").Box;
        float y0 = s1.Box.CY;
        // a scroll starts on a row's name, then the slider of the next row passes under the pointer
        isl.Wheel(list.X + 60, s1.Box.CY, -120, false); Run(0.05);
        isl.Wheel(s1.Box.CX, isl.Ux.Find("outvol:out1").Box.CY, -120, false); Run(0.3);
        Near(0.5, au.Outputs[1].Volume, 0.001, "the slider it passed didn't move");
        True(isl.Ux.Find("outvol:out1").Box.CY < y0 - 40, $"the list scrolled ({y0} -> {isl.Ux.Find("outvol:out1").Box.CY})");
        Run(0.6);
        var s = isl.Ux.Find("outvol:out1").Box;
        isl.Wheel(s.CX, s.CY, 120, false); Run(0.1);
        Near(0.52, au.Outputs[1].Volume, 0.001, "a new scroll on the slider: 2% up");
        isl.Wheel(s.CX, s.CY, -120, false); isl.Wheel(s.CX, s.CY, -120, false); Run(0.1);
        Near(0.48, au.Outputs[1].Volume, 0.001, "and it keeps the wheel while the notches come");
        Near(s.CY, isl.Ux.Find("outvol:out1").Box.CY, 0.5, "the list stayed put meanwhile");
        False(isl.Ux.WheelAt(-50, -50, 120, false, clock.Now), "nothing under the pointer: not taken");
    }

    [Scenario("the wheel over a dimmable light's tile dims it 5% a notch: the tile shows it at once, and Home Assistant gets one request once the notches stop")]
    public static void HaWheelBrightness()
    {
        var (ha, fake, clock, listener) = Ha("light.desk");
        try
        {
            fake.Entity("light.desk", "on", "Desk Lamp", "\"brightness\":128,\"supported_color_modes\":[\"brightness\"]");
            Refresh(ha, clock);
            var (isl, _, iclock) = NewIsland(new Config { HaEntities = new() { "light.desk" } });
            isl.Svc.Ha = ha;
            isl.Expand(isl.P.Dashboard.TabIndex("home"));
            using var off = new Offscreen(1000, 520);
            void Run(double s) { for (double k = 0; k < s; k += 1 / 60.0) { iclock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); } }
            Run(0.6);
            var tile = isl.Ux.Find("ha:light.desk").Box;
            double before = ha.Entities["light.desk"].Brightness;
            for (int k = 0; k < 3; k++) { isl.Wheel(tile.CX, tile.CY, 120, false); Run(0.05); }
            Near(ha.Entities["light.desk"].Brightness, before + 0.15, 0.01, "three notches up: 15% brighter on the tile at once");
            Eq(0, fake.Calls.Count, "nothing sent while the notches come");
            Run(0.6);
            for (int i = 0; i < 200 && fake.Calls.Count < 1; i++) Thread.Sleep(5);
            Eq(1, fake.Calls.Count, "one request once they stop: " + string.Join(", ", fake.Calls));
            True(fake.Calls[0].Contains("light/turn_on") && fake.Calls[0].Contains("brightness"), "setting the brightness: " + fake.Calls[0]);
        }
        finally { listener.Stop(); }
    }
}
