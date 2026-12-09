using Isola.App;
using Isola.Island;
using Isola.Render;
using Isola.Services;
using Box = Isola.Render.Box;

namespace Isola.Tests;

/// <summary>The glow's colors: every choice reaches the island at once, and Custom takes colors picked on a wheel.</summary>
public static partial class Scenarios
{
    [Scenario("colors are read the way people write them and always written back the one way; a config's custom glow is always three colors it can read")]
    public static void GlowCustomColorsRead()
    {
        foreach (var (text, hex) in new[] { ("#8b5cf6", "#8B5CF6"), ("8B5CF6", "#8B5CF6"), (" #abc ", "#AABBCC"), ("rgb(139, 92, 246)", "#8B5CF6"), ("139 92 246", "#8B5CF6"), ("rgba(255,0,0,0.5)", "#FF0000") })
        {
            True(ColorText.TryParse(text, out var c), $"reads \"{text}\"");
            Eq(hex, ColorText.Hex(c), $"\"{text}\" written back");
        }
        foreach (var bad in new[] { "", "blue-ish", "#12345", "rgb(300, 0, 0)", "#ggg" })
            True(!ColorText.TryParse(bad, out _), $"doesn't take \"{bad}\"");
        foreach (var hex in new[] { "#FF0000", "#14D4C4", "#2F6BFF", "#8B5CF6", "#000000", "#FFFFFF", "#7F7F7F" })
        {
            ColorText.TryParse(hex, out var c);
            var (h, s, v) = ColorText.ToHsv(c);
            Eq(hex, ColorText.Hex(ColorText.FromHsv(h, s, v)), $"{hex} round the wheel and back");
        }

        var cfg = new Config { GlowCustom = new() { "ff8800", "rgb(0, 128, 255)", "not a color" } };
        cfg.Normalize();
        Eq("#FF8800|#0080FF|" + Config.DefaultGlowCustom[2], string.Join("|", cfg.GlowCustom), "written the one way; what can't be read is the default's");
        cfg = new Config { GlowCustom = new() { "#123456" } }; cfg.Normalize();
        Eq(3, cfg.GlowCustom.Count, "a short list is filled to three");
        cfg = new Config { GlowCustom = null }; cfg.Normalize();
        Eq(string.Join("|", Config.DefaultGlowCustom), string.Join("|", cfg.GlowCustom), "a missing list is the default's");
        var copy = cfg.Clone(); copy.GlowCustom[0] = "#000000";
        Eq(Config.DefaultGlowCustom[0], cfg.GlowCustom[0], "a copy's colors are its own (Settings edits a copy)");
    }

    [Scenario("the glow takes a new color choice the moment it's set (it waited for the next song or notice), and Custom's colors are the ones picked, playing or not")]
    public static void GlowChoiceAppliesAtOnce()
    {
        var (isl, _, clock) = NewIsland(new Config { GlowColors = "aurora" });
        clock.Advance(1, isl);
        Eq(Island.Island.PaletteFor("aurora")[0], isl.GlowTarget0, "aurora to start with");
        foreach (var name in new[] { "sunset", "ocean", "mono" })
        {
            isl.ApplyConfig(new Config { GlowColors = name });
            Eq(Island.Island.PaletteFor(name)[0], isl.GlowTarget0, $"{name}: at once");
        }
        var custom = new Config { GlowColors = "custom", GlowCustom = new() { "#FF0000", "#00FF00", "#0000FF" } };
        isl.ApplyConfig(custom);
        Eq("#FF0000", ColorText.Hex(isl.GlowTarget0), "custom: its first color");
        custom = custom.Clone(); custom.GlowCustom[0] = "#FFAA00";
        isl.ApplyConfig(custom);
        Eq("#FFAA00", ColorText.Hex(isl.GlowTarget0), "a color changed on the wheel shows as it's picked");

        // a song with its own colors: only Auto follows them
        var media = new FakeMedia(clock) { Current = new MediaInfo { AppName = "Spotify", SessionId = "Spotify.exe", Title = "A Song", Artist = "Someone", Playing = true, Palette = new[] { Col.Hex(0x123456), Col.Hex(0x654321) } } };
        isl.Svc.Media = media; isl.ActivityChanged(); isl.UpdateGlowColors(); clock.Advance(0.5, isl);
        Eq("#FFAA00", ColorText.Hex(isl.GlowTarget0), "custom keeps its colors while a song plays");
        isl.ApplyConfig(new Config { GlowColors = "auto" }); clock.Advance(0.5, isl);
        Eq("#123456", ColorText.Hex(isl.GlowTarget0), "auto takes the song's");
        isl.ApplyConfig(new Config { GlowColors = "ocean" }); clock.Advance(0.5, isl);
        Eq(Island.Island.PaletteFor("ocean")[0], isl.GlowTarget0, "and a set choice leaves them again at once");
    }

    [Scenario("Settings: Custom's three circles open a color wheel like the other popovers; dragging on it and its brightness changes the circle's color live, the code can be typed, and a click away closes it")]
    public static void GlowWheelInSettings()
    {
        using var rig = new SettingsRig(new Hub(), new Config { GlowColors = "aurora" });
        var ux = rig.W.UxForTest;
        rig.W.GoTo("Appearance"); rig.Frames(10);
        Box? Find(string id) => ux.Find(id)?.Box;
        for (int i = 0; i < 40 && (Find("glowsw:0") is not { } b0 || b0.Bottom > 640); i++) { rig.W.ScrollForTest(40 * (i + 1)); rig.Frames(8); }
        var sw = Find("glowsw:1");
        True(sw != null, "the circles are on the Appearance page");

        // while another choice is on, they wait, dimmed, and don't open
        ClickAt(rig, sw.Value.CX, sw.Value.CY);
        Eq(-1, rig.W.ColorOpenForTest, "no wheel while Custom isn't the choice");

        rig.W.WorkForTest.GlowColors = "custom"; rig.Frames(20);
        rig.Shot("glow-custom");
        sw = Find("glowsw:1");
        ClickAt(rig, sw.Value.CX, sw.Value.CY); rig.Frames(20);
        Eq(1, rig.W.ColorOpenForTest, "a circle opens its wheel");
        var wheel = Find("color:wheel");
        True(wheel != null && Find("color:value") != null && Find("f:glowhex") != null, "the wheel, its brightness and its code");
        rig.Shot("glow-wheel");

        // dragged to the wheel's right edge: hue zero at full saturation, red
        var w = wheel.Value;
        ux.Move(w.CX, w.CY); ux.Down(w.CX, w.CY);
        for (int k = 1; k <= 10; k++) { ux.Move(w.CX + (w.W / 2 + 30) * k / 10, w.CY); rig.Frame(); }
        Eq("#FF0000", rig.Shown.GlowCustom[1], "the island has it while dragging (off the edge, the knob stays on the rim)");
        ux.Up(w.Right + 30, w.CY); rig.Frames(3);
        Eq("#FF0000", rig.Cfg.GlowCustom[1], "and keeps it when let go");
        Eq(Config.DefaultGlowCustom[0] + "|" + Config.DefaultGlowCustom[2], rig.Cfg.GlowCustom[0] + "|" + rig.Cfg.GlowCustom[2], "the other circles are untouched");

        // brightness all the way down, then back up: the hue comes back with it
        var v = Find("color:value").Value;
        ux.Move(v.CX, v.CY); ux.Down(v.CX, v.CY); ux.Move(v.X - 40, v.CY); rig.Frame();
        Eq("#000000", rig.Shown.GlowCustom[1], "down to black");
        ux.Move(v.Right + 40, v.CY); rig.Frame(); ux.Up(v.Right + 40, v.CY); rig.Frames(3);
        Eq("#FF0000", rig.Cfg.GlowCustom[1], "and back to red, not grey: the wheel kept its hue");

        // the code typed the way people write it
        rig.W.SetFieldForTest("glowhex", "rgb(0, 128, 255)"); rig.Frames(2);
        Eq("#0080FF", rig.Cfg.GlowCustom[1], "a typed color is taken as soon as it can be read");
        rig.W.SetFieldForTest("glowhex", "0080f"); rig.Frames(2);
        Eq("#0080FF", rig.Cfg.GlowCustom[1], "half typed, the last good one stays");

        // a click away closes it
        ClickAt(rig, 300, 40); rig.Frames(30);
        Eq(-1, rig.W.ColorOpenForTest, "a click away closes it");
        True(Find("color:wheel") == null, "and it's gone");
    }

    static void ClickAt(SettingsRig rig, float x, float y)
    {
        var ux = rig.W.UxForTest;
        ux.Move(x, y); ux.Down(x, y); ux.Up(x, y); rig.Frames(2);
    }
}
