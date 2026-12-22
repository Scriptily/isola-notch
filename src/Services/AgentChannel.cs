using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Isola.App;

namespace Isola.Services;

/// <summary>
/// Something an AI coding agent said through its hooks: it wants to use a tool (and waits for an answer), started
/// working on a prompt, finished, needs your input, or a session began or ended.
/// </summary>
/// <param name="Kind">permission, working, done, input, start or end.</param>
public sealed record AgentEvent(string Agent, string Kind, string Session, string Project, string Tool, string Detail, string Message);

/// <summary>
/// AI coding agents on the island (Settings -> Notifications, off by default). Claude Code, Codex and Cursor's hooks
/// run `Isola.exe agent claude|codex|cursor`; any other agent or harness (Hermes, OpenClaw, a script) can run
/// `Isola.exe agent-event`. Either hands what happened to the island over a named pipe only this Windows account can
/// open. A permission request waits for Allow or Deny on the island and goes back as the hook's answer. Whatever goes
/// wrong (Isola not running, the setting off, no answer) the hook answers nothing, and the agent asks in its own
/// window as it always does.
/// </summary>
public sealed partial class AgentChannel : IDisposable
{
    public const int MaxBytes = 64 * 1024, MaxDetail = 300, MaxMessage = 400, MaxName = 40;
    /// <summary>How long a permission request waits for the island (the hooks' own limit is 600 s).</summary>
    public static readonly TimeSpan AnswerWithin = TimeSpan.FromMinutes(9);

    public static string PipeName
    {
        get { if (NameForTests != null) return NameForTests; try { return "Isola-agents-" + WindowsIdentity.GetCurrent().User?.Value; } catch { return "Isola-agents"; } }
    }
    internal static string NameForTests;

    readonly Action<AgentEvent, Action<string>> onEvent;
    readonly CancellationTokenSource stop = new();

    /// <summary><paramref name="onEvent"/> gets each event on the UI thread, with a way to answer a permission request
    /// ("allow", "deny", or null to leave it to the agent's own window); other events' answer does nothing.</summary>
    public AgentChannel(Action<AgentEvent, Action<string>> onEvent) { this.onEvent = onEvent; }

    /// <summary>A permission request nobody answered in time, or whose hook went away (answered in the agent).</summary>
    public event Action<AgentEvent> Withdrawn;

    public void Start() => _ = Task.Run(Listen);

    async Task Listen()
    {
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream pipe = null;
            try
            {
                // several at once: a permission request holds its connection while it waits for you
                pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop.Token);
                var p = pipe; pipe = null;
                _ = Task.Run(() => Serve(p));
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { pipe?.Dispose(); return; }
            catch (Exception e) { pipe?.Dispose(); Log.W("agents", "channel: " + e.Message); await Task.Delay(1000); }
        }
    }

    async Task Serve(NamedPipeServerStream pipe)
    {
        using var _ = pipe;
        try
        {
            using var read = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var buf = new byte[MaxBytes + 1];
            int n = 0;
            while (n < buf.Length)
            {
                int got = await pipe.ReadAsync(buf.AsMemory(n), read.Token);
                if (got == 0) break;
                n += got;
                if (Array.IndexOf(buf, (byte)'\n', 0, n) >= 0) break;
            }
            var ev = n <= MaxBytes ? Parse(Encoding.UTF8.GetString(buf, 0, n)) : null;
            if (ev == null) { await pipe.WriteAsync(Encoding.UTF8.GetBytes("skip\n")); return; }
            if (ev.Kind != "permission")
            {
                await pipe.WriteAsync(Encoding.UTF8.GetBytes("ok\n"));
                Ui.Post(() => onEvent(ev, _ => { }));
                return;
            }
            var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            Ui.Post(() => onEvent(ev, a => answer.TrySetResult(a)));
            // answered, or the hook gave up (its process ended: answered in the agent), or too long
            var gone = WaitGone(pipe);
            var late = Task.Delay(AnswerWithin, stop.Token).ContinueWith(_ => { });
            var done = await Task.WhenAny(answer.Task, gone, late);
            if (done != answer.Task) { Ui.Post(() => Withdrawn?.Invoke(ev)); return; }
            string a = answer.Task.Result;
            await pipe.WriteAsync(Encoding.UTF8.GetBytes((a is "allow" or "deny" ? a : "none") + "\n"));
            Log.I("agents", $"{ev.Agent}: {a ?? "left to the agent"}");
        }
        catch (Exception e) { Log.D("agents", "a hook's connection: " + e.Message); }
    }

    static async Task WaitGone(NamedPipeServerStream pipe)
    {
        // the hook sends its line and waits: the end of the stream means it's gone
        var one = new byte[1];
        try { while (await pipe.ReadAsync(one) > 0) { } } catch { }
    }

    // ---- reading what the hooks send -------------------------------------------------------------------

    /// <summary>{"agent": "claude" | "codex" | "cursor" | "other", "hook": {the agent's own JSON}} into an event; null
    /// for anything else, or for an event the island doesn't show.</summary>
    public static AgentEvent Parse(string json)
    {
        try
        {
            var root = JsonNode.Parse(json.Trim()) as JsonObject;
            if (root?["hook"] is not JsonObject h) return null;
            return Str(root, "agent") switch
            {
                "claude" => HookStyle(h, "Claude Code"),
                "codex" => HookStyle(h, "Codex"),
                "cursor" => Cursor(h),
                "other" => Other(h),
                _ => null,
            };
        }
        catch (Exception) { return null; }
    }

    static string Str(JsonNode o, string k) => o?[k] is JsonValue v && v.TryGetValue(out string s) ? s : null;

    /// <summary>Claude Code's hooks, and Codex's, which take the same shape.</summary>
    static AgentEvent HookStyle(JsonObject h, string agent)
    {
        string ev = Str(h, "hook_event_name"), session = Str(h, "session_id") ?? "", project = Project(Str(h, "cwd"));
        AgentEvent E(string kind, string tool = null, string detail = null, string msg = null) =>
            new(agent, kind, session, project, tool, Clean(detail, MaxDetail), Clean(msg, MaxMessage));
        switch (ev)
        {
            case "PermissionRequest":
                string tool = Str(h, "tool_name") ?? "a tool";
                return E("permission", tool, What(tool, h["tool_input"] as JsonObject));
            case "UserPromptSubmit": return E("working");
            case "Stop": return E("done", msg: Str(h, "last_assistant_message"));
            case "Notification":
                // its own permission prompt comes through PermissionRequest; these need you at the agent
                return Str(h, "notification_type") is "idle_prompt" or "agent_needs_input" or "elicitation_dialog" or "elicitation_url_dialog"
                    ? E("input", msg: Str(h, "message")) : null;
            case "SessionStart": return E("start");
            case "SessionEnd": return E("end");
            default: return null;
        }
    }

    /// <summary>Cursor's hooks: working when a prompt goes in, done when the agent stops.</summary>
    static AgentEvent Cursor(JsonObject h)
    {
        string session = Str(h, "conversation_id") ?? "";
        string project = Project(Str(h, "cwd") ?? (h["workspace_roots"] is JsonArray roots && roots.Count > 0 ? roots[0]?.GetValue<string>() : null));
        AgentEvent E(string kind, string msg = null) => new("Cursor", kind, session, project, null, null, Clean(msg, MaxMessage));
        return Str(h, "hook_event_name") switch
        {
            "beforeSubmitPrompt" => E("working"),
            "stop" => Str(h, "status") switch { "aborted" => E("end"), "error" => E("done", "Stopped with an error"), _ => E("done") },
            "sessionStart" => E("start"),
            "sessionEnd" => E("end"),
            _ => null,
        };
    }

    /// <summary>`Isola.exe agent-event`'s own message: any agent, any harness.</summary>
    static AgentEvent Other(JsonObject h)
    {
        string kind = Str(h, "event");
        if (kind is not ("permission" or "working" or "done" or "input" or "start" or "end")) return null;
        string name = Clean(Str(h, "agent"), MaxName);
        return new(string.IsNullOrEmpty(name) ? "Agent" : name, kind, Clean(Str(h, "session"), 80) ?? "", Clean(Str(h, "project"), MaxName) ?? "",
            Clean(Str(h, "tool"), MaxName), Clean(Str(h, "detail"), MaxDetail), Clean(Str(h, "message"), MaxMessage));
    }

    /// <summary>What the tool would do, in a line: the command, the file, the address.</summary>
    static string What(string tool, JsonObject input)
    {
        if (input == null) return tool;
        string s = tool switch
        {
            "Bash" or "PowerShell" or "shell" or "exec_command" => Str(input, "command"),
            "Write" or "Edit" or "MultiEdit" or "Read" or "NotebookEdit" or "apply_patch" => Path.GetFileName(Str(input, "file_path") ?? Str(input, "notebook_path") ?? ""),
            "WebFetch" => Str(input, "url"),
            "WebSearch" => Str(input, "query"),
            _ => null,
        };
        if (string.IsNullOrWhiteSpace(s)) s = Str(input, "description") ?? Str(input, "command");
        return string.IsNullOrWhiteSpace(s) ? tool : s;
    }

    static string Project(string cwd)
    {
        if (string.IsNullOrWhiteSpace(cwd)) return "";
        string n = Path.GetFileName(cwd.TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(n) ? cwd : n;
    }

    static string Clean(string s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var sb = new StringBuilder(Math.Min(s.Length, max + 1));
        bool space = false;
        foreach (char ch in s)
        {
            if (sb.Length >= max) { sb.Append('…'); break; }
            if (char.IsControl(ch) || char.IsWhiteSpace(ch)) { if (!space && sb.Length > 0) sb.Append(' '); space = true; continue; }
            sb.Append(ch); space = false;
        }
        return sb.ToString().Trim();
    }

    // ---- the agents' side ------------------------------------------------------------------------------

    /// <summary>
    /// `Isola.exe agent claude|codex|cursor`, run by the agent's hook with its JSON on standard input. A permission
    /// request from Claude Code or Codex waits for the island and prints the answer as the hook's decision. Always
    /// exits 0, so the agent goes on as it would without Isola.
    /// </summary>
    public static int Hook(string[] args, TextReader stdin = null, TextWriter stdout = null)
    {
        stdout ??= Console.Out;
        string agent = args.Length > 1 ? args[1].ToLowerInvariant() : "claude";
        JsonNode hook = null;
        try
        {
            // UTF-8, as the agents write it, whatever the console's own code page
            stdin ??= new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            string raw = stdin.ReadToEnd();
            if (!string.IsNullOrWhiteSpace(raw) && raw.Length < 32 * 1024 * 1024) hook = JsonNode.Parse(raw);
            // the island shows a line or two: a pasted page or a whole file goes along cut short. Left whole, it was more
            // than the island takes, and the prompt or the answer it was in never showed
            Shorten(hook);
        }
        catch { }
        string ev = hook == null ? null : Str(hook, "hook_event_name");
        if (hook != null && agent is "claude" or "codex" or "cursor")
        {
            bool asks = agent is "claude" or "codex" && ev == "PermissionRequest";
            string reply = Exchange(new JsonObject { ["agent"] = agent, ["hook"] = hook }.ToJsonString() + "\n", asks ? (int)AnswerWithin.TotalMilliseconds + 5000 : 3000);
            if (asks && reply is "allow" or "deny") { stdout.Write(Decision(reply)); return 0; }
        }
        // Cursor reads a permission hook's empty or broken answer as a refusal: it always gets a plain go-ahead
        if (agent == "cursor") stdout.Write(ev == "beforeSubmitPrompt" ? "{\"continue\":true}" : "{}");
        return 0;
    }

    const int MaxString = 1000;
    static void Shorten(JsonNode n)
    {
        if (n is JsonObject o)
            foreach (var k in o.Select(p => p.Key).ToList())
            {
                if (o[k] is JsonValue v && v.TryGetValue(out string s) && s.Length > MaxString) o[k] = s[..(char.IsHighSurrogate(s[MaxString - 1]) ? MaxString - 1 : MaxString)];
                else if (o[k] is JsonArray a && a.Count > 20) o[k] = new JsonArray();   // a transcript, a long list of edits
                else Shorten(o[k]);
            }
        else if (n is JsonArray list) foreach (var x in list) Shorten(x);
    }

    /// <summary>A permission request's answer, as Claude Code and Codex read it.</summary>
    public static string Decision(string behavior)
    {
        var d = new JsonObject { ["behavior"] = behavior };
        if (behavior == "deny") d["message"] = "Denied from Isola";
        return new JsonObject { ["hookSpecificOutput"] = new JsonObject { ["hookEventName"] = "PermissionRequest", ["decision"] = d } }.ToJsonString();
    }

    /// <summary>
    /// `Isola.exe agent-event --agent NAME --event working|done|input|permission|start|end [--project P] [--message M]
    /// [--detail D] [--tool T] [--session S]`, for any agent or harness. With --event permission it waits for an
    /// answer on the island, prints allow or deny, and exits 0 for allow, 1 for deny, 2 with no answer (the island
    /// not running, the setting off, or no one answered). Anything else exits 0 once shown, 2 if it couldn't be.
    /// </summary>
    public static int Event(string[] args, TextWriter stdout = null)
    {
        var o = new JsonObject();
        for (int i = 1; i + 1 < args.Length; i += 2)
        {
            string k = args[i].TrimStart('-').ToLowerInvariant();
            if (k is "agent" or "event" or "project" or "message" or "detail" or "tool" or "session") o[k] = args[i + 1];
        }
        string kind = o["event"]?.GetValue<string>();
        bool asks = kind == "permission";
        string reply = Exchange(new JsonObject { ["agent"] = "other", ["hook"] = o }.ToJsonString() + "\n", asks ? (int)AnswerWithin.TotalMilliseconds + 5000 : 3000);
        if (asks)
        {
            if (reply is "allow" or "deny") { (stdout ?? Console.Out).WriteLine(reply); return reply == "allow" ? 0 : 1; }
            return 2;
        }
        return reply == "ok" ? 0 : 2;
    }

    static string Exchange(string line, int waitMs)
    {
        try
        {
            // no island listening (Isola closed, or the setting off): straight back, instead of waiting to connect
            if (!WaitNamedPipeW(@"\\.\pipe\" + PipeName, 1) && Marshal.GetLastPInvokeError() == 2) return null;
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(500);
            pipe.Write(Encoding.UTF8.GetBytes(line));
            pipe.Flush();
            var task = Task.Run(() =>
            {
                var buf = new byte[32]; int n = pipe.Read(buf);
                return Encoding.UTF8.GetString(buf, 0, n).Trim();
            });
            return task.Wait(waitMs) ? task.Result : null;
        }
        catch { return null; }
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WaitNamedPipeW(string name, uint timeoutMs);

    public void Dispose() { stop.Cancel(); }
}

/// <summary>
/// Connects the agents to Isola, and back: Isola's hooks in Claude Code's user settings (~/.claude/settings.json),
/// Codex's (~/.codex/hooks.json) and Cursor's (~/.cursor/hooks.json). Only Isola's own entries are added or taken
/// out; everything else in those files stays as it was, and a file that can't be read is left alone.
/// </summary>
public static partial class AgentSetup
{
    public sealed record Kind(string Id, string Name, string File, string[] Events, bool Asks);

    /// <summary>The tests' own home folder, so they never touch the agents' real settings.</summary>
    internal static string HomeForTests;
    static string Home(params string[] p) => Path.Combine(new[] { HomeForTests ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) }.Concat(p).ToArray());

    public static Kind[] Agents => new Kind[]
    {
        new("claude", "Claude Code", Home(".claude", "settings.json"), new[] { "PermissionRequest", "UserPromptSubmit", "Stop", "Notification", "SessionStart", "SessionEnd" }, true),
        new("codex", "Codex", Home(".codex", "hooks.json"), new[] { "PermissionRequest", "UserPromptSubmit", "Stop", "SessionStart", "SessionEnd" }, true),
        new("cursor", "Cursor", Home(".cursor", "hooks.json"), new[] { "beforeSubmitPrompt", "stop", "sessionStart", "sessionEnd" }, false),
    };

    public static Kind Get(string id) => Agents.First(a => a.Id == id);

    /// <summary>Whether the agent looks installed (its settings folder is there).</summary>
    public static bool Installed(Kind k) => Directory.Exists(Path.GetDirectoryName(k.File));

    /// <summary>
    /// The exe as the agents' shells take it: Claude Code runs it directly; Codex and Cursor go through a shell
    /// (PowerShell, for Cursor on Windows), where spaces and backslashes would need quoting each its own way. The
    /// short form of the path has no spaces, and forward slashes mean the same to Windows and to every shell.
    /// </summary>
    public static string ShellPath(string exe)
    {
        string p = exe;
        if (p.Contains(' '))
        {
            var sb = new char[1024];
            uint n = GetShortPathNameW(exe, sb, (uint)sb.Length);
            if (n > 0 && n < sb.Length) p = new string(sb, 0, (int)n);
        }
        p = p.Replace('\\', '/');
        return p.Contains(' ') ? "\"" + p + "\"" : p;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetShortPathNameW(string longPath, [Out] char[] shortPath, uint size);

    static JsonObject Entry(Kind k, string ev, string exe)
    {
        bool waits = k.Asks && ev == "PermissionRequest";
        if (k.Id == "claude")
        {
            var c = new JsonObject { ["type"] = "command", ["command"] = exe, ["args"] = new JsonArray("agent", "claude") };
            if (waits) { c["timeout"] = 600; c["statusMessage"] = "Waiting for your answer on the island"; } else c["async"] = true;
            return new JsonObject { ["hooks"] = new JsonArray(c) };
        }
        string path = ShellPath(exe);
        // PowerShell (Cursor's shell on Windows) runs a quoted path only after &
        string cmd = (k.Id == "cursor" && path.StartsWith('"') ? "& " : "") + path + " agent " + k.Id;
        if (k.Id == "codex")
        {
            // Codex gives SessionEnd 3 s at most; the others don't need longer
            var c = new JsonObject { ["type"] = "command", ["command"] = cmd, ["commandWindows"] = cmd, ["timeout"] = waits ? 600 : 3 };
            if (waits) c["statusMessage"] = "Waiting for your answer on the island";
            return new JsonObject { ["hooks"] = new JsonArray(c) };
        }
        return new JsonObject { ["command"] = cmd, ["timeout"] = 10 };   // Cursor: one entry per command
    }

    static bool Ours(JsonNode entry)
    {
        static bool Cmd(JsonNode c)
        {
            string command = c?["command"] is JsonValue v && v.TryGetValue(out string s) ? s : "";
            string first = c?["args"] is JsonArray a && a.Count > 0 && a[0] is JsonValue av && av.TryGetValue(out string f) ? f : null;
            // Isola's exe (Isola.exe, or the Store version's copy), run with "agent": in args, or in the command line
            if (first == "agent") return System.Text.RegularExpressions.Regex.IsMatch(command, @"(^|[\\/])Isola[^\\/]*\.exe$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return System.Text.RegularExpressions.Regex.IsMatch(command, @"(^|[\\/""& ])Isola[^\\/ ""]*\.exe""? agent (claude|codex|cursor)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
        return entry?["hooks"] is JsonArray hs ? hs.Count > 0 && hs.All(Cmd) : Cmd(entry);
    }

    public static bool Connected(Kind k)
    {
        try
        {
            if (!File.Exists(k.File) || Parse(File.ReadAllText(k.File)) is not JsonObject root) return false;
            return root["hooks"]?[k.Events[0]] is JsonArray list && list.Any(Ours);
        }
        catch { return false; }
    }

    /// <summary>Adds Isola's hooks (replacing any it added before, from wherever Isola was then). False when the file
    /// can't be read as settings: then it's left alone.</summary>
    public static bool Connect(Kind k, string exe)
    {
        if (!Load(k.File, out var root)) return false;
        Strip(root);
        if (k.Id == "cursor") root["version"] ??= 1;
        var hooks = root["hooks"] as JsonObject ?? new JsonObject();
        root["hooks"] = hooks;
        foreach (var ev in k.Events)
        {
            var list = hooks[ev] as JsonArray ?? new JsonArray();
            hooks[ev] = list;
            list.Add((JsonNode)Entry(k, ev, exe));   // the JsonNode overload: the generic one needs serializer metadata a trimmed build lacks
        }
        return Save(k.File, root);
    }

    public static bool Disconnect(Kind k)
    {
        if (!File.Exists(k.File)) return true;
        if (!Load(k.File, out var root)) return false;
        Strip(root);
        return Save(k.File, root);
    }

    static void Strip(JsonObject root)
    {
        if (root["hooks"] is not JsonObject hooks) return;
        foreach (var ev in hooks.Select(p => p.Key).ToList())
        {
            if (hooks[ev] is not JsonArray list) continue;
            foreach (var e in list.Where(Ours).ToList()) list.Remove(e);
            if (list.Count == 0) hooks.Remove(ev);
        }
    }

    static JsonNode Parse(string text) => JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

    static bool Load(string file, out JsonObject root)
    {
        root = null;
        try
        {
            if (!File.Exists(file)) { root = new JsonObject(); return true; }
            string text = File.ReadAllText(file);
            root = string.IsNullOrWhiteSpace(text) ? new JsonObject() : Parse(text) as JsonObject;
            return root != null;
        }
        catch (Exception ex) { Log.W("agents", "an agent's settings are unreadable, left alone: " + ex.Message); return false; }
    }

    static bool Save(string file, JsonObject root)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            // settings kept elsewhere and linked here (a dotfiles folder): the real file is written, the link stays
            if (File.Exists(file)) file = File.ResolveLinkTarget(file, true)?.FullName ?? file;
            string tmp = file + ".isola-tmp";
            // letters as they are: the usual way writes ' & < and every accent as \u codes, all through someone's own settings
            File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            File.Move(tmp, file, true);
            return true;
        }
        catch (Exception ex) { Log.W("agents", "couldn't save an agent's settings: " + ex.Message); return false; }
    }
}

/// <summary>
/// The agents' sessions as the island knows them: which are working on something right now (the pill), and how long
/// for. A session that says nothing for half an hour is taken as gone (its end can be missed: a closed terminal).
/// </summary>
public sealed class AgentSessions
{
    public sealed class Session
    {
        public string Id, Agent, Project;
        public bool Working;
        public double Since, Heard;
    }

    public static readonly double Forget = 30 * 60;
    readonly Dictionary<string, Session> all = new();
    public event Action Changed;

    public List<Session> Working(double now) => all.Values.Where(s => s.Working && now - s.Heard <= Forget).OrderBy(s => s.Since).ToList();
    public int WorkingCount(double now) => all.Values.Count(s => s.Working && now - s.Heard <= Forget);

    /// <summary>Takes an event in; true when what's working changed.</summary>
    public bool Feed(AgentEvent e, double now)
    {
        Prune(now);
        string key = e.Agent + "|" + (e.Session.Length > 0 ? e.Session : e.Project);
        bool was = all.TryGetValue(key, out var s) && s.Working;
        if (e.Kind == "end") { all.Remove(key); if (was) Changed?.Invoke(); return was; }
        s ??= all[key] = new Session { Id = key, Agent = e.Agent };
        if (!string.IsNullOrEmpty(e.Project)) s.Project = e.Project;
        s.Heard = now;
        bool working = e.Kind switch { "working" or "permission" => true, "done" or "input" or "start" => false, _ => s.Working };
        if (working && !s.Working) s.Since = now;
        s.Working = working;
        if (working != was) Changed?.Invoke();
        return working != was;
    }

    /// <summary>Sessions not heard from in a while are dropped; true if one was working.</summary>
    public bool Prune(double now)
    {
        var old = all.Values.Where(s => now - s.Heard > Forget).ToList();
        foreach (var s in old) all.Remove(s.Id);
        bool any = old.Any(s => s.Working);
        if (any) Changed?.Invoke();
        return any;
    }

    public void Clear() { bool any = all.Values.Any(s => s.Working); all.Clear(); if (any) Changed?.Invoke(); }
}
