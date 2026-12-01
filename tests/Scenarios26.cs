using Isola.App;
using Isola.Native;
using Isola.Shell;

namespace Isola.Tests;

/// <summary>The computer's details describe each screen with its own scaling.</summary>
public static partial class Scenarios
{
    [Scenario("each screen in feedback's details carries its own scaling and whether it's primary, matched by its device name")]
    public static void ScreensCarryTheirScaling()
    {
        var paths = new[]
        {
            new DisplayPath(@"\\.\DISPLAY1", "Panel", "path-1", Win32.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL, 2880, 1800, 120),
            new DisplayPath(@"\\.\DISPLAY2", "Big Screen", "path-2", 5 /* HDMI */, 3840, 2160, 144),
        };
        var monitors = new[]
        {
            new Shell.Monitor(1, @"\\.\display2", new RECT(2880, 0, 6720, 2160), 192),   // Windows spells it as it likes
            new Shell.Monitor(2, @"\\.\DISPLAY1", new RECT(0, 0, 2880, 1800), 144, Primary: true),
        };
        var lines = SystemInfo.Screens(paths, monitors).ToList();
        Eq(2, lines.Count, "both screens");
        True(lines[0].StartsWith("Panel") && lines[0].Contains("scaled 150%") && lines[0].Contains("primary"), lines[0]);
        True(lines[1].StartsWith("Big Screen") && lines[1].Contains("scaled 200%") && !lines[1].Contains("primary"), lines[1]);
        True(lines.All(l => !l.Contains('…')), "no placeholder where a value goes");
    }
}

public static partial class Scenarios
{
    [Scenario("the glass title bar's buttons sit where Windows puts its own: close at the right edge, then maximize (where there is one), then minimize")]
    public static void CaptionButtonsInPlace()
    {
        const float w = 920, b = Isola.App.GlassCaption.ButtonW;
        Eq(Isola.App.GlassCaption.HTCLOSE, Isola.App.GlassCaption.ButtonAt(w - 1, w, true), "close at the edge");
        Eq(Isola.App.GlassCaption.HTMAXBUTTON, Isola.App.GlassCaption.ButtonAt(w - b - 1, w, true), "maximize next");
        Eq(Isola.App.GlassCaption.HTMINBUTTON, Isola.App.GlassCaption.ButtonAt(w - 2 * b - 1, w, true), "then minimize");
        Eq(0, Isola.App.GlassCaption.ButtonAt(w - 3 * b - 1, w, true), "the rest is the title bar (dragging)");
        Eq(Isola.App.GlassCaption.HTMINBUTTON, Isola.App.GlassCaption.ButtonAt(w - b - 1, w, false), "no maximize (the setup wizard): minimize beside close");
        Eq(0, Isola.App.GlassCaption.ButtonAt(w - 2 * b - 1, w, false), "and nothing after it");
    }
}
