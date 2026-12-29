using Isola.App;
using Isola.Shell;

namespace Isola.Tests;

/// <summary>The keyboard goes back only once the keys that closed the island are let go; the notch is the default.</summary>
public static partial class Scenarios
{
    [Scenario("Escape closes search but the window behind gets the keyboard only once Escape is let go (YouTube left fullscreen)")]
    public static void FocusWaitsForKeysUp()
    {
        Ui.Reset();
        var clock = new FakeClock(); Ui.Clock = clock;
        bool held = true; int given = 0;
        var fr = new FocusReturn(() => held);
        fr.When(() => given++);
        for (int i = 0; i < 10; i++) { clock.Now += 0.016; Ui.RunTimers(); }
        Eq(0, given, "Escape still down: the window behind doesn't have it yet");
        held = false;
        clock.Now += 0.016; Ui.RunTimers();
        Eq(1, given, "let go: it goes back at once");

        held = true; given = 0;
        fr.When(() => given++);
        for (int i = 0; i < 80; i++) { clock.Now += 0.016; Ui.RunTimers(); }
        Eq(1, given, "a key stuck down never keeps the focus: it goes back after a second");

        held = true; given = 0;
        fr.When(() => given++);
        clock.Now += 0.05; Ui.RunTimers();
        fr.Cancel();   // search opened again meanwhile
        held = false;
        for (int i = 0; i < 10; i++) { clock.Now += 0.016; Ui.RunTimers(); }
        Eq(0, given, "taken again before the keys were up: nothing goes back");
    }

    [Scenario("a new install's strip goes to the game's screen; settings saved with that off keep it off")]
    public static void StripFollowsByDefault()
    {
        True(new Config().StripFollowsGame, "the default");
        var dir = Path.Combine(Path.GetTempPath(), "isola-follow-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var f = Path.Combine(dir, "isola.config.json");
            True(Config.Load(f).StripFollowsGame, "the first start");
            new Config { StripFollowsGame = false }.Save(f);
            False(Config.Load(f).StripFollowsGame, "saved off: kept");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Scenario("a new install starts as the notch; a config that chose the pill keeps it")]
    public static void NotchIsTheDefault()
    {
        Eq("notch", new Config().Style, "the default");
        var dir = Path.Combine(Path.GetTempPath(), "isola-style-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var f = Path.Combine(dir, "isola.config.json");
            File.WriteAllText(f, "{ \"Style\": \"pill\" }");
            Eq("pill", Config.Load(f).Style, "kept");
            File.WriteAllText(f, "{ \"Style\": \"something\" }");
            Eq("notch", Config.Load(f).Style, "anything unknown: the default");
        }
        finally { Directory.Delete(dir, true); }
    }
}
