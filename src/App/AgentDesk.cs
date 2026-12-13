using Isola.Island;
using Isola.Services;

namespace Isola.App;

/// <summary>
/// What the island does with the agents' events: the working pill, a notice when one finishes or needs you, and a
/// permission request as a notice with Allow and Deny. Its answer goes back once; closed without one, the agent asks
/// in its own window as it would without Isola.
/// </summary>
public sealed class AgentDesk
{
    readonly Island.Island island;
    readonly AgentSessions sessions;
    readonly Func<double> now;
    readonly Dictionary<AgentEvent, string> asks = new(ReferenceEqualityComparer.Instance);
    int count;

    public AgentDesk(Island.Island island, AgentSessions sessions, Func<double> now) { this.island = island; this.sessions = sessions; this.now = now; }

    /// <summary>Questions on the island waiting for an answer.</summary>
    public int Waiting => asks.Count;

    public void On(AgentEvent e, Action<string> answer)
    {
        if (sessions.Feed(e, now())) island.ActivityChanged();
        switch (e.Kind)
        {
            case "permission":
            {
                string key = "agent-ask:" + ++count;
                asks[e] = key;
                bool said = false;
                void Say(string a) { if (said) return; said = true; asks.Remove(e); answer(a); }
                var al = Alerts.AgentAsks(e, key,
                    allow: () => { Say("allow"); island.DismissAlert(key); },
                    deny: () => { Say("deny"); island.DismissAlert(key); });
                al.Ended = () => Say(null);
                island.Alert(al);
                break;
            }
            case "done": island.Alert(Alerts.AgentDone(e)); break;
            case "input": island.Alert(Alerts.AgentInput(e)); break;
        }
    }

    /// <summary>Answered in the agent itself, or it gave up waiting: the question leaves the island.</summary>
    public void Withdraw(AgentEvent e)
    {
        if (asks.Remove(e, out var key)) island.DismissAlert(key);
    }
}
