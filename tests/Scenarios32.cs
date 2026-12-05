using Isola.App;
using Isola.Island;
using Isola.Services;

namespace Isola.Tests;

/// <summary>Recent keeps a notification's buttons; the Store version's first start; the strip's chosen items.</summary>
public static partial class Scenarios
{
    [Scenario("Recent keeps a notification's reply box and buttons, with room for them, so they still work after the notice went")]
    public static void RecentKeepsButtons()
    {
        var plain = Alerts.Notification("r1", "Example Chat", "Sam", "Hi", null, 4);
        Eq(0f, DashboardPage.RecentUnder(plain, 300), "a plain one: nothing under it");
        var reply = Alerts.WithButtons(Alerts.Notification("r2", "Example Chat", "Sam", "Hi", null, 4), "Mark as read");
        reply.Reply = new ReplySpec { Send = _ => { } };
        float under = DashboardPage.RecentUnder(reply, 300);
        True(under >= 38 + 32, $"a reply box and a row of buttons get their room ({under:0})");
        var many = Alerts.WithButtons(Alerts.Notification("r3", "Git", "Update", "Install?", null, 4), "Yes", "No", "Remind me later", "Skip this version", "Never ask again");
        True(DashboardPage.RecentUnder(many, 200) > DashboardPage.RecentUnder(Alerts.WithButtons(Alerts.Notification("r4", "Git", "Update", "Install?", null, 4), "Yes"), 200),
            "five buttons in a narrow row wrap to more rows, and the row grows");
    }

    [Scenario("the Store version next to a GitHub install offers to bring its settings over, without a setup wizard first")]
    public static void StoreOffersBringOver()
    {
        bool brought = false;
        var a = Alerts.GitHubCopy(() => brought = true);
        Eq("Bring over", a.Actions[0].Label, "the offer");
        a.Actions[0].Run();
        True(brought, "it starts bringing the settings over");
        True(a.ButtonRow && a.Actions.Count == 2, "and Not now");
    }

    [Scenario("the strip shows only what's chosen, in its own order; nothing chosen still shows the time")]
    public static void StripItemsChosen()
    {
        var (isl, host, clock) = NewIsland(new Config());
        var src = new FakePerf { Next = new PerfSample { Cpu = 0.3, Gpu = 0.4, Ram = 0.5, CpuTemp = 60, GpuTemp = 55, Down = 1000, Up = 500 } };
        isl.Svc.Perf = new PerfService(src); isl.Svc.Perf.Apply(src.Read());
        float all = PerfStrip.Width(isl);
        isl.Cfg.StripItems = new() { "cpu", "time" };
        float two = PerfStrip.Width(isl);
        True(two < all - 200, $"fewer items, a shorter strip ({all:0} -> {two:0})");
        isl.Cfg.StripItems = new() { "cpu" };
        float cpu = PerfStrip.Width(isl);
        isl.Cfg.StripItems = new() { "cpu", "cputemp" };
        True(PerfStrip.Width(isl) > cpu + 30, "CPU with its temperature: its column grows to fit both");
        isl.Cfg.StripItems = new();
        True(PerfStrip.Width(isl) > 0, "nothing chosen: the time, not an empty strip");
    }
}
