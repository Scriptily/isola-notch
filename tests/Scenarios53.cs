using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using Isola.App;
using Isola.Island;
using Isola.Services;

namespace Isola.Tests;

public static partial class Scenarios
{
    static string ClaudeAsk(string command, string cwd = @"C:\work\demo-app") =>
        new JsonObject
        {
            ["session_id"] = "s-1", ["cwd"] = cwd, ["hook_event_name"] = "PermissionRequest",
            ["tool_name"] = "Bash", ["tool_input"] = new JsonObject { ["command"] = command, ["description"] = "Run the tests" },
        }.ToJsonString();

    [Scenario("AI agents' hooks: a permission request waits for the island and goes back as Allow or Deny; no answer, a closed notice or no island leaves it to the agent; other events go through at once; agent-event works for any agent; junk is skipped")]
    public static void AgentHooksReachTheIsland()
    {
        AgentChannel.NameForTests = "Isola-agents-test-" + Environment.ProcessId;
        try
        {
            // nobody listening: the hook says nothing, quickly, and the agent goes on as usual
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var o = new StringWriter();
            Eq(0, AgentChannel.Hook(new[] { "agent", "claude" }, new StringReader(ClaudeAsk("npm test")), o), "exits 0");
            Eq("", o.ToString(), "and answers nothing: the agent asks itself");
            True(sw.ElapsedMilliseconds < 2000, $"without holding the agent up ({sw.ElapsedMilliseconds} ms)");
            o = new StringWriter();
            AgentChannel.Hook(new[] { "agent", "cursor" }, new StringReader("{\"hook_event_name\":\"beforeSubmitPrompt\",\"conversation_id\":\"c\"}"), o);
            Eq("{\"continue\":true}", o.ToString(), "Cursor always gets its go-ahead (an empty answer would block its prompt)");
            Eq(2, AgentChannel.Event(new[] { "agent-event", "--agent", "Hermes", "--event", "permission" }, new StringWriter()), "agent-event with no island: 2, no answer");

            Ui.Reset();
            var got = new List<AgentEvent>();
            string reply = "allow";
            using var ch = new AgentChannel((e, answer) => { lock (got) got.Add(e); if (e.Kind == "permission" && reply != "wait") answer(reply == "none" ? null : reply); });
            var withdrawn = new List<AgentEvent>();
            ch.Withdrawn += withdrawn.Add;
            ch.Start();
            Thread.Sleep(200);

            string Ask(string agent, string json)
            {
                var w = new StringWriter();
                var t = Task.Run(() => AgentChannel.Hook(new[] { "agent", agent }, new StringReader(json), w));
                for (int i = 0; i < 300 && !t.IsCompleted; i++) { Ui.Drain(); Thread.Sleep(10); }
                True(t.IsCompleted, "the hook finished");
                return w.ToString();
            }
            Eq(AgentChannel.Decision("allow"), Ask("claude", ClaudeAsk("npm test")), "allowed on the island: the hook allows it");
            var ask = got.Last();
            Eq(("Claude Code", "permission", "Bash", "npm test", "demo-app"), (ask.Agent, ask.Kind, ask.Tool, ask.Detail, ask.Project), "the island saw what it wants to run, and where");
            True(AgentChannel.Decision("allow").Contains("\"behavior\":\"allow\"") && AgentChannel.Decision("allow").Contains("\"hookEventName\":\"PermissionRequest\""), "in the shape Claude Code reads");
            reply = "deny";
            string denied = Ask("codex", ClaudeAsk("rm -rf build"));
            True(denied.Contains("\"behavior\":\"deny\"") && denied.Contains("Denied from Isola"), "Codex takes the same answer, here a deny with a reason");
            Eq("Codex", got.Last().Agent, "and it's Codex's");
            reply = "none";
            Eq("", Ask("claude", ClaudeAsk("git push")), "closed without an answer: nothing, so the agent asks itself");

            // the hook going away (answered in the agent, or it gave up) takes the question off the island
            reply = "wait";
            using (var pipe = new NamedPipeClientStream(".", AgentChannel.PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly))
            {
                pipe.Connect(1000);
                pipe.Write(Encoding.UTF8.GetBytes(new JsonObject { ["agent"] = "claude", ["hook"] = JsonNode.Parse(ClaudeAsk("make")) }.ToJsonString() + "\n"));
                pipe.Flush();
                for (int i = 0; i < 100 && got.Last().Detail != "make"; i++) { Ui.Drain(); Thread.Sleep(10); }
                Eq("make", got.Last().Detail, "asked");
                Eq(0, withdrawn.Count, "and waiting");
            }
            for (int i = 0; i < 100 && withdrawn.Count == 0; i++) { Ui.Drain(); Thread.Sleep(10); }
            Eq(1, withdrawn.Count, "the hook went away: withdrawn");

            // the rest goes straight through, without waiting for anything
            int before = got.Count;
            sw.Restart();
            Eq("", Ask("claude", "{\"hook_event_name\":\"Stop\",\"session_id\":\"s-1\",\"cwd\":\"C:\\\\work\\\\demo-app\",\"last_assistant_message\":\"All 12 tests pass.\"}"), "a finished turn answers nothing");
            for (int i = 0; i < 100 && got.Count == before; i++) { Ui.Drain(); Thread.Sleep(10); }
            Eq(("done", "All 12 tests pass."), (got.Last().Kind, got.Last().Message), "the island heard it finished, and what it said");
            Eq("{}", Ask("cursor", "{\"hook_event_name\":\"stop\",\"conversation_id\":\"c-9\",\"status\":\"completed\",\"workspace_roots\":[\"C:/work/site\"]}"), "Cursor's stop gets its empty answer");
            for (int i = 0; i < 100 && got.Last().Agent != "Cursor"; i++) { Ui.Drain(); Thread.Sleep(10); }
            Eq(("Cursor", "done", "site"), (got.Last().Agent, got.Last().Kind, got.Last().Project), "Cursor finished, in its workspace");

            // any other agent or harness
            reply = "allow";
            var eo = new StringWriter();
            int code = -1;
            var et = Task.Run(() => code = AgentChannel.Event(new[] { "agent-event", "--agent", "Hermes", "--event", "permission", "--detail", "deploy to staging", "--project", "site" }, eo));
            for (int i = 0; i < 300 && !et.IsCompleted; i++) { Ui.Drain(); Thread.Sleep(10); }
            Eq((0, "allow"), (code, eo.ToString().Trim()), "agent-event waits too: allow is 0 and says so");
            Eq(("Hermes", "deploy to staging"), (got.Last().Agent, got.Last().Detail), "named as it said");
            reply = "deny";
            et = Task.Run(() => code = AgentChannel.Event(new[] { "agent-event", "--agent", "Hermes", "--event", "permission" }, new StringWriter()));
            for (int i = 0; i < 300 && !et.IsCompleted; i++) { Ui.Drain(); Thread.Sleep(10); }
            Eq(1, code, "deny is 1");
            Eq(0, AgentChannel.Event(new[] { "agent-event", "--agent", "OpenClaw", "--event", "done", "--message", "Report sent" }, new StringWriter()), "a plain event: 0 once it's in");
            Eq(2, AgentChannel.Event(new[] { "agent-event", "--agent", "OpenClaw", "--event", "exploded" }, new StringWriter()), "an event it doesn't know: 2, nothing shown");
            Eq(0, AgentChannel.Hook(new[] { "agent", "claude" }, new StringReader("not json"), new StringWriter()), "junk from a hook: still 0");
        }
        finally { AgentChannel.NameForTests = null; }
    }

    [Scenario("AI agents' events read right: Claude Code's notifications that need you (not its permission prompt), Codex's turn ends, Cursor's stop states; what a tool would do in a line; long text cut")]
    public static void AgentEventParsing()
    {
        AgentEvent P(string agent, string hook) => AgentChannel.Parse(new JsonObject { ["agent"] = agent, ["hook"] = JsonNode.Parse(hook) }.ToJsonString());
        Eq("input", P("claude", "{\"hook_event_name\":\"Notification\",\"notification_type\":\"idle_prompt\",\"message\":\"Claude is waiting for your input\"}")?.Kind, "idle at the prompt: it needs you");
        Eq(null, P("claude", "{\"hook_event_name\":\"Notification\",\"notification_type\":\"permission_prompt\",\"message\":\"Claude needs your permission\"}"), "its permission prompt comes through PermissionRequest, not twice");
        Eq("working", P("claude", "{\"hook_event_name\":\"UserPromptSubmit\",\"prompt\":\"fix it\"}")?.Kind, "a prompt: working");
        Eq(null, P("claude", "{\"hook_event_name\":\"PreToolUse\"}"), "events it doesn't show are skipped");
        var w = P("claude", "{\"hook_event_name\":\"PermissionRequest\",\"tool_name\":\"Write\",\"tool_input\":{\"file_path\":\"C:\\\\work\\\\demo-app\\\\src\\\\main.ts\"}}");
        Eq(("Write", "main.ts"), (w.Tool, w.Detail), "a file: its name");
        var mcp = P("claude", "{\"hook_event_name\":\"PermissionRequest\",\"tool_name\":\"mcp__tracker__create\",\"tool_input\":{\"title\":\"x\"}}");
        Eq(("mcp__tracker__create", "mcp__tracker__create"), (mcp.Tool, mcp.Detail), "a tool it can't describe: its name");
        Eq("wants to use mcp__tracker__create", Alerts.AgentAsks(mcp, "k", null, null).Title[(mcp.Agent.Length + 1)..], "and the notice says so");
        Eq("Claude Code wants to run a command", Alerts.AgentAsks(P("claude", ClaudeAsk("ls")), "k", null, null).Title, "a command, in words");
        Eq("Claude Code wants to edit a file", Alerts.AgentAsks(w, "k", null, null).Title, "a file, in words");
        Eq("end", P("cursor", "{\"hook_event_name\":\"stop\",\"status\":\"aborted\"}")?.Kind, "Cursor stopped by you: no notice, the session's over");
        Eq("Stopped with an error", P("cursor", "{\"hook_event_name\":\"stop\",\"status\":\"error\"}")?.Message, "an error says so");
        var big = P("claude", "{\"hook_event_name\":\"Stop\",\"last_assistant_message\":\"" + string.Concat(Enumerable.Repeat("word\\n\\n", 300)) + "\"}");
        True(big.Message.Length <= AgentChannel.MaxMessage + 1 && big.Message.EndsWith('\u2026'), "long text is cut, with an ellipsis");
        False(big.Message.Contains("  "), "line breaks fold into single spaces");
        Eq(null, AgentChannel.Parse("{\"agent\":\"mystery\",\"hook\":{}}"), "an agent it doesn't know");
        Eq(null, AgentChannel.Parse("{\"agent\":\"claude\"}"), "no hook");
        Eq(false, new Config().AgentNotices, "off by default");
    }

    [Scenario("AI agents on the island: a working pill with the agent and project; a question as a notice with Allow and Deny whose answer goes back once; closed, the agent asks itself; withdrawn, it leaves; finished and needs-you notices; quiet sessions are forgotten")]
    public static void AgentsOnTheIsland()
    {
        var (isl, _, clock) = NewIsland();
        isl.Cfg.AgentNotices = true;
        var desk = new AgentDesk(isl, isl.Svc.Agents, () => clock.Now);
        using var off = new Offscreen(1000, 520);
        string shots = Environment.GetEnvironmentVariable("ISOLA_SHOTS");
        void Step(double s) { for (double k = 0; k < s; k += 1 / 30.0) { clock.Advance(1 / 30.0, isl); off.Draw(c => isl.Render(c)); } }
        AgentEvent E(string kind, string detail = null, string session = "s-1") => new("Claude Code", kind, session, "demo-app", kind == "permission" ? "Bash" : null, detail, kind == "done" ? "All 12 tests pass." : null);
        void Nothing(string _) { }

        False(CompactPage.Running(isl).Contains("agent"), "nothing working");
        desk.On(E("working"), Nothing);
        True(CompactPage.Running(isl).Contains("agent"), "working: the pill");
        Step(65);
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "agent-pill.png"));

        var answers = new List<string>();
        var ask = E("permission", "npm test");
        desk.On(ask, answers.Add);
        Step(0.8);
        var al = isl.CurrentAlert;
        Eq("Claude Code wants to run a command", al?.Title, "the question is on screen");
        Eq(("npm test", "In demo-app"), (al.Subtitle, al.Detail), "with the command, and where");
        True(al.Sticky && al.Actions.Select(a => a.Label).SequenceEqual(new[] { "Deny", "Allow" }), "it stays, with Deny and Allow");
        if (shots is { Length: > 0 }) off.SavePng(Path.Combine(shots, "agent-ask.png"));
        True(isl.Shape.W >= 300, $"wide enough for the command and two buttons ({isl.Shape.W:0})");
        al.Actions.First(a => a.Label == "Allow").Run();
        Step(0.5);
        Eq("allow", string.Join(",", answers), "Allow goes back");
        True(isl.CurrentAlert?.Key != al.Key, "and the notice goes");
        Eq(0, desk.Waiting, "nothing waiting");

        // closed without an answer: the agent asks in its own window
        desk.On(E("permission", "git push"), answers.Add);
        Step(0.8);
        isl.DismissAlert(isl.CurrentAlert.Key);
        Step(0.5);
        Eq("allow,", string.Join(",", answers), "closed: no answer, once");

        // answered in the agent: the question leaves the island
        var late = E("permission", "make");
        desk.On(late, answers.Add);
        Step(0.8);
        Eq("make", isl.CurrentAlert?.Subtitle, "asked");
        desk.Withdraw(late);
        Step(0.5);
        True(isl.CurrentAlert?.Subtitle != "make", "withdrawn: it's gone");
        Eq(0, desk.Waiting, "nothing waiting");

        desk.On(E("done"), Nothing);
        Step(0.8);
        Eq(("Claude Code finished", "demo-app", "All 12 tests pass."), (isl.CurrentAlert?.Title, isl.CurrentAlert?.Subtitle, isl.CurrentAlert?.Detail), "finished, with what it said");
        False(CompactPage.Running(isl).Contains("agent"), "and the pill goes");
        desk.On(new AgentEvent("Codex", "input", "t-2", "api", null, null, "Approve the migration?"), Nothing);
        Step(8);
        Eq("Codex needs you", isl.CurrentAlert?.Title, "needing you says so");

        // two at once, then one goes quiet for good (its terminal was closed)
        desk.On(E("working"), Nothing);
        desk.On(new AgentEvent("Cursor", "working", "c-3", "site", null, null, null), Nothing);
        Eq(2, isl.Svc.Agents.WorkingCount(clock.Now), "two working");
        clock.Advance(AgentSessions.Forget + 5, isl);
        Eq(0, isl.Svc.Agents.WorkingCount(clock.Now), "half an hour without a word: forgotten");
        False(CompactPage.Running(isl).Contains("agent"), "no pill");
        desk.On(E("working"), Nothing);
        isl.Cfg.AgentNotices = false;
        False(CompactPage.Running(isl).Contains("agent"), "the setting off: no pill");
    }

    [Scenario("connecting the agents: Isola's hooks go into Claude Code, Codex and Cursor's own settings next to what's there, once, and come out leaving the rest as it was; a file it can't read is left alone")]
    public static void AgentSetupFiles()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isola-agents-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            const string exe = @"C:\Apps\Isola\Isola.exe";
            var claude = AgentSetup.Get("claude") with { File = Path.Combine(dir, "claude", "settings.json") };
            Directory.CreateDirectory(Path.GetDirectoryName(claude.File));
            string mine = """
            {
              // the person's own settings
              "model": "opus",
              "permissions": { "allow": ["Bash(npm test)"] },
              "hooks": {
                "PermissionRequest": [ { "matcher": "Bash", "hooks": [ { "type": "command", "command": "python C:/hooks/isola_agent_check.py" } ] } ],
                "Stop": [ { "hooks": [ { "type": "command", "command": "say done" } ] } ]
              },
            }
            """;
            File.WriteAllText(claude.File, mine);
            False(AgentSetup.Connected(claude), "not connected yet (their own hook isn't Isola's, whatever it's called)");
            True(AgentSetup.Connect(claude, exe), "connected");
            True(AgentSetup.Connected(claude), "and it says so");
            True(AgentSetup.Connect(claude, @"D:\Elsewhere\Isola.exe"), "again, from somewhere else");
            var root = JsonNode.Parse(File.ReadAllText(claude.File));
            var perm = root["hooks"]["PermissionRequest"].AsArray();
            Eq(2, perm.Count, "their hook and one of Isola's: no duplicates");
            var ours = perm[1]["hooks"][0];
            Eq((@"D:\Elsewhere\Isola.exe", "agent,claude", 600), (ours["command"].GetValue<string>(), string.Join(",", ours["args"].AsArray().Select(a => a.GetValue<string>())), ours["timeout"].GetValue<int>()),
                "the newest exe, run directly with its arguments, given the hooks' full ten minutes");
            True(root["hooks"]["Stop"].AsArray().Count == 2 && root["hooks"]["Stop"][1]["hooks"][0]["async"].GetValue<bool>(), "the rest don't hold Claude Code up");
            Eq("opus", root["model"].GetValue<string>(), "their settings are kept");
            True(AgentSetup.Disconnect(claude), "disconnected");
            root = JsonNode.Parse(File.ReadAllText(claude.File));
            Eq(1, root["hooks"]["PermissionRequest"].AsArray().Count, "their own hook stays");
            Eq("say done", root["hooks"]["Stop"][0]["hooks"][0]["command"].GetValue<string>(), "and their Stop hook");
            Eq(2, root["hooks"].AsObject().Count, "Isola's events are gone");
            Eq("Bash(npm test)", root["permissions"]["allow"][0].GetValue<string>(), "permissions untouched");
            False(AgentSetup.Connected(claude), "not connected");

            File.WriteAllText(claude.File, "{ \"model\": ");
            False(AgentSetup.Connect(claude, exe), "a file it can't read: no");
            Eq("{ \"model\": ", File.ReadAllText(claude.File), "and it's left exactly as it was");

            var codex = AgentSetup.Get("codex") with { File = Path.Combine(dir, "codex", "hooks.json") };
            True(AgentSetup.Connect(codex, exe), "Codex, from no file at all");
            var cx = JsonNode.Parse(File.ReadAllText(codex.File))["hooks"];
            Eq("C:/Apps/Isola/Isola.exe agent codex", cx["PermissionRequest"][0]["hooks"][0]["command"].GetValue<string>(), "a command line any shell runs");
            Eq(600, cx["PermissionRequest"][0]["hooks"][0]["timeout"].GetValue<int>(), "the question waits");
            Eq(3, cx["SessionEnd"][0]["hooks"][0]["timeout"].GetValue<int>(), "the rest are quick (Codex allows SessionEnd 3 s)");
            True(AgentSetup.Connected(codex), "connected");
            True(AgentSetup.Disconnect(codex), "and out");
            Eq("{\"hooks\":{}}", JsonNode.Parse(File.ReadAllText(codex.File)).ToJsonString(), "nothing of Isola's left behind (Codex needs the hooks key)");

            var cursor = AgentSetup.Get("cursor") with { File = Path.Combine(dir, "cursor", "hooks.json") };
            Directory.CreateDirectory(Path.GetDirectoryName(cursor.File));
            File.WriteAllText(cursor.File, "{\"version\":1,\"hooks\":{\"stop\":[{\"command\":\"./notify.ps1\"}]}}");
            True(AgentSetup.Connect(cursor, exe), "Cursor");
            var cu = JsonNode.Parse(File.ReadAllText(cursor.File));
            Eq(1, cu["version"].GetValue<int>(), "its version kept");
            Eq(2, cu["hooks"]["stop"].AsArray().Count, "next to its own stop hook");
            Eq("C:/Apps/Isola/Isola.exe agent cursor", cu["hooks"]["beforeSubmitPrompt"][0]["command"].GetValue<string>(), "Cursor's one-entry form");
            False(cu["hooks"].AsObject().ContainsKey("beforeShellExecution"), "Cursor's commands aren't asked about: its answers can't defer to its own prompt");
            True(AgentSetup.Disconnect(cursor), "out again");
            Eq("./notify.ps1", JsonNode.Parse(File.ReadAllText(cursor.File))["hooks"]["stop"][0]["command"].GetValue<string>(), "its own hook stays");

            string spaced = AgentSetup.ShellPath(@"C:\No Such Folder\Isola.exe");
            Eq("\"C:/No Such Folder/Isola.exe\"", spaced, "a path with spaces that has no short form is quoted");
            True(AgentSetup.Connect(cursor, @"C:\No Such Folder\Isola.exe"), "Cursor from there");
            Eq("& \"C:/No Such Folder/Isola.exe\" agent cursor", JsonNode.Parse(File.ReadAllText(cursor.File))["hooks"]["stop"][1]["command"].GetValue<string>(), "PowerShell runs a quoted path after &");
            True(AgentSetup.Connected(cursor) && AgentSetup.Disconnect(cursor) && !AgentSetup.Connected(cursor), "and it's still recognized as Isola's");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}

public static partial class Scenarios
{
    [Scenario("Settings -> Notifications -> AI coding agents: each agent's row says whether it's connected and Connect / Disconnect change its own settings file; turned off, the rows wait")]
    public static void AgentSettingsRows()
    {
        string home = Path.Combine(Path.GetTempPath(), "isola-agenthome-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(home, ".claude"));
        AgentSetup.HomeForTests = home;
        try
        {
            using var rig = new SettingsRig(new Hub(), new Config { AgentNotices = true });
            rig.W.GoTo("Notifications"); rig.Frames(10);
            var row = rig.W.UxForTest.Find("b:agent-claude");
            True(row != null, "Claude Code has a row");
            True(rig.Has("b:agent-codex") && rig.Has("b:agent-cursor"), "and Codex and Cursor");
            rig.ScrollShot(row.Box.Y - 260, "settings-agents");
            row = rig.W.UxForTest.Find("b:agent-claude");
            row.Click();
            rig.Frames(5);
            True(AgentSetup.Connected(AgentSetup.Get("claude")), "Connect put Isola's hooks in Claude Code's settings");
            True(File.Exists(Path.Combine(home, ".claude", "settings.json")), "in the test's home, not the real one");
            rig.Frames(200);   // its state is read again every few seconds
            rig.Shot("settings-agents-connected");
            rig.W.UxForTest.Find("b:agent-claude").Click();
            rig.Frames(5);
            False(AgentSetup.Connected(AgentSetup.Get("claude")), "Disconnect took them out");
        }
        finally { AgentSetup.HomeForTests = null; try { Directory.Delete(home, true); } catch { } }
    }
}

public static partial class Scenarios
{
    [Scenario("Settings' notes sit under the group they belong to: every page with one draws, shot for eyeballing")]
    public static void SettingsNotesUnderTheirGroup()
    {
        using var rig = new SettingsRig(new Hub(), new Config { AgentNotices = true });
        foreach (var (page, y) in new[] { ("Notifications", 600f), ("Notifications", 1000f), ("Sounds", 400f), ("Capture", 700f), ("Downloads", 0f), ("Feedback", 0f) })
        {
            rig.W.GoTo(page); rig.Frames(10);
            rig.ScrollShot(y, $"notes-{page.ToLowerInvariant()}-{y:0}");
            True(rig.W.UxForTest.ZoneCount > 0, page + " draws");
        }
    }
}
